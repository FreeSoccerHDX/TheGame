using System;
using System.Collections.Generic;

namespace ModularSandbox.Game;

/// <summary>Outcome of a <see cref="WaterRoute"/>.</summary>
public enum RouteStatus
{
    Searching,
    /// <summary>A route to the goal (or to the navigable water next to it, see GoalMoved).</summary>
    Found,
    /// <summary>The goal lies on other water or the budget ran out: the route leads as close as it got.</summary>
    Partial,
    /// <summary>No navigable water at the start or near the goal.</summary>
    None,
}

/// <summary>
/// 0.40: a route over the water for a boat with a given draught (Godot-free, deterministic). A* on the lattice of the
/// <see cref="WaterMap"/> with two resolutions: single lattice steps (4 m) around start and goal (harbours, river
/// mouths), steps of 2–16 lattice points over the open sea in between (every lattice point on the way is checked, so no
/// island is jumped over). Finds nothing at the coarse stride → the stride is halved and the search runs again, down to 4 m.
/// The search runs in slices (<see cref="Step"/>) and counts its work (depth samples and expanded points), never time:
/// several kilometres take a few dozen ticks in the background instead of one long one. The result is pulled straight.
/// </summary>
public sealed class WaterRoute
{
    /// <summary>Lattice rings around start and goal searched in single steps (about 80 m).</summary>
    const int FineRings = 20;
    /// <summary>A goal on land or in shallows moves to the nearest navigable water within this many rings (120 m).</summary>
    public const int GoalRings = 30;
    /// <summary>Total work (samples + expanded points) before the route ends as Partial.</summary>
    public const int DefaultBudget = 300_000;
    const float Weight = 1.15f;
    /// <summary>Waters smaller than this many lattice points are recognised as closed before the main search starts.</summary>
    const int ProbePoints = 1600;
    /// <summary>Longest straight leg (m).</summary>
    const double MaxLeg = 600;

    readonly WaterMap _map;
    readonly float _depth;
    readonly double _sx, _sz, _gx, _gz;
    readonly int _budget;
    int _stage; // 0 ends, 1 probe goal, 2 probe start, 3 search, 4 pull
    (int X, int Z) _s, _g;
    int _stride;

    struct Node
    {
        public float G;
        public long Parent;
        public bool Closed;
    }

    readonly Dictionary<long, Node> _nodes = new();
    readonly PriorityQueue<long, float> _open = new();
    long _best;
    double _bestH = double.MaxValue;
    readonly HashSet<long> _probeSeen = new();
    readonly Queue<long> _probe = new();
    List<(double X, double Z)> _raw;
    int _pullAt;

    public RouteStatus Status { get; private set; } = RouteStatus.Searching;
    /// <summary>Points after the start; the last one is the end.</summary>
    public List<(double X, double Z)> Points { get; } = new();
    /// <summary>The goal was land or too shallow: the route ends at the nearest navigable water.</summary>
    public bool GoalMoved { get; private set; }
    /// <summary>Work done so far.</summary>
    public int Work { get; private set; }
    /// <summary>Length of the route in metres.</summary>
    public double Length { get; private set; }
    public double GoalX => _gx;
    public double GoalZ => _gz;

    public WaterRoute(WaterMap map, double sx, double sz, double gx, double gz, float minDepth, int budget = DefaultBudget)
    {
        _map = map;
        _depth = minDepth;
        (_sx, _sz, _gx, _gz) = (sx, sz, gx, gz);
        _budget = Math.Max(1000, budget);
    }

    /// <summary>Runs the whole search (tests, small requests).</summary>
    public static WaterRoute Run(WaterMap map, double sx, double sz, double gx, double gz, float minDepth, int budget = DefaultBudget)
    {
        var r = new WaterRoute(map, sx, sz, gx, gz, minDepth, budget);
        while (!r.Step(4096)) { }
        return r;
    }

    static long Key(int x, int z) => ((long)x << 32) | (uint)z;
    static int KX(long k) => (int)(k >> 32);
    static int KZ(long k) => (int)k;

    /// <summary>Does up to about <paramref name="work"/> units of work; true when finished (see <see cref="Status"/>).</summary>
    public bool Step(int work)
    {
        if (Status != RouteStatus.Searching) return true;
        long samples = _map.Samples;
        int done = 0;
        int Used() => done + (int)(_map.Samples - samples);
        while (Status == RouteStatus.Searching && Used() < work)
        {
            switch (_stage)
            {
                case 0: FindEnds(); done += 40; break;
                case 1 or 2: done += Probe(); break;
                case 3: done += Expand(); break;
                default: done += Pull(); break;
            }
            if (Work + Used() > _budget && Status == RouteStatus.Searching && _stage < 4) Trace(false);
        }
        Work += Used();
        return Status != RouteStatus.Searching;
    }

