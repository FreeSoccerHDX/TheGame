using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

/// <summary>
/// 0.44: the build menu groups and the age rule of its cards.
/// - Buildings with the same "group" (data/buildings.json) in one tab share one card ("Wohnhaus", "Mauer", …); the card
///   shows the variant chosen last (else the first available one), its arrow opens the other variants. New variants
///   (0.45 house types) only need the field in the data.
/// - Ages: buildings of a reached age are shown, the next age greyed with "ab &lt;Zeitalter&gt;", later ones hidden.
/// </summary>
public static class BuildMenuGroups
{
    /// <summary>Text of a greyed card of the next age ("ab Dorf").</summary>
    public static string NextAgeText(string ageName) => $"ab {ageName}";

    /// <summary>The group name of a building (trimmed), null = its own card.</summary>
    public static string GroupOf(BuildingDef def) => string.IsNullOrWhiteSpace(def?.Group) ? null : def.Group.Trim();

    /// <summary>Key of a group card: tab and group name (the same name in two tabs gives two cards); null = no group.</summary>
    public static string Key(BuildingDef def) => GroupOf(def) is { } g ? $"{(def.Category ?? "").Trim()}|{g}" : null;

    /// <summary>How many ages the building lies ahead of the team's age index (0 or less = reached; no age = the first one).</summary>
    public static int AgeStep(BuildingDef def, int teamAge) => Math.Max(0, TechDatabase.AgeIndex(def?.Age)) - teamAge;

    /// <summary>Not shown at all: two or more ages ahead.</summary>
    public static bool Hidden(BuildingDef def, int teamAge) => def != null && AgeStep(def, teamAge) > 1;

    /// <summary>"ab Dorf" for a building of exactly the next age, else null.</summary>
    public static string NextAge(BuildingDef def, int teamAge) =>
        def != null && AgeStep(def, teamAge) == 1 ? NextAgeText(TechRules.AgeName(def.Age)) : null;

    /// <summary>
    /// The card a group shows: the remembered variant if it is shown, else the first shown one that is not locked, else the
    /// first shown one; null when none is shown. <paramref name="variants"/> in card order.
    /// </summary>
    public static BuildingDef Front(IEnumerable<BuildingDef> variants, Func<BuildingDef, bool> shown, Func<BuildingDef, bool> locked, string remembered)
    {
        var list = variants.Where(v => v != null && (shown == null || shown(v))).ToList();
        return list.FirstOrDefault(v => v.Id == remembered)
            ?? list.FirstOrDefault(v => locked == null || !locked(v))
            ?? list.FirstOrDefault();
    }

    /// <summary>Entries (cards) of the given buildings: one per group, one per building without a group.</summary>
    public static int EntryCount(IEnumerable<BuildingDef> defs) =>
        defs.Where(d => d != null).Select(d => Key(d) ?? "#" + d.Id).Distinct().Count();

    /// <summary>
    /// 0.45: columns of a group's drop-down: one, or as many as keep all rows inside <paramref name="room"/> (the space above
    /// the card), but no more than fit the width; the drop-down then grows sideways instead of over the screen's edge.
    /// </summary>
    public static int DropColumns(int cards, float cardHeight, float gap, float room, int widest)
    {
        int rows = Math.Max(1, (int)((room + gap) / (cardHeight + gap)));
        return Math.Clamp((cards + rows - 1) / rows, 1, Math.Max(1, widest));
    }

    /// <summary>The buildings of a group key in card order (BuildMenuOrder).</summary>
    public static List<BuildingDef> Variants(IEnumerable<BuildingDef> all, string key) =>
        key == null ? new List<BuildingDef>() : BuildMenuOrder.Sort(all.Where(d => Key(d) == key)).ToList();
}
