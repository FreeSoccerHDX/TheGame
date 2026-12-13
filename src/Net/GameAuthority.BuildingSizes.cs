using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.37: converts the buildings of a world saved before the bigger buildings (src/Game/BuildingSizes.cs). Runs once on the
// owner of the world right after loading, before any client joins (the snapshot carries the result; nothing new travels).
public sealed partial class GameAuthority
{
    /// <summary>A footprint already settled in the conversion (an obstacle for the next ones).</summary>
    readonly record struct SizeSpot(Building B, BuildingDef Def, Footprint F);

    /// <summary>
    /// Gives every building of a type that grew in 0.37 its new footprint: in place around its old centre where that is
    /// free, else at the nearest free origin (spiral, same rotation, same level, at most <see cref="BuildingSizeRules.MaxShift"/>
    /// cells). Walls, gates, fences and every other unchanged building stay where they are. Clears trees and rocks under the new
    /// footprints, flattens the ground under them (pads, like 0.35), and moves units and item piles out of them.
    /// <paramref name="only"/> (tests, tour): convert just these buildings; every other one stays as it is.
    /// </summary>
    public BuildingSizeReport ConvertBuildingSizes037(Func<Building, bool> only = null) => ConvertBuildingSizes(0, only);

    /// <summary>0.39: the same for a world of size version <paramref name="from"/>: 37 (0.37/0.38) grows only the Kriegsakademie and the Holzfällerhütte.</summary>
    public BuildingSizeReport ConvertBuildingSizes(int from, Func<Building, bool> only = null)
    {
        if (Buildings == null || Buildings.All.Count == 0) return BuildingSizeReport.None;
        var settled = new List<SizeSpot>();
        var todo = new List<(Building B, BuildingDef Def, (int X, int Z) Old)>();
        foreach (var b in Buildings.All)
        {
            var def = BuildingDatabase.Get(b.Def);
            if ((only == null || only(b)) && BuildingSizeRules.Grew(b, def, out var old, from)) todo.Add((b, def, old));
            else settled.Add(new SizeSpot(b, def, b.GetFootprint(def)));
        }
        if (todo.Count == 0) return BuildingSizeReport.None;
        // The town centres first (they keep their place), then the big ones, then by age.
        todo = todo.OrderByDescending(t => t.Def.Id == VillageRules.TownCenter).ThenByDescending(t => t.Def.SizeX * t.Def.SizeZ).ThenBy(t => t.B.Id).ToList();
        // Buildings not converted yet block with their old footprint (an earlier one does not take their place).
        var pending = todo.ToDictionary(t => t.B.Id, t => BuildingSizeRules.OldFootprint(t.B, t.Old));

        int grown = 0, moved = 0, unplaced = 0;
        var changed = new List<(Building B, BuildingDef Def, Footprint Old, bool Moved)>();
        foreach (var (b, def, old) in todo)
        {
            pending.Remove(b.Id);
            var fo = BuildingSizeRules.OldFootprint(b, old);
            var g = BuildingSizeRules.GrownInPlace(b, def, old);
            float h0 = GroundAt?.Invoke(fo.CenterX, fo.CenterZ) ?? 0f;
            (int X, int Z)? spot = null;
            var candidates = BuildingSizeRules.Spiral(g.X0, g.Z0, BuildingSizeRules.MaxShift);
            for (int pass = 0; pass < 2 && spot == null; pass++)
            {
                foreach (var (cx, cz) in candidates)
                {
                    var f = new Footprint(cx, cz, g.W, g.D);
                    if (!SizeSpotFree(def, b, f, h0, pass == 0, settled, pending.Values, inPlace: (cx, cz) == (g.X0, g.Z0))) continue;
                    spot = (cx, cz);
                    break;
                }
            }
            if (spot == null) unplaced++;
            var at = spot ?? (g.X0, g.Z0);
            bool wasMoved = at != (g.X0, g.Z0);
            if (wasMoved) moved++;
            grown++;
            b.X = at.X;
            b.Z = at.Z;
            Buildings.Upsert(b);
            var nf = b.GetFootprint(def);
            settled.Add(new SizeSpot(b, def, nf));
            changed.Add((b, def, fo, wasMoved));
        }

        RemovePathsUnder(changed.Where(c => !c.Moved).Select(c => (c.B, c.Def)));
        int nodes = ClearNodesUnder(changed.Select(c => (c.B, c.Def)));
        int pads = RepadGrown(changed);
        var (unitsMoved, pilesMoved) = MoveOutOfGrown(changed.Select(c => c.B.GetFootprint(c.Def)).ToList());
        _pathCache.Clear();
        return new BuildingSizeReport(grown, moved, unplaced, unitsMoved, pilesMoved, nodes, pads);
    }

