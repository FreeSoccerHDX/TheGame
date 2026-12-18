using System;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.33 corner minimap and the waypoint list in the game flow (rules: src/Game/MinimapRules.cs).
// The minimap (Minimap.cs) reads only what this game knows: the session's buildings and units (a client: its interest
// areas), the other players it has states of, and the player's waypoint view (filled by the server by the sharing rule).
// The waypoint list (WaypointListWindow.cs) opens with L, from the map and with "/wegpunkt"; "Ziel" sets a local compass
// target (not shared, not saved: a view choice of this player). The switch "Wegpunkte" is kept in the settings
// (ShowMapWaypoints) and follows the options menu.
public partial class Main
{
    long _wpTarget;
    bool _minimapHooked;

    /// <summary>The compass target (0 = none; local to this game).</summary>
    public long WaypointTarget => _wpTarget;

    /// <summary>A game started (BindGameWindows, after BindWaypoints): minimap, list, compass target, saved switch.</summary>
    void BindMinimap()
    {
        var map = MapWindow.Find(_hud);
        var mm = Minimap.Ensure(_hud, _world, _session, map);
        if (_hud.CompassView != null && mm.GetIndex() != _hud.CompassView.GetIndex() + 1)
            _hud.MoveChild(mm, _hud.CompassView.GetIndex() + 1); // below every window in the draw order
        mm.Playing = () => _state == State.Playing && _session != null && !_overlay.IsOpen;
        mm.Underground = () => HeroUnderground; // 0.31 rule: no map underground
        mm.Waypoints = () => _wpView;
        mm.WaypointsOn = () => MapWindow.IsLayerOn(WaypointLayer);
        mm.Target = () => _wpTarget;

        var list = WaypointListWindow.Ensure(_hud, _session, _wpView);
        list.CanEdit = CanEditWaypoint;
        list.HeroPosition = () => _world?.Player is { } p ? (p.WorldX, p.WorldZ) : null;
        list.Target = () => _wpTarget;
        list.SetTarget = SetWaypointTarget;
        list.OpenWaypoint = id =>
        {
            var w = WaypointWindow.Find(_hud);
            if (w == null) return;
            _hud.MoveChild(w, _hud.GetChildCount() - 1); // above the list
            w.OpenFor(id);
        };
        list.CanToggle = () => _state == State.Playing && _session != null && !_overlay.IsOpen;

        if (!_minimapHooked)
        {
            _minimapHooked = true;
            mm.Clicked += (x, z) =>
            {
                var m = MapWindow.Find(_hud);
                if (m == null) return;
                m.Open();
                if (m.IsOpen) m.View.CenterOn(x, z);
            };
            mm.Toggled += on => _hud.Feed.Message(on ? "Minikarte an" : KeyText.Resolve("Minikarte aus – Taste {key:toggle_minimap} blendet sie wieder ein"), false);
            if (map != null) map.ListRequested += () => WaypointListWindow.Find(_hud)?.Open();
            MapWindow.LayerChanged += OnMapLayerChanged;
            GameSettings.Changed += OnMinimapSettingsChanged;
        }
        _wpTarget = 0;
        map?.SetLayer(WaypointLayer, GameSettings.Current.ShowMapWaypoints); // 0.33: the saved switch
        if (_hud.CompassView != null) _hud.CompassView.Target = CompassTarget;
        var labels = _world?.GetNodeOrNull<World.WaypointLabels>("WaypointLabels");
        if (labels != null)
            labels.Refreshed = () =>
            {
                _hud?.CompassView?.QueueRedraw();
                CheckWaypointTarget();
            };
        if (_chat != null) _chat.LocalCommand = ChatLocalCommand;
    }

    void OnMapLayerChanged(string id, bool on)
    {
        if (id != WaypointLayer || GameSettings.Current.ShowMapWaypoints == on) return;
        GameSettings.Current.ShowMapWaypoints = on;
        GameSettings.Current.Save();
    }

    void OnMinimapSettingsChanged()
    {
        if (_hud == null) return;
        var map = MapWindow.Find(_hud);
        if (map != null && MapWindow.IsLayerOn(WaypointLayer) != GameSettings.Current.ShowMapWaypoints)
            map.SetLayer(WaypointLayer, GameSettings.Current.ShowMapWaypoints);
        Minimap.Find(_hud)?.SyncSettings();
    }

    /// <summary>Sets (id &gt; 0) or clears (0) the compass target, with a line in the feed.</summary>
    public void SetWaypointTarget(long id)
    {
        var w = id > 0 ? _wpView.Get(id) : null;
        long before = _wpTarget;
        _wpTarget = w?.Id ?? 0;
        if (_wpTarget != 0) _hud.Feed.Message($"Ziel: {w.Name} – Kompass und Minikarte zeigen dorthin", false);
        else if (before != 0) _hud.Feed.Message("Ziel aufgehoben", false);
        if (_wpTarget != 0 && !MapWindow.IsLayerOn(WaypointLayer)) MapWindow.Find(_hud)?.SetLayer(WaypointLayer, true);
        _hud.CompassView?.QueueRedraw();
        Minimap.Find(_hud)?.RedrawNow();
        GD.Print($"[waypoints] target {(w == null ? "cleared" : $"#{w.Id} '{w.Name}'")}");
    }

    /// <summary>About four times a second: the target is cleared when reached or when it is gone (removed, no longer shared).</summary>
    void CheckWaypointTarget()
    {
        if (_wpTarget == 0) return;
        if (!WaypointListRules.TargetValid(_wpTarget, _wpView.Get))
        {
            _wpTarget = 0;
            _hud.Feed.Message("Das Ziel gibt es nicht mehr", true);
            GD.Print("[waypoints] target gone");
            return;
        }
        var w = _wpView.Get(_wpTarget);
        var p = _world?.Player;
        if (p == null) return;
        double dx = w.X - p.WorldX, dz = w.Z - p.WorldZ;
        if (dx * dx + dz * dz > WaypointListRules.ArrivedWithin * WaypointListRules.ArrivedWithin) return;
        _wpTarget = 0;
        _hud.Feed.Message($"Ziel erreicht: {w.Name}", false);
        AudioManager.Play(Sfx.UiClick);
        GD.Print($"[waypoints] target reached #{w.Id} '{w.Name}'");
    }

    (double Dx, double Dz, Color Color)? CompassTarget()
    {
        if (_wpTarget == 0 || !MapWindow.IsLayerOn(WaypointLayer) || HeroUnderground) return null; // 0.34: the compass stays in caves, without the target
        var w = _wpView.Get(_wpTarget);
        var p = _world?.Player;
        if (w == null || p == null) return null;
        return (w.X - p.WorldX, w.Z - p.WorldZ, WaypointIcons.ColorOf(w.Color));
    }

    /// <summary>"/wegpunkt" (or /wp, /waypoint) alone or with "fenster" opens the list here; everything else goes to the server.</summary>
    bool ChatLocalCommand(string text)
    {
        var parts = (text ?? "").Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts[0] is not ("/wegpunkt" or "/wp" or "/waypoint")) return false;
        if (parts.Length > 1 && parts[1] is not ("fenster" or "window")) return false;
        var list = WaypointListWindow.Find(_hud);
        if (list == null || _state != State.Playing) return false;
        list.Open();
        return true;
    }
}
