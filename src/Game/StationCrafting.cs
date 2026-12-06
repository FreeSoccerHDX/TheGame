using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularSandbox.Game;

// Crafting at a station building (workbench, campfire; 0.10). Every building with a "station"
// (BuildingDef.Station) that is not a machine has its own order queue: a player in reach orders
// units of one of the station's recipes, the ingredients of all ordered units move from the player
// into the station at once, the station works through the orders by itself (also while nobody is
// near, Duration × RecipeDatabase.StationMultiplier per unit) and puts the results into its output
// slots, from which anybody in reach takes them. Godot-free; the authority runs it
// (GameAuthority.StationCrafting.cs), the state travels with the building (saved, snapshot, events).

/// <summary>One order of a station: <see cref="Count"/> units still to make (their ingredients are held by the station).</summary>
public sealed class StationOrder
{
    public string RecipeId { get; set; }
    public int Count { get; set; }

    public StationOrder Clone() => new() { RecipeId = RecipeId, Count = Count };
}

/// <summary>Runtime state of a crafting station (Building.Crafting; saved and sent with the building).</summary>
public sealed class StationState
{
    /// <summary>Orders in work order; the first one runs.</summary>
    public List<StationOrder> Orders { get; set; } = new();
    /// <summary>Finished items (StationCraftRules.OutputSlots slots).</summary>
    public List<SlotData> Output { get; set; } = new();
    /// <summary>Seconds of work done on the running unit.</summary>
    public double Progress { get; set; }
    /// <summary>Seconds the running unit needs (progress bar).</summary>
    public double ProgressMax { get; set; }
    public bool Working { get; set; }
    /// <summary>German status text (StationCraftRules.Status…).</summary>
    public string Status { get; set; } = StationCraftRules.StatusIdle;
    /// <summary>Units finished since the station was built (statistics, tests).</summary>
    public int Produced { get; set; }

    public StationState Clone() => new()
    {
        Orders = Orders?.Where(o => o != null).Select(o => o.Clone()).ToList() ?? new List<StationOrder>(),
        Output = Output?.Where(s => s != null).Select(s => new SlotData { Slot = s.Slot, Item = s.Item, Count = s.Count }).ToList() ?? new List<SlotData>(),
        Progress = Progress,
        ProgressMax = ProgressMax,
        Working = Working,
        Status = Status,
        Produced = Produced,
    };
}

/// <summary>Rules of crafting stations shared by the authority and the station window.</summary>
public static class StationCraftRules
{
    /// <summary>Output slots of every crafting station.</summary>
    public const int OutputSlots = 4;
    /// <summary>Most orders queued at one station.</summary>
    public const int MaxOrders = 8;

    public const string StatusIdle = "Bereit";
    public const string StatusWorking = "Arbeitet";
    public const string StatusOutputFull = "Ausgabe voll – bitte leeren";

    /// <summary>True for a building that crafts on orders (has a station and is no machine).</summary>
    public static bool IsCraftStation(BuildingDef def) =>
        def != null && !string.IsNullOrEmpty(def.Station) && !MachineRules.IsMachine(def);

    /// <summary>Recipes made at this station, in file order.</summary>
    public static List<RecipeDef> RecipesFor(BuildingDef def) =>
        !IsCraftStation(def) ? new List<RecipeDef>() : RecipeDatabase.All.Where(r => r.Station == def.Station).ToList();

    /// <summary>Total units still ordered.</summary>
    public static int UnitsOrdered(StationState s) => s?.Orders?.Where(o => o != null).Sum(o => Math.Max(0, o.Count)) ?? 0;

    /// <summary>Ingredients the station holds for its orders (item → count).</summary>
    public static Dictionary<string, int> HeldIngredients(StationState s)
    {
        var held = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var o in s?.Orders ?? new List<StationOrder>())
        {
            var r = RecipeDatabase.Get(o?.RecipeId);
            if (r == null || o.Count <= 0) continue;
            foreach (var i in r.Inputs) held[i.Item] = held.GetValueOrDefault(i.Item) + i.Count * o.Count;
        }
        return held;
    }

    /// <summary>Item count in the output slots.</summary>
    public static int OutputCount(StationState s, string item) =>
        s?.Output?.Where(d => d != null && d.Item == item).Sum(d => d.Count) ?? 0;

    /// <summary>"½": half of <paramref name="max"/>, at least 1.</summary>
    public static int Half(int max) => Math.Max(1, max / 2);

    /// <summary>
    /// 0.32: a step button of the amount selector snaps to multiples of the step: +10 from 1 → 10, then 20, 30;
    /// +5 from 1 → 5; −10 from 25 → 20, from 20 → 10. Not clamped (the selector clamps to 1..max).
    /// </summary>
    public static int SnapStep(int value, int delta)
    {
        if (delta == 0) return value;
        int d = Math.Abs(delta);
        if (delta > 0) return value < 0 ? d : (value / d + 1) * d;
        return value <= 0 ? 0 : (value - 1) / d * d;
    }
}
