using Godot;

namespace Gnomeworks.World;

/// <summary>
/// 0.45 the Katapult: a heavy frame on four wheels, a long arm with a sling bowl, two gnomes behind it. The arm lies back
/// (bowl behind, +Z); a throw (UnitStrikeEvent) whips it up against the padded cross beam, where the stone leaves
/// (ImpactPhase), then the crew winds it down again and lays in the next stone.
/// </summary>
public partial class CatapultModel : TroopModelBase
{
    public override float ImpactPhase => 0.6f;
    static readonly Color Wood = new(0.52f, 0.36f, 0.21f), WoodDark = new(0.31f, 0.21f, 0.12f), Rope = new(0.72f, 0.62f, 0.44f),
        Iron = new(0.38f, 0.39f, 0.42f), Stone = new(0.56f, 0.55f, 0.53f), Skin = new(0.84f, 0.64f, 0.5f), Cloth = new(0.36f, 0.3f, 0.24f), Pad = new(0.5f, 0.3f, 0.2f);

    Node3D _arm, _stone, _crew;
    readonly Node3D[] _wheels = new Node3D[4];
    readonly Node3D[] _gnomes = new Node3D[2];

    public override float Height => 2.3f;
    protected override float RingRadius => 1.5f;
    protected override float DeathDrop => 0.15f;
    protected override float StrideRate => Mathf.Tau / 2.2f;

    static BoxMesh Box(float x, float y, float z) => new() { Size = new Vector3(x, y, z) };
    static CylinderMesh Cyl(float top, float bottom, float h, int seg = 10) => new() { TopRadius = top, BottomRadius = bottom, Height = h, RadialSegments = seg, Rings = 1 };

