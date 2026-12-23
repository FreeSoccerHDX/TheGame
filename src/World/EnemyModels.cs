using System;
using System.Collections.Generic;
using Godot;

namespace Gnomeworks.World;

/// <summary>
/// 0.14: model of an enemy unit (wolf or bandit), built from primitives like <see cref="WorkerModel"/>, with a
/// procedural walk/run, an attack (bite or club swing) and feedback: <see cref="Flash"/> tints it red and pops it
/// for a moment when it is hit, <see cref="Die"/> lets it fall over. Faces -Z; the origin lies between the feet.
/// Materials are shared by all enemies of a kind.
/// </summary>
public abstract partial class EnemyModel : Node3D
{
    static readonly Dictionary<Color, StandardMaterial3D> Materials = new();
    static StandardMaterial3D _flashMat;

    protected readonly List<MeshInstance3D> Parts = new();
    protected Node3D Body;
    protected float Phase, Move, Attack, AttackPhase, Time;
    float _flash, _dying = -1f;
    bool _flashOn;
    // 0.32: one swing per UnitStrikeEvent, timed so that ImpactPhase is reached when the authority applies the damage.
    float _strikeT = -1f, _strikeLen = 1f;
    /// <summary>0.32: the running swing is the boss's ground slam (both arms, TrollModel).</summary>
    protected bool Slamming;
    /// <summary>0.40: the running swing is the boss's club sweep.</summary>
    protected bool Sweeping;
    /// <summary>0.40: the special attack being shown (tests).</summary>
    public string Special => Slamming ? "slam" : Sweeping ? "sweep" : "";
    /// <summary>0.40: feet put down so far (footstep sounds): twice per stride, at the widest pose.</summary>
    public int Steps { get; private set; }

    /// <summary>0.32: phase of the attack animation (0..1) at which the bite or blow hits.</summary>
    public virtual float ImpactPhase => 0.5f;
    /// <summary>0.32: swings started by the authority (tests).</summary>
    public int StrikesShown { get; private set; }
    /// <summary>0.32: phase of the running swing (0 = ready pose; tests compare it with <see cref="ImpactPhase"/> when the hit arrives).</summary>
    public float SwingPhase => AttackPhase;
    /// <summary>0.32: true while a swing plays.</summary>
    public bool Striking => _strikeT >= 0f;

    /// <summary>
    /// 0.32: starts one attack animation that reaches its hit (<see cref="ImpactPhase"/>) after <paramref name="windup"/>
    /// seconds, when the authority applies the damage (UnitStrikeEvent; the boss slam: BossSlamEvent).
    /// </summary>
    /// <param name="tick">0.37: simulation tick of the event that started it (GameEvent.Tick; -1 = unknown).</param>
    /// <param name="sweep">0.40: the boss's club sweep (TrollModel).</param>
    public void StartStrike(float windup, bool slam = false, long tick = -1, bool sweep = false)
    {
        _strikeLen = Mathf.Max(0.15f, windup) / Mathf.Clamp(ImpactPhase, 0.2f, 0.9f);
        _strikeT = 0f;
        AttackPhase = 0f;
        Slamming = slam;
        Sweeping = sweep;
        StrikeTick = tick;
        StrikesShown++;
    }

    /// <summary>0.37: simulation tick at which the last swing started (-1 = unknown).</summary>
    public long StrikeTick { get; private set; } = -1;

    /// <summary>
    /// 0.37: phase (0..1) of the last swing at simulation tick <paramref name="tick"/>, from its start tick and length; -1
    /// without a known start. The animation runs on the frame time; tests check the swing in ticks with this.
    /// </summary>
    public float PhaseAtTick(long tick) => StrikeTick < 0 ? -1f
        : Mathf.Clamp((float)((tick - StrikeTick) * Gnomeworks.Net.GameAuthority.TickSeconds / _strikeLen), 0f, 1f);

    /// <summary>Model of a kind ("wolf", "bandit"; unknown kinds get the wolf).</summary>
    public static EnemyModel For(string kind) => TroopModels.For(kind) ?? CaveEnemyModels.For(kind) ?? (kind is Game.CombatRules.Bandit or Game.WarbandRules.BanditScout ? new BanditModel() : new WolfModel()); // 0.16: cave creatures; 0.33: Reiter, Rammbock, warband (TroopModels.cs)

