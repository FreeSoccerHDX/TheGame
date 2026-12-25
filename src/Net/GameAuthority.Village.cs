using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.11 contract between the village (agent V) and the worker units (agent W).
// Agent V owns this file; agent W only calls the contract members (TeamOf, VillageDeposit,
// VillageCount, IsDropOff, IsConstructionSite, AddBuildWork).
//
// Village economy (roadmap stage 31 part): the shared stockpile of every team (VillageStore, saved as
// entities/village.json, in the snapshot, VillageEvent with the changed entries), drop-off buildings
// (town centre, storehouse), construction sites (placed buildings need work: AddBuildWork from
// workers or the hero's HeroBuildCommand), worker training in the town centre (cost from the
// stockpile, population limit from town centres and houses; finished units come from
// SpawnWorker in GameAuthority.Units.cs) and the per-world hunger/thirst switch (NeedsEnabled).
public sealed partial class GameAuthority
{
    /// <summary>Stockpiles of all teams (the session's store on a host; set by the owner of the world).</summary>
    public VillageStore Village { get; set; } = new();

    /// <summary>Hunger and thirst of this world (0.11 world setting). Off: food and water stay full.</summary>
    public bool NeedsEnabled { get; set; } = true;

    /// <summary>
    /// Which placed buildings start as construction sites (0.11). Null = none, every building is finished
    /// at once (the rule tests that predate 0.11). The game sets <c>_ => true</c>; the automated tours and
    /// multiplayer tests keep the pre-0.11 buildings instant (test helper: only "Dorf" buildings become
    /// sites there), so their older checks still find working buildings.
    /// </summary>
    public Func<BuildingDef, bool> ConstructionSites { get; set; }

    /// <summary>A unit finished training: (building id, unit id from SpawnWorker, 0 if none was spawned).</summary>
    public event Action<long, long> UnitTrained;

    /// <summary>Hero work may reach a site from this far (metres from the footprint; the figure stands next to it).</summary>
    public const double HeroBuildReach = 2.5;

    readonly Dictionary<int, double> _heroBuildAt = new();
    double _villageTimer;

    // ---------------------------------------------------------------- contract (agent W)

    /// <summary>Team of a player (co-op: everybody is team 1 for now).</summary>
    public int TeamOf(long playerNetId) => TeamOfNet(playerNetId); // 0.19: player factions (GameAuthority.Diplomacy.cs)

    /// <summary>Puts items into the team's shared village stockpile; returns how many were accepted.</summary>
    public int VillageDeposit(int team, string item, int count) => VillageRules.CanDeposit(item) ? StoreInVillage(team, item, count) : 0;

    /// <summary>What a worker hands in: like VillageDeposit, also the toolmaker's tools (0.39).</summary>
    int StoreInVillage(int team, string item, int count)
    {
        if (count <= 0 || Village == null || !VillageRules.CanBringIn(item)) return 0;
        var (key, per) = VillageRules.KeyOf(item);
        int free = FreeOfKey(team, key); // 0.12: storage capacity (GameAuthority.Jobs.cs)
        if (free != int.MaxValue) count = Math.Min(count, free / Math.Max(1, per));
        if (count <= 0) return 0;
        Village.Add(team, item, count); // 0.15: food stays a real item (the capacity counts it in Nahrung points)
        Village.TallyOf(team).Goods += count; // 0.46: goods of the clan (Wonder46.cs)
        SyncVillage(team, item);
        return count;
    }

    /// <summary>How many of an item the team's stockpile holds.</summary>
    public int VillageCount(int team, string item) => Village?.Count(team, item) ?? 0;

    /// <summary>True for buildings where workers drop off what they carry (town centre, storehouse).</summary>
    public bool IsDropOff(Building b) => b != null && b.Construction == null && VillageRules.IsDropOff(BuildingDatabase.Get(b.Def)) && !DefenseRules.Wrecked(b); // 0.36: not below 20 %

    /// <summary>True while a placed building is still a construction site.</summary>
    public bool IsConstructionSite(Building b) => b?.Construction != null;

