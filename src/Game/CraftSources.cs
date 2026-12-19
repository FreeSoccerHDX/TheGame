using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

/// <summary>
/// 0.40: where an item is made, read from the data (playtest: "I do not know where arrows are crafted"): recipes.json
/// (by hand, crafting stations, machines) and the workshops of the village (mill, sawmill, smelter, kiln, weapon smith,
/// toolmaker). New recipes and mod buildings appear by themselves. Shown in every item tooltip ("Hergestellt in: …")
/// and in the arrow hints.
/// </summary>
public static class CraftSources
{
    /// <summary>One place; Lock = "Forschung „Waffenhandwerk“" / "Zeitalter Handwerk" still missing, null = available.</summary>
    public sealed record Source(string Building, string Name, bool Workers, string Lock);

    public const string ByHand = "von Hand";

    /// <summary>The local team's research (set by Main.BindResearchPerks; null = every requirement is named).</summary>
    public static Func<TechTeamData> LocalTech;

    /// <summary>Every place that makes the item, free ones first; empty = it is gathered, found or bought.</summary>
    public static List<Source> Of(string item, TechTeamData tech)
    {
        var list = new List<Source>();
        if (string.IsNullOrEmpty(item)) return list;
        foreach (var r in RecipeDatabase.All.Where(r => r.Outputs.Any(o => o.Item == item)))
        {
            string recipeLock = Short(TechRules.RecipeLock(r.Id, tech));
            if (r.Handcraft && string.IsNullOrEmpty(r.Station))
            {
                Add(list, new Source(null, ByHand, false, recipeLock));
                continue;
            }
            foreach (var b in BuildingDatabase.All.Where(b => !string.IsNullOrEmpty(r.Station) && (b.Station == r.Station || b.Machine == r.Station)))
                Add(list, new Source(b.Id, b.Name, false, BuildingLock(b, tech) ?? recipeLock));
        }
        foreach (var b in BuildingDatabase.All)
            if (WeaponRules.ProductsOf(b.Id).Any(p => p.Item == item) || WorkRecipe.Of(b.Id)?.Output == item || SmeltRules.AllOf(b.Id).Any(p => p.Output == item))
                Add(list, new Source(b.Id, b.Name, true, BuildingLock(b, tech) ?? (FactoryRules.Is(b.Id) ? FactoryRules.Lock(item, TechRules.AgeIndex(tech)) : null) ?? (CartRules.IsCart(item) && !CartRules.Unlocked(tech) ? $"Forschung „{TechRules.NameOf(CartRules.Tech)}“" : ShopToolRules.MissingTech(tech, item) is { } need ? $"Forschung „{TechRules.NameOf(need)}“" : WeaponRules.ProductsOf(b.Id).FirstOrDefault(p => p.Item == item) is { } made && !WeaponRules.Unlocked(made, tech) ? $"Forschung „{TechRules.NameOf(made.Tech)}“" : null))); // 0.45
        return list.OrderBy(s => s.Lock == null ? 0 : 1).ToList();
    }

    static void Add(List<Source> list, Source s)
    {
        int i = list.FindIndex(o => o.Building == s.Building && o.Name == s.Name);
        if (i < 0) list.Add(s);
        else if (list[i].Lock != null && s.Lock == null) list[i] = s; // one open recipe is enough
    }

    /// <summary>Age and research of the building; the research names the building it is done in when that is not the town centre.</summary>
    static string BuildingLock(BuildingDef b, TechTeamData tech)
    {
        string text = Short(TechRules.BuildingLock(b, tech));
        if (text == null) return null;
        var open = TechRules.RequiredTechs(b.Id).FirstOrDefault(t => tech?.Has(t) != true);
        if (open == null) return text;
        string research = $"Forschung „{TechRules.NameOf(open)}“ ({BuildingDatabase.Get(TechRules.BuildingOf(open))?.Name ?? "Dorfzentrum"})";
        return text.StartsWith("Zeitalter", StringComparison.Ordinal) ? $"{text}, {research}" : research; // both missing: name both
    }

    static string Short(string text) => text?.Replace("Benötigt: ", "");

    /// <summary>"Werkbank" / "Waffenschmiede (Arbeiter)" / "Waffenwerkbank – braucht Forschung „Waffenhandwerk“ (Kriegsakademie)".</summary>
    public static string Text(Source s) => s.Name + (s.Workers ? " (Arbeiter)" : "") + (s.Lock == null ? "" : $" – braucht {s.Lock}");

    /// <summary>Tooltip lines "Hergestellt in: …" ("" = nobody makes it). A crafted item names each place on its own line.</summary>
    public static string Tooltip(string item, TechTeamData tech)
    {
        var list = Of(item, tech);
        if (list.Count == 0) return "";
        return list.Count == 1 ? $"Hergestellt in: {Text(list[0])}".Replace("in: " + ByHand, ByHand)
            : "Hergestellt in:\n" + string.Join("\n", list.Select(s => "• " + Text(s)));
    }

    public static string Tooltip(string item) => Tooltip(item, LocalTech?.Invoke());

    /// <summary>One line for notices: the places open to the team, else the first locked one: "Werkbank oder Waffenwerkbank".</summary>
    public static string Short(string item, TechTeamData tech)
    {
        var list = Of(item, tech);
        var open = list.Where(s => s.Lock == null).Select(s => s.Name).ToList();
        return open.Count > 0 ? string.Join(" oder ", open) : list.Count > 0 ? Text(list[0]) : "";
    }

    // ---------------------------------------------------------------- arrows

    /// <summary>Hint for a bow without arrows: "Keine Pfeile im Inventar – hergestellt: Waffenwerkbank …"; also the answer to "where".</summary>
    public static string NoArrows(TechTeamData tech) => $"Keine Pfeile im Inventar – hergestellt: {Short(GearRules.Arrows, tech)}";

    /// <summary>Archers shoot without items; said where a player looks for arrows for them.</summary>
    public const string TextArchersNoArrows = "Bogenschützen bringen ihre Pfeile selbst mit – Pfeile braucht nur dein Held.";
}
