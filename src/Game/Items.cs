using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gnomeworks.Game;

// CONTRACT. Owner: game-core agent. Signatures are fixed; members may be added.
// Pure C# (no Godot types), so it can be unit-tested in a console project (tools/CoreTests).

/// <summary>One item type from data/items.json (concept 6.2/6.7: items are data).</summary>
public sealed class ItemDef
{
    public const string CategoryTool = "tool";
    public const string CategoryResource = "resource";
    public const string CategorySeed = "seed";
    /// <summary>Something to eat or drink (has a <see cref="Food"/> or <see cref="Water"/> value).</summary>
    public const string CategoryFood = "food";
    /// <summary>0.16: a rune for the hero's rune slots (data/runes.json).</summary>
    public const string CategoryRune = "rune";
    /// <summary>0.16: equipment the hero wears (data/equipment.json).</summary>
    public const string CategoryEquipment = "equipment";

    public string Id { get; set; } = "";
    /// <summary>Name in lists and headings ("Holz", "Steinaxt", "Bretter").</summary>
    public string Name { get; set; } = "";
    /// <summary>0.49: name with an amount other than one ("3 Steinäxte"); every item of the game has one, a mod may leave it out.</summary>
    public string Plural { get; set; }
    /// <summary>0.49: name with the amount one, only for names that are a plural already ("1 Brett").</summary>
    public string One { get; set; }
    public string Description { get; set; } = "";
    /// <summary>"tool", "food", "resource" or "seed".</summary>
    public string Category { get; set; } = "resource";
    public int StackSize { get; set; } = 50;
    /// <summary>File name inside res://assets/icons/ (PNG, 128×128).</summary>
    public string Icon { get; set; } = "";
    /// <summary>Tool class this item serves as ("axe", "pickaxe"), or null.</summary>
    public string ToolClass { get; set; }
    /// <summary>Work speed multiplier of a tool (stone tools = 1).</summary>
    public float ToolPower { get; set; } = 1f;
    /// <summary>Food points one item restores when eaten (0..PlayerVitals.Max; 0 = not food).</summary>
    public float Food { get; set; }
    /// <summary>0.52.1: how many of this item fit into a team's stores, times the usual number of its kind (1 = as many as others).</summary>
    public float StoreFactor { get; set; } = 1f;
    /// <summary>Water points one item restores when eaten or drunk (0..PlayerVitals.Max).</summary>
    public float Water { get; set; }
    /// <summary>0.13: strikes a tool lasts before it breaks (0 = never wears out). Tools with durability stack to 1.</summary>
    public int Durability { get; set; }
    /// <summary>0.14 combat: damage of one hit with this item (0 = the tool-class default, see CombatRules.HeroWeapon).</summary>
    public float Damage { get; set; }
    /// <summary>0.14 combat: seconds per swing (0 = 1 s).</summary>
    public float AttackSeconds { get; set; }
    /// <summary>0.14 combat: reach of a hit in metres beyond the figure (0 = CombatRules.DefaultReach).</summary>
    public float Reach { get; set; }
    /// <summary>0.52: so much of a target's armour does not count against hits with this weapon.</summary>
    public float ArmourPierce { get; set; }
    /// <summary>0.15 toolmaking: what a worker takes from the village stockpile to make this tool (null = workers never make it).</summary>
    public List<BuildCost> WorkerCost { get; set; }
    /// <summary>0.15: building where a worker makes this tool (null = on the spot at the stockpile).</summary>
    public string WorkerStation { get; set; }
    /// <summary>0.15: seconds a worker needs to make this tool (0 = ToolMakingRules.DefaultSeconds).</summary>
    public float WorkerSeconds { get; set; }

    /// <summary>0.13: the item wears out (tools with a durability).</summary>
    [JsonIgnore] public bool Wears => Durability > 0;
    [JsonIgnore] public bool IsTool => !string.IsNullOrEmpty(ToolClass);
    /// <summary>True if the item can be eaten or drunk (ConsumeSlotCommand).</summary>
    [JsonIgnore] public bool IsConsumable => Food > 0f || Water > 0f;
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

