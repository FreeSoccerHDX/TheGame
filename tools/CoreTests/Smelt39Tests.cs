using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.39 (agent B): Schmelze and Köhlerei – fuel choice, order, switched-off fuels, wood reserve, production with and without
/// carriers, stop at the item cap, coarse steps, settings command and rights, save/load.
/// </summary>
public static class Smelt39Tests
{
    const int Team = VillageRules.DefaultTeam;
    const string Ore = IronRules.Ore, Bar = IronRules.Bar, Wood = SmeltRules.Wood, Coal = SmeltRules.Coal, Charcoal = SmeltRules.Charcoal, Sticks = SmeltRules.Sticks;

    public static void Register(Action<string, Action> add)
    {
        add("0.39: smelting data – buildings, research, recipe and burn times of the furnace, charcoal beats burning the wood", Data);
        add("0.39: fuel order – default, move up/down, unknown or missing entries, switched-off fuels", Order);
        add("0.39: fuel to fetch – first allowed one the village can spare, wood only above the reserve, wait reasons", Choice);
        add("0.39: the smelter fetches ore and fuel himself, smelts inside and brings the bars to the store", SmelterAlone);
        add("0.39: fuel use per bar, the player's order decides what burns, a changed order takes effect", FuelUse);
        add("0.39: smelter and kiln never take the village's wood below the reserve (worker and carriers)", Reserve);
        add("0.39: carriers bring ore and the chosen fuel, take bars away and bring switched-off fuel back", Carriers);
        add("0.39: no bars past the store's cap: the worker stops, the job is not offered", Cap);
        add("0.39: coarse steps (1 s) smelt as many bars as fine ones", Coarse);
        add("0.39: settings command – order, reserve, limits, only the own team", Settings);
        add("0.39: order, reserve, switched-off fuels and the burning fuel are saved; older saves get the defaults", SaveLoad);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static void LoadData()
    {
        Program.LoadRealData();
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
    }

    /// <summary>Town centre at (0, 0) and a smelter or kiln at (20, 4); only stone (smelter) and wood (kiln) workplaces are staffed, carriers on request.</summary>
    static (GameAuthority A, Building B, Sink S) Setup(string id = SmeltRules.Smelter, bool transport = false)
    {
        LoadData();
        var sink = new Sink();
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = sink, GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false,
        };
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        a.Village = new VillageStore();
        a.SetJobPriorities(Team, new Dictionary<string, int>
        {
            ["wood"] = JobRules.MaxPriority, ["stone"] = JobRules.MaxPriority, ["food"] = 0, ["build"] = 0, ["transport"] = transport ? JobRules.MaxPriority : 0, ["craft"] = JobRules.MaxPriority,
        });
        var b = a.Buildings.Add(new Building { Def = id, X = 20, Z = 4, Team = Team, Storage = new List<SlotData>() });
        return (a, b, sink);
    }

    static double Run(GameAuthority a, double seconds, Func<bool> until = null, Action each = null, double step = 0.1)
    {
        double t = 0;
        for (; t < seconds; t += step)
        {
            a.Changes.Now += step;
            a.Tick(step);
            each?.Invoke();
            if (until != null && until()) return t;
        }
        return t;
    }

    static Unit Worker(GameAuthority a, Building b)
    {
        var f = b.GetFootprint();
        return a.Units.Get(a.SpawnWorker(Team, f.CenterX, f.Z0 - 2.0));
    }

    static int Stored(Building b, string item) => GameAuthority.StoredCount(b, item);

    static Func<string, int> Of(params (string Item, int N)[] list) => i => list.Where(e => e.Item == i).Sum(e => e.N);

