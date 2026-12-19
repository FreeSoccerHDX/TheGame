using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.45 military of the iron and knight ages (Godot-free rules; the server part is GameAuthority.Siege45.cs, the numbers are
// in data/troops.json and data/buildings.json).
//
// Katapult: a siege engine with a range. It throws a stone in a high arc at buildings of a clan at war, at bandit camps and
// settlements at war, and (weakly) at enemies in front of it. The stone hurts when it lands: the aimed building, and
// SplashDamage to every enemy within SplashRadius of the spot - whoever walked on is missed (it is not aimed ahead). It
// cannot hit closer than MinRange. A wall or gate in the way: one of an enemy is hit instead of what stands behind it,
// any other one stops the shot.
//
// Burg: a tower with many places for archers that trains knights; BuildingDef.MaxPerClan limits it to one per clan.

/// <summary>Rules of the stones of a Katapult.</summary>
public static class CatapultRules
{
    /// <summary>Speed of a stone over the ground (m/s) and the limits of its flight (s).</summary>
    public const double StoneSpeed = 17, MinFlight = 0.7, MaxFlight = 2.6;
    /// <summary>Seconds from the start of the throw until the stone leaves the arm.</summary>
    public const float WindupSeconds = 0.9f;
    /// <summary>A catapult that is too close backs off to this much more than its minimum range (m).</summary>
    public const double BackOffExtra = 2;
    /// <summary>The stone aims this far inside the nearest edge of a building (m).</summary>
    public const double AimInside = 0.7;

    public const string TextBlocked = "Eine Mauer ist im Weg – das Katapult wirft nicht darüber";
    public const string TextNoSpot = "Das Katapult findet keinen Platz, von dem es das Ziel trifft";

    /// <summary>Spots round the target a catapult tries before it gives up.</summary>
    public const int SpotTries = 7;

    /// <summary>A siege engine that throws (a Rammbock has no range).</summary>
    public static bool IsCatapult(TroopDef def) => def is { Siege: true, Ranged: true };
    public static bool IsCatapult(Unit u) => IsCatapult(MilitaryRules.Get(u?.Kind));

    /// <summary>Flight time of a stone (the authority's damage and the clients' stone use the same).</summary>
    public static double FlightSeconds(double distance) => Math.Clamp(Math.Max(0, distance) / StoneSpeed, MinFlight, MaxFlight);

    /// <summary>Height of the top of the arc above the straight line (m).</summary>
    public static double ArcHeight(double distance) => 2.5 + Math.Max(0, distance) * 0.22;

    /// <summary>May it throw at something this far away?</summary>
    public static bool InRange(TroopDef def, double distance, double rangeFactor = 1) =>
        def != null && distance >= def.MinRange && distance <= def.Range * rangeFactor;

    /// <summary>Where the stone for a building lands: a little inside the edge nearest to the catapult.</summary>
    public static (double X, double Z) AimAt(Footprint f, double x, double z)
    {
        double ix = Math.Min(AimInside, f.W * 0.5), iz = Math.Min(AimInside, f.D * 0.5);
        return (Math.Clamp(x, f.X0 + ix, f.X1 - ix), Math.Clamp(z, f.Z0 + iz, f.Z1 - iz));
    }

    /// <summary>The spot <paramref name="distance"/> m away from (tx, tz) on the side of (x, z).</summary>
    public static (double X, double Z) SpotAt(double tx, double tz, double x, double z, double distance)
    {
        double dx = x - tx, dz = z - tz, d = Math.Sqrt(dx * dx + dz * dz);
        if (d < 1e-3) (dx, dz, d) = (0, 1, 1);
        return (tx + dx / d * distance, tz + dz / d * distance);
    }

    /// <summary>The n-th spot it tries: straight at the target, then further and further to both sides.</summary>
    public static (double X, double Z) SpotAround(double tx, double tz, double x, double z, double distance, int n)
    {
        double turn = (n + 1) / 2 * (Math.PI / 6) * (n % 2 == 0 ? 1 : -1), c = Math.Cos(turn), s = Math.Sin(turn);
        var (px, pz) = SpotAt(0, 0, x - tx, z - tz, distance);
        return (tx + px * c - pz * s, tz + px * s + pz * c);
    }

    /// <summary>Does the stone that lands at (ax, az) hurt a body of this radius at (x, z)?</summary>
    public static bool InSplash(TroopDef def, double ax, double az, double x, double z, double bodyRadius)
    {
        if (def == null || def.SplashRadius <= 0) return false;
        double dx = x - ax, dz = z - az, r = def.SplashRadius + Math.Max(0, bodyRadius);
        return dx * dx + dz * dz <= r * r;
    }
}

/// <summary>The Burg and the limit of buildings per clan.</summary>
public static class CastleRules
{
    public const string Castle = "building.castle";

    public static bool IsCastle(BuildingDef def) => def?.Id == Castle;

    /// <summary>Why a clan may not place one more of this type (BuildingDef.MaxPerClan; construction sites count), or null.</summary>
    public static string LimitProblem(BuildingDef def, int team, IEnumerable<Building> buildings)
    {
        if (def == null || def.MaxPerClan <= 0) return null;
        int have = (buildings ?? Enumerable.Empty<Building>()).Count(b => b.Def == def.Id && VillageRules.TeamOf(b) == team);
        if (have < def.MaxPerClan) return null;
        return def.MaxPerClan == 1 ? $"{def.Name}: jeder Clan kann nur eine haben" : $"{def.Name}: jeder Clan kann höchstens {def.MaxPerClan} haben";
    }
}
