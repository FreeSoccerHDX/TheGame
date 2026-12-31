using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// The if-then rules of the team (IntelligenceRules, level 4) as a small window of the town centre, opened with the button
/// "Arbeiterregeln" of the <see cref="VillageWindow"/>. Top: the team's level and what it means; then one row per rule –
/// "Wenn [Holz] [&lt;] [20] [%] → [Vorrang] [Holz] [Sehr hoch]" with its state (aktiv / wartet) and "×"; below the buttons
/// that add a rule from a template. A subject or action shows only the fields it needs. Every change raises
/// <see cref="Changed"/> with the whole edited list; the village window sends SetWorkerRulesCommand and the rows follow the
/// synced state (WorkerRulesEvent), so everybody sees the same. Child of the village window, closes with it.
/// </summary>
public partial class WorkerRulesPopup : PanelContainer, INeedsMouse
{
    static readonly Color Leader = new(0.56f, 0.71f, 0.94f);
    static readonly string[] ActionKeys = IntelligenceRules.Actions;
    static readonly string[] ActionNames = { "Priorität", "mindestens", "höchstens", "Trupp", "pausieren", "weiter betreiben", "Alarm" };
    static readonly string[] CategoryNames = Enumerable.Range(0, JobRules.CategoryCount).Select(c => JobRules.NameOf((JobCategory)c)).ToArray();

    readonly Label _level, _levelInfo, _empty;
    readonly VBoxContainer _rows;
    readonly Button _addStock, _addSquad, _addWorkers, _addPause, _own;
    readonly Control _ownBox, _ownAdd;
    readonly Dictionary<string, (CheckButton Switch, Label State)> _presets = new();
    bool _ownOpen;
    static List<BuildingDef> _workplaces;
    static List<BuildingDef> Workplaces => _workplaces ??= BuildingDatabase.All.Where(IntelligenceRules.CanPause).OrderBy(d => d.Name).ToList();
    List<WorkerRule> _rules = new();
    WorkerRulesData _shown;
    string _signature;
    bool _enabled;

    /// <summary>The player edited the rules: the whole new list.</summary>
    public event Action<List<WorkerRule>> Changed;

    public bool IsOpen => Visible;
    /// <summary>Text of the level line and the rows (tests).</summary>
    public string Text => string.Join(" | ", new[] { _level.Text }.Concat(_rows.GetChildren().OfType<Control>().Select(RowText)));
    /// <summary>Screen rectangle of a named button ("AddStock", "AddWorkers", "AddSquad", "AddPause", "Own", "Preset_alarm", "Remove_0", "Close"), tests.</summary>
    public Rect2 ButtonRect(string name) => FindChild(name, true, false) is Control c && c.IsVisibleInTree() ? c.GetGlobalRect() : new Rect2();
    /// <summary>Number of rule rows shown (tests).</summary>
    public int RowCount => _rows.GetChildCount();

