using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

/// <summary>
/// 0.40: where the hero stands while something is built: always beside the footprint, never in it. A click that places a
/// building on the spot he stands on lets him walk out first (World/PlayerStepAside.cs, MainStepAside.cs, MainConstruction.cs).
/// Godot-free.
/// </summary>
public static class StandRules
{
    /// <summary>Radius of a hero (as PlayerCharacter.Radius and GameAuthority.PlayerRadius).</summary>
    public const double HeroRadius = 0.3;
    /// <summary>He stands this far from the edge: clear of it also on a server that is a few packets behind, and well inside the working reach.</summary>
    public const double Stand = 0.75;
    /// <summary>From here on (m from the edge) he counts as out of the way; the rest of the walk to <see cref="Stand"/> covers the latency.</summary>
    public const double Clear = 0.65;

    /// <summary>True if a hero at (x, z) stands in the footprint or touches it.</summary>
    public static bool InWay(Footprint f, double x, double z) => f.DistanceTo(x, z) < HeroRadius + 0.02;

    /// <summary>
    /// The spot beside all <paramref name="sites"/> closest to (x, z) that is free: candidates lie <see cref="Stand"/> in front
    /// of the edges, half a metre apart, and at the corners. Null = none.
    /// </summary>
    public static (double X, double Z)? Beside(IReadOnlyList<Footprint> sites, double x, double z, Func<double, double, bool> free)
    {
        var spots = new List<(double D, double X, double Z)>();
        void Add(double px, double pz)
        {
            foreach (var o in sites)
                if (o.DistanceTo(px, pz) < Stand - 1e-6) return;
            spots.Add(((px - x) * (px - x) + (pz - z) * (pz - z), px, pz));
        }
        foreach (var f in sites)
        {
            if (sites.Count > 1 && f.DistanceTo(x, z) > 12) continue; // the far end of a long wall line
            double cx = Math.Clamp(x, f.X0, f.X1), cz = Math.Clamp(z, f.Z0, f.Z1);
            Add(f.X0 - Stand, cz);
            Add(f.X1 + Stand, cz);
            Add(cx, f.Z0 - Stand);
            Add(cx, f.Z1 + Stand);
            for (double px = f.X0; px <= f.X1 + 1e-6; px += 0.5)
            {
                Add(px, f.Z0 - Stand);
                Add(px, f.Z1 + Stand);
            }
            for (double pz = f.Z0; pz <= f.Z1 + 1e-6; pz += 0.5)
            {
                Add(f.X0 - Stand, pz);
                Add(f.X1 + Stand, pz);
            }
        }
        spots.Sort((a, b) => a.D != b.D ? a.D.CompareTo(b.D) : a.X != b.X ? a.X.CompareTo(b.X) : a.Z.CompareTo(b.Z));
        foreach (var (_, px, pz) in spots)
            if (free == null || free(px, pz)) return (px, pz);
        return null;
    }
}

/// <summary>
/// 0.40: the hero's melee while both move. Godot-free. Before, the hero stopped for every swing; an enemy
/// running away was out of reach before the swing came down, the swing was dropped and the chase began again: no hit ever.
/// </summary>
public static class ChaseRules
{
    /// <summary>The hero's speed while he swings on the move (share of his walking or sprinting speed).</summary>
    public const float SwingSpeed = 0.95f;
    /// <summary>He runs this much faster while he closes in on an enemy: one as fast as he is is caught up with again after each swing.
    /// Enough for a wolf too (4.3 m/s against his 4.2); still below his sprint, so the authority's movement check has room.</summary>
    public const float CloseInSpeed = 1.25f;
    /// <summary>He follows the enemy during the swing once it is farther than this share of the reach.</summary>
    public const double FollowFrom = 0.75;
    /// <summary>The swing still counts as a hit if the enemy got this far (m) out of the reach since it began (seen by the attacker).</summary>
    public const double HitTolerance = 0.6;
    /// <summary>Only an enemy that got this far (m) beyond the reach before the hit makes him drop the swing (a jump, a portal).</summary>
    public const double DropBeyond = 2.5;
    /// <summary>The authority allows this much more (m) for a walking target: the attacker sees it where it was a moment ago.</summary>
    public const double MovingLead = 0.8;

    /// <summary>True if a swing that began in reach still hits at distance <paramref name="d"/>.</summary>
    public static bool Hits(double d, double reach) => d <= reach + HitTolerance;
}
