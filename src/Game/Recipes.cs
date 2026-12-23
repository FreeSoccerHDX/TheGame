using System;
using System.Collections.Generic;
using System.Linq;
using System.Collections.ObjectModel;
using System.Text.Json;

namespace Gnomeworks.Game;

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
    /// <summary>
    /// Crafting station the recipe needs nearby ("workbench", "campfire"; BuildingDef.Station), or
    /// null for a recipe made by hand. Station recipes are never handcrafted (Handcraft is forced false).
    /// </summary>
    public string Station { get; set; }

    /// <summary>Item shown for the recipe (first output), or null.</summary>
    public string MainOutput => Outputs.Count > 0 ? Outputs[0].Item : null;

    /// <summary>Display name: <see cref="Name"/> or the name of the first output item.</summary>
    public string DisplayName => !string.IsNullOrWhiteSpace(Name) ? Name : ItemDatabase.NameOf(MainOutput ?? Id);

    /// <summary>Seconds per unit when made by hand.</summary>
    public double HandcraftSeconds => Math.Max(RecipeDatabase.MinDuration, Duration * RecipeDatabase.HandcraftMultiplier);

    /// <summary>True if the recipe needs a crafting station nearby.</summary>
    public bool NeedsStation => !string.IsNullOrEmpty(Station);

    /// <summary>Seconds per unit as the queue uses them: at a station Duration × <see cref="RecipeDatabase.StationMultiplier"/>, by hand <see cref="HandcraftSeconds"/>.</summary>
    public double CraftSeconds => NeedsStation
        ? Math.Max(RecipeDatabase.MinDuration, Duration * RecipeDatabase.StationMultiplier)
        : HandcraftSeconds;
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
    /// <summary>Stations (workbench, campfire) work at speed 1: Duration × 1.</summary>
    public const float StationMultiplier = 1f;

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
        def.Station = string.IsNullOrWhiteSpace(def.Station) ? null : def.Station.Trim();
        if (def.Station != null) def.Handcraft = false;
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
    public static Dictionary<string, int> FreeAfterQueue(Inventory inventory, IEnumerable<CraftJob> jobs, bool firstHeld = false)
    {
        var pool = Counts(inventory);
        if (jobs == null) return pool;
        bool first = true;
        foreach (var job in jobs)
        {
            var recipe = RecipeDatabase.Get(job?.RecipeId);
            int held = first && firstHeld ? 1 : 0; // 0.36: the running unit's ingredients are already out of the inventory
            first = false;
            if (recipe == null || job.Count - held <= 0) continue;
            int units = Math.Min(job.Count - held, MaxUnits(recipe, pool));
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
            if (missing > 0) parts.Add($"{ItemDatabase.Amount(i.Item, missing)}");
        }
        return string.Join(", ", parts);
    }
}

/// <summary>
/// Where crafting stations are (roadmap stage 21): shared by the authority (with slack for movement
/// latency) and the crafting window. Distances go from the player to the centre of the station's
/// footprint. Godot-free.
/// </summary>
public static class StationRules
{
    /// <summary>A station counts as near within this distance (metres) of the footprint centre.</summary>
    public const double Range = 4.0;

    /// <summary>German name of a station ("Werkbank", "Lagerfeuer").</summary>
    public static string Name(string station) => station switch
    {
        "workbench" => "Werkbank",
        "campfire" => "Lagerfeuer",
        WeaponRules.BenchStation => "Waffenwerkbank", // 0.34
        _ => station ?? "",
    };

    /// <summary>"Dafür brauchst du eine Werkbank in der Nähe" / "… ein Lagerfeuer …".</summary>
    public static string NeedText(string station) => station switch
    {
        "campfire" => "Dafür brauchst du ein Lagerfeuer in der Nähe",
        "workbench" => "Dafür brauchst du eine Werkbank in der Nähe",
        WeaponRules.BenchStation => BenchText(), // 0.34; 0.49: research and building from the data
        _ => $"Dafür brauchst du „{Name(station)}“ in der Nähe",
    };

    static string BenchText()
    {
        const string need = "Dafür brauchst du eine Waffenwerkbank in der Nähe";
        var bench = BuildingDatabase.All.FirstOrDefault(b => b.Station == WeaponRules.BenchStation);
        if (bench?.Requires is not { Count: > 0 } requires || TechDatabase.Get(requires[0]) is not { } tech) return need;
        return $"Dafür brauchst du eine Waffenwerkbank in der Nähe (Forschung „{tech.Name}“, Gebäude „{BuildingDatabase.Get(TechRules.BuildingOf(tech.Id))?.Name}“)";
    }

    /// <summary>Centre of a building's footprint in world coordinates (rotation 1 and 3 swap the sizes).</summary>
    public static (double X, double Z) Center(Building b, BuildingDef def)
    {
        int w = def?.SizeX ?? 1, d = def?.SizeZ ?? 1;
        if ((b.Rotation & 1) == 1) (w, d) = (d, w);
        return (b.X + w / 2.0, b.Z + d / 2.0);
    }

    /// <summary>Distance from (x, z) to the building's footprint centre.</summary>
    public static double Distance(Building b, double x, double z)
    {
        var (cx, cz) = Center(b, BuildingDatabase.Get(b?.Def));
        double dx = cx - x, dz = cz - z;
        return Math.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>Nearest building providing the station within <see cref="Range"/> + <paramref name="slack"/> of (x, z), or null.</summary>
    public static Building Nearest(BuildingStore store, string station, double x, double z, double slack = 0)
    {
        if (store == null || string.IsNullOrEmpty(station)) return null;
        Building best = null;
        double bestDistance = Range + slack;
        foreach (var b in store.All)
        {
            var def = BuildingDatabase.Get(b.Def);
            if (def == null || def.Station != station) continue;
            double d = Distance(b, x, z);
            if (d <= bestDistance)
            {
                best = b;
                bestDistance = d;
            }
        }
        return best;
    }

    /// <summary>True if the recipe can be made at (x, z): no station needed, or such a station is near.</summary>
    public static bool Available(RecipeDef recipe, BuildingStore store, double x, double z, double slack = 0) =>
        recipe != null && (!recipe.NeedsStation || Nearest(store, recipe.Station, x, z, slack) != null);
}
