using System;
using Godot;
using ModularSandbox.Core;

namespace ModularSandbox.UI;

/// <summary>
/// Global UI scaling (0.10). The 3D view always renders at the window's native resolution;
/// only the 2D canvas (all menus, windows and the HUD) is scaled with the root window's
/// <c>content_scale_factor</c> (stretch mode stays "disabled"). The UI is laid out for a
/// reference window of <see cref="ReferenceWidth"/>×<see cref="ReferenceHeight"/>; a smaller
/// window shrinks it so the panels keep fitting instead of covering everything.
/// </summary>
/// <remarks>
/// With a factor f the visible 2D rect is window size / f. Every 2D coordinate (mouse
/// positions of input events, <c>GetViewport().GetMousePosition()</c>, <c>GetVisibleRect()</c>,
/// <c>Camera3D.ProjectRayOrigin/UnprojectPosition</c>, global rects of controls) is in these
/// scaled units, so code that stays in 2D coordinates needs no change. Only code that talks
/// to the OS window in pixels (window size, screenshots) must use <see cref="ToWindow"/>.
/// <para>Setting <see cref="GameSettings.UiScale"/>: 0 = Auto (fit, grows in quarter steps on
/// big screens from 2400×1350 on), 1..3 = 75 / 100 / 125 % of the reference size (still shrinks in small windows).</para>
/// </remarks>
public static class UiScale
{
    public const float ReferenceWidth = 1600f, ReferenceHeight = 900f;
    /// <summary>Lowest factor from fitting the window (below it panels may need scrolling or clamping).</summary>
    public const float MinFit = 0.6f;
    /// <summary>Highest factor "Auto" uses on big screens (2560×1440: 1.25, 4K: 1.5).</summary>
    public const float MaxAuto = 1.5f;
    public const float MinFactor = 0.45f, MaxFactor = 2f;
    /// <summary>All panels are laid out to fit this many UI units (checked by the tour at 1280×720).</summary>
    public const float MinVisibleWidth = 1280f, MinVisibleHeight = 720f;
    /// <summary>Smallest window size (at it the factor is 0.625 and 1280×720 units stay visible).</summary>
    public static readonly Vector2I MinWindowSize = new(800, 450);

    /// <summary>Names of the choices in the options; index = <see cref="GameSettings.UiScale"/>.</summary>
    public static readonly string[] ChoiceNames = { "Auto", "75 %", "100 %", "125 %" };
    static readonly float[] ChoiceFactors = { 1f, 0.75f, 1f, 1.25f };

    static Window _window;

    /// <summary>Current factor of the 2D canvas (1 = one UI unit per window pixel).</summary>
    public static float Factor { get; private set; } = 1f;

    /// <summary>Raised after the factor changed.</summary>
    public static event Action Changed;

    /// <summary>Starts following the window size and the setting. Call once with the root window.</summary>
    public static void Attach(Window window)
    {
        if (_window != null || window == null) return;
        _window = window;
        window.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        window.MinSize = MinWindowSize;
        // Crisp at any factor: the canvas is drawn at the window's resolution (no render-and-upscale),
        // fonts re-rasterize at the scaled size (viewport oversampling) and 2D transforms snap to whole
        // pixels. Icons stay plain linear: tested with mipmaps they got blurrier, not sharper.
        window.Oversampling = true;
        window.Snap2DTransformsToPixel = true;
        window.SizeChanged += Refresh;
        GameSettings.Changed += Refresh;
        Refresh();
    }

