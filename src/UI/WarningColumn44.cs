using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// 0.44 (agent D): the warning column at the left screen edge (the right one holds the minimap, the event card and the
/// feed). A header "Warnungen · 2 neu" and below it the newest unread warnings (at most <see cref="CollapsedRows"/>);
/// a click on the header opens the whole history (WarningLog, newest first, at most 30, scrolls) and marks it read.
/// A click on a line jumps the camera there (Main.JumpToWarning) and marks it read. Hidden while the history is empty.
/// Fed by Main (MainWarnings44.cs) from the events and worker states the game has anyway; no popups of its own.
/// Child "Warnings" of the HUD.
/// </summary>
public partial class WarningColumn : Control
{
    public const float Left = 12, Top = 170, Width = 300;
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
        _header.TooltipText = "Klicken: alle Warnungen zeigen oder einklappen";
        col.AddChild(_header);
        _scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, CustomMinimumSize = new Vector2(Width, 0) };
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
            ClipText = true,
            CustomMinimumSize = new Vector2(Width, header ? 26 : 24),
            MouseDefaultCursorShape = CursorShape.PointingHand,
        };
        b.AddThemeFontSizeOverride("font_size", header ? 13 : 12);
        if (header) b.AddThemeFontOverride("font", UiTheme.Bold);
        b.AddThemeStyleboxOverride("normal", UiTheme.Box(header ? new Color(0, 0, 0, 0) : UiTheme.RowBg, 5, null, 0, 8, 3));
        b.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.RowBgHover, 5, null, 0, 8, 3));
        b.AddThemeStyleboxOverride("pressed", UiTheme.Box(UiTheme.RowBgHover, 5, null, 0, 8, 3));
        return b;
    }

    // ---------------------------------------------------------------- tests and Main

    public string HeaderText => Visible ? _header.Text : "";
    /// <summary>Texts of the lines shown now (newest first).</summary>
    public IReadOnlyList<string> RowTexts => Visible ? _shown.Select(s => s.Button.Text).ToList() : new List<string>();
    public Rect2 PanelRect => Visible ? _panel.GetGlobalRect() : new Rect2();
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
        SizeScroll();
    }

    /// <summary>The history scrolls within 45 % of the screen, and not past its lower edge.</summary>
    void SizeScroll()
    {
        float h = GetViewportRect().Size.Y;
        float max = Mathf.Max(80f, Mathf.Min(h * 0.45f, h - _panel.Position.Y - 70f));
        _scroll.CustomMinimumSize = new Vector2(Width, Mathf.Min(_shown.Count * 26f, max));
        _panel.Size = Vector2.Zero; // shrink to the content
    }

    void Rebuild()
    {
        _builtVersion = Log.Version;
        _builtExpanded = Expanded;
        foreach (var (b, _) in _shown) b.QueueFree();
        _shown.Clear();
        int unread = Log.Unread;
        _header.Text = $"{WarningRules.Title}" + (unread > 0 ? $" · {unread} neu" : "") + (Expanded ? "  ▴" : $"  ▾ ({Log.Entries.Count})");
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
        SizeScroll();
    }
}
