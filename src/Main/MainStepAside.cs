using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks;

// 0.40: a wall, fence or stairs line is drawn over the spot the hero stands on: he walks beside it first, then the line is
// placed (before, the authority left out the segments under him: a gap in the wall). Single buildings take the way of a
// deferred placement (MainConstruction.cs). Any other order (WASD, a click) goes first; the line then waits until he is
// off it, at most StepAsideSeconds.
public partial class Main
{
    const double StepAsideSeconds = 5;
    /// <summary>0.42: once clear, the line waits this long more, so the server has his newer position (moves go unreliable,
    /// the line reliable on another channel; under load the line came first and its segment under him was left out).</summary>
    const double StepAsideGrace = 0.25;

    List<Footprint> _asideSites;
    Action _asideThen;
    double _asideUntil, _asideClearAt = -1;

    /// <summary>Lines that waited until the hero had walked off them (tests).</summary>
    public int SteppedAside { get; private set; }

    bool HeroStepsAside(List<Footprint> sites, Action then)
    {
        var p = _world?.Player;
        if (p == null || _state != State.Playing || p.SpotBeside(sites) is not { } spot) return false;
        FinishStepAside(); // an earlier line that still waits
        CancelAutoBuild();
        StopHeroBuild();
        p.StopGathering();
        p.StopPickup();
        p.StopUsing();
        p.EndHeroWork();
        _asideSites = sites;
        _asideThen = then;
        _asideUntil = TestClock + StepAsideSeconds;
        _asideClearAt = -1;
        p.WalkTo(spot.X, spot.Z);
        SteppedAside++;
        return true;
    }

    void FinishStepAside()
    {
        var then = _asideThen;
        _asideThen = null;
        _asideSites = null;
        if (_state == State.Playing) then?.Invoke();
    }

    void TickStepAside()
    {
        if (_asideThen == null) return;
        var p = _world?.Player;
        double d = p == null ? double.MaxValue : _asideSites.Min(f => f.DistanceTo(p.WorldX, p.WorldZ));
        if (d < StandRules.Clear) _asideClearAt = -1;
        else if (_asideClearAt < 0) _asideClearAt = TestClock;
        if (_asideClearAt >= 0 && TestClock >= _asideClearAt + StepAsideGrace || TestClock > _asideUntil) FinishStepAside();
    }
}
