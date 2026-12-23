using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// Bottom-right list of recent pickups ("+3 Holz" with icon) and short answers to what the player just did ("Inventar
/// voll"). What belongs here and what not: the rule for messages in HudLayout49.cs.
/// </summary>
/// <remarks>
/// The control itself is a zero-size anchor point (the Hud places it); rows stack upwards from
/// its position, newest at the bottom, right-aligned. Ignores the mouse entirely.
/// </remarks>
public partial class PickupFeed : Control
{
    const int MaxRows = 6;
    /// <summary>Widest message line (UI units).</summary>
    const float MaxMessageWidth = 440;
    /// <summary>0.49: widest row with its margins (the layout keeps this strip free).</summary>
    public const float MaxWidth = MaxMessageWidth + 24;
    const double MergeWindow = 1.5;
    /// <summary>0.49: the same text again within these seconds counts up in its row ("Zu weit weg  ×3").</summary>
    public const double SameTextWindow = 5.0;
    const double Lifetime = 3.0;
    const double FadeOut = 0.6;
    const double FadeIn = 0.15;
    const double FlashTime = 0.25;

    static readonly StyleBoxFlat RowStyle = UiTheme.Box(UiTheme.Overlay, 6, new Color(1, 1, 1, 0.06f), 1, 10, 4);
    static readonly StyleBoxFlat WarningStyle = MakeWarningStyle();

    sealed class Row
    {
        public PanelContainer Panel;
        public Label Amount;
        public string Item;
        /// <summary>0.49: text of a message row, null for items.</summary>
        public string Text;
        /// <summary>Where a paid item came from ("aus dem Lager"), null for pickups.</summary>
        public string Source;
        public int Count;
        public double Born;
        public double Last;
        /// <summary>Seconds shown before it fades (longer texts stay longer).</summary>
        public double Life = Lifetime;
    }

    readonly VBoxContainer _list;
    readonly List<Row> _rows = new();
    double _now;

