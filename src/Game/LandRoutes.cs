using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

// Long ways on foot. NavSearch looks about 12 m to the sides of a walk; a ford, a pass or a pier is often hundreds of
// metres away. LandRoutes is the coarse layer above it: the ground in chunks of 32 m, built when somebody asks for them,
// each cut into regions (cells of 4 m that can be walked to from each other; 2 m where piers or terrain edits are) and
// the links between neighbouring regions. A search over the links gives the corner points of the way; the figure walks
// from one to the next with the usual fine search.
//
// Only the ground counts: deep water separates, ground too steep to climb can only be walked down. Trees and buildings
// are left to the fine search; when it cannot get through somewhere, the caller closes that link for a while
// (Close) and the next search goes around.
//
// Work is counted in height samples, never in time: the caller fills Work, and what does not fit is Pending and goes on
// with the next question. Not thread-safe.

/// <summary>Answer of <see cref="LandRoutes.Ask"/>.</summary>
public enum RouteAnswer
{
    /// <summary>The work of this step is used up: ask again.</summary>
    Pending,
    /// <summary>Nothing but trees and buildings on the straight line (or only a small bend): no route needed.</summary>
    Straight,
    /// <summary>Over the points of the <see cref="LandRoute"/>.</summary>
    Route,
    /// <summary>No way on foot.</summary>
    None,
    /// <summary>One end lies on ground this layer cannot judge (a ledge, deep water): no statement.</summary>
    Unsure,
}

/// <summary>A found way: shared and read only.</summary>
public sealed class LandRoute
{
    /// <summary>Walkable points, one per crossed chunk border (the first and last lie near the ends, not at them).</summary>
    public readonly List<(double X, double Z)> Points = new();
    internal readonly List<LandRoutes.Link> Links = new();
    /// <summary>Length (m) from the first to the last point, corners cut.</summary>
    public double Length;
    public bool None;
    /// <summary>Counts as long as no closed link was in the way; else until this time.</summary>
    internal double Until = double.MaxValue;

    /// <summary>Whole length from one end over the points to the other.</summary>
    public double LengthFrom(double x0, double z0, double x1, double z1) => Points.Count == 0 ? Dist(x0, z0, x1, z1)
        : Dist(x0, z0, Points[0].X, Points[0].Z) + Length + Dist(Points[^1].X, Points[^1].Z, x1, z1);

    internal static double Dist(double ax, double az, double bx, double bz) => Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));
}

public sealed class LandRoutes
{
    public const double Side = 32;
    const int Wide = 8, Narrow = 16;
    const int MaxChunks = 16384, MaxRoutes = 8192;
    /// <summary>Longest leg (m) given to the fine search.</summary>
    public const double MaxLeg = 50;
    /// <summary>A bend this much longer than the straight line is left to the fine search alone.</summary>
    const double SmallBend = 12, SmallBendDistance = 80;
    /// <summary>Steepest climb (rise per metre): a little less than the fine search allows.</summary>
    const double MaxClimb = WalkRules.MaxGrade * 0.9;
    const double EasyGrade = 0.3;
    /// <summary>Going down a cliff instead of using a ramp is worth this detour (m).</summary>
    const double DropCost = 25;
    /// <summary>Seconds a closed link stays closed; the shorter time when something was built or torn down meanwhile.</summary>
    const double ClosedSeconds = 300, ClosedAtLeast = 60;
    /// <summary>Regions looked at before a way counts as too long, plus a share of the distance; regions looked at from the target.</summary>
    const int SearchCap = 4000, SearchCapPerSide = 80, BackCap = 1500;
    /// <summary>A region is crossed from at most this many sides (the first ones are the shortest).</summary>
    const int Crossings = 2;

    internal sealed class Region
    {
        public Chunk C;
        public readonly List<Link> Out = new(4), In = new(4);
    }

    internal sealed class Link
    {
        public Region From, To;
        /// <summary>The cell it leads to, and the one it starts from.</summary>
        public double X, Z, FromX, FromZ;
        public bool Drop;
        public Link Twin;
        public double ClosedUntil = double.NegativeInfinity;
    }

    internal sealed class Chunk
    {
        public int X, Z, N;
        /// <summary>Heights; NaN = nobody stands there (deep water, the face of a cliff).</summary>
        public float[] H;
        /// <summary>The same with the faces of the cliffs.</summary>
        public float[] Raw;
        public Region[] Of;
        /// <summary>Only where piers are: the cell's point (on the pier if it has one).</summary>
        public double[] PX, PZ;
        public bool[] Deck;
        /// <summary>1 east, 2 south border linked (west and north belong to the neighbours).</summary>
        public int Linked;
    }