    /// <summary>Adds work to a construction site (worker or hero); returns true when it got finished by this call.</summary>
    public bool AddBuildWork(long buildingId, double workSeconds)
    {
        var b = Buildings?.Get(buildingId);
        if (b?.Construction == null || !(workSeconds > 0) || !double.IsFinite(workSeconds) || SiteRules.Waits(b)) return false; // 0.49: trees and rocks first
        float total = VillageRules.BuildSeconds(BuildingDatabase.Get(b.Def));
        workSeconds *= ModifierFactor(VillageRules.TeamOf(b), TechRules.KeyBuild); // 0.12: "build.speed" (GameAuthority.Tech.cs)
        b.Construction = (float)Math.Min(total, b.Construction.Value + workSeconds);
        if (b.Construction.Value < total - 1e-4f)
        {
            MarkBuildingDirty(b); // progress goes out with the next flush
            return false;
        }
        b.Construction = null;
        b.FromPack = null; // 0.49: only a site gives back to the backpack
        Buildings.Upsert(b);
        StepUnitsOutOf(b); // fix 0.37: builders who worked from inside the footprint are not walled in
        Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
        SyncPopulation(VillageRules.TeamOf(b), force: false);
        TallyBuilt(b); // 0.46
        WonderRaised(b); // 0.46: its first section (GameAuthority.Wonder46.cs)
        Scripts.BuildingFinished(b); // 0.18 script hook on_building_finished (ModScripts.cs)
        return true;
    }

    /// <summary>
    /// Fix 0.37 (bigger buildings): a site placed on top of workers left them inside its footprint (they built from there,
    /// BuildingReach 0) and the finished building walled them in: every path search from inside failed, so they never
    /// took a job again. Units standing in a footprint that blocks walking (not platforms, stairs, fields, open gates,
    /// not on a raised level, not occupants inside a building) step out beside its nearest side.
    /// </summary>
    void StepUnitsOutOf(Building b)
    {
        if (b == null || Units == null || b.Level != 0) return;
        var def = BuildingDatabase.Get(b.Def);
        if (def == null || SiteRules.Waits(b) || LevelRules.IsWalkable(b, def) || WalkRules.Passes(WalkRules.TopOf(def), 0f) || FriendlyPasses(b)) return;
        var foot = b.GetFootprint(def);
        double r = UnitRules.Radius;
        // 0.38: a mine's rock fill (MineBodyRules boxes between the mine and its wall) is solid as well.
        IReadOnlyList<Footprint> boxes = def.Mine != null ? MineBodyRules.BoxesOf(b, def, GroundAt) : Array.Empty<Footprint>();
        foreach (var u in Units.All)
        {
            if (u.Activity == UnitActivity.Inside || FlightRules.Flies(u)) continue;
            Footprint? hit = foot.Contains(u.X, u.Z) ? foot : null;
            if (hit == null)
                foreach (var box in boxes)
                    if (box.Contains(u.X, u.Z) || box.DistanceTo(u.X, u.Z) < r)
                    {
                        hit = box;
                        break;
                    }
            if (hit is not { } f) continue;
            // The nearest side, just beyond the unit's radius; FreeSpot keeps it off trees, rocks and other buildings.
            double west = u.X - f.X0, east = f.X1 - u.X, south = u.Z - f.Z0, north = f.Z1 - u.Z;
            double m = Math.Min(Math.Min(west, east), Math.Min(south, north)), out_ = r + 0.15;
            var (px, pz) = m == west ? (f.X0 - out_, u.Z) : m == east ? (f.X1 + out_, u.Z) : m == south ? (u.X, f.Z0 - out_) : (u.X, f.Z1 + out_);
            (u.X, u.Z) = FreeSpot(px, pz);
            if (boxes.Count > 0 && (InMineFill(u.X, u.Z, r) || foot.DistanceTo(u.X, u.Z) < r)) (u.X, u.Z) = OutOfMine(u.X, u.Z, foot); // the side led into the fill or the mine
            if (_brains.TryGetValue(u.Id, out var brain)) StopWalking(brain);
            _unitsDirty.Add(u.Id);
            Units.Touch(u);
        }
    }

