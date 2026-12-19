using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

// 0.46: the row "Vorkommen" of the new-world dialog: how much ore the ground holds (DepositRules).
public partial class NewWorldDialog
{
    OptionButton _deposits46;

    Control DepositRow46()
    {
        var row = UiTheme.HBox(12);
        _deposits46 = new OptionButton
        {
            Name = "OreDeposits",
            CustomMinimumSize = new Vector2(210, 0),
            TooltipText = "Wie viel Eisen, Kohle und Gold im Boden liegt. Schon „Normal“ reicht für Hunderte Stunden, Stein geht nie aus.",
        };
        foreach (string name in DepositRules.Names) _deposits46.AddItem(name);
        _deposits46.Selected = DepositRules.DefaultOption;
        row.AddChild(_deposits46);
        return row;
    }

    /// <summary>The chosen world option "Vorkommen" (tests can set it).</summary>
    public int OreDeposits46
    {
        get => Math.Max(0, _deposits46.Selected);
        set => _deposits46.Selected = DepositRules.Option(value);
    }
}
