using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.47 AI villages, relations (package E; logic in src/Net/GameAuthority.AiRelations47.cs). The village is a follower
// ("Mitläufer", decision of 2026-12-21): it trades, defends, attacks and makes alliances, and the difficulty sets how hard.
//
// - Relation (AiVillage.Relations, team → -100 … 100) rises by trade, gifts and fighting its enemies near the village
//   ("gemeinsame Verteidigung"), and falls by hits on its units and buildings, soldiers inside its border and declared war.
//   Without events it drifts back to 0 (Leicht fast, Schwer slowly; allies do not drift below 0).
// - Trade like at a merchant settlement: offers come from the village's real stockpile (only what lies above a reserve),
//   paid in wood or stone (whichever it has less of); the price follows the relation (and an alliance). The hero has to stand at the village.
// - Stances use the clans' diplomacy (DiplomacyCommand through the village's actor): it accepts or proposes an alliance
//   when the relation is good, ends it when bad, declares war below a limit by difficulty, offers and accepts peace.
// - Attacks only at war, never in the first minutes of a world, never against a clan with nobody online, always announced
//   ahead, and never bigger than the difficulty allows (share of its soldiers, a cap, measured against the defenders).
// - Allies help each other: a village sends soldiers to an ally whose town centre is attacked, and calls them home on alarm.

/// <summary>One trade offer of an AI village: the player gives <see cref="GiveCount"/> × Give and gets <see cref="GetCount"/> × Get.</summary>
public sealed class AiOffer47
{
    public string Give { get; set; } = "";
    public int GiveCount { get; set; }
    public string Get { get; set; } = "";
    public int GetCount { get; set; }

    public AiOffer47 Clone() => new() { Give = Give, GiveCount = GiveCount, Get = Get, GetCount = GetCount };
    public string Key => $"{Give}x{GiveCount}>{Get}x{GetCount}";
}

/// <summary>0.47 diplomacy state of an AI village (AiVillage.Dip; saved and mirrored).</summary>
public sealed class AiDiplomacy47
{
    /// <summary>What the village sells now (from its stockpile, priced for its best partner; each partner's price is computed on trade).</summary>
    public List<AiOffer47> Offers { get; set; } = new();
    /// <summary>World time from which the next attack may be announced.</summary>
    public double NextAttack { get; set; }
    /// <summary>An announced attack: target team, world time of the march (0 = none), soldiers.</summary>
    public int AttackTarget { get; set; }
    public double AttackAt { get; set; }
    public int AttackSize { get; set; }
    /// <summary>Soldiers away from home (attack or help), their goal team, what they do ("attack" / "help") and when they come back.</summary>
    public List<long> Squad { get; set; } = new();
    public int SquadTarget { get; set; }
    public string SquadKind { get; set; } = "";
    /// <summary>0.49: soldiers of the squad when it left (raid banner).</summary>
    public int SquadSize { get; set; }
    public double SquadBack { get; set; }
    /// <summary>World time from which the village proposes an alliance / sends help again.</summary>
    public double NextProposal { get; set; }
    public double NextHelp { get; set; }
    /// <summary>Counters (tests, logs).</summary>
    public int Attacks { get; set; }
    public int Helps { get; set; }
    public int Trades { get; set; }
    public int Gifts { get; set; }

    public AiDiplomacy47 Clone() => new()
    {
        Offers = (Offers ?? new List<AiOffer47>()).Select(o => o.Clone()).ToList(), NextAttack = NextAttack, AttackTarget = AttackTarget, AttackAt = AttackAt,
        AttackSize = AttackSize, Squad = (Squad ?? new List<long>()).ToList(), SquadTarget = SquadTarget, SquadKind = SquadKind, SquadSize = SquadSize, SquadBack = SquadBack,
        NextProposal = NextProposal, NextHelp = NextHelp, Attacks = Attacks, Helps = Helps, Trades = Trades, Gifts = Gifts,
    };
}

/// <summary>How hard an AI village of one difficulty fights (AiRelationRules.War).</summary>
public sealed record AiWarProfile(
    /// <summary>No attack and no declaration of war before this world time (seconds).</summary>
    double GraceSeconds,
    /// <summary>Seconds between the announcement and the march.</summary>
    double WarningSeconds,
    /// <summary>Seconds from one attack to the next announcement.</summary>
    double CooldownSeconds,
    /// <summary>Share of its soldiers an attack takes at most.</summary>
    double Share,
    /// <summary>Most soldiers of one attack.</summary>
    int MaxParty,
    /// <summary>An attack takes at most Base + Ratio × the defence of the target (soldiers + 2 per tower).</summary>
    int PartyBase, double DefenceRatio,
    /// <summary>Relation at or below which the village declares war.</summary>
    int WarAt,
    /// <summary>Relation points per minute back towards 0.</summary>
    double DriftPerMinute,
    /// <summary>Share of its soldiers sent to help an ally.</summary>
    double HelpShare);