    static void Data()
    {
        LoadData();
        foreach (var id in new[] { SmeltRules.Smelter, SmeltRules.Kiln })
        {
            var def = BuildingDatabase.Get(id);
            var p = SmeltRules.Of(id);
            Assert.True(def != null && def.Category == "Produktion" && def.WorkerSlots == 1, $"{id}: production building with a worker");
            Assert.True(def.Requires?.Contains(SmeltRules.Tech) == true && TechDatabase.Get(SmeltRules.Tech).Unlocks.Contains(id), $"{id}: unlocked by Metallurgie");
            Assert.True(JobRules.IsInput(def, p.Input) && !JobRules.IsInput(def, p.Output), $"{id}: material in, product out");
            Assert.True(UpgradeRules.CanUpgrade(def) && EntranceRules.HasEntrance(def), $"{id}: levels and a door");
            Assert.True(ItemDatabase.Get(p.Input) != null && ItemDatabase.Get(p.Output) != null && WorkRecipe.Of(id) != null, $"{id}: items, batch bar");
        }
        foreach (var f in SmeltRules.Fuels) Assert.True(JobRules.IsInput(BuildingDatabase.Get(SmeltRules.Smelter), f), $"{f} can be brought");
        var recipe = RecipeDatabase.All.First(r => r.Id == "recipe.iron_bar");
        var smelt = SmeltRules.Of(SmeltRules.Smelter);
        Assert.True(recipe.Inputs[0].Count == smelt.InputCount && recipe.Outputs[0].Count == smelt.OutputCount, "2 ore → 1 bar like the furnace");
        Assert.True(SmeltRules.BurnSeconds(Coal) == 30 && SmeltRules.BurnSeconds(Charcoal) == 20 && SmeltRules.BurnSeconds(Wood) == 8 && SmeltRules.BurnSeconds(Sticks) == 3, "furnace burn times");
        var kiln = SmeltRules.Of(SmeltRules.Kiln);
        double direct = kiln.InputCount * SmeltRules.BurnSeconds(Wood), coal = kiln.OutputCount * SmeltRules.BurnSeconds(Charcoal);
        Assert.True(coal > direct * 1.5 && coal < direct * 2.5, $"charcoal is worth it: {direct} s of wood → {coal} s");
    }

    static void Order()
    {
        LoadData();
        var b = new Building { Def = SmeltRules.Smelter };
        Assert.True(SmeltRules.OrderOf(b).SequenceEqual(new[] { Coal, Charcoal, Wood, Sticks }), "default: Kohle, Holzkohle, Holz, Äste");
        Assert.True(SmeltRules.MoveFuel(b, Wood, -2) && SmeltRules.OrderOf(b).SequenceEqual(new[] { Wood, Coal, Charcoal, Sticks }), "wood first");
        Assert.False(SmeltRules.MoveFuel(b, Wood, -1), "already first");
        Assert.True(SmeltRules.MoveFuel(b, Wood, int.MaxValue) && SmeltRules.OrderOf(b).Last() == Wood, "to the end, no overflow");
        Assert.False(SmeltRules.MoveFuel(b, "item.planks", -1), "planks are no smelter fuel");
        Assert.False(SmeltRules.MoveFuel(new Building { Def = SmeltRules.Kiln }, Wood, 1), "the kiln has no fuel order");
        Assert.True(SmeltRules.MoveFuel(b, Wood, -1) && b.FuelOrder == null, "back to the default order: nothing stored");
        b.FuelOrder = new List<string> { Sticks, "item.nonsense", Sticks, Coal };
        Assert.True(SmeltRules.OrderOf(b).SequenceEqual(new[] { Sticks, Coal, Charcoal, Wood }), "duplicates and unknown items are dropped, missing ones added");
        b.Disabled = new HashSet<string> { Sticks };
        Assert.Equal(Charcoal, SmeltRules.NextToBurn(b, Of((Sticks, 5), (Charcoal, 1), (Wood, 5))), "switched-off sticks do not burn");
        Assert.True(SmeltRules.Unwanted(b, Sticks) && !SmeltRules.Unwanted(b, Wood) && !SmeltRules.Unwanted(b, Ore), "carriers take the sticks back");
    }

