using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.39 materials (agent D): tour step and MP group "materials39". Soldiers and upgrades are paid from the stockpile, the
// rest from the player's backpack (never the equipped weapon), the windows say the same and name the places; builders
// sent by hand with full hands bring their load away first (store near / pile beside the site) and then build.
public partial class Main
{
    async Task TourMaterials39(string dir)
    {
        var p = _world?.Player;
        var store = _session?.Buildings;
        var inv = _session?.Inventory;
        var tc = store?.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == VillageRules.DefaultTeam);
        if (p == null || inv == null || _authority == null || tc == null)
        {
            GD.Print("[auto] materials39: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        const string stone = "item.stone", bow = GearRules.Bow;
        var village = _session.Village;
        var placed = new List<Building>();
        var spawned = new List<long>();
        var window = GetWindow();
        var size0 = window.Size;
        var prios0 = JobRules.Keys.ToDictionary(k => k, k => JobRules.Priority(village.JobsOf(team), JobRules.Parse(k).Value));
        var parked = new Dictionary<string, int>();
        var bag0 = inv.ToData();
        var gear0 = inv.Gear(GearRules.Weapon);
        var deposit0 = _authority.DepositOverride; // the workers step leaves its own hook set
        var unloads = new List<string>();
        void OnUnload(Unit u, string item, int n, string where) { if (spawned.Contains(u.Id)) unloads.Add($"{n} {where}"); }
        void Give(string item, int n) => _session.Actions.Send(new DebugHeroItemsCommand(item, n));
        void Stock(string item, int n)
        {
            int have = village.Count(team, item);
            parked.TryAdd(item, have);
            if (have > n) village.Take(team, item, have - n);
            else if (have < n) village.Add(team, item, n - have);
        }
        Building Put(string def, int x, int z, float? construction = null)
        {
            var b = new Building { Def = def, X = x, Z = z, Owner = Gnomeworks.Core.GameSettings.Current.PlayerId, Team = team, Construction = construction };
            if (BuildingDatabase.Get(def)?.StorageSlots > 0) b.Storage = new List<SlotData>();
            b = store.Add(b);
            _authority.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
            placed.Add(b);
            return b;
        }
        var packs = new List<string>();
        void OnPack(int net, string item, int n) => packs.Add($"{n} {item}");
        _authority.BuilderUnloaded += OnUnload;
        _authority.PaidFromBackpack += OnPack;
        try
        {
            _hud.Build.Close();
            _hud.Storage.Close();
            VillageWindow.Find(_hud)?.Close();
            TroopWindow.Find(_hud)?.Close();
            _world.Units?.Select(null);
            _world.Rig.SetFreeMode(false);
            _authority.DepositOverride = null;
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            _authority.ClearEnemies(); // 0.49: nobody hunts the two builders
            var tf = tc.GetFootprint();
            var house = BuildingDatabase.Get("building.house");
            var open = OpenGround(BuildingDatabase.Get(MilitaryRules.ArcheryRange), tf.CenterX + 14, tf.CenterZ + 14, half: 12, maxR: 100, noUnits: true);
            double ox = open?.X ?? tf.CenterX + 20, oz = open?.Z ?? tf.CenterZ + 20;
            _world.TeleportPlayer(ox, oz);
            _world.Rig.SnapToTarget();
            await Wait(0.6);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            int cx = (int)Math.Floor(ox), cz = (int)Math.Floor(oz);
            inv.LoadData(new List<SlotData>()); // room and known numbers; given back at the end
            inv.SetGear(GearRules.Weapon, new ItemStack(bow, 1));

            // 1) An archer: no bow in the store, the equipped one does not count, one in the backpack pays.
            foreach (var t in TechDatabase.All.Where(t => t.Unlocks.Contains(MilitaryRules.Archer))) _session.Actions.Send(new DebugTechCommand(t.Id));
            var archer = MilitaryRules.Get(MilitaryRules.Archer);
            foreach (var c in archer.Cost) Stock(c.Item, c.Item == bow ? 0 : c.Item == VillageRules.Food ? village.Count(team, c.Item) + c.Amount * 2 : c.Amount * 2);
            _session.Actions.Send(new DebugTroopsCommand("room", null, cx - 30, cz + 26, 2));
            var known = store.All.Select(b => b.Id).ToHashSet();
            var range = Put(MilitaryRules.ArcheryRange, cx + 2, cz - 8);
            await Frames(3);
            foreach (var b in store.All.Where(b => b.Def == house.Id && !known.Contains(b.Id))) placed.Add(b);
            var tw = TroopWindow.OpenFor(_hud, _session, range.Id);
            await Wait(0.6);
            string tip0 = UiTables.Strip(tw.TrainTooltip(MilitaryRules.Archer));
            bool off0 = tw.TrainDisabled(MilitaryRules.Archer);
            await Shot(dir, "materials39_bow_missing");
            Give(bow, 1);
            bool on = await WaitFor(() => !tw.TrainDisabled(MilitaryRules.Archer), 5);
            string tip1 = UiTables.Strip(tw.TrainTooltip(MilitaryRules.Archer));
            await Shot(dir, "materials39_bow_backpack");
            _session.Actions.Send(new TrainTroopsCommand(range.Id, MilitaryRules.Archer, 1));
            bool queued = await WaitFor(() => (store.Get(range.Id)?.Troops?.Queue.Count ?? 0) == 1, 5);
            bool paid = inv.Count(bow) == 0 && inv.Gear(GearRules.Weapon).Item == bow;
            _session.Actions.Send(new TrainTroopsCommand(range.Id, MilitaryRules.Archer, -1));
            bool refunded = await WaitFor(() => village.Count(team, bow) == 1, 5);
            tw.Close();
            bool named = tip0.Contains("Es fehlt: 1 Bogen (0 im Lager, 0 im Inventar)");
            GD.Print($"[auto] materials39: archer without a bow disabled {off0} '{tip0.Replace("\n", " | ")}', with one in the backpack enabled {on} '{tip1.Replace("\n", " | ")}', queued {queued}, paid by the backpack (equipped bow kept) {paid}, cancel refunds to the store {refunded} ok={off0 && named && on && queued && paid && refunded}");

            // 2) Upgrade of a sawmill: part from the store, the rest handed over by the player.
            var saw = Put(SawmillRules.Sawmill, cx - 8, cz - 8);
            var cost = UpgradeRules.Cost(BuildingDatabase.Get(saw.Def), 2);
            int need = cost.First(c => c.Item == stone).Amount;
            foreach (var c in cost) Stock(c.Item, c.Item == stone ? 3 : c.Amount);
            await Frames(2);
            var uw = UpgradeWindow.OpenFor(_hud, _session, saw.Id);
            uw.NoReachLimit = () => true;
            await Wait(0.5);
            string text0 = uw.Section.DetailText;
            bool upOff = uw.Section.UpgradeButton.Disabled;
            await Shot(dir, "materials39_upgrade_missing");
            Give(stone, need);
            bool upOn = await WaitFor(() => !uw.Section.UpgradeButton.Disabled, 5);
            window.Size = new Vector2I(1280, 720);
            await Wait(0.4);
            await Shot(dir, "materials39_upgrade_backpack_720p");
            window.Size = size0;
            await Wait(0.3);
            packs.Clear();
            uw.Section.UpgradeButton.EmitSignal(BaseButton.SignalName.Pressed);
            bool upStarted = await WaitFor(() => store.Get(saw.Id)?.Upgrade != null, 5);
            p.ClearTarget();
            var m = store.Get(saw.Id);
            bool split = packs.SequenceEqual(new[] { $"{need - 3} {stone}" }) && (m?.UpgradeMissing?.GetValueOrDefault(stone) ?? 0) <= 3;
            await Wait(0.4); // (the hero walks there and may hand over the rest too)
            string running = uw.Section.DetailText;
            uw.Close();
            bool place = text0.Contains($"Es fehlt: {need - 3} ") && text0.Contains("(3 im Lager, 0 im Inventar)");
            GD.Print($"[auto] materials39: sawmill upgrade disabled {upOff} '{text0.Replace("\n", " | ")}', enabled with the backpack {upOn}, started {upStarted}, only the store's part is carried {split} '{running.Replace("\n", " | ")}' ok={upOff && place && upOn && upStarted && split}");
            _session.Actions.Send(new UpgradeBuildingCommand(saw.Id, Cancel: true));
            await Frames(3);

            // 3) Builders with full hands: the store is near; then the store is full (pile beside the site).
            Put(VillageRules.Storehouse, cx - 5, cz + 10); // the town centre may be far in the full tour
            Stock(stone, 0);
            var site1 = Put(house.Id, cx - 6, cz + 3, 0f);
            var w1 = Loaded(spawned, cx - 1, cz + 3, stone, 10);
            _session.Actions.Send(new UnitOrderCommand(new List<long> { w1.Id }, UnitOrder.Build, 0, 0, null, site1.Id));
            string status = "";
            bool brought = await WaitFor(() => { if (w1.Delivering) status = UnitRules.StatusText(w1); return w1.CarryCount == 0; }, 90);
            string way1 = string.Join(", ", unloads);
            bool built1 = await WaitFor(() => store.Get(site1.Id) is { Construction: null }, 120);
            Stock(stone, _authority.StorageCapacity(team, stone));
            unloads.Clear();
            var site2 = Put(house.Id, cx + 4, cz + 3, 0f);
            var w2 = Loaded(spawned, cx + 1, cz + 3, stone, 10);
            _session.Actions.Send(new UnitOrderCommand(new List<long> { w2.Id }, UnitOrder.Build, 0, 0, null, site2.Id));
            bool put = await WaitFor(() => w2.CarryCount == 0, 60);
            string way2 = string.Join(", ", unloads);
            var f2 = site2.GetFootprint();
            var pile = _session.Piles.All.Where(x => x.Items.Any(i => i.Item == stone && i.Count >= 10)).OrderBy(x => f2.DistanceTo(x.X, x.Z)).FirstOrDefault();
            double gap = pile == null ? -1 : f2.DistanceTo(pile.X, pile.Z);
            bool door = pile != null && EntranceRules.CellsOf(site2, house).Any(c => pile.X > c.X && pile.X < c.X + 1 && pile.Z > c.Z && pile.Z < c.Z + 1);
            _hud.Storage.Close(); // the hero at the sawmill opened it
            _world.TeleportPlayer(f2.CenterX, f2.Z1 + 3);
            _world.Rig.SnapToTarget();
            await Wait(1.0);
            await Shot(dir, "materials39_pile_beside_site");
            bool built2 = await WaitFor(() => store.Get(site2.Id) is { Construction: null }, 120);
            if (pile != null && _session.Piles.Remove(pile.Id)) _authority.Sink?.Broadcast(new PileRemovedEvent(pile.Id));
            GD.Print(Inv($"[auto] materials39: builder with 10 stone near the store: away {brought} ({way1}; '{status}'{(brought ? "" : $"; {(_authority.Units.Get(w1.Id) == w1 ? "" : "gone from the world, ")}{w1.Order} site {w1.Target}/{site1.Id} auto {w1.Auto} {w1.Activity} at {w1.X - cx:0.0}, {w1.Z - cz:0.0} '{w1.WaitReason}'")}), built {built1}; store full: away {put} ({way2}), pile {gap:0.0} m beside the site, on the entrance {door}, built {built2} ok={brought && way1 == "10 store" && built1 && put && way2 == "10 pile" && gap > 0.3 && gap < 4 && !door && built2}"));
        }
        finally
        {
            _authority.BuilderUnloaded -= OnUnload;
            _authority.PaidFromBackpack -= OnPack;
            _authority.DepositOverride = deposit0;
            window.Size = size0;
            TroopWindow.Find(_hud)?.Close();
            UpgradeWindow.Find(_hud)?.Close();
            foreach (long id in spawned) _authority.RemoveUnit(id);
            foreach (var b in placed)
                if (store.Remove(b.Id)) _authority.Sink?.Broadcast(new BuildingRemovedEvent(b.Id, 0));
            foreach (var (item, n) in parked) if (item != VillageRules.Food) Stock(item, n);
            inv.LoadData(bag0);
            inv.SetGear(GearRules.Weapon, gear0);
            _authority.SetJobPriorities(team, prios0);
        }
    }

    /// <summary>A new worker of the local team with something in his hands.</summary>
    Unit Loaded(List<long> spawned, double x, double z, string item, int count)
    {
        var u = _authority.Units.Get(_authority.SpawnWorker(VillageRules.DefaultTeam, x, z));
        (u.Carry, u.CarryCount) = (item, count);
        spawned.Add(u.Id);
        return u;
    }

    /// <summary>MP host: what players pay out of their backpacks, and what builders do with their load, as the authority sees it.</summary>
    void MpWatchMaterials39()
    {
        if (_authority == null) return;
        _authority.PaidFromBackpack += (net, item, n) => GD.Print($"[mp] materials39-host: player #{net} paid {n} {item} from the backpack");
        _authority.BuilderUnloaded += (u, item, n, where) => GD.Print($"[mp] materials39-host: builder #{u.Id} unloaded {n} {item} {where}");
    }

    /// <summary>
    /// MP client: an archer whose bow comes out of the guest's backpack (the equipped one stays), and a worker of the guest
    /// carrying 10 stones sent to a construction site: his load goes first, then he builds.
    /// </summary>
    async Task MpMaterials39()
    {
        var p = _world.Player;
        const int team = VillageRules.DefaultTeam;
        const string stone = "item.stone", bow = GearRules.Bow;
        var inv = _session.Inventory;
        int Bows() => _session.Village.Count(team, bow);
        try
        {
            foreach (var t in TechDatabase.All.Where(t => t.Unlocks.Contains(MilitaryRules.Archer))) _session.Actions.Send(new DebugTechCommand(t.Id));
            var bdef = BuildingDatabase.Get(MilitaryRules.ArcheryRange);
            int bx = (int)Math.Floor(p.WorldX) + 2, bz = (int)Math.Floor(p.WorldZ) - bdef.SizeZ / 2;
            if (FreeCell(bdef, bx, bz) is { } cell) (bx, bz) = (cell.X, cell.Z);
            _session.Actions.Send(new DebugTroopsCommand("building", bdef.Id, bx, bz));
            int n = Bows() + 1; // the stockpile's bows (other steps) go first, the last one is the guest's
            foreach (var c in MilitaryRules.Get(MilitaryRules.Archer).Cost.Where(c => c.Item != bow)) _session.Actions.Send(new DebugGrantCommand(c.Item, c.Amount * n));
            _session.Actions.Send(new DebugTroopsCommand("room", null, bx - 30, bz + 24, n));
            _session.Actions.Send(new DebugHeroItemsCommand(bow, 2));
            Building range = null;
            await WaitFor(() => !InGame || inv.CountWithGear(bow) >= 2 && (range = _session.Buildings.All.FirstOrDefault(b => b.Def == bdef.Id && b.X == bx && b.Z == bz)) != null, 10);
            if (!InGame) return;
            int slot = Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => inv[i].Item == bow, -1);
            if (slot >= 0 && inv.Gear(GearRules.Weapon).Item != bow) _session.Actions.Send(new EquipCommand(slot));
            await WaitFor(() => !InGame || inv.Gear(GearRules.Weapon).Item == bow, 5);
            await Wait(0.5);
            int mine = inv.Count(bow);
            if (range != null) _session.Actions.Send(new TrainTroopsCommand(range.Id, MilitaryRules.Archer, n));
            bool queued = await WaitFor(() => !InGame || (_session.Buildings.Get(range?.Id ?? 0)?.Troops?.Queue.Count ?? 0) == n, 8);
            bool paid = await WaitFor(() => !InGame || inv.Count(bow) == mine - 1, 5);
            if (!InGame) return;
            GD.Print($"[mp] materials39: archer at #{range?.Id} queued {queued} ({n}), backpack bows {mine} -> {inv.Count(bow)}, equipped {inv.Gear(GearRules.Weapon).Item} ok={queued && paid && inv.Gear(GearRules.Weapon).Item == bow}");
            if (range != null) _session.Actions.Send(new TrainTroopsCommand(range.Id, MilitaryRules.Archer, -n));

            // The worker picks up a pile the guest dropped, then the guest sends him to a site.
            var house = BuildingDatabase.Get("building.house");
            foreach (var c in house.Cost) _session.Actions.Send(new DebugHeroItemsCommand(c.Item, c.Amount));
            _session.Actions.Send(new DebugHeroItemsCommand(stone, 10));
            await WaitFor(() => !InGame || inv.Count(stone) >= 10 && BuildRules.CanAfford(house, inv), 8);
            // Like MpPlace, but on any side of the guest: after other groups the ground beside her is often built over.
            Building site = null;
            string problem = "no free spot";
            int hx = (int)Math.Floor(p.WorldX), hz = (int)Math.Floor(p.WorldZ);
            foreach (var (dx, dz) in new[] { (2, -2), (-6, -2), (-2, 2), (-2, -6), (4, 4), (-8, 4), (4, -8), (-8, -8) })
            {
                if (!InGame || site != null) break;
                if (FreeCell(house, hx + dx, hz + dz) is not { } at) continue;
                _hud.Build.Select(house.Id);
                problem = _hud.Build.PlaceAt(at.X, at.Z) ?? "refused by the server";
                await WaitFor(() => !InGame || (site = _session.Buildings.All.FirstOrDefault(b => b.Def == house.Id && b.X == at.X && b.Z == at.Z)) != null, 5);
                _hud.Build.SetMode(BuildMenu.Mode.None);
            }
            _hud.Build.Close();
            if (!InGame) return;
            if (inv.Count(stone) < 10) _session.Actions.Send(new DebugHeroItemsCommand(stone, 10));
            await WaitFor(() => !InGame || inv.Count(stone) >= 10, 5);
            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            var piles = _session.Piles.All.Select(x => x.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnWorkersCommand(1, p.WorldX + 1.5, p.WorldZ + 0.5));
            _session.Actions.Send(new DropSlotCommand(Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => inv[i].Item == stone, 0), p.WorldX + 1, p.WorldZ + 1));
            Unit w = null;
            ItemPile pile = null;
            await WaitFor(() => !InGame || (w = _session.Units.All.FirstOrDefault(u => !known.Contains(u.Id) && u.Kind == UnitRules.Worker)) != null
                && (pile = _session.Piles.All.FirstOrDefault(x => !piles.Contains(x.Id) && x.Items.Any(i => i.Item == stone))) != null, 8);
            if (!InGame) return;
            if (w == null || pile == null || site == null)
            {
                GD.Print($"[mp] materials39: builder: worker {w != null}, pile {pile != null}, site {site != null} ({problem}) ok=False");
                return;
            }
            _session.Actions.Send(new UnitOrderCommand(new List<long> { w.Id }, UnitOrder.Haul, pile.X, pile.Z, null, pile.Id));
            Unit W() => _session.Units.Get(w.Id);
            bool loaded = await WaitFor(() => !InGame || W()?.Carry == stone, 15);
            int load = W()?.CarryCount ?? 0;
            _session.Actions.Send(new UnitOrderCommand(new List<long> { w.Id }, UnitOrder.Build, 0, 0, null, site.Id));
            bool ordered = await WaitFor(() => !InGame || W()?.Order == UnitOrder.Build, 5);
            bool empty = await WaitFor(() => !InGame || W() is { CarryCount: 0 }, 60);
            bool still = W()?.Order == UnitOrder.Build || _session.Buildings.Get(site.Id) is { Construction: null };
            bool built = await WaitFor(() => !InGame || _session.Buildings.Get(site.Id) is { Construction: null }, 90);
            if (!InGame) return;
            GD.Print($"[mp] materials39: builder #{w.Id} carried {load} stone {loaded}, sent to site #{site.Id} {ordered}, load away {empty}, kept his order {still}, built {built} ok={loaded && load > 0 && ordered && empty && still && built}");
        }
        catch (Exception e)
        {
            GD.Print($"[mp] materials39: failed {e.Message} ok=False");
        }
    }
}
