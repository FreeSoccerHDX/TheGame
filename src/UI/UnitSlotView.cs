using System;
using System.Linq;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// 0.13: one fixed slot of a worker in the unit panel (tool, load or food). 0.49: only the picture speaks: the icon, the
/// count, a bar (durability of a tool, hunger under the food); numbers and words are in the tooltip. An empty slot is empty;
/// a missing tool shows as its faded icon with a warning border.
/// </summary>
public partial class UnitSlotView : PanelContainer
{
    public const float SlotSize = 38f;
    static readonly StyleBoxFlat EmptyStyle = UiTheme.Box(new Color(0.055f, 0.10f, 0.135f, 0.95f), 6, new Color(1, 1, 1, 0.07f), 1, 0, 0);
    static readonly StyleBoxFlat FilledStyle = UiTheme.Box(new Color(0.10f, 0.175f, 0.225f), 6, new Color(1, 1, 1, 0.12f), 1, 0, 0);
    static readonly StyleBoxFlat WarnStyle = UiTheme.Box(new Color(0.055f, 0.10f, 0.135f, 0.95f), 6, UiTheme.Warning with { A = 0.75f }, 1, 0, 0);

    readonly SlotBox _box;
    readonly TextureRect _icon;
    readonly Label _count;

    /// <summary>Item shown (null = empty), its wear (tools) and its words (tests).</summary>
    public string Item { get; private set; }
    public int Wear => _box.Wear;
    public string Caption { get; private set; } = "";

    public UnitSlotView()
    {
        AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        MouseFilter = MouseFilterEnum.Stop;
        SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _box = new SlotBox { CustomMinimumSize = new Vector2(SlotSize, SlotSize), MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_box);
        _icon = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _icon.SetAnchorsPreset(LayoutPreset.FullRect);
        _icon.OffsetLeft = _icon.OffsetTop = 5;
        _icon.OffsetRight = -5;
        _icon.OffsetBottom = -7;
        _box.AddChild(_icon);
        _count = UiTheme.Outlined(UiTheme.Label("", 13, UiTheme.Text, bold: true), 4);
        _count.HorizontalAlignment = HorizontalAlignment.Right;
        _count.VerticalAlignment = VerticalAlignment.Bottom;
        _count.MouseFilter = MouseFilterEnum.Ignore;
        _count.SetAnchorsPreset(LayoutPreset.FullRect);
        _count.OffsetRight = -4;
        _box.AddChild(_count);
    }

    /// <summary>
    /// Shows an item (null = empty) with a count (hidden for 0 and 1) and the wear of a tool; <paramref name="caption"/> = its
    /// words (<paramref name="tip"/> = a longer tooltip). <paramref name="missing"/> = a tool of this class belongs here; <paramref name="share"/> = a bar
    /// of its own (0..1, below 0 = the durability).
    /// </summary>
    public void Set(string item, int count, int wear, string caption, string missing = null, float share = -1f, string tip = null)
    {
        item = string.IsNullOrEmpty(item) ? null : item;
        string ghost = item == null && missing != null ? ItemDatabase.All.FirstOrDefault(d => d.ToolClass == missing)?.Id : null;
        bool warn = item == null && missing != null;
        bool changed = item != Item || wear != _box.Wear || warn != _box.Warn || Math.Abs(share - _box.Share) > 0.005f;
        Item = item;
        _icon.Texture = (item ?? ghost) is { } shown ? GameData.Icon(shown) : null;
        _icon.Modulate = item == null ? new Color(1, 1, 1, 0.28f) : Colors.White;
        _count.Text = Item != null && count > 1 ? count.ToString() : "";
        Caption = caption ?? "";
        tip ??= Caption;
        if (TooltipText != tip) TooltipText = tip;
        if (!changed) return;
        (_box.Item, _box.Wear, _box.Warn, _box.Share) = (Item, wear, warn, share);
        _box.QueueRedraw();
    }

    /// <summary>The slot background and its bar (drawn below the icon).</summary>
    partial class SlotBox : Control
    {
        public string Item;
        public int Wear;
        public bool Warn;
        public float Share = -1f;

        public override void _Draw()
        {
            DrawStyleBox(Warn ? WarnStyle : Item == null ? EmptyStyle : FilledStyle, new Rect2(Vector2.Zero, Size));
            if (Share >= 0) DurabilityBar.DrawShare(this, Size, Share);
            else if (Item != null) DurabilityBar.Draw(this, Size, Item, Wear, always: true);
        }
    }
}