    static void Choice()
    {
        LoadData();
        var b = new Building { Def = SmeltRules.Smelter, WoodReserve = 50 };
        var none = Of();
        Assert.Equal(Coal, SmeltRules.NextToFetch(b, none, Of((Coal, 3), (Charcoal, 9), (Wood, 200))), "coal first");
        Assert.Equal(Charcoal, SmeltRules.NextToFetch(b, none, Of((Charcoal, 9), (Wood, 200))), "then charcoal");
        Assert.Equal(Wood, SmeltRules.NextToFetch(b, none, Of((Wood, 51), (Sticks, 9))), "wood above the reserve");
        Assert.Equal(Sticks, SmeltRules.NextToFetch(b, none, Of((Wood, 50), (Sticks, 9))), "at the reserve: sticks");
        Assert.Equal(null, SmeltRules.NextToFetch(b, Of((Coal, 2)), Of((Coal, 9), (Wood, 200))), "60 s of coal are there: no more yet");
        Assert.Equal(Coal, SmeltRules.NextToFetch(b, Of((Wood, 10)), Of((Coal, 9))), "stored wood does not keep better fuel away");
        Assert.True(SmeltRules.Wants(b, Ore, none, Of((Ore, 1)), false) && !SmeltRules.Wants(b, Ore, none, Of((Ore, 1)), true), "ore is wanted unless the store is full of bars");
        Assert.True(SmeltRules.Wants(b, Coal, none, Of((Coal, 1), (Wood, 99)), false) && !SmeltRules.Wants(b, Wood, none, Of((Coal, 1), (Wood, 99)), false), "only the chosen fuel is wanted");

        string Why(Func<string, int> stored, Func<string, int> village, bool full = false) => SmeltRules.Problem(b, stored, village, full);
        Assert.Equal(null, Why(Of((Ore, 2), (Coal, 1)), none), "ready");
        Assert.Equal(WaitReasons.StoreFull, Why(Of((Ore, 2), (Coal, 1)), none, true), "store full");
        Assert.Equal(SmeltRules.TextNoOre, Why(Of((Coal, 1)), none), "no ore");
        Assert.Equal(WaitReasons.Material, Why(Of((Coal, 1)), Of((Ore, 5))), "ore is in the stockpile");
        Assert.Equal(SmeltRules.TextNoFuel, Why(Of((Ore, 2)), none), "no fuel anywhere");
        Assert.Equal(SmeltRules.TextReserve, Why(Of((Ore, 2)), Of((Wood, 50))), "only the reserve is left");
        b.Disabled = new HashSet<string>(SmeltRules.Fuels);
        Assert.Equal(SmeltRules.TextNoFuelAllowed, Why(Of((Ore, 2), (Coal, 5)), Of((Coal, 5))), "no fuel allowed");
        foreach (var t in new[] { SmeltRules.TextNoOre, SmeltRules.TextNoWood, SmeltRules.TextReserve, SmeltRules.TextNoFuel, SmeltRules.TextNoFuelAllowed, SmeltRules.TextNoRoom })
            Assert.True(WaitReasons.Hint(t) != null, $"tooltip for '{t}'");

        var k = new Building { Def = SmeltRules.Kiln };
        Assert.Equal(SmeltRules.TextNoWood, SmeltRules.Problem(k, none, none, false), "kiln without wood");
        Assert.Equal(SmeltRules.TextReserve, SmeltRules.Problem(k, none, Of((Wood, SmeltRules.DefaultReserve)), false), "kiln at the reserve");
        Assert.Equal(null, SmeltRules.Problem(k, Of((Wood, 4)), none, false), "kiln with a batch");
    }

    static void SmelterAlone()
    {
        var (a, b, _) = Setup(transport: true);
        a.SpawnWorker(Team, -4, -4);
        a.Village.Add(Team, Ore, 8);
        a.Village.Add(Team, Coal, 5);
        var u = Worker(a, b);
        var reasons = new HashSet<string>();
        bool inside = false;
        int bars = 0;
        a.Smelted += (x, item, n) => bars += n;
        double t = Run(a, 400, () => Stored(b, Bar) >= 4, () =>
        {
            if (u.WaitReason != null) reasons.Add(u.WaitReason);
            if (u.Activity == UnitActivity.Inside && b.Food?.Working == true) inside = true;
        });
        Assert.True(inside && bars == 4, $"smelts inside with the fire on ({bars} bars)");
        Assert.Equal(4, Stored(b, Bar), $"8 ore → 4 bars, they wait in the smelter until its output is full ({t:0} s)");
        Assert.True(a.Village.Count(Team, Ore) == 0 && Stored(b, Ore) == 0, "ore used up");
        Assert.True(reasons.Contains(TransportRules.TextInputEmpty), $"waited for a carrier first ({string.Join(", ", reasons)})");
        Run(a, 40, () => u.WaitReason == SmeltRules.TextNoOre);
        Assert.Equal(SmeltRules.TextNoOre, u.WaitReason, "then says what is missing");
        Run(a, 5);
        Assert.True(b.Food.Working == false, "the fire is out");
    }

