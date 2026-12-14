using System;
using System.Collections.Generic;

namespace Gnomeworks.World;

// Rivers of "Flussland" (and of the valleys in "Gebirgstäler"). The whole drainage is planned once from the seed: points
// about RiverSpacing apart drain, starting at the sea, each into the neighbour from which the water leaves lowest
// (priority flood). So rivers never cross, always join on their way and always reach the sea; the more points drain
// through a river, the wider and deeper it is. Because every river starts inland, the land stays in one piece.
// Brooks are shallow enough to wade everywhere, bigger rivers get a ford every few hundred metres, and no river is too
// deep for a pier (PierRules.MaxDepth), which serves as a bridge.
public sealed partial class WorldGenerator
{
    /// <summary>The rivers: A = half width, B = depth; null = none.</summary>
    LineField _rivers;

    /// <summary>The river valley reaches this far (m) from the water line; the bank is this wide.</summary>
    const double ValleyWidth = 170.0, BankWidth = 9.0;
    /// <summary>Depth (m) of brooks and fords: waded by everybody (LandReach.WadeHeight).</summary>
    const double WadeBed = 0.7;
    /// <summary>Half width (m) up to which a river is a brook.</summary>
    const double BrookHalf = 6.5;

    /// <summary>Signed distance (m) to the nearest river's water line (negative = in the river) and its depth there.</summary>
    D River(double x, double z, out double depth)
    {
        depth = 0;
        Bent(x, z, out var wx, out var wz);
        double bd = 0, brx = 0, brz = 0, best = double.MaxValue;
        foreach (ref readonly var s in _rivers.At(wx.V, wz.V))
        {
            double d = s.Distance(wx.V, wz.V, out double rx, out double rz, out double t);
            double v = d - (s.A0 + (s.A1 - s.A0) * t);
            if (v >= best) continue;
            (best, bd, brx, brz) = (v, d, rx, rz);
            depth = s.B0 + (s.B1 - s.B0) * t;
        }
        if (best == double.MaxValue) return new D(best, 0, 0);
        double k = bd > 1e-6 ? 1.0 / bd : 0.0;
        (brx, brz) = (brx * k, brz * k);
        return new D(best, brx * wx.X + brz * wz.X, brx * wx.Z + brz * wz.Z);
    }

    static double RiverDepth(double half) => half <= BrookHalf ? WadeBed : Math.Min(1.5 + (half - BrookHalf) * 0.11, 4.0);

    void BuildRivers(List<List<LineField.Point>> lines) =>
        _rivers = LineField.Build(lines, p => p.A + ValleyWidth, MinX, MinZ, Width, Depth);

