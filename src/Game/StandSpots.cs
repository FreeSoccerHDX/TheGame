using System;

namespace Gnomeworks.Game;

/// <summary>Where a figure can be put down: dry ground it can walk on, not inside solid rock.</summary>
public static class StandSpots
{
    /// <summary>
    /// True if a figure can stand at (x, z): dry enough, not on a face steeper than the walking limit and not inside solid
    /// rock (<paramref name="solid"/>: a mine's rock fill, MineBodyRules; null = none).
    /// </summary>
    public static bool Standable(Func<double, double, float> ground, double x, double z, float water = 0f, Func<double, double, bool> solid = null)
    {
        if (solid?.Invoke(x, z) == true) return false;
        float h = ground(x, z);
        if (!(h > water + 0.2f)) return false;
        float gx = (ground(x + 0.5, z) - ground(x - 0.5, z)), gz = (ground(x, z + 0.5) - ground(x, z - 0.5));
        return Math.Sqrt(gx * gx + gz * gz) <= WalkRules.MaxGrade * 0.8;
    }

    /// <summary>
    /// The nearest standable spot to (x, z) (rings of 0.75 m up to <paramref name="maxRadius"/>), skipping candidates where
    /// <paramref name="blocked"/> says no (buildings); null if (x, z) is fine or nothing was found.
    /// </summary>
    public static (double X, double Z)? Safe(Func<double, double, float> ground, double x, double z, Func<double, double, bool> blocked = null,
        double maxRadius = 30, float water = 0f, Func<double, double, bool> solid = null) =>
        Standable(ground, x, z, water, solid) ? null : Nearest(ground, x, z, blocked, maxRadius, water, solid);

    /// <summary>Like <see cref="Safe"/>, but never (x, z) itself.</summary>
    public static (double X, double Z)? Nearest(Func<double, double, float> ground, double x, double z, Func<double, double, bool> blocked = null,
        double maxRadius = 30, float water = 0f, Func<double, double, bool> solid = null)
    {
        for (double r = 0.75; r <= maxRadius; r += 0.75)
        {
            int n = Math.Max(8, (int)(r * 8));
            for (int i = 0; i < n; i++)
            {
                double a = i * Math.Tau / n;
                double px = x + Math.Cos(a) * r, pz = z + Math.Sin(a) * r;
                if (Standable(ground, px, pz, water, solid) && blocked?.Invoke(px, pz) != true) return (px, pz);
            }
        }
        return null;
    }
}
