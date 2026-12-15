using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.42: while a portal is placed, a line from the ghost to each of the nearest own portals with its name and distance:
/// green = in range both ways, orange = only the other (upgraded) portal reaches this far, red dashed = too far
/// (PortalRules.PlacementLinks). A target behind the camera is drawn up to where it leaves the view. Child
/// "PortalLinks" of the HUD (Main.BindPortals42); draws nothing otherwise.
/// </summary>
public partial class PortalLinkOverlay : Control
{
    Func<WorldView> _world;
    Func<BuildMenu> _menu;
    Func<Footprint, List<PortalRules.PlacementLink>> _links;
    readonly List<(Vector2 From, Vector2 To, PortalRules.LinkState State, string Text)> _lines = new();

    /// <summary>The links drawn in the last frame (tests).</summary>
    public IReadOnlyList<PortalRules.PlacementLink> Links { get; private set; } = Array.Empty<PortalRules.PlacementLink>();
    /// <summary>Lines drawn in the last frame (tests).</summary>
    public int LineCount => _lines.Count;

    public static PortalLinkOverlay Find(Control hud) => hud?.GetNodeOrNull<PortalLinkOverlay>("PortalLinks");

    public static PortalLinkOverlay Ensure(Control hud, Func<WorldView> world, Func<BuildMenu> menu, Func<Footprint, List<PortalRules.PlacementLink>> links)
    {
        var o = Find(hud);
        if (o == null)
        {
            o = new PortalLinkOverlay { Name = "PortalLinks" };
            hud.AddChild(o);
            hud.MoveChild(o, 0); // under the windows
        }
        o._world = world;
        o._menu = menu;
        o._links = links;
        return o;
    }

    public PortalLinkOverlay()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Process(double delta)
    {
        bool had = _lines.Count > 0;
        _lines.Clear();
        Links = Array.Empty<PortalRules.PlacementLink>();
        var menu = _menu?.Invoke();
        var w = _world?.Invoke();
        if (menu != null && w?.Rig?.Camera is { } cam && w.Generator != null && PortalRules.IsPortal(menu.PlacingDef) && menu.PreviewFootprint is { } f
            && w.Buildings is { } view && IsInstanceValid(view) && view.GhostVisible && _links != null)
        {
            Links = _links(f);
            Vector3 At(double x, double z) => new((float)(x - w.OriginX), Mathf.Max(w.Generator.Height(x, z), 0f) + 2.5f, (float)(z - w.OriginZ));
            var a = At(f.CenterX, f.CenterZ);
            if (!cam.IsPositionBehind(a))
            {
                var sa = cam.UnprojectPosition(a);
                foreach (var l in Links)
                {
                    var bf = l.Portal.GetFootprint();
                    var b = At(bf.CenterX, bf.CenterZ);
                    if (cam.IsPositionBehind(b))
                    {
                        // the last point of the way that is still in front of the camera
                        float lo = 0f, hi = 1f;
                        for (int i = 0; i < 14; i++)
                        {
                            float mid = (lo + hi) * 0.5f;
                            if (cam.IsPositionBehind(a.Lerp(b, mid))) hi = mid;
                            else lo = mid;
                        }
                        b = a.Lerp(b, lo * 0.98f);
                    }
                    _lines.Add((sa, cam.UnprojectPosition(b), l.State, $"{PortalRules.Label(l.Portal)} · {UiTheme.Number(l.Distance)} m"));
                }
            }
        }
        if (had || _lines.Count > 0) QueueRedraw();
    }

    public static Color ColorOf(PortalRules.LinkState s) => s switch
    {
        PortalRules.LinkState.Both => UiTheme.Positive,
        PortalRules.LinkState.OnlyThere => UiTheme.Warning,
        _ => new Color(1f, 0.45f, 0.4f),
    };