    /// <summary>Height of the top of the model (health bar above it).</summary>
    public abstract float Height { get; }
    /// <summary>Seconds of the death animation left (≤ 0 = done).</summary>
    public float DeathLeft => _dying < 0f ? 1f : 0.9f - _dying;

    public override void _Ready() => Build();

    protected abstract void Build();

    /// <summary>Per frame: ground speed (m/s), attacking, seconds per attack.</summary>
    public void Animate(float dt, float speed, bool attacking, float attackSeconds)
    {
        Time += dt;
        float k = 1f - Mathf.Exp(-dt * 8f);
        Move = Mathf.Lerp(Move, Mathf.Clamp(speed / 2.5f, 0f, 1.6f), k);
        // 0.32: the swing runs once per started attack (UnitStrikeEvent), so its hit matches the damage; between two
        // attacks the enemy holds its ready pose (phase 0) while it stands at its target.
        if (_strikeT >= 0f)
        {
            _strikeT += dt;
            AttackPhase = Mathf.Clamp(_strikeT / _strikeLen, 0f, 1f);
            if (_strikeT >= _strikeLen)
            {
                _strikeT = -1f;
                AttackPhase = 0f;
                Slamming = Sweeping = false;
            }
        }
        else AttackPhase = 0f;
        Attack = Mathf.Lerp(Attack, attacking || _strikeT >= 0f ? 1f : 0f, 1f - Mathf.Exp(-dt * (_strikeT >= 0f ? 18f : 10f)));
        float stride = Phase + speed * dt * StrideRate;
        if (speed > 0.2f && Mathf.FloorToInt(stride / Mathf.Pi - 0.5f) != Mathf.FloorToInt(Phase / Mathf.Pi - 0.5f)) Steps++; // 0.40
        Phase = Mathf.PosMod(stride, Mathf.Tau);
        Pose(dt);
        if (_dying >= 0f)
        {
            // Falls onto its side, then sinks a little.
            _dying += dt;
            float t = Mathf.Clamp(_dying / 0.45f, 0f, 1f);
            Body.Rotation = Body.Rotation with { Z = t * t * 1.45f };
            Body.Position -= new Vector3(0f, t * DeathDrop + Mathf.Clamp((_dying - 0.5f) / 0.4f, 0f, 1f) * 0.2f, 0f);
        }
        if (_flash > 0f)
        {
            _flash -= dt;
            float pop = 1f + (_flashClose ? 0.03f : 0.12f) * Mathf.Max(0f, _flash / (_flashClose ? CloseFlash : 0.18f));
            if (_dying < 0f) Body.Scale = new Vector3(pop, pop, pop);
            if (!_flashOn) SetOverlay(_flashClose ? CloseMaterial() : FlashMaterial());
            _flashOn = true;
        }
        else if (_flashOn)
        {
            _flashOn = false;
            Body.Scale = Vector3.One;
            SetOverlay(null);
        }
    }

    /// <summary>How far the body pivot sinks when it lies on the ground.</summary>
    protected virtual float DeathDrop => 0.35f;

    /// <summary>Stride radians per metre.</summary>
    protected virtual float StrideRate => Mathf.Tau / 1.1f;

    protected abstract void Pose(float dt);

    /// <summary>A hit landed: red tint and a little pop. <paramref name="close"/> (0.49): seen in first person, where the tint covers half the screen: shorter, light and faint.</summary>
    public void Flash(bool close = false)
    {
        _flash = close ? CloseFlash : 0.18f;
        if (_flashOn && close != _flashClose) SetOverlay(close ? CloseMaterial() : FlashMaterial());
        _flashClose = close;
    }

    const float CloseFlash = 0.11f;
    bool _flashClose;
    static StandardMaterial3D _closeMat;

    /// <summary>0.49: opacity of the tint shown now (0 = none; tests).</summary>
    public float FlashAlpha => !_flashOn ? 0f : (_flashClose ? CloseMaterial() : FlashMaterial()).AlbedoColor.A;

