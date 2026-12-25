using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.39 clearing marks: trees and rocks a clan marked with the demolish tool (rules and store: src/Game/ClearMarks.cs).
//
// - MarkNodesCommand: mark, unmark, clear (all of the clan), sync (a client's view was made again). Every clan member may
//   do it. Checked here: the node exists, is not gone, at most MaxPerRect per command and MaxPerTeam per clan.
// - ClearMarksEvent goes to the members of the clan only (full on join, team change and sync, differences afterwards), never
//   by distance: the ids are small and bounded, so interest areas need no extra handling.
// - Workers: the job board (BuildBoard/TryAssign) offers the open marks like a tear-down ("Bauen", at least "Normal"; only
//   all priorities off stops it). A worker on it has Unit.Clearing on an automatic Gather order: GatherStep then looks only
//   at marked nodes (NextClearNode) and ignores woodcutter huts, forester areas, demand rules, slopes and detours. Without
//   room in the store the yield stays as a pile at the node and a load is put down, so a full store never blocks the job.
// - Unreachable nodes: the worker that found no way leaves the mark alone for a while (RetrySeconds, doubling), a second
//   worker failing closes it for everybody; felling a node opens its neighbours again. A worker that fails WorkerFails
//   times in a row (shut in) pauses. Nobody stands around: without an open mark the worker goes back to the board.
// - Marks of nodes that are gone (felled by anybody, burnt, replanted) are removed twice a second.
public sealed partial class GameAuthority
{
    /// <summary>Marked nodes per clan (the session's store on a host; saved as entities/clearmarks.json).</summary>
    public ClearMarkStore ClearMarks { get; set; } = new();

    /// <summary>Marks changed or a command was refused (text for the logs and tests).</summary>
    public event Action<string> ClearMarksChanged;

    /// <summary>Marks removed because the node is gone (tests, logs).</summary>
    public int MarksDone { get; private set; }
    /// <summary>ClearMarksEvents sent so far (tests).</summary>
    public int ClearMarkEventsSent { get; private set; }

    internal sealed class ClearTarget
    {
        public ResourceId Id;
        public NodeFacts F;
        /// <summary>Closed for everybody until this JobTime (two workers found no way).</summary>
        public double RetryAt;
        /// <summary>Closed for this worker until FailUntil.</summary>
        public long FailUnit;
        public double FailUntil;
        public int Fails;
        /// <summary>Workers on it, for the board being built.</summary>
        public int Taken;
    }

    sealed class ClearSent
    {
        public object Player;
        public int Team;
        public readonly HashSet<ResourceId> Ids = new();
    }

    readonly Dictionary<int, Dictionary<ResourceId, ClearTarget>> _clearTargets = new();
    readonly Dictionary<int, ClearSent> _clearSent = new();
    ClearMarkStore _clearStore;
    bool _clearDirty = true;
    double _clearScan;

    bool HandleClearMarks(int netId, GameCommand command)
    {
        if (command is not MarkNodesCommand c) return false;
        ClearMarks ??= new ClearMarkStore();
        int team = TeamOf(netId);
        switch (c.Op)
        {
            case MarkNodesCommand.Sync:
                _clearSent.Remove(netId);
                _clearDirty = true;
                break;
            case MarkNodesCommand.Clear:
            {
                int n = ClearMarks.CountOf(team);
                if (n == 0) break;
                var keep = NodesOfSites(team); // 0.49: sites on them wait for the clearing
                if (keep.Count == 0) ClearMarks.Clear(team);
                else
                    foreach (var id in ClearMarks.Of(team).Where(id => !keep.Contains(id)).ToList()) ClearMarks.Remove(team, id);
                if (ClearMarks.CountOf(team) > 0) Sink?.Send(netId, new NoticeEvent(SiteRules.TextNeededBySite, false));
                MarksUpdated(team, $"#{netId} cleared {n - ClearMarks.CountOf(team)} marks of team {team}");
                break;
            }
            case MarkNodesCommand.Unmark:
            {
                int n = 0;
                bool needed = false;
                var keep = NodesOfSites(team); // 0.49
                foreach (var id in (c.Nodes ?? new List<ResourceId>()).Take(ClearMarkRules.MaxPerRect))
                    if (keep.Contains(id)) needed = true;
                    else if (ClearMarks.Remove(team, id)) n++;
                if (needed) Sink?.Send(netId, new NoticeEvent(SiteRules.TextNeededBySite, true));
                if (n > 0) MarksUpdated(team, $"#{netId} unmarked {n} nodes of team {team}, left {ClearMarks.CountOf(team)}");
                break;
            }
            case MarkNodesCommand.Mark:
                MarkNodes(netId, team, c.Nodes);
                break;
        }
        return true;
    }

