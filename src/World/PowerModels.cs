using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// Models of the energy buildings (stage 24): water wheel (child "Wheel" turns while working),
/// burner generator, power pole (wire anchor at <see cref="PoleTop"/>), electric lamp (child "Light"
/// switched by PowerView). Same conventions as BuildingModels: origin at the footprint centre on the ground.
/// </summary>
public static class PowerModels
{
    public const float PoleTop = 2.8f;
    /// <summary>0.33: height of the Hochspannungsmast's upper cross arm (the wires hang there).</summary>
    public const float PylonTop = 5.0f;

    /// <summary>0.33: where wires attach on a power building of this type (poles at their insulators).</summary>
    public static float WireHeight(BuildingDef def) =>
        def?.Id == "building.power_pylon" ? PylonTop - 0.12f : def?.PowerRange > 0 ? PoleTop - 0.05f : (def?.Height ?? 1f) * 0.7f;

    static StandardMaterial3D _wood, _dark, _iron, _stone, _glass, _bulb;
    static StandardMaterial3D M(ref StandardMaterial3D slot, Color c, float metal = 0f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = 0.8f, Metallic = metal };
    static StandardMaterial3D Wood => M(ref _wood, new Color(0.55f, 0.37f, 0.21f));
    static StandardMaterial3D Dark => M(ref _dark, new Color(0.33f, 0.21f, 0.12f));
    static StandardMaterial3D Iron => M(ref _iron, new Color(0.26f, 0.27f, 0.3f), 0.6f);
    static StandardMaterial3D Stone => M(ref _stone, new Color(0.5f, 0.49f, 0.46f));
    static StandardMaterial3D Glass => M(ref _glass, new Color(0.95f, 0.88f, 0.6f));

