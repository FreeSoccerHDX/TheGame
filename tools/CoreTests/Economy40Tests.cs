using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.40 economy (agent E): who gets the goods of a tear-down.</summary>
public static class Economy40Tests
{
    const int Team = VillageRules.DefaultTeam;
    const int Me = NetConst.HostNetId;
    const string Wood = "item.wood", Stone = "item.stone";

    public static void Register(Action<string, Action> add)
    {
        add("goods40: workers tear down: they carry the goods to the store, the player who ordered it gets nothing in the backpack", WorkersCarry);
        add("goods40: the hero alone tears down: the goods go into his backpack; a worker who did most of it carries them; a hero who left gets nothing", HeroOrWorker);
        add("goods40: full store: the goods lie as a pile at the site, carriers fetch them when there is room, nothing is lost", FullStore);
        add("goods40: a row of palisades, two workers: everything torn down and everything in the store (near and far from every player)", ManyWalls);
        add("goods40: a palisade replaced by a stone wall and a cancelled site: into the store, with a full store the rest lies there", ReplacedAndCancelled);
        add("fuel40: steam engine: burn times, the player's order, switched-off fuels, default of the reserve, the smelter as before", EngineFuels);
        add("fuel40: steam engine: carriers bring the first allowed fuel, the reserve stays, a switched-off fuel goes back", EngineCarriers);
        add("fuel40: steam engine: the stoker fetches nothing himself and tells why he waits", EngineStoker);
        add("focus40: shares double up to 90 %, costs rise, only where there is ore; saved with the mine", FocusNumbers);
        add("focus40: a mine with focus digs that share of ore at the same speed; full stone store: ore; the level works beside it", FocusMines);
        add("collective40: research, order as a whole or not at all, only the stockpile pays, groups and the biggest number", CollectiveOrders);
        add("collective40: nearest first, a few at a time, workers bring the material and build all of them", CollectiveWork);
        add("collective40: cancel one and all waiting ones (all back), saved with its place, 120 buildings stay cheap", CollectiveCancel);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) => Array.Empty<(ResourceId, NodeFacts)>();
    }

    internal sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
        public string LastNotice => Events.OfType<NoticeEvent>().LastOrDefault()?.Text ?? "";
    }

    internal sealed class World
    {
        public WorldChanges C;
        public GameAuthority A;
        public Sink S;
        public Inventory Inv;
        public PileStore Piles;
        public Building Tc;
        public int Count(string item) => A.VillageCount(Team, item);
        public int OnGround(string item) => Piles.All.Sum(p => p.Items.Where(i => i.Item == item).Sum(i => i.Count));
        /// <summary>Everything of an item: stockpile, hands, piles, backpack.</summary>
        public int Total(string item) => Count(item) + Inv.Count(item) + A.Units.All.Where(u => u.Carry == item).Sum(u => u.CarryCount) + OnGround(item);
    }

    internal static World Setup()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        RecipeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "recipes.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
        var w = new World { C = new WorldChanges(40) { Now = 1000 }, S = new Sink(), Inv = new Inventory(24), Piles = new PileStore() };
        w.A = new GameAuthority(w.C, w.Piles, new NoNodes()) { Sink = w.S, GroundAt = (x, z) => 2f, Village = new VillageStore(), TimedDemolish = true };
        w.A.AddPlayer(Me, w.Inv, 0, -2);
        w.Tc = w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team, StoreLevel = 0 });
        Jobs(w);
        return w;
    }

    internal static void Jobs(World w, int build = 0, int transport = 0, int wood = 0) =>
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = wood, ["stone"] = 0, ["food"] = 0, ["build"] = build, ["transport"] = transport, ["craft"] = Math.Max(wood, build) });

    internal static bool Run(World w, double seconds, Func<bool> until)
    {
        for (double t = 0; t < seconds; t += 0.1)
        {
            w.C.Now += 0.1;
            w.A.Tick(0.1);
            if (until()) return true;
        }
        return until();
    }

    static Building Add(World w, string def, int x, int z) => w.A.Buildings.Add(new Building { Def = def, X = x, Z = z, Team = Team });
    internal static Unit Worker(World w, double x, double z) => w.A.Units.Get(w.A.SpawnWorker(Team, x, z));
    static void Send(World w, Unit u, Building b) => w.A.Handle(Me, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Build, 0, 0, null, b.Id));
    static void Unlock(World w)
    {
        w.A.Tech.Team(Team).Age = "age.gnometech";
        foreach (var t in TechDatabase.All) w.A.Tech.Team(Team).Researched.Add(t.Id);
        w.A.Tech.Raise(Team);
    }

    static void Start(World w, Building b)
    {
        var f = b.GetFootprint();
        w.A.UpdatePosition(Me, f.CenterX, f.Z0 - 1.0, false);
        w.A.Handle(Me, new RemoveBuildingCommand(b.Id));
    }

    static void WorkersCarry()
    {
        foreach (bool auto in new[] { false, true })
        {
            var w = Setup();
            var house = Add(w, VillageRules.House, 30, -2);
            var u = Worker(w, 28, -6);
            Start(w, house);
            if (auto) Jobs(w, build: 2);
            else Send(w, u, house);
            Assert.True(Run(w, 120, () => w.A.Buildings.Get(house.Id) == null), $"torn down (auto {auto})");
            Assert.Equal(0, w.Inv.Count(Wood), $"nothing jumps into the backpack (auto {auto})");
            Assert.Equal(30, w.Total(Wood), "nothing lost");
            Assert.True(Run(w, 240, () => w.Count(Wood) == 30), $"he carries all of it to the store (auto {auto}, store {w.Count(Wood)}, ground {w.OnGround(Wood)})");
            Assert.True(w.Piles.All.Count == 0 && u.CarryCount == 0, "nothing left there");
            Assert.True(w.Inv.Count(Wood) == 0, "still an empty backpack");
        }
    }

    static void Hammer(World w, Building b, int strikes)
    {
        for (int i = 0; i < strikes && w.A.Buildings.Get(b.Id) != null; i++)
        {
            w.C.Now += VillageRules.HeroCycle + 0.01;
            w.A.Handle(Me, new HeroBuildCommand(b.Id));
        }
    }

    static void HeroOrWorker()
    {
        var w = Setup();
        var house = Add(w, VillageRules.House, 30, -2);
        Start(w, house);
        Hammer(w, house, 60);
        Assert.True(w.A.Buildings.Get(house.Id) == null, "the hero tore it down alone");
        Assert.Equal(30, w.Inv.Count(Wood), "his goods");
        // He starts, strikes twice, the worker does the rest while the hero stands beside it.
        var h2 = Add(w, VillageRules.House, 30, -2);
        Start(w, h2);
        Hammer(w, h2, 2);
        Send(w, Worker(w, 28, -6), h2);
        Assert.True(Run(w, 120, () => w.A.Buildings.Get(h2.Id) == null), "torn down");
        Assert.Equal(30, w.Inv.Count(Wood), "the worker's goods do not jump into the backpack");
        Assert.True(Run(w, 240, () => w.Count(Wood) == 30), "they come into the store");
        // He does nearly all of it and walks away before the end.
        var h3 = Add(w, VillageRules.House, 30, -2);
        Start(w, h3);
        Hammer(w, h3, (int)(DemolishRules.Seconds(BuildingDatabase.Get(h3.Def)) * 0.8));
        Assert.True(h3.Demolish > 0, "still standing");
        w.A.UpdatePosition(Me, 0, -5, false);
        Send(w, Worker(w, 28, -6), h3);
        Assert.True(Run(w, 120, () => w.A.Buildings.Get(h3.Id) == null), "torn down");
        Assert.Equal(30, w.Inv.Count(Wood), "he is not there any more");
        Assert.True(Run(w, 240, () => w.Count(Wood) == 60), "into the store");
    }

    static void FullStore()
    {
        var w = Setup();
        w.A.Village.Add(Team, Wood, w.A.StorageCapacity(Team, Wood) - 5);
        var house = Add(w, VillageRules.House, 30, -2);
        Start(w, house);
        var u = Worker(w, 28, -6);
        Send(w, u, house);
        int total = w.Total(Wood) + 30;
        Assert.True(Run(w, 120, () => w.A.Buildings.Get(house.Id) == null), "torn down");
        Run(w, 60, () => false);
        Assert.Equal(0, w.Inv.Count(Wood), "backpack empty");
        Assert.Equal(total, w.Total(Wood), "nothing lost");
        Assert.True(w.OnGround(Wood) >= 10, $"most of it lies there ({w.OnGround(Wood)})");
        w.A.Village.Take(Team, Wood, 200);
        Jobs(w, transport: 2);
        Assert.True(Run(w, 400, () => w.Count(Wood) == total - 200), $"fetched when there is room ({w.Count(Wood)}, ground {w.OnGround(Wood)}, hands {u.CarryCount} {u.Order} {u.WaitReason})");
    }

    static void ManyWalls()
    {
        foreach (bool far in new[] { false, true })
        {
            var w = Setup();
            var walls = Enumerable.Range(0, 12).Select(i => Add(w, DefenseRules.Palisade, 24 + i, -8)).ToList();
            int each = BuildingDatabase.Get(DefenseRules.Palisade).Cost.Sum(c => c.Item == Wood ? c.Amount : 0);
            Assert.True(each > 0, "a palisade costs wood");
            foreach (var b in walls) Start(w, b);
            w.A.UpdatePosition(Me, far ? 900 : 0, far ? 900 : -5, false);
            var us = new[] { Worker(w, 22, -10), Worker(w, 22, -12) };
            foreach (var u in us) Send(w, u, walls[0]);
            int trips = 0;
            w.A.UnitDeposited += (_, _, _, n) => trips += n > 0 ? 1 : 0;
            Assert.True(Run(w, 600, () => walls.All(b => w.A.Buildings.Get(b.Id) == null)), $"all torn down (far {far}, left {walls.Count(b => w.A.Buildings.Get(b.Id) != null)}, {us[0].Order}/{us[1].Order})");
            Assert.True(Run(w, 300, () => w.Count(Wood) == 12 * each), $"all {12 * each} wood in the store (far {far}): {w.Count(Wood)}, ground {w.OnGround(Wood)}");
            Assert.Equal(0, w.Inv.Count(Wood), "not the backpack");
            Assert.True(trips < 12, $"they fill their hands before they walk ({trips} trips)");
        }
    }

    static void ReplacedAndCancelled()
    {
        foreach (bool full in new[] { false, true })
        {
            var w = Setup();
            Unlock(w);
            int each = BuildingDatabase.Get(DefenseRules.Palisade).Cost.First(c => c.Item == Wood).Amount;
            for (int i = 0; i < 5; i++) Add(w, DefenseRules.Palisade, 20 + i, -8);
            var stoneWall = BuildingDatabase.All.First(d => d.Defense != null && d.Id != DefenseRules.Palisade && DefenseRules.Replaces(d, BuildingDatabase.Get(DefenseRules.Palisade)) && WayRules.IsLine(d));
            foreach (var c in stoneWall.Cost) w.A.Village.Add(Team, c.Item, c.Amount * 5);
            if (full) w.A.Village.Add(Team, Wood, w.A.StorageCapacity(Team, Wood) - w.Count(Wood));
            int paid = stoneWall.Cost.Where(c => c.Item == Wood).Sum(c => c.Amount) * 5, before = w.Total(Wood);
            w.A.UpdatePosition(Me, 22, -10, false);
            w.A.Handle(Me, new PlaceWallCommand(stoneWall.Id, 20, -8, 24, -8));
            Assert.Equal(5, w.A.Buildings.All.Count(b => b.Def == stoneWall.Id), "replaced: " + w.S.LastNotice);
            Assert.Equal(before - paid + 5 * each, w.Total(Wood), $"the palisades' wood (full {full})");
            Assert.Equal(0, w.Inv.Count(Wood), "not into the backpack");
            // A cancelled site.
            var site = w.A.Buildings.Add(new Building { Def = VillageRules.House, X = 30, Z = -2, Team = Team, Construction = 0f });
            before = w.Total(Wood);
            Start(w, site);
            Assert.True(w.A.Buildings.Get(site.Id) == null, "gone");
            Assert.Equal(before + 30, w.Total(Wood), $"the site's wood (full {full})");
            Assert.Equal(0, w.Inv.Count(Wood), "not into the backpack");
        }
    }

    // ---------------------------------------------------------------- fuels of the steam engine

    const string Coal = SmeltRules.Coal, Charcoal = SmeltRules.Charcoal, Sticks = SmeltRules.Sticks;

    static Building Engine(World w, out Building lamp)
    {
        var engine = Add(w, PowerRules.SteamEngine, 10, 0);
        engine.Storage = new List<SlotData>();
        Add(w, PowerRules.Pole, 16, 0);
        lamp = Add(w, PowerRules.Lamp, 17, 2);
        return engine;
    }

    static Unit Stoker(World w, Building engine, int transport = 0)
    {
        var f = engine.GetFootprint();
        Jobs(w, transport: transport, wood: JobRules.MaxPriority); // the board employs him
        return Worker(w, f.CenterX, f.Z0 - 1.5);
    }

    static void EngineFuels()
    {
        var w = Setup();
        var engine = Engine(w, out _);
        var def = BuildingDatabase.Get(engine.Def);
        Assert.Near(112.5, PowerRules.FuelSecondsOf(def, Coal), 1e-6, "coal");
        Assert.Near(75, PowerRules.FuelSecondsOf(def, Charcoal), 1e-6, "charcoal");
        Assert.Near(30, PowerRules.FuelSecondsOf(def, Wood), 1e-6, "a log as before");
        Assert.Near(11.25, PowerRules.FuelSecondsOf(def, Sticks), 1e-6, "sticks");
        Assert.Equal(0.0, PowerRules.FuelSecondsOf(def, "item.planks"), "no planks");
        Assert.Equal(0, SmeltRules.ReserveOf(engine), "no reserve until the player sets one (old saves go on)");
        Assert.Equal(SmeltRules.DefaultReserve, SmeltRules.ReserveOf(new Building { Def = SmeltRules.Smelter }), "Schmelze: as before");
        Assert.True(!SmeltRules.HasFuelOrder(PowerRules.BurnerGenerator) && !SmeltRules.HasFuelOrder(SmeltRules.Kiln) && SmeltRules.HasReserve(SmeltRules.Kiln), "who has what");
        // The order decides what is lit, whatever slot it lies in; a switched-off fuel is left alone.
        foreach (var (item, n) in new[] { (Sticks, 5), (Wood, 5), (Coal, 5) }) Assert.Equal(n, w.A.InsertInto(engine, item, n), "room for " + item);
        Assert.True(w.A.Buildings.Get(engine.Id).BurnLeft <= 0, "nobody stokes yet");
        w.A.Handle(Me, new BuildingSettingsCommand(engine.Id, Toggle: Coal, Off: true));
        w.A.Handle(Me, new BuildingSettingsCommand(engine.Id, Fuel: Sticks, FuelMove: -3));
        Assert.Equal(Sticks, SmeltRules.OrderOf(engine)[0], "moved to the top");
        var lit = new List<string>();
        w.A.FuelBurned += (b, item) => lit.Add(item);
        Stoker(w, engine);
        Assert.True(Run(w, 120, () => lit.Count >= 6), "burns: " + string.Join(" ", lit));
        Assert.True(lit.Take(5).All(i => i == Sticks) && lit[5] == Wood, "sticks first, then wood, no coal: " + string.Join(" ", lit));
        Assert.Equal(5, GameAuthority.StoredCount(engine, Coal) + w.Total(Coal), "the coal is still there");
        w.A.Handle(Me, new BuildingSettingsCommand(engine.Id, WoodReserve: 250));
        var copy = System.Text.Json.JsonSerializer.Deserialize<Building>(System.Text.Json.JsonSerializer.Serialize(engine.Clone()));
        Assert.True(SmeltRules.ReserveOf(copy) == 250 && SmeltRules.OrderOf(copy)[0] == Sticks && !BuildingToggleRules.Enabled(copy, Coal), "saved and loaded");
    }

    static void EngineCarriers()
    {
        var w = Setup();
        var engine = Engine(w, out _);
        w.A.Village.Add(Team, Wood, 60);
        w.A.Village.Add(Team, Charcoal, 40);
        Stoker(w, engine, JobRules.MaxPriority);
        Worker(w, 5, -3);
        Assert.True(Run(w, 120, () => engine.Power > 0.5f), "runs");
        Assert.Equal(Charcoal, engine.BurnItem, "charcoal before wood");
        Assert.Equal(0, GameAuthority.StoredCount(engine, Wood), "no wood brought");
        w.A.Handle(Me, new BuildingSettingsCommand(engine.Id, Toggle: Charcoal, Off: true));
        w.A.Handle(Me, new BuildingSettingsCommand(engine.Id, WoodReserve: 50));
        int charcoal = w.Total(Charcoal) + GameAuthority.StoredCount(engine, Charcoal);
        Assert.True(Run(w, 200, () => GameAuthority.StoredCount(engine, Charcoal) == 0 && engine.BurnItem == Wood), $"charcoal goes back, wood burns ({GameAuthority.StoredCount(engine, Charcoal)} {engine.BurnItem})");
        Run(w, 400, () => false);
        Assert.Equal(charcoal, w.Total(Charcoal), "the rest of the charcoal is in the store again");
        Assert.Equal(50, w.Count(Wood), "the reserve stays");
        Assert.Equal(SmeltRules.TextReserve, SmeltRules.Problem(engine, i => GameAuthority.StoredCount(engine, i), w.Count, false), "and the window says why it stands");
    }

    static void EngineStoker()
    {
        var w = Setup();
        var engine = Engine(w, out _);
        var u = Stoker(w, engine);
        Run(w, 10, () => false);
        Assert.Equal(SmeltRules.TextNoFuel, u.WaitReason, "why he waits");
        w.A.Village.Add(Team, Coal, 12);
        Run(w, 20, () => u.WaitReason == TransportRules.TextInputEmpty);
        Assert.True(u.WaitReason == TransportRules.TextInputEmpty && u.CarryCount == 0, $"coal is in the store, a carrier is missing ({u.Activity} {u.WaitReason})");
        Worker(w, 5, -3);
        w.A.Handle(Me, new TransportCommand(TransportCommand.Send, engine.Id));
        Assert.True(Run(w, 60, () => engine.Power > 0.5f), $"a carrier brought it ({u.Activity} {u.WaitReason})");
        Assert.Equal(Coal, engine.BurnItem, "coal burns");
        Assert.True(string.IsNullOrEmpty(u.WaitReason) || u.Activity == UnitActivity.Work, "works again");
        foreach (var f in SmeltRules.Fuels) w.A.Handle(Me, new BuildingSettingsCommand(engine.Id, Toggle: f, Off: true));
        w.A.ExtractFrom(engine, _ => true, 99);
        engine.BurnLeft = 1;
        Run(w, 5, () => false);
        Assert.Equal(SmeltRules.TextNoFuelAllowed, u.WaitReason, "everything switched off");
    }

    // ---------------------------------------------------------------- mine focus

    static Building Mine(World w, VeinKind ore, double share, int x = 30) =>
        w.A.Buildings.Add(new Building { Def = MineRules.Mine, X = x, Z = 0, Team = Team, Ore = ore, OreShare = share });

    static void FocusNumbers()
    {
        Assert.Near(0.24, FocusRules.Share(0.12, 1), 1e-9, "12 % x2");
        Assert.Near(0.48, FocusRules.Share(0.12, 2), 1e-9, "x4");
        Assert.Near(0.9, FocusRules.Share(0.12, 3), 1e-9, "at most 90 %");
        Assert.Near(0.12, FocusRules.Share(0.12, 0), 1e-9, "as built");
        Assert.Near(0, FocusRules.Share(0, 3), 1e-9, "no ore stays no ore");
        var w = Setup();
        var mine = Mine(w, VeinKind.Iron, 0.12);
        var def = BuildingDatabase.Get(mine.Def);
        string Problem(Building b) => UpgradeLines.Problem(b, def, FocusRules.Kind, 0, 40);
        Assert.Equal(null, Problem(mine), "possible");
        Assert.Equal("Eisen 12 % → 24 %", FocusRules.EffectText(mine, MineRules.BaseVein(def.Mine, 40, mine, def)), "shown before buying");
        int last = 0;
        for (int l = 1; l <= 3; l++)
        {
            int sum = FocusRules.Cost(l).Sum(c => c.Amount);
            Assert.True(sum > last && FocusRules.Cost(l).Any(c => c.Item == IronRules.Bar) == (l > 1), $"cost of level {l}: {UpgradeRules.CostText(FocusRules.Cost(l))}");
            last = sum;
        }
        Assert.Equal(FocusRules.TextNoOre, Problem(Mine(w, VeinKind.None, 0, 50)), "no ore, no focus");
        var rich = Mine(w, VeinKind.Coal, 0.35, 70);
        rich.FocusLevel = 2;
        Assert.Equal(FocusRules.TextCap, Problem(rich), "35 %: 90 % after two levels");
        Assert.True(!UpgradeLines.Has(BuildingDatabase.Get(FoodRules.Mill), FocusRules.Kind), "a mill has none");
        mine.FocusLevel = 2;
        mine.UpgradeQueue = 7;
        var back = System.Text.Json.JsonSerializer.Deserialize<Building>(System.Text.Json.JsonSerializer.Serialize(mine.Clone()));
        Assert.True(back.FocusLevel == 2 && back.UpgradeQueue == 7, "saved");
        Assert.True(!System.Text.Json.JsonSerializer.Serialize(new Building { Def = mine.Def }).Contains("Focus"), "nothing written without focus");
    }

    static void FocusMines()
    {
        var w = Setup();
        var mine = Mine(w, VeinKind.Iron, 0.15);
        foreach (var c in FocusRules.Cost(1)) w.A.Village.Add(Team, c.Item, c.Amount);
        w.A.Handle(Me, new UpgradeBuildingCommand(mine.Id, Kind: FocusRules.Kind));
        Assert.True(mine.Upgrade != null && mine.UpgradeKind == FocusRules.Kind, "started: " + w.S.LastNotice);
        Assert.Near(0.15, w.A.MineVeinShare(mine), 1e-9, "not before it is done");
        var b1 = Worker(w, 26, -4);
        Jobs(w, build: JobRules.MaxPriority, transport: JobRules.MaxPriority);
        Assert.True(Run(w, 300, () => mine.FocusLevel == 1), $"workers build it ({b1.Order} {b1.WaitReason})");
        Assert.Near(0.30, w.A.MineVeinShare(mine), 1e-9, "twice the ore");
        Assert.Equal(0, UpgradeRules.Tier(mine), "the mine's own level is another line");
        // Two miners' loads: the same number of loads, twice and four times the ore.
        (int Ore, int All) Dig(int level)
        {
            var v = Setup();
            var m = Mine(v, VeinKind.Iron, 0.15);
            m.FocusLevel = level;
            int ore = 0, all = 0;
            v.A.MineProduced += (_, item, n) =>
            {
                all += n;
                if (item == IronRules.Ore) ore += n;
            };
            v.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = JobRules.MaxPriority, ["food"] = 0, ["build"] = 0, ["transport"] = 0, ["craft"] = JobRules.MaxPriority });
            for (int i = 0; i < 3; i++) Worker(v, 27 + i, -4);
            for (int i = 0; i < 40; i++)
            {
                Run(v, 100, () => false);
                v.A.Village.Take(Team, Stone, 9999);
                v.A.Village.Take(Team, IronRules.Ore, 9999);
                while (v.A.ExtractFrom(m, _ => true, 9999).Count > 0) { } // the carriers' part
            }
            return (ore, all);
        }
        var (o0, a0) = Dig(0);
        var (o2, a2) = Dig(2);
        Assert.True(a0 > 300 && Math.Abs(a0 - a2) <= 40, $"the amount stays the same ({a0} / {a2})");
        Assert.True(Math.Abs(o0 / (double)a0 - 0.15) < 0.05 && Math.Abs(o2 / (double)a2 - 0.60) < 0.05, $"ore share {o0}/{a0} and {o2}/{a2}");
        // The stone store is full: they dig ore instead of standing around.
        var x = Setup();
        var full = Mine(x, VeinKind.Coal, 0.35);
        full.FocusLevel = 1;
        x.A.InsertInto(full, Stone, TransportRules.OutputCap(full, BuildingDatabase.Get(full.Def)));
        x.A.Village.Add(Team, Stone, x.A.StorageCapacity(Team, Stone));
        x.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = JobRules.MaxPriority, ["food"] = 0, ["build"] = 0, ["transport"] = 0, ["craft"] = JobRules.MaxPriority });
        Worker(x, 28, -4);
        Assert.True(Run(x, 900, () => GameAuthority.StoredCount(full, Coal) >= 20), $"coal although the stone is full ({GameAuthority.StoredCount(full, Coal)})");
    }

    // ---------------------------------------------------------------- collective upgrades

    const string Planks = "item.planks";

    static void Rich(World w, int n)
    {
        foreach (var item in new[] { Wood, Stone, Planks, IronRules.Bar }) w.A.Village.Add(Team, item, n);
    }

    static UpgradeOrder Order(string def, int count, int done = 0, string kind = null) => new(def, kind, done, count);
    static void Send(World w, params UpgradeOrder[] orders) => w.A.Handle(Me, new CollectiveUpgradeCommand(orders.ToList()));

    static void CollectiveOrders()
    {
        Assert.True(CollectiveRules.Parallel(0, 0) == 1 && CollectiveRules.Parallel(16, 0) == 2 && CollectiveRules.Parallel(16, 10) == 5 && CollectiveRules.Parallel(900, 0) == CollectiveRules.MaxParallel, "how many at once");
        var w = Setup();
        var tech = TechDatabase.Get(CollectiveRules.Tech);
        Assert.True(tech is { Building: "building.school", Age: "age.craft" } && ResearchPerks.Lines(CollectiveRules.Tech).Any(), "research in the school, age Handwerk");
        string mill = FoodRules.Mill;
        for (int i = 0; i < 4; i++) Add(w, mill, 12 + i * 8, 0);
        w.A.Buildings.All.Last().Tier = 1;
        var mine = Mine(w, VeinKind.Iron, 0.1, 60);
        Rich(w, 500);
        Send(w, Order(mill, 2));
        Assert.True(w.A.Buildings.All.All(b => b.Upgrade == null) && w.S.LastNotice == CollectiveRules.TextLocked, "needs the research: " + w.S.LastNotice);
        w.A.Tech.Team(Team).Researched.Add(CollectiveRules.Tech);
        var groups = CollectiveRules.Groups(w.A.Buildings.All, Team, w.A.StoreMaxLevel(Team), 40);
        string Shown() => string.Join(" | ", groups.Select(g => $"{g.Def}:{g.Kind}:{g.Done}x{g.Buildings.Count}"));
        Assert.True(groups.Single(g => g.Def == mill && g.Done == 0).Buildings.Count == 3 && groups.Single(g => g.Def == mill && g.Done == 1).Buildings.Count == 1
            && groups.Count(g => g.Def == MineRules.Mine) == 2, Shown());
        // All or nothing.
        int wood = w.Count(Wood);
        Send(w, Order(mill, 4));
        Assert.True(w.Count(Wood) == wood && w.A.Buildings.All.All(b => b.Upgrade == null) && w.S.LastNotice == CollectiveRules.TextChanged, "more than there are: " + w.S.LastNotice);
        w.A.Village.Take(Team, Planks, w.Count(Planks) - 25);
        w.Inv.Add(Planks, 60);
        Send(w, Order(mill, 3));
        Assert.True(w.Count(Planks) == 25 && w.Inv.Count(Planks) == 60 && w.A.Buildings.All.All(b => b.Upgrade == null), "the backpack does not pay");
        Assert.True(w.S.LastNotice.StartsWith("Im Dorflager fehlen: ") && w.S.LastNotice.Contains("5 Bretter"), w.S.LastNotice);
        var cost = groups.Single(g => g.Def == mill && g.Done == 0).Cost;
        Assert.Equal(25 / cost.First(c => c.Item == Planks).Amount, CollectiveRules.Affordable(cost, w.Count), "how many the store can pay");
        // The same mine cannot take two lines at once.
        var both = new List<UpgradeOrder> { Order(MineRules.Mine, 1) };
        Rich(w, 400);
        Assert.Equal(0, CollectiveRules.MaxCount(groups, groups.Single(g => g.Kind == FocusRules.Kind), both, w.Count), "one mine, one line");
        Send(w, Order(MineRules.Mine, 1), Order(MineRules.Mine, 1, 0, FocusRules.Kind));
        Assert.True(mine.Upgrade == null, "refused");
        int planks = w.Count(Planks);
        Send(w, Order(mill, 2), Order(MineRules.Mine, 1, 0, FocusRules.Kind), Order(VillageRules.House, 0));
        Assert.Equal(3, w.A.Buildings.All.Count(b => b.Upgrade != null), "ordered: " + w.S.LastNotice);
        Assert.Equal(planks - 2 * cost.First(c => c.Item == Planks).Amount - FocusRules.Cost(1).First(c => c.Item == Planks).Amount, w.Count(Planks), "paid at once");
        Assert.Equal(60, w.Inv.Count(Planks), "the backpack is untouched");
        Assert.Equal(FocusRules.Kind, mine.UpgradeKind, "the mine's focus");
        Send(w, Order("building.nothing", 1));
        w.A.Handle(Me, new CollectiveUpgradeCommand(null));
        w.A.Handle(Me, new CollectiveUpgradeCommand(new List<UpgradeOrder> { null, Order(mill, -5), Order(mill, int.MaxValue) }));
        Assert.Equal(3, w.A.Buildings.All.Count(b => b.Upgrade != null), "nonsense changes nothing");
    }

    static void CollectiveWork()
    {
        var w = Setup();
        w.A.Tech.Team(Team).Researched.Add(CollectiveRules.Tech);
        var gen = Enumerable.Range(0, 6).Select(i => Add(w, FoodRules.Mill, 10 + i * 7, 8)).ToList();
        Rich(w, 400);
        int total = w.Total(Planks);
        Send(w, Order(FoodRules.Mill, 5));
        Assert.True(gen.Take(5).All(b => b.Upgrade != null) && gen[5].Upgrade == null, "the five nearest ones");
        Assert.True(gen[0].UpgradeQueue == 0 && gen.Skip(1).Take(4).All(b => b.UpgradeQueue != 0), "one at a time without workers");
        Assert.True(gen.Skip(1).Take(3).Zip(gen.Skip(2).Take(3)).All(p => p.First.UpgradeQueue < p.Second.UpgradeQueue), "in order of the distance");
        for (int i = 0; i < 6; i++) Worker(w, 4 + i, 5);
        Jobs(w, build: JobRules.MaxPriority, transport: JobRules.MaxPriority);
        int most = 0;
        var finished = new List<long>();
        w.A.UpgradeFinished += (b, _) => finished.Add(b.Id);
        Assert.True(Run(w, 1500, () =>
        {
            most = Math.Max(most, gen.Count(b => b.Upgrade != null && b.UpgradeQueue == 0));
            return finished.Count == 5;
        }), $"all five done ({finished.Count}; {string.Join(" ", w.A.Units.All.Select(u => u.Order + ":" + u.WaitReason))})");
        Assert.True(most <= 3, $"a few at a time ({most})");
        Assert.True(gen.Take(5).All(b => UpgradeRules.Level(b) == 2 && b.UpgradeQueue == 0) && finished[0] == gen[0].Id, "level 2, the nearest first");
        Run(w, 60, () => false);
        var cost = UpgradeLines.Cost(BuildingDatabase.Get(FoodRules.Mill), null, 0);
        Assert.Equal(total - 5 * cost.First(c => c.Item == Planks).Amount, w.Total(Planks), "exactly the cost, nothing lost");
        // The hero on a waiting one starts it.
        Jobs(w);
        Send(w, Order(FoodRules.Mill, 5, 1), Order(FoodRules.Mill, 1));
        var waiting = w.A.Buildings.All.Where(b => b.UpgradeQueue != 0).OrderBy(b => b.UpgradeQueue).Last();
        var f = waiting.GetFootprint();
        w.A.UpdatePosition(Me, f.CenterX, f.Z0 - 1.0, false);
        w.C.Now += VillageRules.HeroCycle + 0.01;
        w.A.Handle(Me, new HeroBuildCommand(waiting.Id));
        Assert.Equal(0L, waiting.UpgradeQueue, "the hero's work starts it");
        // Nobody works on the started ones: after a while the next ones get their turn.
        int left = w.A.Buildings.All.Count(b => b.UpgradeQueue != 0);
        Run(w, CollectiveRules.StallSeconds + 5, () => false);
        Assert.True(w.A.Buildings.All.Count(b => b.UpgradeQueue != 0) < left || left == 0, "a stalled one does not block the line");
    }

    static void CollectiveCancel()
    {
        var w = Setup();
        w.A.Tech.Team(Team).Researched.Add(CollectiveRules.Tech);
        var all = new List<Building>();
        for (int i = 0; i < 120; i++) all.Add(Add(w, FoodRules.Mill, 10 + i % 12 * 7, 8 + i / 12 * 7));
        Rich(w, 5000);
        int planks = w.Count(Planks);
        // 0.47 (r47b): CPU time of this process, not the wall clock (it can wait for a core beside a full test run).
        var cpu0 = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
        Send(w, Order(FoodRules.Mill, 120));
        double ms = (System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime - cpu0).TotalMilliseconds;
        Assert.Equal(120, all.Count(b => b.Upgrade != null), "120 at once: " + w.S.LastNotice);
        Assert.True(ms < 500, $"cheap ({ms:0} ms)");
        Assert.Equal(119, all.Count(CollectiveRules.Queued), "waiting");
        Assert.True(StoreRules.SiteBarText(all[5], BuildingDatabase.Get(all[5].Def)).Contains("wartet"), "the bar over the building says so");
        // Loaded again: the same line.
        var copy = all.Select(b => System.Text.Json.JsonSerializer.Deserialize<Building>(System.Text.Json.JsonSerializer.Serialize(b.Clone()))).ToList();
        Assert.True(copy.Zip(all).All(p => p.First.UpgradeQueue == p.Second.UpgradeQueue && p.First.Upgrade == p.Second.Upgrade), "saved with its place");
        w.A.Handle(Me, new UpgradeBuildingCommand(all[50].Id, Cancel: true));
        Assert.True(all[50].Upgrade == null && all[50].UpgradeQueue == 0, "one cancelled");
        w.A.Handle(Me, new CollectiveUpgradeCommand(null, CancelQueued: true));
        Assert.Equal(1, all.Count(b => b.Upgrade != null), "only the started one goes on");
        Assert.Equal(planks - UpgradeLines.Cost(BuildingDatabase.Get(FoodRules.Mill), null, 0).First(c => c.Item == Planks).Amount, w.Count(Planks), "all the rest is back");
    }
}
