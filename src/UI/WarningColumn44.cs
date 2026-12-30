using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// 0.44 (agent D): the warnings. 0.54: a new one is told for a few seconds at the top centre (<see cref="HudNotices"/>); what
/// stays is a chip right of the help button: the symbol of the worst unread warning and their number. A click on it opens the
/// history at the left edge below the tasks (WarningLog, newest first, at most 30, scrolls) and marks it read.
/// A click on a notice or a line jumps the camera there (Main.JumpToWarning) and marks it read. No chip while the history is
/// empty. Fed by Main (MainWarnings44.cs) from the events and worker states the game has anyway. Child "Warnings" of the HUD.
/// </summary>
public partial class WarningColumn : Control
{
    public const float Left = 12, Top = 62, Width = 300;
    /// <summary>0.49: height of the history with one line.</summary>
    public const float LeastHeight = 72;
    /// <summary>0.54: the chip, right of the help button (WikiWindow, 14,14, 34 wide).</summary>
    const float ChipLeft = 54, ChipTop = 14, ChipHeight = 34;

    readonly Button _chip;
    readonly NoticeIcon _chipIcon;
    readonly PanelContainer _panel;
    readonly Button _header;
    readonly ScrollContainer _scroll;
    readonly VBoxContainer _rows;
    readonly List<(Button Button, WarningEntry Entry)> _shown = new();
    int _builtVersion = -1;
    bool _builtExpanded;

    public WarningLog Log { get; } = new();
    /// <summary>The history is open.</summary>
    public bool Expanded { get; private set; }
    /// <summary>Main: jump to a warning's place.</summary>
    public Action<WarningEntry> Jump { get; set; }
    /// <summary>Main: the chip and the history may show (in game, no menu over it).</summary>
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