    static StandardMaterial3D CloseMaterial() => _closeMat ??= new StandardMaterial3D
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        AlbedoColor = new Color(1f, 0.72f, 0.55f, 0.06f),
    };

    /// <summary>Starts falling over (the view frees the model when <see cref="DeathLeft"/> runs out).</summary>
    public void Die()
    {
        if (_dying < 0f) _dying = 0f;
        Flash(_flashClose);
    }

    void SetOverlay(Material m)
    {
        foreach (var p in Parts)
            if (IsInstanceValid(p)) p.MaterialOverlay = m;
    }

    static StandardMaterial3D FlashMaterial() => _flashMat ??= new StandardMaterial3D
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        AlbedoColor = new Color(1f, 0.15f, 0.1f, 0.55f),
    };

    protected static Node3D Pivot(Node3D parent, float x, float y, float z)
    {
        var n = new Node3D { Position = new Vector3(x, y, z) };
        parent.AddChild(n);
        return n;
    }

    protected MeshInstance3D Part(Node3D parent, PrimitiveMesh mesh, Color color, float x, float y, float z, Vector3? rotation = null, Vector3? scale = null)
    {
        mesh.Material = Material(color);
        var mi = new MeshInstance3D
        {
            Mesh = mesh,
            Position = new Vector3(x, y, z),
            Rotation = rotation ?? Vector3.Zero,
            Scale = scale ?? Vector3.One,
        };
        parent.AddChild(mi);
        Parts.Add(mi);
        return mi;
    }

    static StandardMaterial3D Material(Color c)
    {
        if (!Materials.TryGetValue(c, out var m)) Materials[c] = m = new StandardMaterial3D { AlbedoColor = c, Roughness = 0.9f };
        return m;
    }
}

/// <summary>A grey wolf (about 0.75 m at the shoulder): four legs, long snout, ears, bushy tail; bites with a lunge.</summary>
public partial class WolfModel : EnemyModel
{
    /// <summary>0.32: the lunge is furthest forward.</summary>
    public override float ImpactPhase => 0.58f;
    static readonly Color Fur = new(0.46f, 0.44f, 0.42f), FurDark = new(0.3f, 0.29f, 0.28f), FurLight = new(0.72f, 0.69f, 0.64f),
        Nose = new(0.08f, 0.07f, 0.07f), EyeC = new(0.95f, 0.75f, 0.2f);

    Node3D _head, _tail, _jaw;
    float _tailPhase;
    /// <summary>0.42: the tail pivot and the body (tour step world42).</summary>
    internal Node3D TailNode => _tail;
    internal Node3D BodyNode => Body;
    readonly Node3D[] _legs = new Node3D[4];

    public override float Height => 1.0f;
    protected override float StrideRate => Mathf.Tau / 1.4f;

