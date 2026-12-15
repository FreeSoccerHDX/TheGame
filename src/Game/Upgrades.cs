using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// Building upgrades (0.15, "Ausbau"): a finished single work building (mill, mine, sawmill, fisher, hunter,
// gatherer, forester, well, coop …) can be upgraded twice (levels 1..3). Each level employs one more worker
// and (with a storage) holds two more storage slots. The player starts an upgrade in the building window
// (UpgradeBuildingCommand): the materials (0.31: by age, Cost) are taken from the village stockpile at once, then
// workers (job board, category "Bauen") or the hero work on it like on a short construction site; the
// building keeps working meanwhile. State: Building.Tier (steps done, 0 = level 1) and
// Building.Upgrade (seconds of work on the running upgrade, null = none), saved and synced with the
// building. Godot-free (also compiled into CoreTests); the authority side is src/Net/GameAuthority.Upgrades.cs.

/// <summary>Numbers, texts and derived capacities of building upgrades.</summary>
public static class UpgradeRules
{
    /// <summary>Highest level (level 1 = as built).</summary>
    public const int MaxLevel = 3;
    /// <summary>Extra workers per level above 1.</summary>
    public const int WorkersPerLevel = 1;
    /// <summary>Extra storage slots per level above 1 (buildings with a storage only).</summary>
    public const int SlotsPerLevel = 2;
    /// <summary>Builders that may work on one upgrade at once.</summary>
    public const int Builders = 2;

    public const string TextMaxLevel = "Höchste Stufe erreicht";
    public const string TextRunning = "Wird schon ausgebaut";
    public const string TextNotFinished = "Erst fertig bauen";
    public const string TextCannot = "Dieses Gebäude kann nicht ausgebaut werden";
    public const string TextNotOwn = "Das ist nicht euer Gebäude";

    /// <summary>A single work building (workers employed there; no wall, tower, field or pasture).</summary>
    public static bool CanUpgrade(BuildingDef def) =>
        def != null && ((def.WorkerSlots > 0 && (def.Defense == null || DefenseRules.IsTower(def)) && !(def.StepHeight > 0) && def.Role == null) // 0.31: watchtowers too
            || GeneratorRules.UpgradesEfficiency(def) // 0.32: the Holzgenerator (more kW, longer burn per log)
            || PortalRules.IsPortal(def)); // 0.42: a portal's range

    /// <summary>Upgrade steps done (0..MaxLevel-1).</summary>
    public static int Tier(Building b) => Math.Clamp(b?.Tier ?? 0, 0, MaxLevel - 1);

    /// <summary>Level shown to the player (1..MaxLevel).</summary>
    public static int Level(Building b) => 1 + Tier(b);

    /// <summary>Workers the building employs at its level.</summary>
    public static int WorkerSlots(Building b, BuildingDef def)
    {
        if (def == null || def.WorkerSlots <= 0) return 0;
        return def.WorkerSlots + (CanUpgrade(def) && !GeneratorRules.UpgradesEfficiency(def) ? Tier(b) * WorkersPerLevel : 0); // 0.33: the steam engine keeps one stoker
    }

    /// <summary>Storage slots of the building at its level (0 = no storage).</summary>
    public static int StorageSlots(Building b, BuildingDef def)
    {
        if (def == null || def.StorageSlots <= 0) return 0;
        return Math.Min(64, def.StorageSlots + (CanUpgrade(def) ? Tier(b) * SlotsPerLevel : 0));
    }

    /// <summary>
    /// Materials (stockpile keys) of the upgrade to <paramref name="toLevel"/> (2 or 3). 0.31: by the age of the
    /// building type, processed planks (sawmill, "Dorf") replace raw wood the later it gets; stone stays (mined from
    /// the start, it is the masonry). Buildings of the first age ("Siedlung": fisher, hunter, gatherer, well,
    /// forester, coop …) take raw wood and stone for level 2, so they can be upgraded before a sawmill stands, and
    /// planks for level 3; "Dorf" buildings take half planks at level 2 and only planks at level 3; "Handwerk" and
    /// "Industrie" buildings only planks. The sum stays close to the old 30 / 65 (level 3 a little more).
    /// Bricks and tools are left out: bricks come only from the hero's furnace and tools are what the workers
    /// carry - neither has a supply chain into the stockpile yet.
    /// 0.34: level 3 also takes iron bars (<see cref="IronBars"/>: 4 / 6 / 8 by age; smelted in the furnace from
    /// mined iron ore). Upgrades finished in older saves stay; nothing is taken back.
    /// </summary>
    public static List<BuildCost> Cost(BuildingDef def, int toLevel)
    {
        if (PortalRules.IsPortal(def)) return PortalRules.UpgradeCost(toLevel); // 0.42
        int step = Math.Clamp(toLevel - 1, 1, MaxLevel - 1);
        int age = AgeOf(def);
        var list = new List<BuildCost>();
        void Add(string item, int amount)
        {
            if (amount > 0) list.Add(new BuildCost { Item = item, Amount = amount });
        }
        if (age <= 0)
        {
            Add(Wood, step == 1 ? 20 : 15);
            Add(Planks, step == 1 ? 0 : 20);
            Add(Stone, step == 1 ? 10 : 25);
        }
        else if (age == 1)
        {
            Add(Wood, step == 1 ? 10 : 0);
            Add(Planks, step == 1 ? 10 : 35);
            Add(Stone, step == 1 ? 10 : 30);
        }
        else
        {
            Add(Planks, step == 1 ? 20 : 35);
            Add(Stone, step == 1 ? 15 : 40);
        }
        Add(IronRules.Bar, IronBars(def, step + 1)); // 0.34
        return list;
    }

