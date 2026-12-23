using Godot;

namespace Gnomeworks.World;

// 0.49 (exploring 5): the guardians of the themed caves (data/caves.json "themes"). The trolls are the cave troll in other
// colours with ice or crystals growing on them; the spider queen and the crypt king are big relatives of the ordinary spider
// and skeleton. All of them show the ground slam and the sweep (BossSlamEvent) in time with the hit.

/// <summary>Frosttroll: blue-white skin, icicles on back and shoulders, a club of ice.</summary>
public sealed partial class FrostTrollModel : TrollModel
{
    static readonly Color Ice = new(0.72f, 0.9f, 1f), IceDark = new(0.5f, 0.72f, 0.9f);

    protected override Color SkinC => new(0.56f, 0.67f, 0.74f);
    protected override Color SkinDarkC => new(0.4f, 0.52f, 0.62f);
    protected override Color HeadC => IceDark;
    protected override Color EyesC => new(0.55f, 0.95f, 1f);

    protected override void Dress(Node3D torso, Node3D armR)
    {
        for (int i = 0; i < 7; i++)
        {
            float x = (i % 4 - 1.5f) * 0.26f, y = 1.05f - (i / 4) * 0.34f;
            Part(torso, new CylinderMesh { TopRadius = 0f, BottomRadius = 0.085f, Height = 0.42f - (i / 4) * 0.08f, RadialSegments = 5, Rings = 1 }, i % 2 == 0 ? Ice : IceDark, x, y, 0.5f,
                rotation: new Vector3(0.75f, 0f, -x * 0.6f));
        }
        for (int i = 0; i < 3; i++)
            Part(armR, new CylinderMesh { TopRadius = 0f, BottomRadius = 0.08f, Height = 0.32f, RadialSegments = 5, Rings = 1 }, Ice, (i - 1) * 0.16f, -1.02f, -1.0f - (i % 2) * 0.14f,
                rotation: new Vector3(-0.2f, 0f, -(i - 1) * 0.6f));
    }
}

/// <summary>Kristalltroll: dark violet skin, glowing crystals on back, shoulders and club.</summary>
public sealed partial class CrystalTrollModel : TrollModel
{
    static StandardMaterial3D _glow;

    protected override Color SkinC => new(0.34f, 0.28f, 0.42f);
    protected override Color SkinDarkC => new(0.24f, 0.19f, 0.31f);
    protected override Color HeadC => new(0.5f, 0.38f, 0.72f);
    protected override Color EyesC => new(0.95f, 0.6f, 1f);

    protected override void Dress(Node3D torso, Node3D armR)
    {
        _glow ??= new StandardMaterial3D
        {
            AlbedoColor = new Color(0.72f, 0.5f, 1f), Roughness = 0.15f, Metallic = 0.2f, EmissionEnabled = true, Emission = new Color(0.55f, 0.3f, 1f), EmissionEnergyMultiplier = 1.1f,
        };
        void Crystal(Node3D at, float x, float y, float z, float r, float h, Vector3 turn) =>
            Part(at, new CylinderMesh { TopRadius = r * 0.2f, BottomRadius = r, Height = h, RadialSegments = 6, Rings = 1 }, Colors.White, x, y, z, rotation: turn).MaterialOverride = _glow;
        for (int i = 0; i < 6; i++)
        {
            float x = (i % 3 - 1) * 0.32f;
            Crystal(torso, x, 1.0f - (i / 3) * 0.38f, 0.5f, 0.09f, 0.5f - (i / 3) * 0.12f, new Vector3(0.8f, 0f, -x));
        }
        for (int i = 0; i < 2; i++) Crystal(torso, (i == 0 ? -1f : 1f) * 0.62f, 1.18f, 0.05f, 0.07f, 0.34f, new Vector3(0.1f, 0f, i == 0 ? 0.6f : -0.6f));
        for (int i = 0; i < 4; i++)
        {
            float a = i * Mathf.Pi / 2f;
            Crystal(armR, Mathf.Cos(a) * 0.24f, -1.2f + Mathf.Sin(a) * 0.22f, -1.0f, 0.07f, 0.3f, new Vector3(0f, 0f, a - Mathf.Pi / 2f));
        }
    }
}