    /// <summary>0.49: the name that fits <paramref name="n"/> pieces ("Steinaxt", "Steinäxte").</summary>
    public static string NameFor(string id, long n)
    {
        var def = Get(id);
        if (def == null) return id;
        string special = n is 1 or -1 ? def.One : def.Plural;
        return string.IsNullOrWhiteSpace(special) ? def.Name : special;
    }

    /// <summary>0.49: "1 Steinaxt", "3 Steinäxte", "1.250 Holz".</summary>
    public static string Amount(string id, long n) => $"{Gnomeworks.Game.Plural.Number(n)} {NameFor(id, n)}";

    public static int StackSizeOf(string id) => Get(id)?.StackSize ?? 1;

    static void Normalize(ItemDef def, List<string> warnings)
    {
        def.Id = def.Id.Trim();
        if (string.IsNullOrWhiteSpace(def.Name)) def.Name = def.Id;
        def.Description ??= "";
        def.Icon ??= "";
        def.Category = string.IsNullOrWhiteSpace(def.Category) ? ItemDef.CategoryResource : def.Category.Trim().ToLowerInvariant();
        if (def.Category is not (ItemDef.CategoryTool or ItemDef.CategoryResource or ItemDef.CategorySeed or ItemDef.CategoryFood or ItemDef.CategoryRune or ItemDef.CategoryEquipment))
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
        if (def.Durability < 0)
        {
            warnings.Add($"{def.Id}: durability {def.Durability} < 0, using 0");
            def.Durability = 0;
        }
        if (def.Durability > 0 && def.StackSize > 1)
        {
            warnings.Add($"{def.Id}: items with a durability stack to 1");
            def.StackSize = 1;
        }
        if (!float.IsFinite(def.ArmourPierce) || def.ArmourPierce < 0f)
        {
            warnings.Add($"{def.Id}: armourPierce {def.ArmourPierce} invalid, using 0");
            def.ArmourPierce = 0f;
        }
        def.Food = NutritionValue(def, "food", def.Food, warnings);
        def.Water = NutritionValue(def, "water", def.Water, warnings);
    }

    /// <summary>Food or water value clamped to 0..PlayerVitals.Max (invalid numbers become 0).</summary>
    static float NutritionValue(ItemDef def, string field, float value, List<string> warnings)
    {
        if (!float.IsFinite(value) || value < 0f)
        {
            warnings.Add($"{def.Id}: {field} {value} invalid, using 0");
            return 0f;
        }
        if (value > PlayerVitals.Max)
        {
            warnings.Add($"{def.Id}: {field} {value} above {PlayerVitals.Max}, using {PlayerVitals.Max}");
            return PlayerVitals.Max;
        }
        return value;
    }
}

/// <summary>A stack in a slot. Empty when Count &lt;= 0 or Item is null/empty.</summary>
public readonly record struct ItemStack(string Item, int Count)
{
    public static readonly ItemStack Empty = new(null, 0);
    public bool IsEmpty => Count <= 0 || string.IsNullOrEmpty(Item);
    /// <summary>0.13: durability used up (tools; 0 = new). Only items with a durability (stack size 1) carry wear.</summary>
    public int Wear { get; init; }
}

/// <summary>0.13 tool durability: shared numbers and texts (inventory, worker slots, UI).</summary>
public static class ToolWear
{
    /// <summary>Durability of an item (0 = does not wear out).</summary>
    public static int Max(string item) => ItemDatabase.Get(item)?.Durability ?? 0;

    /// <summary>Durability left of a stack with this wear (0 for items that do not wear out).</summary>
    public static int Left(string item, int wear)
    {
        int max = Max(item);
        return max <= 0 ? 0 : Math.Clamp(max - Math.Max(0, wear), 0, max);
    }

