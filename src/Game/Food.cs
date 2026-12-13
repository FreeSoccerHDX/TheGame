using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularSandbox.Game;

// Food chain and forestry of the village (0.12, roadmap stage 32): field → grain → mill → bread,
// fisher's hut → fish, hunting lodge → Jagdfleisch, gatherer's hut → apples, forester → saplings that
// grow into trees again. Godot-free (also compiled into CoreTests). The authority runs the workers
// (GameAuthority.Food.cs); the state of a building lives in Building.Food (saved and synced with the
// building). Food values of the items come from items.json ("food"), the stockpile converts them
// into Nahrung on deposit (VillageRules.KeyOf).

/// <summary>Numbers, ids and texts of the food and forestry buildings.</summary>
public static class FoodRules
{
    public const string Field = "building.field";
    public const string Mill = "building.mill";
    public const string Fisher = "building.fisher";
    public const string Hunter = "building.hunter";
    public const string Gatherer = "building.gatherer";
    public const string Forester = "building.forester";
    /// <summary>Build menu tab of the food buildings (the forester stands in "Dorf").</summary>
    public const string Category = "Nahrung";

    public const string Grain = "item.grain";
    public const string Bread = "item.bread";
    public const string Fish = "item.fish";
    public const string Venison = "item.venison";
    public const string Apple = "item.apple";

    /// <summary>All building ids with a worker behaviour of this file.</summary>
    public static readonly string[] Workplaces = { Field, Mill, Fisher, Hunter, Gatherer, Forester };

    // ---------------------------------------------------------------- field
    /// <summary>Seconds of sowing work (split over <see cref="FieldSpots"/> spots).</summary>
    public const double SowSeconds = 6;
    /// <summary>Game seconds from sowing to ripe grain.</summary>
    public const double GrowSeconds = 240;
    public const double HarvestSeconds = 6;
    /// <summary>Grain of one harvest of a 4×4 field.</summary>
    public const int GrainPerHarvest = 10;
    /// <summary>Spots inside the field the farmer works at, relative to the footprint (0..1).</summary>
    public static readonly (double U, double V)[] FieldSpots = { (0.3, 0.3), (0.7, 0.7) };
    /// <summary>Growth stages: 0 bare, 1 sown, 2 sprouting, 3 growing, 4 ripe.</summary>
    public const int RipeStage = 4;

    // ---------------------------------------------------------------- mill
    /// <summary>0.15: 8 grain per bread (was 2); 0.34: 6; the mill works like a recipe (WorkRecipe, GameAuthority.MillWork.cs).</summary>
    public const int GrainPerBread = 6;
    /// <summary>Seconds of milling and baking per bread (0.34: 30 s at level 1; every level adds a miller, each adds his time to the batch).</summary>
    public const double MillSeconds = 30;

    // ---------------------------------------------------------------- fisher, hunter, gatherer
    public const double FishSeconds = 8;
    public const int FishPerTrip = 3;
    /// <summary>Fish in the waters of one hut at most; they come back at <see cref="FishRegenPerMinute"/>.</summary>
    public const double FishStock = 24;
    public const double FishRegenPerMinute = 2;
    /// <summary>The shore spot is searched within this distance of the hut; the hut must stand this close to water.</summary>
    public const double FishRange = 10;
    public const double HuntSeconds = 6;
    public const int VenisonPerTrip = 3;
    public const double GameStock = 18;
    public const double GameRegenPerMinute = 1.2;
    /// <summary>The hunter roams between these distances from the lodge.</summary>
    public const double HuntMin = 12, HuntMax = 24;
    public const double PickSeconds = 5;
    public const int ApplesPerTree = 3;
    /// <summary>A picked tree bears again after this many game seconds.</summary>
    public const double TreeRegrowSeconds = 300;
    public const double GatherRange = 16;

    // ---------------------------------------------------------------- forester
    public const double ForestRange = 16;
    public const double PlantSeconds = 4;
    /// <summary>Game seconds from planting to a grown tree.</summary>
    public const double SaplingGrowSeconds = 300;
    /// <summary>Most growing saplings of one forester.</summary>
    public const int MaxSaplings = 8;
    /// <summary>Sapling stages shown: 0 seedling .. 3 young tree.</summary>
    public const int SaplingStages = 4;

