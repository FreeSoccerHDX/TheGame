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
/// Research window (0.12, roadmap stage 37; 0.15: one window per research building). Every research
/// building has its own page and queue: the town centre ("Forschung" button of its window: ages,
/// administration, storage), the school, the barracks and the laboratory (a click on the building opens
/// its page). Tabs at the top switch between the pages. A page shows one band per age: on the town
/// centre's page the age card (state, cost, time, requirements, "Aufsteigen"), then the techs of this
/// building in that age as cards (area, effects, cost split into stockpile and hero inventory, time,
/// state with "Erforschen" or "Abbrechen"; the tooltip shows the effect before and after). Below: the
/// queue of this building type with progress. Shows session.Tech, session.Village, session.Buildings and
/// the local inventory, so everybody sees the same; sends ResearchCommand / CancelResearchCommand.
/// Created by Main.BindTech as child "Research" of the HUD.
/// </summary>
public partial class ResearchWindow : Control
{
    const float AgeWidth = 230, AgeLabelWidth = 132, CardWidth = 226, CardHeight = 190;
    static int Team => VillageRules.LocalTeam; // 0.19: the local player faction

    readonly PanelContainer _panel;
    readonly Label _title, _subtitle, _info;
    readonly HBoxContainer _tabs;
    readonly VBoxContainer _rows;
    readonly HBoxContainer _queue;
    readonly Label _queueTitle, _queueEmpty;
    readonly ScrollContainer _scroll;
    readonly Dictionary<string, Button> _buttons = new();
    readonly Dictionary<string, Button> _tabButtons = new();
    readonly Dictionary<string, ProgressBar> _bars = new();
    readonly Dictionary<string, Control> _cards = new();

    WorldSession _session;
    TechStore _tech;
    VillageStore _village;
    BuildingStore _store;
    Inventory _inventory;
    string _building = VillageRules.TownCenter;
    string _shownKey = "";
    bool _dirty = true;

    /// <summary>Main: may the window open now (playing, no menu open)? Since 0.13 there is no key; kept for callers.</summary>
    public Func<bool> CanToggle { get; set; }
    public bool IsOpen => Visible;
    public Rect2 PanelRect => IsOpen ? _panel.GetGlobalRect() : new Rect2();

    /// <summary>Building type whose research page is shown (0.15).</summary>
    public string Building => _building;

    /// <summary>The window under the HUD, or null.</summary>
    public static ResearchWindow Find(Control hud) => hud?.GetNodeOrNull<ResearchWindow>("Research");

    /// <summary>Finds or creates the window under the HUD and binds it to the session.</summary>
    public static ResearchWindow Ensure(Control hud, WorldSession session)
    {
        var w = Find(hud);
        if (w == null)
        {
            w = new ResearchWindow { Name = "Research", Visible = false };
            hud.AddChild(w);
        }
        w.Bind(session);
        return w;
    }

