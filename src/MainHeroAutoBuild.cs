using System;
using System.Linq;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;

namespace ModularSandbox;

// 0.36 hero auto-build (agent F; playtest "Sachen in unmittelbarer Nähe des Spielers, die gebaut werden könnten, sollte er
// automatisch anfangen zu bauen, wenn er keine Aufgabe hat"): when the hero has stood still without any task and
// without any input for HeroIdleSeconds, he walks to the nearest unfinished construction site of his team within
// HeroAutoBuildRange and hammers on it (the normal hero build: HeroBuildCommand per strike, checked by the authority).
// Any own input (WASD, a click, a key) ends it the usual way (PlayerGathering.UpdateUseJob / PlayerBuilding) and starts
// the idle wait again. Settings → Spiel → "Held baut von selbst" (GameSettings.HeroAutoBuild, default on).
public partial class Main
{
    /// <summary>Seconds without task and input before the hero starts building by himself.</summary>
    public const double HeroIdleSeconds = 3.0;
    /// <summary>Largest distance (m, to the footprint) of a site the idle hero builds by himself.</summary>
    public const double HeroAutoBuildRange = 8.0;

    double _heroIdle;
    double _heroIdleX, _heroIdleZ;

    /// <summary>Sites the idle hero started building by himself (tests, logs).</summary>
    public int HeroAutoBuilds { get; private set; }
    /// <summary>Test hook: replaces "no input" (null = Input.IsAnythingPressed).</summary>
    public Func<bool> HeroInputOverride { get; set; }
    /// <summary>
    /// Automated runs (--shots tour, --mp-test) script the hero themselves: auto-build stays off there unless a test
    /// step switches it on (tour step "workerai36").
    /// </summary>
    bool _heroAutoBuildTest;
    bool? _automatedRun;
    bool AutomatedRun => _automatedRun ??= OS.GetCmdlineUserArgs().Any(a => a.StartsWith("--mp-test") || a.StartsWith("--shots"));

    void TickHeroAutoBuild(double delta)
    {
        var p = _world?.Player;
        if (p == null || _session == null || _state != State.Playing || !GameSettings.Current.HeroAutoBuild
            || (AutomatedRun && !_heroAutoBuildTest))
        {
            _heroIdle = 0;
            return;
        }
        bool input = HeroInputOverride?.Invoke() ?? Input.IsAnythingPressed();
        bool busy = input || !p.InputEnabled || p.Swimming || p.HasTarget || p.IsGathering || p.PickupTarget != null || p.IsDrinking || p.IsHeroWorking
                    || p.IsBuilding || p.IsAttacking || p.UseTarget != null || _heroSite != 0 || _autoQueue.Count > 0 || _autoWalking != 0
                    || _hud.Build.IsOpen || Math.Abs(p.WorldX - _heroIdleX) + Math.Abs(p.WorldZ - _heroIdleZ) > 0.05;
        _heroIdleX = p.WorldX;
        _heroIdleZ = p.WorldZ;
        if (busy)
        {
            _heroIdle = 0;
            return;
        }
        _heroIdle += delta;
        if (_heroIdle < HeroIdleSeconds) return;
        _heroIdle = 0;
        Building best = null;
        double bestD = HeroAutoBuildRange;
        foreach (var b in _session.Buildings.All)
        {
            if (b.Construction == null || VillageRules.TeamOf(b) != VillageRules.LocalTeam) continue;
            double d = b.GetFootprint().DistanceTo(p.WorldX, p.WorldZ);
            if (d <= bestD)
            {
                bestD = d;
                best = b;
            }
        }
        if (best == null || !p.StartUsing(best)) return;
        HeroAutoBuilds++;
        GD.Print(System.FormattableString.Invariant($"[hero] idle: builds site #{best.Id} ({best.Def}) {bestD:0.0} m away by himself"));
    }
}
