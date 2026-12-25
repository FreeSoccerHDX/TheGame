namespace Gnomeworks.Game;

/// <summary>0.51: which sound a hit on a unit and its end make, by its kind (data/enemies.json, data/troops.json) and not by whose it is.</summary>
public static class CombatSounds
{
    /// <summary>Sound id of a hit, "" = the usual one (a gnome).</summary>
    public static string Hit(Unit u) => u == null ? "" : EnemyDatabase.Get(u.Kind)?.HitSound ?? MilitaryRules.Get(u.Kind)?.HitSound ?? "";

    /// <summary>Sound id of its end, "" = the usual one.</summary>
    public static string Death(Unit u) => u == null ? "" : EnemyDatabase.Get(u.Kind)?.DeathSound ?? MilitaryRules.Get(u.Kind)?.DeathSound ?? "";
}
