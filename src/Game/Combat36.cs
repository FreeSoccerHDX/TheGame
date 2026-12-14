using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

// 0.36 combat playtest (Godot-free rules; authority: GameAuthority.Projectiles.cs, GameAuthority.Respawn.cs, the views):
// - Projectiles (playtest: "arrows hurt before they hit"): an arrow of the hero's bow, an archer, a bandit archer or a
//   tower flies ProjectileRules.FlightSeconds and its damage lands when it arrives. It is aimed where the target will be
//   if it keeps walking (Lead); a target that turned away is no longer within HitRadius of that point and is missed.
//   The clients draw the arrow to the same aim point with the same flight time.
// - Line of sight (playtest: "archers shoot through walls"): a wall or gate between a ground shooter and its target
//   blocks the shot (LineOfSight.Crosses); towers shoot over walls.
// - Respawn (playtest: "I respawn inside the village among the bandits and die again"): RespawnRules picks a spot near
//   the town centre without enemies within SafeRadius, and the hero is protected for ProtectSeconds.
// - Rams (playtest: "the bandits' ram got stuck in the middle of the wall"): RamRules.PushOut moves a ram whose body
//   overlaps a wall to the nearest outside face, where it attacks.

/// <summary>0.36: flight time, aiming and hits of arrows (authority and views share them).</summary>
public static class ProjectileRules
{
    /// <summary>Speed of an arrow (m/s) and the shortest and longest flight (s).</summary>
    public const double Speed = 38, MinFlight = 0.15, MaxFlight = 0.7;
    /// <summary>An arrow hits a target whose body is within this distance (m) of the aim point when it arrives.</summary>
    public const double HitRadius = 0.55;
    /// <summary>Fastest target speed used for leading a shot (m/s); faster (teleports) is not led.</summary>
    public const double MaxLeadSpeed = 9;

    /// <summary>Seconds an arrow flies over <paramref name="distance"/> m (and <paramref name="drop"/> m down, towers).</summary>
    public static double FlightSeconds(double distance, double drop = 0)
    {
        double d = Math.Sqrt(distance * distance + drop * drop);
        return Math.Clamp(d / Speed, MinFlight, MaxFlight);
    }

    /// <summary>
    /// Where to aim from (fx, fz) at a target at (tx, tz) walking with (vx, vz) m/s: the point it reaches when the arrow
    /// arrives (two refinements of the flight time). Returns the aim point and the flight seconds.
    /// </summary>
    public static (double X, double Z, double Flight) Lead(double fx, double fz, double tx, double tz, double vx, double vz, double drop = 0)
    {
        double speed = Math.Sqrt(vx * vx + vz * vz);
        if (!double.IsFinite(speed) || speed > MaxLeadSpeed * 1.7) vx = vz = 0;
        else if (speed > MaxLeadSpeed) (vx, vz) = (vx / speed * MaxLeadSpeed, vz / speed * MaxLeadSpeed);
        double ax = tx, az = tz, t = FlightSeconds(Dist(fx, fz, tx, tz), drop);
        for (int i = 0; i < 2; i++)
        {
            ax = tx + vx * t;
            az = tz + vz * t;
            t = FlightSeconds(Dist(fx, fz, ax, az), drop);
        }
        return (ax, az, t);
    }

    /// <summary>True if a target of <paramref name="radius"/> standing at (x, z) is hit by an arrow arriving at (ax, az).</summary>
    public static bool Hits(double ax, double az, double x, double z, double radius) => Dist(ax, az, x, z) <= HitRadius + Math.Max(0, radius);

    static double Dist(double ax, double az, double bx, double bz)
    {
        double dx = ax - bx, dz = az - bz;
        return Math.Sqrt(dx * dx + dz * dz);
    }
}

/// <summary>0.36: walls and gates between a ground shooter and its target block the shot.</summary>
public static class LineOfSight
{
    /// <summary>A wall footprint is shrunk by this much (m) so that a line grazing its corner still passes.</summary>
    public const double Inset = 0.08;
    /// <summary>German notice when the hero's bow has no free line.</summary>
    public const string TextBlocked = "Eine Mauer ist im Weg – von hier aus triffst du nicht";