/// <summary>0.47 rules, numbers and German texts of the AI villages' relations.</summary>
public static class AiRelationRules
{
    static readonly AiWarProfile[] Profiles =
    {
        new(1800, 180, 1200, 0.34, 3, 1, 0.5, -80, 2.0, 0.34),
        new(1200, 120, 720, 0.5, 6, 2, 1.0, -60, 1.0, 0.5),
        new(720, 60, 420, 0.75, 10, 3, 1.5, -50, 0.5, 0.6),
    };

    public static AiWarProfile War(int difficulty) => Profiles[AiVillageRules.Clamp(difficulty)];

    // ---------------------------------------------------------------- relation

    public const int Min = -100, Max = 100;
    /// <summary>Changes of the relation.</summary>
    public const double Trade = 3, GiftPerValue = 0.2, GiftMax = 12, DefendHit = 1, DefendCap = 8, DefendPresence = 2, Hit = -2, HitCap = -20,
        BuildingHit = -4, Border = -2, WarDeclared = -40;
    /// <summary>The village accepts an alliance from here, proposes one from here, ends one below here.</summary>
    public const int AcceptAlliance = 40, ProposeAlliance = 60, EndAlliance = 10;
    /// <summary>At war: it accepts peace from here and offers peace from here.</summary>
    public const int AcceptPeace = -40, OfferPeace = -10;
    /// <summary>No trade below this relation (and never at war).</summary>
    public const int TradeMin = -30;
    /// <summary>Soldiers of a stranger this near the village centre cross its border; hostiles this near make them defenders.</summary>
    public const double BorderRadius = 30;
    /// <summary>The hero trades within this distance of the village centre.</summary>
    public const double TradeReach = 40;
    /// <summary>An ally's town centre with enemies within this distance gets help.</summary>
    public const double HelpRadius = 45;
    /// <summary>Seconds between two helps and between two alliance proposals of the village.</summary>
    public const double HelpCooldown = 120, ProposalCooldown = 600;
    /// <summary>Seconds a squad stays at its goal (plus its way there).</summary>
    public const double StaySeconds = 150;
    /// <summary>Soldiers walk about this fast (m/s; for the time a squad needs to its goal).</summary>
    public const double MarchSpeed = 3;

    public static int Clamp(double r) => (int)Math.Round(Math.Clamp(r, Min, Max));

    public static string Mood(int r) => r switch
    {
        >= 60 => "freundschaftlich",
        >= 20 => "freundlich",
        > -20 => "neutral",
        > -60 => "misstrauisch",
        _ => "feindselig",
    };

    /// <summary>"Beziehung +35 (freundlich)".</summary>
    public static string RelationText(int r) => $"Beziehung {(r > 0 ? "+" : "")}{r} ({Mood(r)})";

    // ---------------------------------------------------------------- trade

    /// <summary>Goods an AI village trades, with their value (units of wood).</summary>
    public static readonly (string Item, double Value)[] Goods =
    {
        ("item.wood", 1), ("item.stone", 1), ("item.planks", 2), ("item.stone_brick", 3), ("item.coal", 2),
        ("item.iron_ore", 3), ("item.iron_bar", 8), ("item.bread", 3), ("item.meat", 3), ("item.fish", 2),
    };

    /// <summary>What the village asks in payment: the one of these it has less of (every colony has them).</summary>
    public static readonly string[] Currency = { "item.wood", "item.stone" };

    /// <summary>Value of one lot (wood units).</summary>
    public const double LotValue = 40;
    /// <summary>Offers shown at most.</summary>
    public const int MaxOffers = 4;

    public static double ValueOf(string item)
    {
        foreach (var (i, v) in Goods)
            if (i == item) return v;
        return 1;
    }

    /// <summary>What the village keeps of a good (its basic supply floors for wood and stone, else 10).</summary>
    public static int Reserve(string item)
    {
        foreach (var (key, floor) in AiVillageRules.BasicSupply)
            if (key == item) return floor;
        return 10;
    }

    public static int Lot(string item) => Math.Max(1, (int)Math.Round(LotValue / ValueOf(item)));

    /// <summary>What the partner gets per lot: 0.75 at relation 0, 1.0 at 100, 0.5 at -100; allies +0.1.</summary>
    public static double PriceFactor(int relation, bool allied) => Math.Clamp(0.75 + relation / 400.0 + (allied ? 0.1 : 0), 0.5, 1.1);

