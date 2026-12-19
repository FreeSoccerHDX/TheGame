using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

// 0.46 late military (Godot-free rules; the server part is GameAuthority.LateMilitary46.cs, the numbers are in
// data/buildings.json "defense", data/troops.json, data/enemies.json and data/ages.json).
//
// Kanonenturm ("shot": "cannon"): manned by archers like every tower, slow. The ball lands where the target will be and
// hurts every enemy around the spot: the full damage in the middle, "splash" at the rest. Siege engines get no armour.
// Teslaturm ("shot": "tesla"): nobody inside, needs power (PowerNeedRules). The flash hits at once and jumps to "jumps"
// more enemies within "jumpRange" of the last one, each time weaker ("jumpShare"). Armour does not help against it.
// Flying units ("flying": true in troops.json and enemies.json): straight over walls, water and houses. Blades and
// engines do not reach them, everything that shoots does (CanHit); no wall stops a shot from or at them.

/// <summary>Towers that do not shoot arrows (DefenseDef.Shot).</summary>
public static class LateTowerRules
{
    public const string CannonTower = "building.cannon_tower", TeslaTower = "building.tesla_tower";
    public const string ShotCannon = "cannon", ShotTesla = "tesla";
    public const string TechCannon = "tech.cannon_tower", TechTesla = "tech.tesla_tower", TechDrone = "tech.combat_drone";

    public static bool IsCannon(BuildingDef def) => def?.Defense?.Shot == ShotCannon;
    public static bool IsTesla(BuildingDef def) => def?.Defense?.Shot == ShotTesla;

    /// <summary>A cannon or Tesla tower: no levels.</summary>
    public static bool IsLate(BuildingDef def) => IsCannon(def) || IsTesla(def);

    /// <summary>Shoots without a crew (while it has its power).</summary>
    public static bool Crewless(BuildingDef def) => IsTesla(def);

    /// <summary>Speed of a ball over the ground (m/s) and the limits of its flight (s).</summary>
    public const double BallSpeed = 24, MinFlight = 0.35, MaxFlight = 1.8;

    /// <summary>Flight of a ball (the authority's damage and the clients' ball use the same).</summary>
    public static double FlightSeconds(double distance) => Math.Clamp(Math.Max(0, distance) / BallSpeed, MinFlight, MaxFlight);

    /// <summary>Within this distance of the landing point a body (its edge) takes the full damage (m).</summary>
    public const double DirectRadius = 0.5;

    /// <summary>Damage of a ball to a body whose centre is <paramref name="distance"/> m from where it lands (0 = out of the blast).</summary>
    public static float BallDamage(DefenseDef d, float damage, double distance, double bodyRadius)
    {
        if (d == null) return 0f;
        double edge = distance - Math.Max(0, bodyRadius);
        if (edge <= DirectRadius) return damage;
        return edge <= d.SplashRadius ? damage * Math.Clamp(d.Splash, 0f, 1f) : 0f;
    }

    /// <summary>Damage of the flash at its n-th target (0 = the first).</summary>
    public static float FlashDamage(DefenseDef d, float damage, int n) => d == null ? 0f : damage * MathF.Pow(Math.Clamp(d.JumpShare, 0f, 1f), Math.Max(0, n));

    /// <summary>
    /// What the flash hits: the nearest enemy within <paramref name="range"/>, then each time the nearest one not hit yet
    /// within JumpRange of the last, at most Jumps times. Empty = nobody in range.
    /// </summary>
    public static List<Unit> Chain(DefenseDef d, double x, double z, double range, IReadOnlyList<Unit> foes)
    {
        var hit = new List<Unit>();
        if (d == null || foes == null) return hit;
        double reach = range;
        for (int n = 0; n <= Math.Max(0, d.Jumps); n++)
        {
            Unit best = null;
            double bestD = reach * reach;
            foreach (var u in foes)
            {
                if (u == null || hit.Contains(u)) continue;
                double dx = u.X - x, dz = u.Z - z, dd = dx * dx + dz * dz;
                if (dd > bestD) continue;
                (best, bestD) = (u, dd);
            }
            if (best == null) break;
            hit.Add(best);
            (x, z, reach) = (best.X, best.Z, d.JumpRange);
        }
        return hit;
    }

    /// <summary>The cannon aims at the enemy with the most others in the blast, the nearest of them; null = nobody between MinRange and range.</summary>
    public static Unit CannonTarget(DefenseDef d, double x, double z, double range, IReadOnlyList<Unit> foes)
    {
        if (d == null || foes == null) return null;
        var near = new List<(Unit U, double D)>();
        double reach = range + d.SplashRadius;
        foreach (var u in foes)
        {
            if (u == null) continue;
            double dx = u.X - x, dz = u.Z - z, dd = dx * dx + dz * dz;
            if (dd <= reach * reach) near.Add((u, Math.Sqrt(dd)));
        }
        Unit best = null;
        int most = 0;
        double bestD = double.MaxValue, r2 = d.SplashRadius * d.SplashRadius;
        foreach (var (u, dist) in near)
        {
            if (dist > range || dist < d.MinRange) continue;
            int n = 0;
            foreach (var (o, _) in near)
                if ((o.X - u.X) * (o.X - u.X) + (o.Z - u.Z) * (o.Z - u.Z) <= r2) n++;
            if (n < most || n == most && dist >= bestD) continue;
            (best, most, bestD) = (u, n, dist);
        }
        return best;
    }

    /// <summary>The line of the tower window about its shots.</summary>
    public static string ShotText(DefenseDef d, double range, double damage) => d?.Shot switch
    {
        ShotCannon => $"Reichweite {d.MinRange:0} bis {range:0} m · {damage:0} Schaden je Kugel, {damage * d.Splash:0} im Umkreis von {d.SplashRadius:0.#} m · eine Kugel je {d.Seconds:0.#} s und Schütze",
        ShotTesla => $"Reichweite {range:0} m · {damage:0} Schaden, springt auf {d.Jumps} weitere Gegner · ein Blitz je {d.Seconds:0.#} s",
        _ => "",
    };
}

/// <summary>Flying units.</summary>
public static class FlightRules
{
    public const string Drone = "troop.combat_drone", BanditDrone = "bandit_drone";

    /// <summary>Height of a drone over the ground or the roof below it (m; only for the eye).</summary>
    public const float Hover = 3.2f;

    public const string TextOutOfReach = "Fliegende Gegner erreichen nur Schützen und Türme";

    public static bool Flies(string kind) => MilitaryRules.Get(kind)?.Flying == true || EnemyDatabase.Get(kind)?.Flying == true;
    public static bool Flies(Unit u) => u != null && Flies(u.Kind);

    /// <summary>One of the two flies: no wall between them stops a shot.</summary>
    public static bool Over(Unit a, Unit b) => Flies(a) || Flies(b);

    /// <summary>Can this unit hurt that one at all? Only shooters (not the Katapult) reach a flying one.</summary>
    public static bool CanHit(Unit attacker, Unit target) => !Flies(target) || Shoots(attacker);

    public static bool Shoots(Unit u) =>
        u != null && (MilitaryRules.Get(u.Kind) is { } t ? t.Ranged && !t.Siege : EnemyDatabase.Get(u.Kind) is { Range: > 0, Siege: false });
}
