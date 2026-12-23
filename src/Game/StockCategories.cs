using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

/// <summary>
/// 0.31 (agent U): top categories of the village stockpile window: "Nahrung" (the sum row of every food item,
/// unfolds to the single foods), "Wasser", "Baustoffe" (wood, planks, stone …), "Rohstoffe" (grain, wool,
/// ore …), "Werkzeuge & Ausrüstung" and "Sonstiges". The top bar keeps showing the computed Nahrung sum.
/// Godot-free (CoreTests).
/// </summary>
public static class StockCategories
{
    public const string Food = "Nahrung", Water = "Wasser", Building = "Baustoffe", Raw = "Rohstoffe", Gear = "Werkzeuge & Ausrüstung", Other = "Sonstiges";

    /// <summary>Display order of the categories.</summary>
    public static readonly string[] Order = { Food, Water, Building, Raw, Gear, Other };

    static readonly HashSet<string> BuildingItems = new(StringComparer.Ordinal)
    {
        "item.wood", "item.planks", "item.stone", "item.stone_brick", "item.stone_slab", "item.sticks", "item.flint", "item.resin", "item.clay", "item.brick",
    };

    /// <summary>Category of a stockpile key (VillageRules.Food and every food item → Nahrung).</summary>
    public static string Of(string key)
    {
        if (string.IsNullOrEmpty(key)) return Other;
        if (key == VillageRules.Food || VillageRules.IsFood(key)) return Food;
        if (key == VillageRules.Water) return Water;
        if (BuildingItems.Contains(key)) return Building;
        var def = ItemDatabase.Get(key);
        if (def == null) return Other;
        return def.Category switch
        {
            "tool" or "equipment" or "rune" or "weapon" => Gear,
            "resource" or "seed" => Raw,
            "food" => Food,
            _ => Other,
        };
    }

    /// <summary>Index of a category in <see cref="Order"/> (unknown last).</summary>
    public static int Rank(string category)
    {
        int i = Array.IndexOf(Order, category);
        return i < 0 ? Order.Length : i;
    }

    /// <summary>The stockpile keys grouped by category in display order (keys keep their order inside a group).</summary>
    public static List<(string Category, List<string> Keys)> Group(IEnumerable<string> keys)
    {
        var groups = new Dictionary<string, List<string>>();
        foreach (var k in keys ?? Array.Empty<string>())
        {
            string c = Of(k);
            if (!groups.TryGetValue(c, out var list)) groups[c] = list = new List<string>();
            list.Add(k);
        }
        var result = new List<(string, List<string>)>();
        foreach (var c in Order)
            if (groups.TryGetValue(c, out var list)) result.Add((c, list));
        return result;
    }
}