    /// <summary>
    /// The village's offers: its surplus goods (most first) against wood or stone, whichever it has less of. GetCount is the most a partner
    /// gets (best price, PriceFactor 1.1); what one partner gets is <see cref="GetFor"/>.
    /// </summary>
    public static List<AiOffer47> Offers(Func<string, int> stock, Func<string, bool> known = null)
    {
        var list = new List<AiOffer47>();
        var goods = Goods.Where(g => known == null || known(g.Item)).ToList();
        if (goods.Count < 2) return list;
        double best = PriceFactor(Max, true);
        var surplus = goods.Select(g => (g.Item, g.Value, Extra: stock(g.Item) - Reserve(g.Item)))
            .Where(g => g.Extra >= Lot(g.Item)).OrderByDescending(g => g.Extra * g.Value).ThenBy(g => g.Item, StringComparer.Ordinal).Take(MaxOffers).ToList();
        foreach (var s in surplus)
        {
            var pay = goods.Where(g => g.Item != s.Item && Currency.Contains(g.Item)).OrderBy(g => stock(g.Item) * g.Value).ThenBy(g => g.Item, StringComparer.Ordinal).FirstOrDefault();
            if (pay.Item == null) continue;
            int get = Math.Min(s.Extra, Math.Max(1, (int)Math.Floor(Lot(s.Item) * best)));
            list.Add(new AiOffer47 { Give = pay.Item, GiveCount = (int)Math.Ceiling(LotValue / pay.Value), Get = s.Item, GetCount = get });
        }
        return list;
    }

    /// <summary>What a partner with this relation gets for one offer (0.75 × lot at relation 0, the lot at 100, +10 % for allies).</summary>
    public static int GetFor(AiOffer47 o, int relation, bool allied) =>
        o == null ? 0 : Math.Min(o.GetCount, Math.Max(1, (int)Math.Floor(Lot(o.Get) * PriceFactor(relation, allied))));

    /// <summary>The relation a gift of <paramref name="count"/> × item brings (at most GiftMax).</summary>
    public static double GiftGain(string item, int count) => Math.Min(GiftMax, Math.Max(0, count) * ValueOf(item) * GiftPerValue);

    /// <summary>Why the village does not trade with the partner, or null.</summary>
    public static string TradeProblem(int relation, DiplomacyStance stance) =>
        stance == DiplomacyStance.War ? DiplomacyRules.TextAtWar : relation < TradeMin ? TextNoTrade : null;

    // ---------------------------------------------------------------- war

    /// <summary>Soldiers an attack takes (0 = none): a share of its soldiers, capped by difficulty and by the target's defence.</summary>
    public static int Party(int troops, int targetSoldiers, int targetTowers, int difficulty)
    {
        var w = War(difficulty);
        int bySize = (int)Math.Floor(troops * w.Share);
        int byDefence = w.PartyBase + (int)Math.Ceiling((targetSoldiers + 2 * targetTowers) * w.DefenceRatio);
        return Math.Max(0, Math.Min(w.MaxParty, Math.Min(bySize, byDefence)));
    }

    // ---------------------------------------------------------------- texts

    public const string TextNoTrade = "Das Dorf traut euch nicht – erst die Beziehung verbessern";
    public const string TextTooFar = "Zum Handeln musst du beim Dorf stehen";
    public const string TextNoOffer = "Dieses Angebot gibt es nicht mehr";
    public const string TextAiStockGone = "Das Dorf hat das nicht mehr";
    public static string TextAttackWarning(string village, int n, double seconds) =>
        $"„{village}“ sammelt {n} Krieger – Angriff in etwa {Math.Max(1, (int)Math.Round(seconds / 60))} Min.";
    /// <summary>0.49: size line of the raid banner and the end of an attack.</summary>
    public static string TextParty(int n) => n == 1 ? "ein einzelner Krieger" : $"{n} Krieger";
    public static string TextAttackOff(string village) => $"Der Angriff von „{village}“ fällt aus";
    public static string TextAttackBeaten(string village) => $"Der Angriff von „{village}“ ist abgewehrt";
    public static string TextAttackHome(string village) => $"Die Krieger von „{village}“ ziehen ab";
    public static string TextAttack(string village, int n) => $"„{village}“ greift mit {n} Kriegern an!";
    public static string TextHelp(string village, int n) => $"„{village}“ schickt {n} Krieger zur Hilfe";
    public static string TextDeclined(string village, int r, int need) => $"„{village}“ lehnt ab – Beziehung {r}, nötig {need}";
    public static string TextHostile(string village, int r) => $"„{village}“ wird feindselig ({RelationText(r)})";
    public static string TextGift(string village, int gain) => $"Geschenk an „{village}“ – Beziehung +{gain}";
}
