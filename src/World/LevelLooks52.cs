using System;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// 0.52.1: which look a building has now (the "tier" of BuildingModels.Create). Houses, the drill and the wonder have models of
/// their own per level; work buildings the parts and roofs of Look48Levels52.cs; a Lager shows its storage level; the town
/// centre has a model for every age (TownCentre52.cs). Factory, power plant and drone port add their machines themselves.
/// </summary>
public static class LevelLooks
{
    /// <summary>Its levels change the plain model through Look48.Dress and AddLevel.</summary>
    public static bool Has(BuildingDef def) => def != null && !HousingRules.HasLevels(def) && !DrillRules.IsDrill(def) && !WonderRules.Is(def)
        && !FactoryRules.Is(def.Id) && !DroneRules.IsPort(def) && def.Id != "building.power_plant"
        && (UpgradeRules.CanUpgrade(def) || StoreRules.IsStore(def) && !StoreRules.IsTownCentre(def));

    /// <summary>The look of a finished building; <paramref name="age"/> = age index of its team.</summary>
    public static int Of(Building b, BuildingDef def, int age)
    {
        if (b == null || def == null) return 0;
        if (StoreRules.IsTownCentre(def)) return Math.Max(0, age);
        if (Has(def) && StoreRules.IsStore(def) && !UpgradeRules.CanUpgrade(def)) return (StoreRules.CapacityLevel(b) + 1) / 2; // levels 1-2, 3-4
        return Has(def) || HousingRules.HasLevels(def) || DrillRules.IsDrill(def) || WonderRules.Is(def) ? UpgradeRules.Tier(b) : 0;
    }
}