    public override void _Draw()
    {
        if (_lines.Count == 0) return;
        var font = GetThemeDefaultFont();
        var rect = GetViewportRect().Grow(-24f);
        foreach (var (from, to, state, text) in _lines)
        {
            var color = ColorOf(state);
            var end = Clip(from, to, rect);
            if (state == PortalRules.LinkState.TooFar) DrawDashedLine(from, end, color with { A = 0.85f }, 2.5f, 10f);
            else
            {
                DrawLine(from, end, new Color(0f, 0f, 0f, 0.55f), 5f, true);
                DrawLine(from, end, color, 2.5f, true);
            }
            DrawCircle(end, 5f, color);
            if (font == null) continue;
            var size = font.GetStringSize(text, HorizontalAlignment.Left, -1, 15);
            var at = end + new Vector2(8f, -6f);
            at.X = Mathf.Clamp(at.X, 4f, Mathf.Max(4f, Size.X - size.X - 4f));
            at.Y = Mathf.Clamp(at.Y, size.Y, Mathf.Max(size.Y, Size.Y - 4f));
            DrawStringOutline(font, at, text, HorizontalAlignment.Left, -1, 15, 4, Colors.Black);
            DrawString(font, at, text, HorizontalAlignment.Left, -1, 15, color.Lightened(0.25f));
        }
    }

    /// <summary>The end of the line from <paramref name="a"/> towards <paramref name="b"/> inside <paramref name="r"/>.</summary>
    static Vector2 Clip(Vector2 a, Vector2 b, Rect2 r)
    {
        if (r.HasPoint(b) || !r.HasPoint(a)) return b;
        float t = 1f;
        var d = b - a;
        if (d.X > 0) t = Mathf.Min(t, (r.End.X - a.X) / d.X);
        if (d.X < 0) t = Mathf.Min(t, (r.Position.X - a.X) / d.X);
        if (d.Y > 0) t = Mathf.Min(t, (r.End.Y - a.Y) / d.Y);
        if (d.Y < 0) t = Mathf.Min(t, (r.Position.Y - a.Y) / d.Y);
        return a + d * Mathf.Clamp(t, 0f, 1f);
    }
}

/// <summary>
/// 0.42 map layer "Portale": every portal of the local village or clan as a violet ring with its name (the server's
/// name, Building.PortalName, else "Portal bei x / z"); the corner map shows only the rings.
/// </summary>
public static class PortalMapLayer
{
    public const string Id = "portals";
    static readonly Color Violet = new(0.72f, 0.55f, 1f);

    public static void Register() =>
        MapLayers.Register(new MapLayer(Id, "Portale", true, 22, Draw, "Portale deines Dorfes mit ihrem Namen"));

    /// <summary>The portals the layer shows with their label (tests).</summary>
    public static List<(Building Portal, string Label)> Shown(WorldSession session, int team) =>
        session?.Buildings == null ? new List<(Building, string)>()
            : session.Buildings.All.Where(b => PortalRules.IsPortal(b) && VillageRules.TeamOf(b) == team)
                .OrderBy(b => b.Id).Select(b => (b, PortalRules.Label(b))).ToList();

    static void Draw(MapDrawContext c)
    {
        var font = c.Canvas.GetThemeDefaultFont();
        foreach (var (b, label) in Shown(c.Session, c.LocalTeam))
        {
            var f = b.GetFootprint();
            var p = c.ToScreen(f.CenterX, f.CenterZ);
            if (!c.OnCanvas(p, 60f)) continue;
            float r = c.Compact ? 4f : 6f;
            c.Canvas.DrawArc(p, r + 1.5f, 0f, Mathf.Tau, 20, Colors.Black, 3f);
            c.Canvas.DrawArc(p, r, 0f, Mathf.Tau, 20, b.Construction == null ? Violet : Violet with { A = 0.5f }, 2.5f);
            if (c.Compact || font == null) continue;
            var at = p + new Vector2(r + 5f, 5f);
            c.Canvas.DrawStringOutline(font, at, label, HorizontalAlignment.Left, -1, 13, 4, Colors.Black);
            c.Canvas.DrawString(font, at, label, HorizontalAlignment.Left, -1, 13, Violet.Lightened(0.35f));
        }
    }
}
