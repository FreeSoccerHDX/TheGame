using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.36 worker AI (agent F): felling bags carried away first, fleeing out of danger, slopes, forest protection
/// and the Holzfällerhütte, worker wait reasons.</summary>
public static class WorkerAi36Tests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("workerai36: rules and data (Holzfällerhütte, work areas, wait reason texts)", Data);
        add("workerai36: a woodcutter carries what the felled tree dropped to the store before the next tree", FellingBag);
        add("workerai36: a gatherer's area is protected; with a Holzfällerhütte automatic woodcutters fell only in its area", ForestAreas);
        add("workerai36: a bitten worker runs to a shelter away from the danger and comes back after the quiet time; a Move order wins", Flee);
        add("workerai36: wait reasons (forester without saplings, idle, sleep) are set, sent with the unit and cleared", WaitReasonsSet);
        add("workerai36: worker paths avoid steep slopes when a flat way exists (the hero's do not)", SlopePaths);
    }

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
    }

    static void LoadData()
    {
        BuildingDatabase.LoadFromJson(System.IO.File.ReadAllText(System.IO.Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(System.IO.File.ReadAllText(System.IO.Path.Combine(Program.DataFolder, "enemies.json")));
    }

    static World Setup(double px = -200, double pz = 0)
    {
        LoadData();
        var w = new World { Changes = new WorldChanges(36) { Now = 100 }, Nodes = new FakeNodes(), Sink = new Sink() };
        w.A = new GameAuthority(w.Changes, new PileStore(), w.Nodes) { Sink = w.Sink, GroundAt = (x, z) => 2f, Events = new EventBus(), EnemySpawning = false };
        w.A.Village = new VillageStore();
        w.A.AddPlayer(Me, new Inventory(24), px, pz);
        return w;
    }

    static Building Add(World w, string def, double x, double z) => w.A.Buildings.Add(new Building { Def = def, X = (int)x, Z = (int)z, Team = Team });

    static ResourceId AddTree(World w, long gx, long gz, int units = 30)
    {
        var id = new ResourceId(ResourceKind.Tree, gx, gz);
        w.Nodes.Map[id] = new NodeFacts(ResourceDatabase.Get(ResourceDatabase.BroadleafTree), gx * 4 + 2, gz * 4 + 2, 2f, units, 0f, 0.3f);
        return id;
    }

    static void Run(World w, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            w.Changes.Now += 0.05;
            w.A.Tick(0.05);
            if (until != null && until()) return;
        }
    }

    static void Wood(World w, int wood) =>
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = wood, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = 0 });

    // ---------------------------------------------------------------- tests

    static void Data()
    {
        LoadData();
        var hut = BuildingDatabase.Get(ForestryRules.WoodcutterHut);
        Assert.True(hut != null && hut.Name == "Holzfällerhütte", "the Holzfällerhütte exists");
        Assert.True(hut.WorkerSlots == 2 && JobRules.CategoryOf(hut) == JobCategory.Wood, "it employs two woodcutters");
        Assert.Equal(ForestryRules.WoodcutterRange, ForestryRules.WorkRadius(hut), "work radius");
        Assert.True(ForestryRules.AreaMovable(ForestryRules.WoodcutterHut), "its area can be moved");
        foreach (var r in new[] { WaitReasons.Saplings, WaitReasons.StoreFull, WaitReasons.NoTree, WaitReasons.Material, WaitReasons.Sleeping, WaitReasons.Fleeing })
            Assert.True(!string.IsNullOrEmpty(WaitReasons.Hint(r)), $"hint for {r}");
        var u = new Unit { Order = UnitOrder.Work, WaitReason = WaitReasons.Saplings };
        Assert.Equal("Arbeitet – Wartet auf Setzlinge", UnitRules.StatusText(u), "status text");
        Assert.True(WaitReasons.Tooltip(u).Contains('\n'), "multi-line tooltip");
        var copy = new Unit();
        copy.CopyFrom(u);
        Assert.Equal(WaitReasons.Saplings, copy.WaitReason, "mirrors copy the reason");
        var json = System.Text.Json.JsonSerializer.Serialize(new Unit { Id = 3 }, GameJson.Write);
        Assert.False(json.Contains("WaitReason"), "no reason: nothing in the JSON");
    }

    static void FellingBag()
    {
        var w = Setup();
        Add(w, VillageRules.TownCenter, 0, 0);
        var tree = AddTree(w, 3, 0, units: 2); // a small tree at (14, 2)
        AddTree(w, 4, 2, units: 30); // the next one
        Wood(w, 2);
        long id = w.A.SpawnWorker(Team, 8, 2);
        var u = w.A.Units.Get(id);
        var dep = new List<string>();
        w.A.UnitDeposited += (x, item, n, acc) => dep.Add($"{item}:{n}/{acc}");
        Run(w, 120, () => w.A.Changes.IsDepleted(tree));
        Assert.True(w.A.Changes.IsDepleted(tree), "the small tree fell");
        var bag = w.A.Piles.All.FirstOrDefault(p => Math.Abs(p.X - 14) < 3 && Math.Abs(p.Z - 2) < 3);
        Assert.True(bag != null, "the felled tree left a bag");
        string bagText = string.Join(" ", bag.Items.Select(e => $"{e.Item}:{e.Count}"));
        Assert.True(u.Order == UnitOrder.Gather, "still a woodcutter");
        Run(w, 200, () => w.A.Piles.Get(bag.Id) == null && w.A.Village.Count(Team, "item.sticks") > 0);
        Assert.True(w.A.Piles.Get(bag.Id) == null, "the woodcutter carried the whole bag away");
        Assert.True(w.A.Village.Count(Team, ForestryRules.SaplingBroadleaf) >= 1 && w.A.Village.Count(Team, "item.sticks") >= 2, $"sapling and sticks in the store: deposits {string.Join(" ", dep)}, bag {bagText}, piles now {string.Join(" ; ", w.A.Piles.All.Select(p => $"#{p.Id} {p.X:0},{p.Z:0} " + string.Join(" ", p.Items.Select(e => $"{e.Item}:{e.Count}"))))} free sticks {w.A.StorageFree(Team, "item.sticks")} bag id {bag.Id}");
    }

    static void ForestAreas()
    {
        var w = Setup();
        Add(w, VillageRules.TownCenter, 0, 0);
        var gatherer = Add(w, FoodRules.Gatherer, 10, 0);
        var near = AddTree(w, 3, 0); // (14, 2): in the gatherer's area, the nearest tree
        var outside = AddTree(w, -9, 0); // (-34, 2)
        Assert.False(w.A.TreeAllowed(Team, 14, 2, auto: true), "protected by the gatherer");
        Assert.True(w.A.TreeAllowed(2, 14, 2, auto: true), "only for the gatherer's team");
        Wood(w, 2);
        long id = w.A.SpawnWorker(Team, 6, 2);
        var u = w.A.Units.Get(id);
        Run(w, 10, () => u.Order == UnitOrder.Gather);
        Assert.Equal(UnitOrder.Gather, u.Order, "woodcutter");
        Assert.True(u.Node == outside, $"fells the tree outside the protected area: {u.Node}");
        GC.KeepAlive(gatherer);
        GC.KeepAlive(near);

        // A Holzfällerhütte: automatic woodcutters only in its area.
        var w2 = Setup();
        Add(w2, VillageRules.TownCenter, 0, 0);
        var close = AddTree(w2, 2, 0); // (10, 2)
        var hutTree = AddTree(w2, -10, 5); // (-38, 22)
        Add(w2, ForestryRules.WoodcutterHut, -38, 14);
        Assert.True(w2.A.HasWoodcutterHut(Team), "the team has a hut");
        Assert.False(w2.A.TreeAllowed(Team, 10, 2, auto: true), "outside every hut area: not for automatic woodcutters");
        Assert.True(w2.A.TreeAllowed(Team, 10, 2, auto: false), "a player's order may");
        Wood(w2, 2);
        long id2 = w2.A.SpawnWorker(Team, 6, 2);
        var u2 = w2.A.Units.Get(id2);
        Run(w2, 40, () => u2.Node != null);
        Assert.True(u2.Order is UnitOrder.Gather or UnitOrder.Work && u2.Auto && u2.Node == hutTree, $"walks to the tree in the hut's area: {u2.Order} {u2.Node}");
        // Moving the area away from every tree: the woodcutter finds none and says why.
        w2.A.Handle(Me, new SetWorkAreaCommand(w2.A.Buildings.All.First(b => b.Def == ForestryRules.WoodcutterHut).Id, -38 - 20, 14 - 10, false));
        w2.A.Handle(Me, new UnitOrderCommand(new List<long> { id2 }, UnitOrder.Idle, 0, 0, null, 0));
        w2.Changes.Now += 2;
        w2.A.JobTime += 2;
        Run(w2, 40, () => u2.WaitReason == WaitReasons.NoTreeHut);
        Assert.Equal(WaitReasons.NoTreeHut, u2.WaitReason, "idle: no tree in the hut areas");
        GC.KeepAlive(close);
    }

    static void Flee()
    {
        var w = Setup(-60, -40);
        Add(w, VillageRules.TownCenter, 0, 0);
        var store = Add(w, VillageRules.Storehouse, -40, 0);
        w.A.DangerQuietSeconds = 25;
        long id = w.A.SpawnWorker(Team, 30, 0);
        var u = w.A.Units.Get(id);
        long wolf = w.A.SpawnEnemy(CombatRules.Wolf, 33, 0, 33, 0);
        Run(w, 20, () => u.Order == UnitOrder.Flee);
        Assert.Equal(UnitOrder.Flee, u.Order, $"bitten once: runs (does not fight back); damage {u.Damage}, wolf {w.A.Units.Get(wolf)?.X:0.0} worker {u.X:0.0}");
        Assert.Equal(store.Id, u.Target, "to the storehouse far from the danger, not the town centre close to it");
        Run(w, 0.3);
        Assert.Equal(WaitReasons.Fleeing, u.WaitReason, "status: flees");
        Assert.False(w.A.Units.All.Any(o => o.Team == Team && o.Order == UnitOrder.Attack), "nobody attacks by itself");
        w.A.ClearEnemies();
        var f = store.GetFootprint();
        Run(w, 40, () => f.DistanceTo(u.X, u.Z) <= CombatRules.ShelterRadius && u.WaitReason == WaitReasons.Sheltering);
        Assert.Equal(WaitReasons.Sheltering, u.WaitReason, "waits in safety");
        Assert.True(w.A.DangerAt(Team, 33, 0), "the danger spot is still active");
        int ended = w.A.FleesEnded;
        u.Damage = 0; // healed (the test only waits for the quiet time)
        Run(w, 40, () => w.A.FleesEnded > ended);
        Assert.True(w.A.FleesEnded > ended && u.Order != UnitOrder.Flee, "back after the quiet time");
        Assert.False(w.A.DangerAt(Team, 33, 0), "danger over");
        GC.KeepAlive(wolf);

        // A Move order of the player is not interrupted by a bite.
        var w2 = Setup(-60, -40);
        Add(w2, VillageRules.TownCenter, 0, 0);
        long m = w2.A.SpawnWorker(Team, 30, 0);
        var mu = w2.A.Units.Get(m);
        w2.A.Handle(Me, new UnitOrderCommand(new List<long> { m }, UnitOrder.Move, 34, 30, null, 0));
        w2.A.SpawnEnemy(CombatRules.Wolf, 31, 3, 31, 3);
        bool bitten = false, fled = false;
        Run(w2, 8, () =>
        {
            bitten |= mu.Damage > 0;
            fled |= mu.Order == UnitOrder.Flee;
            return mu.Order != UnitOrder.Move;
        });
        Assert.True(bitten, "the wolf bit the walking worker");
        Assert.False(fled, "the Move order went on");
    }

    static void WaitReasonsSet()
    {
        var w = Setup(0, 20);
        Add(w, VillageRules.TownCenter, 0, 0);
        var forester = Add(w, FoodRules.Forester, 12, 0);
        Wood(w, 0);
        long id = w.A.SpawnWorker(Team, 10, 4);
        var u = w.A.Units.Get(id);
        w.A.Handle(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Build, 12, 0, null, forester.Id));
        Assert.Equal(UnitOrder.Work, u.Order, "employed at the forester");
        int sent0 = w.Sink.Events.Count;
        Run(w, 20, () => u.WaitReason == WaitReasons.Saplings);
        Assert.Equal(WaitReasons.Saplings, u.WaitReason, "forester without saplings: waits for saplings");
        Assert.True(w.Sink.Events.Skip(sent0).OfType<UnitUpsertEvent>().Any(e => e.Unit.Id == id && e.Unit.WaitReason == WaitReasons.Saplings), "sent with the unit");
        w.A.Handle(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Move, 30, 30, null, 0));
        Run(w, 3);
        Assert.True(u.WaitReason == null, $"a new order clears it: {u.WaitReason}");
        // Idle with every job off.
        Run(w, 40, () => u.Order == UnitOrder.Idle && u.WaitReason != null);
        Assert.Equal(WaitReasons.Looking, u.WaitReason, "just arrived: about to look for work");
        Run(w, 20, () => u.WaitReason != WaitReasons.Looking);
        Assert.Equal(WaitReasons.AllOff, u.WaitReason, "idle, every job off");
    }

    static void SlopePaths()
    {
        // A steep (but walkable) ridge across the direct line; a flat way around it.
        static float Ground(double x, double z) => Math.Abs(z) < 6 && x > 4 && x < 16 ? (float)(Math.Max(0, 3 - Math.Abs(x - 10)) * 0.75) : 0f;
        NavWorld World(float cost) => new() { Ground = Ground, Radius = 0.25f, WaterLevel = -10, SlopeCost = cost };
        double Highest(NavSearch s)
        {
            double h = 0, x = 0, z = 0;
            foreach (var p in s.Path)
            {
                for (int i = 0; i <= 10; i++) h = Math.Max(h, Ground(x + (p.X - x) * i / 10, z + (p.Z - z) * i / 10));
                (x, z) = (p.X, p.Z);
            }
            return h;
        }
        var hero = NavSearch.Run(World(0), 0, 0, 0, 0, false, 20, 0);
        var worker = NavSearch.Run(World(3), 0, 0, 0, 0, false, 20, 0);
        Assert.True(hero.Status == NavStatus.Found && worker.Status == NavStatus.Found, $"both found: {hero.Status} {worker.Status}");
        Assert.True(Highest(hero) > 1.5, $"the hero walks over the ridge: {Highest(hero):0.0}");
        Assert.True(Highest(worker) < 0.5, $"the worker goes around it: {Highest(worker):0.0} m high, {worker.Length:0} m long");
    }
}
