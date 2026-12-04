using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox.UI;

/// <summary>
/// Crafting window (roadmap stages 18 and 21), toggled with "toggle_crafting" (C) or opened by using a
/// station: recipe list on top (recipes by hand first, then one group per station – "Werkbank",
/// "Lagerfeuer" – greyed with a hint while no such station is within StationRules.Range of the
/// local player, checked against session.Buildings),
/// details of the selected recipe (ingredients with free/needed counts, duration, amount,
/// "Herstellen") and the crafting queue with the progress of the running unit and cancel
/// buttons. Sends CraftCommand / CancelCraftCommand through session.Actions; shows
/// session.Crafting (the authority's queue on a host, the mirror's on a client) and refreshes
/// when the inventory or the queue changes. Plays "craft_done" when a unit of the local player
/// is finished (also while closed).
/// </summary>
/// <remarks>
/// Layout: a full-screen, input-transparent root holds the panel on the left side (the inventory
/// window sits on the right, so both fit side by side down to 1280×720) and the item tooltip.
/// The panel stops clicks and the mouse wheel, so nothing reaches the world behind it.
/// </remarks>
public partial class CraftingWindow : Control
{
    const float PanelWidth = 440;
    const float ScreenMargin = 24;
    /// <summary>Kept free at the bottom of the screen (control hint bar).</summary>
    const float BottomReserve = 168; // hint bar plus the health/food/water display in the bottom left corner
    const int RowGap = 5;

    readonly PanelContainer _panel;
    readonly Label _subtitle;
    readonly ScrollContainer _listScroll;
    readonly VBoxContainer _list;
    readonly Label _listEmpty;

    readonly Control _detailIcon;
    readonly Label _detailName;
    readonly Label _detailInfo;
    readonly VBoxContainer _ingredients;
    readonly Button _minus, _plus, _one, _five, _max;
    readonly Label _countLabel;
    readonly Button _craft;
    readonly Label _reason;
    readonly HBoxContainer _detailHead;

    readonly Label _queueTitle;
    readonly Button _cancelAll;
    readonly ScrollContainer _queueScroll;
    readonly VBoxContainer _queueList;
    readonly Label _queueEmpty;
    readonly Label _keyHint;

    readonly ItemTooltip _tooltip;

    readonly List<CraftingRecipeRow> _rows = new();
    readonly List<CraftingQueueRow> _queueRows = new();
    /// <summary>Group headers of the station recipes: station → status label.</summary>
    readonly Dictionary<string, Label> _stationHeaders = new();
    readonly List<Control> _headerControls = new();
    /// <summary>Stations near the local player at the last check (station ids).</summary>
    readonly HashSet<string> _nearStations = new();
    double _stationCheck;
    BuildingStore _buildings;

    WorldSession _session;
    Inventory _inventory;
    CraftQueue _queue;
    IGameActions _actions;
    bool _subscribed;
    bool _dirty = true;
    bool _queueDirty = true;
    bool _layoutDirty = true;
    Vector2 _lastViewport;
    string _selected;
    int _count = 1;
    int _maxFree;
    Control _tooltipFor;
    Vector2 _pointer = new(-1, -1);
    int _scrollPending;

    // Sound when a unit is finished: a gain (or the "dropped" notice) followed by a queue update
    // in the same frame in which the running job lost a unit.
    List<CraftJob> _lastJobs = new();
    ulong _gainFrame = ulong.MaxValue;

