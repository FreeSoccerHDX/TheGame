using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.37: camera points (CameraFocusRules, GameAuthority.CameraFocus.cs): near test, anti-spying limit, unit and region interest.</summary>
public static class CameraFocusTests
{
    const int Me = NetConst.HostNetId;
    const int Guest = 2;

    public static void Register(Action<string, Action> add)
    {
        add("camera 0.37: the anti-spying limit accepts points near the hero, own buildings and units, pulls others back", LimitRule);
        add("camera 0.37: reports are rate-limited (twice a second when moved, sooner after a jump or a zoom change)", ReportRate);
        add("camera 0.37: units near the camera point run the full simulation; zoomed out or clamped they stay coarse", NearTest);
        add("camera 0.37: a guest gets units around its camera point (every sync), not around a clamped spying point", UnitInterest);
        add("camera 0.37: regions around the camera point join the interest area and leave again", RegionInterest);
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

    sealed class CaptureSink : IEventSink
    {
        public readonly List<(int To, GameEvent E)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((-1, e));
    }

    static (GameAuthority A, WorldChanges C, CaptureSink S) Setup()
    {
        var c = new WorldChanges(4242) { Now = 1000 };
        var s = new CaptureSink();
        var a = new GameAuthority(c, new PileStore(), new NoNodes()) { Sink = s, Events = new EventBus() };
        a.AddPlayer(Me, null, 0, 0);
        return (a, c, s);
    }

    static void Run(GameAuthority a, WorldChanges c, double seconds)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            c.Now += 0.05;
            a.Tick(0.05);
        }
    }

    static void LimitRule()
    {
        var hero = CameraFocusRules.Limit(0, 0, 150, 100);
        Assert.True(hero.How == CameraFocusRules.Anchor.Hero && hero.X == 150 && hero.Z == 100, "near the hero: accepted as it is");
        var spy = CameraFocusRules.Limit(0, 0, 1000, 0);
        Assert.True(spy.How == CameraFocusRules.Anchor.Clamped, "far from everything own: clamped");
        Assert.True(Math.Abs(spy.X - CameraFocusRules.MaxFromHero) < 1e-9 && Math.Abs(spy.Z) < 1e-9, $"pulled back onto the hero circle ({spy.X:0.0}, {spy.Z:0.0})");
        var building = CameraFocusRules.Limit(0, 0, 1000, 0, (x, z, r) => Math.Abs(x - 1100) <= r && r == CameraFocusRules.OwnBuildingRadius);
        Assert.True(building.How == CameraFocusRules.Anchor.Building && building.X == 1000, "near an own building: accepted");
        var unit = CameraFocusRules.Limit(0, 0, 1000, 0, (x, z, r) => false, (x, z, r) => r == CameraFocusRules.OwnUnitRadius);
        Assert.True(unit.How == CameraFocusRules.Anchor.Unit, "near an own unit: accepted");
        Assert.True(CameraFocusRules.Limit(0, 0, double.NaN, 0).How == CameraFocusRules.Anchor.None, "NaN: no camera point");
        Assert.Equal(150.0, CameraFocusRules.NearRadius(UnitLod.ActiveRadius), "camera near radius for units");
        Assert.True(CameraFocusRules.TooFar(CameraFocusRules.MaxZoomDistance + 1) && !CameraFocusRules.TooFar(85), "zoom threshold");
    }

    static void ReportRate()
    {
        Assert.False(CameraFocusRules.ReportDue(0.3, 10, false), "moved, but too soon");
        Assert.True(CameraFocusRules.ReportDue(0.5, 10, false), "moved, interval over");
        Assert.False(CameraFocusRules.ReportDue(5, 1, false), "hardly moved: no report");
        Assert.True(CameraFocusRules.ReportDue(0.25, 60, false), "a jump: sooner");
        Assert.True(CameraFocusRules.ReportDue(0.25, 0, true), "zoom crossed the threshold: sooner");
        Assert.False(CameraFocusRules.ReportDue(0.1, 60, true), "never more than five a second");
    }

    static void NearTest()
    {
        var (a, c, _) = Setup();
        long w = a.SpawnWorker(1, 330, 0); // 330 m from the hero: coarse
        Run(a, c, 1.5);
        Assert.Equal(1, a.UnitStats.CoarseUnits, "far from the hero: coarse");

        // The (free) camera looks 220 m away: the worker 110 m from it is near.
        a.Handle(Me, new CameraFocusCommand(220, 0));
        Run(a, c, 1.0);
        Assert.True(a.TryGetCameraPoint(Me, out double cx, out _) && cx == 220, "camera point kept");
        Assert.Equal(0, a.UnitStats.CoarseUnits, "near the camera point: full simulation");
        Assert.True(a.UnitStats.Reconstructed >= 1, "reconstructed when the camera came");

        // Zoomed out far: no camera point; beyond the hysteresis the worker runs coarse again.
        a.Handle(Me, new CameraFocusCommand(220, 0, Far: true));
        Run(a, c, 1.0);
        Assert.False(a.TryGetCameraPoint(Me, out _, out _), "zoomed out: no camera point");
        Assert.Equal(1, a.UnitStats.CoarseUnits, "zoomed out: coarse again");

        // A spying point far away is pulled back to 230 m: a worker 1000 m away stays coarse.
        long spied = a.SpawnWorker(7, 1000, 0); // another team: no own unit there
        a.Handle(Me, new CameraFocusCommand(1000, 0));
        Run(a, c, 1.0);
        Assert.True(a.CameraAnchorOf(Me) == CameraFocusRules.Anchor.Clamped, $"clamped ({a.CameraAnchorOf(Me)})");
        Assert.True(a.TryGetCameraPoint(Me, out cx, out _) && Math.Abs(cx - CameraFocusRules.MaxFromHero) < 0.01, $"pulled back ({cx:0.0})");
        Assert.Equal(1, a.UnitStats.CoarseUnits, "the spied worker stays coarse (the first one is near the clamped point)");
        Assert.True(a.Units.Get(w) != null && a.Units.Get(spied) != null, "units exist");

        // A far own building does not help (Buildings.Near only gives candidates).
        a.Buildings.Add(new Building { Def = "building.chest", X = 1400, Z = 0, Team = VillageRules.DefaultTeam });
        a.Handle(Me, new CameraFocusCommand(1000, 0));
        Assert.True(a.CameraAnchorOf(Me) == CameraFocusRules.Anchor.Clamped, $"own building 400 m away: still clamped ({a.CameraAnchorOf(Me)})");
        // An own building there makes the point legal (own territory).
        a.Buildings.Add(new Building { Def = "building.chest", X = 1040, Z = 0, Team = VillageRules.DefaultTeam });
        a.Handle(Me, new CameraFocusCommand(1000, 0));
        Run(a, c, 1.0);
        Assert.True(a.CameraAnchorOf(Me) == CameraFocusRules.Anchor.Building, $"own building: accepted ({a.CameraAnchorOf(Me)})");
        Assert.Equal(1, a.UnitStats.CoarseUnits, "the worker near the own building is near now (the first one is coarse)");

        // A hero-anchored point is dropped when the hero walks away from it without a new report.
        a.Handle(Me, new CameraFocusCommand(100, 0));
        a.UpdatePosition(Me, -400, 0, false);
        Run(a, c, 1.0);
        Assert.False(a.TryGetCameraPoint(Me, out _, out _), "stale camera point dropped");
        a.RemovePlayer(Me);
        Assert.False(a.TryGetCameraPoint(Me, out _, out _), "player left: no camera point");
    }

    static void UnitInterest()
    {
        var (a, c, s) = Setup();
        const double G = 5000;
        a.AddPlayer(Guest, null, G, G);
        long seen = a.SpawnWorker(1, G + 330, G);
        long beyond = a.SpawnWorker(7, G - 430, G); // 0.47.1: farther than gnomes are drawn
        long wolf = a.SpawnEnemy(CombatRules.Wolf, G, G + 330, G, G + 330); // peaceful units only
        long hidden = a.SpawnWorker(7, 600, 0); // in another team's village, far from the guest
        a.OrderUnits(Me, new UnitOrderCommand(new List<long> { seen }, UnitOrder.Move, G + 300, G + 20));
        s.Events.Clear();
        Run(a, c, 3);
        static List<long> PoseIds(CaptureSink s, int to) =>
            s.Events.Where(e => e.To == to && e.E is UnitPosesEvent).SelectMany(e => UnitPoseCodec.Decode(((UnitPosesEvent)e.E).Data)).Select(p => p.Id).ToList();
        static bool State(CaptureSink s, int to, long unit) => s.Events.Any(e => e.To == to && e.E is UnitUpsertEvent uu && uu.Unit.Id == unit);
        int slow = PoseIds(s, Guest).Count(id => id == seen);
        Assert.True(State(s, Guest, seen) && slow is >= 1 and <= 4, $"0.47.1: 330 m away: state and positions once a second ({slow} in 3 s)");
        Assert.False(State(s, Guest, beyond) || PoseIds(s, Guest).Contains(beyond), "nothing 430 m away");
        Assert.False(State(s, Guest, wolf) || PoseIds(s, Guest).Contains(wolf), "no wolves beyond the old radius");

        // Zoomed far out over the other side: no exact simulation, but the units there arrive once a second, as the host sees them.
        a.Handle(Guest, new CameraFocusCommand(G - 200, G, Far: true));
        Run(a, c, 1.5);
        Assert.True(State(s, Guest, beyond), "zoomed out: the unit 230 m from the view point arrives");
        Assert.True(a.IsUnitCoarse(beyond) && !a.TryGetCameraPoint(Guest, out _, out _), "zoomed out: still the coarse simulation");

        // The guest's free camera looks 220 m east: the worker comes into its interest, five poses a second.
        a.Handle(Guest, new CameraFocusCommand(G + 220, G));
        s.Events.Clear();
        Run(a, c, 2);
        var poses = PoseIds(s, Guest);
        Assert.True(poses.Count(id => id == seen) >= 6, $"positions every sync near the camera ({poses.Count(id => id == seen)} in 2 s)");

        // Spying on the host's village from 5 km away: pulled back, nothing arrives.
        a.Handle(Guest, new CameraFocusCommand(600, 0));
        s.Events.Clear();
        Run(a, c, 2);
        Assert.True(a.CameraAnchorOf(Guest) == CameraFocusRules.Anchor.Clamped, $"spying point clamped ({a.CameraAnchorOf(Guest)})");
        Assert.False(PoseIds(s, Guest).Contains(hidden) || s.Events.Any(e => e.To == Guest && e.E is UnitUpsertEvent uu && uu.Unit.Id == hidden), "no units of the spied place");
    }

    static void RegionInterest()
    {
        var area = new HashSet<RegionKey>(NetInterest.Around(256, 256, NetInterest.EnterRadius));
        var enter = new List<RegionKey>();
        var leave = new List<RegionKey>();
        var camRegion = NetInterest.RegionOf(2900, 256);
        Assert.False(area.Contains(camRegion), "the camera's region is outside the hero's area");
        Assert.True(NetInterest.Update(area, 256, 256, enter, leave, true, 2900, 256), "changed");
        Assert.True(area.Contains(camRegion) && enter.Contains(camRegion), "camera region entered");
        Assert.False(NetInterest.Update(area, 256, 256, enter, leave, true, 2900, 256), "stable");
        Assert.True(NetInterest.Update(area, 256, 256, enter, leave, false, 0, 0) && leave.Contains(camRegion), "without a camera point the region leaves");
    }
}
