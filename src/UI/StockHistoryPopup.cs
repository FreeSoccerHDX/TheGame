using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox.UI;

/// <summary>
/// 0.36 store history (src/Game/StockHistory.cs): a small window of the town centre, opened with "Lager-Verlauf" in the
/// <see cref="VillageWindow"/>. A ware of the stockpile ("Ware"), the window 5 / 10 / 60 min, the curve of its amount
/// (one point every 10 s, the axis with minimum and maximum) and a summary line. While open it asks the server every
/// 10 s (StockHistoryCommand) and draws what comes back (StockHistoryEvent); without the research "Lagerbuch" it says
/// how to get it. Child of the village window, placed over its panel; closes with it.
/// </summary>
public partial class StockHistoryPopup : PanelContainer
{
    static readonly Color Line = new(0.45f, 0.78f, 0.52f);

    readonly OptionButton _ware;
    readonly Button[] _windows;
    readonly Graph _graph;
    readonly Label _summary, _locked;
    readonly List<string> _keys = new();
    WorldSession _session;
    IGameActions _actions;
    string _item = "item.wood";
    int _minutes = StockHistoryRules.Windows[0];
    double _poll;
    string _keySignature;

    /// <summary>The last series shown (tests).</summary>
    public IReadOnlyList<int> Values => _graph.Values;
    /// <summary>The ware and window shown (tests).</summary>
    public string Item => _item;
    public int Minutes => _minutes;
    /// <summary>Series received so far (tests).</summary>
    public int Received { get; private set; }
    public string SummaryText => _summary.Text;
    public bool IsOpen => Visible;
    /// <summary>Screen rectangle of a named control ("Window_60", "Ware", "Close"), tests.</summary>
    public Rect2 ButtonRect(string name) => FindChild(name, true, false) is Control c && c.IsVisibleInTree() ? c.GetGlobalRect() : new Rect2();

