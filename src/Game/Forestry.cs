using System;
using ModularSandbox.World;

namespace ModularSandbox.Game;

// Forestry (0.13): real sapling items, trees planted anywhere, movable work areas, vanishing stumps.
// Godot-free (also compiled into CoreTests).
//
// A planted tree lives in WorldChanges like every other touched node: the 4 m tree grid cell that
// holds its position stores a ResourceState whose Plant describes it (position, kind, scale, time of
// planting, grown). Until Grown it is a sapling (no node: nothing to fell, no obstacle); then the
// cell's node is the planted tree (it replaces a natural tree of that cell, which only happens on a
// cleared spot). Felling keeps Plant (Harvest), so the stump stays at the planted position.
// A felled tree's stump stays ForestryRules.StumpSeconds (3–5 min) and then the authority marks the
// state Cleared: no stump, no obstacle, free ground to plant on again. All of it is saved in the
// region files and synced with NodeChangedEvent / the world snapshot.

/// <summary>A tree planted by a forester or a player (ResourceState.Plant).</summary>
public sealed record TreePlant(double X, double Z, bool Conifer, float Scale, double Planted, bool Grown)
{
    /// <summary>0.32: sprouted by itself on a cleared stump spot (natural regrowth); foresters do not count it as theirs.</summary>
    public bool Wild { get; init; }
}

/// <summary>Numbers, ids and texts of planting, work areas and stumps.</summary>
public static class ForestryRules
{
    public const string SaplingBroadleaf = "item.sapling_broadleaf";
    public const string SaplingConifer = "item.sapling_conifer";

    /// <summary>Game seconds a stump stays visible after the tree fell (random per node in this range).</summary>
    public const double StumpMinSeconds = 180, StumpMaxSeconds = 300;
    /// <summary>Trunks (standing, stumps, saplings) keep at least this distance to each other.</summary>
    public const double TreeSpacing = 2.6;
    /// <summary>Saplings keep this distance to buildings.</summary>
    public const double BuildingSpacing = 1.2;
    /// <summary>Largest height difference over 1 m around a planting spot (steeper ground is refused).</summary>
    public const double MaxSlope = 0.7;
    /// <summary>Saplings are planted on land at least this much above the water level.</summary>
    public const float LandMargin = 0.3f;
    /// <summary>A player plants within this distance of where they stand.</summary>
    public const double PlayerPlantRange = 4.0;
    /// <summary>The work area centre may be moved this far from the building (times its radius): the house can stand on the edge.</summary>
    public const double AreaShift = 1.0;

    /// <summary>
    /// 0.32 natural regrowth (playtest: "the whole forest is empty"): after its stump has gone, a felled tree's spot
    /// sprouts a wild sapling of the same kind with this chance, 4–10 minutes later (fixed per node from the seed).
    /// Foresters still replant every spot and faster; the wild sapling grows like a planted one.
    /// </summary>
    public const double WildSproutChance = 0.7;
    public const double SproutMinSeconds = 240, SproutMaxSeconds = 600;

    public const string TextNoSpot = "Hier ist kein Platz für einen Setzling";
    public const string TextPlanted = "Setzling gepflanzt";
    public const string TextMoveArea = "Arbeitsbereich verschieben";

    public static bool IsSapling(string item) => item == SaplingBroadleaf || item == SaplingConifer;

    /// <summary>Tree kind of a sapling item (true = conifer).</summary>
    public static bool ConiferOf(string item) => item == SaplingConifer;

    /// <summary>Planted trees grow to a scale of 0.8 … 1.1 (from the cell and the time of planting).</summary>
    public static float ScaleFor(int seed, ResourceId id, double planted) =>
        0.8f + (float)SplitMix64.Unit(SplitMix64.Hash(seed, id.GX, id.GZ, 41 + (long)(planted * 10) % 1000), 0) * 0.3f;

    /// <summary>Seconds the stump of a felled tree stays (3–5 min, fixed per node from the seed).</summary>
    public static double StumpSeconds(int seed, ResourceId id) =>
        StumpMinSeconds + SplitMix64.Unit(SplitMix64.Hash(seed, id.GX, id.GZ, 43), 0) * (StumpMaxSeconds - StumpMinSeconds);