    public WorkerRulesPopup()
    {
        Name = "WorkerRules";
        Visible = false;
        MouseFilter = MouseFilterEnum.Stop;
        AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, Leader with { A = 0.45f }, 1, 0, 0), 18, 0.5f));
        var margin = CraftingStyle.Quiet(UiTheme.Margin(18, 12, 16, 16));
        AddChild(margin);
        var col = CraftingStyle.Quiet(UiTheme.VBox(10));
        margin.AddChild(col);

        var header = CraftingStyle.Quiet(UiTheme.HBox(10));
        col.AddChild(header);
        var title = CraftingStyle.Text("Arbeiterregeln", 22, UiTheme.Text, bold: true);
        header.AddChild(title);
        header.AddChild(new HelpDot { Text = Help, SizeFlagsVertical = SizeFlags.ShrinkCenter }); // 0.54: instead of a paragraph at the end
        header.AddChild(CraftingStyle.Quiet(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill }));
        var close = UiTheme.Button("×", 34, 34, 22);
        close.Name = "Close";
        close.FocusMode = FocusModeEnum.None;
        close.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0, 0, 0, 0), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Line(0.08f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.Pressed += Close;
        header.AddChild(close);

        _level = CraftingStyle.Text("", 16, Leader, bold: true);
        _level.Name = "Level";
        _level.MouseFilter = MouseFilterEnum.Pass; // 0.54: what the level means is its tooltip
        col.AddChild(_level);
        _levelInfo = CraftingStyle.Text(IntelligenceRules.TextNeedsRules, 13, UiTheme.Warning);
        _levelInfo.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _levelInfo.CustomMinimumSize = new Vector2(760, 0);
        col.AddChild(_levelInfo);

        var ready = new PanelContainer { MouseFilter = MouseFilterEnum.Pass, CustomMinimumSize = new Vector2(760, 0) };
        ready.AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        col.AddChild(ready);
        var presets = CraftingStyle.Quiet(UiTheme.VBox(6));
        ready.AddChild(presets);
        foreach (var p in RulePresets.All) presets.AddChild(PresetRow(p));

        _own = CraftingStyle.SmallButton("", 0, 30, 14);
        _own.Name = "Own";
        _own.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        _own.Pressed += () => ShowOwn(!_ownOpen);
        col.AddChild(_own);

        var box = new PanelContainer { MouseFilter = MouseFilterEnum.Pass, CustomMinimumSize = new Vector2(760, 0) };
        box.AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        col.AddChild(box);
        var inner = CraftingStyle.Quiet(UiTheme.VBox(8));
        box.AddChild(inner);
        _rows = CraftingStyle.Quiet(UiTheme.VBox(6));
        _rows.Name = "Rows";
        inner.AddChild(_rows);
        _empty = CraftingStyle.Text("Noch keine Regeln.", 14, UiTheme.TextDim);
        inner.AddChild(_empty);

        var add = CraftingStyle.Quiet(UiTheme.HBox(8));
        col.AddChild(add);
        _addStock = AddButton("AddStock", "+ Vorratsregel", "Wenn Holz < 50, dann Priorität Holz: Sehr hoch",
            () => new WorkerRule { Subject = "item.wood", Below = true, Amount = 50, Action = IntelligenceRules.ActionPriority, Category = "wood", Value = JobRules.VeryHigh });
        _addSquad = AddButton("AddSquad", "+ Trupp", "Wenn Nahrung < 50, dann ein Trupp von 2 Arbeitern für Nahrung",
            () => new WorkerRule { Subject = VillageRules.Food, Below = true, Amount = 50, Action = IntelligenceRules.ActionSquad, Category = "food", Value = 2 });
        _addWorkers = AddButton("AddWorkers", "+ Arbeiterzahl", "Im Winter mindestens 2 Arbeiter beim Holz",
            () => new WorkerRule { Subject = IntelligenceRules.Season, Param = SeasonRules.Winter.ToString(), Below = false, Amount = 0, Action = IntelligenceRules.ActionLeast, Category = "wood", Value = 2 });
        _addPause = AddButton("AddPause", "+ Betriebspause", "Wenn Holz < 20 %, dann pausiert die Köhlerei",
            () => new WorkerRule { Subject = "item.wood", Below = true, Percent = true, Amount = 20, Action = IntelligenceRules.ActionPause, Building = SmeltRules.Kiln });
        foreach (var b in new[] { _addStock, _addWorkers, _addSquad, _addPause }) add.AddChild(b);
        (_ownBox, _ownAdd) = (box, add);
        ShowOwn(false);
    }

    /// <summary>0.54: a ready-made rule: switch, name, what it does, whether it works right now.</summary>
    Control PresetRow(RulePreset p)
    {
        var row = CraftingStyle.Quiet(UiTheme.HBox(10));
        var check = new CheckButton { Name = $"Preset_{p.Key}", Text = p.Name, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(230, 30) };
        check.AddThemeFontSizeOverride("font_size", 15);
        check.Toggled += on => Raise(RulePresets.Switch(p, _rules, on));
        row.AddChild(check);
        var info = CraftingStyle.Text(p.Info, 13, UiTheme.TextDim);
        info.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(info);
        var state = CraftingStyle.Text("", 13, UiTheme.Positive, bold: true);
        state.CustomMinimumSize = new Vector2(50, 0);
        row.AddChild(state);
        _presets[p.Key] = (check, state);
        return row;
    }

    /// <summary>0.54: folds the player's own if-then rules out or in.</summary>
    public void ShowOwn(bool open)
    {
        _ownOpen = open;
        _ownBox.Visible = _ownAdd.Visible = open;
        OwnText();
    }

    void OwnText()
    {
        int own = RulePresets.OwnCount(_rules);
        _own.Text = (own == 0 ? "Eigene Regeln" : $"Eigene Regeln ({own})") + (_ownOpen ? " ▴" : " ▾");
    }

    const string Help = "Eine Vorratsregel gibt nach, wenn der Vorrat 10 % über der Schwelle liegt.\nSpätere Regeln gehen vor.\n% = Anteil am Lagerplatz dieser Ware";

    Button AddButton(string name, string text, string tip, Func<WorkerRule> make)
    {
        var b = CraftingStyle.SmallButton(text, 0, 30, 14);
        b.Name = name;
        b.TooltipText = tip;
        b.Pressed += () =>
        {
            if (RulePresets.OwnCount(_rules) >= IntelligenceRules.MaxOwnRules) return;
            var list = _rules.Select(r => r.Clone()).ToList();
            list.Add(make());
            Raise(list);
        };
        return b;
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

    /// <summary>Shows the synced state; rows are rebuilt only when it changed (a click is never lost to a refresh).</summary>
    public void ShowState(WorkerRulesData data, bool enabled)
    {
        data ??= new WorkerRulesData();
        int level = data.Level;
        string sig = $"{level}|{enabled}|{data.RuleAlarm}|{string.Join(",", data.Active ?? new List<int>())}|"
                     + string.Join(";", (data.Rules ?? new List<WorkerRule>()).Select(r => $"{r.Subject},{r.Param},{r.Below},{r.Amount},{r.Percent},{r.Action},{r.Category},{r.Building},{r.Value}"));
        if (sig == _signature) return;
        _signature = sig;
        _shown = data;
        _enabled = enabled;
        _rules = (data.Rules ?? new List<WorkerRule>()).Where(r => r != null).Select(r => r.Clone()).ToList();
        _level.Text = $"Arbeiter-{IntelligenceRules.LevelText(level)}" + (data.RuleAlarm ? " · Alarm durch Regel" : "");
        _level.TooltipText = IntelligenceRules.Description(level);
        _levelInfo.Visible = level < IntelligenceRules.ProgramLevel;
        foreach (var c in _rows.GetChildren())
        {
            _rows.RemoveChild(c); // out at once: the new rows reuse the names
            c.QueueFree();
        }
        var hidden = RulePresets.Hidden(_rules);
        int own = 0;
        for (int i = 0; i < _rules.Count; i++)
            if (!hidden[i]) _rows.AddChild(Row(i, ++own, _rules[i], data, level));
        _empty.Visible = own == 0;
        foreach (var p in RulePresets.All)
        {
            var (check, state) = _presets[p.Key];
            bool on = RulePresets.IsOn(p, _rules);
            check.SetPressedNoSignal(on);
            check.Disabled = !enabled || level < IntelligenceRules.ProgramLevel;
            state.Text = on && level >= IntelligenceRules.ProgramLevel && RulePresets.IsActive(p, data) ? "aktiv" : "";
        }
        OwnText();
        bool room = own < IntelligenceRules.MaxOwnRules;
        foreach (var b in new[] { _addStock, _addWorkers, _addSquad, _addPause }) b.Disabled = !enabled || !room || level < IntelligenceRules.ProgramLevel;
    }

    Control Row(int index, int number, WorkerRule r, WorkerRulesData data, int level)
    {
        var row = CraftingStyle.Quiet(UiTheme.HBox(6));
        row.Name = $"Rule_{index}";
        row.AddChild(CraftingStyle.Text($"{number}. Wenn", 14, UiTheme.Text, bold: true));

        var subject = Options($"Subject_{index}", IntelligenceRules.Subjects.Select(IntelligenceRules.SubjectName), Array.IndexOf(IntelligenceRules.Subjects, r.Subject), 150);
        if (subject.Selected < 0)
        {
            subject.AddItem(IntelligenceRules.SubjectName(r.Subject));
            subject.Select(subject.ItemCount - 1);
        }
        subject.ItemSelected += i => Edit(index, x =>
        {
            if (i >= IntelligenceRules.Subjects.Length || x.Subject == IntelligenceRules.Subjects[i]) return;
            x.Subject = IntelligenceRules.Subjects[i];
            x.Param = x.Subject == IntelligenceRules.Workers ? "wood" : x.Subject == IntelligenceRules.Season ? SeasonRules.Winter.ToString() : null;
            x.Percent &= IntelligenceRules.IsStock(x.Subject);
            if (IntelligenceRules.IsState(x.Subject)) x.Below = false;
            else if (x.Subject == IntelligenceRules.Output) (x.Below, x.Amount) = (false, 0);
            else if (x.Amount == 0 && x.Subject != IntelligenceRules.Enemies) x.Amount = IntelligenceRules.IsStock(x.Subject) ? 50 : 2;
        });
        row.AddChild(subject);
        void Param(IEnumerable<string> names, int selected, Func<int, string> key)
        {
            var param = Options($"Param_{index}", names, selected, 110);
            param.ItemSelected += i => Edit(index, x => x.Param = key((int)i));
            row.AddChild(param);
        }
        switch (r.Subject)
        {
            case IntelligenceRules.Workers:
                Param(CategoryNames, JobRules.Parse(r.Param) is { } pc ? (int)pc : 0, i => JobRules.Keys[i]);
                break;
            case IntelligenceRules.Season:
                Param(Enumerable.Range(0, 4).Select(SeasonRules.Name), int.TryParse(r.Param, out int ps) ? ps : 0, i => i.ToString());
                break;
            case IntelligenceRules.Output:
                var full = Workplaces.Where(TransportRules.Applies).ToList();
                Param(full.Select(d => d.Name).Prepend("alle Betriebe"), full.FindIndex(d => d.Id == r.Param) + 1, i => i == 0 ? null : full[i - 1].Id);
                break;
        }

        bool state = IntelligenceRules.IsState(r.Subject);
        var op = Options($"Op_{index}", state ? new[] { "ist nicht", "ist" } : new[] { "<", ">" }, r.Below ? 0 : 1, state ? 84 : 50);
        op.ItemSelected += i => Edit(index, x => x.Below = i == 0);
        row.AddChild(op);

        var amount = new SpinBox { Name = $"Amount_{index}", MinValue = 0, MaxValue = IntelligenceRules.MaxAmount, Step = 1, Rounded = true, Value = r.Amount, CustomMinimumSize = new Vector2(96, 0), Editable = _enabled };
        amount.ValueChanged += v => Edit(index, x => x.Amount = (int)v);
        amount.Visible = !state;
        row.AddChild(amount);
        if (IntelligenceRules.IsStock(r.Subject) && r.Subject != VillageRules.Food)
        {
            var unit = Options($"Percent_{index}", new[] { "Stück", "%" }, r.Percent ? 1 : 0, 68);
            unit.ItemSelected += i => Edit(index, x =>
            {
                x.Percent = i == 1;
                if (x.Percent) x.Amount = Math.Min(x.Amount, 100);
            });
            row.AddChild(unit);
        }

        row.AddChild(CraftingStyle.Text("→", 16, UiTheme.TextDim));
        var action = Options($"Action_{index}", ActionNames, Array.IndexOf(ActionKeys, r.Action), 100);
        action.ItemSelected += i => Edit(index, x =>
        {
            x.Action = ActionKeys[i];
            if (x.Action is IntelligenceRules.ActionPause or IntelligenceRules.ActionRun) x.Building ??= Workplaces[0].Id;
            else if (x.Action != IntelligenceRules.ActionAlarm && JobRules.Parse(x.Category) == null) x.Category = "food";
            x.Value = x.Action is IntelligenceRules.ActionSquad or IntelligenceRules.ActionLeast or IntelligenceRules.ActionMost ? 2 : x.Action == IntelligenceRules.ActionPriority ? JobRules.VeryHigh : 0;
        });
        row.AddChild(action);

        if (r.Action is IntelligenceRules.ActionPause or IntelligenceRules.ActionRun)
        {
            var building = Options($"Building_{index}", Workplaces.Select(d => d.Name), Workplaces.FindIndex(d => d.Id == r.Building), 150);
            building.ItemSelected += i => Edit(index, x => x.Building = Workplaces[(int)i].Id);
            row.AddChild(building);
        }
        else if (r.Action != IntelligenceRules.ActionAlarm)
        {
            var cat = Options($"Category_{index}", CategoryNames, JobRules.Parse(r.Category) is { } jc ? (int)jc : 0, 110);
            cat.ItemSelected += i => Edit(index, x => x.Category = JobRules.Keys[i]);
            row.AddChild(cat);
            if (r.Action != IntelligenceRules.ActionPriority)
            {
                var size = new SpinBox { Name = $"Value_{index}", MinValue = r.Action == IntelligenceRules.ActionSquad ? 1 : 0, MaxValue = r.Action == IntelligenceRules.ActionSquad ? IntelligenceRules.MaxSquad : IntelligenceRules.MaxWorkers, Step = 1, Rounded = true, Value = r.Value, CustomMinimumSize = new Vector2(130, 0), Editable = _enabled }.Unit("Arbeiter");
                size.ValueChanged += v => Edit(index, x => x.Value = (int)v);
                row.AddChild(size);
            }
            else
            {
                var prio = Options($"Value_{index}", Enumerable.Range(0, JobRules.MaxPriority + 1).Select(JobRules.PriorityText), Math.Clamp(r.Value, 0, JobRules.MaxPriority), 120);
                prio.ItemSelected += i => Edit(index, x => x.Value = (int)i);
                row.AddChild(prio);
            }
        }

        bool usable = level >= IntelligenceRules.ProgramLevel;
        bool active = data.IsActive(index);
        var status = CraftingStyle.Text(!usable ? $"braucht Stufe {IntelligenceRules.ProgramLevel}" : active ? "aktiv" : "wartet", 13,
            !usable ? UiTheme.Warning : active ? UiTheme.Positive : UiTheme.TextDim, bold: active);
        status.Name = $"State_{index}";
        status.CustomMinimumSize = new Vector2(110, 0);
        status.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        status.HorizontalAlignment = HorizontalAlignment.Right;
        row.AddChild(status);

        var remove = CraftingStyle.SmallButton("×", 32, 30, 16);
        remove.Name = $"Remove_{index}";
        remove.TooltipText = "Regel entfernen";
        remove.Disabled = !_enabled;
        remove.Pressed += () =>
        {
            var list = _rules.Select(x => x.Clone()).ToList();
            if (index < list.Count) list.RemoveAt(index);
            Raise(list);
        };
        row.AddChild(remove);
        row.TooltipText = IntelligenceRules.Text(r);
        return row;
    }

    OptionButton Options(string name, IEnumerable<string> items, int selected, float width)
    {
        var o = new OptionButton { Name = name, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(width, 30), Disabled = !_enabled };
        o.AddThemeFontSizeOverride("font_size", 14);
        foreach (var it in items) o.AddItem(it);
        if (selected >= 0 && selected < o.ItemCount) o.Select(selected);
        else o.Selected = -1;
        return o;
    }

    void Edit(int index, Action<WorkerRule> change)
    {
        if (index < 0 || index >= _rules.Count) return;
        var list = _rules.Select(x => x.Clone()).ToList();
        change(list[index]);
        Raise(list);
    }

    void Raise(List<WorkerRule> list)
    {
        if (!_enabled) return;
        _rules = list;
        Changed?.Invoke(list);
        AudioManager.Play(Sfx.UiClick);
    }

    /// <summary>Picks entry <paramref name="item"/> of a rule's drop-down ("Subject", "Op", "Param", "Percent", "Action", "Category", "Building", "Value") as a click would (tests).</summary>
    public bool Choose(int index, string field, int item)
    {
        if (_rows.GetNodeOrNull<Control>($"Rule_{index}")?.FindChild($"{field}_{index}", true, false) is not OptionButton o || o.Disabled || item < 0 || item >= o.ItemCount) return false;
        o.Select(item);
        o.EmitSignal(OptionButton.SignalName.ItemSelected, (long)item);
        return true;
    }

    /// <summary>Sets a rule's threshold as if typed into its field (tests).</summary>
    public void SetAmount(int index, int value)
    {
        if (_rows.GetNodeOrNull<Control>($"Rule_{index}")?.FindChild($"Amount_{index}", true, false) is SpinBox s) s.Value = value;
    }

    static string RowText(Control row)
    {
        var parts = new List<string>();
        foreach (var c in row.GetChildren())
            switch (c)
            {
                case OptionButton o: parts.Add(o.Selected >= 0 ? o.GetItemText(o.Selected) : "?"); break;
                case SpinBox s: parts.Add(((int)s.Value).ToString()); break;
                case Label l: parts.Add(l.Text); break;
            }
        return string.Join(" ", parts);
    }
}
