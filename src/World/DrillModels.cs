using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.46: the Bohrturm (building.drill, 4×4, rules in src/Game/Drill46.cs): a derrick over a bore hole with a turning drill
// rod, in the gnomes' machine style. A look per level: 1 = timber, turned by a capstan with a brass gear; 2 = iron
// braces, a boiler with chimney and a driving gear train; 3 = copper coils and glowing rings at the head. The moving parts
// (DrillMotion) run while the workers drill (Building.Drilling, set by the authority; Refresh from UpgradeDecor).
// Same conventions as BuildingModels: origin at the footprint centre on the ground, front towards −Z.
public static class DrillModels
{
    const string MotionName = "DrillMotion";

    static StandardMaterial3D _wood, _woodDark, _woodLight, _stone, _iron, _brass, _copper, _hole, _rock, _glow;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f, float metal = 0f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough, Metallic = metal };

    static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.52f, 0.36f, 0.21f));
    static StandardMaterial3D WoodDark => Mat(ref _woodDark, new Color(0.31f, 0.20f, 0.11f));
    static StandardMaterial3D WoodLight => Mat(ref _woodLight, new Color(0.70f, 0.53f, 0.33f));
    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.50f, 0.49f, 0.46f));
    static StandardMaterial3D Iron => Mat(ref _iron, new Color(0.27f, 0.28f, 0.31f), 0.5f, 0.6f);
    static StandardMaterial3D Brass => Mat(ref _brass, new Color(0.80f, 0.60f, 0.24f), 0.35f, 0.7f);
    static StandardMaterial3D Copper => Mat(ref _copper, new Color(0.72f, 0.38f, 0.22f), 0.4f, 0.7f);
    static StandardMaterial3D Hole => Mat(ref _hole, new Color(0.07f, 0.06f, 0.05f), 1f);
    static StandardMaterial3D Rock => Mat(ref _rock, new Color(0.38f, 0.35f, 0.32f));
    static StandardMaterial3D Glow => _glow ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(0.45f, 0.85f, 1f), EmissionEnabled = true, Emission = new Color(0.35f, 0.75f, 1f), EmissionEnergyMultiplier = 1.6f,
    };

    static DrillMotion MotionOf(Node3D model) => model?.GetNodeOrNull<DrillMotion>(MotionName);

    /// <summary>The drill turns while its workers drill, twice as fast with electricity.</summary>
    public static void Refresh(Node3D model, Building b)
    {
        if (b?.Def != DrillRules.Drill || MotionOf(model) is not { } m) return;
        m.Running = b.Drilling && b.Construction == null;
        m.Speed = b.Food?.Working == true ? 1 + Mathf.Clamp(b.Power, 0f, 1f) : 1f;
    }

    /// <summary>The drill of a building node turns (tests).</summary>
    public static bool Turning(Node3D buildingNode) => MotionOf(buildingNode?.GetNodeOrNull<Node3D>("Model"))?.Running == true;

    /// <summary>The level look a drill's model shows (0..2; -1 = none; tests).</summary>
    public static int TierOf(Node3D buildingNode) => MotionOf(buildingNode?.GetNodeOrNull<Node3D>("Model"))?.Tier ?? -1;

    /// <summary>The turn of the drill rod (rad; tests).</summary>
    public static float Angle(Node3D buildingNode) => MotionOf(buildingNode?.GetNodeOrNull<Node3D>("Model"))?.Angle ?? 0f;

    static MeshInstance3D Add(Node3D parent, Mesh mesh, Material mat, Vector3 pos, Vector3? rotDeg = null)
    {
        var mi = new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Position = pos };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        parent.AddChild(mi);
        return mi;
    }

    static MeshInstance3D Box(Node3D parent, Vector3 size, Material mat, Vector3 pos, Vector3? rotDeg = null) =>
        Add(parent, new BoxMesh { Size = size }, mat, pos, rotDeg);

    static MeshInstance3D Cyl(Node3D parent, float bottom, float top, float height, Material mat, Vector3 pos, Vector3? rotDeg = null, int sides = 12) =>
        Add(parent, new CylinderMesh { BottomRadius = bottom, TopRadius = top, Height = height, RadialSegments = sides, Rings = 1 }, mat, pos, rotDeg);

    static MeshInstance3D Ring(Node3D parent, float inner, float outer, Material mat, Vector3 pos) =>
        Add(parent, new TorusMesh { InnerRadius = inner, OuterRadius = outer, Rings = 20, RingSegments = 8 }, mat, pos);

    /// <summary>A square beam from a to b.</summary>
    static void Beam(Node3D parent, Vector3 a, Vector3 b, float thick, Material mat)
    {
        var dir = b - a;
        var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(thick, dir.Length(), thick) }, MaterialOverride = mat };
        var y = dir.Normalized();
        var x = (Mathf.Abs(y.X) > 0.9f ? Vector3.Forward : Vector3.Right);
        var z = x.Cross(y).Normalized();
        mi.Transform = new Transform3D(new Basis(y.Cross(z).Normalized(), y, z), (a + b) * 0.5f);
        parent.AddChild(mi);
    }

    /// <summary>A gear lying flat (axis Y) with <paramref name="teeth"/> teeth and a hub.</summary>
    static Node3D Gear(Node3D parent, float radius, float thick, int teeth, Vector3 pos)
    {
        var g = new Node3D { Position = pos };
        parent.AddChild(g);
        Cyl(g, radius, radius, thick, Brass, Vector3.Zero, null, 20);
        Cyl(g, radius * 0.3f, radius * 0.3f, thick + 0.08f, Iron, Vector3.Zero, null, 10);
        for (int i = 0; i < teeth; i++)
        {
            float a = Mathf.Tau * i / teeth;
            Box(g, new Vector3(0.14f, thick - 0.03f, 0.09f), Brass, new Vector3(Mathf.Cos(a) * (radius + 0.04f), 0, Mathf.Sin(a) * (radius + 0.04f)), new Vector3(0, -Mathf.RadToDeg(a), 0));
        }
        return g;
    }

}

/// <summary>The moving parts of a drill: the rod turns and bores up and down a little, the drive gear turns against it.</summary>
public partial class DrillMotion : Node3D
{
    public Node3D Rod, Pinion;
    public int Tier { get; init; }
    public bool Running { get; set; }
    public float Speed { get; set; } = 1f;
    public float Angle { get; private set; }

    public override void _Process(double delta)
    {
        if (!Running || Rod == null || !IsVisibleInTree()) return;
        using var prof = Profiler.Scope("fields");
        Angle += (float)delta * 1.6f * Speed;
        Rod.Rotation = new Vector3(0, -Angle, 0);
        Rod.Position = new Vector3(0, -0.06f + 0.06f * Mathf.Cos(Angle * 0.5f), 0);
        if (Pinion != null) Pinion.Rotation = new Vector3(0, Angle * 12f / 7f, 0);
    }
}
