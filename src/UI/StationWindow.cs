using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// Own crafting window of a station building (workbench, campfire; 0.10), opened centred on the screen
/// when the player uses the building (Main.OpenBuildingWindow), together with the inventory. Left: the
/// station's recipes, details with the ingredients in the inventory, the amount selector and
/// "Herstellen" (StationCraftCommand: the ingredients move into the station). Right: the station's
/// orders with the progress of the running unit and cancel buttons (StationCancelCommand) and the
/// output slots (click: take the stack, right click: half; StationTakeCommand). Shows the building's
/// Crafting state from session.Buildings (the authority's on a host, the mirror's on a client), so
/// everybody at the station sees the same orders and output. Created lazily by <see cref="OpenFor"/>
/// as child "Station" of the HUD.
/// </summary>
public partial class StationWindow : Control, INeedsMouse
{
    const float LeftWidth = 360;
    const float RightWidth = 292;
    const float SlotSize = 64;
    const int RowGap = 5;
    const int MaxListRows = 4;
    const int MaxQueueRows = 4;

    readonly PanelContainer _panel;
    readonly Label _title, _status;
    readonly ScrollContainer _listScroll;
    readonly VBoxContainer _list;
    readonly Control _detailIcon;
    readonly Label _detailName, _detailInfo, _total, _reason;
    readonly VBoxContainer _ingredients;
    readonly AmountSelector _amount;
    readonly Button _craft;
    readonly Label _ordersTitle, _ordersEmpty;
    readonly Button _cancelAll;
    readonly ScrollContainer _queueScroll;
    readonly VBoxContainer _queueList;
    readonly HBoxContainer _output;
    readonly List<CraftingRecipeRow> _rows = new();
    readonly List<CraftingQueueRow> _queueRows = new();
    readonly List<Button> _slots = new();

    WorldSession _session;
    InventoryWindow _inventoryWindow;
    BuildingStore _store;
    Inventory _inventory;
    string _selected;
    int _count = 1;
    int _maxUnits;
    double _rangeCheck;
    bool _dirty = true;
    string _queueKey = "";
    double _stateTime;
    int _lastProduced = -1;
    // 0.34: progress of the running unit when the last state arrived and the value shown. On the host the building
    // object is the authority's own and its Progress is live, so adding the elapsed time to it counted the time twice
    // and the bar jumped back at every flush (jitter); now it extrapolates only from the remembered value, never backwards.
    double _baseProgress, _shownProgress;
    int _baseProduced = -1;

    public long BuildingId { get; private set; }
    public bool IsOpen => Visible;
    public Rect2 PanelRect => IsOpen ? _panel.GetGlobalRect() : new Rect2();

    /// <summary>Finds or creates the window under the HUD and opens it for a crafting station.</summary>
    public static StationWindow OpenFor(Control hud, WorldSession session, long buildingId)
    {
        var w = hud.GetNodeOrNull<StationWindow>("Station");
        if (w == null)
        {
            w = new StationWindow { Name = "Station", Visible = false };
            hud.AddChild(w);
        }
        w.Bind(session);
        w.Open(buildingId);
        return w;
    }

    /// <summary>The window under the HUD, or null if it was never opened.</summary>
    public static StationWindow Find(Control hud) => hud?.GetNodeOrNull<StationWindow>("Station");

