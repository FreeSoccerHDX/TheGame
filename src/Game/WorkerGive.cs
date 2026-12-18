using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.36 (agent E) windows and selection: items from the hero's inventory straight into a worker's slots
// (WorkerGiveCommand: Shift+click or drag in the inventory while one own worker is selected) and the workers
// inside a building ("Bewohner" list in the building window, KickOutCommand "Rausholen"). Godot-free; the
// authority (GameAuthority.Occupants.cs) checks and applies, the client uses the same rules for its hints.

/// <summary>Where an item of the hero's inventory goes in a worker (WorkerGiveRules.TargetOf).</summary>
public enum WorkerGiveTarget : byte
{
    /// <summary>The worker cannot take this item.</summary>
    None = 0,
    /// <summary>The food slot (food only, one kind, up to WorkerFoodRules.SlotCapacity).</summary>
    Food = 1,
    /// <summary>A tool slot of the item's class (axe, pickaxe, rake): one tool, the old one comes back.</summary>
    Tool = 2,
}

/// <summary>0.36: what a worker accepts from the hero's inventory and how much of it fits.</summary>
public static class WorkerGiveRules
{
    public const string TextCannotTake = "Das kann ein Arbeiter nicht nehmen (nur Essen und seine Werkzeuge: Axt, Spitzhacke, Harke)";
    public const string TextFoodOther = "Der Arbeiter hat schon anderes Essen dabei – nimm es zuerst heraus";
    public const string TextFoodFull = "Der Essplatz des Arbeiters ist voll";
    public const string TextNoWorker = "Wähle zuerst genau einen eigenen Arbeiter aus";
    public const string TextSoldier = "Soldaten nehmen keine Gegenstände an";
    public const string TextTooFar = "Zu weit weg – geh näher an den Arbeiter heran (6 m)";
    public const string TextSameTool = "Der Arbeiter hat dieses Werkzeug schon";
    /// <summary>The hint line of the inventory while one own worker is selected.</summary>
    public const string TextHint = "Umschalt+Klick oder auf den Arbeiter ziehen: Essen und Werkzeug geben";
    /// <summary>The same while the hero half of the combined window covers the screen (dragging needs it folded away).</summary>
    public const string TextHintFolded = "Umschalt+Klick: dem ausgewählten Arbeiter Essen und Werkzeug geben (zum Hinziehen „Held ◂“ zuklappen)";

    /// <summary>The slot of the worker an item goes into (by meaning: food → food slot, axe/pickaxe/rake → its tool slot).</summary>
    public static WorkerGiveTarget TargetOf(string item, out int toolSlot)
    {
        toolSlot = -1;
        if (string.IsNullOrEmpty(item)) return WorkerGiveTarget.None;
        if (VillageRules.IsFood(item) && WorkerFoodRules.SlotCapacity(item) > 0) return WorkerGiveTarget.Food;
        var def = ItemDatabase.Get(item);
        if (def == null || !def.IsTool) return WorkerGiveTarget.None;
        for (int i = 0; i < UnitRules.ToolSlots; i++)
            if (string.Equals(UnitRules.ToolSlotClass(i), def.ToolClass, StringComparison.OrdinalIgnoreCase))
            {
                toolSlot = i;
                return WorkerGiveTarget.Tool;
            }
        return WorkerGiveTarget.None;
    }

    /// <summary>
    /// How many of <paramref name="stack"/> the worker takes (0 = none) and the reason when none: food up to the
    /// slot's room (same kind only), one tool (a different one than the worn one of that slot). <paramref name="want"/>
    /// limits it (≤ 0 = as many as fit).
    /// </summary>
    public static int Fits(Unit u, ItemStack stack, int want, out string why)
    {
        why = null;
        if (u == null || u.Kind != UnitRules.Worker)
        {
            why = u != null && MilitaryRules.IsSoldier(u) ? TextSoldier : TextNoWorker;
            return 0;
        }
        if (stack.IsEmpty)
        {
            why = TextCannotTake;
            return 0;
        }
        int limit = want > 0 ? Math.Min(want, stack.Count) : stack.Count;
        switch (TargetOf(stack.Item, out int slot))
        {
            case WorkerGiveTarget.Food:
            {
                if (u.FoodCount > 0 && u.FoodItem != null && u.FoodItem != stack.Item)
                {
                    why = TextFoodOther;
                    return 0;
                }
                int room = WorkerFoodRules.SlotCapacity(stack.Item) - Math.Max(0, u.FoodItem == stack.Item ? u.FoodCount : 0);
                int n = Math.Min(limit, room);
                if (n <= 0) why = TextFoodFull;
                return Math.Max(0, n);
            }
            case WorkerGiveTarget.Tool:
                if (u.ToolIn(slot) == stack.Item && u.WearIn(slot) == stack.Wear)
                {
                    why = TextSameTool;
                    return 0;
                }
                return 1;
            default:
                why = TextCannotTake;
                return 0;
        }
    }

