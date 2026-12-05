using System;
using System.Collections.Generic;

namespace ModularSandbox.Game;

// Job board rules (0.12, roadmap stage 31): storage capacity per item, job categories and their
// priorities, scoring of open jobs, rest times. Godot-free (also compiled into CoreTests); the
// authority side lives in src/Net/GameAuthority.Jobs.cs, the clients use the same rules to show
// capacities (computed from the mirrored buildings) and job names.

/// <summary>Job categories the player weights at the town centre.</summary>
public enum JobCategory : byte
{
    Wood = 0,
    Stone = 1,
    Food = 2,
    Build = 3,
    Transport = 4,
}

/// <summary>Numbers and texts of the job board.</summary>
public static class JobRules
{
    public const int CategoryCount = 5;
    /// <summary>Keys of the categories (JobPriorityCommand, VillageTeamData.Jobs), in enum order.</summary>
    public static readonly string[] Keys = { "wood", "stone", "food", "build", "transport" };
    public const int MaxPriority = 3;

    /// <summary>Priorities of a new game ("Normal" for most, "Hoch" for building).</summary>
    public static readonly IReadOnlyDictionary<string, int> DefaultPriorities = new Dictionary<string, int>
    {
        ["wood"] = 2, ["stone"] = 1, ["food"] = 2, ["build"] = 3, ["transport"] = 2,
    };

    /// <summary>All off (automated tests and older worlds in the test modes): idle workers stay idle.</summary>
    public static readonly IReadOnlyDictionary<string, int> OffPriorities = new Dictionary<string, int>
    {
        ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = 0,
    };

    // ---- timing (seconds of play time; the authority's JobTime)

    /// <summary>A resting worker checks again after a random time in this range (3–8 minutes).</summary>
    public static double RestMinSeconds { get; set; } = 180;
    public static double RestMaxSeconds { get; set; } = 480;
    /// <summary>The job board looks at idle workers this often.</summary>
    public const double ScanInterval = 0.5;
    /// <summary>Most idle workers looked at per scan (the rest wait for the next scan).</summary>
    public const int ScanBudget = 64;
    /// <summary>A worker that just became idle waits this long before the board gives it a job (the player may want it).</summary>
    public const double IdleGrace = 6;
    /// <summary>An idle worker without a job asks again after a random time in this range.</summary>
    public const double RecheckMin = 4, RecheckMax = 9;

    // ---- distances (metres)

    /// <summary>Gatherers stay within this radius of their gather point.</summary>
    public const double GatherRadius = 14;
    /// <summary>The board sends gatherers only to nodes this close to a drop-off.</summary>
    public const double GatherAreaRadius = 45;
    /// <summary>Piles this close to a drop-off are hauled automatically.</summary>
    public const double HaulRadius = 40;
    /// <summary>Longest way (worker → source → target) of an automatic carry job.</summary>
    public const double MaxCarryDistance = 80;
    /// <summary>Automatic jobs (sites, workplaces, hauling, carrying outputs) only go to workers within this distance.</summary>
    public const double MaxJobDistance = 150;

    // ---- carrying between buildings

    /// <summary>An input is urgent below this share of its wanted amount (only then carriers bring it).</summary>
    public const double UrgentShare = 0.5;
    /// <summary>Outputs are taken to a store from this many items on.</summary>
    public const int OutputCarryMin = 5;

    public const string TextResting = "Ruht sich aus (Lager voll)";
    public const string TextWorking = "Arbeitet";
    public const string TextCarrying = "Trägt Waren";

    public static string NameOf(JobCategory c) => c switch
    {
        JobCategory.Wood => "Holz",
        JobCategory.Stone => "Stein",
        JobCategory.Food => "Nahrung",
        JobCategory.Build => "Bauen",
        _ => "Transport",
    };

    public static string KeyOf(JobCategory c) => Keys[(int)c];

    public static JobCategory? Parse(string key)
    {
        int i = Array.IndexOf(Keys, key);
        return i >= 0 ? (JobCategory)i : null;
    }

    public static string PriorityText(int p) => p switch
    {
        <= 0 => "Aus",
        1 => "Niedrig",
        2 => "Normal",
        _ => "Hoch",
    };

    /// <summary>Priority of a category in a priority table (missing = 0).</summary>
    public static int Priority(IReadOnlyDictionary<string, int> table, JobCategory c) =>
        table != null && table.TryGetValue(KeyOf(c), out int p) ? Math.Clamp(p, 0, MaxPriority) : 0;

    /// <summary>
    /// How attractive an open job is for a worker: priority, urgency (0..1) and distance, divided by the
    /// workers already in the category (so the workers spread over the categories by their priorities).
    /// 0 = not at all (priority off).
    /// </summary>
    public static double Score(int priority, double urgency, double distance, int workersInCategory)
    {
        if (priority <= 0) return 0;
        return priority * (1 + Math.Clamp(urgency, 0, 1)) / (1 + 0.35 * Math.Max(0, workersInCategory)) / (1 + Math.Max(0, distance) / 30);
    }

