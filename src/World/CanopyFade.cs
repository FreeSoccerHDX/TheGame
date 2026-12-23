using System;
using Godot;

namespace Gnomeworks.World;

/// <summary>
/// Makes tree crowns transparent where they would hide the player character from the
/// top-down camera (only when zoomed in). Trunks, stumps and rocks stay solid; shadows stay.
/// </summary>
/// <remarks>
/// The crown material (shaders/canopy_crown.gdshader, built by <see cref="Decorations"/>) reads
/// global shader parameters set here once per frame: strength, the character's centre, the main
/// camera position and the shape of the cut. Crown fragments closer to the camera than the
/// character and inside a soft circle around it (metres at the character's depth) are dithered
/// away; any other view (shadow maps) sees the full crown. No per-instance work, so it covers
/// every tile MultiMesh and every effect proxy at once.
/// </remarks>
public static class CanopyFade
{
    /// <summary>Full effect at or below this camera distance (m).</summary>
    public const float FullDistance = 25f;
    /// <summary>No effect at or beyond this camera distance (m).</summary>
    public const float OffDistance = 60f;
    /// <summary>
    /// Cut circle around the character, metres at its depth: fully clear inside the inner radius,
    /// dithered out to the outer one. A bit tighter at the closest zoom, where the circle would
    /// otherwise fill most of the screen.
    /// </summary>
    const float OuterRadius = 3.8f, OuterRadiusNear = 3.2f, SoftEdge = 1.6f;
    /// <summary>Camera distances (m) between which the radius grows from the near to the normal value.</summary>
    const float NearDistance = 10f, NormalDistance = 25f;
    /// <summary>Crown fragments up to this far behind the character's centre are still cut fully, none beyond the second value.</summary>
    const float DepthFull = 0.3f, DepthNone = 1.3f;
    /// <summary>Height of the cut centre above the character's feet.</summary>
    const float CentreHeight = 0.9f;
    /// <summary>Time (s) the strength needs from 0 to 1 when the option or the zoom changes it.</summary>
    const float RampTime = 0.3f;

    static readonly StringName StrengthParam = "canopy_strength";
    static readonly StringName FocusParam = "canopy_focus";
    static readonly StringName CameraParam = "canopy_camera";
    static readonly StringName ShapeParam = "canopy_shape";
    static readonly StringName GhostParam = "canopy_ghost";

    static bool _registered;
    static Camera3D _camera;
    static Vector3 _focus;
    static float _target, _strength, _radius = OuterRadius, _sentRadius = -1f;
    static ulong _lastTicks;

    /// <summary>
    /// 0.49: the building being placed (render position of its middle, w = radius; 0 = none): crowns between it and the camera
    /// give way like those over the character, at every zoom, so the ghost is seen in a wood.
    /// </summary>
    public static Vector4 Ghost { get; set; }
    static Vector4 _sentGhost;

    /// <summary>Option "Baumkronen ausblenden" (default on).</summary>
    public static bool Enabled { get; set; } = true;

    /// <summary>
    /// Called by the WorldView every frame. <paramref name="focus"/> is the render position of
    /// the player character (or the camera focus without one), <paramref name="distance"/> the
    /// camera distance in metres (8–250).
    /// </summary>
    public static void Update(Camera3D camera, Vector3 focus, float distance)
    {
        EnsureGlobals();
        _camera = camera;
        _focus = focus;
        _target = Enabled && camera != null ? ZoomStrength(distance) : 0f;
        _radius = Mathf.Lerp(OuterRadiusNear, OuterRadius, Smooth(NearDistance, NormalDistance, distance));
    }

    /// <summary>Strength for a camera distance: 1 up to <see cref="FullDistance"/>, 0 from <see cref="OffDistance"/>.</summary>
    static float ZoomStrength(float distance) => 1f - Smooth(FullDistance, OffDistance, distance);

    static float Smooth(float from, float to, float x)
    {
        float t = Mathf.Clamp((x - from) / (to - from), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>
    /// Registers the global shader parameters (once per process). Must run before the crown
    /// shader is loaded: a shader using an unknown global uniform does not compile.
    /// </summary>
    internal static void EnsureGlobals()
    {
        if (_registered) return;
        _registered = true;
        SeasonLook.EnsureGlobals(); // 0.19: the crown shader reads the season's tint and snow
        Add(StrengthParam, RenderingServer.GlobalShaderParameterType.Float, 0f);
        Add(FocusParam, RenderingServer.GlobalShaderParameterType.Vec3, Vector3.Zero);
        Add(CameraParam, RenderingServer.GlobalShaderParameterType.Vec3, Vector3.Zero);
        Add(ShapeParam, RenderingServer.GlobalShaderParameterType.Vec4, Shape(OuterRadius));
        Add(GhostParam, RenderingServer.GlobalShaderParameterType.Vec4, Vector4.Zero);
        // The camera and the character move after the WorldView's _Process (child order), so
        // the parameters are taken right before drawing, when every transform of the frame is final.
        RenderingServer.FramePreDraw += OnFramePreDraw;
        _lastTicks = Time.GetTicksUsec();
    }

    static void Add(StringName name, RenderingServer.GlobalShaderParameterType type, Variant value)
    {
        // Declared in the project settings (shader_globals) already: adding again would fail.
        if (ProjectSettings.HasSetting("shader_globals/" + name)) return;
        RenderingServer.GlobalShaderParameterAdd(name, type, value);
    }

    static Vector4 Shape(float outer) => new(outer - SoftEdge, outer, DepthFull, DepthNone);

    static void OnFramePreDraw()
    {
        ulong now = Time.GetTicksUsec();
        float dt = Math.Clamp((now - _lastTicks) / 1e6f, 0f, 0.1f);
        _lastTicks = now;

        bool live = _camera != null && GodotObject.IsInstanceValid(_camera) && _camera.IsInsideTree();
        float target = live ? _target : 0f;
        float before = _strength;
        // Linear ramp: reaches 0 exactly, so no stray dither dots linger after switching off.
        _strength = Mathf.MoveToward(_strength, target, dt / RampTime);
        if (_strength != before || _strength > 0f) RenderingServer.GlobalShaderParameterSet(StrengthParam, _strength);
        // Render coordinates are local to the WorldView, the camera's grandparent (WorldView → CameraRig → Camera).
        var space = live ? _camera.GetParentNode3D()?.GetParentNode3D() : null;
        var ghost = live ? Ghost : Vector4.Zero;
        if (ghost.W > 0f && space != null)
        {
            var g = space.GlobalTransform * new Vector3(ghost.X, ghost.Y, ghost.Z);
            ghost = new Vector4(g.X, g.Y, g.Z, ghost.W);
        }
        if (ghost != _sentGhost)
        {
            _sentGhost = ghost;
            RenderingServer.GlobalShaderParameterSet(GhostParam, ghost);
        }
        if ((_strength <= 0f && ghost.W <= 0f) || !live) return;
        RenderingServer.GlobalShaderParameterSet(CameraParam, _camera.GlobalPosition);
        if (_strength <= 0f) return;

        if (Mathf.Abs(_radius - _sentRadius) > 0.005f)
        {
            _sentRadius = _radius;
            RenderingServer.GlobalShaderParameterSet(ShapeParam, Shape(_radius));
        }

        var centre = _focus + new Vector3(0f, CentreHeight, 0f);
        if (space != null) centre = space.GlobalTransform * centre;
        RenderingServer.GlobalShaderParameterSet(FocusParam, centre);
    }
}