    void MarkNodes(int netId, int team, List<ResourceId> nodes)
    {
        if (nodes == null || nodes.Count == 0) return;
        bool first = ClearMarks.CountOf(team) == 0, full = false;
        int n = 0, gone = 0;
        foreach (var id in nodes.Take(ClearMarkRules.MaxPerRect))
        {
            if (ClearMarks.Has(team, id)) continue;
            if (!Nodes.TryGet(id, out var f) || f.Def == null || NodeGone(id)) { gone++; continue; }
            if (!ClearMarks.Add(team, id)) { full = true; break; }
            TargetsOf(team)[id] = new ClearTarget { Id = id, F = f };
            n++;
        }
        if (full) Sink?.Send(netId, new NoticeEvent(ClearMarkRules.TextLimit, true));
        else if (n == 0 && gone > 0) Sink?.Send(netId, new NoticeEvent(ClearMarkRules.TextNothing, true));
        if (n == 0) return;
        if (first && !full) // once per batch of work: why nobody will come
        {
            if (!IntelligenceRules.UsesBoard(TeamLevel(team))) Sink?.Send(netId, new NoticeEvent(ClearMarkRules.TextNoBoard, true));
            else if (!AnyJobPriority(team)) Sink?.Send(netId, new NoticeEvent(ClearMarkRules.TextAllOff, true));
        }
        _buildOpenAt = double.PositiveInfinity; // resting workers look at the board (GameAuthority.JobLogic.cs)
        MarksUpdated(team, $"#{netId} marked {n} nodes for team {team}, now {ClearMarks.CountOf(team)}{(full ? " (limit)" : "")}");
    }

    bool AnyJobPriority(int team)
    {
        foreach (var key in JobRules.Keys)
            if (JobPriority(team, JobRules.Parse(key).Value) > 0) return true;
        return false;
    }

    void MarksUpdated(int team, string log)
    {
        SyncClearTargets(team);
        SyncClearMarks();
        if (log != null) ClearMarksChanged?.Invoke(log);
    }

    /// <summary>Runtime state (node facts, retry times) per mark of a team.</summary>
    Dictionary<ResourceId, ClearTarget> TargetsOf(int team)
    {
        if (!_clearTargets.TryGetValue(team, out var d)) _clearTargets[team] = d = new Dictionary<ResourceId, ClearTarget>();
        return d;
    }

    void SyncClearTargets(int team)
    {
        var marks = ClearMarks.Of(team);
        var d = TargetsOf(team);
        foreach (var id in d.Keys.Where(id => !marks.Contains(id)).ToList()) d.Remove(id);
        List<ResourceId> bad = null;
        foreach (var id in marks)
        {
            if (d.ContainsKey(id)) continue;
            if (Nodes.TryGet(id, out var f) && f.Def != null) d[id] = new ClearTarget { Id = id, F = f };
            else (bad ??= new List<ResourceId>()).Add(id); // the world has no such node (edited file, changed data)
        }
        if (bad != null) foreach (var id in bad) ClearMarks.Remove(team, id);
        if (d.Count == 0) _clearTargets.Remove(team);
    }

    // ---------------------------------------------------------------- tick and sending

