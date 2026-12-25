using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.34 hero gear (agent D): the hero carries one weapon and three tools in fixed slots ("Waffe", "Axt", "Spitzhacke",
// "Werkzeug" for the harke, a hammer, a sickle …) that take no inventory space. They live in the Inventory object next to
// the bag slots (Inventory.Gear*), travel with InventorySyncEvent.Gear and NetPlayerState.Gear and are saved in the
// player file (PlayerState.Gear). Gathering uses the tool of the matching slot (Inventory.GearTool), fighting the weapon
// slot (CombatRules.HeroWeapon); without a weapon the hero hits with his axe or pickaxe at ToolAsWeaponFactor. A bow
// shoots only while there are arrows (item.arrows) in the bag; each shot uses one. The authority fills empty slots
// with the best fitting item of the bag (Inventory.AutoEquip: a new hero's start kit, a crafted or picked-up
// tool) unless the player emptied the slot himself (held until he equips something there again). Godot-free (CoreTests).

/// <summary>Ids, slots, numbers and German texts of the hero's weapon and tool slots.</summary>
public static class GearRules
{
    public const int Weapon = 0, Axe = 1, Pickaxe = 2, Tool = 3, SlotCount = 4;
    /// <summary>0.45: made by the Waffenschmiede for the troops; 0.52: the hero shoots the crossbow too.</summary>
    public const string Crossbow = "item.crossbow", PlateArmour = "item.plate_armour";
    public const string SteelSword = "item.steel_sword", CrystalBlade = "item.crystal_blade"; // 0.49
    public const string Sword = "item.sword", Bow = "item.bow", Arrows = "item.arrows", Spear = "item.spear";
    /// <summary>Shared with agent E (smelting): iron bars, needed for swords.</summary>
    public const string IronBar = "item.iron_bar";
    public const string BowClass = "bow", CrossbowClass = "crossbow";
    /// <summary>Damage factor of a tool used as a weapon (no weapon in the slot, or a bow without arrows).</summary>
    public const float ToolAsWeaponFactor = 0.7f;

    static readonly string[] Names = { "Waffe", "Axt", "Spitzhacke", "Werkzeug" };
    static readonly string[] Hints =
    {
        "Schwert, Speer, Bogen, Armbrust oder Keule: damit kämpft der Held.",
        "Fällt Bäume – wird beim Holzhacken von selbst benutzt.",
        "Baut Stein und Erz ab – wird beim Abbauen von selbst benutzt.",
        "Harke, Hammer, Sichel … – für die passende Arbeit.",
    };

    public const string TextEquipped = "Angelegt";
    public const string TextRemoved = "Abgelegt";
    public const string TextNotGear = "Das ist weder Waffe noch Werkzeug";
    public const string TextBagFull = "Inventar voll – der Gegenstand bleibt im Platz";
    public const string TextEmptySlot = "Der Platz ist leer";
    public const string TextNoArrows = "Keine Pfeile mehr – der Held kämpft mit seinem Werkzeug"; // 0.40: the notice adds where arrows are made
    public const string TextHint = "Waffe und Werkzeuge brauchen keinen Platz im Inventar. Werkzeuge werden bei der passenden Arbeit von selbst benutzt.";

    public static string SlotName(int slot) => slot >= 0 && slot < SlotCount ? Names[slot] : "";
    public static string SlotHint(int slot) => slot >= 0 && slot < SlotCount ? Hints[slot] : "";

    /// <summary>The gear slot an item goes into (-1 = none): weapons (Damage &gt; 0) the weapon slot, axes, pickaxes, other tools.</summary>
    public static int SlotFor(ItemDef def)
    {
        if (def == null) return -1;
        if (def.Damage > 0) return Weapon;
        if (!def.IsTool) return -1;
        return SlotOfClass(def.ToolClass);
    }

    public static int SlotFor(string item) => SlotFor(ItemDatabase.Get(item));

    /// <summary>Slot of a gathering tool class ("axe" → Axt, "pickaxe" → Spitzhacke, anything else → Werkzeug; null → -1).</summary>
    public static int SlotOfClass(string toolClass)
    {
        if (string.IsNullOrEmpty(toolClass)) return -1;
        if (string.Equals(toolClass, "axe", StringComparison.OrdinalIgnoreCase)) return Axe;
        if (string.Equals(toolClass, "pickaxe", StringComparison.OrdinalIgnoreCase)) return Pickaxe;
        return Tool;
    }

    /// <summary>A ranged weapon (bow, 0.52 crossbow): needs arrows, shoots from afar.</summary>
    public static bool IsRanged(ItemDef def) => def != null && string.Equals(def.ToolClass, BowClass, StringComparison.OrdinalIgnoreCase) || Reloads(def);

    /// <summary>0.52: has to be spanned after every shot (CrossbowRules).</summary>
    public static bool Reloads(ItemDef def) => def != null && string.Equals(def.ToolClass, CrossbowClass, StringComparison.OrdinalIgnoreCase);

    /// <summary>How good an item is for its slot (auto-equip picks the highest): weapons by damage, tools by power.</summary>
    /// <remarks>0.52: a crossbow by its damage per second: one the hero only carries to the Schießstand does not take the place of a sword.</remarks>
    public static float Rank(ItemDef def) => def == null ? 0f : def.Damage <= 0 ? def.ToolPower : Reloads(def) ? def.Damage / Math.Max(1f, def.AttackSeconds) : def.Damage;

    /// <summary>Weapons the village stock takes and troops are trained with (Waffenschmiede, carriers).</summary>
    public static bool IsVillageWeapon(string item) => item == Sword || item == Spear || item == Bow || item == Crossbow || item == PlateArmour; // 0.45: the gear of Armbrustschützen and Ritter

    /// <summary>Compact line of all four slots for logs ("Waffe=item.sword Axt=item.stone_axe …").</summary>
    public static string LogText(Inventory inv)
    {
        if (inv == null) return "";
        return string.Join(" ", Enumerable.Range(0, SlotCount).Select(i => $"{i}={(inv.Gear(i).IsEmpty ? "-" : inv.Gear(i).Item)}"));
    }
}

/// <summary>0.34: the hero's weapon and tool slots (see GearRules).</summary>
public sealed partial class Inventory
{
    readonly ItemStack[] _gear = NewGear();
    readonly bool[] _gearHold = new bool[GearRules.SlotCount];

    static ItemStack[] NewGear()
    {
        var g = new ItemStack[GearRules.SlotCount];
        Array.Fill(g, ItemStack.Empty);
        return g;
    }

    /// <summary>True once gear data was loaded or set (false = a new hero: AutoEquip fills the slots from the start kit).</summary>
    public bool GearKnown { get; private set; }

    /// <summary>The stack in a gear slot (Empty when out of range).</summary>
    public ItemStack Gear(int slot) => slot >= 0 && slot < _gear.Length ? _gear[slot] : ItemStack.Empty;

    /// <summary>True while the player emptied this slot himself (AutoEquip leaves it alone).</summary>
    public bool GearHeld(int slot) => slot >= 0 && slot < _gearHold.Length && _gearHold[slot];

    /// <summary>Puts a stack into a gear slot (tests, debug; no checks).</summary>
    public void SetGear(int slot, ItemStack stack)
    {
        if (slot < 0 || slot >= _gear.Length) return;
        GearKnown = true;
        var next = stack.IsEmpty ? ItemStack.Empty : stack with { Count = 1 };
        if (_gear[slot] == next) return;
        _gear[slot] = next;
        RaiseChanged();
    }

    /// <summary>The filled gear slots (Slot = gear index).</summary>
    public List<SlotData> GearToData()
    {
        var list = new List<SlotData>();
        for (int i = 0; i < _gear.Length; i++)
            if (!_gear[i].IsEmpty) list.Add(new SlotData { Slot = i, Item = _gear[i].Item, Count = 1, Wear = _gear[i].Wear });
        return list;
    }

    /// <summary>Replaces the gear (null = unknown, nothing changes).</summary>
    public void LoadGear(IEnumerable<SlotData> data)
    {
        if (data == null) return;
        GearKnown = true;
        var next = NewGear();
        foreach (var d in data)
        {
            if (d == null || d.Slot < 0 || d.Slot >= next.Length || string.IsNullOrEmpty(d.Item) || d.Count <= 0) continue;
            next[d.Slot] = new ItemStack(d.Item, 1) { Wear = Math.Max(0, d.Wear) };
        }
        if (next.AsSpan().SequenceEqual(_gear)) return;
        Array.Copy(next, _gear, _gear.Length);
        RaiseChanged();
    }

    /// <summary>Count of an item in the bag plus the gear slots (tours, tests).</summary>
    public int CountWithGear(string item)
    {
        int n = Count(item);
        foreach (var g in _gear) n += !g.IsEmpty && g.Item == item ? 1 : 0;
        return n;
    }

    /// <summary>Gear slot holding a tool of this class, or -1.</summary>
    public int GearSlotOf(string toolClass)
    {
        int slot = GearRules.SlotOfClass(toolClass);
        if (slot < 0) return -1;
        var s = _gear[slot];
        if (s.IsEmpty) return -1;
        var def = ItemDatabase.Get(s.Item);
        return def != null && string.Equals(def.ToolClass, toolClass, StringComparison.OrdinalIgnoreCase) ? slot : -1;
    }

    /// <summary>The tool of a class in the gear slots, or null (gathering uses only these).</summary>
    public ItemDef GearTool(string toolClass)
    {
        int slot = GearSlotOf(toolClass);
        return slot < 0 ? null : ItemDatabase.Get(_gear[slot].Item);
    }

    /// <summary>Wears a gear item by <paramref name="amount"/>; at its durability it breaks (the slot empties). True when it changed.</summary>
    public bool WearGear(int slot, int amount, out string broken)
    {
        broken = null;
        if (slot < 0 || slot >= _gear.Length || amount <= 0) return false;
        var s = _gear[slot];
        if (s.IsEmpty) return false;
        int wear = ToolWear.Apply(s.Item, s.Wear, amount);
        if (wear == s.Wear) return false;
        if (wear < 0)
        {
            broken = s.Item;
            _gear[slot] = ItemStack.Empty;
        }
        else _gear[slot] = s with { Wear = wear };
        RaiseChanged();
        return true;
    }

    /// <summary>
    /// Puts the item of a bag slot into its gear slot; what was there goes back into the bag (into that same bag slot
    /// when the stack was a single item). False if it is no gear or the old item finds no room.
    /// </summary>
    public bool EquipFromSlot(int invSlot, out int gearSlot, out string old)
    {
        gearSlot = -1;
        old = null;
        if (!InRange(invSlot)) return false;
        var s = _slots[invSlot];
        if (s.IsEmpty) return false;
        gearSlot = GearRules.SlotFor(s.Item);
        if (gearSlot < 0) return false;
        var prev = _gear[gearSlot];
        old = prev.IsEmpty ? null : prev.Item;
        var one = s with { Count = 1 };
        if (s.Count > 1)
        {
            if (!prev.IsEmpty && FirstEmptySlot() < 0 && SpaceFor(prev.Item) < 1) return false;
            _slots[invSlot] = s with { Count = s.Count - 1 };
            _gear[gearSlot] = one;
            if (!prev.IsEmpty)
            {
                int empty = FirstEmptySlot();
                if (prev.Wear != 0 && empty >= 0) _slots[empty] = prev;
                else AddQuiet(prev);
            }
        }
        else
        {
            _slots[invSlot] = prev.IsEmpty ? ItemStack.Empty : prev;
            _gear[gearSlot] = one;
        }
        _gearHold[gearSlot] = false;
        GearKnown = true;
        RaiseChanged();
        return true;
    }

    /// <summary>Takes a gear item back into the bag (keeps its wear); the slot stays empty until the player equips again. False if the bag is full.</summary>
    public bool UnequipGear(int slot)
    {
        if (slot < 0 || slot >= _gear.Length || _gear[slot].IsEmpty) return false;
        var s = _gear[slot];
        int empty = FirstEmptySlot();
        if (s.Wear != 0 || SpaceFor(s.Item) < 1)
        {
            if (empty < 0) return false;
            _slots[empty] = s;
        }
        else AddQuiet(s);
        _gear[slot] = ItemStack.Empty;
        _gearHold[slot] = true;
        GearKnown = true;
        RaiseChanged();
        return true;
    }

    /// <summary>
    /// Fills every empty gear slot the player did not empty himself with the best fitting item of the bag (highest
    /// damage or tool power, the less worn one first). Marks the gear as known. Returns the number of items moved.
    /// </summary>
    public int AutoEquip()
    {
        GearKnown = true;
        int moved = 0;
        for (int g = 0; g < _gear.Length; g++)
        {
            if (!_gear[g].IsEmpty || _gearHold[g]) continue;
            int best = -1;
            float rank = float.MinValue;
            int wear = int.MaxValue;
            for (int i = 0; i < _slots.Length; i++)
            {
                var s = _slots[i];
                if (s.IsEmpty) continue;
                var def = ItemDatabase.Get(s.Item);
                if (GearRules.SlotFor(def) != g) continue;
                float r = GearRules.Rank(def);
                if (r > rank || (r == rank && s.Wear < wear))
                {
                    best = i;
                    rank = r;
                    wear = s.Wear;
                }
            }
            if (best < 0) continue;
            var take = _slots[best];
            _gear[g] = take with { Count = 1 };
            _slots[best] = take.Count > 1 ? take with { Count = take.Count - 1 } : ItemStack.Empty;
            moved++;
        }
        if (moved > 0) RaiseChanged();
        return moved;
    }

    /// <summary>Add without raising Changed (the caller raises once).</summary>
    void AddQuiet(ItemStack s)
    {
        int size = StackSize(s.Item);
        int left = s.Count;
        for (int i = 0; i < _slots.Length && left > 0; i++)
        {
            var t = _slots[i];
            if (t.IsEmpty || t.Item != s.Item || t.Count >= size || t.Wear != 0) continue;
            int put = Math.Min(left, size - t.Count);
            _slots[i] = t with { Count = t.Count + put };
            left -= put;
        }
        for (int i = 0; i < _slots.Length && left > 0; i++)
        {
            if (!_slots[i].IsEmpty) continue;
            int put = Math.Min(left, size);
            _slots[i] = new ItemStack(s.Item, put) { Wear = s.Wear };
            left -= put;
        }
    }
}
