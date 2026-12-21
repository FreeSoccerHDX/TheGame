using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

// 0.47: the row "KI-Dörfer" of the new-world dialog: how well and fast AI villages from abandoned clans follow the players
// (AiVillageRules; saved as WorldConfig.AiVillages).
public partial class NewWorldDialog
{
    OptionButton _ai47;

    Control AiVillageRow47()
    {
        var row = UiTheme.HBox(12);
        _ai47 = new OptionButton
        {
            Name = "AiVillages",
            CustomMinimumSize = new Vector2(210, 0),
            TooltipText = "Verlassene Clans führt die KI als Dorf weiter. Sie zieht mit den Spielern mit – auf „Leicht“ langsam und ein Zeitalter dahinter, auf „Schwer“ schnell und gleichauf.",
        };
        foreach (string name in AiVillageRules.Names) _ai47.AddItem(name);
        _ai47.Selected = AiVillageRules.DefaultDifficulty;
        row.AddChild(_ai47);
        return row;
    }

    /// <summary>The chosen world option "KI-Dörfer" (tests can set it).</summary>
    public int AiVillages47
    {
        get => Math.Max(0, _ai47.Selected);
        set => _ai47.Selected = AiVillageRules.Clamp(value);
    }
}
