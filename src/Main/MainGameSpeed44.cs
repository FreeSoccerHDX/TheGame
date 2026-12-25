using System;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.44 (agent G) game speed (rules in src/Game/GameSpeed44.cs). The world option "Spieltempo" (WorldConfig.GameSpeed)
// lets a single player or a host alone pause the world or run it at 2× or 3×: a frame runs that many times the
// simulation ticks (MainSimClock.SimSteps with the scaled delta; the catch-up limit grows with it). Engine.TimeScale
// stays 1: the camera, the UI, the network and the audio keep real time, only the world simulation (units, buildings,
// the world clock) is faster; the unit views extrapolate in game time (UnitView.SimRate). 0.45: the hero follows the
// speed too (PlayerCharacter.SimRate: his frame time is scaled, paused he stands still). As soon as another
// player is connected to the host the speed falls back to 1× (and stays there). A new world starts at 1×. Nothing goes
// over the network (only a world without guests ever runs faster).
public partial class Main
{
    int _speedWanted = 1;
    int _speedBeforePause = 1;
    int _speedNow = 1;
    object _speedFor;
    GameSpeedBar _speedBar;

    /// <summary>The speed the world runs at now (0 = paused; tests).</summary>
    public int GameSpeedNow => _speedNow;

    /// <summary>This game runs the world it shows (single player or host).</summary>
    bool SpeedRunsWorld => _authority != null && _net != NetMode.Client;

    /// <summary>Other players connected to this host.</summary>
    int SpeedOthers => _net == NetMode.Host && _server != null ? Math.Max(0, _server.Players.Count - 1) : 0;

    bool SpeedOption => _save?.Config?.GameSpeed == true;

    /// <summary>The speed may be changed now (option on, alone).</summary>
    public bool GameSpeedMayChange => GameSpeedRules.MayChange(SpeedOption, SpeedRunsWorld, SpeedOthers);

    /// <summary>Main loop (Playing/Paused): the speed of this frame; forces 1× when a guest is connected.</summary>
    int TickSpeed44()
    {
        SpeedWorld44();
        int others = SpeedOthers;
        if (_forward.Active && !GameSpeedMayChange) StopForward(others > 0 ? GameSpeedRules.TextForced : GameSpeedRules.TextOff); // 0.51
        if (others > 0 && _speedWanted != 1)
        {
            _speedWanted = _speedBeforePause = 1;
            GD.Print("[speed] 1x: another player is connected");
            _hud?.Feed.Message(GameSpeedRules.TextForced, false);
        }
        _speedNow = GameSpeedRules.Effective(_speedWanted, SpeedOption, SpeedRunsWorld, others);
        if (_forward.Active) _speedNow = _forward.Speed; // 0.51
        if (AwayPaused49) _speedNow = 0; // 0.49: another program has the focus
        UnitView.SimRate = ViewRate49; // 0.49: also still in the pause menu
        if (_world?.Player != null) _world.Player.SimRate = (float)Math.Min(ViewRate49, GameSpeedRules.Max); // 0.45: the hero follows the game speed (0.51: not beyond 3×)
        if (_hud != null)
        {
            _speedBar ??= BindSpeedBar44();
            _speedBar.Show(_speedNow, GameSpeedMayChange, SpeedOption && SpeedRunsWorld && !_overlay.IsOpen);
            _speedBar.ShowForward(_forward.Active, _forward.Active || FastForward.Offered(_authority?.Clock)); // 0.51
        }
        return _speedNow;
    }

    /// <summary>Another world: 1× again.</summary>
    void SpeedWorld44()
    {
        if (ReferenceEquals(_speedFor, _save)) return;
        _speedFor = _save;
        StopForward(null); // 0.51
        _speedWanted = _speedBeforePause = 1;
    }

    GameSpeedBar BindSpeedBar44()
    {
        var bar = GameSpeedBar.Ensure(_hud);
        bar.Playing = () => _state == State.Playing && _session != null && !_overlay.IsOpen;
        bar.Chosen += speed => SetGameSpeed(speed);
        bar.Forward += () => ToggleFastForward(); // 0.51
        bar.Stepped += dir =>
        {
            if (dir == 0) SetGameSpeed(_speedWanted == 0 ? Math.Max(1, _speedBeforePause) : 0);
            else SetGameSpeed(GameSpeedRules.Next(_speedWanted, dir));
        };
        return bar;
    }

    /// <summary>Chooses a speed (0 = pause .. 3×); false (with a notice) where it may not change.</summary>
    public bool SetGameSpeed(int speed)
    {
        speed = GameSpeedRules.Clamp(speed);
        SpeedWorld44();
        if (!GameSpeedMayChange)
        {
            if (speed != 1) _hud?.Feed.Message(!SpeedOption ? GameSpeedRules.TextOff : GameSpeedRules.TextOnlyAlone, true);
            return speed == 1;
        }
        if (_forward.Active) StopForward(FastForward.TextCancelled); // 0.51: a speed chosen by hand
        if (speed == _speedWanted) return true;
        if (_speedWanted > 0) _speedBeforePause = _speedWanted;
        _speedWanted = speed;
        GD.Print($"[speed] {GameSpeedRules.Label(speed)}");
        return true;
    }
}