    /// <summary>
    /// Can <paramref name="b"/> stand on <paramref name="f"/>? No overlap with settled or pending footprints of its level, on dry
    /// land, the ground about as high as before (same level, no cliff in it). <paramref name="strict"/>: also flat as for a new
    /// building, entrances (its own and the neighbours') free, a mine's back at the rock, a fisher at the water.
    /// 0.39: never in a mine's rock fill; paths do not block a door, and a building growing in place (<paramref name="inPlace"/>)
    /// takes the paths around it (RemovePathsUnder).
    /// </summary>
    bool SizeSpotFree(BuildingDef def, Building b, Footprint f, float h0, bool strict, List<SizeSpot> settled, IEnumerable<Footprint> pending, bool inPlace = false)
    {
        var mine = strict && EntranceRules.HasEntrance(def) ? EntranceRules.Cells(f, b.Rotation) : null;
        foreach (var s in settled)
        {
            bool path = WayRules.IsPath(s.Def);
            if (path && inPlace) continue;
            if (s.Def?.Mine != null && def.Mine == null && Math.Abs(s.F.CenterX - f.CenterX) < 40 && Math.Abs(s.F.CenterZ - f.CenterZ) < 40
                && MineBodyRules.BlocksPlacement(s.B, s.Def, def, f, b.Rotation, GroundAt)) return false;
            if (s.F.Overlaps(f) && (s.Def == null || LevelRules.Conflicts(def, b.Level, s.Def, s.B.Level))) return false;
            if (!strict || s.B.Level != b.Level) continue;
            if (EntranceRules.HasEntrance(s.Def))
                foreach (var (ex, ez) in EntranceRules.Cells(s.F, s.B.Rotation))
                    if (ex >= f.X0 && ex < f.X1 && ez >= f.Z0 && ez < f.Z1) return false;
            if (mine != null && !path)
                foreach (var (ex, ez) in mine)
                    if (ex >= s.F.X0 && ex < s.F.X1 && ez >= s.F.Z0 && ez < s.F.Z1) return false;
        }
        foreach (var p in pending)
            if (p.Overlaps(f)) return false;
        bool elevated = LevelRules.Elevated(def, b.Level);
        if (elevated) return LevelRules.Problem(def, f.X0, f.Z0, b.Rotation, b.Level, Buildings) == null;
        if (GroundAt == null) return true;
        foreach (var (cx, cz) in f.Cells())
            if (!(GroundAt(cx + 0.5, cz + 0.5) > WaterLevel + BuildRules.LandMargin)) return false;
        float lo = float.MaxValue, hi = float.MinValue;
        for (int gz = f.Z0; gz <= f.Z1; gz++)
        for (int gx = f.X0; gx <= f.X1; gx++)
        {
            float h = GroundAt(gx, gz);
            if (!float.IsFinite(h)) return false;
            lo = Math.Min(lo, h);
            hi = Math.Max(hi, h);
        }
        if (hi - lo > (strict ? BuildRules.MaxSlope : BuildingSizeRules.RelaxedSlope)) return false;
        if (Math.Abs(GroundAt(f.CenterX, f.CenterZ) - h0) > BuildingSizeRules.SameLevel) return false;
        if (strict && MinePlacementProblem(def, f, b.Rotation, GroundAt) != null) return false;
        if (strict && FoodRules.PlacementProblem(def, f, GroundAt, WaterLevel) != null) return false;
        return true;
    }