    public const string TextNeedsWater = "Die Fischerhütte muss am Wasser stehen";

    public static bool IsWorkplace(string def) => def != null && Workplaces.Contains(def);

    /// <summary>Growth stage of a field at game time <paramref name="now"/> (0 bare … 4 ripe).</summary>
    public static int FieldStage(FoodState s, double now)
    {
        if (s == null || s.Sown == 0) return 0; // 0 = bare (a test time jump may make it negative)
        double t = Math.Clamp((now - s.Sown) / GrowSeconds, 0, 1);
        return t >= 1 ? RipeStage : 1 + (int)Math.Floor(t * 3); // 1, 2, 3 while growing
    }

    /// <summary>Stage of a sapling (0..SaplingStages-1) at game time <paramref name="now"/>.</summary>
    public static int SaplingStage(Sapling s, double now) =>
        s == null ? 0 : Math.Clamp((int)Math.Floor((now - s.Planted) / SaplingGrowSeconds * SaplingStages), 0, SaplingStages - 1);

    public static bool SaplingGrown(Sapling s, double now) => s != null && now - s.Planted >= SaplingGrowSeconds;

    /// <summary>Fish or game left at <paramref name="now"/> (lazy regeneration from the last change; never touched = full).</summary>
    public static double StockLeft(FoodState s, double max, double regenPerMinute, double now)
    {
        if (s == null || s.Stock < 0) return max;
        return Math.Min(max, s.Stock + Math.Max(0, now - s.StockTime) / 60.0 * regenPerMinute);
    }

    /// <summary>Takes up to <paramref name="want"/> whole units from the stock; returns how many were taken.</summary>
    public static int TakeStock(FoodState s, double max, double regenPerMinute, double now, int want)
    {
        double left = StockLeft(s, max, regenPerMinute, now);
        int take = Math.Max(0, Math.Min(want, (int)Math.Floor(left + 1e-9)));
        s.Stock = left - take;
        s.StockTime = now;
        return take;
    }

    /// <summary>Stock parameters of a hut type (fisher, hunter), or (0, 0).</summary>
    public static (double Max, double Regen) StockOf(string def) => def switch
    {
        Fisher => (FishStock, FishRegenPerMinute),
        Hunter => (GameStock, GameRegenPerMinute),
        _ => (0, 0),
    };

    /// <summary>A placement rule of the food buildings (fisher's hut needs water close by), or null.</summary>
    public static string PlacementProblem(BuildingDef def, Footprint f, Func<double, double, float> groundAt, float waterLevel)
    {
        if (def?.Id != Fisher || groundAt == null) return null;
        return ShoreNear(f, groundAt, waterLevel) == null ? TextNeedsWater : null;
    }

    /// <summary>
    /// A land spot next to water within <see cref="FishRange"/> of the footprint, nearest first
    /// (scanned on rings of 1 m), or null if there is no water close by.
    /// </summary>
    public static (double X, double Z)? ShoreNear(Footprint f, Func<double, double, float> groundAt, float waterLevel)
    {
        if (groundAt == null) return null;
        for (double r = 1; r <= FishRange; r += 1)
        {
            int steps = Math.Max(8, (int)(r * 6));
            for (int i = 0; i < steps; i++)
            {
                double a = i * Math.PI * 2 / steps;
                double x = f.CenterX + Math.Sin(a) * (f.W * 0.5 + r), z = f.CenterZ - Math.Cos(a) * (f.D * 0.5 + r);
                float g = groundAt(x, z);
                if (!(g < waterLevel)) continue;
                // Water here: step back towards the hut onto the first land point.
                double dx = f.CenterX - x, dz = f.CenterZ - z, len = Math.Sqrt(dx * dx + dz * dz);
                if (len < 1e-6) continue;
                for (double back = 0.5; back <= 3; back += 0.5)
                {
                    double lx = x + dx / len * back, lz = z + dz / len * back;
                    if (groundAt(lx, lz) > waterLevel + 0.05f) return (lx, lz);
                }
            }
        }
        return null;
    }

