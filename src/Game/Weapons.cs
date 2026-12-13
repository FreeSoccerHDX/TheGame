using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularSandbox.Game;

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

/// <summary>One weapon of the Waffenschmiede: what it needs from the building's store and how long it takes.</summary>
public sealed record SmithProduct(string Item, IReadOnlyList<BuildCost> Inputs, double Seconds);

/// <summary>Ids, numbers and German texts of the weapon buildings.</summary>
public static class WeaponRules
{
    public const string Bench = "building.weapon_bench", Smith = "building.weapon_smith";
    public const string BenchStation = "weapon_bench";
    /// <summary>The research that unlocks both buildings (Kaserne).</summary>
    public const string Tech = "tech.weapon_craft";
    /// <summary>The smith stops making a weapon when the stockpile holds this many of it.</summary>
    public const int StockCap = 12;

    public static readonly IReadOnlyList<SmithProduct> Products = new[]
    {
        new SmithProduct(GearRules.Sword, new[] { new BuildCost { Item = GearRules.IronBar, Amount = 1 }, new BuildCost { Item = "item.wood", Amount = 1 } }, 30),
        new SmithProduct(GearRules.Spear, new[] { new BuildCost { Item = "item.wood", Amount = 2 }, new BuildCost { Item = "item.stone", Amount = 1 } }, 20),
        new SmithProduct(GearRules.Bow, new[] { new BuildCost { Item = "item.wood", Amount = 3 } }, 20),
    };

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
        Pick(Products, stored, p => (stock?.Invoke(p.Item) ?? 0) + (stored?.Invoke(p.Item) ?? 0) - StockCap, enabled);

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

    // ---------------------------------------------------------------- 0.38: the smith works inside

    /// <summary>
    /// 0.38 (playtest: "Arbeiter sollten auch in eine Waffenschmiede gehen … und gelegentlich, wenn quasi voll, die Items
    /// wegbringen"): the smith comes out and carries weapons to the store himself once the building holds this many …
    /// </summary>
    public const int CarryAt = 3;
    /// <summary>… or as soon as at most this many storage slots are free (a weapon takes a slot of its own).</summary>
    public const int CarryFreeSlots = 1;
    /// <summary>Sim seconds the smith waits at the door for the carriers before he fetches missing material himself.</summary>
    public const double FetchWait = 20;
    /// <summary>Sim seconds between two looks for carriers already on the way (they go first).</summary>
    public const double CarrierScan = 2;

    /// <summary>0.38: the smith leaves the forge to carry weapons out: <paramref name="weapons"/> in the building, <paramref name="freeSlots"/> free slots.</summary>
    public static bool CarriesOut(int weapons, int freeSlots) => weapons > 0 && (weapons >= CarryAt || freeSlots <= CarryFreeSlots);

    /// <summary>
    /// 0.38: what the smith fetches from the stockpile when nothing can be forged: for the weapon the village needs most
    /// (fewest, under StockCap, switched on) whose missing material the stockpile (<paramref name="village"/>) holds, the
    /// first missing input and how many (what the building lacks for <paramref name="batches"/> weapons, at most
    /// <paramref name="carry"/>). Null = nothing to fetch.
    /// </summary>
    public static string FetchNeed(Func<string, int> stored, Func<string, int> village, Func<string, bool> enabled, int carry, out int count, int batches = 2) =>
        FetchNeed(Products, stored, village, p => village(p.Item) + stored(p.Item) - StockCap, enabled, carry, out count, batches);

    /// <summary>0.39: the same for any workshop (see <see cref="Pick"/> for <paramref name="over"/>).</summary>
    public static string FetchNeed(IReadOnlyList<SmithProduct> products, Func<string, int> stored, Func<string, int> village, Func<SmithProduct, int> over,
        Func<string, bool> enabled, int carry, out int count, int batches = 2)
    {
        count = 0;
        SmithProduct best = null;
        int fewest = int.MaxValue;
        foreach (var p in products)
        {
            if (enabled != null && !enabled(p.Item)) continue;
            int have = over(p);
            if (have >= 0 || have >= fewest) continue;
            bool missing = false, obtainable = true;
            foreach (var c in p.Inputs)
            {
                int lack = c.Amount - stored(c.Item);
                if (lack <= 0) continue;
                missing = true;
                if (village(c.Item) < lack) obtainable = false;
            }
            if (!missing || !obtainable) continue;
            best = p;
            fewest = have;
        }
        if (best == null) return null;
        foreach (var c in best.Inputs)
        {
            int lack = c.Amount - stored(c.Item);
            if (lack <= 0) continue;
            count = Math.Max(lack, Math.Min(Math.Max(1, carry), Math.Min(village(c.Item), c.Amount * Math.Max(1, batches) - stored(c.Item))));
            return c.Item;
        }
        return null;
    }

    /// <summary>"Schmiedet ein Schwert" while working.</summary>
    public static string StatusText(Building b) => Current(b) is { } p && b.Food?.Working == true
        ? $"{(b.Def == ToolMakingRules.Toolmaker ? "Fertigt" : "Schmiedet")}: {ItemDatabase.NameOf(p.Item)}"
        : b?.Def == ToolMakingRules.Toolmaker ? ToolMakingRules.TextIdle : TextIdle;

    /// <summary>"Schwert: 1 Eisenbarren, 1 Holz · 30 s" lines for the building window.</summary>
    public static IEnumerable<string> RecipeLines(string defId = Smith) =>
        ProductsOf(defId).Select(p => $"{ItemDatabase.NameOf(p.Item)}: {VillageRules.CostText(p.Inputs)} · {p.Seconds:0} s");
}
