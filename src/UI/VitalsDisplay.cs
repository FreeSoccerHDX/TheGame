using System.Globalization;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// Health, food and water display (roadmap stage 19): three slim bars with an icon and the value (0.54: the names
/// in the tooltips) in the bottom left corner, one block with the level and abilities on top of it (HeroBar). The bars turn orange below
/// Balancing.VitalsLowThreshold and red at 0 (the value then pulses); a short brightening shows
/// eating or drinking. Reads <c>session.Vitals</c> every frame (the authority's object on a host,
/// the client mirror's on a client). Also adds the "Spieler" lines of the debug window.
/// </summary>
public partial class VitalsDisplay : Control
{
    /// <summary>0.49: the shown panel (UI units; empty while hidden): the slim build row stands beside it.</summary>
    public Rect2 PanelRect => _panel.IsVisibleInTree() ? _panel.GetGlobalRect() : new Rect2();

    const float Left = 20;
    const float Bottom = 64;
    const float BarWidth = 70; // at least; the bars fill the block
    /// <summary>0.54: width of the hero's block (level and abilities, vitals): five ability buttons fit.</summary>
    public const float BlockWidth = 214;

    static readonly CultureInfo German = global::Gnomeworks.Game.GermanFormat.Culture;
    static readonly Color FoodColor = new(0.80f, 0.50f, 0.30f);
    static readonly Color WaterColor = new(0.36f, 0.68f, 0.94f);
    static readonly Color HealthColor = new(0.84f, 0.27f, 0.30f);

    /// <summary>One line: icon, bar, number.</summary>
    sealed class Row
    {
        public VitalsIcon Icon;
        public ProgressBar Bar;
        public StyleBoxFlat Fill;
        public Label Value;
        public Color Base;
        public float Shown = -1f;
        public float Flash;
        /// <summary>0.49: just lost a noticeable part (a hit).</summary>
        public float Hurt;
        public VitalsLevel Level;
    }

    WorldSession _session;
    readonly PanelContainer _panel;
    readonly Row _food;
    readonly Row _water;
    readonly Row _health;
    double _time;
    bool _debugAdded;
    double _maxCheck;
    System.Collections.Generic.Dictionary<string, double> _seenTotals;

    /// <summary>
    /// 0.34: the hero's maximum health ("Leben" through research, runes, skills such as Zähigkeit and equipment). The
    /// authority keeps health as 0..100 and lets "Leben" above the base scale the damage taken (HeroStats.DamageTaken),
    /// so 100 % health is worth this many points; the bar and the number show those points. A client takes the total
    /// the server sent (HeroTotals), the host and single player compute the same with the same data.
    /// </summary>
    public float HealthMax { get; private set; } = PlayerVitals.Max;

    /// <summary>The panel (for tests and screenshots).</summary>
    internal Control Panel => _panel;

