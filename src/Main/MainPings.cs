using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.42 signals ("Pings") in the game flow (rules src/Game/Pings.cs, authority GameAuthority.Pings.cs, screen UI/PingOverlay.cs).
// Every game (single player, host, guest) shows what the server sent it (PingEvent, only the own clan's): the marker in the
// world or the arrow at the screen edge (PingOverlay), a pulsing badge on the map (layer "Signale") and the minimap, a short
// sound (bus "UI") and a chat line. The key "ping" (Q; G stays "Stellung halten" of the troops) sends PingCommand.
// A signal in a cave shows in the world only to those in the same cave; on the map and the minimap only outside.
public partial class Main
{
    public const string PingLayer = "pings";

    IGameActions _pingActions;
    PingOverlay _pingOverlay;
    bool _pingLayerRegistered;
    /// <summary>Signals received (tests).</summary>
    int _pingsReceived;

    /// <summary>A game started (BindGameWindows): overlay, key, map layer, minimap, events.</summary>
    void BindPings()
    {
        if (_pingActions != null) _pingActions.EventReceived -= OnPingEvent;
        _pingActions = _session?.Actions;
        if (_pingActions != null) _pingActions.EventReceived += OnPingEvent;
        if (_authority != null)
        {
            _authority.PingsChanged -= OnPingsLog;
            _authority.PingsChanged += OnPingsLog;
            _authority.CaveGateChanged -= OnCaveGateLog;
            _authority.CaveGateChanged += OnCaveGateLog;
        }
        if (_world == null) return;
        _pingOverlay = PingOverlay.Ensure(_hud, _world);
        _pingOverlay.CanUse = () => _state == State.Playing && _session != null && !_overlay.IsOpen && _chat?.IsOpen != true && _world != null;
        _pingOverlay.Captured = () => _caveFirstPerson != null && IsInstanceValid(_caveFirstPerson) && _caveFirstPerson.Captured;
        _pingOverlay.MapTarget = PingMapTarget;
        _pingOverlay.NowTick = () => TestTick;
        _pingOverlay.Send = SendPing;
        _pingOverlay.ShowAt = SameCave;
        if (!_pingLayerRegistered)
        {
            _pingLayerRegistered = true;
            MapLayers.Register(new MapLayer(PingLayer, "Signale", true, 70, DrawPingsOnMap,
                $"Signale des Clans (Taste {InputSetup.DescribeAction("ping")}: {PingRules.KeyHint})"));
        }
        if (Minimap.Find(_hud) is { } mm) mm.Pings = MinimapPings;
    }

    static void OnPingsLog(string text) => GD.Print($"[pings] {text}");

    static void OnCaveGateLog(int netId, string op, int cave) => GD.Print($"[cavegate] #{netId} {op} cave #{cave}");

    void SendPing(PingKind kind, double x, double z) =>
        _session?.Actions?.Send(new PingCommand((int)kind, Math.Round(x, 2), Math.Round(z, 2)));

    /// <summary>The place under the mouse on the open map or the minimap, or null.</summary>
    (double X, double Z)? PingMapTarget()
    {
        if (MapWindow.Find(_hud) is { IsOpen: true } map && map.View.IsVisibleInTree())
        {
            var local = map.View.GetLocalMousePosition();
            if (new Rect2(Vector2.Zero, map.View.Size).HasPoint(local)) return map.View.Context.ToWorld(local);
        }
        return Minimap.Find(_hud)?.MouseWorld();
    }

    /// <summary>The cave of a place (-1 = outside).</summary>
    int CaveAt(double x, double z) => _world?.Generator?.Caves?.SiteAt(x, z)?.Id ?? -1;

    /// <summary>A signal shows in the world when it is where the hero is: both outside or both in the same cave.</summary>
    bool SameCave(double x, double z) => _world?.Player is { } p && CaveAt(x, z) == CaveAt(p.WorldX, p.WorldZ);

    void OnPingEvent(GameEvent e)
    {
        if (e is not PingEvent ping || !PingRules.Valid(ping.Kind) || _pingOverlay == null || !IsInstanceValid(_pingOverlay)) return;
        var kind = (PingKind)ping.Kind;
        _pingsReceived++;
        _pingOverlay.Add(ping.NetId, ping.Name, kind, ping.X, ping.Z, ping.Tick > 0 ? ping.Tick : TestTick);
        AudioManager.Play(PingRules.Sound(kind));
        string where;
        var p = _world?.Player;
        if (p == null) where = PingRules.Label(kind);
        else if (!SameCave(ping.X, ping.Z)) where = $"{PingRules.Label(kind)} · {(CaveAt(ping.X, ping.Z) >= 0 ? "in einer Höhle" : "an der Oberfläche")}";
        else where = PingRules.ChatText(kind, ping.X - p.WorldX, ping.Z - p.WorldZ);
        var (r, g, b) = PingRules.Rgb(kind);
        string hex = "#" + new Color(r, g, b).ToHtml(false);
        int cut = where.IndexOf(" · ", StringComparison.Ordinal);
        var parts = new List<ChatPart> { new("Signal: ", "#c8d2da"), new(cut > 0 ? where[..cut] : where, hex, Bold: true) };
        if (cut > 0) parts.Add(new ChatPart(where[cut..]));
        _chat?.Add(ping.Name, where, ChatKind.Player, ping.NetId, parts);
        GD.Print(FormattableString.Invariant($"[pings] received '{PingRules.Label(kind)}' from #{ping.NetId} {ping.Name} at ({ping.X:0.0}, {ping.Z:0.0}) tick {ping.Tick}"));
    }

    IEnumerable<(double X, double Z, PingKind Kind, float Pulse)> PingsShown()
    {
        if (_pingOverlay == null || !IsInstanceValid(_pingOverlay)) yield break;
        double now = Time.GetTicksMsec() / 1000.0;
        foreach (var a in _pingOverlay.Pings)
        {
            if (CaveAt(a.X, a.Z) >= 0) continue; // the map shows the surface
            yield return (a.X, a.Z, a.Kind, (float)((now * 1.2 + a.NetId * 0.37) % 1.0));
        }
    }

    IEnumerable<(double X, double Z, PingKind Kind, float Pulse)> MinimapPings() => HeroUnderground ? Array.Empty<(double, double, PingKind, float)>() : PingsShown();

    void DrawPingsOnMap(MapDrawContext c)
    {
        foreach (var (x, z, kind, pulse) in PingsShown())
        {
            var p = c.ToScreen(x, z);
            if (!c.OnCanvas(p, 30f)) continue;
            float r = c.Compact ? 6f : 10f;
            c.Canvas.DrawArc(p, r + 4f + pulse * r * 1.6f, 0f, Mathf.Tau, 32, PingIcons.ColorOf(kind) with { A = 1f - pulse }, 2.5f, true);
            PingIcons.DrawBadge(c.Canvas, p, r, kind);
        }
    }
}