    public CraftingWindow()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Stop, MouseForcePassScrollEvents = false };
        _panel.AddThemeStyleboxOverride("panel",
            UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, new Color(1, 1, 1, 0.08f), 1, 0, 0), 16, 0.4f));
        _panel.CustomMinimumSize = new Vector2(PanelWidth, 0);
        AddChild(_panel);

        var margin = CraftingStyle.Quiet(UiTheme.Margin(18, 12, 16, 16));
        _panel.AddChild(margin);
        var col = CraftingStyle.Quiet(UiTheme.VBox(10));
        margin.AddChild(col);

        // Header: title, "von Hand", close button.
        var header = CraftingStyle.Quiet(UiTheme.HBox(10));
        col.AddChild(header);
        header.AddChild(CraftingStyle.Text("Herstellen", 24, UiTheme.Text, bold: true));
        _subtitle = CraftingStyle.Text("von Hand · ohne Werkbank", 14, UiTheme.TextDim);
        _subtitle.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _subtitle.ClipText = true; // station names must not widen the panel
        _subtitle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(_subtitle);
        header.AddChild(CraftingStyle.Quiet(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill }));
        var close = UiTheme.Button("×", 34, 34, 22);
        close.FocusMode = FocusModeEnum.None;
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        close.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0, 0, 0, 0), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(new Color(1, 1, 1, 0.08f), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("pressed", UiTheme.Box(new Color(1, 1, 1, 0.14f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.Pressed += () =>
        {
            Close();
            AudioManager.Play(Sfx.InventoryClose);
        };
        header.AddChild(close);

        // Recipe list.
        _listScroll = new ScrollContainer
        {
            Name = "Recipes",
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            MouseFilter = MouseFilterEnum.Pass,
        };
        col.AddChild(_listScroll);
        _list = CraftingStyle.Quiet(UiTheme.VBox(RowGap));
        _list.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _listScroll.AddChild(_list);
        _listEmpty = CraftingStyle.Text("Keine Rezepte geladen.", 15, UiTheme.TextDim);
        col.AddChild(_listEmpty);

        // Details of the selected recipe.
        var detail = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
        detail.AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        col.AddChild(detail);
        var dcol = CraftingStyle.Quiet(UiTheme.VBox(8));
        detail.AddChild(dcol);

        _detailHead = CraftingStyle.Quiet(UiTheme.HBox(12));
        dcol.AddChild(_detailHead);
        _detailIcon = CraftingStyle.Icon(null, 52);
        _detailIcon.MouseFilter = MouseFilterEnum.Pass;
        _detailIcon.MouseEntered += () => ShowTooltip(_detailIcon, SelectedRecipe?.MainOutput, 1);
        _detailIcon.MouseExited += () => HideTooltip(_detailIcon);
        _detailHead.AddChild(_detailIcon);
        var dtext = CraftingStyle.Quiet(UiTheme.VBox(1));
        dtext.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        dtext.Alignment = BoxContainer.AlignmentMode.Center;
        _detailHead.AddChild(dtext);
        _detailName = CraftingStyle.Text("", 19, UiTheme.Text, bold: true);
        _detailName.ClipText = true;
        dtext.AddChild(_detailName);
        _detailInfo = CraftingStyle.Text("", 13, UiTheme.TextDim);
        dtext.AddChild(_detailInfo);

        dcol.AddChild(CraftingStyle.Text("Zutaten (frei / benötigt)", 13, UiTheme.AccentHover));
        _ingredients = CraftingStyle.Quiet(UiTheme.VBox(4));
        dcol.AddChild(_ingredients);

        // Amount and "Herstellen".
        var amount = CraftingStyle.Quiet(UiTheme.HBox(6));
        dcol.AddChild(amount);
        amount.AddChild(CraftingStyle.Text("Menge", 14, UiTheme.TextDim));
        _minus = CraftingStyle.SmallButton("−", 30);
        _minus.Pressed += () => SetCount(_count - 1);
        amount.AddChild(_minus);
        _countLabel = CraftingStyle.Text("1", 17, UiTheme.Text, bold: true);
        _countLabel.CustomMinimumSize = new Vector2(32, 0);
        _countLabel.HorizontalAlignment = HorizontalAlignment.Center;
        amount.AddChild(_countLabel);
        _plus = CraftingStyle.SmallButton("+", 30);
        _plus.Pressed += () => SetCount(_count + 1);
        amount.AddChild(_plus);
        _one = CraftingStyle.SmallButton("1", 34);
        _one.Pressed += () => SetCount(1);
        amount.AddChild(_one);
        _five = CraftingStyle.SmallButton("5", 34);
        _five.Pressed += () => SetCount(5);
        amount.AddChild(_five);
        _max = CraftingStyle.SmallButton("Max", 48);
        _max.Pressed += () => SetCount(Math.Max(1, _maxFree));
        amount.AddChild(_max);
        amount.AddChild(CraftingStyle.Quiet(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill }));

        _craft = UiTheme.Button("Herstellen", 128, 36, 17);
        _craft.FocusMode = FocusModeEnum.None;
        _craft.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _craft.AddThemeStyleboxOverride("normal", UiTheme.Box(UiTheme.Accent.Darkened(0.2f), 6, UiTheme.AccentHover with { A = 0.6f }, 1, 12, 4));
        _craft.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Accent, 6, UiTheme.AccentHover, 1, 12, 4));
        _craft.AddThemeStyleboxOverride("pressed", UiTheme.Box(UiTheme.Accent.Darkened(0.35f), 6, UiTheme.AccentHover, 1, 12, 4));
        _craft.AddThemeStyleboxOverride("disabled", UiTheme.Box(new Color(0.10f, 0.15f, 0.18f, 0.7f), 6, null, 0, 12, 4));
        _craft.Pressed += CraftPressed;
        amount.AddChild(_craft);

        _reason = CraftingStyle.Text("", 13, UiTheme.Warning);
        _reason.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _reason.CustomMinimumSize = new Vector2(PanelWidth - 70, 0);
        dcol.AddChild(_reason);

        // Queue.
        var qhead = CraftingStyle.Quiet(UiTheme.HBox(8));
        col.AddChild(qhead);
        _queueTitle = CraftingStyle.Text("Warteschlange", 16, UiTheme.Text, bold: true);
        _queueTitle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        qhead.AddChild(_queueTitle);
        _cancelAll = CraftingStyle.SmallButton("Alle abbrechen", 0, 28, 13);
        _cancelAll.Pressed += () => Cancel(-1);
        qhead.AddChild(_cancelAll);

        _queueScroll = new ScrollContainer
        {
            Name = "Queue",
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            MouseFilter = MouseFilterEnum.Pass,
        };
        col.AddChild(_queueScroll);
        _queueList = CraftingStyle.Quiet(UiTheme.VBox(RowGap));
        _queueList.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _queueScroll.AddChild(_queueList);
        _queueEmpty = CraftingStyle.Text("Nichts in Arbeit. Zutaten werden erst genommen, wenn ein Stück fertig ist.", 13, UiTheme.TextDim);
        _queueEmpty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _queueEmpty.CustomMinimumSize = new Vector2(PanelWidth - 40, 0);
        col.AddChild(_queueEmpty);

        _keyHint = CraftingStyle.Text("", 12, UiTheme.TextDim);
        col.AddChild(_keyHint);

        _tooltip = new ItemTooltip { Name = "Tooltip" };
        AddChild(_tooltip);
    }

    // ---------------------------------------------------------------- public API

    public bool IsOpen => Visible;

    /// <summary>A game started: recipes are checked against session.Inventory, commands go through session.Actions, the queue is session.Crafting.</summary>
    public void Bind(WorldSession session)
    {
        Unsubscribe();
        _session = session;
        _inventory = session?.Inventory;
        _queue = session?.Crafting;
        _actions = session?.Actions;
        _buildings = session?.Buildings;
        _lastJobs = _queue?.ToList() ?? new List<CraftJob>();
        _gainFrame = ulong.MaxValue;
        Subscribe();
        BuildRecipeRows();
        _dirty = _queueDirty = _layoutDirty = true;
    }

    public void Open()
    {
        if (_pointer.X < 0 && IsInsideTree()) _pointer = GetGlobalMousePosition();
        Visible = true;
        // Session parts may have been replaced after Bind (e.g. the client's mirror objects).
        if (_session != null && (!ReferenceEquals(_session.Crafting, _queue) || !ReferenceEquals(_session.Actions, _actions)
            || !ReferenceEquals(_session.Inventory, _inventory) || !ReferenceEquals(_session.Buildings, _buildings))) Bind(_session);
        if (_rows.Count != RecipeDatabase.All.Count) BuildRecipeRows();
        UpdateNearStations();
        string key = InputSetup.DescribeAction("toggle_crafting", 0, shortForm: true);
        _keyHint.Text = string.IsNullOrEmpty(key) ? "Esc schließen" : $"{key} oder Esc schließen";
        _dirty = _queueDirty = _layoutDirty = true;
        Refresh();
        ScrollToSelected();
    }

    public void Close()
    {
        Visible = false;
        _tooltip.Visible = false;
        _tooltipFor = null;
    }

    public void Toggle()
    {
        if (IsOpen) Close();
        else Open();
    }

    /// <summary>True while the pointer is over the window (the world hover tooltip is hidden then).</summary>
    public bool IsPointerOver => IsOpen && _panel.GetGlobalRect().HasPoint(_pointer);

    /// <summary>Screen rectangle of the panel while open, otherwise empty.</summary>
    public Rect2 PanelRect => IsOpen ? _panel.GetGlobalRect() : new Rect2();

    // ---------------------------------------------------------------- lifecycle

    public override void _EnterTree()
    {
        Subscribe();
        _dirty = _queueDirty = _layoutDirty = true;
    }

    public override void _ExitTree() => Unsubscribe();

    public override void _Input(InputEvent e)
    {
        if (e is InputEventMouse m) _pointer = m.Position;
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        var viewport = GetViewportRect().Size;
        if (viewport != _lastViewport)
        {
            _lastViewport = viewport;
            _layoutDirty = true;
            ScrollToSelected();
        }
        _stationCheck -= delta;
        if (_stationCheck <= 0)
        {
            _stationCheck = 0.25;
            if (UpdateNearStations()) _dirty = true;
        }
        if (_dirty || _queueDirty) Refresh();
        else if (_layoutDirty) FitLayout();
        if (_scrollPending > 0 && --_scrollPending == 0) ApplyScrollToSelected();
        double now = Now;
        foreach (var row in _queueRows) row.UpdateProgress(now);
        if (_tooltip.Visible) PlaceTooltip();
    }

    void Subscribe()
    {
        if (_subscribed || !IsInsideTree() || _session == null) return;
        if (_inventory != null) _inventory.Changed += OnInventoryChanged;
        if (_queue != null) _queue.Changed += OnQueueChanged;
        if (_actions != null) _actions.EventReceived += OnEvent;
        if (_buildings != null)
        {
            _buildings.Added += OnBuildingsChanged;
            _buildings.Removed += OnBuildingsChanged;
        }
        _subscribed = true;
    }

    void Unsubscribe()
    {
        if (!_subscribed) return;
        if (_inventory != null) _inventory.Changed -= OnInventoryChanged;
        if (_queue != null) _queue.Changed -= OnQueueChanged;
        if (_actions != null) _actions.EventReceived -= OnEvent;
        if (_buildings != null)
        {
            _buildings.Added -= OnBuildingsChanged;
            _buildings.Removed -= OnBuildingsChanged;
        }
        _subscribed = false;
    }

    void OnInventoryChanged() => _dirty = true;

    void OnBuildingsChanged(Building b) => _stationCheck = 0;

    /// <summary>Recomputes which stations are near the local player; true if that changed.</summary>
    bool UpdateNearStations()
    {
        var near = new HashSet<string>();
        if (_buildings != null && IsInsideTree() && GetTree().GetFirstNodeInGroup(PlayerCharacter.LocalGroup) is PlayerCharacter p)
        {
            foreach (var b in _buildings.All)
            {
                var def = BuildingDatabase.Get(b.Def);
                if (!string.IsNullOrEmpty(def?.Station) && StationRules.Distance(b, p.WorldX, p.WorldZ) <= StationRules.Range) near.Add(def.Station);
            }
        }
        if (near.SetEquals(_nearStations)) return false;
        _nearStations.Clear();
        _nearStations.UnionWith(near);
        return true;
    }

    bool StationNear(RecipeDef recipe) => recipe == null || !recipe.NeedsStation || _nearStations.Contains(recipe.Station);

    void OnQueueChanged()
    {
        _dirty = true;
        _queueDirty = true;
    }

    double Now => _session?.Changes?.Now ?? 0;

    // ---------------------------------------------------------------- events (sound)

    void OnEvent(GameEvent e)
    {
        switch (e)
        {
            case ItemsGainedEvent { From: null }:
                _gainFrame = Engine.GetProcessFrames();
                break;
            case NoticeEvent n when n.Text == GameAuthority.TextInventoryFullDropped:
                _gainFrame = Engine.GetProcessFrames();
                break;
            case CraftQueueEvent q:
                var before = _lastJobs;
                var after = q.Jobs ?? new List<CraftJob>();
                _lastJobs = new List<CraftJob>(after);
                bool sameFrame = _gainFrame == Engine.GetProcessFrames();
                _gainFrame = ulong.MaxValue;
                if (sameFrame && UnitFinished(before, after))
                {
                    CraftedUnits++;
                    AudioManager.Play(Sfx.CraftDone);
                }
                break;
        }
    }

    /// <summary>The running job lost exactly one unit (or ended with its last unit) between two queue states.</summary>
    static bool UnitFinished(List<CraftJob> before, List<CraftJob> after)
    {
        if (before.Count == 0) return false;
        var first = before[0];
        if (after.Count > 0 && after[0].RecipeId == first.RecipeId && after[0].Count == first.Count - 1) return true;
        return first.Count == 1 && after.Count == before.Count - 1;
    }

    /// <summary>Units the local player finished since the game started (test hook; the sound plays for each).</summary>
    public int CraftedUnits { get; private set; }

    // ---------------------------------------------------------------- commands

    RecipeDef SelectedRecipe => RecipeDatabase.Get(_selected);

    void Select(RecipeDef recipe)
    {
        if (recipe == null) return;
        if (_selected != recipe.Id) _count = 1;
        _selected = recipe.Id;
        _dirty = true;
        Refresh();
        ScrollToSelected();
    }

    /// <summary>Keeps the selected recipe visible in the (possibly scrolled) list, two frames later (after the containers' layout pass).</summary>
    void ScrollToSelected() => _scrollPending = 2;

    void ApplyScrollToSelected()
    {
        int index = _rows.FindIndex(r => r.Recipe.Id == _selected);
        float view = _listScroll.Size.Y;
        if (index < 0 || view <= 0) return;
        float top = _rows[index].Position.Y;
        // Keep the group header above the first row of a group visible as well.
        if (index == 0 || _rows[index - 1].Recipe.Station != _rows[index].Recipe.Station) top = Mathf.Max(0, top - 30);
        float bottom = _rows[index].Position.Y + CraftingRecipeRow.Height;
        int scroll = _listScroll.ScrollVertical;
        if (top < scroll) _listScroll.ScrollVertical = (int)top;
        else if (bottom > scroll + view) _listScroll.ScrollVertical = (int)Mathf.Ceil(bottom - view);
    }

    void SetCount(int count)
    {
        int max = _maxFree >= 1 ? _maxFree : RecipeRules.MaxUnitsPerJob;
        _count = Math.Clamp(count, 1, Math.Max(1, max));
        _dirty = true;
        Refresh();
    }

    void CraftPressed()
    {
        var recipe = SelectedRecipe;
        if (recipe == null || _actions == null || _craft.Disabled) return;
        _actions.Send(new CraftCommand(recipe.Id, _count));
        AudioManager.Play(Sfx.UiClick);
        _count = 1;
        _dirty = true;
    }

    void Cancel(int index)
    {
        if (_actions == null) return;
        _actions.Send(new CancelCraftCommand(index));
        AudioManager.Play(Sfx.UiClick);
    }

    // ---------------------------------------------------------------- refresh

    void BuildRecipeRows()
    {
        foreach (var row in _rows)
        {
            _list.RemoveChild(row);
            row.QueueFree();
        }
        _rows.Clear();
        foreach (var header in _headerControls)
        {
            _list.RemoveChild(header);
            header.QueueFree();
        }
        _headerControls.Clear();
        _stationHeaders.Clear();
        // Recipes by hand first (file order), then one group per station (in order of first appearance).
        var ordered = new List<RecipeDef>();
        foreach (var recipe in RecipeDatabase.All)
            if (!recipe.NeedsStation && recipe.Handcraft) ordered.Add(recipe);
        var stations = new List<string>();
        foreach (var recipe in RecipeDatabase.All)
            if (recipe.NeedsStation && !stations.Contains(recipe.Station)) stations.Add(recipe.Station);
        foreach (var station in stations)
            foreach (var recipe in RecipeDatabase.All)
                if (recipe.Station == station) ordered.Add(recipe);
        string group = null;
        foreach (var recipe in ordered)
        {
            if (recipe.NeedsStation && recipe.Station != group)
            {
                group = recipe.Station;
                AddStationHeader(group);
            }
            var row = new CraftingRecipeRow(recipe) { Name = recipe.Id };
            var r = recipe;
            row.Pressed += () =>
            {
                Select(r);
                AudioManager.Play(Sfx.UiClick);
            };
            row.MouseEntered += () => ShowTooltip(row, r.MainOutput, 1);
            row.MouseExited += () => HideTooltip(row);
            _rows.Add(row);
            _list.AddChild(row);
        }
        if (SelectedRecipe == null && _rows.Count > 0) _selected = _rows[0].Recipe.Id;
        _layoutDirty = true;
    }

    void AddStationHeader(string station)
    {
        var h = CraftingStyle.Quiet(UiTheme.HBox(8));
        h.CustomMinimumSize = new Vector2(0, 26);
        var title = CraftingStyle.Text(StationRules.Name(station), 15, UiTheme.AccentHover, bold: true);
        h.AddChild(title);
        var status = CraftingStyle.Text("", 13, UiTheme.TextDim);
        status.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        status.HorizontalAlignment = HorizontalAlignment.Right;
        h.AddChild(status);
        _stationHeaders[station] = status;
        _headerControls.Add(h);
        _list.AddChild(h);
    }

    void Refresh()
    {
        bool queueChanged = _queueDirty;
        _dirty = false;
        _queueDirty = false;
        if (_rows.Count == 0 && RecipeDatabase.All.Count > 0) BuildRecipeRows();
        var jobs = _queue?.Jobs ?? (IReadOnlyList<CraftJob>)Array.Empty<CraftJob>();
        var free = RecipeRules.FreeAfterQueue(_inventory, jobs);
        var have = RecipeRules.Counts(_inventory);

        // List: how many of each recipe the free ingredients are enough for.
        _listEmpty.Visible = _rows.Count == 0;
        _listScroll.Visible = _rows.Count > 0;
        foreach (var row in _rows)
        {
            row.SetAvailable(RecipeRules.MaxUnits(row.Recipe, free), StationNear(row.Recipe));
            row.Selected = row.Recipe.Id == _selected;
        }
        foreach (var (station, status) in _stationHeaders)
        {
            bool near = _nearStations.Contains(station);
            status.Text = near ? "in der Nähe" : $"{(station == "campfire" ? "kein" : "keine")} {StationRules.Name(station)} in der Nähe";
            status.AddThemeColorOverride("font_color", near ? UiTheme.Positive : UiTheme.TextDim);
        }
        var nearNames = new List<string>();
        foreach (var station in _stationHeaders.Keys)
            if (_nearStations.Contains(station)) nearNames.Add(StationRules.Name(station));
        _subtitle.Text = nearNames.Count > 0 ? (nearNames.Count == 1 ? $"von Hand · {nearNames[0]}" : "von Hand · an Stationen") : "von Hand · ohne Werkbank";

        RefreshDetail(free, have, jobs);
        if (queueChanged) RebuildQueue(jobs);
        FitLayout();
    }

    void RefreshDetail(Dictionary<string, int> free, Dictionary<string, int> have, IReadOnlyList<CraftJob> jobs)
    {
        var recipe = SelectedRecipe;
        foreach (var c in _ingredients.GetChildren())
        {
            _ingredients.RemoveChild(c);
            c.QueueFree();
        }
        _detailHead.Visible = recipe != null;
        if (recipe == null)
        {
            _maxFree = 0;
            SetCraftState(false, "Wähle oben ein Rezept.");
            return;
        }

        SetIcon(_detailIcon, recipe.MainOutput);
        var outputs = new List<string>();
        foreach (var o in recipe.Outputs) outputs.Add($"{o.Count} {ItemDatabase.NameOf(o.Item)}");
        _detailName.Text = recipe.DisplayName;
        string where = recipe.NeedsStation ? $" · {StationRules.Name(recipe.Station)}" : "";
        _detailInfo.Text = $"Ergibt {string.Join(", ", outputs)} · {CraftingStyle.Seconds(recipe.CraftSeconds)} je Stück{where}";

        _maxFree = RecipeRules.MaxUnits(recipe, free);
        if (_maxFree >= 1) _count = Math.Clamp(_count, 1, _maxFree);
        _countLabel.Text = _count.ToString();

        foreach (var input in recipe.Inputs)
        {
            int freeCount = Math.Max(0, free.GetValueOrDefault(input.Item));
            int planned = have.GetValueOrDefault(input.Item) - freeCount;
            int need = input.Count * _count;
            var line = CraftingStyle.Quiet(UiTheme.HBox(8));
            line.MouseFilter = MouseFilterEnum.Pass;
            string item = input.Item;
            line.MouseEntered += () => ShowTooltip(line, item, Math.Max(1, have.GetValueOrDefault(item)));
            line.MouseExited += () => HideTooltip(line);
            line.AddChild(CraftingStyle.Icon(item, 28));
            var name = CraftingStyle.Text(ItemDatabase.NameOf(item), 15, UiTheme.Text);
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            line.AddChild(name);
            if (planned > 0) line.AddChild(CraftingStyle.Text($"{planned} verplant", 12, UiTheme.TextDim));
            var amount = CraftingStyle.Text($"{freeCount} / {need}", 15, freeCount >= need ? UiTheme.Positive : CraftingStyle.Missing, bold: true);
            amount.CustomMinimumSize = new Vector2(64, 0);
            amount.HorizontalAlignment = HorizontalAlignment.Right;
            line.AddChild(amount);
            _ingredients.AddChild(line);
        }

        bool merges = jobs.Count > 0 && jobs[^1].RecipeId == recipe.Id && jobs[^1].Count < RecipeRules.MaxUnitsPerJob;
        if (_actions == null) SetCraftState(false, "");
        else if (!StationNear(recipe)) SetCraftState(false, $"{StationRules.NeedText(recipe.Station)}.");
        else if (_maxFree < 1)
        {
            bool reserved = RecipeRules.MaxUnits(recipe, have) >= 1;
            SetCraftState(false, reserved
                ? "Die Zutaten sind schon für Aufträge in der Warteschlange verplant."
                : $"Zutaten fehlen: {RecipeRules.MissingText(recipe, free)}");
        }
        else if (jobs.Count >= RecipeRules.MaxJobs && !merges)
            SetCraftState(false, $"Warteschlange voll (höchstens {RecipeRules.MaxJobs} Aufträge).");
        else SetCraftState(true, "");

        _minus.Disabled = _count <= 1;
        _plus.Disabled = _maxFree < 1 || _count >= _maxFree;
        _one.Disabled = _maxFree < 1;
        _five.Disabled = _maxFree < 5;
        _max.Disabled = _maxFree < 1;
        _max.Text = _maxFree > 1 ? $"Max {_maxFree}" : "Max";
    }

    void SetCraftState(bool enabled, string reason)
    {
        _craft.Disabled = !enabled;
        _reason.Text = reason ?? "";
        _reason.Visible = _reason.Text != "";
        if (!enabled) _minus.Disabled = _plus.Disabled = _one.Disabled = _five.Disabled = _max.Disabled = true;
    }

    void RebuildQueue(IReadOnlyList<CraftJob> jobs)
    {
        foreach (var row in _queueRows)
        {
            if (_tooltipFor == row) HideTooltip(row);
            _queueList.RemoveChild(row);
            row.QueueFree();
        }
        _queueRows.Clear();
        double now = Now;
        for (int i = 0; i < jobs.Count; i++)
        {
            var row = new CraftingQueueRow(i, jobs[i], Cancel) { Name = $"Job{i}" };
            row.SetJob(jobs[i], now);
            _queueRows.Add(row);
            _queueList.AddChild(row);
        }
        _queueTitle.Text = jobs.Count > 0 ? $"Warteschlange · {jobs.Count}/{RecipeRules.MaxJobs}" : "Warteschlange";
        _cancelAll.Visible = jobs.Count > 1;
        _queueEmpty.Visible = jobs.Count == 0;
        _queueScroll.Visible = jobs.Count > 0;
        _layoutDirty = true;
    }

    /// <summary>
    /// Sizes the two scroll areas so the panel fits between the top margin and the hint bar
    /// (recipes get the rest after the queue), then centres the panel vertically on the left.
    /// </summary>
    void FitLayout()
    {
        _layoutDirty = false;
        var screen = GetViewportRect().Size;
        float avail = Mathf.Max(200, screen.Y - ScreenMargin - BottomReserve);

        float listWant = _list.GetCombinedMinimumSize().Y;
        float queueWant = _queueRows.Count * (CraftingQueueRow.Height + RowGap) - RowGap;
        _listScroll.CustomMinimumSize = Vector2.Zero;
        _queueScroll.CustomMinimumSize = Vector2.Zero;
        _panel.ResetSize();
        float fixedHeight = _panel.GetCombinedMinimumSize().Y;
        float spare = Mathf.Max(0, avail - fixedHeight);

        float queueH = Mathf.Max(0, Mathf.Min(queueWant, Mathf.Max(CraftingQueueRow.Height * 1.5f, spare * 0.4f)));
        float listH = Mathf.Max(0, Mathf.Min(listWant, Mathf.Max(CraftingRecipeRow.Height * 2f, spare - queueH)));
        _listScroll.CustomMinimumSize = new Vector2(0, listH);
        _queueScroll.CustomMinimumSize = new Vector2(0, queueH);
        _panel.ResetSize();

        var size = _panel.GetCombinedMinimumSize();
        float y = ScreenMargin + Mathf.Max(0, (avail - size.Y) / 2);
        _panel.Position = new Vector2(ScreenMargin, Mathf.Round(y));
        _panel.Size = new Vector2(Mathf.Max(PanelWidth, size.X), size.Y);
    }

    static void SetIcon(Control iconBack, string item)
    {
        if (iconBack.GetChildCount() > 0 && iconBack.GetChild(0) is TextureRect t) t.Texture = GameData.Icon(item);
    }

    // ---------------------------------------------------------------- tooltip

    void ShowTooltip(Control owner, string item, int count)
    {
        if (!Visible || string.IsNullOrEmpty(item) || ItemDatabase.Get(item) == null) return;
        _tooltipFor = owner;
        _tooltip.SetItem(new ItemStack(item, Math.Max(1, count)));
        _tooltip.Visible = true;
        PlaceTooltip();
    }

    void HideTooltip(Control owner)
    {
        if (_tooltipFor != owner) return;
        _tooltipFor = null;
        _tooltip.Visible = false;
    }

    /// <summary>Right of the panel, top aligned with the hovered control, clamped to the screen.</summary>
    void PlaceTooltip()
    {
        if (_tooltipFor == null || !IsInstanceValid(_tooltipFor) || !_tooltipFor.IsVisibleInTree())
        {
            _tooltip.Visible = false;
            _tooltipFor = null;
            return;
        }
        _tooltip.ResetSize();
        var size = _tooltip.Size;
        var screen = GetViewportRect().Size;
        var panel = _panel.GetGlobalRect();
        var owner = _tooltipFor.GetGlobalRect();
        const float gap = 8, edge = 8;
        float x = Mathf.Clamp(panel.End.X + gap, edge, Mathf.Max(edge, screen.X - size.X - edge));
        float y = Mathf.Clamp(owner.Position.Y, edge, Mathf.Max(edge, screen.Y - size.Y - edge));
        _tooltip.GlobalPosition = new Vector2(x, y).Round();
    }

    // ---------------------------------------------------------------- test hooks (tour)

    /// <summary>Selects a recipe as if its row was clicked.</summary>
    internal void SelectRecipe(string recipeId) => Select(RecipeDatabase.Get(recipeId));

    /// <summary>Sets the amount as the count buttons do.</summary>
    internal void SetAmount(int count) => SetCount(count);

    /// <summary>Presses "Herstellen" (does nothing while it is disabled).</summary>
    internal void PressCraft()
    {
        Refresh();
        if (!_craft.Disabled) CraftPressed();
    }

    /// <summary>Presses the × of queue row <paramref name="index"/> (-1 = "Alle abbrechen").</summary>
    internal void PressCancel(int index) => Cancel(index);

    internal bool CraftEnabled
    {
        get
        {
            Refresh();
            return !_craft.Disabled;
        }
    }

    internal string ReasonText => _reason.Text;
    internal int QueueRowCount => _queueRows.Count;
    internal double RunningProgress => _queueRows.Count > 0 ? _queueRows[0].Progress : -1;
    internal int MaxFree => _maxFree;
}
