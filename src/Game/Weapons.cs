using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.34 weapons (agent D). Two buildings make weapons:
// - Waffenwerkbank (building.weapon_bench, station "weapon_bench", build menu tab of the player's own buildings): a
//   crafting station like the workbench, only for the hero: Schwert (iron bars), Speer, Bogen, Pfeile
//   (data/recipes.json "station": "weapon_bench"). Unlocked by the research "Waffenhandwerk" in the Kaserne.
// - Waffenschmiede (building.weapon_smith, village): one smith works there; carriers bring wood, stone and iron bars
//   from the stockpile ("inputs"), the smith forges the weapon the village has the fewest of (as long as the material is
//   there and the stock holds fewer than StockCap of it), carriers take the weapons to the stockpile. Training a
//   Krieger or Reiter then costs a Schwert, a Speerträger a Speer, a Bogenschütze a Bogen (MilitaryRules costs).
// Godot-free: the worker tick is in src/Net/GameAuthority.Weapons.cs; FoodState.Stage holds the weapon being forged
// (index + 1, 0 = none), FoodState.Progress the seconds of work.

/// <summary>One weapon of the Waffenschmiede: what it needs from the building's store and how long it takes; 0.45: the research it waits for, 0.49: the age it waits for (null = none).</summary>
public sealed record SmithProduct(string Item, IReadOnlyList<BuildCost> Inputs, double Seconds, string Tech = null, string Age = null);

/// <summary>Ids, numbers and German texts of the weapon buildings.</summary>
public static class WeaponRules
{
    public const string Bench = "building.weapon_bench", Smith = "building.weapon_smith";
    public const string BenchStation = "weapon_bench";
    /// <summary>The research that unlocks both buildings (Kaserne).</summary>
    public const string Tech = "tech.weapon_craft";
    /// <summary>0.49: the smith works from the Dorf on (spears, bows); swords need iron bars, so they come with the age of the Ofen.</summary>
    public const string SwordAge = "age.craft";
    /// <summary>The smith stops making a weapon when the stockpile holds this many of it.</summary>
    public const int StockCap = 12;

    public static readonly IReadOnlyList<SmithProduct> Products = new[]
    {
        new SmithProduct(GearRules.Sword, new[] { new BuildCost { Item = GearRules.IronBar, Amount = 1 }, new BuildCost { Item = "item.wood", Amount = 1 } }, 30, Age: SwordAge), // 0.49: the Ofen of that age makes the first bars
        new SmithProduct(GearRules.Spear, new[] { new BuildCost { Item = "item.wood", Amount = 2 }, new BuildCost { Item = "item.stone", Amount = 1 } }, 20),
        new SmithProduct(GearRules.Bow, new[] { new BuildCost { Item = "item.wood", Amount = 3 } }, 20),
        // 0.45: for the Armbrustschützen and the Ritter, only after their research (a village without it keeps its iron for swords).
        new SmithProduct(GearRules.Crossbow, new[] { new BuildCost { Item = GearRules.IronBar, Amount = 1 }, new BuildCost { Item = "item.wood", Amount = 3 } }, 35, MilitaryRules.TechCrossbow),
        new SmithProduct(GearRules.PlateArmour, new[] { new BuildCost { Item = GearRules.IronBar, Amount = 3 } }, 50, MilitaryRules.TechKnight),
    };

    /// <summary>0.45: may a village with this research (0.49: and age) make the product?</summary>
    public static bool Unlocked(SmithProduct p, TechTeamData t) => Lock(p, t) == null;

    /// <summary>0.49: "Zeitalter Handwerk" / "Forschung „Armbrüste“" while the product is locked, else null.</summary>
    public static string Lock(SmithProduct p, TechTeamData t) =>
        p?.Age != null && TechDatabase.AgeIndex(p.Age) > TechRules.AgeIndex(t) ? $"Zeitalter {TechRules.AgeName(p.Age)}"
        : p?.Tech != null && t?.Has(p.Tech) != true ? $"Forschung „{TechRules.NameOf(p.Tech)}“" : null;

