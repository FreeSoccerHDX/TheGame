using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>Many units (0.12): coarse simulation of far units, reconstruction, network interest, path cache, pose codec.</summary>
public static class UnitSimTests
{
    const int Seed = 4242;
    const int Me = NetConst.HostNetId;
    const int Far = 2;

    public static void Register(Action<string, Action> add)
    {
        add("unit sim: after a move the load goes to the drop-off that is near now", NearestDropOffAfterMove);
        add("unit sim: a far worker gathers and delivers by timers (coarse, no path search)", CoarseGatherCycle);
        add("unit sim: a coarse worker comes back to the full simulation near a player, on a free spot", Reconstruction);
        add("unit sim: a client gets units only within its interest area, catch-up on approach", InterestFilter);
        add("unit sim: the second walk on the same route uses the path cache", PathCacheHit);
        add("unit sim: pose codec round trip (centimetres, facing, velocity, activity)", PoseCodec);
    }

    // ---------------------------------------------------------------- fixtures (as in UnitTests)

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
        public readonly List<(int To, GameEvent E)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((-1, e));
    }

    sealed class World
    {
        public WorldChanges Changes;
        public FakeNodes Nodes;
        public GameAuthority A;
        public CaptureSink Sink;
        public List<(int Team, string Item, int Count)> Deposits = new();
    }

    static World Setup()
    {
        var w = new World { Changes = new WorldChanges(Seed) { Now = 1000 }, Nodes = new FakeNodes(), Sink = new CaptureSink() };
        w.A = new GameAuthority(w.Changes, new PileStore(), w.Nodes) { Sink = w.Sink, Events = new EventBus() };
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

    /// <summary>0.52.1: a worker who used one store takes his next load, far from it, to the drop-off that is near now.</summary>
    static void NearestDropOffAfterMove()
    {
        var w = Setup();
        const double X = 2000;
        var far = AddChest(w, (int)X - 3, 0);
        var near = AddChest(w, (int)X + 40, 0);
        var at = new List<double>();
        w.A.DropOffOverride = b => b.Id == far.Id || b.Id == near.Id;
        w.A.DepositOverride = (team, item, count) => count;
        w.A.UnitDeposited += (u, item, offered, accepted) => at.Add(u.X);
        long id = w.A.SpawnWorker(1, X, 2);
        var unit = w.A.Units.Get(id);
        void Load(double x)
        {
            unit.X = x;
            unit.Order = UnitOrder.Carry;
            unit.Carry = unit.Want = "item.wood";
            unit.CarryCount = 3;
            unit.Delivering = true;
            int before = at.Count;
            Run(w, 40, () => at.Count > before);
        }
        Load(X);
        Load(X + 30);
        Assert.True(at.Count == 2 && at[0] < X + 10 && at[1] > X + 25, $"each load goes to the near store (handed in at {string.Join(", ", at)})");
    }

    static void CoarseGatherCycle()
    {
        var w = Setup();
        const double X = 2000;
        // Ids on the real tree grid: the coarse search looks the nodes up by grid cell.
        var t1 = AddTree(w, (long)((X + 8) / ResourceId.TreeGrid), 0, X + 8, 0, units: 5);
        AddTree(w, (long)((X + 12) / ResourceId.TreeGrid), 0, X + 12, 1, units: 5);
        var chest = AddChest(w, (int)X - 3, 0);
        UseChestAsDropOff(w, chest);
        long id = w.A.SpawnWorker(1, X, 2);
        var u = w.A.Units.Get(id);
        Assert.Equal(1, w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Gather, X + 8, 0, t1)), "order accepted");
        Run(w, 240, () => w.Deposits.Count >= 2);
        Assert.True(w.A.UnitStats.CoarseUnits == 1 && w.A.UnitStats.ActiveUnits == 0, "the far worker runs the coarse simulation");
        Assert.Equal(0L, w.A.UnitStats.PathSearches, "no path search for a far worker");
        Assert.True(w.Deposits.Count >= 2, $"delivered twice by timers ({w.Deposits.Count})");
        Assert.True(w.Deposits.All(d => d.Item == "item.wood" && d.Team == 1 && d.Count > 0), "wood of team 1 delivered");
        Assert.True(w.Changes.IsDepleted(t1), "first tree felled");
        Assert.True(Math.Abs(u.X - X) < 30 && Math.Abs(u.Z) < 30, $"plausible position near the camp ({u.X:0.0}, {u.Z:0.0})");
        Assert.True(double.IsFinite(u.X) && double.IsFinite(u.Z), "finite position");
    }

    static void Reconstruction()
    {
        var w = Setup();
        const double X = 2000;
        var chest = AddChest(w, (int)X, 0);
        long id = w.A.SpawnWorker(1, X + 3, 0);
        var u = w.A.Units.Get(id);
        Run(w, 2);
        Assert.Equal(1, w.A.UnitStats.CoarseUnits, "coarse while no player is near");
        // Far away nobody sees it: the coarse unit may end up inside a building (straight-line walking).
        u.X = chest.GetFootprint().CenterX;
        u.Z = chest.GetFootprint().CenterZ;
        w.A.UpdatePosition(Me, X - 20, 0, false);
        Run(w, 1.5);
        Assert.Equal(0, w.A.UnitStats.CoarseUnits, "back to the full simulation near the player");
        Assert.True(w.A.UnitStats.Reconstructed >= 1, "reconstructed");
        Assert.True(chest.GetFootprint().DistanceTo(u.X, u.Z) >= UnitRules.Radius - 1e-6, $"moved out of the chest ({u.X:0.00}, {u.Z:0.00})");
        // A move order now uses a real path search again.
        w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Move, X - 10, 3));
        Run(w, 20, () => u.Order == UnitOrder.Idle);
        Assert.True(w.A.UnitStats.PathSearches >= 1, "full simulation searches paths");
        Assert.True(Math.Abs(u.X - (X - 10)) < 0.6 && Math.Abs(u.Z - 3) < 0.6, $"arrived ({u.X:0.0}, {u.Z:0.0})");
    }

    static void InterestFilter()
    {
        var w = Setup();
        w.A.AddPlayer(Far, null, 3000, 3000);
        long near = w.A.SpawnWorker(1, 5, 0);
        long far = w.A.SpawnWorker(1, 3000 + 5, 3000);
        w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { near, far }, UnitOrder.Move, 0, 0));
        w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { far }, UnitOrder.Move, 3000 - 10, 3000));
        w.Sink.Events.Clear();
        Run(w, 3);
        static IEnumerable<long> PoseIds(CaptureSink s, int to) =>
            s.Events.Where(e => e.To == to && e.E is UnitPosesEvent).SelectMany(e => UnitPoseCodec.Decode(((UnitPosesEvent)e.E).Data)).Select(p => p.Id);
        static IEnumerable<long> UpsertIds(CaptureSink s, int to) =>
            s.Events.Where(e => e.To == to && e.E is UnitUpsertEvent).Select(e => ((UnitUpsertEvent)e.E).Unit.Id);
        Assert.True(PoseIds(w.Sink, Me).Contains(near) && !PoseIds(w.Sink, Me).Contains(far), "host: poses of its near unit only");
        Assert.True(PoseIds(w.Sink, Far).Contains(far) && !PoseIds(w.Sink, Far).Contains(near), "far client: poses of its near unit only");
        Assert.False(UpsertIds(w.Sink, Far).Contains(near), "far client gets no state of the distant unit");
        Assert.False(w.Sink.Events.Any(e => e.To == -1 && e.E is UnitPosesEvent or UnitUpsertEvent), "no unit broadcasts");

        // The far client walks over: catch-up state, then positions.
        w.Sink.Events.Clear();
        w.A.UpdatePosition(Far, 10, 0, false);
        Run(w, 2);
        Assert.True(UpsertIds(w.Sink, Far).Contains(near), "catch-up state of the unit on approach");
        // It carries the pose as well; a unit that stands still needs no other message.
        var told = w.Sink.Events.Where(e => e.To == Far && e.E is UnitUpsertEvent up && up.Unit.Id == near).Select(e => ((UnitUpsertEvent)e.E).Unit).Last();
        var real = w.A.Units.Get(near);
        Assert.True(PoseIds(w.Sink, Far).Contains(near) || (Math.Abs(told.X - real.X) < 0.02 && Math.Abs(told.Z - real.Z) < 0.02), "position of the unit on approach");

        // The far-away unit's state changes are not sent to anyone near the origin.
        w.Sink.Events.Clear();
        w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { far }, UnitOrder.Move, 3000 + 20, 3000));
        Run(w, 1);
        Assert.False(UpsertIds(w.Sink, Me).Contains(far) || UpsertIds(w.Sink, Far).Contains(far), "no state of units outside every interest area");
    }

    static void PathCacheHit()
    {
        var w = Setup();
        for (int z = -4; z <= 4; z++) AddChest(w, 3, z);
        long a = w.A.SpawnWorker(1, 0.5, 0.5);
        w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { a }, UnitOrder.Move, 6.5, 0.5));
        var ua = w.A.Units.Get(a);
        Run(w, 20, () => ua.Order == UnitOrder.Idle);
        long searches = w.A.UnitStats.PathSearches;
        Assert.True(searches >= 1, "the first walk searched a path");
        Assert.Equal(0L, w.A.UnitStats.PathCacheHits, "no cache hit yet");
        long b = w.A.SpawnWorker(1, 0.7, 0.3);
        w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { b }, UnitOrder.Move, 6.5, 0.5));
        var ub = w.A.Units.Get(b);
        Run(w, 20, () => ub.Order == UnitOrder.Idle);
        Assert.True(w.A.UnitStats.PathCacheHits >= 1, "second walk used the cached path");
        Assert.Equal(searches, w.A.UnitStats.PathSearches, "no new search");
        Assert.True(Math.Abs(ub.X - 6.5) < 1.2 && Math.Abs(ub.Z - 0.5) < 1.2, $"arrived behind the wall ({ub.X:0.0}, {ub.Z:0.0})");
        // A changed building set drops the cache.
        AddChest(w, 3, 5);
        long c = w.A.SpawnWorker(1, 0.6, 0.6);
        w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { c }, UnitOrder.Move, 6.5, 0.5));
        var uc = w.A.Units.Get(c);
        Run(w, 20, () => uc.Order == UnitOrder.Idle);
        Assert.True(w.A.UnitStats.PathSearches > searches, "new search after a building change");
    }

    static void PoseCodec()
    {
        var poses = new List<UnitPose>
        {
            new(7, 1234.567, -89.01, 1.2f, 2.5f, -1.0f, UnitActivity.Walk),
            new(3, -5000.25, 4000.75, -3.0f, 0f, 0f, UnitActivity.Work),
            new(900000, 0, 0, 0f, 100f, -100f, UnitActivity.Idle),
        };
        var back = UnitPoseCodec.Decode(UnitPoseCodec.Encode(poses));
        Assert.Equal(poses.Count, back.Count, "count");
        for (int i = 0; i < poses.Count; i++)
        {
            Assert.Equal(poses[i].Id, back[i].Id, "id");
            Assert.Near(poses[i].X, back[i].X, 0.006, "x in cm");
            Assert.Near(poses[i].Z, back[i].Z, 0.006, "z in cm");
            double df = Math.Abs(Math.IEEERemainder(poses[i].Facing - back[i].Facing, Math.Tau));
            Assert.True(df < 0.03, $"facing ({poses[i].Facing} vs {back[i].Facing})");
            Assert.Equal(poses[i].Activity, back[i].Activity, "activity");
        }
        Assert.Near(2.5, back[0].VX, 0.03, "velocity");
        Assert.Near(127 / 20.0, back[2].VX, 0.01, "velocity clamped");
        Assert.True(UnitPoseCodec.Encode(poses).Length < 3 * 16, "compact");
        Assert.Equal(0, UnitPoseCodec.Decode(new byte[] { 9, 1, 2 }).Count, "unknown version gives nothing");
        Assert.True(UnitPoseCodec.Decode(UnitPoseCodec.Encode(poses)[..7]).Count <= 1, "cut data does not throw");
    }
}
