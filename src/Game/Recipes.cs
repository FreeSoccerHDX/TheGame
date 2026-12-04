using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text.Json;

namespace ModularSandbox.Game;

// Recipes from data/recipes.json (concept 6.2 / K34: recipes are data; roadmap stage 18).
// Pure C# (no Godot types), so it can be unit-tested in tools/CoreTests.

/// <summary>One ingredient or result of a recipe: <see cref="Count"/> of <see cref="Item"/>.</summary>
public sealed class RecipeItem
{
    public string Item { get; set; } = "";
    public int Count { get; set; } = 1;
}

/// <summary>One recipe from data/recipes.json.</summary>
public sealed class RecipeDef
{
    public string Id { get; set; } = "";
    /// <summary>German display name; empty in the file = name of the first output item.</summary>
    public string Name { get; set; } = "";
    /// <summary>Ingredients of one unit (taken when the unit is finished).</summary>
    public List<RecipeItem> Inputs { get; set; } = new();
    /// <summary>Results of one unit.</summary>
    public List<RecipeItem> Outputs { get; set; } = new();
    /// <summary>Seconds per unit at a machine of speed 1 (handcrafting: × <see cref="RecipeDatabase.HandcraftMultiplier"/>).</summary>
    public float Duration { get; set; } = 2f;
    /// <summary>True if the recipe can be made by hand, without a machine.</summary>
    public bool Handcraft { get; set; } = true;

    /// <summary>Item shown for the recipe (first output), or null.</summary>
    public string MainOutput => Outputs.Count > 0 ? Outputs[0].Item : null;

    /// <summary>Display name: <see cref="Name"/> or the name of the first output item.</summary>
    public string DisplayName => !string.IsNullOrWhiteSpace(Name) ? Name : ItemDatabase.NameOf(MainOutput ?? Id);

    /// <summary>Seconds per unit when made by hand.</summary>
    public double HandcraftSeconds => Math.Max(RecipeDatabase.MinDuration, Duration * RecipeDatabase.HandcraftMultiplier);
}

/// <summary>
/// All recipes. Unknown ids: Get returns null. Thread-safe for reading: a load swaps in a
/// complete new snapshot (like <see cref="ItemDatabase"/>).
/// </summary>
public static class RecipeDatabase
{
    /// <summary>Shortest allowed time of one unit in seconds (the queue finishes at most one unit per tick).</summary>
    public const double MinDuration = 0.5;
    public const float DefaultHandcraftMultiplier = 2f;

    sealed record Snapshot(Dictionary<string, RecipeDef> ById, ReadOnlyCollection<RecipeDef> List, float Multiplier);

    static volatile Snapshot _data = new(new Dictionary<string, RecipeDef>(StringComparer.Ordinal), new List<RecipeDef>().AsReadOnly(), DefaultHandcraftMultiplier);

    /// <summary>All recipes in file order.</summary>
    public static IReadOnlyCollection<RecipeDef> All => _data.List;

    /// <summary>Handcrafting takes Duration × this factor (slower than machines later).</summary>
    public static float HandcraftMultiplier => _data.Multiplier;

    /// <summary>Non-fatal problems of the last <see cref="LoadFromJson"/> (skipped or corrected entries).</summary>
    public static IReadOnlyList<string> Warnings { get; private set; } = Array.Empty<string>();

    /// <summary>
    /// Replaces all recipes with the content of a recipes.json document: an array of recipes or
    /// {"handcraftMultiplier": n, "recipes": [...]}. Malformed JSON throws <see cref="JsonException"/>
    /// and keeps the old recipes; bad single entries are skipped or corrected and listed in
    /// <see cref="Warnings"/>. A later entry with the same id replaces the earlier one (mods may override).
    /// Item references are not checked here (see <see cref="CheckReferences"/>).
    /// </summary>
    public static void LoadFromJson(string json)
    {
        var warnings = new List<string>();
        var defs = GameJson.ReadList<RecipeDef>(json, "recipes", warnings);
        float multiplier = ReadMultiplier(json, warnings);

        var byId = new Dictionary<string, RecipeDef>(StringComparer.Ordinal);
        var order = new List<RecipeDef>();
        foreach (var def in defs)
        {
            if (string.IsNullOrWhiteSpace(def.Id))
            {
                warnings.Add("recipe without id skipped");
                continue;
            }
            if (!Normalize(def, warnings)) continue;
            if (byId.TryGetValue(def.Id, out var old))
            {
                warnings.Add($"{def.Id}: defined twice, the later entry wins");
                order[order.IndexOf(old)] = def;
            }
            else
            {
                order.Add(def);
            }
            byId[def.Id] = def;
        }
        _data = new Snapshot(byId, order.AsReadOnly(), multiplier);
        Warnings = warnings.AsReadOnly();
    }

    public static RecipeDef Get(string id) =>
        id != null && _data.ById.TryGetValue(id, out var def) ? def : null;

    /// <summary>Problems with item references (unknown input or output items), one text per problem.</summary>
    public static List<string> CheckReferences()
    {
        var problems = new List<string>();
        foreach (var r in All)
        {
            foreach (var i in r.Inputs)
                if (ItemDatabase.Get(i.Item) == null) problems.Add($"{r.Id}.inputs: unknown item \"{i.Item}\"");
            foreach (var o in r.Outputs)
                if (ItemDatabase.Get(o.Item) == null) problems.Add($"{r.Id}.outputs: unknown item \"{o.Item}\"");
        }
        return problems;
    }

