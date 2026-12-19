using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// Procedural low-poly 3D models of buildings (roadmap stages 21–22), built from a few primitive
/// meshes with flat colours like the item piles and decorations. Conventions for every model:
/// origin at the centre of the footprint on the ground (y = 0), rotation 0, the front (chest
/// lock, workbench working side) faces −Z (north); +X is the long side of the 2×1 workbench.
/// The view (BuildingView) rotates the model by quarter turns and places it.
/// </summary>
public static class BuildingModels
{
    /// <summary>
    /// Builds the model of a building type (by def.Model, else def.Id). Unknown id: null (the view
    /// then uses a plain box).
    /// </summary>
    public static Node3D Create(BuildingDef def, int tier = 0)
    {
        if (def == null) return null;
        if (Gnomeworks.Core.ModAssets.BuildingModel(def) is { } packModel) return packModel; // stage 45: a mod's glb/gltf
        string id = string.IsNullOrEmpty(def.Model) ? def.Id : def.Model;
        Node3D model = id switch
        {
            "building.chest" or "chest" => Chest(),
            "building.workbench" or "workbench" => Workbench(),
            "building.campfire" or "campfire" => Campfire(def.LightRadius > 0 ? def.LightRadius : 6f),
            _ => MachineModels.Create(id, def) ?? PowerModels.Create(id, def) ?? LevelModels.Create(id, def), // machines (23), energy (24), platform and stairs (11)
        };
        model ??= VillageModels.Create(id, def, tier); // town centre, storehouse, house (0.11)
        model ??= FoodModels.Create(id, def); // field, mill, huts, forester (0.12)
        model ??= WoodcutterModels.Create(id, def); // Holzfällerhütte (0.36)
        model ??= DrillModels.Create(id, def, tier); // Bohrturm (0.46)
        model ??= WonderModels.Create(id, def, tier); // Weltenuhr (0.46)
        model ??= MineModels.Create(id, def); // mine (0.13)
        model ??= WellModels.Create(id, def); // well (0.13)
        model ??= HerdModels.Create(id, def); // pasture, chicken coop (0.14)
        model ??= DefenseModels.Create(id, def); // palisade, gate, watchtower (0.14)
        model ??= ResearchModels.Create(id, def); // barracks, laboratory (0.15)
        model ??= ToolmakerModels.Create(id, def); // Werkzeugmacher (0.15)
        model ??= SawmillModels.Create(id, def); // sawmill (0.15)
        model ??= SteamModels.Create(id, def); // steam engine (0.16)
        model ??= PowerPlantModels.Create(id, def); // Kraftwerk (0.46)
        model ??= DronePortModels46.Create(id, def); // Drohnenhafen (0.46)
        model ??= MilitaryModels.Create(id, def); // Schießstand (0.30)
        model ??= StableModels.Create(id, def); // Stall (0.33)
        model ??= WaypointModels.Create(id, def); // waypoint marker (0.32)
        model ??= DecoModels.Create(id, def); // decoration, build menu "Deko" (0.34)
        model ??= WeaponModels.Create(id, def); // Waffenwerkbank, Waffenschmiede (0.34)
        model ??= WarAcademyModels.Create(id, def); // Kriegsakademie (0.37)
        model ??= PortalModels.Create(id, def); // Portal (0.37)
        model ??= SmeltModels.Create(id, def); // Schmelze, Köhlerei (0.39)
        model ??= CraftModels45.Create(id, def); // Ziegelei, Weberei (0.45)
        model ??= IndustryModels46.Create(id, def); // Mechanikwerkstatt, Hochofen, Fabrik (0.46)
        model ??= HarbourModels.Create(id, def); // Hafen, Steg (0.40)
        if (model != null) model.Name = "Model";
        if (model != null)
        {
            model.Name = "Model";
            // Models drawn for a smaller footprint are scaled uniformly to the real one (ModelSizes.cs).
            model.SetMeta(SizeMeta, id);
            FitToFootprint(model, def);
        }
        Gnomeworks.Core.ModAssets.ApplyBuildingTexture(def, model); // stage 45: a mod's texture over the model
        return model;
    }

