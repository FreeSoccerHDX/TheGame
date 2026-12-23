using Godot;

namespace Gnomeworks.World;

/// <summary>0.16: models of the cave creatures (data/enemies.json kinds "bat", "spider", "skeleton", "cave_troll").</summary>
public static class CaveEnemyModels
{
    /// <summary>The model of a cave kind, or null for other kinds.</summary>
    public static EnemyModel For(string kind) => kind switch
    {
        "bat" => new BatModel(),
        "spider" => new SpiderModel(),
        "skeleton" => new SkeletonModel(),
        "cave_troll" => new TrollModel(),
        "cave_troll_ice" => new FrostTrollModel(), // 0.49 (CaveBossModels49.cs)
        "cave_troll_crystal" => new CrystalTrollModel(),
        "spider_queen" => new SpiderQueenModel(),
        "crypt_king" => new CryptKingModel(),
        _ => null,
    };
}

/// <summary>A big cave bat that flutters at head height; dives at the target to bite.</summary>
public partial class BatModel : EnemyModel
{
    static readonly Color Fur = new(0.22f, 0.18f, 0.17f), Wing = new(0.32f, 0.24f, 0.24f), EyeC = new(1f, 0.35f, 0.2f);
    Node3D _wingL, _wingR;

    public override float Height => 1.9f;
    protected override float DeathDrop => 1.2f;

    protected override void Build()
    {
        Body = Pivot(this, 0f, 1.4f, 0f);
        Part(Body, new SphereMesh { Radius = 0.16f, Height = 0.36f, RadialSegments = 10, Rings = 5 }, Fur, 0f, 0f, 0f, scale: new Vector3(1f, 0.9f, 1.25f));
        Part(Body, new SphereMesh { Radius = 0.1f, Height = 0.2f, RadialSegments = 8, Rings = 4 }, Fur, 0f, 0.06f, -0.2f);
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            Part(Body, new CylinderMesh { TopRadius = 0f, BottomRadius = 0.04f, Height = 0.12f, RadialSegments = 4, Rings = 1 }, Fur, side * 0.05f, 0.17f, -0.2f);
            Part(Body, new SphereMesh { Radius = 0.02f, Height = 0.04f, RadialSegments = 6, Rings = 3 }, EyeC, side * 0.045f, 0.08f, -0.29f);
        }
        _wingL = Pivot(Body, -0.12f, 0.02f, 0f);
        Part(_wingL, new BoxMesh { Size = new Vector3(0.55f, 0.02f, 0.3f) }, Wing, -0.28f, 0f, 0.03f);
        _wingR = Pivot(Body, 0.12f, 0.02f, 0f);
        Part(_wingR, new BoxMesh { Size = new Vector3(0.55f, 0.02f, 0.3f) }, Wing, 0.28f, 0f, 0.03f);
    }

    protected override void Pose(float dt)
    {
        float flap = Mathf.Sin(Time * 18f) * 0.7f;
        _wingL.Rotation = new Vector3(0f, 0f, flap);
        _wingR.Rotation = new Vector3(0f, 0f, -flap);
        float dive = Attack > 0.01f ? Mathf.Sin(AttackPhase * Mathf.Pi) * 0.5f * Attack : 0f;
        Body.Position = new Vector3(0f, 1.4f + Mathf.Sin(Time * 3f) * 0.12f - dive, -dive * 0.5f);
    }
}

/// <summary>A cave spider (about a metre across): round abdomen, eight bent legs, red eyes; lunges to bite.</summary>
public partial class SpiderModel : EnemyModel
{
    static readonly Color EyeC = new(0.9f, 0.1f, 0.1f);
    protected virtual Color ShellC => new(0.16f, 0.14f, 0.13f);
    protected virtual bool HasBand => true;
    protected virtual Color BandC => new(0.5f, 0.32f, 0.12f);
    readonly Node3D[] _legs = new Node3D[8];

    public override float Height => 0.9f;
    protected override float DeathDrop => 0.2f;
    protected override float StrideRate => Mathf.Tau / 0.7f;

