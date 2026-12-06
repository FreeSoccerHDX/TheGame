using System.Globalization;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.UI;

/// <summary>
/// Custom item tooltip of the inventory window (not Godot's built-in tooltip): name, category,
/// description, stack size, tool details and for food the food/water values with a hint how to eat.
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
    readonly Label _food;
    readonly Label _eatHint;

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
        _food = UiTheme.Label("", 13, UiTheme.Text);
        _eatHint = UiTheme.Label("", 13, UiTheme.AccentHover);

        foreach (var c in new Control[] { _name, _category, _description })
        {
            c.MouseFilter = MouseFilterEnum.Ignore;
            v.AddChild(c);
        }
        v.AddChild(UiTheme.Spacer(3));
        v.AddChild(_rule);
        v.AddChild(UiTheme.Spacer(2));
        foreach (var c in new Control[] { _stack, _tool, _food, _eatHint })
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
        if (tool) _tool.Text = $"Werkzeug: {ItemText.ToolClass(def.ToolClass)} · Tempo ×{ItemText.Decimal(def.ToolPower)}"
            + (def.Wears ? "\n" + ToolWear.Text(stack.Item, stack.Wear) : "") // 0.13
            + (ToolMakingRules.TooltipText(def) is { Length: > 0 } make ? "\n" + make : ""); // 0.15 toolmaking

        bool food = def != null && def.IsConsumable;
        _food.Visible = _eatHint.Visible = food;
        if (ForestryRules.IsSapling(stack.Item)) // 0.13
        {
            _eatHint.Visible = true;
            _eatHint.Text = "Rechtsklick: neben dir pflanzen";
        }
        if (food)
        {
            _food.Text = ItemText.Nutrition(def.Food, def.Water);
            _eatHint.Text = def.Food > 0f ? "Rechtsklick: essen" : "Rechtsklick: trinken";
        }
        if (RuneRules.IsRune(stack.Item)) // 0.16 runes: rarity, effects, stacking
        {
            _tool.Visible = _eatHint.Visible = true;
            _tool.Text = RuneRules.TooltipText(stack.Item);
            _eatHint.Text = "Rechtsklick: in einen freien Runenplatz setzen (Held: Taste K)";
            _category.AddThemeColorOverride("font_color", new Color(RuneDatabase.Rarity(RuneDatabase.Get(stack.Item)?.Rarity).Color));
        }
        if (EquipmentRules.IsEquipment(stack.Item)) // 0.16 equipment: slot and effects
        {
            _tool.Visible = _eatHint.Visible = true;
            _tool.Text = EquipmentRules.TooltipText(stack.Item);
            _eatHint.Text = "Rechtsklick: anlegen (Held: Taste K, Ausrüstung)";
        }
        if (GearRules.SlotFor(stack.Item) is var gear and >= 0) // 0.34: weapon and tool slots
        {
            _eatHint.Visible = true;
            _eatHint.Text = $"Rechtsklick: in den Platz „{GearRules.SlotName(gear)}“ legen (braucht dort keinen Inventarplatz)";
        }
        if (stack.Item == GearRules.Arrows)
        {
            _eatHint.Visible = true;
            _eatHint.Text = "Munition für den Bogen im Waffenplatz – jeder Schuss braucht einen Pfeil";
        }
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
        "food" => "Nahrung",
        "rune" => "Rune", // 0.16
        "equipment" => "Ausrüstung", // 0.16
        null or "" => "",
        _ => category,
    };

    public static Color CategoryColor(string category) => category switch
    {
        "tool" => UiTheme.AccentHover,
        "seed" => UiTheme.Positive,
        "food" => new Color(0.96f, 0.62f, 0.38f),
        _ => new Color(0.86f, 0.74f, 0.55f),
    };

    public static string ToolClass(string toolClass) => toolClass switch
    {
        "axe" => "Axt",
        "pickaxe" => "Spitzhacke",
        "shovel" => "Schaufel",
        "hammer" => "Hammer",
        "sickle" => "Sichel",
        "rake" => "Harke", // 0.15
        null or "" => "",
        _ => char.ToUpperInvariant(toolClass[0]) + toolClass[1..],
    };

    /// <summary>"Sättigung +12 · Durst −4" (parts with value 0 are left out).</summary>
    public static string Nutrition(float food, float water)
    {
        string f = food > 0f ? $"Sättigung +{Whole(food)}" : "";
        string w = water > 0f ? $"Durst −{Whole(water)}" : "";
        return f.Length > 0 && w.Length > 0 ? $"{f} · {w}" : f + w;
    }

    /// <summary>Whole number, or one decimal if needed: 12 → "12", 2.5 → "2,5".</summary>
    public static string Whole(float value) => value.ToString("0.#", German);

    /// <summary>One decimal with German comma: 1 → "1,0".</summary>
    public static string Decimal(float value) => value.ToString("0.0", German);
}
