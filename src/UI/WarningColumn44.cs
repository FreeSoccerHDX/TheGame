using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// 0.44 (agent D): the warning column at the left screen edge (the right one holds the minimap, the event card and the
/// feed). A header "Warnungen · 2 neu" and below it the newest unread warnings (at most <see cref="CollapsedRows"/>);
/// 0.49: with nothing new only a small warning sign. A click on it opens the whole history (WarningLog, newest first, at
/// most 30, scrolls) and marks it read. The column ends above the chat, long lines wrap.
/// A click on a line jumps the camera there (Main.JumpToWarning) and marks it read. Hidden while the history is empty.
/// Fed by Main (MainWarnings44.cs) from the events and worker states the game has anyway; no popups of its own.
/// Child "Warnings" of the HUD.
/// </summary>
public partial class WarningColumn : Control
{
    public const float Left = 12, Top = 62, Width = 300;
    /// <summary>0.49: height with the header and one line.</summary>
    public const float LeastHeight = 72;
    public const int CollapsedRows = 3;

    readonly PanelContainer _panel;
    readonly Button _header;
    readonly ScrollContainer _scroll;
    readonly VBoxContainer _rows;
    readonly List<(Button Button, WarningEntry Entry)> _shown = new();
    int _builtVersion = -1;
    bool _builtExpanded;

    public WarningLog Log { get; } = new();
    /// <summary>The whole history is open.</summary>
    public bool Expanded { get; private set; }
    /// <summary>Main: jump to a warning's place.</summary>
    public Action<WarningEntry> Jump { get; set; }
    /// <summary>Main: the column may show (in game, no menu over it).</summary>
    public Func<bool> Allowed { get; set; }

    public static WarningColumn Ensure(Control hud)
    {
        var c = hud.GetNodeOrNull<WarningColumn>("Warnings");
        if (c == null)
        {
            c = new WarningColumn { Name = "Warnings" };
            hud.AddChild(c);
            HudOrder.BelowWindows(hud, c); // windows cover the column
        }
        return c;
    }

    public static WarningColumn Find(Control hud) => hud?.GetNodeOrNull<WarningColumn>("Warnings");