    public const string TextIdle = "Wartet auf einen Schmied";
    public const string TextFull = "Genug Waffen im Dorflager – der Schmied wartet";

    /// <summary>The product with this item, or null.</summary>
    public static SmithProduct Product(string item) => Products.FirstOrDefault(p => p.Item == item);

    /// <summary>0.39: what a workshop of the smith pattern makes: the Waffenschmiede its weapons, the Werkzeugmacher the workers' tools (ToolMakingRules.Products); empty = not one.</summary>
    public static IReadOnlyList<SmithProduct> ProductsOf(string defId) =>
        defId == Smith ? Products : defId == ToolMakingRules.Toolmaker ? ToolMakingRules.Products : Array.Empty<SmithProduct>();

    /// <summary>0.39: a workshop whose one worker makes things inside, fetches material and carries them out (Waffenschmiede, Werkzeugmacher).</summary>
    public static bool IsWorkshop(string defId) => defId == Smith || defId == ToolMakingRules.Toolmaker;

    /// <summary>The product being forged (FoodState.Stage = index + 1), or null.</summary>
    public static SmithProduct Current(Building b) =>
        b?.Food is { Stage: > 0 } s && ProductsOf(b.Def) is var list && s.Stage <= list.Count ? list[s.Stage - 1] : null;

    /// <summary>
    /// What the smith forges next: among the weapons whose material is in the building (<paramref name="stored"/>) and of
    /// which the village holds fewer than StockCap (<paramref name="stock"/>, the building's finished ones count too),
    /// the one with the fewest; ties in list order (Schwert, Speer, Bogen). -1 = nothing.
    /// </summary>
    public static int Choose(Func<string, int> stored, Func<string, int> stock, Func<string, bool> enabled = null) =>
        Pick(Products, stored, p => (stock?.Invoke(p.Item) ?? 0) + (stored?.Invoke(p.Item) ?? 0) - StockCap, enabled ?? (item => Products.First(p => p.Item == item).Tech == null)); // 0.45: without a filter only what needs no research

    /// <summary>0.39: the same for any workshop: <paramref name="over"/> = how many the village has of a product above what it wants (negative = it lacks some; the most lacking first).</summary>
    public static int Pick(IReadOnlyList<SmithProduct> products, Func<string, int> stored, Func<SmithProduct, int> over, Func<string, bool> enabled = null)
    {
        int best = -1, fewest = int.MaxValue;
        for (int i = 0; i < products.Count; i++)
        {
            var p = products[i];
            if (enabled != null && !enabled(p.Item)) continue; // 0.36: recipe switched off in the building (Building.Disabled)
            int have = over(p);
            if (have >= 0) continue;
            if (!p.Inputs.All(c => (stored?.Invoke(c.Item) ?? 0) >= c.Amount)) continue;
            if (have < fewest)
            {
                best = i;
                fewest = have;
            }
        }
        return best;
    }

    /// <summary>"Schmiedet ein Schwert" while working.</summary>
    public static string StatusText(Building b) => Current(b) is { } p && b.Food?.Working == true
        ? $"{(b.Def == ToolMakingRules.Toolmaker ? "Fertigt" : "Schmiedet")}: {ItemDatabase.NameOf(p.Item)}"
        : b?.Def == ToolMakingRules.Toolmaker ? ToolMakingRules.TextIdle : TextIdle;

    /// <summary>"Schwert: 1 Eisenbarren, 1 Holz · 30 s" lines for the building window.</summary>
    public static IEnumerable<string> RecipeLines(string defId = Smith) =>
        ProductsOf(defId).Select(p => $"{ItemDatabase.NameOf(p.Item)}: {VillageRules.CostText(p.Inputs)} · {p.Seconds:0} s{((CartRules.IsCart(p.Item) ? CartRules.Tech : p.Tech ?? TechDatabase.UnlockedBy(p.Item).FirstOrDefault()) is { } tech ? $" (Forschung {TechRules.NameOf(tech)})" : p.Age != null ? $" (ab Zeitalter {TechRules.AgeName(p.Age)})" : "")}"); // 0.49: also of the iron and steel tools
}
