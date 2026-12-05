using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;

namespace ModularSandbox.UI;

/// <summary>
/// 0.17 worker intelligence (roadmap stage 39): the if-then rules of the team as a small window of the town centre, opened
/// with the button "Arbeiterregeln" of the <see cref="VillageWindow"/>. Top: the team's intelligence level and what it
/// means; then one row per rule – "Wenn [Holz] [&lt;] [50] → [Vorrang] [Holz] [Sehr hoch]" with its state (aktiv / wartet /
/// braucht Stufe 4) and "×"; below the buttons that add a rule from a template (Vorratsregel from level 3, Trupp and
/// Alarm bei Feinden from level 4). Every change raises <see cref="Changed"/> with the whole edited list; the village
/// window sends SetWorkerRulesCommand and the rows follow the synced state (WorkerRulesEvent), so everybody sees the
/// same. Child of the village window, placed over its panel; closes with it.
/// </summary>
public partial class WorkerRulesPopup : PanelContainer
{
    static readonly Color Leader = new(0.56f, 0.71f, 0.94f);
    static readonly string[] ActionKeys = { IntelligenceRules.ActionPriority, IntelligenceRules.ActionSquad, IntelligenceRules.ActionAlarm };
    static readonly string[] ActionNames = { "Vorrang", "Trupp", "Alarm" };

    readonly Label _level, _levelInfo, _empty;
    readonly VBoxContainer _rows;
    readonly Button _addStock, _addSquad, _addAlarm;
    List<WorkerRule> _rules = new();
    WorkerRulesData _shown;
    string _signature;
    bool _enabled;

    /// <summary>The player edited the rules: the whole new list.</summary>
    public event Action<List<WorkerRule>> Changed;

    public bool IsOpen => Visible;
    /// <summary>Text of the level line and the rows (tests).</summary>
    public string Text => string.Join(" | ", new[] { _level.Text }.Concat(_rows.GetChildren().OfType<Control>().Select(RowText)));
    /// <summary>Screen rectangle of a named button ("AddStock", "AddSquad", "AddAlarm", "Remove_0", "Close"), tests.</summary>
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

        _level = CraftingStyle.Text("", 16, Leader, bold: true);
        _level.Name = "Level";
        col.AddChild(_level);
        _levelInfo = CraftingStyle.Text("", 13, UiTheme.TextDim);
        _levelInfo.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _levelInfo.CustomMinimumSize = new Vector2(760, 0);
        col.AddChild(_levelInfo);

        var box = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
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
        _addStock = AddButton("AddStock", "+ Vorratsregel", "Wenn Holz < 50, dann Vorrang Holz: Sehr hoch (ab Stufe 3)",
            () => new WorkerRule { Subject = "item.wood", Below = true, Amount = 50, Action = IntelligenceRules.ActionPriority, Category = "wood", Value = JobRules.VeryHigh });
        _addSquad = AddButton("AddSquad", "+ Trupp", "Wenn Nahrung < 50, dann ein Trupp von 2 Arbeitern für Nahrung (ab Stufe 4)",
            () => new WorkerRule { Subject = VillageRules.Food, Below = true, Amount = 50, Action = IntelligenceRules.ActionSquad, Category = "food", Value = 2 });
        _addAlarm = AddButton("AddAlarm", "+ Alarm bei Feinden", "Wenn Feinde im Dorf > 0, dann Alarm – Entwarnung von selbst, wenn es 10 s ruhig war (ab Stufe 4)",
            () => new WorkerRule { Subject = IntelligenceRules.Enemies, Below = false, Amount = 0, Action = IntelligenceRules.ActionAlarm });
        foreach (var b in new[] { _addStock, _addSquad, _addAlarm }) add.AddChild(b);

