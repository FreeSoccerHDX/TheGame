using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.43 worker and carrier fixes (package E):
// - One block list per worker for every kind of job: "Hinauswerfen" (towers, buildings), and "no way there" for
//   workplaces, construction sites, piles and carry jobs. The board does not give a worker a job whose target
//   he could not reach for JobRules.UnreachableCooldown seconds (before, only workplaces had it: an unreachable
//   pile was handed out again every 0.5 s and ate the path searches of the tick). Several targets per worker,
//   each with its own end, at most MaxBlocks.
// - A carrier fetches material from the store the board scored: the drop-off nearest to the building that needs it.
public sealed partial class GameAuthority
{
    /// <summary>Most blocked targets remembered per worker (the oldest goes first).</summary>
    public const int MaxBlocks = 8;

    /// <summary>Unit → targets it may not take a job at until JobTime "Until" (building ids; piles as PileTarget).</summary>
    readonly Dictionary<long, List<(long Target, double Until, bool NoWay)>> _kickCooldown = new();

    /// <summary>Block key of a pile (piles have their own ids, so they are stored negative).</summary>
    static long PileTarget(long pileId) => -pileId;

    /// <summary>The unit may not take a job at <paramref name="target"/> until <paramref name="until"/> (JobTime); noWay: because he found no way there (0.49, his reason).</summary>
    void BlockTarget(long unitId, long target, double until, bool noWay = false)
    {
        if (_kickCooldown.Count > 1024) SweepBlocks();
        if (!_kickCooldown.TryGetValue(unitId, out var list)) _kickCooldown[unitId] = list = new List<(long, double, bool)>(2);
        double now = JobTime;
        list.RemoveAll(k => k.Until <= now || k.Target == target);
        if (list.Count >= MaxBlocks)
        {
            int oldest = 0;
            for (int i = 1; i < list.Count; i++)
                if (list[i].Until < list[oldest].Until) oldest = i;
            list.RemoveAt(oldest);
        }
        list.Add((target, until, noWay));
    }

    /// <summary>No way to the target of an automatic job: the board leaves this (worker, target) alone for a while.</summary>
    void NoWayTo(Unit u, long target)
    {
        if (u == null || target == 0) return;
        BlockTarget(u.Id, target, JobTime + JobRules.UnreachableCooldown, noWay: true);
        NoWayBlocked?.Invoke(u, target);
    }

    /// <summary>A worker found no way to a job's target and is blocked from it (unit, target; piles negative; tests).</summary>
    public event Action<Unit, long> NoWayBlocked;

    void SweepBlocks()
    {
        var empty = new List<long>();
        foreach (var (id, list) in _kickCooldown)
        {
            list.RemoveAll(k => k.Until <= JobTime);
            if (list.Count == 0) empty.Add(id);
        }
        foreach (long id in empty) _kickCooldown.Remove(id);
    }

    /// <summary>JobTime until which the unit is blocked from the target (−∞ = not).</summary>
    double BlockedUntil(long unitId, long target)
    {
        if (_kickCooldown.Count == 0 || !_kickCooldown.TryGetValue(unitId, out var list)) return double.NegativeInfinity;
        double until = double.NegativeInfinity;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (list[i].Until <= JobTime) list.RemoveAt(i);
            else if (list[i].Target == target) until = list[i].Until;
        }
        if (list.Count == 0) _kickCooldown.Remove(unitId);
        return until;
    }

    /// <summary>0.49: the worker found no way to one of his blocked targets (not: taken out of there).</summary>
    bool FoundNoWay(Unit u) => _kickCooldown.TryGetValue(u.Id, out var list) && list.Exists(k => k.NoWay && k.Until > JobTime);

    /// <summary>0.33: the unit was kicked from (or found no way to) this target a moment ago and may not take a job there yet.</summary>
    bool KickedFrom(long unitId, long target) => _kickCooldown.Count > 0 && BlockedUntil(unitId, target) > JobTime;

    /// <summary>0.33: seconds until the unit may work at the building again (0 = free; tests, UI).</summary>
    public double KickCooldownLeft(long unitId, long buildingId) => Math.Max(0, BlockedUntil(unitId, buildingId) - JobTime);

    /// <summary>0.43: seconds until the board gives the unit the pile again after it found no way there (tests).</summary>
    public double PileBlockLeft(long unitId, long pileId) => KickCooldownLeft(unitId, PileTarget(pileId));

    /// <summary>The worker may not take this open job (no way there a moment ago, or kicked out).</summary>
    bool JobBlockedFor(Unit u, OpenJob job)
    {
        if (_kickCooldown.Count == 0) return false;
        switch (job.Order)
        {
            case UnitOrder.Haul: return KickedFrom(u.Id, PileTarget(job.Target));
            case UnitOrder.Carry:
                return (job.Source != 0 && KickedFrom(u.Id, job.Source)) || (job.Target != 0 && KickedFrom(u.Id, job.Target));
            default: return KickedFrom(u.Id, job.Target);
        }
    }

    /// <summary>
    /// The store a carrier fetches <paramref name="dst"/>'s material from: the drop-off nearest to that building, as the board
    /// scored it (Prepare: OpenJob.StoreDrop), skipping stores the worker found no way to. Without a building the one nearest to him.
    /// </summary>
    Building StoreFor(Unit u, Building dst)
    {
        if (dst == null) return NearestBuilding(u, b => DropOffCheck(b) && !KickedFrom(u.Id, b.Id), double.MaxValue);
        var f = dst.GetFootprint();
        int team = VillageRules.TeamOf(dst);
        Building best = null;
        double bestD = double.MaxValue;
        foreach (var b in Buildings.All)
        {
            if (VillageRules.TeamOf(b) != team || !DropOffCheck(b) || KickedFrom(u.Id, b.Id)) continue;
            double d = b.GetFootprint().DistanceTo(f.CenterX, f.CenterZ);
            if (d < bestD)
            {
                bestD = d;
                best = b;
            }
        }
        return best;
    }
}
