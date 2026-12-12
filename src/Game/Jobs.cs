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
    // 0.13: five levels besides "Aus" (0.12 had Aus/Niedrig/Normal/Hoch = 0..3, see MigrateFrom012).
    public const int Off = 0, VeryLow = 1, Low = 2, Normal = 3, High = 4, VeryHigh = 5;
    public const int MaxPriority = VeryHigh;
    /// <summary>Scale of the saved priorities (VillageTeamData.JobScale): 0 = 0.12 (0..3), 1 = 0.13 (0..5).</summary>
    public const int PriorityScale = 1;

    /// <summary>Priorities of a new game ("Normal" for most, "Niedrig" for stone, "Hoch" for building).</summary>
    public static readonly IReadOnlyDictionary<string, int> DefaultPriorities = new Dictionary<string, int>
    {
        ["wood"] = Normal, ["stone"] = Low, ["food"] = Normal, ["build"] = High, ["transport"] = Normal,
    };

    /// <summary>0.13: a 0.12 priority (0 Aus, 1 Niedrig, 2 Normal, 3 Hoch) on the five-level scale (same names).</summary>
    public static int MigrateFrom012(int old) => old switch
    {
        <= 0 => Off,
        1 => Low,
        2 => Normal,
        _ => High,
    };

    /// <summary>0.13: a whole 0.12 priority table on the new scale (null stays null).</summary>
    public static Dictionary<string, int> MigrateFrom012(IReadOnlyDictionary<string, int> old)
    {
        if (old == null) return null;
        var now = new Dictionary<string, int>();
        foreach (var (key, p) in old) now[key] = MigrateFrom012(p);
        return now;
    }

    /// <summary>
    /// 0.13: weight of a priority in <see cref="Score"/>: Sehr niedrig 0.5, Niedrig 1, Normal 2, Hoch 3, Sehr hoch 5
    /// (Niedrig/Normal/Hoch weigh like in 0.12, so migrated worlds behave the same). Strictly rising.
    /// </summary>
    public static double Weight(int priority) => priority switch
    {
        <= 0 => 0,
        VeryLow => 0.5,
        Low => 1,
        Normal => 2,
        High => 3,
        _ => 5,
    };

    /// <summary>All off (automated tests and older worlds in the test modes): idle workers stay idle.</summary>
    public static readonly IReadOnlyDictionary<string, int> OffPriorities = new Dictionary<string, int>
    {
        ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = 0,
    };

    // ---- timing (seconds of play time; the authority's JobTime)

    /// <summary>A resting worker checks again after a random time in this range (0.15: 30–60 s; 0.12–0.14 had 3–8 minutes).</summary>
    public static double RestMinSeconds { get; set; } = 30;
    public static double RestMaxSeconds { get; set; } = 60;
    /// <summary>The job board looks at idle workers this often.</summary>
    public const double ScanInterval = 0.5;
    /// <summary>Most idle workers looked at per scan (the rest wait for the next scan).</summary>
    public const int ScanBudget = 64;
    /// <summary>
    /// 0.19 many workers: with a long queue a scan looks at a share of it (1/16, at most 4 096) instead of 64, so
    /// 30 000 idle workers are not checked only every four minutes; <see cref="ScanTickChecks"/> keeps each tick cheap.
    /// </summary>
    public const int ScanQueueShare = 16, ScanBudgetMax = 4096;
    /// <summary>
    /// 0.19: the board stops for this tick after this many idle workers (the rest follows next tick). 0.37: a count
    /// instead of 0.6 ms of a stopwatch, so the job outcome does not depend on the machine's load.
    /// </summary>
    public const int ScanTickChecks = 160;

    /// <summary>Idle workers looked at in one scan of a queue of <paramref name="queued"/> (0.19; 64 up to 1 024 queued, as before).</summary>
    public static int ScanBudgetFor(int queued) => Math.Clamp(queued / ScanQueueShare, ScanBudget, ScanBudgetMax);
    /// <summary>A worker that just became idle waits this long before the board gives it a job (the player may want it).</summary>
    public const double IdleGrace = 6;
    /// <summary>An idle worker without a job asks again after a random time in this range.</summary>
    public const double RecheckMin = 4, RecheckMax = 9;

    // ---- distances (metres)

    /// <summary>Gatherers stay within this radius of their gather point.</summary>
    public const double GatherRadius = 14;
    /// <summary>The board sends gatherers only to nodes this close to a drop-off.</summary>
    public const double GatherAreaRadius = 45;
    /// <summary>Piles this close to a drop-off are hauled automatically (0.15: covers the whole gather area, so nothing felled is left lying).</summary>
    public const double HaulRadius = GatherAreaRadius + 5;
    /// <summary>0.32: urgency of hauling a pile with saplings (other piles 0.2), so foresters get them before they are buried under wood work.</summary>
    public const double SaplingHaulUrgency = 0.45;
    /// <summary>Longest way (worker → source → target) of an automatic carry job.</summary>
    public const double MaxCarryDistance = 80;
    /// <summary>Automatic jobs (sites, workplaces, hauling, carrying outputs) only go to workers within this distance.</summary>
    public const double MaxJobDistance = 150;
    /// <summary>0.38: a worker that found no way to a workplace does not take that workplace again for this long (seconds of JobTime).</summary>
    public const double UnreachableCooldown = 30;

    // ---- carrying between buildings

    /// <summary>An input is urgent below this share of its wanted amount (only then carriers bring it).</summary>
    public const double UrgentShare = 0.5;
    /// <summary>Outputs are taken to a store from this many items on.</summary>
    public const int OutputCarryMin = 5;
    /// <summary>0.34: outputs of this item are taken from this many on (weapons one by one: troops wait for them).</summary>
    public static int OutputCarryMinOf(string item) => GearRules.IsVillageWeapon(item) ? 1 : OutputCarryMin;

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
        VeryLow => "Sehr niedrig",
        Low => "Niedrig",
        Normal => "Normal",
        High => "Hoch",
        _ => "Sehr hoch",
    };

    /// <summary>
    /// 0.13: a well is staffed with at least this priority ("Niedrig") even when "Nahrung" is off: the water
    /// stock is what the hero drinks, and nobody expects a well to stand empty. Only when every category is
    /// off (the player stopped all work, also the test modes) the well stays empty too.
    /// </summary>
    public const int WellMinPriority = Low;

    /// <summary>The priority a workplace job of <paramref name="buildingDef"/> really gets (the category's, raised for wells, see <see cref="WellMinPriority"/>).</summary>
    public static int WorkPriority(string buildingDef, int categoryPriority, bool anyOn) =>
        buildingDef == VillageRules.Well && anyOn ? Math.Max(categoryPriority, WellMinPriority) : categoryPriority;

    /// <summary>Priority of a category in a priority table (missing = 0).</summary>
    public static int Priority(IReadOnlyDictionary<string, int> table, JobCategory c) =>
        table != null && table.TryGetValue(KeyOf(c), out int p) ? Math.Clamp(p, 0, MaxPriority) : 0;

    /// <summary>
    /// How attractive an open job is for a worker: priority (<see cref="Weight"/>), urgency (0..1) and distance, divided by the
    /// workers already in the category (so the workers spread over the categories by their priorities).
    /// 0 = not at all (priority off).
    /// </summary>
    public static double Score(int priority, double urgency, double distance, int workersInCategory)
    {
        if (priority <= 0) return 0;
        return Weight(priority) * (1 + Math.Clamp(urgency, 0, 1)) / (1 + 0.35 * Math.Max(0, workersInCategory)) / (1 + Math.Max(0, distance) / 30);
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
    public static int SiteWorkers(BuildingDef def) => def == null ? 1 : Math.Clamp((BuildingSizeRules.BalanceCells(def) + 2) / 3, 2, 6); // 0.37: from the 0.36 footprint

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

    // ---- 0.15 job logic (demand-driven gathering, store-blocked workers, idle builders)

    /// <summary>Workers chop trees at this share of the node's speed (0.15: a quarter; upgrades may raise it later). The hero is not affected.</summary>
    public const double WorkerChopFactor = 0.25;

    /// <summary>Base gather speed factor of a worker on a node kind (trees: <see cref="WorkerChopFactor"/>, rocks 1).</summary>
    public static double WorkerGatherFactor(ResourceKind kind) => kind == ResourceKind.Tree ? WorkerChopFactor : 1.0;

    /// <summary>
    /// Demand-driven gathering: the board sends one more gatherer for a stockpile item only while the free
    /// room is at least a load for every gatherer already out on it plus this one
    /// (free ≥ (gatherers + 1) · carry). int.MaxValue = no limit.
    /// </summary>
    public static bool GatherWanted(int free, int gatherers, int carry)
    {
        if (free == int.MaxValue) return true;
        carry = Math.Max(1, carry);
        return (long)free >= (long)(Math.Max(0, gatherers) + 1) * carry;
    }

    /// <summary>
    /// After unloading, an automatic gatherer goes on only while the room left still takes a load from every
    /// gatherer of that item (itself included): free ≥ gatherers · carry. Otherwise it asks the board for other work.
    /// </summary>
    public static bool KeepGathering(int free, int gatherers, int carry)
    {
        if (free == int.MaxValue) return true;
        carry = Math.Max(1, carry);
        return free > 0 && (long)free >= (long)Math.Max(1, gatherers) * carry;
    }

    /// <summary>Idle workers may join a site beyond its builder slots up to this many in all (helping out beats standing around).</summary>
    public static int SiteWorkersWhenIdle(int slots) => Math.Max(1, slots) * 2;

    /// <summary>Resting idle workers look for construction and repair jobs this often while the team has some open.</summary>
    public const double BuildWakeSeconds = 5;

    public const string TextBlocked = "Lager voll – sucht andere Arbeit";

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
    /// Most of a stockpile key (item id) a team may hold: the sum of "storageCap" of its finished buildings;
    /// 0.32: each food item has its own, lower cap ("foodItemCap", in items) and Nahrung (VillageRules.Food,
    /// the sum of all food items in points) has no cap of its own any more. A team without any storage
    /// building (not even a site; tests, worlds without a village) has no limit: int.MaxValue.
    /// </summary>
    public static int Capacity(IEnumerable<Building> buildings, int team, string key)
    {
        if (buildings == null) return int.MaxValue;
        if (key == VillageRules.Food) return int.MaxValue; // 0.32: limited per food item only
        bool any = false;
        long cap = 0;
        bool food = VillageRules.IsFood(key), water = key == VillageRules.Water; // 0.13: water stock
        foreach (var b in buildings)
        {
            if (VillageRules.TeamOf(b) != team) continue;
            var def = BuildingDatabase.Get(b.Def);
            if (def == null || (def.StorageCap <= 0 && def.FoodStorageCap <= 0 && def.WaterStorageCap <= 0 && def.EffectiveFoodItemCap <= 0)) continue;
            any = true;
            if (b.Construction != null) continue;
            cap += Math.Max(0, StoreRules.Scale(food ? def.EffectiveFoodItemCap : water ? def.WaterStorageCap : def.StorageCap, b)); // 0.36: +30 % per store level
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

    /// <summary>0.15: capacity with the team's "storage.capacity" research bonus in percent (what the authority enforces; the HUD shows the same).</summary>
    public static int Capacity(IEnumerable<Building> buildings, int team, string key, double storagePercent)
    {
        int cap = Capacity(buildings, team, key);
        if (cap == int.MaxValue) return cap;
        return (int)Math.Min(int.MaxValue - 1, Math.Round(cap * Math.Max(0.1, 1.0 + storagePercent / 100.0)));
    }

    /// <summary>0.15: how many of <paramref name="add"/> a stock of <paramref name="count"/> with capacity <paramref name="cap"/> accepts (never above the cap; nothing when already over it).</summary>
    public static int Accept(int count, int cap, int add)
    {
        if (add <= 0) return 0;
        if (cap == int.MaxValue) return add;
        return (int)Math.Clamp((long)cap - count, 0, add);
    }

    /// <summary>"120 / 300" or just "120" without a limit.</summary>
    public static string Text(int count, int cap) => cap == int.MaxValue ? count.ToString() : $"{count} / {cap}";

    /// <summary>Share of the capacity in use (0 without a limit).</summary>
    public static double Fill(int count, int cap) => cap == int.MaxValue || cap <= 0 ? (cap == 0 && count >= 0 ? 1 : 0) : (double)count / cap;
}
