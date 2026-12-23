using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

// 0.49 (balance 6) what makes the wonder a finale:
// - every section after the first draws one big raid when half of its work is done, announced RaidWarnSeconds ahead and
//   stronger with every section (GameAuthority.Wonder49.cs; only in worlds with raids and while somebody of the clan plays);
// - finishing it opens the costume "Weltenuhr" (HeroSkin) and the bigger start stock of new worlds for the player's profile
//   (GameSettings.WonderFinished).
public static partial class WonderRules
{
    public const string RaidSource = "wonder";
    public const double RaidWarnSeconds = 180;
    /// <summary>Share of a section's work after which its raid is announced.</summary>
    public const float RaidAt = 0.5f;

    /// <summary>How much bigger than the biggest ordinary raid the one of a section is: 1.25, 1.5, 1.75, 2 for the sections 2 to 5.</summary>
    public static double RaidFactor(int section) => 1 + 0.25 * Math.Clamp(section - 1, 0, 4);

    /// <summary>The section whose raid is due (0 = none): half of the running one is built, or the announced one never came.</summary>
    public static int RaidDue(Building b, BuildingDef def)
    {
        if (!Is(def) || b == null || b.Construction != null) return 0;
        int called = b.Wonder?.RaidCalled ?? 0;
        int half = b.Upgrade is float done && done >= Seconds(def, Done(b) + 1) * RaidAt ? Done(b) + 1 : 0;
        int due = Math.Max(called, half);
        return due > (b.Wonder?.RaidCame ?? 0) ? due : 0;
    }

    public const string TextRaidName = "angelockt von der Weltenuhr";
    public const string TextRaidHint = "Gibt es in deiner Welt Überfälle, lockt der Bau bei halber Arbeit einen großen Trupp an. Er wird 3 Minuten vorher angekündigt.";
    public const string TextUnlocked = "Neu für dich: das Kostüm „Weltenuhr“ unter „Held gestalten“ und ein großes Startlager für neue Welten.";

    /// <summary>What "Erbe der Weltenuhr" adds to the start stock of a clan (WorldConfig.WonderLegacy).</summary>
    public static IReadOnlyDictionary<string, int> LegacyStock { get; } = new Dictionary<string, int>
    {
        [VillageRules.Food] = 300, [VillageRules.Water] = 120, ["item.wood"] = 80, ["item.planks"] = 80, ["item.stone"] = 100, ["item.stone_brick"] = 30,
    };
}
