using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.36 forest protection and the Holzfällerhütte (agent F; playtest "Arbeiter farmen den Wald nieder, wo eigentlich der
// Sammler arbeitet" and "neben Förster eine Holzfällerhütte, die nicht Personen begrenzt, aber die Region beschränkt"):
// - The work area of a gatherer's hut (Sammlerhütte) is a protection zone: workers of its team fell no tree inside it
//   (automatic jobs and the next tree of an ordered gatherer; the tree the player clicked is still felled).
// - A Holzfällerhütte (building.woodcutter_hut) has a movable work area like the forester and employs woodcutters
//   (GameAuthority.Woodcutters.cs). As soon
//   as a team has a finished one, its automatic woodcutters fell only inside the areas of its woodcutter huts.
// - 0.36 slopes (playtest "Wegberechnung … nicht Hänge hinunter oder rauf"): gather targets on another terrain level
//   than the worker cost more when choosing (TargetLevelPenalty) and nodes more than MaxTargetRise above or below are
//   not chosen by automatic jobs.
// Areas per team are cached for a second (positions only; moving an area is seen within that time).
public sealed partial class GameAuthority
{
    /// <summary>Extra metres per metre of height difference when a worker picks a gather target (prefers its level).</summary>
    public const double TargetLevelPenalty = 4.0;
    /// <summary>Automatic gather targets more than this many metres above or below the worker are not chosen.</summary>
    public const double MaxTargetRise = 4.5;

    readonly Dictionary<int, TeamForest> _forest = new();
    double _forestAt = double.NegativeInfinity;
    int _forestCount = -1;

    sealed class TeamForest
    {
        public readonly List<(double X, double Z, double R)> Protected = new();
        public readonly List<(double X, double Z, double R)> Huts = new();
    }

    TeamForest ForestOf(int team)
    {
        if (Buildings == null) return null;
        if (JobTime - _forestAt >= 1.0 || JobTime < _forestAt || Buildings.All.Count != _forestCount)
        {
            _forestAt = JobTime;
            _forestCount = Buildings.All.Count;
            _forest.Clear();
            foreach (var b in Buildings.All)
            {
                bool gatherer = b.Def == FoodRules.Gatherer, hut = b.Def == ForestryRules.WoodcutterHut && b.Construction == null;
                if (!gatherer && !hut) continue;
                int t = VillageRules.TeamOf(b);
                if (!_forest.TryGetValue(t, out var tf)) _forest[t] = tf = new TeamForest();
                var (cx, cz) = ForestryRules.AreaCentre(b);
                double r = ForestryRules.AreaRadius(b); // 0.38: the radius set in the window
                (gatherer ? tf.Protected : tf.Huts).Add((cx, cz, r));
            }
        }
        return _forest.TryGetValue(team, out var f) ? f : null;
    }

    /// <summary>True if the team has a finished Holzfällerhütte (automatic woodcutters then stay in the huts' areas).</summary>
    public bool HasWoodcutterHut(int team) => ForestOf(team)?.Huts.Count > 0;

    /// <summary>
    /// 0.36: may a worker of <paramref name="team"/> fell the tree at (x, z)? Never inside a gatherer's area of the team;
    /// <paramref name="auto"/> jobs only inside a woodcutter hut's area when the team has one.
    /// </summary>
    public bool TreeAllowed(int team, double x, double z, bool auto)
    {
        var tf = ForestOf(team);
        if (tf == null) return true;
        foreach (var (cx, cz, r) in tf.Protected)
            if (Dist(x, z, cx, cz) <= r) return false;
        if (!auto || tf.Huts.Count == 0) return true;
        foreach (var (cx, cz, r) in tf.Huts)
            if (Dist(x, z, cx, cz) <= r) return true;
        return false;
    }

    /// <summary>The node passes the 0.36 forest rules for this worker (trees only).</summary>
    bool ForestAllows(Unit u, ResourceId id, NodeFacts f) => id.Kind != ResourceKind.Tree || TreeAllowed(u.Team, f.X, f.Z, u.Auto);

    /// <summary>Height difference (m) between the worker and a target point (0 without terrain).</summary>
    double RiseTo(Unit u, double x, double z)
    {
        if (GroundAt == null) return 0;
        return Math.Abs(GroundAt(x, z) - GroundAt(u.X, u.Z));
    }

    /// <summary>
    /// 0.36: the board's tree for an automatic woodcutter when the team has woodcutter huts: the nearest free tree in any
    /// hut area (null and <paramref name="none"/> = true when there is none).
    /// </summary>
    (ResourceId Id, NodeFacts F)? HutTree(JobBoard board, Unit u)
    {
        var tf = ForestOf(board.Team);
        (ResourceId, NodeFacts)? best = null;
        double bestD = double.MaxValue;
        foreach (var (cx, cz, r) in tf.Huts)
        {
            if (!board.HutTrees.TryGetValue((cx, cz), out var list))
            {
                list = new List<(ResourceId, NodeFacts)>();
                foreach (var (id, facts) in NodesAround(cx, cz, r))
                    if (id.Kind == ResourceKind.Tree && facts.Def != null && !TreeKinds.IsBush(facts.Def) && !NodeGone(id) && TreeAllowed(board.Team, facts.X, facts.Z, true)) list.Add((id, facts));
                board.HutTrees[(cx, cz)] = list;
            }
            foreach (var n in list)
            {
                if (board.Claims.GetValueOrDefault(n.Id) >= 2 || NodeGone(n.Id)) continue;
                if (u.Carry != null && !CarriesYieldOf(u, n.F.Def)) continue;
                if (DangerAt(board.Team, n.F.X, n.F.Z)) continue;
                double rise = RiseTo(u, n.F.X, n.F.Z);
                double d = Dist(u.X, u.Z, n.F.X, n.F.Z) + rise * TargetLevelPenalty;
                if (d < bestD && WayShort(u, n.F.X, n.F.Z))
                {
                    bestD = d;
                    best = n;
                }
            }
        }
        if (best == null) board.HutsNoTree = true;
        return best;
    }
}
