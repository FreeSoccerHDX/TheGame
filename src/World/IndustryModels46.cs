using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.46: what moves and glows on the Mechanikwerkstatt, the Hochofen, the Fabrik and the Gewächshaus (drawn in
// src/World/Rise). The nodes "Level2" and "Level3" hold the machines an upgrade adds (Refresh); gears turn, the hoist runs
// and fires burn while somebody works (Animate, called by PowerView).
public static partial class IndustryModels46
{
    const string SpinName = "Spin", SkipName = "Skip", GlowName = "Glow";
    const int MaxSpins = 4;
    static readonly string[] SpinNames = { SpinName + "0", SpinName + "1", SpinName + "2", SpinName + "3" }, LevelNames = { "", "", "Level2", "Level3" };

    static StandardMaterial3D _brass, _copper, _melt, _meltCold, _glow, _glowOff;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f, float metal = 0f) => slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough, Metallic = metal };
    static StandardMaterial3D Lit(ref StandardMaterial3D slot, Color c, float energy) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, EmissionEnabled = true, Emission = c, EmissionEnergyMultiplier = energy };

    static StandardMaterial3D Brass => Mat(ref _brass, new Color(0.80f, 0.62f, 0.27f), 0.35f, 0.75f);
    static StandardMaterial3D Copper => Mat(ref _copper, new Color(0.72f, 0.42f, 0.27f), 0.4f, 0.7f);
    static StandardMaterial3D Melt => Lit(ref _melt, new Color(1f, 0.52f, 0.14f), 2.5f);
    static StandardMaterial3D MeltCold => Mat(ref _meltCold, new Color(0.25f, 0.22f, 0.21f));
    static StandardMaterial3D Glow => Lit(ref _glow, new Color(0.45f, 0.90f, 1f), 2f);
    static StandardMaterial3D GlowOff => Mat(ref _glowOff, new Color(0.34f, 0.52f, 0.56f), 0.3f, 0.2f);

    public static bool Is(string defId) => defId is IndustryRules46.Mechanics or IndustryRules46.BlastFurnace or IndustryRules46.Factory or GreenhouseRules.Id;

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
            if (model.Part<Node3D>(LevelNames[i]) is { Visible: true } part) Spin(part, delta);
        if (model.Part<Node3D>(SkipName) is { } skip)
        {
            float s = 0.5f - 0.5f * Mathf.Cos((float)t * 0.7f); // up and down again
            skip.Position = skip.HasMeta(HighMeta) ? skip.GetMeta(LowMeta).AsVector3().Lerp(skip.GetMeta(HighMeta).AsVector3(), s) : SkipLow.Lerp(SkipHigh, s);
        }
    }

    static readonly StringName LowMeta = "low", HighMeta = "high";

    /// <summary>0.52.1: the moving parts of a blast furnace's hoist for Look48.BlastFurnaceLevels: the skip between low and high, the winch wheel.</summary>
    internal static void HoistParts(Node3D root, Vector3 low, Vector3 high, Vector3 winch)
    {
        var dir = high - low;
        var skip = new Node3D { Name = SkipName, Position = low, RotationDegrees = new Vector3(0, 0, Mathf.RadToDeg(Mathf.Atan2(dir.Y, dir.X))) };
        skip.SetMeta(LowMeta, low);
        skip.SetMeta(HighMeta, high);
        root.AddChild(skip);
        Box(skip, 0.52f, 0.34f, 0.34f, SmeltModels.Iron, 0, 0, 0);
        Box(skip, 0.42f, 0.1f, 0.24f, SmeltModels.CoalMat, 0, 0.16f, 0);
        Gear(root, 0.3f, 10, Brass, winch, 0, 1.6f, 0.09f);
    }

    /// <summary>0.52.1: a channel of a casting bed that glows while iron is cast.</summary>
    internal static void Channel(Node3D root, Vector3 size, Vector3 at) => Lamp(Box(root, size.X, size.Y, size.Z, MeltCold, at.X, at.Y, at.Z), "melt");

    static void Spin(Node3D part, double delta)
    {
        for (int i = 0; i < MaxSpins; i++)
            if (part.Part<Node3D>(SpinNames[i]) is { } gear) gear.RotateObjectLocal(Vector3.Back, (float)(delta * gear.GetMeta("speed", 1f).AsDouble()));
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

    static void Lamp(MeshInstance3D m, string kind)
    {
        m.SetMeta(GlowName, kind);
        m.MaterialOverride = kind == "melt" ? MeltCold : GlowOff;
    }

    /// <summary>A toothed wheel facing -Z. <paramref name="spin"/> 0..3 = it turns with this speed, -1 = fixed.</summary>
    internal static Node3D Gear(Node3D parent, float radius, int teeth, Material mat, Vector3 at, int spin = -1, float speed = 1f, float depth = 0.1f)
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
    internal static void Coil(Node3D parent, float x, float y, float z, float scale)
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

    // ---------------------------------------------------------------- Hochofen

    static readonly Vector3 SkipLow = new(-1.75f, 0.62f, 1.0f), SkipHigh = new(0.2f, 3.72f, 1.0f);
}
