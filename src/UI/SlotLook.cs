using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>
/// 0.15 (agent A): item slots of the station, machine and building windows look exactly like the inventory's
/// (InventorySlot): the icon is a child inset 8 px and the count a bold outlined label bottom right, and every
/// button state uses a box without content margins. Before, the Button's own icon and text were laid out by
/// the theme's hover box (other margins), so hovering made the icon smaller and moved the count.
/// </summary>
public static class SlotLook
{
    const string IconName = "SlotIcon", CountName = "SlotCount";

    internal static readonly StyleBoxFlat Empty = UiTheme.Box(new Color(0.055f, 0.10f, 0.135f, 0.95f), 6, new Color(1, 1, 1, 0.045f), 1, 0, 0);
    internal static readonly StyleBoxFlat Filled = UiTheme.Box(new Color(0.10f, 0.175f, 0.225f), 6, new Color(1, 1, 1, 0.08f), 1, 0, 0);
    static readonly StyleBoxFlat Hover = UiTheme.Box(new Color(0.15f, 0.28f, 0.36f), 6, UiTheme.AccentHover, 1, 0, 0);
    static readonly StyleBoxFlat Pressed = UiTheme.Box(UiTheme.Accent.Darkened(0.35f), 6, UiTheme.AccentHover, 1, 0, 0);

    /// <summary>Turns a slot button into an inventory-style slot (call once after creating it; its Text and Icon stay unused).</summary>
    public static Button Apply(Button btn, float size)
    {
        btn.CustomMinimumSize = new Vector2(size, size);
        btn.Text = "";
        btn.Icon = null;
        btn.ExpandIcon = false;
        btn.ClipContents = false;
        btn.FocusMode = Control.FocusModeEnum.None;
        btn.AddThemeStyleboxOverride("normal", Empty);
        btn.AddThemeStyleboxOverride("hover", Hover);
        btn.AddThemeStyleboxOverride("pressed", Pressed);
        btn.AddThemeStyleboxOverride("hover_pressed", Pressed);
        btn.AddThemeStyleboxOverride("disabled", Empty);
        btn.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        if (btn.GetNodeOrNull(IconName) == null)
        {
            var icon = new TextureRect
            {
                Name = IconName,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            icon.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            icon.OffsetLeft = icon.OffsetTop = 8;
            icon.OffsetRight = icon.OffsetBottom = -8;
            btn.AddChild(icon);
            var count = InventorySlot.MakeCountLabel();
            count.Name = CountName;
            count.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            count.OffsetRight = -6;
            count.OffsetBottom = -1;
            btn.AddChild(count);
        }
        return btn;
    }

    /// <summary>A new inventory-style slot button.</summary>
    public static Button Make(string name, float size) => Apply(new Button { Name = name }, size);

    /// <summary>Shows a stack in the slot (item null or count ≤ 0 = empty); the count is hidden for 1, like in the inventory.</summary>
    public static void Set(Button btn, string item, int count, string tooltip = null)
    {
        bool empty = string.IsNullOrEmpty(item) || count <= 0;
        if (btn.GetNodeOrNull<TextureRect>(IconName) is { } icon) icon.Texture = empty ? null : GameData.Icon(item);
        if (btn.GetNodeOrNull<Label>(CountName) is { } label)
        {
            label.Text = !empty && count > 1 ? count.ToString() : "";
            label.Visible = label.Text != "";
        }
        btn.AddThemeStyleboxOverride("normal", empty ? Empty : Filled);
        btn.TooltipText = empty ? "" : DisplayTexts.WithFoodPerPiece(tooltip ?? $"{ItemDatabase.NameOf(item)} ×{count}", item); // 0.36: Nahrung pro Stück
    }

    /// <summary>The count shown in the slot ("" when hidden; tests).</summary>
    public static string CountText(Button btn) => btn.GetNodeOrNull<Label>(CountName) is { Visible: true } l ? l.Text : "";

    /// <summary>The icon shown in the slot (null = empty; tests).</summary>
    public static Texture2D IconOf(Button btn) => btn.GetNodeOrNull<TextureRect>(IconName)?.Texture;
}

/// <summary>0.15 (agent A): the small "Spielergebäude" / "Dorfgebäude" tag next to a building window's title.</summary>
public static class RoleTag
{
    public const string TagName = "RoleTag";

    /// <summary>Shows the role of the building next to the title label (created once as the title's next sibling).</summary>
    public static void Attach(Label title, BuildingDef def)
    {
        var parent = title?.GetParent();
        if (parent == null) return;
        var tag = parent.GetNodeOrNull<Label>(TagName);
        if (tag == null)
        {
            tag = CraftingStyle.Text("", 13, UiTheme.TextDim, bold: true);
            tag.Name = TagName;
            tag.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            parent.AddChild(tag);
            parent.MoveChild(tag, title.GetIndex() + 1);
        }
        var role = BuildingRoleRules.RoleOf(def);
        tag.Text = BuildingRoleRules.Label(def) ?? "";
        tag.Visible = tag.Text != "";
        tag.TooltipText = BuildingRoleRules.Tag(def) ?? "";
        tag.AddThemeColorOverride("font_color", role == BuildingRole.Player ? new Color(0.45f, 0.72f, 0.95f) : new Color(0.62f, 0.86f, 0.48f));
    }
}
