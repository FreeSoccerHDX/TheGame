using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

/// <summary>
/// 0.33 (roadmap stage 54): models of the new unit kinds, built from primitives like <see cref="EnemyModel"/> and drawn
/// by the same path of the unit view (UnitView.DrawEnemy; hooks: <see cref="EnemyModel.For"/>, UnitView): the player's
/// Reiter (gnome on a horse) and Rammbock (roofed log on wheels, pushed by two gnomes), and the bandits' warband kinds
/// (warrior with helmet, sword and shield; archer with hood, bow and quiver; their ram). Player units carry their team
/// colour (saddle cloth, banner) and a selection ring; their swings start by themselves while they fight (the authority
/// sends UnitStrikeEvents only for enemies).
/// </summary>
public static class TroopModels
{
    /// <summary>True for a player troop kind drawn with its own model instead of a gnome (Reiter, Rammbock).</summary>
    /// 0.44: by the kind's model key in data/troops.json (TroopDef.Model).
    public static bool OwnModel(string kind) => MilitaryRules.Get(kind)?.Model is TroopDatabase.ModelRider or TroopDatabase.ModelRam or TroopDatabase.ModelCatapult or TroopDatabase.ModelDrone;

    /// <summary>Model of a 0.33 kind, or null.</summary>
    public static EnemyModel For(string kind) => MilitaryRules.Get(kind)?.Model switch
    {
        TroopDatabase.ModelRider => new RiderModel(),
        TroopDatabase.ModelRam => new RamModel(),
        TroopDatabase.ModelCatapult => new CatapultModel(), // 0.45
        TroopDatabase.ModelDrone => new CombatDroneModel(), // 0.46
        _ => ForEnemy(kind),
    };

    static EnemyModel ForEnemy(string kind) => kind switch
    {
        WarbandRules.BanditRam => new RamModel(),
        WarbandRules.BanditIronclad => new IroncladModel(), // 0.46
        WarbandRules.BanditDrone => new CombatDroneModel(bandit: true),
        WarbandRules.BanditWarrior or TownRules.GuardSpear => new WarbandFighterModel(archer: false),
        WarbandRules.BanditCrossbow => new WarbandFighterModel(archer: true, crossbow: true), // 0.45
        WarbandRules.BanditArcher or TownRules.GuardBow => new WarbandFighterModel(archer: true),
        _ => null,
    };

    /// <summary>Per frame from the unit view: team colour, selection ring, swings of own fighting troops.</summary>
    public static void Update(EnemyModel m, Unit u, bool selected, float dt, float time)
    {
        if (m is not TroopModelBase t || u == null) return;
        t.SetTeam(u.Team);
        t.SetSelected(selected, time);
        if (!CombatRules.IsHostile(u) && m is not CatapultModel /* 0.45: throws with its UnitStrikeEvent */) t.AutoSwing(dt, u.Activity == UnitActivity.Work, MilitaryRules.Get(u.Kind)?.AttackSeconds ?? 1.4f);
    }
}

/// <summary>0.33: base of the new models: team-coloured parts, a selection ring, swings without UnitStrikeEvents.</summary>
public abstract partial class TroopModelBase : EnemyModel
{
    static readonly Dictionary<Color, StandardMaterial3D> TeamMats = new();
    static StandardMaterial3D _ringMat;
    /// <summary>Colour of the team parts of hostile units (the bandits' war banner).</summary>
    protected static readonly Color BanditColour = new(0.55f, 0.12f, 0.1f);

    readonly List<MeshInstance3D> _teamParts = new();
    MeshInstance3D _ring;
    int _team = int.MinValue;
    float _swingWait;

    /// <summary>Radius of the selection ring (m).</summary>
    protected virtual float RingRadius => 0.7f;

