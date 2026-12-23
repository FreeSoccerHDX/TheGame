using Gnomeworks.Core;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

// 0.45 (agent P): the row "Bevölkerung" of the new-world dialog: most residents of a colony (default 2000; the ages cap it lower).
public partial class NewWorldDialog
{
    SpinBox _population45;

    Control PopulationRow45()
    {
        var row = UiTheme.HBox(12);
        _population45 = new SpinBox
        {
            Name = "PopulationLimit",
            MinValue = PopulationRules.MinWorldLimit,
            MaxValue = PopulationRules.MaxWorldLimit,
            Step = 10,
            Rounded = true,
            Value = PopulationRules.DefaultWorldLimit,
            CustomMinimumSize = new Vector2(210, 0),
            TooltipText = "Höchstens so viele Bewohner je Siedlung. Jedes Zeitalter erlaubt mehr, erst das letzte erreicht diese Grenze.",
        }.Unit("Bewohner");
        row.AddChild(_population45);
        return row;
    }

    void ResetPopulationRow45() => _population45.Value = PopulationRules.DefaultWorldLimit;

    /// <summary>The chosen world option "Bevölkerung" (tests can set it).</summary>
    public int PopulationLimit45
    {
        get => (int)_population45.Value;
        set => _population45.Value = value;
    }
}
