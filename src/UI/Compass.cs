using System;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// Small compass: the red needle points north (−Z) relative to the camera yaw. 0.15: clickable – a left click
/// turns the camera smoothly to the next 90° step (Shift: 45°), a right click back to north; a light ring on hover.
/// </summary>
public partial class Compass : Control
{
    float _yaw = float.NaN;
    bool _hover;

    /// <summary>0.15: the camera the clicks turn (set by the HUD every frame).</summary>
    public CameraRig Rig { get; set; }

    /// <summary>0.32: waypoint marks on the rim: direction from the hero (world dx, dz) and colour; null = none.</summary>
    public Func<System.Collections.Generic.IReadOnlyList<(double Dx, double Dz, Color Color)>> Markers { get; set; }

    /// <summary>0.33: the compass target ("Ziel" in the waypoint list): direction from the hero and colour; null = none.</summary>
    public Func<(double Dx, double Dz, Color Color)?> Target { get; set; }

    /// <summary>0.15: the last click (tests): +1 = step, 0 = north.</summary>
    public int Clicks { get; private set; }

    /// <summary>Tooltip text (German).</summary>
    public const string Tooltip = "Kompass – Klick: Kamera um 90° drehen\nUmschalt + Klick: um 45° drehen\nRechtsklick: nach Norden ausrichten";

    public Compass()
    {
        TooltipText = Tooltip;
        MouseDefaultCursorShape = CursorShape.PointingHand;
        MouseEntered += () => { _hover = true; QueueRedraw(); };
        MouseExited += () => { _hover = false; QueueRedraw(); };
    }

    public void SetYaw(float yaw)
    {
        if (Mathf.Abs(yaw - _yaw) < 0.001f) return;
        _yaw = yaw;
        QueueRedraw();
    }

    /// <summary>0.15: a click on the compass (also used by tests): one step (Shift = 45°) or back to north.</summary>
    public void Turn(bool fine, bool north)
    {
        if (Rig == null || !IsInstanceValid(Rig)) return;
        Rig.StepYaw(fine ? ControlRules.EighthTurn : ControlRules.QuarterTurn, north);
        Clicks++;
        Core.AudioManager.Play(Core.Sfx.UiClick);
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is not InputEventMouseButton { Pressed: true } mb) return;
        if (mb.ButtonIndex == MouseButton.Left) Turn(mb.ShiftPressed, false);
        else if (mb.ButtonIndex == MouseButton.Right) Turn(false, true);
        else return;
        AcceptEvent();
    }

    public override void _Draw()
    {
        var c = Size / 2f;
        float r = Mathf.Min(c.X, c.Y) - 2f;
        DrawCircle(c, r, new Color(0.04f, 0.08f, 0.11f, _hover ? 0.9f : 0.78f));
        DrawArc(c, r, 0f, Mathf.Tau, 48, _hover ? UiTheme.AccentHover : new Color(1, 1, 1, 0.18f), _hover ? 2.5f : 1.5f, true);

        // At yaw 0 the camera looks north, so north is up on screen; turning the camera turns the needle.
        // North on screen = (sin yaw, −cos yaw) for the rig's camera orientation.
        float a = float.IsNaN(_yaw) ? 0f : _yaw;
        // 0.15: small ticks at the 45° steps the clicks snap to (major ones at 90°).
        for (int i = 0; i < 8; i++)
        {
            float t = a + i * Mathf.Pi / 4f;
            var d = new Vector2(Mathf.Sin(t), -Mathf.Cos(t));
            float len = i % 2 == 0 ? 5f : 3f;
            DrawLine(c + d * (r - 1.5f), c + d * (r - 1.5f - len), new Color(1, 1, 1, i % 2 == 0 ? 0.35f : 0.2f), 1.2f, true);
        }
        var dir = new Vector2(Mathf.Sin(a), -Mathf.Cos(a));
        var side = new Vector2(-dir.Y, dir.X);
        float needle = r * 0.58f, half = r * 0.15f; // 0.49: follows the size
        DrawColoredPolygon(new[] { c + dir * needle, c + side * half, c - side * half }, new Color(0.86f, 0.3f, 0.27f));
        DrawColoredPolygon(new[] { c - dir * needle, c - side * half, c + side * half }, new Color(0.85f, 0.88f, 0.9f));
        DrawWaypointMarks(c, r, a); // 0.32
        DrawTarget(c, r, a); // 0.33
        var labelPos = c + dir * (r - 8) + new Vector2(-5f, 5f);
        DrawStringOutline(UiTheme.Bold, labelPos, "N", HorizontalAlignment.Left, -1, 14, 4, new Color(0f, 0f, 0f, 0.8f));
        DrawString(UiTheme.Bold, labelPos, "N", HorizontalAlignment.Left, -1, 14, UiTheme.Text);
    }

    /// <summary>0.33: the target as a bright pointer on the rim (outlined in the warning colour), drawn over the dots.</summary>
    void DrawTarget(Vector2 c, float r, float yaw)
    {
        if (Target?.Invoke() is not { } t) return;
        double len = Math.Sqrt(t.Dx * t.Dx + t.Dz * t.Dz);
        if (len < 1e-3) return;
        float x = (float)(t.Dx / len), z = (float)(t.Dz / len);
        float cos = Mathf.Cos(yaw), sin = Mathf.Sin(yaw);
        var d = new Vector2(x * cos - z * sin, x * sin + z * cos);
        var side = new Vector2(-d.Y, d.X);
        var tip = c + d * (r + 1f);
        var pts = new[] { tip, c + d * (r - 11f) + side * 6.5f, c + d * (r - 11f) - side * 6.5f };
        DrawColoredPolygon(pts, t.Color);
        DrawPolyline(new[] { pts[0], pts[1], pts[2], pts[0] }, UiTheme.Warning, 2f, true);
    }

    /// <summary>0.32: small coloured dots on the rim towards the nearest waypoints (world north = −Z, turned with the camera).</summary>
    void DrawWaypointMarks(Vector2 c, float r, float yaw)
    {
        var marks = Markers?.Invoke();
        if (marks == null) return;
        float cos = Mathf.Cos(yaw), sin = Mathf.Sin(yaw);
        foreach (var (dx, dz, color) in marks)
        {
            double len = Math.Sqrt(dx * dx + dz * dz);
            if (len < 1e-3) continue;
            float x = (float)(dx / len), z = (float)(dz / len);
            var d = new Vector2(x * cos - z * sin, x * sin + z * cos);
            var p = c + d * (r - 5f);
            DrawCircle(p, 4f, new Color(0f, 0f, 0f, 0.85f));
            DrawCircle(p, 2.8f, color);
        }
    }
}