    protected MeshInstance3D TeamPart(Node3D parent, PrimitiveMesh mesh, float x, float y, float z, Vector3? rotation = null, Vector3? scale = null)
    {
        var mi = Part(parent, mesh, BanditColour, x, y, z, rotation, scale);
        _teamParts.Add(mi);
        return mi;
    }

    public override void _Ready()
    {
        base._Ready();
        if (_team == int.MinValue) SetTeam(0); // the bandits' red until a clan's colour comes
    }

    /// <summary>0.49: a rounded part in the team colour (FigureShape, drawn white).</summary>
    protected void TeamShape(Node3D parent, string key, System.Action<FigureShape> make) => _teamParts.Add(Shape(parent, key, make));

    public void SetTeam(int team)
    {
        int key = team > 0 ? TeamLook.PaletteIndex(team) : -1; // 0.42: the clan's chosen colour
        if (key == _team) return;
        _team = key;
        Color c = BanditColour;
        if (team > 0)
        {
            var (r, g, b) = PlayerPalette.Rgb(key);
            c = new Color(r, g, b);
        }
        if (!TeamMats.TryGetValue(c, out var mat)) TeamMats[c] = mat = new StandardMaterial3D { AlbedoColor = c, Roughness = 0.85f, VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true };
        foreach (var p in _teamParts) p.MaterialOverride = mat;
    }

    public void SetSelected(bool on, float time)
    {
        if (on && _ring == null)
        {
            _ringMat ??= new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                AlbedoColor = new Color(0.35f, 1f, 0.45f, 0.9f),
                NoDepthTest = true,
            };
            _ring = new MeshInstance3D
            {
                Name = "SelectRing",
                Mesh = new TorusMesh { InnerRadius = RingRadius - 0.08f, OuterRadius = RingRadius, Rings = 28, RingSegments = 4 },
                MaterialOverride = _ringMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Position = new Vector3(0f, 0.08f, 0f),
            };
            AddChild(_ring);
        }
        if (_ring == null) return;
        _ring.Visible = on;
        if (on) _ring.Rotation = new Vector3(0f, time * 0.8f, 0f);
    }

    /// <summary>Own troops: one swing per attack cycle while they fight.</summary>
    public void AutoSwing(float dt, bool fighting, float cycle)
    {
        _swingWait -= dt;
        if (!fighting || Striking || _swingWait > 0f) return;
        _swingWait = Mathf.Max(0.4f, cycle);
        StartStrike(Mathf.Max(0.3f, cycle * 0.42f));
    }

    /// <summary>Shared limb helper: a capsule hanging from a pivot.</summary>
    protected void Limb(Node3D pivot, float radius, float length, Color c) =>
        Part(pivot, new CapsuleMesh { Radius = radius, Height = length, RadialSegments = 8, Rings = 2 }, c, 0f, -length * 0.5f + radius * 0.5f, 0f);
}

/// <summary>The Reiter: a brown horse with a team-coloured saddle cloth, a gnome rider with helmet and sword.</summary>
public partial class RiderModel : TroopModelBase
{
    public override float ImpactPhase => 0.5f;
    Node3D _horse, _neck, _tail, _rider, _armR;
    float _tailPhase;
    readonly Node3D[] _legs = new Node3D[4];

    public override float Height => 2.25f;
    protected override float RingRadius => 1.1f;
    protected override float DeathDrop => 0.55f;
    protected override float StrideRate => Mathf.Tau / 2.6f;

