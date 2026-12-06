using System;
using System.Collections.Generic;
using Godot;

namespace ModularSandbox.World;

/// <summary>
/// Worker unit (0.11): a small gnome, about 70 % of the player's height, built from primitives
/// like <see cref="CharacterModel"/>: tall pointy cap in the team colour, white beard, big nose,
/// round body, short legs and the tool of its job in the right hand (axe, pickaxe, hammer,
/// basket). Procedural animation: idle (breathing, looking around), walk (waddle), work swing
/// (chop / mine / hammer) and carrying (a bundle of logs, a sack of stones or a bag on the back).
/// Faces -Z; the origin lies between the feet. Materials are shared by all workers.
/// </summary>
public partial class WorkerModel : Node3D
{
    static readonly Color Skin = new(0.9f, 0.68f, 0.55f);
    static readonly Color Cheek = new(0.93f, 0.55f, 0.5f);
    static readonly Color Beard = new(0.93f, 0.92f, 0.88f);
    static readonly Color Coat = new(0.36f, 0.45f, 0.26f);
    static readonly Color CoatDark = new(0.27f, 0.34f, 0.2f);
    static readonly Color Belt = new(0.3f, 0.2f, 0.12f);
    static readonly Color Buckle = new(0.85f, 0.75f, 0.35f);
    static readonly Color Pants = new(0.42f, 0.32f, 0.22f);
    static readonly Color Boots = new(0.22f, 0.15f, 0.1f);
    static readonly Color Eye = new(0.07f, 0.05f, 0.04f);
    static readonly Color Wood = new(0.62f, 0.45f, 0.27f);
    static readonly Color Bark = new(0.4f, 0.27f, 0.16f);
    static readonly Color LogEnd = new(0.82f, 0.67f, 0.45f);
    static readonly Color Metal = new(0.6f, 0.62f, 0.65f);
    static readonly Color Stone = new(0.58f, 0.58f, 0.56f);
    static readonly Color Sack = new(0.7f, 0.6f, 0.42f);
    static readonly Color Wicker = new(0.72f, 0.56f, 0.3f);
    static readonly Color Rope = new(0.25f, 0.18f, 0.1f);

    /// <summary>Height of the cap tip (about 70 % of the player's 1.8 m with the cap).</summary>
    public const float Height = 1.32f;
    const float HipHeight = 0.36f;

    static readonly Dictionary<Color, StandardMaterial3D> Materials = new();

    Node3D _body, _torso, _head, _cap, _hand, _back;
    readonly Node3D[] _leg = new Node3D[2], _arm = new Node3D[2];
    readonly Dictionary<string, Node3D> _tools = new();
    readonly Dictionary<string, Node3D> _loads = new();
    Color _team = new(0.75f, 0.16f, 0.14f);
    MeshInstance3D[] _capParts = Array.Empty<MeshInstance3D>();
    string _tool, _load;
    float _time, _phase, _move, _work, _workPhase, _carry;
    float _lookTimer, _look, _lookTarget;

    /// <summary>Tool currently in the hand ("axe", "pickaxe", "hammer", "basket") or null.</summary>
    public string Tool => _tool;
    /// <summary>Load on the back ("wood", "stone", "sack") or null.</summary>
    public string Load => _load;

    public override void _Ready() => Build();

    // ---------------------------------------------------------------- construction

    void Build()
    {
        _body = Pivot(this, 0f, HipHeight, 0f);
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            _leg[i] = Pivot(_body, side * 0.1f, 0f, 0f);
            Part(_leg[i], new CapsuleMesh { Radius = 0.07f, Height = 0.3f, RadialSegments = 8, Rings = 2 }, Pants, 0f, -0.15f, 0f);
            Part(_leg[i], new BoxMesh { Size = new Vector3(0.13f, 0.1f, 0.22f) }, Boots, 0f, -0.31f, -0.04f);
        }