    /// <summary>0.37: meta on a procedural model: its model id (for <see cref="FitToFootprint"/>; mod models have none).</summary>
    public const string SizeMeta = "sizeModel";

    /// <summary>0.37: scales a procedural model (made by <see cref="Create"/>) to the footprint of <paramref name="def"/> (ModelSizes.ModelScale).</summary>
    public static void FitToFootprint(Node3D model, BuildingDef def)
    {
        if (model == null || def == null || !model.HasMeta(SizeMeta)) return;
        float s = ModelSizes.ModelScale(def, (string)model.GetMeta(SizeMeta));
        model.Scale = new Vector3(s, s, s);
    }

    // ---------------------------------------------------------------- materials

    // Materials are shared between models (created on first use; never freed during the game).
    static StandardMaterial3D _wood, _woodDark, _woodLight, _iron, _stone, _stoneDark, _ash, _bark, _cut;
    static ShaderMaterial _flameOuter, _flameInner;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f, float metal = 0f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough, Metallic = metal };

    static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.55f, 0.37f, 0.21f));
    static StandardMaterial3D WoodDark => Mat(ref _woodDark, new Color(0.33f, 0.21f, 0.12f));
    static StandardMaterial3D WoodLight => Mat(ref _woodLight, new Color(0.72f, 0.55f, 0.34f));
    static StandardMaterial3D Iron => Mat(ref _iron, new Color(0.24f, 0.24f, 0.26f), 0.55f, 0.6f);
    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.52f, 0.51f, 0.48f));
    static StandardMaterial3D StoneDark => Mat(ref _stoneDark, new Color(0.38f, 0.37f, 0.35f));
    static StandardMaterial3D Ash => Mat(ref _ash, new Color(0.13f, 0.12f, 0.11f), 1f);
    static StandardMaterial3D Bark => Mat(ref _bark, new Color(0.30f, 0.20f, 0.13f));
    static StandardMaterial3D Cut => Mat(ref _cut, new Color(0.80f, 0.64f, 0.42f));

    const string FlameShader = @"