    protected override void Build()
    {
        var (Shell, Band) = (ShellC, BandC);
        Body = Pivot(this, 0f, 0.42f, 0f);
        Part(Body, new SphereMesh { Radius = 0.3f, Height = 0.56f, RadialSegments = 12, Rings = 6 }, Shell, 0f, 0.05f, 0.25f, scale: new Vector3(1f, 0.85f, 1.15f));
        if (HasBand) Part(Body, new BoxMesh { Size = new Vector3(0.36f, 0.05f, 0.1f) }, Band, 0f, 0.3f, 0.25f);
        Part(Body, new SphereMesh { Radius = 0.17f, Height = 0.34f, RadialSegments = 10, Rings = 5 }, Shell, 0f, 0f, -0.15f);
        for (int i = 0; i < 4; i++)
            Part(Body, new SphereMesh { Radius = 0.025f, Height = 0.05f, RadialSegments = 6, Rings = 3 }, EyeC, (i % 2 == 0 ? -1 : 1) * (0.04f + (i / 2) * 0.05f), 0.08f, -0.3f);
        for (int i = 0; i < 8; i++)
        {
            float side = i < 4 ? -1f : 1f;
            float z = -0.25f + (i % 4) * 0.13f;
            _legs[i] = Pivot(Body, side * 0.12f, 0f, z);
            var leg = Pivot(_legs[i], 0f, 0f, 0f);
            leg.Rotation = new Vector3(0f, side * (0.4f - (i % 4) * 0.25f), side * -0.6f);
            Part(leg, new CapsuleMesh { Radius = 0.025f, Height = 0.45f, RadialSegments = 6, Rings = 1 }, Shell, side * 0.2f, 0.05f, 0f, rotation: new Vector3(0f, 0f, Mathf.Pi / 2f));
            Part(leg, new CapsuleMesh { Radius = 0.022f, Height = 0.5f, RadialSegments = 6, Rings = 1 }, Shell, side * 0.42f, -0.18f, 0f, rotation: new Vector3(0f, 0f, side * 0.5f));
        }
    }

    protected override void Pose(float dt)
    {
        float amp = 0.35f * Mathf.Min(1f, Move);
        for (int i = 0; i < 8; i++)
        {
            float s = Mathf.Sin(Phase + (i % 2 == 0 ? 0f : Mathf.Pi) + (i < 4 ? 0f : Mathf.Pi));
            _legs[i].Rotation = new Vector3(0f, s * amp, 0f);
        }
        float lunge = Attack > 0.01f ? Mathf.Sin(AttackPhase * Mathf.Pi) * 0.25f * Attack : 0f;
        Body.Position = new Vector3(0f, 0.42f + Mathf.Abs(Mathf.Sin(Phase)) * 0.03f * Move, -lunge);
    }
}

/// <summary>A skeleton warrior (about 1.7 m): white bones, a rusty sword.</summary>
public partial class SkeletonModel : EnemyModel
{
    /// <summary>0.32: the blade comes down.</summary>
    public override float ImpactPhase => 0.52f;
    static readonly Color Bone = new(0.86f, 0.83f, 0.74f), BoneDark = new(0.6f, 0.57f, 0.5f), Rust = new(0.5f, 0.3f, 0.2f), Socket = new(0.08f, 0.06f, 0.06f);
    Node3D _torso, _armR, _armL;
    protected Node3D Torso => _torso;
    protected Node3D ArmR => _armR;
    protected Node3D ArmL => _armL;
    readonly Node3D[] _legs = new Node3D[2];

    public override float Height => 1.75f;
    protected override float DeathDrop => 0.7f;
    protected override float StrideRate => Mathf.Tau / 1.4f;

