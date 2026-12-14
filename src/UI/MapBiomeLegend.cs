using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

/// <summary>Colours and names of the biomes below the map (shown with the layer "Biome"); the tooltip tells what they mean.</summary>
public partial class MapBiomeLegend : HFlowContainer
{
    public MapBiomeLegend()
    {
        Name = "BiomeLegend";
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeConstantOverride("h_separation", 16);
        foreach (var b in BiomeRules.All) Add(BiomeRules.Name(b), BiomeRules.Hint(b), BiomeRules.MapColor(b));
        Add("Eis", "Gefrorenes Wasser im Schneeland: zu Fuß begehbar, nichts für Boote", Gnomeworks.World.WorldPreview.Ice);
    }

    void Add(string name, string hint, (float R, float G, float B) c)
    {
        var row = UiTheme.HBox(6);
        row.MouseFilter = MouseFilterEnum.Pass;
        row.TooltipText = hint;
        var chip = new Panel { CustomMinimumSize = new Vector2(16, 12), SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore };
        chip.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(c.R, c.G, c.B), 3, new Color(0, 0, 0, 0.5f), 1, 0, 0));
        row.AddChild(chip);
        var label = CraftingStyle.Text(name, 13, UiTheme.Text);
        label.MouseFilter = MouseFilterEnum.Ignore;
        row.AddChild(label);
        AddChild(row);
    }
}