    /// <summary>0.39: paths under a building that grew in place go away; their material returns to the team's stockpile.</summary>
    void RemovePathsUnder(IEnumerable<(Building B, BuildingDef Def)> grown)
    {
        foreach (var (b, def) in grown)
        {
            if (b.Level != 0) continue;
            var f = b.GetFootprint(def);
            foreach (var p in Buildings.All.Where(o => o.Level == 0 && WayRules.IsPath(o.Def) && o.GetFootprint().Overlaps(f)).ToList())
            {
                Buildings.Remove(p.Id);
                if (Village == null) continue;
                foreach (var c in BuildPriceRules.Refund(p, BuildingDatabase.Get(p.Def))) StockAdd(VillageRules.TeamOf(p), c.Item, c.Amount);
            }
        }
    }

    /// <summary>Trees and rocks standing in a new footprint are gone (felled, stump cleared; rocks used up).</summary>
    int ClearNodesUnder(IEnumerable<(Building B, BuildingDef Def)> grown)
    {
        if (Nodes == null || Changes == null) return 0;
        int n = 0;
        foreach (var (b, def) in grown)
        {
            if (LevelRules.Elevated(def, b.Level)) continue;
            var f = b.GetFootprint(def);
            double half = Math.Sqrt(f.W * f.W + f.D * f.D) * 0.5;
            foreach (var (id, facts) in Nodes.Near(f.CenterX, f.CenterZ, half + 1).ToList())
            {
                if (facts.Def == null || Changes.IsDepleted(id)) continue;
                if (f.DistanceTo(facts.X, facts.Z) >= facts.ReachRadius) continue;
                Changes.ApplyState(id, new ResourceState(0, facts.MaxUnits, NodeStatus.Depleted, Changes.Now) { Cleared = true });
                n++;
            }
        }
        return n;
    }

    /// <summary>
    /// The 0.35 pad under a grown building follows its new footprint (same height in place; a moved building gets one at the
    /// ground of its new centre). A grown building without a pad gets one where its new footprint is not flat.
    /// </summary>
    int RepadGrown(List<(Building B, BuildingDef Def, Footprint Old, bool Moved)> changed)
    {
        if (Terrain == null || GroundAt == null) return 0;
        var byId = new Dictionary<long, TerrainEdit>();
        foreach (var e in Terrain.All)
            if (PadRules.IsPad(e)) byId[e.Id] = e;
        var list = Terrain.All.Where(e => !(PadRules.IsPad(e) && changed.Any(c => -c.B.Id == e.Id))).ToList();
        // Heights are read with the old pads still in place for buildings that stay, without them for moved ones.
        var heights = new Dictionary<long, float>();
        foreach (var (b, def, old, wasMoved) in changed)
            if (!wasMoved) heights[b.Id] = byId.TryGetValue(-b.Id, out var pad) ? pad.H0 : GroundAt(old.CenterX, old.CenterZ);
        Terrain.ReplaceAll(list);
        InvalidateTerrainCaches();
        int pads = 0;
        foreach (var (b, def, _, wasMoved) in changed)
        {
            if (b.Level > 0) continue;
            var f = b.GetFootprint(def);
            bool wet = false;
            float lo = float.MaxValue, hi = float.MinValue;
            foreach (var (cx, cz) in new[] { (f.X0, f.Z0), (f.X1, f.Z0), (f.X0, f.Z1), (f.X1, f.Z1) })
            {
                float h = GroundAt(cx, cz);
                wet |= !(h > WaterLevel + BuildRules.LandMargin);
                lo = Math.Min(lo, h);
                hi = Math.Max(hi, h);
            }
            float at = heights.TryGetValue(b.Id, out var keep) ? keep : GroundAt(f.CenterX, f.CenterZ);
            if (wet || !(at > WaterLevel + BuildRules.LandMargin)) continue; // the shore stays
            if (!byId.ContainsKey(-b.Id) && hi - lo <= 0.15f) continue; // flat already
            list.Add(PadRules.Make(-b.Id, f, at, b.Team, TerrainMigrationRules.PadBlend(f)));
            pads++;
        }
        Terrain.ReplaceAll(list);
        InvalidateTerrainCaches();
        return pads;
    }

