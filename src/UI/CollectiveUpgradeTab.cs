using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.40: the town centre's tab "Ausbauten" (research "Bauplanung", rules in CollectiveUpgrades.cs). Left a table of everything
/// the team can upgrade, grouped by building type, upgrade line and level: what it brings, how many there are, the cost of
/// one, for how many the stockpile lasts, and a stepper for the number. Right the sum against the stockpile with "Ausbauen"
/// and the upgrades under way (running, waiting) with "Abbrechen". Self-contained: the VillageWindow only creates it, calls
/// <see cref="Show"/> while it is visible and passes the commands on. Rows are kept and reused, so it stays cheap with
/// hundreds of buildings (one pass over them per second).
/// </summary>
public partial class CollectiveUpgradeTab : HBoxContainer
{
    const float SideWidth = 262;
    /// <summary>Most running/waiting upgrades listed one by one.</summary>
    const int MaxListed = 30;

    readonly Action<GameCommand> _send;
    readonly Label _locked, _empty, _sumTitle, _hint, _runTitle;
    readonly ScrollContainer _scroll;
    readonly VBoxContainer _rows, _main, _side, _running;
    readonly GridContainer _sum;
    readonly Button _start, _clear, _cancelAll;
    readonly Dictionary<(string, string, int), Row> _byKey = new();
    readonly Dictionary<(string, string, int), int> _chosen = new();
    readonly Dictionary<long, (HBoxContainer Box, Label Text, Button Cancel)> _runRows = new();
    List<UpgradeGroup> _groups = new();
    List<BuildCost> _total = new();
    WorldSession _session;
    int _team;

    sealed class Row
    {
        public PanelContainer Box;
        public Label Title, Effect, Cost, Pays, Count;
        public Button Less, More, More5, Max;
        public UpgradeGroup Group;
        public int MaxCount;
    }

    public CollectiveUpgradeTab(Action<GameCommand> send)
    {
        _send = send;
        Name = "PageUpgrades";
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeConstantOverride("separation", 12);

        _locked = CraftingStyle.Text("", 15, UiTheme.Warning);
        _locked.Name = "Locked";
        _locked.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _locked.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _locked.Text = CollectiveRules.TextLocked + ".\n\nDann wählst du hier, wie viele Gebäude jeder Art ausgebaut werden. Das Material kommt aus dem Dorflager, "
            + "die Arbeiter bauen eins nach dem anderen aus – die nächsten am Dorfzentrum zuerst.";
        AddChild(_locked);

        _main = CraftingStyle.Quiet(UiTheme.VBox(6));
        _main.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        AddChild(_main);
        _main.AddChild(CraftingStyle.Text("Was kann ausgebaut werden?", 15, UiTheme.AccentHover, bold: true));
        _empty = CraftingStyle.Text("Im Moment gibt es nichts auszubauen.", 14, UiTheme.TextDim);
        _main.AddChild(_empty);
        _scroll = new ScrollContainer { Name = "Rows", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, VerticalScrollMode = ScrollContainer.ScrollMode.Reserve, MouseFilter = MouseFilterEnum.Pass, SizeFlagsVertical = SizeFlags.ExpandFill };
        _main.AddChild(_scroll);
        _rows = CraftingStyle.Quiet(UiTheme.VBox(4));
        _rows.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _scroll.AddChild(_rows);

        var sideScroll = new ScrollContainer { Name = "Side", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, VerticalScrollMode = ScrollContainer.ScrollMode.Reserve, MouseFilter = MouseFilterEnum.Pass, SizeFlagsVertical = SizeFlags.ExpandFill };
        sideScroll.CustomMinimumSize = new Vector2(SideWidth + 12, 0);
        AddChild(sideScroll);
        _side = CraftingStyle.Quiet(UiTheme.VBox(8));
        _side.CustomMinimumSize = new Vector2(SideWidth, 0);
        _side.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        sideScroll.AddChild(_side);
        var sumCol = Section(_side);
        _sumTitle = CraftingStyle.Text("", 15, UiTheme.Text, bold: true);
        sumCol.AddChild(_sumTitle);
        _sum = UiTables.Table(null, 14);
        sumCol.AddChild(_sum);
        _hint = CraftingStyle.Text("", 12, UiTheme.Warning);
        _hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _hint.CustomMinimumSize = new Vector2(SideWidth - 26, 0);
        sumCol.AddChild(_hint);
        var buttons = CraftingStyle.Quiet(UiTheme.HBox(6));
        sumCol.AddChild(buttons);
        _start = CraftingStyle.SmallButton("Ausbauen", 130, 34, 15);
        _start.Name = "Start";
        _start.TooltipText = "Das Material wird im Dorflager reserviert, dein Rucksack bleibt unberührt.\nDie Arbeiter holen es und bauen eins nach dem anderen aus:\ndie nächsten am Dorfzentrum zuerst.";
        _start.Pressed += Start;
        buttons.AddChild(_start);
        _clear = CraftingStyle.SmallButton("Leeren", 0, 34, 13);
        _clear.Name = "Clear";
        _clear.TooltipText = "Auswahl zurücksetzen";
        _clear.Pressed += () =>
        {
            _chosen.Clear();
            Click();
        };
        buttons.AddChild(_clear);

        var runCol = Section(_side);
        _runTitle = CraftingStyle.Text("", 14, UiTheme.Text, bold: true);
        runCol.AddChild(_runTitle);
        _cancelAll = CraftingStyle.SmallButton("Wartende abbrechen", 0, 28, 13);
        _cancelAll.Name = "CancelQueued";
        _cancelAll.TooltipText = "Alle wartenden Ausbauten abbrechen. Das Material kommt zurück ins Dorflager.";
        _cancelAll.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        _cancelAll.Pressed += () =>
        {
            _send(new CollectiveUpgradeCommand(null, CancelQueued: true));
            Click();
        };
        runCol.AddChild(_cancelAll);
        _running = CraftingStyle.Quiet(UiTheme.VBox(3));
        runCol.AddChild(_running);
    }