    static void FuelUse()
    {
        var (a, b, _) = Setup();
        b.FuelOrder = new List<string> { Wood, Coal, Charcoal, Sticks };
        a.InsertInto(b, Ore, 20);
        a.InsertInto(b, Coal, 5);
        a.InsertInto(b, Wood, 2);
        Worker(a, b);
        var lit = new List<string>();
        int bars = 0;
        a.FuelLit += (x, f) => lit.Add(f);
        a.Smelted += (x, item, n) => bars += n;
        Run(a, 200, () => bars >= 4);
        Assert.True(bars == 4 && lit.Take(3).SequenceEqual(new[] { Wood, Wood, Coal }), $"wood first, then coal ({string.Join(",", lit)})");
        // 4 bars = 40 s of fire: 2 wood (16 s) + 1 coal (30 s).
        Assert.True(lit.Count == 3 && Math.Abs(b.BurnLeft - 6) < 0.3, $"46 s of fuel, 40 s burnt, {b.BurnLeft:0.0} s left");
        lit.Clear();
        a.InsertInto(b, Sticks, 4);
        SmeltRules.MoveFuel(b, Sticks, -3);
        Run(a, 60, () => lit.Count > 0);
        Assert.Equal(Sticks, lit[0], "sticks moved to the top burn next");
    }

    static void Reserve()
    {
        {
            const bool carriers = true;
            // Kiln: wood 120, reserve 100: 20 wood = 5 batches, then it waits.
            var (a, b, _) = Setup(SmeltRules.Kiln, carriers);
            a.Village.Add(Team, Wood, 120);
            var u = Worker(a, b);
            if (carriers) for (int i = 0; i < 3; i++) a.SpawnWorker(Team, -3 - i, -3);
            int lowest = int.MaxValue;
            Run(a, 500, () => Stored(b, Charcoal) >= 15, () => lowest = Math.Min(lowest, a.Village.Count(Team, Wood)));
            Assert.Equal(15, Stored(b, Charcoal), $"20 wood → 15 charcoal (carriers {carriers})");
            Assert.Equal(100, lowest, $"never below the reserve (carriers {carriers})");
            {
                Run(a, 30, () => u.WaitReason == SmeltRules.TextReserve);
                Assert.Equal(SmeltRules.TextReserve, u.WaitReason, "the charcoal burner says why");
                b.WoodReserve = 92;
                Run(a, 120, () => a.Village.Count(Team, Wood) < 100);
                Assert.True(a.Village.Count(Team, Wood) is >= 92 and < 100, "a lower reserve frees wood");
            }

            // Smelter with only wood as fuel: 5 above the reserve.
            (a, b, _) = Setup(SmeltRules.Smelter, carriers);
            a.Village.Add(Team, Wood, 105);
            a.Village.Add(Team, Ore, 30);
            Worker(a, b);
            if (carriers) for (int i = 0; i < 3; i++) a.SpawnWorker(Team, -3 - i, -3);
            lowest = int.MaxValue;
            int bars = 0;
            a.Smelted += (x, item, n) => bars += n;
            Run(a, 300, null, () => lowest = Math.Min(lowest, a.Village.Count(Team, Wood)));
            Assert.True(lowest == 100 && bars == 4, $"5 wood = 40 s = 4 bars, the reserve stays (lowest {lowest}, bars {bars}, carriers {carriers})");
        }
    }

