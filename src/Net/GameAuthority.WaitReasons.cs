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
        if (reason != null) AnnounceReason(u, reason); // GameAuthority.OrderNotes.cs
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
        if (board != null && !board.AnyPriority && !(board.Squads && u.Squad > 0)) return WaitReasons.AllOff;
        if (JobOf(u).Hindrance is { } hindrance) return hindrance; // 0.49: there is work, but he cannot take it (GameAuthority.IdleWhy49.cs)
        if (u.Porter != 0) return TransportRules.TextPorterFree;
        if (board != null && board.HutsNoTree) return WaitReasons.NoTreeHut;
        return board == null ? WaitReasons.NoWork : board.IdleWhy ??= NothingOpen(board);
    }

    /// <summary>Why a team's board has nothing: work of a kind that is switched off, a full store, or really nothing (once per board).</summary>
    string NothingOpen(JobBoard board)
    {
        string full = null;
        foreach (var job in board.Jobs)
        {
            if (job.Blocked)
            {
                if (job.Item != null && job.Order is UnitOrder.Carry or UnitOrder.Haul && board.Priority[(int)job.Cat] > 0) full ??= OrderReasons.StoreFullOf(job.Item);
                continue;
            }
            if (board.Priority[(int)job.Cat] > 0 || job.MinPriority > 0 || job.Full(job.Slots)) continue;
            if (job.Order == UnitOrder.Carry && job.Source == 0 && job.StoreDrop == null) continue; // the item is missing anyway
            return OrderReasons.CategoryOff(job.Cat);
        }
        if (full != null) return full;
        foreach (var (cat, item) in new[] { (JobCategory.Wood, "item.wood"), (JobCategory.Stone, "item.stone") })
            if (board.Priority[(int)cat] > 0 && FreeOf(board.Team, item, fresh: false) <= 0) return OrderReasons.StoreFullOf(item);
        return WaitReasons.NoWork;
    }

    /// <summary>The reason an idle worker shows: his refused order, what the board said, or that he is about to look for work.</summary>
    string IdleReasonNow(Unit u)
    {
        if (u.Kind != UnitRules.Worker || u.BoatTrip == Ashore) return null;
        if (OrderWhyOf(u) is { } refused) return refused;
        var st = JobOf(u);
        if (st.IdleReason != null) return st.IdleReason;
        if (!IntelligenceRules.UsesBoard(WorkerLevel(u))) return WaitReasons.WaitsOrder;
        return JobTime - st.IdleFrom > 1.5 ? WaitReasons.Looking : null; // not in the short gap between two jobs
    }

    /// <summary>The reason of a resting worker: the store is full for its job or load, or the board had nothing.</summary>
    string RestReason(Unit u) => u.Order == UnitOrder.Idle && !(u.CarryCount > 0 && u.Carry != null) && !JobOf(u).Blocked ? WaitReasons.NoWork : WaitReasons.StoreFull;

    /// <summary>
    /// After the workplace tick (WorkStep): a worker standing idle at his workplace names a reason even when the tick gave
    /// none: no inputs, no room for the products, a growing field.
    /// </summary>
    void WorkWaitReason(Unit u, Building wp, BuildingDef def, JobState st)
    {
        var need = TransportRules.StateOf(wp, def, i => Village?.Count(u.Team, i) ?? 0, out _);
        if (need != TransportNeed.None && !st.HasMove && u.Activity == UnitActivity.Idle && (u.CarryCount == 0 || need == TransportNeed.OutputFull)) // somebody has to carry: that is what the player can do about it
        {
            st.IdleFrom = double.NaN;
            SetWaitReason(u, TransportRules.TextOf(need));
            return;
        }
        if (WaitSetNow(u) || st.HasMove || u.Activity != UnitActivity.Idle || u.CarryCount > 0)
        {
            st.IdleFrom = double.NaN;
            return;
        }
        if (def.Inputs is { Count: > 0 } && !def.Inputs.Exists(i => !string.IsNullOrEmpty(i?.Item) && StoredCount(wp, i.Item) > 0))
        {
            SetWaitReason(u, ForestryRules.IsSapling(def.Inputs[0]?.Item) ? WaitReasons.Saplings : WaitReasons.Material);
            return;
        }
        if (double.IsNaN(st.IdleFrom)) st.IdleFrom = JobTime;
        if (JobTime - st.IdleFrom < 1.5) return; // between two steps of his work
        SetWaitReason(u, OutputsFull(wp, def) ? WaitReasons.OutputFull
            : def.Id != FoodRules.Field ? WaitReasons.NothingNow
            : SeasonRules.CropGrowth(Season) <= 0 ? WaitReasons.Winter : WaitReasons.Growing);
    }

    /// <summary>Every storage slot of the building is used and something in it is a product.</summary>
    static bool OutputsFull(Building b, BuildingDef def)
    {
        int slots = UpgradeRules.StorageSlots(b, def), used = 0;
        bool output = false;
        foreach (var s in b.Storage ?? new())
        {
            if (s == null || s.Count <= 0 || string.IsNullOrEmpty(s.Item)) continue;
            used++;
            output |= !JobRules.IsInput(def, s.Item);
        }
        return output && slots > 0 && used >= slots;
    }
}