    static VBoxContainer Section(Control parent)
    {
        var box = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
        box.AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        parent.AddChild(box);
        var col = CraftingStyle.Quiet(UiTheme.VBox(6));
        box.AddChild(col);
        return col;
    }

    // ---------------------------------------------------------------- tests

    public bool Locked => _locked.Visible;
    public string LockedText => _locked.Text;
    public Button StartButton => _start;
    public Button CancelQueuedButton => _cancelAll;
    public string SumText => _sumTitle.Text + " | " + UiTables.PlainOf(_sum).Replace('\n', ' ');
    public string HintText => _hint.Visible ? _hint.Text : "";
    public string RunningText => _runTitle.Text;
    public int RowCount => _byKey.Values.Count(r => r.Box.Visible);
    /// <summary>The row of a building type, line and level: title, cost, "reicht für", number and its buttons (null = not shown).</summary>
    public (string Title, string Cost, string Pays, int Count, int Max, Button Less, Button More, Button MaxButton, Control Box)? RowOf(string def, string kind, int done) =>
        _byKey.TryGetValue((def, kind, done), out var r) && r.Box.Visible
            ? (r.Title.Text, r.Cost.Text, r.Pays.Text, _chosen.GetValueOrDefault((def, kind, done)), r.MaxCount, r.Less, r.More, r.Max, r.Box) : null;
    public void ScrollTo(Control row) => _scroll.EnsureControlVisible(row);

    // ---------------------------------------------------------------- content

    int Stock(string item) => _session?.Village?.Count(_team, item) ?? 0;

    List<UpgradeOrder> Orders(UpgradeGroup except = null) =>
        _groups.Where(g => g != except && _chosen.GetValueOrDefault(g.Key) > 0).Select(g => new UpgradeOrder(g.Def, g.Kind, g.Done, _chosen[g.Key])).ToList();

    public void Show(WorldSession session, int team)
    {
        _session = session;
        _team = team;
        bool open = CollectiveRules.Unlocked(session?.Tech?.Of(team));
        _locked.Visible = !open;
        _main.Visible = open;
        ((Control)_side.GetParent()).Visible = open;
        if (!open || session?.Buildings == null) return;
        int storeMax = StoreRules.MaxLevelFor(session.Tech?.Modifier(team, StoreRules.KeyLevels) ?? 0);
        _groups = CollectiveRules.Groups(session.Buildings.All, team, storeMax, session.Changes?.Seed ?? 0, TechRules.AgeIndex(session.Tech?.Of(team)));
        Refresh();
    }

