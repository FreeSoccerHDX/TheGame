using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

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
            case LevelGroundCommand c: // 0.37 "Planieren"
                LevelGround(netId, p, c);
                return true;
            case PlaceBuildingCommand c when RampRules.IsRamp(c.Def):
                BuildRejected(netId, RampRules.TextUseTool);
                return true;
            case PlaceBuildingCommand c when WayRules.IsLevelSite(c.Def):
                BuildRejected(netId, LevelToolRules.TextUseTool);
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
        BuildingStore buildings, TerrainEditStore edits, SpotInfo info = null)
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
                if (f.Overlaps(site)) return Blocked(info, b, SiteRules.BlockedBy(BuildingDatabase.Get(b.Def), b));
                double far = RampRules.DistanceToAxis(e, f.CenterX, f.CenterZ) - Math.Sqrt(f.W * f.W + f.D * f.D) * 0.5;
                if (far > half + 1) continue;
                for (double t = 0; t <= len; t += 0.5)
                    if (f.DistanceTo(e.X0 + ux * t, e.Z0 + uz * t) < half + 0.3) return Blocked(info, b, SiteRules.BlockedBy(BuildingDatabase.Get(b.Def), b));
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
                    if (RampRules.DistanceToAxis(e, facts.X, facts.Z) < half + facts.ReachRadius && NodeInWay(info, id, facts) is { } node) return node;
                }
            }
            foreach (var (id, facts) in nodes.Near(site.CenterX, site.CenterZ, 2.5))
            {
                if (facts.Def == null || (changes != null && changes.IsDepleted(id))) continue;
                if (site.DistanceTo(facts.X, facts.Z) < facts.ReachRadius + BuildRules.Clearance && NodeInWay(info, id, facts) is { } node) return node;
            }
        }
        foreach (var (cx, cz) in site.Cells())
            if (!(groundAt(cx + 0.5, cz + 0.5) > WaterLevel + BuildRules.LandMargin)) return RampRules.TextWater;
        return null;
    }

    void PlaceRamp(int netId, Player p, PlaceRampCommand c)
    {
        var def = BuildingDatabase.Get(c.Def ?? RampRules.SiteDef); // 0.37: earth or stone ramp
        if (!RampRules.IsRamp(def) || Terrain == null || GroundAt == null
            || !double.IsFinite(c.X0) || !double.IsFinite(c.Z0) || !double.IsFinite(c.X1) || !double.IsFinite(c.Z1))
        {
            BuildRejected(netId, SiteRules.TextInvalid); // 0.49
            return;
        }
        int team = TeamOf(netId);
        string locked = BuildingLocked(team, def);
        if (locked != null)
        {
            BuildRejected(netId, locked);
            return;
        }
        var edit = RampRules.Make(c.X0, c.Z0, c.X1, c.Z1, GroundAt, def);
        var (sx, sz) = RampRules.SiteOrigin(edit, def);
        if (!SiteInReach(netId, p, Footprint.Of(def, sx, sz, 0)))
        {
            BuildRejected(netId, BuildRules.TextTooFar);
            return;
        }
        var info = new SpotInfo(true); // 0.49: trees and rocks in the corridor are cleared first
        string problem = RampProblem(edit, GroundAt, Nodes, Changes, Buildings, Terrain, info) ?? LandProblem(netId, (c.X0 + c.X1) * 0.5, (c.Z0 + c.Z1) * 0.5) ?? ClearingProblem(team, info.Nodes);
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
        var paid = PayBuildCost(team, def, p.Inventory);
        TellPaid(netId, paid);
        var site = new Building
        {
            Def = def.Id,
            X = sx,
            Z = sz,
            Owner = _buildOwnerIds.TryGetValue(netId, out var pid) ? pid : $"net:{netId}",
            Team = team,
            Construction = 0f, // always a site (also in the test modes that place other buildings finished)
        };
        NotePaid(site, paid);
        ClearForSite(site, info.Nodes);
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
        ClearingStarts(netId, team, info.Nodes.Count);
        OnSitePlaced(site); // nearby idle workers start at once (GameAuthority.BuildingOrder.cs)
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
            if (site == null || !(RampRules.IsRamp(site.Def) || WayRules.IsLevelSite(site.Def))) // 0.37: levelling sites too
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
        if (PadRules.IsPad(done)) LevelsFinished++; // 0.37
        else RampsFinished++;
        Sink?.Broadcast(new TerrainEditEvent(done.Clone(), false, 0));
        RampFinished?.Invoke(done, stone);
    }

    /// <summary>0.37: levelled areas finished so far (tests, logs).</summary>
    public int LevelsFinished { get; private set; }

    /// <summary>
    /// 0.37: why the ground cannot be levelled there (size, height change, water, planned edits, buildings at the area or
    /// its soft edge, trees and rocks in it), or null. Shared by the authority and the build preview.
    /// </summary>
    public static string LevelProblem(TerrainEdit e, Func<double, double, float> groundAt, INodeLookup nodes, WorldChanges changes,
        BuildingStore buildings, TerrainEditStore edits, SpotInfo info = null)
    {
        if (e == null || groundAt == null) return BuildRules.TextNoRoom;
        string shape = LevelToolRules.ShapeProblem(e, groundAt, edits, WaterLevel);
        if (shape != null) return shape;
        var (bx0, bz0, bx1, bz1) = RampRules.Bounds(e);
        if (buildings != null)
        {
            foreach (var b in buildings.Near((bx0 + bx1) * 0.5, (bz0 + bz1) * 0.5, Math.Max(bx1 - bx0, bz1 - bz0)))
            {
                var f = b.GetFootprint();
                if (f.X1 > bx0 && f.X0 < bx1 && f.Z1 > bz0 && f.Z0 < bz1) return Blocked(info, b, SiteRules.BlockedBy(BuildingDatabase.Get(b.Def), b));
            }
        }
        if (nodes != null)
        {
            double cx = (e.X0 + e.X1) * 0.5, cz = (e.Z0 + e.Z1) * 0.5, r = Math.Sqrt((e.X1 - e.X0) * (e.X1 - e.X0) + (e.Z1 - e.Z0) * (e.Z1 - e.Z0)) * 0.5 + 1;
            foreach (var (id, facts) in nodes.Near(cx, cz, r))
            {
                if (facts.Def == null || (changes != null && changes.IsDepleted(id))) continue;
                if (facts.X > e.X0 - 0.5 && facts.X < e.X1 + 0.5 && facts.Z > e.Z0 - 0.5 && facts.Z < e.Z1 + 0.5 && NodeInWay(info, id, facts) is { } node) return node;
            }
        }
        return null;
    }

    /// <summary>0.37 "Planieren": a levelling site (paid like a building) plus the planned pad.</summary>
    void LevelGround(int netId, Player p, LevelGroundCommand c)
    {
        var def = BuildingDatabase.Get(WayRules.LevelSite);
        if (Terrain == null || def == null || GroundAt == null
            || !double.IsFinite(c.X0) || !double.IsFinite(c.Z0) || !double.IsFinite(c.X1) || !double.IsFinite(c.Z1) || c.Mode < 0 || c.Mode > 2)
        {
            BuildRejected(netId, SiteRules.TextInvalid); // 0.49
            return;
        }
        int team = TeamOf(netId);
        string locked = BuildingLocked(team, def);
        if (locked != null)
        {
            BuildRejected(netId, locked);
            return;
        }
        var edit = LevelToolRules.Make(c.X0, c.Z0, c.X1, c.Z1, (LevelToolRules.Mode)c.Mode, GroundAt);
        var (sx, sz) = LevelToolRules.SiteOrigin(edit, def);
        if (!SiteInReach(netId, p, Footprint.Of(def, sx, sz, 0)))
        {
            BuildRejected(netId, BuildRules.TextTooFar);
            return;
        }
        var info = new SpotInfo(true); // 0.49
        string problem = LevelProblem(edit, GroundAt, Nodes, Changes, Buildings, Terrain, info) ?? LandProblem(netId, (c.X0 + c.X1) * 0.5, (c.Z0 + c.Z1) * 0.5) ?? ClearingProblem(team, info.Nodes);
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
        var paid = PayBuildCost(team, def, p.Inventory);
        TellPaid(netId, paid);
        var site = new Building
        {
            Def = def.Id, X = sx, Z = sz,
            Owner = _buildOwnerIds.TryGetValue(netId, out var pid) ? pid : $"net:{netId}",
            Team = team,
            Construction = 0f, // always a site
        };
        NotePaid(site, paid);
        ClearForSite(site, info.Nodes);
        Buildings.Add(site);
        var (cut, fill, stone) = RampRules.Volume(edit, GroundAt);
        edit.Id = site.Id;
        edit.Site = site.Id;
        edit.Team = team;
        edit.Cut = cut;
        edit.Fill = fill;
        edit.Stone = stone;
        edit.Mode = c.Mode;
        Terrain.Upsert(edit);
        Sink?.Broadcast(new BuildingUpsertEvent(site.Clone(), netId));
        Sink?.Broadcast(new TerrainEditEvent(edit.Clone(), false, netId));
        Events?.Publish(new BuildingPlaced(netId, site.Id, site.Def));
        SyncInventory(netId, p);
        ClearingStarts(netId, team, info.Nodes.Count);
        OnSitePlaced(site);
    }

    /// <summary>The ground changed: the units' height cache, their path cache and path world start over.</summary>
    void InvalidateTerrainCaches()
    {
        _groundCache = null;
        _unitNav = null;
        _pathCache.Clear();
    }
}