    /// <summary>Share of the durability left, 0..1 (1 for items that do not wear out).</summary>
    public static float Fraction(string item, int wear)
    {
        int max = Max(item);
        return max <= 0 ? 1f : Math.Clamp((max - Math.Max(0, wear)) / (float)max, 0f, 1f);
    }

    /// <summary>"Haltbarkeit 87 / 150" (empty for items that do not wear out).</summary>
    public static string Text(string item, int wear)
    {
        int max = Max(item);
        return max <= 0 ? "" : $"Haltbarkeit {Left(item, wear)} / {max}";
    }

    /// <summary>"Steinaxt ist zerbrochen".</summary>
    public static string BrokenText(string item) => $"{ItemDatabase.NameOf(item)} ist zerbrochen";

    /// <summary>Adds wear; returns the new wear, or -1 when the item broke (wear reached the durability). Items without durability keep 0.</summary>
    public static int Apply(string item, int wear, int amount)
    {
        int max = Max(item);
        if (max <= 0 || amount <= 0) return Math.Max(0, wear);
        long w = (long)Math.Max(0, wear) + amount;
        return w >= max ? -1 : (int)w;
    }
}

/// <summary>Serialised slot (players/local.json, item piles).</summary>
public sealed class SlotData
{
    public int Slot { get; set; }
    public string Item { get; set; } = "";
    public int Count { get; set; }
    /// <summary>0.13: durability used up (tools); 0 = a new tool.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Wear { get; set; }
}

