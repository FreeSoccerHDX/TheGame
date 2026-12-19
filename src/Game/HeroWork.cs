using System;

namespace Gnomeworks.Game;

/// <summary>
/// 0.13: the hero works at a production building himself, like one more worker (GameAuthority.HeroWork.cs):
/// field (sow, harvest), mill (grind), fisher, hunter, gatherer (one trip's yield per cycle at the hut),
/// well (draw water), mine (he stays at the portal and hews stone like one miner, straight into the
/// stockpile) and forester (plants one sapling from the forester's store or the stockpile per cycle in the
/// work area). He has to stay next to it; walking away ends it. Items still cannot be put in by hand.
/// </summary>
public static class HeroWorkRules
{
    /// <summary>Metres from the footprint within which the hero works (the authority adds GameAuthority.ReachSlack).</summary>
    public const double Reach = 2.5;
    /// <summary>Seconds of one swing of the hero's work animation.</summary>
    public const float Cycle = 1.1f;
    /// <summary>Fisher, hunter, gatherer: seconds added to the worker's work time for the trip a worker would walk.</summary>
    public const double TripSeconds = 6;

    public const string TextStopped = "Mitarbeit beendet";
    public const string TextCannot = "Hier kannst du nicht mitarbeiten";

    /// <summary>True for the buildings the hero can work at.</summary>
    public static bool CanWork(BuildingDef def) => def != null && (CanWork(def.Id) || MineRules.IsMine(def));

    public static bool CanWork(string defId) => defId is FoodRules.Field or FoodRules.Mill or FoodRules.Fisher or FoodRules.Hunter
        or FoodRules.Gatherer or VillageRules.Well or FoodRules.Forester or MineRules.Mine // 0.13: mine and forester too
        or HerdRules.Pasture or HerdRules.Coop || IsMine(defId); // 0.14

    /// <summary>True for a mine def (building.mine or any def with a "mine" block).</summary>
    /// <summary>
    /// 0.34: the hero himself works ("Mitarbeiten") only on the field; at every other production building (quarry, forester,
    /// gatherer, mill …) only workers produce – the hero opens the window there to put inputs in and take products out.
    /// </summary>
    public static bool HeroMayWork(BuildingDef def) => def != null && HeroMayWork(def.Id);

    public static bool HeroMayWork(string defId) => defId == FoodRules.Field;

    public const string TextOnlyWorkers = "Hier arbeiten nur Arbeiter – du kannst Waren hineinlegen und herausnehmen";

    public static bool IsMine(string defId) => defId == MineRules.Mine || (defId != null && MineRules.IsMine(BuildingDatabase.Get(defId)));

    /// <summary>The tool (animation) of the hero while he works there: "pickaxe" (hoe swing, hewing), "hammer" or "hand".</summary>
    public static string ToolOf(string defId) => defId switch
    {
        FoodRules.Field => "pickaxe",
        FoodRules.Mill => "hammer",
        _ when IsMine(defId) => "pickaxe",
        _ => "hand",
    };

    /// <summary>German activity text ("Feld bestellen", "Mahlen" …).</summary>
    public static string ActivityText(string defId) => defId switch
    {
        FoodRules.Field => "Feld bestellen",
        FoodRules.Mill => "Mahlen",
        FoodRules.Fisher => "Fischen",
        FoodRules.Hunter => "Jagen",
        FoodRules.Gatherer => "Äpfel sammeln",
        VillageRules.Well => "Wasser schöpfen",
        FoodRules.Forester => "Setzlinge pflanzen",
        HerdRules.Pasture => "Schafe versorgen", // 0.14
        HerdRules.Coop => "Hühner versorgen",
        DrillRules.Drill => "Bohren", // 0.46
        _ when IsMine(defId) => "Stein hauen",
        _ => "Mitarbeiten",
    };

    /// <summary>Seconds of one work cycle at the building (sowing or harvesting the whole field, one bread, one trip, one water).</summary>
    public static double CycleSeconds(string defId) => defId switch
    {
        FoodRules.Field => FoodRules.SowSeconds,
        FoodRules.Mill => FoodRules.MillSeconds,
        FoodRules.Fisher => FoodRules.FishSeconds + TripSeconds,
        FoodRules.Hunter => FoodRules.HuntSeconds + TripSeconds,
        FoodRules.Gatherer => FoodRules.PickSeconds + TripSeconds,
        VillageRules.Well => 1.0 / VillageRules.WellWaterPerSecond,
        FoodRules.Forester => FoodRules.PlantSeconds + TripSeconds,
        HerdRules.Pasture => HerdRules.TaskSeconds(HerdRules.Shear), // 0.14
        HerdRules.Coop => HerdRules.TaskSeconds(HerdRules.Eggs),
        _ when IsMine(defId) => MineItemSeconds(BuildingDatabase.Get(defId)),
        _ => 5,
    };

    /// <summary>Mine: seconds the hero (like one miner) needs for one item of the mine's first product (10 s at 6 a minute).</summary>
    public static double MineItemSeconds(BuildingDef def)
    {
        var first = def?.Mine?.Produces?.Find(y => y != null && y.PerMinute > 0);
        return first == null ? 10 : 60.0 / first.PerMinute;
    }

    /// <summary>True when the hero stands close enough to work at the building.</summary>
    public static bool InReach(Footprint f, double x, double z, double slack = 0) => f.DistanceTo(x, z) <= Reach + slack;
}

/// <summary>
/// 0.13: a building clicked in build mode beyond the placement reach (BuildRules.Reach) is not refused:
/// the hero walks there first and only then places it (Main, MainConstruction.cs). Until he arrives no
/// site exists, so no worker can start on it. Costs and the spot are checked again at the placement.
/// </summary>
public sealed record PendingPlacement(string Def, int X, int Z, int Rotation, int Level, int Series)
{
    public Footprint Footprint => Footprint.Of(BuildingDatabase.Get(Def), X, Z, Rotation);
}

/// <summary>Where the hero walks for a pending placement and when he is close enough to place it.</summary>
public static class PlacementWalk
{
    /// <summary>The hero stands this far from the footprint to place (well inside BuildRules.Reach, not in the way).</summary>
    public const double StandOff = 2.5;
    /// <summary>Placing is allowed this much inside the reach (the authority's check must pass for sure).</summary>
    public const double Margin = 1.0;

    /// <summary>True when the hero at (x, z) can place the footprint.</summary>
    public static bool Arrived(Footprint f, double x, double z) => BuildRules.InReach(f, x, z, -Margin);

    /// <summary>The point the hero walks to: <see cref="StandOff"/> from the footprint on his side of it.</summary>
    public static (double X, double Z) ApproachPoint(Footprint f, double x, double z)
    {
        double cx = Math.Clamp(x, f.X0, f.X1), cz = Math.Clamp(z, f.Z0, f.Z1);
        double dx = x - cx, dz = z - cz, d = Math.Sqrt(dx * dx + dz * dz);
        if (d < 1e-6)
        {
            dx = x - f.CenterX;
            dz = z - f.CenterZ;
            d = Math.Sqrt(dx * dx + dz * dz);
            if (d < 1e-6) (dx, dz, d) = (0, 1, 1);
        }
        return (cx + dx / d * StandOff, cz + dz / d * StandOff);
    }
}
