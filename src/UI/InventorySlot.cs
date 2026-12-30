using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// One slot of the inventory grid: icon, count (bottom right, hidden for 1), hover highlight.
/// Drag and drop, right click (eat food, otherwise split; Shift always splits) and double click
/// (eat) are forwarded to the owning InventoryWindow. Shift+left click moves the stack into an open
/// chest (InventoryWindow.QuickMove; 0.32: also into the village stockpile, Ctrl+left click one item: QuickMoveOne); chest slots may be dropped onto inventory slots (ForeignDrop).
/// </summary>
public partial class InventorySlot : Control
{
    static readonly StyleBoxFlat EmptyStyle = UiTheme.Box((UiTheme.Well with { A = 0.95f }), 6, UiTheme.Line(0.045f), 1, 0, 0);
    static readonly StyleBoxFlat FilledStyle = UiTheme.Box(UiTheme.Row, 6, UiTheme.Line(0.08f), 1, 0, 0);
    static readonly StyleBoxFlat HoverStyle = UiTheme.Box(UiTheme.RowHover, 6, UiTheme.AccentHover, 1, 0, 0);
    static readonly StyleBoxFlat SourceStyle = UiTheme.Box(UiTheme.Section, 6, UiTheme.AccentHover with { A = 0.45f }, 1, 0, 0);
    static readonly StyleBoxFlat TargetStyle = UiTheme.Box(UiTheme.Accent.Darkened(0.35f), 6, UiTheme.AccentHover, 2, 0, 0);
    internal static readonly StyleBoxFlat PreviewStyle = UiTheme.Shadowed(UiTheme.Box((UiTheme.RowHover with { A = 0.9f }), 8, UiTheme.AccentHover, 1, 0, 0), 10, 0.45f);

    InventoryWindow _window;
    readonly TextureRect _icon;
    readonly Label _count;
    bool _empty = true;
    bool _hover;
    bool _source;
    bool _target;

    public int Index { get; private set; }
    public ItemStack Stack { get; private set; } = ItemStack.Empty;
    /// <summary>The count as displayed ("" when hidden).</summary>
    public string CountText => _count.Visible ? _count.Text : "";

    public InventorySlot()
    {
        CustomMinimumSize = new Vector2(InventoryWindow.SlotSize, InventoryWindow.SlotSize);
        MouseFilter = MouseFilterEnum.Stop;

        _icon = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _icon.SetAnchorsPreset(LayoutPreset.FullRect);
        _icon.OffsetLeft = _icon.OffsetTop = 8;
        _icon.OffsetRight = _icon.OffsetBottom = -8;
        AddChild(_icon);

        _count = MakeCountLabel();
        _count.SetAnchorsPreset(LayoutPreset.FullRect);
        _count.OffsetRight = -6;
        _count.OffsetBottom = -1;
        AddChild(_count);

        MouseEntered += () => SetHover(true);
        MouseExited += () => SetHover(false);
    }

    public void Init(InventoryWindow window, int index)
    {
        _window = window;
        Index = index;
    }

    /// <summary>0.54: smaller slots beside a wide window on a small screen (InventoryWindow).</summary>
    public void Resize(float size)
    {
        CustomMinimumSize = new Vector2(size, size);
        float inset = Mathf.Round(size / 9);
        _icon.OffsetLeft = _icon.OffsetTop = inset;
        _icon.OffsetRight = _icon.OffsetBottom = -inset;
        _count.AddThemeFontSizeOverride("font_size", size < InventoryPairRules.CompactBelow ? 15 : 17);
    }

    /// <summary>Bold count label with outline, aligned bottom right.</summary>
    internal static Label MakeCountLabel()
    {
        var l = UiTheme.Outlined(UiTheme.Label("", 17, UiTheme.Text, bold: true), 6);
        l.HorizontalAlignment = HorizontalAlignment.Right;
        l.VerticalAlignment = VerticalAlignment.Bottom;
        l.MouseFilter = MouseFilterEnum.Ignore;
        return l;
    }

    public void SetStack(ItemStack stack, Texture2D icon)
    {
        var before = Stack;
        Stack = stack;
        bool empty = stack.IsEmpty;
        _icon.Texture = empty ? null : icon;
        _count.Text = !empty && stack.Count > 1 ? stack.Count.ToString() : "";
        _count.Visible = _count.Text != "";
        if (empty != _empty || stack.Wear != before.Wear || stack.Item != before.Item) // 0.42: a swap with an item without wear clears the bar at once
        {
            _empty = empty;
            QueueRedraw();
        }
        UpdateModulate();
    }

    public void SetDragState(bool source, bool target)
    {
        if (source == _source && target == _target) return;
        _source = source;
        _target = target;
        UpdateModulate();
        QueueRedraw();
    }

    /// <summary>Forgets the hover state (the window was closed under the mouse).</summary>
    public void ClearHover()
    {
        if (!_hover) return;
        _hover = false;
        QueueRedraw();
    }

    void SetHover(bool hover)
    {
        _hover = hover;
        QueueRedraw();
        _window?.OnSlotHover(Index, hover);
    }

    void UpdateModulate()
    {
        // The dragged stack stays visible as a ghost in its slot.
        _icon.Modulate = new Color(1, 1, 1, _source ? 0.3f : 1f);
        _count.Modulate = new Color(1, 1, 1, _source ? 0.3f : 1f);
    }

    public override void _Draw()
    {
        StyleBox box = _target ? TargetStyle
            : _source ? SourceStyle
            : _hover && !_empty && !(_window?.IsDragging ?? false) ? HoverStyle
            : _hover && !(_window?.IsDragging ?? false) ? FilledStyle
            : _empty ? EmptyStyle : FilledStyle;
        DrawStyleBox(box, new Rect2(Vector2.Zero, Size));
        if (!_empty && !_source) DurabilityBar.Draw(this, Size, Stack.Item, Stack.Wear); // 0.13
    }

    public override Variant _GetDragData(Vector2 atPosition) => _window?.BeginDrag(this) ?? default;

    public override bool _CanDropData(Vector2 atPosition, Variant data) =>
        _window != null && (_window.IsOwnDrag(data, out _) || _window.CanDropForeign(data));

    public override void _DropData(Vector2 atPosition, Variant data)
    {
        if (_window == null) return;
        if (_window.IsOwnDrag(data, out int from)) _window.DropOnSlot(from, Index);
        else if (_window.CanDropForeign(data)) _window.DropForeign(data, Index);
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right } right)
        {
            if (right.ShiftPressed || !(_window?.ConsumeSlot(Index) ?? false)) _window?.SplitSlot(Index);
            AcceptEvent();
        }
        else if (e is InputEventMouseButton { Pressed: true, ShiftPressed: true, ButtonIndex: MouseButton.Left })
        {
            if (_window?.QuickMoveSlot(Index) ?? false) AcceptEvent();
        }
        else if (e is InputEventMouseButton { Pressed: true, CtrlPressed: true, ButtonIndex: MouseButton.Left })
        {
            if (_window?.QuickMoveOneSlot(Index) ?? false) AcceptEvent(); // 0.32: one item into the village stockpile
        }
        else if (e is InputEventMouseButton { Pressed: true, DoubleClick: true, ButtonIndex: MouseButton.Left })
        {
            if (_window?.ConsumeSlot(Index) ?? false) AcceptEvent();
        }
    }
}