    /// <summary>Plans the rivers of the whole world on the ground without them.</summary>
    List<List<LineField.Point>> PlanRivers()
    {
        double spacing = Math.Clamp(Math.Min(Width, Depth) * 0.055, 380.0, 720.0);
        // Triangular lattice (every second row shifted by half), jittered: six neighbours, so flows cannot cross.
        double rowStep = spacing * 0.866;
        int nx = (int)(Width / spacing) + 2, nz = (int)(Depth / rowStep) + 2, n = nx * nz;
        var px = new double[n];
        var pz = new double[n];
        var level = new double[n];
        var parent = new int[n];
        var order = new List<int>(n);
        var queue = new PriorityQueue<int, double>();
        for (int j = 0; j < nz; j++)
            for (int i = 0; i < nx; i++)
            {
                int k = j * nx + i;
                ulong h = SplitMix64.Hash(Seed, i, j, 4100);
                px[k] = MinX + (i + (j % 2 == 0 ? 0.0 : 0.5) + (SplitMix64.Unit(h, 0) - 0.5) * 0.42) * spacing;
                pz[k] = MinZ + (j + (SplitMix64.Unit(h, 1) - 0.5) * 0.42) * rowStep;
                double land = Landness(px[k], pz[k]);
                level[k] = land <= 0 ? land : Elevation(px[k], pz[k], out _, out _).V + SplitMix64.Unit(h, 2) * 9.0;
                parent[k] = -2; // not reached yet
                if (i > 0 && j > 0 && i < nx - 1 && j < nz - 1) continue;
                parent[k] = -1; // the ocean at the world edge
                queue.Enqueue(k, level[k]);
            }
        while (queue.TryDequeue(out int k, out double water))
        {
            order.Add(k);
            int i = k % nx, j = k / nx, shift = j % 2 == 0 ? -1 : 0;
            foreach (var (ni, nj) in new[] { (i - 1, j), (i + 1, j), (i + shift, j - 1), (i + shift + 1, j - 1), (i + shift, j + 1), (i + shift + 1, j + 1) })
            {
                if (ni < 0 || nj < 0 || ni >= nx || nj >= nz) continue;
                int q = nj * nx + ni;
                if (parent[q] != -2) continue;
                parent[q] = k;
                queue.Enqueue(q, Math.Max(water + 0.01, level[q]));
            }
        }
        // How many points drain through each point; its biggest inflow continues the same river.
        var flow = new int[n];
        var main = new int[n];
        Array.Fill(main, -1);
        for (int o = order.Count - 1; o >= 0; o--)
        {
            int k = order[o], p = parent[k];
            if (level[k] > 0) flow[k]++;
            if (p < 0) continue;
            flow[p] += flow[k];
            if (main[p] < 0 || flow[k] > flow[main[p]]) main[p] = k;
        }
        // Mountains have no river bed of their own: the springs are at their foot.
        bool Wet(int k) => k >= 0 && flow[k] >= 2 && level[k] < 42.0;
        double Half(int k) => Math.Min(3.8 * Math.Sqrt(flow[k]), 60.0);
        var lines = new List<List<LineField.Point>>();
        foreach (int mouth in order)
        {
            if (!Wet(mouth) || parent[mouth] < 0 || level[parent[mouth]] > 0 && Wet(parent[mouth]) && main[parent[mouth]] == mouth) continue;
            // From the mouth (sea or a bigger river) up along the biggest inflow, then written from the spring down.
            var path = new List<int> { parent[mouth] };
            for (int k = mouth; Wet(k); k = main[k]) path.Add(k);
            path.Reverse();
            lines.Add(Course(path, px, pz, Half, parent, level[parent[mouth]] <= 0));
        }
        return lines;
    }

    /// <summary>The bends of one river through its points (Catmull-Rom, plus meanders), with widths, depths and fords.</summary>
    List<LineField.Point> Course(List<int> path, double[] px, double[] pz, Func<int, double> half, int[] parent, bool toSea)
    {
        var line = new List<LineField.Point>();
        double ford = 0;
        for (int s = 0; s + 1 < path.Count; s++)
        {
            int b = path[s], c = path[s + 1], a = s > 0 ? path[s - 1] : b, e = s + 2 < path.Count ? path[s + 2] : parent[c] >= 0 ? parent[c] : c;
            double len = Math.Sqrt((px[c] - px[b]) * (px[c] - px[b]) + (pz[c] - pz[b]) * (pz[c] - pz[b]));
            double nx = -(pz[c] - pz[b]) / len, nz = (px[c] - px[b]) / len;
            bool last = s + 2 == path.Count;
            // A tributary keeps its own width up to the junction; a river widens towards the sea.
            double h0 = half(b), h1 = last ? h0 * (toSea ? 1.5 : 1.0) : half(c);
            int steps = Math.Max(6, (int)(len / 26.0));
            for (int i = s == 0 ? 0 : 1; i <= steps; i++)
            {
                double t = (double)i / steps;
                double x = Bend(px[a], px[b], px[c], px[e], t), z = Bend(pz[a], pz[b], pz[c], pz[e], t);
                double wave = _patch.Noise(x * 0.0052, z * 0.0052) * Math.Sin(Math.PI * t) * len * 0.22;
                x += nx * wave;
                z += nz * wave;
                double h = h0 + (h1 - h0) * t, depth = RiverDepth(h);
                if (s == 0) h *= 0.35 + 0.65 * t; // the spring
                ford += len / steps;
                double every = h < 16 ? 210 : 520;
                if (h > BrookHalf && ford >= every)
                {
                    if (ford >= every + (h < 16 ? 1 : 2) * len / steps) ford = 0; // two or three points in a row
                    depth = WadeBed;
                    h *= 1.15;
                }
                line.Add(new LineField.Point(x, z, h, depth));
            }
        }
        return line;
    }

    static double Bend(double a, double b, double c, double d, double t) =>
        0.5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t * t * t);
}