    /// <summary>True if a wall or gate blocks the shot (walls and gates of level 0 only; towers shoot over them).</summary>
    public static bool Blocks(BuildingDef def) => (DefenseRules.IsWall(def) || DefenseRules.IsGate(def));

    /// <summary>
    /// True if the segment from (ax, az) to (bx, bz) crosses the footprint. A shooter or target standing inside the
    /// footprint itself (an enemy at a gate, an archer in its opening) does not count as blocked by it.
    /// </summary>
    public static bool Crosses(Footprint f, double ax, double az, double bx, double bz)
    {
        double x0 = f.X0 + Inset, x1 = f.X1 - Inset, z0 = f.Z0 + Inset, z1 = f.Z1 - Inset;
        if (x0 >= x1 || z0 >= z1) return false;
        if (Inside(ax, az, x0, x1, z0, z1) || Inside(bx, bz, x0, x1, z0, z1)) return false;
        // Liang–Barsky clipping of the segment against the rectangle.
        double dx = bx - ax, dz = bz - az, t0 = 0, t1 = 1;
        if (!Clip(-dx, ax - x0, ref t0, ref t1) || !Clip(dx, x1 - ax, ref t0, ref t1)
            || !Clip(-dz, az - z0, ref t0, ref t1) || !Clip(dz, z1 - az, ref t0, ref t1)) return false;
        return t0 <= t1;
    }

    static bool Inside(double x, double z, double x0, double x1, double z0, double z1) => x > x0 && x < x1 && z > z0 && z < z1;

    static bool Clip(double p, double q, ref double t0, ref double t1)
    {
        if (Math.Abs(p) < 1e-12) return q >= 0;
        double r = q / p;
        if (p < 0)
        {
            if (r > t1) return false;
            if (r > t0) t0 = r;
        }
        else
        {
            if (r < t0) return false;
            if (r < t1) t1 = r;
        }
        return true;
    }
}

/// <summary>0.36: where a defeated hero stands again and how long he is protected.</summary>
public static class RespawnRules
{
    /// <summary>No enemy within this distance (m) of the spot.</summary>
    public const double SafeRadius = 30;
    /// <summary>
    /// 0.38: extra clearance when picking a spot: FreeSpot may move the spot up to ~4 m aside (trees, buildings) and the
    /// enemies keep moving, so a spot picked just beyond SafeRadius ended up at 29.9 m. Picked spots have SafeRadius + this.
    /// </summary>
    public const double PickMargin = 5;
    /// <summary>Seconds without damage after standing up (shown on the hero).</summary>
    public const double ProtectSeconds = 5;
    /// <summary>Rings of candidate spots around the town centre: distance beyond its footprint (m).</summary>
    public static readonly double[] Rings = { 1.6, 6, 12, 20, 30, 42, 56, 72 };
    /// <summary>Candidate spots per ring.</summary>
    public const int PerRing = 16;

    public const string TextSafeSpot = "Du stehst wieder auf – 5 Sekunden lang kann dich nichts verletzen";
    public const string TextUnsafe = "Du stehst wieder auf – überall sind Gegner in der Nähe! 5 Sekunden lang kann dich nichts verletzen";

    /// <summary>Candidate spots around a town centre footprint: first the old spot (south side), then ring by ring.</summary>
    public static IEnumerable<(double X, double Z)> Candidates(Footprint tc)
    {
        yield return (tc.CenterX, tc.Z1 + Rings[0]);
        double half = Math.Max(tc.W, tc.D) * 0.5;
        foreach (double r in Rings)
            for (int i = 0; i < PerRing; i++)
            {
                double a = Math.PI * 0.5 + i * Math.Tau / PerRing; // starts on the south side (+Z) like the old spot
                yield return (tc.CenterX + Math.Cos(a) * (half + r), tc.CenterZ + Math.Sin(a) * (half + r));
            }
    }