        var hint = CraftingStyle.Text("Regeln werden jede Sekunde geprüft. Eine Vorratsregel gibt nach, wenn der Vorrat 10 % über der Schwelle liegt. "
            + "Spätere Regeln gehen vor. Die Stufe kommt aus dem Skillbaum „Führung“ (Taste K) und gilt für alle Arbeiter des Dorfes.", 12, UiTheme.TextDim);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        hint.CustomMinimumSize = new Vector2(760, 0);
        col.AddChild(hint);
    }

    Button AddButton(string name, string text, string tip, Func<WorkerRule> make)
    {
        var b = CraftingStyle.SmallButton(text, 0, 30, 14);
        b.Name = name;
        b.TooltipText = tip;
        b.Pressed += () =>
        {
            if (_rules.Count >= IntelligenceRules.MaxRules) return;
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
                     + string.Join(";", (data.Rules ?? new List<WorkerRule>()).Select(r => $"{r.Subject},{r.Below},{r.Amount},{r.Action},{r.Category},{r.Value}"));
        if (sig == _signature) return;
        _signature = sig;
        _shown = data;
        _enabled = enabled;
        _rules = (data.Rules ?? new List<WorkerRule>()).Where(r => r != null).Select(r => r.Clone()).ToList();
        _level.Text = $"Arbeiter-Intelligenz {IntelligenceRules.LevelText(level)}" + (data.RuleAlarm ? " · Alarm durch Regel" : "");
        string next = level < IntelligenceRules.RulesLevel ? "Regeln ab Stufe 3: Skillbaum „Führung“, „Vorausschauende Arbeiter“ (Taste K)."
            : level < IntelligenceRules.CoordinationLevel ? "Trupps und Alarm bei Feinden ab Stufe 4: „Koordination“ im Skillbaum „Führung“." : "";
        _levelInfo.Text = $"{IntelligenceRules.Description(level)} {next}".Trim();
        foreach (var c in _rows.GetChildren())
        {
            _rows.RemoveChild(c); // out at once: the new rows reuse the names
            c.QueueFree();
        }
        for (int i = 0; i < _rules.Count; i++)
        {
            var row = Row(i, _rules[i], data, level);
            _rows.AddChild(row);
        }
        _empty.Visible = _rules.Count == 0;
        bool room = _rules.Count < IntelligenceRules.MaxRules;
        _addStock.Disabled = !enabled || !room || level < IntelligenceRules.RulesLevel;
        _addSquad.Disabled = _addAlarm.Disabled = !enabled || !room || level < IntelligenceRules.CoordinationLevel;
    }

    Control Row(int index, WorkerRule r, WorkerRulesData data, int level)
    {
        var row = CraftingStyle.Quiet(UiTheme.HBox(6));
        row.Name = $"Rule_{index}";
        row.AddChild(CraftingStyle.Text($"{index + 1}. Wenn", 14, UiTheme.Text, bold: true));

        var subject = Options($"Subject_{index}", IntelligenceRules.Subjects.Select(IntelligenceRules.SubjectName), Array.IndexOf(IntelligenceRules.Subjects, r.Subject), 150);
        if (subject.Selected < 0)
        {
            subject.AddItem(IntelligenceRules.SubjectName(r.Subject));
            subject.Select(subject.ItemCount - 1);
        }
        subject.ItemSelected += i => Edit(index, x =>
        {
            if (i < IntelligenceRules.Subjects.Length) x.Subject = IntelligenceRules.Subjects[i];
        });
        row.AddChild(subject);

        var op = Options($"Op_{index}", new[] { "<", ">" }, r.Below ? 0 : 1, 50);
        op.ItemSelected += i => Edit(index, x => x.Below = i == 0);
        row.AddChild(op);

        var amount = new SpinBox { Name = $"Amount_{index}", MinValue = 0, MaxValue = IntelligenceRules.MaxAmount, Step = 1, Rounded = true, Value = r.Amount, CustomMinimumSize = new Vector2(96, 0), Editable = _enabled };
        amount.ValueChanged += v => Edit(index, x => x.Amount = (int)v);
        row.AddChild(amount);

        row.AddChild(CraftingStyle.Text("→", 16, UiTheme.TextDim));
        var action = Options($"Action_{index}", ActionNames, Array.IndexOf(ActionKeys, r.Action), 100);
        action.ItemSelected += i => Edit(index, x =>
        {
            x.Action = ActionKeys[i];
            if (x.Action != IntelligenceRules.ActionAlarm && JobRules.Parse(x.Category) == null) x.Category = "food";
            x.Value = x.Action == IntelligenceRules.ActionSquad ? 2 : x.Action == IntelligenceRules.ActionPriority ? JobRules.VeryHigh : 0;
        });
        row.AddChild(action);

        if (r.Action != IntelligenceRules.ActionAlarm)
        {
            var cats = Enumerable.Range(0, JobRules.CategoryCount).Select(c => JobRules.NameOf((JobCategory)c));
            var cat = Options($"Category_{index}", cats, JobRules.Parse(r.Category) is { } jc ? (int)jc : 0, 110);
            cat.ItemSelected += i => Edit(index, x => x.Category = JobRules.Keys[i]);
            row.AddChild(cat);
            if (r.Action == IntelligenceRules.ActionSquad)
            {
                var size = new SpinBox { Name = $"Value_{index}", MinValue = 1, MaxValue = IntelligenceRules.MaxSquad, Step = 1, Rounded = true, Value = r.Value, Suffix = "Arbeiter", CustomMinimumSize = new Vector2(130, 0), Editable = _enabled };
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

        bool usable = IntelligenceRules.RequiredLevel(r) <= level;
        bool active = data.IsActive(index);
        var state = CraftingStyle.Text(!usable ? $"braucht Stufe {IntelligenceRules.RequiredLevel(r)}" : active ? "aktiv" : "wartet", 13,
            !usable ? UiTheme.Warning : active ? UiTheme.Positive : UiTheme.TextDim, bold: active);
        state.Name = $"State_{index}";
        state.CustomMinimumSize = new Vector2(110, 0);
        state.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        state.HorizontalAlignment = HorizontalAlignment.Right;
        row.AddChild(state);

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

    /// <summary>Picks entry <paramref name="item"/> of a rule's drop-down ("Subject", "Op", "Action", "Category", "Value") as a click would (tests).</summary>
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