    public StationWindow()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Stop, MouseForcePassScrollEvents = false };
        _panel.AddThemeStyleboxOverride("panel",
            UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, new Color(1, 1, 1, 0.08f), 1, 0, 0), 16, 0.4f));
        // Centred by anchors; WindowPlacement only moves it aside when it would cover the inventory.
        _panel.AnchorLeft = _panel.AnchorRight = _panel.AnchorTop = _panel.AnchorBottom = 0.5f;
        _panel.GrowHorizontal = _panel.GrowVertical = GrowDirection.Both;
        AddChild(_panel);
        var margin = CraftingStyle.Quiet(UiTheme.Margin(18, 12, 16, 16));
        _panel.AddChild(margin);
        var col = CraftingStyle.Quiet(UiTheme.VBox(10));
        margin.AddChild(col);

        // Header: name of the building, status, close.
        var header = CraftingStyle.Quiet(UiTheme.HBox(10));
        col.AddChild(header);
        _title = CraftingStyle.Text("Werkstatt", 24, UiTheme.Text, bold: true);
        header.AddChild(_title);
        _status = CraftingStyle.Text("", 14, UiTheme.TextDim);
        _status.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        CraftingStyle.Ellipsis(_status);
        header.AddChild(_status);
        var close = UiTheme.Button("×", 34, 34, 22);
        close.FocusMode = FocusModeEnum.None;
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        close.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0, 0, 0, 0), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(new Color(1, 1, 1, 0.08f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.Pressed += Close;
        header.AddChild(WikiWindow.Spot()); // 0.49: "?" beside ×
        header.AddChild(close);

        var body = CraftingStyle.Quiet(UiTheme.HBox(16));
        col.AddChild(body);

        // ---- left: recipes, details, amount, "Herstellen"
        var left = CraftingStyle.Quiet(UiTheme.VBox(8));
        left.CustomMinimumSize = new Vector2(LeftWidth, 0);
        body.AddChild(left);
        left.AddChild(CraftingStyle.Text("Rezepte", 15, UiTheme.AccentHover, bold: true));
        _listScroll = new ScrollContainer { Name = "Recipes", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, VerticalScrollMode = ScrollContainer.ScrollMode.Reserve, MouseFilter = MouseFilterEnum.Pass };
        left.AddChild(_listScroll);
        _list = CraftingStyle.Quiet(UiTheme.VBox(RowGap));
        _list.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _listScroll.AddChild(_list);

        var detail = new PanelContainer { MouseFilter = MouseFilterEnum.Pass };
        detail.AddThemeStyleboxOverride("panel", CraftingStyle.Section);
        left.AddChild(detail);
        var dcol = CraftingStyle.Quiet(UiTheme.VBox(8));
        detail.AddChild(dcol);
        var head = CraftingStyle.Quiet(UiTheme.HBox(12));
        dcol.AddChild(head);
        _detailIcon = CraftingStyle.Icon(null, 48);
        head.AddChild(_detailIcon);
        var dtext = CraftingStyle.Quiet(UiTheme.VBox(1));
        dtext.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        dtext.Alignment = BoxContainer.AlignmentMode.Center;
        head.AddChild(dtext);
        _detailName = CraftingStyle.Text("", 18, UiTheme.Text, bold: true);
        CraftingStyle.Ellipsis(_detailName);
        dtext.AddChild(_detailName);
        _detailInfo = CraftingStyle.Text("", 13, UiTheme.TextDim);
        CraftingStyle.Ellipsis(_detailInfo);
        dtext.AddChild(_detailInfo);
        dcol.AddChild(CraftingStyle.Text("Zutaten (im Inventar / benötigt)", 13, UiTheme.AccentHover));
        _ingredients = CraftingStyle.Quiet(UiTheme.VBox(4));
        dcol.AddChild(_ingredients);
        _amount = new AmountSelector { Name = "Amount" };
        _amount.Changed += SetCount;
        dcol.AddChild(_amount);
        var craftRow = CraftingStyle.Quiet(UiTheme.HBox(6));
        dcol.AddChild(craftRow);
        _total = CraftingStyle.Text("", 14, UiTheme.TextDim);
        _total.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        craftRow.AddChild(_total);
        _craft = UiTheme.Button("Herstellen", 128, 36, 17);
        _craft.FocusMode = FocusModeEnum.None;
        _craft.AddThemeStyleboxOverride("normal", UiTheme.Box(UiTheme.Accent.Darkened(0.2f), 6, UiTheme.AccentHover with { A = 0.6f }, 1, 12, 4));
        _craft.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Accent, 6, UiTheme.AccentHover, 1, 12, 4));
        _craft.AddThemeStyleboxOverride("pressed", UiTheme.Box(UiTheme.Accent.Darkened(0.35f), 6, UiTheme.AccentHover, 1, 12, 4));
        _craft.AddThemeStyleboxOverride("disabled", UiTheme.Box(new Color(0.10f, 0.15f, 0.18f, 0.7f), 6, null, 0, 12, 4));
        _craft.Pressed += CraftPressed;
        craftRow.AddChild(_craft);
        _reason = CraftingStyle.Text("", 13, UiTheme.Warning);
        _reason.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _reason.CustomMinimumSize = new Vector2(LeftWidth - 30, 0);
        dcol.AddChild(_reason);

        // ---- right: orders and output
        var right = CraftingStyle.Quiet(UiTheme.VBox(8));
        right.CustomMinimumSize = new Vector2(RightWidth, 0);
        body.AddChild(right);
        var ohead = CraftingStyle.Quiet(UiTheme.HBox(8));
        right.AddChild(ohead);
        _ordersTitle = CraftingStyle.Text("Aufträge", 15, UiTheme.AccentHover, bold: true);
        _ordersTitle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        ohead.AddChild(_ordersTitle);
        _cancelAll = CraftingStyle.SmallButton("Alle abbrechen", 0, 28, 13);
        _cancelAll.Pressed += () => Cancel(-1);
        ohead.AddChild(_cancelAll);
        _queueScroll = new ScrollContainer { Name = "Orders", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, VerticalScrollMode = ScrollContainer.ScrollMode.Reserve, MouseFilter = MouseFilterEnum.Pass };
        right.AddChild(_queueScroll);
        _queueList = CraftingStyle.Quiet(UiTheme.VBox(RowGap));
        _queueList.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _queueScroll.AddChild(_queueList);
        _ordersEmpty = CraftingStyle.Text("Keine Aufträge. Die Zutaten wandern beim Auftrag hierher, die Station arbeitet auch, wenn du weggehst.", 13, UiTheme.TextDim);
        _ordersEmpty.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _ordersEmpty.CustomMinimumSize = new Vector2(RightWidth, 0);
        right.AddChild(_ordersEmpty);
        right.AddChild(CraftingStyle.Quiet(new Control { SizeFlagsVertical = SizeFlags.ExpandFill }));
        right.AddChild(CraftingStyle.Text("Ausgabe", 15, UiTheme.AccentHover, bold: true));
        _output = CraftingStyle.Quiet(UiTheme.HBox(6));
        right.AddChild(_output);
        for (int i = 0; i < StationCraftRules.OutputSlots; i++) _output.AddChild(MakeSlot(i));
        // 0.36: no "Klick: ins Inventar" hint in buildings (only the player inventory and the store explain it); the slots' tooltips say it
    }

    Button MakeSlot(int index)
    {
        var btn = new Button
        {
            Name = $"Output{index}",
            CustomMinimumSize = new Vector2(SlotSize, SlotSize),
            FocusMode = FocusModeEnum.None,
            ExpandIcon = true,
            IconAlignment = HorizontalAlignment.Center,
            VerticalIconAlignment = VerticalAlignment.Top,
            Alignment = HorizontalAlignment.Right,
            ClipText = false,
            ButtonMask = MouseButtonMask.Left | MouseButtonMask.Right,
        };
        SlotLook.Apply(btn, SlotSize); // 0.15: looks (and hovers) like an inventory slot
        btn.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: false } mb && btn.GetGlobalRect().HasPoint(mb.GlobalPosition))
            {
                if (mb.ButtonIndex == MouseButton.Left) Take(index, 0);
                else if (mb.ButtonIndex == MouseButton.Right) Take(index, -1);
            }
        };
        _slots.Add(btn);
        return btn;
    }

    // ---------------------------------------------------------------- open / close

    void Bind(WorldSession session)
    {
        if (ReferenceEquals(_session, session) && ReferenceEquals(_store, session?.Buildings) && ReferenceEquals(_inventory, session?.Inventory)) return;
        Unsubscribe();
        _session = session;
        _store = session?.Buildings;
        _inventory = session?.Inventory;
        if (IsInsideTree()) Subscribe();
    }

    void Subscribe()
    {
        if (_store != null) _store.Changed += OnBuildingChanged;
        if (_inventory != null) _inventory.Changed += OnInventoryChanged;
    }

    void Unsubscribe()
    {
        if (_store != null) _store.Changed -= OnBuildingChanged;
        if (_inventory != null) _inventory.Changed -= OnInventoryChanged;
    }

    public override void _EnterTree() => Subscribe();
    public override void _ExitTree() => Unsubscribe();

    void OnBuildingChanged(Building b)
    {
        if (b.Id != BuildingId) return;
        _dirty = true;
        RememberProgress(b.Crafting);
    }

    /// <summary>0.34: remembers the running unit's progress at this moment (base of the local extrapolation).</summary>
    void RememberProgress(StationState s)
    {
        _stateTime = Time.GetTicksMsec() / 1000.0;
        _baseProgress = s?.Progress ?? 0;
        int produced = s?.Produced ?? 0;
        if (produced != _baseProduced || _baseProgress <= 1e-6) _shownProgress = 0; // a new unit: the bar may start over
        _baseProduced = produced;
    }

    void OnInventoryChanged() => _dirty = true;

    public void Open(long buildingId)
    {
        var b = _store?.Get(buildingId);
        var def = BuildingDatabase.Get(b?.Def);
        if (!StationCraftRules.IsCraftStation(def)) return;
        bool same = Visible && BuildingId == buildingId;
        BuildingId = buildingId;
        _title.Text = def.Name;
        RoleTag.Attach(_title, def); // 0.15: player or village building
        if (!same)
        {
            BuildRows(def);
            _queueKey = "";
            _lastProduced = b.Crafting?.Produced ?? 0;
        }
        HookInventoryWindow();
        Visible = true;
        _dirty = true;
        _rangeCheck = 0.25;
        _baseProduced = -1;
        RememberProgress(b.Crafting);
        Refresh();
        Place();
        if (!same) AudioManager.Play(Sfx.InventoryOpen);
    }

    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        BuildingId = 0;
        UnhookInventoryWindow();
        AudioManager.Play(Sfx.InventoryClose);
    }

    void HookInventoryWindow()
    {
        var inv = GetParent()?.GetNodeOrNull<InventoryWindow>("Inventory");
        if (inv == _inventoryWindow) return;
        UnhookInventoryWindow();
        _inventoryWindow = inv;
        if (inv != null) inv.Closed += OnInventoryClosed;
    }

    void UnhookInventoryWindow()
    {
        if (_inventoryWindow == null) return;
        _inventoryWindow.Closed -= OnInventoryClosed;
        _inventoryWindow = null;
    }

    void OnInventoryClosed() => Close();

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("ui"); // 0.15 profiler
        if (!Visible) return;
        _rangeCheck -= delta;
        if (_rangeCheck <= 0)
        {
            _rangeCheck = 0.25;
            var b = _store?.Get(BuildingId);
            if (b == null || (GetTree().GetFirstNodeInGroup(PlayerCharacter.LocalGroup) is PlayerCharacter p
                && StationRules.Distance(b, p.WorldX, p.WorldZ) > GameAuthority.StationRange + 1.0))
            {
                Close();
                return;
            }
        }
        if (_dirty) Refresh();
        UpdateProgress();
        Place();
    }

    /// <summary>Centred on the screen; moved left just enough not to cover the inventory window.</summary>
    void Place()
    {
        var inv = _inventoryWindow != null && _inventoryWindow.IsOpen ? _inventoryWindow.PanelRect : new Rect2();
        WindowPlacement.CenterAvoiding(_panel, GetViewportRect().Size, inv);
    }

    // ---------------------------------------------------------------- content

    StationState State => _store?.Get(BuildingId)?.Crafting;
    RecipeDef SelectedRecipe => RecipeDatabase.Get(_selected);

    void BuildRows(BuildingDef def)
    {
        foreach (var row in _rows)
        {
            _list.RemoveChild(row);
            row.QueueFree();
        }
        _rows.Clear();
        foreach (var recipe in StationCraftRules.RecipesFor(def))
        {
            var row = new CraftingRecipeRow(recipe) { Name = recipe.Id };
            var r = recipe;
            row.Pressed += () =>
            {
                Select(r.Id);
                AudioManager.Play(Sfx.UiClick);
            };
            _rows.Add(row);
            _list.AddChild(row);
        }
        if (!_rows.Exists(r => r.Recipe.Id == _selected)) _selected = _rows.Count > 0 ? _rows[0].Recipe.Id : null;
        _count = 1;
        float want = Math.Min(_rows.Count, MaxListRows) * (CraftingRecipeRow.Height + RowGap) - RowGap;
        _listScroll.CustomMinimumSize = new Vector2(0, Math.Max(0, want));
    }

    void Select(string recipeId)
    {
        if (_selected != recipeId) _count = 1;
        _selected = recipeId;
        _dirty = true;
        Refresh();
    }

    void SetCount(int count)
    {
        _count = Math.Clamp(count, 1, Math.Max(1, _maxUnits));
        _dirty = true;
        Refresh();
    }

    void Refresh()
    {
        _dirty = false;
        var b = _store?.Get(BuildingId);
        if (b == null) return;
        var s = b.Crafting ?? new StationState();
        var have = RecipeRules.Counts(_inventory);
        foreach (var row in _rows)
        {
            if (LockOf(row.Recipe) != null) row.SetLocked();
            else row.SetAvailable(RecipeRules.MaxUnits(row.Recipe, have));
            row.Selected = row.Recipe.Id == _selected;
        }
        RefreshDetail(s, have);
        RefreshOrders(s);
        RefreshOutput(s);
        _status.Text = s.Orders?.Count > 0 || s.Status == StationCraftRules.StatusOutputFull ? s.Status : "";
        if (DefenseRules.Wrecked(b)) _status.Text = DefenseRules.TextWrecked; // 0.36: below 20 % it does not work
        _status.AddThemeColorOverride("font_color", s.Status == StationCraftRules.StatusOutputFull ? UiTheme.Warning : s.Working ? UiTheme.Positive : UiTheme.TextDim);
        if (s.Produced > _lastProduced && _lastProduced >= 0) AudioManager.Play(Sfx.CraftDone);
        _lastProduced = s.Produced;
    }

    void RefreshDetail(StationState s, Dictionary<string, int> have)
    {
        foreach (var c in _ingredients.GetChildren())
        {
            _ingredients.RemoveChild(c);
            c.QueueFree();
        }
        var recipe = SelectedRecipe;
        if (recipe == null)
        {
            _maxUnits = 0;
            SetCraftState(false, "Hier gibt es keine Rezepte.");
            return;
        }
        if (_detailIcon.GetChildCount() > 0 && _detailIcon.GetChild(0) is TextureRect t) t.Texture = GameData.Icon(recipe.MainOutput);
        var outputs = new List<string>();
        foreach (var o in recipe.Outputs) outputs.Add($"{o.Count} {ItemDatabase.NameOf(o.Item)}");
        _detailName.Text = recipe.DisplayName;
        _detailInfo.Text = $"Ergibt {string.Join(", ", outputs)} · {CraftingStyle.Seconds(recipe.CraftSeconds)} je Stück";

        _maxUnits = RecipeRules.MaxUnits(recipe, have);
        if (_maxUnits >= 1) _count = Math.Clamp(_count, 1, _maxUnits);
        _amount.SetEnabled(true);
        _amount.SetMax(_maxUnits);
        _amount.SetValue(_count);
        _total.Text = $"{_count} Stück · {CraftingStyle.Seconds(_count * recipe.CraftSeconds)}";
        foreach (var input in recipe.Inputs)
        {
            int n = have.GetValueOrDefault(input.Item);
            int need = input.Count * _count;
            var line = CraftingStyle.Quiet(UiTheme.HBox(8));
            line.AddChild(CraftingStyle.Icon(input.Item, 26));
            var name = CraftingStyle.Text(ItemDatabase.NameOf(input.Item), 15, UiTheme.Text);
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            line.AddChild(name);
            var amount = CraftingStyle.Text($"{n} / {need}", 15, n >= need ? UiTheme.Positive : CraftingStyle.Missing, bold: true);
            amount.CustomMinimumSize = new Vector2(64, 0);
            amount.HorizontalAlignment = HorizontalAlignment.Right;
            line.AddChild(amount);
            _ingredients.AddChild(line);
        }
        var orders = s.Orders ?? new List<StationOrder>();
        bool merges = orders.Count > 0 && orders[^1].RecipeId == recipe.Id && orders[^1].Count < RecipeRules.MaxUnitsPerJob;
        if (_session?.Actions == null) SetCraftState(false, "");
        else if (LockOf(recipe) is { } locked) SetCraftState(false, locked);
        else if (_maxUnits < 1) SetCraftState(false, $"Zutaten fehlen: {RecipeRules.MissingText(recipe, have)}");
        else if (orders.Count >= StationCraftRules.MaxOrders && !merges)
            SetCraftState(false, $"{GameAuthority.TextStationOrdersFull} (höchstens {StationCraftRules.MaxOrders}).");
        else SetCraftState(true, "");
    }

    /// <summary>0.49: "Benötigt: Forschung …" for a recipe the clan may not make yet, else null (the server checks it too).</summary>
    string LockOf(RecipeDef recipe) => TechRules.RecipeLock(recipe.Id, _session?.Tech?.Of(VillageRules.LocalTeam));

    void SetCraftState(bool enabled, string reason)
    {
        _craft.Disabled = !enabled;
        _reason.Text = reason ?? "";
        _reason.Visible = _reason.Text != "";
        if (!enabled) _amount.SetEnabled(false);
    }

    void RefreshOrders(StationState s)
    {
        var orders = s.Orders ?? new List<StationOrder>();
        var key = string.Join(";", orders.ConvertAll(o => $"{o.RecipeId}"));
        if (key != _queueKey)
        {
            _queueKey = key;
            foreach (var row in _queueRows)
            {
                _queueList.RemoveChild(row);
                row.QueueFree();
            }
            _queueRows.Clear();
            for (int i = 0; i < orders.Count; i++)
            {
                var row = new CraftingQueueRow(i, JobOf(orders[i], s, i), Cancel) { Name = $"Order{i}" };
                row.Cancel.TooltipText = "Abbrechen – die Zutaten kommen zurück";
                _queueRows.Add(row);
                _queueList.AddChild(row);
            }
            float want = Math.Min(orders.Count, MaxQueueRows) * (CraftingQueueRow.Height + RowGap) - RowGap;
            _queueScroll.CustomMinimumSize = new Vector2(0, Math.Max(0, want));
        }
        for (int i = 0; i < _queueRows.Count && i < orders.Count; i++) _queueRows[i].SetJob(JobOf(orders[i], s, i), LocalNow);
        _ordersTitle.Text = orders.Count > 0 ? $"Aufträge · {orders.Count}/{StationCraftRules.MaxOrders}" : "Aufträge";
        _cancelAll.Visible = orders.Count > 1;
        _ordersEmpty.Visible = orders.Count == 0;
        _queueScroll.Visible = orders.Count > 0;
    }

    static double LocalNow => Time.GetTicksMsec() / 1000.0;

    /// <summary>An order as a CraftJob for CraftingQueueRow: the running one extrapolates the station's progress locally.</summary>
    CraftJob JobOf(StationOrder o, StationState s, int index)
    {
        var r = RecipeDatabase.Get(o.RecipeId);
        double duration = index == 0 && s.ProgressMax > 0 ? s.ProgressMax : r?.CraftSeconds ?? 1;
        double shown = index == 0 ? _baseProgress + (s.Working ? Math.Max(0, LocalNow - _stateTime) : 0) : 0;
        shown = Math.Clamp(shown, 0, duration);
        if (index == 0)
        {
            shown = Math.Max(shown, Math.Min(_shownProgress, duration)); // never backwards within one unit
            _shownProgress = shown;
        }
        return new CraftJob(o.RecipeId, Math.Max(1, o.Count), index == 0 ? LocalNow - shown : 0, duration);
    }

    void UpdateProgress()
    {
        var s = State;
        if (s?.Orders == null || s.Orders.Count == 0 || _queueRows.Count == 0) return;
        _queueRows[0].SetJob(JobOf(s.Orders[0], s, 0), LocalNow);
    }

    void RefreshOutput(StationState s)
    {
        var slots = new SlotData[StationCraftRules.OutputSlots];
        foreach (var d in s.Output ?? new List<SlotData>())
            if (d != null && d.Slot >= 0 && d.Slot < slots.Length && d.Count > 0 && !string.IsNullOrEmpty(d.Item)) slots[d.Slot] = d;
        for (int i = 0; i < _slots.Count; i++)
        {
            var d = slots[i];
            SlotLook.Set(_slots[i], d?.Item, d?.Count ?? 0); // 0.15
        }
    }

    // ---------------------------------------------------------------- commands

    void Send(GameCommand c)
    {
        if (_session?.Actions == null || BuildingId == 0) return;
        _session.Actions.Send(c);
        AudioManager.Play(Sfx.UiClick);
    }

    void CraftPressed()
    {
        var recipe = SelectedRecipe;
        if (recipe == null || _craft.Disabled) return;
        Send(new StationCraftCommand(BuildingId, recipe.Id, _count));
        _count = 1;
        _dirty = true;
    }

    void Cancel(int index) => Send(new StationCancelCommand(BuildingId, index));

    /// <summary>Output slot → inventory; count 0 = whole stack, -1 = half.</summary>
    void Take(int slot, int count)
    {
        var d = State?.Output?.Find(x => x != null && x.Slot == slot && x.Count > 0);
        if (d == null) return;
        int n = count < 0 ? Math.Max(1, d.Count / 2) : count;
        Send(new StationTakeCommand(BuildingId, slot, -1, n));
    }

    // ---------------------------------------------------------------- test hooks (tour)

    internal void SelectRecipe(string recipeId) => Select(recipeId);
    internal bool PressAmount(string label)
    {
        Refresh();
        return _amount.Press(label);
    }
    internal int Amount => _count;
    internal int MaxUnits => _maxUnits;

    internal bool CraftEnabled
    {
        get
        {
            Refresh();
            return !_craft.Disabled;
        }
    }

    internal void PressCraft()
    {
        Refresh();
        if (!_craft.Disabled) CraftPressed();
    }

    internal void PressCancel(int index) => Cancel(index);
    /// <summary>Right click on an output slot: takes half of the stack.</summary>
    internal void TakeHalf(int slot) => Take(slot, -1);
    internal string ReasonText => _reason.Text;
    internal int OrderRowCount => _queueRows.Count;
    internal double RunningProgress => _queueRows.Count > 0 ? _queueRows[0].Progress : -1;
    internal Control OutputSlot(int index) => index >= 0 && index < _slots.Count ? _slots[index] : null;
    internal int OutputCount(string item) => StationCraftRules.OutputCount(State, item);

    /// <summary>First output slot holding the item, -1 if none.</summary>
    internal int OutputSlotOf(string item) => State?.Output?.Find(d => d != null && d.Item == item && d.Count > 0)?.Slot ?? -1;
}

