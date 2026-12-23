using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.39 (agent C): units use the entrance side of every building, turned with it (spots, training, storing, sleeping,
/// shelter), a blocked or fenced-in entrance never holds anybody up, many workers at one store do not jam; the
/// Werkzeugmacher works like the Waffenschmiede, on demand.
/// </summary>
public static class Entrances39Tests
{
    const int Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood", Stone = "item.stone", Axe = "item.stone_axe", WoodAxe = "item.wood_axe";

    public static void Register(Action<string, Action> add)
    {
        add("0.39: entrance spots lie in front of the turned front side; every building units use has an entrance, the towers a door without the placement rule", Rules);
        add("0.39: trained workers and soldiers come out at the entrance side at every rotation", Training);
        add("0.39: workers store, fetch, sleep and shelter at the entrance side at every rotation", Using);
        add("0.39: a covered entrance uses the next free side, a fenced-in one any side: nobody gets stuck", Blocked);
        add("0.39: 80 workers with a load at one turned Lager all hand in at its front side without a jam", Crowd);
        add("0.39: a unit taken out of a building (Rausholen) stands at the entrance", KickOut);
        add("0.39: a tower in a wall keeps the nearest side, a free-standing one its ladder", Towers);
        add("0.39: the toolmaker fetches material, makes an ordered axe inside, carries it to the store and then takes other work", Toolmaker);
        add("0.39: without a toolmaker at work the worker still makes his tool himself; with everyone equipped the workshop asks for nobody", ToolmakerIdle);
        add("0.39: a switched-off tool is not made; a world from before 0.39 (no storage in the workshop) works", ToolmakerToggles);
    }

    sealed class Sink : IEventSink
    {
        public void Send(int netId, GameEvent e) { }
        public void Broadcast(GameEvent e) { }
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static GameAuthority New()
    {
        Program.LoadRealData();
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = new Sink(), GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false, AllowDebugCommands = true,
        };
        a.Village = new VillageStore();
        Jobs(a);
        a.AddPlayer(1, new Inventory(24), 60, 60); // a hero near: full simulation (far units walk straight through everything)
        return a;
    }

    static void Jobs(GameAuthority a, int build = 0) =>
        a.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = build, ["transport"] = 0, ["craft"] = build }); // 0.43: workshops are "Handwerk"

    static Building Add(GameAuthority a, string def, int x, int z, int rotation = 0) =>
        a.Buildings.Add(new Building { Def = def, X = x, Z = z, Rotation = rotation, Team = Team });

    static double Run(GameAuthority a, double seconds, Func<bool> until = null, Action each = null, double step = 0.1)
    {
        double t = 0;
        for (; t < seconds; t += step)
        {
            each?.Invoke();
            a.Changes.Now += step;
            a.Tick(step);
            if (until != null && until()) return t;
        }
        return t;
    }

    static bool Front(Building b, double x, double z, double depth = 2.4) => EntranceRules.InFront(b.GetFootprint(), b.Rotation, x, z, depth);
    static bool Front(Building b, Unit u, double depth = 2.4) => Front(b, u.X, u.Z, depth);

    static Unit Carrier(GameAuthority a, double x, double z, int n = 10)
    {
        var u = a.Units.Get(a.SpawnWorker(Team, x, z));
        (u.Order, u.Carry, u.CarryCount, u.Want, u.Delivering) = (UnitOrder.Carry, Wood, n, Wood, true);
        return u;
    }

    static void Rules()
    {
        New();
        foreach (var def in BuildingDatabase.All)
            for (int r = 0; r < 4; r++)
            {
                if (!EntranceRules.HasDoor(def)) continue;
                var f = Footprint.Of(def, 10, 20, r);
                var (dx, dz) = MineRules.Front(r);
                foreach (bool wide in new[] { false, true })
                {
                    var spots = EntranceRules.Spots(f, r, wide);
                    Assert.True(spots.Count >= 2 && spots.Distinct().Count() == spots.Count, $"{def.Id} r{r}: {spots.Count} spots");
                    foreach (var (x, z) in spots)
                    {
                        Assert.True(f.DistanceTo(x, z) is >= 0.65 and <= UnitRules.BuildingReach, $"{def.Id} r{r}: beside the footprint ({f.DistanceTo(x, z):0.00})");
                        Assert.True(EntranceRules.InFront(f, r, x, z, 1.5), $"{def.Id} r{r}: in front");
                        Assert.True((x - f.CenterX) * dx + (z - f.CenterZ) * dz > 0, $"{def.Id} r{r}: on the front side");
                    }
                }
                var cell = EntranceRules.Cells(f, r)[0];
                var first = EntranceRules.Spots(f, r, false)[0];
                Assert.True(Math.Abs(first.X - cell.X - 0.5) <= 1 && Math.Abs(first.Z - cell.Z - 0.5) <= 1, $"{def.Id} r{r}: the first spot is on the entrance cells of the preview");
                for (long id = 1; id < 60; id++)
                {
                    var s = EntranceRules.ShelterSpot(f, r, id);
                    double d = f.DistanceTo(s.X, s.Z);
                    Assert.True((s.X - f.CenterX) * dx + (s.Z - f.CenterZ) * dz > 0 && d > 0.3 && d <= CombatRules.ShelterRadius, $"{def.Id} r{r} id {id}: shelter in front ({d:0.0} m)");
                }
            }
        foreach (var id in new[] { "building.town_center", "building.house", "building.storehouse", "building.school", "building.barracks", "building.archery_range", "building.stable",
                     "building.war_academy", "building.laboratory", "building.toolmaker", "building.weapon_smith", "building.sawmill", "building.mill", "building.steam_engine", "building.portal",
                     "building.fisher", "building.hunter", "building.gatherer", "building.forester", "building.woodcutter_hut", "building.mine", "building.well", "building.coop" })
            Assert.True(EntranceRules.HasEntrance(BuildingDatabase.Get(id)), $"{id} has an entrance");
        foreach (var id in new[] { "building.field", "building.pasture", "building.palisade", "building.gate", "building.platform", "building.stairs", "building.path", "building.chest", "building.deco_bench" })
            Assert.False(EntranceRules.HasDoor(BuildingDatabase.Get(id)), $"{id} has none");
        foreach (var id in new[] { DefenseRules.Watchtower, DefenseRules.StoneTower })
            Assert.True(EntranceRules.HasDoor(BuildingDatabase.Get(id)) && !EntranceRules.HasEntrance(BuildingDatabase.Get(id)), $"{id}: a door, but no placement rule (it stands in walls)");
        // Every building a worker is employed at, sleeps in or that trains has one, except walk-over land and towers.
        foreach (var def in BuildingDatabase.All.Where(d => d.StepHeight <= 0 && d.Defense == null && (d.WorkerSlots > 0 || d.Population > 0 || d.DropOff || MilitaryRules.TrainsTroops(d))))
            Assert.True(EntranceRules.HasEntrance(def), def.Id);
    }

    static void Training()
    {
        for (int r = 0; r < 4; r++)
        {
            var a = New();
            var tc = Add(a, VillageRules.TownCenter, 0, 0, r);
            for (int i = 0; i < 4; i++) Add(a, VillageRules.House, -20 + i * 6, 30);
            tc.Training = new TrainingState { Queued = 5 };
            int k = 0;
            var troops = new List<Building>();
            foreach (var (def, kind) in new[] { (MilitaryRules.ArcheryRange, MilitaryRules.Archer), (MilitaryRules.Barracks, MilitaryRules.Spearman), (MilitaryRules.Stable, MilitaryRules.Cavalry) })
            {
                var b = Add(a, def, 30, -20 + 14 * k++, r);
                b.Troops = new TroopQueue { Queue = new List<string> { kind, kind } };
                troops.Add(b);
            }
            var seen = new List<(long B, double X, double Z)>();
            a.TroopTrained += (b, u) => seen.Add((b.Id, u.X, u.Z));
            var spots = new List<(double X, double Z)>();
            a.UnitTrained += (b, id) => { var u = a.Units.Get(id); spots.Add((u.X, u.Z)); };
            Run(a, 120, () => spots.Count >= 5);
            Assert.True(spots.Count == 5 && spots.All(s => Front(tc, s.X, s.Z, 1.5)), $"town centre r{r}: {string.Join(" ", spots.Select(s => $"{s.X:0.0},{s.Z:0.0}"))}");
            Assert.True(spots.Distinct().Count() == 5, "not on top of each other");
            Run(a, 200, () => seen.Count >= 6);
            foreach (var b in troops)
                Assert.True(seen.Count(s => s.B == b.Id) == 2 && seen.Where(s => s.B == b.Id).All(s => Front(b, s.X, s.Z, 1.5)), $"{b.Def} r{r}: {string.Join(" ", seen.Select(s => $"#{s.B} {s.X:0.0},{s.Z:0.0}"))}");
        }
    }

    static void Using()
    {
        for (int r = 0; r < 4; r++)
        {
            var a = New();
            var store = Add(a, VillageRules.Storehouse, 0, 0, r);
            var house = Add(a, VillageRules.House, 20, 0, r);
            var at = new List<(double X, double Z)>();
            a.UnitDeposited += (u, item, n, ok) => at.Add((u.X, u.Z));
            // From all four directions: round to the front.
            foreach (var (x, z) in new[] { (-9.0, 2.0), (13.0, 2.0), (2.0, -9.0), (2.0, 13.0) }) Carrier(a, x, z);
            Run(a, 60, () => at.Count >= 4);
            Assert.True(at.Count == 4 && at.All(p => Front(store, p.X, p.Z)), $"store r{r}: {string.Join(" ", at.Select(p => $"{p.X:0.0},{p.Z:0.0}"))}");
            Assert.Equal(40, a.Village.Count(Team, Wood), "all stored");
            // Fetching from the stockpile and bringing into a workplace.
            var mill = Add(a, FoodRules.Mill, 0, 20, r);
            a.Village.Add(Team, FoodRules.Grain, 24);
            var c = a.Units.Get(a.SpawnWorker(Team, -9, 8));
            (c.Order, c.Target, c.Want) = (UnitOrder.Carry, mill.Id, FoodRules.Grain);
            bool took = false, frontTook = false, put = false, frontPut = false;
            Run(a, 90, () =>
            {
                if (!took && c.CarryCount > 0) (took, frontTook) = (true, Front(store, c));
                if (!put && GameAuthority.StoredCount(mill, FoodRules.Grain) > 0) (put, frontPut) = (true, Front(mill, c));
                return put;
            });
            Assert.True(took && frontTook && put && frontPut, $"carrier r{r}: took {took} at the front {frontTook}, brought {put} at the front {frontPut}");
            // Sleeping in the house.
            a.Clock = new WorldClock(1, 24 + 23, 24);
            var s = a.Units.Get(a.SpawnWorker(Team, 22, r == 0 ? 8 : -8));
            s.Order = UnitOrder.Work; // keeps the board away
            s.Target = mill.Id;
            Assert.True(a.GoHome(s), "a free bed");
            Run(a, 60, () => s.Activity == UnitActivity.Inside);
            Assert.True(s.Activity == UnitActivity.Inside && s.Home == house.Id && Front(house, s), $"house r{r}: asleep, went in at {s.X:0.0},{s.Z:0.0}");
            // Shelter: the alarm.
            var tc = Add(a, VillageRules.TownCenter, -30, 0, r);
            var w = a.Units.Get(a.SpawnWorker(Team, -27, r == 0 ? 14 : -10));
            a.Alarm(Team, true);
            Run(a, 60, () => w.Activity == UnitActivity.Idle && w.Order == UnitOrder.Flee && tc.GetFootprint().DistanceTo(w.X, w.Z) <= CombatRules.ShelterRadius);
            Run(a, 2);
            var (dx, dz) = MineRules.Front(r);
            var f = tc.GetFootprint();
            Assert.True(w.Activity == UnitActivity.Idle && (w.X - f.CenterX) * dx + (w.Z - f.CenterZ) * dz > 0, $"alarm r{r}: shelters in front at {w.X:0.0},{w.Z:0.0}");
        }
    }

    static void Blocked()
    {
        // a) An old world: a house stands right on the entrance side of the store: the next free side is used.
        var a = New();
        var store = Add(a, VillageRules.Storehouse, 0, 0);
        Add(a, VillageRules.House, 0, -4);
        var f = store.GetFootprint();
        var u = Carrier(a, 2, 10);
        Run(a, 60, () => u.CarryCount == 0);
        Assert.True(u.CarryCount == 0 && a.SideDoorUses == 0, $"stored although the entrance is covered ({u.X:0.0},{u.Z:0.0})");
        Assert.True(EntranceRules.InFront(f, 1, u.X, u.Z, 2.4) || EntranceRules.InFront(f, 3, u.X, u.Z, 2.4), $"at a side next to it: {u.X:0.0},{u.Z:0.0}");
        var tc = Add(a, VillageRules.TownCenter, 30, 0);
        Add(a, VillageRules.House, 30, -4);
        Add(a, VillageRules.House, 34, -4);
        tc.Training = new TrainingState { Queued = 1 };
        long trained = 0;
        a.UnitTrained += (b, id) => trained = id;
        Run(a, 60, () => trained != 0);
        var t = a.Units.Get(trained);
        Assert.True(t != null && a.Buildings.All.All(b => b.GetFootprint().DistanceTo(t.X, t.Z) > 0.2), "a trained worker stands in the open");
        // b) All four sides covered: the old rule, no exception.
        a = New();
        store = Add(a, VillageRules.Storehouse, 0, 0);
        foreach (var (x, z) in new[] { (0, -4), (0, 4), (-4, 0), (4, 0) }) Add(a, VillageRules.House, x, z);
        u = Carrier(a, 12, 2);
        Run(a, 30);
        Assert.True(double.IsFinite(u.X), "walled in on all sides: no crash");
        // c) The front is free but fenced in: the first two workers find the side themselves, then everybody uses any side.
        a = New();
        store = Add(a, VillageRules.Storehouse, 0, 0);
        for (int x = -1; x <= 4; x++) Add(a, DefenseRules.Palisade, x, -4);
        for (int z = -3; z <= 0; z++)
        {
            Add(a, DefenseRules.Palisade, -1, z);
            Add(a, DefenseRules.Palisade, 4, z);
        }
        var all = new List<Unit>();
        for (int i = 0; i < 4; i++) all.Add(Carrier(a, 1 + i, 12));
        double time = Run(a, 120, () => all.All(x => x.CarryCount == 0));
        Assert.True(all.All(x => x.CarryCount == 0), $"a fenced-in entrance holds nobody up ({time:0} s, carrying {string.Join(",", all.Select(x => x.CarryCount))})");
        Assert.True(a.SideDoorUses >= 1, $"they used another side ({time:0} s, {string.Join(" ", all.Select(x => $"{x.X:0.0},{x.Z:0.0}"))})");
        int uses = a.SideDoorUses;
        var late = Carrier(a, 2, 12);
        time = Run(a, 60, () => late.CarryCount == 0);
        Assert.True(late.CarryCount == 0 && a.SideDoorUses == uses && time < 15, $"the next one goes straight to the open side ({time:0} s)");
        // d) The same for a workplace: the smith gets in.
        a = New();
        Add(a, VillageRules.TownCenter, 0, 20);
        var smith = Add(a, WeaponRules.Smith, 0, 0);
        for (int x = -1; x <= 5; x++) Add(a, DefenseRules.Palisade, x, -4);
        for (int z = -3; z <= 0; z++)
        {
            Add(a, DefenseRules.Palisade, -1, z);
            Add(a, DefenseRules.Palisade, 5, z);
        }
        a.InsertInto(smith, Wood, 10);
        Jobs(a, JobRules.MaxPriority);
        var sm = a.Units.Get(a.SpawnWorker(Team, 2, 9));
        Run(a, 90, () => sm.Activity == UnitActivity.Inside);
        Assert.True(sm.Activity == UnitActivity.Inside, $"the smith got into the fenced-in smithy ({sm.Order}, {sm.X:0.0},{sm.Z:0.0})");
    }

    static void Crowd()
    {
        var a = New();
        var store = Add(a, VillageRules.Storehouse, 0, 0, 1);
        for (int i = 0; i < 4; i++) Add(a, VillageRules.Storehouse, 200 + 6 * i, 0); // only room (capacity)
        var rng = new Random(7);
        var all = new List<Unit>();
        for (int i = 0; i < 80; i++)
        {
            double w = rng.NextDouble() * Math.Tau;
            all.Add(Carrier(a, 2 + Math.Cos(w) * (14 + rng.NextDouble() * 6), 2 + Math.Sin(w) * (14 + rng.NextDouble() * 6), 4));
        }
        var at = new List<(double X, double Z)>();
        a.UnitDeposited += (u, item, n, ok) => at.Add((u.X, u.Z));
        double t = Run(a, 90, () => at.Count >= 80, step: GameAuthority.TickSeconds);
        Assert.True(at.Count >= 80 && t < 45, $"{at.Count} of 80 handed in after {t:0} s");
        Assert.True(at.All(p => Front(store, p.X, p.Z)), $"all at the front side, not {string.Join(" ", at.Where(p => !Front(store, p.X, p.Z)).Select(p => $"{p.X:0.00},{p.Z:0.00}"))}");
        Assert.Equal(0, a.SideDoorUses, "nobody went elsewhere");
    }

    static void KickOut()
    {
        var a = New();
        var house = Add(a, VillageRules.House, 10, 10, 2);
        var u = a.Units.Get(a.SpawnWorker(Team, 12, 6)); // north of the house; its door is in the south (rotation 2)
        a.Handle(1, new DebugOccupantCommand(u.Id, house.Id)); // "asleep", gone in on the wrong side (a world from before 0.39)
        Assert.True(OccupantRules.IsInside(u, house.Id) && !Front(house, u), "inside, entered at the back");
        a.Handle(1, new KickOutCommand(house.Id, u.Id));
        Assert.True(u.Activity != UnitActivity.Inside && Front(house, u), $"out at the entrance: {u.X:0.0},{u.Z:0.0}");
    }

    static void Towers()
    {
        var a = New();
        var free = Add(a, DefenseRules.Watchtower, 0, 0, 1);
        var inWall = Add(a, DefenseRules.Watchtower, 30, 0, 0); // front to the north, the archer comes from the south
        for (int i = 1; i <= 12; i++)
        {
            Add(a, DefenseRules.Palisade, 30 - i, 0);
            Add(a, DefenseRules.Palisade, 31 + i, 0);
        }
        foreach (var (t, x, z) in new[] { (free, -6.0, 1.0), (inWall, 31.0, 8.0) })
        {
            var u = a.SpawnSoldier(Team, MilitaryRules.Archer, x, z);
            (u.Order, u.Target) = (UnitOrder.Work, t.Id);
            Run(a, 60, () => u.Activity == UnitActivity.Inside);
            Assert.True(u.Activity == UnitActivity.Inside, $"archer in tower {t.Id}");
            if (t == free) Assert.True(Front(t, u), $"up the ladder of the turned tower: {u.X:0.0},{u.Z:0.0}");
            else Assert.True(u.Z > 1.5, $"from inside the wall: {u.X:0.0},{u.Z:0.0}");
        }
    }

    static (GameAuthority A, Building Shop, Unit Smith) Shop(int rotation, bool worker = true)
    {
        var a = New();
        Add(a, VillageRules.TownCenter, 0, 0);
        a.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = JobRules.MaxPriority, ["transport"] = JobRules.MaxPriority, ["craft"] = JobRules.MaxPriority });
        var shop = Add(a, ToolMakingRules.Toolmaker, 16, 2, rotation);
        Unit u = null;
        if (worker)
        {
            u = a.Units.Get(a.SpawnWorker(Team, 12, 8));
            a.Handle(NetConst.HostNetId, new TransportCommand(TransportCommand.Role, Units: new List<long> { a.SpawnWorker(Team, -3, -6) }, Value: 1));
        }
        return (a, shop, u);
    }

    /// <summary>A farmer without a rake, shut off from the job board (order Work at a field).</summary>
    static Unit Farmer(GameAuthority a, string tool = null)
    {
        var field = Add(a, FoodRules.Field, -14, 0);
        var u = a.Units.Get(a.SpawnWorker(Team, -8, 2));
        u.SetTool(2, tool, 0);
        (u.Order, u.Target) = (UnitOrder.Work, field.Id);
        return u;
    }

    static void Toolmaker()
    {
        for (int r = 0; r < 4; r += 2)
        {
            var (a, shop, u) = Shop(r);
            u.SetTool(2, null, 0);
            a.Village.Add(Team, Wood, 60);
            a.Village.Add(Team, Stone, 60);
            a.Village.Add(Team, Axe, 2);
            a.Village.Add(Team, "item.stone_pickaxe", 2); // only rakes are missing
            var farmer = Farmer(a);
            var ordered = new List<string>();
            var forged = new List<string>();
            var carried = new List<(string Item, int N, bool Out)>();
            (double X, double Z)? inAt = null;
            a.ToolOrderedBy += (x, cls) => ordered.Add(cls);
            a.ToolForged += (b, item) => forged.Add(item);
            a.GoodsCarried += (x, b, item, n, o) => carried.Add((item, n, o));
            a.WorkplaceEntered += (x, b, inside) => { if (inside && b.Id == shop.Id) inAt ??= (x.X, x.Z); };
            Run(a, 20, () => ordered.Count > 0);
            Assert.True(ordered.Contains("rake") && farmer.Making == null, "the farmer orders a rake and works on");
            Run(a, 60, () => u.Order == UnitOrder.Work && u.Target == shop.Id);
            Assert.True(u.Target == shop.Id, "the job board sends the toolmaker");
            Run(a, 120, () => u.Activity == UnitActivity.Inside);
            Assert.True(carried.Count(c => !c.Out) >= 2 && u.CarryCount == 0, $"the carrier brought wood and stone ({string.Join(",", carried)})");
            Assert.True(inAt is { } p && Front(shop, p.X, p.Z) && OccupantRules.IsInside(u, shop.Id), $"works inside, went in at the entrance (r{r}, {inAt})");
            Run(a, 40, () => forged.Count > 0);
            Assert.True(forged.FirstOrDefault() == "item.stone_rake", $"made what is needed: {string.Join(",", forged)}");
            Run(a, 40, () => carried.Any(c => c.Out));
            Assert.True(carried.Any(c => c.Out && c.Item == "item.stone_rake"), "the carrier takes it out at once");
            Run(a, 60, () => farmer.Tool2 == "item.stone_rake");
            Assert.True(farmer.Tool2 == "item.stone_rake", "the farmer has his rake");
            Run(a, 240, () => u.Order == UnitOrder.Idle && a.Village.Count(Team, "item.stone_rake") == ToolMakingRules.Reserve);
            Assert.True(u.Order == UnitOrder.Idle && a.Village.Count(Team, "item.stone_rake") == ToolMakingRules.Reserve, $"reserve filled ({a.Village.Count(Team, "item.stone_rake")} rakes), then free for other work ({u.Order})");
            Assert.True(forged.Count == 1 + ToolMakingRules.Reserve, $"nothing more than needed: {forged.Count}");
            Run(a, 30);
            Assert.True(u.Order == UnitOrder.Idle && u.CarryCount == 0, "and he is not called back for nothing");
        }
    }

    static void ToolmakerIdle()
    {
        // No worker for the workshop: after OrderWait the farmer makes his rake himself at the toolmaker (0.15).
        var (a, shop, _) = Shop(0, worker: false);
        a.Village.Add(Team, Wood, 60);
        a.Village.Add(Team, Stone, 60);
        var farmer = Farmer(a);
        string made = null;
        a.UnitToolMade += (u, item) => made = item;
        double t = Run(a, 200, () => made != null);
        Assert.True(made == "item.stone_rake" && t > ToolMakingRules.OrderWait * 0.8, $"made {made} himself after {t:0} s");
        // "Bauen" off and nobody there: at once, as before 0.39.
        (a, shop, _) = Shop(0, worker: false);
        Jobs(a);
        a.Village.Add(Team, Wood, 60);
        a.Village.Add(Team, Stone, 60);
        Farmer(a);
        made = null;
        a.UnitToolMade += (u, item) => made = item;
        t = Run(a, 200, () => made != null);
        Assert.True(made == "item.stone_rake" && t < 50, $"nobody will come: {made} after {t:0} s");
        // Everybody has tools and the reserve is there: the place stays empty.
        (a, shop, var w) = Shop(0);
        a.Village.Add(Team, Wood, 60);
        a.Village.Add(Team, Stone, 60);
        foreach (var item in new[] { Axe, "item.stone_pickaxe", "item.stone_rake" }) a.Village.Add(Team, item, ToolMakingRules.Reserve);
        Run(a, 30);
        Assert.True(w.Order == UnitOrder.Idle, $"nothing to make: {w.Order}");
    }

    static void ToolmakerToggles()
    {
        var (a, shop, u) = Shop(0);
        Assert.True(shop.Storage == null, "no storage saved");
        a.Village.Add(Team, Wood, 60);
        a.Village.Add(Team, Stone, 60);
        Assert.Equal(12, BuildingToggleRules.Toggles(BuildingDatabase.Get(shop.Def)).Count, "three tools of stone, iron and steel (0.49), the handcart and two hammers (0.45) in the window");
        shop.Disabled = new HashSet<string> { Axe, "item.stone_rake" };
        var forged = new List<string>();
        a.ToolForged += (b, item) => forged.Add(item);
        Run(a, 200, () => forged.Count >= ToolMakingRules.Reserve);
        Run(a, 60);
        Assert.True(forged.Count == ToolMakingRules.Reserve && forged.All(i => i == "item.stone_pickaxe"), $"only pickaxes: {string.Join(",", forged)}");
    }
}
