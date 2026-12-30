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
/// Research window (0.12, roadmap stage 37; 0.15: one window per research building; 0.31: one building per
/// window, tabs per age, one fixed size). The window always belongs to the building it was opened from: the
/// town centre ("Forschung" button of its window: the ages and the general techs), the school, the Kaserne
/// (button "Forschung" of its troop window) or the laboratory (a click on the building). Only that building's
/// techs are shown and researched there; the ResearchCommand names the building and the server refuses any
/// other type. Tabs "I · Siedlung", "II · Dorf" … switch between the ages (the town centre shows
/// every age with its age card; the other buildings the ages they have techs in). A page shows the techs of
/// that age as small nodes with lines to what they need and the chosen one in full on the right (area, effects,
/// cost, time, state with "Erforschen" or "Abbrechen"; the tooltip shows the effect before and after). 0.49: the
/// Kriegsakademie uses the same nodes and the same details; stock changes update the page in place (no rebuild). Below: the queue of this
/// building type with progress. The panel never changes its size (content scrolls). Shows session.Tech,
/// session.Village, session.Buildings and the local inventory; sends ResearchCommand / CancelResearchCommand.
/// Created by Main.BindTech as child "Research" of the HUD.
/// </summary>
public partial class ResearchWindow : Control, INeedsMouse
{
    const float AgeWidth = 268, CardWidth = 264, CardHeight = 190, AcademyNodeWidth = 190;
    /// <summary>0.31: the one size of every research window and tab (smaller screens: the viewport minus a margin).</summary>
    public const float PanelWidth = 1160, PanelHeight = 760;
    static int Team => VillageRules.LocalTeam; // 0.19: the local player faction

    readonly PanelContainer _panel;
    readonly Label _title, _subtitle, _info;
    readonly HFlowContainer _tabs;
    readonly VBoxContainer _rows;
    readonly HBoxContainer _queue;
    readonly Label _queueTitle, _queueEmpty;
    readonly ScrollContainer _scroll;
    // 0.44: the page is a tree of nodes per age (left) and the details of the chosen node (right)
    readonly HBoxContainer _body;
    readonly ScrollContainer _detailScroll;
    readonly VBoxContainer _detail;
    readonly Dictionary<string, Button> _nodes = new();
    string _selected;
    const float DetailWidth = 300;
    readonly Dictionary<string, Button> _buttons = new();
    readonly Dictionary<string, Button> _tabButtons = new();
    readonly Dictionary<string, ProgressBar> _bars = new();
    readonly Dictionary<string, ProgressClock> _clocks = new(); // 0.36
    double _clockNow;
    readonly Dictionary<string, Control> _cards = new();

    WorldSession _session;
    TechStore _tech;
    VillageStore _village;
    BuildingStore _store;
    Inventory _inventory;
    string _building = VillageRules.TownCenter;
    long _buildingId; // 0.31: the building the window was opened from (0 = any of the type)
    int _ageTab = -1; // 0.31: index of the age shown (tabs "I", "II" …)
    string _shownKey = "";
    bool _dirty = true;
    // 0.49: what changes with the stock (costs, reasons, buttons) is updated in place; the controls stay the same
    readonly List<Action> _live = new(), _liveDetail = new();
    /// <summary>0.49 (tests): how often the page was built anew (a change of the stock does not count).</summary>
    public int Rebuilds { get; private set; }

    /// <summary>Main: may the window open now (playing, no menu open)? Since 0.13 there is no key; kept for callers.</summary>
    public Func<bool> CanToggle { get; set; }
    public bool IsOpen => Visible;
    public Rect2 PanelRect => IsOpen ? _panel.GetGlobalRect() : new Rect2();

