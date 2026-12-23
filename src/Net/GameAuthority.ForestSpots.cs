using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks.Net;

// Where a forester plants next, and what a sapling yields there.
// The work area is the set of 4 m tree cells in it (a cell holds one tree). A search goes through them from the middle
// outwards and remembers where it stopped: a look costs a bounded number of cells and points, and an area is filled
// until no cell takes a sapling any more. After a whole round without a spot it pauses for a while.
public sealed partial class GameAuthority
{
    /// <summary>Cells and points one look checks at most.</summary>
    const int SpotCellsPerLook = 40, SpotPointsPerLook = 220;
    /// <summary>Play seconds until a full area is searched again.</summary>
    const double SpotRetrySeconds = 6;

    sealed class ForestArea
    {
        public double X, Z, R;
        public readonly List<ResourceId> Cells = new();
        public int Next;
        public double RetryAt = double.NegativeInfinity;
    }

    readonly Dictionary<long, ForestArea> _forestAreas = new();

    ForestArea ForestAreaOf(Building b)
    {
        var (cx, cz) = ForestryRules.AreaCentre(b);
        double r = ForestryRules.AreaRadius(b);
        if (_forestAreas.TryGetValue(b.Id, out var a) && a.X == cx && a.Z == cz && a.R == r) return a;
        if (_forestAreas.Count > 4096) _forestAreas.Clear();
        _forestAreas[b.Id] = a = new ForestArea { X = cx, Z = cz, R = r };
        const double g = ResourceId.TreeGrid;
        var cells = new List<(double D, ResourceId Id)>();
        for (long gz = (long)Math.Floor((cz - r) / g); gz <= (long)Math.Floor((cz + r) / g); gz++)
        for (long gx = (long)Math.Floor((cx - r) / g); gx <= (long)Math.Floor((cx + r) / g); gx++)
        {
            double nx = Math.Clamp(cx, gx * g, (gx + 1) * g), nz = Math.Clamp(cz, gz * g, (gz + 1) * g);
            if (FoodDist(nx, nz, cx, cz) < r) cells.Add((FoodDist((gx + 0.5) * g, (gz + 0.5) * g, cx, cz), new ResourceId(ResourceKind.Tree, gx, gz)));
        }
        a.Cells.AddRange(cells.OrderBy(c => c.D).ThenBy(c => c.Id.GX).ThenBy(c => c.Id.GZ).Select(c => c.Id));
        return a;
    }

    /// <summary>The next free spot of a forester's area that nobody else is about to plant; false with <paramref name="full"/> = the area has none.</summary>
    bool NextForestSpot(Building b, long self, out ResourceId id, out double x, out double z, out bool full)
    {
        var a = ForestAreaOf(b);
        id = default;
        x = z = 0;
        full = JobTime < a.RetryAt && a.RetryAt - JobTime <= SpotRetrySeconds;
        if (full) return false;
        var busy = new HashSet<string>(_foodJobs.Where(kv => kv.Key != self && kv.Value.Node != null).Select(kv => kv.Value.Node));
        int points = 0;
        for (int n = 0; n < SpotCellsPerLook && points < SpotPointsPerLook; n++)
        {
            if (a.Next >= a.Cells.Count)
            {
                a.Next = 0;
                a.RetryAt = JobTime + SpotRetrySeconds;
                full = true;
                return false;
            }
            id = a.Cells[a.Next];
            if (CellFree(id) && !busy.Contains(id.ToString()))
            {
                // Trees stand a little irregular: a point near the middle first, then the rest of the cell.
                double mx = (id.GX + 0.5) * ResourceId.TreeGrid, mz = (id.GZ + 0.5) * ResourceId.TreeGrid;
                ulong h = SplitMix64.Hash(Changes.Seed, id.GX, id.GZ, 61);
                for (int i = -1; i < SpotOffsets.Length; i++)
                {
                    (x, z) = i < 0 ? (mx + (SplitMix64.Unit(h, 0) - 0.5) * 1.2, mz + (SplitMix64.Unit(h, 1) - 0.5) * 1.2) : (mx + SpotOffsets[i].X, mz + SpotOffsets[i].Z);
                    if (FoodDist(x, z, a.X, a.Z) > a.R - 0.3) continue;
                    points++;
                    if (PlantSpotOk(id, x, z, busy)) return true;
                }
            }
            a.Next++;
        }
        return false; // goes on from here with the next look
    }

    static readonly (double X, double Z)[] SpotOffsets =
        (from dz in new[] { 0, 0.8, -0.8, 1.6, -1.6 } from dx in new[] { 0, 0.8, -0.8, 1.6, -1.6 } orderby dx * dx + dz * dz select (dx, dz)).ToArray();

    /// <summary>Planted saplings (not wild ones) growing in the forester's area.</summary>
    public int GrowingSaplings(Building b)
    {
        int n = 0;
        var a = ForestAreaOf(b);
        foreach (var id in a.Cells)
            if (Changes.TryGet(id, out var s) && ForestryRules.IsSapling(s) && !s.Plant.Wild && FoodDist(s.Plant.X, s.Plant.Z, a.X, a.Z) <= a.R + 1) n++;
        return n;
    }

    /// <summary>German status of the forester (planted saplings, stock, yield).</summary>
    string ForesterStatus(Building b)
    {
        int stock = StoredCount(b, ForestryRules.SaplingBroadleaf) + StoredCount(b, ForestryRules.SaplingConifer);
        if (DesertArea(b)) return $"{BiomeRules.TextNoTrees} · {stock} auf Lager";
        return Plural.Text(GrowingSaplings(b), "{0} Setzling wächst · {1} auf Lager · {2}", "{0} Setzlinge wachsen · {1} auf Lager · {2}", stock, ForestryRules.YieldText(b));
    }

    // ---------------------------------------------------------------- yield

    /// <summary>The forester has saved up a whole tree (his next planting needs no sapling).</summary>
    static bool HasPlantBonus(Building b) => b.Food != null && b.Food.PlantBonus >= 1 - 1e-6;

    /// <summary>The sapling he plants next: the saved tree, else one of his storage; null = none.</summary>
    string NextSapling(Building b)
    {
        if (HasPlantBonus(b)) return ForestryRules.SaplingItem(b.Food.BonusConifer);
        foreach (string item in new[] { ForestryRules.SaplingBroadleaf, ForestryRules.SaplingConifer })
            if (Count(b, item) > 0 && InputWanted(b, item)) return item; // kinds switched off are not planted
        return null;
    }

    /// <summary>
    /// Pays for planting one <paramref name="item"/>: the saved tree, or one sapling from the storage, which adds its
    /// surplus (ForestryRules.TreesPerSapling − 1) to the savings. False = nothing there.
    /// </summary>
    bool PaySapling(Building b, string item)
    {
        if (HasPlantBonus(b))
        {
            b.Food.PlantBonus = Math.Max(0, b.Food.PlantBonus - 1);
            MarkBuildingDirty(b);
            return true;
        }
        var (got, n) = ExtractFrom(b, it => it == item, 1);
        if (got == null || n <= 0) return false;
        SavePlantBonus(b, got);
        return true;
    }

    void SavePlantBonus(Building b, string item)
    {
        double extra = ForestryRules.TreesPerSapling(b) - 1;
        if (extra <= 0) return;
        var s = b.Food ??= new FoodState();
        s.PlantBonus += extra;
        s.BonusConifer = ForestryRules.ConiferOf(item);
        MarkBuildingDirty(b);
    }
}
