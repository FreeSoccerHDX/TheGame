using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.40 boats on the authority (agent W): the water map, routes, motion and who is told about which boat.
// General part, used by the harbour's ships (GameAuthority.Ships.cs) and by workplaces with own boats (the fisher):
//   SpawnBoat / RemoveBoat / SailTo / StopBoat, the events BoatArrived and BoatRouteFailed, Boats.OfHome(building).
// - Routes (WaterRoute) are searched in slices: RouteWorkPerTick units of work per tick for all boats together, one boat
//   after the other. A boat waits in BoatOrder.Route until its route is there.
// - Motion: every tick within BoatRules.ExactRadius of a player (or his camera point), otherwise once a second along the
//   route (BoatMotion.Coarse). No terrain chunk is needed, only the height function.
// - Sending: a player knows the boats of his own team everywhere and others within BoatRules.SeeRadius. BoatUpsertEvent
//   when a boat comes into view or its state changes, BoatPosesEvent while it moves (near 0.15 s, far own boats 1 s),
//   BoatRemovedEvent when it leaves the view or is gone. The host's own view reads the store.
public sealed partial class GameAuthority
{
    /// <summary>Depth samples and expanded points of route searches per tick (about 1 ms at worst).</summary>
    public const int RouteWorkPerTick = 400;

    sealed class BoatRun
    {
        public readonly BoatCourse Course = new();
        public WaterRoute Route;
        public double Acc;
        public double SteerLeft;
        public int Retries;
        /// <summary>Who gave the order (net id, for the message when there is no route; 0 = nobody).</summary>
        public int AskedBy;
        /// <summary>Raised with every change that is sent whole.</summary>
        public int Rev = 1;
        public int WaterVersion = -1;
        /// <summary>The route ends as near as the water allows, not at the goal.</summary>
        public bool PartialRoute;
    }

    sealed class BoatWatcher
    {
        public readonly Dictionary<long, int> Known = new();
        public readonly Dictionary<long, (double X, double Z, float H, float S)> Sent = new();
        public double Far;
    }

    readonly Dictionary<long, BoatRun> _boatRuns = new();
    readonly Dictionary<int, BoatWatcher> _boatWatchers = new();
    readonly List<long> _routeQueue = new();
    readonly List<Boat> _boatBuf = new();
    readonly List<BoatPose> _boatPoses = new();
    readonly List<long> _boatDrop = new();
    BoatStore _boats = new();
    WaterMap _water;
    BuildingStore _waterBuildings;
    bool _waterDirty;
    double _boatSync, _boatSpread;

    /// <summary>All boats (the session's store on a host; set by the owner of the world).</summary>
    public BoatStore Boats
    {
        get => _boats;
        set
        {
            _boats = value ?? new BoatStore();
            _boatRuns.Clear();
            _routeQueue.Clear();
        }
    }

    /// <summary>Area boats may sail in (world bounds without the edge; set by the owner of the world; null = unlimited).</summary>
    public (double MinX, double MinZ, double MaxX, double MaxZ)? WaterBounds { get; set; }

    /// <summary>A boat reached the end of its route and lies still.</summary>
    public event Action<Boat> BoatArrived;
    /// <summary>A boat stopped without reaching its goal (no water way, or blocked again and again).</summary>
    public event Action<Boat> BoatRouteFailed;

    /// <summary>Depths of the world's water with the buildings in it (piers, water wheels) as obstacles.</summary>
    public WaterMap Water
    {
        get
        {
            _water ??= new WaterMap((x, z) => BottomAt?.Invoke(x, z) ?? 1f, InCaveSpace, WaterLevel) { Bounds = WaterBounds };
            if (!ReferenceEquals(_waterBuildings, Buildings))
            {
                if (_waterBuildings != null)
                {
                    _waterBuildings.Added -= OnWaterBuilding;
                    _waterBuildings.Removed -= OnWaterBuilding;
                    _waterBuildings.Removed -= HarbourRemoved;
                }
                _waterBuildings = Buildings;
                if (_waterBuildings != null)
                {
                    _waterBuildings.Added += OnWaterBuilding;
                    _waterBuildings.Removed += OnWaterBuilding;
                    _waterBuildings.Removed += HarbourRemoved;
                }
                _waterDirty = true;
            }
            if (_waterDirty)
            {
                _waterDirty = false;
                RefreshWaterObstacles();
            }
            return _water;
        }
    }

    /// <summary>A building that stands in the water itself.</summary>
    static bool StandsInWater(BuildingDef def) => def != null && (PowerRules.NeedsWater(def) || PierRules.IsPier(def));

