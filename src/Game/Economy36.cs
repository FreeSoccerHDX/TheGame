using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularSandbox.Game;

// 0.36 economy (agent G; playtest feedback). Godot-free rules, also compiled into CoreTests; the authority side is
// src/Net/GameAuthority.Economy36.cs, the window parts src/UI/BuildingSettingsSection.cs and src/UI/StoreUpgradeSection.cs.
// - Building.Priority (0 niedrig, 1 normal, 2 hoch) per work building: the job board serves "hoch" first (workers and
//   deliveries), "niedrig" last (BuildingPriorityRules).
// - Building.Disabled: item/recipe ids switched off in one building: a forester's sapling kinds (not delivered, not
//   planted), a Waffenschmiede's weapons (not forged). BuildingToggleRules.
// - Stores (town centre, Lager): every item handed in or taken out by a worker takes StoreRules.SecondsPerItem
//   (0.5 s; a Lager gets faster with its "Lade-/Entladezeit" level, the town centre with the village age).
//   Capacity per store: Building.StoreLevel (+30 % of the building's base capacity per level); research only unlocks
//   the levels ("storage.levels"), the old research percent bonus is converted into levels when an old world loads.
// - Upgrade materials are reserved (UpgradeSupplyRules): when an upgrade starts, its materials leave the free stock
//   (Building.UpgradeWait = still lying in the store, reserved); carriers (or the hero from his inventory) bring them
//   to the building (Building.UpgradeMissing = not yet on site); the work only starts when nothing is missing.

/// <summary>0.36: per-building priority of the job board (Building.Priority).</summary>
public static class BuildingPriorityRules
{
    public const int Low = 0, Normal = 1, High = 2;

    public static int Clamp(int p) => Math.Clamp(p, Low, High);

    /// <summary>Priority of a building (Normal for null).</summary>
    public static int Of(Building b) => b == null ? Normal : Clamp(b.Priority);

    /// <summary>Score factor of the jobs of a building on the job board: hoch ×4, normal ×1, niedrig ×0.35.</summary>
    public static double Factor(int priority) => Clamp(priority) switch { Low => 0.35, High => 4.0, _ => 1.0 };

    public static double Factor(Building b) => Factor(Of(b));

    public static string Name(int p) => Clamp(p) switch { Low => "Niedrig", High => "Hoch", _ => "Normal" };

    /// <summary>Buildings with a priority setting: work buildings (workers or deliveries), no walls or towers.</summary>
    public static bool Applies(BuildingDef def) =>
        def != null && (def.WorkerSlots > 0 || def.Inputs?.Count > 0) && !DefenseRules.IsTower(def) && def.StepHeight <= 0;

    public const string Tooltip = "Priorität dieses Gebäudes für die Arbeiter:\n"
        + "Hoch – Arbeiter und Lieferungen (z. B. Setzlinge zum Förster) kommen zuerst hierher.\n"
        + "Normal – wie alle anderen.\n"
        + "Niedrig – erst wenn anderswo nichts zu tun ist.";
}

/// <summary>0.36: switching single products / inputs of a building off (Building.Disabled).</summary>
public static class BuildingToggleRules
{
    /// <summary>Most entries in one building's Disabled set (commands beyond it are refused).</summary>
    public const int MaxEntries = 32;

    /// <summary>The ids a player can switch off in this building type (empty = none): sapling kinds of a forester, weapons of a Waffenschmiede.</summary>
    public static IReadOnlyList<string> Toggles(BuildingDef def)
    {
        if (def == null) return Array.Empty<string>();
        if (def.Id == SmeltRules.Smelter) return SmeltRules.Fuels; // 0.39: shown in their own window part (FuelSection)
        if (WeaponRules.IsWorkshop(def.Id)) return WeaponRules.ProductsOf(def.Id).Select(p => p.Item).ToList(); // 0.39: also the Werkzeugmacher
        if (def.Id == FoodRules.Forester)
            return (def.Inputs ?? new List<BuildCost>()).Where(c => c != null && ForestryRules.IsSapling(c.Item)).Select(c => c.Item).Distinct().ToList();
        return Array.Empty<string>();
    }