/// <summary>Placement of the centred building windows (stations, machines).</summary>
internal static class WindowPlacement
{
    const float Edge = 8, Gap = 12;

    /// <summary>
    /// Centres a panel anchored at the screen centre (anchors 0.5, grow both) by its minimum size; if it
    /// would cover <paramref name="avoid"/> (the open inventory on the right) it moves left just enough,
    /// and it never leaves the screen.
    /// </summary>
    public static void CenterAvoiding(Control panel, Vector2 screen, Rect2 avoid)
    {
        var size = panel.GetCombinedMinimumSize();
        // 0.38: the inventory keeps its place at the right edge (InventoryAnchor) and is never covered: a window too wide
        // for the room left of it (the town centre at 1280×720 UI units) is drawn a little smaller instead.
        float scale = 1f;
        if (avoid.Size.X > 0)
        {
            float room = avoid.Position.X - Gap - Edge;
            if (size.X > room && room > 0) scale = Mathf.Max(MinScale, room / size.X);
        }
        if (!Mathf.IsEqualApprox(panel.Scale.X, scale))
        {
            panel.PivotOffset = Vector2.Zero;
            panel.Scale = new Vector2(scale, scale);
        }
        var eff = size * scale;
        float x = (screen.X - eff.X) / 2;
        if (avoid.Size.X > 0 && x + eff.X > avoid.Position.X - Gap && x < avoid.End.X)
            x = avoid.Position.X - Gap - eff.X;
        x = Mathf.Clamp(x, Edge, Mathf.Max(Edge, screen.X - eff.X - Edge));
        float y = Below(panel, screen, eff.Y, (screen.Y - eff.Y) / 2);
        // Anchored at the screen centre: offsets from it (the panel draws scaled from its top-left corner).
        float left = Mathf.Round(x - screen.X / 2), top = Mathf.Round(y - screen.Y / 2);
        if (panel.OffsetLeft != left || panel.OffsetTop != top || panel.OffsetRight != left + size.X || panel.OffsetBottom != top + size.Y)
        {
            panel.OffsetLeft = left;
            panel.OffsetTop = top;
            panel.OffsetRight = left + size.X;
            panel.OffsetBottom = top + size.Y;
        }
    }

    /// <summary>0.49: lower edge of the resource bar with a gap (0 without a bar): windows start below it.</summary>
    public static float BarBottom(Node inWindow)
    {
        for (var n = inWindow; n != null; n = n.GetParent())
            if (n is Hud hud) return hud.Resources.PanelRect is { Size.Y: > 0 } bar ? bar.End.Y + 6 : 0;
        return 0;
    }

    /// <summary>0.49: top of a window of this height near <paramref name="wish"/>: on the screen and below the resource bar (only a window too high for that covers it).</summary>
    public static float Below(Node inWindow, Vector2 screen, float height, float wish)
    {
        float last = Mathf.Max(Edge, screen.Y - height - Edge);
        return Mathf.Clamp(wish, Mathf.Min(last, Mathf.Max(Edge, BarBottom(inWindow))), last);
    }

    /// <summary>0.38: smallest drawing scale of a window squeezed beside the inventory.</summary>
    const float MinScale = 0.75f;
}