    public WarningColumn()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Stop, Position = new Vector2(Left, Top) };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.04f, 0.08f, 0.11f, 0.72f), 8, new Color(1, 1, 1, 0.06f), 1, 6, 6));
        AddChild(_panel);
        var col = UiTheme.VBox(4);
        _panel.AddChild(col);
        _header = Row("", true);
        _header.Pressed += Toggle;
        _header.Draw += DrawSign;
        col.AddChild(_header);
        // 0.52.1: the place of the scroll bar is always kept: it made the lines narrower, they wrapped, the list grew, the bar went again …
        _scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, VerticalScrollMode = ScrollContainer.ScrollMode.Reserve,
            CustomMinimumSize = new Vector2(Width, 0),
        };
        col.AddChild(_scroll);
        _rows = UiTheme.VBox(2);
        _rows.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _scroll.AddChild(_rows);
        Visible = false;
    }

    static Button Row(string text, bool header)
    {
        var b = new Button
        {
            Text = text,
            Alignment = HorizontalAlignment.Left,
            FocusMode = FocusModeEnum.None,
            CustomMinimumSize = new Vector2(Width, 26),
            MouseDefaultCursorShape = CursorShape.PointingHand,
        };
        HudText.Fit(b, 14);
        if (header) b.AddThemeFontOverride("font", UiTheme.Bold);
        else b.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        b.AddThemeStyleboxOverride("normal", UiTheme.Box(header ? new Color(0, 0, 0, 0) : UiTheme.RowBg, 5, null, 0, 8, 3));
        b.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.RowBgHover, 5, null, 0, 8, 3));
        b.AddThemeStyleboxOverride("pressed", UiTheme.Box(UiTheme.RowBgHover, 5, null, 0, 8, 3));
        return b;
    }

    // ---------------------------------------------------------------- tests and Main

    public string HeaderText => Visible ? _header.Text : "";
    /// <summary>Texts of the lines shown now (newest first).</summary>
    public IReadOnlyList<string> RowTexts => Visible ? _shown.Select(s => s.Button.Text).ToList() : new List<string>();
    public Rect2 PanelRect => Visible && _panel.Visible ? _panel.GetGlobalRect() : new Rect2();
    /// <summary>Screen rect of the shown line <paramref name="index"/> (empty if none).</summary>
    public Rect2 RowRect(int index) => Visible && index >= 0 && index < _shown.Count ? _shown[index].Button.GetGlobalRect() : new Rect2();

    /// <summary>Opens or closes the whole history (opening marks everything read).</summary>
    public void Toggle()
    {
        Expanded = !Expanded;
        if (Expanded) Log.MarkAllRead();
        Rebuild();
    }

    /// <summary>A click on the shown line <paramref name="index"/>: jump there and mark it read. False = no such line.</summary>
    public bool PressRow(int index)
    {
        if (index < 0 || index >= _shown.Count) return false;
        Press(_shown[index].Entry);
        return true;
    }

    void Press(WarningEntry e)
    {
        Log.MarkRead(e.Id);
        if (e.HasPlace) Jump?.Invoke(e);
        Rebuild();
    }

    // ---------------------------------------------------------------- display

    public override void _Process(double delta)
    {
        bool on = Log.Entries.Count > 0 && Allowed?.Invoke() != false;
        if (Visible != on) Visible = on;
        if (!on) return;
        if (_builtVersion != Log.Version || _builtExpanded != Expanded) Rebuild();
        PlaceBelowTasks();
        // Under a long tip on a small screen there may be no room for even one line: they come back when the tip closes.
        bool room = SignOnly || HudLayout.LeftFloor <= 0 || _panel.Position.Y + LeastHeight <= HudLayout.LeftFloor + 1f;
        if (_panel.Visible != room) _panel.Visible = room;
        SizeScroll(); // the room follows the task list, the chat and the panels below; a wrapped line grows a frame later
    }

    /// <summary>The top of the panel: <see cref="Top"/>, or below the task list and tip (Onboard44, top left) while they reach further down.</summary>
    public float PanelTop => _panel.Position.Y;

    void PlaceBelowTasks()
    {
        float top = Top;
        float bottom = Onboard44.Find(GetParent() as Control)?.ColumnBottom ?? 0;
        if (bottom > 0) top = Mathf.Max(Top, (GetGlobalTransform().AffineInverse() * new Vector2(0, bottom)).Y + 8);
        if (Mathf.IsEqualApprox(_panel.Position.Y, top)) return;
        _panel.Position = new Vector2(Left, top);
    }

    /// <summary>The lines scroll within 45 % of the screen and end above the chat (HudLayout.WarningsFloor); one line always fits.</summary>
    void SizeScroll()
    {
        float h = GetViewportRect().Size.Y;
        float head = 12f + _header.GetCombinedMinimumSize().Y + 4f; // margins, header, gap
        float max = Mathf.Max(28f, Mathf.Min(h * 0.45f, HudLayout.WarningsFloor - _panel.Position.Y - head));
        var want = new Vector2(Width, Mathf.Ceil(Mathf.Min(_rows.GetCombinedMinimumSize().Y, max)));
        if (_scroll.CustomMinimumSize != want) _scroll.CustomMinimumSize = want;
        var size = _panel.GetCombinedMinimumSize();
        if (_panel.Size != size) _panel.Size = size;
    }

    /// <summary>0.49: nothing new and folded: the header is only the sign.</summary>
    public bool SignOnly { get; private set; }

    void DrawSign()
    {
        if (!SignOnly) return;
        var c = _header.Size * 0.5f;
        var color = _header.IsHovered() ? UiTheme.Text : UiTheme.TextDim;
        _header.DrawPolyline(new[] { c + new Vector2(0, -9), c + new Vector2(10, 8), c + new Vector2(-10, 8), c + new Vector2(0, -9), c + new Vector2(10, 8) }, color, 2f, true);
        _header.DrawLine(c + new Vector2(0, -3), c + new Vector2(0, 2.5f), color, 2f, true);
        _header.DrawCircle(c + new Vector2(0, 5.2f), 1.3f, color);
    }

    void Rebuild()
    {
        _builtVersion = Log.Version;
        _builtExpanded = Expanded;
        foreach (var (b, _) in _shown) b.QueueFree();
        _shown.Clear();
        int unread = Log.Unread;
        SignOnly = !Expanded && unread == 0;
        _header.Text = SignOnly ? "" : WarningRules.Title + (unread > 0 ? $" · {unread} neu" : "") + (Expanded ? "  ▴" : "  ▾");
        _header.CustomMinimumSize = SignOnly ? new Vector2(34, 28) : new Vector2(Width, 26);
        _header.TooltipText = SignOnly ? "Nichts Neues. Klicken: frühere Warnungen zeigen" : Expanded ? "Klicken: einklappen" : "Klicken: alle Warnungen zeigen";
        _header.QueueRedraw();
        _header.AddThemeColorOverride("font_color", unread > 0 ? UiTheme.Warning : UiTheme.TextDim);
        var list = Expanded ? Log.Entries : Log.Entries.Where(e => !e.Read).Take(CollapsedRows);
        foreach (var e in list)
        {
            string time = string.IsNullOrEmpty(e.Clock) ? "" : e.Clock + "  ";
            var b = Row(time + e.Label, false);
            var color = WarningRules.IsDanger(e.Kind) ? new Color(1f, 0.55f, 0.48f) : UiTheme.Warning;
            if (e.Read) color = UiTheme.TextDim;
            b.AddThemeColorOverride("font_color", color);
            b.AddThemeColorOverride("font_hover_color", UiTheme.Text);
            b.TooltipText = e.HasPlace ? $"{e.Label}\nKlicken: dorthin schauen" : e.Label;
            var entry = e;
            b.Pressed += () => Press(entry);
            _rows.AddChild(b);
            _shown.Add((b, e));
        }
        _scroll.Visible = _shown.Count > 0;
        _scroll.ScrollVertical = 0;
        SizeScroll();
    }
}
