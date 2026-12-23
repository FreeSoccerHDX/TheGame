using Godot;
using Gnomeworks.Core;

namespace Gnomeworks.UI;

// 0.49: "Updates und Fehlersuche" at the end of the page "Spiel".
public partial class OptionsMenu
{
    void AddDelivery49(VBoxContainer box)
    {
        box.AddChild(UiTheme.Spacer(4));
        box.AddChild(Caption("Updates und Fehlersuche"));
        AddToggle(box, "checkupdates", "Beim Start nach Updates suchen",
            "Das Spiel fragt höchstens einmal am Tag bei GitHub nach, ob es eine neue Version gibt, und zeigt sie im Hauptmenü an.\nInstalliert wird nur, wenn du es dort auswählst.",
            (s, on) => s.CheckUpdates = on);
        AddToggle(box, "debugwindow", "Debug-Fenster",
            Game.KeyText.Resolve("Erlaubt das Fenster mit Messwerten für die Fehlersuche ({key:toggle_debug}). Zum Spielen brauchst du es nicht."),
            (s, on) => s.DebugWindow = on);
    }

    void SyncDelivery49(GameSettings s)
    {
        _toggles["checkupdates"].SetPressedNoSignal(s.CheckUpdates);
        _toggles["debugwindow"].SetPressedNoSignal(s.DebugWindow);
    }
}