    protected override void Build()
    {
        Body = Pivot(this, 0f, 0.85f, 0f);
        Part(Body, new BoxMesh { Size = new Vector3(0.3f, 0.1f, 0.15f) }, BoneDark, 0f, 0f, 0f);
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            _legs[i] = Pivot(Body, side * 0.1f, 0f, 0f);
            Part(_legs[i], new CylinderMesh { TopRadius = 0.035f, BottomRadius = 0.03f, Height = 0.8f, RadialSegments = 6, Rings = 1 }, Bone, 0f, -0.4f, 0f);
            Part(_legs[i], new BoxMesh { Size = new Vector3(0.09f, 0.05f, 0.2f) }, Bone, 0f, -0.82f, -0.05f);
        }
        _torso = Pivot(Body, 0f, 0.05f, 0f);
        Part(_torso, new CylinderMesh { TopRadius = 0.03f, BottomRadius = 0.03f, Height = 0.55f, RadialSegments = 6, Rings = 1 }, Bone, 0f, 0.28f, 0f);
        for (int r = 0; r < 4; r++)
            Part(_torso, new TorusMesh { InnerRadius = 0.1f + r * 0.004f, OuterRadius = 0.13f + r * 0.004f, Rings = 10, RingSegments = 4 }, Bone, 0f, 0.3f + r * 0.08f, 0f,
                scale: new Vector3(1f, 0.4f, 0.75f));
        Part(_torso, new SphereMesh { Radius = 0.13f, Height = 0.26f, RadialSegments = 10, Rings = 5 }, Bone, 0f, 0.76f, 0f, scale: new Vector3(0.9f, 1f, 1f));
        for (int i = 0; i < 2; i++)
            Part(_torso, new SphereMesh { Radius = 0.03f, Height = 0.06f, RadialSegments = 6, Rings = 3 }, Socket, (i == 0 ? -1 : 1) * 0.045f, 0.78f, -0.11f);
        _armL = Pivot(_torso, -0.2f, 0.58f, 0f);
        Part(_armL, new CylinderMesh { TopRadius = 0.028f, BottomRadius = 0.025f, Height = 0.6f, RadialSegments = 6, Rings = 1 }, Bone, 0f, -0.3f, 0f);
        _armR = Pivot(_torso, 0.2f, 0.58f, 0f);
        Part(_armR, new CylinderMesh { TopRadius = 0.028f, BottomRadius = 0.025f, Height = 0.6f, RadialSegments = 6, Rings = 1 }, Bone, 0f, -0.3f, 0f);
        Part(_armR, new BoxMesh { Size = new Vector3(0.05f, 0.02f, 0.7f) }, Rust, 0f, -0.6f, -0.35f);
    }

    protected override void Pose(float dt)
    {
        float s = Mathf.Sin(Phase), amp = 0.5f * Mathf.Min(1f, Move);
        _legs[0].Rotation = new Vector3(s * amp, 0f, 0f);
        _legs[1].Rotation = new Vector3(-s * amp, 0f, 0f);
        _armL.Rotation = new Vector3(-s * amp * 0.8f, 0f, 0.1f);
        float swing = 0f;
        if (Attack > 0.01f)
        {
            float a = AttackPhase;
            swing = (a < 0.4f ? Mathf.Lerp(0.3f, 2.4f, a / 0.4f) : a < 0.55f ? Mathf.Lerp(2.4f, -0.4f, (a - 0.4f) / 0.15f) : Mathf.Lerp(-0.4f, 0.3f, (a - 0.55f) / 0.45f)) * Attack;
        }
        _armR.Rotation = new Vector3(s * amp * 0.8f * (1f - Attack) + swing, 0f, -0.1f);
        _torso.Rotation = new Vector3(-0.05f - Attack * 0.1f, 0.05f * Mathf.Sin(Time * 2f), 0f);
        Body.Position = new Vector3(0f, 0.85f + Mathf.Abs(Mathf.Cos(Phase)) * 0.04f * Move, 0f);
    }
}

/// <summary>The cave troll boss (about 2.8 m): massive grey-green body, long arms, a stone club; slams the ground.</summary>
public partial class TrollModel : EnemyModel
{
    /// <summary>0.32: the club hits the ground.</summary>
    public override float ImpactPhase => 0.57f;
    static readonly Color Loin = new(0.36f, 0.25f, 0.15f), StoneC = new(0.45f, 0.44f, 0.42f), WoodC = new(0.42f, 0.3f, 0.18f);
    // 0.49: the trolls of the themed caves (CaveBossModels49.cs) have other colours and something on top.
    protected virtual Color SkinC => new(0.38f, 0.44f, 0.34f);
    protected virtual Color SkinDarkC => new(0.27f, 0.32f, 0.24f);
    /// <summary>The club's head.</summary>
    protected virtual Color HeadC => StoneC;
    protected virtual Color EyesC => new(1f, 0.8f, 0.2f);
    protected virtual void Dress(Node3D torso, Node3D armR) { }
    Node3D _torso, _armR, _armL;
    readonly Node3D[] _legs = new Node3D[2];

    public override float Height => 3.1f;
    protected override float DeathDrop => 1.1f;
    protected override float StrideRate => Mathf.Tau / 2.4f;