    /// <summary>
    /// The factor for a window of <paramref name="width"/>×<paramref name="height"/> pixels and
    /// a setting choice. Auto: fit (min of both ratios), at least <see cref="MinFit"/>, above the
    /// reference size it grows at half the rate in quarter steps up to <see cref="MaxAuto"/>.
    /// Fixed choices: percent × fit, the fit capped at 1 (never grows). Result in 5 % steps.
    /// </summary>
    public static float FactorFor(float width, float height, int choice)
    {
        if (width <= 0 || height <= 0) return 1f;
        float fit = Mathf.Min(width / ReferenceWidth, height / ReferenceHeight);
        choice = Math.Clamp(choice, 0, ChoiceFactors.Length - 1);
        float f;
        if (choice == 0)
        {
            // Growing only in quarter steps from 1.5× the reference size on (1080p stays 1:1, 1440p 1.25, 4K 1.5):
            // a slight upscale would only make icons softer.
            f = fit < 1f ? Mathf.Max(fit, MinFit) : Mathf.Min(Mathf.Floor((1f + (fit - 1f) * 0.5f) * 4f + 0.001f) / 4f, MaxAuto);
        }
        else f = ChoiceFactors[choice] * Mathf.Clamp(fit, MinFit, 1f);
        // Never so large that less than the smallest tested layout (1280×720 units) is visible.
        f = Mathf.Min(f, Mathf.Max(Mathf.Min(width / MinVisibleWidth, height / MinVisibleHeight), MinFit));
        f = Mathf.Clamp(f, MinFactor, MaxFactor);
        // 5 % steps, rounded down (never less visible than intended): fewer odd glyph sizes, steadier text.
        return Mathf.Floor(f * 20f + 0.001f) / 20f;
    }

    /// <summary>Test hook (0.38.1): a fixed factor instead of the one from window and setting (call <see cref="Refresh"/>).</summary>
    public static float? TestFactor { get; set; }

    /// <summary>Recomputes the factor from the window size and the setting.</summary>
    public static void Refresh()
    {
        if (_window == null || !GodotObject.IsInstanceValid(_window)) return;
        var size = _window.Size;
        float f = TestFactor ?? FactorFor(size.X, size.Y, GameSettings.Current.UiScale);
        if (Mathf.IsEqualApprox(f, _window.ContentScaleFactor)) return;
        _window.ContentScaleFactor = f;
        Factor = f;
        GD.Print($"[ui] scale {f:0.00} (window {size.X}×{size.Y}, visible {size.X / f:0}×{size.Y / f:0})");
        Changed?.Invoke();
    }

    /// <summary>A 2D (UI) position in window pixels (for pushing input as the OS would).</summary>
    public static Vector2 ToWindow(Vector2 ui) => ui * Factor;

    /// <summary>A window pixel position in 2D (UI) units.</summary>
    public static Vector2 FromWindow(Vector2 pixels) => pixels / Factor;

    /// <summary>
    /// Moves a free-floating control (tooltip, popup panel) fully into the visible rect with
    /// a margin; if it is larger than the rect it sticks to the top left corner.
    /// </summary>
    public static void ClampIntoView(Control control, float margin = 8f)
    {
        if (control == null || !control.IsInsideTree()) return;
        var view = control.GetViewportRect();
        var rect = control.GetGlobalRect();
        control.GlobalPosition = ClampRect(rect, view, margin).Position;
    }

    /// <summary><paramref name="rect"/> moved into <paramref name="view"/> (minus margin); top left wins if it is too large.</summary>
    public static Rect2 ClampRect(Rect2 rect, Rect2 view, float margin = 8f)
    {
        float x = Mathf.Min(rect.Position.X, view.End.X - margin - rect.Size.X);
        float y = Mathf.Min(rect.Position.Y, view.End.Y - margin - rect.Size.Y);
        x = Mathf.Max(x, view.Position.X + margin);
        y = Mathf.Max(y, view.Position.Y + margin);
        return new Rect2(new Vector2(x, y), rect.Size);
    }

    /// <summary>True if <paramref name="rect"/> lies completely inside <paramref name="view"/> (1 unit tolerance).</summary>
    public static bool Fits(Rect2 rect, Rect2 view) =>
        rect.Position.X >= view.Position.X - 1 && rect.Position.Y >= view.Position.Y - 1
        && rect.End.X <= view.End.X + 1 && rect.End.Y <= view.End.Y + 1;
}
