using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>0.49: colours of the layer "Erze" below the map; the exact share stands in the hover line.</summary>
public partial class MapOreLegend : HFlowContainer
{
    public MapOreLegend()
    {
        Name = "OreLegend";
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeConstantOverride("h_separation", 16);
        AddChild(CraftingStyle.Text($"Erze ab {VeinRules.Percent(VeinRules.MapMinShare)} %:", 13, UiTheme.AccentHover, bold: true));
        Add("Eisen", MapTerrain.IronPoor, MapTerrain.IronRich, "Eisenerz: So viel von dem, was eine Mine hier fördert, ist Erz");
        Add("Kohle", MapTerrain.CoalPoor, MapTerrain.CoalRich, "Kohle: So viel von dem, was eine Mine hier fördert, ist Kohle");
        var gold = CraftingStyle.Text("◆ Gold (erst nach dem Erkunden der Gegend)", 13, OreMapWatch45.GoldColor);
        AddChild(gold);
    }

    void Add(string name, Color poor, Color rich, string tooltip)
    {
        var row = UiTheme.HBox(6);
        row.MouseFilter = MouseFilterEnum.Pass;
        row.TooltipText = tooltip;
        row.AddChild(CraftingStyle.Text($"{name} {VeinRules.Percent(VeinRules.MapMinShare)} %", 13, UiTheme.Text));
        var chip = new TextureRect
        {
            CustomMinimumSize = new Vector2(64, 12), SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
            Texture = new GradientTexture2D { Gradient = new Gradient { Colors = new[] { poor, rich }, Offsets = new[] { 0f, 1f } }, Width = 64, Height = 1 },
        };
        row.AddChild(chip);
        row.AddChild(CraftingStyle.Text($"{VeinRules.Percent(VeinRules.MaxShare)} %", 13, UiTheme.Text));
        AddChild(row);
    }
}
