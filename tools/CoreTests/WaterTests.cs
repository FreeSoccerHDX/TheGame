using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox.CoreTests;

/// <summary>0.40 water foundation: depth map, shore placement, routes over the water, boat motion, boats on the authority (far simulation, sending, save).</summary>
public static class WaterTests
{
    const int P1 = NetConst.HostNetId, P2 = 2, P3 = 3;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("water: depth map samples once, closed places and the world edge are land, buildings in the water block", Map);
        add("water: shore rule (water side, rotation hint, too shallow, pond too small)", Shore);
        add("water: routes go around land, through a narrow strait and into a bay; other waters are recognised", Routes);
        add("water: a goal on land ends at the nearest navigable water; draught decides about shallows", Goals);
        add("water: 8 km over a generated world: bounded work, every leg navigable", LongRoute);
        add("boats: motion turns, slows down, arrives without touching land; the helm stops at the shore", Motion);
        add("boats: authority sails near (every tick) and far (once a second) to the same place, piers force a new route", Sailing);
        add("boats: sent to the own team everywhere, to others only near; gone and out of view", Sending);
        add("boats: boats.json round trip, capture = sync save bytes, routes go on after loading, old worlds without the file", Saving);
    }

    /// <summary>Sea of the given depth with round islands.</summary>
    static Func<double, double, float> Sea(float depth, params (double X, double Z, double R)[] islands) => (x, z) =>
    {
        double h = -depth;
        foreach (var (ix, iz, r) in islands)
        {
            double d = Math.Sqrt((x - ix) * (x - ix) + (z - iz) * (z - iz));
            h = Math.Max(h, (r - d) * 0.15);
        }
        return (float)Math.Min(h, 3);
    };

    /// <summary>Land for x &lt; 0 rising from the water line, sea floor falling with the slope for x &gt; 0.</summary>
    static Func<double, double, float> Coast(double slope) => (x, z) => (float)(x < 0 ? Math.Min(3, 0.1 - x * 0.1) : Math.Max(-8, -x * slope));

    static void CheckRoute(WaterMap map, double sx, double sz, WaterRoute r, float depth, string what)
    {
        var at = (X: sx, Z: sz);
        int work = 0;
        foreach (var p in r.Points)
        {
            Assert.True(map.LineOpen(at.X, at.Z, p.X, p.Z, depth, ref work), $"{what}: leg {at.X:0},{at.Z:0} - {p.X:0},{p.Z:0} is navigable");
            at = p;
        }
    }

    static void Map()
    {
        int calls = 0;
        var ground = Sea(5, (0, 0, 40));
        var map = new WaterMap((x, z) => { calls++; return ground(x, z); }, (x, z) => x > 400 && z > 400) { Bounds = (-500, -500, 500, 500) };
        Assert.Near(5, map.DepthAt(200, 200), 0.06, "depth of the open sea");
        Assert.Equal(0f, map.DepthAt(0, 0), "island");
        int before = calls;
        for (int i = 0; i < 50; i++) map.DepthAt(200 + i % 3, 200);
        Assert.Equal(before, calls, "kept samples are not asked again");
        Assert.Equal(0f, map.DepthAt(450, 450), "closed place");
        Assert.Equal(0f, map.DepthAt(600, 0), "outside the bounds");
        Assert.True(map.OpenAt(100, 100, 0.5f), "open");
        map.SetObstacles(new[] { new Footprint(98, 98, 4, 4) });
        Assert.False(map.OpenAt(100, 100, 0.5f), "a building in the water");
        Assert.False(map.OpenAt(104, 100, 0.5f), "and the clearance around it");
        Assert.True(map.OpenAt(112, 100, 0.5f), "free beside it");
        map.SetObstacles(null);
        Assert.True(map.OpenAt(100, 100, 0.5f) && map.ObstacleVersion == 2, "removed again");
    }

    static void Shore()
    {
        var map = new WaterMap(Coast(0.2));
        // A 4x4 building whose east side is 2 m from the water line.
        var f = new Footprint(-6, 0, 4, 4);
        int east = Enumerable.Range(0, 4).First(r => LevelRules.Front(r) == (1, 0)), west = (east + 2) % 4;
        string p = WaterRules.ShoreProblem(f, east, map, ShoreNeeds.Harbour, out var spot, out int hint);
        Assert.True(p == null && hint == -1, "harbour with the water side to the sea: " + p);
        Assert.True(spot.ShoreX is > 0 and < 3 && spot.LaunchX > spot.ShoreX && map.DepthAt(spot.LaunchX, spot.LaunchZ) >= 0.45f, $"launch point in navigable water ({spot.LaunchX:0.0})");
        p = WaterRules.ShoreProblem(f, west, map, ShoreNeeds.Harbour, out _, out hint);
        Assert.True(p == WaterRules.TextTurn && hint == east, "wrong side: hint to turn");
        p = WaterRules.ShoreProblem(new Footprint(-60, 0, 4, 4), east, map, ShoreNeeds.Harbour, out _, out hint);
        Assert.True(p == string.Format(WaterRules.TextNoShore, 5) && hint == -1, "far from the water: " + p);
        p = WaterRules.ShoreProblem(new Footprint(-4, 0, 4, 4), east, new WaterMap(Coast(0.0063)), ShoreNeeds.Harbour, out _, out _);
        Assert.Equal(WaterRules.TextShallow, p, "a very flat coast");
        // A pond of 30 m radius: enough for the fisher, too small for a harbour.
        var pond = new WaterMap((x, z) => (float)(Math.Sqrt((x - 30) * (x - 30) + (z - 2) * (z - 2)) - 30) * 0.2f);
        Assert.Equal(WaterRules.TextTooSmall, WaterRules.ShoreProblem(f, east, pond, ShoreNeeds.Harbour, out _, out _), "pond: no harbour");
        Assert.True(WaterRules.ShoreProblem(f, east, pond, ShoreNeeds.Fisher, out _, out _) == null, "pond: fisher");
    }

    static void Routes()
    {
        var map = new WaterMap(Sea(5, (300, 0, 120), (300, 260, 120)));
        var r = WaterRoute.Run(map, 0, 0, 600, 0, 0.5f);
        Assert.True(r.Status == RouteStatus.Found && !r.GoalMoved, "around the island: " + r.Status);
        CheckRoute(map, 0, 0, r, 0.5f, "island");
        Assert.True(r.Length < 760, $"not a big detour: {r.Length:0} m");
        Assert.True(r.Points.Count < 25, $"pulled straight: {r.Points.Count} points");
        Assert.True(r.Points[^1] == (600.0, 0.0), "ends at the goal");
        // A wall of land with one strait of 14 m, 2 km away from start and goal.
        Func<double, double, float> strait = (x, z) => Math.Abs(x - 2000) < 40 && Math.Abs(z - 900) > 7 ? 2f : -6f;
        map = new WaterMap(strait) { Bounds = (-200, -1500, 4200, 1500) };
        r = WaterRoute.Run(map, 0, 0, 4000, 0, 0.8f);
        Assert.True(r.Status == RouteStatus.Found, $"through the strait: {r.Status}, work {r.Work}");
        CheckRoute(map, 0, 0, r, 0.8f, "strait");
        Assert.True(r.Points.Any(p => Math.Abs(p.X - 2000) < 700), "passes it");
        // Goal in a pond behind land: recognised without flooding the whole sea, ends as near as possible.
        Func<double, double, float> other = (x, z) => x > 1000 && !(x > 1300 && x < 1400 && Math.Abs(z) < 50) ? 2f : -6f;
        map = new WaterMap(other) { Bounds = (-3000, -3000, 3000, 3000) };
        r = WaterRoute.Run(map, 0, 0, 1350, 0, 0.5f);
        Assert.True(r.Status == RouteStatus.Partial, "pond behind land: " + r.Status);
        Assert.True(r.Points.Count > 0 && r.Points[^1].X > 950, $"goes as close as possible ({(r.Points.Count > 0 ? r.Points[^1].X : -1):0})");
        CheckRoute(map, 0, 0, r, 0.5f, "nearest");
        // Out of a pond: stays inside it.
        r = WaterRoute.Run(map, 1350, 0, 0, 0, 0.5f);
        Assert.True(r.Status == RouteStatus.Partial && r.Work < 8000 && r.Points.All(p => p.X > 1290), $"pond: cheap, stays in it ({r.Work})");
        Assert.Equal(RouteStatus.None, WaterRoute.Run(new WaterMap((_, _) => 3f), 0, 0, 50, 50, 0.5f).Status, "no water at all");
    }

    static void Goals()
    {
        var map = new WaterMap(Coast(0.02)); // 0.5 m deep after 25 m, 0.8 m after 40 m
        var small = WaterRoute.Run(map, 300, 0, -20, 0, 0.45f);
        var large = WaterRoute.Run(map, 300, 0, -20, 0, 0.8f);
        Assert.True(small.Status == RouteStatus.Found && small.GoalMoved && large.GoalMoved, "a goal on land moves to the water");
        Assert.True(small.Points[^1].X is > 18 and < 34 && large.Points[^1].X is > 36 and < 50, $"draught: {small.Points[^1].X:0} and {large.Points[^1].X:0}");
        var land = WaterRules.NearestLand(Coast(0.02), 60, 5, 400);
        Assert.True(land is { X: < 0 }, "nearest dry land");
        Assert.True(WaterRules.NearestLand((_, _) => -5f, 0, 0, 300) == null, "no land in reach");
    }

    static void LongRoute()
    {
        // The generated world decides; the test only needs two navigable places far apart on the same sea.
        var gen = new WorldGenerator(4711, 12000, 12000);
        var map = new WaterMap((x, z) => gen.Height(x, z), (x, z) => gen.Caves?.InCave(x, z) == true)
        { Bounds = (gen.MinX + 24, gen.MinZ + 24, gen.MaxX - 24, gen.MaxZ - 24) };
        var rng = new Random(5);
        double longest = 0, worst = 0;
        int found = 0, tried = 0, most = 0;
        var clock = new Stopwatch();
        while (tried < 12)
        {
            double sx = rng.NextDouble() * 10000 - 5000, sz = rng.NextDouble() * 10000 - 5000, a = rng.NextDouble() * Math.Tau, d = 2500 + rng.NextDouble() * 5500;
            double gx = sx + Math.Cos(a) * d, gz = sz + Math.Sin(a) * d;
            if (Math.Abs(gx) > 5900 || Math.Abs(gz) > 5900 || map.DepthAt(sx, sz) < 1 || map.DepthAt(gx, gz) < 1) continue;
            tried++;
            var r = new WaterRoute(map, sx, sz, gx, gz, 0.8f);
            while (true)
            {
                clock.Restart();
                bool done = r.Step(400);
                worst = Math.Max(worst, clock.Elapsed.TotalMilliseconds);
                if (done) break;
            }
            most = Math.Max(most, r.Work);
            Assert.True(r.Work <= WaterRoute.DefaultBudget + 20000, $"budget kept ({r.Work})");
            CheckRoute(map, sx, sz, r, 0.8f, "long");
            if (r.Status != RouteStatus.Found) continue;
            found++;
            longest = Math.Max(longest, r.Length);
        }
        Console.WriteLine($"      long routes: {found}/{tried} on the same sea, longest {longest:0} m, most work {most}, slowest slice {worst:0.00} ms");
        Assert.True(found >= 1 && longest > 2500, $"long routes found: {found}, longest {longest:0}");
    }

    static void Motion()
    {
        var map = new WaterMap(Sea(5, (100, 0, 50)));
        foreach (var kind in new[] { BoatRules.Small, BoatRules.Large, BoatRules.Fishing })
        {
            var b = new Boat { Kind = kind, X = 0, Z = 0, Heading = MathF.PI / 2 }; // points away from the goal
            var c = new BoatCourse();
            c.Set(WaterRoute.Run(map, 0, 0, 200, 10, b.Spec.MinDepth).Points);
            double t = 0, top = 0;
            bool there = false;
            while (t < 200 && !there)
            {
                double x = b.X, z = b.Z;
                there = BoatMotion.Follow(b, c, map, 1 / 30.0);
                t += 1 / 30.0;
                top = Math.Max(top, b.Speed);
                Assert.True(map.DepthAt(b.X, b.Z) > 0.2f, $"{kind} stays on the water at {b.X:0.0},{b.Z:0.0}");
                Assert.True(Math.Sqrt((b.X - x) * (b.X - x) + (b.Z - z) * (b.Z - z)) <= b.Spec.Speed / 30.0 + 1e-3, "no jumps");
            }
            Assert.True(there && Math.Abs(b.X - 200) < 1 && Math.Abs(b.Z - 10) < 1 && b.Speed == 0, $"{kind} arrived ({b.X:0.0},{b.Z:0.0}) after {t:0} s");
            Assert.True(top > b.Spec.Speed * 0.9 && t < 260 / b.Spec.Speed + 20, $"{kind} reaches full speed ({top:0.0}) in fair time ({t:0} s)");
        }
        // Helm: straight at the coast, it stops in water of its own depth and gets away again.
        var coast = new WaterMap(Coast(0.05));
        var h = new Boat { Kind = BoatRules.Large, X = 80, Z = 0 };
        var hc = new BoatCourse { SteerX = -1 };
        for (int i = 0; i < 900; i++) BoatMotion.Steer(h, hc, coast, 1 / 30.0);
        Assert.True(coast.DepthAt(h.X, h.Z) >= h.Spec.MinDepth - 0.01 && h.X < 25 && hc.Blocked, $"stopped in front of the shore at {h.X:0.0}");
        (hc.SteerX, double was) = (1, h.X);
        for (int i = 0; i < 300; i++) BoatMotion.Steer(h, hc, coast, 1 / 30.0);
        Assert.True(h.X > was + 20, "and sails off again");
        (hc.SteerX, hc.SteerZ) = (0, 0);
        for (int i = 0; i < 300; i++) BoatMotion.Steer(h, hc, coast, 1 / 30.0);
        Assert.Equal(0f, h.Speed, "without the helm it comes to rest");
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts) { facts = default; return false; }
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) => Array.Empty<(ResourceId, NodeFacts)>();
    }

    public sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public readonly Dictionary<int, ClientMirror> Mirrors = new();
        public void Send(int netId, GameEvent e)
        {
            Events.Add((netId, e));
            if (Mirrors.TryGetValue(netId, out var m)) m.Deliver(NetCopy(e));
        }
        public void Broadcast(GameEvent e)
        {
            Events.Add((0, e));
            foreach (var m in Mirrors.Values) m.Deliver(NetCopy(e));
        }
        static GameEvent NetCopy(GameEvent e) => ((EventMsg)Decode(NetCodec.Encode(new EventMsg(e)))).Event;
        static NetMessage Decode(byte[] b) => NetCodec.TryDecode(b, out var m, out string error) ? m : throw new InvalidDataException(error);
        public string Notice(int netId) => Events.Where(x => x.To == netId).Select(x => x.Event).OfType<NoticeEvent>().LastOrDefault()?.Text;
    }

    public static (GameAuthority A, Sink S) Open(Func<double, double, float> ground, double px = 0, double pz = 0)
    {
        var s = new Sink();
        var a = new GameAuthority(new WorldChanges(9) { Now = 100 }, new PileStore(), new NoNodes())
        { Sink = s, GroundAt = ground, Events = new EventBus(), AllowDebugCommands = true };
        a.AddPlayer(P1, new Inventory(24), px, pz);
        a.SetPlayerId(P1, "p1");
        return (a, s);
    }

    public static void Run(GameAuthority a, double seconds, Func<bool> until = null, double dt = GameAuthority.TickSeconds)
    {
        for (double t = 0; t < seconds; t += dt)
        {
            a.Changes.Now += dt;
            a.Tick(dt);
            if (until != null && until()) return;
        }
    }

    static void Sailing()
    {
        var ground = Sea(5, (300, 0, 100));
        foreach (bool far in new[] { false, true })
        {
            var (a, s) = Open(ground, far ? -3000 : 300, far ? -3000 : 0);
            Boat got = null;
            a.BoatArrived += b => got = b;
            var boat = a.SpawnBoat(BoatRules.Small, Team, 100, 0);
            Assert.True(a.SailTo(boat.Id, 500, 0, P1), "order");
            Run(a, 200, () => got != null);
            Assert.True(got == boat && boat.Order == BoatOrder.Idle && Math.Abs(boat.X - 500) < 1.5 && Math.Abs(boat.Z) < 1.5, $"far={far}: arrived at {boat.X:0.0},{boat.Z:0.0}");
            // Far off with one long step per tick.
            a.SailTo(boat.Id, 100, 0);
            got = null;
            Run(a, 400, () => got != null, 1.0);
            Assert.True(got != null && Math.Abs(boat.X - 100) < 1.5, $"far={far}: steps of one second ({boat.X:0.0})");
        }
        // A command of the own team; another team may not.
        var (w, sink) = Open(ground, 100, 40);
        w.AddPlayer(P2, new Inventory(24), 100, 40);
        w.SetPlayerId(P2, "p2");
        var ship = w.SpawnBoat(BoatRules.Large, 77, 100, 40);
        w.Handle(P1, new BoatCommand("sail", ship.Id, 200, 200));
        Assert.Equal(BoatOrder.Idle, ship.Order, "another team's ship");
        ship.Team = Team;
        w.Handle(P1, new BoatCommand("sail", ship.Id, 300, 0)); // onto the island
        Run(w, 200, () => ship.Order == BoatOrder.Idle);
        Assert.True(Math.Sqrt((ship.X - 300) * (ship.X - 300) + ship.Z * ship.Z) is > 100 and < 125, $"beside the island ({ship.X:0},{ship.Z:0})");
        w.Handle(P1, new BoatCommand("sail", ship.Id, 800, 0));
        Run(w, 5);
        w.Handle(P1, new BoatCommand("stop", ship.Id));
        Run(w, 8);
        Assert.True(ship.Order == BoatOrder.Idle && ship.Speed == 0, "stopped");
        // Two boats at the same place drift apart.
        var o = w.SpawnBoat(BoatRules.Large, Team, ship.X, ship.Z);
        Run(w, 15);
        Assert.True(Math.Sqrt((ship.X - o.X) * (ship.X - o.X) + (ship.Z - o.Z) * (ship.Z - o.Z)) > 5, "boats spread");
    }

    static void Sending()
    {
        var (a, s) = Open(Sea(5, (0, 0, 30)), 0, 0);
        a.HostSharesUnits = true;
        foreach (int id in new[] { P2, P3 })
        {
            a.AddPlayer(id, new Inventory(24), id == P2 ? 0 : 3000, 0);
            a.SetPlayerId(id, "p" + id);
            s.Mirrors[id] = new ClientMirror(new WorldChanges(9), new PileStore(), new Inventory(24), id, _ => { });
        }
        int t2 = a.TeamOf(P2);
        var own = a.SpawnBoat(BoatRules.Small, t2, 2900, 100); // far from P2, near P3
        var strange = a.SpawnBoat(BoatRules.Large, 88, 2950, 0);
        bool same = a.TeamOf(P3) == t2;
        Run(a, 1);
        Assert.True(s.Mirrors[P2].Boats.Get(own.Id) != null && s.Mirrors[P2].Boats.Get(strange.Id) == null, "own boat far away yes, strange one no");
        Assert.True(s.Mirrors[P3].Boats.Get(strange.Id) != null, "near: the strange one too");
        Assert.False(s.Events.Any(e => e.To == P1 && e.Event is BoatUpsertEvent), "the host reads the store");
        a.SailTo(strange.Id, 4500, 0);
        Run(a, 20);
        var m = s.Mirrors[P3].Boats.Get(strange.Id);
        Assert.True(m != null && Math.Abs(m.X - strange.X) < 3 && m.Speed > 1, "poses follow");
        a.UpdatePosition(P3, 0, 500, false);
        Run(a, 1);
        Assert.True(s.Mirrors[P3].Boats.Get(strange.Id) == null, "out of view: forgotten");
        a.RemoveBoat(own.Id);
        Assert.True(s.Mirrors[P2].Boats.Count == 0, "gone for everybody");
        Assert.True(same || s.Mirrors[P3].Boats.Count == 0, "and for the other");
    }

    static void Saving()
    {
        string dir = Path.Combine(Program.TempRoot, "boats_" + Guid.NewGuid().ToString("N")[..6]);
        string a1 = Path.Combine(dir, "a"), b1 = Path.Combine(dir, "b"), none = Path.Combine(dir, "none");
        var empty = new BoatStore();
        empty.Save(none);
        Assert.False(File.Exists(Path.Combine(none, BoatStore.FileName)), "no file without boats");
        empty.Load(none);
        Assert.True(empty.Count == 0 && !empty.FromFile && empty.LastError == null, "old world (no file): no boats, no error");

        var (a, _) = Open(Sea(5), 0, 0);
        var b = a.SpawnBoat(BoatRules.Large, Team, 10, 20, 1f, home: 7);
        b.Damage = 30;
        b.Crew = new List<Unit> { new() { Id = 55, Team = Team, Damage = 3 } };
        b.Heroes = new List<BoatHero> { new() { Player = "p1", Name = "Anna", Net = P1 } };
        a.SailTo(b.Id, 900, 20);
        Run(a, 5);
        Assert.Equal(BoatOrder.Sail, b.Order, "under way");
        a.Boats.Strand("p9", 1, 2);
        a.Boats.Save(a1);
        var batch = new SaveBatch(b1);
        batch.Add(a.Boats.CaptureSave(b1));
        var res = SaveWriter.Run(batch);
        Assert.True(res.Ok, "async write: " + res.Error);
        Assert.True(File.ReadAllBytes(Path.Combine(a1, BoatStore.FileName)).SequenceEqual(File.ReadAllBytes(Path.Combine(b1, BoatStore.FileName))), "capture = sync save bytes");
        Assert.Equal(P1, b.Heroes[0].Net, "the live boat is untouched");
        var back = new BoatStore();
        back.Load(a1);
        var l = back.Get(b.Id);
        Assert.True(l != null && l.Damage == 30 && l.Home == 7 && l.Crew.Count == 1 && l.Crew[0].Id == 55 && l.Heroes[0].Player == "p1" && l.Heroes[0].Net == 0, "round trip");
        Assert.True(back.TakeStranded("P9") == (1.0, 2.0) && back.TakeStranded("p9") == null, "stranded player once");
        var (c, _) = Open(Sea(5), 0, 0);
        c.Boats = back;
        Run(c, 200, () => l.Order == BoatOrder.Idle);
        Assert.True(Math.Abs(l.X - 900) < 2, $"the voyage goes on after loading ({l.X:0})");
        Assert.True(c.SpawnBoat(BoatRules.Small, Team, 0, 0).Id > b.Id, "ids go on");
        File.WriteAllText(Path.Combine(a1, BoatStore.FileName), "{broken");
        back.Load(a1);
        Assert.True(back.Count == 0 && back.LastError != null, "a damaged file loads empty with a warning");
    }
}
