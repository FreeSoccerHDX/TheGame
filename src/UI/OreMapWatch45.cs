using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.UI;

/// <summary>
/// 0.45: keeps the rare ore deposits the server sends for the own clan (<see cref="OreMapEvent"/>, GameAuthority.OreMap45.cs)
/// for the map layer "Erze" (MapLayers). Child "OreMapWatch" of the HUD, created by Main.BindFactions.
/// </summary>
public partial class OreMapWatch45 : Node
{
    IGameActions _actions;

    /// <summary>The deposits the map draws (the last list the server sent; empty before the first).</summary>
    public static IReadOnlyList<OreSpot> Known { get; private set; } = Array.Empty<OreSpot>();
    /// <summary>0.46: the chunks the own clan has explored (OreMapRules.Key; OreSeenEvent), for the build preview of the drill.</summary>
    public static HashSet<long> Seen { get; } = new();
    public static bool IsSeen(double x, double z)
    {
        var (cx, cz) = OreMapRules.ChunkOf(x, z);
        return Seen.Contains(OreMapRules.Key(cx, cz));
    }
    /// <summary>Ore map events received (tests).</summary>
    public int Received { get; private set; }

    public static OreMapWatch45 Find(Node hud) => hud?.GetNodeOrNull<OreMapWatch45>("OreMapWatch");

    public static OreMapWatch45 Ensure(Node hud, IGameActions actions)
    {
        var w = Find(hud);
        if (w == null) hud.AddChild(w = new OreMapWatch45 { Name = "OreMapWatch" });
        if (w._actions != null) w._actions.EventReceived -= w.OnEvent;
        w._actions = actions;
        if (actions != null) actions.EventReceived += w.OnEvent;
        Known = Array.Empty<OreSpot>();
        Seen.Clear();
        w.Received = 0;
        return w;
    }

    public override void _ExitTree()
    {
        if (_actions != null) _actions.EventReceived -= OnEvent;
        _actions = null;
    }

    void OnEvent(GameEvent e)
    {
        if (e is OreSeenEvent seen) // 0.46
        {
            if (seen.Reset) Seen.Clear();
            Seen.UnionWith(OreExplored.Unpack(seen.Chunks));
        }
        if (e is not OreMapEvent m) return;
        Received++;
        Known = m.Spots ?? new List<OreSpot>();
    }

    /// <summary>Map painter: a gold diamond with a dark rim per known deposit, its name beside it when zoomed in.</summary>
    public static void Draw(MapDrawContext c)
    {
        var gold = new Color(1f, 0.82f, 0.2f);
        float r = c.Compact ? 3f : 5f;
        foreach (var s in Known)
        {
            var p = c.ToScreen(s.X, s.Z);
            if (!c.OnCanvas(p, 12f)) continue;
            var pts = new[] { p + new Vector2(0, -r), p + new Vector2(r, 0), p + new Vector2(0, r), p + new Vector2(-r, 0) };
            c.Canvas.DrawColoredPolygon(pts, s.Item == OreMapRules.Gold ? gold : Colors.White);
            c.Canvas.DrawPolyline(new[] { pts[0], pts[1], pts[2], pts[3], pts[0] }, new Color(0.15f, 0.1f, 0f), 1.2f);
            if (!c.Compact && c.MetresPerPixel <= 3f)
                c.Canvas.DrawString(ThemeDB.FallbackFont, p + new Vector2(r + 3, 4), OreMapRules.NameOf(s.Item), HorizontalAlignment.Left, -1, 12, gold);
        }
    }
}
