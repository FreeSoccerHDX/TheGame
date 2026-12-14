using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>Food chain and forestry (0.12, stage 32): field, mill, fisher, hunter, gatherer, forester, save/load, food values.</summary>
public static class FoodTests
{
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("food: data – items with food values, six buildings with workers, storage and categories", Data);
        add("food: deposit converts bread, fish, Jagdfleisch and apples into Nahrung; grain stays grain", Deposit);
        add("food: field is sown by its worker, grows through the stages over game time, harvest puts grain into its storage", FieldGrowth);
        add("food: field without a worker is not sown", FieldNeedsWorker);
        add("food: mill turns 6 grain into 1 bread in 30 s only while a worker is employed (inside the mill); the sail state follows", MillConversion);
        add("food: fisher's hut needs water; the fisher brings fish until the waters are empty, then they come back", FisherYieldAndDepletion);
        add("food: hunter brings Jagdfleisch from the surroundings until the game is depleted", HunterYieldAndDepletion);
        add("food: gatherer picks apples from broadleaf trees without felling them; a picked tree rests", GathererApples);
        add("food: forester plants saplings from his storage on free ground in his area; they grow into trees (NodeChangedEvent, WorldChanges)", ForesterPlantsAndGrows);
        add("food: the job board staffs the workplaces; carriers bring the field's grain into the mill and the produce to the stockpile", JobBoardChain);
        add("food: far from every player (coarse simulation) the chain field -> mill -> stockpile still produces", JobBoardChainFar); // 0.12 many units
        add("food: field, mill and forester state survive a save/load round trip and the network clone", SaveLoad);
    }

    // ---------------------------------------------------------------- fixtures

    sealed class FakeNodes : INodeLookup
    {
        public readonly Dictionary<ResourceId, NodeFacts> Map = new();
        public bool TryGet(ResourceId id, out NodeFacts facts) => Map.TryGetValue(id, out facts);
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) =>
            Map.Where(kv => Math.Sqrt((kv.Value.X - x) * (kv.Value.X - x) + (kv.Value.Z - z) * (kv.Value.Z - z)) <= radius + kv.Value.ReachRadius)
               .Select(kv => (kv.Key, kv.Value)).ToList();
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    sealed class World
    {
        public WorldChanges Changes;
        public FakeNodes Nodes;
        public GameAuthority A;
        public Sink Sink;
        public readonly List<(string Item, int Count)> Produced = new();
    }

    /// <param name="far">No player near: every worker runs the coarse far-away simulation (0.12 many units).</param>
    static World Setup(Func<double, double, float> ground = null, bool far = false)
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var w = new World { Changes = new WorldChanges(7) { Now = 1000 }, Nodes = new FakeNodes(), Sink = new Sink() };
        w.A = new GameAuthority(w.Changes, new PileStore(), w.Nodes) { Sink = w.Sink, GroundAt = ground ?? ((x, z) => 2f) };
        if (!far) w.A.AddPlayer(NetConst.HostNetId, new Inventory(24), 0, 0); // a player close by: full simulation
        Priorities(w, food: JobRules.MaxPriority);
        w.A.FoodProduced += (b, item, n) => w.Produced.Add((item, n));
        return w;
    }

    static void Priorities(World w, int food = 0, int transport = 0) =>
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = food, ["build"] = 0, ["transport"] = transport });

    /// <summary>A food building and an idle worker next to it; the job board employs the worker (priority "food").</summary>
    static (Building B, Unit U) Employ(World w, string def, int x, int z)
    {
        var b = w.A.Buildings.Add(new Building { Def = def, X = x, Z = z, Team = Team });
        var f = b.GetFootprint();
        long id = w.A.SpawnWorker(Team, f.CenterX, f.Z0 - 1.0);
        return (b, w.A.Units.Get(id));
    }

    /// <summary>Food priority off and the worker sent idle: nobody works at the food buildings.</summary>
    static void NoWorkers(World w, Unit u)
    {
        Priorities(w);
        w.A.OrderUnits(NetConst.HostNetId, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Idle, 0, 0));
    }

    static void Run(World w, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.1)
        {
            w.Changes.Now += 0.1;
            w.A.Tick(0.1);
            if (until != null && until()) return;
        }
    }

    static int Stored(Building b, string item) => GameAuthority.StoredCount(b, item);

    static ResourceId AddTree(World w, long gx, long gz, double x, double z, string def = ResourceDatabase.BroadleafTree)
    {
        var id = new ResourceId(ResourceKind.Tree, gx, gz);
        w.Nodes.Map[id] = new NodeFacts(ResourceDatabase.Get(def), x, z, 2f, 5, 0f, 0.3f);
        return id;
    }

    // ---------------------------------------------------------------- tests

    static void Data()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        Assert.Equal(0, BuildingDatabase.Warnings.Count, "warnings: " + string.Join("; ", BuildingDatabase.Warnings));
        Assert.Equal("Getreide", ItemDatabase.Get(FoodRules.Grain)?.Name, "grain");
        Assert.Equal("Brot", ItemDatabase.Get(FoodRules.Bread)?.Name, "bread");
        Assert.Equal("Fisch", ItemDatabase.Get(FoodRules.Fish)?.Name, "fish");
        Assert.Equal("Jagdfleisch", ItemDatabase.Get(FoodRules.Venison)?.Name, "game meat");
        foreach (var id in FoodRules.Workplaces)
        {
            var def = BuildingDatabase.Get(id);
            Assert.True(def != null, $"{id} defined");
            Assert.True(def.Category == (id == FoodRules.Forester ? "Produktion" /* 0.39 */ : id == FoodRules.Fisher ? WaterRules.Category /* 0.40 */ : FoodRules.Category), $"{id} category {def.Category}");
            Assert.True(def.Cost.Count > 0 && VillageRules.BuildSeconds(def) > 0, $"{id} has a cost and a build time");
            Assert.True(File.Exists(Path.Combine(Program.DataFolder, "..", "assets", "icons", def.Icon)), $"{id} icon {def.Icon}");
            if (id != FoodRules.Forester) Assert.True(def.StorageSlots > 0, $"{id} stores its produce");
        }
        var field = BuildingDatabase.Get(FoodRules.Field);
        Assert.True(field.SizeX == 4 && field.SizeZ == 4 && field.StepHeight > 0, "field 4×4, walkable");
        foreach (var item in new[] { FoodRules.Grain, FoodRules.Bread, FoodRules.Fish, FoodRules.Venison })
            Assert.True(File.Exists(Path.Combine(Program.DataFolder, "..", "assets", "icons", ItemDatabase.Get(item).Icon)), $"{item} icon");
        // Pine nuts are no longer produced (old saves keep loading them).
        Assert.True(ItemDatabase.Get("item.pine_nuts") != null, "pine nuts still known");
        Assert.False(ResourceDatabase.Get(ResourceDatabase.ConiferTree).OnDepleted.Any(d => d.Item == "item.pine_nuts"), "conifers drop no pine nuts");
    }

    static void Deposit()
    {
        var w = Setup();
        Assert.Equal(2, w.A.VillageDeposit(Team, FoodRules.Bread, 2), "bread");
        Assert.Equal(1, w.A.VillageDeposit(Team, FoodRules.Fish, 1), "fish");
        Assert.Equal(1, w.A.VillageDeposit(Team, FoodRules.Venison, 1), "meat");
        Assert.Equal(1, w.A.VillageDeposit(Team, FoodRules.Apple, 1), "apple");
        Assert.Equal(2 * 30 + 15 + 25 + 12, w.A.VillageCount(Team, VillageRules.Food), "Nahrung from food values");
        Assert.Equal(4, w.A.VillageDeposit(Team, FoodRules.Grain, 4), "grain");
        Assert.Equal(4, w.A.VillageCount(Team, FoodRules.Grain), "grain stays an item");
    }

    static void FieldGrowth()
    {
        var w = Setup();
        var (field, u) = Employ(w, FoodRules.Field, 0, 0);
        Assert.Equal(0, FoodRules.FieldStage(field.Food, w.Changes.Now), "bare at first");
        Run(w, 40, () => field.Food?.Sown > 0);
        Assert.True(field.Food?.Sown > 0, "sown by the worker");
        Assert.Equal(1, field.Food.Stage, "stage 1 after sowing");
        var seen = new HashSet<int> { field.Food.Stage };
        Run(w, FoodRules.GrowSeconds + 2, () =>
        {
            seen.Add(field.Food.Stage);
            return field.Food.Stage == FoodRules.RipeStage;
        });
        Assert.True(seen.SetEquals(new[] { 1, 2, 3, 4 }), "stages 1..4 seen: " + string.Join(",", seen));
        Assert.True(w.Sink.Events.OfType<BuildingUpsertEvent>().Any(e => e.Building.Id == field.Id && e.Building.Food?.Stage == 2), "stage change is broadcast");
        Assert.Equal(0, Stored(field, FoodRules.Grain), "no grain before the harvest");
        Run(w, 40, () => Stored(field, FoodRules.Grain) > 0);
        Assert.Equal(FoodRules.GrainPerHarvest, Stored(field, FoodRules.Grain), "grain in the field's storage");
        Assert.Equal(0, w.A.VillageCount(Team, FoodRules.Grain), "not directly in the stockpile");
        Run(w, 2);
        Assert.True(field.Food.Stage <= 1, "bare or sown again after the harvest");
        Assert.True(w.Produced.Contains((FoodRules.Grain, FoodRules.GrainPerHarvest)), "FoodProduced raised");
    }

    static void FieldNeedsWorker()
    {
        var w = Setup();
        Priorities(w); // food "Aus": the idle worker is not employed
        var (field, u) = Employ(w, FoodRules.Field, 0, 0);
        Run(w, 30);
        Assert.True((field.Food?.Sown ?? 0) <= 0, "not sown without a worker");
        Assert.Equal(UnitOrder.Idle, u.Order, "worker stays idle");
        Assert.Equal(0, w.A.WorkersAt(field.Id), "nobody at the field");
        // A construction site does not work either.
        Priorities(w, food: JobRules.MaxPriority);
        field.Construction = 0f;
        Run(w, 30);
        Assert.True((field.Food?.Sown ?? 0) <= 0, "not sown while a site");
    }

    static void MillConversion()
    {
        var w = Setup();
        Priorities(w);
        var (mill, u) = Employ(w, FoodRules.Mill, 0, 0);
        int grain = 2 * FoodRules.GrainPerBread + 1; // 0.34: 6 per bread
        Assert.Equal(grain, w.A.InsertInto(mill, FoodRules.Grain, grain), "carriers bring grain");
        Run(w, 20);
        Assert.Equal(0, Stored(mill, FoodRules.Bread), "no bread without a worker");
        Assert.Equal(grain, Stored(mill, FoodRules.Grain), "grain untouched");
        bool inside = false;
        Priorities(w, food: JobRules.MaxPriority);
        Run(w, 30, () => mill.Food?.Working == true);
        Assert.True(u.Order == UnitOrder.Work && u.Target == mill.Id && u.Auto, "the job board employed the miller");
        Assert.Equal(1, w.A.WorkersAt(mill.Id), "WorkersAt");
        Assert.True(mill.Food?.Working == true, "the miller works (sail turns)");
        Run(w, 2 * FoodRules.MillSeconds + 20, () =>
        {
            inside |= u.Activity == UnitActivity.Inside;
            return Stored(mill, FoodRules.Grain) <= 1;
        });
        Assert.True(inside, "0.15: the miller grinds inside the mill");
        Assert.Equal(1, Stored(mill, FoodRules.Grain), "12 grain used (6 per bread), 1 left");
        Run(w, 3);
        Assert.False(mill.Food.Working, "stops with too little grain");
        Assert.True(u.Activity != UnitActivity.Inside, "0.15: he came out");
        Assert.Equal(2, w.Produced.Where(p => p.Item == FoodRules.Bread).Sum(p => p.Count), "2 bread from 13 grain");
    }

    static void FisherYieldAndDepletion()
    {
        // 0.40: a pond west of x = 0, too small for boats: fishing from the bank as before (with boats: Fishing40Tests).
        var w = Setup((x, z) => x is > -9 and < 0 && Math.Abs(z - 1) < 8 ? -2f : 2f);
        var def = BuildingDatabase.Get(FoodRules.Fisher);
        Assert.Equal(null, GameAuthority.PlacementProblem(def, 2, 0, 0, w.A.GroundAt, null, null, null), "at the shore");
        Assert.Equal(FoodRules.TextNeedsWater, GameAuthority.PlacementProblem(def, 30, 0, 0, w.A.GroundAt, null, null, null), "far from water");
        var (hut, u) = Employ(w, FoodRules.Fisher, 2, 0);
        bool sawCarry = false, sawShore = false;
        Run(w, 40, () =>
        {
            sawCarry |= u.Carry == FoodRules.Fish;
            sawShore |= u.X < 1.5;
            return Stored(hut, FoodRules.Fish) > 0;
        });
        Assert.True(sawShore && sawCarry, $"walked to the shore and carried fish home (shore {sawShore}, carry {sawCarry})");
        Assert.Equal(FoodRules.FishPerTrip, Stored(hut, FoodRules.Fish), "one catch in the hut's storage");
        // Fish until the waters are empty (more trips than the stock allows in this time).
        Run(w, 300);
        int caught = Stored(hut, FoodRules.Fish);
        double regenMax = FoodRules.FishRegenPerMinute * (340 / 60.0);
        Assert.True(caught <= FoodRules.FishStock + regenMax + FoodRules.FishPerTrip, $"limited by the stock: {caught}");
        Assert.True(caught >= FoodRules.FishStock - FoodRules.FishPerTrip, $"fished most of the stock: {caught}");
        Assert.True(FoodRules.StockLeft(hut.Food, FoodRules.FishStock, FoodRules.FishRegenPerMinute, w.Changes.Now) < FoodRules.FishPerTrip + 1, "waters nearly empty");
        // Nobody works: the fish come back.
        NoWorkers(w, u);
        w.Changes.Now += 600;
        Assert.True(FoodRules.StockLeft(hut.Food, FoodRules.FishStock, FoodRules.FishRegenPerMinute, w.Changes.Now) >= 18, "fish came back");
    }

    static void HunterYieldAndDepletion()
    {
        var w = Setup();
        var (lodge, u) = Employ(w, FoodRules.Hunter, 0, 0);
        double far = 0;
        Run(w, 60, () =>
        {
            far = Math.Max(far, Math.Sqrt((u.X - 1) * (u.X - 1) + (u.Z - 1) * (u.Z - 1)));
            return Stored(lodge, FoodRules.Venison) > 0;
        });
        Assert.True(far >= FoodRules.HuntMin - 2, $"roamed into the surroundings ({far:0.0} m)");
        Assert.Equal(FoodRules.VenisonPerTrip, Stored(lodge, FoodRules.Venison), "Jagdfleisch in the lodge");
        Run(w, 600);
        int got = Stored(lodge, FoodRules.Venison);
        Assert.True(got <= FoodRules.GameStock + FoodRules.GameRegenPerMinute * 11 + FoodRules.VenisonPerTrip, $"limited by the game: {got}");
        Assert.True(got >= FoodRules.GameStock - FoodRules.VenisonPerTrip, $"hunted the game: {got}");
    }

    static void GathererApples()
    {
        var w = Setup();
        var t1 = AddTree(w, 2, 0, 9, 1);
        var t2 = AddTree(w, 3, 0, 13, 1);
        AddTree(w, 4, 0, 6, 6, ResourceDatabase.ConiferTree);
        var (hut, _) = Employ(w, FoodRules.Gatherer, 0, 0);
        Run(w, 60, () => Stored(hut, FoodRules.Apple) >= 2 * FoodRules.ApplesPerTree);
        Assert.Equal(2 * FoodRules.ApplesPerTree, Stored(hut, FoodRules.Apple), "apples from two broadleaf trees");
        Assert.False(w.Changes.IsDepleted(t1) || w.Changes.IsDepleted(t2), "trees still stand");
        Run(w, 40);
        Assert.Equal(2 * FoodRules.ApplesPerTree, Stored(hut, FoodRules.Apple), "picked trees rest, the conifer has no apples");
        Assert.True(hut.Food.Picked.Count == 2, "two trees remembered");
        Run(w, FoodRules.TreeRegrowSeconds + 30, () => Stored(hut, FoodRules.Apple) > 2 * FoodRules.ApplesPerTree);
        Assert.True(Stored(hut, FoodRules.Apple) > 2 * FoodRules.ApplesPerTree, "trees bear again later");
    }

    static void ForesterPlantsAndGrows()
    {
        // 0.13: the forester plants saplings from his storage on free ground anywhere in his work area.
        var w = Setup();
        var standing = AddTree(w, 1, 3, 4.5, 12.5);
        var felled = AddTree(w, 2, 2, 8.5, 8.5);
        w.Changes.Harvest(felled, 5, 0f, 5); // a fresh stump: not free yet
        w.A.Buildings.Add(new Building { Def = "building.chest", X = 12, Z = 3 });
        var (forester, fu) = Employ(w, FoodRules.Forester, 0, 0);
        var planted = new List<ResourceId>();
        w.A.SaplingPlanted += (b, id) => planted.Add(id);
        Run(w, 30);
        Assert.Equal(0, planted.Count, "no saplings in the storage: nothing is planted (none are invented)");
        w.A.InsertInto(forester, ForestryRules.SaplingBroadleaf, 2);
        w.A.InsertInto(forester, ForestryRules.SaplingConifer, 1);
        Run(w, 120, () => planted.Count >= 3);
        Assert.Equal(3, planted.Count, "three saplings planted: " + string.Join(",", planted));
        Assert.Equal(0, Stored(forester, ForestryRules.SaplingBroadleaf) + Stored(forester, ForestryRules.SaplingConifer), "the saplings were taken from the storage");
        var (cx, cz) = ForestryRules.AreaCentre(forester);
        var plants = planted.Select(id => (Id: id, P: w.Changes.TryGet(id, out var st) ? st.Plant : null)).ToList();
        Assert.True(plants.All(p => p.P != null && !p.P.Grown), "saplings stored in WorldChanges");
        Assert.True(planted.Distinct().Count() == 3 && !planted.Contains(standing) && !planted.Contains(felled), "new spots, not on a standing tree or a fresh stump");
        Assert.True(plants.All(p => Math.Sqrt((p.P.X - cx) * (p.P.X - cx) + (p.P.Z - cz) * (p.P.Z - cz)) <= FoodRules.ForestRange), "inside the work area");
        Assert.True(plants.All(p => plants.All(q => q.Id == p.Id || Math.Sqrt((p.P.X - q.P.X) * (p.P.X - q.P.X) + (p.P.Z - q.P.Z) * (p.P.Z - q.P.Z)) >= ForestryRules.TreeSpacing)), "saplings keep their spacing");
        Assert.True(plants.All(p => w.A.Buildings.All.All(o => o.GetFootprint().DistanceTo(p.P.X, p.P.Z) >= ForestryRules.BuildingSpacing)), "not on buildings");
        Assert.Equal(1, plants.Count(p => p.P.Conifer), "one conifer from the conifer sapling");
        Assert.True(w.Sink.Events.OfType<NodeChangedEvent>().Count(e => planted.Contains(e.Node) && e.State?.Plant != null) >= 3, "clients are told");
        Assert.True(w.A.FoodStatus(forester).StartsWith("3 Setzlinge wachsen"), "status: " + w.A.FoodStatus(forester));
        var grown = new List<ResourceId>();
        w.A.TreeGrown += (b, id) => grown.Add(id);
        NoWorkers(w, fu); // growing needs no worker
        Run(w, FoodRules.SaplingGrowSeconds + 5, () => grown.Count >= 3);
        Assert.Equal(3, grown.Count, "grown into trees");
        Assert.True(planted.All(id => w.Changes.TryGet(id, out var st) && st.Plant.Grown && st.Status == NodeStatus.Active && st.Units >= 1), "standing planted trees");
        Assert.True(w.Changes.HasUnsavedChanges, "region marked for saving");
    }

    static void JobBoardChain() => JobBoardChain(far: false);
    static void JobBoardChainFar() => JobBoardChain(far: true);

    /// <summary>0.15: one harvest (10 grain) makes one bread at 8 grain per bread; the run sees at least two.</summary>
    const int MinBread = 2;

    static void JobBoardChain(bool far)
    {
        var w = Setup(far: far);
        w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -14, Z = 0, Team = Team });
        var field = w.A.Buildings.Add(new Building { Def = FoodRules.Field, X = 0, Z = 0, Team = Team });
        var mill = w.A.Buildings.Add(new Building { Def = FoodRules.Mill, X = 0, Z = 8, Team = Team });
        field.Food = new FoodState { Sown = w.Changes.Now - FoodRules.GrowSeconds - 1 }; // ripe
        var ids = new List<long>();
        for (int i = 0; i < 4; i++) ids.Add(w.A.SpawnWorker(Team, -4 + i * 1.5, 5));
        Priorities(w, food: JobRules.MaxPriority, transport: JobRules.MaxPriority);
        int food0 = w.A.VillageCount(Team, VillageRules.Food);
        bool grainIn = false, breadOut = false, farmer = false, miller = false;
        Run(w, 400, () =>
        {
            farmer |= w.A.WorkersAt(field.Id) == 1;
            miller |= w.A.WorkersAt(mill.Id) == 1;
            foreach (var u in w.A.Units.All)
            {
                if (u.Order != UnitOrder.Carry || u.CarryCount <= 0) continue;
                grainIn |= u.Target == mill.Id && u.Carry == FoodRules.Grain;
                breadOut |= u.Target == 0 && u.Source == mill.Id && u.Carry == FoodRules.Bread;
            }
            // 0.15: the miller also comes out of the mill and carries the bread himself (GameAuthority.MillWork.cs).
            foreach (var u in w.A.Units.All)
                breadOut |= u.Order == UnitOrder.Work && u.Target == mill.Id && u.Carry == FoodRules.Bread && u.CarryCount > 0;
            if (far) return w.Produced.Count(p => p.Item == FoodRules.Bread) >= MinBread && w.A.VillageCount(Team, VillageRules.Food) > food0;
            return grainIn && breadOut && w.A.VillageCount(Team, VillageRules.Food) > food0;
        });
        Assert.True(farmer && miller, $"farmer {farmer} and miller {miller} employed by the board");
        Assert.True(w.Produced.Any(p => p.Item == FoodRules.Grain), "harvest by the employed farmer");
        if (!far) Assert.True(grainIn, "a carrier brought grain into the mill");
        Assert.True(w.Produced.Count(p => p.Item == FoodRules.Bread) >= (far ? MinBread : 1), "bread baked: " + w.Produced.Count(p => p.Item == FoodRules.Bread));
        if (!far) Assert.True(breadOut, "a carrier (or the miller, 0.15) took bread to the store");
        else Assert.True(w.A.UnitStats.CoarseUnits > 0, "the workers ran the coarse simulation");
        Assert.True(w.A.VillageCount(Team, VillageRules.Food) > food0, "Nahrung rose in the stockpile");
        Assert.True(ids.All(id => w.A.Units.Get(id)?.Auto == true || w.A.Units.Get(id)?.Order == UnitOrder.Idle), "all workers ran through the board");
    }

    static void SaveLoad()
    {
        var store = new BuildingStore();
        var field = store.Add(new Building { Def = FoodRules.Field, X = 1, Z = 2, Food = new FoodState { Sown = 1234.5, Stage = 2 } });
        var mill = store.Add(new Building { Def = FoodRules.Mill, X = 9, Z = 2, Food = new FoodState { Progress = 2.5, Working = true } });
        var fo = store.Add(new Building
        {
            Def = FoodRules.Forester, X = 20, Z = 2,
            Food = new FoodState { PlantBonus = 1.5, BonusConifer = true, Picked = new List<PickedTree> { new() { Node = "T:3,4", At = 99 } } },
        });
        var hut = store.Add(new Building { Def = FoodRules.Fisher, X = 30, Z = 2, Food = new FoodState { Stock = 7.5, StockTime = 50 } });
        string folder = Program.NewTempFolder("food_save");
        store.Save(folder);
        Assert.True(store.LastError == null, $"save: {store.LastError}");
        var back = new BuildingStore();
        back.Load(folder);
        Assert.Near(1234.5, back.Get(field.Id).Food.Sown, 1e-9, "sown time");
        Assert.Equal(2, back.Get(field.Id).Food.Stage, "stage");
        Assert.Near(2.5, back.Get(mill.Id).Food.Progress, 1e-9, "mill progress");
        var sf = back.Get(fo.Id).Food;
        Assert.True(sf.PlantBonus == 1.5 && sf.BonusConifer && sf.Picked.Single().At == 99, "saved trees of the forester");
        Assert.Near(7.5, back.Get(hut.Id).Food.Stock, 1e-9, "fish stock");
        var clone = fo.Clone();
        clone.Food.Picked[0].At = 3;
        Assert.True(fo.Food.Picked[0].At == 99 && clone.Food.PlantBonus == 1.5, "clone is deep");
        Assert.Equal(-1.0, new FoodState().Stock, "untouched stock");
    }
}
