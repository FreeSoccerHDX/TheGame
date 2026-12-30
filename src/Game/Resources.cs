using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using Gnomeworks.World;

namespace Gnomeworks.Game;

// CONTRACT. Owner: game-core agent. Signatures are fixed; members may be added.
// Pure C# (uses Gnomeworks.World.SplitMix64 from Noise.cs, which is pure C#).

public enum ResourceKind : byte
{
    Tree = 0,
    Rock = 1,
}

/// <summary>
/// Stable id of a natural resource node: the decoration grid cell that places it
/// (DecorRules: trees on a 4 m grid, rocks on an 8 m grid). Same seed → same ids.
/// </summary>
public readonly record struct ResourceId(ResourceKind Kind, long GX, long GZ)
{
    public const int TreeGrid = 4, RockGrid = 8;
    /// <summary>Edge of a save region in metres (16 × 16 chunks).</summary>
    public const int RegionSize = 512;

    public int Grid => Kind == ResourceKind.Tree ? TreeGrid : RockGrid;
    public long RegionX => FloorDiv(GX * Grid, RegionSize);
    public long RegionZ => FloorDiv(GZ * Grid, RegionSize);

    /// <summary>World X of the grid cell's origin (west edge) in metres.</summary>
    public long CellX => GX * Grid;
    /// <summary>World Z of the grid cell's origin (north edge) in metres.</summary>
    public long CellZ => GZ * Grid;

    /// <summary>"T:12,-7" or "R:3,4".</summary>
    public override string ToString() => $"{(Kind == ResourceKind.Tree ? 'T' : 'R')}:{GX},{GZ}";

    /// <summary>Parses the text of <see cref="ToString"/> ("T:12,-7", "R:3,4"; spaces around parts allowed).</summary>
    public static bool TryParse(string text, out ResourceId id)
    {
        id = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var span = text.AsSpan().Trim();
        if (span.Length < 5 || span[1] != ':') return false;
        ResourceKind kind;
        switch (span[0])
        {
            case 'T': case 't': kind = ResourceKind.Tree; break;
            case 'R': case 'r': kind = ResourceKind.Rock; break;
            default: return false;
        }
        var rest = span.Slice(2);
        int comma = rest.IndexOf(',');
        if (comma <= 0) return false;
        const NumberStyles style = NumberStyles.AllowLeadingSign | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite;
        if (!long.TryParse(rest.Slice(0, comma), style, CultureInfo.InvariantCulture, out long gx)) return false;
        if (!long.TryParse(rest.Slice(comma + 1), style, CultureInfo.InvariantCulture, out long gz)) return false;
        id = new ResourceId(kind, gx, gz);
        return true;
    }

    static long FloorDiv(long a, long b) => a >= 0 ? a / b : -((-a + b - 1) / b);
}

public sealed class DropDef
{
    public string Item { get; set; } = "";
    public int Min { get; set; } = 1;
    public int Max { get; set; } = 1;
    /// <summary>0..1, rolled once per drop entry.</summary>
    public float Chance { get; set; } = 1f;
    /// <summary>0.52.1: the chance when a worker does the job (null = <see cref="Chance"/>, the hero's).</summary>
    public float? WorkerChance { get; set; }
}

/// <summary>One harvestable resource type from data/resources.json.</summary>
public sealed class ResourceDef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Verb for the UI, e.g. "fällen", "abbauen".</summary>
    public string Verb { get; set; } = "abbauen";
    /// <summary>Tool class required ("axe", "pickaxe").</summary>
    public string ToolClass { get; set; } = "";
    /// <summary>Seconds per harvested unit with a tool of ToolPower 1.</summary>
    public float SecondsPerUnit { get; set; } = 1f;
    /// <summary>Units of a node = max(1, round(UnitsBase + UnitsPerScale × decoration scale)).</summary>
    public float UnitsBase { get; set; } = 1f;
    public float UnitsPerScale { get; set; } = 1f;
    /// <summary>Rolled for every harvested unit.</summary>
    public List<DropDef> PerUnit { get; set; } = new();
    /// <summary>Rolled once when the node is used up (tree falls, rock crumbles).</summary>
    public List<DropDef> OnDepleted { get; set; } = new();
    /// <summary>Regeneration in units per game hour, chosen per node from the seed (concept 6.8). Trees: 0 (K18).</summary>
    public float RegenPerHourMin { get; set; }
    public float RegenPerHourMax { get; set; }
}