    protected override void Build()
    {
        Body = Pivot(this, 0f, 0f, 0f);
        _horse = Pivot(Body, 0f, 1.0f, 0f);
        Shape(_horse, "horse.body", RiderParts49.Body);
        TeamShape(_horse, "horse.cloth", RiderParts49.Cloth);
        Shape(_horse, "horse.edge", RiderParts49.ClothEdge);
        // Neck and head towards -Z.
        _neck = Pivot(_horse, 0f, 0.15f, -0.55f);
        Shape(_neck, "horse.neck", RiderParts49.Neck);
        _tail = Pivot(_horse, 0f, 0.16f, 0.76f);
        Shape(_tail, "horse.tail", RiderParts49.Tail);
        for (int i = 0; i < 4; i++)
        {
            float side = i % 2 == 0 ? -1f : 1f;
            bool sock = i is 0 or 3;
            _legs[i] = Pivot(_horse, side * 0.17f, -0.15f, i < 2 ? -0.48f : 0.50f);
            Shape(_legs[i], sock ? "horse.sock" : "horse.leg", s => RiderParts49.HorseLeg(s, sock));
        }
        // Rider: a gnome with a helmet, legs on both sides, reins in the left hand, sword in the right one.
        _rider = Pivot(_horse, 0f, 0.42f, 0.04f);
        Shape(_rider, "rider.body", RiderParts49.Rider);
        TeamShape(_rider, "rider.team", RiderParts49.RiderTeam);
        _armR = Pivot(_rider, 0.21f, 0.43f, 0f);
        Shape(_armR, "rider.arm", RiderParts49.RiderArm);
    }

    protected override void Pose(float dt)
    {
        Body.Position = Vector3.Zero; // the death animation lowers it from here
        float s = Mathf.Sin(Phase), c = Mathf.Cos(Phase), amp = 0.6f * Mathf.Min(1f, Move);
        // Canter: front and back pairs out of phase.
        _legs[0].Rotation = new Vector3(s * amp, 0f, 0f);
        _legs[1].Rotation = new Vector3(Mathf.Sin(Phase + 0.6f) * amp, 0f, 0f);
        _legs[2].Rotation = new Vector3(-s * amp, 0f, 0f);
        _legs[3].Rotation = new Vector3(-Mathf.Sin(Phase + 0.6f) * amp, 0f, 0f);
        float bob = Mathf.Abs(c) * 0.08f * Move;
        _horse.Position = new Vector3(0f, 1.0f + bob, 0f);
        _horse.Rotation = new Vector3(s * 0.05f * Move, 0f, 0f);
        _neck.Rotation = new Vector3(-c * 0.12f * Move + 0.04f * Mathf.Sin(Time * 1.1f) * (1f - Move), 0f, 0f);
        _tailPhase = (_tailPhase + dt * (1.5f + 4f * Move)) % Mathf.Tau; // 0.42: own phase, no jumps when Move changes
        _tail.Rotation = new Vector3(0.5f * Move, 0.25f * Mathf.Sin(_tailPhase), 0f);
        _rider.Position = new Vector3(0f, 0.42f - bob * 0.4f, 0.04f);
        // Sword: raise over the shoulder, slash down and forward at the hit.
        float swing = 0.2f;
        if (Attack > 0.01f)
        {
            float a = AttackPhase;
            swing = (a < 0.4f ? Mathf.Lerp(0.2f, 2.5f, a / 0.4f) : a < 0.55f ? Mathf.Lerp(2.5f, -0.6f, (a - 0.4f) / 0.15f) : Mathf.Lerp(-0.6f, 0.2f, (a - 0.55f) / 0.45f)) * Attack;
        }
        _armR.Rotation = new Vector3(swing, 0f, -0.2f);
    }
}

/// <summary>The Rammbock: a log with an iron head under a hide roof on four wheels, pushed by two gnomes; a team banner.</summary>
public partial class RamModel : TroopModelBase
{
    /// <summary>The log hits when it is furthest forward.</summary>
    public override float ImpactPhase => 0.6f;
    static readonly Color Wood = new(0.5f, 0.34f, 0.2f), WoodDark = new(0.3f, 0.2f, 0.11f), Leather = new(0.55f, 0.45f, 0.32f),
        Iron = new(0.4f, 0.41f, 0.44f), Cloth = new(0.36f, 0.3f, 0.24f);

