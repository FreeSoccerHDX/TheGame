using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.35: converts a world saved before the terrain levels (src/Game/TerrainMigration.cs). Runs once on the owner of the
// world right after loading, before any client joins (so the snapshot already carries the result; nothing new travels).
public sealed partial class GameAuthority
{
    /// <summary>
    /// Converts the loaded state of an older world to the 0.35 terrain: drops tree/rock states (keeps planted trees
    /// where the ground still takes them, refunds the others as saplings), removes player ramps (refunds their cost),
    /// flattens the ground under every building (pads), and moves units and piles off cliffs and out of the water.
    /// <see cref="GroundAt"/> must already be the new terrain (with the world's edits store as <see cref="Terrain"/>).
    /// </summary>
    public TerrainMigrationReport ConvertTerrain035()
    {
        if (GroundAt == null) return new TerrainMigrationReport(0, 0, 0, 0, 0, 0, 0, 0);
        int refunded = 0;

        // 1) Player ramps (finished and planned) go; their cost comes back (the dug stone stays).
        int ramps = 0;
        var siteDef = BuildingDatabase.Get(RampRules.SiteDef);
        if (Terrain != null)
        {
            foreach (var e in Terrain.All)
            {
                if (e.Kind != RampRules.Kind) continue;
                var site = e.Site != 0 ? Buildings?.Get(e.Site) : null;
                if (site != null) Buildings.Remove(site.Id);
                refunded += RefundCost(e.Team, siteDef, e.X0, e.Z0);
                Terrain.Remove(e.Id);
                ramps++;
            }
        }
        // Ramp sites without an edit (should not exist) go the same way.
        foreach (var b in Buildings?.All.Where(b => RampRules.IsRamp(b.Def)).ToList() ?? new List<Building>())
        {
            Buildings.Remove(b.Id);
            refunded += RefundCost(b.Team, siteDef, b.X, b.Z);
            ramps++;
        }
        InvalidateTerrainCaches();

        // 2) Trees and rocks: the forest is full again; planted trees stay where the new ground takes them.
        int dropped = 0, kept = 0, saplings = 0;
        var keep = new List<KeyValuePair<ResourceId, ResourceState>>();
        foreach (var kv in Changes.Find(null))
        {
            var s = kv.Value;
            if (s.Plant != null && s.Status == NodeStatus.Active)
            {
                if (PlantStillFits(s.Plant.X, s.Plant.Z))
                {
                    keep.Add(kv);
                    kept++;
                    continue;
                }
                string item = s.Plant.Conifer ? ForestryRules.SaplingConifer : ForestryRules.SaplingBroadleaf;
                int team = TeamNear(s.Plant.X, s.Plant.Z);
                refunded += Refund(team, item, 1, s.Plant.X, s.Plant.Z);
                saplings++;
                continue;
            }
            dropped++;
        }
        Changes.ReplaceAll(keep);

        // 3) Pads: the ground under every building that stands on the ground is flattened to its footprint.
        int pads = 0;
        if (Terrain != null && Buildings != null)
        {
            var list = new List<TerrainEdit>(Terrain.All);
            foreach (var b in Buildings.All)
            {
                if (b.Level > 0) continue; // on a platform
                var f = b.GetFootprint();
                float h = GroundAt(f.CenterX, f.CenterZ);
                bool wet = false;
                foreach (var (cx, cz) in new[] { (f.X0, f.Z0), (f.X1, f.Z0), (f.X0, f.Z1), (f.X1, f.Z1) })
                    wet |= !(GroundAt(cx, cz) > WaterLevel + BuildRules.LandMargin);
                if (wet || !(h > WaterLevel + BuildRules.LandMargin)) continue; // water wheels, fishers: the shore stays
                list.Add(PadRules.Make(-b.Id, f, h, b.Team, TerrainMigrationRules.PadBlend(f)));
                pads++;
            }
            Terrain.ReplaceAll(list);
            InvalidateTerrainCaches();
        }

        // 4) Units and piles that now stand on a cliff or in the water move to the nearest walkable spot.
        int unitsMoved = 0, pilesMoved = 0;
        bool InBuilding(double x, double z)
        {
            if (Buildings == null) return false;
            Buildings.Near(x, z, 6, _migrationNear);
            return _migrationNear.Any(o => o.Level == 0 && o.GetFootprint().DistanceTo(x, z) < UnitRules.Radius);
        }
        foreach (var u in Units?.All.ToList() ?? new List<Unit>())
        {
            if (u.Activity == UnitActivity.Inside) continue;
            if (TerrainMigrationRules.SafeSpot(GroundAt, u.X, u.Z, InBuilding, 40, WaterLevel, (x, z) => InMineFill(x, z, UnitRules.Radius)) is not { } spot) continue;
            u.X = spot.X;
            u.Z = spot.Z;
            u.GoalX = spot.X;
            u.GoalZ = spot.Z;
            Units.Touch(u);
            unitsMoved++;
        }
        if (Piles != null)
        {
            foreach (var p in Piles.All.ToList())
            {
                if (TerrainMigrationRules.SafeSpot(GroundAt, p.X, p.Z, InBuilding, 40, WaterLevel, (x, z) => InMineFill(x, z, 0.3)) is not { } spot) continue;
                var stacks = p.Items.Where(e => e != null && e.Count > 0).Select(e => new ItemStack(e.Item, e.Count) { Wear = e.Wear }).ToList();
                Piles.Remove(p.Id);
                Piles.Drop(spot.X, spot.Z, stacks);
                pilesMoved++;
            }
        }
        _pathCache.Clear();
        return new TerrainMigrationReport(pads, ramps, dropped, kept, saplings, unitsMoved, pilesMoved, refunded);
    }

