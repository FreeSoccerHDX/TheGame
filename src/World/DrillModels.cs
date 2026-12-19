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

    /// <summary>Model of the drill for an upgrade tier (0..2), or null for another id.</summary>
    public static Node3D Create(string id, BuildingDef def, int tier) =>
        id == DrillRules.Drill || id == "drill" ? Rig(Mathf.Clamp(tier, 0, 2)) : null;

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

    static Node3D Rig(int tier)
    {
        var root = new Node3D();
        // Stone footing with a plank deck; the bore hole in the middle.
        Box(root, new Vector3(3.7f, 0.24f, 3.7f), Stone, new Vector3(0, 0.12f, 0));
        for (int i = 0; i < 8; i++)
            Box(root, new Vector3(3.5f, 0.08f, 0.41f), i % 2 == 0 ? Wood : WoodLight, new Vector3(0, 0.27f, -1.52f + i * 0.4345f));
        Cyl(root, 0.62f, 0.56f, 0.2f, tier == 0 ? Stone : Iron, new Vector3(0, 0.38f, 0), null, 16);
        Cyl(root, 0.4f, 0.4f, 0.04f, Hole, new Vector3(0, 0.48f, 0), null, 16);

        // The derrick: four leaning legs, rings of braces, the crown.
        const float foot = 1.42f, head = 0.42f, y0 = 0.3f, y1 = 5.3f;
        var frame = tier == 2 ? Iron : WoodDark;
        var brace = tier == 0 ? Wood : Iron;
        Vector3 Leg(int sx, int sz, float y)
        {
            float r = Mathf.Lerp(foot, head, (y - y0) / (y1 - y0));
            return new Vector3(sx * r, y, sz * r);
        }
        var corners = new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) };
        foreach (var (sx, sz) in corners) Beam(root, Leg(sx, sz, y0), Leg(sx, sz, y1), 0.17f, frame);
        var heights = new[] { 2.5f, 3.6f, 4.6f };
        for (int k = 0; k < heights.Length; k++)
            for (int c = 0; c < 4; c++)
            {
                var (ax, az) = corners[c];
                var (bx, bz) = corners[(c + 1) % 4];
                Beam(root, Leg(ax, az, heights[k]), Leg(bx, bz, heights[k]), 0.1f, brace);
                if (k + 1 < heights.Length) // one diagonal per field, turning around the tower
                    Beam(root, Leg(ax, az, heights[k] + 0.08f), Leg(bx, bz, heights[k + 1] - 0.08f), 0.065f, brace);
            }
        Box(root, new Vector3(1.16f, 0.16f, 1.16f), frame, new Vector3(0, y1 + 0.06f, 0));
        foreach (float x in new[] { -0.26f, 0.26f }) Box(root, new Vector3(0.1f, 0.5f, 0.3f), frame, new Vector3(x, y1 + 0.39f, 0));
        Cyl(root, 0.27f, 0.27f, 0.14f, Brass, new Vector3(0, y1 + 0.46f, 0), new Vector3(0, 0, 90), 16);
        Cyl(root, 0.05f, 0.05f, 0.74f, Iron, new Vector3(0, y1 + 0.46f, 0), new Vector3(0, 0, 90), 8);

        // What turns: the rod with its screw, the gear on it, and the drive.
        var motion = new DrillMotion { Name = MotionName, Tier = tier };
        root.AddChild(motion);
        var rod = new Node3D { Name = "Rod" };
        motion.AddChild(rod);
        Cyl(rod, 0.075f, 0.075f, 4.5f, Iron, new Vector3(0, 2.85f, 0), null, 8);
        for (int i = 0; i < 9; i++) // the screw: tilted blades, each turned a little further
            Box(rod, new Vector3(0.62f, 0.035f, 0.2f), tier == 0 ? Iron : Brass, new Vector3(0, 0.62f + i * 0.13f, 0), new Vector3(14, i * 40, 0));
        Box(rod, new Vector3(0.3f, 0.24f, 0.3f), Brass, new Vector3(0, 4.4f, 0));
        motion.Rod = rod;
        Gear(rod, 0.5f, 0.12f, 12, new Vector3(0, 2.15f, 0));
        if (tier == 0)
        {
            // Capstan: two long bars the gnomes push round.
            Cyl(rod, 0.2f, 0.2f, 0.3f, WoodDark, new Vector3(0, 1.85f, 0), null, 10);
            for (int i = 0; i < 2; i++) Box(rod, new Vector3(2.0f, 0.09f, 0.09f), WoodLight, new Vector3(0, 1.79f + i * 0.11f, 0), new Vector3(0, i * 90, 0));
        }
        else
        {
            // Driven by a second gear on the engine's shaft (back left).
            var pinion = Gear(motion, 0.3f, 0.12f, 7, new Vector3(-0.62f, 2.15f, 0.62f));
            Cyl(pinion, 0.05f, 0.05f, 1.75f, Iron, new Vector3(0, -0.95f, 0), null, 8);
            motion.Pinion = pinion;
            // Boiler standing at the back left, chimney, gauge and pipe to the shaft.
            Cyl(root, 0.42f, 0.42f, 1.15f, Copper, new Vector3(-1.2f, 0.92f, 1.2f), null, 18);
            Add(root, new SphereMesh { Radius = 0.42f, Height = 0.5f, RadialSegments = 18, Rings = 6 }, Brass, new Vector3(-1.2f, 1.5f, 1.2f));
            foreach (float y in new[] { 0.55f, 1.25f }) Cyl(root, 0.455f, 0.455f, 0.07f, Brass, new Vector3(-1.2f, y, 1.2f), null, 18);
            Cyl(root, 0.11f, 0.14f, 1.5f, Iron, new Vector3(-1.45f, 2.3f, 1.45f), null, 10);
            Cyl(root, 0.11f, 0.11f, 0.06f, Brass, new Vector3(-1.2f, 1.0f, 0.75f), new Vector3(90, 0, 0), 12);
            Beam(root, new Vector3(-1.0f, 0.75f, 1.0f), new Vector3(-0.62f, 0.75f, 0.62f), 0.1f, Copper);
        }
        if (tier == 2)
        {
            // Coils on two posts at the back right and glowing rings round the head of the rod.
            foreach (var (x, z) in new[] { (1.35f, 0.75f), (0.75f, 1.35f) })
            {
                Cyl(root, 0.1f, 0.1f, 1.5f, Iron, new Vector3(x, 1.05f, z), null, 10);
                for (int i = 0; i < 5; i++) Ring(root, 0.12f, 0.22f, Copper, new Vector3(x, 0.75f + i * 0.2f, z));
                Add(root, new SphereMesh { Radius = 0.17f, Height = 0.34f, RadialSegments = 12, Rings = 6 }, Glow, new Vector3(x, 1.92f, z));
            }
            foreach (float y in new[] { 3.95f, 4.2f }) Ring(root, 0.25f, 0.33f, Glow, new Vector3(0, y, 0));
        }

        // What came up: a heap of rock at the front right, a crate at the front left.
        foreach (var (x, z, s, a) in new[] { (1.35f, -1.35f, 0.42f, 15f), (1.02f, -1.5f, 0.3f, 50f), (1.5f, -0.98f, 0.32f, 70f), (1.3f, -1.3f, 0.3f, 35f) })
            Box(root, new Vector3(s, s * 0.8f, s * 0.9f), Rock, new Vector3(x, (s == 0.3f && a == 35f ? 0.74f : 0.31f) + s * 0.36f, z), new Vector3(8, a, 5));
        Box(root, new Vector3(0.62f, 0.4f, 0.5f), WoodLight, new Vector3(-1.4f, 0.52f, -1.42f));
        Box(root, new Vector3(0.5f, 0.05f, 0.38f), Rock, new Vector3(-1.4f, 0.73f, -1.42f));
        return root;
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
