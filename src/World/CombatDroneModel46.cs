using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// 0.46 the Kampfdrohne: a riveted brass body with a glass nose, four rotors on arms and a coil gun below that spits a blue
/// bolt. It hovers <see cref="FlightRules.Hover"/> above the ground (the root stays there with the selection ring) and rises
/// over roofs (<see cref="Roof"/>). The bandits' one is rusty with a red band.
/// </summary>
public partial class CombatDroneModel : TroopModelBase
{
    static readonly Color Brass = new(0.80f, 0.62f, 0.27f), Rust = new(0.46f, 0.28f, 0.19f), Iron = new(0.3f, 0.31f, 0.34f), Dark = new(0.13f, 0.13f, 0.15f),
        Glass = new(0.45f, 0.85f, 0.95f), Ember = new(0.95f, 0.45f, 0.2f), Blade = new(0.62f, 0.64f, 0.68f);

    readonly bool _bandit;
    readonly Node3D[] _rotors = new Node3D[4];
    Node3D _gun;
    float _lift;

    public CombatDroneModel(bool bandit = false) => _bandit = bandit;

    /// <summary>Height of the roof below (m); the drone rises over it smoothly.</summary>
    public float Roof { get; set; }
    /// <summary>Height of its body over the ground now (m).</summary>
    public float Altitude => FlightRules.Hover + _lift;

    public override float ImpactPhase => 0.5f;
    public override float Height => Altitude + 0.55f;
    protected override float RingRadius => 0.75f;
    protected override float DeathDrop => Altitude - 0.35f;

    static CylinderMesh Cyl(float top, float bottom, float h, int seg = 12) => new() { TopRadius = top, BottomRadius = bottom, Height = h, RadialSegments = seg, Rings = 1 };
    static BoxMesh Box(float x, float y, float z) => new() { Size = new Vector3(x, y, z) };

    protected override void Build()
    {
        Color hull = _bandit ? Rust : Brass, eye = _bandit ? Ember : Glass;
        Body = Pivot(this, 0f, FlightRules.Hover, 0f);
        Part(Body, new SphereMesh { Radius = 0.34f, Height = 0.5f, RadialSegments = 14, Rings = 7 }, hull, 0f, 0f, 0f, scale: new Vector3(1f, 1f, 1.25f));
        TeamPart(Body, Cyl(0.355f, 0.355f, 0.09f, 16), 0f, 0.02f, 0f, scale: new Vector3(1f, 1f, 1.25f));
        Part(Body, new SphereMesh { Radius = 0.15f, Height = 0.3f, RadialSegments = 10, Rings = 5 }, eye, 0f, 0.07f, -0.36f);
        Part(Body, Cyl(0.06f, 0.1f, 0.16f), Iron, 0f, 0.3f, 0.06f); // a little chimney: gnome technology
        Part(Body, Cyl(0.075f, 0.075f, 0.04f), hull, 0f, 0.39f, 0.06f);
        for (int i = 0; i < 4; i++)
        {
            float x = i % 2 == 0 ? -0.52f : 0.52f, z = i < 2 ? -0.46f : 0.46f;
            Part(Body, Box(0.06f, 0.05f, 0.5f), Iron, x * 0.68f, 0.09f, z * 0.68f, rotation: new Vector3(0f, Mathf.Atan2(x, z), 0f));
            Part(Body, Cyl(0.07f, 0.08f, 0.16f), Dark, x, 0.13f, z);
            Part(Body, new TorusMesh { InnerRadius = 0.27f, OuterRadius = 0.31f, Rings = 18, RingSegments = 5 }, hull, x, 0.17f, z);
            _rotors[i] = Pivot(Body, x, 0.23f, z);
            Part(_rotors[i], Box(0.5f, 0.012f, 0.06f), Blade, 0f, 0f, 0f);
            Part(_rotors[i], Box(0.06f, 0.012f, 0.5f), Blade, 0f, 0.024f, 0f);
        }
        _gun = Pivot(Body, 0f, -0.27f, -0.1f);
        Part(_gun, Cyl(0.05f, 0.06f, 0.5f, 8), Dark, 0f, 0f, -0.2f, rotation: new Vector3(Mathf.Pi / 2f, 0f, 0f));
        foreach (float z in new[] { -0.12f, -0.24f, -0.36f })
            Part(_gun, new TorusMesh { InnerRadius = 0.05f, OuterRadius = 0.09f, Rings = 12, RingSegments = 5 }, eye, 0f, 0f, z, rotation: new Vector3(Mathf.Pi / 2f, 0f, 0f));
        foreach (float x in new[] { -0.2f, 0.2f }) Part(Body, Box(0.035f, 0.26f, 0.5f), Iron, x, -0.3f, 0.12f); // skids
    }

    protected override void Pose(float dt)
    {
        _lift = Mathf.Lerp(_lift, Roof, 1f - Mathf.Exp(-dt * 3f));
        float spin = DeathLeft < 0.9f ? 6f : 26f;
        for (int i = 0; i < 4; i++) _rotors[i].RotateY((i is 0 or 3 ? 1f : -1f) * spin * dt);
        float bob = Mathf.Sin(Time * 2.2f) * 0.07f;
        Body.Position = new Vector3(0f, Altitude + bob, 0f);
        Body.Rotation = new Vector3(-0.16f * Move, 0f, Mathf.Sin(Time * 1.3f) * 0.04f);
        // The shot kicks the gun back.
        float a = AttackPhase, kick = a > 0.5f ? Mathf.Clamp(1f - (a - 0.5f) / 0.3f, 0f, 1f) * Attack : 0f;
        _gun.Position = new Vector3(0f, -0.27f, -0.1f + 0.12f * kick);
    }
}

