using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.UI;

// 0.39 (user: work planning belongs in one place): the tab "Arbeit" of the town centre with the job priorities, the worker
// intelligence and the rules; the overview that fills the tab "Dorf" next to the training; the heading of the tab "Lager"
// with the button "Lager-Verlauf" (also in storehouses, the stockpile is the same).
public partial class VillageWindow
{
    Label _ovPeople, _ovIdle, _ruleLines;
    GridContainer _ovJobs, _ovBuildings, _ovSites;
    Control _sitesPart, _rulesPart;

    /// <summary>The overview of the tab "Dorf" as text (tests).</summary>
    public string OverviewText => _ovPeople == null ? "" : $"{_ovPeople.Text} | {UiTables.PlainOf(_ovJobs)} | {_ovIdle.Text} | {UiTables.PlainOf(_ovBuildings)} | {UiTables.PlainOf(_ovSites)}".Replace("\n", ", ");
    /// <summary>The short rule list on the tab "Arbeit" (tests).</summary>
    public string RuleLinesText => _ruleLines?.Text ?? "";
    /// <summary>"Lager-Verlauf" can be pressed, and its tooltip (tests).</summary>
    public bool HistoryEnabled => !_historyButton.Disabled;
    public string HistoryTooltip => _historyButton.TooltipText;

    static Label Heading(string text) => CraftingStyle.Text(text, 15, UiTheme.AccentHover, bold: true);

    /// <summary>A heading with a section box below it; returns the column, <paramref name="inner"/> takes the content.</summary>
    static VBoxContainer SectionColumn(string heading, out VBoxContainer inner)
    {
        var column = CraftingStyle.Quiet(UiTheme.VBox(8));
        column.CustomMinimumSize = new Vector2(ColumnWidth, 0);
        column.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        column.AddChild(Heading(heading));
        var box = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
        box.AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        column.AddChild(box);
        inner = CraftingStyle.Quiet(UiTheme.VBox(8));
        box.AddChild(inner);
        return column;
    }

    static Label WrapText(string name, int size, Color color)
    {
        var l = CraftingStyle.Text("", size, color);
        l.Name = name;
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.CustomMinimumSize = new Vector2(ColumnWidth - 30, 0);
        return l;
    }

    // ---------------------------------------------------------------- tab "Arbeit"

    ScrollContainer BuildWorkPage(out JobsSection jobs, out Label intelligence, out Button rulesButton)
    {
        var page = new ScrollContainer { Name = "PageWork", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, VerticalScrollMode = ScrollContainer.ScrollMode.Reserve, MouseFilter = MouseFilterEnum.Pass, Visible = false };
        var col = CraftingStyle.Quiet(UiTheme.VBox(8));
        col.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        page.AddChild(col);
        // 0.49: "Arbeiterregeln" beside the heading: always in view
        var head = CraftingStyle.Quiet(UiTheme.HBox(10));
        col.AddChild(head);
        var heading = Heading("Arbeitsverteilung");
        head.AddChild(heading);
        head.AddChild(new HelpDot { Text = JobsSection.Help, SizeFlagsVertical = SizeFlags.ShrinkCenter }); // 0.54: instead of a paragraph below the table
        head.AddChild(CraftingStyle.Quiet(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill }));
        jobs = new JobsSection();
        jobs.Chosen += ChoosePriority;
        col.AddChild(jobs);
        col.AddChild(BuildPorters());
        col.AddChild(BuildNightRest()); // 0.51