shader_type spatial;
render_mode unshaded, cull_disabled, blend_add, depth_draw_never, shadows_disabled;
uniform vec4 tint : source_color = vec4(1.0, 0.55, 0.15, 1.0);
uniform float strength = 1.6;
uniform float speed = 7.0;
varying float height;
void vertex() {
    height = clamp(VERTEX.y / 0.7 + 0.5, 0.0, 1.0);
    float wob = sin(TIME * speed + VERTEX.y * 9.0) * 0.045 + sin(TIME * speed * 1.7 + 1.3) * 0.03;
    VERTEX.x += wob * height;
    VERTEX.z += cos(TIME * speed * 0.8 + VERTEX.y * 7.0) * 0.04 * height;
    VERTEX.y *= 1.0 + sin(TIME * speed * 1.3) * 0.08;
}
void fragment() {
    float fade = 1.0 - height * 0.85;
    ALBEDO = tint.rgb * strength * fade;
    ALPHA = fade;
}";

    static ShaderMaterial Flame(ref ShaderMaterial slot, Color tint, float strength, float speed)
    {
        if (slot != null) return slot;
        slot = new ShaderMaterial { Shader = new Shader { Code = FlameShader } };
        slot.SetShaderParameter("tint", tint);
        slot.SetShaderParameter("strength", strength);
        slot.SetShaderParameter("speed", speed);
        return slot;
    }

    // ---------------------------------------------------------------- helpers

    static MeshInstance3D Add(Node3D parent, Mesh mesh, Material mat, Vector3 pos, Vector3? rotDeg = null, Vector3? scale = null)
    {
        var mi = new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Position = pos };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        if (scale is { } s) mi.Scale = s;
        parent.AddChild(mi);
        return mi;
    }

    static MeshInstance3D Box(Node3D parent, Vector3 size, Material mat, Vector3 pos, Vector3? rotDeg = null) =>
        Add(parent, new BoxMesh { Size = size }, mat, pos, rotDeg);

    static MeshInstance3D Log(Node3D parent, float radius, float length, Material mat, Vector3 pos, Vector3 rotDeg, int sides = 6) =>
        Add(parent, new CylinderMesh { TopRadius = radius, BottomRadius = radius, Height = length, RadialSegments = sides, Rings = 1 }, mat, pos, rotDeg);

    // ---------------------------------------------------------------- chest (1×1, about 0.8 m high)

    static Node3D Chest()
    {
        var root = new Node3D();
        const float w = 0.86f, d = 0.6f, body = 0.48f, lid = 0.2f;
        // Plinth, body, lid (slightly wider, with a ridge), all wood.
        Box(root, new Vector3(w + 0.04f, 0.06f, d + 0.04f), WoodDark, new Vector3(0, 0.03f, 0));
        Box(root, new Vector3(w, body, d), Wood, new Vector3(0, 0.06f + body / 2, 0));
        float lidY = 0.06f + body + lid / 2;
        Box(root, new Vector3(w + 0.04f, lid, d + 0.04f), Wood, new Vector3(0, lidY, 0));
        // Rounded top of the lid: a low six-sided half log along X.
        Log(root, d * 0.5f, w + 0.04f, Wood, new Vector3(0, lidY + lid / 2 - 0.02f, 0), new Vector3(0, 0, 90), 6)
            .Scale = new Vector3(1f, 1f, 0.42f);
        // Plank seams on the front and back.
        for (int i = 1; i <= 2; i++)
        {
            float y = 0.06f + body * i / 3f;
            Box(root, new Vector3(w + 0.016f, 0.012f, d + 0.016f), WoodDark, new Vector3(0, y, 0)); // 0.32: 8 mm proud (3 mm flickered at a distance)
        }
        // Dark bands over body and lid, iron corners, lock on the front (−Z).
        foreach (float x in new[] { -w * 0.32f, w * 0.32f })
        {
            Box(root, new Vector3(0.07f, body + 0.01f, d + 0.02f), WoodDark, new Vector3(x, 0.06f + body / 2, 0));
            Box(root, new Vector3(0.075f, lid + 0.01f, d + 0.06f), WoodDark, new Vector3(x, lidY, 0));
            Log(root, d * 0.5f + 0.012f, 0.075f, WoodDark, new Vector3(x, lidY + lid / 2 - 0.02f, 0), new Vector3(0, 0, 90), 6)
                .Scale = new Vector3(1f, 1f, 0.44f);
        }
        foreach (float x in new[] { -w / 2, w / 2 })
            foreach (float z in new[] { -d / 2, d / 2 })
                Box(root, new Vector3(0.05f, 0.1f, 0.05f), Iron, new Vector3(x, 0.08f, z));
        Box(root, new Vector3(0.12f, 0.15f, 0.03f), Iron, new Vector3(0, 0.06f + body - 0.02f, -d / 2 - 0.02f));
        Box(root, new Vector3(0.04f, 0.05f, 0.02f), WoodDark, new Vector3(0, 0.06f + body - 0.04f, -d / 2 - 0.04f));
        return root;
    }

    // ---------------------------------------------------------------- workbench (2×1, about 1 m high)

    static Node3D Workbench()
    {
        var root = new Node3D();
        const float len = 1.8f, depth = 0.78f, top = 0.86f, thick = 0.08f;
        // Top of three planks with gaps, a darker apron below.
        for (int i = 0; i < 3; i++)
        {
            float z = -depth / 2 + depth / 6 + i * depth / 3;
            Box(root, new Vector3(len, thick, depth / 3 - 0.012f), i == 1 ? WoodLight : Wood, new Vector3(0, top + thick / 2, z));
        }
        Box(root, new Vector3(len - 0.16f, 0.1f, depth - 0.12f), WoodDark, new Vector3(0, top - 0.05f, 0));
        // Legs, splayed a little, and a stretcher shelf.
        foreach (float x in new[] { -len / 2 + 0.12f, len / 2 - 0.12f })
            foreach (float z in new[] { -depth / 2 + 0.1f, depth / 2 - 0.1f })
                Box(root, new Vector3(0.1f, top, 0.1f), WoodDark, new Vector3(x, top / 2, z), new Vector3(z < 0 ? 3 : -3, 0, x < 0 ? -3 : 3));
        Box(root, new Vector3(len - 0.3f, 0.05f, depth - 0.24f), Wood, new Vector3(0, 0.22f, 0));
        foreach (float x in new[] { -len / 2 + 0.12f, len / 2 - 0.12f })
            Box(root, new Vector3(0.06f, 0.06f, depth - 0.2f), WoodDark, new Vector3(x, 0.22f, 0));
        // Vise block at the right end of the front edge.
        Box(root, new Vector3(0.22f, 0.16f, 0.12f), WoodDark, new Vector3(len / 2 - 0.25f, top + 0.02f, -depth / 2 - 0.04f));
        Log(root, 0.018f, 0.3f, Iron, new Vector3(len / 2 - 0.25f, top + 0.05f, -depth / 2 - 0.1f), new Vector3(0, 0, 90));
        // On top: a loose plank, a hammer and a few sticks in a tray of shavings.
        Box(root, new Vector3(0.9f, 0.04f, 0.2f), Cut, new Vector3(-0.32f, top + thick + 0.02f, 0.1f), new Vector3(0, 8, 0));
        var hammer = new Node3D { Position = new Vector3(0.38f, top + thick + 0.025f, -0.12f), RotationDegrees = new Vector3(0, -32, 0) };
        root.AddChild(hammer);
        Log(hammer, 0.02f, 0.36f, WoodLight, Vector3.Zero, new Vector3(0, 0, 90));
        Box(hammer, new Vector3(0.07f, 0.06f, 0.15f), Iron, new Vector3(0.18f, 0.012f, 0));
        for (int i = 0; i < 3; i++)
            Log(root, 0.016f, 0.42f, Bark, new Vector3(0.55f + i * 0.04f, top + thick + 0.018f, 0.2f + i * 0.03f), new Vector3(0, 70 + i * 6, 90), 5);
        // A saw hanging on the side (+X end).
        Box(root, new Vector3(0.012f, 0.14f, 0.42f), Iron, new Vector3(len / 2 + 0.01f, top - 0.18f, 0.05f), new Vector3(10, 0, 0));
        Box(root, new Vector3(0.03f, 0.1f, 0.1f), WoodLight, new Vector3(len / 2 + 0.01f, top - 0.14f, -0.2f));
        return root;
    }

    // ---------------------------------------------------------------- campfire (1×1, flames about 0.6 m)

    static Node3D Campfire(float lightRadius)
    {
        var root = new Node3D();
        var rng = new Random(2207);
        // Ash bed and a ring of nine stones.
        Add(root, new CylinderMesh { TopRadius = 0.34f, BottomRadius = 0.38f, Height = 0.04f, RadialSegments = 10, Rings = 1 }, Ash, new Vector3(0, 0.02f, 0));
        const int stones = 9;
        for (int i = 0; i < stones; i++)
        {
            float a = Mathf.Tau * i / stones + (float)rng.NextDouble() * 0.15f;
            float r = 0.4f + (float)rng.NextDouble() * 0.03f;
            float s = 0.11f + (float)rng.NextDouble() * 0.04f;
            Add(root, new SphereMesh { Radius = s, Height = s * 1.5f, RadialSegments = 6, Rings = 3 }, i % 3 == 0 ? StoneDark : Stone,
                new Vector3(Mathf.Cos(a) * r, s * 0.45f, Mathf.Sin(a) * r), new Vector3(0, (float)rng.NextDouble() * 180, 0),
                new Vector3(1.2f, 0.8f, 1f));
        }
        // Four logs leaning together (teepee), cut ends lighter, plus two lying in the ash.
        for (int i = 0; i < 4; i++)
        {
            float a = Mathf.Tau * i / 4 + 0.4f;
            var at = new Vector3(Mathf.Cos(a) * 0.17f, 0.16f, Mathf.Sin(a) * 0.17f);
            var log = new Node3D { Transform = new Transform3D(Basis.Identity, at).LookingAt(new Vector3(0, 0.42f, 0), Vector3.Up) };
            root.AddChild(log);
            Log(log, 0.045f, 0.46f, Bark, Vector3.Zero, new Vector3(90, 0, 0));
        }
        Log(root, 0.05f, 0.62f, Bark, new Vector3(0.02f, 0.07f, 0.06f), new Vector3(0, 35, 90));
        Log(root, 0.048f, 0.58f, Bark, new Vector3(-0.03f, 0.07f, -0.05f), new Vector3(0, -40, 90));
        foreach (var (pos, rot) in new[] { (new Vector3(0.31f, 0.07f, 0.24f), new Vector3(0, 35, 90)), (new Vector3(-0.27f, 0.07f, 0.22f), new Vector3(0, -40, 90)) })
            Add(root, new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.05f, Height = 0.012f, RadialSegments = 6 }, Cut, pos, rot);
        // Embers.
        var ember = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.9f, 0.3f, 0.08f),
            EmissionEnabled = true,
            Emission = new Color(1f, 0.35f, 0.08f),
            EmissionEnergyMultiplier = 2.5f,
        };
        for (int i = 0; i < 6; i++)
        {
            float a = (float)rng.NextDouble() * Mathf.Tau, r = (float)rng.NextDouble() * 0.18f;
            Add(root, new SphereMesh { Radius = 0.04f, Height = 0.05f, RadialSegments = 5, Rings = 2 }, ember, new Vector3(Mathf.Cos(a) * r, 0.05f, Mathf.Sin(a) * r));
        }
        // Flames: crossed cones with an additive, wobbling shader (no lighting, no shadows).
        var outer = Flame(ref _flameOuter, new Color(1f, 0.42f, 0.1f), 1.5f, 6.5f);
        var inner = Flame(ref _flameInner, new Color(1f, 0.78f, 0.3f), 1.8f, 9f);
        var flames = new Node3D { Name = "Flames", Position = new Vector3(0, 0.38f, 0) };
        root.AddChild(flames);
        for (int i = 0; i < 3; i++)
        {
            var cone = Add(flames, new CylinderMesh { TopRadius = 0f, BottomRadius = 0.2f, Height = 0.7f, RadialSegments = 5, Rings = 2 }, outer,
                new Vector3(Mathf.Cos(i * 2.1f) * 0.05f, 0, Mathf.Sin(i * 2.1f) * 0.05f), new Vector3(0, i * 40, 0), new Vector3(1f, 0.8f + i * 0.12f, 1f));
            cone.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }
        var core = Add(flames, new CylinderMesh { TopRadius = 0f, BottomRadius = 0.11f, Height = 0.5f, RadialSegments = 5, Rings = 2 }, inner, new Vector3(0, -0.06f, 0));
        core.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;

        // Warm light without shadows; a looping tween makes it flicker gently.
        var light = new OmniLight3D
        {
            Name = "FireLight",
            Position = new Vector3(0, 0.7f, 0),
            LightColor = new Color(1f, 0.62f, 0.3f),
            LightEnergy = 2.4f,
            OmniRange = lightRadius,
            OmniAttenuation = 1.1f,
            ShadowEnabled = false,
            LightSpecular = 0.2f,
            DistanceFadeEnabled = true,
            DistanceFadeBegin = 60f,
            DistanceFadeLength = 20f,
        };
        root.AddChild(light);
        light.Ready += () => StartFlicker(light, flames);
        return root;
    }

    /// <summary>Endless gentle flicker of the fire light (energy and a little height) with pseudo-random steps.</summary>
    static void StartFlicker(OmniLight3D light, Node3D flames)
    {
        var rng = new Random((int)(light.GetInstanceId() & 0x7fffffff));
        var tween = light.CreateTween().SetLoops();
        for (int i = 0; i < 8; i++)
        {
            float energy = 2.0f + (float)rng.NextDouble() * 0.8f;
            float t = 0.07f + (float)rng.NextDouble() * 0.16f;
            tween.TweenProperty(light, "light_energy", energy, t).SetTrans(Tween.TransitionType.Sine);
            tween.Parallel().TweenProperty(light, "position:y", 0.62f + (float)rng.NextDouble() * 0.16f, t);
            tween.Parallel().TweenProperty(flames, "scale", new Vector3(1f, 0.9f + (float)rng.NextDouble() * 0.2f, 1f), t);
        }
    }
}
