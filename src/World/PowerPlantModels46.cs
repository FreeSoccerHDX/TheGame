using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

// 0.46 (package B): the Kraftwerk (building.power_plant, 7×5) in the gnome style: a brick turbine hall with a copper
// barrel roof and a big brass gear on its front, two riveted boilers with a firebox on the right, tall chimneys behind.
// Level 2 adds a third boiler and a glow coil on the roof, level 3 a second coil and the coil tower on the hall.
// Origin at the footprint centre on the ground, front towards −Z. All parts overlap or stay at least 2 cm apart, so no
// two faces lie in one plane (zfight). PowerView animates it: gear, fire, smoke and coils while Building.Power is up.
public static class PowerPlantModels
{
    public const string GearName = "Gear", GlowName = "Glow", CoilsName = "Coils", Line2Name = "Line2"; // 0.52.1: drawn by Look48.PowerPlantRise
    const string Level2Name = "Level2", Level3Name = "Level3";

    static StandardMaterial3D _stone, _brick, _iron, _boiler, _brass, _copper, _wood, _dark, _coilOn, _coilOff;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.85f, float metal = 0f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough, Metallic = metal };

    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.50f, 0.49f, 0.46f));
    static StandardMaterial3D Brick => Mat(ref _brick, new Color(0.52f, 0.26f, 0.19f));
    static StandardMaterial3D Iron => Mat(ref _iron, new Color(0.22f, 0.22f, 0.25f), 0.5f, 0.6f);
    static StandardMaterial3D Boiler => Mat(ref _boiler, new Color(0.20f, 0.30f, 0.26f), 0.45f, 0.5f);
    static StandardMaterial3D Brass => Mat(ref _brass, new Color(0.78f, 0.62f, 0.28f), 0.35f, 0.8f);
    static StandardMaterial3D Copper => Mat(ref _copper, new Color(0.66f, 0.38f, 0.24f), 0.45f, 0.7f);
    static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.42f, 0.27f, 0.16f));
    static StandardMaterial3D Dark => Mat(ref _dark, new Color(0.10f, 0.10f, 0.11f), 0.6f);
    public static StandardMaterial3D CoilOff => Mat(ref _coilOff, new Color(0.30f, 0.42f, 0.46f), 0.3f, 0.3f);
    static StandardMaterial3D CoilOn => _coilOn ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(0.55f, 0.95f, 1f), EmissionEnabled = true, Emission = new Color(0.30f, 0.85f, 1f), EmissionEnergyMultiplier = 2.2f,
    };

    /// <summary>Model of the Kraftwerk id, or null.</summary>
    public static Node3D Create(string id, BuildingDef def) => id is PowerRules.PowerPlant or "power_plant" ? Plant() : null;

    /// <summary>Shows the parts of the upgrade levels (UpgradeDecor.Refresh).</summary>
    public static void Refresh(Node3D model, Building b)
    {
        if (model == null || b?.Def != PowerRules.PowerPlant) return;
        int tier = b.Construction == null ? UpgradeRules.Tier(b) : 0;
        if (model.GetNodeOrNull<Node3D>(Level2Name) is { } two) two.Visible = tier >= 1;
        if (model.GetNodeOrNull<Node3D>(Level3Name) is { } three) three.Visible = tier >= 2;
    }

    /// <summary>Every frame (PowerView): gear, fire, smoke and glow coils follow the plant's state.</summary>
    public static void Animate(Node3D model, bool running, double delta)
    {
        if (model == null) return;
        SteamModels.Animate(model, running, delta); // fire and smoke
        SteamModels.Animate(model.Part<Node3D>(Line2Name), running, delta); // 0.52.1: those of the second boiler
        if (running && model.Part<Node3D>(GearName) is { } gear) gear.RotateZ((float)delta * 0.9f);
        foreach (string level in new[] { CoilsName, "Base", Level2Name, Level3Name })
            if (model.Part<Node3D>(level) is { } part)
                foreach (var child in part.GetChildren())
                    if (child is MeshInstance3D mi && mi.HasMeta(GlowName)) mi.MaterialOverride = running ? CoilOn : CoilOff;
    }

    static MeshInstance3D Box(Node3D parent, Vector3 size, Material mat, Vector3 pos, Vector3? rotDeg = null)
    {
        var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat, Position = pos };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        parent.AddChild(mi);
        return mi;
    }

    static MeshInstance3D Cyl(Node3D parent, float radius, float length, Material mat, Vector3 pos, Vector3 rotDeg, int sides = 14, float top = -1)
    {
        var mi = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = top < 0 ? radius : top, BottomRadius = radius, Height = length, RadialSegments = sides, Rings = 1 },
            MaterialOverride = mat, Position = pos, RotationDegrees = rotDeg,
        };
        parent.AddChild(mi);
        return mi;
    }

    static MeshInstance3D Ring(Node3D parent, float inner, float outer, Material mat, Vector3 pos, Vector3 rotDeg)
    {
        var mi = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = inner, OuterRadius = outer, Rings = 24, RingSegments = 8 },
            MaterialOverride = mat, Position = pos, RotationDegrees = rotDeg,
        };
        parent.AddChild(mi);
        return mi;
    }

    /// <summary>A glow coil: an iron post with a brass foot, rings that glow while the plant runs, and a glass ball on top.</summary>
    static void Coil(Node3D parent, Vector3 foot, float height, float radius, int rings)
    {
        Cyl(parent, radius * 1.5f, 0.22f, Brass, foot + Vector3.Up * 0.08f, Vector3.Zero);
        Cyl(parent, radius * 0.35f, height, Iron, foot + Vector3.Up * (height / 2), Vector3.Zero, 10);
        for (int i = 0; i < rings; i++)
            Ring(parent, radius * 0.72f, radius * 1.05f, CoilOff, foot + Vector3.Up * (0.38f + i * (height - 0.6f) / rings), Vector3.Zero).SetMeta(GlowName, true);
        var ball = new MeshInstance3D { Mesh = new SphereMesh { Radius = radius * 0.8f, Height = radius * 1.6f, RadialSegments = 14, Rings = 8 }, MaterialOverride = CoilOff, Position = foot + Vector3.Up * (height + radius * 0.4f) };
        ball.SetMeta(GlowName, true);
        parent.AddChild(ball);
    }

    static void BoilerAt(Node3D parent, Vector3 at, float radius, float length)
    {
        Cyl(parent, radius, length, Boiler, at, new Vector3(90, 0, 0), 18);
        foreach (float t in new[] { -0.36f, 0f, 0.36f }) Cyl(parent, radius + 0.03f, 0.08f, Brass, at + new Vector3(0, 0, t * length), new Vector3(90, 0, 0), 18);
        Cyl(parent, radius * 0.45f, 0.10f, Brass, at + new Vector3(0, 0, -length / 2 - 0.02f), new Vector3(90, 0, 0)); // gauge plate at the front
        Cyl(parent, 0.16f, 0.5f, Brass, at + Vector3.Up * (radius + 0.12f), Vector3.Zero, 10, 0.08f); // steam dome
    }

    static void Chimney(Node3D parent, float x, float z, float height)
    {
        Cyl(parent, 0.44f, 1.3f, Brick, new Vector3(x, 0.85f, z), Vector3.Zero, 12, 0.38f);
        Cyl(parent, 0.31f, height - 1.2f, Iron, new Vector3(x, 1.2f + (height - 1.2f) / 2, z), Vector3.Zero, 12, 0.24f);
        foreach (float y in new[] { 3.1f, 4.8f }) Cyl(parent, 0.35f, 0.12f, Brass, new Vector3(x, y, z), Vector3.Zero, 12);
        Cyl(parent, 0.34f, 0.22f, Iron, new Vector3(x, height, z), Vector3.Zero, 12);
    }

    static Node3D Plant()
    {
        var root = new Node3D();
        var b = new Node3D { Name = "Base" };
        root.AddChild(b);
        Box(b, new Vector3(6.86f, 0.30f, 4.86f), Stone, new Vector3(0, 0.15f, 0));
        // Turbine hall (left) with a copper barrel roof.
        Box(b, new Vector3(3.5f, 3.1f, 3.3f), Brick, new Vector3(-1.50f, 1.75f, 0.50f));
        Box(b, new Vector3(3.74f, 0.20f, 3.54f), Stone, new Vector3(-1.50f, 3.28f, 0.50f));
        Cyl(b, 1.58f, 3.40f, Copper, new Vector3(-1.50f, 3.30f, 0.50f), new Vector3(0, 0, 90), 24);
        foreach (float x in new[] { -2.8f, -1.5f, -0.2f }) Cyl(b, 1.63f, 0.12f, Brass, new Vector3(x, 3.30f, 0.50f), new Vector3(0, 0, 90), 24);
        foreach (float x in new[] { -3.17f, 0.17f }) Box(b, new Vector3(0.28f, 3.0f, 0.28f), Stone, new Vector3(x, 1.72f, -1.17f));
        // Door and windows of the hall.
        Box(b, new Vector3(0.95f, 1.55f, 0.10f), Wood, new Vector3(-2.35f, 1.05f, -1.16f));
        Box(b, new Vector3(1.15f, 0.14f, 0.18f), Stone, new Vector3(-2.35f, 1.90f, -1.17f));
        foreach (float z in new[] { -0.4f, 1.4f }) Box(b, new Vector3(0.10f, 1.1f, 0.7f), Dark, new Vector3(-3.26f, 1.9f, z));
        // Firebox under the boilers with the glowing door.
        Box(b, new Vector3(2.5f, 1.05f, 2.2f), Brick, new Vector3(1.95f, 0.78f, 0.35f));
        var fire = Box(root, new Vector3(0.85f, 0.42f, 0.08f), Dark, new Vector3(1.95f, 0.78f, -0.77f));
        fire.Name = SteamModels.FireName;
        Box(b, new Vector3(1.05f, 0.09f, 0.16f), Iron, new Vector3(1.95f, 1.06f, -0.79f));
        BoilerAt(b, new Vector3(1.32f, 1.82f, 0.35f), 0.56f, 2.7f);
        BoilerAt(b, new Vector3(2.58f, 1.82f, 0.35f), 0.56f, 2.7f);
        // Steam pipe from the domes into the hall.
        Cyl(b, 0.11f, 2.9f, Copper, new Vector3(1.28f, 2.72f, 0.35f), new Vector3(0, 0, 90), 10);
        Chimney(b, 1.25f, 1.93f, 7.4f);
        Chimney(b, 2.65f, 1.93f, 6.6f);
        // Coal bunker at the front right.
        Box(b, new Vector3(1.5f, 0.62f, 0.9f), Wood, new Vector3(2.45f, 0.56f, -1.85f));
        Box(b, new Vector3(1.3f, 0.22f, 0.7f), Dark, new Vector3(2.45f, 0.84f, -1.85f), new Vector3(0, 0, 4));
        // The gear on the hall's front (turns about Z).
        Cyl(b, 0.13f, 0.5f, Iron, new Vector3(-0.85f, 2.05f, -1.30f), new Vector3(90, 0, 0), 10);
        var gear = new Node3D { Name = GearName, Position = new Vector3(-0.85f, 2.05f, -1.40f) };
        root.AddChild(gear);
        Ring(gear, 0.60f, 0.80f, Brass, Vector3.Zero, new Vector3(90, 0, 0));
        Cyl(gear, 0.20f, 0.24f, Brass, Vector3.Zero, new Vector3(90, 0, 0));
        for (int i = 0; i < 3; i++) Box(gear, new Vector3(1.36f, 0.12f, 0.09f - 0.02f * i), Brass, Vector3.Zero, new Vector3(0, 0, i * 60f));
        for (int i = 0; i < 12; i++)
        {
            float a = Mathf.Tau * i / 12;
            Box(gear, new Vector3(0.20f, 0.17f, 0.15f), Brass, new Vector3(Mathf.Cos(a) * 0.84f, Mathf.Sin(a) * 0.84f, 0), new Vector3(0, 0, Mathf.RadToDeg(a)));
        }
        // One small coil at level 1.
        Coil(b, new Vector3(-2.45f, 4.78f, 0.50f), 1.15f, 0.24f, 3);

        var two = new Node3D { Name = Level2Name, Visible = false };
        root.AddChild(two);
        BoilerAt(two, new Vector3(1.95f, 2.98f, 0.35f), 0.48f, 2.3f);
        Coil(two, new Vector3(-0.55f, 4.78f, 0.50f), 1.15f, 0.24f, 3);

        var three = new Node3D { Name = Level3Name, Visible = false };
        root.AddChild(three);
        Box(three, new Vector3(0.90f, 0.5f, 0.90f), Stone, new Vector3(-1.50f, 4.95f, 0.50f));
        Coil(three, new Vector3(-1.50f, 5.19f, 0.50f), 2.2f, 0.40f, 5);

        SteamModels.AddSmoke(root, new Vector3(1.25f, 7.6f, 1.93f));
        return root;
    }
}