    Node3D _log, _crew;
    readonly Node3D[] _wheels = new Node3D[4];
    readonly Node3D[] _pushers = new Node3D[2];

    public override float Height => 2.3f;
    protected override float RingRadius => 1.5f;
    protected override float DeathDrop => 0.15f;
    protected override float StrideRate => Mathf.Tau / 2.2f;

    protected override void Build()
    {
        Body = Pivot(this, 0f, 0f, 0f);
        // Base frame and wheels (axles along X).
        foreach (var x in new[] { -0.45f, 0.45f })
            Part(Body, new BoxMesh { Size = new Vector3(0.12f, 0.12f, 2.1f) }, WoodDark, x, 0.42f, 0f);
        Part(Body, new BoxMesh { Size = new Vector3(1.02f, 0.1f, 0.12f) }, WoodDark, 0f, 0.42f, -0.85f);
        Part(Body, new BoxMesh { Size = new Vector3(1.02f, 0.1f, 0.12f) }, WoodDark, 0f, 0.42f, 0.85f);
        for (int i = 0; i < 4; i++)
        {
            float side = i % 2 == 0 ? -1f : 1f;
            float z = i < 2 ? -0.7f : 0.7f;
            _wheels[i] = Pivot(Body, side * 0.6f, 0.34f, z);
            Part(_wheels[i], new CylinderMesh { TopRadius = 0.32f, BottomRadius = 0.32f, Height = 0.1f, RadialSegments = 12, Rings = 1 }, Wood, 0f, 0f, 0f, rotation: new Vector3(0f, 0f, Mathf.Pi / 2f));
            Part(_wheels[i], new BoxMesh { Size = new Vector3(0.11f, 0.5f, 0.06f) }, WoodDark, 0f, 0f, 0f);
            Part(_wheels[i], new BoxMesh { Size = new Vector3(0.11f, 0.06f, 0.5f) }, WoodDark, 0f, 0f, 0f);
        }
        // Posts and a hide roof (two slopes).
        foreach (var x in new[] { -0.45f, 0.45f })
        foreach (var z in new[] { -0.8f, 0.8f })
            Part(Body, new BoxMesh { Size = new Vector3(0.1f, 1.3f, 0.1f) }, Wood, x, 1.1f, z);
        foreach (var side in new[] { -1f, 1f })
            Part(Body, new BoxMesh { Size = new Vector3(0.7f, 0.06f, 2.0f) }, Leather, side * 0.3f, 1.86f, 0f, rotation: new Vector3(0f, 0f, side * -0.6f));
        Part(Body, new BoxMesh { Size = new Vector3(0.1f, 0.1f, 2.05f) }, WoodDark, 0f, 2.05f, 0f);
        // Banner on a pole at the back (team colour; the bandits' red).
        Part(Body, new CylinderMesh { TopRadius = 0.025f, BottomRadius = 0.025f, Height = 0.9f, RadialSegments = 6, Rings = 1 }, WoodDark, 0f, 2.45f, 0.85f);
        TeamPart(Body, new BoxMesh { Size = new Vector3(0.02f, 0.32f, 0.45f) }, 0f, 2.7f, 1.08f);
        // The log hangs from the ridge on two ropes, iron head to the front (-Z).
        _log = Pivot(Body, 0f, 1.6f, 0f);
        Part(_log, new BoxMesh { Size = new Vector3(0.03f, 0.5f, 0.03f) }, Cloth, 0f, 0.2f, -0.45f);
        Part(_log, new BoxMesh { Size = new Vector3(0.03f, 0.5f, 0.03f) }, Cloth, 0f, 0.2f, 0.45f);
        Part(_log, new CylinderMesh { TopRadius = 0.17f, BottomRadius = 0.17f, Height = 2.3f, RadialSegments = 10, Rings = 1 }, Wood, 0f, -0.05f, -0.1f, rotation: new Vector3(Mathf.Pi / 2f, 0f, 0f));
        Part(_log, new CylinderMesh { TopRadius = 0.12f, BottomRadius = 0.21f, Height = 0.32f, RadialSegments = 10, Rings = 1 }, Iron, 0f, -0.05f, -1.36f, rotation: new Vector3(-Mathf.Pi / 2f, 0f, 0f));
        // Two pushers behind, leaning into it.
        _crew = Pivot(Body, 0f, 0f, 1.25f);
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            _pushers[i] = Pivot(_crew, side * 0.3f, 0f, 0f);
            // 0.49: gnomes like the workers, arms stretched forward to the frame.
            foreach (float x in new[] { -0.1f, 0.1f })
            {
                Shape(Pivot(_pushers[i], x, 0.36f, 0f), "gnome.leg", GnomeParts49.Leg);
                var arm = Pivot(_pushers[i], x * 2.2f, 0.76f, -0.02f);
                arm.Rotation = new Vector3(1.45f, 0f, 0f);
                Shape(arm, "gnome.arm", GnomeParts49.Arm);
            }
            Shape(Pivot(_pushers[i], 0f, 0.41f, 0f), "gnome.torso", GnomeParts49.Torso);
            Shape(Pivot(_pushers[i], 0f, 0.89f, 0f), "gnome.head", s => GnomeParts49.Head(s, true));
            TeamShape(Pivot(_pushers[i], 0f, 1.09f, 0.01f), "gnome.cap", GnomeParts49.Cap);
        }
    }

    protected override void Pose(float dt)
    {
        Body.Position = Vector3.Zero; // the death animation lowers it from here
        foreach (var w in _wheels) w.Rotation = new Vector3(-Phase, 0f, 0f);
        float s = Mathf.Sin(Phase * 2f);
        for (int i = 0; i < 2; i++)
            _pushers[i].Rotation = new Vector3(-0.45f * Mathf.Max(Move, Attack * 0.6f) + (i == 0 ? s : -s) * 0.06f * Move, 0f, 0f);
        // Log: pulled back (+Z) on the ropes, then thrust forward at the hit.
        float swing = 0f;
        if (Attack > 0.01f)
        {
            float a = AttackPhase;
            swing = (a < 0.45f ? Mathf.Lerp(0f, -0.35f, a / 0.45f) : a < 0.6f ? Mathf.Lerp(-0.35f, 0.3f, (a - 0.45f) / 0.15f) : Mathf.Lerp(0.3f, 0f, (a - 0.6f) / 0.4f)) * Attack;
        }
        _log.Rotation = new Vector3(swing, 0f, 0f);
        _log.Position = new Vector3(0f, 1.6f, -swing * 0.5f);
        _crew.Position = new Vector3(0f, 0f, 1.25f + Mathf.Abs(Mathf.Sin(Phase)) * 0.03f * Move);
    }
}

