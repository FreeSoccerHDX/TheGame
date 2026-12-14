using System;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.36 worker status (agent F): Unit.WaitReason (texts in src/Game/WaitReasons.cs). Whoever keeps a worker waiting
// calls SetWaitReason(u, text) every step the state lasts (also other features: "Lager voll", "Rezept gesperrt", …);
// a sweep twice a second clears reasons nobody renewed for a moment (WaitHold, longer for the coarse far simulation).
// A change marks the unit dirty, so the text reaches the players near it with UnitUpsertEvent (interest areas).
public sealed partial class GameAuthority
{
    /// <summary>Seconds a wait reason stays after the last SetWaitReason (full simulation; coarse units get CoarseWaitHold).</summary>
    const double WaitHold = 1.0, CoarseWaitHold = 3.0;
    double _waitClock, _waitSweep;

    /// <summary>
    /// 0.36: the worker waits for <paramref name="reason"/> (German, null/empty = it does not wait). Call it every step
    /// while the state lasts; only a change is sent to the players.
    /// </summary>
    public void SetWaitReason(Unit u, string reason)
    {
        if (u == null) return;
        if (string.IsNullOrEmpty(reason)) reason = null;
        var b = Brain(u);
        if (reason != null) b.WaitStamp = _waitClock;
        b.WaitSeen = reason;
        if (u.WaitReason == reason) return;
        u.WaitReason = reason;
        _unitsDirty.Add(u.Id);
    }

    /// <summary>True when a reason was set for the unit in the current step.</summary>
    bool WaitSetNow(Unit u) => u.WaitReason != null && _brains.TryGetValue(u.Id, out var b) && b.WaitStamp == _waitClock;

    /// <summary>Once per unit step batch (StepUnits): advances the clock and clears reasons nobody renewed.</summary>
    void SweepWaitReasons(double dt, UnitBrain[] list)
    {
        _waitClock += dt;
        _waitSweep += dt;
        if (_waitSweep < 0.5) return;
        _waitSweep = 0;
        foreach (var b in list)
        {
            var u = b.Unit;
            if (u.WaitReason == null) continue;
            if (b.WaitSeen != u.WaitReason)
            {
                // Set by a direct assignment (not through SetWaitReason): keep it for a hold time from now.
                b.WaitSeen = u.WaitReason;
                b.WaitStamp = Math.Max(b.WaitStamp, _waitClock - 0.5);
                _unitsDirty.Add(u.Id);
                continue;
            }
            if (_waitClock - b.WaitStamp <= (b.Coarse ? CoarseWaitHold : WaitHold)) continue;
            u.WaitReason = null;
            b.WaitSeen = null;
            _unitsDirty.Add(u.Id);
        }
    }

    /// <summary>The reason of an idle worker the board found nothing for (kept in its JobState until it gets work).</summary>
    string IdleReason(Unit u, JobBoard board)
    {
        if (u.BoatTrip == Ashore) return null; // 0.40: "An Land – wartet auf Befehle" says it already
        if (u.Kind == UnitRules.Worker && !IntelligenceRules.UsesBoard(WorkerLevel(u))) return WaitReasons.WaitsOrder;
        if (u.Porter != 0) return TransportRules.TextPorterFree;
        if (board != null && !board.AnyPriority && !(board.Squads && u.Squad > 0)) return WaitReasons.AllOff;
        if (board != null && board.HutsNoTree) return WaitReasons.NoTreeHut;
        return WaitReasons.NoWork;
    }

    /// <summary>The reason of a resting worker: the store is full for its job or load, or the board had nothing.</summary>
    string RestReason(Unit u) => u.Order == UnitOrder.Idle && !(u.CarryCount > 0 && u.Carry != null) && !JobOf(u).Blocked ? WaitReasons.NoWork : WaitReasons.StoreFull;

    /// <summary>
    /// After the workplace tick (WorkStep): a worker standing idle at a production building whose inputs are all empty
    /// waits for material (mill without grain, sawmill without logs, …) unless the tick named another reason.
    /// </summary>
    void WorkWaitReason(Unit u, Building wp, BuildingDef def, JobState st)
    {
        if (st.HasMove || u.Activity != UnitActivity.Idle) return;
        var need = TransportRules.StateOf(wp, def, i => Village?.Count(u.Team, i) ?? 0, out _);
        if (need != TransportNeed.None) // somebody has to carry: that is what the player can do about it
        {
            SetWaitReason(u, TransportRules.TextOf(need));
            return;
        }
        if (WaitSetNow(u) || def?.Inputs == null || def.Inputs.Count == 0) return;
        foreach (var input in def.Inputs)
            if (input != null && !string.IsNullOrEmpty(input.Item) && StoredCount(wp, input.Item) > 0) return;
        SetWaitReason(u, ForestryRules.IsSapling(def.Inputs[0]?.Item) ? WaitReasons.Saplings : WaitReasons.Material);
    }
}