    public ResearchWindow()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Stop };
        _panel.AddThemeStyleboxOverride("panel",
            UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, new Color(1, 1, 1, 0.08f), 1, 0, 0), 16, 0.4f));
        _panel.AnchorLeft = _panel.AnchorRight = _panel.AnchorTop = _panel.AnchorBottom = 0.5f;
        _panel.GrowHorizontal = _panel.GrowVertical = GrowDirection.Both;
        AddChild(_panel);
        var margin = CraftingStyle.Quiet(UiTheme.Margin(18, 12, 16, 16));
        _panel.AddChild(margin);
        var col = CraftingStyle.Quiet(UiTheme.VBox(8));
        margin.AddChild(col);

        var header = CraftingStyle.Quiet(UiTheme.HBox(12));
        col.AddChild(header);
        _title = CraftingStyle.Text("Forschung", 24, UiTheme.Text, bold: true);
        header.AddChild(_title);
        _subtitle = CraftingStyle.Text("", 15, UiTheme.AccentHover);
        _subtitle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _subtitle.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        header.AddChild(_subtitle);
        var close = UiTheme.Button("×", 34, 34, 22);
        close.FocusMode = FocusModeEnum.None;
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        close.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0, 0, 0, 0), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(new Color(1, 1, 1, 0.08f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.Pressed += Close;
        header.AddChild(close);

        _tabs = CraftingStyle.Quiet(UiTheme.HBox(6));
        _tabs.Name = "Tabs";
        col.AddChild(_tabs);
        _info = CraftingStyle.Text("", 13, UiTheme.TextDim);
        _info.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _info.CustomMinimumSize = new Vector2(700, 0);
        col.AddChild(_info);

        _scroll = new ScrollContainer { Name = "Scroll", HorizontalScrollMode = ScrollContainer.ScrollMode.Auto };
        _scroll.SizeFlagsVertical = SizeFlags.ExpandFill;
        col.AddChild(_scroll);
        _rows = CraftingStyle.Quiet(UiTheme.VBox(12));
        _rows.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _scroll.AddChild(_rows);

        var qbox = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
        qbox.AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        col.AddChild(qbox);
        var qrow = CraftingStyle.Quiet(UiTheme.HBox(12));
        qbox.AddChild(qrow);
        _queueTitle = CraftingStyle.Text("Warteschlange", 15, UiTheme.AccentHover, bold: true);
        _queueTitle.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        qrow.AddChild(_queueTitle);
        _queue = CraftingStyle.Quiet(UiTheme.HBox(10));
        _queue.Name = "Queue";
        qrow.AddChild(_queue);
        _queueEmpty = CraftingStyle.Text("Nichts in Forschung.", 14, UiTheme.TextDim);
        _queueEmpty.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        qrow.AddChild(_queueEmpty);
    }

    // ---------------------------------------------------------------- binding, open / close

    public void Bind(WorldSession session)
    {
        if (ReferenceEquals(_session, session) && ReferenceEquals(_tech, session?.Tech) && ReferenceEquals(_village, session?.Village)
            && ReferenceEquals(_store, session?.Buildings) && ReferenceEquals(_inventory, session?.Inventory)) return;
        Unsubscribe();
        _session = session;
        _tech = session?.Tech;
        _village = session?.Village;
        _store = session?.Buildings;
        _inventory = session?.Inventory;
        if (IsInsideTree()) Subscribe();
        _dirty = true;
        _shownKey = "";
    }

    void Subscribe()
    {
        if (_tech != null) _tech.Changed += OnTeamChanged;
        if (_village != null) _village.Changed += OnTeamChanged;
        if (_store != null) _store.Changed += OnBuildingChanged;
        if (_store != null) _store.Added += OnBuildingChanged;
        if (_store != null) _store.Removed += OnBuildingChanged;
        if (_inventory != null) _inventory.Changed += OnInventoryChanged;
    }

    void Unsubscribe()
    {
        if (_tech != null) _tech.Changed -= OnTeamChanged;
        if (_village != null) _village.Changed -= OnTeamChanged;
        if (_store != null) _store.Changed -= OnBuildingChanged;
        if (_store != null) _store.Added -= OnBuildingChanged;
        if (_store != null) _store.Removed -= OnBuildingChanged;
        if (_inventory != null) _inventory.Changed -= OnInventoryChanged;
    }

    public override void _EnterTree() => Subscribe();
    public override void _ExitTree() => Unsubscribe();

    void OnTeamChanged(int team) => _dirty = true;
    void OnBuildingChanged(Building b) => _dirty = true;
    void OnInventoryChanged() => _dirty = true;

    public void Toggle()
    {
        if (IsOpen) Close();
        else Open();
    }

    /// <summary>Opens the town centre's page (ages, administration, storage; the town centre window's "Forschung" button).</summary>
    public void Open() => OpenFor(VillageRules.TownCenter);

    /// <summary>Opens the research page of a building type (0.15: a click on the school, barracks or laboratory).</summary>
    public void OpenFor(string buildingDef)
    {
        if (_session == null) return;
        bool was = Visible;
        string target = TechRules.ResearchBuildings().Contains(buildingDef) ? buildingDef : VillageRules.TownCenter;
        if (!was || target != _building)
        {
            _scroll.ScrollVertical = 0; // a new page starts at its first age
            _scroll.ScrollHorizontal = 0;
        }
        _building = target;
        Visible = true;
        _dirty = true;
        _shownKey = "";
        Refresh();
        Place();
        if (!was) AudioManager.Play(Sfx.InventoryOpen);
    }

    /// <summary>Switches to the page of another research building (tabs).</summary>
    public void ShowTab(string buildingDef)
    {
        if (!TechRules.ResearchBuildings().Contains(buildingDef) || buildingDef == _building) return;
        _building = buildingDef;
        _dirty = true;
        _shownKey = "";
        if (IsOpen)
        {
            Refresh();
            _scroll.ScrollVertical = 0;
            _scroll.ScrollHorizontal = 0;
        }
    }

    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        AudioManager.Play(Sfx.InventoryClose);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (IsOpen && e.IsActionPressed("ui_cancel"))
        {
            Close();
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _Process(double delta)
    {
        using var prof = ModularSandbox.Game.Profiler.Scope("ui"); // 0.15 profiler
        if (!Visible) return;
        if (_session == null || _session.Actions == null)
        {
            Close();
            return;
        }
        if (_dirty) Refresh();
        UpdateProgress();
        Place();
    }

    void Place()
    {
        var size = GetViewportRect().Size;
        _scroll.CustomMinimumSize = new Vector2(Math.Min(Math.Max(_rows.GetCombinedMinimumSize().X + 4, 760), size.X - 80),
            Math.Min(_rows.GetCombinedMinimumSize().Y + 2, Math.Max(200, size.Y - 320)));
        WindowPlacement.CenterAvoiding(_panel, size, new Rect2());
    }

    // ---------------------------------------------------------------- test hooks

    /// <summary>Screen rectangle of the action button of a tech or age ("Erforschen", "Aufsteigen", "Abbrechen"); empty if none.</summary>
    public Rect2 ButtonRect(string id) => IsOpen && _buttons.TryGetValue(id, out var b) && IsInstanceValid(b) && b.IsVisibleInTree() ? b.GetGlobalRect() : new Rect2();

    /// <summary>Text of the action button of a tech or age ("" if none).</summary>
    public string ButtonText(string id) => _buttons.TryGetValue(id, out var b) && IsInstanceValid(b) ? b.Text : "";

    /// <summary>Screen rectangle of the tab of a research building (0.15); empty if none.</summary>
    public Rect2 TabRect(string buildingDef) => IsOpen && _tabButtons.TryGetValue(buildingDef, out var b) && IsInstanceValid(b) ? b.GetGlobalRect() : new Rect2();

    /// <summary>Tooltip of a tech card (0.15: effect before/after) or "" when the card is not shown.</summary>
    public string CardTooltip(string id) => _cards.TryGetValue(id, out var c) && IsInstanceValid(c) ? c.TooltipText : "";

    /// <summary>Texts of all labels of a tech or age card (0.15 tests: cost lines with stockpile and hero share).</summary>
    public List<string> CardTexts(string id)
    {
        var list = new List<string>();
        void Walk(Node n)
        {
            if (n is Label l) list.Add(l.Text);
            foreach (var c in n.GetChildren()) Walk(c);
        }
        if (_cards.TryGetValue(id, out var card) && IsInstanceValid(card)) Walk(card);
        return list;
    }

    /// <summary>Ids of the techs shown on the current page.</summary>
    public IEnumerable<string> ShownTechs => _cards.Keys.Where(k => TechDatabase.Get(k) != null).ToList();

    /// <summary>Scrolls a card into view (tests take screenshots and click it).</summary>
    public void ShowEntry(string id)
    {
        if (_buttons.TryGetValue(id, out var b) && IsInstanceValid(b)) _scroll.EnsureControlVisible(b);
    }

    /// <summary>Presses the action button of a tech or age like a click (MP test: pushed clicks can miss an unfocused window).</summary>
    internal bool Press(string id)
    {
        if (!IsOpen) return false;
        Refresh();
        if (!_buttons.TryGetValue(id, out var b) || !IsInstanceValid(b) || b.Disabled || !b.Visible) return false;
        b.EmitSignal(BaseButton.SignalName.Pressed);
        return true;
    }

    // ---------------------------------------------------------------- content

    TechTeamData State => _tech?.Of(Team) ?? new TechTeamData();

    int StockOf(string item) => _village?.Count(Team, item) ?? 0;
    int HeroOf(string item) => item == VillageRules.Food ? 0 : _inventory?.Count(item) ?? 0;

    /// <summary>What decides the layout (rebuilt only when it changes, so clicks never hit a freed button).</summary>
    string Key()
    {
        var t = State;
        var stock = _village?.Of(Team);
        string stockKey = stock == null ? "" : string.Join(",", stock.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}"));
        string hero = _inventory == null ? "" : string.Join(",", new[] { "item.wood", "item.stone", "item.planks" }.Select(i => _inventory.Count(i)));
        string buildings = _store == null ? "" : string.Join(",", _store.All.Where(b => b.Construction == null).Select(b => b.Def).Distinct().OrderBy(d => d, StringComparer.Ordinal));
        return $"{_building}|{t.Age}|{string.Join(",", t.Researched)}|{string.Join(",", t.Queue.Select(j => $"{j.Id}@{j.BuildingId}"))}|{stockKey}|{hero}|{buildings}|{_session?.Actions != null}";
    }

    bool HasBuilding(string def) => _store?.All.Any(b => b.Def == def && b.Construction == null && VillageRules.TeamOf(b) == Team) == true;

    /// <summary>Short line about what a research building is for (town centre fixed, others: its description).</summary>
    static string BuildingInfo(string def) => def == VillageRules.TownCenter
        ? "Zeitalter, Verwaltung und Lagerkapazität des ganzen Dorfs."
        : BuildingDatabase.Get(def)?.Description ?? "";

    void Refresh()
    {
        _dirty = false;
        if (_tech == null) return;
        string key = Key();
        var t = State;
        var age = TechRules.CurrentAge(t);
        _subtitle.Text = age == null ? "" : $"Zeitalter: {age.Name}";
        if (key == _shownKey) return;
        _shownKey = key;
        _buttons.Clear();
        _bars.Clear();
        _cards.Clear();
        foreach (var c in _rows.GetChildren())
        {
            _rows.RemoveChild(c);
            c.QueueFree();
        }
        RefreshTabs(t);
        string name = TechRules.NameOf(_building);
        _title.Text = $"Forschung – {name}";
        int current = TechRules.AgeIndex(t);
        var info = BuildingInfo(_building);
        string lockText = TechRules.BuildingLock(BuildingDatabase.Get(_building), t);
        if (!HasBuilding(_building))
            info += lockText != null ? $"  {lockText} – danach kannst du hier forschen." : $"  Baue zuerst ein Gebäude „{name}“, um hier zu forschen.";
        _info.Text = info;
        bool town = _building == VillageRules.TownCenter;
        foreach (var a in TechDatabase.Ages)
        {
            var techs = TechRules.TechsOf(_building).Where(x => Math.Max(0, TechDatabase.AgeIndex(x.Age)) == a.Index).ToList();
            if (!town && techs.Count == 0) continue;
            // Each age is a band of its own colour (0.12 user feedback: the ages must be easy to tell apart).
            var band = AgeBand(a, current);
            _rows.AddChild(band);
            var row = CraftingStyle.Quiet(UiTheme.HBox(10));
            row.Name = "Age_" + a.Id;
            band.AddChild(row);
            row.AddChild(town ? AgeCard(a, t, current) : AgeLabel(a, current));
            var cards = CraftingStyle.Quiet(UiTheme.HBox(8));
            row.AddChild(cards);
            if (techs.Count == 0)
            {
                var none = CraftingStyle.Text(town ? "Hier keine Forschung in diesem Zeitalter." : "Keine Forschung in diesem Zeitalter.", 13, UiTheme.TextDim);
                none.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                cards.AddChild(none);
            }
            foreach (var tech in techs) cards.AddChild(TechCard(tech, t));
        }
        RefreshQueue(t);
    }

    void RefreshTabs(TechTeamData t)
    {
        foreach (var c in _tabs.GetChildren())
        {
            _tabs.RemoveChild(c);
            c.QueueFree();
        }
        _tabButtons.Clear();
        foreach (var def in TechRules.ResearchBuildings())
        {
            bool built = HasBuilding(def);
            int available = TechRules.TechsOf(def).Count(x => TechRules.StatusOf(x, t, out _) == TechStatus.Available);
            int running = t.Queue.Count(j => TechRules.BuildingOf(j.Id) == def);
            string label = TechRules.NameOf(def) + (running > 0 ? $" ({running} in Arbeit)" : available > 0 && built ? $" · {available} neu" : "");
            var b = CraftingStyle.SmallButton(label, 0, 30, 14);
            b.Name = "Tab_" + def;
            b.FocusMode = FocusModeEnum.None;
            bool selected = def == _building;
            var c = selected ? UiTheme.Accent.Darkened(0.15f) : new Color(0.10f, 0.16f, 0.20f, 0.95f);
            b.AddThemeStyleboxOverride("normal", UiTheme.Box(c, 6, selected ? UiTheme.AccentHover : new Color(1, 1, 1, 0.08f), selected ? 2 : 1, 12, 3));
            b.AddThemeStyleboxOverride("hover", UiTheme.Box(c.Lightened(0.1f), 6, UiTheme.AccentHover, selected ? 2 : 1, 12, 3));
            if (!built) b.Modulate = new Color(1, 1, 1, 0.6f);
            b.TooltipText = (built ? "" : "Noch nicht gebaut\n") + BuildingInfo(def);
            string d = def;
            b.Pressed += () =>
            {
                ShowTab(d);
                AudioManager.Play(Sfx.UiClick);
            };
            _tabs.AddChild(b);
            _tabButtons[def] = b;
        }
    }

    /// <summary>Accent colour of an age (by its position): settlement green, village amber, crafts copper, industry steel blue.</summary>
    internal static Color AgeColor(int index) => index switch
    {
        0 => new Color(0.45f, 0.78f, 0.42f),
        1 => new Color(0.95f, 0.74f, 0.30f),
        2 => new Color(0.90f, 0.47f, 0.30f),
        3 => new Color(0.48f, 0.66f, 0.95f),
        _ => new Color(0.75f, 0.55f, 0.95f),
    };

    static string Roman(int n) => n switch { 1 => "I", 2 => "II", 3 => "III", 4 => "IV", 5 => "V", 6 => "VI", 7 => "VII", 8 => "VIII", _ => n.ToString() };

    /// <summary>Background band of one age row: tinted in the age colour with a thick stripe on the left; later ages dimmer.</summary>
    PanelContainer AgeBand(AgeDef a, int current)
    {
        var c = AgeColor(a.Index);
        bool reached = a.Index <= current;
        var band = new PanelContainer { Name = "AgeBand_" + a.Id, MouseFilter = MouseFilterEnum.Pass };
        var sb = UiTheme.Box(c with { A = reached ? 0.17f : 0.11f }, 10, c with { A = reached ? 0.7f : 0.5f }, 1, 8, 8);
        sb.BorderWidthLeft = 8;
        sb.ContentMarginLeft = 14;
        band.AddThemeStyleboxOverride("panel", sb);
        if (a.Index > current + 1) band.Modulate = new Color(1, 1, 1, 0.85f); // not reachable yet: quieter
        return band;
    }

    /// <summary>Compact age label on the pages of the other research buildings (0.15).</summary>
    Control AgeLabel(AgeDef a, int current)
    {
        var box = new PanelContainer { Name = "AgeLabel_" + a.Id, CustomMinimumSize = new Vector2(AgeLabelWidth, 0), MouseFilter = MouseFilterEnum.Pass };
        box.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.06f, 0.10f, 0.13f, 0.85f), 8, new Color(1, 1, 1, 0.05f), 1, 10, 8));
        var col = CraftingStyle.Quiet(UiTheme.VBox(3));
        box.AddChild(col);
        col.AddChild(CraftingStyle.Text($"Zeitalter {Roman(a.Index + 1)}", 12, AgeColor(a.Index), bold: true));
        col.AddChild(CraftingStyle.Text(a.Name, 19, AgeColor(a.Index).Lightened(0.25f), bold: true));
        string state = a.Index == current ? "Aktuell" : a.Index < current ? "Erreicht" : "Noch nicht erreicht";
        col.AddChild(CraftingStyle.Text(state, 12, a.Index <= current ? UiTheme.Positive : UiTheme.TextDim));
        return box;
    }

    Control AgeCard(AgeDef a, TechTeamData t, int current)
    {
        bool reached = a.Index <= current;
        bool next = a.Index == current + 1;
        var job = t.Queue.FirstOrDefault(j => j.Id == a.Id);
        var box = new PanelContainer { Name = "AgeCard_" + a.Id, CustomMinimumSize = new Vector2(AgeWidth, CardHeight), MouseFilter = MouseFilterEnum.Pass };
        var border = a.Index == current ? UiTheme.AccentHover : next ? UiTheme.Warning with { A = 0.5f } : new Color(1, 1, 1, 0.06f);
        box.AddThemeStyleboxOverride("panel", UiTheme.Box(reached ? new Color(0.10f, 0.20f, 0.17f, 0.95f) : new Color(0.06f, 0.10f, 0.13f, 0.95f), 8, border, a.Index == current ? 2 : 1, 12, 8));
        box.TooltipText = a.Description + MilestoneText(a);
        _cards[a.Id] = box;
        var col = CraftingStyle.Quiet(UiTheme.VBox(3));
        box.AddChild(col);
        col.AddChild(CraftingStyle.Text($"Zeitalter {Roman(a.Index + 1)}", 12, AgeColor(a.Index), bold: true));
        col.AddChild(CraftingStyle.Text(a.Name, 21, AgeColor(a.Index).Lightened(0.25f), bold: true));
        string state = a.Index == current ? "Aktuelles Zeitalter" : reached ? "Erreicht" : job != null ? "Aufstieg läuft" : next ? "Nächstes Zeitalter" : "Noch nicht erreichbar";
        col.AddChild(CraftingStyle.Text(state, 13, a.Index == current ? UiTheme.Positive : next ? UiTheme.Warning : UiTheme.TextDim));
        var unlocks = TechRules.BuildingsOfAge(a);
        if (unlocks.Count > 0 && a.Index > 0)
            col.AddChild(Wrapped($"Gebäude: {string.Join(", ", unlocks.Select(b => b.Name))}", 12, UiTheme.TextDim, AgeWidth - 24));
        if (a.Effects.Count > 0 && a.Index > 0)
            col.AddChild(Wrapped("Meilenstein: " + string.Join(", ", a.Effects.Select(TechRules.EffectText)), 12, UiTheme.AccentHover, AgeWidth - 24));
        if (!reached)
        {
            if (a.Seconds > 0) col.AddChild(CraftingStyle.Text($"Dauer: {CraftingStyle.Seconds(a.Seconds)}", 12, UiTheme.Text));
            foreach (var c in a.Cost) col.AddChild(Wrapped(TechRules.CostLine(c, StockOf(c.Item), HeroOf(c.Item)), 12, CostColor(c), AgeWidth - 24));
            var needs = a.Requires.Select(TechRules.NameOf).Concat(a.Buildings.Select(TechRules.NameOf)).ToList();
            if (needs.Count > 0) col.AddChild(Wrapped($"Voraussetzung: {string.Join(", ", needs)}", 12, UiTheme.TextDim, AgeWidth - 24));
        }
        col.AddChild(CraftingStyle.Quiet(new Control { SizeFlagsVertical = SizeFlags.ExpandFill }));
        if (job != null)
        {
            AddProgress(col, a.Id, AgeWidth - 24);
            AddButton(col, a.Id, "Abbrechen", true, null, () => Send(new CancelResearchCommand(a.Id)));
        }
        else if (next)
        {
            string problem = TechRules.AgeProblem(a, t, _store?.All, Team);
            if (problem == null && TechRules.BuildingOf(a.Id) is { } where && !HasBuilding(where))
                problem = $"Benötigt: {TechRules.NameOf(where)}";
            problem ??= TechRules.MissingCost(a.Cost, StockOf, HeroOf);
            if (problem != null) col.AddChild(Wrapped(problem, 12, UiTheme.Warning, AgeWidth - 24));
            AddButton(col, a.Id, "Aufsteigen", false, problem, () => Send(new ResearchCommand(a.Id)));
        }
        return box;
    }

    static string MilestoneText(AgeDef a) =>
        a.Effects.Count == 0 ? "" : "\nMeilenstein: " + string.Join(", ", a.Effects.Select(TechRules.EffectText));

    Color CostColor(BuildCost c) => StockOf(c.Item) + HeroOf(c.Item) >= c.Amount ? UiTheme.Text : CraftingStyle.Missing;

    /// <summary>Tooltip of a tech: description, then every effect with the team's value now and after (0.15), storage with the capacities.</summary>
    string TechTooltip(TechDef tech, TechTeamData t, bool done)
    {
        var lines = new List<string> { tech.Description };
        foreach (var e in tech.Effects)
        {
            double now = _tech?.Modifier(Team, e.Modifier) ?? 0;
            double before = done ? now - e.Value : now, after = done ? now : now + e.Value;
            if (e.Modifier == TechRules.KeyStorage)
            {
                int itemBase = StorageRules.Capacity(_store?.All, Team, "item.wood"), foodBase = StorageRules.Capacity(_store?.All, Team, VillageRules.Food);
                lines.Add(TechRules.StorageBeforeAfter(itemBase, foodBase, before, after - before));
            }
            else lines.Add($"{TechRules.EffectText(e)}: gesamt {Signed(before)} → {Signed(after)}{(e.Modifier == TechRules.KeyCarry ? "" : " %")}");
        }
        if (!done && tech.Cost.Count > 0) lines.Add("Kosten kommen zuerst aus dem Dorflager, der Rest aus deinem Rucksack.");
        return string.Join("\n", lines.Where(l => !string.IsNullOrEmpty(l)));
    }

    static string Signed(double v) => v.ToString("+0.##;-0.##;0", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',');

    Control TechCard(TechDef tech, TechTeamData t)
    {
        var status = TechRules.StatusOf(tech, t, out string reason);
        var box = new PanelContainer { Name = "Tech_" + tech.Id, CustomMinimumSize = new Vector2(CardWidth, CardHeight), MouseFilter = MouseFilterEnum.Pass };
        var (bg, border) = status switch
        {
            TechStatus.Done => (new Color(0.10f, 0.20f, 0.14f, 0.95f), UiTheme.Positive with { A = 0.5f }),
            TechStatus.Researching or TechStatus.Queued => (UiTheme.Accent.Darkened(0.55f), UiTheme.AccentHover),
            TechStatus.Available => (new Color(0.10f, 0.175f, 0.225f, 0.95f), new Color(1, 1, 1, 0.12f)),
            _ => (new Color(0.06f, 0.09f, 0.11f, 0.95f), new Color(1, 1, 1, 0.05f)),
        };
        box.AddThemeStyleboxOverride("panel", UiTheme.Box(bg, 8, border, 1, 10, 8));
        box.TooltipText = TechTooltip(tech, t, status == TechStatus.Done);
        _cards[tech.Id] = box;
        var col = CraftingStyle.Quiet(UiTheme.VBox(2));
        box.AddChild(col);
        var head = CraftingStyle.Quiet(UiTheme.HBox(8));
        col.AddChild(head);
        if (!string.IsNullOrEmpty(tech.Icon)) head.AddChild(CraftingStyle.Icon(tech.Icon, 34));
        var htext = CraftingStyle.Quiet(UiTheme.VBox(0));
        htext.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(htext);
        var name = CraftingStyle.Text(tech.Name, 15, status == TechStatus.Locked ? UiTheme.TextDim : UiTheme.Text, bold: true);
        name.ClipText = true;
        name.CustomMinimumSize = new Vector2(CardWidth - 70, 0);
        htext.AddChild(name);
        htext.AddChild(CraftingStyle.Text(TechRules.AreaName(tech.Area), 12, UiTheme.TextDim));
        foreach (var line in TechRules.EffectLines(tech)) col.AddChild(Wrapped(line, 12, UiTheme.AccentHover, CardWidth - 20));
        if (status != TechStatus.Done)
        {
            col.AddChild(CraftingStyle.Text($"Dauer: {CraftingStyle.Seconds(tech.Seconds)}", 12, UiTheme.TextDim));
            foreach (var c in tech.Cost) col.AddChild(Wrapped(TechRules.CostLine(c, StockOf(c.Item), HeroOf(c.Item)), 12, CostColor(c), CardWidth - 20));
        }
        col.AddChild(CraftingStyle.Quiet(new Control { SizeFlagsVertical = SizeFlags.ExpandFill }));
        switch (status)
        {
            case TechStatus.Done:
                col.AddChild(CraftingStyle.Text("✓ Erforscht", 14, UiTheme.Positive, bold: true));
                break;
            case TechStatus.Researching:
            case TechStatus.Queued:
                AddProgress(col, tech.Id, CardWidth - 20);
                if (status == TechStatus.Queued) col.AddChild(CraftingStyle.Text("Wartet in der Schlange", 12, UiTheme.TextDim));
                AddButton(col, tech.Id, "Abbrechen", true, null, () => Send(new CancelResearchCommand(tech.Id)));
                break;
            default:
            {
                string problem = reason;
                string where = TechRules.BuildingOf(tech.Id);
                if (problem == null && !HasBuilding(where))
                    problem = $"Benötigt: {TechRules.NameOf(where)}";
                problem ??= TechRules.MissingCost(tech.Cost, StockOf, HeroOf);
                if (problem != null) col.AddChild(Wrapped(problem, 12, status == TechStatus.Locked ? UiTheme.TextDim : UiTheme.Warning, CardWidth - 20));
                AddButton(col, tech.Id, "Erforschen", false, problem, () => Send(new ResearchCommand(tech.Id)));
                break;
            }
        }
        if (status == TechStatus.Locked) box.Modulate = new Color(1, 1, 1, 0.7f);
        return box;
    }

    void RefreshQueue(TechTeamData t)
    {
        foreach (var c in _queue.GetChildren())
        {
            _queue.RemoveChild(c);
            c.QueueFree();
        }
        var jobs = t.Queue.Where(j => TechRules.BuildingOf(j.Id) == _building).ToList();
        _queueTitle.Text = $"Warteschlange {TechRules.NameOf(_building)}";
        _queueEmpty.Visible = jobs.Count == 0;
        int elsewhere = t.Queue.Count - jobs.Count;
        _queueEmpty.Text = elsewhere > 0 ? $"Nichts in Forschung. ({elsewhere} in anderen Gebäuden)" : "Nichts in Forschung.";
        foreach (var job in jobs)
        {
            var entry = CraftingStyle.Quiet(UiTheme.VBox(2));
            entry.CustomMinimumSize = new Vector2(170, 0);
            string where = BuildingDatabase.Get(_store?.Get(job.BuildingId)?.Def)?.Name ?? "";
            bool running = TechRules.IsRunning(job, t);
            entry.AddChild(CraftingStyle.Text(TechRules.IsAge(job.Id) ? $"Aufstieg: {TechRules.NameOf(job.Id)}" : TechRules.NameOf(job.Id), 14, UiTheme.Text, bold: true));
            entry.AddChild(CraftingStyle.Text(running ? where : $"{where} · wartet", 12, UiTheme.TextDim));
            var bar = UiTheme.WorkBar(170, 8);
            bar.Name = "QueueBar_" + job.Id;
            entry.AddChild(bar);
            _bars["queue:" + job.Id] = bar;
            _queue.AddChild(entry);
        }
    }

    void UpdateProgress()
    {
        var t = State;
        foreach (var (key, bar) in _bars)
        {
            if (!IsInstanceValid(bar)) continue;
            string id = key.StartsWith("queue:") ? key[6..] : key;
            var job = t.Queue.FirstOrDefault(j => j.Id == id);
            bar.Value = job == null ? 0 : Math.Clamp(job.Progress / TechRules.SecondsOf(id), 0, 1);
        }
    }

    void AddProgress(Container parent, string id, float width)
    {
        var bar = UiTheme.WorkBar(width, 8);
        bar.Name = "Progress";
        parent.AddChild(bar);
        _bars[id] = bar;
    }

    void AddButton(Container parent, string id, string text, bool cancel, string problem, Action pressed)
    {
        var b = CraftingStyle.SmallButton(text, 0, 28, 14);
        b.Name = "Action";
        b.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        b.Disabled = problem != null || _session?.Actions == null;
        b.TooltipText = problem ?? (cancel ? "Abbrechen – die Kosten kommen ins Dorflager zurück" : "");
        if (!cancel && !b.Disabled)
        {
            b.AddThemeStyleboxOverride("normal", UiTheme.Box(UiTheme.Accent.Darkened(0.2f), 6, UiTheme.AccentHover with { A = 0.6f }, 1, 12, 3));
            b.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Accent, 6, UiTheme.AccentHover, 1, 12, 3));
        }
        b.Pressed += () =>
        {
            pressed();
            AudioManager.Play(Sfx.UiClick);
        };
        parent.AddChild(b);
        _buttons[id] = b;
    }

    static Label Wrapped(string text, int size, Color color, float width)
    {
        var l = CraftingStyle.Text(text, size, color);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.CustomMinimumSize = new Vector2(width, 0);
        return l;
    }

    void Send(GameCommand command) => _session?.Actions?.Send(command);
}

