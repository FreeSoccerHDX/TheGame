using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

// 0.44 (agent C): "Aufgabenliste", "Tipps" (with "Tipps zurücksetzen") and "Tastenleiste" (Game/Onboarding44.cs).
public partial class OptionsMenu
{
    Button[] _keyBar44;

    /// <summary>The choice buttons of "Tastenleiste" (tests).</summary>
    internal Button[] KeyBarButtons => _keyBar44;

    void AddOnboard44(VBoxContainer box)
    {
        AddToggle(box, "tasks44", "Aufgabenliste", "Liste oben links mit den nächsten Zielen, in jedem Zeitalter neue. Die Haken setzen sich von selbst. Klick auf den Titel klappt sie ein.",
            (s, on) => s.Onboard.Tasks = on);
        AddToggle(box, "tips44", "Tipps beim ersten Mal", "Ein kurzer Hinweis, wenn du etwas zum ersten Mal siehst oder öffnest. Er bleibt stehen, bis du auf „OK“ klickst, und kommt dann nicht wieder.",
            (s, on) => s.Onboard.Tips = on);
        var reset = new Button { Text = "Tipps wieder zeigen", FocusMode = FocusModeEnum.None, SizeFlagsHorizontal = SizeFlags.ShrinkBegin, Name = "TipsReset44" };
        reset.Pressed += () =>
        {
            GameSettings.Current.Onboard.TipsSeen.Clear();
            GameSettings.Current.Onboard.TroopHints = 0;
            GameSettings.Current.Onboard.Tips = true;
            Commit();
            Sync();
        };
        box.AddChild(reset);
        _keyBar44 = AddChoice(box, "Tastenleiste",
            "Unten eine Leiste mit den wichtigsten Tasten für die aktuelle Lage. Automatisch: an, nach 30 Minuten Spielzeit aus.",
            OnboardRules.KeyBarChoices, index =>
            {
                var o = GameSettings.Current.Onboard;
                o.KeyBar = index;
                if (index == OnboardRules.KeyBarAuto && o.KeyBarSeconds >= OnboardRules.KeyBarAutoSeconds) o.KeyBarSeconds = 0; // "Automatisch" again: 30 more minutes
                Commit();
            });
    }

    void SyncOnboard44(GameSettings s)
    {
        if (_keyBar44 == null) return;
        _toggles["tasks44"].SetPressedNoSignal(s.Onboard.Tasks);
        _toggles["tips44"].SetPressedNoSignal(s.Onboard.Tips);
        Select(_keyBar44, s.Onboard.KeyBar);
    }
}