    /// <summary>0.38: the nearest free spot (rings of 0.75 m) outside every mine footprint and rock fill, on standable ground.</summary>
    (double X, double Z) OutOfMine(double x, double z, Footprint mine)
    {
        double r = UnitRules.Radius;
        for (double d = 0.75; d <= 30; d += 0.75)
        {
            int n = Math.Max(8, (int)(d * 8));
            for (int i = 0; i < n; i++)
            {
                double a = i * Math.Tau / n, px = x + Math.Cos(a) * d, pz = z + Math.Sin(a) * d;
                if (mine.DistanceTo(px, pz) < r + 0.1 || InMineFill(px, pz, r)) continue;
                if (GroundAt != null && !StandSpots.Standable(GroundAt, px, pz, WaterLevel)) continue;
                var (fx, fz) = FreeSpot(px, pz);
                if (mine.DistanceTo(fx, fz) < r + 0.1 || InMineFill(fx, fz, r)) continue;
                return (fx, fz);
            }
        }
        return (x, z);
    }

    // ---------------------------------------------------------------- setup (owner of the world)

    /// <summary>A new village (no village file yet): the team gets <see cref="VillageRules.StartStock"/>.</summary>
    public void SeedStartStock(int team)
    {
        foreach (var (key, n) in VillageRules.StartStock) Village.Add(team, key, n);
        SyncVillage(team, VillageRules.StartStock.Keys.ToArray());
    }

    /// <summary>
    /// Places a finished town centre for the team near (x, z) if the team has none: the first free, flat spot on rings 14..40 m around the point, starting north. Returns
    /// the new building or null (already there or no room).
    /// </summary>
    public Building EnsureTownCenter(int team, double x, double z)
    {
        var def = BuildingDatabase.Get(VillageRules.TownCenter);
        if (def == null || Buildings == null) return null;
        if (Buildings.All.Any(b => b.Def == def.Id && VillageRules.TeamOf(b) == team)) return null;
        for (double r = 14; r <= 40; r += 2)
        {
            int steps = 16;
            for (int i = 0; i < steps; i++)
            {
                double a = i * Math.PI * 2 / steps;
                int cx = (int)Math.Floor(x + Math.Sin(a) * r - def.SizeX * 0.5);
                int cz = (int)Math.Floor(z - Math.Cos(a) * r - def.SizeZ * 0.5);
                if (PlacementProblem(def, cx, cz, 0, GroundAt, Nodes, Changes, Buildings) != null) continue;
                var b = new Building { Def = def.Id, X = cx, Z = cz, Rotation = 0, Owner = BuildPriceRules.Given, Team = team };
                Buildings.Add(b);
                Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
                SyncPopulation(team, force: true);
                return b;
            }
        }
        return null;
    }

    // ---------------------------------------------------------------- commands