    /// <summary>Emissive bulb material (shared; PowerView switches emission per lamp via MaterialOverride).</summary>
    public static StandardMaterial3D BulbOn => _bulb ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(1f, 0.9f, 0.6f), EmissionEnabled = true, Emission = new Color(1f, 0.85f, 0.5f), EmissionEnergyMultiplier = 3f,
    };
    public static StandardMaterial3D BulbOff => Glass;

    /// <summary>The model for an energy building id, or null for other ids.</summary>
    public static Node3D Create(string id, BuildingDef def) => id switch
    {
        "building.water_wheel" => WaterWheel(),
        "building.burner_generator" => Generator(),
        "building.power_pole" => Pole(),
        "building.power_pylon" => Pylon(), // 0.33
        "building.lamp" => Lamp(),
        _ => null,
    };

    static MeshInstance3D Add(Node3D parent, Mesh mesh, Material mat, Vector3 pos, Vector3? rotDeg = null, string name = null)
    {
        var mi = new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Position = pos };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        if (name != null) mi.Name = name;
        parent.AddChild(mi);
        return mi;
    }

    static MeshInstance3D Box(Node3D p, Vector3 size, Material m, Vector3 pos, Vector3? rot = null) => Add(p, new BoxMesh { Size = size }, m, pos, rot);
    static MeshInstance3D Cyl(Node3D p, float r, float h, Material m, Vector3 pos, Vector3? rot = null, int sides = 8) =>
        Add(p, new CylinderMesh { TopRadius = r, BottomRadius = r, Height = h, RadialSegments = sides, Rings = 1 }, m, pos, rot);

    static Node3D WaterWheel()
    {
        var root = new Node3D();
        // two posts and an axle along X, wheel in the YZ plane turning around X
        Box(root, new Vector3(0.2f, 1.6f, 0.2f), Dark, new Vector3(-0.85f, 0.8f, 0f));
        Box(root, new Vector3(0.2f, 1.6f, 0.2f), Dark, new Vector3(0.85f, 0.8f, 0f));
        var wheel = new Node3D { Name = "Wheel", Position = new Vector3(0f, 1.2f, 0f) };
        root.AddChild(wheel);
        Cyl(wheel, 0.08f, 1.96f, Iron, Vector3.Zero, new Vector3(0, 0, 90));
        for (int i = 0; i < 8; i++)
        {
            float a = i * 45f;
            var arm = new Node3D { RotationDegrees = new Vector3(a, 0, 0) };
            wheel.AddChild(arm);
            Box(arm, new Vector3(0.1f, 0.95f, 0.08f), Wood, new Vector3(0.35f, 0.5f, 0f));
            Box(arm, new Vector3(0.1f, 0.95f, 0.08f), Wood, new Vector3(-0.35f, 0.5f, 0f));
            Box(arm, new Vector3(0.9f, 0.08f, 0.32f), Wood, new Vector3(0f, 0.98f, 0f));
        }
        return root;
    }

    static Node3D Generator()
    {
        var root = new Node3D();
        Box(root, new Vector3(0.85f, 0.8f, 0.85f), Stone, new Vector3(0, 0.4f, 0));
        Box(root, new Vector3(0.4f, 0.3f, 0.05f), Iron, new Vector3(0, 0.35f, -0.43f));
        Cyl(root, 0.1f, 0.6f, Iron, new Vector3(0.25f, 1.0f, 0.25f));
        Cyl(root, 0.22f, 0.3f, Iron, new Vector3(-0.15f, 0.95f, 0f), new Vector3(0, 0, 90));
        Add(root, new SphereMesh { Radius = 0.1f, Height = 0.2f }, BulbOff, new Vector3(0, 0.35f, -0.47f), null, "Glow");
        return root;
    }

    static Node3D Pole()
    {
        var root = new Node3D();
        Cyl(root, 0.08f, PoleTop + 0.1f, Wood, new Vector3(0, (PoleTop + 0.1f) / 2f, 0), null, 6);
        Box(root, new Vector3(0.9f, 0.08f, 0.08f), Dark, new Vector3(0, PoleTop - 0.1f, 0));
        foreach (float x in new[] { -0.4f, 0f, 0.4f })
            Cyl(root, 0.04f, 0.1f, Glass, new Vector3(x, PoleTop - 0.01f, 0));
        return root;
    }

    /// <summary>0.33: Hochspannungsmast - stone base, a tapering metal lattice tower, two cross arms with insulators.</summary>
    static Node3D Pylon()
    {
        var root = new Node3D();
        Box(root, new Vector3(0.95f, 0.5f, 0.95f), Stone, new Vector3(0, 0.25f, 0));
        Box(root, new Vector3(0.75f, 0.12f, 0.75f), Stone, new Vector3(0, 0.56f, 0));
        float bottom = 0.62f, top = PylonTop + 0.3f, h = top - bottom;
        const float b0 = 0.32f, b1 = 0.1f; // half width at the bottom and the top
        // four corner legs leaning inwards
        foreach (var (sx, sz) in new[] { (1, 1), (1, -1), (-1, 1), (-1, -1) })
        {
            var a = new Vector3(sx * b0, bottom, sz * b0);
            var c = new Vector3(sx * b1, top, sz * b1);
            Beam(root, a, c, 0.045f);
        }
        // cross bracing on all four faces, in five storeys
        const int storeys = 5;
        for (int i = 0; i < storeys; i++)
        {
            float y0 = bottom + h * i / storeys, y1 = bottom + h * (i + 1) / storeys;
            float w0 = b0 + (b1 - b0) * i / storeys, w1 = b0 + (b1 - b0) * (i + 1) / storeys;
            foreach (var face in new[] { 0, 1, 2, 3 })
            {
                Vector3 P(float w, float y, float t) => face switch
                {
                    0 => new Vector3(t * w, y, w),
                    1 => new Vector3(t * w, y, -w),
                    2 => new Vector3(w, y, t * w),
                    _ => new Vector3(-w, y, t * w),
                };
                Beam(root, P(w0, y0, -1), P(w1, y1, 1), 0.02f);
                Beam(root, P(w0, y0, 1), P(w1, y1, -1), 0.02f);
                Beam(root, P(w1, y1, -1), P(w1, y1, 1), 0.02f);
            }
        }
        // two cross arms with hanging insulators; the upper one carries the wires (PylonTop)
        foreach (var (y, half) in new[] { (PylonTop, 0.95f), (PylonTop - 0.9f, 0.75f) })
        {
            Box(root, new Vector3(half * 2f, 0.08f, 0.1f), Iron, new Vector3(0, y, 0));
            foreach (float x in new[] { -half + 0.08f, half - 0.08f })
                Cyl(root, 0.045f, 0.2f, Glass, new Vector3(x, y - 0.12f, 0));
        }
        Cyl(root, 0.03f, 0.35f, Iron, new Vector3(0, top + 0.17f, 0)); // lightning rod
        return root;
    }

    /// <summary>A thin square beam from <paramref name="a"/> to <paramref name="b"/>.</summary>
    static void Beam(Node3D parent, Vector3 a, Vector3 b, float thick)
    {
        var d = b - a;
        float len = d.Length();
        if (len < 1e-4f) return;
        var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(thick, len, thick) }, MaterialOverride = Iron, Position = (a + b) * 0.5f };
        var up = d / len;
        var axis = Vector3.Up.Cross(up);
        if (axis.Length() > 1e-5f) mi.Basis = new Basis(axis.Normalized(), Vector3.Up.AngleTo(up));
        parent.AddChild(mi);
    }

    static Node3D Lamp()
    {
        var root = new Node3D();
        Cyl(root, 0.18f, 0.12f, Stone, new Vector3(0, 0.06f, 0));
        Cyl(root, 0.05f, 1.5f, Iron, new Vector3(0, 0.8f, 0));
        Box(root, new Vector3(0.36f, 0.06f, 0.36f), Iron, new Vector3(0, 1.78f, 0));
        Add(root, new SphereMesh { Radius = 0.15f, Height = 0.3f }, BulbOff, new Vector3(0, 1.62f, 0), null, "Bulb");
        root.AddChild(new OmniLight3D
        {
            Name = "Light", Position = new Vector3(0, 1.55f, 0), OmniRange = 9f, LightEnergy = 1.6f,
            LightColor = new Color(1f, 0.88f, 0.62f), Visible = false, ShadowEnabled = false,
        });
        return root;
    }
}
