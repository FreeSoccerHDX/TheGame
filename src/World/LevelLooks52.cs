using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// 0.52.1: everything that decides how a building looks: one number per upgrade line, so every kind of upgrade shows in its
/// own way. Step = "Ausbau" (0..2; the town centre: the age of its team), Store = "Lagerplatz" (0..4), Speed = "Laden" (0..2),
/// Focus = "Fokus" of a mine (0..3). Packed into one int (<see cref="Key"/>), the "tier" of BuildingModels.Create.
/// </summary>
public readonly record struct Look(int Step, int Store = 0, int Speed = 0, int Focus = 0)
{
    public int Key => Step | Store << 4 | Speed << 8 | Focus << 12;
    public static Look Of(int key) => new(key & 15, key >> 4 & 15, key >> 8 & 15, key >> 12 & 15);
    /// <summary>File names of the model sheet: "", "_t2", "_t2_store4" …</summary>
    public string Suffix => (Step > 0 ? $"_t{Step}" : "") + (Store > 0 ? $"_store{Store}" : "") + (Speed > 0 ? $"_speed{Speed}" : "") + (Focus > 0 ? $"_focus{Focus}" : "");
}

/// <summary>
/// 0.52.1: which look a building has now. Buildings of Look48.Rise (src/World/Rise) are drawn anew for every level and grow over their
/// footprint; others change through Look48.Dress and AddLevel or have models of their own per level.
/// </summary>
public static class LevelLooks
{
    static bool Rises(BuildingDef def) => def != null && Look48.Rises(string.IsNullOrEmpty(def.Model) ? def.Id : def.Model);

    /// <summary>Its levels change the plain model through Look48.Dress and AddLevel.</summary>
    public static bool Has(BuildingDef def) => def != null && (Rises(def) || !HousingRules.HasLevels(def) && !DrillRules.IsDrill(def) && !WonderRules.Is(def)
        && !FactoryRules.Is(def.Id) && !DroneRules.IsPort(def) && def.Id != "building.power_plant"
        && (UpgradeRules.CanUpgrade(def) || StoreRules.IsStore(def) && !StoreRules.IsTownCentre(def)));

    /// <summary>The look of a finished building (<see cref="Look.Key"/>); <paramref name="age"/> = age index of its team.</summary>
    public static int Of(Building b, BuildingDef def, int age)
    {
        if (b == null || def == null) return 0;
        bool town = StoreRules.IsTownCentre(def);
        if (Rises(def))
            return new Look(town ? Math.Max(0, age) : UpgradeRules.CanUpgrade(def) ? UpgradeRules.Tier(b) : 0,
                UpgradeLines.Has(def, StoreRules.KindCapacity) ? StoreRules.CapacityLevel(b) : 0,
                UpgradeLines.Has(def, StoreRules.KindSpeed) ? StoreRules.SpeedLevel(b) : 0,
                UpgradeLines.Has(def, FocusRules.Kind) ? FocusRules.Level(b) : 0).Key;
        if (town) return Math.Max(0, age);
        if (Has(def) && StoreRules.IsStore(def) && !UpgradeRules.CanUpgrade(def)) return (StoreRules.CapacityLevel(b) + 1) / 2; // levels 1-2, 3-4
        return Has(def) || HousingRules.HasLevels(def) || DrillRules.IsDrill(def) || WonderRules.Is(def) ? UpgradeRules.Tier(b) : 0;
    }

    /// <summary>Every look a building can have (tools, tests), the plain one first.</summary>
    public static List<Look> All(BuildingDef def)
    {
        int steps = StoreRules.IsTownCentre(def) ? TechDatabase.Ages.Count - 1
            : UpgradeRules.CanUpgrade(def) ? UpgradeRules.Tier(new Building { Def = def.Id, Tier = 99 }) : 0;
        if (!Rises(def)) return Enumerable.Range(0, (Has(def) && steps == 0 ? 2 : steps) + 1).Select(s => new Look(s)).ToList();
        int store = UpgradeLines.Has(def, StoreRules.KindCapacity) ? StoreRules.MaxCapacityLevel : 0, speed = UpgradeLines.Has(def, StoreRules.KindSpeed) ? StoreRules.MaxSpeedLevel : 0,
            focus = UpgradeLines.Has(def, FocusRules.Kind) ? FocusRules.MaxLevel : 0;
        return (from s in Enumerable.Range(0, steps + 1) from c in Enumerable.Range(0, store + 1) from p in Enumerable.Range(0, speed + 1) from f in Enumerable.Range(0, focus + 1)
                select new Look(s, c, p, f)).ToList();
    }
}
