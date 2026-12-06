using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

// 0.32 map waypoints in the game flow (rules: src/Game/Waypoints.cs, authority: GameAuthority.Waypoints.cs).
// Authority side: the session's store (entities/waypoints.json) becomes the authority's. Every game (single player,
// host, guest) keeps its own view: only the waypoints the server sent to this player (WaypointsEvent), so the host's
// own view never shows other players' private waypoints either. The view feeds the map layer "Wegpunkte" (symbol +
// name; Umschalt + Klick sets one, a click on one opens it), the compass (dots towards the nearest ones), the faint
// names in the world and the window "Wegpunkt" (also opened by using a built marker post).
public partial class Main
{
    public const string WaypointLayer = "waypoints";
    /// <summary>Compass: waypoints within this distance get a dot on the rim (the nearest 8).</summary>
    const double WaypointCompassRange = 1500;

    WaypointStore _wpView = new();
    IGameActions _wpActions;
    bool _wpLayerRegistered;

    /// <summary>Waypoints this player may see (the server's WaypointsEvents).</summary>
    public WaypointStore WaypointView => _wpView;

    /// <summary>Authority side (single player, host, dedicated server; from InitVillage).</summary>
    void InitWaypoints(GameAuthority authority, WorldSession session)
    {
        session.Waypoints ??= new WaypointStore();
        authority.Waypoints = session.Waypoints;
        authority.WaypointsChanged -= OnWaypointsLog;
        authority.WaypointsChanged += OnWaypointsLog;
        GD.Print($"[waypoints] {session.Waypoints.Count} waypoints{(session.Waypoints.FromFile ? "" : " (no waypoints.json)")}");
    }

    static void OnWaypointsLog(string text) => GD.Print($"[waypoints] {text}");

    /// <summary>A game started (BindGameWindows): view, map layer, compass, labels and window follow this session.</summary>
    void BindWaypoints()
    {
        if (_wpActions != null) _wpActions.EventReceived -= OnWaypointEvent;
        _wpView = new WaypointStore();
        _wpActions = _session?.Actions;
        if (_wpActions != null) _wpActions.EventReceived += OnWaypointEvent;
        _wpActions?.Send(new WaypointCommand("sync")); // the server sends everything this player may see (Full)
        if (!_wpLayerRegistered)
        {
            _wpLayerRegistered = true;
            MapLayers.Register(new MapLayer(WaypointLayer, "Wegpunkte", true, 45, c => DrawWaypoints(c, _wpView),
                "Wegpunkte (eigene und geteilte) mit Symbol und Namen\nUmschalt + Klick auf die Karte setzt einen neuen,\nKlick auf einen Wegpunkt öffnet ihn.\nAus: auch auf dem Kompass und in der Welt ausgeblendet."));
        }
        var map = MapWindow.Find(_hud);
        if (map != null) map.View.Clicked = OnMapClicked;
        var window = WaypointWindow.Ensure(_hud, _session, _wpView);
        window.CanEdit = CanEditWaypoint;
        window.HeroPosition = () => _world?.Player is { } p ? (p.WorldX, p.WorldZ) : null;
        if (_hud.CompassView != null) _hud.CompassView.Markers = CompassWaypoints;
        var labels = WaypointLabels.Ensure(_world, _wpView);
        if (labels != null)
        {
            labels.Enabled = () => MapWindow.IsLayerOn(WaypointLayer);
            labels.Refreshed = () => _hud?.CompassView?.QueueRedraw();
        }
    }

    void OnWaypointEvent(GameEvent e)
    {
        if (e is not WaypointsEvent w) return;
        _wpView.Apply(w.Full, w.Upserts, w.Removed);
    }

    /// <summary>Local guess of the server's rule (the server decides): owner, or a shared one of the own team.</summary>
    bool CanEditWaypoint(Waypoint w) =>
        w != null && (w.Owner == GameSettings.Current.PlayerId || (w.Share != WaypointShare.Me && w.Team == VillageRules.LocalTeam));