    protected override void Build()
    {
        Body = Pivot(this, 0f, 0f, 0f);
        var across = new Vector3(0f, 0f, Mathf.Pi / 2f);
        foreach (float x in new[] { -0.5f, 0.5f }) Part(Body, Box(0.15f, 0.17f, 2.3f), WoodDark, x, 0.46f, 0f);
        foreach (float z in new[] { -1.05f, 0.2f, 1.05f }) Part(Body, Box(1.1f, 0.13f, 0.14f), WoodDark, 0f, 0.46f, z);
        for (int i = 0; i < 4; i++)
        {
            float side = i % 2 == 0 ? -1f : 1f, z = i < 2 ? -0.75f : 0.8f;
            _wheels[i] = Pivot(Body, side * 0.68f, 0.36f, z);
            Part(_wheels[i], Cyl(0.35f, 0.35f, 0.1f, 14), Wood, 0f, 0f, 0f, rotation: across);
            Part(_wheels[i], Cyl(0.08f, 0.08f, 0.16f), Iron, 0f, 0f, 0f, rotation: across);
            Part(_wheels[i], Box(0.115f, 0.6f, 0.07f), WoodDark, 0f, 0f, 0f);
            Part(_wheels[i], Box(0.115f, 0.07f, 0.6f), WoodDark, 0f, 0f, 0f);
        }
        // Two uprights with braces and the padded beam that stops the arm.
        foreach (float x in new[] { -0.5f, 0.5f })
        {
            Part(Body, Box(0.14f, 1.4f, 0.16f), Wood, x, 1.15f, -0.4f);
            Part(Body, Box(0.09f, 1.35f, 0.1f), Wood, x, 1.0f, -0.78f, rotation: new Vector3(0.55f, 0f, 0f));
        }
        Part(Body, Box(1.2f, 0.16f, 0.18f), Wood, 0f, 1.83f, -0.4f);
        Part(Body, Cyl(0.13f, 0.13f, 0.5f), Pad, 0f, 1.83f, -0.3f, rotation: across);
        // The twisted ropes that drive the arm, and the winch at the back.
        Part(Body, Cyl(0.15f, 0.15f, 0.9f), Rope, 0f, 0.62f, -0.15f, rotation: across);
        foreach (float x in new[] { -0.42f, 0.42f }) Part(Body, Cyl(0.18f, 0.18f, 0.06f), Iron, x, 0.62f, -0.15f, rotation: across);
        Part(Body, Cyl(0.08f, 0.08f, 1.25f), Wood, 0f, 0.66f, 1.0f, rotation: across);
        foreach (float x in new[] { -0.68f, 0.68f }) Part(Body, Box(0.05f, 0.5f, 0.06f), WoodDark, x, 0.66f, 1.0f, rotation: new Vector3(0.5f, 0f, 0f));
        // Spare stones on the frame, a banner in the team colour.
        Part(Body, new SphereMesh { Radius = 0.14f, Height = 0.26f, RadialSegments = 8, Rings = 4 }, Stone, -0.25f, 0.62f, -0.95f);
        Part(Body, new SphereMesh { Radius = 0.12f, Height = 0.22f, RadialSegments = 8, Rings = 4 }, Stone, 0.1f, 0.61f, -0.98f);
        Part(Body, Cyl(0.025f, 0.025f, 1.0f, 6), WoodDark, 0.5f, 2.3f, -0.4f);
        TeamPart(Body, Box(0.02f, 0.32f, 0.45f), 0.5f, 2.6f, -0.16f);
        // The arm: along +Z at rest.
        _arm = Pivot(Body, 0f, 0.62f, -0.15f);
        Part(_arm, Box(0.13f, 0.15f, 1.65f), Wood, 0f, 0.02f, 0.78f);
        Part(_arm, Cyl(0.24f, 0.12f, 0.14f, 12), WoodDark, 0f, 0.12f, 1.62f);
        _stone = Pivot(_arm, 0f, 0.28f, 1.62f);
        Part(_stone, new SphereMesh { Radius = 0.19f, Height = 0.36f, RadialSegments = 9, Rings = 5 }, Stone, 0f, 0f, 0f);
        // The crew behind it.
        _crew = Pivot(Body, 0f, 0f, 1.55f);
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            var g = _gnomes[i] = Pivot(_crew, side * 0.5f, 0f, 0f);
            Part(g, new CapsuleMesh { Radius = 0.15f, Height = 0.6f, RadialSegments = 8, Rings = 2 }, Cloth, 0f, 0.5f, 0f);
            Part(g, new SphereMesh { Radius = 0.12f, Height = 0.24f, RadialSegments = 8, Rings = 4 }, Skin, 0f, 0.88f, -0.02f);
            TeamPart(g, Cyl(0.01f, 0.13f, 0.24f, 8), 0f, 1.04f, -0.03f);
            Part(g, Box(0.08f, 0.08f, 0.45f), Cloth, 0f, 0.62f, -0.28f);
        }
    }

    protected override void Pose(float dt)
    {
        Body.Position = Vector3.Zero; // the death animation lowers it from here
        foreach (var w in _wheels) w.Rotation = new Vector3(-Phase, 0f, 0f);
        float s = Mathf.Sin(Phase * 2f);
        for (int i = 0; i < 2; i++) _gnomes[i].Rotation = new Vector3(-0.4f * Move + (i == 0 ? s : -s) * 0.06f * Move, 0f, 0f);
        const float Down = 0.05f, Up = -1.5f;
        float angle = Down, shake = 0f;
        bool loaded = true;
        if (Attack > 0.01f)
        {
            float a = AttackPhase;
            angle = a < 0.45f ? Mathf.Lerp(Down, Down + 0.1f, a / 0.45f)
                : a < ImpactPhase ? Mathf.Lerp(Down + 0.1f, Up, Mathf.Pow((a - 0.45f) / (ImpactPhase - 0.45f), 2f))
                : Mathf.Lerp(Up, Down, Mathf.SmoothStep(0.7f, 1f, a));
            loaded = a < ImpactPhase;
            if (a >= ImpactPhase && a < 0.75f) shake = Mathf.Sin((a - ImpactPhase) * 90f) * (0.75f - a) * 0.15f;
        }
        _arm.Rotation = new Vector3(angle, 0f, 0f);
        _stone.Visible = loaded;
        Body.Rotation = new Vector3(shake, 0f, 0f);
        _crew.Position = new Vector3(0f, 0f, 1.55f + Mathf.Abs(Mathf.Sin(Phase)) * 0.03f * Move);
    }
}