    void TickClearMarks(double dt)
    {
        if (ClearMarks == null) return;
        if (!ReferenceEquals(_clearStore, ClearMarks))
        {
            _clearStore = ClearMarks;
            _clearTargets.Clear();
            _clearSent.Clear();
            foreach (int team in ClearMarks.Teams.ToList()) SyncClearTargets(team);
            _clearDirty = true;
            _clearScan = 1;
        }
        _clearScan += dt;
        if (_clearScan >= 0.5 && ClearMarks.Count > 0)
        {
            _clearScan = 0;
            List<(int Team, ClearTarget T)> gone = null;
            foreach (var (team, targets) in _clearTargets)
                foreach (var t in targets.Values)
                    if (NodeGone(t.Id)) (gone ??= new List<(int, ClearTarget)>()).Add((team, t));
            if (gone != null)
            {
                foreach (var (team, t) in gone)
                {
                    ClearMarks.Remove(team, t.Id);
                    var targets = TargetsOf(team);
                    targets.Remove(t.Id);
                    MarksDone++;
                    foreach (var o in targets.Values) // the way may be free now
                        if (o.Fails > 0 && Dist(o.F.X, o.F.Z, t.F.X, t.F.Z) <= ClearMarkRules.ReopenRadius) Reopen(o);
                    if (targets.Count == 0) _clearTargets.Remove(team);
                    if (ClearMarks.CountOf(team) == 0) ClearMarksChanged?.Invoke($"team {team}: all marked nodes are cleared");
                }
                _clearDirty = true;
            }
        }
        if (!_clearDirty)
        {
            if (_clearSent.Count != _players.Count) _clearDirty = true;
            else
                foreach (var (id, p) in _players)
                    if (!_clearSent.TryGetValue(id, out var s) || !ReferenceEquals(s.Player, p) || s.Team != TeamOf(id)) { _clearDirty = true; break; }
        }
        if (_clearDirty) SyncClearMarks();
    }

    static void Reopen(ClearTarget t)
    {
        t.RetryAt = t.FailUntil = 0;
        t.FailUnit = 0;
    }

    /// <summary>Sends every player the difference between the marks of its clan and what it has.</summary>
    void SyncClearMarks()
    {
        _clearDirty = false;
        foreach (int gone in _clearSent.Keys.Where(id => !_players.ContainsKey(id)).ToList()) _clearSent.Remove(gone);
        foreach (var (netId, p) in _players)
        {
            int team = TeamOf(netId);
            bool full = false;
            if (!_clearSent.TryGetValue(netId, out var sent) || !ReferenceEquals(sent.Player, p) || sent.Team != team)
            {
                _clearSent[netId] = sent = new ClearSent { Player = p, Team = team };
                full = true;
            }
            var marks = ClearMarks.Of(team);
            var added = marks.Where(id => !sent.Ids.Contains(id)).ToList();
            var removed = sent.Ids.Where(id => !marks.Contains(id)).ToList();
            if (!full && added.Count == 0 && removed.Count == 0) continue;
            sent.Ids.UnionWith(added);
            sent.Ids.ExceptWith(removed);
            Sink?.Send(netId, new ClearMarksEvent(full, added, removed));
            ClearMarkEventsSent++;
        }
    }

    /// <summary>An abandoned clan's marks go to the clan that took it over (MergeTeam).</summary>
    void MergeClearMarks(int from, int to)
    {
        if (ClearMarks == null) return;
        foreach (var id in ClearMarks.Of(from).ToList()) ClearMarks.Add(to, id);
        ClearMarks.Clear(from);
        SyncClearTargets(from);
        SyncClearTargets(to);
        _clearDirty = true;
    }

    // ---------------------------------------------------------------- job board

    /// <summary>The worker clears marked nodes: for the board (a player's order ends that), or 0.49 the ground of the site he was sent to.</summary>
    bool Clears(Unit u) => u.Clearing && u.Order == UnitOrder.Gather && (u.Auto || Brain(u).SiteAfter != 0);

    bool ClearOpen(ClearTarget t, long unit) =>
        JobTime >= t.RetryAt && !(t.FailUnit == unit && JobTime < t.FailUntil);

    /// <summary>The team has marked nodes a worker could start on now (wakes resting workers).</summary>
    bool ClearJobOpen(int team)
    {
        if (!_clearTargets.TryGetValue(team, out var d)) return false;
        foreach (var t in d.Values)
            if (JobTime >= t.RetryAt) return true;
        return false;
    }

