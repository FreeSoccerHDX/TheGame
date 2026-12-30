using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// Inventory window (key I): slot grid with item icons and counts, tooltips, drag and drop
/// (move/merge/swap via Inventory.MoveOrMerge), right click eats food (ConsumeSlotCommand) and
/// splits other stacks (Shift + right click always splits), double click eats, "Sortieren"
/// button. Dragging a slot outside the window raises DropRequested. Blocks mouse input to
/// the world only where it is drawn. With <see cref="Actions"/> set, changes go to the
/// authority as commands and the window follows the inventory's Changed event (after the
/// authority's InventorySync); without, the bound inventory is changed directly.
/// </summary>
/// <remarks>
/// Layout: a full-screen, input-transparent root holds the panel (right side, or centred together with the
/// window that needs it, <see cref="PlaceBeside"/>), the item tooltip and a full-screen drop zone that is only visible while a slot
/// of this window is being dragged.
/// </remarks>
public partial class InventoryWindow : Control, INeedsMouse
{
    public bool IsOpen => Visible;
    /// <summary>The player dragged this slot out of the window: put it on the ground.</summary>
    public event Action<int> DropRequested;
    /// <summary>When set, moves, splits and sorting go through these actions (Move/Split/SortInventory commands) instead of changing the inventory directly.</summary>
    public Net.IGameActions Actions { get; set; }
    /// <summary>Raised after the window was closed (Close(), the × button or Toggle).</summary>
    public event Action Closed;
    /// <summary>
    /// Shift+left click on a slot (stage 22): set by an open StorageWindow to move the slot into the
    /// chest; returns true if it handled the click. Null = Shift+click does nothing special.
    /// </summary>
    public Func<int, bool> QuickMove { get; set; }
    /// <summary>0.42: screen area of the window that set <see cref="QuickMove"/>: a slot dropped there goes in like a Shift+click.</summary>
    public Func<Vector2, bool> QuickMoveArea { get; set; }
    /// <summary>0.32: Ctrl+left click on a slot (the village window: one item into the stockpile); null = nothing special.</summary>
    public Func<int, bool> QuickMoveOne { get; set; }
    /// <summary>0.32: text of the hint line while <see cref="QuickMove"/> is set (null = "Umschalt+Klick oder Ziehen: hineinlegen").</summary>
    public string QuickMoveHint { get; set; }
    /// <summary>Accepts drags of another window (chest slots) onto inventory slots; set by the StorageWindow.</summary>
    public Func<Variant, bool> ForeignCanDrop { get; set; }
    /// <summary>A foreign drag was dropped on inventory slot (int); set by the StorageWindow.</summary>
    public Action<Variant, int> ForeignDrop { get; set; }
    /// <summary>0.36: Shift+left click when no chest/stockpile is open (QuickMove null): give the slot to the selected worker. True if handled.</summary>
    public Func<int, bool> QuickGive { get; set; }
    /// <summary>0.36: hint line while <see cref="QuickGive"/> would act (null = no hint).</summary>
    public Func<string> QuickGiveHint { get; set; }
    /// <summary>0.36: a slot dropped outside the panel at a screen point: true = taken by something else (a worker, the hero half) instead of the ground.</summary>
    public Func<int, Vector2, bool> ExternalDrop { get; set; }
    /// <summary>0.36: text of the drag pill at a screen point outside the panel (null = "Ablegen"; "" = no pill).</summary>
    public Func<Vector2, string> ExternalDropHint { get; set; }
    /// <summary>0.36: a drag of this item started (the hero half shows the matching tab).</summary>
    public event Action<string> DragStarted;
    /// <summary>0.36: a rune or a piece of equipment was used by right click (the hero half shows where it went).</summary>
    public event Action<string> SlotUsed;
    /// <summary>0.36: the "Held" button in the header (combined window) was pressed.</summary>
    public event Action HeroToggleRequested;

    public const int Columns = 6;
    public const float SlotSize = 72;
    const int SlotGap = 6;

    const string DragSlotKey = "inventory_slot";
    const string DragOwnerKey = "inventory_window";

