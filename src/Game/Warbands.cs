namespace Gnomeworks.Game;

// Organised enemy troops. Every attacker of a raid is a unit of a bandit kind with Unit.Want = WarbandRules.Want and
// Unit.Source = world second the raid began (both saved): it raids for RaidSeconds, then walks back to its anchor (where it
// came from) and vanishes there. How many come is decided by the threat budget (Threat.cs), when by GameAuthority.Raids.cs.

/// <summary>Enemy kinds and marks of the raiding troops.</summary>
public static class WarbandRules
{
    public const string BanditWarrior = "bandit_warrior", BanditArcher = "bandit_archer", BanditRam = "bandit_ram", BanditScout = "bandit_scout", BanditCrossbow = "bandit_crossbow", BanditIronclad = "bandit_ironclad", BanditDrone = FlightRules.BanditDrone;
    /// <summary>Unit.Want of an attacker: it raids, then goes home and vanishes.</summary>
    public const string Want = "warband";
    /// <summary>World seconds an attacker that cannot get home stays after the raid.</summary>
    public const double GoHomeSeconds = 180;

    public static double RaidSeconds => EnemyDatabase.Raids.RaidSeconds;

    /// <summary>True for a member of a raid.</summary>
    public static bool IsMember(Unit u) => u != null && u.Want == Want && CombatRules.IsBanditKind(u.Kind);

    /// <summary>True while a member attacks (afterwards it goes home).</summary>
    public static bool Raids(Unit u, double now) => IsMember(u) && now - u.Source <= RaidSeconds;
}
