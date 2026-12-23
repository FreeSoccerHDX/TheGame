using Godot;

namespace Gnomeworks.UI;

// 0.44 (agent G): the row "Spiel" of the new-world dialog: Spieltempo and Feierabend (both on by default).
public partial class NewWorldDialog
{
    CheckBox _speed44, _nightRest44;

    /// <summary>The checkboxes "Spieltempo" and "Feierabend" in one row.</summary>
    Control GameRow44()
    {
        var row = UiTheme.HBox(18);
        _speed44 = new CheckBox { Name = "GameSpeed", Text = "Spieltempo", ButtonPressed = true, FocusMode = FocusModeEnum.None };
        _speed44.AddThemeFontSizeOverride("font_size", 17);
        _speed44.TooltipText = "An: Allein (oder als Host ohne Mitspieler) lässt sich das Spiel anhalten und auf 2× oder 3× beschleunigen.\n"
            + "Sobald ein anderer Spieler verbunden ist, läuft es mit 1×.";
        row.AddChild(_speed44);
        _nightRest44 = new CheckBox { Name = "NightRest", Text = "Feierabend", ButtonPressed = true, FocusMode = FocusModeEnum.None };
        _nightRest44.AddThemeFontSizeOverride("font_size", 17);
        _nightRest44.TooltipText = "An: Von 22 bis 5 Uhr schlafen die Arbeiter (im Haus oder an Ort und Stelle).\n"
            + "Baustellen, Brunnen und Wachen gehen weiter, ebenso jeder, den du selbst eingesetzt hast.\nAus: Alle arbeiten rund um die Uhr.";
        row.AddChild(_nightRest44);
        return row;
    }

    void ResetGameRow44()
    {
        _speed44.ButtonPressed = true;
        _nightRest44.ButtonPressed = true;
    }

    /// <summary>Tests: the two options of the row.</summary>
    public (bool Speed, bool NightRest) GameOptions44
    {
        get => (_speed44.ButtonPressed, _nightRest44.ButtonPressed);
        set
        {
            _speed44.ButtonPressed = value.Speed;
            _nightRest44.ButtonPressed = value.NightRest;
        }
    }
}
