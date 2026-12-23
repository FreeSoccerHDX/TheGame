using System;

namespace Gnomeworks.World;

/// <summary>
/// 0.47 graphics presets (option "Grafikstufe": Niedrig/Mittel/Hoch/Ultra). A preset sets the detail levels of gnomes
/// (<see cref="UnitView"/>: full models, animated crowd with shadows, simple far figures up to 400 m) and buildings
/// (<see cref="BuildingView"/>: small parts end at <see cref="Preset.PartRange"/>, whole buildings at
/// <see cref="Preset.BuildingRange"/>), and when chosen in the options also the shadows and the range of trees and rocks
/// (GameSettings.ChoosePreset). "Hoch" is the default and keeps the look of 0.46 near the camera.
/// </summary>
public static partial class GraphicsQuality
{
    public static readonly string[] Names = { "Niedrig", "Mittel", "Hoch", "Ultra" };
    public const int Default = 2;

    /// <param name="FullRadius">Full gnome models within this distance of the camera (m).</param>
    /// <param name="MaxFull">Most full models at a time.</param>
    /// <param name="CrowdRadius">Animated crowd figures (with shadows) up to here (m).</param>
    /// <param name="FarRadius">Simple far figures (no animation, no shadows) up to here (m); farther ones are not drawn.</param>
    /// <param name="PartRange">Small building parts (doors, lamps, barrels, chimneys…) end here (m).</param>
    /// <param name="BuildingRange">Whole buildings end here (m); 0 = never.</param>
    /// <param name="SmallShadows">Small building parts cast shadows.</param>
    /// <param name="Shadows">Sun shadows (set when the preset is chosen).</param>
    /// <param name="TreeRange">Range of trees and rocks 0..3 (set when the preset is chosen).</param>
    /// <param name="Smoothing">0.49: edge smoothing, index of <see cref="SmoothingNames"/> (set when the preset is chosen).</param>
    /// <param name="ShadowMap">0.49: side of the sun's shadow map in pixels.</param>
    /// <param name="NightLights">Most lanterns and house fronts with a real light at night (0.49, BuildingViewLights49.cs).</param>
    /// <param name="Meadow">Share of the grass tufts, flowers and pebbles near the camera (0.49, MeadowView49.cs); 0 = none.</param>
    /// <param name="MeadowRange">They end here (m from the camera's focus).</param>
    public readonly record struct Preset(float FullRadius, int MaxFull, float CrowdRadius, float FarRadius,
        float PartRange, float BuildingRange, bool SmallShadows, bool Shadows, int TreeRange, int Smoothing, int ShadowMap,
        int NightLights, float Meadow, float MeadowRange);

    static readonly Preset[] Presets =
    {
        new(30f, 32, 60f, 220f, 60f, 700f, false, false, 0, 0, 2048, 6, 0f, 0f),
        new(40f, 48, 90f, 320f, 90f, 1200f, false, true, 1, 1, 4096, 12, 0.5f, 40f),
        new(45f, 64, 120f, 400f, 130f, 0f, true, true, 2, 2, 8192, 24, 1f, 56f),
        new(60f, 96, 170f, 400f, 220f, 0f, true, true, 3, 2, 8192, 40, 1.5f, 80f),
    };

    /// <summary>
    /// The look of 0.46 for the A/B comparison of --bench-city (--bench-legacy): all gnomes animated with shadows up to
    /// 180 m, none farther, no ranges on buildings. Set before the world is created.
    /// </summary>
    public static bool Legacy;
    static readonly Preset Old = new(45f, 64, 180f, 180f, 0f, 0f, true, true, 2, 2, 8192, 0, 0f, 0f);

    public static int Level { get; private set; } = Default;
    public static Preset Current => Legacy ? Old : Presets[Level];
    public static Preset Of(int level) => Presets[Math.Clamp(level, 0, Presets.Length - 1)];

    /// <summary>Raised when the level changes (the building view sets the ranges of its parts again).</summary>
    public static event Action Changed;

    public static void Choose(int level)
    {
        level = Math.Clamp(level, 0, Names.Length - 1);
        if (level == Level) return;
        Level = level;
        Changed?.Invoke();
    }
}
