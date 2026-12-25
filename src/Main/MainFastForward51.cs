using System;
using System.Diagnostics;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.51 "Bis zum Morgen vorspulen" (rules: src/Game/FastForward51.cs; button in GameSpeedBar44.cs, shown at night). It is a
// game speed above 3×, so the same rule holds: only who runs his world alone, only with the world option "Spieltempo".
// Main runs whole authority ticks (RunTicks) until the time of the frame is used up. It ends by itself at 5 o'clock (the
// speed from before goes on) and at once, in the middle of a frame, on danger: an announced or arriving raid, a hit on an
// own building, unit or the hero, a warning of WarningRules.IsDanger, hungry workers, a hero losing health (then 1×).
// The button again, any choice of a speed, a guest or another world end it too.
public partial class Main
{
    readonly FastForward _forward = new();
    IGameActions _forwardActions;
    GameAuthority _forwardOn;

    /// <summary>Fast-forward to the morning runs (tests).</summary>
    public bool FastForwarding => _forward.Active;

    /// <summary>The button: starts or cancels.</summary>
    public bool ToggleFastForward()
    {
        if (_forward.Active)
        {
            StopForward(FastForward.TextCancelled);
            return true;
        }
        SpeedWorld44();
        string no = !GameSpeedMayChange ? !SpeedOption ? GameSpeedRules.TextOff : GameSpeedRules.TextOnlyAlone
            : !FastForward.Offered(_authority.Clock) ? FastForward.TextOnlyNight
            : ForwardDanger ? FastForward.TextNotNow : null;
        if (no != null)
        {
            _hud?.Feed.Message(no, true);
            return false;
        }
        if (!_forward.Start(_authority.Clock, HeroHealth51)) return false;
        if (_speedWanted == 0) _speedWanted = Math.Max(1, _speedBeforePause);
        _forwardActions = _session?.Actions;
        if (_forwardActions != null) _forwardActions.EventReceived += OnForwardEvent;
        _forwardOn = _authority;
        _forwardOn.TeamHit += OnForwardHit;
        GD.Print("[speed] fast-forward to the morning");
        _hud?.Feed.Message(FastForward.TextStart, false);
        return true;
    }

    float HeroHealth51 => _session?.Vitals?.Health ?? 0f;

    /// <summary>A raid is announced or the workers shelter from the alarm.</summary>
    bool ForwardDanger => _warnRaid != null || AlarmOn49;

    /// <summary>Ends it with a notice; <paramref name="danger"/>: the world goes on at 1×, else at the speed from before.</summary>
    void StopForward(string text, bool danger = false)
    {
        if (!_forward.Active) return;
        _forward.Stop();
        if (_forwardActions != null) _forwardActions.EventReceived -= OnForwardEvent;
        _forwardActions = null;
        if (_forwardOn != null) _forwardOn.TeamHit -= OnForwardHit;
        _forwardOn = null;
        if (danger) _speedWanted = _speedBeforePause = 1;
        GD.Print($"[speed] fast-forward ends: {text ?? "another speed"}");
        if (text != null) _hud?.Feed.Message(text, danger);
    }

    void OnForwardEvent(GameEvent e)
    {
        if (e is RaidWarningEvent { Leaving: false } r && (r.Seconds > 0 || r.Total > 0)) StopForward(FastForward.TextDanger, true);
    }

    /// <summary>Somebody or something of the village was hit, also far from the camera.</summary>
    void OnForwardHit(int team)
    {
        if (team == VillageRules.LocalTeam) StopForward(FastForward.TextDanger, true);
    }

    /// <summary>AddWarning: a line of the warning column.</summary>
    void ForwardWarning(string kind)
    {
        if (_forward.Active && FastForward.StopText(kind) is { } text) StopForward(text, true);
    }

    /// <summary>Main loop: the ticks of this frame; returns how many ran.</summary>
    int RunTicks(int ticks, double delta)
    {
        bool forward = _forward.Active;
        long t0 = Stopwatch.GetTimestamp();
        int ran = 0;
        while (ran < ticks)
        {
            if (_save != null)
            {
                _unsavedPlay += SimStep;
                if (_session != null) _session.Changes.Now = _save.Meta.PlayTimeSeconds + _unsavedPlay;
            }
            _authority.Tick(SimStep);
            ran++;
            if (!forward) continue;
            if (!_forward.Active) break; // danger: the rest of the frame does not run
            if (_forward.Over(_authority.Clock)) StopForward(FastForward.TextMorning);
            else if (_forward.HeroHurt(HeroHealth51)) StopForward(FastForward.TextHero, true);
            if (!_forward.Active || FastForward.FrameFull(ran, Stopwatch.GetElapsedTime(t0).TotalMilliseconds, delta, SimStep, MaxSimCatchUp)) break;
        }
        if (_forward.Active) _forward.Note(ran, Stopwatch.GetElapsedTime(t0).TotalMilliseconds, delta, SimStep);
        return ran;
    }
}
