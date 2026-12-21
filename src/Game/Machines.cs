using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// Machines (roadmap stage 23): furnace, saw. A machine building (BuildingDef.Machine = kind) runs
// the recipes whose "station" is that kind automatically: it picks the selected recipe (or the first
// one whose inputs are in Input), works Duration / MachineSpeed seconds (× power satisfaction),
// then takes the inputs and puts the outputs into Output. Fuel machines (BuildingDef.Fuel not empty)
// burn one fuel item at a time. Godot-free; the authority (GameAuthority.Machines.cs) runs them.

/// <summary>Burn time of one fuel item in a machine (buildings.json "fuel").</summary>
public sealed class FuelValue
{
    public string Item { get; set; }
    public float Seconds { get; set; }
}

/// <summary>Slot groups of a machine (MachineTransferCommand.Group).</summary>
public enum MachineSlots
{
    Input = 0,
    Fuel = 1,
    Output = 2,
}

/// <summary>Runtime state of a machine building (saved and sent with the building).</summary>
public sealed class MachineState
{
    public List<SlotData> Input { get; set; } = new();
    public List<SlotData> Fuel { get; set; } = new();
    public List<SlotData> Output { get; set; } = new();
    /// <summary>Recipe chosen by a player, null = automatic (first recipe whose inputs are present).</summary>
    public string RecipeId { get; set; }
    /// <summary>Recipe currently being worked on (null = idle).</summary>
    public string ActiveRecipe { get; set; }
    /// <summary>Seconds of work done on the current unit.</summary>
    public double Progress { get; set; }
    /// <summary>Seconds of work one unit needs (for the progress bar).</summary>
    public double ProgressMax { get; set; }
    /// <summary>Burn seconds left of the current fuel item.</summary>
    public double FuelLeft { get; set; }
    /// <summary>Burn seconds of the current fuel item when it was lit (for the fuel bar).</summary>
    public double FuelMax { get; set; }
    public bool Working { get; set; }
    /// <summary>German status text (MachineRules.Status…).</summary>
    public string Status { get; set; } = MachineRules.StatusIdle;
    /// <summary>Units finished since the machine was built (statistics, tests).</summary>
    public int Produced { get; set; }

    public List<SlotData> Group(MachineSlots g) => g switch
    {
        MachineSlots.Input => Input ??= new(),
        MachineSlots.Fuel => Fuel ??= new(),
        _ => Output ??= new(),
    };

    public void SetGroup(MachineSlots g, List<SlotData> data)
    {
        if (g == MachineSlots.Input) Input = data;
        else if (g == MachineSlots.Fuel) Fuel = data;
        else Output = data;
    }

    public MachineState Clone() => new()
    {
        Input = Copy(Input),
        Fuel = Copy(Fuel),
        Output = Copy(Output),
        RecipeId = RecipeId,
        ActiveRecipe = ActiveRecipe,
        Progress = Progress,
        ProgressMax = ProgressMax,
        FuelLeft = FuelLeft,
        FuelMax = FuelMax,
        Working = Working,
        Status = Status,
        Produced = Produced,
    };

    static List<SlotData> Copy(List<SlotData> l) =>
        l?.Select(s => new SlotData { Slot = s.Slot, Item = s.Item, Count = s.Count }).ToList() ?? new List<SlotData>();
}

/// <summary>Machine rules from the data (recipes, fuel).</summary>
public static class MachineRules
{
    public const string StatusWorking = "Arbeitet";
    public const string StatusNoFuel = "Kein Brennstoff";
    public const string StatusOutputFull = "Ausgabe voll";
    public const string StatusNoPower = "Kein Strom";
    public const string StatusIdle = "Keine Zutaten";

    public static bool IsMachine(BuildingDef def) => !string.IsNullOrEmpty(def?.Machine);

    public static int SlotCount(BuildingDef def, MachineSlots g) => def == null ? 0 : g switch
    {
        MachineSlots.Input => def.MachineInputSlots,
        MachineSlots.Fuel => NeedsFuel(def) ? Math.Max(1, def.MachineFuelSlots) : 0,
        _ => def.MachineOutputSlots,
    };

    public static bool NeedsFuel(BuildingDef def) => def?.Fuel != null && def.Fuel.Count > 0;

    static readonly object RecipeCacheLock = new();
    static IReadOnlyCollection<RecipeDef> _recipeCacheOf;
    static Dictionary<string, IReadOnlyList<RecipeDef>> _recipeCache = new(StringComparer.Ordinal);

    /// <summary>
    /// Recipes this machine runs (station = machine kind), in file order. 0.47: remembered per machine kind until the
    /// recipes are loaded again (every machine asked for its list every tick: a new list each time).
    /// </summary>
    public static IReadOnlyList<RecipeDef> RecipesFor(BuildingDef def)
    {
        if (!IsMachine(def)) return Array.Empty<RecipeDef>();
        var all = RecipeDatabase.All;
        lock (RecipeCacheLock)
        {
            if (!ReferenceEquals(_recipeCacheOf, all))
            {
                _recipeCacheOf = all;
                _recipeCache = new Dictionary<string, IReadOnlyList<RecipeDef>>(StringComparer.Ordinal);
            }
            if (!_recipeCache.TryGetValue(def.Machine, out var list)) _recipeCache[def.Machine] = list = RecipesOfStation(all, def.Machine);
            return list;
        }
    }

    static RecipeDef[] RecipesOfStation(IReadOnlyCollection<RecipeDef> all, string station) => all.Where(r => r.Station == station).ToArray();

    /// <summary>Burn seconds of one item in this machine, 0 = no fuel.</summary>
    public static double BurnSeconds(BuildingDef def, string item)
    {
        if (def?.Fuel == null || item == null) return 0;
        foreach (var f in def.Fuel) if (f?.Item == item && f.Seconds > 0) return f.Seconds;
        return 0;
    }

    /// <summary>True if some recipe of this machine uses the item as input.</summary>
    public static bool IsInput(BuildingDef def, string item) =>
        item != null && RecipesFor(def).Any(r => r.Inputs.Any(i => i.Item == item));

    /// <summary>True if a machine kind is a machine of some building (its recipes are not handcrafted at a station).</summary>
    public static bool IsMachineStation(string station) =>
        !string.IsNullOrEmpty(station) && BuildingDatabase.All.Any(d => d.Machine == station);

    /// <summary>Seconds one unit of the recipe takes in this machine at full power.</summary>
    public static double UnitSeconds(BuildingDef def, RecipeDef r) =>
        Math.Max(RecipeDatabase.MinDuration, r.Duration / Math.Max(0.01f, def?.MachineSpeed ?? 1f));
}