    public VitalsDisplay()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;

        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Ignore };
        _panel.AddThemeStyleboxOverride("panel", BlockStyle(top: false));
        _panel.CustomMinimumSize = new Vector2(BlockWidth, 0);
        _panel.SetAnchorsPreset(LayoutPreset.BottomLeft);
        _panel.GrowHorizontal = GrowDirection.End;
        _panel.GrowVertical = GrowDirection.Begin;
        _panel.OffsetLeft = _panel.OffsetRight = Left;
        _panel.OffsetTop = _panel.OffsetBottom = -Bottom;
        AddChild(_panel);

        var col = UiTheme.VBox(1);
        col.MouseFilter = MouseFilterEnum.Ignore;
        _panel.AddChild(col);
        _health = AddRow(col, VitalsIcon.Kind.Health, HealthColor, "Leben");
        _food = AddRow(col, VitalsIcon.Kind.Food, FoodColor, "Sättigung");
        _water = AddRow(col, VitalsIcon.Kind.Water, WaterColor, "Wasser");
        // 0.36: the health change per second behind the "Leben" number ("+0,1/s"; hidden while it does not change).
        _healthRate = UiTheme.Label("", 14, UiTheme.Positive);
        _healthRate.Name = "HealthRate";
        _healthRate.MouseFilter = MouseFilterEnum.Ignore;
        _healthRate.CustomMinimumSize = new Vector2(RateWidth, 0);
        _healthRate.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _health.Value.GetParent().AddChild(_healthRate);
        foreach (var row in new[] { _food, _water }) // the bars end at the same place
            row.Value.GetParent().AddChild(new Control { CustomMinimumSize = new Vector2(RateWidth, 0), MouseFilter = MouseFilterEnum.Ignore });
        // 0.40: the buff of the last meal with its remaining time (hidden without one).
        _meal = UiTheme.Label("", 14, UiTheme.Positive);
        _meal.Name = "Meal";
        _meal.MouseFilter = MouseFilterEnum.Pass; // tooltip
        _meal.Visible = false;
        col.AddChild(_meal);
        col.MoveChild(_meal, 0);
    }

    const float RateWidth = 44;

    /// <summary>0.54: half of the hero's block: both panels touch and look like one.</summary>
    internal static StyleBoxFlat BlockStyle(bool top)
    {
        var s = UiTheme.Box(UiTheme.Field with { A = 0.7f }, 8, UiTheme.Line(0.06f), 1, 8, 5);
        if (top) (s.CornerRadiusBottomLeft, s.CornerRadiusBottomRight, s.BorderWidthBottom, s.ContentMarginBottom) = (0, 0, 0, 1);
        else (s.CornerRadiusTopLeft, s.CornerRadiusTopRight, s.BorderWidthTop, s.ContentMarginTop) = (0, 0, 0, 2);
        return s;
    }

    readonly Label _meal;
    float _mealRaw, _mealLeft;

    /// <summary>0.40: "Gute Mahlzeit: +0,3/s Leben · 23 s", "" = no meal works (tests).</summary>
    public string MealText => _meal.Visible ? _meal.TooltipText : "";

    /// <summary>The authority counts the meal down every tick; a client hears about it every few seconds and counts on by itself.</summary>
    void ShowMeal(PlayerVitals v, float delta)
    {
        if (v.MealSeconds != _mealRaw) _mealRaw = _mealLeft = v.MealSeconds;
        else _mealLeft = Mathf.Max(0f, _mealLeft - delta);
        bool on = _mealLeft > 0f && v.MealRegen > 0f && v.Health > 0f;
        if (on)
        {
            string regen = MealRules.RegenText(v.MealRegen * HealthMax / PlayerVitals.Max);
            int seconds = Mathf.CeilToInt(_mealLeft);
            _meal.Text = $"Mahlzeit {regen} · {seconds} s";
            _meal.TooltipText = $"Gute Mahlzeit: {regen} Leben · {seconds} s";
        }
        if (_meal.Visible == on) return;
        _meal.Visible = on;
        _panel.OffsetTop = _panel.OffsetBottom = -Bottom; // grows and shrinks from the bottom
    }

    readonly Label _healthRate;

    /// <summary>0.36: the shown health rate ("+0,1/s", "" = hidden; tests).</summary>
    public string HealthRateText => _healthRate.Text; // empty keeps its place: the panel does not change width

    /// <summary>A game started: shows session.Vitals (same object the authority or the client mirror changes).</summary>
    public void Bind(WorldSession session)
    {
        _session = session;
        _food.Shown = _water.Shown = _health.Shown = -1f;
        _food.Flash = _water.Flash = _health.Flash = _health.Hurt = 0f;
        Visible = session != null;
        AddDebugLines();
        if (session != null) Refresh(0);
    }

    /// <summary>Text of the display for logs and tests, e.g. "Leben 100 · Sättigung 87 · Wasser 62".</summary>
    public string Describe() => _session == null ? "" :
        $"Leben {_health.Value.Text} · Sättigung {_food.Value.Text} · Wasser {_water.Value.Text}";

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("ui"); // 0.15 profiler
        if (_session == null) return;
        bool needs = _session.NeedsEnabled;
        if (_food.Bar.GetParent<Control>().Visible != needs)
        {
            _food.Bar.GetParent<Control>().Visible = needs;
            _water.Bar.GetParent<Control>().Visible = needs;
            _panel.OffsetTop = _panel.OffsetBottom = -Bottom; // shrink to the health row (grows up from the bottom)
        }
        _time += delta;
        Refresh((float)delta);
    }

    Row AddRow(VBoxContainer col, VitalsIcon.Kind kind, Color color, string name)
    {
        var row = new Row { Base = color };
        var h = UiTheme.HBox(5);
        h.MouseFilter = MouseFilterEnum.Pass; // 0.54: the name is the tooltip
        h.TooltipText = name;
        col.AddChild(h);

        row.Icon = new VitalsIcon { IconKind = kind, Tint = color, CustomMinimumSize = new Vector2(16, 16), MouseFilter = MouseFilterEnum.Ignore };
        row.Icon.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        h.AddChild(row.Icon);

        row.Bar = new ProgressBar
        {
            Name = name,
            MinValue = 0, MaxValue = PlayerVitals.Max, Step = 0.01, ShowPercentage = false,
            CustomMinimumSize = new Vector2(BarWidth, 7),
            MouseFilter = MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
        };
        row.Bar.AddThemeStyleboxOverride("background", UiTheme.Box(new Color(0.02f, 0.05f, 0.07f, 0.9f), 4, UiTheme.Line(0.10f), 1, 0, 0));
        row.Fill = UiTheme.Box(color, 4, null, 0, 0, 0);
        row.Bar.AddThemeStyleboxOverride("fill", row.Fill);
        h.AddChild(row.Bar);

        row.Value = UiTheme.Label("", 14, UiTheme.Text, bold: true);
        row.Value.CustomMinimumSize = new Vector2(30, 0);
        row.Value.HorizontalAlignment = HorizontalAlignment.Right;
        row.Value.MouseFilter = MouseFilterEnum.Ignore;
        h.AddChild(row.Value);
        return row;
    }

    void Refresh(float delta)
    {
        var v = _session.Vitals;
        var b = Balancing.Current;
        ShowMeal(v, delta); // 0.40
        Update(_food, v.Food, b, delta);
        Update(_water, v.Water, b, delta);
        // Health: no flash for the slow regeneration (only for jumps of more than a point).
        _maxCheck -= delta;
        var totals = (_session.Actions as Net.ClientMirror)?.HeroTotals; // 0.46: new totals from the server count at once, not up to half a second later
        if (_maxCheck <= 0 || !ReferenceEquals(totals, _seenTotals))
        {
            _seenTotals = totals;
            _maxCheck = 0.5;
            HealthMax = ReadHealthMax();
        }
        Update(_health, v.Health, b, delta, HealthMax / PlayerVitals.Max);
        float rate = DisplayTexts.HealthPerSecond(v, b);
        string rateText = DisplayTexts.RateText(rate, HealthMax / PlayerVitals.Max);
        if (_healthRate.Text != rateText) _healthRate.Text = rateText;
        _healthRate.AddThemeColorOverride("font_color", rate < 0 ? UiTheme.Danger.Lightened(0.2f) : UiTheme.Positive);
    }

    /// <summary>0.34: the server's "Leben" total on a client, else the same pipeline the hero window uses.</summary>
    float ReadHealthMax()
    {
        if (_session == null) return PlayerVitals.Max;
        if (_session.Actions is Net.ClientMirror m && m.HeroTotals != null && m.HeroTotals.TryGetValue(HeroStats.Health, out double server))
            return Clean(server);
        var total = HeroStats.Evaluate(HeroStats.Health, _session.Tech?.Of(VillageRules.LocalTeam), _session.Runes?.Slots ?? new System.Collections.Generic.List<string>(),
            null, SkillRules.Sources(_session.Progress)).Total;
        return Clean(total);
    }

    static float Clean(double max) => double.IsFinite(max) && max >= 1 ? (float)max : PlayerVitals.Max;

    void Update(Row row, float value, Balancing b, float delta, float scale = 1f)
    {
        // An increase of more than a point is eating or drinking: brighten briefly.
        if (row.Shown >= 0f && value > row.Shown + 1f) row.Flash = 1f;
        row.Flash = Mathf.Max(0f, row.Flash - delta * 1.6f);
        if (row == _health && row.Shown >= 0f && value < row.Shown - 0.9f) row.Hurt = 1f; // 0.49: a hit lights the bar up
        row.Hurt = Mathf.Max(0f, row.Hurt - delta * 2f);
        float max = PlayerVitals.Max * scale;
        if (row.Shown < 0f || Mathf.Abs(value - row.Shown) > 0.004f || !Mathf.IsEqualApprox((float)row.Bar.MaxValue, max))
        {
            row.Shown = value;
            float points = value * scale; // 0.34: health in points of the hero's maximum
            row.Bar.MaxValue = max;
            row.Bar.Value = points;
            row.Value.Text = (points > 0f && points < 1f ? 1 : Mathf.RoundToInt(points)).ToString(German); // never "0" while something is left
        }

        var level = row == _health && VitalsRules.IsWeakened(_session.Vitals, b) ? VitalsLevel.Empty : VitalsRules.Level(value, b);
        row.Level = level;
        Color color = level switch
        {
            VitalsLevel.Empty => UiTheme.Danger,
            VitalsLevel.Low => UiTheme.Warning,
            _ => row.Base,
        };
        row.Fill.BgColor = color.Lerp(Colors.White, Mathf.Max(row.Flash * 0.55f, row.Hurt * (Core.GameSettings.Current.ReducedEffects ? 0.3f : 0.85f)));
        row.Icon.Tint = level == VitalsLevel.Ok ? row.Base : row.Base.Lerp(color, 0.5f);
        row.Icon.QueueRedraw();

        // Low: the number in the warning colour; at 0 it pulses.
        Color text = level == VitalsLevel.Ok ? UiTheme.Text : color.Lightened(0.15f);
        float alpha = level == VitalsLevel.Empty ? 0.55f + 0.45f * Mathf.Abs(Mathf.Sin((float)_time * 3.2f)) : 1f;
        row.Value.AddThemeColorOverride("font_color", text with { A = alpha });
    }

    /// <summary>"Spieler" section of the debug window (idempotent by key).</summary>
    void AddDebugLines()
    {
        if (_debugAdded || GetParent() is not Hud hud) return;
        _debugAdded = true;
        const string section = "Spieler";
        hud.Debug.AddLine(section, "vitals", () =>
        {
            if (_session == null) return null;
            var v = _session.Vitals;
            return string.Format(German, "Leben {0:0.0} · Sättigung {1:0.0} · Wasser {2:0.0}", v.Health, v.Food, v.Water);
        });
        hud.Debug.AddLine(section, "vitals-rate", () =>
        {
            if (_session == null) return null;
            var b = Balancing.Current;
            var v = _session.Vitals;
            float health = v.Food <= 0f || v.Water <= 0f
                ? -b.HealthLossPerSecond * 0.5f * ((v.Food <= 0f ? 1 : 0) + (v.Water <= 0f ? 1 : 0))
                : v.Food > b.HealthRegenAbove && v.Water > b.HealthRegenAbove ? b.HealthRegenPerSecond : 0f;
            return string.Format(German, "pro Minute: Sättigung −{0:0.00} · Wasser −{1:0.00} · Leben {2:+0.00;−0.00;0}",
                b.FoodPerSecond * 60f, b.WaterPerSecond * 60f, health * 60f);
        });
        hud.Debug.AddLine(section, "vitals-effects", () =>
        {
            if (_session == null) return null;
            var b = Balancing.Current;
            var v = _session.Vitals;
            bool sprint = VitalsRules.CanSprint(v, b);
            float speed = VitalsRules.SpeedFactor(v, b);
            return string.Format(German, "Rennen {0} · Tempo ×{1:0.0}", sprint ? "möglich" : "nicht möglich", speed);
        });
    }

    public override void _Ready() => AddDebugLines();
}