    void OnWaterBuilding(Building b)
    {
        if (StandsInWater(BuildingDatabase.Get(b?.Def))) _waterDirty = true;
    }

    void RefreshWaterObstacles()
    {
        var list = new List<Footprint>();
        if (Buildings != null)
            foreach (var b in Buildings.All)
                if (BuildingDatabase.Get(b.Def) is { } def && StandsInWater(def)) list.Add(b.GetFootprint(def));
        _water.SetObstacles(list);
    }

    BoatRun RunOf(Boat b)
    {
        if (!_boatRuns.TryGetValue(b.Id, out var r)) _boatRuns[b.Id] = r = new BoatRun();
        return r;
    }

    // ---------------------------------------------------------------- what workplaces and orders use

    /// <summary>Puts a boat onto the water; (x, z) should be navigable (WaterRules.NearestOpen).</summary>
    public Boat SpawnBoat(string kind, int team, double x, double z, float heading = 0, long home = 0, int rowers = 0) =>
        Boats.Add(new Boat { Kind = kind, Team = team, X = x, Z = z, Heading = heading, Home = home, Rowers = rowers, GoalX = x, GoalZ = z });

    /// <summary>Takes a boat out of the world at once (whoever is aboard must be off before: LeaveSinkingBoat).</summary>
    public bool RemoveBoat(long id, bool sunk = false)
    {
        var b = Boats.Get(id);
        if (b == null) return false;
        Boats.Remove(id);
        _boatRuns.Remove(id);
        _routeQueue.Remove(id);
        foreach (var (netId, w) in _boatWatchers)
            if (w.Known.Remove(id))
            {
                w.Sent.Remove(id);
                Sink?.Send(netId, new BoatRemovedEvent(id, sunk));
            }
        if (HostSharesUnits && _players.ContainsKey(NetConst.HostNetId)) Sink?.Send(NetConst.HostNetId, new BoatRemovedEvent(id, sunk));
        return true;
    }

    /// <summary>
    /// Orders a boat to (x, z); land or shallows mean the navigable water nearest to it. The route is searched in the next
    /// ticks; then BoatArrived or BoatRouteFailed is raised. False = unknown boat.
    /// </summary>
    public bool SailTo(long id, double x, double z, int askedBy = 0)
    {
        var b = Boats.Get(id);
        if (b == null || !double.IsFinite(x) || !double.IsFinite(z)) return false;
        var r = RunOf(b);
        (b.GoalX, b.GoalZ, b.Order) = (x, z, BoatOrder.Route);
        (r.AskedBy, r.Retries, r.Route) = (askedBy, 0, null);
        if (!_routeQueue.Contains(id)) _routeQueue.Add(id);
        BoatChanged(b);
        return true;
    }

    /// <summary>The boat stops where it is.</summary>
    public void StopBoat(long id)
    {
        if (Boats.Get(id) is not { } b) return;
        var r = RunOf(b);
        r.Route = null;
        r.Course.Set(null);
        r.SteerLeft = 0;
        _routeQueue.Remove(id);
        if (b.Order == BoatOrder.Idle) return;
        b.Order = BoatOrder.Idle; // it glides to rest (the helm part of the tick)
        BoatChanged(b);
    }

    /// <summary>The state of a boat changed (crew, order, damage, load): everybody who knows it gets it whole.</summary>
    public void BoatChanged(Boat b)
    {
        if (b == null) return;
        RunOf(b).Rev++;
        Boats.Touch(b);
    }

    // ---------------------------------------------------------------- tick

    void TickBoats(double dt)
    {
        TickPiers(); // GameAuthority.Piers.cs
        TickSeats(); // GameAuthority.Ships.cs
        TickHarbours(dt); // GameAuthority.Harbour.cs
        if (Boats.Count == 0)
        {
            if (_boatRuns.Count > 0) _boatRuns.Clear();
            TickBoarders(); // their ship is gone
            return;
        }
        var water = Water;
        _boatBuf.Clear();
        _boatBuf.AddRange(Boats.All);
        foreach (var b in _boatBuf)
            if (b.Order == BoatOrder.Route && RunOf(b).Route == null && !_routeQueue.Contains(b.Id)) _routeQueue.Add(b.Id); // loaded world
        TickRoutes(water);
        foreach (var b in _boatBuf)
        {
            if (Boats.Get(b.Id) != b) continue;
            MoveBoat(b, water, dt);
        }
        _boatSpread += dt;
        if (_boatSpread >= 0.2)
        {
            SpreadBoats(water, _boatSpread);
            _boatSpread = 0;
        }
        TickShips(dt); // boarding, heroes at the helm (GameAuthority.Ships.cs)
        _boatSync += dt;
        if (_boatSync < BoatRules.PoseInterval) return;
        SyncBoats(_boatSync);
        _boatSync = 0;
    }

