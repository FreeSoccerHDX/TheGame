using System;

namespace Gnomeworks.Game;

/// <summary>
/// 0.42: damping of the UI factor (UI/UiScale.cs). On big screens "Auto" grows in quarter steps (1.00 → 1.25 at a
/// window width of 2400 px). A window dragged along such a border (or a compositor that sends many sizes while
/// resizing, seen on Wayland) made the whole UI jump back and forth between 1.00 and 1.25 with every few pixels,
/// each time with new font sizes and a new layout. A step is now only taken when it would still be taken
/// <see cref="Margin"/> (4 %) further in the same direction; small factors (below 1) keep their 5 % steps undamped.
/// Godot-free (CoreTests).
/// </summary>
public static class UiScaleRules
{
    /// <summary>Relative window size change a step must survive.</summary>
    public const float Margin = 0.04f;

    /// <summary>
    /// The factor to use: <paramref name="wanted"/> (from the window size) unless the current factor is one of the big
    /// steps (both at least 1) and still lies between the factors of a window <see cref="Margin"/> smaller and larger.
    /// <paramref name="factorAt"/> gives the factor of the window scaled by its argument (1 = as it is).
    /// </summary>
    public static float Damped(float current, float wanted, Func<float, float> factorAt)
    {
        const float eps = 0.001f;
        if (Math.Abs(current - wanted) < eps || current < 1f - eps || wanted < 1f - eps || factorAt == null) return wanted;
        float low = factorAt(1f - Margin), high = factorAt(1f + Margin);
        return current >= low - eps && current <= high + eps ? current : wanted;
    }
}
