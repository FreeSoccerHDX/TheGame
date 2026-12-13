using System;

namespace ModularSandbox.Game;

/// <summary>0.40: the special attacks of a cave boss (BossSlamEvent.Kind).</summary>
public enum BossAttack
{
    /// <summary>Both arms slam the ground: a circle around the boss.</summary>
    Slam = 0,
    /// <summary>A wide swing of the club: a sector in front of the boss.</summary>
    Sweep = 1,
}

/// <summary>
/// 0.40 (playtest): what every special attack of the boss hits and how the player reads it. The same
/// <see cref="InArea"/> decides the damage (GameAuthority.Caves.cs) and describes the drawn warning (BossTelegraph.cs):
/// a hero is hit exactly when his feet stand inside the drawn area at the impact. Godot-free.
/// </summary>
public static class BossAttackRules
{
    /// <summary>The boss stands still this long after an attack landed before he strikes again (s): the chance to hit back.</summary>
    public const double Recover = 0.7;

    public static BossAttack KindOf(int kind) => kind == (int)BossAttack.Sweep ? BossAttack.Sweep : BossAttack.Slam;

    /// <summary>
    /// True when (px, pz) lies in the hit area of an attack at (x, z): within <paramref name="radius"/> and, for less than
    /// 360 degrees, within half of <paramref name="arc"/> on either side of <paramref name="facing"/> (0 = towards -Z).
    /// </summary>
    public static bool InArea(double x, double z, double facing, double radius, double arc, double px, double pz)
    {
        double dx = px - x, dz = pz - z, d = Math.Sqrt(dx * dx + dz * dz);
        if (d > radius) return false;
        if (arc >= 360 || d < 1e-6) return true;
        double a = Math.Atan2(-dx, -dz) - facing;
        a = Math.Atan2(Math.Sin(a), Math.Cos(a));
        return Math.Abs(a) <= arc * Math.PI / 360.0;
    }

    /// <summary>The attack's name on the HUD.</summary>
    public static string Name(BossAttack a) => a == BossAttack.Sweep ? "Keulenschwung" : "Bodenstampfer";

    /// <summary>What to do about it.</summary>
    public static string Hint(BossAttack a) => a == BossAttack.Sweep ? "weich zur Seite oder hinter ihn aus!" : "lauf aus dem Kreis!";

    /// <summary>"Bodenstampfer – lauf aus dem Kreis!".</summary>
    public static string Label(BossAttack a) => $"{Name(a)} – {Hint(a)}";
}
