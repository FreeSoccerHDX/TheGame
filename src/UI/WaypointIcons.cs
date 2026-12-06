using System;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.UI;

/// <summary>
/// 0.32: the waypoint symbols (<see cref="WaypointRules.Icons"/>) drawn as simple vector shapes on any canvas: a dark
/// round badge with the symbol in the waypoint's colour. Used by the map layer, the compass and the waypoint window.
/// </summary>
public static class WaypointIcons
{
    public static Color ColorOf(int index)
    {
        var (_, r, g, b) = WaypointRules.Colors[WaypointRules.CleanColor(index)];
        return new Color(r, g, b);
    }

    /// <summary>A badge of radius <paramref name="r"/> at <paramref name="p"/> with the symbol <paramref name="icon"/>.</summary>
    public static void DrawBadge(CanvasItem c, Vector2 p, float r, string icon, Color color, bool own = false)
    {
        c.DrawCircle(p, r + 1.5f, own ? new Color(1f, 1f, 1f, 0.95f) : new Color(0f, 0f, 0f, 0.9f));
        c.DrawCircle(p, r, new Color(0.08f, 0.1f, 0.12f, 0.95f));
        DrawSymbol(c, p, r * 0.78f, icon, color);
    }

    /// <summary>The symbol alone, fitting a circle of radius <paramref name="s"/>.</summary>
    public static void DrawSymbol(CanvasItem c, Vector2 p, float s, string icon, Color col)
    {
        float w = Mathf.Max(1.2f, s * 0.16f);
        Vector2 P(float x, float y) => p + new Vector2(x * s, y * s);
        switch (icon)
        {
            case "house":
                c.DrawColoredPolygon(new[] { P(-0.8f, -0.05f), P(0f, -0.8f), P(0.8f, -0.05f) }, col);
                c.DrawRect(new Rect2(P(-0.55f, -0.05f), new Vector2(1.1f * s, 0.75f * s)), col);
                c.DrawRect(new Rect2(P(-0.15f, 0.25f), new Vector2(0.3f * s, 0.45f * s)), new Color(0.08f, 0.1f, 0.12f));
                break;
            case "cave":
            {
                c.DrawColoredPolygon(new[] { P(-0.9f, 0.7f), P(-0.6f, -0.3f), P(-0.1f, -0.75f), P(0.5f, -0.55f), P(0.9f, 0.7f) }, col);
                var hole = new Vector2[10];
                for (int i = 0; i < hole.Length; i++)
                {
                    float a = Mathf.Pi + i / (float)(hole.Length - 1) * Mathf.Pi;
                    hole[i] = P(Mathf.Cos(a) * 0.42f, 0.7f + Mathf.Sin(a) * 0.75f);
                }
                c.DrawColoredPolygon(hole, new Color(0.08f, 0.1f, 0.12f));
                break;
            }
            case "ore":
                c.DrawColoredPolygon(new[] { P(-0.75f, 0.65f), P(-0.55f, -0.1f), P(-0.05f, -0.6f), P(0.6f, -0.3f), P(0.8f, 0.65f) }, col.Darkened(0.35f));
                c.DrawColoredPolygon(new[] { P(-0.3f, 0.1f), P(-0.1f, -0.2f), P(0.1f, 0.1f), P(-0.1f, 0.35f) }, col.Lightened(0.35f));
                c.DrawColoredPolygon(new[] { P(0.2f, 0.3f), P(0.4f, 0.0f), P(0.55f, 0.3f), P(0.38f, 0.5f) }, col.Lightened(0.35f));
                break;
            case "danger":
                c.DrawColoredPolygon(new[] { P(0f, -0.85f), P(0.85f, 0.7f), P(-0.85f, 0.7f) }, col);
                c.DrawRect(new Rect2(P(-0.08f, -0.35f), new Vector2(0.16f * s, 0.6f * s)), new Color(0.08f, 0.1f, 0.12f));
                c.DrawCircle(P(0f, 0.47f), 0.1f * s, new Color(0.08f, 0.1f, 0.12f));
                break;
            case "star":
            {
                var pts = new Vector2[10];
                for (int i = 0; i < 10; i++)
                {
                    float a = -Mathf.Pi / 2 + i * Mathf.Pi / 5;
                    float rr = i % 2 == 0 ? 0.9f : 0.38f;
                    pts[i] = P(Mathf.Cos(a) * rr, Mathf.Sin(a) * rr + 0.05f);
                }
                c.DrawColoredPolygon(pts, col);
                break;
            }
            case "treasure":
                c.DrawRect(new Rect2(P(-0.75f, -0.15f), new Vector2(1.5f * s, 0.8f * s)), col.Darkened(0.2f));
                c.DrawColoredPolygon(new[] { P(-0.75f, -0.15f), P(-0.6f, -0.6f), P(0.6f, -0.6f), P(0.75f, -0.15f) }, col);
                c.DrawRect(new Rect2(P(-0.75f, -0.2f), new Vector2(1.5f * s, 0.12f * s)), new Color(0.08f, 0.1f, 0.12f));
                c.DrawRect(new Rect2(P(-0.1f, -0.25f), new Vector2(0.2f * s, 0.3f * s)), col.Lightened(0.5f));
                break;
            case "camp":
                c.DrawColoredPolygon(new[] { P(-0.85f, 0.65f), P(0f, -0.8f), P(0.85f, 0.65f) }, col);
                c.DrawColoredPolygon(new[] { P(-0.22f, 0.65f), P(0f, 0.05f), P(0.22f, 0.65f) }, new Color(0.08f, 0.1f, 0.12f));
                break;
            case "gate":
                c.DrawRect(new Rect2(P(-0.8f, -0.55f), new Vector2(0.4f * s, 1.25f * s)), col);
                c.DrawRect(new Rect2(P(0.4f, -0.55f), new Vector2(0.4f * s, 1.25f * s)), col);
                c.DrawRect(new Rect2(P(-0.8f, -0.75f), new Vector2(1.6f * s, 0.3f * s)), col);
                for (int i = 0; i < 4; i++)
                    c.DrawRect(new Rect2(P(-0.75f + i * 0.45f, -0.9f), new Vector2(0.22f * s, 0.18f * s)), col);
                break;
            case "tree":
                c.DrawRect(new Rect2(P(-0.1f, 0.3f), new Vector2(0.2f * s, 0.5f * s)), col.Darkened(0.45f));
                c.DrawColoredPolygon(new[] { P(-0.7f, 0.35f), P(0f, -0.85f), P(0.7f, 0.35f) }, col);
                break;
            case "water":
            {
                var pts = new Vector2[14];
                for (int i = 0; i < 13; i++)
                {
                    float a = i / 12f * Mathf.Pi;
                    pts[i] = P(Mathf.Cos(a) * 0.55f, 0.25f + Mathf.Sin(a) * 0.55f);
                }
                pts[13] = P(0f, -0.85f);
                c.DrawColoredPolygon(pts, col);
                c.DrawCircle(P(-0.2f, 0.25f), 0.12f * s, col.Lightened(0.55f));
                break;
            }
            default: // flag
                c.DrawLine(P(-0.5f, -0.85f), P(-0.5f, 0.85f), col.Lightened(0.4f), w, true);
                c.DrawColoredPolygon(new[] { P(-0.45f, -0.85f), P(0.75f, -0.5f), P(-0.45f, -0.1f) }, col);
                break;
        }
    }
}

/// <summary>0.32: a small toggle button showing a waypoint symbol (icon picker of the waypoint window).</summary>
public partial class WaypointIconButton : Button
{
    public string Symbol { get; set; } = WaypointRules.DefaultIcon;
    public Color SymbolColor { get; set; } = WaypointIcons.ColorOf(0);

    public override void _Draw()
    {
        var size = Size;
        float r = Mathf.Min(size.X, size.Y) * 0.32f;
        WaypointIcons.DrawSymbol(this, size / 2f, r, Symbol, Disabled ? SymbolColor.Darkened(0.5f) : SymbolColor);
    }
}