/// <summary>All resource definitions. Thread-safe for reading: a load swaps in a complete new snapshot.</summary>
public static class ResourceDatabase
{
    public const string BroadleafTree = "resource.tree.broadleaf";
    public const string ConiferTree = "resource.tree.conifer";
    public const string Rock = "resource.rock";

    sealed record Snapshot(Dictionary<string, ResourceDef> ById, ReadOnlyCollection<ResourceDef> List);

    static volatile Snapshot _data = new(new Dictionary<string, ResourceDef>(StringComparer.Ordinal), new List<ResourceDef>().AsReadOnly());

    public static IReadOnlyCollection<ResourceDef> All => _data.List;

    /// <summary>Non-fatal problems of the last <see cref="LoadFromJson"/> (skipped or corrected entries).</summary>
    public static IReadOnlyList<string> Warnings { get; private set; } = Array.Empty<string>();

    /// <summary>
    /// Replaces all definitions with the content of a resources.json document: an array or
    /// {"resources": [...]}. Malformed JSON throws <see cref="JsonException"/> and keeps the old
    /// definitions; bad single entries are skipped or corrected and listed in <see cref="Warnings"/>.
    /// </summary>
    public static void LoadFromJson(string json)
    {
        var warnings = new List<string>();
        var defs = GameJson.ReadList<ResourceDef>(json, "resources", warnings);
        var byId = new Dictionary<string, ResourceDef>(StringComparer.Ordinal);
        var order = new List<ResourceDef>();
        foreach (var def in defs)
        {
            if (string.IsNullOrWhiteSpace(def.Id))
            {
                warnings.Add("resource without id skipped");
                continue;
            }
            Normalize(def, warnings);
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
        _data = new Snapshot(byId, order.AsReadOnly());
        Warnings = warnings.AsReadOnly();
    }

    public static ResourceDef Get(string id) =>
        id != null && _data.ById.TryGetValue(id, out var def) ? def : null;

    static void Normalize(ResourceDef def, List<string> warnings)
    {
        def.Id = def.Id.Trim();
        if (string.IsNullOrWhiteSpace(def.Name)) def.Name = def.Id;
        def.Verb = string.IsNullOrWhiteSpace(def.Verb) ? "abbauen" : def.Verb.Trim();
        def.ToolClass = (def.ToolClass ?? "").Trim().ToLowerInvariant();
        if (!(def.SecondsPerUnit > 0f) || float.IsInfinity(def.SecondsPerUnit))
        {
            warnings.Add($"{def.Id}: secondsPerUnit {def.SecondsPerUnit} invalid, using 1");
            def.SecondsPerUnit = 1f;
        }
        if (!float.IsFinite(def.UnitsBase)) def.UnitsBase = 1f;
        if (!float.IsFinite(def.UnitsPerScale)) def.UnitsPerScale = 0f;
        if (!(def.RegenPerHourMin >= 0f) || float.IsInfinity(def.RegenPerHourMin)) def.RegenPerHourMin = 0f;
        if (!(def.RegenPerHourMax >= 0f) || float.IsInfinity(def.RegenPerHourMax)) def.RegenPerHourMax = 0f;
        if (def.RegenPerHourMax < def.RegenPerHourMin)
        {
            warnings.Add($"{def.Id}: regenPerHourMax < regenPerHourMin, swapped");
            (def.RegenPerHourMin, def.RegenPerHourMax) = (def.RegenPerHourMax, def.RegenPerHourMin);
        }
        def.PerUnit = NormalizeDrops(def.Id, "perUnit", def.PerUnit, warnings);
        def.OnDepleted = NormalizeDrops(def.Id, "onDepleted", def.OnDepleted, warnings);
    }

    static List<DropDef> NormalizeDrops(string owner, string list, List<DropDef> drops, List<string> warnings)
    {
        var result = new List<DropDef>();
        if (drops == null) return result;
        foreach (var d in drops)
        {
            if (d == null || string.IsNullOrWhiteSpace(d.Item))
            {
                warnings.Add($"{owner}.{list}: drop without item skipped");
                continue;
            }
            d.Item = d.Item.Trim();
            if (d.Min < 0) d.Min = 0;
            if (d.Max < d.Min) d.Max = d.Min;
            if (!(d.Chance >= 0f)) d.Chance = 0f;
            if (d.Chance > 1f) d.Chance = 1f;
            if (d.WorkerChance is { } w) d.WorkerChance = w >= 0f ? Math.Min(w, 1f) : 0f;
            result.Add(d);
        }
        return result;
    }
}

public static class ResourceRules
{
    /// <summary>Units of a node = max(1, round(UnitsBase + UnitsPerScale × scale)), midpoint away from zero. Null def: 1.</summary>
    public static int MaxUnits(ResourceDef def, float scale)
    {
        if (def == null) return 1;
        double units = Math.Round(def.UnitsBase + (double)def.UnitsPerScale * scale, MidpointRounding.AwayFromZero);
        if (double.IsNaN(units)) return 1;
        return (int)Math.Clamp(units, 1.0, 1_000_000.0);
    }

