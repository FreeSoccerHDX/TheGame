using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>0.54: what a notice is about; its shape tells it, not only its colour.</summary>
public enum NoticeSymbol
{
    /// <summary>Crossed swords, red.</summary>
    Attack,
    /// <summary>Triangle with "!", amber.</summary>
    Loss,
    /// <summary>Flag, blue: a world event.</summary>
    Event,
    /// <summary>Circle with "i", neutral.</summary>
    Hint,
}

/// <summary>0.54: the symbol of a notice, a warning line or the warning chip, drawn in code.</summary>
public partial class NoticeIcon : Control
{
    NoticeSymbol _symbol;
    bool _dim;

    public NoticeSymbol Symbol
    {
        get => _symbol;
        set { if (_symbol != value) { _symbol = value; QueueRedraw(); } }
    }

    /// <summary>Read or nothing new: the shape in grey.</summary>
    public bool Dim
    {
        get => _dim;
        set { if (_dim != value) { _dim = value; QueueRedraw(); } }
    }

    public NoticeIcon()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        Size = CustomMinimumSize = new Vector2(18, 18);
    }

    public static Color ColorOf(NoticeSymbol s) => s switch
    {
        NoticeSymbol.Attack => UiTheme.Danger.Lightened(0.3f),
        NoticeSymbol.Loss => UiTheme.Warning,
        NoticeSymbol.Event => UiTheme.AccentHover,
        _ => UiTheme.Text,
    };

    public static NoticeSymbol Of(WarningLevel level) => level switch
    {
        WarningLevel.Attack => NoticeSymbol.Attack,
        WarningLevel.Loss => NoticeSymbol.Loss,
        _ => NoticeSymbol.Hint,
    };

    public override void _Draw()
    {
        var c = Size * 0.5f;
        var color = _dim ? UiTheme.TextDim : ColorOf(_symbol);
        Vector2 At(float x, float y) => c + new Vector2(x, y);
        switch (_symbol)
        {
            case NoticeSymbol.Attack:
                foreach (float s in new[] { -1f, 1f })
                {
                    DrawLine(At(-7 * s, -8), At(5 * s, 5), color, 2.2f, true);
                    DrawLine(At(1.5f * s, 6.5f), At(6.5f * s, 1.5f), color, 2f, true); // guard
                    DrawLine(At(5 * s, 5), At(8 * s, 8), color, 2.2f, true);
                }
                break;
            case NoticeSymbol.Loss:
                DrawPolyline(new[] { At(0, -7.5f), At(8.5f, 7.5f), At(-8.5f, 7.5f), At(0, -7.5f), At(8.5f, 7.5f) }, color, 2f, true);
                DrawLine(At(0, -2.5f), At(0, 2.5f), color, 2f, true);
                DrawCircle(At(0, 5f), 1.2f, color);
                break;
            case NoticeSymbol.Event:
                DrawLine(At(-6, -8), At(-6, 8), color, 2f, true);
                DrawColoredPolygon(new[] { At(-5, -7.5f), At(8, -3.5f), At(-5, 1.5f) }, color);
                break;
            default:
                DrawArc(c, 7.5f, 0f, Mathf.Tau, 28, color, 1.8f, true);
                DrawCircle(At(0, -3.6f), 1.3f, color);
                DrawLine(At(0, -0.5f), At(0, 4.5f), color, 2f, true);
                break;
        }
    }
}

/// <summary>
/// 0.54: new warnings (WarningColumn) and world events (EventPanel) for a few seconds at the top centre, under the resource
/// bar and whatever banner stands there. At most <see cref="MaxRows"/>; the same one again counts up ("×2"). A click does what
/// a click on the warning or the event does. The time stands under the pointer and while a window covers the place; on a low
/// screen the build menu may leave no room at all: the notices wait then (the chip counts the warnings).
/// Child "Notices" of the HUD.
/// </summary>
public partial class HudNotices : Control
{
    public const int MaxRows = 3;
    /// <summary>Seconds a notice is shown, the fade at its end, and the age at which one that had to wait is dropped (the history has it).</summary>
    public const double ShownSeconds = 6, FadeSeconds = 0.6, StaleSeconds = 30;
    /// <summary>Fits between the side parts at 1280 UI units (tasks and chat, event card).</summary>
    const float RowHeight = 34, RowGap = 4, MostWidth = 420, PadLeft = 36, PadRight = 14;

