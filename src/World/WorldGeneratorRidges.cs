using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// "Gebirgstäler": long ridges side by side across the whole world, winding together, with broad valleys between them.
// Along every ridge come saddles (a trail leads over each of them) and, between the saddles, high plateaus against its
// flank: flat ground to build on with a steep drop into the valley and a trail that climbs up to it. A river runs through
// every valley. Everything is planned once from the seed as lines (LineField): A = height, B = half width of the flat
// top, C = width of the flank below it.
public sealed partial class WorldGenerator
{
    /// <summary>Ridges, plateaus and trails; null = the mountains come from noise (<see cref="Mountains"/>).</summary>
    LineField _bands;
    /// <summary>Half width (m) of a trail; its line has a negative C.</summary>
    const double TrailHalf = 15.0;

    /// <summary>
    /// The place asked for on the plan of ridges, valleys and rivers: the plan is bent a little (large and small waves), so
    /// that nothing in it is straight. Elsewhere the place itself.
    /// </summary>
    void Bent(double x, double z, out D wx, out D wz)
    {
        wx = new D(x, 1, 0);
        wz = new D(z, 0, 1);
        if (Map != MapType.MountainValleys) return;
        double size = Math.Min(Width, Depth), slow = 1.5 / size, far = size * 0.07;
        wx = wx + Fbm(_warpX, x, z, slow, 1, 23.3, 5.1) * far + Fbm(_warpX, x, z, 0.00095, 2, 3.3, 5.1) * 230.0 + Fbm(_warpX, x, z, 0.0058, 2, 13.3, 5.1) * 34.0;
        wz = wz + Fbm(_warpZ, x, z, slow, 1, 23.3, 5.1) * far + Fbm(_warpZ, x, z, 0.00095, 2, 3.3, 5.1) * 230.0 + Fbm(_warpZ, x, z, 0.0058, 2, 13.3, 5.1) * 34.0;
    }

    /// <summary>The ground with ridges, plateaus and trails on it.</summary>
    D Bands(D ground, D coast, double x, double z, ref double pass)
    {
        var best = ground;
        var ridge = default(D);
        Bent(x, z, out var wx, out var wz);
        foreach (ref readonly var s in _bands.At(wx.V, wz.V))
        {
            double d = s.Distance(wx.V, wz.V, out double rx, out double rz, out double t), k = d > 1e-6 ? 1.0 / d : 0.0;
            double c = s.C0 + (s.C1 - s.C0) * t, top = s.B0 + (s.B1 - s.B0) * t;
            bool trail = c < 0;
            c = Math.Abs(c);
            if (d >= top + c) continue;
            double a = s.A0 + (s.A1 - s.A0) * t;
            // The slope along the line matters on trails (they climb).
            double along = t > 0 && t < 1 ? (s.A1 - s.A0) * s.Inv : 0;
            var h = (1.0 - D.Smooth(top, top + c, new D(d, (rx * wx.X + rz * wz.X) * k, (rx * wx.Z + rz * wz.Z) * k)))
                * new D(a, along * (s.DX * wx.X + s.DZ * wz.X), along * (s.DX * wx.Z + s.DZ * wz.Z));
            if (trail) pass = Math.Max(pass, 1.0 - SmoothStep(TrailHalf * 0.8, TrailHalf * 1.5, d));
            if (top <= 0)
            {
                if (h.V > ridge.V) ridge = h;
            }
            else if (h.V > best.V) best = h;
        }
        if (ridge.V > 0)
        {
            double r = _ridge.RidgedD(x * 0.0016, z * 0.0016, 4, out double ux, out double uz);
            var peaks = ground * 0.6 + ridge * (new D(r, ux * 0.0016, uz * 0.0016) * 0.7 + 0.62);
            if (peaks.V > best.V) best = peaks;
        }
        return ground + (best - ground) * coast;
    }