    void FindEnds()
    {
        var s = WaterRules.NearestOpen(_map, _sx, _sz, _depth, 12);
        var g = WaterRules.NearestOpen(_map, _gx, _gz, _depth, GoalRings);
        if (s == null || g == null)
        {
            Status = RouteStatus.None;
            return;
        }
        (_s, _g) = (s.Value, g.Value);
        GoalMoved = !_map.OpenAt(_gx, _gz, _depth);
        int d = Math.Max(Math.Abs(_g.X - _s.X), Math.Abs(_g.Z - _s.Z));
        _stride = d <= 60 ? 1 : d <= 250 ? 2 : d <= 900 ? 4 : d <= 3000 ? 8 : 16;
        // Straight over open water needs no search.
        int look = 0;
        if (d <= 2500 && _map.LineOpen(_sx, _sz, WaterMap.At(_g.X), WaterMap.At(_g.Z), _depth, ref look))
        {
            Points.Add(End());
            Status = RouteStatus.Found;
            Length = Dist(_sx, _sz, Points[0].X, Points[0].Z);
            return;
        }
        StartProbe(_g, 1);
    }

    (double X, double Z) End() => GoalMoved ? (WaterMap.At(_g.X), WaterMap.At(_g.Z)) : (_gx, _gz);

    // ---------------------------------------------------------------- small closed waters (ponds) are found first

    void StartProbe((int X, int Z) from, int stage)
    {
        _stage = stage;
        _probeSeen.Clear();
        _probe.Clear();
        long k = Key(from.X, from.Z);
        _probeSeen.Add(k);
        _probe.Enqueue(k);
    }

    int Probe()
    {
        var other = _stage == 1 ? _s : _g;
        if (_probe.Count > 0 && _probeSeen.Count < ProbePoints)
        {
            long k = _probe.Dequeue();
            int x = KX(k), z = KZ(k);
            if (x == other.X && z == other.Z) StartSearch(); // same water
            else
                for (int i = 0; i < 4; i++)
                {
                    int nx = x + (i == 0 ? 1 : i == 1 ? -1 : 0), nz = z + (i == 2 ? 1 : i == 3 ? -1 : 0);
                    if (!_map.Open(nx, nz, _depth)) continue;
                    if (_probeSeen.Add(Key(nx, nz))) _probe.Enqueue(Key(nx, nz));
                }
            return 1;
        }
        if (_probe.Count > 0) // a larger water
        {
            if (_stage == 1) StartProbe(_s, 2);
            else StartSearch();
            return 1;
        }
        // A closed pond without the other end: the nearest point to the goal is where the boat can go.
        if (_stage == 1)
        {
            // The goal's pond cannot be reached: go as close as the own water allows (one coarse pass decides).
            _unreachable = true;
            StartProbe(_s, 2);
            return 1;
        }
        long near = Key(_s.X, _s.Z);
        double bestD = double.MaxValue;
        foreach (long k in _probeSeen)
        {
            double d = Dist(WaterMap.At(KX(k)), WaterMap.At(KZ(k)), _gx, _gz);
            if (d < bestD) (bestD, near) = (d, k);
        }
        Points.Add((WaterMap.At(KX(near)), WaterMap.At(KZ(near))));
        _raw = null;
        Status = RouteStatus.Partial;
        Length = Dist(_sx, _sz, Points[0].X, Points[0].Z);
        int look = 0;
        if (!_map.LineOpen(_sx, _sz, Points[0].X, Points[0].Z, _depth, ref look)) Points.Clear(); // not straight there: stay
        return 1;
    }

    bool _unreachable;

    // ---------------------------------------------------------------- A*

    void StartSearch()
    {
        _stage = 3;
        _nodes.Clear();
        _open.Clear();
        _bestH = double.MaxValue;
        long s = Key(_s.X, _s.Z);
        _best = s;
        _nodes[s] = new Node { G = 0, Parent = long.MinValue };
        _open.Enqueue(s, H(_s.X, _s.Z));
    }

    float H(int x, int z)
    {
        int dx = Math.Abs(x - _g.X), dz = Math.Abs(z - _g.Z);
        return Math.Max(dx, dz) + 0.41421f * Math.Min(dx, dz);
    }

    bool Fine(int x, int z, int margin = 0) =>
        (Math.Max(Math.Abs(x - _s.X), Math.Abs(z - _s.Z)) <= FineRings + margin) || (Math.Max(Math.Abs(x - _g.X), Math.Abs(z - _g.Z)) <= FineRings + margin);