        _chip = new Button { Name = "Chip", FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand, Position = new Vector2(ChipLeft, ChipTop) };
        HudText.Fit(_chip, 15);
        _chip.AddThemeFontOverride("font", UiTheme.Bold);
        _chip.Pressed += Toggle;
        _chipIcon = new NoticeIcon { Position = new Vector2(9, (ChipHeight - 18) * 0.5f) };
        _chip.AddChild(_chipIcon);
        AddChild(_chip);

        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Stop, Position = new Vector2(Left, Top), Visible = false };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.Box(UiTheme.Field with { A = 0.86f }, 8, UiTheme.Line(0.06f), 1, 6, 6));
        AddChild(_panel);
        var col = UiTheme.VBox(4);
        _panel.AddChild(col);
        _header = Row(WarningRules.Title + "  ▴", 8, new Color(0, 0, 0, 0));
        _header.AddThemeFontOverride("font", UiTheme.Bold);
        _header.TooltipText = "Klicken: einklappen";
        _header.Pressed += Toggle;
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

    static Button Row(string text, float padLeft, Color fill)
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
        StyleBoxFlat Style(Color c)
        {
            var s = UiTheme.Box(c, 5, null, 0, 8, 3);
            s.ContentMarginLeft = padLeft;
            return s;
        }
        b.AddThemeStyleboxOverride("normal", Style(fill));
        b.AddThemeStyleboxOverride("hover", Style(UiTheme.RowHover with { A = 0.9f }));
        b.AddThemeStyleboxOverride("pressed", Style(UiTheme.RowHover with { A = 0.9f }));
        return b;
    }

    // ---------------------------------------------------------------- tests and Main

    /// <summary>What the chip says when the mouse is over it ("Warnungen · 2 neu").</summary>
    public string HeaderText => Visible ? _chip.TooltipText : "";
    /// <summary>Texts of the lines of the open history (newest first; none while it is closed).</summary>
    public IReadOnlyList<string> RowTexts => Visible ? _shown.Select(s => s.Button.Text).ToList() : new List<string>();
    /// <summary>The open history (empty while closed).</summary>
    public Rect2 PanelRect => Visible && _panel.Visible ? _panel.GetGlobalRect() : new Rect2();
    public Rect2 ChipRect => Visible ? _chip.GetGlobalRect() : new Rect2();
    /// <summary>Screen rect of the shown line <paramref name="index"/> (empty if none).</summary>
    public Rect2 RowRect(int index) => Visible && index >= 0 && index < _shown.Count ? _shown[index].Button.GetGlobalRect() : new Rect2();

    /// <summary>Opens or closes the history (opening marks everything read).</summary>
    public void Toggle()
    {
        Expanded = !Expanded;
        if (Expanded) Log.MarkAllRead();
        Rebuild();
    }

    /// <summary>0.54: a new game (or test): no warnings, nothing told yet, closed.</summary>
    public void Reset()
    {
        Log.Clear();
        _told.Clear();
        _statesTold.Clear();
        HudNotices.Find(GetParent() as Control)?.Clear();
        Expanded = false;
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

    // ---------------------------------------------------------------- notices (0.54)

    readonly Dictionary<long, (int Count, double Time)> _told = new();
    readonly Dictionary<string, double> _statesTold = new();
    int _toldVersion = -1;

    /// <summary>
    /// Every unread line that is new or happened again becomes a notice. A lasting state (full store, no way) comes and goes with
    /// every worker: at most one notice per <see cref="WarningRules.ShownSeconds"/>.
    /// </summary>
    void TellNew()
    {
        if (_toldVersion == Log.Version) return;
        _toldVersion = Log.Version;
        var notices = HudNotices.Ensure(GetParent() as Control);
        for (int i = Log.Entries.Count - 1; i >= 0; i--) // the oldest first
        {
            var e = Log.Entries[i];
            _told.TryGetValue(e.Id, out var t);
            if (t.Count == e.Count && t.Time == e.Time) continue;
            _told[e.Id] = (e.Count, e.Time);
            if (e.Read) continue;
            string key = e.Kind + "|" + e.Text;
            if (WarningRules.IsState(e.Kind))
            {
                if (_statesTold.TryGetValue(key, out double last) && e.Time - last < WarningRules.ShownSeconds) continue;
                _statesTold[key] = e.Time;
            }
            notices.Show(key, e.Text, NoticeIcon.Of(WarningRules.LevelOf(e.Kind)), e.HasPlace ? TextLook : "", () => Press(e), WarningRules.IsState(e.Kind) ? 1 : e.Count - t.Count);
        }
        foreach (long id in _told.Keys.Where(id => Log.Get(id) == null).ToList()) _told.Remove(id);
    }

    const string TextLook = "Klicken: dorthin schauen";

    // ---------------------------------------------------------------- display

    public override void _Process(double delta)
    {
        TellNew();
        bool on = Log.Entries.Count > 0 && Allowed?.Invoke() != false;
        if (Visible != on) Visible = on;
        if (!on) return;
        if (_builtVersion != Log.Version || _builtExpanded != Expanded) Rebuild();
        if (!Expanded) return;
        PlaceBelowTasks();
        // Under a long tip on a small screen there may be no room for even one line: they come back when the tip closes.
        bool room = HudLayout.LeftFloor <= 0 || _panel.Position.Y + LeastHeight <= HudLayout.LeftFloor + 1f;
        if (_panel.Visible != room) _panel.Visible = room;
        SizeScroll(); // the room follows the task list, the chat and the panels below; a wrapped line grows a frame later
    }

    /// <summary>The top of the history: <see cref="Top"/>, or below the task list and tip (Onboard44, top left) while they reach further down.</summary>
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

    void ShowChip()
    {
        int unread = Log.Unread;
        var level = unread > 0 ? Log.Entries.Where(e => !e.Read).Min(e => WarningRules.LevelOf(e.Kind)) : WarningLevel.Loss;
        _chipIcon.Symbol = NoticeIcon.Of(level);
        _chipIcon.Dim = unread == 0;
        var color = NoticeIcon.ColorOf(_chipIcon.Symbol);
        _chip.Text = unread > 0 ? unread.ToString() : "";
        _chip.TooltipText = WarningRules.Title + (unread > 0 ? $" · {unread} neu" : "");
        _chip.AddThemeColorOverride("font_color", color);
        _chip.AddThemeColorOverride("font_hover_color", color);
        StyleBoxFlat Style(Color fill)
        {
            var s = UiTheme.Box(fill, 8, unread > 0 ? color with { A = 0.6f } : UiTheme.Line(0.08f), 1, 9, 4);
            s.ContentMarginLeft = 33;
            return s;
        }
        _chip.AddThemeStyleboxOverride("normal", Style(UiTheme.Field with { A = 0.8f }));
        _chip.AddThemeStyleboxOverride("hover", Style(UiTheme.RowHover with { A = 0.95f }));
        _chip.AddThemeStyleboxOverride("pressed", Style(UiTheme.RowHover with { A = 0.95f }));
        _chip.CustomMinimumSize = new Vector2(36, ChipHeight);
        _chip.Size = unread > 0 ? _chip.GetCombinedMinimumSize() : new Vector2(36, ChipHeight);
    }

    void Rebuild()
    {
        _builtVersion = Log.Version;
        _builtExpanded = Expanded;
        foreach (var (b, _) in _shown) b.QueueFree();
        _shown.Clear();
        ShowChip();
        if (!Expanded)
        {
            _panel.Visible = false;
            return;
        }
        foreach (var e in Log.Entries)
        {
            string time = string.IsNullOrEmpty(e.Clock) ? "" : e.Clock + "  ";
            var b = Row(time + e.Label, 32, UiTheme.Row with { A = 0.72f });
            b.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            b.AddChild(new NoticeIcon { Symbol = NoticeIcon.Of(WarningRules.LevelOf(e.Kind)), Position = new Vector2(7, 4) });
            b.AddThemeColorOverride("font_color", e.Read ? UiTheme.TextDim : UiTheme.Text);
            b.AddThemeColorOverride("font_hover_color", UiTheme.Text);
            b.TooltipText = e.HasPlace ? $"{e.Label}\n{TextLook}" : e.Label;
            var entry = e;
            b.Pressed += () => Press(entry);
            _rows.AddChild(b);
            _shown.Add((b, e));
        }
        _scroll.ScrollVertical = 0;
        SizeScroll();
    }
}
