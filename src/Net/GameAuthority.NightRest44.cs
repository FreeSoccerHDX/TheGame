using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.44 (agent G) Feierabend (rules and texts in src/Game/GameSpeed44.cs, NightRestRules). From 22 to 5 o'clock (0.49:
// SleepRules.IsRestHour, a running clock) every worker whose work stops for the night (NightRestRules.Applies: not at a well,
// no guard, no soldier, no fight or flight, no walk the player ordered; 0.49: building sites and every worker the player
// placed himself go on) stops: with empty hands outside he goes to the nearest house
// with a free place nearby (0.46: SleepRules.HomeReach; GoHome: the 0.34 sleep, which keeps him there all night and wakes him in the morning); without
// one he sleeps where he stands (Activity Rest, wait reason NightRestRules.TextResting); a worker inside his workplace
// (mill, mine, sawmill …) stays inside and pauses. Idle workers take only building work from the board at night. In the
// morning (or when the order changes so that the rule no longer applies) he goes on with his order. The far (coarse)
// simulation does the same in its steps: it is a check before the step, the step itself is skipped.
// Activity and the wait reason travel as before (UnitUpsertEvent).
// 0.51: a clan switches its evening rest on and off in the running world (NightRestCommand, right "manage"). The choice is
// WorkerRulesData.NightRest: saved in village.json, sent with WorkerRulesEvent and the snapshot. Without one the world
// option holds (NightRestEnabled), so an older world goes on as it was made.
public sealed partial class GameAuthority
{
    /// <summary>World option "Feierabend" (WorldConfig.NightRest; Main sets it, off in the test modes). Off = 0.43 behaviour. 0.51: only for clans without a choice of their own.</summary>
    public bool NightRestEnabled { get; set; }

    /// <summary>Workers that stopped for the night so far: in a house / where they stood (tests, logs).</summary>
    public int NightRestsHome { get; private set; }
    public int NightRestsInPlace { get; private set; }

    /// <summary>Workers sleeping where they stand or paused inside their workplace (authority only, not saved: the night check finds them again).</summary>
    readonly HashSet<long> _nightResting = new();
    double _nightAt = double.NaN;
    bool _nightNow;

    /// <summary>It is night for the Feierabend now (world option on, a running clock).</summary>
    public bool NightRestNow => NightRestEnabled && Clock != null && !Clock.Frozen && SleepRules.IsRestHour(Clock.HourOfDay);

    /// <summary>Tests: the unit rests for the night where it stands (or inside its workplace).</summary>
    public bool NightResting(long unitId) => _nightResting.Contains(unitId);

    /// <summary>0.51: the evening rest of a clan: its own choice, else the world option.</summary>
    public bool NightRestOf(int team) => Village?.RulesOf(team)?.NightRest ?? NightRestEnabled;

    /// <summary>0.51 NightRestCommand (the right is checked in HandleDiplomacy). Switched off at night, everybody who can work gets up at once.</summary>
    void SetNightRest(int netId, bool on)
    {
        if (Village == null) return;
        int team = TeamOf(netId);
        if (NightRestOf(team) == on) return;
        var d = (Village.RulesOf(team) ?? new WorkerRulesData { Level = IntelligenceOf(team) }).Clone();
        d.NightRest = on;
        Commit(team, d);
        if (!on)
        {
            foreach (var u in Units.All)
                if (u.Team == team && u.Home != 0 && WorkReady(u) != false) WakeUp(u);
            FlushUnits();
        }
        foreach (int id in _players.Keys)
            if (TeamOf(id) == team) Sink?.Send(id, new NoticeEvent(on ? NightRestRules.TextOn : NightRestRules.TextOff, false));
    }

    bool NightCheck(int team)
    {
        if (_nightAt != JobTime)
        {
            _nightAt = JobTime;
            _nightNow = Clock is { Frozen: false } && SleepRules.IsRestHour(Clock.HourOfDay);
        }
        return _nightNow && NightRestOf(team);
    }

    BuildingDef NightWorkplace(Unit u) => u.Order == UnitOrder.Work ? BuildingDefOf(u.Target) : null;

    /// <summary>The rule holds for this unit: Applies, and his work is the village's (what the player ordered goes on, so does the material for an upgrade).</summary>
    bool NightRestApplies(Unit u) =>
        NightRestRules.Applies(u, NightWorkplace(u)) && (u.Order == UnitOrder.Idle || u.Auto && !BringsSiteMaterial(u));

    bool BringsSiteMaterial(Unit u) => u.Order == UnitOrder.Carry && u.Source == 0 && u.Target != 0 && UpgradeFetch(Buildings.Get(u.Target), u.Want);

    /// <summary>
    /// StepUnits, before a unit's step (after the sea and the house checks): true = it rests for the night, its step is
    /// skipped. Cheap by day (one compare) unless somebody still rests from the night.
    /// </summary>
    bool NightRestStep(Unit u, UnitBrain b)
    {
        bool night = NightCheck(u.Team);
        if (_nightResting.Count > 0 && _nightResting.Contains(u.Id))
        {
            if (night && NightRestApplies(u))
            {
                u.VX = u.VZ = 0f;
                SetWaitReason(u, NightRestRules.TextResting);
                return true;
            }
            EndNightRest(u);
            return false;
        }
        if (!night || u.Home != 0 || u.Resting || !NightRestApplies(u)) return false;
        if (u.Activity == UnitActivity.Inside)
        {
            // In his workplace (mill, mine …): he stays inside and pauses until the morning.
            _nightResting.Add(u.Id);
            NightRestsInPlace++;
            u.VX = u.VZ = 0f;
            SetWaitReason(u, NightRestRules.TextResting);
            return true;
        }
        if (u.CarryCount > 0 || u.Fetching || u.FoodTrip) return false; // brings his load first
        if (GoHome(u))
        {
            NightRestsHome++;
            SetWaitReason(u, WaitReasons.GoingToSleep);
            return true;
        }
        var st = JobOf(u);
        st.AtWork = false; // the workplace tick walks him back in the morning
        st.HasMove = false;
        StopWalking(b);
        _nightResting.Add(u.Id);
        NightRestsInPlace++;
        u.VX = u.VZ = 0f;
        { u.Activity = UnitActivity.Rest; Mark(u); }
        SetWaitReason(u, NightRestRules.TextResting);
        return true;
    }

    /// <summary>Morning (or another order): the unit goes on.</summary>
    void EndNightRest(Unit u)
    {
        if (!_nightResting.Remove(u.Id)) return;
        if (u.Activity == UnitActivity.Rest && !u.Resting) { u.Activity = UnitActivity.Idle; Mark(u); }
        JobOf(u).WaitSince = double.NaN;
    }

    /// <summary>The board gives an idle worker only building work at night (NightJob); without any he rests where he is.</summary>
    bool NightHoldsIdle(Unit u) => u.Order == UnitOrder.Idle && NightCheck(u.Team) && NightRestApplies(u);

    /// <summary>Work that goes on at night: building sites, repairs, upgrades and their material.</summary>
    static bool NightJob(OpenJob job) => job.Order == UnitOrder.Build || job.Up;

    /// <summary>TickJobs: a worker held by the night looks at the board only when there is something for him.</summary>
    bool NightWorkOpen(Unit u)
    {
        if (u.CarryCount > 0) return true; // his load still goes to the store
        var board = BoardOf(u.Team);
        return board.NightWork ??= board.Jobs.Exists(j => NightJob(j) && !j.Blocked && !j.Full(j.Slots));
    }
}
