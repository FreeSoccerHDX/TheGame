using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.30 worker intelligence levels 0-2 (roadmap stage 31, concept 8.4; rules in src/Game/Intelligence.cs).
// The team's level starts at the world option "Arbeiter-Intelligenz" (WorkerStart, WorldConfig.WorkerStart; default and
// older saves 2) and climbs with the "Führung" skills (HeroTeamLevel). A worker acts on WorkerLevel: the team's level,
// or lower when the player holds it there (Unit.Mind, WorkerMindCommand from the unit panel "Selbstständigkeit").
//   level 0: the job board never takes the worker (TryBoard), idle workers are not called to new sites (OnSitePlaced);
//            a gather or haul order ends after one delivered load (EndsAfterLoad in DeliverStep), a build order after
//            the ordered site (BuildStep looks for no next site).
//   level 1: orders repeat in their work area as before (gathering around the gather point, next site within
//            UnitRules.NextSiteRadius, staying at a workplace), but no job board.
//   level 2: the job board (0.12).
// When a worker or the whole team drops below level 2, its automatic job becomes its own (Auto = false): it keeps the
// work it had (level 1 repeats it, level 0 finishes the load) instead of being stopped. Going up to level 2 lets idle
// workers look at the board at once. Squads (level 4) take and keep only workers acting on level 4.
// Everything is checked where the board or a step already looks at the worker: no extra pass over the units per tick.
public sealed partial class GameAuthority
{
    /// <summary>0.30: the world's start level of worker intelligence (0..2; MainVillage sets it from WorldConfig.WorkerStart).</summary>
    public int WorkerStart
    {
        get => _workerStart;
        set => _workerStart = IntelligenceRules.ClampStart(value);
    }
    int _workerStart = IntelligenceRules.BaseLevel;

    /// <summary>Workers held at a level or let go by the player: unit, new Unit.Mind (tests, logs).</summary>
    public event Action<Unit, byte> WorkerMindChanged;
    /// <summary>Orders that ended after one load or one site because the worker acts on level 0 (tests, logs).</summary>
    public int OrdersEndedAtLevel0 { get; private set; }

    /// <summary>The start level of a team: the world's for the default team (whose heroes' skills count), else 2.</summary>
    int StartLevelOf(int team) => team == VillageRules.DefaultTeam ? _workerStart : IntelligenceRules.BaseLevel;

    /// <summary>The level a worker acts on: its team's level, or lower if the player holds it there.</summary>
    public int WorkerLevel(Unit u) => u == null ? IntelligenceRules.BaseLevel : IntelligenceRules.Effective(IntelligenceOf(u.Team), u.Mind);

    /// <summary>Level 0: a gather or haul order of this worker ends after one delivered load.</summary>
    bool EndsAfterLoad(Unit u) => u.Kind == UnitRules.Worker && u.Order is UnitOrder.Gather or UnitOrder.Haul && WorkerLevel(u) <= IntelligenceRules.OrdersLevel;

    /// <summary>Level 0 after a full unload: the worker waits for the next order.</summary>
    void EndOrderAfterLoad(Unit u)
    {
        OrdersEndedAtLevel0++;
        SetIdle(u);
    }

    /// <summary>Holds own workers at a level (cap 0..2) or lets them act on the team's level (cap -1).</summary>
    public int SetWorkerMind(int netId, List<long> ids, int cap)
    {
        if (ids == null || ids.Count == 0 || ids.Count > UnitRules.MaxOrderUnits || cap < -1 || cap > IntelligenceRules.ChoiceLevel) return 0;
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
        string what = cap < 0 ? $"nutzen die Arbeiter-Intelligenz des Dorfes ({IntelligenceRules.LevelText(IntelligenceOf(team))})"
            : $"gehalten auf {IntelligenceRules.LevelText(cap)}";
        Sink?.Send(netId, new NoticeEvent($"{n} Arbeiter {what}", false));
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
            u.Clearing = false; // 0.39: marked nodes are work of the job board
            _unitsDirty.Add(u.Id);
        }
        if (level < IntelligenceRules.CoordinationLevel && u.Squad != 0)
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
