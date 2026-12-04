using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModularSandbox.Game;

// CONTRACT. Owner: game-core agent. Signatures are fixed; members may be added.
// Pure C# (no Godot types), so it can be unit-tested in a console project (tools/CoreTests).

/// <summary>One item type from data/items.json (concept 6.2/6.7: items are data).</summary>
public sealed class ItemDef
{
    public const string CategoryTool = "tool";
    public const string CategoryResource = "resource";
    public const string CategorySeed = "seed";

    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>"resource", "tool" or "seed".</summary>
    public string Category { get; set; } = "resource";
    public int StackSize { get; set; } = 50;
    /// <summary>File name inside res://assets/icons/ (PNG, 128×128).</summary>
    public string Icon { get; set; } = "";
    /// <summary>Tool class this item serves as ("axe", "pickaxe"), or null.</summary>
    public string ToolClass { get; set; }
    /// <summary>Work speed multiplier of a tool (stone tools = 1).</summary>
    public float ToolPower { get; set; } = 1f;

    [JsonIgnore] public bool IsTool => !string.IsNullOrEmpty(ToolClass);
}

/// <summary>
/// All item definitions. Unknown ids: Get returns null, StackSizeOf returns 1.
/// Thread-safe for reading: a load swaps in a complete new snapshot.
/// </summary>
public static class ItemDatabase
{
    sealed record Snapshot(Dictionary<string, ItemDef> ById, ReadOnlyCollection<ItemDef> List);

    static volatile Snapshot _data = new(new Dictionary<string, ItemDef>(StringComparer.Ordinal), new List<ItemDef>().AsReadOnly());

    public static IReadOnlyCollection<ItemDef> All => _data.List;

    /// <summary>Non-fatal problems of the last <see cref="LoadFromJson"/> (skipped or corrected entries).</summary>
    public static IReadOnlyList<string> Warnings { get; private set; } = Array.Empty<string>();

