using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.49 sites on ground with trees and rocks (rules and texts: src/Game/SiteRules49.cs).
//  - Placing a site marks what stands on its ground for clearing (GameAuthority.ClearMarks.cs) and notes it in Building.Clear.
//    Until the list is empty nobody can build there (SiteCheck, AddBuildWork); then the site calls the builders.
//  - Workers of the job board clear the marks like all others. A worker sent to such a site by hand clears it first and
//    then builds (UnitBrain.SiteAfter), on every intelligence level. The hero does the same (MainConstruction.cs).
//  - A mark a site needs cannot be taken away by hand; cancelling the site takes away the marks it set itself, unless
//    another site needs the same node.
//  - Growing saplings on the ground are pulled out at once.
//  - Cancelled sites give back exactly what was paid: the backpack's part to the backpack of the one who paid it (as far as
//    it has room), the rest to the store.
public sealed partial class GameAuthority
{
    double _siteClearTimer;

    /// <summary>Sites whose ground is free now (building id; tests, logs).</summary>
    public event Action<long> SiteCleared;

    // ---------------------------------------------------------------- placing and cancelling

    /// <summary>Why the nodes of a new site cannot be marked (the clan's limit), or null.</summary>
    string ClearingProblem(int team, IReadOnlyCollection<ResourceId> nodes)
    {
        if (nodes == null || nodes.Count == 0 || ClearMarks == null) return null;
        int fresh = nodes.Count(id => !ClearMarks.Has(team, id) && !NodeGone(id));
        return ClearMarks.CountOf(team) + fresh > ClearMarkRules.MaxPerTeam ? ClearMarkRules.TextLimit : null;
    }

    /// <summary>Marks the nodes on the ground of a new site (not sent yet: <see cref="ClearingStarts"/>).</summary>
    void ClearForSite(Building site, IEnumerable<ResourceId> nodes)
    {
        if (site?.Construction == null || nodes == null) return;
        ClearMarks ??= new ClearMarkStore();
        int team = VillageRules.TeamOf(site);
        foreach (var id in nodes)
        {
            if (Changes.TryGet(id, out var s) && ForestryRules.IsSapling(s))
            {
                var cleared = new ResourceState(0, s.MaxUnits, NodeStatus.Depleted, Changes.Now) { Cleared = true };
                Changes.ApplyState(id, cleared);
                Sink?.Broadcast(new NodeChangedEvent(id, cleared, 0, NodeFx.None, s.Plant.X, s.Plant.Z));
                continue;
            }
            if (NodeGone(id)) continue;
            bool own = !ClearMarks.Has(team, id) && ClearMarks.Add(team, id);
            (site.Clear ??= new List<SiteNode>()).Add(new SiteNode { Id = id.ToString(), Own = own });
        }
    }

    /// <summary>The marks of new sites go out and the resting workers look at the board.</summary>
    void ClearingStarts(int netId, int team, int nodes)
    {
        if (nodes <= 0) return;
        _buildOpenAt = double.PositiveInfinity;
        MarksUpdated(team, $"#{netId} placed sites on {nodes} nodes, team {team} now {ClearMarks.CountOf(team)} marks");
    }

    /// <summary>A site is gone: the marks it set itself go too, or belong to the next site that needs them.</summary>
    void ReleaseClearing(Building site)
    {
        if (site?.Clear is not { Count: > 0 } nodes || ClearMarks == null) return;
        int team = VillageRules.TeamOf(site), n = 0;
        foreach (var c in nodes)
        {
            if (!c.Own || c.Node is not { } id) continue;
            var heir = Buildings.All.Where(b => b.Id != site.Id && SiteRules.Waits(b) && VillageRules.TeamOf(b) == team)
                .SelectMany(b => b.Clear).FirstOrDefault(o => o.Id == c.Id);
            if (heir != null) heir.Own = true;
            else if (ClearMarks.Remove(team, id)) n++;
        }
        if (n > 0 && _batchGains == null) MarksUpdated(team, $"site {site.Id} cancelled: {n} marks gone");
        else if (n > 0) _batchMarks = true;
    }

    /// <summary>The nodes sites of a team wait for (they stay marked).</summary>
    HashSet<ResourceId> NodesOfSites(int team) => Buildings.All.Where(b => SiteRules.Waits(b) && VillageRules.TeamOf(b) == team)
        .SelectMany(b => b.Clear).Where(c => c.Node != null).Select(c => c.Node.Value).ToHashSet();

    // ---------------------------------------------------------------- waiting sites

    /// <summary>Twice a second: cleared nodes leave the lists, sites with free ground call the builders.</summary>
    void TickSiteClearing(double dt)
    {
        _siteClearTimer += dt;
        if (_siteClearTimer < 0.5 || Buildings == null) return;
        _siteClearTimer = 0;
        List<Building> waiting = null;
        foreach (var b in Buildings.All)
            if (b.Clear != null) (waiting ??= new List<Building>()).Add(b);
        if (waiting == null) return;
        var free = waiting.Where(b => !StillWaits(b)).ToList();
        foreach (var group in free.Where(b => b.Construction != null).GroupBy(VillageRules.TeamOf)) OnSitesPlaced(group.ToList());
    }

