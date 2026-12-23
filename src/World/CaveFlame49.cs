using System.Collections.Generic;
using Godot;

namespace Gnomeworks.World;

// 0.49 (exploring 12): the torches of the caves and mouths burn: a drop-shaped flame that sways (shaders/torch_flame.gdshader)
// instead of a still ball, and the light of the torches in the cave flickers a little.
public partial class CaveView
{
    static ShaderMaterial _flameShader;
    static ArrayMesh _flameMesh;
    readonly List<(OmniLight3D Light, float Phase)> _torchLights = new();
    double _flameTime;

    static ShaderMaterial Flame() => _flameShader ??= new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/torch_flame.gdshader") };

    /// <summary>A drop of fire standing on the origin, 0.42 m high; UV.y runs from the wick to the tip.</summary>
    static ArrayMesh FlameMesh()
    {
        if (_flameMesh != null) return _flameMesh;
        const int rings = 9, seg = 10;
        const float height = 0.42f, radius = 0.105f;
        var st = new SurfaceTool();
        st.Begin(Godot.Mesh.PrimitiveType.Triangles);
        for (int r = 0; r <= rings; r++)
        {
            float v = r / (float)rings;
            float w = radius * Mathf.Pow(Mathf.Sin(Mathf.Pi * Mathf.Pow(v, 0.55f)), 0.9f); // fat below the middle, a fine tip
            for (int s = 0; s <= seg; s++)
            {
                float a = Mathf.Tau * s / seg;
                st.SetUV(new Vector2(s / (float)seg, v));
                st.AddVertex(new Vector3(Mathf.Cos(a) * w, v * height, Mathf.Sin(a) * w));
            }
        }
        for (int r = 0; r < rings; r++)
        for (int s = 0; s < seg; s++)
        {
            int a = r * (seg + 1) + s, b = a + seg + 1;
            foreach (int i in new[] { a, b, a + 1, a + 1, b, b + 1 }) st.AddIndex(i);
        }
        st.GenerateNormals();
        return _flameMesh = st.Commit();
    }

    /// <summary>The torches flicker: every light a little differently, never dark.</summary>
    void FlickerTorches(double delta)
    {
        if (_torchLights.Count == 0) return;
        _flameTime += delta;
        float t = (float)(_flameTime % 1000);
        foreach (var (light, phase) in _torchLights)
            if (IsInstanceValid(light)) light.LightEnergy = TorchEnergy * (1f + 0.07f * Mathf.Sin(t * 9.1f + phase) + 0.05f * Mathf.Sin(t * 15.7f + phase * 2.1f));
    }

    const float TorchEnergy = 2.2f;
}
