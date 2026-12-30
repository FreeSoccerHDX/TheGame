using System;

namespace Gnomeworks.Game;

// 0.49 the hero's dodge roll: numbers shared by the authority (GameAuthority.Dodge49.cs: cooldown, protection) and the
// figure (PlayerDodge49.cs: way and pose). The roll goes through the ordinary movement of the hero, so walls, trees,
// cliffs and the plausibility check of the server hold for it like for walking.
public static class DodgeRules
{
    /// <summary>Input action of the roll and of the village alarm (InputSetup).</summary>
    public const string Action = "dodge", AlarmAction = "village_alarm";
    /// <summary>World seconds between two rolls.</summary>
    public const double Cooldown = 2.0;
    /// <summary>World seconds after the start in which no hit counts.</summary>
    public const double SafeSeconds = 0.4;
    /// <summary>Length of the roll in seconds and metres (on open ground).</summary>
    public const float Seconds = 0.45f, Distance = 3.4f;

    public const string TextDodged = "Ausgewichen";

    /// <summary>Speed (m/s) at time t of the roll: fast at first, running out; together <see cref="Distance"/>.</summary>
    public static float SpeedAt(float t)
    {
        if (t < 0f || t >= Seconds) return 0f;
        return Distance / Seconds * (1.3f - 0.6f * t / Seconds);
    }

    /// <summary>A usable direction (length 1), or null.</summary>
    public static (double X, double Z)? Direction(double dx, double dz)
    {
        double d = Math.Sqrt(dx * dx + dz * dz);
        return double.IsFinite(d) && d > 1e-3 ? (dx / d, dz / d) : null;
    }
}

/// <summary>0.49: when the standing hero fights back (PlayerDefend49.cs) and which enemies count.</summary>
public static class DefendRules
{
    /// <summary>He was hit: he turns on the attacker up to this far away, else on the nearest enemy within <see cref="NextRadius"/>.</summary>
    public const double AttackerRadius = 14, NextRadius = 6;
    /// <summary>He strays at most this far from where he stood when he began to defend himself.</summary>
    public const double Leash = 14;
    /// <summary>Seconds without a movement key before he counts as standing.</summary>
    public const double StandSeconds = 0.6;

    /// <summary>The enemy at (x, z) draws him too far from the spot (ax, az).</summary>
    public static bool Strays(double ax, double az, double x, double z) => (x - ax) * (x - ax) + (z - az) * (z - az) > Leash * Leash;

    /// <summary>May he go for an enemy at (x, z) from (hx, hz), defending the spot (ax, az)?</summary>
    public static bool Within(double hx, double hz, double ax, double az, double x, double z, double radius) =>
        (x - hx) * (x - hx) + (z - hz) * (z - hz) <= radius * radius && !Strays(ax, az, x, z);
}

/// <summary>0.49: when an enemy turns on somebody else or gives up on a target it cannot catch (GameAuthority.Targets49.cs).</summary>
public static class TargetRules49
{
    /// <summary>Seconds without reaching its target before an enemy turns on somebody who hits it from close by.</summary>
    public const double SwitchSeconds = 2;
    /// <summary>Seconds a raider runs after somebody it does not reach, and how long it leaves him alone afterwards.</summary>
    public const double ChaseSeconds = 7, IgnoreSeconds = 12;
    /// <summary>0.52.1: whoever hits an enemy comes first: it turns on him at once, unless its target has hit it itself within this many seconds.</summary>
    public const double FightsBackSeconds = 4;
    /// <summary>0.52.1: hit within the last so many seconds it follows the attacker this much farther from home (m).</summary>
    public const double AngrySeconds = 8, AngryLeash = 20;
    /// <summary>How far a blow of the hero pushes a light enemy back (m); trolls, rams and ironclads stand firm.</summary>
    public const double PushBack = 0.35;
    public static bool Light(EnemyKindDef kind) => !kind.Siege && kind.Radius <= 0.5f && kind.Health <= 100;
    /// <summary>"From close by": within its own reach plus this (m).</summary>
    public const double CloseSlack = 1.2;
    /// <summary>Enemies of the same kind this near count as attacking together in the warning.</summary>
    public const double PackRadius = 22;
}