    void Refresh()
    {
        var keys = _groups.Select(g => g.Key).ToHashSet();
        foreach (var key in _chosen.Keys.Where(k => !keys.Contains(k)).ToList()) _chosen.Remove(key);
        foreach (var (key, row) in _byKey) row.Box.Visible = keys.Contains(key);
        _empty.Visible = _groups.Count == 0;
        for (int i = 0; i < _groups.Count; i++)
        {
            var g = _groups[i];
            if (!_byKey.TryGetValue(g.Key, out var row)) _byKey[g.Key] = row = NewRow(g.Key);
            if (row.Box.GetIndex() != i) _rows.MoveChild(row.Box, i);
            row.Group = g;
            string name = BuildingDatabase.Get(g.Def)?.Name ?? g.Def;
            row.Title.Text = $"{g.Buildings.Count} × {name} · {(g.Kind == null ? "" : UpgradeLines.NameOf(g.Kind) + " ")}{CollectiveRules.LevelText(g.Kind, g.Done)}";
            row.Effect.Text = CollectiveRules.EffectText(g);
            row.Cost.Text = "Je: " + UpgradeRules.CostText(g.Cost);
            if (_chosen.GetValueOrDefault(g.Key) > g.Buildings.Count) _chosen[g.Key] = g.Buildings.Count; // some are gone or under way
            int n = _chosen.GetValueOrDefault(g.Key);
            row.MaxCount = CollectiveRules.MaxCount(_groups, g, Orders(except: g), Stock);
            int pays = CollectiveRules.Affordable(g.Cost, Stock);
            row.Pays.Text = pays >= g.Buildings.Count ? "Lager reicht für alle" : $"Lager reicht für {pays}";
            row.Pays.AddThemeColorOverride("font_color", pays > 0 ? UiTheme.TextDim : CraftingStyle.Missing);
            row.Count.Text = n.ToString();
            row.Count.AddThemeColorOverride("font_color", n > 0 ? UiTheme.AccentHover : UiTheme.TextDim);
            row.Less.Disabled = n <= 0;
            row.More.Disabled = row.More5.Disabled = n >= row.MaxCount;
            row.Max.Disabled = n == row.MaxCount;
            row.Max.TooltipText = row.MaxCount > 0 ? $"So viele wie möglich: {row.MaxCount}" : "Dafür reicht das Material im Dorflager nicht.";
        }
        var orders = Orders();
        _total = CollectiveRules.Total(_groups, orders);
        int count = orders.Sum(o => o.Count);
        _sumTitle.Text = count == 0 ? "Wähle links, was ausgebaut wird" : count == 1 ? "1 Ausbau kostet" : $"{count} Ausbauten kosten";
        UiTables.Fill(_sum, _total.Select(c => new TableRow(VillageRules.NameOf(c.Item), $"{c.Amount} von {Stock(c.Item)}", Stock(c.Item) >= c.Amount ? RowTone.Good : RowTone.Bad)));
        string missing = CollectiveRules.Missing(_total, Stock);
        _start.Disabled = count == 0 || missing != null;
        _clear.Visible = count > 0;
        var jobs = _session.Village?.JobsOf(_team);
        bool noBuild = JobRules.Priority(jobs, JobCategory.Build) <= 0, noCarry = JobRules.Priority(jobs, JobCategory.Transport) <= 0;
        _hint.Text = missing ?? (noBuild || noCarry ? $"{(noBuild && noCarry ? "„Bauen“ und „Transport“ stehen" : noBuild ? "„Bauen“ steht" : "„Transport“ steht")} auf „Aus“ (Reiter „Arbeit“): Niemand baut daran." : "");
        _hint.Visible = _hint.Text.Length > 0;
        ShowRunning();
    }

    void ShowRunning()
    {
        var list = _session.Buildings.All.Where(b => b.Upgrade != null && b.Construction == null && VillageRules.TeamOf(b) == _team)
            .OrderBy(b => b.UpgradeQueue).ThenBy(b => b.Id).ToList();
        int waiting = list.Count(CollectiveRules.Queued);
        _runTitle.Text = list.Count == 0 ? "Keine Ausbauten unterwegs" : $"{list.Count - waiting} im Bau" + (waiting > 0 ? $", {waiting} warten" : "");
        _cancelAll.Visible = waiting > 0;
        var shown = list.Take(MaxListed).ToList();
        foreach (var id in _runRows.Keys.Where(id => shown.All(b => b.Id != id)).ToList())
        {
            _runRows[id].Box.QueueFree();
            _running.RemoveChild(_runRows[id].Box);
            _runRows.Remove(id);
        }
        for (int i = 0; i < shown.Count; i++)
        {
            var b = shown[i];
            var def = BuildingDatabase.Get(b.Def);
            if (!_runRows.TryGetValue(b.Id, out var row)) _runRows[b.Id] = row = NewRunRow(b.Id);
            if (row.Box.GetIndex() != i) _running.MoveChild(row.Box, i);
            string state = CollectiveRules.Queued(b) ? "wartet" : UpgradeSupplyRules.AnyMissing(b) ? "Material kommt" : $"{(int)(UpgradeRules.Progress(b, def) * 100)} %";
            row.Text.Text = $"{def?.Name ?? b.Def}, {UpgradeLines.StepText(b)}: {state}";
            string missing = UpgradeSupplyRules.MissingText(b);
            row.Text.TooltipText = missing.Length > 0 ? $"{UpgradeSupplyRules.TextMissing}: {missing}" : "";
        }
    }

