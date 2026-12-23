using System;

namespace Gnomeworks.Game;

/// <summary>0.49: the UI factor for a window and the chosen size (moved here from UI/UiScale.cs for the CoreTests).</summary>
public static class UiFactorRules
{
    public const float ReferenceWidth = 1600f, ReferenceHeight = 900f;
    /// <summary>Lowest factor from fitting the window (below it panels may need scrolling or clamping).</summary>
    public const float MinFit = 0.6f;
    /// <summary>Highest factor "Auto" uses on big screens (2560×1440: 1.25, 4K: 1.5).</summary>
    public const float MaxAuto = 1.5f;
    public const float MinFactor = 0.45f, MaxFactor = 3f;
    /// <summary>All panels are laid out to fit this many UI units.</summary>
    public const float MinVisibleWidth = 1280f, MinVisibleHeight = 720f;

    /// <summary>The choices; index = GameSettings.UiScale. 100 % is the same as "Auto" and becomes it.</summary>
    public static readonly string[] ChoiceNames = { "Auto", "75 %", "100 %", "125 %", "150 %", "175 %", "200 %" };
    static readonly float[] Shares = { 1f, 0.75f, 1f, 1.25f, 1.5f, 1.75f, 2f };
    /// <summary>The choices as the options show them, small to large.</summary>
    public static readonly int[] Shown = { 1, 0, 3, 4, 5, 6 };

    public static int Clean(int choice) => choice == 2 ? 0 : Math.Clamp(choice, 0, ChoiceNames.Length - 1);

    /// <summary>
    /// "Auto": fits smaller windows (at least <see cref="MinFit"/>), grows in quarter steps at half the rate from 1.5× the
    /// reference size on (1080p stays 1:1, 1440p 1.25, 4K 1.5): a slight upscale would only make icons softer.
    /// </summary>
    static float Auto(float width, float height)
    {
        float fit = Math.Min(width / ReferenceWidth, height / ReferenceHeight);
        return fit < 1f ? Math.Max(fit, MinFit) : Math.Min(MathF.Floor((1f + (fit - 1f) * 0.5f) * 4f + 0.001f) / 4f, MaxAuto);
    }

    /// <summary>
    /// The factor: the chosen share of what "Auto" takes for this window, never so large that less than the smallest tested
    /// layout (1280×720 units) is visible. In 5 % steps, rounded down: fewer odd glyph sizes, steadier text.
    /// </summary>
    public static float Factor(float width, float height, int choice) =>
        width <= 0 || height <= 0 ? 1f : Step(Math.Min(Auto(width, height) * Shares[Math.Clamp(choice, 0, Shares.Length - 1)], Largest(width, height)));

    /// <summary>The choice wants more than fits this window.</summary>
    public static bool Capped(float width, float height, int choice) =>
        width > 0 && height > 0 && Auto(width, height) * Shares[Math.Clamp(choice, 0, Shares.Length - 1)] > Largest(width, height) + 0.001f;

    static float Largest(float width, float height) => Math.Max(Math.Min(width / MinVisibleWidth, height / MinVisibleHeight), MinFit);

    static float Step(float f) => MathF.Floor(Math.Clamp(f, MinFactor, MaxFactor) * 20f + 0.001f) / 20f;
}