/// <summary>Spinnenkönigin: more than twice as big as a cave spider, a crown of spines on her back; rears up for the slam.</summary>
public sealed partial class SpiderQueenModel : SpiderModel
{
    const float Size = 2.5f;
    static readonly Color Spine = new(0.78f, 0.5f, 0.16f);
    Node3D _whole;

    public override float Height => 0.9f * Size + 0.25f;
    public override float ImpactPhase => 0.57f;
    protected override Color ShellC => new(0.27f, 0.14f, 0.17f);
    protected override bool HasBand => false; // a plate that size would float: marks on the shell instead
    static readonly Color Mark = new(0.75f, 0.2f, 0.1f);

    protected override void Build()
    {
        // The spider's own model on a scaled pivot: its poses keep their numbers.
        base.Build();
        _whole = new Node3D { Scale = Vector3.One * Size };
        RemoveChild(Body);
        AddChild(_whole);
        _whole.AddChild(Body);
        // Marks lying on the shell of the abdomen (an ellipsoid round (0, 0.05, 0.25)): a row over its back, spots beside it.
        foreach (var (t, side, r) in new[] { (-0.35f, 0f, 0.05f), (0.1f, 0f, 0.075f), (0.6f, 0f, 0.05f), (1.05f, 0f, 0.07f), (0.3f, 0.75f, 0.045f), (0.3f, -0.75f, 0.045f), (0.95f, 0.7f, 0.035f), (0.95f, -0.7f, 0.035f) })
        {
            float up = Mathf.Cos(t) * Mathf.Cos(side), out_ = Mathf.Sin(side), back = Mathf.Sin(t) * Mathf.Cos(side);
            Part(Body, new SphereMesh { Radius = r, Height = 2f * r, RadialSegments = 10, Rings = 5 }, Mark, out_ * 0.3f, 0.05f + up * 0.238f, 0.25f + back * 0.345f,
                rotation: new Vector3(t, 0f, -side), scale: new Vector3(1f, 0.16f, 1f));
        }
        for (int i = 0; i < 7; i++)
        {
            float a = (i - 3) * 0.42f;
            Part(Body, new CylinderMesh { TopRadius = 0f, BottomRadius = 0.03f, Height = 0.18f, RadialSegments = 5, Rings = 1 }, Spine, Mathf.Sin(a) * 0.24f, 0.05f + Mathf.Cos(a) * 0.27f, 0.32f,
                rotation: new Vector3(0.3f, 0f, -a));
        }
    }

    protected override void Pose(float dt)
    {
        base.Pose(dt);
        float a = AttackPhase;
        float rear = 0f, turn = 0f;
        if (Slamming) rear = (a < 0.42f ? Mathf.SmoothStep(0f, 0.42f, a) : a < ImpactPhase ? 1f - (a - 0.42f) / (ImpactPhase - 0.42f) * 1.15f : -0.15f * (1f - a) / (1f - ImpactPhase)) * Attack;
        if (Sweeping)
            turn = (a < 0.4f ? -0.9f * Mathf.SmoothStep(0f, 0.4f, a) : a < 0.7f ? Mathf.Lerp(-0.9f, 0.9f, (a - 0.4f) / 0.3f) : 0.9f * (1f - Mathf.SmoothStep(0.7f, 1f, a))) * Attack;
        _whole.Rotation = new Vector3(rear * 0.75f, turn, 0f);
        _whole.Position = new Vector3(0f, Mathf.Max(0f, rear) * 0.45f, 0f);
    }
}