/// <summary>0.46 the Panzerbandit: a big fellow in riveted boiler plate with a slitted helmet, smoke pipes and a spiked mace.</summary>
public partial class IroncladModel : TroopModelBase
{
    static readonly Color Plate = new(0.36f, 0.35f, 0.36f), PlateLight = new(0.5f, 0.48f, 0.46f), Rust = new(0.44f, 0.27f, 0.18f), Dark = new(0.12f, 0.12f, 0.13f),
        Glow = new(0.95f, 0.5f, 0.2f), Wood = new(0.42f, 0.28f, 0.17f);

    Node3D _torso, _armR, _armL;
    readonly Node3D[] _legs = new Node3D[2];

    public override float ImpactPhase => 0.52f;
    public override float Height => 2.1f;
    protected override float DeathDrop => 0.75f;
    protected override float StrideRate => Mathf.Tau / 1.4f;

    static CylinderMesh Cyl(float top, float bottom, float h, int seg = 12) => new() { TopRadius = top, BottomRadius = bottom, Height = h, RadialSegments = seg, Rings = 1 };
    static BoxMesh Box(float x, float y, float z) => new() { Size = new Vector3(x, y, z) };

    protected override void Build()
    {
        Body = Pivot(this, 0f, 0.92f, 0f);
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            _legs[i] = Pivot(Body, side * 0.16f, 0f, 0f);
            Part(_legs[i], Cyl(0.13f, 0.11f, 0.8f, 10), Rust, 0f, -0.4f, 0f);
            Part(_legs[i], Cyl(0.15f, 0.14f, 0.3f, 10), Plate, 0f, -0.55f, 0f);
            Part(_legs[i], Box(0.2f, 0.13f, 0.34f), Dark, 0f, -0.84f, -0.05f);
        }
        _torso = Pivot(Body, 0f, 0.02f, 0f);
        Part(_torso, Cyl(0.33f, 0.28f, 0.7f, 14), Plate, 0f, 0.36f, 0f);
        Part(_torso, Cyl(0.35f, 0.35f, 0.07f, 14), PlateLight, 0f, 0.56f, 0f);
        Part(_torso, Cyl(0.32f, 0.31f, 0.09f, 14), Rust, 0f, 0.1f, 0f);
        TeamPart(_torso, Box(0.3f, 0.3f, 0.03f), 0f, 0.32f, -0.325f);
        for (int i = 0; i < 6; i++)
        {
            float a = (i + 0.5f) * Mathf.Tau / 6f;
            Part(_torso, new SphereMesh { Radius = 0.03f, Height = 0.06f, RadialSegments = 6, Rings = 3 }, Dark, Mathf.Sin(a) * 0.35f, 0.56f, Mathf.Cos(a) * 0.35f);
        }
        Part(_torso, Cyl(0.18f, 0.2f, 0.32f, 12), PlateLight, 0f, 0.88f, 0f);
        Part(_torso, new SphereMesh { Radius = 0.18f, Height = 0.2f, RadialSegments = 12, Rings = 5 }, Plate, 0f, 1.04f, 0f);
        Part(_torso, Box(0.25f, 0.045f, 0.05f), Glow, 0f, 0.92f, -0.175f);
        foreach (float x in new[] { -0.13f, 0.13f }) Part(_torso, Cyl(0.045f, 0.045f, 0.5f, 8), Rust, x, 0.72f, 0.33f);
        _armL = Pivot(_torso, -0.4f, 0.6f, 0f);
        _armR = Pivot(_torso, 0.4f, 0.6f, 0f);
        foreach (var arm in new[] { _armL, _armR })
        {
            Part(arm, new SphereMesh { Radius = 0.15f, Height = 0.26f, RadialSegments = 10, Rings = 5 }, PlateLight, 0f, 0.02f, 0f);
            Part(arm, Cyl(0.08f, 0.1f, 0.6f, 10), Plate, 0f, -0.32f, 0f);
        }
        Part(_armR, Cyl(0.035f, 0.035f, 0.8f, 8), Wood, 0f, -0.62f, -0.3f, rotation: new Vector3(Mathf.Pi / 2f, 0f, 0f));
        Part(_armR, new SphereMesh { Radius = 0.14f, Height = 0.28f, RadialSegments = 8, Rings = 4 }, Dark, 0f, -0.62f, -0.74f);
        Part(_armR, Box(0.4f, 0.06f, 0.06f), PlateLight, 0f, -0.62f, -0.74f);
        Part(_armR, Box(0.07f, 0.4f, 0.07f), PlateLight, 0f, -0.62f, -0.74f);
    }

    protected override void Pose(float dt)
    {
        float s = Mathf.Sin(Phase), amp = 0.5f * Mathf.Min(Move, 1.2f), a = AttackPhase;
        _legs[0].Rotation = new Vector3(s * amp, 0f, 0f);
        _legs[1].Rotation = new Vector3(-s * amp, 0f, 0f);
        float swing = Attack <= 0.01f ? 0f
            : (a < 0.4f ? Mathf.Lerp(0.2f, 2.4f, a / 0.4f) : a < 0.52f ? Mathf.Lerp(2.4f, -0.2f, (a - 0.4f) / 0.12f) : Mathf.Lerp(-0.2f, 0.2f, (a - 0.52f) / 0.48f)) * Attack;
        _armR.Rotation = new Vector3(s * amp * 0.6f * (1f - Attack) + swing, 0f, 0.1f);
        _armL.Rotation = new Vector3(-s * amp * 0.6f + 0.2f * Attack, 0f, -0.12f);
        _torso.Rotation = new Vector3(-0.04f - Attack * 0.1f, 0f, s * 0.05f * Move);
        Body.Position = new Vector3(0f, 0.92f + Mathf.Abs(Mathf.Cos(Phase)) * 0.04f * Move, 0f);
    }
}