    /// <summary>BuildBoard: the open marks of the team with free places (board.Claims is counted already).</summary>
    void ClearBoard(JobBoard board)
    {
        if (!board.AnyPriority || !_clearTargets.TryGetValue(board.Team, out var d)) return;
        foreach (var t in d.Values)
        {
            t.Taken = board.Claims.GetValueOrDefault(t.Id);
            if (t.Taken >= ClearMarkRules.WorkersPerNode || JobTime < t.RetryAt || NodeGone(t.Id)) continue;
            if (_danger.Count > 0 && DangerAt(board.Team, t.F.X, t.F.Z)) continue;
            board.Marks.Add(t);
            board.MarkSlots += ClearMarkRules.WorkersPerNode - t.Taken;
            board.MarkX0 = Math.Min(board.MarkX0, t.F.X);
            board.MarkX1 = Math.Max(board.MarkX1, t.F.X);
            board.MarkZ0 = Math.Min(board.MarkZ0, t.F.Z);
            board.MarkZ1 = Math.Max(board.MarkZ1, t.F.Z);
        }
    }

    /// <summary>TryAssign: the nearest open mark for an idle worker and its score (null = none). At most ChecksPerBoard workers compare the marks per board.</summary>
    ClearTarget BestMark(JobBoard board, Unit u, int squad, out double score)
    {
        score = 0;
        if (board.MarkSlots <= 0 || board.MarkChecks >= ClearMarkRules.ChecksPerBoard || u.Kind != UnitRules.Worker) return null;
        if (JobOf(u).ClearPause > JobTime) return null;
        double ox = Math.Max(0, Math.Max(board.MarkX0 - u.X, u.X - board.MarkX1)), oz = Math.Max(0, Math.Max(board.MarkZ0 - u.Z, u.Z - board.MarkZ1));
        if (ox * ox + oz * oz > ClearMarkRules.MaxDistance * ClearMarkRules.MaxDistance) return null;
        board.MarkChecks++;
        ClearTarget best = null;
        double bestD = double.MaxValue, walk = 0;
        foreach (var t in board.Marks)
        {
            if (t.Taken >= ClearMarkRules.WorkersPerNode || !ClearOpen(t, u.Id)) continue;
            double d = Dist(u.X, u.Z, t.F.X, t.F.Z);
            if (d > ClearMarkRules.MaxDistance || d + t.Taken * 6.0 >= bestD) continue;
            d += WayExtra(u.X, u.Z, t.F.X, t.F.Z);
            if (d + t.Taken * 6.0 >= bestD) continue;
            bestD = d + t.Taken * 6.0;
            walk = d;
            best = t;
        }
        if (best == null) return null;
        int pr = Math.Max(board.Priority[(int)JobCategory.Build], JobRules.Normal);
        if (squad == (int)JobCategory.Build) pr = Math.Max(pr, JobRules.VeryHigh);
        score = JobRules.Score(pr, ClearMarkRules.Urgency, walk, board.InCategory[(int)JobCategory.Build]) * SquadFactor(squad, JobCategory.Build);
        return best;
    }

    void AssignMark(Unit u, JobBoard board, ClearTarget t)
    {
        Reset(u, UnitOrder.Gather);
        u.Clearing = true;
        u.AnchorX = u.AnchorZ = 0;
        TakeMark(u, t);
        t.Taken++;
        board.MarkSlots--;
        board.Claims[t.Id] = board.Claims.GetValueOrDefault(t.Id) + 1;
        Assigned(u, board, JobCategory.Build);
    }

    void TakeMark(Unit u, ClearTarget t)
    {
        ClaimNode(t.Id);
        var b = Brain(u);
        b.FactsId = t.Id;
        b.Facts = t.F;
        b.HasGoal = false;
        {
            u.Node = t.Id;
            u.GatherKind = t.Id.Kind;
            u.GoalX = t.F.X;
            u.GoalZ = t.F.Z;
            Mark(u);
        }
        if (u.CarryCount > 0 && u.Carry != null && !CarriesYieldOf(u, t.F.Def)) { u.Delivering = true; Mark(u); } // the other load first
    }

