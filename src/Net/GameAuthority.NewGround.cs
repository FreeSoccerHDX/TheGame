using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// A world saved with another version of the terrain generator (WorldGenerator.Version) gets the new ground as it is: what
// was dug, felled and mined is forgotten, buildings keep their place on a flat pad, everybody who would stand in a cliff
// or in the water steps beside it. Runs on the owner of the world right after loading, before any client joins.
public sealed partial class GameAuthority
{
    /// <summary>Lowest ground (m above the water) a building is raised to.</summary>
    const float NewGroundLow = 1.5f;

    /// <summary>What <see cref="AdoptNewGround"/> did (log line, tests).</summary>
    public sealed record NewGroundReport(int Pads, int UnitsMoved, int PilesMoved);

    readonly List<Building> _newGroundNear = new();

    /// <summary><see cref="GroundAt"/> must already be the new terrain (with the world's edits store as <see cref="Terrain"/>).</summary>
    public NewGroundReport AdoptNewGround()
    {
        if (GroundAt == null) return new NewGroundReport(0, 0, 0);
        Changes.ReplaceAll(new List<KeyValuePair<ResourceId, ResourceState>>());
        int pads = 0;
        if (Terrain != null)
        {
            // Sites of ramps and levelled ground stand for an edit that no longer exists.
            foreach (var e in Terrain.All.ToList())
                if (e.Site != 0) Buildings?.Remove(e.Site);
            Terrain.ReplaceAll(null);
            InvalidateTerrainCaches();
            var list = new List<TerrainEdit>();
            foreach (var b in Buildings?.All ?? Enumerable.Empty<Building>())
            {
                if (b.Level > 0 || BoatFleet.StandsInWater(BuildingDatabase.Get(b.Def))) continue;
                var f = b.GetFootprint();
                float h = Math.Max(GroundAt(f.CenterX, f.CenterZ), WaterLevel + NewGroundLow);
                list.Add(PadRules.Make(-b.Id, f, h, b.Team, (float)Math.Clamp(Math.Max(f.W, f.D) * 0.6, 2.5, 5.0)));
                pads++;
            }
            Terrain.ReplaceAll(list);
            InvalidateTerrainCaches();
        }
        ClearNodesUnderBuildings();
        int units = 0, piles = 0;
        foreach (var u in Units?.All.ToList() ?? new List<Unit>())
        {
            if (u.Activity == UnitActivity.Inside || NewGroundSpot(u.X, u.Z, u.Team) is not { } spot) continue;
            (u.X, u.Z, u.GoalX, u.GoalZ) = (spot.X, spot.Z, spot.X, spot.Z);
            Units.Touch(u);
            units++;
        }
        foreach (var p in Piles?.All.ToList() ?? new List<ItemPile>())
        {
            if (NewGroundSpot(p.X, p.Z, VillageRules.DefaultTeam) is not { } spot) continue;
            var stacks = p.Items.Where(e => e != null && e.Count > 0).Select(e => new ItemStack(e.Item, e.Count) { Wear = e.Wear }).ToList();
            Piles.Remove(p.Id);
            Piles.Drop(spot.X, spot.Z, stacks);
            piles++;
        }
        _pathCache.Clear();
        return new NewGroundReport(pads, units, piles);
    }

    /// <summary>Where somebody at (x, z) goes on the new ground: null = he can stay; else the nearest free spot, far out at sea one beside his town centre.</summary>
    public (double X, double Z)? NewGroundSpot(double x, double z, int team)
    {
        if (GroundAt == null || StandSpots.Standable(GroundAt, x, z, WaterLevel, Rock)) return null;
        bool Rock(double px, double pz) => InMineFill(px, pz, UnitRules.Radius);
        bool InBuilding(double px, double pz)
        {
            if (Buildings == null) return false;
            Buildings.Near(px, pz, 6, _newGroundNear);
            return _newGroundNear.Any(o => o.Level == 0 && o.GetFootprint().DistanceTo(px, pz) < UnitRules.Radius);
        }
        if (StandSpots.Safe(GroundAt, x, z, InBuilding, 40, WaterLevel, Rock) is { } near) return near;
        var tc = Buildings?.All.Where(b => b.Def == VillageRules.TownCenter).OrderByDescending(b => b.Team == team).FirstOrDefault()?.GetFootprint();
        return tc is { } f ? StandSpots.Nearest(GroundAt, f.CenterX, f.CenterZ, InBuilding, 40, WaterLevel, Rock) : null;
    }

    /// <summary>Boats that lie on land now go to the nearest water (with everybody aboard); one without any water near stays.</summary>
    public int FloatBoatsOnNewGround()
    {
        if (Boats == null || GroundAt == null) return 0;
        int moved = 0;
        foreach (var b in Boats.All.ToList())
        {
            bool Deep(double x, double z) => GroundAt(x, z) < WaterLevel - 1.2f;
            if (Deep(b.X, b.Z)) continue;
            for (double r = 8; r <= 1600; r += 8)
            {
                int n = Math.Max(8, (int)(r / 3));
                int at = Enumerable.Range(0, n).FirstOrDefault(i => Deep(b.X + Math.Cos(i * Math.Tau / n) * r, b.Z + Math.Sin(i * Math.Tau / n) * r)
                                                                    && Deep(b.X + Math.Cos(i * Math.Tau / n) * (r + 6), b.Z + Math.Sin(i * Math.Tau / n) * (r + 6)), -1);
                if (at < 0) continue;
                (b.X, b.Z) = (b.X + Math.Cos(at * Math.Tau / n) * (r + 3), b.Z + Math.Sin(at * Math.Tau / n) * (r + 3));
                StopBoat(b.Id);
                moved++;
                break;
            }
        }
        return moved;
    }

    /// <summary>Trees and rocks of the new ground that would stand inside a building are gone.</summary>
    void ClearNodesUnderBuildings()
    {
        if (Nodes == null || Buildings == null) return;
        foreach (var b in Buildings.All)
        {
            if (b.Level > 0) continue;
            var f = b.GetFootprint();
            foreach (var (id, facts) in Nodes.Near(f.CenterX, f.CenterZ, Math.Sqrt(f.W * f.W + f.D * f.D) * 0.5 + 1).ToList())
                if (facts.Def != null && f.DistanceTo(facts.X, facts.Z) < facts.ReachRadius)
                    Changes.ApplyState(id, new ResourceState(0, facts.MaxUnits, NodeStatus.Depleted, Changes.Now) { Cleared = true });
        }
    }
}
