using Godot;
using Gnomeworks.Core;
using Gnomeworks.World;

namespace Gnomeworks.UI;

// 0.47: "Grafikstufe" (Niedrig/Mittel/Hoch/Ultra, World/GraphicsQuality47.cs): detail levels of gnomes and buildings;
// choosing one also sets shadows and the range of trees and rocks (those stay changeable on their own).
public partial class OptionsMenu
{
    Button[] _preset;

    /// <summary>The four preset buttons (tests).</summary>
    internal Button[] PresetButtons => _preset;

    void AddPreset47(VBoxContainer box)
    {
        _preset = AddChoice(box, "Grafikstufe",
            "Detail von Gnomen und Gebäuden in der Ferne (Gnome bis 400 m), dazu Schatten, Kantenglättung und Sichtweite der Bäume. Niedriger = schneller.",
            GraphicsQuality.Names, level =>
            {
                GameSettings.Current.ChoosePreset(level);
                Commit();
                Sync(); // shadows and tree range follow the preset
            });
    }

    void SyncPreset47(GameSettings s)
    {
        if (_preset != null) Select(_preset, s.GraphicsPreset);
    }
}