    /// <summary>True unless the building switched the id off.</summary>
    public static bool Enabled(Building b, string id) => b?.Disabled == null || id == null || !b.Disabled.Contains(id);

    /// <summary>Title of the toggle list in the building window.</summary>
    public static string Title(BuildingDef def) => def?.Id == FoodRules.Forester ? "Setzlinge" : WeaponRules.IsWorkshop(def?.Id) ? "Rezepte" : "Erzeugnisse";

    public static string Tooltip(BuildingDef def, string id) => def?.Id == FoodRules.Forester
        ? $"{ItemDatabase.NameOf(id)}: an = wird geliefert und gepflanzt.\naus = kein Träger bringt diese Setzlinge, der Förster pflanzt sie nicht."
        : def?.Id == ToolMakingRules.Toolmaker ? $"{ItemDatabase.NameOf(id)}: an = der Werkzeugmacher stellt es her, wenn es gebraucht wird.\naus = gesperrt, hier wird es nicht mehr gemacht."
        : $"{ItemDatabase.NameOf(id)}: an = der Schmied stellt es her.\naus = gesperrt, der Schmied stellt es nicht mehr her.";

    /// <summary>"Rezept gesperrt" for Unit.WaitReason when every product of the building is switched off.</summary>
    public const string TextAllOff = "Rezept gesperrt";
}

/// <summary>0.36: store levels (capacity, handling speed) of the town centre and the Lager.</summary>
public static class StoreRules
{
    /// <summary>Upgrade kinds of Building.UpgradeKind (null = the 0.15 tier upgrade).</summary>
    public const string KindCapacity = "store", KindSpeed = "speed";
    /// <summary>Research modifier: number of capacity levels a store may reach (each storage research gives +1).</summary>
    public const string KeyLevels = "storage.levels";
    /// <summary>Extra capacity per level in percent of the building's base capacity.</summary>
    public const int PercentPerLevel = 30;
    /// <summary>Most capacity levels (also the four storage researches of the base game).</summary>
    public const int MaxCapacityLevel = 4;
    /// <summary>Most "Lade-/Entladezeit" levels of a Lager.</summary>
    public const int MaxSpeedLevel = 2;
    /// <summary>Seconds per item a worker needs to hand in or take out (Lager level 0, town centre in the first age).</summary>
    public const double BaseSecondsPerItem = 0.5;

    /// <summary>A store: a finished building with a storage capacity (town centre, Lager).</summary>
    public static bool IsStore(BuildingDef def) => def != null && (def.StorageCap > 0 || def.FoodStorageCap > 0 || def.WaterStorageCap > 0) && def.DropOff;

    /// <summary>The town centre (speed by village age instead of its own level).</summary>
    public static bool IsTownCentre(BuildingDef def) => def != null && VillageRules.Trains(def);

    public static int CapacityLevel(Building b) => Math.Clamp(b?.StoreLevel ?? 0, 0, MaxCapacityLevel);
    public static int SpeedLevel(Building b) => Math.Clamp(b?.SpeedLevel ?? 0, 0, MaxSpeedLevel);

    /// <summary>A store's capacity of a key: its base cap +30 % per level (rounded down).</summary>
    public static int Scale(int baseCap, Building b) => baseCap <= 0 ? baseCap : (int)Math.Min(int.MaxValue / 8, (long)baseCap * (100 + PercentPerLevel * CapacityLevel(b)) / 100);