/// <summary>Gruftkönig: a skeleton taller than a man, crown, tattered cloak and a long blade; both arms for the slam, a wide cut for the sweep.</summary>
public sealed partial class CryptKingModel : SkeletonModel
{
    const float Size = 1.6f;
    static readonly Color Gold = new(0.85f, 0.65f, 0.2f), Cloak = new(0.26f, 0.12f, 0.2f), CloakDark = new(0.18f, 0.08f, 0.14f), Blade = new(0.55f, 0.6f, 0.62f), Glow = new(0.45f, 1f, 0.55f);

    public override float Height => 1.75f * Size + 0.15f;
    public override float ImpactPhase => 0.57f;
    protected override float DeathDrop => 1.0f;
    protected override float StrideRate => Mathf.Tau / 2.1f;

    protected override void Build()
    {
        base.Build();
        var whole = new Node3D { Scale = Vector3.One * Size };
        RemoveChild(Body);
        AddChild(whole);
        whole.AddChild(Body);
        // Crown on the skull, light in the sockets.
        Part(Torso, new CylinderMesh { TopRadius = 0.135f, BottomRadius = 0.125f, Height = 0.05f, RadialSegments = 12, Rings = 1 }, Gold, 0f, 0.87f, 0f);
        for (int i = 0; i < 6; i++)
        {
            float a = i * Mathf.Tau / 6f;
            Part(Torso, new CylinderMesh { TopRadius = 0f, BottomRadius = 0.03f, Height = 0.09f, RadialSegments = 4, Rings = 1 }, Gold, Mathf.Sin(a) * 0.12f, 0.93f, Mathf.Cos(a) * 0.12f);
        }
        for (int i = 0; i < 2; i++) Part(Torso, new SphereMesh { Radius = 0.018f, Height = 0.036f, RadialSegments = 6, Rings = 3 }, Glow, (i == 0 ? -1 : 1) * 0.045f, 0.78f, -0.135f);
        // The cloak hangs from the shoulders down the back in three torn strips.
        Part(Torso, new BoxMesh { Size = new Vector3(0.46f, 0.1f, 0.2f) }, Cloak, 0f, 0.62f, 0.05f);
        for (int i = 0; i < 3; i++)
            Part(Torso, new BoxMesh { Size = new Vector3(0.155f, 1.0f - (i % 2) * 0.16f, 0.025f) }, i == 1 ? CloakDark : Cloak, (i - 1) * 0.15f, 0.12f + (i % 2) * 0.08f, 0.17f + (i % 2) * 0.012f, rotation: new Vector3(-0.1f, 0f, 0f));
        // The long blade in place of the rusty sword.
        Part(ArmR, new BoxMesh { Size = new Vector3(0.09f, 0.03f, 1.0f) }, Blade, 0f, -0.6f, -0.55f);
        Part(ArmR, new BoxMesh { Size = new Vector3(0.26f, 0.05f, 0.05f) }, Gold, 0f, -0.6f, -0.06f);
    }

    protected override void Pose(float dt)
    {
        base.Pose(dt);
        if (Slamming) ArmL.Rotation = new Vector3(ArmR.Rotation.X, 0f, 0.1f);
        if (!Sweeping) return;
        float a = AttackPhase, outward = a < 0.2f ? a / 0.2f : a < 0.8f ? 1f : (1f - a) / 0.2f;
        float turn = (a < 0.35f ? -1.4f * Mathf.SmoothStep(0f, 0.35f, a) : a < 0.48f ? -1.4f : a < 0.66f ? Mathf.Lerp(-1.4f, 1.4f, (a - 0.48f) / 0.18f) : 1.4f * (1f - Mathf.SmoothStep(0.66f, 1f, a))) * Attack;
        ArmR.Rotation = new Vector3(1.2f * outward, 0f, -0.1f);
        Torso.Rotation = new Vector3(-0.05f - 0.15f * outward, turn, 0f);
    }
}
