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
/// Storage window of a chest (roadmap stage 22), shown left of the inventory window (0.49: which opens with
/// it only where the player moves items, InventoryBeside; else the button "Inventar"). Shows the building's Storage from session.Buildings and
/// refreshes on its Changed event; closes when the building is removed, when the player walks
/// farther than GameAuthority.StationRange + 1 m away or, at his own storage, when the inventory window closes.
/// Moving items sends StorageTransferCommand through session.Actions:
/// click a chest slot = take the stack, right click = take half, drag onto an inventory slot = take
/// it there; Shift+click on an inventory slot = put it into the chest, drag an inventory slot onto
/// a chest slot = put it there. Plays chest_open / chest_close.
/// </summary>
/// <remarks>
/// Layout: like the other windows a full-screen, input-transparent root holds the panel and the
/// tooltip. The panel stands left of the inventory, which keeps its place at the right edge. 0.54: the parts of a workplace
/// stand in two columns where there is room (TwoColumns54.cs), else in one that scrolls; a chest has six slot columns,
/// fewer beside the build menu or when they do not fit between the crafting window and the inventory.
/// </remarks>
public partial class StorageWindow : Control, INeedsMouse
{
    public const int Columns = 6; // 0.54: like the inventory
    const int ColumnsWithSettings = 5, ColumnsBesideMenu = 4;
    /// <summary>0.54: what the panel needs beside its body: margins, border, scroll bar.</summary>
    const float Chrome = 50;
    const int SlotGap = 6;
    const float Gap = 12;
    const float ScreenMargin = 24;
    const string DragSlotKey = "storage_slot";
    const string DragOwnerKey = "storage_window";

    readonly PanelContainer _panel;
    readonly BoundedScroll _body; // 0.40
    readonly TwoColumns _columns = new() { Name = "Columns" }; // 0.54
    readonly Label _title;
    readonly Label _usage;
    readonly GridContainer _grid;
    readonly ItemTooltip _tooltip;
    readonly List<StorageSlot> _slots = new();
    readonly HerdSection _herd = new(); // 0.14: pasture, chicken coop (HerdSection.cs)
    readonly UpgradeSection _upgrade = new(); // 0.15: building upgrades (UpgradeSection.cs)
    readonly WorkplaceSection _workplace; // 0.15: village work buildings: workers, recipe, "Mitarbeiten" (WorkplaceSection.cs)
    readonly TowerSection _tower = new(); // 0.31: watchtower: crew, "Hinauswerfen", hit points (TowerSection.cs)
    readonly List<Control> _extras = new(); // 0.15: parts other features register (BuildingWindowSections)
    readonly VBoxContainer _content; // 0.49: slots, their buttons and the hint
    readonly StorageBulkBar _bulk;
    readonly InventoryBeside _beside;

    /// <summary>0.49: the place of a part in the window: state 0–2, content 3, settings 4–7, residents 8–9, upgrades 10–11.</summary>
    static int OrderOf(Control part) => part switch
    {
        WorkplaceSection or TowerSection => 0,
        TransportSection => 1,
        PowerSection or HarbourSection or DroneSection or GroundSection or WonderSection => 2,
        VBoxContainer => 3,
        HerdSection => 4,
        FactorySection => 5,
        BuildingSettingsSection or FuelSection => 6,
        WorkAreaSection => 7,
        OccupantsSection => 9,
        UpgradeSection => 10,
        FocusSection => 11,
        _ => 8,
    };

    /// <summary>0.54: what the player sets, power and upgrades stand in the right column.</summary>
    static bool IsRight(Control part) => part is PowerSection or BuildingSettingsSection or FuelSection or WorkAreaSection or UpgradeSection or FocusSection;

    /// <summary>0.49 (tests): the names of the shown parts from top to bottom.</summary>
    public List<string> ShownParts => _columns.GetChildren().OfType<Control>().Where(c => c.Visible).Select(c => c.Name.ToString()).ToList();
    /// <summary>0.49: the buttons below the slots (tests).</summary>
    public StorageBulkBar Bulk => _bulk;
    /// <summary>0.49: the button "Inventar" (tests).</summary>
    public Button InventoryButton => _beside.Button;