    // ---------------------------------------------------------------- the worker

    /// <summary>GatherStep of a clearing worker: the node is no longer its job (mark removed, node gone): the next open mark nearby; false = none.</summary>
    bool NextClearNode(Unit u)
    {
        if (!_clearTargets.TryGetValue(u.Team, out var d)) return false;
        ClearTarget best = null;
        double bestD = double.MaxValue;
        foreach (var t in d.Values)
        {
            if (!ClearOpen(t, u.Id) || NodeGone(t.Id)) continue;
            double dist = Math.Min(Dist(u.X, u.Z, t.F.X, t.F.Z), Dist(u.GoalX, u.GoalZ, t.F.X, t.F.Z));
            if (dist > ClearMarkRules.MaxDistance) continue;
            double cost = Dist(u.X, u.Z, t.F.X, t.F.Z);
            if (u.CarryCount > 0 && !CarriesYieldOf(u, t.F.Def)) cost += 10; // rather fill the hands with the same
            if (cost >= bestD) continue;
            int claims = NodeClaims(t.Id, u);
            if (claims >= ClearMarkRules.WorkersPerNode || (cost += claims * 6.0) >= bestD) continue;
            if (_danger.Count > 0 && DangerAt(u.Team, t.F.X, t.F.Z)) continue;
            bestD = cost;
            best = t;
        }
        if (best == null) return false;
        TakeMark(u, best);
        return true;
    }

    /// <summary>The marked node the worker is on is still marked by its clan.</summary>
    bool StillMarked(Unit u, ResourceId id) => _clearTargets.TryGetValue(u.Team, out var d) && d.ContainsKey(id);

    /// <summary>No way to the marked node: try another one, this one again later.</summary>
    void ClearUnreachable(Unit u, ResourceId id)
    {
        if (_clearTargets.TryGetValue(u.Team, out var d) && d.TryGetValue(id, out var t))
        {
            t.Fails++;
            double wait = ClearMarkRules.RetrySeconds(t.Fails);
            if (t.FailUnit != 0 && t.FailUnit != u.Id && JobTime < t.FailUntil)
            {
                t.RetryAt = JobTime + wait; // a second worker: nobody gets there now
                t.FailUnit = 0;
            }
            else
            {
                t.FailUnit = u.Id;
                t.FailUntil = JobTime + Math.Max(wait, 30);
            }
        }
        var st = JobOf(u);
        { u.Node = null; Mark(u); }
        if (++st.ClearFails < ClearMarkRules.WorkerFails) return;
        st.ClearFails = 0;
        st.ClearPause = JobTime + ClearMarkRules.WorkerPause; // shut in or far off: other work meanwhile
        SetIdle(u);
    }

    /// <summary>A clearing worker's main yield has no room in the store: it stays as a pile at the node.</summary>
    bool ClearYieldToPile(Unit u, string main) =>
        Clears(u) && DepositOverride == null && main != null && (!VillageRules.CanDeposit(main) || FreeOf(u.Team, main, fresh: false) <= 0);

    /// <summary>DeliverStep of a clearing worker: without room (or any store) the load is put down where he stands, the clearing goes on.</summary>
    bool ClearLoadBlocked(Unit u, UnitBrain b)
    {
        if (!Clears(u) || DepositOverride != null) return false;
        if (FreeOf(u.Team, u.Carry, fresh: false) > 0 && CachedDropOff(u, b, out _) != null) return false;
        PutDownLoad(u, b);
        return true;
    }

    void PutDownLoad(Unit u, UnitBrain b)
    {
        var pile = Piles.Drop(u.X, u.Z, new[] { new ItemStack(u.Carry, u.CarryCount) });
        if (pile != null) Sink?.Broadcast(new PileUpsertEvent(pile.Clone(), 0));
        b.HaulPile = 0; // not picked up again at once
        b.Wait = 0;
        {
            u.Carry = null;
            u.CarryCount = 0;
            u.Delivering = false;
            u.NoDropOff = false;
            Mark(u);
        }
    }
}
