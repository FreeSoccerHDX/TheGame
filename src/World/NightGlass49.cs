using Godot;

namespace Gnomeworks.World;

/// <summary>
/// 0.49: glass that glows at night. Window and lamp glass of the building models is marked by the resource name of its
/// material; <see cref="StaticBatch"/> writes the mark into the vertex alpha of the baked mesh and gives that surface a
/// material of <see cref="Baked"/> (shaders/window_light.gdshader). So windows cost no draw call of their own, and one
/// parameter set by the day/night cycle lights them all. Unbaked glass (placement preview) stays plain.
/// </summary>
public static class NightGlass
{
    public const string WindowMark = "window49", LampMark = "lamp49";
    static readonly StringName NightParam = "night", LitParam = "lit";

    static readonly object Gate = new();
    static ShaderMaterial _glass, _looks;
    static Shader _shader;

    /// <summary>0..1: how far the lights are on (set by <see cref="SetNight"/>).</summary>
    public static float Night { get; private set; }

    /// <summary>Vertex alpha of a part: 1 = no glass.</summary>
    public static float Mark(Material material, Vector3 at)
    {
        string name = material?.ResourceName;
        if (name == LampMark) return 0.62f;
        if (name != WindowMark) return 1f;
        float n = Mathf.Sin(at.X * 12.9898f + at.Y * 78.233f + at.Z * 37.719f) * 43758.547f; // every window its own brightness
        return 0.1f + 0.35f * (n - Mathf.Floor(n));
    }

    /// <summary>The material of baked meshes with glass, or of those without whose parts shine differently (the shine is in the corners: StaticBatch).</summary>
    public static ShaderMaterial Baked(bool glass)
    {
        lock (Gate) // models are prepared on a worker thread too
        {
            if (!glass) return _looks ??= new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/baked_looks.gdshader") };
            if (_glass != null) return _glass;
            _shader ??= GD.Load<Shader>("res://shaders/window_light.gdshader");
            _glass = new ShaderMaterial { Shader = _shader };
            _glass.SetShaderParameter(NightParam, Night);
            return _glass;
        }
    }

    /// <summary>Lights on or off (0..1), from the day/night cycle.</summary>
    public static void SetNight(float night)
    {
        if (Mathf.Abs(night - Night) < 0.002f && !(night is 0f or 1f && Night != night)) return;
        Night = night;
        _glass?.SetShaderParameter(NightParam, night);
    }

    /// <summary>Windows of one building: 1 = lit at night, 0 = dark (nobody at home).</summary>
    public static void SetLit(Node node, float lit)
    {
        if (node is MeshInstance3D { Mesh: ArrayMesh mesh } mi && HasGlass(mesh)) mi.SetInstanceShaderParameter(LitParam, lit);
        foreach (var c in node.GetChildren()) SetLit(c, lit);
    }

    /// <summary>The material is one of <see cref="Baked"/>.</summary>
    public static bool Is(Material m) => m != null && (ReferenceEquals(m, _glass) || ReferenceEquals(m, _looks));

    /// <summary>A baked mesh with glowing glass.</summary>
    public static bool HasGlass(Mesh mesh)
    {
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
            if (mesh.SurfaceGetMaterial(s) is ShaderMaterial m && m.Shader == _shader && _shader != null) return true;
        return false;
    }
}
