using System.Globalization;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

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
    readonly GridContainer _effects; // 0.36: food values and rune/equipment effects as a table (green good, red bad)
    readonly Label _madeIn; // 0.40: "Hergestellt in: …" (CraftSources)
    /// <summary>0.40 (tests): the line that says where the item is made ("" = nobody makes it).</summary>
    public string MadeInText => _madeIn.Visible ? _madeIn.Text : "";
    readonly Label _perPiece; // 0.36: "Nahrung pro Stück: 10"

    /// <summary>0.36 (tests): the effect table and the food-per-piece line as plain text.</summary>
    public string EffectsText => UiTables.PlainOf(_effects) + (_perPiece.Visible ? "\n" + _perPiece.Text : "");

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
        _category = UiTheme.Label("", 14, UiTheme.AccentHover);
        _description = UiTheme.Label("", 14, UiTheme.TextDim);
        _description.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _description.CustomMinimumSize = new Vector2(Width, 0);
        _rule = new ColorRect { Color = new Color(1, 1, 1, 0.09f), CustomMinimumSize = new Vector2(0, 1), MouseFilter = MouseFilterEnum.Ignore };
        _stack = UiTheme.Label("", 14, UiTheme.TextDim);
        _tool = UiTheme.Label("", 14, UiTheme.Text);
        _food = UiTheme.Label("", 14, UiTheme.Text);
        _eatHint = UiTheme.Label("", 14, UiTheme.AccentHover);
        _effects = UiTables.Table(null, 14);
        _effects.Name = "Effects";
        _perPiece = UiTheme.Label("", 14, UiTheme.TextDim);

        _madeIn = UiTheme.Label("", 14, UiTheme.Text);
        _madeIn.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _madeIn.CustomMinimumSize = new Vector2(Width, 0);

        foreach (var c in new Control[] { _name, _category, _description })
        {
            c.MouseFilter = MouseFilterEnum.Ignore;
            v.AddChild(c);
        }
        v.AddChild(UiTheme.Spacer(3));
        v.AddChild(_rule);
        v.AddChild(UiTheme.Spacer(2));
        foreach (var c in new Control[] { _stack, _tool, _food, _effects, _perPiece, _madeIn, _eatHint })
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
            + (ToolMakingRules.TooltipText(def) is { Length: > 0 } make ? "\n" + make : "") // 0.15 toolmaking
            + (ShopToolRules.TooltipText(def) is { Length: > 0 } shop ? "\n" + shop : ""); // 0.45
        if (tool && CombatRules.WeaponOf(def) is { } fights) // 0.36: damage, tempo and attack range of every weapon and tool
            _tool.Text += $"\nKampf: Schaden {ItemText.Decimal(fights.Damage)} · {ItemText.Decimal(fights.Seconds)} s je {(GearRules.IsRanged(def) ? "Schuss" : "Schlag")} · {WeaponReachText.OfItem(def)}"
                + (fights.Pierce > 0f ? $" · durchschlägt {fights.Pierce:0} Rüstung" : "") // 0.52
                + (GearRules.ToolAsWeaponFactor < 1f && def.Damage <= 0 ? $" – ohne Waffe im Waffenplatz ×{ItemText.Decimal(GearRules.ToolAsWeaponFactor)}" : "");

        bool food = def != null && def.IsConsumable;
        _food.Visible = _eatHint.Visible = food;
        if (ForestryRules.IsSapling(stack.Item)) // 0.13
        {
            _eatHint.Visible = true;
            _eatHint.Text = "Rechtsklick: neben dir pflanzen";
        }
        var effectRows = new System.Collections.Generic.List<TableRow>();
        _food.Visible = false; // 0.36: the food values are rows of the table now
        _perPiece.Text = DisplayTexts.FoodPerPiece(stack.Item);
        _perPiece.Visible = _perPiece.Text != "";
        if (food)
        {
            _food.Text = ItemText.Nutrition(def.Food, def.Water);
            effectRows.AddRange(TableRules.FoodRows(def));
            _eatHint.Text = def.Food > 0f ? "Rechtsklick: essen" : "Rechtsklick: trinken";
        }
        if (RuneRules.IsRune(stack.Item)) // 0.16 runes: rarity, effects, stacking
        {
            _tool.Visible = _eatHint.Visible = true;
            _tool.Text = RuneDatabase.Rarity(RuneDatabase.Get(stack.Item)?.Rarity).Name + " · Runenplatz des Helden\nStapelung: " + RuneDatabase.Get(stack.Item)?.Stacking.Text(); // 0.36: effects in the table
            effectRows.AddRange(TableRules.FromLines(RuneRules.EffectLines(stack.Item)));
            _eatHint.Text = KeyText.Resolve("Rechtsklick: in einen freien Runenplatz setzen (Held: Taste {key:toggle_inventory})");
            _category.AddThemeColorOverride("font_color", new Color(RuneDatabase.Rarity(RuneDatabase.Get(stack.Item)?.Rarity).Color));
        }
        if (EquipmentRules.IsEquipment(stack.Item)) // 0.16 equipment: slot and effects
        {
            _tool.Visible = _eatHint.Visible = true;
            _tool.Text = "Ausrüstung · " + EquipmentRules.SlotName(EquipmentRules.SlotOf(stack.Item)); // 0.36: effects in the table
            effectRows.AddRange(TableRules.FromLines(EquipmentRules.EffectLines(stack.Item)));
            _eatHint.Text = KeyText.Resolve("Rechtsklick: anlegen (Held: Taste {key:toggle_inventory}, Ausrüstung)");
        }
        if (GearRules.SlotFor(stack.Item) is var gear and >= 0) // 0.34: weapon and tool slots
        {
            _eatHint.Visible = true;
            _eatHint.Text = $"Rechtsklick: in den Platz „{GearRules.SlotName(gear)}“ legen (braucht dort keinen Inventarplatz)" + (GearRules.IsRanged(def) ? "\nSchießt nur mit Pfeilen im Inventar" : "")
                + (GearRules.Reloads(def) ? "\nMuss nach jedem Schuss gespannt werden – im Stehen" : ""); // 0.40
        }
        if (stack.Item == GearRules.Arrows)
        {
            _eatHint.Visible = true;
            _eatHint.Text = "Munition für Bogen oder Armbrust im Waffenplatz – jeder Schuss braucht einen Pfeil";
        }
        UiTables.Fill(_effects, effectRows);
        _madeIn.Text = CraftSources.Tooltip(stack.Item); // 0.40
        _madeIn.Visible = _madeIn.Text != "";
        ResetSize();
    }
}

/// <summary>German display texts for item data.</summary>
public static class ItemText
{
    static readonly CultureInfo German = global::Gnomeworks.Game.GermanFormat.Culture;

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
        "bow" => "Bogen", // 0.40
        "crossbow" => "Armbrust", // 0.52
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
