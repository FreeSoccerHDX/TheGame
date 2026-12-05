using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.UI;

/// <summary>
/// 0.13: one fixed slot of a worker in the unit panel (tool slot with its durability bar, or carry
/// slot with the count) and a caption below ("Axt 87/150", "4 Holz", "leer").
/// </summary>
public partial class UnitSlotView : VBoxContainer
{
    public const float SlotSize = 46f;
    static readonly StyleBoxFlat EmptyStyle = UiTheme.Box(new Color(0.055f, 0.10f, 0.135f, 0.95f), 6, new Color(1, 1, 1, 0.07f), 1, 0, 0);
    static readonly StyleBoxFlat FilledStyle = UiTheme.Box(new Color(0.10f, 0.175f, 0.225f), 6, new Color(1, 1, 1, 0.12f), 1, 0, 0);

    readonly SlotBox _box;
    readonly TextureRect _icon;
    readonly Label _count;
    readonly Label _caption;

    /// <summary>Item shown (null = empty), its wear (tools) and the caption (tests).</summary>
    public string Item { get; private set; }
    public int Wear => _box.Wear;
    public string Caption => _caption.Text;

    public UnitSlotView()
    {
        AddThemeConstantOverride("separation", 2);
        MouseFilter = MouseFilterEnum.Ignore;
        _box = new SlotBox { CustomMinimumSize = new Vector2(SlotSize, SlotSize), MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
        AddChild(_box);
        _icon = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _icon.SetAnchorsPreset(LayoutPreset.FullRect);
        _icon.OffsetLeft = _icon.OffsetTop = 6;
        _icon.OffsetRight = _icon.OffsetBottom = -8;
        _box.AddChild(_icon);
        _count = UiTheme.Outlined(UiTheme.Label("", 13, UiTheme.Text, bold: true), 4);
        _count.HorizontalAlignment = HorizontalAlignment.Right;
        _count.VerticalAlignment = VerticalAlignment.Bottom;
        _count.MouseFilter = MouseFilterEnum.Ignore;
        _count.SetAnchorsPreset(LayoutPreset.FullRect);
        _count.OffsetRight = -4;
        _box.AddChild(_count);
        _caption = UiTheme.Label("", 11, UiTheme.TextDim);
        _caption.HorizontalAlignment = HorizontalAlignment.Center;
        _caption.CustomMinimumSize = new Vector2(78, 0);
        AddChild(_caption);
    }

    /// <summary>Shows an item (null = empty) with a count (hidden for 0 and 1), the wear for tools and a caption.</summary>
    public void Set(string item, int count, int wear, string caption)
    {
        bool changed = item != Item || wear != _box.Wear;
        Item = string.IsNullOrEmpty(item) ? null : item;
        _icon.Texture = Item == null ? null : GameData.Icon(Item);
        _icon.Modulate = Colors.White;
        _count.Text = Item != null && count > 1 ? count.ToString() : "";
        _caption.Text = caption ?? "";
        _box.Item = Item;
        _box.Wear = wear;
        if (changed) _box.QueueRedraw();
    }

    /// <summary>0.15: colour of the caption (a missing or nearly used-up tool is highlighted).</summary>
    public void SetCaptionColor(Color color) => _caption.AddThemeColorOverride("font_color", color);

    /// <summary>The slot background and the durability bar (drawn below the icon).</summary>
    partial class SlotBox : Control
    {
        public string Item;
        public int Wear;

        public override void _Draw()
        {
            DrawStyleBox(Item == null ? EmptyStyle : FilledStyle, new Rect2(Vector2.Zero, Size));
            if (Item != null) DurabilityBar.Draw(this, Size, Item, Wear, always: true);
        }
    }
}