/// <summary>
/// Slot inventory (concept 6.7, E20): fixed number of slots, each holds one stack up to the
/// item's stack size; larger amounts use several slots. Raises Changed once after every public
/// call that changed the content (never when nothing changed). Main thread only.
/// </summary>
public sealed partial class Inventory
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

    /// <summary>Removes one item from exactly this slot (eating). False if the slot is empty or out of range.</summary>
    public bool TakeOne(int slot)
    {
        if (!InRange(slot)) return false;
        var s = _slots[slot];
        if (s.IsEmpty) return false;
        _slots[slot] = s.Count > 1 ? new ItemStack(s.Item, s.Count - 1) : ItemStack.Empty;
        RaiseChanged();
        return true;
    }

    /// <summary>0.32: removes up to <paramref name="count"/> from exactly this slot; returns the amount removed.</summary>
    public int RemoveFromSlot(int slot, int count)
    {
        if (!InRange(slot) || count <= 0) return 0;
        var s = _slots[slot];
        if (s.IsEmpty) return 0;
        int take = Math.Min(count, s.Count);
        _slots[slot] = s.Count - take > 0 ? s with { Count = s.Count - take } : ItemStack.Empty;
        RaiseChanged();
        return take;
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
    /// Merges partial stacks and orders slots: tools, then food, then resources, then seeds, unknown items last;
    /// by name inside a group (ordinal, ignoring case), then by id. Full stacks come before the rest.
    /// Never needs more slots than before (oversized stacks from older data are kept together).
    /// </summary>
    public void Sort()
    {
        var totals = new Dictionary<string, (long Total, int Stacks)>(StringComparer.Ordinal);
        List<ItemStack> worn = null; // 0.13: used tools keep their own slot and wear
        foreach (var s in _slots)
        {
            if (s.IsEmpty) continue;
            totals.TryGetValue(s.Item, out var t);
            if (s.Wear != 0)
            {
                (worn ??= new List<ItemStack>()).Add(s);
                totals[s.Item] = t;
                continue;
            }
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
            if (worn == null) continue;
            foreach (var w in worn.Where(w => w.Item == item).OrderBy(w => w.Wear)) result[next++] = w;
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

    /// <summary>0.13: slot of the tool <see cref="BestTool"/> returns (the first of the best), or -1.</summary>
    public int BestToolSlot(string toolClass)
    {
        if (string.IsNullOrEmpty(toolClass)) return -1;
        int best = -1;
        float power = 0f;
        for (int i = 0; i < _slots.Length; i++)
        {
            var s = _slots[i];
            if (s.IsEmpty) continue;
            var def = ItemDatabase.Get(s.Item);
            if (def == null || !string.Equals(def.ToolClass, toolClass, StringComparison.OrdinalIgnoreCase)) continue;
            if (best < 0 || def.ToolPower > power)
            {
                best = i;
                power = def.ToolPower;
            }
        }
        return best;
    }

    /// <summary>
    /// 0.13: wears the item in a slot by <paramref name="amount"/> (one per strike). At its durability
    /// the item breaks: the slot empties and <paramref name="broken"/> names the item. Items without a
    /// durability do not change. Returns true when the slot changed.
    /// </summary>
    public bool WearSlot(int slot, int amount, out string broken)
    {
        broken = null;
        if (!InRange(slot) || amount <= 0) return false;
        var s = _slots[slot];
        if (s.IsEmpty) return false;
        int wear = ToolWear.Apply(s.Item, s.Wear, amount);
        if (wear == s.Wear) return false;
        if (wear < 0)
        {
            broken = s.Item;
            _slots[slot] = s.Count > 1 ? new ItemStack(s.Item, s.Count - 1) : ItemStack.Empty;
        }
        else _slots[slot] = s with { Wear = wear };
        RaiseChanged();
        return true;
    }

    /// <summary>0.13: puts a stack with its wear into the first empty slot (used tools); unused stacks go in like <see cref="Add"/>. Returns the amount that did not fit.</summary>
    public int AddStack(ItemStack stack)
    {
        if (stack.IsEmpty) return 0;
        if (stack.Wear == 0) return Add(stack.Item, stack.Count);
        int empty = FirstEmptySlot();
        if (empty < 0) return stack.Count;
        _slots[empty] = stack;
        RaiseChanged();
        return 0;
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
            if (!s.IsEmpty) list.Add(new SlotData { Slot = i, Item = s.Item, Count = s.Count, Wear = s.Wear });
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
                result[d.Slot] = new ItemStack(d.Item, d.Count) { Wear = Math.Max(0, d.Wear) };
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
        ItemDef.CategoryFood => 1,
        ItemDef.CategoryResource => 2,
        ItemDef.CategorySeed => 3,
        _ => 4,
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

    // Hunger and thirst (roadmap stage 19).
    /// <summary>Minutes of play in which food falls from full to 0 (0 = no hunger).</summary>
    public float FoodEmptyMinutes { get; set; } = 75f;
    /// <summary>Minutes of play in which water falls from full to 0 (0 = no thirst).</summary>
    public float WaterEmptyMinutes { get; set; } = 80f; // 0.13: was 45 – thirst was too harsh at the start
    /// <summary>Below this value (food or water) the player cannot sprint and gets a warning.</summary>
    public float VitalsLowThreshold { get; set; } = 25f;
    /// <summary>Walking speed multiplier while food or water is at 0.</summary>
    public float StarvingSpeedFactor { get; set; } = 0.7f;
    /// <summary>Water points of one sip from a lake, river or the sea.</summary>
    public float DrinkAmount { get; set; } = 25f;
    /// <summary>Drinking reach in metres from the player's centre to the clicked water point.</summary>
    public float DrinkReach { get; set; } = 2.5f;

    /// <summary>Minutes in which health falls from full to 0 while food and water are both 0 (half as fast with one; 0 = no loss).</summary>
    public float HealthEmptyMinutes { get; set; } = 10f;
    /// <summary>Health points regained per minute while food and water are both above <see cref="HealthRegenAbove"/>.</summary>
    public float HealthRegenPerMinute { get; set; } = 6f;
    /// <summary>Food and water must both be above this value for health to regenerate.</summary>
    public float HealthRegenAbove { get; set; } = 50f;
    /// <summary>Health never falls below this value from hunger or thirst (no death yet).</summary>
    public float HealthMinimum { get; set; } = 1f;

    /// <summary>Real minutes of one in-game day (stage 29, day/night cycle; a new world starts at 08:00).</summary>
    public float DayMinutes { get; set; } = 24f;

    /// <summary>0.43: in-game days a player waits between founding two clans (ClanRules).</summary>
    public float ClanFoundWaitDays { get; set; } = 1f;
    /// <summary>0.43: in-game days an abandoned clan rests for its former members (later it becomes a village of its own).</summary>
    public float ClanRestDays { get; set; } = 7f;

    /// <summary>0.45: work speed bonus of a worker who slept in a house (0.1 = +10 %; Housing45.cs).</summary>
    public float HouseWorkBonus { get; set; } = 0.1f;
    /// <summary>0.45: how far (metres) the well of a large house may be.</summary>
    public float HouseWellRadius { get; set; } = 40f;

    /// <summary>Health lost per second while food and water are both 0.</summary>
    [JsonIgnore] public float HealthLossPerSecond => HealthEmptyMinutes > 0f ? PlayerVitals.Max / (HealthEmptyMinutes * 60f) : 0f;
    /// <summary>Health regained per second while well fed.</summary>
    [JsonIgnore] public float HealthRegenPerSecond => HealthRegenPerMinute / 60f;

    /// <summary>Food lost per second of play (0 when hunger is off).</summary>
    [JsonIgnore] public float FoodPerSecond => FoodEmptyMinutes > 0f ? PlayerVitals.Max / (FoodEmptyMinutes * 60f) : 0f;
    /// <summary>Water lost per second of play (0 when thirst is off).</summary>
    [JsonIgnore] public float WaterPerSecond => WaterEmptyMinutes > 0f ? PlayerVitals.Max / (WaterEmptyMinutes * 60f) : 0f;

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
        if (!(FoodEmptyMinutes >= 0f) || float.IsInfinity(FoodEmptyMinutes)) FoodEmptyMinutes = d.FoodEmptyMinutes;
        if (!(WaterEmptyMinutes >= 0f) || float.IsInfinity(WaterEmptyMinutes)) WaterEmptyMinutes = d.WaterEmptyMinutes;
        if (!(VitalsLowThreshold >= 0f) || VitalsLowThreshold > PlayerVitals.Max) VitalsLowThreshold = d.VitalsLowThreshold;
        if (!(StarvingSpeedFactor > 0f) || StarvingSpeedFactor > 1f) StarvingSpeedFactor = d.StarvingSpeedFactor;
        if (!(DrinkAmount > 0f) || DrinkAmount > PlayerVitals.Max) DrinkAmount = d.DrinkAmount;
        if (!(DrinkReach > 0f) || DrinkReach > 50f) DrinkReach = d.DrinkReach;
        if (!(HealthEmptyMinutes >= 0f) || float.IsInfinity(HealthEmptyMinutes)) HealthEmptyMinutes = d.HealthEmptyMinutes;
        if (!(HealthRegenPerMinute >= 0f) || HealthRegenPerMinute > 6000f) HealthRegenPerMinute = d.HealthRegenPerMinute;
        if (!(HealthRegenAbove >= 0f) || HealthRegenAbove > PlayerVitals.Max) HealthRegenAbove = d.HealthRegenAbove;
        if (!(HealthMinimum >= 0f) || HealthMinimum > PlayerVitals.Max) HealthMinimum = d.HealthMinimum;
        if (!(DayMinutes >= 0.1f) || DayMinutes > 100000f) DayMinutes = d.DayMinutes;
        if (!(ClanFoundWaitDays >= 0f) || ClanFoundWaitDays > 10000f) ClanFoundWaitDays = d.ClanFoundWaitDays;
        if (!(ClanRestDays >= 0f) || ClanRestDays > 10000f) ClanRestDays = d.ClanRestDays;
        ResourceMode = string.IsNullOrWhiteSpace(ResourceMode) ? ModeExhaustible : ResourceMode.Trim().ToLowerInvariant();
        StartKit = (StartKit ?? new List<SlotData>())
            .Where(s => s != null && !string.IsNullOrEmpty(s.Item) && s.Count > 0)
            .ToList();
    }
}
