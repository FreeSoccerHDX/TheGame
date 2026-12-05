using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.14 "Rampe graben": the player orders a ramp up a cliff band (PlaceRampCommand). It becomes a construction
// site (building "building.ramp" just before the bottom end, paid like a building, built by workers and the
// hero) plus a planned TerrainEdit. When the site is finished the edit is Done: the ground in the corridor
// follows the ramp (WorldGenerator.Height through TerrainEditStore), the site disappears and the dug-out
// rock goes into the team's stockpile as stone. Removing the site (tear-down) drops the plan.
public sealed partial class GameAuthority
{
    /// <summary>Terrain edits of the world (the session's store; also the generator's Edits). Null = no ramps.</summary>
    public TerrainEditStore Terrain { get; set; }

    /// <summary>Ramps finished so far (tests, logs).</summary>
    public int RampsFinished { get; private set; }

    /// <summary>Raised when a ramp is finished (edit, stone put into the stockpile).</summary>
    public event Action<TerrainEdit, int> RampFinished;

    double _terrainTimer;

    /// <summary>PlaceRampCommand (and a plain PlaceBuildingCommand of the ramp site, refused); false = not a terrain command.</summary>
    bool HandleTerrain(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case PlaceRampCommand c:
                PlaceRamp(netId, p, c);
                return true;
            case PlaceBuildingCommand c when RampRules.IsRamp(c.Def):
                BuildRejected(netId, RampRules.TextUseTool);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Why a ramp cannot be dug there (shape, water, planned ramps, buildings, trees and rocks in the corridor,
    /// room for its construction site), or null. Shared by the authority and the build preview (mirrored state).
    /// </summary>
    public static string RampProblem(TerrainEdit e, Func<double, double, float> groundAt, INodeLookup nodes, WorldChanges changes,
        BuildingStore buildings, TerrainEditStore edits)
    {
        if (e == null || groundAt == null) return BuildRules.TextNoRoom;
        string shape = RampRules.ShapeProblem(e, groundAt, edits, WaterLevel);
        if (shape != null) return shape;
        double half = e.Width * 0.5;
        double len = e.Length, ux = (e.X1 - e.X0) / len, uz = (e.Z1 - e.Z0) / len;
        var siteDef = BuildingDatabase.Get(RampRules.SiteDef);
        var (sx, sz) = RampRules.SiteOrigin(e, siteDef);
        var site = Footprint.Of(siteDef, sx, sz, 0);
        if (buildings != null)
        {
            foreach (var b in buildings.All)
            {
                var f = b.GetFootprint();
                if (f.Overlaps(site)) return BuildRules.TextNoRoom;
                double far = RampRules.DistanceToAxis(e, f.CenterX, f.CenterZ) - Math.Sqrt(f.W * f.W + f.D * f.D) * 0.5;
                if (far > half + 1) continue;
                for (double t = 0; t <= len; t += 0.5)
                    if (f.DistanceTo(e.X0 + ux * t, e.Z0 + uz * t) < half + 0.3) return RampRules.TextBuildings;
            }
        }
        if (nodes != null)
        {
            for (double t = 0; t <= len + 2; t += 2)
            {
                double px = e.X0 + ux * Math.Min(t, len), pz = e.Z0 + uz * Math.Min(t, len);
                foreach (var (id, facts) in nodes.Near(px, pz, half + 1.5))
                {
                    if (facts.Def == null || (changes != null && changes.IsDepleted(id))) continue;
                    if (RampRules.DistanceToAxis(e, facts.X, facts.Z) < half + facts.ReachRadius) return RampRules.TextNature;
                }
            }
            foreach (var (id, facts) in nodes.Near(site.CenterX, site.CenterZ, 2.5))
            {
                if (facts.Def == null || (changes != null && changes.IsDepleted(id))) continue;
                if (site.DistanceTo(facts.X, facts.Z) < facts.ReachRadius + BuildRules.Clearance) return BuildRules.TextNoRoom;
            }
        }
        foreach (var (cx, cz) in site.Cells())
            if (!(groundAt(cx + 0.5, cz + 0.5) > WaterLevel + BuildRules.LandMargin)) return RampRules.TextWater;
        return null;
    }

    void PlaceRamp(int netId, Player p, PlaceRampCommand c)
    {
        var def = BuildingDatabase.Get(RampRules.SiteDef);
        if (Terrain == null || def == null || GroundAt == null) return;
        if (!double.IsFinite(c.X0) || !double.IsFinite(c.Z0) || !double.IsFinite(c.X1) || !double.IsFinite(c.Z1)) return;
        int team = TeamOf(netId);
        string locked = BuildingLocked(team, def);
        if (locked != null)
        {
            BuildRejected(netId, locked);
            return;
        }
        if (p.Swimming)
        {
            BuildRejected(netId, BuildRules.TextWater);
            return;
        }
        var edit = RampRules.Make(c.X0, c.Z0, c.X1, c.Z1, GroundAt);
        if (RampRules.DistanceToAxis(edit, p.X, p.Z) > RampRules.Reach + ReachSlack)
        {
            BuildRejected(netId, RampRules.TextTooFar);
            return;
        }
        string problem = RampProblem(edit, GroundAt, Nodes, Changes, Buildings, Terrain);
        if (problem != null)
        {
            BuildRejected(netId, problem);
            return;
        }
        var stock = Village?.Of(team);
        if (!BuildRules.CanAfford(def, p.Inventory, stock))
        {
            BuildRejected(netId, $"{BuildRules.TextMissing}: {BuildRules.MissingText(def, p.Inventory, stock)}");
            return;
        }
        PayBuildCost(team, def, p.Inventory);
        var (sx, sz) = RampRules.SiteOrigin(edit, def);
        var site = new Building
        {
            Def = def.Id,
            X = sx,
            Z = sz,
            Owner = _buildOwnerIds.TryGetValue(netId, out var pid) ? pid : $"net:{netId}",
            Team = team,
            Construction = 0f, // always a site (also in the test modes that place other buildings finished)
        };
        Buildings.Add(site);
        var (cut, fill, stone) = RampRules.Volume(edit, GroundAt);
        edit.Id = site.Id;
        edit.Site = site.Id;
        edit.Team = team;
        edit.Cut = cut;
        edit.Fill = fill;
        edit.Stone = stone;
        Terrain.Upsert(edit);
        Sink?.Broadcast(new BuildingUpsertEvent(site.Clone(), netId));
        Sink?.Broadcast(new TerrainEditEvent(edit.Clone(), false, netId));
        Events?.Publish(new BuildingPlaced(netId, site.Id, site.Def));
        SyncInventory(netId, p);
        OnSitePlaced(site); // nearby idle workers start at once (GameAuthority.Construction.cs)
    }

    /// <summary>Four times a second: planned ramps whose site was finished become real, those whose site is gone are dropped.</summary>
    void TickTerrain(double dt)
    {
        if (Terrain == null || Terrain.Count == 0) return;
        _terrainTimer -= dt;
        if (_terrainTimer > 0) return;
        _terrainTimer = 0.25;
        foreach (var e in Terrain.All)
        {
            if (e.Done) continue;
            var site = Buildings?.Get(e.Site);
            if (site == null || !RampRules.IsRamp(site.Def))
            {
                Terrain.Remove(e.Id);
                Sink?.Broadcast(new TerrainEditEvent(e.Clone(), true, 0));
                continue;
            }
            if (site.Construction == null) FinishRamp(e, site);
        }
    }

    /// <summary>Finishes a planned ramp now (its site's work is done; also tests).</summary>
    public void FinishRamp(TerrainEdit planned, Building site)
    {
        if (planned == null || Terrain == null) return;
        var done = planned.Clone();
        done.Done = true;
        done.Site = 0;
        Terrain.Upsert(done);
        InvalidateTerrainCaches();
        if (site != null && Buildings.Remove(site.Id)) Sink?.Broadcast(new BuildingRemovedEvent(site.Id, 0));
        int stone = done.Stone > 0 ? VillageDeposit(done.Team, "item.stone", done.Stone) : 0;
        RampsFinished++;
        Sink?.Broadcast(new TerrainEditEvent(done.Clone(), false, 0));
        RampFinished?.Invoke(done, stone);
    }

    /// <summary>The ground changed: the units' height cache, their path cache and path world start over.</summary>
    void InvalidateTerrainCaches()
    {
        _groundCache = null;
        _unitNav = null;
        _pathCache.Clear();
    }
}
