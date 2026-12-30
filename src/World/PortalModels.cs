using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.37 3D model of the portal (PortalRules.Portal). 0.40: 6×3 cells, about 5.5 m high, with a round arch the hero walks
// through (opening 4 m wide, 4.5 m high; the two outer cells are the pillars, PortalGateRules.SolidParts): deep plinths,
// pillars with capitals, an arch of wedge stones with a keystone, crystals on the plinths, a low slab as the floor, rune
// stones on both faces (one MultiMesh) and the swirling gate (GlowName, unshaded, masked to the arch by its shader).
// Neighbouring wedge stones differ in depth and everything attached stands proud, so no two faces share a plane
// (ZFightScan in the tour step "portalgate").
// Same conventions as BuildingModels: origin at the footprint centre on the ground, front −Z. Hooked into
// BuildingModels.Create. The warm-up, beams and arrival: PortalFx.cs. Flash: a short burst of light when a unit steps
// through (MainPortals.cs).
public static class PortalModels
{
    /// <summary>Half width of the opening, height where the arch begins, middle radius of the arch stones, floor slab.</summary>
    public const float HalfOpening = 2.0f, Spring = 2.5f, ArchRadius = 2.4f, Slab = PortalGateRules.SlabHeight;
    /// <summary>Highest point of the opening.</summary>
    public const float OpeningTop = Spring + HalfOpening;

    static StandardMaterial3D _stone, _stoneLight, _stoneDark, _rune, _flash;
    static ShaderMaterial _gate;
    static MultiMesh _runes;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough };

    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.55f, 0.54f, 0.54f));
    static StandardMaterial3D StoneLight => Mat(ref _stoneLight, new Color(0.64f, 0.62f, 0.59f));
    static StandardMaterial3D StoneDark => Mat(ref _stoneDark, new Color(0.37f, 0.37f, 0.40f));
    static StandardMaterial3D Rune => _rune ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(0.40f, 0.62f, 1.0f), EmissionEnabled = true, Emission = new Color(0.32f, 0.5f, 1.0f), EmissionEnergyMultiplier = 1.3f,
    };
    static StandardMaterial3D FlashMat => _flash ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(0.65f, 0.72f, 1.0f, 0.7f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };

    /// <summary>Swirling energy in the arch; "power" (per instance) 0 = quiet portal, 1 = about to depart.</summary>
    const string GateCode = @"shader_type spatial;
