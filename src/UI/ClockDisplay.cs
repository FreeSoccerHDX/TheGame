using System;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.UI;

/// <summary>
/// Small clock left of the compass (roadmap stage 29): weather icon and "Tag 2 · 14:30 · Regen".
/// Also adds the time and weather lines of the debug window (F2).
/// </summary>
public partial class ClockDisplay : PanelContainer
{
    readonly Label _label;
    readonly WeatherIcon _icon;
    WorldClock _clock;
    double _refresh;

    public ClockDisplay()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.04f, 0.08f, 0.11f, 0.72f), 8, null, 0, 10, 4));
        SetAnchorsPreset(LayoutPreset.TopRight);
        GrowHorizontal = GrowDirection.Begin;
        OffsetRight = -114;
        OffsetLeft = -114;
        OffsetTop = 46;
        var row = UiTheme.HBox(6);
        row.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(row);
        _icon = new WeatherIcon { CustomMinimumSize = new Vector2(18, 18), MouseFilter = MouseFilterEnum.Ignore, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        row.AddChild(_icon);
        _label = UiTheme.Label("", 14, UiTheme.Text);
        _label.MouseFilter = MouseFilterEnum.Ignore;
        row.AddChild(_label);
    }

    /// <summary>Text currently shown (tests).</summary>
    public string Text => _label.Text;

    /// <summary>Called by the HUD each frame with the session's clock (null hides the display).</summary>
    public void UpdateFrom(WorldClock clock, double delta)
    {
        if (!ReferenceEquals(clock, _clock)) _refresh = 0;
        _clock = clock;
        Visible = clock != null;
        if (clock == null) return;
        _refresh -= delta;
        if (_refresh > 0) return;
        _refresh = 0.25;
        string text = clock.Text;
        if (_label.Text != text) _label.Text = text;
        _icon.Set(clock.Weather.Current, clock.Night > 0.5);
    }

    /// <summary>Lines "Uhrzeit" and "Wetter" in the debug window's game section.</summary>
    public void AddDebugLines(DebugPanel debug)
    {
        debug.AddLine("Spiel", "clock", () =>
        {
            var c = _clock;
            if (c == null) return null;
            return FormattableString.Invariant($"Tag {c.Day} · {c.ClockText} ({c.HourOfDay:0.00} h) · Tag = {c.DayMinutes:0.#} min{(c.Frozen ? " · angehalten" : "")}");
        });
        debug.AddLine("Spiel", "weather", () =>
        {
            var c = _clock;
            if (c == null) return null;
            var w = c.Weather;
            var m = w.Mix;
            string change = w.InTransition ? $"{WeatherSchedule.Name(w.From)} → {WeatherSchedule.Name(w.To)} {w.Blend * 100f:0} %" : WeatherSchedule.Name(w.To);
            string forced = c.WeatherOverride != null ? " (fest)" : "";
            return FormattableString.Invariant($"Wetter {change}{forced} · Wolken {m.Clouds:0.00} Nebel {m.Fog:0.00} Regen {m.Rain:0.00}");
        });
    }

    /// <summary>Tiny drawn weather symbol (sun, moon, cloud, fog lines, rain drops).</summary>
    partial class WeatherIcon : Control
    {
        WeatherKind _kind = (WeatherKind)255;
        bool _night;

        public void Set(WeatherKind kind, bool night)
        {
            if (kind == _kind && night == _night) return;
            _kind = kind;
            _night = night;
            QueueRedraw();
        }

        public override void _Draw()
        {
            var c = Size / 2f;
            var sun = new Color(1f, 0.82f, 0.35f);
            var moon = new Color(0.82f, 0.86f, 0.97f);
            var cloud = new Color(0.82f, 0.86f, 0.9f);
            var rain = new Color(0.5f, 0.7f, 0.95f);
            bool showCloud = _kind != WeatherKind.Clear && _kind != WeatherKind.Fog;
            // Sun or moon (smaller and up-left behind a cloud)
            var bodyC = showCloud ? c + new Vector2(-3f, -3f) : c;
            float r = showCloud ? 4.5f : 6f;
            if (_night)
            {
                DrawCircle(bodyC, r, moon);
                DrawCircle(bodyC + new Vector2(r * 0.55f, -r * 0.35f), r * 0.85f, new Color(0.04f, 0.08f, 0.11f));
            }
            else
            {
                DrawCircle(bodyC, r, sun);
                if (!showCloud)
                    for (int i = 0; i < 8; i++)
                    {
                        var d = Vector2.FromAngle(i * Mathf.Tau / 8f);
                        DrawLine(bodyC + d * (r + 1.5f), bodyC + d * (r + 3.5f), sun, 1.2f, true);
                    }
            }
            if (showCloud)
            {
                var cc = _kind == WeatherKind.Storm ? new Color(0.55f, 0.58f, 0.64f) : cloud;
                DrawCircle(c + new Vector2(-2.5f, 1.5f), 3.6f, cc);
                DrawCircle(c + new Vector2(1.5f, 0f), 4.6f, cc);
                DrawCircle(c + new Vector2(5f, 2f), 3.2f, cc);
                DrawRect(new Rect2(c.X - 5.5f, c.Y + 1.5f, 13f, 3.5f), cc);
            }
            if (_kind is WeatherKind.Rain or WeatherKind.Storm)
                for (int i = 0; i < 3; i++)
                {
                    var p = c + new Vector2(-3.5f + i * 3.5f, 6.5f);
                    DrawLine(p, p + new Vector2(-1f, 3f), rain, 1.3f, true);
                }
            if (_kind == WeatherKind.Storm)
                DrawPolyline(new[] { c + new Vector2(2f, 5f), c + new Vector2(0f, 8f), c + new Vector2(2.5f, 8f), c + new Vector2(0.5f, 11f) }, sun, 1.2f, true);
            if (_kind == WeatherKind.Fog)
                for (int i = 0; i < 3; i++)
                {
                    float y = c.Y + 2f + i * 3f;
                    DrawLine(new Vector2(c.X - 8f + i, y), new Vector2(c.X + 8f - i, y), cloud, 1.4f, true);
                }
        }
    }
}