    void TickRoutes(WaterMap water)
    {
        int left = RouteWorkPerTick;
        while (left > 0 && _routeQueue.Count > 0)
        {
            long id = _routeQueue[0];
            if (Boats.Get(id) is not { Order: BoatOrder.Route } b)
            {
                _routeQueue.RemoveAt(0);
                continue;
            }
            var r = RunOf(b);
            r.Route ??= new WaterRoute(water, b.X, b.Z, b.GoalX, b.GoalZ, b.Spec.MinDepth);
            int before = r.Route.Work;
            bool done = r.Route.Step(left);
            left -= Math.Max(1, r.Route.Work - before);
            if (!done) return;
            _routeQueue.RemoveAt(0);
            RouteReady(b, r, water);
        }
    }

    void RouteReady(Boat b, BoatRun r, WaterMap water)
    {
        var route = r.Route;
        r.Route = null;
        r.WaterVersion = water.ObstacleVersion;
        if (route.Status == RouteStatus.None || route.Points.Count == 0)
        {
            bool near = route.Status != RouteStatus.None && Dist(b.X, b.Z, b.GoalX, b.GoalZ) < 25;
            if (r.AskedBy != 0) Sink?.Send(r.AskedBy, new NoticeEvent(near ? string.Format(BoatRules.TextNearest, LowerFirst(b.Spec.TheName)) : BoatRules.TextNoRoute, true));
            EndCourse(b, r, arrived: false);
            return;
        }
        if (route.Status == RouteStatus.Partial && r.AskedBy != 0 && r.Retries == 0)
            Sink?.Send(r.AskedBy, new NoticeEvent(string.Format(BoatRules.TextNearest, LowerFirst(b.Spec.TheName)), true));
        r.Course.Set(route.Points);
        r.PartialRoute = route.Status == RouteStatus.Partial;
        var end = route.Points[^1];
        (b.GoalX, b.GoalZ) = (end.X, end.Z);
        b.Order = BoatOrder.Sail;
        BoatChanged(b);
    }

    static string LowerFirst(string s) => string.IsNullOrEmpty(s) ? s : char.ToLowerInvariant(s[0]) + s[1..];

    void EndCourse(Boat b, BoatRun r, bool arrived)
    {
        r.Course.Set(null);
        b.Order = BoatOrder.Idle;
        b.Speed = 0;
        (b.GoalX, b.GoalZ) = (b.X, b.Z);
        BoatChanged(b);
        if (arrived) BoatArrived?.Invoke(b);
        else BoatRouteFailed?.Invoke(b);
        ShipCourseEnded(b, arrived);
    }

    void MoveBoat(Boat b, WaterMap water, double dt)
    {
        var r = RunOf(b);
        switch (b.Order)
        {
            case BoatOrder.Sail:
            {
                if (r.Course.Points.Count == 0) // loaded, or the order was set from outside: search first
                {
                    b.Order = BoatOrder.Route;
                    return;
                }
                r.Acc += dt;
                bool exact = NearAnyPlayer(b.X, b.Z, BoatRules.ExactRadius);
                if (!exact && r.Acc < 1.0) return;
                double step = r.Acc;
                r.Acc = 0;
                if (r.WaterVersion != water.ObstacleVersion) // a pier was built or torn down: look again
                {
                    Reroute(b, r);
                    return;
                }
                if (!exact)
                {
                    if (BoatMotion.Coarse(b, r.Course, step)) EndCourse(b, r, !r.PartialRoute);
                    return;
                }
                if (BoatMotion.Follow(b, r.Course, water, step))
                {
                    EndCourse(b, r, !r.PartialRoute);
                    return;
                }
                if (r.Course.Stuck < 2.5) return;
                if (++r.Retries <= 3) Reroute(b, r);
                else EndCourse(b, r, arrived: false);
                return;
            }
            case BoatOrder.Route:
                if (b.Speed > 0) Glide(b, r, water, dt);
                return;
            case BoatOrder.Steer:
                r.SteerLeft -= dt;
                if (r.SteerLeft <= 0) (r.Course.SteerX, r.Course.SteerZ) = (0, 0);
                BoatMotion.Steer(b, r.Course, water, dt);
                if (r.SteerLeft <= 0 && b.Speed <= 0.01f)
                {
                    b.Speed = 0;
                    b.Order = BoatOrder.Idle;
                    (b.GoalX, b.GoalZ) = (b.X, b.Z);
                    BoatChanged(b);
                }
                return;
            default:
                if (b.Speed > 0) Glide(b, r, water, dt);
                return;
        }
    }