render_mode unshaded, cull_disabled, depth_draw_never, shadows_disabled;
instance uniform float power = 0.0;
instance uniform float fade = 1.0;
uniform vec2 size = vec2(4.0, 4.5);
uniform float spring = 2.5;
varying vec2 at;
void vertex() { at = vec2(VERTEX.x, VERTEX.y + size.y * 0.5); }
void fragment() {
    float half_w = size.x * 0.5;
    float edge = at.y < spring ? half_w - abs(at.x) : half_w - length(vec2(at.x, at.y - spring));
    if (edge < 0.0) discard;
    vec2 p = (at - vec2(0.0, size.y * 0.47)) / half_w;
    float r = length(p);
    float a = atan(p.y, p.x);
    float t = TIME * 0.8;
    float arms = sin(a * 3.0 + r * 5.5 - t * 2.2) * 0.5 + 0.5;
    float fine = sin(a * 7.0 - r * 11.0 + t * 3.1) * sin(r * 8.0 - t * 2.0 + sin(a * 2.0 + t)) * 0.5 + 0.5;
    float swirl = mix(arms, fine, 0.4);
    float rim = exp(-edge * (4.5 - power * 2.0));
    float core = exp(-r * (3.4 - power * 2.0)) * power;
    vec3 deep = vec3(0.020, 0.010, 0.16);
    vec3 blue = vec3(0.085, 0.13, 0.80);
    vec3 pale = vec3(0.42, 0.52, 1.00);
    vec3 c = mix(deep, blue, swirl * 0.75 + rim * 0.5);
    c = mix(c, pale, clamp(core * 0.8 + rim * 0.35 * (0.4 + power) + pow(swirl, 4.0) * 0.35 * (0.3 + power), 0.0, 1.0));
    ALBEDO = c * (0.85 + power * 0.55);
    ALPHA = clamp(0.46 + swirl * 0.18 + rim * 0.30 + power * 0.22 + core * 0.25, 0.0, 0.92) * fade;
}";

    public static ShaderMaterial Gate
    {
        get
        {
            if (_gate != null) return _gate;
            _gate = new ShaderMaterial { Shader = new Shader { Code = GateCode } };
            _gate.SetShaderParameter("size", new Vector2(HalfOpening * 2f, OpeningTop));
            _gate.SetShaderParameter("spring", Spring);
            return _gate;
        }
    }

    /// <summary>Name of the glowing gate mesh (tests look for it).</summary>
    public const string GlowName = "PortalGlow";

    /// <summary>The rune stones in the portal's frame: middle, turn around Z, order 0..1 in which they light up (feet to keystone), front or back face.</summary>
    public static readonly IReadOnlyList<(Vector3 At, float Turn, float Order, bool Front)> RuneSpots = MakeRunes();

    internal const int Wedges = 11;

    internal static float WedgeDepth(int i) => i == Wedges / 2 ? 1.34f : i % 2 == 0 ? 1.06f : 1.16f;

    static List<(Vector3, float, float, bool)> MakeRunes()
    {
        var list = new List<(Vector3, float, float, bool)>();
        foreach (bool front in new[] { true, false })
        {
            float s = front ? -1f : 1f;
            foreach (float x in new[] { -2.5f, 2.5f })
            {
                list.Add((new Vector3(x, 1.12f, s * 0.57f), 0f, 0f, front));
                list.Add((new Vector3(x, 1.82f, s * 0.57f), 0f, 0.18f, front));
            }
            for (int i = 1; i < Wedges; i += 2)
            {
                float a = Mathf.Pi * (i + 0.5f) / Wedges;
                list.Add((new Vector3(Mathf.Cos(a) * ArchRadius, Spring + Mathf.Sin(a) * ArchRadius, s * WedgeDepth(i) * 0.5f), a - Mathf.Pi * 0.5f, 0.3f + 0.7f * Mathf.Sin(a), front));
            }
        }
        return list;
    }

    /// <summary>Model of the portal, or null for other ids.</summary>
    public static Node3D Create(string id, BuildingDef def) => id is PortalRules.Portal or "portal" ? Portal() : null;

    static MeshInstance3D Add(Node3D parent, Mesh mesh, Material mat, Vector3 pos, Vector3? rotDeg = null)
    {
        var mi = new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Position = pos };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        parent.AddChild(mi);
        return mi;
    }

    static MeshInstance3D Box(Node3D parent, float w, float h, float d, Material mat, float x, float y, float z, float turn = 0f) =>
        Add(parent, new BoxMesh { Size = new Vector3(w, h, d) }, mat, new Vector3(x, y, z), turn == 0f ? null : new Vector3(0, 0, turn));

    static Node3D Portal()
    {
        var root = new Node3D();
        // Floor: the slab of the passage (low enough to walk onto) with a darker threshold strip under the gate.
        Box(root, 4.16f, Slab, 2.72f, Stone, 0f, Slab * 0.5f, 0f);
        Box(root, 3.98f, 0.05f, 0.62f, StoneDark, 0f, Slab - 0.005f, 0f);
        foreach (float s in new[] { -1f, 1f })
        {
            // Plinth over the whole depth of the solid cells, pillar, capital.
            // 0.42: 0.49 m, not 0.46: the level-3 corner blocks of UpgradeDecor end at 0.46 m (z-fighting since portals upgrade).
            Box(root, 0.94f, 0.49f, 2.86f, StoneDark, s * 2.51f, 0.245f, 0f);
            Box(root, 0.86f, 0.20f, 1.72f, Stone, s * 2.5f, 0.55f, 0f);
            Box(root, 0.76f, 1.80f, 1.14f, StoneLight, s * 2.5f, 1.52f, 0f);
            Box(root, 0.92f, 0.20f, 1.32f, StoneDark, s * 2.5f, 2.46f, 0f);
            // Crystals on the front and back ends of the plinth.
            foreach (var (dx, dz, h, tilt) in new[] { (0.06f, -1.12f, 0.72f, 7f), (-0.16f, -1.2f, 0.42f, -14f), (0.1f, 1.16f, 0.6f, 9f) })
            {
                var crystal = Add(root, new CylinderMesh { TopRadius = 0.0f, BottomRadius = 0.13f, Height = h, RadialSegments = 5, Rings = 1 }, Rune,
                    new Vector3(s * (2.5f + dx), 0.44f + h * 0.48f, dz), new Vector3(0, s * 20f, -s * tilt));
                crystal.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            }
        }
        // The arch: wedge stones, neighbours with different depth and tone, a bigger keystone.
        for (int i = 0; i < Wedges; i++)
        {
            float a = Mathf.Pi * (i + 0.5f) / Wedges;
            bool key = i == Wedges / 2;
            float radius = key ? ArchRadius + 0.1f : ArchRadius;
            Box(root, key ? 0.74f : 0.72f, key ? 1.02f : 0.78f, WedgeDepth(i), key ? StoneDark : i % 2 == 0 ? Stone : StoneLight,
                Mathf.Cos(a) * radius, Spring + Mathf.Sin(a) * radius, 0f, Mathf.RadToDeg(a) - 90f);
        }
        AddGate(root);
        return root;
    }

    /// <summary>What every level of the portal shares (Rise/Portal.cs): the runes, the glowing gate and its light.</summary>
    internal static void AddGate(Node3D root)
    {
        // Rune stones on both faces (one draw call; PortalFx lights them one after the other).
        _runes ??= RuneMesh();
        root.AddChild(new MultiMeshInstance3D { Name = "PortalRunes", Multimesh = _runes, MaterialOverride = Rune, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        // The gate: swirling energy between the pillars (both sides visible, masked to the arch).
        var glow = Add(root, new QuadMesh { Size = new Vector2(HalfOpening * 2f, OpeningTop) }, Gate, new Vector3(0, OpeningTop * 0.5f, 0));
        glow.Name = GlowName;
        glow.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        root.AddChild(new OmniLight3D { LightColor = new Color(0.45f, 0.55f, 1.0f), LightEnergy = 0.7f, OmniRange = 6f, Position = new Vector3(0, 2.1f, 0), ShadowEnabled = false });
    }

    static MultiMesh RuneMesh()
    {
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = new BoxMesh { Size = new Vector3(0.15f, 0.36f, 0.07f) }, InstanceCount = RuneSpots.Count,
        };
        for (int i = 0; i < RuneSpots.Count; i++) mm.SetInstanceTransform(i, new Transform3D(new Basis(Vector3.Back, RuneSpots[i].Turn), RuneSpots[i].At));
        return mm;
    }

    /// <summary>A short flash of light at a portal (a unit stepped through): a growing, fading glow and a light, freed after ~0.8 s.</summary>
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