    /// <summary>Seconds per item at this store: Lager 0.5 / 0.3 / 0.15 s by level, town centre 0.5 / 0.35 / 0.25 / 0.15 s by age.</summary>
    public static double SecondsPerItem(Building store, BuildingDef def, int villageAge)
    {
        if (def == null) return BaseSecondsPerItem;
        if (IsTownCentre(def))
            return Math.Clamp(villageAge, 0, 3) switch { 0 => 0.5, 1 => 0.35, 2 => 0.25, _ => 0.15 };
        return SpeedLevel(store) switch { 0 => 0.5, 1 => 0.3, _ => 0.15 };
    }

    /// <summary>Old worlds (before 0.36): the capacity level that keeps at least the old research bonus (+30 % per level).</summary>
    public static int LevelForPercent(double percent) => percent <= 0 ? 0 : Math.Clamp((int)Math.Ceiling(percent / PercentPerLevel - 1e-9), 0, MaxCapacityLevel);

    /// <summary>The storage research percent of the base game before 0.36 (for converting old worlds).</summary>
    public static readonly IReadOnlyDictionary<string, double> LegacyPercent = new Dictionary<string, double>
    {
        ["tech.storage_pits"] = 20, ["tech.granary"] = 25, ["tech.bookkeeping"] = 25, ["tech.warehouses"] = 50,
    };

    /// <summary>Highest capacity level the team may build (research "storage.levels").</summary>
    public static int MaxLevelFor(double researchedLevels) => Math.Clamp((int)Math.Round(researchedLevels), 0, MaxCapacityLevel);

    /// <summary>Cost of the next level of a kind (toLevel = level reached after it).</summary>
    public static List<BuildCost> Cost(string kind, int toLevel, BuildingDef def)
    {
        var list = new List<BuildCost>();
        void Add(string item, int n)
        {
            if (n > 0) list.Add(new BuildCost { Item = item, Amount = n });
        }
        int l = Math.Max(1, toLevel);
        bool tc = IsTownCentre(def);
        if (kind == KindSpeed)
        {
            Add("item.wood", 15 * l);
            Add("item.planks", l >= 2 ? 15 : 0);
            Add("item.stone", 5 * l);
            return list;
        }
        int m = tc ? 2 : 1;
        Add("item.wood", l <= 1 ? 20 * m : 0);
        Add("item.planks", l >= 2 ? 15 * l * m : 0);
        Add("item.stone", 10 * l * m);
        Add(IronRules.Bar, l >= 4 ? 4 * m : 0);
        return list;
    }

    /// <summary>Seconds of work of the next level.</summary>
    public static float Seconds(string kind, int toLevel) => kind == KindSpeed ? 12f : 10f + 5f * Math.Max(1, toLevel);

    /// <summary>The level the kind has now.</summary>
    public static int LevelOf(Building b, string kind) => kind == KindSpeed ? SpeedLevel(b) : CapacityLevel(b);

    /// <summary>Why the store cannot start this upgrade now (null = it can; costs separately).</summary>
    public static string Problem(Building b, BuildingDef def, string kind, int maxCapacityLevel)
    {
        if (b == null || !IsStore(def)) return "Das ist kein Lager";
        if (b.Construction != null) return UpgradeRules.TextNotFinished;
        if (b.Upgrade != null) return UpgradeRules.TextRunning;
        if (kind == KindSpeed)
        {
            if (IsTownCentre(def)) return "Das Dorfzentrum wird mit jedem Zeitalter schneller";
            return SpeedLevel(b) >= MaxSpeedLevel ? UpgradeRules.TextMaxLevel : null;
        }
        if (CapacityLevel(b) >= MaxCapacityLevel) return UpgradeRules.TextMaxLevel;
        if (CapacityLevel(b) >= maxCapacityLevel) return maxCapacityLevel <= 0
            ? "Erst erforschen: Vorratsgruben (Dorfzentrum) schaltet den Lagerausbau frei"
            : "Für die nächste Stufe fehlt Forschung (Lagerforschung im Dorfzentrum)";
        return null;
    }