/// <summary>A warband fighter of the bandits: a red tabard; the warrior with iron cap, sword and round shield, the archer with hood, bow and quiver.</summary>
public partial class WarbandFighterModel : TroopModelBase
{
    readonly bool _archer, _crossbow;
    static readonly Color Leather = new(0.47f, 0.31f, 0.18f), LeatherDark = new(0.34f, 0.22f, 0.13f), Hood = new(0.33f, 0.40f, 0.24f), HoodDark = new(0.24f, 0.30f, 0.17f), Hair = new(0.25f, 0.15f, 0.09f);

    Node3D _torso, _armR, _armL;
    readonly Node3D[] _legs = new Node3D[2];

    public WarbandFighterModel(bool archer, bool crossbow = false) => (_archer, _crossbow) = (archer, crossbow);

    public override float ImpactPhase => _archer ? 0.62f : 0.52f;
    public override float Height => 1.8f;
    protected override float DeathDrop => 0.7f;
    protected override float StrideRate => Mathf.Tau / 1.5f;

    protected override void Build()
    {
        Body = Pivot(this, 0f, 0.85f, 0f);
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            _legs[i] = Pivot(Body, side * 0.11f, 0f, 0f);
            Shape(_legs[i], "human.leg", HumanParts49.Leg);
        }
        _torso = Pivot(Body, 0f, 0.05f, 0f);
        TeamShape(_torso, "warband.tabard", s => HumanParts49.Coat(s, Colors.White, new Color(0.78f, 0.78f, 0.78f)));
        Shape(_torso, _archer ? "warband.archer" : "warband.warrior", s =>
        {
            HumanParts49.Belt(s);
            HumanParts49.Head(s, null, Hair);
            if (_archer)
            {
                HumanParts49.Hood(s, Hood, HoodDark);
                HumanParts49.Quiver(s);
            }
            else
            {
                HumanParts49.Shoulders(s);
                HumanParts49.Helmet(s);
            }
        });
        _armL = Pivot(_torso, -0.27f, 0.52f, 0f);
        _armR = Pivot(_torso, 0.27f, 0.52f, 0f);
        Shape(_armL, _crossbow ? "warband.crossbow" : _archer ? "warband.bow" : "warband.arm", s =>
        {
            HumanParts49.Arm(s, Leather, LeatherDark);
            if (_crossbow) HumanParts49.Crossbow(s);
            else if (_archer) HumanParts49.Bow(s);
        });
        Shape(_armR, _archer ? "warband.arm" : "warband.sword", s =>
        {
            HumanParts49.Arm(s, Leather, LeatherDark);
            if (!_archer) HumanParts49.Sword(s);
        });
        if (_archer) return;
        TeamShape(_armL, "warband.shield", HumanParts49.ShieldFace);
        Shape(_armL, "warband.boss", HumanParts49.ShieldIron);
    }

    protected override void Pose(float dt)
    {
        float s = Mathf.Sin(Phase), amp = 0.5f * Mathf.Min(1f, Move);
        _legs[0].Rotation = new Vector3(s * amp, 0f, 0f);
        _legs[1].Rotation = new Vector3(-s * amp, 0f, 0f);
        float a = AttackPhase;
        if (_archer)
        {
            // Draw: the bow arm comes up forward, the right hand pulls back, release at the hit.
            float aim = Attack;
            float pull = Attack > 0.01f ? (a < 0.62f ? a / 0.62f : Mathf.Lerp(1f, 0f, (a - 0.62f) / 0.38f)) : 0f;
            _armL.Rotation = new Vector3(-s * amp * 0.8f * (1f - aim) + aim * 1.45f, 0f, 0.08f);
            _armR.Rotation = new Vector3(s * amp * 0.8f * (1f - aim) + aim * (1.4f - pull * 0.3f), pull * 0.5f, -0.08f - pull * 0.3f);
            _torso.Rotation = new Vector3(-0.05f, aim * 0.35f, 0f);
        }
        else
        {
            float swing = 0f;
            if (Attack > 0.01f)
                swing = (a < 0.4f ? Mathf.Lerp(0.3f, 2.6f, a / 0.4f) : a < 0.52f ? Mathf.Lerp(2.6f, -0.4f, (a - 0.4f) / 0.12f) : Mathf.Lerp(-0.4f, 0.3f, (a - 0.52f) / 0.48f)) * Attack;
            _armR.Rotation = new Vector3(s * amp * 0.8f * (1f - Attack) + swing, 0f, -0.08f);
            _armL.Rotation = new Vector3(0.6f + Attack * 0.3f, 0f, 0.1f); // shield up
            _torso.Rotation = new Vector3(-0.05f - Attack * 0.12f, Attack * 0.2f * Mathf.Sin(a * Mathf.Tau), 0f);
        }
        Body.Position = new Vector3(0f, 0.85f + Mathf.Abs(Mathf.Cos(Phase)) * 0.04f * Move, 0f);
    }
}
