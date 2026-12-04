using System.Globalization;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.UI;

/// <summary>
/// Custom item tooltip of the inventory window (not Godot's built-in tooltip): name, category,
/// description, stack size and tool details.
/// </summary>
public partial class ItemTooltip : PanelContainer
{
    const float Width = 270;

    readonly Label _name;
    readonly Label _category;
    readonly Label _description;
    readonly ColorRect _rule;
    readonly Label _stack;
    readonly Label _tool;

    public ItemTooltip()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
        AddThemeStyleboxOverride("panel",
            UiTheme.Shadowed(UiTheme.Box(UiTheme.Tooltip, 8, new Color(1, 1, 1, 0.12f), 1, 14, 11), 14, 0.45f));

        var v = UiTheme.VBox(3);
        v.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(v);

        _name = UiTheme.Label("", 19, UiTheme.Text, bold: true);
        _category = UiTheme.Label("", 13, UiTheme.AccentHover);
        _description = UiTheme.Label("", 14, UiTheme.TextDim);
        _description.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _description.CustomMinimumSize = new Vector2(Width, 0);
        _rule = new ColorRect { Color = new Color(1, 1, 1, 0.09f), CustomMinimumSize = new Vector2(0, 1), MouseFilter = MouseFilterEnum.Ignore };
        _stack = UiTheme.Label("", 13, UiTheme.TextDim);
        _tool = UiTheme.Label("", 13, UiTheme.Text);

        foreach (var c in new Control[] { _name, _category, _description })
        {
            c.MouseFilter = MouseFilterEnum.Ignore;
            v.AddChild(c);
        }
        v.AddChild(UiTheme.Spacer(3));
        v.AddChild(_rule);
        v.AddChild(UiTheme.Spacer(2));
        foreach (var c in new Control[] { _stack, _tool })
        {
            c.MouseFilter = MouseFilterEnum.Ignore;
            v.AddChild(c);
        }
    }

    public void SetItem(ItemStack stack)
    {
        var def = ItemDatabase.Get(stack.Item);
        _name.Text = def?.Name is { Length: > 0 } n ? n : stack.Item;

        _category.Text = ItemText.Category(def?.Category);
        _category.Visible = _category.Text != "";
        _category.AddThemeColorOverride("font_color", ItemText.CategoryColor(def?.Category));

        _description.Text = def?.Description ?? "";
        _description.Visible = _description.Text != "";

        int max = ItemDatabase.StackSizeOf(stack.Item);
        _stack.Text = $"Stapel {stack.Count} / {max}";

        bool tool = def != null && !string.IsNullOrEmpty(def.ToolClass);
        _tool.Visible = tool;
        if (tool) _tool.Text = $"Werkzeug: {ItemText.ToolClass(def.ToolClass)} · Tempo ×{ItemText.Decimal(def.ToolPower)}";
        ResetSize();
    }
}

/// <summary>German display texts for item data.</summary>
public static class ItemText
{
    static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public static string Category(string category) => category switch
    {
        "tool" => "Werkzeug",
        "resource" => "Rohstoff",
        "seed" => "Setzling",
        null or "" => "",
        _ => category,
    };

    public static Color CategoryColor(string category) => category switch
    {
        "tool" => UiTheme.AccentHover,
        "seed" => UiTheme.Positive,
        _ => new Color(0.86f, 0.74f, 0.55f),
    };

    public static string ToolClass(string toolClass) => toolClass switch
    {
        "axe" => "Axt",
        "pickaxe" => "Spitzhacke",
        "shovel" => "Schaufel",
        "hammer" => "Hammer",
        "sickle" => "Sichel",
        null or "" => "",
        _ => char.ToUpperInvariant(toolClass[0]) + toolClass[1..],
    };

    /// <summary>One decimal with German comma: 1 → "1,0".</summary>
    public static string Decimal(float value) => value.ToString("0.0", German);
}