    sealed class Row
    {
        public string Key, Text, Hint;
        public NoticeSymbol Symbol;
        public int Count;
        public double Left, Age;
        public Action Click;
        public Button Button;
    }

    readonly List<Row> _rows = new(); // oldest first

    /// <summary>Main: notices may show (in game, no menu over it).</summary>
    public Func<bool> Allowed { get; set; }

    public static HudNotices Find(Control hud) => hud?.GetNodeOrNull<HudNotices>("Notices");

    public static HudNotices Ensure(Control hud)
    {
        var n = Find(hud);
        if (n != null) return n;
        n = new HudNotices { Name = "Notices" };
        hud.AddChild(n);
        if (hud is Hud h) hud.MoveChild(n, h.Resources.GetIndex()); // the lists of the resource bar and the windows cover it
        else HudOrder.BelowWindows(hud, n);
        return n;
    }

    public HudNotices()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
    }

    /// <summary>Texts of the shown notices, from the top (tests).</summary>
    public IReadOnlyList<string> Texts => Shown.Select(r => r.Button.Text).ToList();
    List<Row> Shown => Visible ? _rows.FindAll(r => r.Button.Visible) : new List<Row>();
    /// <summary>Screen rectangle of notice <paramref name="index"/> from the top (empty if none).</summary>
    public Rect2 RowRect(int index) => Shown is var s && index >= 0 && index < s.Count ? s[index].Button.GetGlobalRect() : new Rect2();
    /// <summary>Lower edge of the shown notices (0 = none).</summary>
    public static float BottomOf(Control hud) => Find(hud)?.Shown is { Count: > 0 } s ? s[^1].Button.GetGlobalRect().End.Y : 0f;
    public bool HasPoint(Vector2 at) => Shown.Any(r => r.Button.GetGlobalRect().HasPoint(at));

    /// <summary>Shows a notice; one with the same <paramref name="key"/> counts up instead. <paramref name="hint"/>: what a click does.</summary>
    public void Show(string key, string text, NoticeSymbol symbol, string hint, Action click, int count = 1)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        count = Math.Max(1, count);
        var row = _rows.Find(r => r.Key == key);
        if (row == null)
        {
            // Full: the least important one goes, the oldest of them (attack, loss, event, hint).
            while (_rows.Count >= MaxRows) Remove(_rows.OrderByDescending(r => r.Symbol).First());
            row = new Row { Key = key, Symbol = symbol };
            row.Button = MakeButton(row);
            _rows.Add(row);
        }
        row.Count += count;
        (row.Text, row.Hint, row.Click, row.Left, row.Age) = (text, hint, click, ShownSeconds, 0);
        row.Button.Text = row.Count > 1 ? $"{text}  ×{row.Count}" : text;
        row.Button.TooltipText = string.IsNullOrEmpty(hint) ? text : $"{text}\n{hint}";
        Place();
    }

    public void Clear()
    {
        foreach (var r in _rows) r.Button.QueueFree();
        _rows.Clear();
    }

    /// <summary>A click on notice <paramref name="index"/> (tests too). False = no such notice.</summary>
    public bool Press(int index)
    {
        var shown = Shown;
        if (index < 0 || index >= shown.Count) return false;
        Press(shown[index]);
        return true;
    }

    void Press(Row row)
    {
        Remove(row);
        row.Click?.Invoke();
    }

    void Remove(Row row)
    {
        if (_rows.Remove(row)) row.Button.QueueFree();
    }

    Button MakeButton(Row row)
    {
        var b = HudText.Fit(new Button
        {
            FocusMode = FocusModeEnum.None,
            Alignment = HorizontalAlignment.Left,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            MouseDefaultCursorShape = CursorShape.PointingHand,
        }, 15);
        var color = NoticeIcon.ColorOf(row.Symbol);
        StyleBoxFlat Style(Color fill, float line)
        {
            var s = UiTheme.Box(fill, 8, color with { A = line }, 1, (int)PadRight, 4);
            s.ContentMarginLeft = PadLeft;
            return s;
        }
        b.AddThemeStyleboxOverride("normal", Style(UiTheme.Well with { A = 0.9f }, 0.55f));
        b.AddThemeStyleboxOverride("hover", Style(UiTheme.RowHover with { A = 0.95f }, 0.9f));
        b.AddThemeStyleboxOverride("pressed", Style(UiTheme.RowHover with { A = 0.95f }, 0.9f));
        b.AddThemeColorOverride("font_color", UiTheme.Text);
        b.AddThemeColorOverride("font_hover_color", UiTheme.Text);
        b.AddChild(new NoticeIcon { Symbol = row.Symbol, Position = new Vector2(10, (RowHeight - 18) * 0.5f) });
        b.Pressed += () => Press(row);
        AddChild(b);
        return b;
    }

    public override void _Process(double delta)
    {
        bool on = _rows.Count > 0 && Allowed?.Invoke() != false;
        if (Visible != on) Visible = on;
        if (_rows.Count == 0) return;
        if (on) Place();
        var hud = GetParent() as Control;
        var mouse = GetGlobalMousePosition();
        for (int i = _rows.Count - 1; i >= 0; i--)
        {
            var r = _rows[i];
            var rect = r.Button.GetGlobalRect();
            r.Age += delta;
            bool waits = !on || !r.Button.Visible || HudLayout.WindowIn(hud, rect) || rect.HasPoint(mouse);
            if (!waits) r.Left -= delta;
            if (r.Left <= 0 || r.Age > StaleSeconds) Remove(r);
            else r.Button.Modulate = new Color(1, 1, 1, (float)Math.Clamp(r.Left / FadeSeconds, 0, 1));
        }
    }

    void Place()
    {
        if (!IsInsideTree()) return;
        float y = TopOf(GetParent() as Control), screen = GetViewportRect().Size.X;
        // The panel of the selection and the build menu below may reach up here: the most important ones that fit.
        float floor = HudLayout.Floor((screen - MostWidth) * 0.5f, (screen + MostWidth) * 0.5f, 0f);
        int room = Math.Max(0, (int)((floor - y + RowGap) / (RowHeight + RowGap)));
        var fit = _rows.OrderBy(r => r.Symbol).Take(room).ToList();
        foreach (var r in _rows)
        {
            var b = r.Button;
            b.Visible = fit.Contains(r);
            if (!b.Visible) continue;
            float natural = b.GetThemeFont("font").GetStringSize(L.T(b.Text), HorizontalAlignment.Left, -1, b.GetThemeFontSize("font_size")).X;
            var size = new Vector2(Mathf.Min(Mathf.Ceil(natural) + PadLeft + PadRight + 2f, MostWidth), RowHeight);
            if (b.Size != size) b.Size = size;
            var at = new Vector2(Mathf.Round((screen - size.X) * 0.5f), y);
            if (b.Position != at) b.Position = at;
            y += RowHeight + RowGap;
        }
    }

    /// <summary>Below the resource bar and every banner that stands in the middle now.</summary>
    static float TopOf(Control hud)
    {
        const float gap = 8f;
        float y = 62f;
        void Below(float bottom) { if (bottom > 0) y = Mathf.Max(y, bottom + gap); }
        if (hud is Hud h) Below(h.Resources.PanelRect.End.Y);
        Below(AgeProgressBanner.BottomOf(hud));
        Below(RaidHud.BottomOf(hud));
        Below(ConnectionBanner.BottomOf(hud));
        if (hud?.GetNodeOrNull<AgeAnnouncement>("AgeAnnouncement") is { Visible: true } age) Below(age.PanelRect.End.Y);
        if (hud?.GetNodeOrNull<Control>("FreeCamera") is { Visible: true } camera) Below(camera.GetGlobalRect().End.Y);
        if (hud?.GetNodeOrNull<Control>("ClanPrompt/Panel") is { } ask && ask.IsVisibleInTree()) Below(ask.GetGlobalRect().End.Y);
        Below(hud?.GetNodeOrNull<CaveHud>("CaveHud")?.TopBottom ?? 0f);
        return Mathf.Round(y);
    }
}