    /// <summary>German status of a food building for panels and logs.</summary>
    public static string StatusText(Building b, double now)
    {
        var s = b?.Food;
        switch (b?.Def)
        {
            case Field:
                return FieldStage(s, now) switch
                {
                    0 => "Brachliegend – wartet auf die Aussaat",
                    RipeStage => "Reif – wartet auf die Ernte",
                    _ => $"Getreide wächst ({(int)Math.Round(Math.Clamp((now - s.Sown) / GrowSeconds, 0, 1) * 100)} %)",
                };
            case Mill:
                return s?.Working == true ? "Mahlt Getreide und backt Brot" : "Wartet auf Getreide";
            case Fisher:
            case Hunter:
            {
                var (max, regen) = StockOf(b.Def);
                int left = (int)Math.Floor(StockLeft(s, max, regen, now));
                return (b.Def == Fisher ? "Fische im Wasser: " : "Wild in der Umgebung: ") + left;
            }
            case Forester:
                return $"{s?.Saplings?.Count ?? 0} Setzlinge wachsen"; // 0.13: the authority counts its planted saplings (GameAuthority.Forestry.cs)
            default:
                return HerdRules.StatusText(b) ?? ""; // 0.14: pasture, chicken coop (Herds.cs)
        }
    }
}

/// <summary>A sapling planted by a forester at the spot of a felled tree.</summary>
public sealed class Sapling
{
    /// <summary>The tree node ("T:12,-7") that grows here again.</summary>
    public string Node { get; set; }
    public double X { get; set; }
    public double Z { get; set; }
    /// <summary>Game time of planting (WorldChanges.Now).</summary>
    public double Planted { get; set; }
    /// <summary>Shown stage (0..FoodRules.SaplingStages-1), updated by the authority.</summary>
    public int Stage { get; set; }

    public Sapling Clone() => (Sapling)MemberwiseClone();
}

/// <summary>A tree the gatherer picked apples from (it bears again after FoodRules.TreeRegrowSeconds).</summary>
public sealed class PickedTree
{
    public string Node { get; set; }
    public double At { get; set; }

    public PickedTree Clone() => (PickedTree)MemberwiseClone();
}

/// <summary>State of a food or forestry building (Building.Food; null until first used).</summary>
public sealed class FoodState
{
    /// <summary>Field: game time of sowing, 0 = bare.</summary>
    public double Sown { get; set; }
    /// <summary>Field: growth stage shown (FoodRules.FieldStage), updated by the authority.</summary>
    public int Stage { get; set; }
    /// <summary>Mill: seconds of work on the current bread.</summary>
    public double Progress { get; set; }
    /// <summary>Mill: the miller works right now (the sail turns).</summary>
    public bool Working { get; set; }
    /// <summary>Fisher/hunter: fish or game left at <see cref="StockTime"/>; −1 = untouched (full).</summary>
    public double Stock { get; set; } = -1;
    public double StockTime { get; set; }
    /// <summary>Forester: growing saplings.</summary>
    public List<Sapling> Saplings { get; set; }
    /// <summary>Gatherer: trees picked recently.</summary>
    public List<PickedTree> Picked { get; set; }
    /// <summary>0.13 (Forestry.cs): the work area was moved; its centre in world coordinates.</summary>
    public bool AreaSet { get; set; }
    public double AreaX { get; set; }
    public double AreaZ { get; set; }
    /// <summary>0.38: radius (m) of a movable work area chosen in the window (ForestryRules.AreaRadius); 0 = the level's maximum (older saves).</summary>
    public double AreaRadius { get; set; }
    /// <summary>0.14 animal husbandry (Herds.cs): the herd of a pasture or chicken coop.</summary>
    public HerdState Herd { get; set; }
    /// <summary>0.40 fisher with boats (Fishing40.cs): where his boats fished lately.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<FishedSpot> Fished { get; set; }
    /// <summary>0.40: fraction of a fish left over from the last catch.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double CatchRest { get; set; }

    public FoodState Clone() => new()
    {
        Sown = Sown,
        Stage = Stage,
        Progress = Progress,
        Working = Working,
        Stock = Stock,
        StockTime = StockTime,
        Saplings = Saplings?.Select(s => s.Clone()).ToList(),
        Picked = Picked?.Select(p => p.Clone()).ToList(),
        AreaSet = AreaSet,
        AreaX = AreaX,
        AreaZ = AreaZ,
        AreaRadius = AreaRadius, // 0.38
        Herd = Herd?.Clone(), // 0.14
        Fished = Fished?.Select(f => f.Clone()).ToList(), // 0.40
        CatchRest = CatchRest,
    };
}