        _torso = Pivot(_body, 0f, 0.05f, 0f);
        // Round body: a squat sphere in the coat colour, a darker hem, belt with a buckle.
        Part(_torso, new SphereMesh { Radius = 0.25f, Height = 0.5f, RadialSegments = 14, Rings = 7 }, Coat, 0f, 0.22f, 0f, scale: new Vector3(1f, 1.05f, 0.92f));
        Part(_torso, new CylinderMesh { TopRadius = 0.23f, BottomRadius = 0.26f, Height = 0.1f, RadialSegments = 14, Rings = 1 }, CoatDark, 0f, 0.03f, 0f, scale: new Vector3(1f, 1f, 0.92f));
        Part(_torso, new CylinderMesh { TopRadius = 0.255f, BottomRadius = 0.255f, Height = 0.05f, RadialSegments = 14, Rings = 1 }, Belt, 0f, 0.17f, 0f, scale: new Vector3(1f, 1f, 0.94f));
        Part(_torso, new BoxMesh { Size = new Vector3(0.08f, 0.065f, 0.03f) }, Buckle, 0f, 0.17f, -0.235f);

        _head = Pivot(_torso, 0f, 0.48f, 0f);
        Part(_head, new SphereMesh { Radius = 0.16f, Height = 0.32f, RadialSegments = 14, Rings = 7 }, Skin, 0f, 0.12f, 0f);
        Part(_head, new SphereMesh { Radius = 0.055f, Height = 0.11f, RadialSegments = 8, Rings = 4 }, Cheek, 0f, 0.1f, -0.165f); // nose
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            Part(_head, new SphereMesh { Radius = 0.022f, Height = 0.044f, RadialSegments = 6, Rings = 3 }, Eye, side * 0.06f, 0.16f, -0.14f);
            Part(_head, new SphereMesh { Radius = 0.04f, Height = 0.08f, RadialSegments = 6, Rings = 3 }, Skin, side * 0.16f, 0.12f, 0f); // ears
        }
        // Big white beard: a cone pointing down over the chest, a moustache across.
        Part(_head, new CylinderMesh { TopRadius = 0.15f, BottomRadius = 0.01f, Height = 0.34f, RadialSegments = 10, Rings = 1 }, Beard, 0f, -0.06f, -0.11f,
            rotation: new Vector3(-0.35f, 0f, 0f), scale: new Vector3(1f, 1f, 0.6f));
        Part(_head, new CapsuleMesh { Radius = 0.035f, Height = 0.2f, RadialSegments = 6, Rings = 2 }, Beard, 0f, 0.065f, -0.15f, rotation: new Vector3(0f, 0f, Mathf.Pi / 2f));

        // Pointy cap in the team colour: brim, tall cone tilted back with a slight bend.
        _cap = Pivot(_head, 0f, 0.2f, 0.01f);
        var capParts = new List<MeshInstance3D>
        {
            Part(_cap, new CylinderMesh { TopRadius = 0.165f, BottomRadius = 0.175f, Height = 0.06f, RadialSegments = 14, Rings = 1 }, _team, 0f, 0f, 0f),
            Part(_cap, new CylinderMesh { TopRadius = 0.07f, BottomRadius = 0.165f, Height = 0.26f, RadialSegments = 14, Rings = 1 }, _team, 0f, 0.15f, 0.02f, rotation: new Vector3(0.18f, 0f, 0f)),
            Part(_cap, new CylinderMesh { TopRadius = 0.0f, BottomRadius = 0.075f, Height = 0.24f, RadialSegments = 10, Rings = 1 }, _team, 0f, 0.36f, 0.1f, rotation: new Vector3(0.55f, 0f, 0f)),
        };
        _capParts = capParts.ToArray();

        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            _arm[i] = Pivot(_torso, side * 0.24f, 0.36f, 0f);
            Part(_arm[i], new SphereMesh { Radius = 0.07f, Height = 0.14f, RadialSegments = 8, Rings = 4 }, Coat, 0f, 0f, 0f);
            Part(_arm[i], new CapsuleMesh { Radius = 0.055f, Height = 0.26f, RadialSegments = 8, Rings = 2 }, Coat, 0f, -0.12f, 0f);
            Part(_arm[i], new SphereMesh { Radius = 0.055f, Height = 0.11f, RadialSegments = 8, Rings = 4 }, Skin, 0f, -0.26f, 0f);
        }
        _hand = Pivot(_arm[1], 0f, -0.26f, 0f);
        _back = Pivot(_torso, 0f, 0.28f, 0.22f);
        ApplyTool();
        ApplyLoad();
        ApplyTeam();
    }

    Node3D BuildTool(string tool)
    {
        var root = new Node3D { Name = tool };
        switch (tool)
        {
            case "axe":
                Part(root, new CylinderMesh { TopRadius = 0.018f, BottomRadius = 0.02f, Height = 0.44f, RadialSegments = 6, Rings = 1 }, Wood, 0f, -0.16f, 0f);
                Part(root, new BoxMesh { Size = new Vector3(0.03f, 0.1f, 0.15f) }, Metal, 0f, -0.34f, 0.06f);
                Part(root, new BoxMesh { Size = new Vector3(0.02f, 0.14f, 0.03f) }, Metal, 0f, -0.34f, 0.13f);
                break;
            case "pickaxe":
                Part(root, new CylinderMesh { TopRadius = 0.018f, BottomRadius = 0.02f, Height = 0.46f, RadialSegments = 6, Rings = 1 }, Wood, 0f, -0.17f, 0f);
                Part(root, new CylinderMesh { TopRadius = 0.003f, BottomRadius = 0.03f, Height = 0.18f, RadialSegments = 6, Rings = 1 }, Metal, 0f, -0.38f, 0.09f, rotation: new Vector3(Mathf.Pi / 2f, 0f, 0f));
                Part(root, new CylinderMesh { TopRadius = 0.003f, BottomRadius = 0.028f, Height = 0.14f, RadialSegments = 6, Rings = 1 }, Metal, 0f, -0.38f, -0.07f, rotation: new Vector3(-Mathf.Pi / 2f, 0f, 0f));
                break;
            case "hammer":
                Part(root, new CylinderMesh { TopRadius = 0.017f, BottomRadius = 0.019f, Height = 0.36f, RadialSegments = 6, Rings = 1 }, Wood, 0f, -0.13f, 0f);
                Part(root, new BoxMesh { Size = new Vector3(0.07f, 0.07f, 0.16f) }, Metal, 0f, -0.3f, 0.02f);
                break;
            case "basket":
                // Hangs from the hand: handle arc above, wicker body below.
                Part(root, new TorusMesh { InnerRadius = 0.085f, OuterRadius = 0.1f, Rings = 12, RingSegments = 4 }, Wicker, 0f, -0.1f, 0f, rotation: new Vector3(0f, 0f, Mathf.Pi / 2f));
                Part(root, new CylinderMesh { TopRadius = 0.12f, BottomRadius = 0.09f, Height = 0.14f, RadialSegments = 12, Rings = 1 }, Wicker, 0f, -0.2f, 0f);
                Part(root, new CylinderMesh { TopRadius = 0.125f, BottomRadius = 0.125f, Height = 0.025f, RadialSegments = 12, Rings = 1 }, Bark, 0f, -0.13f, 0f);
                break;
            case "can": // 0.13 field care: a watering can, spout pointing forward
                Part(root, new TorusMesh { InnerRadius = 0.05f, OuterRadius = 0.062f, Rings = 10, RingSegments = 4 }, Metal, 0f, -0.05f, 0f, rotation: new Vector3(0f, 0f, Mathf.Pi / 2f));
                Part(root, new CylinderMesh { TopRadius = 0.075f, BottomRadius = 0.08f, Height = 0.13f, RadialSegments = 10, Rings = 1 }, Metal, 0f, -0.16f, 0f);
                Part(root, new CylinderMesh { TopRadius = 0.012f, BottomRadius = 0.02f, Height = 0.2f, RadialSegments = 6, Rings = 1 }, Metal, 0f, -0.15f, 0.13f, rotation: new Vector3(1.0f, 0f, 0f));
                Part(root, new CylinderMesh { TopRadius = 0.03f, BottomRadius = 0.015f, Height = 0.03f, RadialSegments = 6, Rings = 1 }, Metal, 0f, -0.09f, 0.21f, rotation: new Vector3(1.0f, 0f, 0f));
                break;
            case "hoe": // 0.13 field care: long handle, flat blade
                Part(root, new CylinderMesh { TopRadius = 0.016f, BottomRadius = 0.018f, Height = 0.56f, RadialSegments = 6, Rings = 1 }, Wood, 0f, -0.2f, 0f);
                Part(root, new BoxMesh { Size = new Vector3(0.12f, 0.02f, 0.09f) }, Metal, 0f, -0.47f, 0.05f);
                break;
            case "sword": // 0.30 military: Krieger (blade pointing forward-down, cross guard, small round shield on the arm)
                Part(root, new CylinderMesh { TopRadius = 0.016f, BottomRadius = 0.018f, Height = 0.1f, RadialSegments = 6, Rings = 1 }, Wood, 0f, -0.03f, 0f);
                Part(root, new BoxMesh { Size = new Vector3(0.12f, 0.025f, 0.03f) }, Metal, 0f, -0.09f, 0f);
                Part(root, new BoxMesh { Size = new Vector3(0.045f, 0.36f, 0.012f) }, Metal, 0f, -0.28f, 0f);
                Part(root, new CylinderMesh { TopRadius = 0.14f, BottomRadius = 0.14f, Height = 0.025f, RadialSegments = 14, Rings = 1 }, Wood, -0.1f, 0.05f, -0.02f, rotation: new Vector3(0f, 0f, Mathf.Pi / 2f));
                Part(root, new SphereMesh { Radius = 0.035f, Height = 0.05f, RadialSegments = 8, Rings = 3 }, Metal, -0.12f, 0.05f, -0.02f);
                break;
            case "spear": // 0.30 military: Speerträger (long shaft, iron tip up front)
                Part(root, new CylinderMesh { TopRadius = 0.015f, BottomRadius = 0.017f, Height = 1.1f, RadialSegments = 6, Rings = 1 }, Wood, 0f, -0.1f, 0.1f, rotation: new Vector3(1.25f, 0f, 0f));
                Part(root, new CylinderMesh { TopRadius = 0.0f, BottomRadius = 0.035f, Height = 0.14f, RadialSegments = 6, Rings = 1 }, Metal, 0f, 0.07f, 0.64f, rotation: new Vector3(1.25f, 0f, 0f));
                break;
            case "bow": // 0.30 military: Bogenschütze (upright bow with its string, quiver on the back is the load)
                Part(root, new CylinderMesh { TopRadius = 0.018f, BottomRadius = 0.018f, Height = 0.12f, RadialSegments = 6, Rings = 1 }, Wood, 0f, -0.05f, 0.08f);
                Part(root, new CylinderMesh { TopRadius = 0.01f, BottomRadius = 0.016f, Height = 0.3f, RadialSegments = 6, Rings = 1 }, Wood, 0f, 0.13f, 0.05f, rotation: new Vector3(-0.35f, 0f, 0f));
                Part(root, new CylinderMesh { TopRadius = 0.016f, BottomRadius = 0.01f, Height = 0.3f, RadialSegments = 6, Rings = 1 }, Wood, 0f, -0.23f, 0.05f, rotation: new Vector3(0.35f, 0f, 0f));
                Part(root, new CylinderMesh { TopRadius = 0.004f, BottomRadius = 0.004f, Height = 0.62f, RadialSegments = 4, Rings = 1 }, Rope, 0f, -0.05f, -0.0f);
                break;
            default:
                return null;
        }
        return root;
    }

    Node3D BuildLoad(string load)
    {
        var root = new Node3D { Name = load };
        switch (load)
        {
            case "wood":
                // Three logs tied across the back.
                for (int i = 0; i < 3; i++)
                {
                    float x = (i - 1) * 0.085f, y = i == 1 ? 0.07f : 0f;
                    Part(root, new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.05f, Height = 0.5f, RadialSegments = 8, Rings = 1 }, Bark, x, y, 0.02f, rotation: new Vector3(0f, 0f, Mathf.Pi / 2f - 0.2f + i * 0.2f));
                }
                Part(root, new BoxMesh { Size = new Vector3(0.03f, 0.22f, 0.13f) }, Rope, 0f, 0.03f, 0.02f);
                Part(root, new CylinderMesh { TopRadius = 0.048f, BottomRadius = 0.048f, Height = 0.01f, RadialSegments = 8, Rings = 1 }, LogEnd, 0.255f, 0.07f, 0.02f, rotation: new Vector3(0f, 0f, Mathf.Pi / 2f));
                break;
            case "stone":
                Part(root, new SphereMesh { Radius = 0.17f, Height = 0.3f, RadialSegments = 10, Rings = 5 }, Sack, 0f, 0f, 0.04f);
                Part(root, new SphereMesh { Radius = 0.07f, Height = 0.12f, RadialSegments = 6, Rings = 3 }, Stone, 0.04f, 0.14f, 0.05f);
                Part(root, new SphereMesh { Radius = 0.06f, Height = 0.1f, RadialSegments = 6, Rings = 3 }, Stone, -0.06f, 0.13f, 0.02f);
                break;
            default:
                Part(root, new SphereMesh { Radius = 0.15f, Height = 0.28f, RadialSegments = 10, Rings = 5 }, Sack, 0f, 0f, 0.03f);
                Part(root, new CylinderMesh { TopRadius = 0.03f, BottomRadius = 0.06f, Height = 0.08f, RadialSegments = 8, Rings = 1 }, Rope, 0f, 0.15f, 0.03f);
                break;
        }
        return root;
    }

    // ---------------------------------------------------------------- state

    /// <summary>Cap colour of the team.</summary>
    public void SetTeamColor(Color color)
    {
        _team = color;
        ApplyTeam();
    }

    void ApplyTeam()
    {
        var mat = Material(_team);
        foreach (var part in _capParts) part.MaterialOverride = mat; // the meshes are shared (0.12)
    }

    /// <summary>Tool in the hand: "axe", "pickaxe", "hammer", "basket" … or a soldier's "sword", "spear", "bow" (0.30); null = nothing.</summary>
    public void SetTool(string tool)
    {
        if (tool == _tool) return;
        _tool = tool;
        ApplyTool();
    }

    /// <summary>Load on the back from the carried item id (wood, stone, anything else = a sack); null = nothing.</summary>
    public void SetLoad(string item)
    {
        string load = string.IsNullOrEmpty(item) ? null
            : item.Contains("wood") || item.Contains("log") ? "wood"
            : item.Contains("stone") || item.Contains("flint") || item.Contains("ore") ? "stone"
            : "sack";
        if (load == _load) return;
        _load = load;
        ApplyLoad();
    }

    void ApplyTool()
    {
        if (_hand == null) return;
        if (_tool != null && !_tools.ContainsKey(_tool))
        {
            var t = BuildTool(_tool);
            if (t != null) _hand.AddChild(t);
            _tools[_tool] = t;
        }
        foreach (var (k, t) in _tools) if (t != null) t.Visible = k == _tool;
    }

    void ApplyLoad()
    {
        if (_back == null) return;
        if (_load != null && !_loads.ContainsKey(_load))
        {
            var l = BuildLoad(_load);
            _back.AddChild(l);
            _loads[_load] = l;
        }
        foreach (var (k, l) in _loads) l.Visible = k == _load;
    }

    // ---------------------------------------------------------------- animation

    /// <summary>
    /// Advances the animation: <paramref name="speed"/> over ground (m/s), <paramref name="working"/>
    /// swings the tool (one swing per <paramref name="cycle"/> seconds).
    /// </summary>
    public void Animate(float dt, float speed, bool working, float cycle = 1f)
    {
        if (_body == null) return;
        _time += dt;
        float k = 1f - Mathf.Exp(-dt * 8f);
        _move = Mathf.Lerp(_move, Mathf.Clamp(speed / 1.2f, 0f, 1f), k);
        _work = Mathf.Lerp(_work, working ? 1f : 0f, 1f - Mathf.Exp(-dt * 8f));
        _carry = Mathf.Lerp(_carry, _load != null ? 1f : 0f, k);
        // Short legs: quick steps.
        _phase = Mathf.PosMod(_phase + speed / 0.9f * Mathf.Tau * dt, Mathf.Tau);
        if (working || _work > 0.01f) _workPhase = Mathf.PosMod(_workPhase + dt / Mathf.Max(0.3f, cycle), 1f);

        float s = Mathf.Sin(_phase), c = Mathf.Cos(_phase);
        float breath = Mathf.Sin(_time * 2.2f);
        float still = (1f - _move) * (1f - _work);

        // Idle: now and then the gnome looks to one side.
        _lookTimer -= dt;
        if (_lookTimer <= 0f)
        {
            _lookTimer = 1.5f + (float)GD.RandRange(0.0, 3.0);
            _lookTarget = (float)GD.RandRange(-0.6, 0.6);
        }
        _look = Mathf.Lerp(_look, _lookTarget * still, 1f - Mathf.Exp(-dt * 3f));

        // Swing keys of the right arm (X: + = forward/up) and the wrist: ready, wind-up, hit, back.
        float armR, wrist, lean;
        Swing(_workPhase, out armR, out wrist, out lean);
        bool basket = _tool == "basket";

        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f, sign = i == 0 ? 1f : -1f;
            var leg = new Vector3(s * sign * 0.7f * _move, 0f, side * 0.04f);
            float armWalk = -s * sign * 0.55f * _move + 0.04f * breath * still;
            var arm = new Vector3(armWalk, 0f, side * (0.18f + 0.03f * breath * still));
            if (i == 0 && _carry > 0f) arm = arm.Lerp(new Vector3(0.35f, 0f, -0.25f), _carry * (1f - _work)); // holds the strap
            if (i == 1 && basket) arm = arm.Lerp(new Vector3(0.15f + armWalk * 0.3f, 0f, 0.2f), 1f - _work);
            if (_work > 0f)
            {
                var workArm = i == 1 ? new Vector3(armR, 0f, 0.1f) : new Vector3(armR * 0.55f + 0.2f, 0f, -0.35f);
                var workLeg = new Vector3(i == 0 ? 0.25f : -0.2f, 0f, side * 0.06f);
                arm = arm.Lerp(workArm, _work);
                leg = leg.Lerp(workLeg, _work);
            }
            _leg[i].Rotation = leg;
            _arm[i].Rotation = arm;
        }

        float bob = Mathf.Abs(c) * 0.045f * _move + 0.008f * breath * still;
        _body.Position = new Vector3(0f, HipHeight + bob - 0.02f * _work, 0f);
        float roll = s * 0.1f * _move; // waddle
        var torso = new Vector3(-0.08f * _move - 0.12f * _carry * (1f - _work), 0f, roll);
        if (_work > 0f) torso = torso.Lerp(new Vector3(lean, 0.1f, 0f), _work);
        _torso.Rotation = torso;
        _head.Rotation = new Vector3(0.06f * _carry + 0.08f * _work, _look, -roll * 0.5f);
        _cap.Rotation = new Vector3(-0.08f * _move * c, 0f, roll * 0.6f); // the tip sways
        float rest = basket ? 0f : 1.0f;
        _hand.Rotation = new Vector3(Mathf.Lerp(rest, wrist, _work), 0f, 0f);
    }

    float _rest;

    /// <summary>0.13: phase 0..1 of the current tool swing (the hit lands at <see cref="HitPhase"/>), for the work sounds.</summary>
    public float WorkPhase => _workPhase;
    /// <summary>0.13: phase of a swing at which the tool hits (the "hit" key of the swing).</summary>
    public const float HitPhase = 0.6f;

    /// <summary>Share of the sitting pose (0..1; tests).</summary>
    public float RestAmount => _rest;

    /// <summary>
    /// 0.12: blends the sitting pose over the pose of <see cref="Animate"/> (call right after it): the
    /// gnome sits on the ground, legs forward, hands on the knees, head nodding (the store is full).
    /// </summary>
    public void ApplyRest(float dt, bool resting)
    {
        if (_body == null) return;
        _rest = Mathf.Lerp(_rest, resting ? 1f : 0f, 1f - Mathf.Exp(-dt * 5f));
        if (_rest < 0.001f) return;
        float nod = 0.25f + 0.06f * Mathf.Sin(_time * 1.3f);
        _body.Position = _body.Position.Lerp(new Vector3(0f, 0.1f, 0f), _rest);
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            _leg[i].Rotation = _leg[i].Rotation.Lerp(new Vector3(1.45f, 0f, side * 0.12f), _rest);
            _arm[i].Rotation = _arm[i].Rotation.Lerp(new Vector3(0.75f, 0f, side * 0.22f), _rest);
        }
        _torso.Rotation = _torso.Rotation.Lerp(new Vector3(-0.12f, 0f, 0f), _rest);
        _head.Rotation = _head.Rotation.Lerp(new Vector3(nod, 0f, 0f), _rest);
    }

    static readonly float[] KeyPhase = { 0f, 0.45f, 0.6f, 1f };
    static readonly float[] KeyArm = { 0.5f, 2.5f, 0.55f, 0.5f };
    static readonly float[] KeyWrist = { 1.0f, 1.3f, 0.95f, 1.0f };
    static readonly float[] KeyLean = { -0.05f, 0.1f, -0.3f, -0.05f };

    static void Swing(float phase, out float arm, out float wrist, out float lean)
    {
        int seg = 0;
        while (seg < KeyPhase.Length - 2 && phase >= KeyPhase[seg + 1]) seg++;
        float u = Mathf.Clamp((phase - KeyPhase[seg]) / (KeyPhase[seg + 1] - KeyPhase[seg]), 0f, 1f);
        u = seg == 1 ? u * u : u * u * (3f - 2f * u); // the strike accelerates
        arm = Mathf.Lerp(KeyArm[seg], KeyArm[seg + 1], u);
        wrist = Mathf.Lerp(KeyWrist[seg], KeyWrist[seg + 1], u);
        lean = Mathf.Lerp(KeyLean[seg], KeyLean[seg + 1], u);
    }

    // ---------------------------------------------------------------- helpers

    static Node3D Pivot(Node3D parent, float x, float y, float z)
    {
        var node = new Node3D { Position = new Vector3(x, y, z) };
        parent.AddChild(node);
        return node;
    }

    static MeshInstance3D Part(Node3D parent, PrimitiveMesh mesh, Color color, float x, float y, float z, Vector3? rotation = null, Vector3? scale = null)
    {
        if (_lowPoly) Reduce(mesh);
        mesh = Shared(mesh, color);
        var mi = new MeshInstance3D
        {
            Mesh = mesh,
            Position = new Vector3(x, y, z),
            Rotation = rotation ?? Vector3.Zero,
            Scale = scale ?? Vector3.One,
        };
        parent.AddChild(mi);
        return mi;
    }

    // ---------------------------------------------------------------- shared meshes and the crowd bake (0.12)

    static readonly Dictionary<string, PrimitiveMesh> Meshes = new();
    [ThreadStatic] static bool _lowPoly;

    /// <summary>One mesh resource per shape and colour for all workers (instead of ~45 new meshes per worker).</summary>
    static PrimitiveMesh Shared(PrimitiveMesh mesh, Color color)
    {
        string key = mesh switch
        {
            SphereMesh m => $"S{m.Radius}:{m.Height}:{m.RadialSegments}:{m.Rings}",
            CylinderMesh m => $"C{m.TopRadius}:{m.BottomRadius}:{m.Height}:{m.RadialSegments}:{m.Rings}",
            CapsuleMesh m => $"P{m.Radius}:{m.Height}:{m.RadialSegments}:{m.Rings}",
            BoxMesh m => $"B{m.Size}",
            TorusMesh m => $"T{m.InnerRadius}:{m.OuterRadius}:{m.Rings}:{m.RingSegments}",
            _ => null,
        };
        mesh.Material = Material(color);
        if (key == null) return mesh;
        key += "|" + color.ToHtml();
        if (Meshes.TryGetValue(key, out var shared)) return shared;
        Meshes[key] = mesh;
        return mesh;
    }

    /// <summary>Fewer segments for the crowd bake.</summary>
    static void Reduce(PrimitiveMesh mesh)
    {
        switch (mesh)
        {
            case SphereMesh m:
                m.RadialSegments = Math.Max(6, m.RadialSegments / 2);
                m.Rings = Math.Max(3, m.Rings / 2);
                break;
            case CylinderMesh m:
                m.RadialSegments = Math.Max(5, m.RadialSegments / 2);
                break;
            case CapsuleMesh m:
                m.RadialSegments = Math.Max(5, m.RadialSegments / 2);
                m.Rings = 1;
                break;
        }
    }

    /// <summary>
    /// The gnome in its rest pose as two low-poly meshes with vertex colours for MultiMesh crowds
    /// (UnitView): the body, and the cap in white (tinted by the instance colour).
    /// </summary>
    public static (ArrayMesh Body, ArrayMesh Cap) BakeCrowd()
    {
        var model = new WorkerModel();
        _lowPoly = true;
        try
        {
            model.Build();
        }
        finally
        {
            _lowPoly = false;
        }
        var caps = new HashSet<MeshInstance3D>(model._capParts);
        var body = new SurfaceTool();
        var cap = new SurfaceTool();
        body.Begin(Mesh.PrimitiveType.Triangles);
        cap.Begin(Mesh.PrimitiveType.Triangles);
        void Collect(Node3D node, Transform3D parent)
        {
            foreach (var child in node.GetChildren())
            {
                if (child is not Node3D n || !n.Visible) continue;
                var xf = parent * n.Transform;
                if (n is MeshInstance3D mi && mi.Mesh != null)
                {
                    bool isCap = caps.Contains(mi);
                    var color = isCap ? Colors.White : (mi.Mesh.SurfaceGetMaterial(0) as StandardMaterial3D)?.AlbedoColor ?? Colors.White;
                    Append(isCap ? cap : body, mi.Mesh, xf, color);
                }
                Collect(n, xf);
            }
        }
        Collect(model, Transform3D.Identity);
        model.Free();
        return (body.Commit(), cap.Commit());
    }

    static void Append(SurfaceTool st, Mesh mesh, Transform3D xf, Color color)
    {
        var arrays = mesh.SurfaceGetArrays(0);
        var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
        var indices = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
        var nb = xf.Basis.Inverse().Transposed();
        void Vertex(int i)
        {
            st.SetColor(color);
            if (normals != null && i < normals.Length) st.SetNormal((nb * normals[i]).Normalized());
            st.AddVertex(xf * verts[i]);
        }
        if (indices != null && indices.Length > 0)
            foreach (int i in indices) Vertex(i);
        else
            for (int i = 0; i < verts.Length; i++) Vertex(i);
    }

    static StandardMaterial3D Material(Color color)
    {
        if (Materials.TryGetValue(color, out var mat)) return mat;
        mat = new StandardMaterial3D { AlbedoColor = color, Roughness = 0.85f };
        Materials[color] = mat;
        return mat;
    }
}
