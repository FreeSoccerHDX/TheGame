using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// Worker intelligence of single workers (rules in src/Game/Intelligence.cs). A worker acts on WorkerLevel: the team's level,
// or lower when the player holds it there (Unit.Mind, WorkerMindCommand from the unit panel "Selbstständigkeit").
//   level 0: an order is done once, then the worker waits (OrderDone): the tree or rock is used up and everything brought
//            in, the pile is cleared, the site stands, the field had its round. At other workplaces he stays.
//   level 1: the order goes on in its work area (gathering around the gather point, the next pile or site nearby), but no
//            job board (TryBoard) and no call to new sites (OnSitePlaced).
//   level 2: the job board.
// When a worker or the whole team drops below level 2, its automatic job becomes its own (Auto = false): it keeps the
// work it had. Going up to level 2 lets idle workers look at the board at once. Squads (level 4) take only workers on level 4.
public sealed partial class GameAuthority
{
    /// <summary>The world's start level of worker intelligence (0..2). The game sets it from the world (MainVillage); an authority nobody set up (tests, benchmarks) has a village that works by itself.</summary>
    public int WorkerStart
    {
        get => _workerStart;
        set => _workerStart = IntelligenceRules.ClampStart(value);
    }
    int _workerStart = IntelligenceRules.BoardLevel;

    /// <summary>Workers held at a level or let go by the player: unit, new Unit.Mind (tests, logs).</summary>
    public event Action<Unit, byte> WorkerMindChanged;
    /// <summary>Orders that ended because the worker acts on level 0 and the target was done (tests, logs).</summary>
    public int OrdersEndedAtLevel0 { get; private set; }

    /// <summary>The start level of a team: the world's, for every clan.</summary>
    int StartLevelOf(int team) => _workerStart;

    /// <summary>The level a worker acts on: its team's level, or lower if the player holds it there.</summary>
    public int WorkerLevel(Unit u) => u == null ? IntelligenceRules.StartLevel : IntelligenceRules.Effective(IntelligenceOf(u.Team), u.Mind);

    /// <summary>Level 0: a player's order ends when its one target is done.</summary>
    bool DoesOnce(Unit u) => !u.Auto && u.Kind == UnitRules.Worker && (WorkerLevel(u) <= IntelligenceRules.OrdersLevel || Queues(u)); // 0.49: with orders waiting on every level

    /// <summary>Level 1: a player's order goes on nearby (from level 2 on the board takes over after it).</summary>
    bool RepeatsNearby(Unit u) => !u.Auto && u.Kind == UnitRules.Worker && WorkerLevel(u) == IntelligenceRules.RepeatLevel;

    /// <summary>Level 0: the target is done, the worker waits for the next order.</summary>
    void OrderDone(Unit u)
    {
        OrdersEndedAtLevel0++;
        SetIdle(u);
    }

    /// <summary>Holds own workers at a level (cap 0..2) or lets them act on the team's level (cap -1).</summary>
    public int SetWorkerMind(int netId, List<long> ids, int cap)
    {
        if (ids == null || ids.Count == 0 || TooManyUnits(netId, ids) || cap < -1 || cap > IntelligenceRules.BoardLevel) return 0;
        int team = TeamOf(netId);
        byte mind = IntelligenceRules.MindOf(cap);
        int n = 0;
        foreach (long id in ids.Distinct())
        {
            var u = Units.Get(id);
            if (u == null || u.Team != team || u.Kind != UnitRules.Worker) continue;
            n++;
            if (u.Mind == mind) continue;
            u.Mind = mind;
            _unitsDirty.Add(u.Id);
            FollowLevel(u);
            WorkerMindChanged?.Invoke(u, mind);
        }
        FlushUnits();
        if (n == 0)
        {
            if (ids.Any(id => Units.Get(id) != null)) Sink?.Send(netId, new NoticeEvent(TextNotYourUnit, true));
            return 0;
        }
        Sink?.Send(netId, new NoticeEvent(cap < 0
            ? Plural.Text(n, "{0} Arbeiter arbeitet wie das Dorf (Arbeiter-{1})", "{0} Arbeiter arbeiten wie das Dorf (Arbeiter-{1})", IntelligenceRules.LevelText(IntelligenceOf(team)))
            : Plural.Text(n, "{0} Arbeiter wird auf Arbeiter-{1} gehalten", "{0} Arbeiter werden auf Arbeiter-{1} gehalten", IntelligenceRules.LevelText(cap)), false));
        return n;
    }

    /// <summary>
    /// A worker's level changed (its Mind or the team's level): below 2 its automatic job becomes its own, so it keeps at
    /// it instead of being stopped; from 2 up an idle worker looks at the board at once; below 4 it leaves its squad.
    /// </summary>
    void FollowLevel(Unit u)
    {
        int level = WorkerLevel(u);
        if (!IntelligenceRules.UsesBoard(level) && u.Auto && u.Order != UnitOrder.Idle)
        {
            u.Auto = false;
            u.Clearing = false; // marked nodes are work of the job board
            _unitsDirty.Add(u.Id);
        }
        if (!IntelligenceRules.UsesBoard(level) && u.Porter != 0)
        {
            u.Porter = 0; // carriers are a job of the village
            _unitsDirty.Add(u.Id);
        }
        if (level < IntelligenceRules.ProgramLevel && u.Squad != 0)
        {
            u.Squad = 0;
            _unitsDirty.Add(u.Id);
        }
        if (IntelligenceRules.UsesBoard(level) && u.Order == UnitOrder.Idle) JobOf(u).NextCheck = JobTime;
    }

    /// <summary>The team's level changed (skills learned or reset): every worker of the team follows (CheckLevel).</summary>
    void OnTeamLevelChanged(int team, int before, int after)
    {
        bool board = IntelligenceRules.UsesBoard(before) != IntelligenceRules.UsesBoard(after);
        if (!board || Units == null) return;
        foreach (var u in Units.All)
            if (u.Team == team && u.Kind == UnitRules.Worker) FollowLevel(u);
        FlushUnits();
    }
}