    void BuildValleys()
    {
        double min = Math.Min(Width, Depth);
        double gap = Math.Clamp(min * 0.18, 1150.0, 1750.0) + Math.Clamp((min - 10000.0) * 0.04, 0.0, 650.0); // from ridge to ridge
        ulong h = SplitMix64.Hash(Seed, 5, 6, 4200);
        double angle = SplitMix64.Unit(h, 0) * Math.PI, shift = SplitMix64.Unit(h, 1);
        double ux = Math.Cos(angle), uz = Math.Sin(angle), far = Math.Sqrt((double)Width * Width + (double)Depth * Depth) * 0.5;
        // Across position of ridge (whole k) or valley (k + 0.5): neighbours wind together and never meet.
        double Across(double k, double u) =>
            (k + shift - 0.5 + 1.05 * _chain.Fbm(u / (gap * 3.6), k * 0.25, 2) + 0.16 * _chain.Noise(u / (gap * 1.1) + 91, k * 0.6)) * gap;
        (double X, double Z) At(double u, double v) => (ux * u - uz * v, uz * u + ux * v);
        bool Inside(double x, double z, double margin) => x > MinX + margin && x < MaxX - margin && z > MinZ + margin && z < MaxZ - margin;

        var bands = new List<List<LineField.Point>>();
        var rivers = new List<List<LineField.Point>>();
        int count = (int)Math.Ceiling(far / gap) + 1;
        const double step = 90;
        double saddleStep = Math.Max(1300.0, gap * 0.95);
        for (int k = -count; k <= count; k++)
        {
            double SaddleAt(int i) => (i + 0.5 + (SplitMix64.Unit(SplitMix64.Hash(Seed, k, i, 4201), 0) - 0.5) * 0.55) * saddleStep;
            // How deep the saddle is cut: every second or third one is only a notch high in the ridge.
            bool Open(int i) => (i + k) % 2 == 0 || SplitMix64.Unit(SplitMix64.Hash(Seed, k, i, 4201), 1) < 0.35;
            double Height(double u)
            {
                int i = (int)Math.Floor(u / saddleStep);
                double full = 120.0 + 85.0 * _chain.Noise(u / 1300.0 + 17, k * 3.3), a = full;
                for (int q = i - 1; q <= i + 1; q++)
                {
                    double low = Open(q) ? 16.0 : full * 0.62;
                    a = Math.Min(a, low + (full - low) * SmoothStep(55, 300, Math.Abs(u - SaddleAt(q))));
                }
                return a;
            }
            var ridge = new List<LineField.Point>();
            void End()
            {
                if (ridge.Count > 1) bands.Add(ridge);
                ridge = new List<LineField.Point>();
            }
            for (double u = -far; u <= far; u += step)
            {
                double a = Height(u);
                var (x, z) = At(u, Across(k, u));
                if (!Inside(x, z, _ring * 0.4)) End();
                else ridge.Add(new LineField.Point(x, z, a, 0, 120 + a * 1.35));
            }
            End();

            for (int i = (int)(-far / saddleStep) - 1; i <= far / saddleStep; i++)
            {
                // The trail over the saddle, from one valley to the other.
                double s = SaddleAt(i);
                var trail = new List<LineField.Point>();
                for (int q = -6; q <= 6; q++)
                {
                    double v = Across(k, s) + q * gap * 0.07;
                    var (x, z) = At(s + 40 * Math.Sin(q * 1.1 + k), v);
                    trail.Add(new LineField.Point(x, z, 5 + 15 * (1 - Math.Abs(q) / 6.0), TrailHalf, -40));
                }
                if (Open(i) && trail.TrueForAll(p => Inside(p.X, p.Z, _ring))) bands.Add(trail);

                // The high plateau between this saddle and the next one, on one side of the ridge.
                ulong r = SplitMix64.Hash(Seed, k, i, 4202);
                if (SplitMix64.Unit(r, 0) > 0.8) continue;
                double side = (r & 1) == 0 ? 1 : -1, mid = (s + SaddleAt(i + 1)) * 0.5, half = (SaddleAt(i + 1) - s) * 0.5 - 240;
                if (half < 90) continue;
                half = Math.Min(half, 170 + 190 * SplitMix64.Unit(r, 3));
                int level = 4 + (int)(SplitMix64.Unit(r, 1) * 3.99); // 31, 38, 45 or 56 m
                double top = LevelHeight(level) + (LevelHeight(level + 1) - LevelHeight(level)) * 0.5; // the middle of a step: flat
                double wide = gap * (0.075 + 0.025 * SplitMix64.Unit(r, 2)), off = gap * 0.15;
                var plateau = new List<LineField.Point>();
                for (int q = -3; q <= 3; q++)
                {
                    double u = mid + half * q / 3.0;
                    var (x, z) = At(u, Across(k, u) + side * off);
                    plateau.Add(new LineField.Point(x, z, top, wide * (1 + 0.45 * _patch.Noise(u / 140.0, k * 3.9)), 42));
                }
                if (!plateau.TrueForAll(p => Inside(p.X, p.Z, _ring * 1.3))) continue;
                bands.Add(plateau);
                // Its trail: from the outer edge down into the valley, slanting along the plateau.
                double turn = (r & 2) == 0 ? 1 : -1, run = top * 6.5;
                var ramp = new List<LineField.Point>();
                for (int q = 0; q <= 6; q++)
                {
                    double t = q / 6.0, u = mid + turn * (half * 0.5 + run * 0.80 * t);
                    var (x, z) = At(u, Across(k, u) + side * (off + wide * 0.8 + run * 0.52 * t));
                    ramp.Add(new LineField.Point(x, z, top + (4 - top) * t, TrailHalf, -30));
                }
                bands.Add(ramp);
            }

            // The river of the valley beside this ridge: from its highest point in the middle of the world to both ends.
            double spring = (SplitMix64.Unit(SplitMix64.Hash(Seed, k, 0, 4203), 0) - 0.5) * far * 0.7;
            for (int dir = -1; dir <= 1; dir += 2)
            {
                var line = new List<LineField.Point>();
                double ford = 0;
                int lake = 0;
                for (double run = 30; run < far * 2; run += 30)
                {
                    double u = spring + dir * run;
                    var (x, z) = At(u, Across(k + 0.5, u) + gap * 0.09 * _patch.Noise(u / 330.0, k * 5.7));
                    if (!Inside(x, z, _ring * 0.3)) break;
                    double a = Math.Min(2.5 + run / 420.0, 14.0), depth = RiverDepth(a);
                    if (lake == 0 && SplitMix64.Unit(SplitMix64.Hash(Seed, k, (long)run * dir, 4204), 0) < 0.009) lake = 15;
                    ford += 30;
                    if (lake > 0)
                    {
                        a += 62 * Math.Sin(Math.PI * lake / 16.0); // a lake on its way
                        depth = Math.Max(depth, 2.2);
                        lake--;
                    }
                    else if (a > BrookHalf && ford >= 240)
                    {
                        if (ford >= 270) ford = 0; // two points in a row
                        depth = WadeBed;
                    }
                    line.Add(new LineField.Point(x, z, a, depth));
                }
                if (line.Count > 2) rivers.Add(line);
            }
        }
        _bands = LineField.Build(bands, p => p.B + Math.Abs(p.C), MinX, MinZ, Width, Depth);
        BuildRivers(rivers);
    }
}
