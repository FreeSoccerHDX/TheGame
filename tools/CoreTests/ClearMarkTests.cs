using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.39 clearing marks: rules, limits, per-clan sending, workers clear everything marked (full store, hut areas, far simulation), unreachable nodes, save and load.</summary>
public static class ClearMarkTests
{
    const int P1 = NetConst.HostNetId, P2 = 2, P3 = 3;
    const int Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood";

    public static void Register(Action<string, Action> add)
    {
        add("clearmarks: click and rectangle mark, all marked or Umschalt removes; counts and retry times", Rules);
        add("clearmarks: at most 200 per command and 600 per clan, gone and unknown nodes are refused", Limits);
        add("clearmarks: only the clan sees its marks (far members too), full on join and team change, differences afterwards", Sending);
        add("clearmarks: workers fell and mine everything marked, bring the goods to the store, then go back to the board", Cleared);
        add("clearmarks: a full store does not stop them (goods stay as piles), nor do the hut area and the demand rules", FullStore);
        add("clearmarks: far from every player (coarse steps, dt 1 s) the marks are cleared too", Coarse);
        add("clearmarks: removing the marks or all priorities off frees the workers, a player's order wins", Stopped);
        add("clearmarks: an unreachable node traps nobody and is tried again when the way opens", Unreachable);
        add("clearmarks: 600 marks and 3 000 idle workers stay cheap (bounded comparisons per board)", Cheap);
        add("clearmarks: clearmarks.json round trip, capture = sync save bytes, old worlds without the file; the worker's flag is saved", Saving);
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
        public readonly List<(int To, GameEvent Event)> Events = new();
        public readonly Dictionary<int, HashSet<ResourceId>> Views = new();
        public void Send(int netId, GameEvent e)
        {
            Events.Add((netId, e));
            if (e is not ClearMarksEvent m) return;
            if (!Views.TryGetValue(netId, out var v)) Views[netId] = v = new HashSet<ResourceId>();
            if (m.Full) v.Clear();
            v.UnionWith(m.Added);
            v.ExceptWith(m.Removed);
        }
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public int Sees(int netId) => Views.TryGetValue(netId, out var v) ? v.Count : 0;
        public string Notice(int netId) => Events.Where(x => x.To == netId).Select(x => x.Event).OfType<NoticeEvent>().LastOrDefault()?.Text;
    }

    sealed class World
    {
        public WorldChanges Changes;
        public FakeNodes Nodes = new();
        public GameAuthority A;
        public Sink Sink = new();
    }

    static World Setup(double px = 0)
    {
        var w = new World { Changes = new WorldChanges(9) { Now = 100 } };
        w.A = new GameAuthority(w.Changes, new PileStore(), w.Nodes) { Sink = w.Sink, GroundAt = (x, z) => 2f, Events = new EventBus() };
        w.A.AddPlayer(P1, new Inventory(24), px, px);
        w.A.SetPlayerId(P1, "p1");
        return w;
    }

    static Building Add(World w, string def, int x, int z) => w.A.Buildings.Add(new Building { Def = def, X = x, Z = z, Team = Team });

    static ResourceId Node(World w, ResourceKind kind, long gx, long gz, double x, double z, int units = 6)
    {
        var id = new ResourceId(kind, gx, gz);
        string def = kind == ResourceKind.Tree ? ResourceDatabase.BroadleafTree : ResourceDatabase.All.First(d => d.ToolClass == "pickaxe").Id;
        w.Nodes.Map[id] = new NodeFacts(ResourceDatabase.Get(def), x, z, 1f, units, 0f, 0.3f);
        return id;
    }

    static void Run(World w, double seconds, Func<bool> until = null, double dt = 0.05)
    {
        for (double t = 0; t < seconds; t += dt)
        {
            w.Changes.Now += dt;
            w.A.Tick(dt);
            if (until != null && until()) return;
        }
    }