    sealed class Search
    {
        public Region Start, Goal;
        public double GX, GZ, SX, SZ, Now;
        public bool Own, Begun, BackDone, MetClosed;
        public int Cap;
        /// <summary>The first closed link met opens again.</summary>
        public double Reopens = double.MaxValue;
        public readonly PriorityQueue<Link, double> Open = new();
        public readonly Dictionary<Link, (double G, Link From)> Seen = new();
        public readonly HashSet<Link> Done = new();
        public readonly Dictionary<Region, int> Crossed = new();
        public readonly Queue<Region> Back = new();
        public readonly HashSet<Region> BackSeen = new();
    }

    // 0.51: the scratch of Around (people behind a corner ask in every step).
    readonly Dictionary<int, int> _aroundNext = new();
    readonly Queue<int> _aroundQueue = new();
    static readonly (int X, int Z)[] Sides = { (1, 0), (-1, 0), (0, 1), (0, -1) };

    readonly Func<double, double, float> _ground;
    readonly Func<double, double, double, double, bool> _narrow;
    readonly float _water;
    readonly Dictionary<(int, int), Chunk> _chunks = new();
    readonly Dictionary<(Region, Region, bool), LandRoute> _routes = new();
    readonly Dictionary<(Region, Region, bool), Search> _running = new();
    readonly HashSet<(int, int)> _pierCells = new();
    readonly List<(Link Link, double At)> _closed = new();
    /// <summary>Regions of a closed piece of ground (an island, a plateau without a ramp): nobody gets in from outside / out of it.</summary>
    readonly Dictionary<Region, HashSet<Region>> _noIn = new(), _noOut = new();

    /// <summary>Height samples left for this step; the caller fills it up.</summary>
    public int Work { get; set; } = int.MaxValue;
    /// <summary>Samples so far, chunks in memory, searches begun (tests, statistics).</summary>
    public long Samples { get; private set; }
    public int Chunks => _chunks.Count;
    public int Searches { get; private set; }
    /// <summary>Counts changes of the ground: routes found before may be out of date.</summary>
    public int Revision { get; private set; }

    /// <param name="ground">Height people walk on (decks of piers included).</param>
    /// <param name="narrow">The rectangle (x0, z0, x1, z1) has things built by players in the ground (ramps): look closer.</param>
    public LandRoutes(Func<double, double, float> ground, float waterLevel = 0f,
        Func<double, double, double, double, bool> narrow = null)
    {
        _ground = ground;
        _water = waterLevel;
        _narrow = narrow;
    }

    /// <summary>The one rule for ground that carries walkers (wading included). NavWorld.WadeDepth with some reserve.</summary>
    bool Walkable(float h) => h > _water - 1.3f;

    /// <summary>Forgets everything (the ground changed somewhere, or the memory is full).</summary>
    public void Clear()
    {
        _chunks.Clear();
        Forget();
    }

    void Forget()
    {
        _routes.Clear();
        _running.Clear();
        _noIn.Clear();
        _noOut.Clear();
        _closed.Clear();
        Revision++;
    }

