using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 0.37 3D model of the portal (PortalRules.Portal, 3×3, about 3.8 m): a round stone platform with steps, two stone pillars
// and a lintel with a keystone, rune stones on the pillars and a glowing blue-violet gate between them (unshaded, so it
// shines at night). Same conventions as BuildingModels: origin at the footprint centre on the ground, front towards −Z.
// Hooked into BuildingModels.Create. Flash: a short burst of light when someone travels (Flash, MainPortals.cs).
public static class PortalModels
{
    static StandardMaterial3D _stone, _stoneDark, _rune, _glow, _flash;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough };

    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.60f, 0.58f, 0.55f));
    static StandardMaterial3D StoneDark => Mat(ref _stoneDark, new Color(0.40f, 0.39f, 0.38f));
    static StandardMaterial3D Rune => _rune ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(0.45f, 0.75f, 1.0f), EmissionEnabled = true, Emission = new Color(0.35f, 0.6f, 1.0f), EmissionEnergyMultiplier = 1.6f,
    };
    static StandardMaterial3D Glow => _glow ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(0.45f, 0.55f, 1.0f, 0.62f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };
    static StandardMaterial3D FlashMat => _flash ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(0.75f, 0.85f, 1.0f, 0.85f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };

    /// <summary>Name of the glowing gate mesh (it pulses; tests look for it).</summary>
    public const string GlowName = "PortalGlow";

    /// <summary>Model of the portal, or null for other ids.</summary>
    public static Node3D Create(string id, BuildingDef def) => id is PortalRules.Portal or "portal" ? Portal() : null;

    static MeshInstance3D Add(Node3D parent, Mesh mesh, Material mat, Vector3 pos, Vector3? rotDeg = null)
    {
        var mi = new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Position = pos };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        parent.AddChild(mi);
        return mi;
    }

    static Node3D Portal()
    {
        var root = new Node3D();
        // Platform: two round steps.
        Add(root, new CylinderMesh { TopRadius = 1.45f, BottomRadius = 1.5f, Height = 0.22f, RadialSegments = 12, Rings = 1 }, StoneDark, new Vector3(0, 0.11f, 0));
        Add(root, new CylinderMesh { TopRadius = 1.15f, BottomRadius = 1.2f, Height = 0.16f, RadialSegments = 12, Rings = 1 }, Stone, new Vector3(0, 0.3f, 0));
        // Pillars (along X) with rune stones facing both sides.
        foreach (float x in new[] { -0.95f, 0.95f })
        {
            Add(root, new BoxMesh { Size = new Vector3(0.42f, 3.0f, 0.5f) }, Stone, new Vector3(x, 1.88f, 0));
            Add(root, new BoxMesh { Size = new Vector3(0.55f, 0.22f, 0.62f) }, StoneDark, new Vector3(x, 0.49f, 0));
            Add(root, new BoxMesh { Size = new Vector3(0.12f, 0.36f, 0.04f) }, Rune, new Vector3(x, 2.0f, -0.27f));
            Add(root, new BoxMesh { Size = new Vector3(0.12f, 0.36f, 0.04f) }, Rune, new Vector3(x, 2.0f, 0.27f));
        }
        // Lintel and keystone.
        Add(root, new BoxMesh { Size = new Vector3(2.6f, 0.36f, 0.6f) }, Stone, new Vector3(0, 3.52f, 0));
        Add(root, new BoxMesh { Size = new Vector3(0.42f, 0.46f, 0.66f) }, StoneDark, new Vector3(0, 3.6f, 0));
        Add(root, new BoxMesh { Size = new Vector3(0.18f, 0.18f, 0.04f) }, Rune, new Vector3(0, 3.6f, -0.34f));
        // The gate: a glowing plane between the pillars (both sides visible).
        var glow = Add(root, new QuadMesh { Size = new Vector2(1.48f, 2.95f) }, Glow, new Vector3(0, 1.86f, 0));
        glow.Name = GlowName;
        glow.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        var light = new OmniLight3D { LightColor = new Color(0.5f, 0.6f, 1.0f), LightEnergy = 0.8f, OmniRange = 5f, Position = new Vector3(0, 1.9f, 0), ShadowEnabled = false };
        root.AddChild(light);
        return root;
    }

    /// <summary>A short flash of light at a portal (someone went through): a growing, fading glow and a light, freed after ~0.8 s.</summary>
    public static void Flash(Node3D parent, Vector3 at)
    {
        if (parent == null || !GodotObject.IsInstanceValid(parent)) return;
        var node = new Node3D { Name = "PortalFlash", Position = at };
        parent.AddChild(node);
        var ball = Add(node, new SphereMesh { Radius = 0.9f, Height = 2.6f, RadialSegments = 12, Rings = 6 }, FlashMat, new Vector3(0, 1.8f, 0));
        ball.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        var light = new OmniLight3D { LightColor = new Color(0.6f, 0.75f, 1.0f), LightEnergy = 3f, OmniRange = 9f, Position = new Vector3(0, 1.8f, 0) };
        node.AddChild(light);
        var tween = node.CreateTween();
        tween.SetParallel();
        tween.TweenProperty(ball, "scale", new Vector3(1.6f, 1.3f, 1.6f), 0.7f);
        tween.TweenProperty(light, "light_energy", 0f, 0.8f);
        tween.TweenProperty(ball, "transparency", 1f, 0.75f);
        tween.Chain().TweenCallback(Callable.From(node.QueueFree));
    }
}