    static void Carriers()
    {
        var (a, b, _) = Setup(transport: true);
        a.Village.Add(Team, Ore, 40);
        a.Village.Add(Team, Coal, 10);
        a.Village.Add(Team, Charcoal, 10);
        a.Village.Add(Team, Wood, 190);
        Worker(a, b);
        for (int i = 0; i < 4; i++) a.SpawnWorker(Team, -3 - i, -3);
        bool wrong = false, barCarried = false;
        Run(a, 400, () => a.Village.Count(Team, Bar) >= 5, () =>
        {
            wrong |= Stored(b, Charcoal) > 0 || Stored(b, Wood) > 0 || Stored(b, Sticks) > 0;
            barCarried |= a.Units.All.Any(u => u.Order == UnitOrder.Carry && u.Source == b.Id && u.Want == Bar);
        });
        Assert.True(a.Village.Count(Team, Bar) >= 5 && barCarried, "carriers take the bars to the store");
        Assert.False(wrong, "only coal was brought");
        // Coal off: the rest goes back, charcoal comes.
        a.InsertInto(b, Coal, 8);
        (b.Disabled ??= new HashSet<string>()).Add(Coal);
        Run(a, 120, () => Stored(b, Coal) < 5 && Stored(b, Charcoal) > 0);
        Assert.True(Stored(b, Coal) < 5 && Stored(b, Charcoal) > 0, $"coal goes back, charcoal comes (coal {Stored(b, Coal)}, charcoal {Stored(b, Charcoal)})");
    }

    static void Cap()
    {
        var (a, b, _) = Setup();
        int cap = StorageRules.Capacity(a.Buildings.All, Team, Bar);
        a.Village.Add(Team, Bar, cap - 2);
        a.InsertInto(b, Ore, 20);
        a.InsertInto(b, Coal, 10);
        var u = Worker(a, b);
        int full = TransportRules.OutputCap(b, BuildingDatabase.Get(b.Def));
        Run(a, 400, () => Stored(b, Bar) >= full);
        Run(a, 60);
        Assert.True(Stored(b, Bar) == full && u.Order == UnitOrder.Work && u.WaitReason == TransportRules.TextOutputFull, $"output full, the store has room: he waits for a carrier ({u.Order}, {u.WaitReason})");
        a.Village.Add(Team, Bar, 2);
        Run(a, 60);
        Assert.True(u.Order != UnitOrder.Work && u.Activity != UnitActivity.Inside, $"store full as well ({a.Village.Count(Team, Bar)}/{cap}): the worker is free ({u.Order})");
        a.Village.Take(Team, Bar, 20);
        a.ExtractFrom(b, i => i == Bar, full); // a carrier came
        a.InsertInto(b, Ore, 4);
        Run(a, 90, () => u.Activity == UnitActivity.Inside);
        Assert.True(u.Activity == UnitActivity.Inside, "room again: smelts on");
    }

    static void Coarse()
    {
        int Bars(double step)
        {
            var (a, b, _) = Setup();
            a.InsertInto(b, Ore, 60);
            a.InsertInto(b, Sticks, 40);
            var u = Worker(a, b);
            Run(a, 60, () => u.Activity == UnitActivity.Inside);
            int n = 0;
            a.Smelted += (x, item, k) => n += k;
            Run(a, 91, null, null, step);
            return n;
        }
        int fine = Bars(1 / 30.0), coarse = Bars(1.0);
        Assert.True(fine >= 8 && Math.Abs(fine - coarse) <= 1, $"90 s: {fine} bars in fine steps, {coarse} in 1 s steps");
    }