    protected override void Build()
    {
        Body = Pivot(this, 0f, 0.55f, 0f);
        Part(Body, new CapsuleMesh { Radius = 0.2f, Height = 0.95f, RadialSegments = 10, Rings = 3 }, Fur, 0f, 0f, 0f, rotation: new Vector3(Mathf.Pi / 2f, 0f, 0f));
        Part(Body, new CapsuleMesh { Radius = 0.15f, Height = 0.6f, RadialSegments = 8, Rings = 2 }, FurLight, 0f, -0.07f, -0.05f, rotation: new Vector3(Mathf.Pi / 2f, 0f, 0f));
        Part(Body, new SphereMesh { Radius = 0.21f, Height = 0.42f, RadialSegments = 10, Rings = 5 }, FurDark, 0f, 0.06f, -0.28f, scale: new Vector3(1f, 0.95f, 1.1f)); // ruff
        _head = Pivot(Body, 0f, 0.14f, -0.5f);
        Part(_head, new SphereMesh { Radius = 0.14f, Height = 0.28f, RadialSegments = 10, Rings = 5 }, Fur, 0f, 0f, 0f);
        Part(_head, new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.09f, Height = 0.24f, RadialSegments = 8, Rings = 1 }, FurLight, 0f, -0.03f, -0.17f,
            rotation: new Vector3(-Mathf.Pi / 2f, 0f, 0f));
        Part(_head, new SphereMesh { Radius = 0.03f, Height = 0.06f, RadialSegments = 6, Rings = 3 }, Nose, 0f, -0.01f, -0.3f);
        _jaw = Pivot(_head, 0f, -0.07f, -0.06f);
        Part(_jaw, new BoxMesh { Size = new Vector3(0.09f, 0.035f, 0.2f) }, FurLight, 0f, 0f, -0.1f);
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            Part(_head, new CylinderMesh { TopRadius = 0f, BottomRadius = 0.05f, Height = 0.13f, RadialSegments = 4, Rings = 1 }, FurDark, side * 0.08f, 0.14f, 0.02f,
                rotation: new Vector3(0f, 0f, -side * 0.2f));
            Part(_head, new SphereMesh { Radius = 0.022f, Height = 0.044f, RadialSegments = 6, Rings = 3 }, EyeC, side * 0.065f, 0.05f, -0.11f);
        }
        // 0.42: the root sits inside the rump and the capsule lies along its offset (back and down); the old +1.0 rad
        // tilted it up the other way, so it hung loose behind the body.
        _tail = Pivot(Body, 0f, 0.07f, 0.4f);
        Part(_tail, new CapsuleMesh { Radius = 0.07f, Height = 0.48f, RadialSegments = 8, Rings = 2 }, FurDark, 0f, -0.132f, 0.176f, rotation: new Vector3(-0.927f, 0f, 0f));
        for (int i = 0; i < 4; i++)
        {
            float side = i % 2 == 0 ? -1f : 1f;
            float z = i < 2 ? -0.3f : 0.3f;
            _legs[i] = Pivot(Body, side * 0.11f, -0.08f, z);
            Part(_legs[i], new CapsuleMesh { Radius = 0.05f, Height = 0.5f, RadialSegments = 6, Rings = 2 }, Fur, 0f, -0.22f, 0f);
            Part(_legs[i], new SphereMesh { Radius = 0.05f, Height = 0.08f, RadialSegments = 6, Rings = 3 }, FurDark, 0f, -0.46f, -0.03f);
        }
    }

    protected override void Pose(float dt)
    {
        float s = Mathf.Sin(Phase), amp = 0.55f * Mathf.Min(1f, Move);
        // Trot: diagonal pairs; a gallop bob when running.
        for (int i = 0; i < 4; i++)
        {
            bool pair = i == 0 || i == 3;
            _legs[i].Rotation = new Vector3((pair ? s : -s) * amp, 0f, 0f);
        }
        float bob = Mathf.Abs(Mathf.Cos(Phase)) * 0.04f * Move;
        // Bite: crouch, lunge forward and snap the jaw at the hit.
        float lunge = 0f, snap = 0.1f;
        if (Attack > 0.01f)
        {
            float a = AttackPhase;
            lunge = (a < 0.4f ? -0.1f * (a / 0.4f) : a < 0.6f ? Mathf.Lerp(-0.1f, 0.25f, (a - 0.4f) / 0.2f) : Mathf.Lerp(0.25f, 0f, (a - 0.6f) / 0.4f)) * Attack;
            snap = a < 0.45f ? 0.5f : a < 0.62f ? 0.05f : 0.25f;
        }
        Body.Position = new Vector3(0f, 0.55f + bob - Attack * 0.06f, -lunge);
        Body.Rotation = new Vector3(Attack * 0.12f, 0f, 0f);
        _head.Rotation = new Vector3(-0.15f * Move + Attack * 0.25f + 0.05f * Mathf.Sin(Time * 1.3f) * (1f - Move), 0f, 0f);
        _jaw.Rotation = new Vector3(Mathf.Lerp(0.08f, snap, Attack), 0f, 0f);
        // 0.42: the wag runs on its own phase; Sin(Time × speed) jumped whenever Move changed a little (the tail shook).
        _tailPhase = (_tailPhase + dt * (2f + 6f * Move)) % Mathf.Tau;
        _tail.Rotation = new Vector3(-0.3f * Move + Attack * 0.4f, 0.3f * Mathf.Sin(_tailPhase), 0f);
    }
}

/// <summary>A bandit (about 1.65 m): dark hooded cloak, mask, leather vest, a club in the right hand.</summary>
public partial class BanditModel : EnemyModel
{
    /// <summary>0.32: the club comes down.</summary>
    public override float ImpactPhase => 0.52f;
    static readonly Color Cloak = new(0.22f, 0.2f, 0.19f), CloakDark = new(0.15f, 0.14f, 0.13f), Vest = new(0.42f, 0.28f, 0.16f),
        SkinC = new(0.78f, 0.58f, 0.45f), Mask = new(0.55f, 0.12f, 0.1f), PantsC = new(0.3f, 0.27f, 0.22f), BootsC = new(0.18f, 0.12f, 0.08f),
        WoodC = new(0.5f, 0.35f, 0.2f);

    Node3D _torso, _armR, _armL;
    readonly Node3D[] _legs = new Node3D[2];

    public override float Height => 1.75f;
    protected override float DeathDrop => 0.7f;
    protected override float StrideRate => Mathf.Tau / 1.5f;

