using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// 0.44 (agent C) "Einstieg": the task list (top left, folds to its title line), the first-time tip bubble below it and
/// the key bar (bottom centre). Child "Onboard44" of the HUD; fed by Main (src/Main/MainOnboard44.cs), which reads the
/// game state and the settings (Game/Onboarding44.cs). Shows only, decides nothing.
/// </summary>
public partial class Onboard44 : Control
{
    const float Left = 16, Top = 62, Width = 250, TipWidth = 300; // below the help button (WikiWindow, 14,14)
    const double TipSeconds = 16;

    readonly VBoxContainer _column;
    readonly PanelContainer _taskPanel;
    readonly Button _header;
    readonly VBoxContainer _rows;
    readonly PanelContainer _tipPanel;
    readonly Label _tipTitle, _tipText;
    readonly PanelContainer _keyBar;
    readonly RichTextLabel _keys;
    double _tipLeft;
    string _rowsKey = "";

    /// <summary>The player clicked the title line of the task list (fold or unfold).</summary>
    public event Action CollapseToggled;
    /// <summary>The tip bubble was closed (button or time).</summary>
    public event Action TipClosed;

    public static Onboard44 Find(Control hud) => hud?.GetNodeOrNull<Onboard44>("Onboard44");

    public static Onboard44 Ensure(Control hud)
    {
        var o = Find(hud);
        if (o == null)
        {
            o = new Onboard44 { Name = "Onboard44" };
            hud.AddChild(o);
        }
        return o;
    }

    // ---- tests
    public bool TasksShown => _taskPanel.Visible;
    public bool TasksCollapsed => !_rows.Visible;
    public string TasksTitle => _header.Text;
    /// <summary>Lines of the list as shown, done ones with "[x] " in front, open ones with "[ ] ".</summary>
    public List<string> TaskLines { get; } = new();
    public bool TipShown => _tipPanel.Visible;
    public string TipId { get; private set; }
    public string TipText => _tipPanel.Visible ? _tipText.Text : "";
    public bool KeyBarShown => _keyBar.Visible;
    public string KeyBarText { get; private set; } = "";
    public Rect2 TaskRect => _taskPanel.GetGlobalRect();
    public Rect2 TipRect => _tipPanel.GetGlobalRect();
    public Rect2 KeyBarRect => _keyBar.GetGlobalRect();
    /// <summary>Screen y below the shown task list and tip (0 = neither shown); the warning column starts under it.</summary>
    public float ColumnBottom => !Visible ? 0 : Mathf.Max(_taskPanel.Visible ? _taskPanel.GetGlobalRect().End.Y : 0, _tipPanel.Visible ? _tipPanel.GetGlobalRect().End.Y : 0);
    public void ClickHeader() => _header.EmitSignal(BaseButton.SignalName.Pressed);

    public Onboard44()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        _column = UiTheme.VBox(8);
        _column.MouseFilter = MouseFilterEnum.Ignore;
        _column.Position = new Vector2(Left, Top);
        AddChild(_column);