    public StockHistoryPopup()
    {
        Name = "StockHistory";
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, Line with { A = 0.45f }, 1, 0, 0), 18, 0.5f));
        var margin = CraftingStyle.Quiet(UiTheme.Margin(18, 12, 16, 16));
        AddChild(margin);
        var col = CraftingStyle.Quiet(UiTheme.VBox(10));
        margin.AddChild(col);

        var header = CraftingStyle.Quiet(UiTheme.HBox(10));
        col.AddChild(header);
        var title = CraftingStyle.Text("Lager-Verlauf", 22, UiTheme.Text, bold: true);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(title);
        var close = UiTheme.Button("×", 34, 34, 22);
        close.Name = "Close";
        close.FocusMode = FocusModeEnum.None;
        close.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0, 0, 0, 0), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(new Color(1, 1, 1, 0.08f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.Pressed += Close;
        header.AddChild(close);

        var row = CraftingStyle.Quiet(UiTheme.HBox(8));
        col.AddChild(row);
        row.AddChild(CraftingStyle.Text("Ware:", 15, UiTheme.TextDim));
        _ware = new OptionButton { Name = "Ware", CustomMinimumSize = new Vector2(240, 32), FocusMode = FocusModeEnum.None };
        _ware.TooltipText = "Welche Ware des Dorflagers gezeigt wird";
        _ware.ItemSelected += i =>
        {
            if (i >= 0 && i < _keys.Count) Show(_keys[(int)i], _minutes);
        };
        row.AddChild(_ware);
        var spacer = new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
        row.AddChild(spacer);
        _windows = StockHistoryRules.Windows.Select(m =>
        {
            var b = CraftingStyle.SmallButton($"{m} min", 76, 32, 14);
            b.Name = $"Window_{m}";
            b.ToggleMode = true;
            b.TooltipText = $"Die letzten {m} Minuten zeigen";
            b.Pressed += () => Show(_item, m);
            row.AddChild(b);
            return b;
        }).ToArray();

        _graph = new Graph { Name = "Graph", CustomMinimumSize = new Vector2(640, 240) };
        col.AddChild(_graph);
        _summary = CraftingStyle.Text("", 14, UiTheme.Text);
        _summary.Name = "Summary";
        _summary.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _summary.CustomMinimumSize = new Vector2(640, 0);
        col.AddChild(_summary);
        _locked = CraftingStyle.Text(StockHistoryRules.TextLocked + ".", 14, UiTheme.Warning);
        _locked.Name = "Locked";
        _locked.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _locked.CustomMinimumSize = new Vector2(640, 0);
        col.AddChild(_locked);
        var hint = CraftingStyle.Text($"Alle {StockHistoryRules.SampleSeconds} s schreibt das Lagerbuch auf, was im Lager liegt (höchstens 60 Minuten; nach dem Laden einer Welt beginnt es neu). Clanmitglieder sehen dasselbe Lager.", 12, UiTheme.TextDim);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        hint.CustomMinimumSize = new Vector2(640, 0);
        col.AddChild(hint);
        UpdateButtons();
    }

    public void Bind(WorldSession session)
    {
        if (ReferenceEquals(_actions, session?.Actions) && ReferenceEquals(_session, session)) return;
        if (_actions != null) _actions.EventReceived -= OnEvent;
        _session = session;
        _actions = session?.Actions;
        if (_actions != null) _actions.EventReceived += OnEvent;
    }

    public override void _ExitTree()
    {
        if (_actions != null) _actions.EventReceived -= OnEvent;
        _actions = null;
    }

    public void PlaceOver(Rect2 panel, Vector2 screen)
    {
        var size = GetCombinedMinimumSize();
        Size = size;
        var pos = new Vector2(panel.Position.X + (panel.Size.X - size.X) / 2, panel.Position.Y + 56);
        pos.X = Mathf.Clamp(pos.X, 8, Math.Max(8, screen.X - size.X - 8));
        pos.Y = Mathf.Clamp(pos.Y, 8, Math.Max(8, screen.Y - size.Y - 8));
        Position = pos.Round();
    }

    public void Open()
    {
        if (Visible) return;
        Visible = true;
        AudioManager.Play(Sfx.InventoryOpen);
        _keySignature = null;
        Request();
    }

    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        AudioManager.Play(Sfx.InventoryClose);
    }

    public void Toggle()
    {
        if (Visible) Close();
        else Open();
    }

    /// <summary>Shows a ware and window (buttons, tests) and asks the server at once.</summary>
    public void Show(string item, int minutes)
    {
        _item = string.IsNullOrEmpty(item) ? _item : item;
        _minutes = StockHistoryRules.Window(minutes);
        UpdateButtons();
        _graph.Set(new List<int>(), _minutes);
        Request();
    }

    void UpdateButtons()
    {
        for (int i = 0; i < _windows.Length; i++) _windows[i].SetPressedNoSignal(StockHistoryRules.Windows[i] == _minutes);
    }

    bool Unlocked => StockHistoryRules.Unlocked(_session?.Tech?.Of(VillageRules.LocalTeam));

    void Request()
    {
        _poll = StockHistoryRules.SampleSeconds;
        if (!Unlocked) return;
        _actions?.Send(new StockHistoryCommand(_item, _minutes));
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        bool unlocked = Unlocked;
        _locked.Visible = !unlocked;
        _graph.Visible = _summary.Visible = _ware.Visible = unlocked;
        foreach (var b in _windows) b.Visible = unlocked;
        if (!unlocked) return;
        RefreshWares();
        _poll -= delta;
        if (_poll <= 0) Request();
    }

    /// <summary>The ware list follows the stockpile keys (Nahrung first, then the items by name).</summary>
    void RefreshWares()
    {
        var stock = _session?.Village?.Of(VillageRules.LocalTeam);
        var keys = new List<string> { VillageRules.Food };
        if (stock != null)
            keys.AddRange(stock.Keys.Where(k => k != VillageRules.Food && k != VillageRules.Water && ItemDatabase.Get(k) != null)
                .OrderBy(k => ItemDatabase.NameOf(k), StringComparer.CurrentCulture));
        if (!keys.Contains(_item)) keys.Add(_item);
        string sig = string.Join(",", keys);
        if (sig == _keySignature) return;
        _keySignature = sig;
        _keys.Clear();
        _keys.AddRange(keys);
        _ware.Clear();
        foreach (var k in keys) _ware.AddItem(VillageRules.NameOf(k));
        _ware.Select(Math.Max(0, _keys.IndexOf(_item)));
    }

    void OnEvent(GameEvent e)
    {
        if (e is not StockHistoryEvent h || h.Item != _item || h.Minutes != _minutes) return;
        Received++;
        _graph.Set(h.Values ?? new List<int>(), h.Minutes);
        _summary.Text = StockHistoryRules.Summary(VillageRules.NameOf(h.Item), h.Values ?? new List<int>(), h.Minutes);
    }

    /// <summary>The curve: amount over time, the newest value on the right, the window's whole width on the x axis.</summary>
    partial class Graph : Control
    {
        List<int> _values = new();
        int _minutes = 5;
        public IReadOnlyList<int> Values => _values;

        public void Set(List<int> values, int minutes)
        {
            _values = values;
            _minutes = minutes;
            QueueRedraw();
        }

        public override void _Draw()
        {
            var font = ThemeDB.FallbackFont;
            var r = new Rect2(Vector2.Zero, Size);
            DrawRect(r, new Color(0.05f, 0.08f, 0.10f, 0.9f));
            const float left = 52, right = 12, top = 12, bottom = 26;
            var plot = new Rect2(left, top, Size.X - left - right, Size.Y - top - bottom);
            DrawRect(plot, new Color(1, 1, 1, 0.12f), false, 1f);
            int min = _values.Count > 0 ? _values.Min() : 0, max = _values.Count > 0 ? _values.Max() : 1;
            if (max == min)
            {
                max += 1;
                min = Math.Max(0, min - 1);
            }
            for (int i = 0; i <= 4; i++)
            {
                float y = plot.Position.Y + plot.Size.Y * i / 4f;
                DrawLine(new Vector2(plot.Position.X, y), new Vector2(plot.End.X, y), new Color(1, 1, 1, 0.06f));
                int v = (int)Math.Round(max - (max - min) * i / 4.0);
                if (font != null) DrawString(font, new Vector2(4, y + 5), v.ToString(), HorizontalAlignment.Right, left - 10, 12, UiTheme.TextDim);
            }
            if (font != null)
            {
                DrawString(font, new Vector2(plot.Position.X, Size.Y - 6), $"vor {_minutes} min", HorizontalAlignment.Left, -1, 12, UiTheme.TextDim);
                DrawString(font, new Vector2(plot.End.X - 40, Size.Y - 6), "jetzt", HorizontalAlignment.Right, 40, 12, UiTheme.TextDim);
            }
            int slots = StockHistoryRules.SamplesIn(_minutes);
            if (_values.Count == 0) return;
            var pts = new Vector2[_values.Count];
            for (int i = 0; i < _values.Count; i++)
            {
                int slot = slots - _values.Count + i; // the newest sample sits at the right edge
                float x = plot.Position.X + plot.Size.X * (slots <= 1 ? 1f : slot / (float)(slots - 1));
                float y = plot.End.Y - plot.Size.Y * (float)((_values[i] - min) / (double)(max - min));
                pts[i] = new Vector2(x, y);
            }
            if (pts.Length == 1) DrawCircle(pts[0], 3f, Line);
            else DrawPolyline(pts, Line, 2f, true);
            DrawCircle(pts[^1], 3.5f, Line.Lightened(0.3f));
        }
    }
}
