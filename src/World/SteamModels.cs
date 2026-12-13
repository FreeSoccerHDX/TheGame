using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 3D model of the steam engine (0.16, "Dampfmaschine", src/Net/GameAuthority.Industry.cs): a 3×2 stone base with a
// riveted boiler along X, a brick firebox with a glowing door at the front-left, a tall chimney at the back-right,
// a piston cylinder and a big flywheel on the right side, and a pile of logs. Same conventions as BuildingModels:
// origin at the footprint centre on the ground, front towards −Z. PowerView calls Animate every frame: while the
// engine runs (Building.Power) the flywheel turns, the fire glows and smoke puffs rise from the chimney.
public static class SteamModels
{
    const string WheelName = "Flywheel", SmokeName = "Smoke";
    public const string FireName = "Fire"; // 0.39: shared with SmeltModels

    static StandardMaterial3D _stone, _brick, _iron, _boiler, _brass, _wood, _bark, _smoke, _fireOn, _fireOff;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.85f, float metal = 0f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough, Metallic = metal };

    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.50f, 0.49f, 0.46f));
    static StandardMaterial3D Brick => Mat(ref _brick, new Color(0.55f, 0.27f, 0.20f));
    static StandardMaterial3D Iron => Mat(ref _iron, new Color(0.22f, 0.22f, 0.25f), 0.5f, 0.6f);
    static StandardMaterial3D Boiler => Mat(ref _boiler, new Color(0.20f, 0.30f, 0.26f), 0.45f, 0.5f);
    static StandardMaterial3D Brass => Mat(ref _brass, new Color(0.78f, 0.62f, 0.28f), 0.35f, 0.8f);
    static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.55f, 0.37f, 0.21f));
    static StandardMaterial3D Bark => Mat(ref _bark, new Color(0.30f, 0.20f, 0.13f));
    static StandardMaterial3D SmokeMat => _smoke ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(0.82f, 0.82f, 0.84f, 0.55f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        ShadingMode = BaseMaterial3D.ShadingModeEnum.PerPixel, Roughness = 1f,
    };
    static StandardMaterial3D FireOn => _fireOn ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(1f, 0.55f, 0.15f), EmissionEnabled = true, Emission = new Color(1f, 0.45f, 0.1f), EmissionEnergyMultiplier = 3f,
    };
    static StandardMaterial3D FireOff => Mat(ref _fireOff, new Color(0.12f, 0.1f, 0.09f));

    /// <summary>Model of the steam engine id, or null.</summary>
    public static Node3D Create(string id, BuildingDef def) => id is "building.steam_engine" or "steam_engine" ? Engine() : null;

    /// <summary>The flywheel of a steam engine model turns (tests).</summary>
    public static bool Running(Node3D buildingNode) =>
        buildingNode?.GetNodeOrNull<Node3D>("Model")?.GetNodeOrNull<Node3D>(SmokeName)?.Visible == true;

    /// <summary>Every frame (PowerView): flywheel, fire and smoke follow the engine's state.</summary>
    public static void Animate(Node3D model, bool running, double delta)
    {
        if (model == null) return;
        if (running && model.GetNodeOrNull<Node3D>(WheelName) is { } wheel) wheel.RotateX((float)delta * 3.2f);
        if (model.GetNodeOrNull<MeshInstance3D>(FireName) is { } fire) fire.MaterialOverride = running ? FireOn : FireOff;
        if (model.GetNodeOrNull<Node3D>(SmokeName) is not { } smoke) return;
        smoke.Visible = running;
        if (!running) return;
        foreach (var child in smoke.GetChildren())
        {
            if (child is not Node3D puff) continue;
            var p = puff.Position;
            p.Y += (float)delta * 0.9f;
            p.X += (float)delta * 0.15f;
            if (p.Y > 2.4f) p = new Vector3(0, 0, 0);
            puff.Position = p;
            float s = 0.5f + p.Y * 0.55f;
            puff.Scale = new Vector3(s, s, s);
        }
    }

    static MeshInstance3D Box(Node3D parent, Vector3 size, Material mat, Vector3 pos, Vector3? rotDeg = null)
    {
        var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat, Position = pos };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        parent.AddChild(mi);
        return mi;
    }

    static MeshInstance3D Cyl(Node3D parent, float radius, float length, Material mat, Vector3 pos, Vector3 rotDeg, int sides = 12, float top = -1)
    {
        var mi = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = top < 0 ? radius : top, BottomRadius = radius, Height = length, RadialSegments = sides, Rings = 1 },
            MaterialOverride = mat,
            Position = pos,
            RotationDegrees = rotDeg,
        };
        parent.AddChild(mi);
        return mi;
    }

    static Node3D Engine()
    {
        var root = new Node3D();
        // Stone base 3×2.
        Box(root, new Vector3(2.95f, 0.25f, 1.95f), Stone, new Vector3(0, 0.125f, 0));
        // Brick firebox (left) with the fire door at the front.
        Box(root, new Vector3(0.9f, 1.3f, 1.4f), Brick, new Vector3(-0.95f, 0.25f + 0.65f, 0.05f));
        var fire = Box(root, new Vector3(0.42f, 0.36f, 0.04f), FireOff, new Vector3(-0.95f, 0.65f, -0.67f));
        fire.Name = FireName;
        Box(root, new Vector3(0.5f, 0.06f, 0.06f), Iron, new Vector3(-0.95f, 0.87f, -0.69f));
        // Boiler along X on cradles, with rivet bands and a brass dome.
        Cyl(root, 0.55f, 1.9f, Boiler, new Vector3(0.25f, 1.05f, 0.05f), new Vector3(0, 0, 90), 16);
        foreach (float x in new[] { -0.5f, 0.25f, 1.0f })
            Cyl(root, 0.57f, 0.06f, Iron, new Vector3(x, 1.05f, 0.05f), new Vector3(0, 0, 90), 16);
        foreach (float x in new[] { -0.3f, 0.8f })
            Box(root, new Vector3(0.18f, 0.5f, 0.9f), Stone, new Vector3(x, 0.5f, 0.05f));
        Cyl(root, 0.18f, 0.3f, Brass, new Vector3(0.35f, 1.7f, 0.05f), Vector3.Zero, 10, 0.1f);
        // Chimney at the back right.
        Cyl(root, 0.2f, 2.4f, Iron, new Vector3(1.05f, 1.45f + 1.2f, 0.55f), Vector3.Zero, 10);
        Cyl(root, 0.27f, 0.14f, Iron, new Vector3(1.05f, 3.85f, 0.55f), Vector3.Zero, 10);
        // Piston cylinder and rod on top towards the flywheel.
        Cyl(root, 0.14f, 0.7f, Brass, new Vector3(0.8f, 1.72f, -0.35f), new Vector3(0, 0, 90), 10);
        Box(root, new Vector3(0.55f, 0.05f, 0.05f), Iron, new Vector3(1.3f, 1.72f, -0.35f));
        // Flywheel on the right side (turns about X).
        var wheel = new Node3D { Name = WheelName, Position = new Vector3(1.38f, 1.05f, -0.35f) };
        root.AddChild(wheel);
        var rim = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.62f, OuterRadius = 0.72f, Rings = 24, RingSegments = 8 },
            MaterialOverride = Iron,
            RotationDegrees = new Vector3(0, 0, 90),
        };
        wheel.AddChild(rim);
        for (int i = 0; i < 6; i++)
            Box(wheel, new Vector3(0.06f, 1.28f, 0.07f), Iron, Vector3.Zero, new Vector3(i * 30f, 0, 0));
        Cyl(wheel, 0.12f, 0.16f, Brass, Vector3.Zero, new Vector3(0, 0, 90), 10);
        Box(root, new Vector3(0.12f, 0.8f, 0.12f), Stone, new Vector3(1.38f, 0.4f, -0.35f));
        // Logs at the front left.
        for (int i = 0; i < 3; i++)
            Cyl(root, 0.12f, 0.8f, Bark, new Vector3(-0.55f + i * 0.26f, 0.37f, -0.82f), new Vector3(0, 0, 90), 8);
        Cyl(root, 0.12f, 0.8f, Bark, new Vector3(-0.42f, 0.58f, -0.82f), new Vector3(0, 0, 90), 8);
        Box(root, new Vector3(0.3f, 0.04f, 0.3f), Wood, new Vector3(-1.2f, 0.27f, -0.8f));
        // Smoke puffs above the chimney (visible while running).
        AddSmoke(root, new Vector3(1.05f, 4.0f, 0.55f));
        return root;
    }

    /// <summary>Smoke puffs at a chimney top, moved by <see cref="Animate"/> (0.39: also the Schmelze and the Köhlerei).</summary>
    public static void AddSmoke(Node3D root, Vector3 at)
    {
        var smoke = new Node3D { Name = SmokeName, Position = at, Visible = false };
        root.AddChild(smoke);
        for (int i = 0; i < 4; i++)
        {
            var puff = new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = 0.22f, Height = 0.44f, RadialSegments = 8, Rings = 4 },
                MaterialOverride = SmokeMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Position = new Vector3(0.05f * i, i * 0.6f, 0),
            };
            smoke.AddChild(puff);
        }
    }
}