    /// <summary>0.34: iron bars of the upgrade to <paramref name="toLevel"/>: none for level 2; level 3 takes 4 (first age), 6 ("Dorf") or 8 (later ages).</summary>
    public static int IronBars(BuildingDef def, int toLevel)
    {
        if (toLevel < MaxLevel) return 0;
        if (PortalRules.IsPortal(def)) return PortalRules.UpgradeBars; // 0.42
        int age = AgeOf(def);
        return age <= 0 ? 4 : age == 1 ? 6 : 8;
    }

    const string Wood = "item.wood", Planks = "item.planks", Stone = "item.stone";

    /// <summary>Age index of a building type (0 = "Siedlung", 1 = "Dorf", 2 = "Handwerk", 3 = "Industrie"; mod ages by the age list).</summary>
    public static int AgeOf(BuildingDef def) => def?.Age switch
    {
        null or "" or "age.settlement" => 0,
        "age.village" => 1,
        "age.craft" => 2,
        "age.industry" => 3,
        _ => Math.Max(0, TechDatabase.AgeIndex(def.Age)),
    };

    /// <summary>Seconds of work of the upgrade to <paramref name="toLevel"/> (a short construction).</summary>
    public static float Seconds(BuildingDef def, int toLevel) => PortalRules.IsPortal(def) ? PortalRules.UpgradeSeconds(toLevel) : toLevel <= 2 ? 15f : 25f; // 0.42: portals take longer

    /// <summary>Progress 0..1 of the running upgrade (0 = none).</summary>
    public static double Progress(Building b, BuildingDef def)
    {
        if (b?.Upgrade is not float done) return 0;
        return Math.Clamp(done / Math.Max(0.1f, UpgradeLines.Seconds(def, b.UpgradeKind, UpgradeLines.Done(b, b.UpgradeKind))), 0, 1);
    }

    /// <summary>Why the building cannot be upgraded now (null = it can; costs are checked separately).</summary>
    public static string Problem(Building b, BuildingDef def)
    {
        if (b == null || !CanUpgrade(def)) return TextCannot;
        if (b.Construction != null) return TextNotFinished;
        if (b.Upgrade != null) return TextRunning;
        if (Level(b) >= MaxLevel) return TextMaxLevel;
        return null;
    }

    /// <summary>"20 Holz, 10 Stein".</summary>
    public static string CostText(IEnumerable<BuildCost> cost) =>
        string.Join(", ", (cost ?? Enumerable.Empty<BuildCost>()).Select(c => $"{c.Amount} {VillageRules.NameOf(c.Item)}"));

    /// <summary>"Arbeiter 1 → 2 · Lagerplätze 4 → 6" for the next level (empty at the highest level).</summary>
    public static string EffectText(Building b, BuildingDef def)
    {
        if (b == null || def == null || Level(b) >= MaxLevel) return "";
        var next = new Building { Def = b.Def, Tier = Tier(b) + 1 };
        if (PortalRules.IsPortal(def)) return PortalRules.UpgradeEffect; // 0.42: only the range grows
        string text = GeneratorRules.UpgradesEfficiency(def) ? GeneratorRules.EffectText(b, def, next) // 0.33: steam engine too
            : def.WorkerSlots > 0 ? $"{(DefenseRules.IsTower(def) ? "Schützen" : "Arbeiter")} {WorkerSlots(b, def)} → {WorkerSlots(next, def)}" : GeneratorRules.EffectText(b, def, next); // 0.31: tower archers; 0.32: generator
        if (def.StorageSlots > 0) text += $" · Lagerplätze {StorageSlots(b, def)} → {StorageSlots(next, def)}";
        if (DefenseRules.IsTower(def)) text += $" · {TowerRules.EffectText(b, def)}"; // 0.31
        if (ForestryRules.AreaMovable(def.Id)) // 0.38: the work area may grow
            text = (text.Length > 0 ? text + " · " : "") + $"Arbeitsbereich bis {ForestryRules.MaxAreaRadius(b, def):0} m → {ForestryRules.MaxAreaRadius(next, def):0} m";
        if (def.Id == FoodRules.Forester) text += $" · Bäume je Setzling {ForestryRules.Yield(ForestryRules.TreesPerSapling(b))} → {ForestryRules.Yield(ForestryRules.TreesPerSapling(next))}";
        return text;
    }

    /// <summary>Makes the storage list as long as the level allows (new empty slots at the end).</summary>
    public static bool GrowStorage(Building b, BuildingDef def)
    {
        int n = StorageSlots(b, def);
        if (n <= 0) return false;
        b.Storage ??= new List<SlotData>();
        bool changed = false;
        for (int i = 0; i < n; i++)
        {
            if (b.Storage.Any(s => s != null && s.Slot == i)) continue;
            b.Storage.Add(new SlotData { Slot = i, Item = "", Count = 0 });
            changed = true;
        }
        return changed;
    }
}
