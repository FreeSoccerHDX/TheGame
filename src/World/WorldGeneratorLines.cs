using System;
using System.Collections.Generic;

namespace Gnomeworks.World;

/// <summary>
/// Lines on the map with a reach (rivers, mountain ridges, trails, land bridges): a grid of buckets finds the few
/// segments near a point. Three values per point of a line are interpolated along it. Immutable after <see cref="Build"/>.
/// </summary>
sealed class LineField
{
    /// <summary>A point of a line; the meaning of A, B and C depends on the field.</summary>
    public readonly record struct Point(double X, double Z, double A, double B = 0, double C = 0);

    /// <summary>One segment: start, direction (not normalised), 1 / length², values at both ends and the line it belongs to.</summary>
    public readonly record struct Segment(double X, double Z, double DX, double DZ, double Inv, double A0, double A1, double B0, double B1, double C0, double C1, int Line)
    {
        /// <summary>Distance from (x, z), the vector from the nearest point and the place along the segment (0..1).</summary>
        public double Distance(double x, double z, out double rx, out double rz, out double t)
        {
            double px = x - X, pz = z - Z;
            t = Math.Clamp((px * DX + pz * DZ) * Inv, 0.0, 1.0);
            rx = px - DX * t;
            rz = pz - DZ * t;
            return Math.Sqrt(rx * rx + rz * rz);
        }
    }

    const double Cell = 128;
    readonly double _x0, _z0;
    readonly int _nx, _nz;
    readonly int[] _start;
    readonly Segment[] _items;

    LineField(double x0, double z0, int nx, int nz, int[] start, Segment[] items) => (_x0, _z0, _nx, _nz, _start, _items) = (x0, z0, nx, nz, start, items);

    /// <summary>The segments whose reach may touch (x, z); those of one line follow each other.</summary>
    public ReadOnlySpan<Segment> At(double x, double z)
    {
        int i = (int)Math.Floor((x - _x0) / Cell), j = (int)Math.Floor((z - _z0) / Cell);
        if (i < 0 || j < 0 || i >= _nx || j >= _nz) return default;
        int k = j * _nx + i;
        return _items.AsSpan(_start[k], _start[k + 1] - _start[k]);
    }

    /// <param name="reach">How far (m) from the line a segment with these values at its ends acts.</param>
    public static LineField Build(List<List<Point>> lines, Func<Point, double> reach, double x0, double z0, double width, double depth)
    {
        int nx = (int)Math.Ceiling(width / Cell), nz = (int)Math.Ceiling(depth / Cell);
        var found = new List<(int Cell, Segment Seg)>();
        for (int l = 0; l < lines.Count; l++)
            for (int p = 0; p + 1 < lines[l].Count; p++)
            {
                Point a = lines[l][p], b = lines[l][p + 1];
                double dx = b.X - a.X, dz = b.Z - a.Z, len2 = dx * dx + dz * dz;
                if (len2 < 1e-6) continue;
                var s = new Segment(a.X, a.Z, dx, dz, 1.0 / len2, a.A, b.A, a.B, b.B, a.C, b.C, l);
                double r = Math.Max(reach(a), reach(b)), far = r + Cell * 0.7072;
                int i0 = Math.Max(0, (int)Math.Floor((Math.Min(a.X, b.X) - r - x0) / Cell)), i1 = Math.Min(nx - 1, (int)Math.Floor((Math.Max(a.X, b.X) + r - x0) / Cell));
                int j0 = Math.Max(0, (int)Math.Floor((Math.Min(a.Z, b.Z) - r - z0) / Cell)), j1 = Math.Min(nz - 1, (int)Math.Floor((Math.Max(a.Z, b.Z) + r - z0) / Cell));
                for (int j = j0; j <= j1; j++)
                    for (int i = i0; i <= i1; i++)
                        if (s.Distance(x0 + (i + 0.5) * Cell, z0 + (j + 0.5) * Cell, out _, out _, out _) <= far) found.Add((j * nx + i, s));
            }
        var start = new int[nx * nz + 1];
        foreach (var f in found) start[f.Cell + 1]++;
        for (int k = 0; k < nx * nz; k++) start[k + 1] += start[k];
        var at = new int[nx * nz];
        Array.Copy(start, at, at.Length);
        var items = new Segment[found.Count];
        foreach (var f in found) items[at[f.Cell]++] = f.Seg;
        return new LineField(x0, z0, nx, nz, start, items);
    }
}