    WorldSession _session;
    BuildingStore _store;
    InventoryWindow _inventoryWindow;
    bool _dirty = true;
    int _hovered = -1;
    int _dragFrom = -1;
    double _rangeCheck;
    Vector2 _pointer = new(-1, -1);

    public StorageWindow()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Stop, MouseForcePassScrollEvents = false };
        _panel.AddThemeStyleboxOverride("panel",
            UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, UiTheme.Line(0.08f), 1, 0, 0), 16, 0.4f));
        AddChild(_panel);

        var margin = CraftingStyle.Quiet(UiTheme.Margin(18, 14, 16, 16));
        _panel.AddChild(margin);
        var col = CraftingStyle.Quiet(UiTheme.VBox(10));
        margin.AddChild(col);

        var header = CraftingStyle.Quiet(UiTheme.HBox(8));
        col.AddChild(header);
        _title = CraftingStyle.Text("Truhe", 24, UiTheme.Text, bold: true);
        header.AddChild(_title);
        _usage = CraftingStyle.Text("", 14, UiTheme.TextDim);
        _usage.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        header.AddChild(_usage);
        header.AddChild(CraftingStyle.Quiet(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill }));
        var close = UiTheme.Button("×", 34, 34, 22);
        close.FocusMode = FocusModeEnum.None;
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        close.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0, 0, 0, 0), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Line(0.08f), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("pressed", UiTheme.Box(UiTheme.Line(0.14f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.Pressed += Close;
        _beside = new InventoryBeside(this, header); // 0.49: "Inventar" (InventoryBeside49.cs)
        header.AddChild(WikiWindow.Spot()); // 0.49: "?" beside ×
        header.AddChild(close);
        // 0.40: steam engine (upgrade, power, fuels) and mine (upgrade, focus) are higher than a small screen: all below the title scrolls.
        col.AddChild(_body = UiDialogs.Scroll(_columns, 1f));
        _body.BelowBar = true; // 0.49

        _farNote = CraftingStyle.Text(RemoteView.TextFar, 14, UiTheme.Warning, bold: true); // 0.40 "Gedankenlenkung"
        _farNote.Name = "FarNote";
        _farNote.MouseFilter = MouseFilterEnum.Pass;
        _farNote.TooltipText = RemoteView.TipFar;
        _farNote.Visible = false;
        col.AddChild(_farNote); // stays visible above the scrolled part
        col.MoveChild(_farNote, _body.GetIndex());

        _workplace = new WorkplaceSection(this); // 0.15: above the storage
        _grid = new GridContainer { Columns = Columns, MouseFilter = MouseFilterEnum.Ignore };
        _grid.AddThemeConstantOverride("h_separation", SlotGap);
        _grid.AddThemeConstantOverride("v_separation", SlotGap);
        _content = CraftingStyle.Quiet(UiTheme.VBox(8));
        _content.Name = "Content";
        _content.AddChild(_grid);
        _content.AddChild(_bulk = new StorageBulkBar(SendBulk)); // 0.49: "Alles nehmen", "Gleiches einlagern" … (StorageBulkBar49.cs)
        _hint = CraftingStyle.Text(HintPut, 13, UiTheme.TextDim);
        _hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _hint.CustomMinimumSize = new Vector2(220, 0);
        _content.AddChild(_hint);
        // 0.49: one order for every building: how it is doing (with the one thing to do about it), what lies in it, what the
        // player sets, who lives there, and the upgrades last.
        foreach (var factory in BuildingWindowSections.Factories)
            if (factory?.Invoke() is { } part) _extras.Add(part); // 0.15
        foreach (var part in new Control[] { _workplace, _tower, _content, _herd, _upgrade }.Concat(_extras).OrderBy(OrderOf)) _columns.Add(part, IsRight(part));

        _tooltip = new ItemTooltip { Name = "Tooltip", Visible = false, ZIndex = 50 }; // 0.54: over the inventory too
        AddChild(_tooltip);
        EnsureSlots(12);
    }

    // ---------------------------------------------------------------- public API

    public bool IsOpen => Visible;
    readonly Label _farNote;
    /// <summary>0.40: opened from afar ("Gedankenlenkung"): the window only shows things, nothing goes in or out (RemoteView).</summary>
    public bool OutOfReach { get; private set; }
    /// <summary>0.40: the reason shown while <see cref="OutOfReach"/> ("" = in reach; tests).</summary>
    public string FarText => _farNote.Visible ? _farNote.Text : "";
    /// <summary>0.14: the herd part of the window (pasture, coop; tests).</summary>
    public HerdSection Herd => _herd;
    /// <summary>0.15: the upgrade part of the window (tests).</summary>
    public UpgradeSection Upgrade => _upgrade;
    /// <summary>0.15: the village part of a work building's window (tests, Main hooks "Mitarbeiten").</summary>
    public WorkplaceSection Workplace => _workplace;
    /// <summary>0.34: the hint below the slots ("" while hidden; tests).</summary>
    public string HintText => _hint.Visible ? _hint.Text : "";
    /// <summary>0.31: the watchtower part of the window (tests, Main hooks "Selbst reparieren").</summary>
    public TowerSection Tower => _tower;
    /// <summary>True while the pointer is over the open panel or a chest slot is dragged.</summary>
    public bool IsPointerOver => IsOpen && (_dragFrom >= 0 || _panel.GetGlobalRect().HasPoint(_pointer));
    /// <summary>Screen rectangle of the panel while open, otherwise empty.</summary>
    public Rect2 PanelRect => IsOpen ? _panel.GetGlobalRect() : new Rect2();

    bool OverPanel(Vector2 at) => PanelRect.HasPoint(at);
    /// <summary>Id of the shown building, 0 = none.</summary>
    public long BuildingId { get; private set; }

    /// <summary>A game started: the chest content comes from session.Buildings, commands go through session.Actions.</summary>
    public void Bind(WorldSession session)
    {
        Close();
        Unsubscribe();
        _session = session;
        Subscribe();
    }

    /// <summary>Shows the storage of a building (must be a storage building in session.Buildings).</summary>
    public void Open(long buildingId)
    {
        if (_session != null && !ReferenceEquals(_session.Buildings, _store))
        {
            Unsubscribe();
            Subscribe();
        }
        var b = _store?.Get(buildingId);
        var def = BuildingDatabase.Get(b?.Def);
        if (def == null || (def.StorageSlots <= 0 && !BuildingRoleRules.IsWorkBuilding(def) && BuildingUseRules.UseOf(def) != BuildingUse.Power && !DefenseRules.IsTower(def) && def.Population <= 0 && !BuildingUseRules.InfoWindow(def))) return; // 0.38: Holzfällerhütte // 0.15: mine and well have no storage but a window; 0.16: power poles neither; 0.31: watchtowers
        bool wasOpen = Visible && BuildingId == buildingId;
        if (!wasOpen) _body.ScrollVertical = 0; // 0.40
        BuildingId = buildingId;
        _title.Text = string.IsNullOrWhiteSpace(def.Name) ? "Truhe" : HousingRules.NameOf(b, def); // 0.54: "nur Entnahme" stands in the hint
        RoleTag.Attach(_title, def); // 0.15: player or village building
        // 0.49: "Spielerlager" says it already; without the tag the build menu keeps its place beside the window.
        if (_title.GetParent().GetNodeOrNull<Label>(RoleTag.TagName) is { } tag && _title.Text.StartsWith("Spieler", StringComparison.Ordinal)) tag.Visible = false;
        EnsureSlots(UpgradeRules.StorageSlots(b, def)); // 0.15: upgraded buildings hold more
        _hint.Text = BuildingUseRules.AcceptsPlayerItems(def) ? HintPut : HintTake; // 0.13
        _usage.Visible = _slots.Count > 0; // 0.15
        UpdateReach(b); // 0.40
        _content.Visible = _grid.Visible = _slots.Count > 0 && !BuildingStock.ShowsAsFlow(def);
        _hint.Visible = _grid.Visible && !OutOfReach; // 0.31: production buildings show their storage once (WorkplaceSection)
        _usage.TooltipText = BuildingStock.ShowsAsFlow(def) ? "Belegte Lagerplätze (jeder Platz hält einen Stapel)" : "";
        if (!wasOpen) WantInventory(def); // 0.49
        HookInventoryWindow();
        if (_pointer.X < 0 && IsInsideTree()) _pointer = GetGlobalMousePosition();
        Visible = true;
        _rangeCheck = 0.25;
        _dirty = true;
        Refresh();
        if (!wasOpen) AudioManager.Play(Sfx.ChestOpen);
    }

    public void Close()
    {
        bool wasOpen = Visible;
        Visible = false;
        BuildingId = 0;
        _tooltip.Visible = false;
        _hovered = -1;
        _dragFrom = -1;
        foreach (var s in _slots) s.ClearHover();
        UnhookInventoryWindow();
        if (wasOpen) _beside.Release(); // 0.49
        if (wasOpen) AudioManager.Play(Sfx.ChestClose);
    }

    // ---------------------------------------------------------------- lifecycle

    public override void _EnterTree() => Subscribe();

    public override void _ExitTree()
    {
        Unsubscribe();
        UnhookInventoryWindow();
    }

    public override void _Input(InputEvent e)
    {
        if (e is InputEventMouse m) _pointer = m.Position;
    }

    public override void _Notification(int what)
    {
        if (what == NotificationDragEnd) _dragFrom = -1;
    }

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("ui"); // 0.15 profiler
        if (_dragFrom >= 0 && !GetViewport().GuiIsDragging()) _dragFrom = -1;
        if (!Visible) return;
        _rangeCheck -= delta;
        if (_rangeCheck <= 0)
        {
            _rangeCheck = 0.25;
            if (!StillUsable())
            {
                Close();
                return;
            }
        }
        if (_dirty) Refresh();
        _beside.Update();
        Place();
        if (_tooltip.Visible) PlaceTooltip();
    }

    void Subscribe()
    {
        if (_store != null || _session?.Buildings == null || !IsInsideTree()) return;
        _store = _session.Buildings;
        _store.Changed += OnBuildingChanged;
        _store.Added += OnBuildingChanged;
        _store.Removed += OnBuildingRemoved;
    }

    void Unsubscribe()
    {
        if (_store == null) return;
        _store.Changed -= OnBuildingChanged;
        _store.Added -= OnBuildingChanged;
        _store.Removed -= OnBuildingRemoved;
        _store = null;
    }

    void OnBuildingChanged(Building b)
    {
        if (b != null && b.Id == BuildingId) _dirty = true;
    }

    void OnBuildingRemoved(Building b)
    {
        if (b != null && b.Id == BuildingId && Visible) Close();
    }

    /// <summary>0.40: from afar only a look: switches live when the hero walks up to the building or away from it.</summary>
    void UpdateReach(Building b)
    {
        bool far = RemoteView.OutOfReach(this, b, RemoteView.StorageRange - (OutOfReach ? 0.3 : 0)); // 0.3 m: no flicker at the edge
        _farNote.Visible = far;
        if (far == OutOfReach) return;
        OutOfReach = far;
        _dragFrom = -1;
        _dirty = true;
        if (!Visible) return;
        if (!far) WantInventory(BuildingDatabase.Get(b?.Def)); // 0.54: the hero arrived: now things can be moved
        HookInventoryWindow();
    }

    /// <summary>The building still exists and the local player is within StationRange + 1 m of it (0.40: or looks from afar, RemoteView).</summary>
    bool StillUsable()
    {
        var b = _store?.Get(BuildingId);
        if (b == null) return false;
        UpdateReach(b);
        if (RemoteView.StaysOpen) return true;
        if (GetTree().GetFirstNodeInGroup(PlayerCharacter.LocalGroup) is not PlayerCharacter p) return true;
        return StationRules.Distance(b, p.WorldX, p.WorldZ) <= GameAuthority.StationRange + 1.0;
    }

    // ---------------------------------------------------------------- inventory window coupling

    void WantInventory(BuildingDef def) => _beside.Want(_session, BuildingUseRules.OpensInventory(def) && !OutOfReach, always: BuildingUseRules.OpensInventory(def));

    InventoryWindow FindInventoryWindow() => GetParent()?.GetNodeOrNull<InventoryWindow>("Inventory");

    void HookInventoryWindow()
    {
        var inv = FindInventoryWindow();
        if (inv == _inventoryWindow && inv != null && (inv.QuickMove != null) == AcceptsItems) return; // 0.13: rehook when chest/workplace changes
        UnhookInventoryWindow();
        _inventoryWindow = inv;
        if (inv == null) return;
        inv.QuickMoveHint = null; // 0.32: the village window sets its own hint
        inv.QuickMove = AcceptsItems ? PutFromInventory : null; // 0.13: no "Umschalt+Klick: in die Kiste legen" for workplaces
        inv.QuickMoveArea = OverPanel; // 0.42: dropping a slot on the window puts it in
        inv.ForeignCanDrop = IsOwnDrag;
        inv.ForeignDrop = DropOnInventory;
        inv.Closed += OnInventoryClosed;
    }

    void UnhookInventoryWindow()
    {
        if (_inventoryWindow == null) return;
        if (_inventoryWindow.QuickMove == PutFromInventory) _inventoryWindow.QuickMove = null;
        if (_inventoryWindow.QuickMoveArea == OverPanel) _inventoryWindow.QuickMoveArea = null;
        _inventoryWindow.ForeignCanDrop = null;
        _inventoryWindow.ForeignDrop = null;
        _inventoryWindow.Closed -= OnInventoryClosed;
        _inventoryWindow = null;
    }

    void OnInventoryClosed()
    {
        if (Visible && AcceptsOwnItems) Close(); // 0.49: a workplace stays open, its inventory was only beside it
    }

    // ---------------------------------------------------------------- slots and commands

    void EnsureSlots(int count)
    {
        while (_slots.Count > count)
        {
            var last = _slots[^1];
            _slots.RemoveAt(_slots.Count - 1);
            _grid.RemoveChild(last);
            last.QueueFree();
        }
        while (_slots.Count < count)
        {
            var slot = new StorageSlot { Name = $"Slot{_slots.Count}" };
            slot.Init(this, _slots.Count);
            _slots.Add(slot);
            _grid.AddChild(slot);
        }
    }

    ItemStack[] Content()
    {
        var b = _store?.Get(BuildingId);
        var stacks = new ItemStack[_slots.Count];
        Array.Fill(stacks, ItemStack.Empty);
        if (b?.Storage == null) return stacks;
        foreach (var s in b.Storage)
        {
            if (s != null && s.Slot >= 0 && s.Slot < stacks.Length && s.Count > 0 && !string.IsNullOrEmpty(s.Item))
                stacks[s.Slot] = new ItemStack(s.Item, s.Count) { Wear = s.Wear }; // 0.13
        }
        return stacks;
    }

    void Refresh()
    {
        _dirty = false;
        if (_store?.Get(BuildingId) is { } upgraded && UpgradeRules.StorageSlots(upgraded, BuildingDatabase.Get(upgraded.Def)) is > 0 and var n && n != _slots.Count) EnsureSlots(n); // 0.15
        var content = Content();
        int used = 0;
        for (int i = 0; i < _slots.Count; i++)
        {
            _slots[i].SetStack(content[i]);
            if (!content[i].IsEmpty) used++;
        }
        _usage.Text = $"{used} / {_slots.Count}";
        _hint.Visible = _grid.Visible && !OutOfReach; // 0.40: no click hints from afar
        _herd.Show(_store?.Get(BuildingId), _session); // 0.14: the herd of a pasture or coop
        _upgrade.Show(_store?.Get(BuildingId), _session); // 0.15: "Ausbau"
        var shown = _store?.Get(BuildingId);
        _workplace.Show(shown, _session); // 0.15
        _tower.Show(shown, _session); // 0.31
        foreach (var part in _extras)
        {
            if (part is TransportSection transport) transport.SaidAbove = _workplace.Says; // 0.49: one message, not two
            if (part is IBuildingWindowSection section) section.ShowFor(shown, BuildingDatabase.Get(shown?.Def), _session);
        }
        _bulk.Show(_grid.Visible && !OutOfReach, AcceptsItems, used > 0, _session?.Actions != null);
        if (_hovered >= 0) UpdateTooltip();
    }

    void Send(StorageTransferCommand command)
    {
        if (_session?.Actions == null || BuildingId == 0) return;
        _session.Actions.Send(command);
        AudioManager.Play(Sfx.UiClick);
    }

    /// <summary>0.49: a button below the slots; the authority moves the stacks (GameAuthority.Storage49.cs).</summary>
    void SendBulk(StorageBulk action)
    {
        if (_session?.Actions == null || BuildingId == 0 || OutOfReach) return;
        _session.Actions.Send(new StorageBulkCommand(BuildingId, action, GameSettings.Current.KeepProvisions));
        AudioManager.Play(Sfx.UiClick);
    }

    /// <summary>Chest slot → inventory (count 0 = the whole stack, toSlot -1 = anywhere).</summary>
    internal void TakeSlot(int slot, int count, int toSlot = -1)
    {
        if (slot < 0 || slot >= _slots.Count || _slots[slot].Stack.IsEmpty) return;
        if (OutOfReach) // 0.40: look only
        {
            AudioManager.Play(Sfx.Denied);
            return;
        }
        Send(new StorageTransferCommand(BuildingId, false, slot, toSlot, count));
    }

    /// <summary>Inventory slot → chest (Shift+click in the inventory window). False if there is nothing to move.</summary>
    internal bool PutFromInventory(int inventorySlot)
    {
        if (!Visible || _session?.Inventory == null || _session.Inventory[inventorySlot].IsEmpty) return false;
        if (!AcceptsItems) return false; // 0.13: workplaces are filled by workers only (0.15: the forester takes saplings, the authority checks the item)
        Send(new StorageTransferCommand(BuildingId, true, inventorySlot, -1, 0));
        return true;
    }

    internal bool CanAcceptInventoryDrop(Variant data) => Visible && AcceptsItems && _inventoryWindow != null && _inventoryWindow.IsOwnDrag(data, out _);

    /// <summary>0.13: the open building takes items from the player (chests, fuel slots); workplaces do not (BuildingUseRules).</summary>
    const string HintPut = "Klick: Stapel nehmen · Rechtsklick: Hälfte"; // 0.54: how to put in stands in the inventory window
    const string HintTake = "Nur Entnahme: Arbeiter füllen den Vorrat"; // 0.34: the click hint only in player storage
    Label _hint;

    public bool AcceptsItems => !OutOfReach && BuildingUseRules.AcceptsSomePlayerItems(BuildingDatabase.Get(_store?.Get(BuildingId)?.Def)); // 0.15: or saplings (forester)

    /// <summary>0.49: the player's own storage or fuel slots: window and inventory belong together.</summary>
    bool AcceptsOwnItems => BuildingUseRules.OpensInventory(BuildingDatabase.Get(_store?.Get(BuildingId)?.Def));

    internal void DropFromInventory(Variant data, int toSlot)
    {
        if (_inventoryWindow != null && _inventoryWindow.IsOwnDrag(data, out int from))
            Send(new StorageTransferCommand(BuildingId, true, from, toSlot, 0));
    }

    // ---------------------------------------------------------------- drag from the chest

    internal Variant BeginDrag(StorageSlot slot)
    {
        if (!Visible || OutOfReach || slot.Stack.IsEmpty) return default; // 0.40
        _dragFrom = slot.Index;
        _tooltip.Visible = false;
        var root = new Control { MouseFilter = MouseFilterEnum.Ignore };
        var back = new Panel { MouseFilter = MouseFilterEnum.Ignore, Position = new Vector2(-32, -32), Size = new Vector2(64, 64) };
        back.AddThemeStyleboxOverride("panel", InventorySlot.PreviewStyle);
        root.AddChild(back);
        root.AddChild(new TextureRect
        {
            Texture = GameData.Icon(slot.Stack.Item),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            Position = new Vector2(-25, -25),
            Size = new Vector2(50, 50),
            MouseFilter = MouseFilterEnum.Ignore,
        });
        slot.SetDragPreview(root);
        return new Godot.Collections.Dictionary { [DragSlotKey] = slot.Index, [DragOwnerKey] = this };
    }

    bool IsOwnDrag(Variant data) => TryOwnDrag(data, out _);

    bool TryOwnDrag(Variant data, out int from)
    {
        from = -1;
        if (!Visible || data.VariantType != Variant.Type.Dictionary) return false;
        var d = data.AsGodotDictionary();
        if (!d.ContainsKey(DragOwnerKey) || !d.ContainsKey(DragSlotKey) || d[DragOwnerKey].AsGodotObject() != this) return false;
        from = d[DragSlotKey].AsInt32();
        return from >= 0 && from < _slots.Count;
    }

    /// <summary>A chest slot was dropped on inventory slot <paramref name="inventorySlot"/>.</summary>
    void DropOnInventory(Variant data, int inventorySlot)
    {
        if (TryOwnDrag(data, out int from)) TakeSlot(from, 0, inventorySlot);
    }

    // ---------------------------------------------------------------- layout and tooltip

    /// <summary>0.54: beside the inventory, centred as a pair; without an open inventory at the same place it would have.</summary>
    void Place()
    {
        var screen = GetViewportRect().Size;
        var bag = _inventoryWindow ?? FindInventoryWindow();
        if (bag == null) return;
        float right = screen.X - InventoryPairRules.Edge - bag.SizeAt(InventoryPairRules.Smallest).X - InventoryPairRules.Gap;
        // Fewer columns when they do not fit between an open crafting window and the inventory (1280×720).
        var crafting = GetParent()?.GetNodeOrNull<CraftingWindow>("Crafting");
        float left = crafting != null && crafting.IsOpen ? crafting.PanelRect.End.X + Gap : 8;
        // 0.54: two columns where they fit; beside the open build menu the window stays narrow, its cards need the room.
        bool menu = GetParent()?.GetNodeOrNull<BuildMenu>("Build") is { IsOpen: true }, both = _columns.BothSides;
        int most = menu ? ColumnsBesideMenu : both ? ColumnsWithSettings : Columns;
        _grid.Columns = most;
        _columns.Wide = both && !menu && _columns.WidthOf(true) + Chrome <= right - left;
        for (int columns = most; columns >= 2; columns--)
        {
            _grid.Columns = columns;
            _panel.ResetSize();
            if (right - left >= _panel.GetCombinedMinimumSize().X) break;
        }
        var size = _panel.GetCombinedMinimumSize();
        var at = bag.IsOpen ? bag.PlaceBeside(_panel, size, left) : bag.PairFor(size, left);
        _panel.Scale = new Vector2(at.Scale, at.Scale);
        _panel.Position = new Vector2(at.WindowX, at.WindowY);
        _panel.Size = size;
    }

    internal void OnSlotHover(int index, bool entered)
    {
        if (entered) _hovered = index;
        else if (_hovered == index) _hovered = -1;
        UpdateTooltip();
    }

    void UpdateTooltip()
    {
        if (!Visible || _dragFrom >= 0 || _hovered < 0 || _hovered >= _slots.Count || _slots[_hovered].Stack.IsEmpty)
        {
            _tooltip.Visible = false;
            return;
        }
        _tooltip.SetItem(_slots[_hovered].Stack);
        _tooltip.Visible = true;
        PlaceTooltip();
    }

    /// <summary>Left of the panel, top aligned with the hovered slot, clamped to the screen.</summary>
    void PlaceTooltip()
    {
        if (_hovered < 0 || _hovered >= _slots.Count) return;
        _tooltip.ResetSize();
        var size = _tooltip.Size;
        var screen = GetViewportRect().Size;
        var panel = _panel.GetGlobalRect();
        var slot = _slots[_hovered].GetGlobalRect();
        const float gap = 8, edge = 8;
        float x = panel.Position.X - gap - size.X;
        if (x < edge) x = panel.End.X + gap;
        x = Mathf.Clamp(x, edge, Mathf.Max(edge, screen.X - size.X - edge));
        float y = Mathf.Clamp(slot.Position.Y, edge, Mathf.Max(edge, screen.Y - size.Y - edge));
        _tooltip.GlobalPosition = new Vector2(x, y).Round();
    }

    // ---------------------------------------------------------------- test hooks (tour)

    internal StorageSlot SlotControl(int index) => index >= 0 && index < _slots.Count ? _slots[index] : null;
    internal int SlotCount => _slots.Count;
    /// <summary>Items in the shown chest (from the store, as displayed after the next refresh).</summary>
    internal int ItemCount(string item)
    {
        int n = 0;
        foreach (var s in Content())
            if (!s.IsEmpty && s.Item == item) n += s.Count;
        return n;
    }
}