    static void Glide(Boat b, BoatRun r, WaterMap water, double dt)
    {
        (r.Course.SteerX, r.Course.SteerZ) = (0, 0);
        BoatMotion.Steer(b, r.Course, water, dt);
    }

    void Reroute(Boat b, BoatRun r)
    {
        r.Course.Set(null);
        r.Route = null;
        b.Order = BoatOrder.Route;
        if (!_routeQueue.Contains(b.Id)) _routeQueue.Add(b.Id);
        BoatChanged(b);
    }

    /// <summary>Resting boats that lie inside each other drift apart (only onto free water).</summary>
    void SpreadBoats(WaterMap water, double dt)
    {
        foreach (var a in _boatBuf)
        {
            if (a.Order != BoatOrder.Idle || a.Speed > 0) continue;
            foreach (var o in _boatBuf)
            {
                if (o == a) continue;
                double room = (a.Spec.Length + o.Spec.Length) * 0.36, dx = a.X - o.X, dz = a.Z - o.Z;
                if (Math.Abs(dx) >= room || Math.Abs(dz) >= room) continue;
                double d = Math.Sqrt(dx * dx + dz * dz);
                if (d >= room) continue;
                if (d < 0.05)
                {
                    double turn = a.Id * 2.4;
                    (dx, dz, d) = (Math.Cos(turn), Math.Sin(turn), 1);
                }
                double go = Math.Min(0.5 * dt, room - d), nx = a.X + dx / d * go, nz = a.Z + dz / d * go;
                if (!water.OpenAt(nx, nz, a.Spec.MinDepth)) continue;
                (a.X, a.Z) = (nx, nz);
                (a.GoalX, a.GoalZ) = (nx, nz);
                break;
            }
        }
    }

    // ---------------------------------------------------------------- sending

    /// <summary>Does this player know the boat now? Own team everywhere, others near hero or camera.</summary>
    bool SeesBoat(int netId, Player p, Boat b, bool known) =>
        b.Team == TeamOf(netId) || PlayerSees(netId, p, b.X, b.Z, known ? BoatRules.ForgetRadius : BoatRules.SeeRadius);

    void SyncBoats(double dt)
    {
        if (Sink == null) return;
        foreach (var (netId, p) in _players)
        {
            if (!Watches(netId)) continue;
            if (!_boatWatchers.TryGetValue(netId, out var w)) _boatWatchers[netId] = w = new BoatWatcher();
            w.Far += dt;
            bool far = w.Far >= BoatRules.FarPoseInterval;
            if (far) w.Far = 0;
            _boatPoses.Clear();
            foreach (var b in _boatBuf)
            {
                if (Boats.Get(b.Id) != b) continue;
                bool known = w.Known.TryGetValue(b.Id, out int rev);
                if (!SeesBoat(netId, p, b, known))
                {
                    if (!known) continue;
                    w.Known.Remove(b.Id);
                    w.Sent.Remove(b.Id);
                    Sink.Send(netId, new BoatRemovedEvent(b.Id, false));
                    continue;
                }
                int now = RunOf(b).Rev;
                if (!known || rev != now)
                {
                    w.Known[b.Id] = now;
                    w.Sent[b.Id] = (b.X, b.Z, b.Heading, b.Speed);
                    Sink.Send(netId, new BoatUpsertEvent(b.Clone()));
                    continue;
                }
                if (w.Sent.TryGetValue(b.Id, out var s) && s.X == b.X && s.Z == b.Z && s.H == b.Heading && s.S == b.Speed) continue;
                if (!far && !PlayerSees(netId, p, b.X, b.Z, BoatRules.ForgetRadius)) continue;
                w.Sent[b.Id] = (b.X, b.Z, b.Heading, b.Speed);
                _boatPoses.Add(new BoatPose(b.Id, Math.Round(b.X, 2), Math.Round(b.Z, 2), MathF.Round(b.Heading, 3), MathF.Round(b.Speed, 2)));
            }
            if (_boatPoses.Count > 0) Sink.Send(netId, new BoatPosesEvent(_boatPoses.ToList()));
        }
    }

    /// <summary>A player left or joined: he knows no boats.</summary>
    void ForgetBoatWatcher(int netId) => _boatWatchers.Remove(netId);
}