    readonly PanelContainer _panel;
    readonly GridContainer _grid;
    readonly Label _usage;
    readonly Label _storageHint; // 0.54: the one line below the slots; the rest stands in the "?"
    readonly HelpDot _help = new() { SizeFlagsVertical = SizeFlags.ShrinkCenter };
    readonly HBoxContainer _header;
    readonly Button _sort;
    readonly Button _heroButton; // 0.36 combined window: show / hide the hero half
    readonly Label _title;
    readonly ItemTooltip _tooltip;
    readonly InventoryDropZone _dropZone;
    readonly List<InventorySlot> _slots = new();

    Inventory _inventory;
    bool _subscribed;
    bool _dirty = true;
    int _hovered = -1;
    int _dragFrom = -1;
    int _dropTarget = -1;
    Control _dragPreview;
    Control _dragDropHint;
    /// <summary>Last mouse position from input events (viewport coordinates).</summary>
    Vector2 _pointer = new(-1, -1);

    public InventoryWindow()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        // Behind the panel: catches drops outside the window, only while dragging.
        _dropZone = new InventoryDropZone { Name = "DropZone", Visible = false };
        _dropZone.Init(this);
        AddChild(_dropZone);

        // Stops clicks and also the mouse wheel (no camera zoom while scrolling over the window).
        _panel = new PanelContainer { Name = "Panel", MouseFilter = MouseFilterEnum.Stop, MouseForcePassScrollEvents = false };
        _panel.AddThemeStyleboxOverride("panel",
            UiTheme.Shadowed(UiTheme.Box(UiTheme.Panel, 10, UiTheme.Line(0.08f), 1, 0, 0), 16, 0.4f));
        _panel.SetAnchorsPreset(LayoutPreset.TopLeft); // 0.38: placed at InventoryAnchor (PlaceHome), whatever opened it
        AddChild(_panel);

        var margin = UiTheme.Margin(20, 14, 16, 16);
        margin.MouseFilter = MouseFilterEnum.Ignore;
        _panel.AddChild(margin);
        var col = UiTheme.VBox(12);
        col.MouseFilter = MouseFilterEnum.Ignore;
        margin.AddChild(col);

