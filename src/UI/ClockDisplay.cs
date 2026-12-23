using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// Small clock in the upper right corner (roadmap stage 29): weather icon and "Tag 2 · 14:30 · Regen · Frühling", below it
/// the forecast. 0.49: <see cref="HudLayout"/> places it in one row with the game speed and shortens it on narrow screens.
/// Also adds the time and weather lines of the debug window (F2).
/// </summary>
public partial class ClockDisplay : PanelContainer
{
    readonly Label _label;
    readonly WeatherIcon _icon;
    readonly Label _season; // 0.19: season with a tooltip
    readonly Label _forecast; // 0.19: "Vorhersage: morgen Regen"
    /// <summary>0.19: where the player looks (regional weather and forecast); null = the temperate home climate.</summary>
    public Func<(double X, double Z)?> Place { get; set; }
    /// <summary>0.34: the local team researched "Wetterkunde" (null = always: menus, tests); without it no forecast line.</summary>
    public Func<bool> ForecastKnown { get; set; }
    WorldClock _clock;
    double _refresh;

    public ClockDisplay()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.04f, 0.08f, 0.11f, 0.72f), 8, null, 0, 10, 4));
        SetAnchorsPreset(LayoutPreset.TopRight);
        GrowHorizontal = GrowDirection.Begin;
        OffsetRight = OffsetLeft = -Gnomeworks.Game.HudLayoutRules.RightEdge;
        OffsetTop = Gnomeworks.Game.HudLayoutRules.TopEdge;
        var rows = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        rows.AddThemeConstantOverride("separation", 0);
        AddChild(rows);
        var row = UiTheme.HBox(6);
        row.MouseFilter = MouseFilterEnum.Ignore;
        rows.AddChild(row);
        _icon = new WeatherIcon { CustomMinimumSize = new Vector2(18, 18), MouseFilter = MouseFilterEnum.Ignore, SizeFlagsVertical = SizeFlags.ShrinkCenter };
        row.AddChild(_icon);
        _icon.MouseFilter = MouseFilterEnum.Stop; // the same tooltip as the text (the short clock has only the symbol)
        _label = HudText.Fit(UiTheme.Label("", 14, UiTheme.Text), 14);
        _label.MouseFilter = MouseFilterEnum.Stop; // 0.33: tooltip of the coming weather
        row.AddChild(_label);
        _season = HudText.Fit(UiTheme.Label("", 14, new Color(0.62f, 0.86f, 0.55f)), 14);
        _season.Name = "Season";
        _season.MouseFilter = MouseFilterEnum.Stop; // tooltip
        row.AddChild(_season);
        _forecast = HudText.Fit(UiTheme.Label("", 14, UiTheme.TextDim), 14);
        _forecast.Name = "Forecast";
        _forecast.MouseFilter = MouseFilterEnum.Stop;
        _forecast.HorizontalAlignment = HorizontalAlignment.Right;
        rows.AddChild(_forecast);
    }

    /// <summary>0.19: season shown (tests).</summary>
    public string SeasonText => _season.Text;
    /// <summary>0.19: its tooltip (tests).</summary>
    public string SeasonTooltip => _season.TooltipText;
    /// <summary>0.19: forecast line (tests).</summary>
    public string ForecastText => _forecast.Text;
    /// <summary>0.34: the forecast line is shown ("Wetterkunde"; tests).</summary>
    public bool ForecastShown => _knows;
    /// <summary>0.34: tooltip of the current weather (tests).</summary>
    public string WeatherTooltip => _label.TooltipText;

    /// <summary>Day, time and weather in words (tests; the short clock shows the weather only as a symbol).</summary>
    public string Text => _full;

    string _full = "", _brief = "";
    bool _knows, _short;
    float _wide, _narrow;
    int _measuredFont;

    /// <summary>0.49: only day and time, the weather as a symbol, no forecast line (all of it stays in the tooltips).</summary>
    public bool Short
    {
        get => _short;
        set
        {
            if (_short == value) return;
            _short = value;
            ApplyLength();
        }
    }

    void ApplyLength()
    {
        string text = _short ? _brief : _full;
        if (_label.Text != text) _label.Text = text;
        bool line = _knows && !_short;
        if (_forecast.Visible != line) _forecast.Visible = line;
    }

    /// <summary>0.49: how wide the clock is in words or shortened (measured from the texts, so the layout can choose before it changes).</summary>
    public float WidthFor(bool shortened)
    {
        int size = _label.GetThemeFontSize("font_size");
        if (_measuredFont != size) // the texts reset it too
        {
            _measuredFont = size;
            var font = _label.GetThemeFont("font");
            float Of(string text) => text.Length == 0 ? 0 : font.GetStringSize(L.T(text), HorizontalAlignment.Left, -1, size).X;
            float rest = 20f + 18f + 6f + 6f + Of(_season.Text); // margins, symbol, gaps, season
            _narrow = Mathf.Ceil(rest + Of(_brief));
            _wide = Mathf.Ceil(Mathf.Max(rest + Of(_full), 20f + (_knows ? Of(_forecast.Text) : 0f)));
        }
        return shortened ? _narrow : _wide;
    }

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
        // 0.19: the weather of the place the player looks at (regional), the season and tomorrow's forecast.
        var zone = Place?.Invoke() is { } at ? clock.ZoneAt(at.X, at.Z) : WeatherZone.Temperate;
        // 0.33: what the sky shows now; during a change (event storm, schedule) also what is coming:
        // "Bewölkt – Gewitter zieht auf", then "Gewitter" once the storm is there.
        var sample = clock.WeatherIn(zone);
        var weather = sample.Shown;
        _brief = $"Tag {clock.Day} · {clock.ClockText}";
        _full = $"{_brief} · {WeatherSchedule.Describe(sample)}";
        _measuredFont = 0;
        string tipNow = sample.Coming is { } coming
            ? $"Gerade: {WeatherSchedule.Name(weather)}. Das Wetter wechselt zu {WeatherSchedule.Name(coming)}.\n"
              + "Schlechtes Wetter kommt nach und nach: erst Wolken, dann Regen oder Schnee, ein Gewitter (mit Blitzen) zuletzt.\n"
              + "Beim Aufklaren umgekehrt: erst legt sich das Gewitter, dann hört der Regen auf, die Wolken verziehen sich zuletzt."
            : $"Gerade: {WeatherSchedule.Name(weather)}.";
        bool knows = ForecastKnown?.Invoke() != false; // 0.34: the forecast needs the research "Wetterkunde" (ResearchPerks)
        if (!knows) tipNow += "\n" + ResearchPerks.TextNoForecast;
        else tipNow += "\n" + Forecasts.Text(clock.ForecastIn(zone)) + ".";
        if (_label.TooltipText != tipNow) _label.TooltipText = _icon.TooltipText = tipNow;
        _icon.Set(weather, clock.Night > 0.5);
        int season = clock.Season;
        string seasonText = "· " + SeasonRules.Name(season);
        if (_season.Text != seasonText)
        {
            _season.Text = seasonText;
            _season.AddThemeColorOverride("font_color", SeasonColors[season & 3]);
        }
        string tip = SeasonRules.Tooltip(season, clock.Day, clock.SeasonDays)
                     + FormattableString.Invariant($"\nTageslicht {clock.DaylightHours:0.#} h · Klima hier: {SeasonRules.ZoneName(zone)}");
        if (_season.TooltipText != tip) _season.TooltipText = tip;
        _knows = knows;
        ApplyLength();
        if (!knows)
        {
            if (_forecast.Text != "") _forecast.Text = "";
            return;
        }
        var tomorrow = clock.ForecastIn(zone);
        string forecast = Forecasts.Text(tomorrow);
        if (_forecast.Text != forecast)
        {
            _forecast.Text = forecast;
            _forecast.TooltipText = "Wetter morgen tagsüber (06–18 Uhr) hier in der Gegend. Gewitter: keine Feldarbeit, Blitze. Regen und Schnee: Felder werden langsamer bestellt, Arbeiter gehen langsamer. Nebel: kürzere Sicht.";
        }
    }

    static readonly Color[] SeasonColors =
    {
        new(0.62f, 0.86f, 0.55f), // spring
        new(0.98f, 0.84f, 0.42f), // summer
        new(0.95f, 0.6f, 0.32f), // autumn
        new(0.75f, 0.86f, 1f), // winter
    };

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
            return FormattableString.Invariant($"Wetter {change}{forced} · Wolken {m.Clouds:0.00} Nebel {m.Fog:0.00} Regen {m.Rain:0.00} Schnee {m.Snow:0.00}");
        });
        debug.AddLine("Spiel", "season", () => // 0.19
        {
            var c = _clock;
            if (c == null) return null;
            return FormattableString.Invariant($"{SeasonRules.Name(c.Season)} · Tag {SeasonRules.DayInSeason(c.Day, c.SeasonDays)}/{c.SeasonDays} · Licht {c.DaylightHours:0.0} h · Schnee am Boden {c.SnowCover:0.00} · morgen {WeatherSchedule.Name(c.Forecast)}");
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
            if (_kind == WeatherKind.Snow) // 0.19: snowflakes
                for (int i = 0; i < 3; i++)
                {
                    var p = c + new Vector2(-3.5f + i * 3.5f, 7.5f + (i % 2) * 1.5f);
                    DrawCircle(p, 1.2f, new Color(0.95f, 0.97f, 1f));
                }
            if (_kind == WeatherKind.Fog)
                for (int i = 0; i < 3; i++)
                {
                    float y = c.Y + 2f + i * 3f;
                    DrawLine(new Vector2(c.X - 8f + i, y), new Vector2(c.X + 8f - i, y), cloud, 1.4f, true);
                }
        }
    }
}