    (HBoxContainer, Label, Button) NewRunRow(long id)
    {
        var box = CraftingStyle.Quiet(UiTheme.HBox(4));
        var text = CraftingStyle.Text("", 12, UiTheme.TextDim);
        text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        text.CustomMinimumSize = new Vector2(SideWidth - 64, 0);
        text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        text.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        text.MouseFilter = MouseFilterEnum.Pass;
        box.AddChild(text);
        var cancel = CraftingStyle.SmallButton("×", 28, 24, 14);
        cancel.TooltipText = "Diesen Ausbau abbrechen. Das Material kommt zurück ins Dorflager.";
        cancel.Pressed += () =>
        {
            _send(new UpgradeBuildingCommand(id, Cancel: true));
            Click();
        };
        box.AddChild(cancel);
        _running.AddChild(box);
        return (box, text, cancel);
    }

    Row NewRow((string, string, int) key)
    {
        var row = new Row { Box = new PanelContainer { MouseFilter = MouseFilterEnum.Pass } };
        row.Box.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.10f, 0.175f, 0.225f), 6, new Color(1, 1, 1, 0.06f), 1, 10, 5));
        _rows.AddChild(row.Box);
        var line = CraftingStyle.Quiet(UiTheme.HBox(8));
        row.Box.AddChild(line);
        var texts = CraftingStyle.Quiet(UiTheme.VBox(0));
        texts.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        line.AddChild(texts);
        Label Wrapped(int size, Color color, bool bold = false)
        {
            var l = CraftingStyle.Text("", size, color, bold);
            l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            texts.AddChild(l);
            return l;
        }
        row.Title = Wrapped(14, UiTheme.Text, bold: true);
        row.Effect = Wrapped(12, UiTheme.AccentHover);
        row.Cost = Wrapped(12, UiTheme.TextDim);
        var right = CraftingStyle.Quiet(UiTheme.VBox(2));
        right.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        line.AddChild(right);
        var stepper = CraftingStyle.Quiet(UiTheme.HBox(3));
        right.AddChild(stepper);
        Button Step(string text, float width, Func<int, int> next)
        {
            var b = CraftingStyle.SmallButton(text, width, 28, 13);
            b.Pressed += () =>
            {
                int n = Math.Clamp(next(_chosen.GetValueOrDefault(key)), 0, row.MaxCount);
                if (n > 0) _chosen[key] = n;
                else _chosen.Remove(key);
                Click();
            };
            stepper.AddChild(b);
            return b;
        }
        row.Less = Step("−", 28, n => n - 1);
        row.Count = CraftingStyle.Text("0", 16, UiTheme.Text, bold: true);
        row.Count.CustomMinimumSize = new Vector2(32, 0);
        row.Count.HorizontalAlignment = HorizontalAlignment.Center;
        row.Count.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        stepper.AddChild(row.Count);
        row.More = Step("+", 28, n => n + 1);
        row.More5 = Step("+5", 32, n => n + 5);
        row.Max = Step("Max", 42, _ => int.MaxValue);
        row.Pays = CraftingStyle.Text("", 12, UiTheme.TextDim);
        row.Pays.HorizontalAlignment = HorizontalAlignment.Right;
        right.AddChild(row.Pays);
        return row;
    }

    void Start()
    {
        var orders = Orders();
        if (orders.Count == 0) return;
        _send(new CollectiveUpgradeCommand(orders));
        _chosen.Clear();
        Click();
    }

    void Click()
    {
        AudioManager.Play(Sfx.UiClick);
        if (_session != null) Show(_session, _team);
    }
}
