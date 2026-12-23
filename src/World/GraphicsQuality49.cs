using System;
using Godot;
using Gnomeworks.Core;

namespace Gnomeworks.World;

// 0.49: the costly parts of the picture that were fixed in project.godot: resolution of the 3D picture, edge smoothing and
// the sun's shadow map (its size follows the preset).
public static partial class GraphicsQuality
{
    public static readonly string[] SmoothingNames = { "Aus", "2×", "4×" };

    /// <summary>Side of the shadow map set last (tests).</summary>
    public static int ShadowMapNow { get; private set; }

    /// <summary>Sets the main picture from the options (GameSettings.Apply); nothing without a display.</summary>
    public static void ApplyPicture(GameSettings s)
    {
        if (DisplayServer.GetName() == "headless" || (Engine.GetMainLoop() as SceneTree)?.Root is not { } root) return;
        float scale = Math.Clamp(s.RenderScale, 50, 100) / 100f;
        // FSR draws edges sharper than plain stretching; at full resolution it is off.
        var mode = scale < 1f ? Viewport.Scaling3DModeEnum.Fsr : Viewport.Scaling3DModeEnum.Bilinear;
        if (root.Scaling3DMode != mode) root.Scaling3DMode = mode;
        if (!Mathf.IsEqualApprox(root.Scaling3DScale, scale)) root.Scaling3DScale = scale;
        var msaa = s.Smoothing switch { 0 => Viewport.Msaa.Disabled, 1 => Viewport.Msaa.Msaa2X, _ => Viewport.Msaa.Msaa4X };
        if (root.Msaa3D != msaa) root.Msaa3D = msaa;
        int size = Current.ShadowMap;
        if (size == ShadowMapNow) return;
        ShadowMapNow = size;
        RenderingServer.DirectionalShadowAtlasSetSize(size, true);
    }
}