        // Header: title, slot usage, sort and close buttons.
        var header = UiTheme.HBox(10);
        header.MouseFilter = MouseFilterEnum.Ignore;
        header.CustomMinimumSize = new Vector2(0, 42); // with and without the "Held" button: the slots stay where they are
        col.AddChild(header);
        _header = header;
        var title = UiTheme.Label("Inventar", 24, UiTheme.Text, bold: true);
        title.VerticalAlignment = VerticalAlignment.Center;
        header.AddChild(title);
        _title = title;
        _usage = UiTheme.Label("", 14, UiTheme.TextDim);
        _usage.VerticalAlignment = VerticalAlignment.Center;
        _usage.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        header.AddChild(_usage);
        header.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });

        _sort = UiTheme.Button("Sortieren", 0, 34, 15);
        _sort.FocusMode = FocusModeEnum.None;
        _sort.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _sort.AddThemeStyleboxOverride("normal", UiTheme.Box(UiTheme.ButtonFill, 6, UiTheme.Line(0.06f), 1, 14, 4));
        _sort.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.ButtonHover, 6, UiTheme.AccentHover, 1, 14, 4));
        _sort.AddThemeStyleboxOverride("pressed", UiTheme.Box(UiTheme.Accent.Darkened(0.15f), 6, UiTheme.AccentHover, 1, 14, 4));
        _sort.Pressed += SortPressed;
        header.AddChild(_sort);

        // 0.36: the combined window (key E): the hero half right of the items can be hidden while walking.
        _heroButton = UiTheme.Button("Held ▸", 0, 34, 15);
        _heroButton.Name = "HeroToggle";
        _heroButton.FocusMode = FocusModeEnum.None;
        _heroButton.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _heroButton.Visible = false;
        _heroButton.Pressed += () => HeroToggleRequested?.Invoke();
        header.AddChild(_heroButton);

        header.AddChild(_help);

        var close = UiTheme.Button("×", 34, 34, 22);
        close.FocusMode = FocusModeEnum.None;
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        close.AddThemeStyleboxOverride("normal", UiTheme.Box(new Color(0, 0, 0, 0), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("hover", UiTheme.Box(UiTheme.Line(0.08f), 6, null, 0, 0, 0));
        close.AddThemeStyleboxOverride("pressed", UiTheme.Box(UiTheme.Line(0.14f), 6, null, 0, 0, 0));
        close.AddThemeColorOverride("font_color", UiTheme.TextDim);
        close.Pressed += Close;
        header.AddChild(close);

        _grid = new GridContainer { Columns = Columns, MouseFilter = MouseFilterEnum.Ignore };
        _grid.AddThemeConstantOverride("h_separation", SlotGap);
        _grid.AddThemeConstantOverride("v_separation", SlotGap);
        col.AddChild(_grid);

        _storageHint = UiTheme.Label(HintAlone, 13, UiTheme.TextDim);
        _storageHint.ClipText = true; // never widens the panel
        _storageHint.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _storageHint.MouseFilter = MouseFilterEnum.Ignore;
        _storageHint.CustomMinimumSize = new Vector2(0, 22); // the line is always reserved, the window keeps its height
        col.AddChild(_storageHint);

        _tooltip = new ItemTooltip { Name = "Tooltip", ZIndex = 50 }; // 0.36: above the hero half of the combined window
        AddChild(_tooltip);

        EnsureSlots(24);
    }

    const string HintAlone = "Rechtsklick: benutzen oder teilen";
    const string HintPut = "Umschalt+Klick oder Ziehen: hineinlegen";
    const string HelpAlone = "Ziehen: verschieben\nAus dem Fenster ziehen: ablegen\nRechtsklick: essen, anlegen, pflanzen oder teilen\nUmschalt+Rechtsklick: immer teilen";
    const string HelpPut = HelpAlone + "\nUmschalt+Klick oder auf das Fenster ziehen: Stapel hineinlegen";
    const string HelpPutOne = HelpPut + "\nStrg+Klick: ein Stück hineinlegen";

    /// <summary>0.54: the line below the slots (tests).</summary>
    public string HintText => _storageHint.Text;

    // ---------------------------------------------------------------- public API

    public void Open(Inventory inventory)
    {
        if (inventory != null) Bind(inventory);
        if (_pointer.X < 0 && IsInsideTree()) _pointer = GetGlobalMousePosition();
        if (!Visible) HudOrder.InventoryOnTop(GetParent() as Control, this); // 0.54
        Visible = true;
        Refresh();
        PlaceHome(); // 0.38: before other windows read PanelRect to stand left of it
    }

    public void Close()
    {
        bool wasOpen = Visible;
        Visible = false;
        HideTooltip();
        _hovered = -1;
        foreach (var s in _slots) s.ClearHover();
        _dropZone.Visible = false;
        if (wasOpen) Closed?.Invoke();
    }

    public void Toggle(Inventory inventory)
    {
        if (IsOpen) Close();
        else Open(inventory);
    }

    /// <summary>
    /// Shows this inventory (the window may stay closed). Unsubscribes from the previous one;
    /// null unbinds. Changed is unsubscribed automatically when the window leaves the tree.
    /// </summary>
    public void Bind(Inventory inventory)
    {
        if (ReferenceEquals(inventory, _inventory)) return;
        Unsubscribe();
        _inventory = inventory;
        Subscribe();
        _hovered = -1;
        HideTooltip();
        if (inventory != null) EnsureSlots(inventory.SlotCount);
        _dirty = true;
    }

    /// <summary>
    /// 0.36: the panel is part of the combined window (E). 0.38: only a flag – the panel keeps its one place at the right
    /// edge (<see cref="InventoryAnchor"/>) and the hero half goes left of it; the rect is ignored.
    /// </summary>
    public void SetDock(Rect2? rect)
    {
        Docked = rect != null;
        PlaceHome();
    }

    // ---------------------------------------------------------------- 0.54: beside a window that needs it

    Control _partner; // panel of the window beside it
    Vector2 _partnerSize;
    float _partnerLeft;
    InventoryPair _pair;
    float _slot = SlotSize;

    bool Paired => IsOpen && !Docked && _partner != null && IsInstanceValid(_partner) && _partner.IsVisibleInTree();

    bool BuildOpen => GetParent() is Hud { Build.IsOpen: true };

    /// <summary>0.54: centred together with a window: the middle of the screen is taken, the right edge is free.</summary>
    public bool PairCentred => Paired && !BuildOpen;

    /// <summary>Size of the slots now (tests).</summary>
    public float SlotNow => _slot;

    /// <summary>Size of the panel with slots of this size.</summary>
    public Vector2 SizeAt(float slot)
    {
        int rows = (_slots.Count + Columns - 1) / Columns;
        float w = Columns * slot + (Columns - 1) * SlotGap + 36;
        if (slot == SlotSize) w = Mathf.Max(w, InventoryAnchor.Width);
        if (slot < InventoryPairRules.CompactBelow == _slot < InventoryPairRules.CompactBelow) w = Mathf.Max(w, _header.GetCombinedMinimumSize().X + 36);
        return new Vector2(w, _panel.GetCombinedMinimumSize().Y + rows * (slot - _slot));
    }

    /// <summary>
    /// 0.54: the window <paramref name="panel"/> (its unscaled size) uses the inventory: both stand side by side, centred as a
    /// pair (InventoryPairRules). The window calls this every frame and takes its own place and scale from the result.
    /// </summary>
    public InventoryPair PlaceBeside(Control panel, Vector2 size, float left = InventoryPairRules.Edge)
    {
        HudOrder.After(GetParent() as Control, panel.GetParent() as Control, this); // the drop zone must not cover the window
        (_partner, _partnerSize, _partnerLeft) = (panel, size, left);
        PlaceHome();
        return _pair;
    }

    /// <summary>0.54: where the pair would stand: a window with the button "Inventar" does not jump when it is pressed.</summary>
    public InventoryPair PairFor(Vector2 size, float left = InventoryPairRules.Edge)
    {
        var screen = GetViewportRect().Size;
        return InventoryPairRules.Place(screen.X, screen.Y, left, WindowPlacement.BarBottom(this), size.X, size.Y, s =>
        {
            var bag = SizeAt(s);
            return (bag.X, bag.Y);
        }, BuildOpen ? InventoryAnchor.HeroSpan(screen).Top : null, InventoryAnchor.RightMargin);
    }

    void SetSlotSize(float slot)
    {
        if (_slot == slot) return;
        _slot = slot;
        foreach (var s in _slots) s.Resize(slot);
        bool compact = slot < InventoryPairRules.CompactBelow;
        _title.AddThemeFontSizeOverride("font_size", compact ? 20 : 24);
        _sort.AddThemeFontSizeOverride("font_size", compact ? 13 : 15);
        _header.AddThemeConstantOverride("separation", compact ? 6 : 10);
    }

    /// <summary>The panel at its place: beside the window that uses it, else at the right edge (same top and width, as high as its content).</summary>
    void PlaceHome()
    {
        if (!IsInsideTree()) return;
        if (Paired) _pair = PairFor(_partnerSize, _partnerLeft);
        SetSlotSize(Paired ? _pair.Slot : SlotSize);
        var r = Place();
        if (_panel.Position != r.Position) _panel.Position = r.Position;
        if (_panel.Size != r.Size) _panel.Size = r.Size;
    }

    Rect2 Place() => Paired ? new Rect2(_pair.BagX, _pair.BagY, _pair.BagW, _pair.BagH)
        : InventoryAnchor.For(GetViewportRect().Size, _panel.GetCombinedMinimumSize());

    /// <summary>0.38: where the panel stands while open (also before the first frame; empty while closed).</summary>
    public Rect2 HomeRect => IsOpen && IsInsideTree() ? Place() : new Rect2();

    /// <summary>0.36: the panel sits in the combined window (<see cref="SetDock"/>).</summary>
    public bool Docked { get; private set; }

    /// <summary>0.36: width of the panel as laid out (for the combined window).</summary>
    public float PanelWidth => IsInsideTree() ? InventoryAnchor.For(GetViewportRect().Size, _panel.GetCombinedMinimumSize()).Size.X : InventoryAnchor.Width;

    /// <summary>0.36: the "Held" button of the combined window: hidden (null) or showing whether the hero half is open.</summary>
    public void SetHeroButton(bool? heroShown)
    {
        _heroButton.Visible = heroShown != null;
        if (heroShown == null)
        {
            _title.Text = "Inventar";
            return;
        }
        _heroButton.Text = heroShown == true ? "Held ◂" : "Held ▸";
        _heroButton.TooltipText = heroShown == true
            ? "Heldenteil zuklappen: nur die Gegenstände sehen (zum Laufen und Verteilen)"
            : "Heldenteil aufklappen: Werte, Ausrüstung, Runen und Skillbäume";
        _title.Text = "Inventar"; // 0.38: one width in every mode (InventoryAnchor); the "Held ◂/▸" button says the rest
    }

    /// <summary>0.36: text of the "Held" button ("" while hidden; tests).</summary>
    public string HeroButtonText => _heroButton.Visible ? _heroButton.Text : "";

    /// <summary>0.36: the slot of an inventory drag (any inventory window); false for other drags.</summary>
    public static bool TryGetDrag(Variant data, out int slot)
    {
        slot = -1;
        if (data.VariantType != Variant.Type.Dictionary) return false;
        var d = data.AsGodotDictionary();
        if (!d.ContainsKey(DragOwnerKey) || !d.ContainsKey(DragSlotKey)) return false;
        if (d[DragOwnerKey].AsGodotObject() is not InventoryWindow w || w._inventory == null) return false;
        slot = d[DragSlotKey].AsInt32();
        return slot >= 0 && slot < w._inventory.SlotCount;
    }

    /// <summary>True while a slot of this window is being dragged.</summary>
    public bool IsDragging => _dragFrom >= 0;

    /// <summary>
    /// True while the mouse is over the open panel or a slot is being dragged: the world should
    /// ignore the pointer then (no hover tooltip, no gathering).
    /// </summary>
    public bool IsPointerOver => IsOpen && (IsDragging || _panel.GetGlobalRect().HasPoint(_pointer));

    /// <summary>Screen rectangle of the panel (empty while closed); lets other HUD parts avoid it.</summary>
    public Rect2 PanelRect => IsOpen ? _panel.GetGlobalRect() : new Rect2();

    // ---------------------------------------------------------------- lifecycle

    public override void _EnterTree()
    {
        Subscribe();
        _dirty = true;
    }

    public override void _ExitTree() => Unsubscribe();

    public override void _Input(InputEvent e)
    {
        // Track the pointer from events (also covers drags, where hover notifications are unreliable).
        if (e is InputEventMouse m) _pointer = m.Position;
    }

    public override void _Notification(int what)
    {
        if (what == NotificationDragEnd)
        {
            // 0.42: dropped on an open building window (not on one of its slots): in like a Shift+click.
            if (_dragFrom >= 0 && !GetViewport().GuiIsDragSuccessful()) DropIntoWindow(_dragFrom);
            EndDrag();
        }
        else if (what == NotificationVisibilityChanged && !IsVisibleInTree()) HideTooltip();
    }

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("ui"); // 0.15 profiler
        // Safety net in case the drag-end notification was missed (e.g. window hidden mid-drag).
        if (_dragFrom >= 0 && !GetViewport().GuiIsDragging()) EndDrag();
        if (!Visible) return;
        string giveHint = QuickMove == null ? QuickGiveHint?.Invoke() : null; // 0.36: a selected worker
        bool hintShown = QuickMove != null || !string.IsNullOrEmpty(giveHint);
        string quickHint = !hintShown ? HintAlone : giveHint ?? QuickMoveHint ?? HintPut; // 0.32: the village window explains Shift/Ctrl+click; 0.42: drag and drop
        if (_storageHint.Text != quickHint)
        {
            _storageHint.Text = quickHint;
            _storageHint.AddThemeColorOverride("font_color", hintShown ? UiTheme.AccentHover : UiTheme.TextDim);
        }
        _help.Text = QuickMove == null ? HelpAlone : QuickMoveOne == null ? HelpPut : HelpPutOne;
        if (_dirty) Refresh();
        PlaceHome();
        if (_dragFrom >= 0) UpdateDragFeedback();
        else if (_tooltip.Visible) PlaceTooltip();
    }

    void Subscribe()
    {
        if (_subscribed || _inventory == null || !IsInsideTree()) return;
        _inventory.Changed += OnInventoryChanged;
        _subscribed = true;
    }

    void Unsubscribe()
    {
        if (!_subscribed) return;
        _inventory.Changed -= OnInventoryChanged;
        _subscribed = false;
    }

    void OnInventoryChanged() => _dirty = true;

    // ---------------------------------------------------------------- slots

    void EnsureSlots(int count)
    {
        count = Math.Max(0, count);
        while (_slots.Count > count)
        {
            var last = _slots[^1];
            _slots.RemoveAt(_slots.Count - 1);
            _grid.RemoveChild(last);
            last.QueueFree();
        }
        while (_slots.Count < count)
        {
            var slot = new InventorySlot { Name = $"Slot{_slots.Count}" };
            slot.Init(this, _slots.Count);
            if (_slot != SlotSize) slot.Resize(_slot);
            _slots.Add(slot);
            _grid.AddChild(slot);
        }
    }

    void Refresh()
    {
        _dirty = false;
        if (_inventory == null)
        {
            foreach (var s in _slots) s.SetStack(ItemStack.Empty, null);
            _usage.Text = "";
            HideTooltip();
            return;
        }
        if (_slots.Count != _inventory.SlotCount) EnsureSlots(_inventory.SlotCount);

        int used = 0;
        for (int i = 0; i < _slots.Count; i++)
        {
            var stack = _inventory[i];
            if (!stack.IsEmpty) used++;
            _slots[i].SetStack(stack, stack.IsEmpty ? null : GameData.Icon(stack.Item));
            _slots[i].SetDragState(i == _dragFrom, i == _dropTarget);
        }
        _usage.Text = $"{used} / {_slots.Count}";
        _sort.Disabled = used == 0;
        if (_hovered >= 0 && _dragFrom < 0) UpdateTooltip();
    }

    internal void OnSlotHover(int index, bool entered)
    {
        if (entered) _hovered = index;
        else if (_hovered == index) _hovered = -1;
        if (_dragFrom < 0) UpdateTooltip();
    }

    /// <summary>Shift+left click on a slot: hands it to <see cref="QuickMove"/> (chest open). True if handled.</summary>
    internal bool QuickMoveSlot(int index)
    {
        if (_inventory == null || index < 0 || index >= _inventory.SlotCount || _inventory[index].IsEmpty) return false;
        if (QuickMove == null) return QuickGive?.Invoke(index) == true; // 0.36: into the selected worker
        return QuickMove(index);
    }

    /// <summary>0.32: Ctrl+left click on a slot: hands it to <see cref="QuickMoveOne"/>. True if handled.</summary>
    internal bool QuickMoveOneSlot(int index)
    {
        if (QuickMoveOne == null || _inventory == null || index < 0 || index >= _inventory.SlotCount || _inventory[index].IsEmpty) return false;
        return QuickMoveOne(index);
    }

    internal bool CanDropForeign(Variant data) => ForeignCanDrop?.Invoke(data) ?? false;

    internal void DropForeign(Variant data, int to) => ForeignDrop?.Invoke(data, to);

    internal void SplitSlot(int index)
    {
        if (_inventory == null || index < 0 || index >= _inventory.SlotCount) return;
        if (Actions != null) Actions.Send(new Net.SplitSlotCommand(index));
        else _inventory.Split(index);
    }

    /// <summary>
    /// Eats (or drinks) one item of the slot through the authority (ConsumeSlotCommand). False if the
    /// slot holds nothing edible or there are no actions; the authority refuses when already full.
    /// </summary>
    internal bool ConsumeSlot(int index)
    {
        if (_inventory == null || Actions == null || index < 0 || index >= _inventory.SlotCount) return false;
        var stack = _inventory[index];
        if (!stack.IsEmpty && ForestryRules.IsSapling(stack.Item)) // 0.13: right click plants a sapling next to the hero
        {
            Actions.Send(new Net.PlantSaplingCommand(index, double.NaN, double.NaN));
            return true;
        }
        if (!stack.IsEmpty && RuneRules.IsRune(stack.Item)) // 0.16: right click puts a rune into the first free rune slot
        {
            Actions.Send(new Net.SocketRuneCommand(index, -1));
            SlotUsed?.Invoke(stack.Item); // 0.36
            return true;
        }
        if (!stack.IsEmpty && (EquipmentRules.IsEquipment(stack.Item) || GearRules.SlotFor(stack.Item) >= 0)) // 0.16: right click puts the item on (character window, tab Ausrüstung); 0.34 weapons and tools into their gear slot
        {
            Actions.Send(new Net.EquipCommand(index));
            SlotUsed?.Invoke(stack.Item); // 0.36
            return true;
        }
        if (stack.IsEmpty || ItemDatabase.Get(stack.Item)?.IsConsumable != true) return false;
        Actions.Send(new Net.ConsumeSlotCommand(index));
        return true;
    }

    void SortPressed()
    {
        if (_inventory == null) return;
        if (Actions != null) Actions.Send(new Net.SortInventoryCommand());
        else _inventory.Sort();
    }

    int SlotAt(Vector2 globalPos)
    {
        for (int i = 0; i < _slots.Count; i++)
            if (_slots[i].GetGlobalRect().HasPoint(globalPos)) return i;
        return -1;
    }

    // ---------------------------------------------------------------- tooltip

    void UpdateTooltip()
    {
        if (!Visible || _inventory == null || _hovered < 0 || _hovered >= _inventory.SlotCount || _inventory[_hovered].IsEmpty)
        {
            HideTooltip();
            return;
        }
        _tooltip.SetItem(_inventory[_hovered]);
        _tooltip.Visible = true;
        PlaceTooltip();
    }

    void HideTooltip() => _tooltip.Visible = false;

    /// <summary>
    /// Next to the hovered slot, top aligned: left of it unless that would reach into the screen
    /// centre (where the player stands), otherwise right of it; clamped to the screen.
    /// </summary>
    void PlaceTooltip()
    {
        if (_hovered < 0 || _hovered >= _slots.Count) return;
        _tooltip.ResetSize();
        var size = _tooltip.Size;
        var screen = GetViewportRect().Size;
        var slot = _slots[_hovered].GetGlobalRect();
        const float gap = 8, edge = 8;
        float keepClear = screen.X * 0.5f + 60;
        float x = slot.Position.X - gap - size.X;
        if (x < keepClear && slot.End.X + gap + size.X <= screen.X - edge) x = slot.End.X + gap;
        x = Mathf.Clamp(x, edge, Mathf.Max(edge, screen.X - size.X - edge));
        float y = Mathf.Clamp(slot.Position.Y, edge, Mathf.Max(edge, screen.Y - size.Y - edge));
        _tooltip.GlobalPosition = new Vector2(x, y).Round();
    }

    // ---------------------------------------------------------------- drag and drop

    /// <summary>Called from the slot's _GetDragData. Returns the drag data or nil (no drag).</summary>
    internal Variant BeginDrag(InventorySlot slot)
    {
        if (!Visible || _inventory == null || slot.Index >= _inventory.SlotCount) return default;
        var stack = _inventory[slot.Index];
        if (stack.IsEmpty) return default;

        _dragFrom = slot.Index;
        _dropTarget = -1;
        _dropZone.Visible = true;
        HideTooltip();
        _dragPreview = MakeDragPreview(stack, out _dragDropHint);
        slot.SetDragPreview(_dragPreview);
        _slots[slot.Index].SetDragState(true, false);
        DragStarted?.Invoke(stack.Item); // 0.36: the hero half shows the matching tab
        return new Godot.Collections.Dictionary { [DragSlotKey] = slot.Index, [DragOwnerKey] = this };
    }

    /// <summary>True if the data comes from a drag that started in this window.</summary>
    internal bool IsOwnDrag(Variant data, out int from)
    {
        from = -1;
        if (data.VariantType != Variant.Type.Dictionary) return false;
        var d = data.AsGodotDictionary();
        if (!d.ContainsKey(DragOwnerKey) || !d.ContainsKey(DragSlotKey)) return false;
        if (d[DragOwnerKey].AsGodotObject() != this) return false;
        from = d[DragSlotKey].AsInt32();
        return _inventory != null && from >= 0 && from < _inventory.SlotCount;
    }

    /// <summary>Drop on a slot: move, merge or swap.</summary>
    internal void DropOnSlot(int from, int to)
    {
        if (_inventory == null || from == to) return;
        if (from < 0 || to < 0 || from >= _inventory.SlotCount || to >= _inventory.SlotCount) return;
        if (_inventory[from].IsEmpty) return; // emptied meanwhile (e.g. by a script)
        if (Actions != null) Actions.Send(new Net.MoveSlotCommand(from, to));
        else _inventory.MoveOrMerge(from, to);
    }

    /// <summary>Drop outside the panel: ask the game to put the stack on the ground.</summary>
    internal void DropOutside(int from)
    {
        if (_inventory == null || from < 0 || from >= _inventory.SlotCount || _inventory[from].IsEmpty) return;
        if (DropIntoWindow(from)) return; // 0.42: onto an open building window
        if (ExternalDrop?.Invoke(from, _pointer) == true) return; // 0.36: onto the selected worker
        RaiseDrop(from);
    }

    /// <summary>0.42: the pointer is over the open window that takes items (chest, workplace, machine, stockpile).</summary>
    bool OverQuickMoveArea(Vector2 at) => QuickMove != null && !_panel.GetGlobalRect().HasPoint(at) && QuickMoveArea?.Invoke(at) == true;

    /// <summary>0.42: a slot dropped on the open building window goes in like a Shift+click; true = handled.</summary>
    bool DropIntoWindow(int from)
    {
        if (_inventory == null || from < 0 || from >= _inventory.SlotCount || _inventory[from].IsEmpty || !OverQuickMoveArea(_pointer)) return false;
        QuickMove(from);
        return true;
    }

    /// <summary>0.42 tests: a drag of slot <paramref name="from"/> released at a screen point (the same path as the mouse).</summary>
    public bool TestDropAt(int from, Vector2 at)
    {
        _pointer = at;
        return DropIntoWindow(from);
    }

    void EndDrag()
    {
        if (_dragFrom < 0 && !_dropZone.Visible) return;
        _dragFrom = -1;
        _dropTarget = -1;
        _dropZone.Visible = false;
        _dragPreview = null;
        _dragDropHint = null;
        _hovered = Visible ? SlotAt(_pointer) : -1;
        _dirty = true;
    }

    void UpdateDragFeedback()
    {
        var mouse = _pointer;
        int target = SlotAt(mouse);
        if (target == _dragFrom) target = -1;
        if (target != _dropTarget)
        {
            if (_dropTarget >= 0 && _dropTarget < _slots.Count) _slots[_dropTarget].SetDragState(false, false);
            _dropTarget = target;
            if (target >= 0) _slots[target].SetDragState(false, true);
        }
        if (_dragDropHint != null && IsInstanceValid(_dragDropHint))
        {
            bool outside = !_panel.GetGlobalRect().HasPoint(mouse);
            string text = !outside ? null : OverQuickMoveArea(mouse) ? "Hineinlegen" : ExternalDropHint?.Invoke(mouse); // 0.36: "Dem Arbeiter geben", nothing over the hero half; 0.42: a building window
            _dragDropHint.Visible = outside && text != "";
            if (_dragDropHint.GetChildOrNull<Label>(0) is { } pillLabel)
            {
                string want = string.IsNullOrEmpty(text) ? "Ablegen" : text;
                if (pillLabel.Text != want) pillLabel.Text = want;
            }
        }
    }

    static Control MakeDragPreview(ItemStack stack, out Control dropHint)
    {
        var root = new Control { MouseFilter = MouseFilterEnum.Ignore };
        var back = new Panel { MouseFilter = MouseFilterEnum.Ignore, Position = new Vector2(-34, -34), Size = new Vector2(68, 68) };
        back.AddThemeStyleboxOverride("panel", InventorySlot.PreviewStyle);
        root.AddChild(back);
        var icon = new TextureRect
        {
            Texture = GameData.Icon(stack.Item),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            Position = new Vector2(-27, -27),
            Size = new Vector2(54, 54),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        root.AddChild(icon);
        if (stack.Count > 1)
        {
            var count = InventorySlot.MakeCountLabel();
            count.Text = stack.Count.ToString();
            count.Position = new Vector2(-34, -34);
            count.Size = new Vector2(62, 66);
            root.AddChild(count);
        }

        // "Ablegen" pill under the icon, visible while the pointer is outside the panel.
        var pill = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, Visible = false, Position = new Vector2(-34, 40) };
        pill.AddThemeStyleboxOverride("panel", UiTheme.Box(UiTheme.Overlay, 5, UiTheme.Warning with { A = 0.6f }, 1, 8, 2));
        var pillText = UiTheme.Label("Ablegen", 13, UiTheme.Warning, bold: true);
        pillText.MouseFilter = MouseFilterEnum.Ignore;
        pill.AddChild(pillText);
        root.AddChild(pill);
        dropHint = pill;
        return root;
    }

    void RaiseDrop(int slot) => DropRequested?.Invoke(slot);

    // ---------------------------------------------------------------- test hooks

    internal InventorySlot SlotControl(int index) => index >= 0 && index < _slots.Count ? _slots[index] : null;
    /// <summary>Shows the tooltip as if the mouse hovered this slot.</summary>
    internal void ShowTooltipFor(int index) => OnSlotHover(index, true);
}