        var row = CraftingStyle.Quiet(UiTheme.HBox(16));
        col.AddChild(row);
        // 0.17: worker intelligence level and the button of the rules window.
        row.AddChild(SectionColumn("Arbeiter-Stufe", out var left));
        intelligence = WrapText("Intelligence", 13, new Color(0.56f, 0.71f, 0.94f));
        intelligence.MouseFilter = MouseFilterEnum.Pass; // 0.30: tooltip
        left.AddChild(intelligence);
        row.AddChild(_rulesPart = SectionColumn("Regeln", out var right));
        _ruleLines = WrapText("RuleLines", 13, UiTheme.Text);
        rulesButton = CraftingStyle.SmallButton("Arbeiterregeln", 150, 30, 14);
        rulesButton.Name = "RulesButton";
        rulesButton.TooltipText = "Priorität, Mindest- und Höchstzahl, Trupps, Pausen und Alarm nach Wenn-dann-Regeln\n" + IntelligenceRules.TextNeedsRules;
        rulesButton.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        rulesButton.Pressed += () =>
        {
            _rulesPopup.Toggle();
            _dirty = true;
        };
        head.AddChild(rulesButton);
        right.AddChild(_ruleLines);
        return page;
    }

    Label _porterText;
    Button _porterLess, _porterMore, _porterAuto;
    int _porterQuota;

    /// <summary>The line about the carriers and its buttons on the tab "Arbeit" (tests).</summary>
    public string PortersText => _porterText?.Text ?? "";
    public Button PorterMore => _porterMore;
    public Button PorterLess => _porterLess;
    public Button PorterAuto => _porterAuto;

    /// <summary>"Transport": how many carry goods now, and how many the player wants (− / + / Automatisch).</summary>
    Control BuildPorters()
    {
        var column = SectionColumn("Transport", out var box);
        column.Name = "Porters";
        var row = CraftingStyle.Quiet(UiTheme.HBox(6));
        box.AddChild(row);
        _porterText = CraftingStyle.Text("", 14, UiTheme.Text);
        _porterText.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _porterText.MouseFilter = MouseFilterEnum.Pass;
        _porterText.TooltipText = "Nur Träger holen volle Ausgänge ab und bringen Material.\nAutomatisch: so viele, wie die Priorität von „Transport“ erlaubt.\nEinzelne Arbeiter machst du in ihrer Leiste zum Träger.\nHandkarren baut der Werkzeugmacher (Forschung „Handkarren“).";
        row.AddChild(_porterText);
        Button Add(string name, string text, float width, Func<int> count)
        {
            var b = CraftingStyle.SmallButton(text, width, 28, 14);
            b.Name = name;
            b.Pressed += () =>
            {
                Send(new TransportCommand(TransportCommand.Count, Value: count()));
                AudioManager.Play(Sfx.UiClick);
            };
            row.AddChild(b);
            return b;
        }
        _porterLess = Add("PorterLess", "−", 32, () => Math.Max(0, _porterQuota - 1));
        _porterMore = Add("PorterMore", "+", 32, () => _porterQuota + 1);
        _porterAuto = Add("PorterAuto", "Automatisch", 110, () => -1);
        return column;
    }

    CheckButton _nightRest;

    /// <summary>0.51: the switch "Feierabend" on the tab "Arbeit" (tests).</summary>
    public CheckButton NightRest => _nightRest;

    /// <summary>0.51 "Feierabend": the clan's evening rest, switched in the running world (the server decides; the box follows its answer).</summary>
    Control BuildNightRest()
    {
        var column = SectionColumn("Feierabend", out var box);
        column.Name = "NightRestSection";
        _nightRest = new CheckButton { SizeFlagsHorizontal = SizeFlags.ShrinkBegin, Name = "NightRest", Text = NightRestRules.TextSwitch, TooltipText = NightRestRules.TipSwitch, FocusMode = FocusModeEnum.None, MouseDefaultCursorShape = CursorShape.PointingHand };
        _nightRest.AddThemeFontSizeOverride("font_size", 14);
        _nightRest.Pressed += () =>
        {
            Send(new NightRestCommand(_nightRest.ButtonPressed));
            AudioManager.Play(Sfx.UiClick);
            _nightRest.SetPressedNoSignal(NightRestShown); // refused: it stays as it was
        };
        box.AddChild(_nightRest);
        return column;
    }

    bool NightRestShown => _village?.RulesOf(Team)?.NightRest ?? _session?.NightRest ?? true;

    void RefreshPorters()
    {
        _nightRest.SetPressedNoSignal(NightRestShown); // 0.51
        _nightRest.Disabled = !CanAct;
        var rules = _village.RulesOf(Team);
        int level = rules?.Level ?? IntelligenceRules.StartLevel, workers = 0, porters = 0, busy = 0, waiting = 0, carts = 0;
        foreach (var u in _session?.Units?.All ?? (IEnumerable<Unit>)Array.Empty<Unit>())
        {
            if (u.Team != Team || u.Kind != UnitRules.Worker) continue;
            if (u.Cart) carts++;
            if (IntelligenceRules.UsesBoard(IntelligenceRules.Effective(level, u.Mind))) workers++;
            if (u.Porter == 0) continue;
            porters++;
            if (u.Order != UnitOrder.Idle) busy++;
        }
        foreach (var b in _store.All)
            if (VillageRules.TeamOf(b) == Team && TransportRules.StateOf(b, BuildingDatabase.Get(b.Def), i => _village.Count(Team, i), out _) == TransportNeed.OutputFull) waiting++;
        bool board = IntelligenceRules.UsesBoard(level);
        _porterQuota = TransportRules.Quota(workers, JobRules.Priority(_village.JobsOf(Team), JobCategory.Transport), rules?.Porters);
        _porterText.Text = (board ? TransportRules.PortersText(porters, busy, _porterQuota, rules?.Porters == null) : TransportRules.TextNeedsVillage)
            + (CartRules.Text(carts, _village.Count(Team, CartRules.Item), CartRules.Unlocked(_session?.Tech?.Of(Team))) is { Length: > 0 } cartText ? "\n" + cartText : "") // 0.45
            + (waiting > 0 ? $"\n{(waiting == 1 ? "1 Betrieb steht still" : $"{waiting} Betriebe stehen still")}: {TransportRules.TextOutputFull}" : "");
        _porterText.AddThemeColorOverride("font_color", waiting > 0 ? UiTheme.Warning : UiTheme.Text);
        bool can = board && CanAct;
        _porterLess.Disabled = !can || _porterQuota <= 0;
        _porterMore.Disabled = !can || _porterQuota >= workers;
        _porterAuto.Disabled = !can || rules?.Porters == null;
    }

    /// <summary>The first rules as text, the holding ones marked.</summary>
    void ShowRuleLines(WorkerRulesData data)
    {
        var rules = data?.Rules ?? new List<WorkerRule>();
        const int shown = 3;
        _rulesPart.Visible = rules.Count > 0; // 0.54
        _ruleLines.Text = rules.Count == 0 ? ""
            : string.Join("\n", rules.Take(shown).Select((r, i) => IntelligenceRules.Text(r) + (data.IsActive(i) ? " (gilt gerade)" : "")))
              + (rules.Count > shown ? $"\n… und {rules.Count - shown} weitere" : "");
    }

    // ---------------------------------------------------------------- tab "Dorf": overview

    /// <summary>0.54: below the training: how many people, what they do and why some do nothing, side by side.</summary>
    Control BuildWorkers()
    {
        var column = SectionColumn("Arbeiter bei der Arbeit", out var box);
        column.Name = "Overview";
        _ovPeople = WrapText("People", 14, UiTheme.Text);
        box.AddChild(_ovPeople);
        var row = CraftingStyle.Quiet(UiTheme.HBox(16));
        box.AddChild(row);
        row.AddChild(_ovJobs = UiTables.Table(null, 14, 100));
        _ovJobs.AddThemeConstantOverride("v_separation", 3);
        _ovIdle = WrapText("Idle", 14, UiTheme.Text);
        _ovIdle.CustomMinimumSize = new Vector2(120, 0);
        _ovIdle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _ovIdle.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        row.AddChild(_ovIdle);
        return column;
    }

    /// <summary>The right column: the buildings and, only while there are any (0.54), the construction sites.</summary>
    Control BuildOverview()
    {
        var column = CraftingStyle.Quiet(UiTheme.VBox(8));
        column.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        Control Part(string heading, out GridContainer table)
        {
            var part = SectionColumn(heading, out var inner);
            inner.AddChild(table = UiTables.Table(null, 14, 200));
            table.AddThemeConstantOverride("v_separation", 3);
            column.AddChild(part);
            return part;
        }
        Part("Gebäude und Arbeitsplätze", out _ovBuildings);
        _sitesPart = Part("Baustellen", out _ovSites);
        _sitesPart.Visible = false;
        return column;
    }

    /// <summary>Most buildings first: their number, workplaces with the workers they have.</summary>
    void RefreshBuildings()
    {
        var crew = new Dictionary<long, int>();
        foreach (var u in _session?.Units?.All ?? (IEnumerable<Unit>)Array.Empty<Unit>())
            if (u.Team == Team && u.Order == UnitOrder.Work) crew[u.Target] = crew.GetValueOrDefault(u.Target) + 1;
        var kinds = new Dictionary<string, (int Count, int Crew, int Slots)>();
        var sites = new List<TableRow>();
        int siteCount = 0;
        foreach (var b in _store.All)
        {
            if (VillageRules.TeamOf(b) != Team || BuildingDatabase.Get(b.Def) is not { } def) continue;
            if (b.Construction != null)
            {
                siteCount++;
                if (sites.Count < 6) sites.Add(new TableRow(def.Name, $"{VillageRules.Progress(b, def) * 100:0} %"));
                continue;
            }
            if (DefenseRules.IsWall(def) || WayRules.IsStrip(def) || def.Category == "Deko") continue;
            var k = kinds.GetValueOrDefault(def.Name);
            kinds[def.Name] = (k.Count + 1, k.Crew + crew.GetValueOrDefault(b.Id), k.Slots + UpgradeRules.WorkerSlots(b, def));
        }
        if (siteCount > sites.Count) sites.Add(new TableRow($"… und {siteCount - sites.Count} weitere", ""));
        _sitesPart.Visible = siteCount > 0;
        const int shown = 10;
        var rows = kinds.OrderByDescending(k => k.Value.Slots > 0).ThenByDescending(k => k.Value.Count).ThenBy(k => k.Key).Take(shown)
            .Select(k => new TableRow(k.Value.Count > 1 ? $"{k.Key} × {k.Value.Count}" : k.Key,
                k.Value.Slots > 0 ? $"{k.Value.Crew} / {k.Value.Slots} Arbeiter" : "", RowTone.Neutral)).ToList();
        if (kinds.Count > shown) rows.Add(new TableRow($"… und {kinds.Count - shown} weitere Arten", ""));
        UiTables.Fill(_ovBuildings, rows);
        UiTables.Fill(_ovSites, sites);
    }

    void RefreshOverview()
    {
        if (_tab != TabVillage) return;
        int soldiers = Math.Max(0, _village.Soldiers(Team)), workers = Math.Max(0, _village.Population(Team).Item1 - soldiers);
        _ovPeople.Text = $"Arbeiter {workers}" + (soldiers > 0 ? $" · Soldaten {soldiers}" : ""); // 0.54: the places stand at the training
        var counts = new int[JobRules.CategoryCount];
        var waits = new Dictionary<string, int>();
        int idle = 0;
        foreach (var u in _session?.Units?.All ?? (IEnumerable<Unit>)Array.Empty<Unit>())
        {
            if (u.Team != Team || MilitaryRules.IsSoldier(u)) continue;
            if (UnitRules.CountsAsIdle(u))
            {
                idle++;
                string why = string.IsNullOrEmpty(u.WaitReason) ? WaitReasons.NoWork : u.WaitReason;
                waits[why] = waits.GetValueOrDefault(why) + 1;
            }
            else if (JobRules.CategoryOf(u, id => BuildingDatabase.Get(_store.Get(id)?.Def)) is { } c) counts[(int)c]++;
        }
        UiTables.Fill(_ovJobs, Enumerable.Range(0, JobRules.CategoryCount).Select(i => new TableRow(JobRules.NameOf((JobCategory)i), counts[i].ToString())));
        _ovIdle.Text = idle == 0 ? "Alle haben zu tun"
            : $"Untätig: {idle}\n" + string.Join("\n", waits.OrderByDescending(w => w.Value).Take(3).Select(w => $"{w.Value} × {w.Key}"));
        _ovIdle.AddThemeColorOverride("font_color", idle == 0 ? UiTheme.TextDim : UiTheme.Warning);
        RefreshBuildings();
    }

    // ---------------------------------------------------------------- tab "Lager": heading with the history button

    HBoxContainer StockHeading(out Button history)
    {
        var row = CraftingStyle.Quiet(UiTheme.HBox(14));
        row.Name = "StockHeading";
        var title = Heading("Dorflager");
        title.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        row.AddChild(title);
        // 0.36: store history (research "Lagerbuch", StockHistoryPopup.cs); 0.39: here instead of the tab "Dorf".
        history = CraftingStyle.SmallButton("Lager-Verlauf", 140, 28, 14);
        history.Name = "HistoryButton";
        history.AddThemeStyleboxOverride("disabled", UiTheme.Box(UiTheme.DisabledFill, 5, UiTheme.Line(0.16f), 1, 6, 2)); // still reads as a button
        history.Pressed += () =>
        {
            _historyPopup.Bind(_session);
            _historyPopup.Toggle();
        };
        row.AddChild(history);
        return row;
    }

    /// <summary>Greyed with the reason until "Lagerbuch" is researched.</summary>
    void RefreshHistoryButton()
    {
        bool open = StockHistoryRules.Unlocked(_session?.Tech?.Of(Team));
        _historyButton.Disabled = !open;
        _historyButton.MouseDefaultCursorShape = open ? CursorShape.PointingHand : CursorShape.Arrow;
        _historyButton.TooltipText = open ? "Verlauf jeder Ware im Lager über die letzten 5, 10 oder 60 Minuten" : StockHistoryRules.TextLocked;
        if (!open && _historyPopup.IsOpen) _historyPopup.Close();
    }
}
