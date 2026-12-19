using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.46 (package A): 3D models of the Mechanikwerkstatt (4x4: a timbered house with turning gears on its gable), the Hochofen
// (5x4: a banded brick stack with a glowing tap hole and an inclined hoist) and the Fabrik (6x5: a brick hall with a saw-tooth
// roof, brass pipes and gears). Style "Gnomen-Technik": brass, gears, boilers, glowing coils. Origin at the footprint centre on
// the ground, front towards -Z. The nodes "Level2" and "Level3" hold the machines an upgrade adds (Refresh); gears turn, the
// hoist runs and fires burn while somebody works (Animate, called by PowerView).
public static class IndustryModels46
{
    const string SpinName = "Spin", SkipName = "Skip", GlowName = "Glow";
    const int MaxSpins = 4;

    static StandardMaterial3D _brass, _copper, _steel, _plaster, _glass, _melt, _meltCold, _glow, _glowOff, _boiler;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f, float metal = 0f) => slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough, Metallic = metal };
    static StandardMaterial3D Lit(ref StandardMaterial3D slot, Color c, float energy) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, EmissionEnabled = true, Emission = c, EmissionEnergyMultiplier = energy };

    static StandardMaterial3D Brass => Mat(ref _brass, new Color(0.80f, 0.62f, 0.27f), 0.35f, 0.75f);
    static StandardMaterial3D Copper => Mat(ref _copper, new Color(0.72f, 0.42f, 0.27f), 0.4f, 0.7f);
    static StandardMaterial3D Steel => Mat(ref _steel, new Color(0.62f, 0.66f, 0.71f), 0.35f, 0.7f);
    static StandardMaterial3D Boiler => Mat(ref _boiler, new Color(0.20f, 0.32f, 0.29f), 0.45f, 0.5f);
    static StandardMaterial3D Plaster => Mat(ref _plaster, new Color(0.78f, 0.71f, 0.58f));
    static StandardMaterial3D Glass => Mat(ref _glass, new Color(0.55f, 0.71f, 0.74f), 0.2f, 0.3f);
    static StandardMaterial3D Melt => Lit(ref _melt, new Color(1f, 0.52f, 0.14f), 2.5f);
    static StandardMaterial3D MeltCold => Mat(ref _meltCold, new Color(0.25f, 0.22f, 0.21f));
    static StandardMaterial3D Glow => Lit(ref _glow, new Color(0.45f, 0.90f, 1f), 2f);
    static StandardMaterial3D GlowOff => Mat(ref _glowOff, new Color(0.34f, 0.52f, 0.56f), 0.3f, 0.2f);

    public static bool Is(string defId) => defId is IndustryRules46.Mechanics or IndustryRules46.BlastFurnace or IndustryRules46.Factory;

    public static Node3D Create(string id, BuildingDef def) => id switch
    {
        IndustryRules46.Mechanics or "mechanics_workshop" => Workshop(),
        IndustryRules46.BlastFurnace or "blast_furnace" => BlastFurnace(),
        IndustryRules46.Factory or "factory" => Factory(),
        _ => null,
    };

    /// <summary>Shows the machines of the building's level.</summary>
    public static void Refresh(Node3D model, Building b)
    {
        if (model == null || !Is(b?.Def)) return;
        int level = UpgradeRules.Level(b);
        for (int i = 2; i <= UpgradeRules.MaxLevel; i++)
            if (model.GetNodeOrNull<Node3D>($"Level{i}") is { } part) part.Visible = level >= i;
    }

    /// <summary>Highest level whose machines are shown (tests).</summary>
    public static int LevelShown(Node3D model) =>
        model?.GetNodeOrNull<Node3D>("Level3")?.Visible == true ? 3 : model?.GetNodeOrNull<Node3D>("Level2")?.Visible == true ? 2 : 1;

    /// <summary>Seconds the model has been running (tests).</summary>
    public static double Ran(Node3D model) => model != null && model.HasMeta("t") ? model.GetMeta("t").AsDouble() : 0;

    /// <summary>Every frame (PowerView): fire, smoke, gears and the hoist follow the work.</summary>
    public static void Animate(Node3D model, bool working, double delta)
    {
        if (model == null) return;
        SmeltModels.Animate(model, working, delta);
        if (model.HasMeta("on") && model.GetMeta("on").AsBool() != working || !model.HasMeta("on"))
        {
            model.SetMeta("on", working);
            SetLit(model, working);
        }
        if (!working) return;
        double t = Ran(model) + delta;
        model.SetMeta("t", t);
        Spin(model, delta);
        for (int i = 2; i <= 3; i++)
            if (model.GetNodeOrNull<Node3D>($"Level{i}") is { Visible: true } part) Spin(part, delta);
        if (model.GetNodeOrNull<Node3D>(SkipName) is { } skip)
        {
            float s = 0.5f - 0.5f * Mathf.Cos((float)t * 0.7f); // up and down again
            skip.Position = SkipLow.Lerp(SkipHigh, s);
        }
    }

    static void Spin(Node3D part, double delta)
    {
        for (int i = 0; i < MaxSpins; i++)
            if (part.GetNodeOrNull<Node3D>($"{SpinName}{i}") is { } gear) gear.RotateObjectLocal(Vector3.Back, (float)(delta * gear.GetMeta("speed", 1f).AsDouble()));
    }

    static void SetLit(Node node, bool on)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is MeshInstance3D m && m.HasMeta(GlowName)) m.MaterialOverride = m.GetMeta(GlowName).AsString() == "melt" ? on ? Melt : MeltCold : on ? Glow : GlowOff;
            SetLit(child, on);
        }
    }

    // ---------------------------------------------------------------- parts

    static MeshInstance3D Box(Node3D p, float w, float h, float d, Material m, float x, float y, float z, Vector3? rot = null) =>
        SmeltModels.Box(p, new Vector3(w, h, d), m, new Vector3(x, y, z), rot);

    static MeshInstance3D Cyl(Node3D p, float top, float bottom, float h, Material m, float x, float y, float z, Vector3? rot = null, int sides = 12) =>
        SmeltModels.Cyl(p, top, bottom, h, m, new Vector3(x, y, z), rot, sides);

    static Node3D Level(Node3D root, int level)
    {
        var part = new Node3D { Name = $"Level{level}", Visible = false };
        root.AddChild(part);
        return part;
    }

    static void Lamp(MeshInstance3D m, string kind)
    {
        m.SetMeta(GlowName, kind);
        m.MaterialOverride = kind == "melt" ? MeltCold : GlowOff;
    }

    /// <summary>A toothed wheel facing -Z. <paramref name="spin"/> 0..3 = it turns with this speed, -1 = fixed.</summary>
    static Node3D Gear(Node3D parent, float radius, int teeth, Material mat, Vector3 at, int spin = -1, float speed = 1f, float depth = 0.1f)
    {
        var g = new Node3D { Position = at };
        if (spin >= 0)
        {
            g.Name = $"{SpinName}{spin}";
            g.SetMeta("speed", speed);
        }
        parent.AddChild(g);
        var lie = new Vector3(90, 0, 0);
        g.AddChild(new MeshInstance3D { Mesh = new TorusMesh { InnerRadius = radius * 0.68f, OuterRadius = radius, Rings = 24, RingSegments = 6 }, MaterialOverride = mat, RotationDegrees = lie });
        for (int i = 0; i < 2; i++) Box(g, radius * 1.7f, radius * 0.16f, depth * (0.5f - 0.15f * i), mat, 0, 0, 0, new Vector3(0, 0, i * 90));
        Cyl(g, radius * 0.24f, radius * 0.24f, depth * 1.5f, SmeltModels.Iron, 0, 0, 0, lie, 10);
        float w = Mathf.Pi * radius / teeth;
        for (int i = 0; i < teeth; i++)
        {
            float a = Mathf.Tau * i / teeth;
            Box(g, radius * 0.2f, w, depth * 0.8f, mat, Mathf.Cos(a) * radius * 1.02f, Mathf.Sin(a) * radius * 1.02f, 0, new Vector3(0, 0, Mathf.RadToDeg(a)));
        }
        return g;
    }

    /// <summary>A copper coil on a post with glowing rings.</summary>
    static void Coil(Node3D parent, float x, float y, float z, float scale)
    {
        Cyl(parent, 0.14f * scale, 0.2f * scale, 0.2f * scale, SmeltModels.Iron, x, y + 0.1f * scale, z);
        Cyl(parent, 0.09f * scale, 0.09f * scale, 1.1f * scale, Copper, x, y + 0.72f * scale, z);
        for (int i = 0; i < 4; i++)
        {
            float r = (0.27f - 0.035f * i) * scale;
            var ring = new MeshInstance3D { Mesh = new TorusMesh { InnerRadius = r - 0.055f * scale, OuterRadius = r, Rings = 18, RingSegments = 6 }, Position = new Vector3(x, y + (0.38f + 0.24f * i) * scale, z) };
            parent.AddChild(ring);
            Lamp(ring, "coil");
        }
        parent.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.15f * scale, Height = 0.3f * scale, RadialSegments = 12, Rings = 6 }, MaterialOverride = Brass, Position = new Vector3(x, y + 1.38f * scale, z) });
    }

    // ---------------------------------------------------------------- Mechanikwerkstatt

    static Node3D Workshop()
    {
        var root = new Node3D();
        Box(root, 3.8f, 0.1f, 3.7f, SmeltModels.StoneDark, 0, 0.05f, 0.05f);
        // House: plaster between dark timber on a brick foot, the gable to the front.
        const float front = -0.45f, back = 1.75f, mid = 0.65f, slope = 34.5f;
        Box(root, 3.2f, 2.2f, 2.2f, Plaster, 0, 1.2f, mid);
        Box(root, 3.3f, 0.5f, 2.3f, SmeltModels.Brick, 0, 0.34f, mid);
        foreach (float x in new[] { -1.6f, 1.6f })
            foreach (float z in new[] { front, back }) Box(root, 0.22f, 2.24f, 0.22f, SmeltModels.WoodDark, x, 1.21f, z);
        Box(root, 3.0f, 0.16f, 0.12f, SmeltModels.WoodDark, 0, 2.2f, front - 0.03f);
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.12f, 1.6f, 0.08f, SmeltModels.WoodDark, s * 0.64f, 1.36f, front - 0.02f);
            Box(root, 0.5f, 0.5f, 0.06f, SmeltModels.WoodDark, s * 1.08f, 1.35f, front - 0.01f);
            Box(root, 0.38f, 0.38f, 0.06f, Glass, s * 1.08f, 1.35f, front - 0.03f);
        }
        root.AddChild(new MeshInstance3D { Mesh = new PrismMesh { Size = new Vector3(3.1f, 1.06f, 2.16f) }, MaterialOverride = Plaster, Position = new Vector3(0, 2.83f, mid) });
        foreach (float s in new[] { -1f, 1f }) Box(root, 2.25f, 0.12f, 2.7f, SmeltModels.Roof, s * 0.925f, 2.86f, mid, new Vector3(0, 0, -s * slope));
        Box(root, 0.24f, 0.16f, 2.8f, SmeltModels.WoodDark, 0, 3.53f, mid);
        SmeltModels.Door(root, front - 0.05f, 0.95f, 1.75f);
        // Gears that mesh on the gable, driven by a shaft from the house.
        const float gz = front - 0.4f;
        Cyl(root, 0.05f, 0.05f, 0.5f, SmeltModels.Iron, 0, 2.72f, gz + 0.24f, new Vector3(90, 0, 0), 8);
        Cyl(root, 0.04f, 0.04f, 0.5f, SmeltModels.Iron, 0.74f, 2.45f, gz + 0.24f, new Vector3(90, 0, 0), 8);
        Gear(root, 0.5f, 14, Brass, new Vector3(0, 2.72f, gz), 0, 0.8f, 0.14f);
        Gear(root, 0.27f, 8, SmeltModels.Iron, new Vector3(0.74f, 2.45f, gz), 1, -1.45f, 0.07f); // meshing gears are thinner: no faces in one plane
        // Workbench with finished gears on the left.
        Box(root, 1.05f, 0.08f, 0.6f, SmeltModels.Wood, -1.25f, 0.86f, -1.25f);
        foreach (float x in new[] { -1.68f, -0.82f }) Box(root, 0.1f, 0.72f, 0.48f, SmeltModels.WoodDark, x, 0.46f, -1.25f);
        Gear(root, 0.2f, 9, Brass, new Vector3(-1.45f, 0.95f, -1.25f), depth: 0.07f).RotationDegrees = new Vector3(90, 0, 0);
        Gear(root, 0.14f, 8, Steel, new Vector3(-1.0f, 0.95f, -1.15f), depth: 0.07f).RotationDegrees = new Vector3(90, 20, 0);
        Box(root, 0.18f, 0.14f, 0.24f, SmeltModels.Iron, -0.95f, 0.97f, -1.42f);
        // Crate of iron bars on the right.
        Box(root, 0.8f, 0.34f, 0.5f, SmeltModels.Wood, 1.2f, 0.28f, -1.5f);
        for (int i = 0; i < 4; i++) Box(root, 0.12f, 0.1f, 0.4f, SmeltModels.Iron, 0.93f + i * 0.18f, 0.5f + (i % 2) * 0.02f, -1.5f);

        // Level 2: a third gear and a pillar drill under a small roof on the right.
        var two = Level(root, 2);
        Cyl(two, 0.04f, 0.04f, 0.5f, SmeltModels.Iron, -0.74f, 2.45f, gz + 0.24f, new Vector3(90, 0, 0), 8);
        Gear(two, 0.27f, 8, Copper, new Vector3(-0.74f, 2.45f, gz), 0, -1.45f, 0.07f);
        Box(two, 0.5f, 0.1f, 0.42f, SmeltModels.Iron, 1.3f, 0.16f, -0.86f);
        Cyl(two, 0.06f, 0.06f, 1.5f, Steel, 1.42f, 0.95f, -0.78f, null, 8);
        Box(two, 0.42f, 0.24f, 0.22f, Boiler, 1.28f, 1.62f, -0.86f);
        Cyl(two, 0.03f, 0.05f, 0.5f, Steel, 1.14f, 1.26f, -0.86f, null, 8);
        Box(two, 0.36f, 0.06f, 0.32f, Brass, 1.2f, 0.82f, -0.86f);
        // Level 3: a brass boiler behind a cupola on the roof.
        var three = Level(root, 3);
        Box(three, 0.8f, 0.6f, 0.8f, SmeltModels.Wood, 0, 3.72f, 0.85f);
        root.MoveChild(three, -1);
        three.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.42f, Height = 0.42f, RadialSegments = 14, Rings = 5, IsHemisphere = true }, MaterialOverride = Brass, Position = new Vector3(0, 4.04f, 0.85f) });
        Cyl(three, 0.03f, 0.05f, 0.5f, SmeltModels.Iron, 0, 4.66f, 0.85f, null, 8);
        Gear(three, 0.24f, 9, Brass, new Vector3(0, 3.76f, 0.38f), 1, 1.2f, 0.08f);
        return root;
    }

    // ---------------------------------------------------------------- Hochofen

    static readonly Vector3 SkipLow = new(-1.75f, 0.62f, 1.0f), SkipHigh = new(0.2f, 3.72f, 1.0f);

    static Node3D BlastFurnace()
    {
        var root = new Node3D();
        Box(root, 4.8f, 0.08f, 3.7f, SmeltModels.StoneDark, 0, 0.04f, 0.05f);
        // The stack: a stone hearth, a tapered brick body with iron bands and a brass throat.
        const float kx = 1.15f, kz = 0.55f;
        Cyl(root, 1.14f, 1.24f, 0.7f, SmeltModels.Stone, kx, 0.43f, kz, null, 16);
        Cyl(root, 0.72f, 1.06f, 3.0f, SmeltModels.Brick, kx, 2.26f, kz, null, 16);
        foreach (var (y, r) in new[] { (1.1f, 1.06f), (1.95f, 0.96f), (2.8f, 0.87f) }) Cyl(root, r - 0.01f, r + 0.01f, 0.11f, SmeltModels.Iron, kx, y, kz, null, 16);
        Cyl(root, 0.94f, 0.80f, 0.34f, Brass, kx, 3.9f, kz, null, 16);
        Cyl(root, 0.42f, 0.5f, 0.7f, SmeltModels.Iron, kx, 4.4f, kz, null, 12);
        Cyl(root, 0.5f, 0.5f, 0.12f, SmeltModels.Iron, kx, 4.79f, kz, null, 12);
        SteamModels.AddSmoke(root, new Vector3(kx, 4.9f, kz));
        // Tap hole with the runner and the casting bed.
        Box(root, 0.95f, 0.95f, 0.5f, SmeltModels.StoneDark, kx, 0.56f, kz - 1.05f);
        Box(root, 1.1f, 0.14f, 0.62f, SmeltModels.Stone, kx, 1.1f, kz - 1.05f);
        var fire = Box(root, 0.46f, 0.5f, 0.06f, SmeltModels.CoalMat, kx, 0.46f, kz - 1.32f);
        fire.Name = SteamModels.FireName;
        root.AddChild(new OmniLight3D { Name = SmeltModels.LightName, Position = new Vector3(kx, 0.8f, kz - 1.8f), LightColor = new Color(1f, 0.55f, 0.2f), OmniRange = 4.5f, LightEnergy = 1.7f, Visible = false });
        Box(root, 0.95f, 0.14f, 0.82f, SmeltModels.Stone, kx, 0.16f, -1.28f);
        for (int i = 0; i < 3; i++) Lamp(Box(root, 0.18f, 0.04f, 0.62f, MeltCold, kx - 0.27f + i * 0.27f, 0.24f, -1.28f), "melt");
        // Inclined hoist: two rails on trestles from the ground to the throat, a skip runs on them.
        Vector3 dir = SkipHigh - SkipLow, centre = (SkipLow + SkipHigh) / 2;
        float angle = Mathf.RadToDeg(Mathf.Atan2(dir.Y, dir.X));
        foreach (float z in new[] { -0.2f, 0.2f }) Box(root, dir.Length() + 0.5f, 0.09f, 0.08f, SmeltModels.WoodDark, centre.X + 0.14f, centre.Y - 0.24f, centre.Z + z, new Vector3(0, 0, angle));
        foreach (var (x, h) in new[] { (-1.2f, 1.1f), (-0.45f, 2.3f) })
        {
            foreach (float z in new[] { -0.3f, 0.3f }) Box(root, 0.12f, h, 0.12f, SmeltModels.Wood, x, 0.08f + h / 2, SkipLow.Z + z);
            Box(root, 0.1f, 0.1f, 0.74f, SmeltModels.Wood, x, h - 0.02f, SkipLow.Z);
        }
        var skip = new Node3D { Name = SkipName, Position = SkipLow, RotationDegrees = new Vector3(0, 0, angle) };
        root.AddChild(skip);
        Box(skip, 0.52f, 0.3f, 0.34f, SmeltModels.Iron, 0, 0.02f, 0);
        Box(skip, 0.42f, 0.1f, 0.24f, SmeltModels.CoalMat, 0, 0.16f, 0);
        // Winch that pulls it.
        Box(root, 0.5f, 0.5f, 0.5f, SmeltModels.Wood, -2.05f, 0.34f, 0.1f);
        Gear(root, 0.32f, 10, Brass, new Vector3(-2.05f, 0.72f, -0.24f), 0, 1.6f, 0.09f);
        // Coal heap, bars and finished steel at the front left.
        for (int i = 0; i < 9; i++)
        {
            float a = i * 2.4f, r = i == 0 ? 0 : 0.12f + 0.035f * i;
            Box(root, 0.26f, 0.22f, 0.24f, SmeltModels.CoalMat, -1.75f + r * Mathf.Cos(a), 0.36f - 0.022f * i, -1.2f + 0.6f * r * Mathf.Sin(a), new Vector3(20 * i, 37 * i, 0));
        }
        for (int row = 0; row < 3; row++)
            for (int i = 0; i < 4 - row; i++) Box(root, 0.17f, 0.11f, 0.6f, Steel, -0.75f + i * 0.2f + row * 0.1f, 0.145f + row * 0.125f, -1.3f);

        // Level 2: a hot-blast stove with its pipe into the stack.
        var two = Level(root, 2);
        Stove(two, -0.55f, 0.0f);
        Cyl(two, 0.1f, 0.1f, 0.95f, Copper, 0.1f, 1.45f, 0.12f, new Vector3(0, 0, 90), 10);
        // Level 3: a second one, a brass crown and a pressure gauge.
        var three = Level(root, 3);
        Stove(three, -1.25f, 0.0f);
        Cyl(three, 0.09f, 0.09f, 0.7f, Copper, -0.9f, 1.85f, 0.0f, new Vector3(0, 0, 90), 10);
        Cyl(three, 1.02f, 1.02f, 0.16f, Brass, kx, 2.38f, kz, null, 20);
        Cyl(three, 0.2f, 0.2f, 0.1f, Brass, kx, 1.45f, kz - 1.06f, new Vector3(90, 0, 0), 14);
        Cyl(three, 0.15f, 0.15f, 0.06f, Plaster, kx, 1.45f, kz - 1.1f, new Vector3(90, 0, 0), 14);
        return root;
    }

    static void Stove(Node3D p, float x, float z)
    {
        Cyl(p, 0.27f, 0.3f, 1.9f, Boiler, x, 1.02f, z, null, 12);
        foreach (float y in new[] { 0.5f, 1.2f, 1.8f }) Cyl(p, 0.32f, 0.32f, 0.07f, Brass, x, y, z, null, 12);
        p.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.265f, Height = 0.3f, RadialSegments = 12, Rings = 4, IsHemisphere = true }, MaterialOverride = Brass, Position = new Vector3(x, 1.98f, z) });
    }

    // ---------------------------------------------------------------- Fabrik

    static Node3D Factory()
    {
        var root = new Node3D();
        Box(root, 5.8f, 0.1f, 4.7f, SmeltModels.StoneDark, 0, 0.05f, 0.05f);
        // Brick hall on a stone foot, pillars between tall windows.
        const float front = -0.9f, back = 2.1f, mid = (front + back) / 2, depth = back - front, top = 2.7f;
        Box(root, 5.2f, top - 0.1f, depth, SmeltModels.Brick, 0, 0.1f + (top - 0.1f) / 2, mid);
        Box(root, 5.32f, 0.42f, depth + 0.12f, SmeltModels.Stone, 0, 0.3f, mid);
        Box(root, 5.36f, 0.18f, depth + 0.16f, SmeltModels.StoneDark, 0, top - 0.04f, mid);
        foreach (float x in new[] { -2.5f, -0.95f, 0.95f, 2.5f }) Box(root, 0.24f, top - 0.24f, 0.14f, SmeltModels.StoneDark, x, (top - 0.04f) / 2 + 0.02f, front - 0.05f);
        foreach (float x in new[] { -1.72f, 1.72f })
        {
            Box(root, 1.1f, 1.3f, 0.08f, SmeltModels.Iron, x, 1.45f, front - 0.02f);
            for (int i = 0; i < 3; i++)
                for (int k = 0; k < 2; k++) Box(root, 0.28f, 0.54f, 0.06f, Glass, x - 0.34f + i * 0.34f, 1.15f + k * 0.6f, front - 0.05f);
        }
        // Gate: two wooden leaves in an iron frame.
        Box(root, 1.5f, 1.9f, 0.1f, SmeltModels.Iron, 0, 1.06f, front - 0.04f);
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.64f, 1.72f, 0.08f, SmeltModels.Wood, s * 0.34f, 0.98f, front - 0.08f);
            foreach (float y in new[] { 0.5f, 1.45f }) Box(root, 0.6f, 0.09f, 0.05f, SmeltModels.Iron, s * 0.34f, y, front - 0.13f);
        }
        // Saw-tooth roof: three sheds, each with a glass side to the left.
        for (int i = 0; i < 3; i++)
        {
            float x = -1.74f + i * 1.74f;
            Box(root, 0.1f, 0.78f, depth - 0.14f, SmeltModels.Iron, x - 0.8f, top + 0.4f, mid);
            for (int k = 0; k < 4; k++) Box(root, 0.06f, 0.56f, 0.58f, Glass, x - 0.85f, top + 0.42f, front + 0.42f + k * 0.72f);
            Box(root, 1.86f, 0.1f, depth + 0.1f, SmeltModels.Roof, x + 0.08f, top + 0.44f, mid, new Vector3(0, 0, -25f));
            foreach (float z in new[] { front + 0.1f, back - 0.1f })
                Box(root, 1.5f, 0.42f, 0.1f, SmeltModels.Brick, x - 0.02f, top + 0.2f, z);
        }
        // Chimney at the back right.
        Cyl(root, 0.24f, 0.36f, 3.0f, SmeltModels.Brick, 2.15f, 4.2f, 1.6f, null, 12);
        Cyl(root, 0.32f, 0.32f, 0.16f, Brass, 2.15f, 5.7f, 1.6f, null, 12);
        SteamModels.AddSmoke(root, new Vector3(2.15f, 5.85f, 1.6f));
        // Gears above the gate, driven from inside.
        const float gz = front - 0.26f;
        Cyl(root, 0.05f, 0.05f, 0.3f, SmeltModels.Iron, -0.3f, 2.5f, gz + 0.12f, new Vector3(90, 0, 0), 8);
        Cyl(root, 0.05f, 0.05f, 0.3f, SmeltModels.Iron, 0.46f, 2.62f, gz + 0.12f, new Vector3(90, 0, 0), 8);
        Gear(root, 0.46f, 13, Brass, new Vector3(-0.3f, 2.5f, gz), 0, 0.9f, 0.14f);
        Gear(root, 0.28f, 8, SmeltModels.Iron, new Vector3(0.46f, 2.62f, gz), 1, -1.45f, 0.07f);
        // Brass pipe along the front and down the left corner.
        Cyl(root, 0.07f, 0.07f, 1.75f, Brass, -1.72f, 2.36f, front - 0.2f, new Vector3(0, 0, 90), 10);
        Cyl(root, 0.07f, 0.07f, 2.2f, Brass, -2.62f, 1.22f, front - 0.2f, null, 10);
        // Conveyor with goods at the front right, crates at the front left.
        Box(root, 1.7f, 0.08f, 0.5f, SmeltModels.CoalMat, 1.75f, 0.62f, -1.65f);
        foreach (float x in new[] { 1.05f, 2.45f }) Box(root, 0.1f, 0.5f, 0.42f, SmeltModels.Iron, x, 0.34f, -1.65f);
        foreach (float z in new[] { -1.93f, -1.37f }) Box(root, 1.8f, 0.12f, 0.05f, Brass, 1.75f, 0.64f, z);
        Gear(root, 0.16f, 8, Brass, new Vector3(1.3f, 0.71f, -1.65f), depth: 0.07f).RotationDegrees = new Vector3(90, 0, 0);
        Box(root, 0.16f, 0.1f, 0.3f, Steel, 1.75f, 0.72f, -1.65f);
        Gear(root, 0.16f, 8, Steel, new Vector3(2.2f, 0.71f, -1.65f), depth: 0.07f).RotationDegrees = new Vector3(90, 15, 0);
        Box(root, 0.6f, 0.5f, 0.5f, SmeltModels.Wood, -2.2f, 0.36f, -1.7f);
        Box(root, 0.5f, 0.42f, 0.46f, SmeltModels.Wood, -1.55f, 0.32f, -1.66f, new Vector3(0, 14, 0));
        Box(root, 0.64f, 0.06f, 0.54f, SmeltModels.WoodDark, -2.2f, 0.65f, -1.7f);
        // A coil lamp beside the gate glows while the hall works.
        Coil(root, -0.98f, 0.1f, -1.5f, 0.75f);

        // Level 2: a boiler at the right wall side of the roof and a third gear.
        var two = Level(root, 2);
        Gear(two, 0.28f, 8, Copper, new Vector3(-1.04f, 2.62f, gz), 0, -1.45f, 0.07f);
        Cyl(two, 0.05f, 0.05f, 0.3f, SmeltModels.Iron, -1.04f, 2.62f, gz + 0.12f, new Vector3(90, 0, 0), 8);
        Cyl(two, 0.2f, 0.3f, 2.4f, SmeltModels.Brick, 1.3f, 4.2f, 1.6f, null, 12);
        Cyl(two, 0.28f, 0.28f, 0.14f, Brass, 1.3f, 5.42f, 1.6f, null, 12);
        // Level 3: two big coils on the roof.
        var three = Level(root, 3);
        foreach (float x in new[] { -2.1f, -0.35f })
        {
            Box(three, 0.6f, 0.7f, 0.6f, SmeltModels.Iron, x, top + 0.75f, 1.2f);
            Coil(three, x, top + 1.1f, 1.2f, 1.15f);
        }
        return root;
    }
}