    /// <summary>
    /// Replaces all definitions with the content of an items.json document: an array of items or
    /// {"items": [...]}. Malformed JSON throws <see cref="JsonException"/> and keeps the old definitions;
    /// bad single entries are skipped or corrected and listed in <see cref="Warnings"/>.
    /// A later entry with the same id replaces the earlier one (mods may override).
    /// </summary>
    public static void LoadFromJson(string json)
    {
        var warnings = new List<string>();
        var defs = GameJson.ReadList<ItemDef>(json, "items", warnings);
        var byId = new Dictionary<string, ItemDef>(StringComparer.Ordinal);
        var order = new List<ItemDef>();
        foreach (var def in defs)
        {
            if (string.IsNullOrWhiteSpace(def.Id))
            {
                warnings.Add("item without id skipped");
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

    public static ItemDef Get(string id) =>
        id != null && _data.ById.TryGetValue(id, out var def) ? def : null;

    public static string NameOf(string id) => Get(id)?.Name ?? id;

    public static int StackSizeOf(string id) => Get(id)?.StackSize ?? 1;

    static void Normalize(ItemDef def, List<string> warnings)
    {
        def.Id = def.Id.Trim();
        if (string.IsNullOrWhiteSpace(def.Name)) def.Name = def.Id;
        def.Description ??= "";
        def.Icon ??= "";
        def.Category = string.IsNullOrWhiteSpace(def.Category) ? ItemDef.CategoryResource : def.Category.Trim().ToLowerInvariant();
        if (def.Category is not (ItemDef.CategoryTool or ItemDef.CategoryResource or ItemDef.CategorySeed))
            warnings.Add($"{def.Id}: unknown category \"{def.Category}\" (sorted last)");
        if (def.StackSize < 1)
        {
            warnings.Add($"{def.Id}: stackSize {def.StackSize} < 1, using 1");
            def.StackSize = 1;
        }
        if (string.IsNullOrWhiteSpace(def.ToolClass)) def.ToolClass = null;
        else def.ToolClass = def.ToolClass.Trim().ToLowerInvariant();
        if (!(def.ToolPower > 0f) || float.IsInfinity(def.ToolPower))
        {
            warnings.Add($"{def.Id}: toolPower {def.ToolPower} invalid, using 1");
            def.ToolPower = 1f;
        }
    }
}

/// <summary>A stack in a slot. Empty when Count &lt;= 0 or Item is null/empty.</summary>
public readonly record struct ItemStack(string Item, int Count)
{
    public static readonly ItemStack Empty = new(null, 0);
    public bool IsEmpty => Count <= 0 || string.IsNullOrEmpty(Item);
}

/// <summary>Serialised slot (players/local.json, item piles).</summary>
public sealed class SlotData
{
    public int Slot { get; set; }
    public string Item { get; set; } = "";
    public int Count { get; set; }
}

/// <summary>
/// Slot inventory (concept 6.7, E20): fixed number of slots, each holds one stack up to the
/// item's stack size; larger amounts use several slots. Raises Changed once after every public
/// call that changed the content (never when nothing changed). Main thread only.
/// </summary>
public sealed class Inventory
{
    readonly ItemStack[] _slots;

    public Inventory(int slotCount)
    {
        if (slotCount < 0) throw new ArgumentOutOfRangeException(nameof(slotCount), "slot count must not be negative");
        _slots = new ItemStack[slotCount];
        Array.Fill(_slots, ItemStack.Empty);
    }

    public int SlotCount => _slots.Length;

    /// <summary>Stack in a slot; <see cref="ItemStack.Empty"/> for empty or out-of-range slots.</summary>
    public ItemStack this[int slot] => InRange(slot) ? _slots[slot] : ItemStack.Empty;

    public event Action Changed;

    /// <summary>True when nothing at all can be added: no empty slot and every stack is at its stack size.</summary>
    public bool IsFull
    {
        get
        {
            foreach (var s in _slots)
            {
                if (s.IsEmpty || s.Count < StackSize(s.Item)) return false;
            }
            return true;
        }
    }

    /// <summary>Adds items: tops up existing stacks first, then fills empty slots in order. Returns the amount that did not fit.</summary>
    public int Add(string item, int count)
    {
        if (count <= 0) return 0;
        if (string.IsNullOrEmpty(item)) return count;
        int size = StackSize(item);
        int left = count;
        for (int i = 0; i < _slots.Length && left > 0; i++)
        {
            var s = _slots[i];
            if (s.IsEmpty || s.Item != item || s.Count >= size) continue;
            int put = Math.Min(left, size - s.Count);
            _slots[i] = new ItemStack(item, s.Count + put);
            left -= put;
        }
        for (int i = 0; i < _slots.Length && left > 0; i++)
        {
            if (!_slots[i].IsEmpty) continue;
            int put = Math.Min(left, size);
            _slots[i] = new ItemStack(item, put);
            left -= put;
        }
        if (left != count) RaiseChanged();
        return left;
    }

    /// <summary>How many of this item would still fit.</summary>
    public int SpaceFor(string item)
    {
        if (string.IsNullOrEmpty(item)) return 0;
        int size = StackSize(item);
        long space = 0;
        foreach (var s in _slots)
        {
            if (s.IsEmpty) space += size;
            else if (s.Item == item && s.Count < size) space += size - s.Count;
        }
        return (int)Math.Min(space, int.MaxValue);
    }

    /// <summary>Removes up to count (from the last stacks first). Returns the amount removed.</summary>
    public int Remove(string item, int count)
    {
        if (count <= 0 || string.IsNullOrEmpty(item)) return 0;
        int left = count;
        for (int i = _slots.Length - 1; i >= 0 && left > 0; i--)
        {
            var s = _slots[i];
            if (s.IsEmpty || s.Item != item) continue;
            int take = Math.Min(left, s.Count);
            _slots[i] = s.Count - take > 0 ? new ItemStack(item, s.Count - take) : ItemStack.Empty;
            left -= take;
        }
        int removed = count - left;
        if (removed > 0) RaiseChanged();
        return removed;
    }

    public int Count(string item)
    {
        if (string.IsNullOrEmpty(item)) return 0;
        long total = 0;
        foreach (var s in _slots)
        {
            if (!s.IsEmpty && s.Item == item) total += s.Count;
        }
        return (int)Math.Min(total, int.MaxValue);
    }

    /// <summary>
    /// Drag and drop: same item merges up to the stack size (rest stays in 'from'), otherwise the slots swap.
    /// Moving onto an empty slot moves the whole stack. Same item onto a full stack: nothing happens.
    /// </summary>
    public void MoveOrMerge(int from, int to)
    {
        if (!InRange(from) || !InRange(to) || from == to) return;
        var a = _slots[from];
        if (a.IsEmpty) return;
        var b = _slots[to];
        if (!b.IsEmpty && b.Item == a.Item)
        {
            int move = Math.Min(a.Count, StackSize(a.Item) - b.Count);
            if (move <= 0) return;
            _slots[to] = new ItemStack(a.Item, b.Count + move);
            _slots[from] = a.Count - move > 0 ? new ItemStack(a.Item, a.Count - move) : ItemStack.Empty;
        }
        else
        {
            _slots[to] = a;
            _slots[from] = b.IsEmpty ? ItemStack.Empty : b;
        }
        RaiseChanged();
    }

    /// <summary>Moves half of a stack (rounded down) into the first empty slot. False if not possible.</summary>
    public bool Split(int slot)
    {
        if (!InRange(slot)) return false;
        var s = _slots[slot];
        if (s.IsEmpty || s.Count < 2) return false;
        int empty = FirstEmptySlot();
        if (empty < 0) return false;
        int half = s.Count / 2;
        _slots[empty] = new ItemStack(s.Item, half);
        _slots[slot] = new ItemStack(s.Item, s.Count - half);
        RaiseChanged();
        return true;
    }

    /// <summary>Empties a slot and returns what was in it.</summary>
    public ItemStack TakeSlot(int slot)
    {
        if (!InRange(slot)) return ItemStack.Empty;
        var s = _slots[slot];
        if (s.IsEmpty) return ItemStack.Empty;
        _slots[slot] = ItemStack.Empty;
        RaiseChanged();
        return s;
    }

    /// <summary>
    /// Merges partial stacks and orders slots: tools, then resources, then seeds, unknown items last;
    /// by name inside a group (ordinal, ignoring case), then by id. Full stacks come before the rest.
    /// Never needs more slots than before (oversized stacks from older data are kept together).
    /// </summary>
    public void Sort()
    {
        var totals = new Dictionary<string, (long Total, int Stacks)>(StringComparer.Ordinal);
        foreach (var s in _slots)
        {
            if (s.IsEmpty) continue;
            totals.TryGetValue(s.Item, out var t);
            totals[s.Item] = (t.Total + s.Count, t.Stacks + 1);
        }

        var order = totals.Keys
            .OrderBy(SortGroup)
            .ThenBy(id => ItemDatabase.NameOf(id), StringComparer.OrdinalIgnoreCase)
            .ThenBy(id => id, StringComparer.Ordinal)
            .ToList();

        var result = new ItemStack[_slots.Length];
        Array.Fill(result, ItemStack.Empty);
        int next = 0;
        foreach (var item in order)
        {
            var (total, stacks) = totals[item];
            int size = StackSize(item);
            long needed = (total + size - 1) / size;
            int pieces = (int)Math.Min(stacks, needed); // never more slots than the item used before
            for (int k = 0; k < pieces; k++)
            {
                long count = k < pieces - 1 ? size : total - (long)size * (pieces - 1);
                result[next++] = new ItemStack(item, (int)Math.Min(count, int.MaxValue));
            }
        }

        if (result.AsSpan().SequenceEqual(_slots)) return;
        Array.Copy(result, _slots, _slots.Length);
        RaiseChanged();
    }

    /// <summary>Best tool of a class held anywhere in the inventory (highest ToolPower), or null.</summary>
    public ItemDef BestTool(string toolClass)
    {
        if (string.IsNullOrEmpty(toolClass)) return null;
        ItemDef best = null;
        foreach (var s in _slots)
        {
            if (s.IsEmpty) continue;
            var def = ItemDatabase.Get(s.Item);
            if (def == null || !string.Equals(def.ToolClass, toolClass, StringComparison.OrdinalIgnoreCase)) continue;
            if (best == null || def.ToolPower > best.ToolPower) best = def;
        }
        return best;
    }

    /// <summary>Index of the first empty slot, or -1.</summary>
    public int FirstEmptySlot()
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].IsEmpty) return i;
        }
        return -1;
    }

    /// <summary>Non-empty slots in slot order.</summary>
    public List<SlotData> ToData()
    {
        var list = new List<SlotData>();
        for (int i = 0; i < _slots.Length; i++)
        {
            var s = _slots[i];
            if (!s.IsEmpty) list.Add(new SlotData { Slot = i, Item = s.Item, Count = s.Count });
        }
        return list;
    }

    /// <summary>
    /// Replaces the content. Unknown items are kept (so mods can be re-enabled); slots out of range
    /// and empty entries are ignored; counts above the stack size are kept as they are.
    /// If a slot appears twice, the later entry wins.
    /// </summary>
    public void LoadData(IEnumerable<SlotData> data)
    {
        var result = new ItemStack[_slots.Length];
        Array.Fill(result, ItemStack.Empty);
        if (data != null)
        {
            foreach (var d in data)
            {
                if (d == null || !InRange(d.Slot) || string.IsNullOrEmpty(d.Item) || d.Count <= 0) continue;
                result[d.Slot] = new ItemStack(d.Item, d.Count);
            }
        }
        if (result.AsSpan().SequenceEqual(_slots)) return;
        Array.Copy(result, _slots, _slots.Length);
        RaiseChanged();
    }

    bool InRange(int slot) => slot >= 0 && slot < _slots.Length;

    static int StackSize(string item) => Math.Max(1, ItemDatabase.StackSizeOf(item));

    static int SortGroup(string item) => ItemDatabase.Get(item)?.Category switch
    {
        ItemDef.CategoryTool => 0,
        ItemDef.CategoryResource => 1,
        ItemDef.CategorySeed => 2,
        _ => 3,
    };

    void RaiseChanged() => Changed?.Invoke();
}