    /// <summary>Drops the nodes of a site that are gone; false = the ground is free and the site can be built.</summary>
    bool StillWaits(Building b)
    {
        if (b.Clear == null) return false;
        int team = VillageRules.TeamOf(b);
        int gone = b.Construction == null ? b.Clear.RemoveAll(_ => true)
            : b.Clear.RemoveAll(c => c.Node is not { } id || NodeGone(id) || !Nodes.TryGet(id, out var f) || f.Def == null);
        foreach (var c in b.Clear)
            if (!ClearMarks.Has(team, c.Node.Value) && ClearMarks.Add(team, c.Node.Value)) // lost with a loaded or merged clan
            {
                c.Own = true;
                SyncClearTargets(team);
                _clearDirty = true;
            }
        if (gone == 0) return true;
        bool free = b.Clear.Count == 0;
        if (free)
        {
            b.Clear = null;
            StepUnitsOutOf(b); // from now on the site blocks the way
            _buildOpenAt = double.PositiveInfinity;
        }
        BroadcastBuilding(b, 0);
        if (free) SiteCleared?.Invoke(b.Id);
        return !free;
    }

    // ---------------------------------------------------------------- a worker sent to the site by hand

    /// <summary>BuildStep of an ordered worker at a waiting site: he clears its ground first. False = the ground is free, he builds.</summary>
    bool ClearThenBuild(Unit u, Building site)
    {
        if (!StillWaits(site)) return false;
        SyncClearTargets(u.Team);
        ClearTarget best = null;
        double bestD = double.MaxValue;
        foreach (var c in site.Clear)
        {
            if (c.Node is not { } id || !TargetsOf(u.Team).TryGetValue(id, out var t) || !ClearOpen(t, u.Id)) continue;
            double d = Dist(u.X, u.Z, t.F.X, t.F.Z) + NodeClaims(id, u) * 6.0;
            if (d < bestD) (best, bestD) = (t, d);
        }
        if (best == null)
        {
            GiveUp(u, OrderReasons.NoWay);
            return true;
        }
        Reset(u, UnitOrder.Gather);
        u.Clearing = true;
        u.AnchorX = u.AnchorZ = 0;
        Brain(u).SiteAfter = site.Id;
        TakeMark(u, best);
        return true;
    }

    /// <summary>GatherStep: the node a worker cleared for his site is gone: back to the site (which has the next one, or can be built).</summary>
    bool BackToSite(Unit u, UnitBrain b)
    {
        if (b.SiteAfter == 0 || u.Auto) return false;
        long site = b.SiteAfter;
        if (Buildings.Get(site) == null)
        {
            SetIdle(u);
            return true;
        }
        Reset(u, UnitOrder.Build);
        u.Target = site;
        return true;
    }

    // ---------------------------------------------------------------- what was paid

    /// <summary>Notes what the backpack paid for a new site.</summary>
    static void NotePaid(Building site, IEnumerable<PayPart> parts)
    {
        if (site.Construction == null || parts == null) return;
        foreach (var part in parts)
            if (part.FromPack > 0)
            {
                site.FromPack ??= new Dictionary<string, int>(StringComparer.Ordinal);
                site.FromPack[part.Item] = site.FromPack.GetValueOrDefault(part.Item) + part.FromPack;
            }
    }

    string OwnerIdOf(int netId) => _buildOwnerIds.TryGetValue(netId, out var pid) ? pid : $"net:{netId}";

    /// <summary>A cancelled site: puts the backpack's part back into the backpack of the one who paid it; returns what went there (null = nothing).</summary>
    Dictionary<string, int> PackRefund(int netId, Player p, Building site, BuildingDef def, List<ItemStack> gained)
    {
        if (site.Construction == null || site.FromPack == null || p == null || site.Owner != OwnerIdOf(netId)) return null;
        Dictionary<string, int> back = null;
        foreach (var cost in BuildPriceRules.Refund(site, def))
        {
            int n = Math.Min(cost.Amount, site.FromPack.GetValueOrDefault(cost.Item));
            if (n <= 0 || ItemDatabase.Get(cost.Item) == null) continue;
            int put = n - p.Inventory.Add(cost.Item, n);
            if (put <= 0) continue;
            (back ??= new Dictionary<string, int>(StringComparer.Ordinal))[cost.Item] = put;
            gained.Add(new ItemStack(cost.Item, put));
        }
        return back;
    }

    static IEnumerable<BuildCost> Without(IEnumerable<BuildCost> cost, IReadOnlyDictionary<string, int> taken) =>
        taken == null ? cost : cost.Select(c => new BuildCost { Item = c.Item, Amount = c.Amount - taken.GetValueOrDefault(c.Item) }).Where(c => c.Amount > 0);
}