    static float ReadMultiplier(string json, List<string> warnings)
    {
        using var doc = JsonDocument.Parse(GameJson.StripBom(json), GameJson.Document);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return DefaultHandcraftMultiplier;
        foreach (var p in doc.RootElement.EnumerateObject())
        {
            if (!string.Equals(p.Name, "handcraftMultiplier", StringComparison.OrdinalIgnoreCase)) continue;
            if (p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetSingle(out float m) && m > 0f && float.IsFinite(m)) return m;
            warnings.Add($"handcraftMultiplier {p.Value} invalid, using {DefaultHandcraftMultiplier}");
            return DefaultHandcraftMultiplier;
        }
        return DefaultHandcraftMultiplier;
    }

    /// <summary>Cleans an entry; false = unusable (skipped with a warning).</summary>
    static bool Normalize(RecipeDef def, List<string> warnings)
    {
        def.Id = def.Id.Trim();
        def.Name = def.Name?.Trim() ?? "";
        def.Inputs = CleanItems(def.Id, "inputs", def.Inputs, warnings);
        def.Outputs = CleanItems(def.Id, "outputs", def.Outputs, warnings);
        if (def.Outputs.Count == 0)
        {
            warnings.Add($"{def.Id}: no outputs, skipped");
            return false;
        }
        if (!(def.Duration > 0f) || !float.IsFinite(def.Duration))
        {
            warnings.Add($"{def.Id}: duration {def.Duration} invalid, using 2");
            def.Duration = 2f;
        }
        return true;
    }

    static List<RecipeItem> CleanItems(string id, string field, List<RecipeItem> items, List<string> warnings)
    {
        var result = new List<RecipeItem>();
        foreach (var i in items ?? new List<RecipeItem>())
        {
            if (i == null || string.IsNullOrWhiteSpace(i.Item))
            {
                warnings.Add($"{id}.{field}: entry without item skipped");
                continue;
            }
            if (i.Count < 1)
            {
                warnings.Add($"{id}.{field}: {i.Item} count {i.Count} < 1, skipped");
                continue;
            }
            i.Item = i.Item.Trim();
            result.Add(i);
        }
        return result;
    }
}

/// <summary>Ingredient arithmetic shared by the authority and the crafting window. Godot-free.</summary>
public static class RecipeRules
{
    /// <summary>Most units one command may queue.</summary>
    public const int MaxUnitsPerJob = 99;
    /// <summary>Most jobs in a player's crafting queue.</summary>
    public const int MaxJobs = 8;

    /// <summary>Item counts of an inventory (item id → total).</summary>
    public static Dictionary<string, int> Counts(Inventory inventory)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        if (inventory == null) return counts;
        for (int i = 0; i < inventory.SlotCount; i++)
        {
            var s = inventory[i];
            if (s.IsEmpty) continue;
            counts[s.Item] = counts.GetValueOrDefault(s.Item) + s.Count;
        }
        return counts;
    }

    /// <summary>How many whole units of the recipe these items are enough for (capped at <see cref="MaxUnitsPerJob"/>).</summary>
    public static int MaxUnits(RecipeDef recipe, IReadOnlyDictionary<string, int> items)
    {
        if (recipe == null) return 0;
        int max = MaxUnitsPerJob;
        foreach (var i in recipe.Inputs)
        {
            int have = items != null && items.TryGetValue(i.Item, out int n) ? n : 0;
            max = Math.Min(max, Math.Max(0, have) / Math.Max(1, i.Count));
        }
        return max;
    }

    /// <summary>How many whole units of the recipe this inventory is enough for.</summary>
    public static int MaxUnits(RecipeDef recipe, Inventory inventory) => MaxUnits(recipe, Counts(inventory));

    /// <summary>True if the inventory holds the ingredients of one unit.</summary>
    public static bool HasIngredients(RecipeDef recipe, Inventory inventory)
    {
        if (recipe == null || inventory == null) return false;
        foreach (var i in recipe.Inputs)
            if (inventory.Count(i.Item) < i.Count) return false;
        return true;
    }

    /// <summary>
    /// What is left of the inventory after the queued jobs took what they will need, in queue
    /// order: each job reserves the ingredients of as many of its units as the rest is still enough
    /// for (a job that cannot be finished completely does not block more than it can use).
    /// </summary>
    public static Dictionary<string, int> FreeAfterQueue(Inventory inventory, IEnumerable<CraftJob> jobs)
    {
        var pool = Counts(inventory);
        if (jobs == null) return pool;
        foreach (var job in jobs)
        {
            var recipe = RecipeDatabase.Get(job?.RecipeId);
            if (recipe == null || job.Count <= 0) continue;
            int units = Math.Min(job.Count, MaxUnits(recipe, pool));
            if (units <= 0) continue;
            foreach (var i in recipe.Inputs)
                pool[i.Item] = pool.GetValueOrDefault(i.Item) - i.Count * units;
        }
        return pool;
    }

    /// <summary>Removes the ingredients of one unit; false (and nothing removed) if any is missing.</summary>
    public static bool TakeIngredients(RecipeDef recipe, Inventory inventory)
    {
        if (!HasIngredients(recipe, inventory)) return false;
        foreach (var i in recipe.Inputs) inventory.Remove(i.Item, i.Count);
        return true;
    }

    /// <summary>"2 Äste, 3 Stein" (missing ingredients of one unit given these items, or all inputs when items is null).</summary>
    public static string MissingText(RecipeDef recipe, IReadOnlyDictionary<string, int> items, int units = 1)
    {
        if (recipe == null) return "";
        var parts = new List<string>();
        foreach (var i in recipe.Inputs)
        {
            int have = items != null && items.TryGetValue(i.Item, out int n) ? Math.Max(0, n) : 0;
            int missing = i.Count * Math.Max(1, units) - have;
            if (missing > 0) parts.Add($"{missing} {ItemDatabase.NameOf(i.Item)}");
        }
        return string.Join(", ", parts);
    }
}