    /// <summary>Rest time of a worker (randomised per worker and rest: unit id and the time it lay down).</summary>
    public static double RestSeconds(long unitId, double now)
    {
        ulong h = (ulong)unitId * 0x9E3779B97F4A7C15UL ^ (ulong)BitConverter.DoubleToInt64Bits(Math.Floor(now * 4));
        h ^= h >> 31;
        h *= 0xBF58476D1CE4E5B9UL;
        h ^= h >> 29;
        double f = (h >> 11) / (double)(1UL << 53);
        return RestMinSeconds + (RestMaxSeconds - RestMinSeconds) * f;
    }

    /// <summary>Recheck delay of an idle worker without a job (randomised like the rest time).</summary>
    public static double RecheckSeconds(long unitId, double now)
    {
        double f = (RestSeconds(unitId, now + 17) - RestMinSeconds) / Math.Max(1e-6, RestMaxSeconds - RestMinSeconds);
        return RecheckMin + (RecheckMax - RecheckMin) * Math.Clamp(f, 0, 1);
    }

    /// <summary>Job category of a workplace building ("jobCategory", default food).</summary>
    public static JobCategory CategoryOf(BuildingDef def) => Parse(def?.JobCategory) ?? JobCategory.Food;

    /// <summary>Workers that may build on one site at once (bigger sites take more).</summary>
    public static int SiteWorkers(BuildingDef def) => def == null ? 1 : Math.Clamp((def.SizeX * def.SizeZ + 2) / 3, 2, 6);

    /// <summary>
    /// Job category of a unit's current order (null = idle or moving). <paramref name="building"/> resolves
    /// workplace ids (Work orders) to their definitions.
    /// </summary>
    public static JobCategory? CategoryOf(Unit u, Func<long, BuildingDef> building)
    {
        switch (u?.Order)
        {
            case UnitOrder.Gather:
                return u.GatherKind == ResourceKind.Rock ? JobCategory.Stone : JobCategory.Wood;
            case UnitOrder.Build:
                return JobCategory.Build;
            case UnitOrder.Haul:
            case UnitOrder.Carry:
                return JobCategory.Transport;
            case UnitOrder.Work:
                return CategoryOf(building?.Invoke(u.Target));
            default:
                return null;
        }
    }

    /// <summary>True for items of a building's "inputs".</summary>
    public static bool IsInput(BuildingDef def, string item)
    {
        if (def?.Inputs == null || item == null) return false;
        foreach (var c in def.Inputs)
            if (c?.Item == item) return true;
        return false;
    }
}

/// <summary>Storage capacity of a team per stockpile key (0.12): finished town centres and storehouses.</summary>
public static class StorageRules
{
    /// <summary>
    /// Most of a stockpile key (item id or VillageRules.Food in points) a team may hold: the sum of
    /// "storageCap" ("foodStorageCap" for Nahrung) of its finished buildings. A team without any storage
    /// building (not even a site; tests, worlds without a village) has no limit: int.MaxValue.
    /// </summary>
    public static int Capacity(IEnumerable<Building> buildings, int team, string key)
    {
        if (buildings == null) return int.MaxValue;
        bool any = false;
        long cap = 0;
        bool food = key == VillageRules.Food;
        foreach (var b in buildings)
        {
            if (VillageRules.TeamOf(b) != team) continue;
            var def = BuildingDatabase.Get(b.Def);
            if (def == null || (def.StorageCap <= 0 && def.FoodStorageCap <= 0)) continue;
            any = true;
            if (b.Construction != null) continue;
            cap += Math.Max(0, food ? def.FoodStorageCap : def.StorageCap);
        }
        return any ? (int)Math.Min(cap, int.MaxValue - 1) : int.MaxValue;
    }

    /// <summary>Free room for a stockpile key (0 = full).</summary>
    public static int Free(IEnumerable<Building> buildings, VillageStore store, int team, string key)
    {
        int cap = Capacity(buildings, team, key);
        if (cap == int.MaxValue) return int.MaxValue;
        return Math.Max(0, cap - (store?.Count(team, key) ?? 0));
    }

    /// <summary>"120 / 300" or just "120" without a limit.</summary>
    public static string Text(int count, int cap) => cap == int.MaxValue ? count.ToString() : $"{count} / {cap}";

    /// <summary>Share of the capacity in use (0 without a limit).</summary>
    public static double Fill(int count, int cap) => cap == int.MaxValue || cap <= 0 ? (cap == 0 && count >= 0 ? 1 : 0) : (double)count / cap;
}
