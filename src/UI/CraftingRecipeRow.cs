using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>One recipe of the list: output icon, name, ingredients, duration and how many can be made.</summary>
public partial class CraftingRecipeRow : Button
{
    public const float Height = 54;

    readonly Label _name;
    readonly Label _inputs;
    readonly Label _time;
    readonly Label _max;
    readonly Control _content;
    bool _selected;

    public RecipeDef Recipe { get; }

    public CraftingRecipeRow(RecipeDef recipe)
    {
        Recipe = recipe;
        FocusMode = FocusModeEnum.None;
        CustomMinimumSize = new Vector2(0, Height);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        MouseForcePassScrollEvents = true; // the list scrolls under the rows
        ApplyStyle();

        var h = CraftingStyle.Quiet(UiTheme.HBox(10));
        h.SetAnchorsPreset(LayoutPreset.FullRect);
        h.OffsetLeft = 7;
        h.OffsetRight = -10;
        AddChild(h);
        _content = h;
        h.AddChild(CraftingStyle.Icon(recipe.MainOutput, 40));

        var v = CraftingStyle.Quiet(UiTheme.VBox(0));
        v.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        v.Alignment = BoxContainer.AlignmentMode.Center;
        h.AddChild(v);
        int outCount = recipe.Outputs.Count > 0 ? recipe.Outputs[0].Count : 1;
        _name = CraftingStyle.Text(outCount > 1 ? $"{recipe.DisplayName} ×{outCount}" : recipe.DisplayName, 17, UiTheme.Text, bold: true);
        CraftingStyle.Ellipsis(_name);
        v.AddChild(_name);
        _inputs = CraftingStyle.Text(InputsText(recipe), 13, UiTheme.TextDim);
        CraftingStyle.Ellipsis(_inputs);
        v.AddChild(_inputs);

        var right = CraftingStyle.Quiet(UiTheme.VBox(0));
        right.Alignment = BoxContainer.AlignmentMode.Center;
        h.AddChild(right);
        _max = CraftingStyle.Text("", 14, UiTheme.Positive, bold: true);
        _max.HorizontalAlignment = HorizontalAlignment.Right;
        right.AddChild(_max);
        _time = CraftingStyle.Text(CraftingStyle.Seconds(recipe.CraftSeconds), 13, UiTheme.TextDim);
        _time.HorizontalAlignment = HorizontalAlignment.Right;
        right.AddChild(_time);
    }

    static string InputsText(RecipeDef recipe)
    {
        var parts = new List<string>();
        foreach (var i in recipe.Inputs) parts.Add($"{i.Count} {ItemDatabase.NameOf(i.Item)}");
        return string.Join(" · ", parts);
    }

    public bool Selected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            ApplyStyle();
        }
    }

    /// <summary>
    /// How many units the free ingredients are enough for (0 = dimmed, "fehlt"). A station recipe
    /// without its station nearby is dimmed more and says "Werkbank fehlt" / "Lagerfeuer fehlt".
    /// </summary>
    public void SetAvailable(int units, bool stationNear = true)
    {
        _max.Text = !stationNear ? $"{StationRules.Name(Recipe.Station)} fehlt" : units > 0 ? $"×{units}" : "fehlt";
        _max.AddThemeColorOverride("font_color", stationNear && units > 0 ? UiTheme.Positive : CraftingStyle.Missing);
        _content.Modulate = !stationNear ? new Color(1, 1, 1, 0.45f) : units > 0 ? Colors.White : new Color(1, 1, 1, 0.6f);
    }

    /// <summary>0.49: the clan has not researched it.</summary>
    public void SetLocked()
    {
        _max.Text = "Forschung";
        _max.AddThemeColorOverride("font_color", UiTheme.TextDim);
        _content.Modulate = new Color(1, 1, 1, 0.45f);
    }

    void ApplyStyle()
    {
        var normal = _selected ? CraftingStyle.RowSelected : CraftingStyle.Row;
        AddThemeStyleboxOverride("normal", normal);
        AddThemeStyleboxOverride("hover", _selected ? CraftingStyle.RowSelected : CraftingStyle.RowHover);
        AddThemeStyleboxOverride("pressed", CraftingStyle.RowSelected);
        AddThemeStyleboxOverride("hover_pressed", CraftingStyle.RowSelected);
        AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
    }
}