    /// <summary>The cells of all piers now: only the chunks where something changed are built again.</summary>
    public void SetPiers(IReadOnlyCollection<(int X, int Z)> cells)
    {
        var now = cells == null ? new HashSet<(int, int)>() : new HashSet<(int, int)>(cells);
        var changed = new HashSet<(int, int)>();
        foreach (var c in now) if (!_pierCells.Contains(c)) Near(c);
        foreach (var c in _pierCells) if (!now.Contains(c)) Near(c);
        if (changed.Count == 0) return;
        _pierCells.Clear();
        _pierCells.UnionWith(now);
        foreach (var c in changed) Drop(c.Item1, c.Item2);
        Forget();

        void Near((int X, int Z) c)
        {
            // Ground heights between samples change up to a metre around the cell.
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++) changed.Add((Of(c.X + 0.5 + dx), Of(c.Z + 0.5 + dz)));
        }
    }

    static int Of(double v) => (int)Math.Floor(v / Side);

    void Drop(int cx, int cz)
    {
        if (!_chunks.Remove((cx, cz), out var gone)) return;
        foreach (var (dx, dz, bit) in new[] { (-1, 0, 1), (0, -1, 2), (1, 0, 0), (0, 1, 0) })
        {
            if (!_chunks.TryGetValue((cx + dx, cz + dz), out var n)) continue;
            n.Linked &= ~bit;
            foreach (var r in n.Of)
            {
                if (r == null) continue;
                r.Out.RemoveAll(l => l.To.C == gone);
                r.In.RemoveAll(l => l.From.C == gone);
            }
        }
    }

    // ---------------------------------------------------------------- chunks

    float Sample(double x, double z)
    {
        Work--;
        Samples++;
        return _ground(x, z);
    }

    /// <summary>The chunk, built if there is work left; null = not now.</summary>
    Chunk Get(int cx, int cz)
    {
        if (_chunks.TryGetValue((cx, cz), out var c)) return c;
        if (Work <= 0) return null;
        _built = true;
        return _chunks[(cx, cz)] = Build(cx, cz);
    }

    double PointX(Chunk c, int i) => c.PX != null ? c.PX[i] : c.X * Side + (i % c.N + 0.5) * Side / c.N;
    double PointZ(Chunk c, int i) => c.PZ != null ? c.PZ[i] : c.Z * Side + (i / c.N + 0.5) * Side / c.N;

    Chunk Build(int cx, int cz)
    {
        double x0 = cx * Side, z0 = cz * Side;
        bool piers = false;
        if (_pierCells.Count > 0)
            for (int z = 0; z < (int)Side && !piers; z++)
                for (int x = 0; x < (int)Side && !piers; x++) piers = _pierCells.Contains(((int)x0 + x, (int)z0 + z));
        int n = piers || _narrow?.Invoke(x0 - 2, z0 - 2, x0 + Side + 2, z0 + Side + 2) == true ? Narrow : Wide;
        var c = new Chunk { X = cx, Z = cz, N = n, H = new float[n * n], Of = new Region[n * n] };
        if (n == Narrow || !Plain(c))
            for (int i = 0; i < c.H.Length; i++)
                if (c.H[i] == 0) c.H[i] = Sample(PointX(c, i), PointZ(c, i));
        if (piers) PutPiers(c);
        var raw = c.Raw = CutCliffs(c);
        // Flood over the edges that work both ways.
        var edges = new int[n * n * 2];
        for (int i = 0; i < c.H.Length; i++)
        {
            if (float.IsNaN(c.H[i])) continue;
            if (i % n < n - 1) edges[i * 2] = Pass(c, i, c, i + 1);
            if (i / n < n - 1) edges[i * 2 + 1] = Pass(c, i, c, i + n);
        }
        var stack = new Stack<int>();
        for (int s = 0; s < c.H.Length; s++)
        {
            if (c.Of[s] != null || float.IsNaN(c.H[s])) continue;
            var r = c.Of[s] = new Region { C = c };
            stack.Push(s);
            while (stack.TryPop(out int i))
            {
                void To(int o, int flags)
                {
                    if (flags != 3 || c.Of[o] != null) return;
                    c.Of[o] = r;
                    stack.Push(o);
                }
                if (i % n < n - 1) To(i + 1, edges[i * 2]);
                if (i / n < n - 1) To(i + n, edges[i * 2 + 1]);
                if (i % n > 0) To(i - 1, edges[(i - 1) * 2]);
                if (i / n > 0) To(i - n, edges[(i - n) * 2 + 1]);
            }
        }
        // Down the cliffs inside the chunk: one place per pair of regions.
        Dictionary<(Region, Region), List<(int, int)>> drops = null;
        for (int i = 0; i < c.H.Length; i++)
        {
            if (float.IsNaN(raw[i])) continue;
            for (int k = 0; k < 2; k++)
            {
                int x = k == 0 ? i % n : i / n, by = k == 0 ? 1 : n;
                if (x > 0 && float.IsNaN(c.H[i]))
                {
                    // The face of the cliff between two cells.
                    if (x == n - 1 || c.Of[i - by] == null || c.Of[i + by] == null || c.Of[i - by] == c.Of[i + by]) continue;
                    Down(raw[i - by] > raw[i + by] ? i - by : i + by, raw[i - by] > raw[i + by] ? i + by : i - by);
                }
                else if (edges[i * 2 + k] is 1 or 2 && c.Of[i] != c.Of[i + by]) Down(edges[i * 2 + k] == 1 ? i : i + by, edges[i * 2 + k] == 1 ? i + by : i);
            }
        }
        void Down(int from, int to)
        {
            drops ??= new();
            if (!drops.TryGetValue((c.Of[from], c.Of[to]), out var list)) drops[(c.Of[from], c.Of[to])] = list = new();
            list.Add((from, to));
        }
        if (drops != null)
            foreach (var ((from, to), list) in drops) Connect(from, to, c, list[list.Count / 2].Item1, c, list[list.Count / 2].Item2, true);
        return c;
    }

    /// <summary>
    /// Most land is plain: every second cell both ways is looked at first; dry and level there, the rest is taken as the same
    /// (cliffs are 7 m high and more, water too deep to wade is wider than two cells).
    /// </summary>
    bool Plain(Chunk c)
    {
        float low = float.MaxValue, high = float.MinValue;
        for (int z = 0; z < c.N; z += 2)
            for (int x = (z / 2) % 2; x < c.N; x += 2)
            {
                int i = z * c.N + x;
                float h = c.H[i] = Sample(PointX(c, i), PointZ(c, i));
                low = Math.Min(low, h);
                high = Math.Max(high, h);
                if (low < _water + 0.6f || high - low > 1f) return false;
            }
        for (int i = 0; i < c.H.Length; i++)
            if (c.H[i] == 0) c.H[i] = c.H[i % c.N > 0 && c.H[i - 1] != 0 ? i - 1 : i + 1 < c.H.Length && c.H[i + 1] != 0 ? i + 1 : i - c.N];
        return true;
    }

    /// <summary>Takes out the cells in deep water and on ground too steep to climb in any direction; returns the heights with the steep ones.</summary>
    float[] CutCliffs(Chunk c)
    {
        int n = c.N;
        double step = Side / n;
        for (int i = 0; i < c.H.Length; i++)
            if (!Walkable(c.H[i])) c.H[i] = float.NaN;
        var raw = (float[])c.H.Clone();
        for (int i = 0; i < raw.Length; i++)
        {
            if (float.IsNaN(raw[i]) || c.Deck?[i] == true) continue;
            float most = 0;
            void Compare(int o) // false for deep water (NaN)
            {
                if (Math.Abs(raw[i] - raw[o]) > most) most = Math.Abs(raw[i] - raw[o]);
            }
            if (i % n > 0) Compare(i - 1);
            if (i % n < n - 1) Compare(i + 1);
            if (i / n > 0) Compare(i - n);
            if (i / n < n - 1) Compare(i + n);
            if (most <= 0.25 * step) continue;
            double x = PointX(c, i), z = PointZ(c, i);
            float a = Sample(x + 0.5, z) - Sample(x - 0.5, z), b = Sample(x, z + 0.5) - Sample(x, z - 0.5);
            if (a * a + b * b > MaxClimb * MaxClimb) c.H[i] = float.NaN;
        }
        return raw;
    }

    void PutPiers(Chunk c)
    {
        c.PX = new double[c.H.Length];
        c.PZ = new double[c.H.Length];
        c.Deck = new bool[c.H.Length];
        double step = Side / c.N;
        for (int i = 0; i < c.H.Length; i++)
        {
            double x = c.X * Side + i % c.N * step, z = c.Z * Side + i / c.N * step;
            (c.PX[i], c.PZ[i]) = (x + step / 2, z + step / 2);
            if (c.H[i] > _water + PierRules.Deck + 0.01f) continue;
            for (int k = 0; k < 4 && !c.Deck[i]; k++)
            {
                int px = (int)x + k % 2, pz = (int)z + k / 2;
                if (!_pierCells.Contains((px, pz))) continue;
                c.Deck[i] = true;
                (c.PX[i], c.PZ[i]) = (px + 0.5, pz + 0.5);
                c.H[i] = _water + PierRules.Deck;
            }
        }
    }

    int Pass(Chunk a, int i, Chunk b, int j)
    {
        if (float.IsNaN(a.H[i]) || float.IsNaN(b.H[j])) return 0;
        bool da = a.Deck?[i] == true, db = b.Deck?[j] == true;
        if (!da && !db) return Pass(PointX(a, i), PointZ(a, i), a.H[i], PointX(b, j), PointZ(b, j), b.H[j]);
        if (da && db) return 3;
        // Between a deck and the shore: down always, up one step from dry ground or over the beach.
        var (land, deck) = da ? (b.H[j], a.H[i]) : (a.H[i], b.H[j]);
        bool up = land > deck - 0.4f, over = land < deck + 1.5f;
        return (da ? over : up) ? (da ? up : over) ? 3 : 1 : (da ? up : over) ? 2 : 0;
    }

    /// <summary>Who gets from one point straight to the other: 1 = from a to b, 2 = from b to a, 3 = both.</summary>
    int Pass(double ax, double az, float ah, double bx, double bz, float bh)
    {
        double d = LandRoute.Dist(ax, az, bx, bz), rise = bh - ah;
        if (d < 0.1) return 3;
        if (Math.Abs(rise) <= EasyGrade * d)
        {
            // Both in the shallows: the middle of a small river may lie between them.
            if (Math.Min(ah, bh) < _water - 0.4f)
                for (int i = 1, m = (int)Math.Ceiling(d); i < m; i++)
                    if (!Walkable(Sample(ax + (bx - ax) * i / m, az + (bz - az) * i / m))) return 0;
            return 3;
        }
        int down = rise > 0 ? 2 : 1;
        if (Math.Abs(rise) > MaxClimb * d) return down;
        // Somewhere between: look every half metre, uphill, at the slope along and across (a cliff climbed at an angle).
        if (rise < 0) (ax, az, ah, bx, bz, bh) = (bx, bz, bh, ax, az, ah);
        int n = (int)Math.Ceiling(d / 0.5);
        double seg = d / n, ux = (bx - ax) / d, uz = (bz - az) / d;
        float h = ah;
        for (int i = 1; i <= n; i++)
        {
            double x = ax + ux * seg * i, z = az + uz * seg * i;
            float next = i == n ? bh : Sample(x, z);
            if (!Walkable(next)) return 0;
            double along = (next - h) / seg;
            h = next;
            if (along > MaxClimb) return down;
            if (along < MaxClimb * 0.5) continue;
            double across = Sample(x - uz * 0.5, z + ux * 0.5) - Sample(x + uz * 0.5, z - ux * 0.5);
            if (along * along + across * across > MaxClimb * MaxClimb) return down;
        }
        return 3;
    }

    Link Connect(Region from, Region to, Chunk a, int i, Chunk b, int j, bool drop)
    {
        var l = new Link { From = from, To = to, FromX = PointX(a, i), FromZ = PointZ(a, i), X = PointX(b, j), Z = PointZ(b, j), Drop = drop };
        from.Out.Add(l);
        to.In.Add(l);
        return l;
    }

    /// <summary>Links a chunk with its four neighbours; false = the work is used up.</summary>
    bool Linked(Chunk c)
    {
        if ((c.Linked & 1) == 0 && !Border(c, 1, 0, 1)) return false;
        if ((c.Linked & 2) == 0 && !Border(c, 0, 1, 2)) return false;
        if (Get(c.X - 1, c.Z) is not { } w || (w.Linked & 1) == 0 && !Border(w, 1, 0, 1)) return false;
        return Get(c.X, c.Z - 1) is { } n && ((n.Linked & 2) != 0 || Border(n, 0, 1, 2));
    }

    bool Border(Chunk a, int dx, int dz, int bit)
    {
        if (Get(a.X + dx, a.Z + dz) is not { } b) return false;
        a.Linked |= bit;
        int m = Math.Max(a.N, b.N), run = 0;
        (Region A, Region B, int Flags) last = default;
        for (int k = 0; k <= m; k++)
        {
            (Region A, Region B, int Flags) now = default;
            if (k < m)
            {
                var (i, j) = At(k);
                int f = Pass(a, i, b, j);
                if (f != 0) now = (a.Of[i], b.Of[j], f);
            }
            if (now == last)
            {
                run++;
                continue;
            }
            if (last.Flags != 0)
            {
                var (i, j) = At(k - 1 - run / 2);
                var there = (last.Flags & 1) != 0 ? Connect(last.A, last.B, a, i, b, j, last.Flags != 3) : null;
                var back = (last.Flags & 2) != 0 ? Connect(last.B, last.A, b, j, a, i, last.Flags != 3) : null;
                if (there != null && back != null) (there.Twin, back.Twin) = (back, there);
            }
            last = now;
            run = 0;
        }
        return true;

        (int, int) At(int k)
        {
            int ka = k * a.N / m, kb = k * b.N / m;
            return dx != 0 ? (ka * a.N + a.N - 1, kb * b.N) : ((a.N - 1) * a.N + ka, kb);
        }
    }

    // ---------------------------------------------------------------- places

    static int CellOf(Chunk c, double x, double z) =>
        Math.Clamp((int)((z - c.Z * Side) * c.N / Side), 0, c.N - 1) * c.N + Math.Clamp((int)((x - c.X * Side) * c.N / Side), 0, c.N - 1);

    /// <summary>The region a place belongs to; <paramref name="sure"/>: one can walk between it and the place. False = the work is used up.</summary>
    bool Locate(double x, double z, out Region region, out bool sure)
    {
        region = null;
        sure = false;
        float h = Sample(x, z);
        Region near = null;
        for (int ring = 0; ring <= 2; ring++)
        {
            double best = double.MaxValue;
            for (int dz = -ring; dz <= ring; dz++)
                for (int dx = -ring; dx <= ring; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != ring) continue;
                    double px = x + dx * 4, pz = z + dz * 4;
                    if (Get(Of(px), Of(pz)) is not { } c) return false;
                    int i = CellOf(c, px, pz);
                    if (c.Of[i] == null) continue;
                    double d = LandRoute.Dist(x, z, PointX(c, i), PointZ(c, i));
                    if (d >= best) continue;
                    near ??= c.Of[i];
                    if (!Walkable(h) || !(c.Deck?[i] == true && Math.Abs(h - c.H[i]) < 0.4f) && Pass(x, z, h, PointX(c, i), PointZ(c, i), c.H[i]) != 3) continue;
                    best = d;
                    region = c.Of[i];
                }
            if (region == null) continue;
            sure = true;
            return true;
        }
        region = near;
        return true;
    }

    /// <summary>
    /// Nothing the ground puts in the way on the straight line (deep water, a cliff to climb)? Null = the work is used up.
    /// The first and last metres are not looked at: places at the shore lie in a cell that is mostly water.
    /// </summary>
    public bool? LineClear(double ax, double az, double bx, double bz)
    {
        // 0.49: who waits for his path search asks the same line again in every step (in a town some hundred units at a time).
        // The answer depends only on the ground (Revision); the samples it took are counted again, so that everybody else
        // gets his answer in the same step as before.
        ref var known = ref Known(ax, az, bx, bz);
        if (known.Revision == Revision + 1 && known.AX == ax && known.AZ == az && known.BX == bx && known.BZ == bz)
        {
            Work -= known.Samples;
            Samples += known.Samples;
            return known.Clear;
        }
        int work = Work;
        var clear = LookAlong(ax, az, bx, bz);
        // Built a chunk on the way: the next time takes fewer samples; nothing to keep yet.
        if (clear is { } c && !_built) known = new KnownLine { AX = ax, AZ = az, BX = bx, BZ = bz, Revision = Revision + 1, Samples = work - Work, Clear = c };
        return clear;
    }

    struct KnownLine
    {
        public double AX, AZ, BX, BZ;
        /// <summary>Of the ground + 1; 0 = empty.</summary>
        public int Revision, Samples;
        public bool Clear;
    }

    const int KnownLines = 4096;
    readonly KnownLine[] _known = new KnownLine[KnownLines];
    /// <summary>The last look along a line built a chunk.</summary>
    bool _built;

    ref KnownLine Known(double ax, double az, double bx, double bz) => ref _known[HashCode.Combine(ax, az, bx, bz) & (KnownLines - 1)];

    bool? LookAlong(double ax, double az, double bx, double bz)
    {
        _built = false;
        double len = LandRoute.Dist(ax, az, bx, bz);
        int n = (int)Math.Ceiling(len / 1.9);
        Chunk c = null, pc = null;
        int pi = -1;
        bool face = false;
        for (int k = 0; k <= n; k++)
        {
            double t = n == 0 ? 0 : (double)k / n, x = ax + (bx - ax) * t, z = az + (bz - az) * t;
            int cx = Of(x), cz = Of(z);
            if (c == null || c.X != cx || c.Z != cz)
                if ((c = Get(cx, cz)) == null) return null;
            int i = CellOf(c, x, z);
            if (c == pc && i == pi) continue;
            if (c.Of[i] == null)
            {
                bool end = len * t <= 4 || len * (1 - t) <= 4;
                if (float.IsNaN(c.Raw[i]) && !end) return false;
                face |= !end;
                continue;
            }
            // Down the face of a cliff, never up.
            if (pc != null && (face ? c.H[i] > pc.H[pi] - 1 : (Pass(pc, pi, c, i) & 1) == 0)) return false;
            (pc, pi, face) = (c, i, false);
        }
        return true;
    }

    // ---------------------------------------------------------------- routes

    /// <summary>
    /// How to walk from one place to another. <paramref name="own"/>: links closed for the village's people (see
    /// <see cref="Close"/>) are avoided. <paramref name="now"/>: the simulation's clock (s).
    /// </summary>
    public RouteAnswer Ask(double sx, double sz, double gx, double gz, bool own, double now, out LandRoute route)
    {
        route = null;
        if (_chunks.Count > MaxChunks) Clear();
        if (LineClear(sx, sz, gx, gz) is not { } clear) return RouteAnswer.Pending;
        if (clear) return RouteAnswer.Straight;
        if (!Locate(sx, sz, out var s, out bool sureS) || !Locate(gx, gz, out var g, out bool sureG)) return RouteAnswer.Pending;
        if (s == null || g == null) return RouteAnswer.Unsure;
        double d = LandRoute.Dist(sx, sz, gx, gz);
        if (s == g) return RouteAnswer.Straight;
        if (Apart(_noIn, g, s) || Apart(_noOut, s, g)) return sureS && sureG ? RouteAnswer.None : RouteAnswer.Unsure;
        var key = (s, g, own);
        if (!_routes.TryGetValue(key, out route) || route.Until < now)
        {
            if (!_running.TryGetValue(key, out var search))
            {
                if (_running.Count > 1024) _running.Clear(); // nobody asks for some of them any more
                Searches++;
                _running[key] = search = new Search { Start = s, Goal = g, SX = sx, SZ = sz, GX = gx, GZ = gz, Own = own, Now = now, Cap = SearchCap + (int)(d / Side * SearchCapPerSide) };
            }
            if (!Run(search, out route)) return RouteAnswer.Pending;
            _running.Remove(key);
            if (_routes.Count >= MaxRoutes) _routes.Clear();
            _routes[key] = route;
        }
        if (route.None)
        {
            route = null;
            return sureS && sureG ? RouteAnswer.None : RouteAnswer.Unsure;
        }
        if (d < SmallBendDistance && route.LengthFrom(sx, sz, gx, gz) < d + SmallBend) return RouteAnswer.Straight;
        return RouteAnswer.Route;
    }

    static bool Apart(Dictionary<Region, HashSet<Region>> pieces, Region inside, Region other) =>
        pieces.TryGetValue(inside, out var piece) && !piece.Contains(other);

    /// <summary>True = done (found or no way); false = the work is used up.</summary>
    bool Run(Search s, out LandRoute route)
    {
        route = null;
        if (!s.Begun)
        {
            if (!Linked(s.Start.C)) return false;
            s.Begun = true;
            s.Back.Enqueue(s.Goal);
            s.BackSeen.Add(s.Goal);
            foreach (var l in s.Start.Out) Open(l, 0, s.SX, s.SZ, null);
        }
        while (true)
        {
            if (Work <= 0) return false;
            Work -= 2;
            // From the target backwards: a small island or a closed valley is known at once.
            if (!s.BackDone)
            {
                if (s.BackSeen.Count > BackCap) s.BackDone = true;
                else if (!s.Back.TryPeek(out var r))
                {
                    if (!s.MetClosed) Remember(_noIn, s.BackSeen);
                    route = No();
                    return true;
                }
                else
                {
                    if (!Linked(r.C)) return false;
                    s.Back.Dequeue();
                    foreach (var l in r.In)
                    {
                        if (Shut(l)) continue;
                        if (l.From == s.Start) s.BackDone = true;
                        if (s.BackSeen.Add(l.From)) s.Back.Enqueue(l.From);
                    }
                }
            }
            if (!s.Open.TryPeek(out var at, out _) || s.Crossed.Count > s.Cap)
            {
                if (s.Open.Count == 0 && !s.MetClosed) Remember(_noOut, new HashSet<Region>(s.Crossed.Keys) { s.Start });
                route = No();
                return true;
            }
            int crossed = s.Crossed.GetValueOrDefault(at.To);
            if (s.Done.Contains(at) || crossed >= Crossings && at.To != s.Goal)
            {
                s.Open.Dequeue();
                continue;
            }
            if (at.To == s.Goal)
            {
                route = Found(at);
                return true;
            }
            if (!Linked(at.To.C)) return false;
            s.Open.Dequeue();
            s.Done.Add(at);
            s.Crossed[at.To] = crossed + 1;
            double g = s.Seen[at].G;
            foreach (var l in at.To.Out)
                if (l.To != at.From) Open(l, g, at.X, at.Z, at);
        }

        void Remember(Dictionary<Region, HashSet<Region>> pieces, HashSet<Region> regions)
        {
            foreach (var r in regions) pieces[r] = regions;
        }

        bool Shut(Link l)
        {
            if (!s.Own || l.ClosedUntil < s.Now) return false;
            s.Reopens = Math.Min(s.Reopens, l.ClosedUntil);
            return s.MetClosed = true;
        }

        void Open(Link l, double g, double x, double z, Link from)
        {
            if (Shut(l) || s.Done.Contains(l)) return;
            g += LandRoute.Dist(x, z, l.X, l.Z) + (l.Drop ? DropCost : 0);
            if (s.Seen.TryGetValue(l, out var old) && old.G <= g) return;
            s.Seen[l] = (g, from);
            s.Open.Enqueue(l, g + 1.2 * LandRoute.Dist(l.X, l.Z, s.GX, s.GZ));
        }

        LandRoute No() => new() { None = true, Until = s.Reopens };

        LandRoute Found(Link end)
        {
            var way = new LandRoute { Until = s.Reopens };
            for (var l = end; l != null; l = s.Seen[l].From) way.Links.Add(l);
            way.Links.Reverse();
            foreach (var l in way.Links) way.Points.Add((l.X, l.Z));
            for (int i = 0; i < way.Points.Count - 1;)
            {
                int j = i + 1;
                while (j + 1 < way.Points.Count && LineClear(way.Points[i].X, way.Points[i].Z, way.Points[j + 1].X, way.Points[j + 1].Z) == true) j++;
                way.Length += LandRoute.Dist(way.Points[i].X, way.Points[i].Z, way.Points[j].X, way.Points[j].Z);
                i = j;
            }
            return way;
        }
    }

    /// <summary>A place to walk to: the target itself (<paramref name="Last"/>), a point of the route or (<paramref name="Inner"/>) a corner before it.</summary>
    public readonly record struct Leg(double X, double Z, bool Last, bool Inner);

    /// <summary>
    /// The next place to walk to on a route: the farthest point in sight, or the corner on the way to the next one.
    /// <paramref name="at"/>: the point the walker comes to next; moved on to the returned one (the caller adds one when he
    /// is there, unless it was an inner corner).
    /// </summary>
    public Leg NextLeg(LandRoute route, ref int at, double x, double z, double gx, double gz)
    {
        int n = route.Points.Count;
        for (int i = Math.Min(n, at + 12); i >= at; i--)
        {
            var p = i == n ? (X: gx, Z: gz) : route.Points[i];
            if (LandRoute.Dist(x, z, p.X, p.Z) > MaxLeg || LineClear(x, z, p.X, p.Z) != true) continue;
            at = i;
            return new Leg(p.X, p.Z, i == n, false);
        }
        var to = at == n ? (X: gx, Z: gz) : route.Points[at];
        // Not in sight: through the cells of the chunk the next link leaves from.
        var link = at < n ? route.Links[at] : null;
        if (Around(link?.From ?? route.Links[^1].To, x, z, link?.FromX ?? gx, link?.FromZ ?? gz) is { } corner) return new Leg(corner.X, corner.Z, false, true);
        return new Leg(to.X, to.Z, at == n, false);
    }

    /// <summary>The farthest cell in sight on the shortest way inside a region; null = nothing better than straight on.</summary>
    (double X, double Z)? Around(Region r, double x, double z, double tx, double tz)
    {
        var c = r.C;
        int Nearest(double px, double pz)
        {
            int best = -1;
            double bestD = double.MaxValue;
            for (int i = 0; i < c.Of.Length; i++)
            {
                if (c.Of[i] != r) continue;
                double d = LandRoute.Dist(px, pz, PointX(c, i), PointZ(c, i));
                if (d >= bestD) continue;
                (best, bestD) = (i, d);
            }
            return best;
        }
        int from = Nearest(x, z), to = Nearest(tx, tz);
        if (from < 0 || from == to) return null;
        var next = _aroundNext;
        next.Clear();
        next[to] = to; // searched from the target, so the way is read forwards
        var queue = _aroundQueue;
        queue.Clear();
        queue.Enqueue(to);
        while (!next.ContainsKey(from) && queue.TryDequeue(out int i))
            foreach (var (dx, dz) in Sides)
            {
                int cx = i % c.N + dx, cz = i / c.N + dz, o = cz * c.N + cx;
                if (cx < 0 || cz < 0 || cx >= c.N || cz >= c.N || c.Of[o] != r || next.ContainsKey(o) || Pass(c, o, c, i) != 3) continue;
                next[o] = i;
                queue.Enqueue(o);
            }
        if (!next.ContainsKey(from)) return null;
        (double X, double Z)? seen = null;
        for (int i = from; ; i = next[i])
        {
            var p = (PointX(c, i), PointZ(c, i));
            if (LandRoute.Dist(x, z, p.Item1, p.Item2) > 2.5)
            {
                if (seen != null && LineClear(x, z, p.Item1, p.Item2) != true) break;
                seen = p;
            }
            if (i == to) break;
        }
        return seen;
    }

    /// <summary>
    /// The village's people came only to (x, z) on their way from point <paramref name="from"/> to <paramref name="to"/> of a
    /// route (a wall, a building): other ways for some minutes.
    /// </summary>
    public void Close(LandRoute route, int from, int to, double x, double z, double now)
    {
        int near = from;
        for (int i = from; i < Math.Min(to, route.Points.Count); i++)
            if (LandRoute.Dist(x, z, route.Points[i].X, route.Points[i].Z) < LandRoute.Dist(x, z, route.Points[near].X, route.Points[near].Z)) near = i;
        for (int i = near < to ? near + 1 : to; i <= Math.Min(to, route.Links.Count - 1); i++)
        {
            var l = route.Links[i];
            l.ClosedUntil = now + ClosedSeconds;
            _closed.Add((l, now));
            if (l.Twin != null) l.Twin.ClosedUntil = l.ClosedUntil;
        }
        ForgetOwn();
    }

    /// <summary>Links are closed for the village's people.</summary>
    public bool AnyClosed => _closed.Count > 0;

    /// <summary>Something was built or torn down: closed links are tried again soon.</summary>
    public void LayoutChanged()
    {
        foreach (var (l, at) in _closed)
        {
            l.ClosedUntil = Math.Min(l.ClosedUntil, at + ClosedAtLeast);
            if (l.Twin != null) l.Twin.ClosedUntil = l.ClosedUntil;
        }
        _closed.Clear();
        ForgetOwn();
    }

    void ForgetOwn()
    {
        var own = new List<(Region, Region, bool)>();
        foreach (var k in _routes.Keys) if (k.Item3) own.Add(k);
        foreach (var k in own) _routes.Remove(k);
        _running.Clear();
    }
}