    static void Settings()
    {
        var (a, b, sink) = Setup();
        a.AddPlayer(7, new Inventory(20), 0, 8);
        a.Handle(7, new BuildingSettingsCommand(b.Id, Fuel: Sticks, FuelMove: -3));
        Assert.Equal(Sticks, SmeltRules.OrderOf(b)[0], "sticks first");
        Assert.True(sink.Events.OfType<BuildingUpsertEvent>().Any(e => e.Building.Id == b.Id && e.Building.FuelOrder?[0] == Sticks), "sent to everybody");
        a.Handle(7, new BuildingSettingsCommand(b.Id, Toggle: Coal, Off: true));
        Assert.False(BuildingToggleRules.Enabled(b, Coal), "coal off");
        a.Handle(7, new BuildingSettingsCommand(b.Id, WoodReserve: 25));
        Assert.Equal(25, SmeltRules.ReserveOf(b), "reserve 25");
        a.Handle(7, new BuildingSettingsCommand(b.Id, WoodReserve: int.MaxValue));
        Assert.Equal(SmeltRules.MaxReserve, SmeltRules.ReserveOf(b), "limited above");
        a.Handle(7, new BuildingSettingsCommand(b.Id, WoodReserve: -5));
        Assert.Equal(0, SmeltRules.ReserveOf(b), "limited below");
        a.Handle(7, new BuildingSettingsCommand(b.Id, Fuel: "item.planks", FuelMove: 1));
        Assert.True(SmeltRules.OrderOf(b).Count == 4 && !SmeltRules.OrderOf(b).Contains("item.planks"), "unknown fuel ignored");

        // A building of another clan: refused.
        var other = a.Buildings.Add(new Building { Def = SmeltRules.Smelter, X = 40, Z = 4, Team = 99, Storage = new List<SlotData>() });
        a.Handle(7, new BuildingSettingsCommand(other.Id, Fuel: Sticks, FuelMove: -3, WoodReserve: 5));
        Assert.True(other.FuelOrder == null && other.WoodReserve == null, "no rights: nothing changes");

        // Buildings without a fuel: the fields do nothing (0.42: the Sägewerk keeps a wood reserve, but has no fuel order).
        var mill = a.Buildings.Add(new Building { Def = FoodRules.Mill, X = 60, Z = 4, Team = Team, Storage = new List<SlotData>() });
        a.Handle(7, new BuildingSettingsCommand(mill.Id, Fuel: Wood, FuelMove: 1, WoodReserve: 5));
        Assert.True(mill.FuelOrder == null && mill.WoodReserve == null, "not a smelter: ignored");
        var saw = a.Buildings.Add(new Building { Def = SawmillRules.Sawmill, X = 80, Z = 4, Team = Team, Storage = new List<SlotData>() });
        a.Handle(7, new BuildingSettingsCommand(saw.Id, Fuel: Wood, FuelMove: 1, WoodReserve: 5));
        Assert.True(saw.FuelOrder == null && saw.WoodReserve == 5, "sawmill: reserve only");
    }

    static void SaveLoad()
    {
        LoadData();
        var store = new BuildingStore();
        store.Add(new Building
        {
            Def = SmeltRules.Smelter, X = 1, Z = 2, Team = Team, FuelOrder = new List<string> { Wood, Sticks, Coal, Charcoal }, WoodReserve = 0,
            Disabled = new HashSet<string> { Charcoal }, BurnItem = Wood, BurnLeft = 3.5f, Food = new FoodState { Progress = 4, Working = true },
        });
        store.Add(new Building { Def = SmeltRules.Kiln, X = 11, Z = 2, Team = Team });
        string dir = Path.Combine(Program.TempRoot, "smelt39");
        Directory.CreateDirectory(dir);
        store.Save(dir);
        Assert.Equal(null, store.LastError, "saved");
        var back = new BuildingStore();
        back.Load(dir);
        var b = back.All.First(x => x.Def == SmeltRules.Smelter);
        Assert.True(SmeltRules.OrderOf(b).SequenceEqual(new[] { Wood, Sticks, Coal, Charcoal }) && SmeltRules.ReserveOf(b) == 0 && !BuildingToggleRules.Enabled(b, Charcoal), "settings are back");
        Assert.True(b.BurnItem == Wood && Math.Abs(b.BurnLeft - 3.5f) < 1e-4 && b.Food.Progress == 4, "fire and batch are back");
        var k = back.All.First(x => x.Def == SmeltRules.Kiln);
        Assert.True(k.FuelOrder == null && k.WoodReserve == null && SmeltRules.ReserveOf(k) == SmeltRules.DefaultReserve, "no setting: defaults");
        var clone = b.Clone();
        clone.FuelOrder.Reverse();
        Assert.True(SmeltRules.OrderOf(b)[0] == Wood && clone.WoodReserve == 0, "Clone copies the settings (own list)");
        // The command survives the network format; an older client's command has no new fields.
        var cmd = JsonSerializer.Deserialize<GameCommand>(JsonSerializer.Serialize<GameCommand>(new BuildingSettingsCommand(5, Fuel: Wood, FuelMove: -1, WoodReserve: 75)));
        Assert.True(cmd is BuildingSettingsCommand { Fuel: Wood, FuelMove: -1, WoodReserve: 75, Priority: null }, "command round trip");
    }
}
