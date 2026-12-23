using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

// 0.49: the row "Startlager" of the new-world dialog: "Erbe der Weltenuhr", open for players who finished a wonder.
public partial class NewWorldDialog
{
    CheckBox _legacy49;

    Control LegacyRow49()
    {
        _legacy49 = new CheckBox { Name = "WonderLegacy", Text = "Erbe der Weltenuhr", FocusMode = FocusModeEnum.None };
        _legacy49.AddThemeFontSizeOverride("font_size", 17);
        ResetLegacyRow49();
        return _legacy49;
    }

    void ResetLegacyRow49()
    {
        bool open = GameSettings.Current.WonderFinished;
        _legacy49.ButtonPressed = false;
        _legacy49.Disabled = !open;
        _legacy49.TooltipText = open
            ? $"Dein Dorf beginnt mit mehr Vorräten: zusätzlich {string.Join(", ", WonderRules.LegacyStock.Select(kv => $"{kv.Value} {VillageRules.NameOf(kv.Key)}"))}."
            : "Vollende in einer Welt die Weltenuhr. Danach kannst du neue Welten mit einem großen Startlager beginnen.";
    }

    /// <summary>The chosen world option (tests can set it).</summary>
    public bool WonderLegacy49
    {
        get => _legacy49.ButtonPressed && !_legacy49.Disabled;
        set => _legacy49.ButtonPressed = value;
    }
}