    /// <summary>Short German text of the target ("Essplatz", "Axt-Platz") for hints and notices.</summary>
    public static string TargetText(string item)
    {
        var t = TargetOf(item, out int slot);
        return t == WorkerGiveTarget.Food ? "Essplatz" : t == WorkerGiveTarget.Tool ? UnitRules.GameToolName(UnitRules.ToolSlotClass(slot)) + "-Platz" : "";
    }
}

/// <summary>0.36: the workers inside a building (asleep in a house, working in a mine, mill or closed workplace).</summary>
public static class OccupantRules
{
    /// <summary>A worker taken out with "Rausholen" waits this long for the player's order before the job board takes him again (seconds).</summary>
    public const double KickOutGrace = 60;
    /// <summary>0.40: he does not go back into the same building by himself for this long (seconds; longer than the grace).</summary>
    public const double KickOutCooldown = 120;
    public const string TextTitle = "Bewohner";
    public const string TextNone = "Gerade ist niemand im Gebäude.";
    public const string TextButton = "Rausholen";
    public const string TextTooltip = "Holt den Arbeiter aus dem Gebäude und wählt ihn aus.\nEr wartet dann auf deinen Befehl (Rechtsklick) und nimmt erst nach einer Minute wieder selbst Arbeit an.";
    public const string TextNotInside = "Der Arbeiter ist nicht (mehr) in diesem Gebäude";
    public const string TextOut = "Arbeiter herausgeholt – er wartet auf deinen Befehl";
    public const string TextOutSoldier = "Soldat herausgeholt – er steht jetzt vor dem Gebäude";
    /// <summary>0.40: status of a worker taken out, while nobody gives him work.</summary>
    public const string TextHeld = "Herausgeholt – wartet auf deinen Befehl";

    /// <summary>True if <paramref name="u"/> is inside building <paramref name="buildingId"/> (asleep at home or working inside).</summary>
    public static bool IsInside(Unit u, long buildingId) =>
        u != null && buildingId != 0 && u.Activity == UnitActivity.Inside && (u.Home == buildingId || (u.Home == 0 && u.Target == buildingId));

    /// <summary>The units inside a building, ordered by id.</summary>
    public static List<Unit> Inside(IEnumerable<Unit> units, long buildingId) =>
        units == null ? new List<Unit>() : units.Where(u => IsInside(u, buildingId)).OrderBy(u => u.Id).ToList();

    /// <summary>What an occupant does in there ("Schläft", "Arbeitet drinnen").</summary>
    public static string StateText(Unit u, Building b = null) =>
        u == null ? "" : u.Home != 0 ? "Schläft" : b?.Def == FoodRules.Fisher ? "Auf dem Wasser" : "Arbeitet drinnen"; // 0.40: the fisher in his boat
}

public sealed partial class Inventory
{
    /// <summary>
    /// 0.36 (WorkerGiveCommand): takes one tool out of <paramref name="slot"/> and puts <paramref name="back"/> (the worker's
    /// old tool, may be empty) into the bag – into the freed slot when it is empty now, else a free slot. False (nothing
    /// changed) if the slot holds no item or the old tool has no room.
    /// </summary>
    public bool SwapOutOne(int slot, ItemStack back, out ItemStack taken)
    {
        taken = ItemStack.Empty;
        if (!InRange(slot) || _slots[slot].IsEmpty) return false;
        var s = _slots[slot];
        bool freed = s.Count <= 1;
        if (!back.IsEmpty && !freed && FirstEmptySlot() < 0 && (back.Wear != 0 || SpaceFor(back.Item) < back.Count)) return false;
        taken = s with { Count = 1 };
        _slots[slot] = freed ? ItemStack.Empty : s with { Count = s.Count - 1 };
        if (!back.IsEmpty)
        {
            if (freed) _slots[slot] = back;
            else if (back.Wear != 0) _slots[FirstEmptySlot()] = back;
            else AddQuiet(back);
        }
        RaiseChanged();
        return true;
    }
}