    public PickupFeed()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        _list = UiTheme.VBox(6);
        _list.MouseFilter = MouseFilterEnum.Ignore;
        _list.Alignment = BoxContainer.AlignmentMode.End;
        _list.SetAnchorsPreset(LayoutPreset.BottomRight);
        _list.GrowHorizontal = GrowDirection.Begin;
        _list.GrowVertical = GrowDirection.Begin;
        AddChild(_list);
    }

    /// <summary>Number of live rows (including rows hidden by MaxHeight).</summary>
    public int RowCount => _rows.Count;

    /// <summary>
    /// Height available above the anchor point. Older rows that do not fit are hidden (they keep
    /// ageing and reappear if space returns), e.g. while the inventory window sits above the feed.
    /// </summary>
    public float MaxHeight { get; set; } = float.PositiveInfinity;

    /// <summary>Number of rows currently drawn.</summary>
    public int VisibleRowCount { get; private set; }

    /// <summary>0.33 (N2): screen rectangle of the rows drawn now (empty when none; tests of the right HUD column).</summary>
    public Rect2 ShownRect
    {
        get
        {
            Rect2? r = null;
            foreach (var row in _rows)
                if (row.Panel.Visible && row.Panel.Modulate.A > 0.05f) r = r?.Merge(row.Panel.GetGlobalRect()) ?? row.Panel.GetGlobalRect();
            return r ?? new Rect2();
        }
    }

    /// <summary>What was just paid: "-12 Äste aus dem Lager", "-3 Äste aus dem Inventar".</summary>
    public void Paid(IEnumerable<PayPart> parts)
    {
        foreach (var p in parts ?? Array.Empty<PayPart>())
        {
            if (p.FromStock > 0) Add(p.Item, -p.FromStock, PayRules.TextFromStock);
            if (p.FromPack > 0) Add(p.Item, -p.FromPack, PayRules.TextFromPack);
        }
    }

    /// <summary>The rows with items as shown, oldest first ("-12 Äste aus dem Lager"; tests).</summary>
    public IEnumerable<string> ItemRows
    {
        get
        {
            foreach (var r in _rows)
                if (r.Item != null) yield return $"{AmountText(r.Count)} {ItemDatabase.NameFor(r.Item, r.Count)} {r.Source}".TrimEnd();
        }
    }

    public void Add(string itemId, int count, string source = null)
    {
        if (string.IsNullOrEmpty(itemId) || count == 0) return;

        // The same item within MergeWindow adds up in its existing row.
        for (int i = _rows.Count - 1; i >= 0; i--)
        {
            var r = _rows[i];
            if (r.Item != itemId || r.Source != source || _now - r.Last > MergeWindow || Math.Sign(r.Count) != Math.Sign(count)) continue;
            r.Count += count;
            r.Last = _now;
            r.Amount.Text = AmountText(r.Count);
            return;
        }

        var row = new Row { Item = itemId, Source = source, Count = count, Born = _now, Last = _now };
        row.Panel = NewPanel(RowStyle);
        var h = UiTheme.HBox(8);
        h.MouseFilter = MouseFilterEnum.Ignore;
        row.Panel.AddChild(h);

        var icon = new TextureRect
        {
            Texture = GameData.Icon(itemId),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = new Vector2(30, 30),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        h.AddChild(icon);
        row.Amount = UiTheme.Label(AmountText(count), 17, count > 0 ? UiTheme.Positive : UiTheme.Warning, bold: true);
        row.Amount.VerticalAlignment = VerticalAlignment.Center;
        row.Amount.MouseFilter = MouseFilterEnum.Ignore;
        h.AddChild(row.Amount);
        var name = UiTheme.Label(ItemDatabase.NameFor(itemId, count), 17, UiTheme.Text);
        name.VerticalAlignment = VerticalAlignment.Center;
        name.MouseFilter = MouseFilterEnum.Ignore;
        h.AddChild(name);
        if (source != null)
        {
            var from = UiTheme.Label(source, 15, UiTheme.TextDim);
            from.VerticalAlignment = VerticalAlignment.Center;
            from.MouseFilter = MouseFilterEnum.Ignore;
            h.AddChild(from);
        }
        Append(row);
    }

    /// <summary>0.40: the text of the newest message (tests).</summary>
    public string LastMessage { get; private set; } = "";

    /// <summary>0.49: the text rows as shown, oldest first ("Zu weit weg  ×3"; tests).</summary>
    public IEnumerable<string> MessageRows
    {
        get
        {
            foreach (var r in _rows)
                if (r.Text != null) yield return r.Amount.Text;
        }
    }

    /// <summary>Adds a text row without icon; warnings ("Inventar voll") are amber. The same text again refreshes its row.</summary>
    public void Message(string text, bool warning = false)
    {
        if (string.IsNullOrEmpty(text)) return;
        LastMessage = text;
        for (int i = _rows.Count - 1; i >= 0; i--)
        {
            var r = _rows[i];
            if (r.Text != text || _now - r.Last > SameTextWindow) continue;
            r.Count++;
            r.Last = _now;
            r.Amount.Text = $"{text}  ×{r.Count}";
            r.Amount.CustomMinimumSize = new Vector2(Mathf.Min(MaxMessageWidth, BannerText.Natural(r.Amount, r.Amount.Text)), 30);
            return;
        }
        var row = new Row { Text = text, Count = 1, Born = _now, Last = _now, Life = BannerText.Seconds(Lifetime, text) };
        row.Panel = NewPanel(warning ? WarningStyle : RowStyle);
        var label = UiTheme.Label(text, 16, warning ? UiTheme.Warning : UiTheme.Text, bold: warning);
        label.MouseFilter = MouseFilterEnum.Ignore;
        // A long message wraps instead of reaching over the screen.
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.CustomMinimumSize = new Vector2(Mathf.Min(MaxMessageWidth, BannerText.Natural(label, text)), 30);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.Panel.AddChild(label);
        row.Amount = label;
        Append(row);
    }

    /// <summary>Removes all rows at once (e.g. when leaving the world).</summary>
    public void Clear()
    {
        foreach (var r in _rows) Remove(r);
        _rows.Clear();
    }

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("ui"); // 0.15 profiler
        _now += delta;
        for (int i = _rows.Count - 1; i >= 0; i--)
        {
            var r = _rows[i];
            double age = _now - r.Last;
            float alpha = (float)Math.Min(1.0, (_now - r.Born) / FadeIn);
            if (age > r.Life) alpha = (float)Math.Min(alpha, 1.0 - (age - r.Life) / FadeOut);
            if (alpha <= 0f)
            {
                Remove(r);
                _rows.RemoveAt(i);
                continue;
            }
            // Short brightening when a row was topped up.
            float flash = r.Last > r.Born && age < FlashTime ? (float)(1.0 - age / FlashTime) * 0.35f : 0f;
            r.Panel.Modulate = new Color(1 + flash, 1 + flash, 1 + flash, alpha);
        }

        // Newest rows first until the available height is used up.
        float used = 0f, gap = _list.GetThemeConstant("separation");
        int shown = 0;
        bool full = false;
        for (int i = _rows.Count - 1; i >= 0; i--)
        {
            float h = _rows[i].Panel.GetCombinedMinimumSize().Y + (shown > 0 ? gap : 0f);
            full |= used + h > MaxHeight;
            _rows[i].Panel.Visible = !full;
            if (full) continue;
            used += h;
            shown++;
        }
        VisibleRowCount = shown;
    }

    void Append(Row row)
    {
        row.Panel.Modulate = new Color(1, 1, 1, 0);
        _list.AddChild(row.Panel);
        _rows.Add(row);
        while (_rows.Count > MaxRows)
        {
            Remove(_rows[0]);
            _rows.RemoveAt(0);
        }
    }

    void Remove(Row row)
    {
        if (row.Panel.GetParent() == _list) _list.RemoveChild(row.Panel);
        row.Panel.QueueFree();
    }

    static PanelContainer NewPanel(StyleBox style)
    {
        var p = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ShrinkEnd };
        p.AddThemeStyleboxOverride("panel", style);
        return p;
    }

    static string AmountText(int count) => count > 0 ? $"+{count}" : $"-{-count}";

    static StyleBoxFlat MakeWarningStyle()
    {
        var sb = UiTheme.Box(new Color(0.12f, 0.085f, 0.03f, 0.88f), 6, UiTheme.Warning with { A = 0.55f }, 1, 12, 4);
        sb.BorderWidthLeft = 3;
        return sb;
    }
}
