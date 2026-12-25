using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.50: the job board on its own, so parts outside of GameAuthority can work with it.

/// <summary>One entry of the job board.</summary>
internal sealed class OpenJob
{
    public JobCategory Cat;
    public UnitOrder Order;
    public long Target, Source;
    public string Item;
    public string Tag;
    public double X, Z;
    public int Slots;
    public double Urgency;
    /// <summary>0.13: lowest priority of this job whatever its category says (wells: JobRules.WellMinPriority).</summary>
    public int MinPriority;
    /// <summary>0.36: score factor of the building's priority (BuildingPriorityRules.Factor).</summary>
    public double Boost = 1;
    /// <summary>0.36: fetch reserved upgrade materials from a store to the building (UpgradeWait).</summary>
    public bool Up;
    // 0.12 many units: worked out once per board instead of for every worker (see Prepare).
    public int Taken;
    /// <summary>0.45: goods to carry (0 = no carrier job) and what the carriers already on it take (ExpectedLoad: handcarts).</summary>
    public int Amount, TakenLoad;
    /// <summary>Nobody more is needed.</summary>
    public bool Full(int slots) => Taken >= slots || Amount > 0 && TakenLoad >= Amount;
    public bool Blocked;
    public double StoreDistance;
    public Building StoreDrop;
}

/// <summary>The open work of a clan: made by GameAuthority.BuildBoard, read by workers and drones.</summary>
internal sealed class JobBoard
{
    public int Team;
    public readonly int[] Priority = new int[JobRules.CategoryCount];
    public bool AnyPriority;
    /// <summary>The team's level, its carriers now and how many it may have (GameAuthority.Transport.cs).</summary>
    public int Level, Porters, PorterQuota;
    /// <summary>The number of carriers is fixed by the player: they stay carriers.</summary>
    public bool PortersFixed;
    /// <summary>0.43: items one worker of the team carries (with research): carrier places of a job are counted in it.</summary>
    public int Carry = UnitRules.CarryCapacity;
    /// <summary>0.45: the same with a handcart; carts in the stock nobody is on his way to.</summary>
    public int CartCarry = UnitRules.CarryCapacity, Carts;
    /// <summary>0.45: what the carriers on a job take (key as Taken).</summary>
    public readonly Dictionary<(long, string), int> Loads = new();
    /// <summary>Least and most workers per category by the if-then rules (-1 = none).</summary>
    public readonly int[] Least = new int[JobRules.CategoryCount], Most = new int[JobRules.CategoryCount];
    /// <summary>0.17: the team has squads (level 4 rules).</summary>
    public bool Squads;
    public readonly int[] InCategory = new int[JobRules.CategoryCount];
    public readonly List<Building> DropOffs = new();
    /// <summary>Footprints of DropOffs (same order; 0.12 many units: no def lookup per distance).</summary>
    public readonly List<Footprint> DropFeet = new();
    /// <summary>Cell size of DropGrid (larger than HaulRadius plus half a building).</summary>
    public const double DropCell = 64;
    public Dictionary<(int, int), List<int>> DropGrid;
    public readonly List<OpenJob> Jobs = new();
    public readonly Dictionary<(long, string), int> Taken = new();
    /// <summary>Output stocks of production buildings by item (sources of inputs).</summary>
    public readonly Dictionary<string, List<(Building B, int Count)>> Outputs = new();
    public readonly Dictionary<ResourceId, int> Claims = new();
    public readonly Dictionary<(long, ResourceKind), List<(ResourceId Id, NodeFacts F)>> NodesNear = new();
    /// <summary>0.15: automatic gatherers per ResourceKind (not resting), plus those this board sent.</summary>
    public readonly int[] Gathering = new int[8];
    /// <summary>0.36: trees per woodcutter hut area (GameAuthority.WoodcutterAreas.cs) and "the huts have no tree left".</summary>
    public readonly Dictionary<(double, double), List<(ResourceId Id, NodeFacts F)>> HutTrees = new();
    public bool HutsNoTree;
    /// <summary>Why workers it finds nothing for stay idle (worked out on demand).</summary>
    public string IdleWhy;
    /// <summary>0.49: there is work that goes on at night (worked out on demand).</summary>
    public bool? NightWork;
    /// <summary>0.39: open marked nodes with free places, their bounds, places left, workers that compared them (GameAuthority.ClearMarks.cs).</summary>
    public readonly List<GameAuthority.ClearTarget> Marks = new();
    public double MarkX0 = double.MaxValue, MarkX1 = double.MinValue, MarkZ0 = double.MaxValue, MarkZ1 = double.MinValue;
    public int MarkSlots, MarkChecks;

    /// <summary>Somebody does this job: one more on it, with the goods he takes.</summary>
    public void Take(long id, string tag, int load = 0)
    {
        Taken[(id, tag)] = Taken.GetValueOrDefault((id, tag)) + 1;
        if (load > 0) Loads[(id, tag)] = Loads.GetValueOrDefault((id, tag)) + load;
    }
}