    /// <summary>
    /// Index of the first candidate without a threat within <see cref="SafeRadius"/> + <see cref="PickMargin"/>; if none is safe, the one farthest
    /// from every threat (-1 = no candidates). <paramref name="safe"/> says whether the spot is safe.
    /// </summary>
    public static int Pick(IReadOnlyList<(double X, double Z)> candidates, IReadOnlyList<(double X, double Z)> threats, out bool safe)
    {
        safe = false;
        if (candidates == null || candidates.Count == 0) return -1;
        if (threats == null || threats.Count == 0)
        {
            safe = true;
            return 0;
        }
        int best = 0;
        double bestD = -1, r2 = SafeRadius * SafeRadius, pick2 = (SafeRadius + PickMargin) * (SafeRadius + PickMargin);
        for (int i = 0; i < candidates.Count; i++)
        {
            double near = double.MaxValue;
            foreach (var t in threats)
            {
                double dx = t.X - candidates[i].X, dz = t.Z - candidates[i].Z;
                near = Math.Min(near, dx * dx + dz * dz);
            }
            if (near > pick2)
            {
                safe = true;
                return i;
            }
            if (near > bestD)
            {
                bestD = near;
                best = i;
            }
        }
        safe = bestD > r2; // 0.38: no spot with the margin, but the farthest is still beyond SafeRadius
        return best;
    }
}

/// <summary>0.36: rams never stand inside a wall.</summary>
public static class RamRules
{
    /// <summary>A ram stands this far (m) beyond its body radius from the face it rams.</summary>
    public const double StandGap = 0.15;

    /// <summary>True if a body of <paramref name="radius"/> at (x, z) overlaps the footprint by more than a little (its centre is inside or close).</summary>
    public static bool Stuck(Footprint f, double x, double z, double radius) => f.DistanceTo(x, z) < Math.Max(0.05, radius * 0.5);

    /// <summary>
    /// The point outside the footprint where a body of <paramref name="radius"/> at (x, z) gets out: beyond the nearest
    /// face, or (when <paramref name="hasSide"/>) beyond the face towards (sideX, sideZ) - the outside of a walled village.
    /// A face whose point is <paramref name="taken"/> (the next segment of the wall) is passed over for the next best one.
    /// </summary>
    public static (double X, double Z) PushOut(Footprint f, double x, double z, double radius, bool hasSide = false, double sideX = 0, double sideZ = 0,
        Func<double, double, bool> taken = null)
    {
        double gap = radius + StandGap;
        double cx = Math.Clamp(x, f.X0, f.X1), cz = Math.Clamp(z, f.Z0, f.Z1);
        double dx = (sideX - f.CenterX) * f.D, dz = (sideZ - f.CenterZ) * f.W;
        // Cost of each face: the way to it, or how little its outward normal points towards the side point.
        Span<(double X, double Z, double Cost)> faces = stackalloc (double, double, double)[]
        {
            (f.X0 - gap, cz, hasSide ? dx : cx - f.X0),
            (f.X1 + gap, cz, hasSide ? -dx : f.X1 - cx),
            (cx, f.Z0 - gap, hasSide ? dz : cz - f.Z0),
            (cx, f.Z1 + gap, hasSide ? -dz : f.Z1 - cz),
        };
        int best = -1, free = -1;
        for (int i = 0; i < faces.Length; i++)
        {
            if (best < 0 || faces[i].Cost < faces[best].Cost) best = i;
            if (taken != null && (free < 0 || faces[i].Cost < faces[free].Cost) && !taken(faces[i].X, faces[i].Z)) free = i;
        }
        if (free >= 0) best = free;
        return (faces[best].X, faces[best].Z);
    }
}

/// <summary>0.36 (playtest: "nowhere does it say how far a spear reaches"): the attack range of weapons as German text.</summary>
public static class WeaponReachText
{
    /// <summary>"Angriffsreichweite 2,5 m" (ranged: "Angriffsreichweite 14 m (Fernkampf)").</summary>
    public static string Of(float reach, bool ranged = false) =>
        $"Angriffsreichweite {reach.ToString(reach >= 10 ? "0" : "0.0#", System.Globalization.CultureInfo.GetCultureInfo("de-DE"))} m" + (ranged ? " (Fernkampf)" : "");

    /// <summary>The line for an item that fights (weapon or tool), or "" (no weapon).</summary>
    public static string OfItem(ItemDef def)
    {
        if (def == null) return "";
        var w = CombatRules.WeaponOf(def);
        if (w == null) return "";
        return Of(w.Value.Reach, GearRules.IsRanged(def));
    }
}