/// <summary>Big centred announcement of a new age (0.12): "Neues Zeitalter: Dorf", fades out after a few seconds.</summary>
public partial class AgeAnnouncement : Control
{
    readonly Label _title, _sub;
    Tween _tween;

    public string Text => _title.Text;

    public AgeAnnouncement()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        var back = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        back.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(new Color(0.04f, 0.07f, 0.09f, 0.88f), 12, new Color(1f, 0.86f, 0.52f, 0.5f), 2, 36, 16), 18, 0.45f));
        back.SetAnchorsPreset(LayoutPreset.CenterTop);
        back.GrowHorizontal = GrowDirection.Both;
        back.OffsetTop = 110;
        AddChild(back);
        var col = CraftingStyle.Quiet(UiTheme.VBox(4));
        back.AddChild(col);
        _title = UiTheme.Outlined(CraftingStyle.Text("", 42, new Color(1f, 0.86f, 0.52f), bold: true), 10, new Color(0, 0, 0, 0.75f));
        _title.HorizontalAlignment = HorizontalAlignment.Center;
        col.AddChild(_title);
        _sub = UiTheme.Outlined(CraftingStyle.Text("", 18, UiTheme.Text), 6, new Color(0, 0, 0, 0.7f));
        _sub.HorizontalAlignment = HorizontalAlignment.Center;
        col.AddChild(_sub);
        Visible = false;
    }

    /// <summary>Shows the announcement under the HUD (created on first use).</summary>
    public static AgeAnnouncement Show(Control hud, string title, string subtitle)
    {
        var a = hud.GetNodeOrNull<AgeAnnouncement>("AgeAnnouncement");
        if (a == null)
        {
            a = new AgeAnnouncement { Name = "AgeAnnouncement" };
            hud.AddChild(a);
        }
        a.Play(title, subtitle);
        return a;
    }

    void Play(string title, string subtitle)
    {
        _title.Text = title;
        _sub.Text = subtitle ?? "";
        Visible = true;
        Modulate = Colors.White;
        _tween?.Kill();
        _tween = CreateTween();
        _tween.TweenInterval(4.0);
        _tween.TweenProperty(this, "modulate:a", 0f, 1.2f);
        _tween.TweenCallback(Callable.From(() => Visible = false));
    }
}