/// <summary>Small icon of the vitals display drawn in code: a heart (health), an apple (food) or a drop (water).</summary>
public partial class VitalsIcon : Control
{
    public enum Kind
    {
        Food,
        Water,
        Health,
    }

    public Kind IconKind { get; set; }
    public Color Tint { get; set; } = Colors.White;

    public override void _Draw()
    {
        var s = Size;
        float r = Mathf.Min(s.X, s.Y) * 0.5f;
        var c = s * 0.5f;
        var outline = new Color(0.06f, 0.05f, 0.04f, 0.9f);
        if (IconKind == Kind.Health)
        {
            // Heart: two lobes and a point (parametric heart curve).
            var heart = new Vector2[32];
            for (int i = 0; i < heart.Length; i++)
            {
                float t = i / (float)heart.Length * Mathf.Tau;
                float x = 16f * Mathf.Pow(Mathf.Sin(t), 3);
                float y = 13f * Mathf.Cos(t) - 5f * Mathf.Cos(2 * t) - 2f * Mathf.Cos(3 * t) - Mathf.Cos(4 * t);
                heart[i] = c + new Vector2(x, -y - 2f) * (r / 17f);
            }
            DrawColoredPolygon(heart, Tint);
            DrawPolyline(Close(heart), outline, 1.2f, true);
            DrawCircle(c + new Vector2(-r * 0.4f, -r * 0.3f), r * 0.14f, new Color(1, 1, 1, 0.5f));
            return;
        }
        if (IconKind == Kind.Water)
        {
            // Drop: a circle at the bottom and a point at the top.
            var pts = new Vector2[24];
            for (int i = 0; i < pts.Length; i++)
            {
                float t = i / (float)pts.Length * Mathf.Tau;
                float x = Mathf.Sin(t), y = -Mathf.Cos(t);
                float k = y < 0 ? Mathf.Pow(Mathf.Abs(Mathf.Sin(t)), 1.6f) : 1f; // narrow towards the tip
                pts[i] = c + new Vector2(x * r * 0.72f * k, y * r * (y < 0 ? 0.98f : 0.66f) + r * 0.22f);
            }
            DrawColoredPolygon(pts, Tint);
            DrawPolyline(Close(pts), outline, 1.2f, true);
            DrawCircle(c + new Vector2(-r * 0.24f, r * 0.24f), r * 0.14f, new Color(1, 1, 1, 0.55f));
            return;
        }
        // Apple: round body, a stalk and a leaf.
        var body = c + new Vector2(0, r * 0.12f);
        DrawCircle(body, r * 0.74f, outline);
        DrawCircle(body, r * 0.66f, Tint);
        DrawCircle(body + new Vector2(-r * 0.26f, -r * 0.22f), r * 0.16f, new Color(1, 1, 1, 0.45f));
        DrawLine(c + new Vector2(0, -r * 0.5f), c + new Vector2(r * 0.12f, -r * 0.95f), outline, 2f, true);
        var leaf = new[]
        {
            c + new Vector2(r * 0.1f, -r * 0.75f), c + new Vector2(r * 0.5f, -r * 1.0f),
            c + new Vector2(r * 0.8f, -r * 0.82f), c + new Vector2(r * 0.42f, -r * 0.62f),
        };
        DrawColoredPolygon(leaf, new Color(0.45f, 0.72f, 0.36f));
    }

    static Vector2[] Close(Vector2[] pts)
    {
        var closed = new Vector2[pts.Length + 1];
        pts.CopyTo(closed, 0);
        closed[^1] = pts[0];
        return closed;
    }
}
