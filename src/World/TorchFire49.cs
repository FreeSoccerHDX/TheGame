using System;
using Godot;

namespace Gnomeworks.World;

/// <summary>
/// 0.49: a burning torch for the caves and their mouths: a wrapped, charred head in an iron ring, a flame of its own shader
/// (shaders/torch_flame.gdshader: tongues and sparks on one quad, no particles) and a warm light that flickers. The
/// flicker is worked out from the time (<see cref="Flicker"/>), so no tween runs for torches nobody sees.
/// </summary>
public static class TorchFire
{
    public const float LightEnergy = 2.2f;
    static StandardMaterial3D _wood, _cloth, _iron, _ember;
    static ShaderMaterial _flame;
    static QuadMesh _quad;

    static StandardMaterial3D Plain(ref StandardMaterial3D slot, Color c, float rough = 0.9f, float metal = 0f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough, Metallic = metal };

    /// <summary>The torch with its foot at <paramref name="pos"/>; its light reaches <paramref name="range"/> m.</summary>
    /// <param name="glow">Colour of the light (themed caves); a bluish one burns with a blue flame.</param>
    public static Node3D Create(Vector3 pos, float range, (float R, float G, float B)? glow = null)
    {
        var (r, g, b) = glow ?? (1f, 0.66f, 0.32f);
        bool cold = b > r;
        var t = new Node3D { Position = pos };
        var wood = Plain(ref _wood, new Color(0.36f, 0.24f, 0.14f));
        var cloth = Plain(ref _cloth, new Color(0.16f, 0.11f, 0.08f), 1f);
        var iron = Plain(ref _iron, new Color(0.24f, 0.24f, 0.27f), 0.5f, 0.6f);
        void Part(Mesh mesh, Material mat, float y) => t.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Position = new Vector3(0f, y, 0f) });
        Part(new CylinderMesh { TopRadius = 0.045f, BottomRadius = 0.035f, Height = 1.42f, RadialSegments = 7, Rings = 1 }, wood, 0.71f);
        Part(new CylinderMesh { TopRadius = 0.085f, BottomRadius = 0.05f, Height = 0.2f, RadialSegments = 8, Rings = 1 }, cloth, 1.46f);
        Part(new CylinderMesh { TopRadius = 0.074f, BottomRadius = 0.07f, Height = 0.035f, RadialSegments = 8, Rings = 1 }, iron, 1.42f);
        Part(new CylinderMesh { TopRadius = 0.06f, BottomRadius = 0.056f, Height = 0.03f, RadialSegments = 8, Rings = 1 }, iron, 1.345f);
        _ember ??= new StandardMaterial3D { AlbedoColor = new Color(0.9f, 0.3f, 0.08f), EmissionEnabled = true, Emission = new Color(1f, 0.38f, 0.08f), EmissionEnergyMultiplier = 2.2f };
        Part(new SphereMesh { Radius = 0.078f, Height = 0.075f, RadialSegments = 8, Rings = 3 }, cold ? ColdEmber : _ember, 1.56f);
        _flame ??= new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/torch_flame.gdshader") };
        _quad ??= new QuadMesh { Size = new Vector2(0.46f, 0.74f), CenterOffset = new Vector3(0f, 0.37f, 0f) };
        var flame = new MeshInstance3D
        {
            Name = "Flame", Mesh = _quad, MaterialOverride = _flame, Position = new Vector3(0f, 1.53f, 0f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(new Vector3(-0.5f, -0.3f, -0.5f), new Vector3(1f, 1.4f, 1f)),
        };
        if (cold) flame.SetInstanceShaderParameter("cold", 1f);
        t.AddChild(flame);
        t.AddChild(new OmniLight3D
        {
            Name = "FireLight", LightColor = new Color(r, g, b), LightEnergy = LightEnergy, OmniRange = range, OmniAttenuation = 1.2f, Position = new Vector3(0f, 1.9f, 0f),
            ShadowEnabled = false,
        });
        return t;
    }

    static StandardMaterial3D _coldEmber;
    static StandardMaterial3D ColdEmber => _coldEmber ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(0.2f, 0.55f, 0.9f), EmissionEnabled = true, Emission = new Color(0.15f, 0.5f, 1f), EmissionEnergyMultiplier = 1.5f,
    };

    /// <summary>Lets the light of a torch flicker: gentle waves of energy, a little up and down.</summary>
    public static void Flicker(Node3D torch, double time)
    {
        if (torch.GetNodeOrNull<OmniLight3D>("FireLight") is not { } light) return;
        double s = torch.GetInstanceId() % 977, t = time + s;
        double w = Math.Sin(t * 7.3) * 0.45 + Math.Sin(t * 11.9 + s) * 0.35 + Math.Sin(t * 2.7) * 0.4;
        light.LightEnergy = LightEnergy * (1f + 0.11f * (float)w);
        light.Position = new Vector3(0.02f * (float)Math.Sin(t * 5.1), 1.9f + 0.03f * (float)w, 0.02f * (float)Math.Sin(t * 6.3 + 1));
    }
}
