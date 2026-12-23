using System;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.49 combat in the game flow: the raid banner's button, jump and sounds, the alarm key, the marker of the goods a
// defeated hero left behind (map layer and in the world), a short tone for attacks on the village and what counts as a
// fight for the danger music.
public partial class Main
{
    IGameActions _combat49;
    HeroPileMarker _pileMarker;
    double _warnToneAt = double.NegativeInfinity;
    const double WarnToneSeconds = 12, FightNear = 90;

    /// <summary>Warning tones played (tests).</summary>
    public int WarnTones { get; private set; }
    /// <summary>The marker of the own lost goods, or null (tests).</summary>
    public HeroPileMarker PileMarker => _pileMarker != null && IsInstanceValid(_pileMarker) ? _pileMarker : null;

    /// <summary>World seconds per second for the views: 0 while the game stands still (pause menu alone, speed 0).</summary>
    double ViewRate49 => _state == State.Paused && _net == NetMode.Offline ? 0 : _speedNow;

    /// <summary>A game started (BindFactions).</summary>
    void BindCombat49()
    {
        if (_combat49 != null) _combat49.EventReceived -= OnCombatEvent49;
        _combat49 = null;
        ShowPileMarker49(null);
        _warnToneAt = double.NegativeInfinity;
        if (_session == null || _world == null) return;
        var raid = RaidHud.Ensure(_hud, _session.Actions);
        raid.Rate = () => ViewRate49;
        raid.AlarmOn = () => AlarmOn49;
        raid.ToggleAlarm = ToggleAlarm49;
        raid.Jump = (x, z) => JumpToWarning(new WarningEntry { X = x, Z = z });
        raid.Raised = announced => AudioManager.Play(announced ? Sfx.RaidHorn : Sfx.AlarmBell);
        if (_world.Player != null) _world.Player.DefendAllowed = !AutomatedRun;
        MapLayers.Register(new MapLayer("heropile", HeroPileMarker.Title, true, 28, DrawHeroPile49, "Was dein Held bei einer Niederlage verloren hat"));
        _combat49 = _session.Actions;
        if (_combat49 != null) _combat49.EventReceived += OnCombatEvent49;
    }

    /// <summary>The own workers shelter at the town centre because of the alarm.</summary>
    bool AlarmOn49 => _session?.Units.All.Any(u => u.Team == VillageRules.LocalTeam && u.Order == UnitOrder.Flee && u.Want == "alarm") == true;

    /// <summary>Alarm or all-clear for the own village (key, banner).</summary>
    void ToggleAlarm49()
    {
        if (_session?.Actions == null) return;
        _session.Actions.Send(new AlarmCommand(!AlarmOn49));
        AudioManager.Play(Sfx.AlarmBell);
    }

    void OnCombatEvent49(GameEvent e)
    {
        if (_session == null || _world == null) return;
        int team = VillageRules.LocalTeam;
        switch (e)
        {
            case HeroPileEvent p:
                ShowPileMarker49(p);
                break;
            case HeroDodgeEvent { Avoided: false } d when d.NetId != _combat49?.LocalNetId:
                _world.Remotes?.Get(d.NetId)?.Roll(d.Dx, d.Dz);
                break;
            case RaidWarningEvent { Seconds: <= 0, Total: > 0, Leaving: false } r when NearOwn49(r.X, r.Z):
                AudioManager.Instance?.NoteFight();
                break;
            case BuildingHitEvent h when _session.Buildings.Get(h.Building) is { } b && b.Team == team:
                AudioManager.Instance?.NoteFight();
                break;
            case CombatHitEvent c when c.TargetNet == _combat49?.LocalNetId || c.Target != 0 && _session.Units.Get(c.Target) is { } u && u.Team == team:
                AudioManager.Instance?.NoteFight();
                break;
            case BossSlamEvent s when _world.Player is { } p && Math.Abs(p.WorldX - s.X) + Math.Abs(p.WorldZ - s.Z) < 60:
                AudioManager.Instance?.NoteFight();
                break;
        }
    }

    /// <summary>Attackers that reached the village (or the place the camera shows).</summary>
    bool NearOwn49(double x, double z)
    {
        double fx = _world.FocusWorldX - x, fz = _world.FocusWorldZ - z;
        if (fx * fx + fz * fz < 50 * 50) return true;
        foreach (var b in _session.Buildings.All)
            if (b.Team == VillageRules.LocalTeam && Math.Abs(b.X - x) < FightNear && Math.Abs(b.Z - z) < FightNear) return true;
        return false;
    }

    /// <summary>A warning about the village itself (attacked, destroyed, somebody fell): a short tone, not for every blow.</summary>
    void WarnTone49()
    {
        if (TestClock - _warnToneAt < WarnToneSeconds && TestClock >= _warnToneAt) return;
        _warnToneAt = TestClock;
        WarnTones++;
        AudioManager.Play(Sfx.WarnTone);
    }

    void ShowPileMarker49(HeroPileEvent p)
    {
        if (p is { Lies: true } && PileMarker is { } m)
        {
            m.MoveTo(p.X, p.Z);
            return;
        }
        PileMarker?.QueueFree();
        _pileMarker = null;
        if (p is { Lies: true }) _world.AddChild(_pileMarker = HeroPileMarker.For(_world, p.X, p.Z));
    }

    void DrawHeroPile49(MapDrawContext c)
    {
        if (PileMarker is not { } m) return;
        var q = c.ToScreen(m.X, m.Z);
        if (!c.OnCanvas(q, 20f)) return;
        float k = c.Compact ? 4.5f : 7f;
        var gold = new Color(1f, 0.82f, 0.35f);
        c.Canvas.DrawCircle(q, k + 2.5f, new Color(0f, 0f, 0f, 0.8f));
        c.Canvas.DrawColoredPolygon(new[] { q + new Vector2(0, -k), q + new Vector2(k, 0), q + new Vector2(0, k), q + new Vector2(-k, 0) }, gold);
        if (!c.Compact && ThemeDB.FallbackFont is { } font)
            c.Canvas.DrawString(font, q + new Vector2(k + 5f, 5f), L.T(HeroPileMarker.Title), HorizontalAlignment.Left, -1, 13, gold);
    }
}
