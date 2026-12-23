using System;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.49 honest reasons of idle workers: there is open work the board would give him, but this worker cannot take it. The
// search for a job (TryAssign) counts what stood in the way; the most frequent hindrance is his reason instead of "Keine
// Arbeit" (IdleReason). "Goods only, and enough carriers" is named last: any other hindrance tells the player more.
public sealed partial class GameAuthority
{
    enum Hindrance { NoWay, Danger, TooFar, Detour, Carriers }

    readonly int[] _hindered = new int[5];
    double _hinderedNear;
    bool _hinderedSite, _noWaySite;

    void ClearHindrances()
    {
        Array.Clear(_hindered);
        _hinderedNear = double.MaxValue;
        _hinderedSite = _noWaySite = false;
    }

    /// <summary>The worker cannot take this open job; <paramref name="d"/> = how far away it is (too far, detour).</summary>
    void Hindered(Hindrance why, OpenJob job, double d = 0)
    {
        _hindered[(int)why]++;
        if (why is Hindrance.TooFar or Hindrance.Detour && d < _hinderedNear) (_hinderedNear, _hinderedSite) = (d, job.Order == UnitOrder.Build);
        if (why == Hindrance.NoWay && job.Order == UnitOrder.Build) _noWaySite = true;
    }

    /// <summary>What kept the worker from the open work (null = there was none for him).</summary>
    string HindranceText()
    {
        int best = -1;
        for (int i = 0; i < (int)Hindrance.Carriers; i++)
            if (_hindered[i] > 0 && (best < 0 || _hindered[i] > _hindered[best])) best = i;
        return best switch
        {
            (int)Hindrance.NoWay => _noWaySite ? WaitReasons.NoWayToSite : WaitReasons.NoWayToWork,
            (int)Hindrance.Danger => WaitReasons.DangerThere,
            (int)Hindrance.TooFar => WaitReasons.TooFar(_hinderedSite, _hinderedNear),
            (int)Hindrance.Detour => WaitReasons.LongWay(_hinderedSite, _hinderedNear),
            _ => _hindered[(int)Hindrance.Carriers] > 0 ? WaitReasons.EnoughCarriers : null,
        };
    }
}
