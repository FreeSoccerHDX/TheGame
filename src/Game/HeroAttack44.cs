namespace Gnomeworks.Game;

// 0.44 (plan43, package B): selected soldiers attack a foreign hero on command (right click on him). Only a hero of a clan
// at war with the soldiers' clan, with PvP on; the blow is Combat43Rules.HeroBlow like the soldiers' own 0.43 fights.
// Sent as TroopCommand Op "attack_hero" (Value = the hero's net id); checked in GameAuthority.HeroAttack44.cs.
public static class HeroAttackRules
{
    /// <summary>TroopCommand.Op of the order (Value = net id of the hero).</summary>
    public const string Op = "attack_hero";

    public const string TextNoWar = "Nur Helden eines Clans im Krieg mit dir können angegriffen werden";
    public const string TextPvpOff = "PvP ist aus – Helden können nicht angegriffen werden";
    public const string TextOwnHero = "Das ist kein fremder Held";
    public const string TextHeroOut = "Dieser Held kann gerade nicht angegriffen werden";
    public const string TextNoFighter = "Belagerungsgeräte greifen keine Helden an";

    /// <summary>
    /// Null if soldiers of <paramref name="ownTeam"/> may be ordered against a hero of <paramref name="heroTeam"/>, else the
    /// German reason: own clan, no war, PvP off.
    /// </summary>
    public static string Refusal(int ownTeam, int heroTeam, DiplomacyStance stance, bool pvp)
    {
        if (heroTeam <= 0 || heroTeam == ownTeam) return TextOwnHero;
        if (stance != DiplomacyStance.War) return TextNoWar;
        return pvp ? null : TextPvpOff;
    }
}
