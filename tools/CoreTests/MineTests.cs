using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>Mine (0.13): data, placement, workers inside (hidden), production, carrying out to the store, full store, coarse simulation, save/sync.</summary>
public static class MineTests
{
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("mine: data – def with workers, stone job category, mine table, icon, age; sounds exist", Data);
        add("mine: placement needs rock nodes within range or a slope; flat open land is refused", Placement);
        add("mine: an employed worker walks to the portal and goes inside (hidden, counted, not pushed, clients told)", EnterHidden);
        add("mine: inside the worker mines slowly, comes out with a full load, carries it to the store and goes back in", ProduceAndCarry);
        add("mine: research carry capacity sets the load", CarryResearch);
        add("mine: store full when he comes out -> he rests at the store with his load, delivers after the rest", StoreFullRests);
        add("mine: far from every player (coarse simulation) the mine still produces and delivers", Coarse);
        add("mine: workers leave the mine when it is removed or the stone priority goes off", Leave);
        add("mine: after save/load (units.json) the miner is still employed and goes back in; snapshot and clone carry the flag", SaveAndSync);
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
        public readonly List<(int To, GameEvent E)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((-1, e));
    }

    sealed class World
    {
        public WorldChanges Changes;
        public FakeNodes Nodes;
        public GameAuthority A;
        public Sink Sink;
        public Building Mine, Center;
        public readonly List<(string Item, int Count)> Produced = new();
        public readonly List<(long Unit, bool In)> Doors = new();
    }

    static World Setup(bool far = false, bool center = true)
    {
        AttributeDatabase.Reset(); // 0.45: without the base aura of a hero standing near
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var w = new World { Changes = new WorldChanges(7) { Now = 1000 }, Nodes = new FakeNodes(), Sink = new Sink() };
        w.A = new GameAuthority(w.Changes, new PileStore(), w.Nodes) { Sink = w.Sink, GroundAt = (x, z) => 2f };
        if (!far) w.A.AddPlayer(NetConst.HostNetId, new Inventory(24), 0, 0);
        else w.A.AddPlayer(NetConst.HostNetId, new Inventory(24), 5000, 5000); // a player far away: coarse
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = JobRules.MaxPriority, ["food"] = 0, ["build"] = 0, ["transport"] = 0 });
        w.Mine = w.A.Buildings.Add(new Building { Def = MineRules.Mine, X = 0, Z = 0, Team = Team });
        if (center) w.Center = w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -16, Z = -4, Team = Team });
        w.A.MineProduced += (b, item, n) => w.Produced.Add((item, n));
        w.A.MineEntered += (u, b, inside) => w.Doors.Add((u.Id, inside));
        return w;
    }

    static Unit Spawn(World w, double dx = 0)
    {
        var f = w.Mine.GetFootprint();
        return w.A.Units.Get(w.A.SpawnWorker(Team, f.CenterX + dx, f.Z0 - 3.0));
    }

    static void Run(World w, double seconds, Func<bool> until = null, double step = 0.1)
    {
        for (double t = 0; t < seconds; t += step)
        {
            w.Changes.Now += step;
            w.A.Tick(step);
            if (until != null && until()) return;
        }
    }

    static double SecondsPerLoad(World w) =>
        w.A.WorkerCarryCapacity(Team) / (BuildingDatabase.Get(MineRules.Mine).Mine.Produces[0].PerMinute / 60.0);

    // ---------------------------------------------------------------- tests

    static void Data()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        Assert.Equal(0, BuildingDatabase.Warnings.Count, "warnings: " + string.Join("; ", BuildingDatabase.Warnings));
        var def = BuildingDatabase.Get(MineRules.Mine);
        Assert.True(def != null && MineRules.IsMine(def), "mine defined with a mine block");
        Assert.Equal(3, def.WorkerSlots, "three workers");
        Assert.Equal(JobCategory.Stone, JobRules.CategoryOf(def), "job category stone");
        Assert.True(def.Mine.Produces.Any(p => p.Item == MineRules.Stone && p.PerMinute > 0), "produces stone");
        Assert.True(ItemDatabase.Get(MineRules.Stone) != null, "stone is an item");
        Assert.True(def.Cost.Any(c => c.Item == "item.wood") && def.Cost.Any(c => c.Item == "item.stone"), "costs wood and stone");
        Assert.True(TechDatabase.Ages.Any(a => a.Id == def.Age), $"age {def.Age} exists");
        Assert.True(File.Exists(Path.Combine(Program.DataFolder, "..", "assets", "icons", def.Icon)), $"icon {def.Icon}");
        foreach (var f in new[] { "mine_inside_1.wav", "mine_door.wav" })
            Assert.True(File.Exists(Path.Combine(Program.DataFolder, "..", "assets", "audio", "sfx", f)), $"sound {f}");
        // Weighted pick: a table with two items gives both over many trips, deterministic per worker and trip.
        var m = new MineDef { Produces = new List<MineYield> { new() { Item = "a", PerMinute = 9 }, new() { Item = "b", PerMinute = 1 } } };
        var picks = Enumerable.Range(0, 400).Select(t => MineRules.Pick(m, 7, t).Item).ToList();
        int b = picks.Count(p => p == "b");
        Assert.True(b > 10 && b < 90, $"rare item about 10 %: {b}/400");
        Assert.Equal(MineRules.Pick(m, 7, 3), MineRules.Pick(m, 7, 3), "deterministic");
        Assert.Equal((null, 0.0), MineRules.Pick(new MineDef(), 1, 0), "empty table");
    }

    static void Placement()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var def = BuildingDatabase.Get(MineRules.Mine);
        var nodes = new FakeNodes();
        Func<double, double, float> flat = (x, z) => 2f;
        Assert.Equal(MineRules.TextNeedsRock, GameAuthority.PlacementProblem(def, 0, 0, 0, flat, nodes, null, null), "flat land without rocks");
        // 0.36: rocks nearby no longer count (playtest: a mine on flat ground beside the town centre).
        var rock = new ResourceId(ResourceKind.Rock, 3, 0);
        nodes.Map[rock] = new NodeFacts(ResourceDatabase.Get(ResourceDatabase.Rock), 12, 1.5, 2f, 5, 0f, 0.8f);
        Assert.Equal(MineRules.TextNeedsRock, GameAuthority.PlacementProblem(def, 0, 0, 0, flat, nodes, null, null), "a rock 9 m away is not enough");
        // A gentle slope 2 m behind the footprint: refused (no wall).
        int s = def.SizeZ; // 0.37: 5×4
        Func<double, double, float> hill = (x, z) => z > s + 2 ? 2f + (float)Math.Min(4, (z - s - 2) * 0.8) : 2f;
        for (int r = 0; r < 4; r++)
            Assert.Equal(MineRules.TextNeedsRock, GameAuthority.PlacementProblem(def, 0, 2, r, hill, null, null, null), $"gentle slope, turn {r}");
        // A wall 6 m high right behind the back edge (z = s for a mine at 0..s turned with its back to +Z, rotation 0).
        Func<double, double, float> wall = (x, z) => z <= s ? 2f : 2f + (float)Math.Min(6, (z - s) * 3);
        Assert.Equal(null, GameAuthority.PlacementProblem(def, 0, 0, 0, wall, null, null, null), "back against the wall");
        Assert.Equal(MineRules.TextNeedsRock, GameAuthority.PlacementProblem(def, 0, 0, 2, wall, null, null, null), "portal towards the wall: refused");
        Assert.Equal(MineRules.TextNeedsRock, GameAuthority.PlacementProblem(def, 0, -4, 0, wall, null, null, null), "4 m in front of the wall: refused");
        Assert.Equal(MineRules.TextNeedsRock, GameAuthority.PlacementProblem(def, 0, -8, 0, wall, null, null, null), "8 m in front: refused");
        // The build menu snaps only from close by: 2 m off the spot yes, 9 m off no.
        Assert.True(MineRules.SnapToCliff(def, 0, -2, 0, wall) is { } near && near.Z == 0 && near.Rotation == 0, "snaps from 2 m");
        Assert.True(MineRules.SnapToCliff(def, 0, -9, 0, wall) == null, "no snap from 9 m on flat ground");
        // Other buildings ignore the rule.
        Assert.Equal(null, GameAuthority.PlacementProblem(BuildingDatabase.Get(VillageRules.Storehouse), 0, 0, 0, flat, nodes, null, null), "storehouse anywhere");
        // The portal is in front of the footprint for every rotation.
        var b = new Building { Def = MineRules.Mine, X = 0, Z = 0 };
        for (int r = 0; r < 4; r++)
        {
            b.Rotation = r;
            var f = b.GetFootprint(def);
            var (px, pz) = MineRules.Portal(b, def);
            Assert.Near(MineRules.PortalGap, f.DistanceTo(px, pz), 1e-9, $"portal outside the footprint, rotation {r}");
            var (fx, fz) = MineRules.Front(r);
            Assert.True((px - f.CenterX) * fx + (pz - f.CenterZ) * fz > 0, $"portal at the front, rotation {r}");
        }
    }

    static void EnterHidden()
    {
        var w = Setup();
        var u = Spawn(w);
        Run(w, 30, () => u.Activity == UnitActivity.Inside);
        Assert.Equal(UnitActivity.Inside, u.Activity, "inside");
        Assert.True(u.Order == UnitOrder.Work && u.Target == w.Mine.Id && u.Auto, "employed by the board");
        Assert.Equal(1, w.A.InsideCount(w.Mine.Id), "counted inside");
        Assert.Equal(1, w.A.WorkersAt(w.Mine.Id), "works at the mine");
        var (px, pz) = MineRules.Portal(w.Mine, BuildingDatabase.Get(MineRules.Mine));
        Assert.True(Math.Sqrt((u.X - px) * (u.X - px) + (u.Z - pz) * (u.Z - pz)) < 0.6, "went in at the portal");
        Assert.True(w.Sink.Events.Any(e => e.E is UnitUpsertEvent up && up.Unit.Id == u.Id && up.Unit.Activity == UnitActivity.Inside), "clients told");
        Assert.True(w.Doors.Contains((u.Id, true)), "MineEntered");
        // A second worker walking to the portal does not push the hidden one around.
        var o = Spawn(w, 0.4);
        double x0 = u.X, z0 = u.Z;
        Run(w, 20, () => o.Activity == UnitActivity.Inside);
        Assert.Equal(UnitActivity.Inside, o.Activity, "second worker inside");
        Assert.Equal(2, w.A.InsideCount(w.Mine.Id), "two inside");
        Assert.True(u.X == x0 && u.Z == z0, "the hidden worker stayed where he went in");
        Assert.True(u.VX == 0 && u.VZ == 0, "no velocity");
        Assert.True(w.A.MineProgress(u) > 0, "mining");
        Assert.True(w.A.MineProgress(u) < 1, "not done yet");
    }

    static void ProduceAndCarry()
    {
        var w = Setup();
        var u = Spawn(w);
        Run(w, 30, () => u.Activity == UnitActivity.Inside);
        double t0 = w.Changes.Now;
        int cap = w.A.WorkerCarryCapacity(Team);
        Run(w, SecondsPerLoad(w) * 0.8);
        Assert.Equal(UnitActivity.Inside, u.Activity, "still inside before the load is full");
        Assert.Equal(0, w.Produced.Count, "nothing yet");
        Run(w, SecondsPerLoad(w), () => w.Produced.Count > 0);
        double took = w.Changes.Now - t0;
        Assert.True(took > SecondsPerLoad(w) - 1 && took < SecondsPerLoad(w) + 1, $"one load takes {took:0.0} s");
        Assert.True(w.Produced.SequenceEqual(new[] { (MineRules.Stone, cap) }), "MineProduced");
        Assert.True(GameAuthority.StoredCount(w.Mine, MineRules.Stone) == cap, "the load lies in the mine's storage");
        Assert.True(u.Activity == UnitActivity.Inside && u.CarryCount == 0, "the miner stays inside and carries nothing");
        int full = TransportRules.OutputCap(w.Mine, BuildingDatabase.Get(MineRules.Mine));
        Run(w, SecondsPerLoad(w) * 12, () => u.Activity != UnitActivity.Inside);
        Assert.Equal(full, GameAuthority.StoredCount(w.Mine, MineRules.Stone), "he mines until the output is full");
        Run(w, 2);
        Assert.True(u.Order == UnitOrder.Work && u.Activity == UnitActivity.Idle && u.WaitReason == TransportRules.TextOutputFull, $"then waits outside for a carrier ({u.Order}, {u.WaitReason})");
        // Transport on: a second worker becomes the carrier, the miner goes back in.
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["stone"] = JobRules.MaxPriority, ["transport"] = JobRules.MaxPriority });
        var c = w.A.Units.Get(w.A.SpawnWorker(Team, -16, -10));
        w.A.Handle(NetConst.HostNetId, new WorkerMindCommand(new List<long> { c.Id }, -1));
        int stone0 = w.A.VillageCount(Team, MineRules.Stone);
        Run(w, 120, () => w.A.VillageCount(Team, MineRules.Stone) > stone0 && u.Activity == UnitActivity.Inside);
        Assert.True(w.A.VillageCount(Team, MineRules.Stone) > stone0, "the carrier brings the stone to the store");
        Assert.Equal(UnitActivity.Inside, u.Activity, "the miner is back inside");
        Assert.True(c.Porter == TransportRules.VillagePorter || u.Porter == 0, "only the other one carries");
    }

    static void CarryResearch()
    {
        var w = Setup();
        w.A.Tech.Team(Team).Researched.Add("tech.baskets"); // +5 carry (TechTests)
        w.A.Tech.Raise(Team);
        int cap = w.A.WorkerCarryCapacity(Team);
        Assert.True(cap > UnitRules.CarryCapacity, $"research raises the capacity: {cap}");
        var u = Spawn(w);
        Run(w, 30 + SecondsPerLoad(w) + 5, () => w.Produced.Count > 0);
        Assert.True(u.Activity == UnitActivity.Inside && w.Produced.FirstOrDefault().Item2 == cap, "load = researched capacity");
    }

    static void StoreFullRests()
    {
        var w = Setup();
        var u = Spawn(w);
        Run(w, 30, () => u.Activity == UnitActivity.Inside);
        int cap = w.A.StorageCapacity(Team, MineRules.Stone);
        w.A.VillageDeposit(Team, MineRules.Stone, cap); // the store fills up while he mines
        Assert.True(w.A.IsStorageFull(Team, MineRules.Stone), "store full");
        w.A.InsertInto(w.Mine, MineRules.Stone, 1000); // and the mine's own storage
        Run(w, SecondsPerLoad(w) + 40, () => u.Resting || u.Order == UnitOrder.Idle);
        Assert.True((u.Resting || u.Order == UnitOrder.Idle) && u.Activity != UnitActivity.Inside, "nothing can be mined: free for other work");
        Assert.True(u.CarryCount == 0, "he has nothing in his hands");
        // Room in the mine again (a carrier came): he goes back in.
        w.A.Village.Take(Team, MineRules.Stone, 50);
        while (w.A.ExtractFrom(w.Mine, i => i == MineRules.Stone, 1000).Count > 0) { }
        Run(w, 240, () => u.Activity == UnitActivity.Inside);
        Assert.True(u.Activity == UnitActivity.Inside, $"back inside ({u.Order} {u.Activity} {u.WaitReason} auto {u.Auto} resting {u.Resting} mind {u.Mind} stored {GameAuthority.StoredCount(w.Mine, MineRules.Stone)})");
    }

    static void Coarse()
    {
        var w = Setup(far: true);
        var ids = new List<long> { Spawn(w).Id, Spawn(w, 1).Id, Spawn(w, -1).Id };
        int Stone() => GameAuthority.StoredCount(w.Mine, MineRules.Stone);
        int maxInside = 0;
        Run(w, 40 + SecondsPerLoad(w) + 60, () =>
        {
            maxInside = Math.Max(maxInside, w.A.InsideCount(w.Mine.Id));
            return Stone() >= 3 * w.A.WorkerCarryCapacity(Team);
        }, step: 0.25);
        Assert.True(w.A.UnitStats.CoarseUnits > 0, "coarse simulation");
        Assert.Equal(3, maxInside, "three inside at once");
        Assert.Equal(3 * w.A.WorkerCarryCapacity(Team), Stone(), "three loads mined");
        Run(w, 40, () => w.A.InsideCount(w.Mine.Id) == 3, step: 0.25);
        Assert.Equal(3, w.A.InsideCount(w.Mine.Id), "back inside");
        // A fourth worker finds no slot.
        var extra = Spawn(w, 2);
        Run(w, 20, step: 0.25);
        Assert.False(extra.Order == UnitOrder.Work && extra.Target == w.Mine.Id, "only three slots");
    }

    static void Leave()
    {
        var w = Setup();
        var u = Spawn(w);
        Run(w, 30, () => u.Activity == UnitActivity.Inside);
        w.A.SetJobPriorities(Team, JobRules.OffPriorities);
        Run(w, 1);
        Assert.True(u.Activity != UnitActivity.Inside && u.Order == UnitOrder.Idle, "stone off: out and idle");
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["stone"] = JobRules.MaxPriority });
        Run(w, 40, () => u.Activity == UnitActivity.Inside);
        Assert.Equal(UnitActivity.Inside, u.Activity, "in again");
        w.A.Buildings.Remove(w.Mine.Id);
        Run(w, 1);
        Assert.True(u.Activity != UnitActivity.Inside && u.Order != UnitOrder.Work, "mine gone: out");
        Assert.True(w.Sink.Events.Any(e => e.E is UnitUpsertEvent up && up.Unit.Id == u.Id && up.Unit.Activity != UnitActivity.Inside), "clients see him again");
    }

    static void SaveAndSync()
    {
        var w = Setup();
        var u = Spawn(w);
        Run(w, 30, () => u.Activity == UnitActivity.Inside);
        string folder = Program.NewTempFolder("mine_units");
        w.A.Units.Save(folder);
        var back = new UnitStore();
        back.Load(folder);
        var b = back.Get(u.Id);
        // units.json keeps the order and the mine; the activity is not loaded (Idle): he goes in again at the portal.
        Assert.True(b != null && b.Order == UnitOrder.Work && b.Target == w.Mine.Id, "employed at the mine after load");
        // A fresh authority with the loaded units goes on mining and delivers.
        var w2 = new World { Changes = new WorldChanges(7) { Now = 2000 }, Nodes = new FakeNodes(), Sink = new Sink() };
        w2.A = new GameAuthority(w2.Changes, new PileStore(), w2.Nodes) { Sink = w2.Sink, GroundAt = (x, z) => 2f, Buildings = w.A.Buildings, Units = back };
        w2.A.AddPlayer(NetConst.HostNetId, new Inventory(24), 0, 0);
        w2.A.SetJobPriorities(Team, new Dictionary<string, int> { ["stone"] = JobRules.MaxPriority });
        w2.Mine = w.Mine;
        Run(w2, 5, () => w2.A.InsideCount(w.Mine.Id) == 1);
        Assert.Equal(1, w2.A.InsideCount(w.Mine.Id), "inside again right away");
        Assert.Equal(1, w2.A.WorkersAt(w.Mine.Id), "employed after load");
        Run(w2, SecondsPerLoad(w2) + 40, () => GameAuthority.StoredCount(w2.Mine, MineRules.Stone) > 0);
        Assert.True(GameAuthority.StoredCount(w2.Mine, MineRules.Stone) > 0, "mines on after load");
        // A client mirror sees the flag in the snapshot.
        var snap = w.A.Snapshot();
        Assert.True(snap.Units.Any(x => x.Id == u.Id && x.Activity == UnitActivity.Inside), "snapshot");
        Assert.Equal(UnitActivity.Inside, u.Clone().Activity, "clone");
    }
}