    /// <summary>Using a built marker post opens its waypoint (Main.OnBuildingUsed).</summary>
    void OpenWaypointOfBuilding(long buildingId)
    {
        var w = _wpView.OfBuilding(buildingId);
        if (w == null)
        {
            _hud.Feed.Message("Dieser Wegpunkt ist privat – nur sein Besitzer sieht ihn", true);
            AudioManager.Play(Sfx.Denied);
            return;
        }
        WaypointWindow.Find(_hud)?.OpenFor(w.Id);
    }

    /// <summary>Map click: Umschalt = a new waypoint there; on a waypoint = open it.</summary>
    bool OnMapClicked(Vector2 local, bool shift)
    {
        var map = MapWindow.Find(_hud);
        if (map == null || !MapWindow.IsLayerOn(WaypointLayer)) return false;
        var c = map.View.Context;
        var window = WaypointWindow.Find(_hud);
        if (window == null) return false;
        if (shift)
        {
            var (x, z) = c.ToWorld(local);
            if (_world?.Generator is { } gen && !gen.InBounds(x, z)) return true;
            window.OpenNew(x, z);
            return true;
        }
        var hit = WaypointAt(c, local);
        if (hit == null) return false;
        window.OpenFor(hit.Id);
        return true;
    }

    /// <summary>The waypoint under a map position (within 12 px), nearest first.</summary>
    Waypoint WaypointAt(MapDrawContext c, Vector2 local) =>
        _wpView.All.Select(w => (W: w, D: c.ToScreen(w.X, w.Z).DistanceTo(local))).Where(x => x.D <= 12f).OrderBy(x => x.D).Select(x => x.W).FirstOrDefault();

    /// <summary>Map layer: a round badge with the symbol in the waypoint's colour and its name (own ones with a white rim).</summary>
    static void DrawWaypoints(MapDrawContext c, WaypointStore store)
    {
        if (store == null || store.Count == 0) return;
        var font = ThemeDB.FallbackFont;
        string me = GameSettings.Current.PlayerId;
        float r = c.Compact ? 6f : 9f;
        foreach (var w in store.All.OrderBy(w => w.Id))
        {
            var p = c.ToScreen(w.X, w.Z);
            if (!c.OnCanvas(p, 40f)) continue;
            var color = WaypointIcons.ColorOf(w.Color);
            WaypointIcons.DrawBadge(c.Canvas, p, r, w.Icon, color, w.Owner == me);
            if (c.Compact || font == null) continue;
            var at = p + new Vector2(r + 5f, 5f);
            c.Canvas.DrawStringOutline(font, at, w.Name, HorizontalAlignment.Left, -1, 14, 4, Colors.Black);
            c.Canvas.DrawString(font, at, w.Name, HorizontalAlignment.Left, -1, 14, color.Lightened(0.35f));
        }
    }

    /// <summary>Compass: the nearest waypoints (up to 8 within 1.5 km) as dots on the rim; none while the layer is off.</summary>
    IReadOnlyList<(double Dx, double Dz, Color Color)> CompassWaypoints()
    {
        var p = _world?.Player;
        if (p == null || _wpView.Count == 0 || !MapWindow.IsLayerOn(WaypointLayer) || HeroUnderground) return Array.Empty<(double, double, Color)>(); // 0.34: none in caves
        return _wpView.All
            .Select(w => (Dx: w.X - p.WorldX, Dz: w.Z - p.WorldZ, Color: WaypointIcons.ColorOf(w.Color)))
            .Select(x => (x.Dx, x.Dz, x.Color, D: Math.Sqrt(x.Dx * x.Dx + x.Dz * x.Dz)))
            .Where(x => x.D > 3 && x.D < WaypointCompassRange).OrderBy(x => x.D).Take(8)
            .Select(x => (x.Dx, x.Dz, x.Color)).ToList();
    }
}
