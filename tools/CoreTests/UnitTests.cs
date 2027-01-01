using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>Worker units (0.11): store, save, snapshot and mirror, order validation, the gather, build and haul loops.</summary>
public static class UnitTests
{
    const int Seed = 4242;
    const int Me = NetConst.HostNetId;

    public static void Register(Action<string, Action> add)
    {
        add("units: store save/load round trip (order, node, load), unreadable file skipped", SaveLoad);
        add("units: snapshot and events (JSON) give the client the authority's units", MirrorRoundTrip);
        add("units: orders only for own units and valid targets", OrderValidation);
        add("units: move order spreads the units and they arrive, then idle", MoveOrder);
        add("units: walk around a wall of buildings (pathfinding on the authority)", WalkAroundWall);
        add("units: gather -> carry (max 10) -> deliver at the drop-off -> next node, repeat", GatherLoop);
        add("units: no drop-off: worker waits with its load", NoDropOff);
        add("units: build loop adds work once a second until the site is done, then the next site", BuildLoop);
        add("units: haul a pile to the drop-off", HaulPile);
        add("units: debug spawn only when allowed; WorkerCount", DebugSpawn);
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

    sealed class CaptureSink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    sealed class World
    {
        public WorldChanges Changes;
        public PileStore Piles;
        public FakeNodes Nodes;
        public GameAuthority A;
        public CaptureSink Sink;
        public List<(int Team, string Item, int Count)> Deposits = new();
    }

    static World Setup()
    {
        var w = new World { Changes = new WorldChanges(Seed) { Now = 1000 }, Piles = new PileStore(), Nodes = new FakeNodes(), Sink = new CaptureSink() };
        w.A = new GameAuthority(w.Changes, w.Piles, w.Nodes) { Sink = w.Sink, Events = new EventBus() };
        w.A.AddPlayer(Me, null, 0, 0);
        return w;
    }

    static ResourceId AddTree(World w, long gx, long gz, double x, double z, int units = 5)
    {
        var id = new ResourceId(ResourceKind.Tree, gx, gz);
        w.Nodes.Map[id] = new NodeFacts(ResourceDatabase.Get(ResourceDatabase.BroadleafTree), x, z, 1f, units, 0f, 0.3f);
        return id;
    }

    static Building AddChest(World w, int x, int z) => w.A.Buildings.Add(new Building { Def = "building.chest", X = x, Z = z });

    static void UseChestAsDropOff(World w, Building chest)
    {
        w.A.DropOffOverride = b => b.Id == chest.Id;
        w.A.DepositOverride = (team, item, count) =>
        {
            w.Deposits.Add((team, item, count));
            return count;
        };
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

    // ---------------------------------------------------------------- tests

    static void SaveLoad()
    {
        var store = new UnitStore();
        var a = store.Add(new Unit { Team = 1, X = 3.5, Z = -2, Order = UnitOrder.Gather, Node = new ResourceId(ResourceKind.Tree, 4, -7), GatherKind = ResourceKind.Tree, Carry = "item.wood", CarryCount = 7 });
        var b = store.Add(new Unit { Team = 2, X = 10, Z = 11, Order = UnitOrder.Build, Target = 42 });
        string folder = Path.Combine(Program.TempRoot, "units_save");
        store.Save(folder);
        Assert.True(store.LastError == null, $"save error: {store.LastError}");
        var back = new UnitStore();
        back.Load(folder);
        Assert.Equal(2, back.Count, "two units back");
        var a2 = back.Get(a.Id);
        Assert.Equal(UnitOrder.Gather, a2.Order, "order kept");
        Assert.Equal(new ResourceId(ResourceKind.Tree, 4, -7), a2.Node ?? default, "node kept");
        Assert.Equal("item.wood", a2.Carry, "load kept");
        Assert.Equal(7, a2.CarryCount, "load count kept");
        Assert.Equal(42L, back.Get(b.Id).Target, "target kept");
        Assert.Equal(2, back.Get(b.Id).Team, "team kept");
        var c = back.Add(new Unit());
        Assert.True(c.Id > b.Id, "next id after the loaded ones");

        File.WriteAllText(Path.Combine(folder, UnitStore.FileName), "{ broken");
        var bad = new UnitStore();
        bad.Load(folder);
        Assert.Equal(0, bad.Count, "unreadable file: no units");
        Assert.True(bad.LastError != null, "unreadable file reported");
        bad.Save(folder);
        string kept = Path.Combine(folder, UnitStore.FileName + ".unreadable");
        Assert.Equal("{ broken", File.Exists(kept) ? File.ReadAllText(kept) : null, "the next save keeps a copy of the unreadable file");
    }

    static void MirrorRoundTrip()
    {
        var w = Setup();
        var tree = AddTree(w, 2, 2, 10, 0);
        long id1 = w.A.SpawnWorker(1, 0, 0);
        long id2 = w.A.SpawnWorker(1, 1, 1);
        var snapshot = w.A.Snapshot();
        Assert.Equal(2, snapshot.Units.Count, "snapshot holds the units");

        var mirror = new ClientMirror(new WorldChanges(Seed), new PileStore(), new Inventory(8), 2, _ => { });
        var welcome = new WelcomeMsg(2, "test", null, snapshot, null, null, 0);
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(welcome), out var msg, out string err), $"welcome decodes: {err}");
        mirror.ApplySnapshot(((WelcomeMsg)msg).Snapshot);
        Assert.Equal(2, mirror.Units.Count, "mirror has the units after the snapshot");

        w.Sink.Events.Clear();
        int n = w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { id1, id2 }, UnitOrder.Gather, 10, 0, tree));
        Assert.Equal(2, n, "order accepted");
        Run(w, 3);
        foreach (var e in w.Sink.Events)
        {
            Assert.True(NetCodec.TryDecode(NetCodec.Encode(new EventMsg(e)), out var m, out string err2), $"event decodes: {err2}");
            mirror.Deliver(((EventMsg)m).Event);
        }
        Assert.True(w.Sink.Events.OfType<UnitPosesEvent>().Any(), "positions were sent");
        foreach (var u in w.A.Units.All)
        {
            var mu = mirror.Units.Get(u.Id);
            Assert.True(mu != null, "unit mirrored");
            Assert.Equal(u.Order, mu.Order, "order mirrored");
            Assert.Equal(u.Node, mu.Node, "node mirrored");
            Assert.Near(u.X, mu.X, 0.6, "x mirrored (within one sync step)");
            Assert.Near(u.Z, mu.Z, 0.6, "z mirrored");
        }
        Assert.True(mirror.Units.All.Any(u => Math.Abs(u.X) > 1), "the mirrored units moved");
    }

    static void OrderValidation()
    {
        var w = Setup();
        var tree = AddTree(w, 2, 2, 8, 0);
        long mine = w.A.SpawnWorker(1, 0, 0);
        long theirs = w.A.SpawnWorker(2, 2, 0);
        Assert.Equal(0, w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { theirs }, UnitOrder.Move, 5, 5)), "other team's unit refused");
        Assert.True(w.Sink.Events.OfType<NoticeEvent>().Any(n => n.Text == GameAuthority.TextNotYourUnit), "notice for a foreign unit");
        Assert.Equal(1, w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { mine, theirs }, UnitOrder.Move, 5, 5)), "only the own unit takes a mixed order");
        Assert.Equal(UnitOrder.Idle, w.A.Units.Get(theirs).Order, "foreign unit unchanged");
        Assert.Equal(0, w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { 999 }, UnitOrder.Move, 5, 5)), "unknown unit");
        Assert.Equal(0, w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { mine }, UnitOrder.Move, double.NaN, 5)), "invalid point");
        Assert.Equal(0, w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { mine }, UnitOrder.Gather, 0, 0, new ResourceId(ResourceKind.Tree, 9, 9))), "unknown node");
        w.Changes.Harvest(tree, 5, 0, 5);
        Assert.Equal(0, w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { mine }, UnitOrder.Gather, 8, 0, tree)), "depleted node");
        Assert.Equal(0, w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { mine }, UnitOrder.Build, 0, 0, null, 77)), "missing building");
        Assert.Equal(0, w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { mine }, UnitOrder.Haul, 0, 0, null, 77)), "missing pile");
        Assert.Equal(0, w.A.OrderUnits(Me, new UnitOrderCommand(Enumerable.Range(1, UnitRules.MaxOrderUnits + 1).Select(i => (long)i).ToList(), UnitOrder.Move, 1, 1)), "too many units");
        // Through Handle (the network path) as well.
        w.A.Handle(Me, new UnitOrderCommand(new List<long> { mine }, UnitOrder.Move, 3, 3));
        Assert.Equal(UnitOrder.Move, w.A.Units.Get(mine).Order, "Handle applies the order");
        w.A.Handle(Me, new UnitOrderCommand(new List<long> { mine }, UnitOrder.Idle, 0, 0));
        Assert.Equal(UnitOrder.Idle, w.A.Units.Get(mine).Order, "stop order");
        // A finished (non-site) building: the workers walk next to it.
        var chest = AddChest(w, 6, 6);
        Assert.Equal(1, w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { mine }, UnitOrder.Build, 6, 6, null, chest.Id)), "building order taken");
        Assert.Equal(UnitOrder.Move, w.A.Units.Get(mine).Order, "no site: walks there");
    }

    static void MoveOrder()
    {
        var w = Setup();
        var ids = Enumerable.Range(0, 5).Select(i => w.A.SpawnWorker(1, i, 0)).ToList();
        w.A.OrderUnits(Me, new UnitOrderCommand(ids, UnitOrder.Move, 20, 10));
        var goals = ids.Select(id => (w.A.Units.Get(id).GoalX, w.A.Units.Get(id).GoalZ)).ToList();
        Assert.Equal(5, goals.Distinct().Count(), "every unit gets its own spot");
        Run(w, 15, () => w.A.Units.All.All(u => u.Order == UnitOrder.Idle));
        foreach (var u in w.A.Units.All)
        {
            Assert.Equal(UnitOrder.Idle, u.Order, "idle after arriving");
            Assert.True(Math.Sqrt((u.X - 20) * (u.X - 20) + (u.Z - 10) * (u.Z - 10)) < 2.5, $"unit #{u.Id} near the point ({u.X:0.0}, {u.Z:0.0})");
        }
        // Light separation: nobody stands on another.
        var all = w.A.Units.All.ToList();
        for (int i = 0; i < all.Count; i++)
        for (int j = i + 1; j < all.Count; j++)
            Assert.True(Math.Sqrt((all[i].X - all[j].X) * (all[i].X - all[j].X) + (all[i].Z - all[j].Z) * (all[i].Z - all[j].Z)) > 0.3, "units keep a little distance");
    }

    static void WalkAroundWall()
    {
        var w = Setup();
        for (int z = -4; z <= 4; z++) AddChest(w, 3, z);
        long id = w.A.SpawnWorker(1, 0.5, 0.5);
        w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Move, 6.5, 0.5));
        var u = w.A.Units.Get(id);
        bool through = false;
        Run(w, 20, () =>
        {
            if (u.X > 3 - 0.2 && u.X < 4 + 0.2 && u.Z > -4 && u.Z < 5) through = true;
            return u.Order == UnitOrder.Idle;
        });
        Assert.False(through, "never walked through the chests");
        Assert.True(Math.Abs(u.X - 6.5) < 0.6 && Math.Abs(u.Z - 0.5) < 0.6, $"arrived behind the wall ({u.X:0.0}, {u.Z:0.0})");
    }

    static void GatherLoop()
    {
        var w = Setup();
        var t1 = AddTree(w, 2, 0, 8, 0, units: 5);
        var t2 = AddTree(w, 3, 0, 12, 1, units: 5);
        var chest = AddChest(w, -3, 0);
        UseChestAsDropOff(w, chest);
        long id = w.A.SpawnWorker(1, 0, 2);
        var u = w.A.Units.Get(id);
        w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Gather, 8, 0, t1));
        Assert.Equal("axe", u.Tool, "axe in the hand for trees");
        int maxCarry = 0;
        bool sawWork = false, sawDelivering = false;
        Run(w, 90, () =>
        {
            maxCarry = Math.Max(maxCarry, u.CarryCount);
            sawWork |= u.Activity == UnitActivity.Work;
            sawDelivering |= u.Delivering;
            return w.Deposits.Count >= 2;
        });
        Assert.True(sawWork, "the worker chopped");
        Assert.True(maxCarry <= UnitRules.CarryCapacity, $"carries at most {UnitRules.CarryCapacity} ({maxCarry})");
        Assert.True(sawDelivering, "walked to the drop-off with the load");
        Assert.True(w.Deposits.Count >= 2, $"delivered twice ({w.Deposits.Count})");
        Assert.True(w.Deposits.All(d => d.Item == "item.wood" && d.Team == 1 && d.Count > 0), "wood of team 1 delivered");
        Assert.True(w.Changes.IsDepleted(t1), "first tree felled");
        Assert.True(w.Changes.UnitsLeft(t2, 5, 0) < 5, "went on with the next tree");
        var strikes = w.Sink.Events.OfType<NodeChangedEvent>().ToList();
        Assert.True(strikes.Any(e => e.Node == t1 && e.Fx == NodeFx.Felled), "tree falls for viewers");
        Assert.True(strikes.All(e => e.ByNetId == 0), "strikes of workers come from no player");
        Assert.True(w.Sink.Events.OfType<UnitUpsertEvent>().Any(e => e.Unit.CarryCount > 0), "load is sent to clients");
        // The rest of the drops (sticks, saplings, apples) lie on a pile at the tree.
        Assert.True(w.Piles.All.Any(), "other drops on a pile");
    }

    static void NoDropOff()
    {
        var w = Setup();
        var t1 = AddTree(w, 2, 0, 5, 0, units: 3);
        long id = w.A.SpawnWorker(1, 0, 0);
        var u = w.A.Units.Get(id);
        w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Gather, 5, 0, t1));
        Run(w, 20);
        Assert.True(w.Changes.IsDepleted(t1), "tree felled");
        Assert.True(u.CarryCount > 0, "keeps its load");
        Assert.True(u.NoDropOff, "reports that no drop-off is there");
        Assert.Equal("Kein Lager erreichbar", UnitRules.JobText(u), "panel text");
        // A drop-off appears: it delivers.
        var chest = AddChest(w, -2, 0);
        UseChestAsDropOff(w, chest);
        Run(w, 15, () => w.Deposits.Count > 0);
        Assert.True(w.Deposits.Count > 0, "delivered once a drop-off exists");
        Run(w, 2);
        Assert.Equal(UnitOrder.Idle, u.Order, "idle afterwards (no more trees)");
    }

    static void BuildLoop()
    {
        var w = Setup();
        var site1 = AddChest(w, 4, 0);
        var site2 = AddChest(w, 4, 8);
        var work = new Dictionary<long, double> { [site1.Id] = 0, [site2.Id] = 0 };
        var calls = new List<(long Id, double Seconds)>();
        w.A.ConstructionSiteOverride = b => work.TryGetValue(b.Id, out var done) && done < 3;
        w.A.BuildWorkOverride = (bid, s) =>
        {
            calls.Add((bid, s));
            work[bid] += s;
            return work[bid] >= 3;
        };
        long id = w.A.SpawnWorker(1, 0, 0);
        var u = w.A.Units.Get(id);
        Assert.Equal(1, w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Build, 4, 0, null, site1.Id)), "build order");
        Assert.Equal("hammer", u.Tool, "hammer for building");
        Run(w, 30, () => u.Order == UnitOrder.Idle);
        Assert.Equal(3.0, work[site1.Id], "first site got exactly its work");
        Assert.Equal(3.0, work[site2.Id], "went on to the next site nearby");
        Assert.True(calls.All(c => c.Seconds == UnitRules.BuildWorkPerSecond), "one second of work per call");
        Assert.Equal(UnitOrder.Idle, u.Order, "idle when no site is left");
    }

    static void HaulPile()
    {
        var w = Setup();
        var pile = w.Piles.Drop(6, 0, new[] { new ItemStack("item.stone", 14) });
        var chest = AddChest(w, -3, 0);
        UseChestAsDropOff(w, chest);
        long id = w.A.SpawnWorker(1, 0, 0);
        var u = w.A.Units.Get(id);
        Assert.Equal(1, w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Haul, 6, 0, null, pile.Id)), "haul order");
        Run(w, 40, () => u.Order == UnitOrder.Idle);
        Assert.Equal(14, w.Deposits.Sum(d => d.Count), "all 14 stones delivered");
        Assert.True(w.Deposits.All(d => d.Count <= UnitRules.CarryCapacity), "at most 10 per trip");
        Assert.True(w.Piles.Get(pile.Id) == null, "pile gone");
        Assert.True(w.Sink.Events.OfType<PileRemovedEvent>().Any(e => e.PileId == pile.Id), "clients learn the pile is gone");
    }

    static void DebugSpawn()
    {
        var w = Setup();
        w.A.Handle(Me, new DebugSpawnWorkersCommand(3, 5, 5));
        Assert.Equal(0, w.A.WorkerCount(1), "refused without AllowDebugCommands");
        w.A.AllowDebugCommands = true;
        w.A.Handle(Me, new DebugSpawnWorkersCommand(3, 5, 5));
        Assert.Equal(3, w.A.WorkerCount(1), "three workers of the sender's team");
        Assert.Equal(3, w.Sink.Events.OfType<UnitUpsertEvent>().Count(), "announced to everybody");
        Assert.Equal(0, w.A.WorkerCount(2), "none for team 2");
    }
}