    /// <summary>"Lagerplatz", "Lade-/Entladezeit".</summary>
    public static string KindName(string kind) => kind == KindSpeed ? "Lade-/Entladezeit" : "Lagerplatz";

    /// <summary>Text of the bar over a building with a running upgrade (store levels by kind, "Fehlt" while materials are on the way).</summary>
    public static string SiteBarText(Building b, BuildingDef def)
    {
        string head = b.UpgradeKind is KindCapacity or KindSpeed
            ? $"{def?.Name ?? b.Def} – {KindName(b.UpgradeKind)} Stufe {LevelOf(b, b.UpgradeKind) + 1}"
            : $"{def?.Name ?? b.Def} – Ausbau Stufe {UpgradeRules.Level(b) + 1}";
        return UpgradeSupplyRules.AnyMissing(b) ? head + " – Material fehlt:" : head + ":";
    }
}

/// <summary>0.36: reserved upgrade materials (Building.UpgradeMissing / UpgradeWait).</summary>
public static class UpgradeSupplyRules
{
    /// <summary>Materials still missing on site (null/empty = all there; old saves).</summary>
    public static int Missing(Building b, string item) => b?.UpgradeMissing != null && item != null && b.UpgradeMissing.TryGetValue(item, out int n) ? Math.Max(0, n) : 0;

    /// <summary>Of the missing materials: still lying (reserved) in the store.</summary>
    public static int Waiting(Building b, string item) => b?.UpgradeWait != null && item != null && b.UpgradeWait.TryGetValue(item, out int n) ? Math.Max(0, n) : 0;

    /// <summary>Of the missing materials: on the way (carried by workers).</summary>
    public static int InTransit(Building b, string item) => Math.Max(0, Missing(b, item) - Waiting(b, item));

    public static bool AnyMissing(Building b) => b?.UpgradeMissing != null && b.UpgradeMissing.Values.Any(n => n > 0);

    /// <summary>"7 Eisenbarren, 10 Stein" of what is still missing on site (empty = nothing).</summary>
    public static string MissingText(Building b) => b?.UpgradeMissing == null ? ""
        : string.Join(", ", b.UpgradeMissing.Where(kv => kv.Value > 0).OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Value} {VillageRules.NameOf(kv.Key)}"));

    /// <summary>Removes zero entries; null when empty.</summary>
    public static Dictionary<string, int> Clean(Dictionary<string, int> d)
    {
        if (d == null) return null;
        foreach (var k in d.Where(kv => kv.Value <= 0).Select(kv => kv.Key).ToList()) d.Remove(k);
        return d.Count == 0 ? null : d;
    }

    /// <summary>
    /// Delivers up to <paramref name="count"/> of an item to the site. Carriers (<paramref name="own"/> false) deliver only
    /// what is in transit; the hero's own items (<paramref name="own"/> true) count for any missing ones, and reserved items
    /// that are then no longer needed are freed: <paramref name="freed"/> goes back to the free stock (caller).
    /// </summary>
    public static int Deliver(Building b, string item, int count, bool own, out int freed)
    {
        freed = 0;
        if (b == null || count <= 0 || item == null) return 0;
        int n = Math.Min(own ? Missing(b, item) : InTransit(b, item), count);
        if (n <= 0) return 0;
        int left = Missing(b, item) - n;
        b.UpgradeMissing[item] = left;
        if (own && Waiting(b, item) > left)
        {
            freed = Waiting(b, item) - left;
            b.UpgradeWait[item] = left;
        }
        b.UpgradeMissing = Clean(b.UpgradeMissing);
        b.UpgradeWait = Clean(b.UpgradeWait);
        return n;
    }

    public const string TextMissing = "Fehlt";
    public const string Tooltip = "Die Materialien sind im Lager reserviert (für nichts anderes nutzbar).\n"
        + "Träger („Transport“) bringen sie zum Gebäude, oder du bringst sie selbst im Inventar mit.\n"
        + "Erst wenn alles da ist, wird gebaut.";
}
