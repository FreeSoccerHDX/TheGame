using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace ModularSandbox.Game;

// 0.16 hero equipment (roadmap stage 39): items with "category": "equipment" in data/items.json, their slot and
// modifiers in data/equipment.json. Equipped items are part of the hero's progress (HeroProgress, saved per
// player in entities/heroes.json) and feed the modifier pipeline as sources of kind Equipment. The weapon is
// not a slot: the hero always fights with the best weapon of his inventory (CombatRules.HeroWeapon) – the
// character window shows it next to the slots. 0.34: the weapon is in the hero's weapon slot (GearRules, HeroGear.cs). Godot-free, used by the authority, the client and the tests.

/// <summary>One equipment slot ("head" = Kopf …).</summary>
public sealed class EquipSlotDef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
}

/// <summary>What an equipment item does and where it is worn.</summary>
public sealed class EquipmentDef
{
    /// <summary>Item id in data/items.json.</summary>
    public string Item { get; set; } = "";
    /// <summary>Slot id (data/equipment.json "slots").</summary>
    public string Slot { get; set; } = "";
    public List<AttributeModifier> Modifiers { get; set; } = new();
}

/// <summary>The content of data/equipment.json.</summary>
public sealed class EquipmentData
{
    public List<EquipSlotDef> Slots { get; set; } = new();
    public List<EquipmentDef> Items { get; set; } = new();
}

/// <summary>All equipment (data/equipment.json).</summary>
public static class EquipmentDatabase
{
    static EquipmentData _data = Defaults();
    static Dictionary<string, EquipmentDef> _byItem = new(StringComparer.Ordinal);

    public static EquipmentData Data => _data;
    public static IReadOnlyList<EquipSlotDef> Slots => _data.Slots;
    public static IReadOnlyList<EquipmentDef> All => _data.Items;
    public static IReadOnlyList<string> Warnings { get; private set; } = Array.Empty<string>();

    static EquipmentData Defaults() => new()
    {
        Slots = new List<EquipSlotDef> { new() { Id = "head", Name = "Kopf" }, new() { Id = "body", Name = "Körper" }, new() { Id = "amulet", Name = "Amulett" } },
    };

    public static EquipmentDef Get(string item) => item != null && _byItem.TryGetValue(item, out var e) ? e : null;

    public static void LoadFromJson(string json)
    {
        var warnings = new List<string>();
        var read = JsonSerializer.Deserialize<EquipmentData>(GameJson.StripBom(json), GameJson.Read) ?? new EquipmentData();
        var slots = (read.Slots ?? new List<EquipSlotDef>()).Where(s => s != null && !string.IsNullOrWhiteSpace(s.Id)).ToList();
        foreach (var s in slots)
        {
            s.Id = s.Id.Trim();
            if (string.IsNullOrWhiteSpace(s.Name)) s.Name = s.Id;
        }
        slots = slots.GroupBy(s => s.Id).Select(g => g.Last()).Take(8).ToList();
        if (slots.Count == 0) slots = Defaults().Slots;
        var byItem = new Dictionary<string, EquipmentDef>(StringComparer.Ordinal);
        var list = new List<EquipmentDef>();
        foreach (var e in read.Items ?? new List<EquipmentDef>())
        {
            if (e == null || string.IsNullOrWhiteSpace(e.Item))
            {
                warnings.Add("equipment without item skipped");
                continue;
            }
            e.Item = e.Item.Trim();
            e.Slot = e.Slot?.Trim() ?? "";
            if (!slots.Any(s => s.Id == e.Slot))
            {
                warnings.Add($"{e.Item}: unknown slot \"{e.Slot}\" (skipped)");
                continue;
            }
            e.Modifiers = (e.Modifiers ?? new List<AttributeModifier>()).Where(m => m != null && !string.IsNullOrWhiteSpace(m.Attribute) && double.IsFinite(m.Value)).ToList();
            foreach (var m in e.Modifiers)
                if (ModifierPipeline.ParseOp(m.Op) == null) warnings.Add($"{e.Item}: unknown op \"{m.Op}\" (percent used)");
            if (byItem.TryGetValue(e.Item, out var old)) list.Remove(old);
            byItem[e.Item] = e;
            list.Add(e);
        }
        _data = new EquipmentData { Slots = slots, Items = list };
        _byItem = byItem;
        Warnings = warnings;
    }
}

/// <summary>Rules of equipment shared by the authority, the client windows and the tests.</summary>
public static class EquipmentRules
{
    public const string TextEquipped = "Angelegt";
    public const string TextRemoved = "Abgelegt";
    public const string TextNotEquipment = "Das kann der Held nicht anlegen";
    public const string TextInventoryFull = "Inventar voll – der Gegenstand bleibt angelegt";
    public const string TextWeapon = "Waffe";
    public const string TextWeaponHint = "Der Held kämpft mit der Waffe in seinem Waffenplatz.";

    public static int SlotCount => EquipmentDatabase.Slots.Count;

    public static bool IsEquipment(string item) => EquipmentDatabase.Get(item) != null;

    /// <summary>Index of the slot an item is worn in, or -1.</summary>
    public static int SlotOf(string item)
    {
        var e = EquipmentDatabase.Get(item);
        if (e == null) return -1;
        for (int i = 0; i < EquipmentDatabase.Slots.Count; i++)
            if (EquipmentDatabase.Slots[i].Id == e.Slot) return i;
        return -1;
    }

    public static string SlotName(int index) => index >= 0 && index < SlotCount ? EquipmentDatabase.Slots[index].Name : "";

    /// <summary>One source per worn item ("Fellkappe (Kopf)"); every item counts fully.</summary>
    public static List<ModifierSource> Sources(IReadOnlyList<string> equipped)
    {
        var list = new List<ModifierSource>();
        if (equipped == null) return list;
        for (int i = 0; i < equipped.Count; i++)
        {
            var e = EquipmentDatabase.Get(equipped[i]);
            if (e == null) continue;
            list.Add(new ModifierSource
            {
                Id = $"equip.{i + 1}", Kind = SourceKind.Equipment, Name = $"{ItemDatabase.NameOf(e.Item)} ({SlotName(i)})",
                Modifiers = e.Modifiers, Stacking = StackRule.Unlimited,
            });
        }
        return list;
    }

    /// <summary>"Rüstung +6" lines of an item.</summary>
    public static List<string> EffectLines(string item) => SkillRules.ModifierLines(EquipmentDatabase.Get(item)?.Modifiers);

    /// <summary>Tooltip text: slot and effects (German).</summary>
    public static string TooltipText(string item)
    {
        int slot = SlotOf(item);
        if (slot < 0) return "";
        var sb = new StringBuilder();
        sb.Append("Ausrüstung · ").Append(SlotName(slot));
        foreach (var l in EffectLines(item)) sb.Append('\n').Append("Wirkung: ").Append(l);
        return sb.ToString();
    }
}