/// <summary>Global numbers from data/balancing.json (K50). World settings act as multipliers later.</summary>
public sealed class Balancing
{
    public const string ModeExhaustible = "exhaustible";
    public const string ModeUnlimited = "unlimited";

    public int InventorySlots { get; set; } = 24;
    /// <summary>Extra reach in metres beyond the figure radius plus the node radius.</summary>
    public float GatherReach { get; set; } = 0.7f;
    /// <summary>Item piles within this distance are picked up automatically.</summary>
    public float PickupRadius { get; set; } = 1.3f;
    public float RegenMultiplier { get; set; } = 1f;
    /// <summary>"exhaustible" (default) or "unlimited" (nodes never deplete, concept 6.8).</summary>
    public string ResourceMode { get; set; } = "exhaustible";
    /// <summary>Items a new character starts with.</summary>
    public List<SlotData> StartKit { get; set; } = new();

    /// <summary>True for resource mode "unlimited" (also accepts the German "unbegrenzt").</summary>
    [JsonIgnore]
    public bool UnlimitedResources =>
        string.Equals(ResourceMode, ModeUnlimited, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(ResourceMode, "unbegrenzt", StringComparison.OrdinalIgnoreCase);

    public static Balancing Current { get; set; } = new();

    /// <summary>
    /// Parses a balancing.json document (missing keys keep their defaults, invalid numbers are
    /// replaced by defaults). Empty text gives the defaults; malformed JSON throws <see cref="JsonException"/>.
    /// </summary>
    public static Balancing FromJson(string json)
    {
        string text = GameJson.StripBom(json);
        if (string.IsNullOrWhiteSpace(text)) return new Balancing();
        var b = JsonSerializer.Deserialize<Balancing>(text, GameJson.Read) ?? new Balancing();
        b.Sanitize();
        return b;
    }

    void Sanitize()
    {
        var d = new Balancing();
        if (InventorySlots < 1 || InventorySlots > 1000) InventorySlots = d.InventorySlots;
        if (!(GatherReach >= 0f) || float.IsInfinity(GatherReach)) GatherReach = d.GatherReach;
        if (!(PickupRadius >= 0f) || float.IsInfinity(PickupRadius)) PickupRadius = d.PickupRadius;
        if (!(RegenMultiplier >= 0f) || float.IsInfinity(RegenMultiplier)) RegenMultiplier = d.RegenMultiplier;
        ResourceMode = string.IsNullOrWhiteSpace(ResourceMode) ? ModeExhaustible : ResourceMode.Trim().ToLowerInvariant();
        StartKit = (StartKit ?? new List<SlotData>())
            .Where(s => s != null && !string.IsNullOrEmpty(s.Item) && s.Count > 0)
            .ToList();
    }
}
