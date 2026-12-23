using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>Workers sent by hand: places at every workplace (woodcutter hut), reasons of refused orders, the order in which a
/// line is built, the forester's area and yield.</summary>
public static class WorkOrderTests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("workorders: a woodcutter hut employs workers on every level; they fell its trees, stay, and wait without a tree", HutWork);
        add("workorders: an order takes an automatic worker's place but not a placed one's; the refusal names him at the spot", Places);
        add("workorders: refused orders and idle workers always have a reason", Reasons);
        add("workorders: workers take the nearest segment of a line, then the nearest to the last", LineOrder);
        add("workorders: the board gives a workplace to the idle worker next to it, not to the first one in the queue", NearestWorker);
        add("workorders: a forester fills his area without a cap; a sapling yields 1, 1.5 and 2 trees", ForesterFills);
    }

    sealed class FakeNodes : INodeLookup
    {
        public readonly Dictionary<ResourceId, NodeFacts> Map = new();
        public bool TryGet(ResourceId id, out NodeFacts facts) => Map.TryGetValue(id, out facts);
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) =>
            Map.Where(kv => Math.Sqrt((kv.Value.X - x) * (kv.Value.X - x) + (kv.Value.Z - z) * (kv.Value.Z - z)) <= radius + kv.Value.ReachRadius).Select(kv => (kv.Key, kv.Value)).ToList();
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public readonly List<(int Net, OrderNoteEvent Note)> Notes = new();
        public void Send(int netId, GameEvent e)
        {
            Events.Add(e);
            if (e is OrderNoteEvent n) Notes.Add((netId, n));
        }
        public void Broadcast(GameEvent e) => Events.Add(e);
        public OrderNoteEvent Last => Notes.Count > 0 ? Notes[^1].Note : null;
    }

    sealed class World
    {
        public WorldChanges Changes;
        public FakeNodes Nodes = new();
        public GameAuthority A;
        public Sink Sink = new();
    }

    static World Setup(int level = 2, bool jobs = false)
    {
        BuildingDatabase.LoadFromJson(System.IO.File.ReadAllText(System.IO.Path.Combine(Program.DataFolder, "buildings.json")));
        var w = new World { Changes = new WorldChanges(41) { Now = 100 } };
        w.A = new GameAuthority(w.Changes, new PileStore(), w.Nodes) { Sink = w.Sink, GroundAt = (x, z) => 2f, Events = new EventBus(), EnemySpawning = false, Village = new VillageStore(), WorkerStart = level };
        w.A.AddPlayer(Me, new Inventory(24), -100, 0);
        if (!jobs) w.A.SetJobPriorities(Team, JobRules.OffPriorities);
        return w;
    }

    static Building Add(World w, string def, int x, int z, int team = Team, float? site = null) =>
        w.A.Buildings.Add(new Building { Def = def, X = x, Z = z, Team = team, Construction = site });

    static ResourceId Tree(World w, double x, double z, int units = 3)
    {
        var id = ForestryRules.CellOf(x, z);
        w.Nodes.Map[id] = new NodeFacts(ResourceDatabase.Get(ResourceDatabase.BroadleafTree), x, z, 2f, units, 0f, 0.3f);
        return id;
    }

    static void Run(World w, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds && until?.Invoke() != true; t += 1 / 30.0)
        {
            w.Changes.Now += 1 / 30.0;
            w.A.Tick(1 / 30.0);
        }
    }

    static void Order(World w, Building b, params long[] ids)
    {
        var f = b.GetFootprint();
        w.A.Handle(Me, new UnitOrderCommand(ids.ToList(), UnitOrder.Build, f.CenterX, f.CenterZ, null, b.Id));
    }

    static void NearestWorker()
    {
        var w = Setup(2, jobs: true);
        Add(w, VillageRules.TownCenter, -20, 0);
        w.A.SetJobPriorities(Team, JobRules.OffPriorities);
        var far = w.A.SpawnWorker(Team, 100, 0);
        var near = w.A.SpawnWorker(Team, 8, 8);
        Run(w, 1);
        var hut = Add(w, ForestryRules.WoodcutterHut, 0, 0);
        Tree(w, 12, 2);
        Tree(w, 12, 8);
        var on = new Dictionary<string, int>(JobRules.OffPriorities);
        on[JobRules.KeyOf(JobCategory.Wood)] = JobRules.VeryHigh;
        w.A.SetJobPriorities(Team, on);
        Order(w, hut, w.A.SpawnWorker(Team, 4, 10)); // one of the two places is taken
        Run(w, 30, () => w.A.Units.All.Count(u => u.Order == UnitOrder.Work) == 2);
        Assert.True(w.A.Units.Get(near) is { Order: UnitOrder.Work } n && n.Target == hut.Id, "the near worker has the place");
        Assert.True(w.A.Units.Get(far).Order != UnitOrder.Work, "the far one stays free");
    }

    static void HutWork()
    {
        foreach (int level in new[] { 0, 1, 2 })
        {
            var w = Setup(level);
            Add(w, VillageRules.TownCenter, -20, 0);
            var hut = Add(w, ForestryRules.WoodcutterHut, 0, 0);
            var def = BuildingDatabase.Get(hut.Def);
            Assert.Equal(2, UpgradeRules.WorkerSlots(hut, def), "two places");
            Assert.True(UpgradeRules.CanUpgrade(def) && UpgradeRules.WorkerSlots(new Building { Def = hut.Def, Tier = 1 }, def) == 3 && JobRules.CategoryOf(def) == JobCategory.Wood, "one more per level, a wood job");
            var near = new[] { Tree(w, 12, 2), Tree(w, 12, 8), Tree(w, 8, 14) };
            var far = Tree(w, 60, 2); // outside of the area
            var u = w.A.Units.Get(w.A.SpawnWorker(Team, 6, 6));
            Order(w, hut, u.Id);
            Assert.True(u.Order == UnitOrder.Work && u.Target == hut.Id && !u.Auto, $"level {level}: employed at once");
            bool left = false, axe = false;
            Run(w, 400, () =>
            {
                left |= u.Order != UnitOrder.Work || u.Target != hut.Id;
                axe |= u.Node != null && !u.Delivering && UnitRules.StatusText(u).StartsWith("Holz fällen") && UnitRules.ToolFor(u) == "axe";
                return near.All(w.Changes.IsDepleted) && u.WaitReason == WaitReasons.NoTree;
            });
            Assert.False(left, $"level {level}: stays employed through several loads");
            Assert.True(near.All(w.Changes.IsDepleted) && !w.Changes.IsDepleted(far), $"level {level}: felled the trees of the area only");
            Assert.True(axe, $"level {level}: shown felling with the axe");
            Assert.True(w.A.Village.Count(Team, "item.wood") >= 9 && u.CarryCount == 0, $"level {level}: the wood is in the store ({w.A.Village.Count(Team, "item.wood")})");
            Assert.Equal(WaitReasons.NoTree, u.WaitReason, $"level {level}: says why he waits");
            Run(w, 15);
            Assert.True(hut.GetFootprint().DistanceTo(u.X, u.Z) < 3, $"level {level}: waits at the hut");
            // A tree grows: planted trees clear the cached lists, a new natural one needs a moved area here.
            var fresh = Tree(w, 4, -14);
            w.A.Handle(Me, new SetWorkAreaCommand(hut.Id, 2.5, 0.5));
            Run(w, 60, () => u.Node == fresh);
            Assert.True(u.Node == fresh && u.WaitReason != WaitReasons.NoTree, $"level {level}: goes on when a tree is ready");
        }
        // The job board fills the places too, unless there is nothing to fell.
        var j = Setup(jobs: true);
        j.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 2 });
        Add(j, VillageRules.TownCenter, -20, 0);
        var h2 = Add(j, ForestryRules.WoodcutterHut, 0, 0);
        var idle = j.A.Units.Get(j.A.SpawnWorker(Team, 6, 6));
        Run(j, 12);
        Assert.True(idle.Order == UnitOrder.Idle && idle.WaitReason != null, $"no tree: nobody is sent there ({idle.Order}, {idle.WaitReason})");
        for (int i = 0; i < 6; i++) Tree(j, 10 + i * 4, 12, 30);
        j.A.Handle(Me, new SetWorkAreaCommand(h2.Id, 2.5, 0.5));
        Run(j, 20, () => idle.Node != null);
        Assert.True(idle.Node != null && idle.Auto, "an automatic worker fells there");
    }

    static void Places()
    {
        var w = Setup(jobs: true);
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["food"] = 2 });
        var field = Add(w, FoodRules.Field, 0, 0);
        int slots = BuildingDatabase.Get(FoodRules.Field).WorkerSlots;
        for (int i = 0; i < slots; i++) w.A.SpawnWorker(Team, 8 + i, 8);
        Run(w, 10, () => w.A.Units.All.Count(u => u.Order == UnitOrder.Work) == slots);
        Assert.True(w.A.Units.All.All(u => u.Order == UnitOrder.Work && u.Auto), "the board filled the field");
        w.A.SetWorkerMind(Me, w.A.Units.All.Select(u => u.Id).ToList(), -1);
        var mine = new List<long>();
        for (int i = 0; i < slots; i++)
        {
            long id = w.A.SpawnWorker(Team, 20, 8 + i);
            mine.Add(id);
            Order(w, field, id);
            Assert.True(w.A.Units.Get(id) is { Order: UnitOrder.Work, Auto: false }, "the ordered worker got a place");
        }
        Assert.Equal(slots, w.A.OrderDisplaceCount, "each took the place of an automatic one");
        Assert.Equal(slots, w.A.Units.All.Count(u => u.Order == UnitOrder.Work), "never more workers than places");
        w.Sink.Notes.Clear();
        long extra = w.A.SpawnWorker(Team, 22, 22);
        Order(w, field, extra);
        var note = w.Sink.Notes.Select(n => n.Note).FirstOrDefault(n => OrderReasons.IsTaken(n.Text));
        Assert.True(note != null && note.Text.Contains(GnomeNames.Of(mine[0])) && w.Sink.Notes.All(n => n.Net == Me), $"refused, names who is there: {w.Sink.Last?.Text}");
        var ff = field.GetFootprint();
        Assert.True(Math.Abs(note.X - ff.CenterX) < 1 && Math.Abs(note.Z - ff.CenterZ) < 1, "at the field");
        var eu = w.A.Units.Get(extra);
        Run(w, 3);
        Assert.Equal(note.Text, eu.WaitReason, "the worker says it on the way");
        Run(w, 20, () => eu.Order == UnitOrder.Idle);
        Run(w, 2);
        Assert.True(UnitRules.StatusText(eu) == $"Untätig – {note.Text}" && WaitReasons.Tooltip(eu).Length > note.Text.Length, $"and when he stands there: {UnitRules.StatusText(eu)}");
        w.A.Handle(Me, new UnitOrderCommand(new List<long> { extra }, UnitOrder.Move, 40, 40));
        Run(w, 1);
        Assert.True(eu.WaitReason == null, "a new order ends the reason");
    }

    static void Reasons()
    {
        var w = Setup();
        Add(w, VillageRules.TownCenter, -20, 0);
        var house = Add(w, VillageRules.House, 10, 0);
        var foreign = Add(w, FoodRules.Field, 30, 0, team: 7);
        var mill = Add(w, FoodRules.Mill, 10, 20);
        var gone = Tree(w, 40.5, 40.5);
        w.Changes.Harvest(gone, 3, 0f, 3);
        long id = w.A.SpawnWorker(Team, 5, 12);
        var u = w.A.Units.Get(id);

        void Refused(string what, string text, Action order)
        {
            w.Sink.Notes.Clear();
            order();
            Assert.True(w.Sink.Last?.Text == text, $"{what}: note '{w.Sink.Last?.Text}', expected '{text}'");
            Run(w, 40, () => u.Order == UnitOrder.Idle);
            Run(w, 0.5);
            Assert.Equal(text, u.WaitReason, what + ": the worker's reason");
        }
        Refused("house", OrderReasons.NoPlaces, () => Order(w, house, id));
        Refused("other clan", OrderReasons.NotYours, () => Order(w, foreign, id));
        Refused("felled tree", OrderReasons.TreeGone, () => w.A.Handle(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Gather, 40.5, 40.5, gone)));
        Refused("bag gone", OrderReasons.PileGone, () => w.A.Handle(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Haul, 3, 3, null, 999)));

        // Employed, but the mill has nothing to grind: told at once, and by the worker himself.
        w.Sink.Notes.Clear();
        Order(w, mill, id);
        Assert.True(u.Order == UnitOrder.Work && w.Sink.Last?.Text == OrderReasons.InputMissing(new[] { FoodRules.Grain }), $"mill without grain: {w.Sink.Last?.Text}");
        Run(w, 40, () => u.WaitReason != null);
        Assert.Equal(WaitReasons.Material, u.WaitReason, "the miller waits for material");

        // No axe anywhere: he works, slowly, and the player is told which tool is missing.
        var tree = Tree(w, 4.5, 30.5, 30);
        u.SetTool(0, null, 0);
        w.Sink.Notes.Clear();
        w.A.Handle(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Gather, 4.5, 30.5, tree));
        Assert.True(u.Order == UnitOrder.Gather && w.Sink.Last?.Text == OrderReasons.ToolMissing("axe") && w.Sink.Last.Text.StartsWith("Axt fehlt"), $"axe missing: {w.Sink.Last?.Text}");
        w.A.Village.Set(Team, "item.wood", w.A.StorageCapacity(Team, "item.wood"));
        w.Sink.Notes.Clear();
        w.A.Handle(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Gather, 4.5, 30.5, tree));
        Assert.Equal("Lager voll: Holz", w.Sink.Last?.Text, "store full");
        Assert.True(w.Sink.Notes.Count == 1, "one note per order");

        // Every idle worker names a reason, right after an order and later.
        foreach (int level in new[] { 0, 2 })
        {
            var v = Setup(level);
            var idle = v.A.Units.Get(v.A.SpawnWorker(Team, 5, 5));
            v.A.Handle(Me, new UnitOrderCommand(new List<long> { idle.Id }, UnitOrder.Move, 9, 5));
            Run(v, 20, () => idle.Order == UnitOrder.Idle);
            Run(v, 1);
            for (int i = 0; i < 12; i++)
            {
                Run(v, 1);
                Assert.True(!string.IsNullOrEmpty(idle.WaitReason) && WaitReasons.Hint(idle.WaitReason) != null, $"level {level}, second {i}: idle with a reason ({idle.WaitReason})");
            }
        }
        // Work that is switched off is named.
        var off = Setup(jobs: true);
        off.A.SetJobPriorities(Team, new Dictionary<string, int> { ["food"] = 2 });
        Add(off, VillageRules.House, 10, 0, site: 0f);
        var lazy = off.A.Units.Get(off.A.SpawnWorker(Team, 5, 12));
        Run(off, 10);
        Assert.Equal(OrderReasons.CategoryOff(JobCategory.Build), lazy.WaitReason, "the site waits because building is off");
        // Soldiers do not work: told so at the spot, they only walk there.
        var s = Setup();
        var field = Add(s, FoodRules.Field, 10, 0);
        long archer = s.A.SpawnSoldier(Team, MilitaryRules.Archer, 5, 12).Id;
        Order(s, field, archer);
        Assert.True(s.A.Units.Get(archer).Order == UnitOrder.Move && s.Sink.Last?.Text == OrderReasons.OnlyWorkers, $"soldier sent to a field: {s.Sink.Last?.Text}");
        Assert.True(OrderReasons.ToolMissing(ToolMakingRules.Rake).StartsWith("Harke fehlt") && OrderReasons.ToolMissing("pickaxe").StartsWith("Spitzhacke fehlt"), "tool names");
    }

    static void LineOrder()
    {
        string fence = BuildingDatabase.All.First(d => DefenseRules.IsWall(d) && d.SizeX == 1 && d.SizeZ == 1).Id;
        foreach (int level in new[] { 0, 1, 2 })
        {
            var w = Setup(level);
            var line = new List<Building>();
            for (int i = 0; i < 24; i++) line.Add(Add(w, fence, i, 0, site: 0f));
            var built = new List<long>();
            w.A.UnitBuilt += (_, b, done) => { if (done) built.Add(b); };
            // He stands at the far end, the click hits the first segment.
            long id = w.A.SpawnWorker(Team, 23.5, 4);
            Order(w, line[0], id);
            Run(w, 400, () => built.Count >= 24);
            Assert.Equal(24, built.Count, $"level {level}: the whole line was built by one order");
            var order = built.Select(b => line.FindIndex(s => s.Id == b)).ToList();
            Assert.True(order[0] >= 22, $"level {level}: starts next to him ({order[0]})");
            Assert.True(order.Zip(order.Skip(1), (a, b) => Math.Abs(a - b)).Max() <= 3, $"level {level}: always the next one: {string.Join(" ", order)}");
        }
        // Several workers of the board called to a placed line: each starts near himself.
        var m = Setup(jobs: true);
        m.A.SetJobPriorities(Team, new Dictionary<string, int> { ["build"] = 2 });
        var ids = new[] { 0, 12, 23 }.Select(x => m.A.SpawnWorker(Team, x + 0.5, 4)).ToList();
        Run(m, 1);
        var sites = Enumerable.Range(0, 24).Select(i => Add(m, fence, i, 0, site: 0f)).ToList();
        m.A.OnSitesPlaced(sites);
        foreach (var (id, x) in ids.Zip(new[] { 0, 12, 23 }))
            Assert.True(m.A.Units.Get(id) is { Order: UnitOrder.Build } b && Math.Abs(m.A.Buildings.Get(b.Target).X - x) <= 2, $"worker at {x} goes to {m.A.Buildings.Get(m.A.Units.Get(id).Target)?.X}");
        // Many segments stay cheap.
        var big = Setup(jobs: true);
        big.A.SetJobPriorities(Team, new Dictionary<string, int> { ["build"] = 2 });
        for (int i = 0; i < 300; i++) big.A.SpawnWorker(Team, i % 40, 4 + i / 40);
        Run(big, 1);
        var many = Enumerable.Range(0, 500).Select(i => Add(big, fence, i % 250, i / 250 * 8 - 20, site: 0f)).ToList();
        // 0.46: CPU time of this process, not the wall clock: beside a full test run the process can wait for a core for seconds.
        var cpu0 = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        big.A.OnSitesPlaced(many);
        double cpuMs = (System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime - cpu0).TotalMilliseconds;
        Assert.True(cpuMs < 250, $"500 segments, 300 workers: {cpuMs:0} ms CPU ({clock.ElapsedMilliseconds} ms wall)");
    }

    static void ForesterFills()
    {
        foreach (int tier in new[] { 0, 1, 2 })
        {
            var w = Setup();
            var forester = Add(w, FoodRules.Forester, 0, 0);
            forester.Tier = tier;
            long id = w.A.SpawnWorker(Team, 1, -2);
            Order(w, forester, id);
            w.A.InsertInto(forester, ForestryRules.SaplingConifer, 4);
            int planted = 0;
            w.A.SaplingPlanted += (_, _) => planted++;
            Run(w, 240, () => w.A.Units.Get(id).WaitReason == WaitReasons.Saplings);
            Assert.Equal(new[] { 4, 6, 8 }[tier], planted, $"level {tier + 1}: trees of four saplings");
            Assert.Near(new[] { 1.0, 1.5, 2.0 }[tier], ForestryRules.TreesPerSapling(forester), 1e-9, "yield");
            Assert.True(w.A.FoodStatus(forester).Contains(new[] { "1 Baum je", "1,5 Bäume je", "2 Bäume je" }[tier]), w.A.FoodStatus(forester));
            if (tier < 2)
                Assert.True(TableRules.UpgradeRows(forester, BuildingDatabase.Get(forester.Def)).Any(r => r.Label == "Bäume je Setzling" && r.Value == new[] { "1 → 1,5", "1,5 → 2" }[tier]), "in the upgrade table");
        }
        // Carriers bring the saplings of the store.
        var c = Setup(jobs: true);
        c.A.SetJobPriorities(Team, new Dictionary<string, int> { ["food"] = 3, ["transport"] = 3 });
        Add(c, VillageRules.TownCenter, -20, 0);
        var fc = Add(c, FoodRules.Forester, 0, 0);
        c.A.Village.Set(Team, ForestryRules.SaplingBroadleaf, 6);
        c.A.Village.Set(Team, ForestryRules.SaplingConifer, 6);
        for (int i = 0; i < 4; i++) c.A.SpawnWorker(Team, -6 + i, 6);
        int brought = 0;
        c.A.SaplingPlanted += (_, _) => brought++;
        Run(c, 300, () => brought >= 12);
        Assert.Equal(12, brought, "every sapling of the store is planted");

        // Never ending supply: the area fills up, far beyond the old cap of eight, then he says why he stops.
        var f = Setup();
        var fo = Add(f, FoodRules.Forester, 0, 0);
        f.A.Handle(Me, new SetWorkRadiusCommand(fo.Id, 10));
        var u = f.A.Units.Get(f.A.SpawnWorker(Team, 1, -2));
        Order(f, fo, u.Id);
        Run(f, 600, () =>
        {
            if (GameAuthority.StoredCount(fo, ForestryRules.SaplingBroadleaf) < 2) f.A.InsertInto(fo, ForestryRules.SaplingBroadleaf, 4);
            f.A.DebugForestAdvance(0.001); // keeps the tick busy; nothing grows up
            return u.WaitReason == WaitReasons.NoSpot;
        });
        var plants = f.Changes.Find((_, s) => s.Plant != null).Select(kv => kv.Value.Plant).ToList();
        Assert.Equal(WaitReasons.NoSpot, u.WaitReason, "the area is full");
        Assert.True(plants.Count >= 17, $"{plants.Count} trees in a radius of 10 m");
        Assert.True(plants.All(a => plants.All(b => ReferenceEquals(a, b) || Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z)) >= ForestryRules.TreeSpacing)), "spacing kept");
        Assert.Equal(plants.Count(p => !p.Grown), f.A.GrowingSaplings(fo), "counted");
    }
}