    int Expand()
    {
        if (!_open.TryDequeue(out long k, out _))
        {
            // Nothing left at this stride: narrower steps, unless the goal's water is known to be closed.
            if (_stride > 1 && !_unreachable)
            {
                _stride /= 2;
                StartSearch();
            }
            else Trace(false);
            return 1;
        }
        var node = _nodes[k];
        if (node.Closed) return 0;
        node.Closed = true;
        _nodes[k] = node;
        int x = KX(k), z = KZ(k);
        if (x == _g.X && z == _g.Z)
        {
            _best = k;
            Trace(true);
            return 1;
        }
        double h = Dist(WaterMap.At(x), WaterMap.At(z), _gx, _gz);
        if (h < _bestH - 1e-9) (_bestH, _best) = (h, k);
        int step = 1;
        if (_stride > 1 && !Fine(x, z))
        {
            if (x % _stride == 0 && z % _stride == 0) step = _stride;
            else if (!Fine(x, z, 2 * _stride)) return 1; // off the coarse lattice, away from both ends
        }
        int work = 1;
        for (int i = 0; i < 8; i++)
        {
            int dx = i is 0 or 4 or 5 ? 1 : i is 1 or 6 or 7 ? -1 : 0, dz = i is 2 or 4 or 6 ? 1 : i is 3 or 5 or 7 ? -1 : 0;
            int nx = x + dx * step, nz = z + dz * step;
            long n = Key(nx, nz);
            bool known = _nodes.TryGetValue(n, out var old);
            if (known && old.Closed) continue;
            bool open = true;
            for (int j = 1; j <= step && open; j++)
            {
                work++;
                open = _map.Open(x + dx * j, z + dz * j, _depth);
                if (open && dx != 0 && dz != 0 && step == 1) open = _map.Open(x + dx, z, _depth) || _map.Open(x, z + dz, _depth);
            }
            if (!open) continue;
            float len = (dx != 0 && dz != 0 ? 1.41421f : 1f) * step;
            float d = _map.Depth(nx, nz); // keeps off the shore where there is room
            float g = node.G + len * (d < _depth * 1.5f ? 1.5f : d < _depth * 2.5f ? 1.15f : 1f);
            if (known && g >= old.G) continue;
            _nodes[n] = new Node { G = g, Parent = k };
            _open.Enqueue(n, g + Weight * H(nx, nz));
        }
        return 1 + work / 4;
    }

    bool _found;

    void Trace(bool found)
    {
        _found = found;
        _raw = new List<(double, double)>();
        if (_stage == 3)
        {
            for (long k = _best; k != long.MinValue; k = _nodes[k].Parent) _raw.Add((WaterMap.At(KX(k)), WaterMap.At(KZ(k))));
            _raw.Reverse();
        }
        if (_raw.Count == 0) _raw.Add((_sx, _sz));
        _raw[0] = (_sx, _sz);
        if (found) _raw.Add(End());
        _stage = 4;
        _pullAt = 0;
    }

    /// <summary>One leg of the string pulling: the farthest point that can be reached straight (doubling, then halving).</summary>
    int Pull()
    {
        int last = _raw.Count - 1;
        if (_pullAt >= last)
        {
            Status = _found ? RouteStatus.Found : Points.Count > 0 ? RouteStatus.Partial : RouteStatus.None;
            if (!_found && Points.Count == 0 && _raw.Count == 1) Status = RouteStatus.Partial; // already as close as possible
            _nodes.Clear();
            _open.Clear();
            return 1;
        }
        var a = _raw[_pullAt];
        int work = 1, good = _pullAt + 1, jump = 2;
        bool Clear(int j) => Dist(a.X, a.Z, _raw[j].X, _raw[j].Z) <= MaxLeg && _map.LineOpen(a.X, a.Z, _raw[j].X, _raw[j].Z, _depth, ref work);
        int bad = last + 1;
        while (good < last)
        {
            int j = Math.Min(last, _pullAt + jump);
            if (!Clear(j)) { bad = j; break; }
            good = j;
            jump *= 2;
        }
        while (bad - good > 1 && good < last)
        {
            int mid = (good + bad) / 2;
            if (Clear(mid)) good = mid;
            else bad = mid;
        }
        var p = _raw[good];
        Points.Add(p);
        Length += Dist(a.X, a.Z, p.X, p.Z);
        _pullAt = good;
        return work;
    }

    static double Dist(double ax, double az, double bx, double bz) => Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));
}
