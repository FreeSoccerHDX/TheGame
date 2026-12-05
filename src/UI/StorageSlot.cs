using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.UI;

/// <summary>
/// One slot of a chest's storage grid (stage 22), looks like an InventorySlot. Left click (on
/// release, without dragging): take the whole stack into the inventory; right click: take half;
/// drag onto an inventory slot: take it there. Accepts inventory slots dropped onto it (put into
/// the chest at this slot). Everything is forwarded to the owning StorageWindow.
/// </summary>
public partial class StorageSlot : Control
{
    public const float SlotSize = 66;

    static StyleBoxFlat EmptyStyle => UiTheme.Box(new Color(0.055f, 0.10f, 0.135f, 0.95f), 6, new Color(1, 1, 1, 0.045f), 1, 0, 0);
    static StyleBoxFlat FilledStyle => UiTheme.Box(new Color(0.10f, 0.175f, 0.225f), 6, new Color(1, 1, 1, 0.08f), 1, 0, 0);
    static StyleBoxFlat HoverStyle => UiTheme.Box(new Color(0.15f, 0.28f, 0.36f), 6, UiTheme.AccentHover, 1, 0, 0);
    static StyleBoxFlat TargetStyle => UiTheme.Box(UiTheme.Accent.Darkened(0.35f), 6, UiTheme.AccentHover, 2, 0, 0);

    readonly StyleBoxFlat _empty = EmptyStyle, _filled = FilledStyle, _hoverBox = HoverStyle, _targetBox = TargetStyle;
    readonly TextureRect _icon;
    readonly Label _count;
    StorageWindow _window;
    bool _hover;
    bool _pressed;

    public int Index { get; private set; }
    public ItemStack Stack { get; private set; } = ItemStack.Empty;
    /// <summary>An inventory slot is dragged over this slot.</summary>
    public bool DropTarget { get; private set; }

    public StorageSlot()
    {
        CustomMinimumSize = new Vector2(SlotSize, SlotSize);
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
        _count = InventorySlot.MakeCountLabel();
        _count.SetAnchorsPreset(LayoutPreset.FullRect);
        _count.OffsetRight = -6;
        _count.OffsetBottom = -1;
        AddChild(_count);
        MouseEntered += () => SetHover(true);
        MouseExited += () =>
        {
            SetHover(false);
            SetDropTarget(false);
        };
    }

    public void Init(StorageWindow window, int index)
    {
        _window = window;
        Index = index;
    }

    public void SetStack(ItemStack stack)
    {
        Stack = stack;
        _icon.Texture = stack.IsEmpty ? null : GameData.Icon(stack.Item);
        _count.Text = !stack.IsEmpty && stack.Count > 1 ? stack.Count.ToString() : "";
        _count.Visible = _count.Text != "";
        QueueRedraw();
    }

    public void ClearHover()
    {
        _hover = false;
        SetDropTarget(false);
        QueueRedraw();
    }

    void SetHover(bool hover)
    {
        _hover = hover;
        QueueRedraw();
        _window?.OnSlotHover(Index, hover);
    }

    void SetDropTarget(bool target)
    {
        if (DropTarget == target) return;
        DropTarget = target;
        QueueRedraw();
    }

    public override void _Draw()
    {
        StyleBox box = DropTarget ? _targetBox : _hover && !Stack.IsEmpty ? _hoverBox : Stack.IsEmpty ? _empty : _filled;
        DrawStyleBox(box, new Rect2(Vector2.Zero, Size));
        if (!Stack.IsEmpty) DurabilityBar.Draw(this, Size, Stack.Item, Stack.Wear); // 0.13
    }

    public override void _Notification(int what)
    {
        if (what == NotificationDragEnd) SetDropTarget(false);
    }

    public override Variant _GetDragData(Vector2 atPosition)
    {
        _pressed = false;
        return _window?.BeginDrag(this) ?? default;
    }

    public override bool _CanDropData(Vector2 atPosition, Variant data)
    {
        bool ok = _window != null && _window.CanAcceptInventoryDrop(data);
        SetDropTarget(ok);
        return ok;
    }

    public override void _DropData(Vector2 atPosition, Variant data)
    {
        SetDropTarget(false);
        _window?.DropFromInventory(data, Index);
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is not InputEventMouseButton mb) return;
        if (mb.ButtonIndex == MouseButton.Left)
        {
            if (mb.Pressed) _pressed = true;
            else if (_pressed)
            {
                _pressed = false;
                if (new Rect2(Vector2.Zero, Size).HasPoint(mb.Position)) _window?.TakeSlot(Index, 0);
            }
            AcceptEvent();
        }
        else if (mb.ButtonIndex == MouseButton.Right && mb.Pressed)
        {
            if (!Stack.IsEmpty) _window?.TakeSlot(Index, (Stack.Count + 1) / 2);
            AcceptEvent();
        }
    }
}
