using System;

namespace Gnomeworks.Game;

/// <summary>0.15: who uses a building – the player by hand, or the village's workers.</summary>
public enum BuildingRole
{
    /// <summary>Platforms, stairs, walls, paths, waypoints, decoration …: nobody works there.</summary>
    Neutral,
    /// <summary>Player building: workbench, campfire, chest (Truhe), furnace, saw … – the player uses it himself.</summary>
    Player,
    /// <summary>Village building: run by workers (mill, mine, fisher …) or serving the village (town centre, storehouse, house, school).</summary>
    Village,
}

/// <summary>
/// 0.15 (agent A): player buildings and village buildings. Shown in the build menu (a tag on every card and
/// grouping inside each tab) and in the building windows; a click on a village work building opens its window
/// (StorageWindow with the WorkplaceSection) instead of letting the hero work right away.
/// </summary>
public static class BuildingRoleRules
{
    public const string PlayerLabel = "Spielergebäude";
    public const string VillageLabel = "Dorfgebäude";
    public const string PlayerHint = "Du bedienst es selbst";
    public const string VillageHint = "Arbeiter betreiben es";
    public const string VillageServiceHint = "Für das ganze Dorf";

    /// <summary>The role of a building type.</summary>
    public static BuildingRole RoleOf(BuildingDef def)
    {
        if (def == null) return BuildingRole.Neutral;
        if (IsWorkBuilding(def) || def.WorkerSlots > 0 || def.Inputs != null || VillageRules.IsDropOff(def) || VillageRules.Trains(def)
            || def.Population > 0 || BuildingUseRules.UseOf(def) == BuildingUse.Research || MilitaryRules.TrainsTroops(def) // 0.30 military
            || def.PowerRange > 0 // 0.16: power poles serve the whole village
            || ForestryRules.AreaMovable(def.Id) // 0.40: the Holzfällerhütte (workers fell in its area; it has no storage of its own)
            || WonderRules.Is(def) // 0.46: its bonus serves the whole clan
            || PortalRules.IsPortal(def)) // 0.40
            return BuildingRole.Village;
        if (def.StorageSlots > 0 || MachineRules.IsMachine(def) || StationCraftRules.IsCraftStation(def)) return BuildingRole.Player;
        if (def.PowerOutput > 0 || def.PowerUse > 0) return BuildingRole.Village; // 0.40: water wheel and lamp belong to the village's power net like the poles
        return BuildingRole.Neutral;
    }

    /// <summary>A village work building: workers produce there and its window shows storage, workers and "Mitarbeiten".</summary>
    public static bool IsWorkBuilding(BuildingDef def) => HeroWorkRules.CanWork(def);

    /// <summary>"Spielergebäude" / "Dorfgebäude" / null.</summary>
    public static string Label(BuildingDef def) => RoleOf(def) switch
    {
        BuildingRole.Player => PlayerLabel,
        BuildingRole.Village => VillageLabel,
        _ => null,
    };

    /// <summary>"Spielergebäude · Du bedienst es selbst", "Dorfgebäude · Arbeiter betreiben es" …; null for neutral buildings.</summary>
    public static string Tag(BuildingDef def) => RoleOf(def) switch
    {
        BuildingRole.Player => $"{PlayerLabel} · {PlayerHint}",
        BuildingRole.Village => $"{VillageLabel} · {(def.WorkerSlots > 0 || IsWorkBuilding(def) || ForestryRules.AreaMovable(def.Id) ? VillageHint : VillageServiceHint)}",
        _ => null,
    };

    /// <summary>Sort key inside a build menu tab: player buildings first, then village buildings, then the rest (stable within).</summary>
    public static int Order(BuildingDef def) => RoleOf(def) switch
    {
        BuildingRole.Player => 0,
        BuildingRole.Village => 1,
        _ => 2,
    };
}

/// <summary>
/// 0.15 (agent A): a work building as a recipe (the mill: 8 grain → 1 bread). The building window shows the
/// input and output slots and the progress of the current batch; the authority uses the same numbers.
/// </summary>
public sealed record WorkRecipe(string Input, int InputCount, string Output, int OutputCount, double Seconds, string Input2 = null, int Input2Count = 0, string Input3 = null, int Input3Count = 0)
{
    /// <summary>The recipe of a work building, null if it has none.</summary>
    public static WorkRecipe Of(string defId) => defId switch
    {
        FoodRules.Mill => new WorkRecipe(FoodRules.Grain, FoodRules.GrainPerBread, FoodRules.Bread, 1, FoodRules.MillSeconds),
        SawmillRules.Sawmill => new WorkRecipe(SawmillRules.Wood, SawmillRules.WoodPerUnit, SawmillRules.Planks, SawmillRules.PlanksPerUnit, SawmillRules.SawSeconds), // 0.31: its batch bar
        _ when SmeltRules.Of(defId) is { } p => From(p), // 0.39
        _ => null,
    };

    /// <summary>0.46: the recipe this building works on now (the Fabrik: the player's choice).</summary>
    public static WorkRecipe Of(Building b, BuildingDef def) => FactoryRules.Is(def?.Id) ? From(FactoryRules.Current(b)) : Of(def?.Id);

    static WorkRecipe From(SmeltProcess p) => new(p.Input, p.InputCount, p.Output, p.OutputCount, p.Seconds, p.Input2, p.Input2Count, p.Input3, p.Input3Count);

    /// <summary>Batches the material in the building is enough for.</summary>
    public int Batches(Func<string, int> stored) =>
        Math.Min(Math.Min(stored(Input) / Math.Max(1, InputCount), Input2 == null ? int.MaxValue : stored(Input2) / Math.Max(1, Input2Count)),
            Input3 == null ? int.MaxValue : stored(Input3) / Math.Max(1, Input3Count));

    /// <summary>"8 Getreide → 1 Brot · 5 s".</summary>
    public string Text => $"{ItemDatabase.Amount(Input, InputCount)}{(Input2 == null ? "" : $" + {ItemDatabase.Amount(Input2, Input2Count)}")}{(Input3 == null ? "" : $" + {ItemDatabase.Amount(Input3, Input3Count)}")} → {ItemDatabase.Amount(Output, OutputCount)} · {Seconds:0.#} s";

    /// <summary>Share (0..1) of the current batch from the building's progress seconds.</summary>
    public double Share(double progress) => Seconds > 0 ? Math.Clamp(progress / Seconds, 0, 1) : 0;
}