    readonly List<Building> _migrationNear = new();
    readonly List<Building> _mineFillNear = new();

    /// <summary>
    /// 0.38: true if a figure of <paramref name="radius"/> at (x, z) would stand in the solid rock fill of a mine (MineBodyRules
    /// boxes behind it). Nobody may be put there: the conversion, the 0.37 move out of grown footprints and a mine placed or
    /// finished over standing units (StepUnitsOutOf) check it.
    /// </summary>
    public bool InMineFill(double x, double z, double radius)
    {
        if (Buildings == null || GroundAt == null) return false;
        Buildings.Near(x, z, MineBodyRules.MaxFill + MineBodyRules.Shoulder + radius + 1, _mineFillNear);
        foreach (var b in _mineFillNear)
        {
            var def = BuildingDatabase.Get(b.Def);
            if (def?.Mine == null) continue;
            foreach (var box in MineBodyRules.BoxesOf(b, def, GroundAt))
                if (box.Contains(x, z) || box.DistanceTo(x, z) < radius) return true;
        }
        return false;
    }

    /// <summary>The forestry spot test on the new ground (land, not steep).</summary>
    bool PlantStillFits(double x, double z)
    {
        float g = GroundAt(x, z);
        if (!(g > WaterLevel + ForestryRules.LandMargin)) return false;
        float lo = g, hi = g;
        foreach (var (dx, dz) in new[] { (1.0, 0.0), (-1.0, 0.0), (0.0, 1.0), (0.0, -1.0) })
        {
            float h = GroundAt(x + dx, z + dz);
            if (!(h > WaterLevel)) return false;
            lo = Math.Min(lo, h);
            hi = Math.Max(hi, h);
        }
        return hi - lo <= ForestryRules.MaxSlope * 2;
    }

    /// <summary>Team of the town centre nearest to (x, z) (saplings carry no team), else the default team.</summary>
    int TeamNear(double x, double z)
    {
        Building best = null;
        double bd = double.MaxValue;
        foreach (var b in Buildings?.All ?? Enumerable.Empty<Building>())
        {
            if (b.Def != VillageRules.TownCenter) continue;
            double d = (b.X - x) * (b.X - x) + (b.Z - z) * (b.Z - z);
            if (d < bd)
            {
                bd = d;
                best = b;
            }
        }
        return best?.Team ?? VillageRules.DefaultTeam;
    }

    int RefundCost(int team, BuildingDef def, double x, double z)
    {
        int n = 0;
        foreach (var c in BuildPriceRules.OldCost(def)) /* 0.39: paid before the prices doubled */ n += Refund(team, c.Item, c.Amount, x, z);
        return n;
    }

    /// <summary>Into the team's stock; what does not fit lies as a pile at the team's town centre (or at x, z).</summary>
    int Refund(int team, string item, int count, double x, double z)
    {
        if (string.IsNullOrEmpty(item) || count <= 0) return 0;
        int done = VillageDeposit(team, item, count);
        if (done < count && Piles != null)
        {
            var tc = Buildings?.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Team == team);
            double px = tc != null ? tc.GetFootprint().CenterX : x, pz = tc != null ? tc.GetFootprint().Z1 + 1.5 : z;
            Piles.Drop(px, pz, new[] { new ItemStack(item, count - done) });
        }
        return count;
    }
}
