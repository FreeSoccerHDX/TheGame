using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.31 (agent U): the storage of a production building as the window shows it – one entry per item (inputs left,
// products right) with the count, the stacks it fills and the most it could hold now ("63 / 90"). Before, the
// window showed the recipe slots AND the raw slot grid below (the same bread twice). Godot-free (CoreTests).

/// <summary>One item of a building's storage: count, stacks (slots) it fills, the most it can hold now, input or product.</summary>
public sealed record StockEntry(string Item, int Count, int Stacks, int Capacity, bool Input);

/// <summary>Aggregated storage view of production buildings (mill, sawmill, forester, pasture, steam engine …).</summary>
public static class BuildingStock
{
    /// <summary>
    /// The building window shows its storage as input → product entries (and no slot grid): village buildings
    /// with a storage that workers fill or empty (workers or carried inputs). Chests and machines keep their slots.
    /// </summary>
    public static bool ShowsAsFlow(BuildingDef def) =>
        def != null && def.StorageSlots > 0 && (def.WorkerSlots > 0 || def.Inputs != null) && BuildingRoleRules.RoleOf(def) == BuildingRole.Village;

    /// <summary>Items carriers bring (data "inputs", the recipe input), in data order.</summary>
    public static List<string> Inputs(BuildingDef def, Building b = null)
    {
        var list = new List<string>();
        var recipe = WorkRecipe.Of(b, def);
        if (recipe != null) list.Add(recipe.Input);
        if (recipe?.Input2 != null) list.Add(recipe.Input2); // 0.46
        if (recipe?.Input3 != null) list.Add(recipe.Input3); // 0.51
        if (FactoryRules.Is(def?.Id)) return list; // only the material of the chosen series
        foreach (var c in def?.Inputs ?? new List<BuildCost>())
            if (c != null && !string.IsNullOrEmpty(c.Item) && !list.Contains(c.Item)) list.Add(c.Item);
        return list;
    }

    /// <summary>How many of an item the storage still takes (free room in its stacks plus empty slots, of a product at most the output).</summary>
    public static int Room(Building b, BuildingDef def, string item)
    {
        int slots = UpgradeRules.StorageSlots(b, def);
        if (b == null || slots <= 0 || string.IsNullOrEmpty(item)) return 0;
        int stack = Math.Max(1, ItemDatabase.StackSizeOf(item));
        int room = 0, used = 0, held = 0;
        foreach (var s in b.Storage ?? new List<SlotData>())
        {
            if (s == null || s.Count <= 0 || string.IsNullOrEmpty(s.Item)) continue;
            used++;
            if (s.Item != item) continue;
            room += Math.Max(0, stack - s.Count);
            held += s.Count;
        }
        room += Math.Max(0, slots - used) * stack;
        // A workplace holds only a few loads of a product: then its output is full and waits for a carrier (Transport.cs).
        return TransportRules.Applies(def) && TransportRules.IsOutput(b, def, item) ? Math.Clamp(TransportRules.OutputCap(b, def) - held, 0, room) : room;
    }

    /// <summary>
    /// Inputs first (always, also when empty), then the recipe product (always), then every other stored item in
    /// slot order. Capacity = count + room (what the storage could hold of it right now).
    /// </summary>
    public static List<StockEntry> Of(Building b, BuildingDef def)
    {
        var result = new List<StockEntry>();
        if (def == null) return result;
        var inputs = Inputs(def, b);
        var order = new List<string>(inputs);
        var recipe = WorkRecipe.Of(b, def);
        if (recipe != null && !order.Contains(recipe.Output)) order.Add(recipe.Output);
        foreach (var s in (b?.Storage ?? new List<SlotData>()).Where(s => s != null && s.Count > 0 && !string.IsNullOrEmpty(s.Item)).OrderBy(s => s.Slot))
            if (!order.Contains(s.Item)) order.Add(s.Item);
        foreach (var item in order)
        {
            int count = 0, stacks = 0;
            foreach (var s in b?.Storage ?? new List<SlotData>())
                if (s != null && s.Item == item && s.Count > 0)
                {
                    count += s.Count;
                    stacks++;
                }
            if (count == 0 && SmeltRules.HasFuelOrder(def.Id) && SmeltRules.IsFuel(item)) continue; // 0.39: four kinds of fuel, only those there (all are in FuelSection)
            result.Add(new StockEntry(item, count, stacks, count + Room(b, def, item), inputs.Contains(item)));
        }
        return result;
    }

    /// <summary>The slot a click takes from: the fullest stack of the item (-1 = none).</summary>
    public static int TakeSlot(Building b, string item)
    {
        int best = -1, bestCount = 0;
        foreach (var s in b?.Storage ?? new List<SlotData>())
            if (s != null && s.Item == item && s.Count > bestCount)
            {
                best = s.Slot;
                bestCount = s.Count;
            }
        return best;
    }

    /// <summary>"63 / 90" under an entry.</summary>
    public static string CountText(StockEntry e) => e == null ? "" : $"{e.Count} / {e.Capacity}";

    /// <summary>Multi-line tooltip of an entry.</summary>
    public static string Tooltip(StockEntry e, bool canTake)
    {
        if (e == null) return "";
        string name = ItemDatabase.NameOf(e.Item);
        string text = $"{name}: {e.Count} / {e.Capacity}" + (e.Stacks > 1 ? $" ({e.Stacks} Stapel)" : "");
        text += e.Input ? "\nRohstoff – Träger bringen ihn aus dem Dorflager." : "\nErzeugnis – Träger bringen es ins Dorflager.";
        // 0.36: no take/put hint in village buildings (only the player inventory and the store explain it)
        text = DisplayTexts.WithFoodPerPiece(text, e.Item);
        return text;
    }
}