        _taskPanel = new PanelContainer { Visible = false, CustomMinimumSize = new Vector2(Width, 0), MouseFilter = MouseFilterEnum.Stop };
        _taskPanel.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(new Color(0.05f, 0.09f, 0.12f, 0.86f), 8, null, 0, 12, 8), 8, 0.3f));
        _column.AddChild(_taskPanel);
        var list = UiTheme.VBox(4);
        _taskPanel.AddChild(list);
        _header = new Button
        {
            Flat = true,
            Alignment = HorizontalAlignment.Left,
            FocusMode = FocusModeEnum.None,
            MouseDefaultCursorShape = CursorShape.PointingHand,
            TooltipText = "Klick: Liste ein- oder ausklappen",
        };
        _header.AddThemeFontOverride("font", UiTheme.Bold);
        _header.AddThemeFontSizeOverride("font_size", 15);
        _header.AddThemeColorOverride("font_color", UiTheme.Warning);
        _header.AddThemeColorOverride("font_hover_color", UiTheme.Text);
        _header.Pressed += () => CollapseToggled?.Invoke();
        list.AddChild(_header);
        _rows = UiTheme.VBox(3);
        list.AddChild(_rows);

        _tipPanel = new PanelContainer { Visible = false, CustomMinimumSize = new Vector2(TipWidth, 0), MouseFilter = MouseFilterEnum.Stop };
        _tipPanel.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(new Color(0.07f, 0.12f, 0.16f, 0.95f), 8, UiTheme.Accent with { A = 0.8f }, 2, 12, 8), 10, 0.35f));
        _column.AddChild(_tipPanel);
        var tip = UiTheme.VBox(4);
        _tipPanel.AddChild(tip);
        var head = UiTheme.HBox(8);
        tip.AddChild(head);
        _tipTitle = UiTheme.Label("", 15, UiTheme.AccentHover, bold: true);
        _tipTitle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(_tipTitle);
        var ok = new Button { Text = "OK", FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand, TooltipText = "Tipp schließen (Tipps abschalten: Optionen)" };
        ok.AddThemeFontSizeOverride("font_size", 14);
        ok.Pressed += CloseTip;
        head.AddChild(ok);
        _tipText = UiTheme.Label("", 14, UiTheme.Text);
        _tipText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _tipText.CustomMinimumSize = new Vector2(TipWidth - 24, 0);
        tip.AddChild(_tipText);

        _keyBar = new PanelContainer { Visible = false, MouseFilter = MouseFilterEnum.Ignore };
        _keyBar.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.04f, 0.08f, 0.11f, 0.72f), 8, null, 0, 12, 5));
        _keyBar.SetAnchorsPreset(LayoutPreset.CenterBottom);
        _keyBar.GrowHorizontal = GrowDirection.Both;
        _keyBar.GrowVertical = GrowDirection.Begin;
        _keyBar.OffsetBottom = -6;
        AddChild(_keyBar);
        _keys = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = true,
            AutowrapMode = TextServer.AutowrapMode.Off,
            ScrollActive = false,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _keys.AddThemeFontSizeOverride("normal_font_size", 14);
        _keys.AddThemeColorOverride("default_color", UiTheme.TextDim);
        _keyBar.AddChild(_keys);
    }

    /// <summary>A row of the task list: text, tooltip, ticked.</summary>
    public readonly record struct TaskRow(string Text, string Hint, bool Done);

    bool _collapsed, _squeezed;

    /// <summary>0.49: the strip ends at <paramref name="floor"/>: with too little room the list shows only its title.</summary>
    public void FitInto(float floor)
    {
        if (!_taskPanel.Visible || _collapsed) return;
        float rows = _rows.GetCombinedMinimumSize().Y + 4f;
        float full = ColumnBottom + (_rows.Visible ? 0f : rows);
        bool squeeze = full > floor - (_squeezed ? 24f : 0f); // some slack: no folding back and forth
        if (squeeze == _squeezed) return;
        _squeezed = squeeze;
        _rowsKey = ""; // the next ShowTasks rebuilds title and rows
        _rows.Visible = !squeeze;
        _taskPanel.ResetSize();
        _column.ResetSize();
    }

    /// <summary>Shows the list (rebuilt only when something changed).</summary>
    public void ShowTasks(IReadOnlyList<TaskRow> rows, bool collapsed)
    {
        int done = rows.Count(r => r.Done);
        string key = $"{collapsed}|" + string.Join("|", rows.Select(r => $"{r.Done}:{r.Text}:{r.Hint}"));
        _taskPanel.Visible = true;
        if (key == _rowsKey) return;
        _rowsKey = key;
        _collapsed = collapsed;
        collapsed |= _squeezed;
        _header.Text = $"{(collapsed ? "▸" : "▾")} Aufgaben {done}/{rows.Count}";
        _rows.Visible = !collapsed;
        foreach (var c in _rows.GetChildren()) c.QueueFree();
        TaskLines.Clear();
        foreach (var r in rows)
        {
            TaskLines.Add((r.Done ? "[x] " : "[ ] ") + r.Text);
            var line = UiTheme.HBox(8);
            line.MouseFilter = MouseFilterEnum.Pass;
            line.TooltipText = r.Hint;
            var box = new Panel { CustomMinimumSize = new Vector2(14, 14), SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore };
            box.AddThemeStyleboxOverride("panel", r.Done
                ? UiTheme.Box(UiTheme.Positive, 3, null, 0, 0, 0)
                : UiTheme.Box(new Color(0, 0, 0, 0.25f), 3, UiTheme.TextDim, 2, 0, 0));
            line.AddChild(box);
            var text = UiTheme.Label(r.Text, 14, r.Done ? UiTheme.TextDim : UiTheme.Text);
            text.MouseFilter = MouseFilterEnum.Ignore;
            line.AddChild(text);
            _rows.AddChild(line);
        }
    }

    public void HideTasks()
    {
        _taskPanel.Visible = false;
        _rowsKey = "";
    }

    /// <summary>Shows a tip bubble (keys resolved); it closes itself after a while.</summary>
    public void ShowTip(OnboardTipDef tip)
    {
        if (tip == null) return;
        TipId = tip.Id;
        _tipTitle.Text = "Tipp: " + tip.Title;
        _tipText.Text = KeyText.Resolve(tip.Text);
        _tipPanel.Visible = true;
        _tipLeft = TipSeconds;
    }

    public void CloseTip()
    {
        if (!_tipPanel.Visible) return;
        _tipPanel.Visible = false;
        TipClosed?.Invoke();
    }

    /// <summary>Shows the key bar with these (key, action) pairs; empty = hidden.</summary>
    public void ShowKeyBar(List<(string Key, string Action)> items)
    {
        if (items == null || items.Count == 0)
        {
            HideKeyBar();
            return;
        }
        string plain = string.Join(" · ", items.Select(i => $"{i.Key} {i.Action}"));
        _keyBar.Visible = true;
        if (plain == KeyBarText) return;
        KeyBarText = plain;
        string bright = UiTheme.Text.ToHtml(false);
        string sep = $" [color=#{UiTheme.TextDim.ToHtml(false)}80]·[/color] ";
        var sb = new StringBuilder();
        for (int i = 0; i < items.Count; i++)
        {
            if (i > 0) sb.Append(sep);
            sb.Append($"[color=#{bright}]{items[i].Key.Replace("[", "[lb]")}[/color] {items[i].Action.Replace("[", "[lb]")}");
        }
        _keys.Text = sb.ToString();
    }

    public void HideKeyBar()
    {
        _keyBar.Visible = false;
        KeyBarText = "";
    }

    public override void _Process(double delta)
    {
        if (!_tipPanel.Visible) return;
        _tipLeft -= delta;
        if (_tipLeft <= 0) CloseTip();
    }
}