    protected override void Build()
    {
        var (Skin, SkinDark, EyeC) = (SkinC, SkinDarkC, EyesC);
        Body = Pivot(this, 0f, 1.15f, 0f);
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            _legs[i] = Pivot(Body, side * 0.28f, 0f, 0f);
            Part(_legs[i], new CapsuleMesh { Radius = 0.2f, Height = 1.15f, RadialSegments = 10, Rings = 2 }, Skin, 0f, -0.55f, 0f);
            Part(_legs[i], new BoxMesh { Size = new Vector3(0.32f, 0.16f, 0.45f) }, SkinDark, 0f, -1.1f, -0.08f);
        }
        _torso = Pivot(Body, 0f, 0.05f, 0f);
        Part(_torso, new SphereMesh { Radius = 0.62f, Height = 1.3f, RadialSegments = 14, Rings = 7 }, Skin, 0f, 0.6f, 0.05f, scale: new Vector3(1.05f, 1f, 0.85f));
        Part(_torso, new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.56f, Height = 0.35f, RadialSegments = 12, Rings = 1 }, Loin, 0f, 0.05f, 0.02f);
        Part(_torso, new SphereMesh { Radius = 0.28f, Height = 0.56f, RadialSegments = 12, Rings = 6 }, SkinDark, 0f, 1.25f, -0.15f);
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            Part(_torso, new SphereMesh { Radius = 0.045f, Height = 0.09f, RadialSegments = 6, Rings = 3 }, EyeC, side * 0.1f, 1.3f, -0.39f);
            Part(_torso, new CylinderMesh { TopRadius = 0f, BottomRadius = 0.05f, Height = 0.16f, RadialSegments = 5, Rings = 1 }, StoneC, side * 0.12f, 1.12f, -0.38f,
                rotation: new Vector3(-0.3f, 0f, 0f)); // tusks
        }
        _armL = Pivot(_torso, -0.7f, 0.95f, 0f);
        Part(_armL, new CapsuleMesh { Radius = 0.17f, Height = 1.3f, RadialSegments = 10, Rings = 2 }, Skin, 0f, -0.6f, 0f);
        _armR = Pivot(_torso, 0.7f, 0.95f, 0f);
        Part(_armR, new CapsuleMesh { Radius = 0.17f, Height = 1.3f, RadialSegments = 10, Rings = 2 }, Skin, 0f, -0.6f, 0f);
        Part(_armR, new CylinderMesh { TopRadius = 0.06f, BottomRadius = 0.07f, Height = 1.0f, RadialSegments = 8, Rings = 1 }, WoodC, 0f, -1.2f, -0.4f,
            rotation: new Vector3(Mathf.Pi / 2f, 0f, 0f));
        Part(_armR, new SphereMesh { Radius = 0.3f, Height = 0.55f, RadialSegments = 8, Rings = 4 }, HeadC, 0f, -1.2f, -0.95f, scale: new Vector3(1f, 0.85f, 1.2f));
        Dress(_torso, _armR);
    }

    protected override void Pose(float dt)
    {
        float s = Mathf.Sin(Phase), amp = 0.4f * Mathf.Min(1f, Move);
        _legs[0].Rotation = new Vector3(s * amp, 0f, 0f);
        _legs[1].Rotation = new Vector3(-s * amp, 0f, 0f);
        _armL.Rotation = new Vector3(-s * amp * 0.7f, 0f, 0.15f);
        float swing = 0f;
        if (Attack > 0.01f)
        {
            float a = AttackPhase;
            swing = (a < 0.45f ? Mathf.Lerp(0.2f, 2.5f, a / 0.45f) : a < 0.6f ? Mathf.Lerp(2.5f, -0.5f, (a - 0.45f) / 0.15f) : Mathf.Lerp(-0.5f, 0.2f, (a - 0.6f) / 0.4f)) * Attack;
        }
        _armR.Rotation = new Vector3(s * amp * 0.7f * (1f - Attack) + swing, 0f, -0.15f);
        if (Slamming) _armL.Rotation = new Vector3(swing, 0f, 0.15f); // 0.32: the ground slam with both arms
        float bend = Slamming && AttackPhase > 0.45f && AttackPhase < 0.8f ? 0.35f * Attack : 0f;
        float turn = 0f;
        if (Sweeping)
        {
            // 0.40 club sweep: he turns far to his right with the arm stretched out, then the club flies across the front
            // (its middle at ImpactPhase) to his left.
            float a = AttackPhase;
            float outward = a < 0.2f ? a / 0.2f : a < 0.8f ? 1f : (1f - a) / 0.2f;
            turn = (a < 0.35f ? -1.5f * Mathf.SmoothStep(0f, 1f, a / 0.35f) : a < 0.48f ? -1.5f : a < 0.66f ? Mathf.Lerp(-1.5f, 1.5f, (a - 0.48f) / 0.18f)
                : 1.5f * (1f - Mathf.SmoothStep(0f, 1f, (a - 0.66f) / 0.34f))) * Attack;
            _armR.Rotation = new Vector3(1.25f * outward, 0f, -0.15f);
            _armL.Rotation = new Vector3(-0.5f * outward, 0f, 0.15f - 0.5f * outward);
            bend = 0.2f * outward;
        }
        _torso.Rotation = new Vector3(0.12f - Attack * 0.15f - bend, 0.04f * Mathf.Sin(Time * 1.2f) + turn, 0f);
        Body.Position = new Vector3(0f, 1.15f + Mathf.Abs(Mathf.Cos(Phase)) * 0.06f * Move, 0f);
    }
}
