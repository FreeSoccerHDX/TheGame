using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// 0.44 (agent C) "Einstieg": the task list (top left, folds to its title line; 0.49: the chapter of the age, the next open
/// tasks, the first one with its hint and "Zeig mir"), the first-time tip bubble below it and the key bar (bottom centre). Child "Onboard44" of the HUD; fed by Main (src/Main/MainOnboard44.cs), which reads the
/// game state and the settings (Game/Onboarding44.cs). Shows only, decides nothing.
/// </summary>
public partial class Onboard44 : Control
{
    const float Left = 16, Top = 62, Width = 300; // below the help button (WikiWindow, 14,14)
    /// <summary>With the mouse captured (cave, first person) nobody can press "OK": the bubble closes itself after this long.</summary>
    const double CapturedTipSeconds = 25;

    readonly VBoxContainer _column;
    readonly PanelContainer _taskPanel;
    readonly Button _header;
    readonly VBoxContainer _rows;
    readonly PanelContainer _tipPanel;
    readonly Label _tipTitle, _tipText;
    readonly Button _tipOk;
    Button _showMe;
    readonly PanelContainer _keyBar;
    readonly RichTextLabel _keys;
    double _tipLeft;
    string _rowsKey = "";

    /// <summary>The player clicked the title line of the task list (fold or unfold).</summary>
    public event Action CollapseToggled;
    /// <summary>0.49: "Zeig mir" or a click on a task: its id.</summary>
    public event Action<string> TaskChosen;
    /// <summary>The player closed the tip bubble with "OK" (or could not, <see cref="CapturedTipSeconds"/>): its id.</summary>
    public event Action<string> TipConfirmed;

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
    /// <summary>0.49: the hint under the first open task ("" = none shown).</summary>
    public string HintText { get; private set; } = "";
    /// <summary>0.49: screen rectangles of "Zeig mir" and of the tip's "OK".</summary>
    public Rect2 ShowMeRect => _showMe != null && IsInstanceValid(_showMe) && _showMe.IsVisibleInTree() ? _showMe.GetGlobalRect() : new Rect2();
    public Rect2 TipOkRect => _tipPanel.Visible ? _tipOk.GetGlobalRect() : new Rect2();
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