    /// <summary>
    /// 0.32: game time at which the cleared spot of a tree felled at <paramref name="felled"/> sprouts a wild sapling
    /// (stump time plus 4–10 min), or +infinity when this spot does not sprout (1 − WildSproutChance of the spots).
    /// Rolled from the seed, the cell and the time of felling, so a spot felled again rolls anew.
    /// </summary>
    public static double SproutAt(int seed, ResourceId id, double felled)
    {
        ulong h = SplitMix64.Hash(seed, id.GX, id.GZ, 53 + (long)Math.Floor(felled) % 100000);
        if (SplitMix64.Unit(h, 0) >= WildSproutChance) return double.PositiveInfinity;
        return felled + StumpSeconds(seed, id) + SproutMinSeconds + SplitMix64.Unit(h, 1) * (SproutMaxSeconds - SproutMinSeconds);
    }

    /// <summary>The tree cell that holds a position.</summary>
    public static ResourceId CellOf(double x, double z) =>
        new(ResourceKind.Tree, (long)Math.Floor(x / ResourceId.TreeGrid), (long)Math.Floor(z / ResourceId.TreeGrid));

    /// <summary>A sapling still growing.</summary>
    public static bool IsSapling(ResourceState s) => s?.Plant != null && !s.Plant.Grown;

    /// <summary>The natural (decoration) tree of the cell is not shown: felled, or the cell holds a planted tree.</summary>
    public static bool HidesNatural(ResourceState s) => s != null && (s.Status == NodeStatus.Depleted || s.Plant != null);

    /// <summary>A stump is shown for this state (felled, not yet cleared).</summary>
    public static bool ShowsStump(ResourceState s) => s != null && s.Status == NodeStatus.Depleted && !s.Cleared;

    /// <summary>The spot of the cell is free to plant on: untouched cells only when the generator put no tree there (decided by the caller), cleared stumps.</summary>
    public static bool ClearedSpot(ResourceState s) => s != null && s.Status == NodeStatus.Depleted && s.Cleared;

    /// <summary>Sapling stage 0..FoodRules.SaplingStages-1 at game time <paramref name="now"/>.</summary>
    public static int SaplingStage(TreePlant p, double now) =>
        p == null ? 0 : Math.Clamp((int)Math.Floor((now - p.Planted) / FoodRules.SaplingGrowSeconds * FoodRules.SaplingStages), 0, FoodRules.SaplingStages - 1);

    public static bool SaplingGrown(TreePlant p, double now) => p != null && now - p.Planted >= FoodRules.SaplingGrowSeconds;

    // ---------------------------------------------------------------- work areas

    /// <summary>Radius of a building's work area in metres (0 = none): forester, hunter, gatherer, fisher, drop-offs (gathering area of the workers).</summary>
    public static double WorkRadius(BuildingDef def)
    {
        if (def == null) return 0;
        switch (def.Id)
        {
            case FoodRules.Forester: return FoodRules.ForestRange;
            case FoodRules.Hunter: return FoodRules.HuntMax;
            case FoodRules.Gatherer: return FoodRules.GatherRange;
            case FoodRules.Fisher: return FoodRules.FishRange + Math.Max(def.SizeX, def.SizeZ) * 0.5;
        }
        if (DefenseRules.IsTower(def)) return def.Defense.Range; // 0.14: the watchtower's range
        if (def.PowerRange > 0) return def.PowerRange; // 0.16: a power pole's fixed reach (preview, window, hover)
        return VillageRules.IsDropOff(def) ? JobRules.GatherAreaRadius : 0;
    }

    /// <summary>The work area of this building type can be moved (forester, hunter, gatherer).</summary>
    public static bool AreaMovable(string def) => def is FoodRules.Forester or FoodRules.Hunter or FoodRules.Gatherer;

    /// <summary>Centre of a building's work area: the moved centre, else the middle of the footprint.</summary>
    public static (double X, double Z) AreaCentre(Building b)
    {
        var f = b.GetFootprint();
        var s = b.Food;
        if (s != null && s.AreaSet && AreaMovable(b.Def) && double.IsFinite(s.AreaX) && double.IsFinite(s.AreaZ)) return (s.AreaX, s.AreaZ);
        return (f.CenterX, f.CenterZ);
    }

    /// <summary>Clamps a wanted area centre to at most AreaShift × radius from the building's middle.</summary>
    public static (double X, double Z) ClampCentre(Building b, double x, double z)
    {
        var f = b.GetFootprint();
        double r = WorkRadius(BuildingDatabase.Get(b.Def)) * AreaShift;
        double dx = x - f.CenterX, dz = z - f.CenterZ, d = Math.Sqrt(dx * dx + dz * dz);
        if (d <= r || d < 1e-9) return (x, z);
        return (f.CenterX + dx / d * r, f.CenterZ + dz / d * r);
    }
}