    /// <summary>Deterministic regeneration rate of one node: lerp(min, max, hash(seed, id)) × multiplier.</summary>
    public static float RegenPerHour(int seed, ResourceId id, ResourceDef def, float multiplier)
    {
        if (def == null) return 0f;
        double t = SplitMix64.Unit(SplitMix64.Hash(seed, id.GX, id.GZ, 31 + (int)id.Kind), 0);
        double rate = (def.RegenPerHourMin + (def.RegenPerHourMax - def.RegenPerHourMin) * t) * multiplier;
        return rate > 0.0 && double.IsFinite(rate) ? (float)rate : 0f;
    }

    /// <summary>
    /// Deterministic random source for a harvest step (seed, node, unit index): the same arguments
    /// always give the same sequence (System.Random with an explicit seed is stable across .NET versions).
    /// </summary>
    public static Random RngFor(int seed, ResourceId id, int step) => RngFor(seed, id, step, 0x57E9L);

    static Random RngFor(int seed, ResourceId id, int step, long salt)
    {
        unchecked
        {
            ulong h = SplitMix64.Hash(seed, id.GX, id.GZ, 0x5EED00L + (long)id.Kind);
            h = SplitMix64.Hash((long)h, step, (long)id.Kind, salt);
            return new Random((int)(h ^ (h >> 32)));
        }
    }

    /// <summary>Rolls drops and adds them to 'into' (same items merged into one entry).</summary>
    public static void RollDrops(IEnumerable<DropDef> drops, Random rng, List<ItemStack> into, bool worker = false)
    {
        if (drops == null || rng == null || into == null) return;
        foreach (var d in drops)
        {
            if (d == null || string.IsNullOrEmpty(d.Item)) continue;
            // Always draw both numbers so later entries keep their sequence when a chance changes.
            double roll = rng.NextDouble();
            int lo = Math.Max(0, d.Min);
            int hi = Math.Max(lo, d.Max);
            int count = hi == int.MaxValue ? rng.Next(lo, hi) : rng.Next(lo, hi + 1);
            if (roll >= (worker && d.WorkerChance is { } chance ? chance : d.Chance) || count <= 0) continue;
            AddMerged(into, d.Item, count);
        }
    }

    /// <summary>
    /// Convenience for the gathering code: drops of one harvested unit (PerUnit rolled with
    /// RngFor(seed, id, step)) plus, when <paramref name="depleted"/>, the OnDepleted drops
    /// (rolled from an independent deterministic sequence of the same seed, node and step).
    /// Any step numbering works (e.g. a running harvest counter); same inputs give the same drops.
    /// </summary>
    public static List<ItemStack> DropsFor(int seed, ResourceId id, ResourceDef def, int step, bool depleted)
    {
        var list = new List<ItemStack>();
        if (def == null) return list;
        RollDrops(def.PerUnit, RngFor(seed, id, step), list);
        if (depleted) RollDrops(def.OnDepleted, RngFor(seed, id, step, 0xDE9L), list);
        return list;
    }

    /// <summary>Seconds one unit takes with a tool of the given power (power ≤ 0 counts as 1).</summary>
    public static float SecondsPerUnit(ResourceDef def, float toolPower) =>
        def == null ? 1f : def.SecondsPerUnit / (toolPower > 0f ? toolPower : 1f);

    static void AddMerged(List<ItemStack> into, string item, int count)
    {
        for (int i = 0; i < into.Count; i++)
        {
            if (into[i].Item != item) continue;
            into[i] = new ItemStack(item, into[i].Count + count);
            return;
        }
        into.Add(new ItemStack(item, count));
    }
}
