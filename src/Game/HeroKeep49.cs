using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

/// <summary>
/// 0.49: what stays with the hero when he puts "everything" away ("Alles einlagern" in the village store and in a chest)
/// while the setting "Proviant und Ausrüstung behalten" is on: one stack of every food and drink, one weapon or piece of
/// armour of each kind, one stack of arrows, his runes and the best tool of each class. The client shows the same amounts
/// before the click, the authority decides (GameAuthority.Village.cs, GameAuthority.Storage49.cs).
/// </summary>
public static class HeroKeepRules
{
    public const string TextOption = "Proviant und Ausrüstung behalten";
    public const string TextTooltip = "Beim Einlagern bleiben bei dir: von jeder Speise und jedem Getränk ein Stapel,\neine Waffe jeder Art, ein Stapel Pfeile, deine Runen und das beste Werkzeug.";

    /// <summary>How many of an item stay with the hero (at most what he has). Tools are decided per slot (<see cref="VillageRules.IsSpareTool"/>).</summary>
    public static int Keep(Inventory inv, string item, bool keepOwn)
    {
        var def = keepOwn ? ItemDatabase.Get(item) : null;
        if (inv == null || def == null) return 0;
        int have = inv.Count(item);
        if (def.Category == "rune") return have;
        if (def.Food > 0f || def.Water > 0f || item == GearRules.Arrows) return Math.Min(have, Math.Max(1, ItemDatabase.StackSizeOf(item)));
        if (def.Category == "equipment" || GearRules.IsVillageWeapon(item) || GearRules.SlotFor(def) == GearRules.Weapon) return Math.Min(have, 1);
        return 0;
    }

    /// <summary>
    /// The inventory slots "Alles einlagern" empties into a chest and how much of each (runes, provisions, weapons and
    /// tools as above). <paramref name="accepts"/> = items the building takes.
    /// </summary>
    public static List<(int Slot, int Count)> ChestPlan(Inventory inv, bool keepOwn, Func<string, bool> accepts)
    {
        var plan = new List<(int, int)>();
        if (inv == null) return plan;
        var left = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < inv.SlotCount; i++)
        {
            var s = inv[i];
            if (s.IsEmpty || accepts?.Invoke(s.Item) == false) continue;
            var def = ItemDatabase.Get(s.Item);
            if (keepOwn && def != null && def.IsTool && !GearRules.IsVillageWeapon(s.Item) && !VillageRules.IsSpareTool(inv, i)) continue; // the working tool and used ones
            if (!left.TryGetValue(s.Item, out int keep)) keep = Keep(inv, s.Item, keepOwn);
            int stays = Math.Min(keep, s.Count); // the first stacks stay where they are
            left[s.Item] = keep - stays;
            if (s.Count > stays) plan.Add((i, s.Count - stays));
        }
        return plan;
    }
}