    /// <summary>Units (not inside a building) and item piles standing in a new footprint step out beside it.</summary>
    (int Units, int Piles) MoveOutOfGrown(List<Footprint> grown)
    {
        if (grown.Count == 0) return (0, 0);
        bool InGrown(double x, double z) => grown.Any(f => f.Contains(x, z));
        bool InAny(double x, double z)
        {
            Buildings.Near(x, z, 6, _migrationNear);
            return _migrationNear.Any(o => o.Level == 0 && o.GetFootprint().DistanceTo(x, z) < UnitRules.Radius + 0.1);
        }
        (double X, double Z)? Out(double x, double z)
        {
            for (double r = 0.75; r <= 30; r += 0.75)
            {
                int n = Math.Max(8, (int)(r * 8));
                for (int i = 0; i < n; i++)
                {
                    double a = i * Math.Tau / n;
                    double px = x + Math.Cos(a) * r, pz = z + Math.Sin(a) * r;
                    if (InAny(px, pz)) continue;
                    if (GroundAt != null && !TerrainMigrationRules.Standable(GroundAt, px, pz, WaterLevel, (sx, sz) => InMineFill(sx, sz, UnitRules.Radius))) continue; // 0.38: not into a mine's rock fill
                    return (px, pz);
                }
            }
            return null;
        }
        int units = 0, piles = 0;
        foreach (var u in Units?.All.ToList() ?? new List<Unit>())
        {
            if (u.Activity == UnitActivity.Inside || !InGrown(u.X, u.Z) || Out(u.X, u.Z) is not { } spot) continue;
            u.X = spot.X;
            u.Z = spot.Z;
            u.GoalX = spot.X;
            u.GoalZ = spot.Z;
            Units.Touch(u);
            units++;
        }
        if (Piles != null)
        {
            foreach (var p in Piles.All.ToList())
            {
                if (!InGrown(p.X, p.Z) || Out(p.X, p.Z) is not { } spot) continue;
                var stacks = p.Items.Where(e => e != null && e.Count > 0).Select(e => new ItemStack(e.Item, e.Count) { Wear = e.Wear }).ToList();
                Piles.Remove(p.Id);
                Piles.Drop(spot.X, spot.Z, stacks);
                piles++;
            }
        }
        return (units, piles);
    }

    /// <summary>0.37: a spot beside the buildings for a figure (the hero after the conversion) standing in a footprint; null = fine.</summary>
    public (double X, double Z)? OutOfBuildings(double x, double z)
    {
        if (Buildings == null) return null;
        bool InAny(double px, double pz)
        {
            Buildings.Near(px, pz, 6, _migrationNear);
            return _migrationNear.Any(o => o.Level == 0 && o.GetFootprint().DistanceTo(px, pz) < UnitRules.Radius + 0.1);
        }
        if (!InAny(x, z)) return null;
        for (double r = 0.75; r <= 30; r += 0.75)
        {
            int n = Math.Max(8, (int)(r * 8));
            for (int i = 0; i < n; i++)
            {
                double a = i * Math.Tau / n;
                double px = x + Math.Cos(a) * r, pz = z + Math.Sin(a) * r;
                if (InAny(px, pz)) continue;
                if (GroundAt != null && !TerrainMigrationRules.Standable(GroundAt, px, pz, WaterLevel, (sx, sz) => InMineFill(sx, sz, UnitRules.Radius))) continue; // 0.38: not into a mine's rock fill
                return (px, pz);
            }
        }
        return null;
    }
}
