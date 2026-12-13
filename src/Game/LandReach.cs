using System;
using System.Collections.Generic;

namespace ModularSandbox.Game;

/// <summary>
/// 0.40: can somebody walk from one place to another without swimming? A search on a coarse grid of the ground heights
/// (samples cached) from both ends at once: on one land mass the two searches meet after a few cells, and a place on a
/// small island is given up as soon as the island is searched. Cliffs are not looked at (there are passages). Used for
/// places: raids, camps, events, the first settlement and cave of a world; units still search their paths (NavSearch).
/// Not thread-safe.
/// </summary>
public sealed class LandReach
{
    public const double Cell = 12;
    /// <summary>Ground above this (m) can be waded (NavWorld.WadeDepth 1.35 with some reserve).</summary>
    public const float WadeHeight = -0.9f;
    const int MaxCached = 250_000;

    readonly Func<double, double, float> _ground;
    readonly Dictionary<(int X, int Z), bool> _land = new();
    readonly Dictionary<(int, int, int, int), bool> _known = new();

    public LandReach(Func<double, double, float> ground) => _ground = ground;

    /// <summary>Height samples so far (tests).</summary>
    public long Samples { get; private set; }

    /// <summary>The terrain changed: forget the samples.</summary>
    public void Clear()
    {
        _land.Clear();
        _known.Clear();
    }

    // Keys are half cells: even/even = cell centres, odd = the middle between two centres (so a narrow channel counts).
    bool Land(int hx, int hz)
    {
        if (_land.TryGetValue((hx, hz), out bool land)) return land;
        if (_land.Count >= MaxCached) _land.Clear();
        Samples++;
        return _land[(hx, hz)] = _ground(hx * Cell * 0.5, hz * Cell * 0.5) > WadeHeight;
    }

    static readonly (int X, int Z)[] Dirs = { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1) };

    (int X, int Z)? Near(double x, double z)
    {
        int cx = (int)Math.Round(x / Cell), cz = (int)Math.Round(z / Cell);
        if (Land(cx * 2, cz * 2)) return (cx, cz);
        foreach (var (dx, dz) in Dirs)
            if (Land((cx + dx) * 2, (cz + dz) * 2)) return (cx + dx, cz + dz);
        return null;
    }

    /// <summary>
    /// True when a dry way leads from (x0, z0) to (x1, z1) that is not absurdly long (the search is limited to a few
    /// hundred cells plus a share of the distance: around a whole bay nobody walks either).
    /// </summary>
    public bool Connected(double x0, double z0, double x1, double z1)
    {
        if (Near(x0, z0) is not { } a || Near(x1, z1) is not { } b) return false;
        if (a == b) return true;
        if (_known.TryGetValue((a.X, a.Z, b.X, b.Z), out bool known)) return known;
        if (_known.Count >= 4096) _known.Clear();
        return _known[(a.X, a.Z, b.X, b.Z)] = Search(a, b);
    }

    bool Search((int X, int Z) a, (int X, int Z) b)
    {
        double dist = Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Z - b.Z));
        int budget = 600 + (int)(dist * 40);
        var sa = new Side(a, b);
        var sb = new Side(b, a);
        for (int n = 0; n < budget; n++)
        {
            var (me, other) = n % 2 == 0 ? (sa, sb) : (sb, sa);
            if (!me.Open.TryDequeue(out var c, out _)) return false; // this land mass is searched
            foreach (var (dx, dz) in Dirs)
            {
                var k = (X: c.X + dx, Z: c.Z + dz);
                if (me.Seen.Contains(k) || !Land(k.X * 2, k.Z * 2) || !Land(c.X * 2 + dx, c.Z * 2 + dz)) continue;
                if (other.Seen.Contains(k)) return true;
                me.Seen.Add(k);
                me.Open.Enqueue(k, me.Estimate(k));
            }
        }
        return false;
    }

    /// <summary>No water on the straight line between two places.</summary>
    public bool DryLine(double x0, double z0, double x1, double z1)
    {
        double dx = x1 - x0, dz = z1 - z0;
        int n = (int)Math.Ceiling(Math.Sqrt(dx * dx + dz * dz) / 6.0);
        for (int i = 0; i <= n; i++)
            if (!(_ground(x0 + dx * i / Math.Max(n, 1), z0 + dz * i / Math.Max(n, 1)) > WadeHeight)) return false;
        return true;
    }

    /// <summary>Units search a way around water up to about this far (NavSearch.MaxSide); farther targets they walk to in a straight line.</summary>
    public const double SearchReach = 110;

    /// <summary>
    /// Will a unit sent from one place to the other arrive on foot? Near places need a dry way, far ones a dry straight
    /// line (that is how units walk long distances).
    /// </summary>
    public bool OnFoot(double x0, double z0, double x1, double z1)
    {
        double dx = x1 - x0, dz = z1 - z0;
        return dx * dx + dz * dz <= SearchReach * SearchReach ? Connected(x0, z0, x1, z1) : DryLine(x0, z0, x1, z1);
    }

    sealed class Side
    {
        public readonly HashSet<(int X, int Z)> Seen = new();
        public readonly PriorityQueue<(int X, int Z), double> Open = new();
        readonly (int X, int Z) _goal;

        public Side((int X, int Z) start, (int X, int Z) goal)
        {
            _goal = goal;
            Seen.Add(start);
            Open.Enqueue(start, 0);
        }

        public double Estimate((int X, int Z) k)
        {
            double dx = k.X - _goal.X, dz = k.Z - _goal.Z;
            return dx * dx + dz * dz;
        }
    }

    /// <summary>
    /// A dry spot about <paramref name="distance"/> m from (cx, cz) with a way on foot to it, as close as possible to the
    /// direction <paramref name="angle"/> (radians, x = cos, z = sin); nearer rings when the land is small. Null = none.
    /// </summary>
    public (double X, double Z)? Spot(double cx, double cz, double angle, double distance, Func<double, double, bool> allowed = null)
    {
        for (int ring = 0; ring < 4; ring++)
        {
            double d = distance * (1 - ring * 0.2);
            if (ring > 0 && d < 15) break;
            for (int i = 0; i < 16; i++)
            {
                double a = angle + (i % 2 == 0 ? 1 : -1) * ((i + 1) / 2) * Math.PI / 8;
                double x = cx + Math.Cos(a) * d, z = cz + Math.Sin(a) * d;
                if (!(_ground(x, z) > 0.3f) || allowed != null && !allowed(x, z) || !Connected(x, z, cx, cz)) continue;
                return (x, z);
            }
        }
        return null;
    }
}