    protected override void Build()
    {
        Body = Pivot(this, 0f, 0.85f, 0f);
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            _legs[i] = Pivot(Body, side * 0.11f, 0f, 0f);
            Part(_legs[i], new CapsuleMesh { Radius = 0.075f, Height = 0.8f, RadialSegments = 8, Rings = 2 }, PantsC, 0f, -0.4f, 0f);
            Part(_legs[i], new BoxMesh { Size = new Vector3(0.12f, 0.1f, 0.24f) }, BootsC, 0f, -0.8f, -0.04f);
        }
        _torso = Pivot(Body, 0f, 0.05f, 0f);
        Part(_torso, new CapsuleMesh { Radius = 0.2f, Height = 0.66f, RadialSegments = 10, Rings = 2 }, Vest, 0f, 0.28f, 0f, scale: new Vector3(1.05f, 1f, 0.8f));
        Part(_torso, new CylinderMesh { TopRadius = 0.2f, BottomRadius = 0.32f, Height = 0.75f, RadialSegments = 10, Rings = 1 }, Cloak, 0f, 0.2f, 0.06f,
            scale: new Vector3(1.05f, 1f, 0.75f));
        Part(_torso, new SphereMesh { Radius = 0.13f, Height = 0.26f, RadialSegments = 10, Rings = 5 }, SkinC, 0f, 0.74f, 0f);
        Part(_torso, new BoxMesh { Size = new Vector3(0.24f, 0.08f, 0.04f) }, Mask, 0f, 0.7f, -0.12f);
        // Hood: a cone over the head, tilted back.
        Part(_torso, new CylinderMesh { TopRadius = 0.02f, BottomRadius = 0.18f, Height = 0.34f, RadialSegments = 10, Rings = 1 }, CloakDark, 0f, 0.86f, 0.05f,
            rotation: new Vector3(0.3f, 0f, 0f));
        _armL = Pivot(_torso, -0.24f, 0.55f, 0f);
        Part(_armL, new CapsuleMesh { Radius = 0.06f, Height = 0.6f, RadialSegments = 8, Rings = 2 }, Cloak, 0f, -0.28f, 0f);
        _armR = Pivot(_torso, 0.24f, 0.55f, 0f);
        Part(_armR, new CapsuleMesh { Radius = 0.06f, Height = 0.6f, RadialSegments = 8, Rings = 2 }, Cloak, 0f, -0.28f, 0f);
        Part(_armR, new CylinderMesh { TopRadius = 0.025f, BottomRadius = 0.03f, Height = 0.5f, RadialSegments = 6, Rings = 1 }, WoodC, 0f, -0.6f, -0.18f,
            rotation: new Vector3(Mathf.Pi / 2f, 0f, 0f));
        Part(_armR, new CapsuleMesh { Radius = 0.07f, Height = 0.24f, RadialSegments = 8, Rings = 2 }, WoodC, 0f, -0.6f, -0.45f,
            rotation: new Vector3(Mathf.Pi / 2f, 0f, 0f));
    }

    protected override void Pose(float dt)
    {
        float s = Mathf.Sin(Phase), amp = 0.5f * Mathf.Min(1f, Move);
        _legs[0].Rotation = new Vector3(s * amp, 0f, 0f);
        _legs[1].Rotation = new Vector3(-s * amp, 0f, 0f);
        _armL.Rotation = new Vector3(-s * amp * 0.8f, 0f, 0.08f);
        float swing = 0f;
        if (Attack > 0.01f)
        {
            float a = AttackPhase;
            // Wind up over the head, strike down at ~0.55, recover.
            swing = (a < 0.4f ? Mathf.Lerp(0.3f, 2.6f, a / 0.4f) : a < 0.55f ? Mathf.Lerp(2.6f, -0.4f, (a - 0.4f) / 0.15f) : Mathf.Lerp(-0.4f, 0.3f, (a - 0.55f) / 0.45f)) * Attack;
        }
        _armR.Rotation = new Vector3(s * amp * 0.8f * (1f - Attack) + swing, 0f, -0.08f);
        _torso.Rotation = new Vector3(-0.05f - Attack * 0.12f, Attack * 0.2f * Mathf.Sin(AttackPhase * Mathf.Tau), 0f);
        Body.Position = new Vector3(0f, 0.85f + Mathf.Abs(Mathf.Cos(Phase)) * 0.04f * Move, 0f);
    }
}