    /// <summary>VillageDepositCommand / TrainUnitCommand / HeroBuildCommand; false = not a village command.</summary>
    bool HandleVillage(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case VillageDepositCommand c:
                DepositAll(netId, p, c);
                return true;
            case TrainUnitCommand c:
                Train(netId, p, c);
                return true;
            case HeroBuildCommand c:
                HeroBuild(netId, p, c.BuildingId);
                return true;
            default:
                return HandleTownCentre(netId, p, command); // 0.13: withdraw, drink (GameAuthority.TownCentre.cs)
        }
    }

    Building VillageBuildingInReach(int netId, Player p, long id, out BuildingDef def)
    {
        def = null;
        var b = Buildings?.Get(id);
        if (b == null)
        {
            Sink?.Send(netId, new BuildingRemovedEvent(id, 0));
            return null;
        }
        def = BuildingDatabase.Get(b.Def);
        if (SiteRefused(netId, b)) return null;
        if (StationRules.Distance(b, p.X, p.Z) > StationRange + Math.Max(def?.SizeX ?? 1, def?.SizeZ ?? 1) * 0.5)
        {
            Sink?.Send(netId, new NoticeEvent(TextTooFar, true));
            return null;
        }
        return b;
    }

    void DepositAll(int netId, Player p, VillageDepositCommand c)
    {
        var b = VillageBuildingInReach(netId, p, c.BuildingId, out var def);
        if (b == null) return;
        if (!VillageRules.IsDropOff(def))
        {
            Sink?.Send(netId, new NoticeEvent(VillageRules.TextNotVillage, true));
            return;
        }
        int team = TeamOf(netId);
        if (c.Slot >= 0)
        {
            DepositSlot(netId, p, team, c.Slot, c.Count); // 0.32: Shift/Ctrl+click on an inventory slot
            return;
        }
        var moved = new List<ItemStack>();
        var keys = new HashSet<string>();
        var full = new List<string>();
        foreach (var item in p.Inventory.ToData().Where(s => s != null && s.Count > 0).Select(s => s.Item).Distinct().ToList())
        {
            if (!string.IsNullOrEmpty(c.Item) && item != c.Item) continue;
            if (!VillageRules.CanDeposit(item)) continue;
            var (key, per) = VillageRules.KeyOf(item);
            int have = p.Inventory.Count(item) - (string.IsNullOrEmpty(c.Item) ? HeroKeepRules.Keep(p.Inventory, item, c.KeepOwn) : 0), free = FreeOfKey(team, key); // 0.12: storage capacity
            int fits = free == int.MaxValue ? have : Math.Min(have, free / Math.Max(1, per));
            if (fits < have) full.Add(VillageRules.NameOf(key));
            if (have <= 0) continue; // 0.49: his own provisions and weapons
            int removed = fits > 0 ? p.Inventory.Remove(item, fits) : 0;
            if (removed <= 0) continue;
            Village.Add(team, item, removed); // 0.15: food stays a real item
            keys.Add(item);
            moved.Add(new ItemStack(item, removed));
        }
        DepositTools(team, p, string.IsNullOrEmpty(c.Item) ? null : c.Item, c.KeepOwn, moved, keys, full); // 0.13: spare tools (GameAuthority.Tools.cs)
        if (moved.Count == 0)
        {
            Sink?.Send(netId, new NoticeEvent(full.Count > 0 ? $"Das Lager ist voll: {string.Join(", ", full)}" : VillageRules.TextNothingToStore, true));
            return;
        }
        SyncInventory(netId, p);
        SyncVillage(team, keys.ToArray());
        Sink?.Send(netId, new NoticeEvent("Eingelagert: " + string.Join(", ", moved.Select(m => $"{ItemDatabase.Amount(m.Item, m.Count)}"))
            + (full.Count > 0 ? $" – Lager voll: {string.Join(", ", full.Distinct())}" : ""), false));
    }

    /// <summary>
    /// 0.32: puts one inventory slot into the stockpile (Shift+click: the whole stack, count 0; Ctrl+click: one
    /// item), as far as the storage capacity allows. Resources, food, seeds and unused tools; worn tools stay.
    /// </summary>
    void DepositSlot(int netId, Player p, int team, int slot, int count)
    {
        var s = p.Inventory[slot];
        var def = ItemDatabase.Get(s.Item);
        bool tool = def != null && def.IsTool && s.Wear == 0;
        if (s.IsEmpty || def == null || !(VillageRules.CanDeposit(s.Item) || tool))
        {
            Sink?.Send(netId, new NoticeEvent(s.IsEmpty ? VillageRules.TextNothingToStore : VillageRules.TextCannotStore, true));
            return;
        }
        int want = count > 0 ? Math.Min(count, s.Count) : s.Count;
        int free = FreeOfKey(team, s.Item);
        int n = free == int.MaxValue ? want : Math.Min(want, free);
        if (n <= 0)
        {
            Sink?.Send(netId, new NoticeEvent($"Das Lager ist voll: {VillageRules.NameOf(s.Item)}", true));
            return;
        }
        int removed = p.Inventory.RemoveFromSlot(slot, n);
        if (removed <= 0) return;
        Village.Add(team, s.Item, removed);
        SyncInventory(netId, p);
        SyncVillage(team, s.Item);
        Sink?.Send(netId, new NoticeEvent($"Eingelagert: {ItemDatabase.Amount(s.Item, removed)}"
            + (removed < want ? $" – Lager voll: {VillageRules.NameOf(s.Item)}" : ""), false));
    }

    void Train(int netId, Player p, TrainUnitCommand c)
    {
        var b = VillageBuildingInReach(netId, p, c.BuildingId, out var def);
        if (b == null || c.Count == 0) return;
        if (!VillageRules.Trains(def))
        {
            Sink?.Send(netId, new NoticeEvent(VillageRules.TextNotVillage, true));
            return;
        }
        int team = VillageRules.TeamOf(b);
        var t = b.Training ??= new TrainingState();
        var cost = def.TrainCost ?? new List<BuildCost>();
        if (c.Count < 0)
        {
            int m = Math.Min(-c.Count, t.Queued);
            if (m <= 0) return;
            t.Queued -= m;
            if (t.Queued == 0)
            {
                t.Progress = 0;
                t.Status = "";
            }
            var back = new List<string>();
            RefundCost(b, team, cost, m, back); // 0.15: never above the capacity; 0.39: the rest as a pile
            SyncVillage(team, back.ToArray());
            BroadcastBuilding(b, netId);
            return;
        }
        int n = Math.Min(c.Count, VillageRules.MaxQueue - t.Queued);
        if (n <= 0)
        {
            Sink?.Send(netId, new NoticeEvent(VillageRules.TextQueueFull, true));
            return;
        }
        int room = PopulationCap(team) - WorkerCount(team) - VillageRules.Queued(Buildings.All, team);
        n = Math.Min(n, room);
        if (n <= 0)
        {
            Sink?.Send(netId, new NoticeEvent(VillageRules.TextNoRoom, true));
            return;
        }
        n = Math.Max(1, PayRules.Times(cost, PayFrom(team, p), n)); // 0.39: stockpile first, then the backpack
        if (!TryPay(netId, p, team, cost.Select(k => new BuildCost { Item = k.Item, Amount = k.Amount * n }), out _, out string missing))
        {
            Sink?.Send(netId, new NoticeEvent(missing, true));
            return;
        }
        t.Queued += n;
        BroadcastBuilding(b, netId);
    }

    void HeroBuild(int netId, Player p, long id)
    {
        var b = Buildings?.Get(id);
        if (b == null)
        {
            Sink?.Send(netId, new BuildingRemovedEvent(id, 0));
            return;
        }
        if (b.Construction == null && !DefenseRules.NeedsRepair(b) && !UpgradeRunning(b) && !DemolishRules.Running(b)) return; // finished meanwhile (0.14: or repaired, 0.15: or upgraded, 0.34: torn down)
        if (p.Swimming || b.GetFootprint().DistanceTo(p.X, p.Z) > HeroBuildReach + ReachSlack)
        {
            Sink?.Send(netId, new NoticeEvent(TextTooFar, true));
            return;
        }
        if (SiteRules.Waits(b))
        {
            Sink?.Send(netId, new NoticeEvent(string.Format(SiteRules.TextWaitsForClearing, SiteRules.ClearText(b)), true)); // 0.49
            return;
        }
        double now = Changes.Now;
        if (_heroBuildAt.TryGetValue(netId, out double last) && now >= last && now - last < VillageRules.HeroCycle * MinStrikeInterval) return;
        _heroBuildAt[netId] = now;
        double work = VillageRules.HeroWorkPerCycle * HeroWorkFactor(netId); // 0.16: "Arbeitstempo" (GameAuthority.HeroSkills.cs)
        var bdef = BuildingDatabase.Get(b.Def);
        int strikeXp = SkillRules.BuildStrikeXp(bdef, b.Construction != null && !DemolishRules.Running(b)); // 0.42: fences and walls give little
        if (strikeXp > 0) GainXp(netId, strikeXp);
        if (DemolishRules.Running(b)) // 0.34: the hero tears it down (GameAuthority.Demolish.cs)
        {
            AddDemolishWork(b, work, hero: netId);
            return;
        }
        if (b.Construction == null && !DefenseRules.NeedsRepair(b)) // 0.15: the hero builds on an upgrade (GameAuthority.Upgrades.cs)
        {
            ReleaseUpgrade(b); // 0.40: it does not wait for its turn any more
            HeroSupplyUpgrade(netId, p, b); // 0.36: reserved materials; the hero's own ones count (GameAuthority.Economy36.cs)
            string kind = b.UpgradeKind;
            if (AddUpgradeWork(b, work))
                Sink?.Send(netId, new NoticeEvent(kind != null ? $"{UpgradeLines.NameOf(kind)}: {BuildingDatabase.Get(b.Def)?.Name ?? b.Def} ist jetzt Stufe {UpgradeLines.Done(b, kind)}"
                    : $"{HousingRules.NameOf(b, BuildingDatabase.Get(b.Def))} ist jetzt Stufe {UpgradeRules.Level(b)}", false));
            return;
        }
        if (b.Construction == null) // 0.14: the hero repairs a damaged building (GameAuthority.Defense.cs)
        {
            if (RepairWork(b, work, netId) > 0)
                Sink?.Send(netId, new NoticeEvent($"{BuildingDatabase.Get(b.Def)?.Name ?? b.Def} ist repariert", false));
            return;
        }
        if (AddBuildWork(id, work))
        {
            Sink?.Send(netId, new NoticeEvent($"{BuildingDatabase.Get(b.Def)?.Name ?? b.Def} ist fertig", false));
            GainXp(netId, SkillRules.BuildFinishedXp(bdef)); // 0.16; 0.42: a metre of fence or wall gives 1
        }
    }

    // ---------------------------------------------------------------- tick

    /// <summary>Training queues and the population numbers (see <see cref="Tick"/>).</summary>
    /// <summary>0.49: the buildings training somebody in this tick (was a copy of the list of all buildings).</summary>
    readonly List<Building> _trainingNow = new();

    void TickVillage(double dt)
    {
        if (Buildings == null || Village == null) return;
        TickTownDrink(dt); // 0.13: drinking at the town centre (GameAuthority.TownCentre.cs)
        TickHeroWork(dt); // 0.13: the hero works at a building (GameAuthority.HeroWork.cs)
        _trainingNow.Clear();
        foreach (var b in Buildings.All)
            if (b.Training is { Queued: > 0 }) _trainingNow.Add(b);
        foreach (var b in _trainingNow)
        {
            var t = b.Training;
            if (t == null || t.Queued <= 0 || b.Construction != null || DefenseRules.Wrecked(b)) continue; // 0.36: training pauses below 20 %
            var def = BuildingDatabase.Get(b.Def);
            if (!VillageRules.Trains(def)) continue;
            int team = VillageRules.TeamOf(b);
            if (WorkerCount(team) >= PopulationCap(team)) // 0.45: age cap and world option
            {
                if (t.Status != VillageRules.TextWaiting)
                {
                    t.Status = VillageRules.TextWaiting;
                    MarkBuildingDirty(b);
                }
                continue;
            }
            t.Status = "";
            t.Progress += dt * ModifierFactor(team, TechRules.KeyTrain); // 0.15: "worker.trainSpeed"
            if (t.Progress < Math.Max(0.1, def.TrainSeconds))
            {
                MarkBuildingDirty(b);
                continue;
            }
            t.Progress = 0;
            t.Queued--;
            t.Trained++;
            var (ex, ez) = DoorExit(b, t.Trained); // 0.39: out of the entrance, also of a turned building (GameAuthority.Entrances.cs)
            long unit = SpawnWorker(team, ex, ez);
            BroadcastBuilding(b, 0);
            UnitTrained?.Invoke(b.Id, unit);
            SyncPopulation(team, force: false);
        }
        _villageTimer += dt;
        if (_villageTimer < 0.5) return;
        _villageTimer = 0;
        foreach (int team in Village.Teams.Select(t => t.Team).Union(Buildings.All.Select(VillageRules.TeamOf)).Distinct().ToList())
            SyncPopulation(team, force: false);
    }

    // ---------------------------------------------------------------- helpers (also used by building and vitals rules)

    /// <summary>Snapshot part: stockpiles and the world's needs setting.</summary>
    void AddVillage(WorldSnapshot snapshot)
    {
        snapshot.Village = Village?.ToData() ?? new List<VillageTeamData>();
        snapshot.NeedsEnabled = NeedsEnabled;
        snapshot.NightRest = NightRestEnabled; // 0.51
    }

    /// <summary>A building placed by this rule set becomes a construction site.</summary>
    bool SiteFor(BuildingDef def) => ConstructionSites?.Invoke(def) == true && VillageRules.BuildSeconds(def) > 0f;

    /// <summary>Pays a building's cost: from the team's stockpile first, the rest from the inventory (checked before with BuildRules.CanAfford).</summary>
    /// <remarks>Returns what was taken from where; the caller tells the player (<see cref="TellPaid"/>).</remarks>
    List<PayPart> PayBuildCost(int team, BuildingDef def, Inventory inv)
    {
        if (PayRules.Plan(def.Cost, PaySource.Of(Village, team, inv)) is not { } plan) return null;
        TakePlan(0, team, inv, plan);
        return plan;
    }

    /// <summary>Shows the player what he just paid and from where ("-12 Äste aus dem Lager").</summary>
    void TellPaid(int netId, List<PayPart> parts)
    {
        if (parts?.Count > 0) Sink?.Send(netId, new CostPaidEvent(parts));
    }

    /// <summary>
    /// Tear-down: a construction site refunds its whole cost into the team's stockpile (true = refunded
    /// here, the inventory refund is skipped); paid training orders always go back to the stockpile.
    /// </summary>
    bool RefundToVillage(Building b, BuildingDef def, IReadOnlyDictionary<string, int> toPack = null)
    {
        int team = VillageRules.TeamOf(b);
        var keys = new List<string>();
        if (b.Training?.Queued > 0 && def?.TrainCost != null)
            RefundCost(b, team, def.TrainCost, b.Training.Queued, keys); // 0.15: never above the capacity; 0.39: the rest as a pile
        RefundTroops(b, team, keys); // 0.30: queued soldiers (GameAuthority.Military.cs)
        bool site = b.Construction != null;
        if (site)
            RefundCost(b, team, Without(BuildPriceRules.Refund(b, def), toPack), 1, keys); // 0.39: what was paid; 0.40: what has no room lies beside it
        if (keys.Count > 0) SyncVillage(team, keys.ToArray());
        SyncPopulation(team, force: false);
        return site;
    }

    /// <summary>Sites are not usable yet: sends "Noch im Bau" and returns true.</summary>
    bool SiteRefused(int netId, Building b)
    {
        if (b?.Construction == null) return false;
        Sink?.Send(netId, new NoticeEvent(VillageRules.TextSite, true));
        return true;
    }

    void BroadcastBuilding(Building b, int byNetId)
    {
        Buildings.Upsert(b);
        Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), byNetId));
    }

    /// <summary>Broadcasts the new counts of the given stockpile keys of a team.</summary>
    void SyncVillage(int team, params string[] keys)
    {
        if (Village == null || keys == null || keys.Length == 0) return;
        if (_heldStock != null && team == _heldTeam)
        {
            _heldStock.UnionWith(keys);
            return;
        }
        var items = new Dictionary<string, int>();
        foreach (var k in VillageRules.ExpandKeys(keys).Distinct()) items[k] = Village.RawCount(team, k); // 0.15: Food = every food item + its change entry
        var (w, cap) = Village.Population(team);
        Sink?.Broadcast(new VillageEvent(team, items, w, cap) { Soldiers = Village.Soldiers(team) }); // 0.31: soldiers apart
    }

    /// <summary>0.40: while a wall line is placed, the changed stock items of its team are collected and sent as one event.</summary>
    HashSet<string> _heldStock;
    int _heldTeam;

    void ReleaseStock()
    {
        var keys = _heldStock;
        _heldStock = null;
        if (keys?.Count > 0) SyncVillage(_heldTeam, keys.ToArray());
    }

    /// <summary>Updates workers and population limit of a team; broadcasts when they changed (or always with force).</summary>
    void SyncPopulation(int team, bool force)
    {
        if (Village == null || Buildings == null) return;
        int workers = WorkerCount(team), cap = PopulationCap(team), soldiers = SoldierCount(team);
        var (w0, c0) = Village.Population(team);
        if (!force && w0 == workers && c0 == cap && Village.Soldiers(team) == soldiers) return;
        Village.SetPopulation(team, workers, cap);
        Village.SetSoldiers(team, soldiers); // 0.31: the top bar shows workers and soldiers apart
        Sink?.Broadcast(new VillageEvent(team, null, workers, cap) { Soldiers = soldiers });
    }
}