    /// <summary>Building type whose research page is shown (0.15).</summary>
    public string Building => _building;
    /// <summary>0.31: the building the research goes to (0 = the server picks one of the type).</summary>
    public long BuildingId => _buildingId;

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
            UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, UiTheme.Line(0.08f), 1, 0, 0), 16, 0.4f));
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
        _title.MouseFilter = MouseFilterEnum.Pass; // 0.54: what the building researches is its tooltip
        header.AddChild(_title);
        _subtitle = CraftingStyle.Text("", 15, UiTheme.AccentHover);
        _subtitle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _subtitle.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        header.AddChild(_subtitle);
        var close = UiTheme.Button("×", 34, 34, 22);
        close.FocusMode = FocusModeEnum.None;
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        close.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0, 0, 0, 0), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Line(0.08f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.Pressed += Close;
        header.AddChild(close);

        _tabs = CraftingStyle.Quiet(new HFlowContainer()); // 0.45: seven and more ages wrap on a narrow window
        _tabs.AddThemeConstantOverride("h_separation", 6);
        _tabs.AddThemeConstantOverride("v_separation", 6);
        _tabs.Name = "Tabs";
        col.AddChild(_tabs);
        _info = CraftingStyle.Text("", 14, UiTheme.Warning); // 0.54: only why nothing can be researched here
        _info.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _info.CustomMinimumSize = new Vector2(300, 0);
        col.AddChild(_info);

        _body = CraftingStyle.Quiet(UiTheme.HBox(10));
        _body.Name = "Body";
        _body.SizeFlagsVertical = SizeFlags.ExpandFill;
        col.AddChild(_body);
        _scroll = new ScrollContainer { Name = "Scroll", HorizontalScrollMode = ScrollContainer.ScrollMode.Auto }; // 0.46: also the Kriegsakademie (six ages are wider than the window)
        _scroll.SizeFlagsVertical = SizeFlags.ExpandFill;
        _scroll.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _body.AddChild(_scroll);
        _rows = CraftingStyle.Quiet(UiTheme.VBox(12));
        _rows.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _scroll.AddChild(_rows);
        _detailScroll = new ScrollContainer { Name = "DetailScroll", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _detailScroll.CustomMinimumSize = new Vector2(DetailWidth, 0);
        _detailScroll.SizeFlagsVertical = SizeFlags.ExpandFill;
        _body.AddChild(_detailScroll);
        _detail = CraftingStyle.Quiet(UiTheme.VBox(8));
        _detail.Name = "Detail";
        _detail.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _detailScroll.AddChild(_detail);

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
        _queueEmpty = CraftingStyle.Text("Nichts in Forschung", 14, UiTheme.TextDim);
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

    /// <summary>Opens the town centre's page (ages and general techs; the town centre window's "Forschung" button).</summary>
    public void Open() => OpenFor(VillageRules.TownCenter);

    /// <summary>
    /// Opens the research page of a building (0.15: a click on the school or laboratory, the Kaserne's troop window).
    /// 0.31: only this building's techs; <paramref name="buildingId"/> is the building the research goes to
    /// (0 = the team's first finished building of the type).
    /// </summary>
    public void OpenFor(string buildingDef, long buildingId = 0)
    {
        if (_session == null) return;
        bool was = Visible;
        string target = TechRules.ResearchBuildings().Contains(buildingDef) ? buildingDef : VillageRules.TownCenter;
        var b = buildingId != 0 ? _store?.Get(buildingId) : null;
        if (b == null || b.Def != target)
            b = _store?.All.Where(x => x.Def == target && VillageRules.TeamOf(x) == Team).OrderBy(x => x.Construction == null ? 0 : 1).ThenBy(x => x.Id).FirstOrDefault();
        if (!was || target != _building)
        {
            _ageTab = -1; // a new page starts at the current age
            _selected = null;
        }
        _building = target;
        _buildingId = b?.Id ?? 0;
        LookOnly = FarAway();
        _scroll.ScrollVertical = 0;
        _scroll.ScrollHorizontal = 0;
        Visible = true;
        _dirty = true;
        _shownKey = "";
        Refresh();
        Place();
        if (IsTree) CallDeferred(nameof(ScrollToSelected)); // 0.49: wider than the window: start at what can be researched
        if (!was) AudioManager.Play(Sfx.InventoryOpen);
    }

    void ScrollToSelected()
    {
        if (IsOpen && _selected != null && _nodes.TryGetValue(_selected, out var n) && IsInstanceValid(n)) _scroll.EnsureControlVisible(n);
    }

    /// <summary>
    /// 0.31: the ages with a tab on this page (the town centre: all; other buildings: those they have techs in).
    /// 0.44: like the build menu only up to the next age (grey); later ages are hidden.
    /// </summary>
    public List<AgeDef> TabAges() => ResearchTree.TabAges(_building, TechRules.AgeIndex(State));

    /// <summary>0.31: shows the tab of an age (index in the age order; tab clicks, tests).</summary>
    public void ShowAge(int ageIndex)
    {
        if (ageIndex == _ageTab || TabAges().All(a => a.Index != ageIndex)) return;
        _ageTab = ageIndex;
        _selected = null;
        _dirty = true;
        _shownKey = "";
        _scroll.ScrollVertical = 0;
        _scroll.ScrollHorizontal = 0;
        if (IsOpen) Refresh();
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

    /// <summary>0.52.1: the hero stands too far from the building (without "Gedankenlenkung"): the page only shows, nothing can be started or cancelled.</summary>
    public bool LookOnly { get; private set; }
    double _reachCheck;
    /// <summary>Tours and multiplayer tests research from anywhere (a step of its own checks the reach).</summary>
    public static bool IgnoreReach { get; set; }

    bool FarAway()
    {
        if (IgnoreReach || RemoteView.StaysOpen || _store?.Get(_buildingId) is not { } b) return false;
        return RemoteView.Beyond(this, b, RemoteView.VillageRange(BuildingDatabase.Get(b.Def)) + (LookOnly ? 0.7 : 1.0)); // 0.3 m: no flicker at the edge
    }

    void CheckReach(double delta)
    {
        if ((_reachCheck -= delta) > 0) return;
        _reachCheck = 0.25;
        bool far = FarAway();
        if (far == LookOnly) return;
        LookOnly = far;
        _dirty = true;
        _shownKey = "";
    }

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("ui"); // 0.15 profiler
        if (!Visible) return;
        if (_session == null || _session.Actions == null)
        {
            Close();
            return;
        }
        CheckReach(delta);
        if (_dirty) Refresh();
        _clockNow += delta; // 0.36: smooth bars between the half-second updates
        UpdateProgress();
        Place();
    }

    void Place()
    {
        // 0.31: one fixed size for every research window and tab; the page scrolls inside it.
        var size = GetViewportRect().Size;
        var fixedSize = new Vector2(Math.Min(PanelWidth, size.X - 40), Math.Min(PanelHeight, size.Y - 40));
        _panel.CustomMinimumSize = fixedSize;
        _scroll.CustomMinimumSize = new Vector2(Math.Max(300, fixedSize.X - 40 - DetailWidth - 10), 0);
        _panel.Size = fixedSize;
        WindowPlacement.CenterAvoiding(_panel, size, new Rect2());
    }

    /// <summary>0.31: the panel's size on screen (tests: the same for every building and tab).</summary>
    public Vector2 PanelSize => _panel.Size;

    // ---------------------------------------------------------------- test hooks

    /// <summary>Screen rectangle of the action button of a tech or age ("Erforschen", "Aufsteigen", "Abbrechen"); empty if none.</summary>
    /// 0.44: the button is in the details of the chosen node, so this chooses the node first (on its tab).
    public Rect2 ButtonRect(string id)
    {
        Focus(id);
        return IsOpen && _buttons.TryGetValue(id, out var b) && IsInstanceValid(b) && b.IsVisibleInTree() ? b.GetGlobalRect() : new Rect2();
    }

    /// <summary>0.52.1 (tests): the action button of a tech or age is there and grey.</summary>
    public bool ButtonOff(string id)
    {
        Focus(id);
        return _buttons.TryGetValue(id, out var b) && IsInstanceValid(b) && b.Disabled;
    }

    /// <summary>Text of the action button of a tech or age ("" if none).</summary>
    public string ButtonText(string id)
    {
        Focus(id);
        return _buttons.TryGetValue(id, out var b) && IsInstanceValid(b) ? b.Text : "";
    }

    /// <summary>Screen rectangle of the tab of an age ("age.village"; 0.31: tabs are ages, not buildings); empty if none.</summary>
    public Rect2 TabRect(string ageId) => IsOpen && _tabButtons.TryGetValue(ageId, out var b) && IsInstanceValid(b) ? b.GetGlobalRect() : new Rect2();

    /// <summary>0.44 (tests): the tab of an age is shown grey (the next age, not reached yet).</summary>
    public bool TabGrey(string ageId) => _tabButtons.TryGetValue(ageId, out var b) && IsInstanceValid(b) && b.Modulate.R < 0.9f;

    /// <summary>0.31: the texts of the tabs shown ("I · Siedlung", …).</summary>
    public List<string> TabTexts => _tabButtons.Values.Where(IsInstanceValid).Select(b => b.Text).ToList();

    /// <summary>Tooltip of a tech card (0.15: effect before/after) or "" when the card is not shown.</summary>
    public string CardTooltip(string id)
    {
        Focus(id);
        return _cards.TryGetValue(id, out var c) && IsInstanceValid(c) ? c.TooltipText : "";
    }

    /// <summary>Texts of all labels of a tech or age card (0.15 tests: cost lines with stockpile and hero share).</summary>
    public List<string> CardTexts(string id)
    {
        var list = new List<string>();
        void Walk(Node n)
        {
            if (n is Label l) list.Add(l.Text);
            foreach (var c in n.GetChildren()) Walk(c);
        }
        Focus(id);
        if (_cards.TryGetValue(id, out var card) && IsInstanceValid(card)) Walk(card);
        return list;
    }

    /// <summary>Ids of the techs shown on the current page (0.44: the tree's nodes).</summary>
    public IEnumerable<string> ShownTechs => _nodes.Keys.Concat(_cards.Keys).Distinct().Where(k => TechDatabase.Get(k) != null).ToList();

    /// <summary>0.44 (tests): ids of the nodes of the tree shown.</summary>
    public List<string> NodeIds => _nodes.Keys.ToList();

    /// <summary>0.44 (tests): screen rectangle of a node of the tree (empty if not shown).</summary>
    public Rect2 NodeRect(string id) => IsOpen && _nodes.TryGetValue(id, out var b) && IsInstanceValid(b) && b.IsVisibleInTree() ? b.GetGlobalRect() : new Rect2();

    /// <summary>0.44 (tests): the state line of a node ("Erforscht", "Verfügbar", "Gesperrt", "Läuft" …; "" if not shown).</summary>
    public string NodeState(string id) => _nodes.TryGetValue(id, out var b) && IsInstanceValid(b) ? b.GetNodeOrNull<Label>("Col/State")?.Text ?? "" : "";

    /// <summary>0.44 (tests): the node of a running or waiting research shows a progress bar.</summary>
    public bool NodeHasProgress(string id) => _bars.TryGetValue("node:" + id, out var bar) && IsInstanceValid(bar) && bar.IsVisibleInTree();

    /// <summary>0.44: the node whose details are shown (null = none).</summary>
    public string Selected => _selected;

    /// <summary>0.44 (tests): the lines of the tree shown (from the prerequisite to the tech).</summary>
    public List<ResearchTreeEdge> TreeEdges { get; } = new();

    /// <summary>0.44: chooses a node (its details with costs and "Erforschen" appear on the right), like a click on it.</summary>
    public void Select(string id)
    {
        if (id == null || id == _selected) return;
        _selected = id;
        _dirty = true;
        if (IsOpen) Refresh();
    }

    /// <summary>0.44 (test hooks): shows the tab of an entry and chooses its node, at once.</summary>
    void Focus(string id)
    {
        if (!IsOpen || id == null) return;
        int tab = TabOf(id);
        if (!IsTree && tab >= 0 && tab != _ageTab && TabAges().Any(a => a.Index == tab)) ShowAge(tab);
        if (_selected != id && (TechDatabase.Get(id) != null || TechDatabase.GetAge(id) != null)) Select(id);
        else if (_dirty) Refresh();
    }

    /// <summary>0.31: index of the age tab a tech or age advance is on (-1 = unknown).</summary>
    static int TabOf(string id) => TechDatabase.GetAge(id)?.Index ?? (TechDatabase.Get(id) is { } t ? Math.Max(0, TechDatabase.AgeIndex(t.Age)) : -1);

    /// <summary>Shows the tab of a card and scrolls it into view (tests take screenshots and click it).</summary>
    public void ShowEntry(string id)
    {
        int tab = TabOf(id);
        if (tab >= 0 && tab != _ageTab && IsOpen && !IsTree) // the tree shows every age: a rebuild here would lose the scroll
        {
            ShowAge(tab);
            Refresh();
        }
        Focus(id);
        if (_nodes.TryGetValue(id, out var n) && IsInstanceValid(n)) _scroll.EnsureControlVisible(n);
        if (_buttons.TryGetValue(id, out var b) && IsInstanceValid(b)) _detailScroll.EnsureControlVisible(b);
    }

    /// <summary>Presses the action button of a tech or age like a click (MP test: pushed clicks can miss an unfocused window).</summary>
    internal bool Press(string id)
    {
        if (!IsOpen) return false;
        int tab = TabOf(id);
        if (!IsTree && tab >= 0 && tab != _ageTab) ShowAge(tab); // 0.31: the card is on its age's tab
        Focus(id); // 0.44: the button is in the node's details
        Refresh();
        if (!_buttons.TryGetValue(id, out var b) || !IsInstanceValid(b) || b.Disabled || !b.Visible) return false;
        b.EmitSignal(BaseButton.SignalName.Pressed);
        return true;
    }

    // ---------------------------------------------------------------- content

    TechTeamData State => _tech?.Of(Team) ?? new TechTeamData();

    int StockOf(string item) => _village?.Count(Team, item) ?? 0;
    int HeroOf(string item) => PayRules.PackCount(_inventory, item); // 0.39: food too

    /// <summary>
    /// What decides the layout (rebuilt only when it changes, so clicks never hit a freed button). 0.49: not the stock;
    /// what depends on it is updated in place (<see cref="_live"/>), so buttons and tooltips stay under the mouse.
    /// </summary>
    string Key()
    {
        var t = State;
        string buildings = _store == null ? "" : string.Join(",", _store.All.Where(b => b.Construction == null).Select(b => b.Def).Distinct().OrderBy(d => d, StringComparer.Ordinal));
        return $"{_building}#{_buildingId}@{_ageTab}|{t.Age}|{string.Join(",", t.Researched)}|{string.Join(",", t.Queue.Select(j => $"{j.Id}@{j.BuildingId}"))}|{t.WorkerLevel}|{buildings}|{_session?.Actions != null}";
    }

    bool HasBuilding(string def) => _store?.All.Any(b => b.Def == def && b.Construction == null && VillageRules.TeamOf(b) == Team) == true;

    /// <summary>0.31: the window's building still stands (else the next building of the type, or 0).</summary>
    long ResolveBuilding()
    {
        var b = _buildingId != 0 ? _store?.Get(_buildingId) : null;
        if (b != null && b.Def == _building && VillageRules.TeamOf(b) == Team) return _buildingId;
        b = _store?.All.Where(x => x.Def == _building && VillageRules.TeamOf(x) == Team).OrderBy(x => x.Construction == null ? 0 : 1).ThenBy(x => x.Id).FirstOrDefault();
        return _buildingId = b?.Id ?? 0;
    }

    /// <summary>Short line about what a research building is for (town centre fixed, others: its description).</summary>
    static string BuildingInfo(string def) => def == VillageRules.TownCenter
        ? "Aufstieg, Verwaltung, Lager und Grundlagen.\nWeitere Forschung: Schule, Kriegsakademie und Labor."
        : def == WarAcademyRules.WarAcademy // 0.37
            ? "Truppenarten, Waffen, Rüstung, Wachtürme, Mauern und der Held"
            : BuildingDatabase.Get(def)?.Description ?? "";

    void Refresh()
    {
        _dirty = false;
        if (_tech == null) return;
        string key = Key();
        var t = State;
        var age = TechRules.CurrentAge(t);
        _subtitle.Text = (age == null ? "" : $"Zeitalter: {age.Name}") + (LookOnly ? (age == null ? "" : " · ") + RemoteView.TextFar : "");
        _subtitle.AddThemeColorOverride("font_color", LookOnly ? UiTheme.Warning : UiTheme.AccentHover);
        if (key == _shownKey)
        {
            if (_selected != _shownSelected) RefreshDetail(t, TechRules.AgeIndex(t)); // 0.44: only the details change
            foreach (var update in _live) update();
            foreach (var update in _liveDetail) update();
            return;
        }
        _shownKey = key;
        Rebuilds++;
        _live.Clear();
        _buttons.Clear();
        _bars.Clear();
        _cards.Clear();
        _nodes.Clear();
        TreeEdges.Clear();
        foreach (var c in _rows.GetChildren())
        {
            _rows.RemoveChild(c);
            c.QueueFree();
        }
        ResolveBuilding();
        var ages = TabAges();
        int current = TechRules.AgeIndex(t);
        if (ages.All(a => a.Index != _ageTab))
            _ageTab = (ages.LastOrDefault(a => a.Index <= current) ?? ages.FirstOrDefault())?.Index ?? 0;
        RefreshTabs(t, ages, current);
        string name = TechRules.NameOf(_building);
        _title.Text = $"Forschung – {name}";
        _title.TooltipText = BuildingInfo(_building);
        string lockText = TechRules.BuildingLock(BuildingDatabase.Get(_building), t);
        _info.Visible = !HasBuilding(_building);
        _info.Text = lockText ?? $"Baue zuerst: {name}";
        var a = TechDatabase.Ages.FirstOrDefault(x => x.Index == _ageTab);
        _tabs.Visible = !IsTree; // 0.37: the Kriegsakademie shows all its ages at once as a tree
        if (IsTree) _rows.AddChild(Tree(t, current));
        else if (a != null)
        {
            // 0.44: each age tab is a tree (nodes = techs, lines to what they need), coloured band of the age around it
            // 0.54: the band fills the page and the tree stands in its middle, so an age with one card is no half-empty window
            var band = AgeBand(a, current);
            band.SizeFlagsVertical = SizeFlags.ExpandFill;
            _rows.AddChild(band);
            var row = CraftingStyle.Quiet(UiTheme.HBox(10));
            row.Name = "Age_" + a.Id;
            row.SizeFlagsHorizontal = row.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            band.AddChild(row);
            row.AddChild(AgeTree(a, t, current));
        }
        if (_selected == null || !_nodes.ContainsKey(_selected)) _selected = DefaultNode(t);
        RefreshDetail(t, current);
        RefreshQueue(t);
    }

    // ---------------------------------------------------------------- 0.44: the tree of an age tab

    string _shownSelected;

    /// <summary>0.44: the node chosen by default (running, else researchable, else the first not done, else the first).</summary>
    string DefaultNode(TechTeamData t)
    {
        var techs = _nodes.Keys.Select(TechDatabase.Get).Where(x => x != null).ToList();
        var pick = techs.FirstOrDefault(x => TechRules.StatusOf(x, t, out _) is TechStatus.Researching or TechStatus.Queued)
            ?? techs.FirstOrDefault(x => TechRules.StatusOf(x, t, out _) == TechStatus.Available)
            ?? techs.FirstOrDefault(x => TechRules.StatusOf(x, t, out _) != TechStatus.Done);
        if (pick != null) return pick.Id;
        var age = _nodes.Keys.FirstOrDefault(k => TechDatabase.GetAge(k) != null);
        return age ?? _nodes.Keys.FirstOrDefault();
    }

    Control AgeTree(AgeDef a, TechTeamData t, int current)
    {
        var layout = ResearchTree.ForAge(_building, a);
        var area = new Control { Name = "Tree", MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(layout.Width, layout.Height) };
        if (layout.Nodes.Count == 0)
        {
            var none = CraftingStyle.Text("Keine Forschung in diesem Zeitalter.", 13, UiTheme.TextDim);
            none.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            return none;
        }
        // lines first, so the nodes cover their ends
        foreach (var e in layout.Edges)
        {
            var from = layout.Get(e.From);
            var to = layout.Get(e.To);
            if (from == null || to == null) continue;
            TreeEdges.Add(e);
            bool done = IsDone(e.From, t, current);
            float x0 = from.X + ResearchTree.NodeWidth, y0 = from.Y + ResearchTree.NodeHeight / 2;
            float x1 = to.X, y1 = to.Y + ResearchTree.NodeHeight / 2, mid = x0 + ResearchTree.GapX / 2;
            var line = new Line2D
            {
                Name = $"Edge_{e.From}_{e.To}",
                Width = 2,
                Antialiased = true,
                DefaultColor = done ? UiTheme.Positive with { A = 0.75f } : UiTheme.Line(0.22f),
                Points = new[] { new Vector2(x0, y0), new Vector2(mid, y0), new Vector2(mid, y1), new Vector2(x1, y1) },
            };
            area.AddChild(line);
        }
        foreach (var n in layout.Nodes)
        {
            var node = TreeNode(n.Id, t, current);
            if (node == null) continue;
            node.Position = new Vector2(n.X, n.Y);
            node.Size = new Vector2(ResearchTree.NodeWidth, ResearchTree.NodeHeight);
            area.AddChild(node);
        }
        return area;
    }

    static bool IsDone(string id, TechTeamData t, int current) =>
        TechDatabase.GetAge(id) is { } age ? age.Index <= current : t.Researched.Contains(id);

    /// <summary>0.44: a node: picture, name and state (erforscht, verfügbar, gesperrt, läuft with progress); a click shows its details.</summary>
    Button TreeNode(string id, TechTeamData t, int current, float width = ResearchTree.NodeWidth)
    {
        var tech = TechDatabase.Get(id);
        var age = TechDatabase.GetAge(id);
        if (tech == null && age == null) return null;
        string name, state, icon = null;
        Color accent;
        bool running = false, dim = false, next = false;
        IReadOnlyList<BuildCost> price = null; // 0.54: what can be started now shows its price
        Func<string> tooltip;
        if (tech != null)
        {
            var status = TechRules.StatusOf(tech, t, out _);
            name = tech.Name;
            icon = tech.Icon;
            tooltip = () => tech.Name + "\n" + TechTooltip(tech, State, status == TechStatus.Done);
            (state, accent) = status switch
            {
                TechStatus.Done => ("✓ Erforscht", UiTheme.Positive),
                TechStatus.Researching => ("Läuft", UiTheme.AccentHover),
                TechStatus.Queued => ("Wartet", UiTheme.AccentHover),
                TechStatus.Available => ("Verfügbar", UiTheme.Warning),
                _ => ("Gesperrt", UiTheme.TextDim),
            };
            running = status is TechStatus.Researching or TechStatus.Queued;
            dim = status == TechStatus.Locked;
            if (status == TechStatus.Available) price = tech.Cost;
        }
        else
        {
            bool job = t.Queue.Any(j => j.Id == id);
            name = $"{Roman(age.Index + 1)}: {age.Name}"; // 0.46: without "Zeitalter": "Gnomen-Hochtechnik" fits the card
            tooltip = () => $"{name}\n{age.Description}{MilestoneText(age)}";
            next = age.Index == current + 1 && !job;
            (state, accent) = age.Index == current ? ("Aktuelles Zeitalter", UiTheme.Positive)
                : age.Index < current ? ("✓ Erreicht", UiTheme.Positive)
                : job ? ("Aufstieg läuft", UiTheme.AccentHover)
                : next ? (NextAgeText(age), UiTheme.Warning)
                : ("Gesperrt", UiTheme.TextDim);
            running = job;
            dim = age.Index > current + 1;
            if (next) price = age.Cost;
        }
        bool selected = id == _selected;
        var b = new Button { Name = "Node_" + id, FocusMode = FocusModeEnum.None, TooltipText = tooltip(), ClipContents = true };
        StyleNode(b, accent, selected, tech == null ? AgeColor(age.Index) : (Color?)null);
        var col = CraftingStyle.Quiet(UiTheme.VBox(price == null ? 2 : 0));
        col.Name = "Col";
        col.SetAnchorsPreset(LayoutPreset.FullRect);
        col.OffsetLeft = 10; col.OffsetTop = price == null ? 6 : 4; col.OffsetRight = -8; col.OffsetBottom = price == null ? -6 : -4;
        b.AddChild(col);
        var head = CraftingStyle.Quiet(UiTheme.HBox(6));
        col.AddChild(head);
        if (!string.IsNullOrEmpty(icon)) head.AddChild(CraftingStyle.Icon(icon, 26));
        var title = CraftingStyle.Text(name, 14, dim ? UiTheme.TextDim : UiTheme.Text, bold: true);
        CraftingStyle.Ellipsis(title); // 0.49: the full name is the first line of the tooltip
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        title.CustomMinimumSize = new Vector2(10, 0);
        head.AddChild(title);
        var line = CraftingStyle.Text(state, 12, accent);
        line.Name = "State";
        col.AddChild(line);
        _live.Add(() =>
        {
            SetTip(b, tooltip());
            if (next && IsInstanceValid(line)) SetText(line, NextAgeText(age));
        });
        if (price is { Count: > 0 }) col.AddChild(PriceLine(price, width < ResearchTree.NodeWidth ? 3 : 4));
        if (running)
        {
            var bar = UiTheme.WorkBar(width - 20, 6);
            bar.Name = "Progress";
            col.AddChild(bar);
            _bars["node:" + id] = bar;
        }
        foreach (var c in AllChildren(b)) if (c is Control cc) cc.MouseFilter = MouseFilterEnum.Ignore;
        if (dim) b.Modulate = new Color(1, 1, 1, 0.7f);
        b.Pressed += () =>
        {
            Select(id);
            AudioManager.Play(Sfx.UiClick);
        };
        _nodes[id] = b;
        return b;
    }

    /// <summary>0.54: the price on a node as symbols with numbers, red where it is missing; more than <paramref name="most"/> goods end in "+2".</summary>
    HBoxContainer PriceLine(IReadOnlyList<BuildCost> cost, int most)
    {
        var line = CraftingStyle.Quiet(UiTheme.HBox(2));
        line.Name = "Price";
        var parts = new List<(Label Text, List<BuildCost> Of)>();
        void Add(string text, List<BuildCost> of)
        {
            var l = CraftingStyle.Text(text, 12, UiTheme.Text);
            line.AddChild(l);
            parts.Add((l, of));
        }
        for (int i = 0; i < Math.Min(most, cost.Count); i++)
        {
            if (i > 0) line.AddChild(CraftingStyle.Quiet(new Control { CustomMinimumSize = new Vector2(2, 0) }));
            line.AddChild(CraftingStyle.Icon(VillageRules.IconItemOf(cost[i].Item), 16));
            Add(cost[i].Amount.ToString(), new List<BuildCost> { cost[i] });
        }
        if (cost.Count > most) Add($" +{cost.Count - most}", cost.Skip(most).ToList());
        void Colour()
        {
            foreach (var (l, of) in parts)
                if (IsInstanceValid(l)) l.AddThemeColorOverride("font_color", of.All(c => StockOf(c.Item) + HeroOf(c.Item) >= c.Amount) ? UiTheme.Text : CraftingStyle.Missing);
        }
        Colour();
        _live.Add(Colour);
        return line;
    }

    /// <summary>State line of the next age: can the village advance right now?</summary>
    string NextAgeText(AgeDef age) => TechRules.AgeProblem(age, State, _store?.All, Team) == null && TechRules.MissingCost(age.Cost, StockOf, HeroOf) == null ? "Aufstieg möglich" : "Nächstes Zeitalter";

    static void SetText(Label l, string text)
    {
        if (l.Text != text) l.Text = text;
    }

    /// <summary>Only a real change: setting the same text again would close a tooltip being read.</summary>
    static void SetTip(Control c, string text)
    {
        if (IsInstanceValid(c) && c.TooltipText != text) c.TooltipText = text;
    }

    static IEnumerable<Node> AllChildren(Node n)
    {
        foreach (var c in n.GetChildren())
        {
            yield return c;
            foreach (var d in AllChildren(c)) yield return d;
        }
    }

    static void StyleNode(Button b, Color accent, bool selected, Color? ageColor)
    {
        var bg = ageColor is { } ac ? ac.Darkened(0.7f) with { A = 0.95f } : (UiTheme.Well with { A = 0.96f });
        var border = selected ? UiTheme.AccentHover : accent with { A = 0.55f };
        var normal = UiTheme.Box(bg, 8, border, selected ? 3 : 1, 0, 0);
        normal.BorderWidthLeft = 5;
        b.AddThemeStyleboxOverride("normal", normal);
        var hover = UiTheme.Box(bg.Lightened(0.08f), 8, selected ? UiTheme.AccentHover : accent, selected ? 3 : 1, 0, 0);
        hover.BorderWidthLeft = 5;
        b.AddThemeStyleboxOverride("hover", hover);
        b.AddThemeStyleboxOverride("pressed", hover);
    }

    /// <summary>0.44: the details of the chosen node on the right: the full card (effects, costs, time, "Erforschen"/"Aufsteigen").</summary>
    void RefreshDetail(TechTeamData t, int current)
    {
        _shownSelected = _selected;
        _liveDetail.Clear();
        foreach (var c in _detail.GetChildren())
        {
            _detail.RemoveChild(c);
            c.QueueFree();
        }
        // only the detail card's buttons, cards and bars belong to it
        foreach (var k in _buttons.Keys.ToList()) _buttons.Remove(k);
        foreach (var k in _cards.Keys.ToList()) _cards.Remove(k);
        foreach (var k in _bars.Keys.Where(k => !k.StartsWith("node:") && !k.StartsWith("queue:")).ToList()) _bars.Remove(k);
        foreach (var (id, b) in _nodes)
        {
            if (!IsInstanceValid(b)) continue;
            var tech = TechDatabase.Get(id);
            var age = TechDatabase.GetAge(id);
            var accent = b.GetNodeOrNull<Label>("Col/State")?.GetThemeColor("font_color") ?? UiTheme.TextDim;
            StyleNode(b, accent, id == _selected, tech == null && age != null ? AgeColor(age.Index) : null);
        }
        if (_selected == null) return;
        Control card = TechDatabase.Get(_selected) is { } tech2 ? TechCard(tech2, t)
            : TechDatabase.GetAge(_selected) is { } age2 ? AgeCard(age2, t, current) : null;
        if (card == null) return;
        card.CustomMinimumSize = new Vector2(DetailWidth - 12, 0);
        _detail.AddChild(card);
        if (TechDatabase.Get(_selected) is { } tech3 && tech3.Requires.Count > 0)
            _detail.AddChild(Wrapped("Braucht: " + string.Join(", ", tech3.Requires.Select(r => (t.Researched.Contains(r) ? "✓ " : "") + TechRules.NameOf(r))), 12, UiTheme.TextDim, DetailWidth - 12));
    }

    // ---------------------------------------------------------------- 0.37: Kriegsakademie as a tree

    /// <summary>0.37: the page of the Kriegsakademie is a tree (rows = branches, columns = ages) instead of age tabs.</summary>
    public bool IsTree => _building == WarAcademyRules.WarAcademy;

    /// <summary>0.37 (tests): the branch rows of the tree shown ("" when the page is no tree).</summary>
    public List<string> TreeRows { get; } = new();

    const float BranchWidth = 132, ArrowWidth = 26;

    /// <summary>
    /// 0.37: one row per branch (Truppenarten, Waffen der Truppen, Rüstung, Fernkampf, Wachtürme, Mauern, Held), one column per
    /// age with techs here; "→" between two columns where a tech needs one of the column before. 0.49: the same small nodes
    /// as on every other research page, the chosen one in full on the right.
    /// </summary>
    Control Tree(TechTeamData t, int current)
    {
        TreeRows.Clear();
        var techsAll = TechRules.TechsOf(_building); // 0.44: the branch tree keeps every age with techs (it has no tabs)
        var ages = TechDatabase.Ages.Where(a => techsAll.Any(t => Math.Max(0, TechDatabase.AgeIndex(t.Age)) == a.Index)).ToList();
        var techs = WarAcademyRules.Techs();
        var grid = new GridContainer { Name = "Tree", Columns = 1 + ages.Count * 2 - 1, MouseFilter = MouseFilterEnum.Ignore };
        grid.AddThemeConstantOverride("h_separation", 6);
        grid.AddThemeConstantOverride("v_separation", 8);
        // header: the ages
        grid.AddChild(TreeLabel("Zweig", "Pfeil: Die Forschung rechts braucht die links.", UiTheme.TextDim));
        for (int i = 0; i < ages.Count; i++)
        {
            if (i > 0) grid.AddChild(CraftingStyle.Quiet(new Control { CustomMinimumSize = new Vector2(ArrowWidth, 0) }));
            var head = new PanelContainer { Name = "TreeAge_" + ages[i].Id, CustomMinimumSize = new Vector2(AcademyNodeWidth, 0), MouseFilter = MouseFilterEnum.Pass };
            var c = AgeColor(ages[i].Index);
            head.AddThemeStyleboxOverride("panel", UiTheme.Box(c with { A = ages[i].Index <= current ? 0.25f : 0.12f }, 6, c with { A = 0.7f }, 1, 10, 4));
            string state = ages[i].Index == current ? "aktuell" : ages[i].Index < current ? "erreicht" : "noch nicht erreicht";
            head.TooltipText = $"{ages[i].Name}: {state}";
            var headText = CraftingStyle.Text($"{Roman(ages[i].Index + 1)} · {ages[i].Name}", 14, c.Lightened(0.25f), bold: true);
            CraftingStyle.Ellipsis(headText);
            head.AddChild(headText);
            grid.AddChild(head);
        }
        foreach (string branch in WarAcademyRules.UsedBranches())
        {
            var inRow = techs.Where(x => WarAcademyRules.BranchOf(x) == branch).ToList();
            if (inRow.Count == 0) continue;
            TreeRows.Add(branch);
            grid.AddChild(TreeLabel(branch, WarAcademyRules.BranchInfo(branch), UiTheme.Text));
            for (int i = 0; i < ages.Count; i++)
            {
                var here = inRow.Where(x => Math.Max(0, TechDatabase.AgeIndex(x.Age)) == ages[i].Index).ToList();
                if (i > 0)
                {
                    var before = inRow.Where(x => Math.Max(0, TechDatabase.AgeIndex(x.Age)) == ages[i - 1].Index).Select(x => x.Id).ToHashSet();
                    bool link = here.Any(x => x.Requires.Any(before.Contains));
                    var arrow = CraftingStyle.Text(link ? "→" : "", 26, UiTheme.AccentHover, bold: true);
                    arrow.Name = "Arrow";
                    arrow.CustomMinimumSize = new Vector2(ArrowWidth, 0);
                    arrow.HorizontalAlignment = HorizontalAlignment.Center;
                    arrow.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                    grid.AddChild(arrow);
                }
                var cell = CraftingStyle.Quiet(UiTheme.VBox(8));
                cell.CustomMinimumSize = new Vector2(AcademyNodeWidth, 0);
                foreach (var tech in here)
                {
                    var node = TreeNode(tech.Id, t, current, AcademyNodeWidth);
                    node.CustomMinimumSize = new Vector2(AcademyNodeWidth, ResearchTree.NodeHeight);
                    cell.AddChild(node);
                }
                grid.AddChild(cell);
            }
        }
        return grid;
    }

    static Control TreeLabel(string text, string tooltip, Color color)
    {
        var box = new PanelContainer { CustomMinimumSize = new Vector2(BranchWidth, 0), MouseFilter = MouseFilterEnum.Pass, TooltipText = tooltip };
        box.AddThemeStyleboxOverride("panel", UiTheme.Box((UiTheme.Well with { A = 0.85f }), 8, UiTheme.Line(0.05f), 1, 10, 6));
        var l = CraftingStyle.Text(text, 15, color, bold: true);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.CustomMinimumSize = new Vector2(BranchWidth - 20, 0);
        box.AddChild(l);
        return box;
    }

    void RefreshTabs(TechTeamData t, List<AgeDef> ages, int current)
    {
        foreach (var c in _tabs.GetChildren())
        {
            _tabs.RemoveChild(c);
            c.QueueFree();
        }
        _tabButtons.Clear();
        var own = TechRules.TechsOf(_building);
        foreach (var a in ages)
        {
            var techs = own.Where(x => Math.Max(0, TechDatabase.AgeIndex(x.Age)) == a.Index).ToList();
            string Label()
            {
                var now = State;
                int available = techs.Count(x => TechRules.StatusOf(x, now, out _) == TechStatus.Available);
                int running = now.Queue.Count(j => TechRules.BuildingOf(j.Id) == _building && (techs.Any(x => x.Id == j.Id) || j.Id == a.Id));
                bool advance = _building == VillageRules.TownCenter && a.Index == current + 1 && TechRules.AgeProblem(a, now, _store?.All, Team) == null;
                return $"{Roman(a.Index + 1)} · {a.Name}" + (running > 0 ? $" ({running} in Arbeit)" : advance ? " · Aufstieg möglich" : available > 0 && HasBuilding(_building) ? $" · {available} neu" : "");
            }
            var b = CraftingStyle.SmallButton(Label(), 0, 30, 14);
            _live.Add(() => { if (IsInstanceValid(b) && Label() is var text && b.Text != text) b.Text = text; });
            b.Name = "Tab_" + a.Id;
            b.FocusMode = FocusModeEnum.None;
            bool selected = a.Index == _ageTab;
            var c = selected ? AgeColor(a.Index).Darkened(0.45f) : (UiTheme.DisabledFill with { A = 0.95f });
            b.AddThemeStyleboxOverride("normal", UiTheme.Box(c, 6, selected ? AgeColor(a.Index) : UiTheme.Line(0.08f), selected ? 2 : 1, 12, 3));
            b.AddThemeStyleboxOverride("hover", UiTheme.Box(c.Lightened(0.1f), 6, AgeColor(a.Index), selected ? 2 : 1, 12, 3));
            b.AddThemeStyleboxOverride("pressed", UiTheme.Box(c, 6, AgeColor(a.Index), 2, 12, 3));
            if (a.Index > current) b.Modulate = new Color(0.6f, 0.6f, 0.6f, 0.85f); // 0.44: the next age is grey (later ages have no tab)
            b.TooltipText = a.Index < current ? $"{a.Name}: erreicht" : a.Index == current ? $"{a.Name}: aktuelles Zeitalter" : $"{a.Name}: ab Zeitalter {Roman(a.Index + 1)}, noch nicht erreicht";
            int index = a.Index;
            b.Pressed += () =>
            {
                ShowAge(index);
                AudioManager.Play(Sfx.UiClick);
            };
            _tabs.AddChild(b);
            _tabButtons[a.Id] = b;
        }
    }

    /// <summary>Accent colour of an age (by its position): Siedlung green, Dorf amber, Handwerk copper, Eisenzeit steel blue, Ritterzeit violet, Gildenzeit teal, Mechanik rose, Dampfzeit brass, Elektrozeit sky blue, Gnomen-Hochtechnik lime.</summary>
    internal static Color AgeColor(int index) => index switch
    {
        0 => new Color(0.45f, 0.78f, 0.42f),
        1 => new Color(0.95f, 0.74f, 0.30f),
        2 => new Color(0.90f, 0.47f, 0.30f),
        3 => new Color(0.48f, 0.66f, 0.95f),
        4 => new Color(0.75f, 0.55f, 0.95f),
        5 => new Color(0.35f, 0.82f, 0.76f),
        6 => new Color(0.95f, 0.52f, 0.68f),
        7 => new Color(0.80f, 0.64f, 0.40f),
        8 => new Color(0.40f, 0.80f, 1.00f),
        9 => new Color(0.72f, 0.95f, 0.35f),
        _ => Color.FromHsv((0.62f + index * 0.17f) % 1f, 0.45f, 0.92f), // 0.44: any number of ages (ages.json)
    };

    static string Roman(int n) => n switch { 1 => "I", 2 => "II", 3 => "III", 4 => "IV", 5 => "V", 6 => "VI", 7 => "VII", 8 => "VIII", 9 => "IX", 10 => "X", _ => n.ToString() };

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

    Control AgeCard(AgeDef a, TechTeamData t, int current)
    {
        bool reached = a.Index <= current;
        bool next = a.Index == current + 1;
        var job = t.Queue.FirstOrDefault(j => j.Id == a.Id);
        var box = new PanelContainer { Name = "AgeCard_" + a.Id, CustomMinimumSize = new Vector2(AgeWidth, CardHeight), MouseFilter = MouseFilterEnum.Pass };
        var border = a.Index == current ? UiTheme.AccentHover : next ? UiTheme.Warning with { A = 0.5f } : UiTheme.Line(0.06f);
        box.AddThemeStyleboxOverride("panel", UiTheme.Box(reached ? new Color(0.10f, 0.20f, 0.17f, 0.95f) : (UiTheme.Well with { A = 0.95f }), 8, border, a.Index == current ? 2 : 1, 12, 8));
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
            var costs = UiTables.CostRows(a.Cost, item => StockOf(item) + HeroOf(item)); // 0.36: cost table
            costs.Name = "Costs";
            col.AddChild(costs);
            LiveCosts(costs, a.Cost);
            var needs = TechRules.AgeNeeds(a);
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
            AddAction(col, a.Id, "Aufsteigen", AgeWidth - 24, () => UiTheme.Warning, () =>
            {
                string problem = TechRules.AgeProblem(a, State, _store?.All, Team);
                if (problem == null && TechRules.BuildingOf(a.Id) is { } where && !HasBuilding(where)) problem = $"Benötigt: {TechRules.NameOf(where)}";
                return problem;
            }, () => TechRules.MissingCost(a.Cost, StockOf, HeroOf), () => Send(new ResearchCommand(a.Id, _buildingId)));
        }
        return box;
    }

    static string MilestoneText(AgeDef a) =>
        a.Effects.Count == 0 ? "" : "\nMeilenstein: " + string.Join(", ", a.Effects.Select(TechRules.EffectText));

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
                int itemBase = StorageRules.Capacity(_store?.All, Team, "item.wood"), foodBase = StorageRules.Capacity(_store?.All, Team, "item.bread"); // 0.32: per food item
                lines.Add(TechRules.StorageBeforeAfter(itemBase, foodBase, before, after - before));
            }
            else if (e.Modifier == StoreRules.KeyLevels) // 0.36: research unlocks store levels
                lines.Add($"Lagerausbau „Lagerplatz“ (Dorfzentrum und jedes Lager einzeln, +{StoreRules.PercentPerLevel} % je Stufe): bis Stufe {StoreRules.MaxLevelFor(before)} → {StoreRules.MaxLevelFor(after)}\nAusbauen im Lager-Fenster (Reiter „Lager“).");
            else lines.Add(UiTables.Rich(new[] { TableRules.TechChange(e, before, after) })); // 0.36: real totals ("Tragekraft der Arbeiter: 10 → 15")
        }
        if (tech.WorkerLevel > 0) // 0.36: worker intelligence ladder (fixed order, for every worker of the village)
        {
            lines.Add($"Neu: {IntelligenceRules.Adds(tech.WorkerLevel)}");
            lines.Add($"Jetzt: Arbeiter-{IntelligenceRules.LevelText(TechRules.WorkerLevelOf(t))}");
            if (tech.WorkerLevel > 1 && TechRules.WorkerTech(tech.WorkerLevel - 1) is { } prev) lines.Add($"Feste Reihenfolge: braucht zuerst „{prev.Name}“");
        }
        if (!done && tech.Cost.Count > 0) lines.Add("Kosten:\n" + UiTables.Rich(TableRules.CostRows(tech.Cost, i => StockOf(i) + HeroOf(i))));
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
            TechStatus.Available => ((UiTheme.Row with { A = 0.95f }), UiTheme.Line(0.12f)),
            _ => ((UiTheme.Section with { A = 0.95f }), UiTheme.Line(0.05f)),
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
        name.AutowrapMode = TextServer.AutowrapMode.WordSmart; // 0.49: the details show the whole name
        name.CustomMinimumSize = new Vector2(CardWidth - 70, 0);
        htext.AddChild(name);
        htext.AddChild(CraftingStyle.Text(TechRules.AreaName(tech.Area), 12, UiTheme.TextDim));
        // 0.36: bonuses and costs as small tables (name | value, green good, red missing)
        // 0.49: a line without a number takes the whole width; next to the empty column of the numbers it broke after two words.
        var effects = CraftingStyle.Quiet(UiTheme.VBox(2));
        effects.Name = "Effects";
        var numbers = new List<TableRow>();
        void AddNumbers()
        {
            if (numbers.Count == 0) return;
            var table = UiTables.EffectRows(numbers);
            foreach (var l in table.GetChildren())
                if (l is Label el && el.HorizontalAlignment != HorizontalAlignment.Right)
                {
                    el.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                    el.CustomMinimumSize = new Vector2(CardWidth - 100, 0);
                }
            effects.AddChild(table);
            numbers = new List<TableRow>();
        }
        foreach (var row in TableRules.TechRows(tech))
        {
            if (!string.IsNullOrEmpty(row.Value))
            {
                numbers.Add(row);
                continue;
            }
            AddNumbers();
            effects.AddChild(Wrapped(row.Label ?? "", 12, UiTheme.TextDim, CardWidth - 20));
        }
        AddNumbers();
        col.AddChild(effects);
        if (status != TechStatus.Done)
        {
            col.AddChild(CraftingStyle.Text($"Dauer: {CraftingStyle.Seconds(tech.Seconds)}", 12, UiTheme.TextDim));
            var costs = UiTables.CostRows(tech.Cost, item => StockOf(item) + HeroOf(item));
            costs.Name = "Costs";
            col.AddChild(costs);
            LiveCosts(costs, tech.Cost);
        }
        col.AddChild(CraftingStyle.Quiet(new Control { SizeFlagsVertical = SizeFlags.ExpandFill }));
        switch (status)
        {
            case TechStatus.Done:
                col.AddChild(CraftingStyle.Text(TechRules.GivenWorkerLevel(tech, t) ? "✓ Vorhanden (Start der Welt)" : "✓ Erforscht", 14, UiTheme.Positive, bold: true)); // 0.36: worker ladder
                break;
            case TechStatus.Researching:
            case TechStatus.Queued:
                AddProgress(col, tech.Id, CardWidth - 20);
                if (status == TechStatus.Queued) col.AddChild(CraftingStyle.Text("Wartet", 12, UiTheme.TextDim));
                AddButton(col, tech.Id, "Abbrechen", true, null, () => Send(new CancelResearchCommand(tech.Id)));
                break;
            default:
                AddAction(col, tech.Id, "Erforschen", CardWidth - 20, () => status == TechStatus.Locked ? UiTheme.TextDim : UiTheme.Warning, () =>
                {
                    string where = TechRules.BuildingOf(tech.Id);
                    return reason ?? (HasBuilding(where) ? null : $"Benötigt: {TechRules.NameOf(where)}");
                }, () => TechRules.MissingCost(tech.Cost, StockOf, HeroOf), () => Send(new ResearchCommand(tech.Id, _buildingId)));
                break;
        }
        if (status == TechStatus.Locked) box.Modulate = new Color(1, 1, 1, 0.85f);
        _liveDetail.Add(() => SetTip(box, TechTooltip(tech, State, status == TechStatus.Done)));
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
        _queueEmpty.Visible = jobs.Count == 0;
        int elsewhere = t.Queue.Count - jobs.Count;
        _queueEmpty.Text = elsewhere > 0 ? $"Nichts in Forschung ({elsewhere} in anderen Gebäuden)" : "Nichts in Forschung";
        foreach (var job in jobs)
        {
            var entry = CraftingStyle.Quiet(UiTheme.VBox(2));
            entry.CustomMinimumSize = new Vector2(170, 0);
            bool running = TechRules.IsRunning(job, t);
            entry.AddChild(CraftingStyle.Text(TechRules.IsAge(job.Id) ? $"Aufstieg: {TechRules.NameOf(job.Id)}" : TechRules.NameOf(job.Id), 14, UiTheme.Text, bold: true));
            if (!running) entry.AddChild(CraftingStyle.Text("Wartet", 12, UiTheme.TextDim)); // 0.54: the building stands in the title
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
            string id = key.StartsWith("queue:") ? key[6..] : key.StartsWith("node:") ? key[5..] : key;
            var job = t.Queue.FirstOrDefault(j => j.Id == id);
            if (job == null) { bar.Value = 0; continue; }
            // 0.36: moves on at the server's speed between updates, never backwards (ProgressClock).
            if (!_clocks.TryGetValue(key, out var clock)) _clocks[key] = clock = new ProgressClock();
            double rate = TechRules.IsRunning(job, t) && _session.Buildings?.Get(job.BuildingId)?.Construction == null ? job.Rate : 0;
            bar.Value = Math.Clamp(clock.Observe(job.Id, job.Progress, _clockNow, rate) / TechRules.SecondsOf(id), 0, 1);
        }
    }

    void AddProgress(Container parent, string id, float width)
    {
        var bar = UiTheme.WorkBar(width, 8);
        bar.Name = "Progress";
        parent.AddChild(bar);
        _bars[id] = bar;
    }

    /// <summary>0.49: the cost table follows the stock without a rebuild.</summary>
    void LiveCosts(GridContainer table, IReadOnlyList<BuildCost> cost) =>
        _liveDetail.Add(() => { if (IsInstanceValid(table)) UiTables.Fill(table, TableRules.CostRows(cost, item => StockOf(item) + HeroOf(item))); });

    /// <summary>
    /// 0.49: the button of something that can be started and, above it, why not yet; both follow the stock in place. Missing
    /// goods are red in the cost table already, so <paramref name="missing"/> only goes into the button's tooltip.
    /// </summary>
    void AddAction(Container parent, string id, string text, float width, Func<Color> color, Func<string> problem, Func<string> missing, Action pressed)
    {
        if (LookOnly) problem = () => RemoteView.TextFar;
        string first = problem();
        var why = Wrapped(first ?? "", 12, color(), width);
        why.Name = "Problem";
        why.Visible = first != null;
        parent.AddChild(why);
        AddButton(parent, id, text, false, first ?? missing(), pressed);
        var b = _buttons[id];
        _liveDetail.Add(() =>
        {
            if (!IsInstanceValid(b) || !IsInstanceValid(why)) return;
            string now = problem(), all = now ?? missing();
            SetText(why, now ?? "");
            why.Visible = now != null;
            bool off = all != null || _session?.Actions == null;
            if (b.Disabled != off) b.Disabled = off;
            SetTip(b, all ?? "");
        });
    }

    void AddButton(Container parent, string id, string text, bool cancel, string problem, Action pressed)
    {
        if (LookOnly) problem = RemoteView.TipLook;
        var b = CraftingStyle.SmallButton(text, 0, 28, 14);
        b.Name = "Action";
        b.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        b.Disabled = problem != null || _session?.Actions == null;
        b.TooltipText = problem ?? (cancel ? "Die Kosten kommen ins Dorflager zurück." : "");
        if (!cancel) // the disabled look has its own style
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

    void Send(GameCommand command)
    {
        if (!FarAway()) _session?.Actions?.Send(command);
    }
}
