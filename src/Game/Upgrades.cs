using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularSandbox.Game;

// Building upgrades (0.15, "Ausbau"): a finished single work building (mill, mine, sawmill, fisher, hunter,
// gatherer, forester, well, coop …) can be upgraded twice (levels 1..3). Each level employs one more worker
// and (with a storage) holds two more storage slots. The player starts an upgrade in the building window
// (UpgradeBuildingCommand): the raw wood and stone are taken from the village stockpile at once, then
// workers (job board, category "Bauen") or the hero work on it like on a short construction site; the
// building keeps working meanwhile. State: Building.Tier (steps done, 0 = level 1, older saves) and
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
        def != null && def.WorkerSlots > 0 && def.Defense == null && !(def.StepHeight > 0) && def.Role == null;

    /// <summary>Upgrade steps done (0..MaxLevel-1).</summary>
    public static int Tier(Building b) => Math.Clamp(b?.Tier ?? 0, 0, MaxLevel - 1);

    /// <summary>Level shown to the player (1..MaxLevel).</summary>
    public static int Level(Building b) => 1 + Tier(b);

    /// <summary>Workers the building employs at its level.</summary>
    public static int WorkerSlots(Building b, BuildingDef def)
    {
        if (def == null || def.WorkerSlots <= 0) return 0;
        return def.WorkerSlots + (CanUpgrade(def) ? Tier(b) * WorkersPerLevel : 0);
    }

    /// <summary>Storage slots of the building at its level (0 = no storage).</summary>
    public static int StorageSlots(Building b, BuildingDef def)
    {
        if (def == null || def.StorageSlots <= 0) return 0;
        return Math.Min(64, def.StorageSlots + (CanUpgrade(def) ? Tier(b) * SlotsPerLevel : 0));
    }

    /// <summary>Raw materials (stockpile keys) of the upgrade to <paramref name="toLevel"/> (2 or 3).</summary>
    public static List<BuildCost> Cost(BuildingDef def, int toLevel)
    {
        int step = Math.Clamp(toLevel - 1, 1, MaxLevel - 1);
        return new List<BuildCost>
        {
            new() { Item = "item.wood", Amount = step == 1 ? 20 : 40 },
            new() { Item = "item.stone", Amount = step == 1 ? 10 : 25 },
        };
    }

    /// <summary>Seconds of work of the upgrade to <paramref name="toLevel"/> (a short construction).</summary>
    public static float Seconds(BuildingDef def, int toLevel) => toLevel <= 2 ? 15f : 25f;

    /// <summary>Progress 0..1 of the running upgrade (0 = none).</summary>
    public static double Progress(Building b, BuildingDef def)
    {
        if (b?.Upgrade is not float done) return 0;
        return Math.Clamp(done / Math.Max(0.1f, Seconds(def, Level(b) + 1)), 0, 1);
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
        string text = $"Arbeiter {WorkerSlots(b, def)} → {WorkerSlots(next, def)}";
        if (def.StorageSlots > 0) text += $" · Lagerplätze {StorageSlots(b, def)} → {StorageSlots(next, def)}";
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