        _tipPanel = new PanelContainer { Visible = false, CustomMinimumSize = new Vector2(Width, 0), MouseFilter = MouseFilterEnum.Stop };
        _tipPanel.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(new Color(0.07f, 0.12f, 0.16f, 0.95f), 8, UiTheme.Accent with { A = 0.8f }, 2, 12, 8), 10, 0.35f));
        _column.AddChild(_tipPanel);
        var tip = UiTheme.VBox(4);
        _tipPanel.AddChild(tip);
        var head = UiTheme.HBox(8);
        tip.AddChild(head);
        _tipTitle = UiTheme.Label("", 15, UiTheme.AccentHover, bold: true);
        _tipTitle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(_tipTitle);
        _tipOk = new Button { Text = "OK", FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand, TooltipText = "Tipp schließen (Tipps abschalten: Optionen)" };
        _tipOk.AddThemeFontSizeOverride("font_size", 14);
        _tipOk.Pressed += ConfirmTip;
        head.AddChild(_tipOk);
        _tipText = UiTheme.Label("", 14, UiTheme.Text);
        _tipText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _tipText.CustomMinimumSize = new Vector2(Width - 24, 0);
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

    /// <summary>A row of the task list: id, text, hint, ticked.</summary>
    public readonly record struct TaskRow(string Id, string Text, string Hint, bool Done);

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

    /// <summary>Shows the list (rebuilt only when something changed); the title names the age and counts its whole chapter.</summary>
    public void ShowTasks(IReadOnlyList<TaskRow> rows, string age, int done, int total, bool collapsed)
    {
        string key = $"{collapsed}|{age}|{done}/{total}|" + string.Join("|", rows.Select(r => $"{r.Done}:{r.Text}:{r.Hint}"));
        _taskPanel.Visible = true;
        if (key == _rowsKey) return;
        _rowsKey = key;
        _collapsed = collapsed;
        collapsed |= _squeezed;
        _header.Text = $"{(collapsed ? "▸" : "▾")} Aufgaben {done}/{total} · {age}";
        _rows.Visible = !collapsed;
        foreach (var c in _rows.GetChildren()) c.QueueFree();
        TaskLines.Clear();
        HintText = "";
        _showMe = null;
        foreach (var r in rows)
        {
            TaskLines.Add((r.Done ? "[x] " : "[ ] ") + r.Text);
            var line = UiTheme.HBox(8);
            line.MouseFilter = MouseFilterEnum.Pass;
            line.TooltipText = r.Done ? "" : r.Hint;
            if (!r.Done)
            {
                line.MouseDefaultCursorShape = CursorShape.PointingHand;
                line.GuiInput += e =>
                {
                    if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;
                    line.AcceptEvent();
                    TaskChosen?.Invoke(r.Id);
                };
            }
            var box = new Panel { CustomMinimumSize = new Vector2(14, 14), SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore };
            box.AddThemeStyleboxOverride("panel", r.Done
                ? UiTheme.Box(UiTheme.Positive, 3, null, 0, 0, 0)
                : UiTheme.Box(new Color(0, 0, 0, 0.25f), 3, UiTheme.TextDim, 2, 0, 0));
            line.AddChild(box);
            var text = UiTheme.Label(r.Text, 14, r.Done ? UiTheme.TextDim : UiTheme.Text);
            text.MouseFilter = MouseFilterEnum.Ignore;
            text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            line.AddChild(text);
            _rows.AddChild(line);
            if (!r.Done && HintText.Length == 0 && r.Hint.Length > 0) AddHint(r);
        }
    }

    /// <summary>0.49: how to do the first open task, always readable, with "Zeig mir".</summary>
    void AddHint(TaskRow r)
    {
        HintText = r.Hint;
        var indent = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        indent.AddThemeConstantOverride("margin_left", 22);
        indent.AddThemeConstantOverride("margin_bottom", 4);
        var col = UiTheme.VBox(4);
        col.MouseFilter = MouseFilterEnum.Ignore;
        indent.AddChild(col);
        var hint = UiTheme.Label(r.Hint, 14, UiTheme.TextDim);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        hint.CustomMinimumSize = new Vector2(Width - 46, 0);
        hint.MouseFilter = MouseFilterEnum.Ignore;
        col.AddChild(hint);
        _showMe = new Button { Text = "Zeig mir", FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand, SizeFlagsHorizontal = SizeFlags.ShrinkBegin, TooltipText = "Öffnet das passende Fenster oder zeigt den Ort" };
        _showMe.AddThemeFontSizeOverride("font_size", 14);
        _showMe.Pressed += () => TaskChosen?.Invoke(r.Id);
        col.AddChild(_showMe);
        _rows.AddChild(indent);
    }

    public void HideTasks()
    {
        _taskPanel.Visible = false;
        _rowsKey = "";
    }

    /// <summary>Shows a tip bubble (keys resolved); it stays until the player closes it.</summary>
    public void ShowTip(OnboardTipDef tip)
    {
        if (tip == null) return;
        TipId = tip.Id;
        _tipTitle.Text = "Tipp: " + tip.Title;
        _tipText.Text = KeyText.Resolve(tip.Text);
        _tipPanel.Visible = true;
        _tipLeft = CapturedTipSeconds;
    }

    /// <summary>Hides the bubble; the tip does not count as read (world left, tips switched off).</summary>
    public void CloseTip() => _tipPanel.Visible = false;

    /// <summary>"OK": the tip was read.</summary>
    public void ConfirmTip()
    {
        if (!_tipPanel.Visible) return;
        _tipPanel.Visible = false;
        TipConfirmed?.Invoke(TipId);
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
        if (!_tipPanel.Visible || Input.MouseMode != Input.MouseModeEnum.Captured) return;
        _tipLeft -= delta;
        if (_tipLeft <= 0) ConfirmTip();
    }
}