    static void Priorities(World w, int wood = 0, int stone = 0, int build = 0, int transport = 0) =>
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = wood, ["stone"] = stone, ["food"] = 0, ["build"] = build, ["transport"] = transport });

    static void Mark(World w, int net, params ResourceId[] ids) => w.A.Handle(net, new MarkNodesCommand(MarkNodesCommand.Mark, ids.ToList()));
    static bool Gone(World w, ResourceId id) => w.Changes.IsDepleted(id);
    static int Piled(World w, string item) => w.A.Piles.All.Sum(p => p.Items?.Where(e => e?.Item == item).Sum(e => e.Count) ?? 0);

    /// <summary>The team's workers (wolves roam too).</summary>
    static List<Unit> Own(World w) => w.A.Units.All.Where(u => u.Team == Team && u.Kind == UnitRules.Worker).ToList();

    static string State(World w) => string.Join(" | ", Own(w).Take(6).Select(u => $"#{u.Id} {u.Order} {u.Activity} clearing={u.Clearing} node={u.Node} carry={u.CarryCount}x{u.Carry} at {u.X:0},{u.Z:0} del={u.Delivering} {u.WaitReason}"));

    // ---------------------------------------------------------------- tests

    static void Rules()
    {
        ResourceId a = new(ResourceKind.Tree, 1, 1), b = new(ResourceKind.Tree, 2, 1), c = new(ResourceKind.Rock, 1, 1);
        var marked = new HashSet<ResourceId> { a };
        var p = ClearMarkRules.Plan(new[] { a, b, c }, marked.Contains, false);
        Assert.True(!p.Remove && p.Ids.SequenceEqual(new[] { b, c }), "some marked: mark the others");
        p = ClearMarkRules.Plan(new[] { a }, marked.Contains, false);
        Assert.True(p.Remove && p.Ids.SequenceEqual(new[] { a }), "all marked: remove");
        p = ClearMarkRules.Plan(new[] { a, b }, marked.Contains, true);
        Assert.True(p.Remove && p.Ids.SequenceEqual(new[] { a }), "Umschalt: only remove");
        Assert.Equal(0, ClearMarkRules.Plan(new[] { b }, marked.Contains, true).Ids.Count, "Umschalt on an unmarked one: nothing");
        Assert.Equal("2 Bäume, 1 Felsen", ClearMarkRules.CountText(new[] { a, b, c }), "count text");
        Assert.Equal("1 Baum", ClearMarkRules.CountText(1, 0), "one tree");
        Assert.Equal("", ClearMarkRules.CountText(0, 0), "nothing");
        Assert.Near(10, ClearMarkRules.RetrySeconds(1), 1e-9, "first retry");
        Assert.Near(40, ClearMarkRules.RetrySeconds(3), 1e-9, "doubling");
        Assert.Near(300, ClearMarkRules.RetrySeconds(60), 1e-9, "bounded");
        Assert.True(JobRules.CategoryOf(new Unit { Order = UnitOrder.Gather, Clearing = true }, _ => null) == JobCategory.Build, "counts as Bauen");
        Assert.True(UnitRules.JobText(new Unit { Order = UnitOrder.Gather, Clearing = true }).StartsWith("Räumt Markiertes"), "job text");
        Assert.True(ClearMarkRules.TextLimit.Contains(ClearMarkRules.MaxPerTeam.ToString()), "the text names the limit");
    }

    static void Limits()
    {
        var w = Setup();
        Add(w, VillageRules.TownCenter, 0, 0);
        var ids = new List<ResourceId>();
        for (int i = 0; i < 800; i++) ids.Add(Node(w, ResourceKind.Tree, i, 50, i * 4, 200));
        w.A.Handle(P1, new MarkNodesCommand(MarkNodesCommand.Mark, ids));
        Assert.Equal(200, w.A.ClearMarks.CountOf(Team), "one command: 200");
        for (int i = 0; i < 4; i++) w.A.Handle(P1, new MarkNodesCommand(MarkNodesCommand.Mark, ids.Skip(i * 200).Take(200).ToList()));
        Assert.Equal(600, w.A.ClearMarks.CountOf(Team), "a clan: 600");
        Assert.Equal(ClearMarkRules.TextLimit, w.Sink.Notice(P1), "the limit is said");
        w.A.Handle(P1, new MarkNodesCommand(MarkNodesCommand.Unmark, ids.Take(200).ToList()));
        Assert.Equal(400, w.A.ClearMarks.CountOf(Team), "unmarked");
        w.A.Handle(P1, new MarkNodesCommand(MarkNodesCommand.Clear));
        Assert.Equal(0, w.A.ClearMarks.Count, "all gone");
        Assert.Equal(0, w.Sink.Sees(P1), "the player sees none");
        Mark(w, P1, new ResourceId(ResourceKind.Rock, 999, 999));
        Assert.True(w.A.ClearMarks.Count == 0 && w.Sink.Notice(P1) == ClearMarkRules.TextNothing, "unknown node refused");
        w.Changes.Harvest(ids[0], 6, 0f, 99);
        Mark(w, P1, ids[0]);
        Assert.Equal(0, w.A.ClearMarks.Count, "a felled one is not marked");
        w.A.Handle(P1, new MarkNodesCommand("nonsense", null));
        w.A.Handle(P1, new MarkNodesCommand(MarkNodesCommand.Mark, null));
        // Marks go when anybody fells the node.
        Mark(w, P1, ids[5]);
        w.Changes.Harvest(ids[5], 6, 0f, 99);
        Run(w, 1.2);
        Assert.True(w.A.ClearMarks.Count == 0 && w.Sink.Sees(P1) == 0 && w.A.MarksDone == 1, "mark removed with its node");
    }

    static void Sending()
    {
        var w = Setup();
        w.A.AddPlayer(P2, new Inventory(24), 5000, 5000); // far away: never by distance
        w.A.SetPlayerId(P2, "p2");
        w.A.AddPlayer(P3, new Inventory(24), 10, 0);
        w.A.SetPlayerId(P3, "p3");
        w.A.Handle(P3, new DiplomacyCommand("found", Name: "Andere"));
        Assert.True(w.A.TeamOf(P3) != w.A.TeamOf(P2), "the third player has its own clan");
        ResourceId a = Node(w, ResourceKind.Tree, 1, 1, 60, 0), b = Node(w, ResourceKind.Rock, 2, 1, 64, 0);
        Mark(w, P1, a, b);
        w.A.Tick(0.05);
        Assert.True(w.Sink.Sees(P1) == 2 && w.Sink.Sees(P2) == 2, "both members see the marks, distance does not matter");
        Assert.Equal(0, w.Sink.Sees(P3), "the other clan does not");
        Mark(w, P3, a); // the other clan may mark the same tree for itself
        w.A.Handle(P2, new MarkNodesCommand(MarkNodesCommand.Unmark, new List<ResourceId> { b })); // any member removes
        Assert.True(w.Sink.Sees(P1) == 1 && w.Sink.Sees(P2) == 1 && w.Sink.Sees(P3) == 1, "member unmarks, clans apart");
        int sent = w.A.ClearMarkEventsSent;
        Run(w, 3);
        Assert.Equal(sent, w.A.ClearMarkEventsSent, "nothing is sent while nothing changes");
        w.A.AddPlayer(9, new Inventory(24), -900, 0);
        w.A.SetPlayerId(9, "late");
        w.A.Tick(0.05);
        var first = w.Sink.Events.Where(e => e.To == 9).Select(e => e.Event).OfType<ClearMarksEvent>().First();
        Assert.True(first.Full && first.Added.SequenceEqual(new[] { a }), "late joiner: full list");
        w.Sink.Views.Remove(P2);
        w.A.Handle(P2, new MarkNodesCommand(MarkNodesCommand.Sync));
        w.A.Tick(0.05);
        Assert.Equal(1, w.Sink.Sees(P2), "sync: everything again");
        // The wire form is small (compact ids).
        string json = System.Text.Json.JsonSerializer.Serialize<GameCommand>(new MarkNodesCommand(MarkNodesCommand.Mark, new List<ResourceId> { a, b }), NetJson());
        Assert.True(json.Contains("\"T:1,1\"") && System.Text.Json.JsonSerializer.Deserialize<GameCommand>(json, NetJson()) is MarkNodesCommand { Nodes.Count: 2 }, "command round trip " + json);
    }

    static System.Text.Json.JsonSerializerOptions NetJson() => NetCodec.Options;

    static void Cleared()
    {
        var w = Setup();
        Add(w, VillageRules.TownCenter, 0, 0);
        Priorities(w, build: 3);
        var ids = new List<ResourceId>();
        for (int i = 0; i < 5; i++) ids.Add(Node(w, ResourceKind.Tree, i, 0, 14 + i * 3, 12));
        ids.Add(Node(w, ResourceKind.Rock, 0, 3, 16, 18));
        var other = Node(w, ResourceKind.Tree, 20, 0, 15, 8);
        for (int i = 0; i < 4; i++) w.A.SpawnWorker(Team, 5, -3 + i);
        Run(w, 4);
        Assert.True(Own(w).All(u => u.IsIdle), "nothing to do before");
        int wood0 = w.A.Village.Count(Team, Wood);
        Mark(w, P1, ids.ToArray());
        int most = 0;
        Run(w, 900, () =>
        {
            most = Math.Max(most, Own(w).Count(u => u.Clearing));
            return w.A.ClearMarks.Count == 0 && Own(w).All(u => u.IsIdle);
        });
        Assert.True(most >= 3, $"several workers at once ({most})");
        Assert.True(ids.All(i => Gone(w, i)) && w.A.ClearMarks.Count == 0, "everything marked is gone");
        Assert.False(Gone(w, other), "the unmarked tree stands");
        Assert.True(w.A.Village.Count(Team, Wood) > wood0, "wood came to the store");
        Assert.True(Own(w).All(u => u.IsIdle && !u.Clearing && u.CarryCount == 0), "workers are free again with empty hands: " + State(w));
        Assert.Equal(0, Piled(w, Wood), "no wood left lying with room in the store");
    }

    static void FullStore()
    {
        var w = Setup();
        Add(w, VillageRules.TownCenter, 0, 0);
        Add(w, ForestryRules.WoodcutterHut, -40, -40); // its area is far from the marked trees
        w.A.VillageDeposit(Team, Wood, 100000);
        Assert.True(w.A.IsStorageFull(Team, Wood), "store full");
        Priorities(w, wood: 3, build: 0, transport: 0);
        var ids = Enumerable.Range(0, 4).Select(i => Node(w, ResourceKind.Tree, i, 0, 60 + i * 3, 12)).ToArray();
        for (int i = 0; i < 2; i++) w.A.SpawnWorker(Team, 8, 4 + i);
        Run(w, 5);
        Mark(w, P1, ids);
        Run(w, 900, () => w.A.ClearMarks.Count == 0);
        Assert.True(ids.All(i => Gone(w, i)), "cleared with a full store, outside the hut area, „Bauen“ off");
        Assert.True(Piled(w, Wood) >= 12, $"the wood lies there as piles ({Piled(w, Wood)})");
        Run(w, 120, () => Own(w).All(u => !u.Clearing)); // the sticks still go to the store
        Assert.True(Own(w).All(u => !u.Clearing), "nobody is stuck on it: " + State(w));
    }

    static void Coarse()
    {
        var w = Setup(5000);
        Add(w, VillageRules.TownCenter, 0, 0);
        Priorities(w, build: 3);
        var ids = new List<ResourceId>();
        for (int i = 0; i < 6; i++) ids.Add(Node(w, ResourceKind.Tree, 5 + i, 5, 22 + i * 4, 22));
        ids.Add(Node(w, ResourceKind.Rock, 8, 3, 66, 26));
        for (int i = 0; i < 3; i++) w.A.SpawnWorker(Team, 8, i);
        Run(w, 5, dt: 1);
        Mark(w, P1, ids.ToArray());
        Run(w, 1200, () => w.A.ClearMarks.Count == 0 && Own(w).All(u => u.IsIdle || u.Resting), 1.0);
        Assert.True(ids.All(i => Gone(w, i)), "cleared in the coarse simulation");
        Assert.True(w.A.UnitStats.CoarseSteps > 0, "it was coarse");
        Assert.True(w.A.Village.Count(Team, Wood) > 0, "wood delivered");
    }

    static void Stopped()
    {
        var w = Setup();
        Add(w, VillageRules.TownCenter, 0, 0);
        Priorities(w, build: 3);
        var ids = Enumerable.Range(0, 4).Select(i => Node(w, ResourceKind.Tree, i, 0, 25 + i * 3, 12, 60)).ToArray();
        for (int i = 0; i < 3; i++) w.A.SpawnWorker(Team, 8, i);
        Run(w, 4);
        Mark(w, P1, ids);
        Run(w, 15, () => Own(w).All(u => u.Clearing));
        Assert.True(Own(w).All(u => u.Clearing), "all three work on marks");
        Priorities(w, wood: 3);
        Assert.True(Own(w).All(u => u.Clearing), "„Bauen“ off while other work is on: the marks stay an explicit wish");
        var first = Own(w).First();
        w.A.Handle(P1, new UnitOrderCommand(new List<long> { first.Id }, UnitOrder.Move, -10, -10));
        Assert.True(!first.Clearing && first.Order == UnitOrder.Move, "a player's order wins");
        Priorities(w);
        Run(w, 1);
        Assert.True(Own(w).All(u => !u.Clearing || u.CarryCount > 0), "all priorities off: nobody clears");
        Priorities(w, build: 3);
        Run(w, 40, () => Own(w).Any(u => u.Clearing));
        w.A.Handle(P1, new MarkNodesCommand(MarkNodesCommand.Clear));
        Run(w, 60, () => Own(w).All(u => !u.Clearing));
        Assert.True(Own(w).All(u => !u.Clearing && u.CarryCount == 0), "marks removed: workers deliver and are free");
        Assert.True(ids.All(i => !Gone(w, i)), "the trees stand");
    }

    static void Unreachable()
    {
        var w = Setup();
        Add(w, VillageRules.TownCenter, 0, 0);
        Priorities(w, build: 3);
        // A tree on a steep hill nobody can climb, and a normal one farther away.
        w.A.GroundAt = (x, z) => Math.Sqrt((x - 30) * (x - 30) + (z - 12) * (z - 12)) < 4 ? 20f : 2f;
        var high = Node(w, ResourceKind.Tree, 7, 3, 30, 12);
        var low = Node(w, ResourceKind.Tree, 12, 3, 48, 12);
        for (int i = 0; i < 2; i++) w.A.SpawnWorker(Team, 8, 4 + i);
        Run(w, 4);
        Mark(w, P1, high, low);
        Run(w, 400, () => Gone(w, low));
        Assert.True(Gone(w, low) && !Gone(w, high), "the reachable tree is felled, the other one skipped");
        Run(w, 60);
        double busy = 0;
        Run(w, 60, () =>
        {
            busy += Own(w).Count(u => u.Clearing) * 0.05;
            return false;
        });
        Assert.True(busy < 60, $"the workers do not run against it all the time ({busy:0} worker seconds of 120)");
        Assert.True(w.A.ClearMarks.Has(Team, high), "the mark stays");
        w.A.GroundAt = (x, z) => 2f;
        Run(w, 700, () => w.A.ClearMarks.Count == 0);
        Assert.True(Gone(w, high) && w.A.ClearMarks.Count == 0, "tried again later: felled once the way is open: " + State(w));
    }

    static void Cheap()
    {
        var w = Setup(5000);
        Add(w, VillageRules.TownCenter, 0, 0);
        Priorities(w, build: 3);
        for (int i = 0; i < 3000; i++) w.A.Units.Add(new Unit { Team = Team, X = (i % 60) * 1.5, Z = (i / 60) * 1.5 });
        var ids = new List<ResourceId>();
        for (int i = 0; i < 600; i++) ids.Add(Node(w, ResourceKind.Tree, i % 30, i / 30, 80 + (i % 30) * 4, (i / 30) * 4, 400));
        for (int i = 0; i < 3; i++) w.A.Handle(P1, new MarkNodesCommand(MarkNodesCommand.Mark, ids.Skip(i * 200).Take(200).ToList()));
        Run(w, 60, () => Own(w).Count(u => u.Clearing) >= 1200);
        int on = Own(w).Count(u => u.Clearing);
        Assert.True(on == 1200, $"two workers per marked tree ({on})");
        Run(w, 5);
        Assert.Equal(1200, Own(w).Count(u => u.Clearing), "not more");
        var per = Own(w).Where(u => u.Clearing && u.Node != null).GroupBy(u => u.Node).Max(g => g.Count());
        Assert.Equal(2, per, "never more than two at one node");
    }

    static void Saving()
    {
        string dir = Path.Combine(Program.TempRoot, "clearmarks_" + Guid.NewGuid().ToString("N")[..6]);
        string a1 = Path.Combine(dir, "a"), b1 = Path.Combine(dir, "b"), none = Path.Combine(dir, "none");
        var empty = new ClearMarkStore();
        empty.Save(none);
        Assert.False(File.Exists(Path.Combine(none, ClearMarkStore.FileName)), "no file without marks");
        empty.Load(none);
        Assert.True(empty.Count == 0 && !empty.FromFile && empty.LastError == null, "old world (no file): no marks, no error");
        var store = new ClearMarkStore();
        ResourceId t = new(ResourceKind.Tree, 12, -7), r = new(ResourceKind.Rock, -3, 4);
        store.Add(1, t);
        store.Add(1, r);
        store.Add(5, t);
        store.Save(a1);
        var batch = new SaveBatch(b1);
        batch.Add(store.CaptureSave(b1));
        var res = SaveWriter.Run(batch);
        Assert.True(res.Ok, "async write: " + res.Error);
        Assert.True(File.ReadAllBytes(Path.Combine(a1, ClearMarkStore.FileName)).SequenceEqual(File.ReadAllBytes(Path.Combine(b1, ClearMarkStore.FileName))), "capture = sync save bytes");
        var back = new ClearMarkStore();
        back.Load(a1);
        Assert.True(back.FromFile && back.CountOf(1) == 2 && back.Has(1, r) && back.Has(5, t) && !back.Has(5, r), "round trip per clan");
        back.Clear(1);
        back.Clear(5);
        back.Save(a1);
        back.Load(a1);
        Assert.True(back.Count == 0 && back.LastError == null, "an emptied list overwrites the old file");
        File.WriteAllText(Path.Combine(a1, ClearMarkStore.FileName), "{broken");
        back.Load(a1);
        Assert.True(back.Count == 0 && back.LastError != null, "a damaged file loads empty with a warning");

        // A loaded world goes on: marks and the clearing workers.
        var w = Setup();
        Add(w, VillageRules.TownCenter, 0, 0);
        Priorities(w, build: 3);
        var id = Node(w, ResourceKind.Tree, 4, 0, 18, 12);
        var loaded = new ClearMarkStore();
        loaded.Add(Team, id);
        loaded.Add(Team, new ResourceId(ResourceKind.Rock, 777, 777)); // no such node in this world
        w.A.ClearMarks = loaded;
        var u = new Unit { Team = Team, X = 8, Z = 8, Order = UnitOrder.Gather, Auto = true, Clearing = true, Node = id, GatherKind = ResourceKind.Tree, GoalX = 18, GoalZ = 12 };
        string json = System.Text.Json.JsonSerializer.Serialize(u, GameJson.Read);
        var u2 = System.Text.Json.JsonSerializer.Deserialize<Unit>(json, GameJson.Read);
        Assert.True(u2.Clearing && !System.Text.Json.JsonSerializer.Deserialize<Unit>("{}", GameJson.Read).Clearing, "flag saved, missing = false");
        var copy = new Unit();
        copy.CopyFrom(u2);
        Assert.True(copy.Clearing, "mirrors copy the flag");
        w.A.Units.Add(u2);
        Run(w, 0.2);
        Assert.Equal(1, w.Sink.Sees(P1), "marks sent after loading, the unknown one dropped");
        Run(w, 300, () => w.A.ClearMarks.Count == 0);
        Assert.True(Gone(w, id), "the loaded worker finished the marked tree");
    }
}
