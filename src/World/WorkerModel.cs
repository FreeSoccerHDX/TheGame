using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Gnomeworks.World;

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
    static readonly Color Skin = new(0.93f, 0.69f, 0.55f);
    static readonly Color Cheek = new(0.93f, 0.56f, 0.47f);
    static readonly Color Beard = new(0.93f, 0.92f, 0.88f);
    static readonly Color Coat = new(0.38f, 0.5f, 0.27f);
    static readonly Color CoatDark = new(0.28f, 0.38f, 0.2f);
    static readonly Color Belt = new(0.3f, 0.2f, 0.12f);
    static readonly Color Buckle = new(0.85f, 0.75f, 0.35f);
    static readonly Color Pants = new(0.46f, 0.34f, 0.22f);
    static readonly Color Boots = new(0.34f, 0.21f, 0.13f);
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
    // 0.33 soldier look (SoldierLook): one merged gear mesh each on the head, the torso and both arms.
    readonly MeshInstance3D[] _gear = new MeshInstance3D[4];
    bool _geared;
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
    /// <summary>0.45: both hands hold the shafts of a handcart.</summary>
    public bool Pulls;
    float _pull;
    /// <summary>Load on the back ("wood", "stone", "sack") or null.</summary>
    public string Load => _load;

    public override void _Ready() => Build();

    // ---------------------------------------------------------------- construction

    MeshInstance3D _headMesh;

    /// <summary>
    /// 0.49: the gnome in the round shapes of the hero (GnomeParts49), one mesh per limb. The crowd far away keeps the simple
    /// parts of <see cref="Build"/> in the same colours.
    /// </summary>
    void BuildShapes()
    {
        MeshInstance3D Add(Node3D pivot, Mesh mesh)
        {
            var mi = new MeshInstance3D { Name = "Shape", Mesh = mesh };
            pivot.AddChild(mi);
            return mi;
        }
        _body = Pivot(this, 0f, HipHeight, 0f);
        _torso = Pivot(_body, 0f, 0.05f, 0f);
        Add(_torso, FigureShape.Get("gnome.torso", GnomeParts49.Torso));
        _head = Pivot(_torso, 0f, 0.48f, 0f);
        _headMesh = Add(_head, HeadMesh(false));
        _cap = Pivot(_head, 0f, 0.2f, 0.01f);
        _capParts = new[] { Add(_cap, FigureShape.Get("gnome.cap", GnomeParts49.Cap)) };
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            _leg[i] = Pivot(_body, side * 0.1f, 0f, 0f);
            Add(_leg[i], FigureShape.Get("gnome.leg", GnomeParts49.Leg));
            _arm[i] = Pivot(_torso, side * 0.24f, 0.36f, 0f);
            Add(_arm[i], FigureShape.Get("gnome.arm", GnomeParts49.Arm));
        }
    }

    /// <summary>With gear the beard is short: a soldier's rank marks and armour stay free.</summary>
    static Mesh HeadMesh(bool geared) => geared ? FigureShape.Get("gnome.head.short", s => GnomeParts49.Head(s, false)) : FigureShape.Get("gnome.head", s => GnomeParts49.Head(s, true));

    void Build()
    {
        if (_lowPoly) BuildSimple();
        else BuildShapes();
        _hand = Pivot(_arm[1], 0f, -0.26f, 0f);
        _back = Pivot(_torso, 0f, 0.28f, 0.22f);
        var gearAt = new[] { _head, _torso, _arm[0], _arm[1] };
        for (int i = 0; i < _gear.Length; i++)
        {
            _gear[i] = new MeshInstance3D { Name = "Gear" + i, Visible = false };
            gearAt[i].AddChild(_gear[i]);
        }
        ApplyTool();
        ApplyLoad();
        ApplyTeam();
    }

    /// <summary>The gnome from simple parts, for the bake of the far crowd.</summary>
    void BuildSimple()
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
                break; // 0.33: the shield is part of the soldier look (SoldierLook: on the left arm)
            case "spear": // 0.30 military: Speerträger (long shaft, iron tip up front)
                Part(root, new CylinderMesh { TopRadius = 0.015f, BottomRadius = 0.017f, Height = 1.1f, RadialSegments = 6, Rings = 1 }, Wood, 0f, -0.1f, 0.1f, rotation: new Vector3(1.25f, 0f, 0f));
                Part(root, new CylinderMesh { TopRadius = 0.0f, BottomRadius = 0.035f, Height = 0.14f, RadialSegments = 6, Rings = 1 }, Metal, 0f, 0.07f, 0.64f, rotation: new Vector3(1.25f, 0f, 0f));
                break;
            case "crossbow": // 0.45 Armbrustschütze (stock along the aim, the steel bow across its front end)
                Part(root, new BoxMesh { Size = new Vector3(0.045f, 0.06f, 0.5f) }, Wood, 0f, -0.05f, 0.12f);
                Part(root, new BoxMesh { Size = new Vector3(0.04f, 0.1f, 0.12f) }, Wood, 0f, -0.08f, -0.15f);
                foreach (float cx in new[] { -1f, 1f })
                    Part(root, new BoxMesh { Size = new Vector3(0.27f, 0.03f, 0.04f) }, Metal, cx * 0.13f, -0.03f, 0.31f, rotation: new Vector3(0f, cx * 0.3f, 0f));
                Part(root, new BoxMesh { Size = new Vector3(0.5f, 0.008f, 0.008f) }, Rope, 0f, -0.015f, 0.24f);
                Part(root, new BoxMesh { Size = new Vector3(0.014f, 0.014f, 0.3f) }, Metal, 0f, -0.01f, 0.2f); // the bolt
                break;
            case "bow": // 0.30 military: Bogenschütze (upright bow with its string, quiver on the back is the load)
                Part(root, new CylinderMesh { TopRadius = 0.018f, BottomRadius = 0.018f, Height = 0.12f, RadialSegments = 6, Rings = 1 }, Wood, 0f, -0.05f, 0.08f);
                Part(root, new CylinderMesh { TopRadius = 0.01f, BottomRadius = 0.016f, Height = 0.3f, RadialSegments = 6, Rings = 1 }, Wood, 0f, 0.13f, 0.05f, rotation: new Vector3(-0.35f, 0f, 0f));
                Part(root, new CylinderMesh { TopRadius = 0.016f, BottomRadius = 0.01f, Height = 0.3f, RadialSegments = 6, Rings = 1 }, Wood, 0f, -0.23f, 0.05f, rotation: new Vector3(0.35f, 0f, 0f));
                Part(root, new CylinderMesh { TopRadius = 0.004f, BottomRadius = 0.004f, Height = 0.62f, RadialSegments = 4, Rings = 1 }, Rope, 0f, -0.05f, -0.0f);
                break;
            default:
                root.Free(); // 0.49: a tool that is not held (siege engines) left a node behind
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
        string load = LoadKind(item);
        if (load == _load) return;
        _load = load;
        ApplyLoad();
    }

    static string LoadKind(string item) => string.IsNullOrEmpty(item) ? null
        : item.Contains("wood") || item.Contains("log") ? "wood"
        : item.Contains("stone") || item.Contains("flint") || item.Contains("ore") ? "stone"
        : "sack";

    void ApplyTool()
    {
        if (_hand == null) return;
        if (_tool != null && !_tools.ContainsKey(_tool))
        {
            var t = BuildTool(_tool);
            if (t != null && !_lowPoly) MergeChildren(t, "tool:" + _tool); // 0.33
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
            if (!_lowPoly) MergeChildren(l, "load:" + _load); // 0.33
            _back.AddChild(l);
            _loads[_load] = l;
        }
        foreach (var (k, l) in _loads) l.Visible = k == _load;
    }

    // ---------------------------------------------------------------- animation

    /// <summary>
    /// Advances the animation: <paramref name="speed"/> over ground (m/s), <paramref name="working"/>
    /// swings the tool (one swing per <paramref name="cycle"/> seconds). 0.33: <paramref name="strikeDriven"/>
    /// (fighting workers and soldiers): no looping swing - the unit holds its ready pose and swings once per
    /// <see cref="StartStrike"/> (UnitStrikeEvent), so the weapon comes down when the authority applies the damage.
    /// </summary>
    public void Animate(float dt, float speed, bool working, float cycle = 1f, bool strikeDriven = false)
    {
        if (_body == null) return;
        _time += dt;
        float k = 1f - Mathf.Exp(-dt * 8f);
        _move = Mathf.Lerp(_move, Mathf.Clamp(speed / 1.2f, 0f, 1f), k);
        bool striking = _strikeT >= 0f;
        _work = Mathf.Lerp(_work, working || striking ? 1f : 0f, 1f - Mathf.Exp(-dt * (striking ? 18f : 8f)));
        _carry = Mathf.Lerp(_carry, _load != null ? 1f : 0f, k);
        _pull = Mathf.Lerp(_pull, Pulls ? 1f : 0f, k);
        // Short legs: quick steps.
        _phase = Mathf.PosMod(_phase + speed / 0.9f * Mathf.Tau * dt, Mathf.Tau);
        if (striking)
        {
            _strikeT += dt;
            _workPhase = Mathf.Clamp(_strikeT / _strikeLen, 0f, 1f);
            if (_strikeT >= _strikeLen)
            {
                _strikeT = -1f;
                _workPhase = 0f;
            }
        }
        else if (strikeDriven) _workPhase = 0f; // ready pose between two blows
        else if (working || _work > 0.01f) _workPhase = Mathf.PosMod(_workPhase + dt / Mathf.Max(0.3f, cycle), 1f);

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
        float armR, wrist, lean, armL = 0f, armLz = 0f;
        bool bow = _tool is "bow" or "crossbow", spear = _tool == "spear";
        float push = 0f;
        if (bow) BowDraw(_workPhase, out armR, out armL, out armLz, out wrist, out lean); // 0.33: archers draw and loose
        else if (spear) Thrust(_workPhase, out armR, out wrist, out lean, out push); // 0.36: Speerträger thrust
        else Swing(_workPhase, out armR, out wrist, out lean);
        bool basket = _tool == "basket";

        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f, sign = i == 0 ? 1f : -1f;
            var leg = new Vector3(s * sign * 0.7f * _move, 0f, side * 0.04f);
            float armWalk = -s * sign * 0.55f * _move + 0.04f * breath * still;
            var arm = new Vector3(armWalk, 0f, side * (0.18f + 0.03f * breath * still));
            if (i == 0 && _carry > 0f) arm = arm.Lerp(new Vector3(0.35f, 0f, -0.25f), _carry * (1f - _work)); // holds the strap
            if (i == 1 && basket) arm = arm.Lerp(new Vector3(0.15f + armWalk * 0.3f, 0f, 0.2f), 1f - _work);
            if (_pull > 0.001f) arm = arm.Lerp(new Vector3(-0.1f, 0f, side * 0.12f), _pull); // 0.45
            if (_work > 0f)
            {
                var workArm = bow ? (i == 1 ? new Vector3(armR, 0f, -0.08f) : new Vector3(armL, 0f, armLz))
                    : i == 1 ? new Vector3(armR, 0f, 0.1f) : new Vector3(armR * 0.55f + 0.2f, 0f, -0.35f);
                var workLeg = new Vector3(i == 0 ? 0.25f : -0.2f, 0f, side * 0.06f);
                arm = arm.Lerp(workArm, _work);
                leg = leg.Lerp(workLeg, _work);
            }
            _leg[i].Rotation = leg;
            _arm[i].Rotation = arm;
        }

        float bob = Mathf.Abs(c) * 0.045f * _move + 0.008f * breath * still;
        _body.Position = new Vector3(0f, HipHeight + bob - 0.02f * _work, -push * _work); // 0.36: the thrust carries the body forward (-Z)
        float roll = s * 0.1f * _move; // waddle
        var torso = new Vector3(-0.08f * _move - 0.12f * _carry * (1f - _work) - 0.1f * _pull * _move, 0f, roll);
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
        _rest = Mathf.Lerp(_rest, resting ? 1f : 0f, 1f - Mathf.Exp(-dt * (resting ? 5f : 9f))); // 0.42: stands up quicker when he walks off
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

    // 0.48 (playtest: "the animation of gnomes at the store is crazy"): they swung their axe at the storehouse. Now they put the
    // tool away, take a piece from the pack, bend down and lay it down – or lift it from the ground over the shoulder.
    /// <summary>Seconds of one bend at the store.</summary>
    public const float HandleCycle = 1.5f;
    float _handle, _handlePhase;
    bool _handleIn;
    Node3D _piece;
    readonly Dictionary<string, Node3D> _pieces = new();

    /// <summary>Share of the store handling pose (0..1; tests).</summary>
    public float HandleAmount => _handle;
    /// <summary>A piece of the goods is in the hands (tests).</summary>
    public bool HoldsPiece => _piece?.Visible == true;

    // Handing in: 0 upright, hands at the shoulders (pack) – 0.25 – piece in front of the belly – 0.6 low – 0.72 let go – 1 upright.
    static readonly float[] HandlePhases = { 0f, 0.18f, 0.36f, 0.62f, 0.74f, 1f };
    static readonly float[] HandleArms = { 1.3f, 2.5f, 1.35f, 1.0f, 0.95f, 1.3f };
    static readonly float[] HandleLean = { -0.05f, 0.1f, -0.1f, -0.95f, -0.95f, -0.05f };

    /// <summary>
    /// 0.48: blends the pose at a store over the pose of <see cref="Animate"/> (call right after it). <paramref name="handIn"/>:
    /// piece by piece from the pack to the ground, otherwise from the ground onto the back.
    /// </summary>
    public void ApplyHandling(float dt, bool handling, bool handIn, string item)
    {
        if (_body == null) return;
        if (handling && _handle < 0.05f) { _handlePhase = 0f; _handleIn = handIn; }
        _handle = Mathf.Lerp(_handle, handling ? 1f : 0f, 1f - Mathf.Exp(-dt * 10f));
        bool away = _handle > 0.3f;
        if (_hand.Visible == away) _hand.Visible = !away; // the tool is put away
        if (_handle < 0.001f) { _handle = 0f; if (_piece != null) _piece.Visible = false; return; }
        _handlePhase = Mathf.PosMod(_handlePhase + dt / HandleCycle, 1f);
        float p = _handleIn ? _handlePhase : 1f - _handlePhase; // taking out runs backwards
        int seg = 0;
        while (seg < HandlePhases.Length - 2 && p >= HandlePhases[seg + 1]) seg++;
        float u = Mathf.SmoothStep(0f, 1f, (p - HandlePhases[seg]) / (HandlePhases[seg + 1] - HandlePhases[seg]));
        float arm = Mathf.Lerp(HandleArms[seg], HandleArms[seg + 1], u), lean = Mathf.Lerp(HandleLean[seg], HandleLean[seg + 1], u);
        float bend = Mathf.Clamp(-lean, 0f, 1f);
        _body.Position = _body.Position.Lerp(new Vector3(0f, HipHeight - 0.05f * bend, 0.08f * bend), _handle); // the hips go back
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            _leg[i].Rotation = _leg[i].Rotation.Lerp(new Vector3(0.22f * bend, 0f, side * 0.14f), _handle); // feet stay under the body
            _arm[i].Rotation = _arm[i].Rotation.Lerp(new Vector3(arm, 0f, -side * 0.3f), _handle);
        }
        _torso.Rotation = _torso.Rotation.Lerp(new Vector3(lean, 0f, 0f), _handle);
        _head.Rotation = _head.Rotation.Lerp(new Vector3(0.12f - 0.1f * bend, 0f, 0f), _handle);

        string kind = LoadKind(item) ?? "sack";
        if (!_pieces.TryGetValue(kind, out var piece))
        {
            piece = BuildPiece(kind);
            _torso.AddChild(piece);
            _pieces[kind] = piece;
        }
        if (_piece != null && _piece != piece) _piece.Visible = false;
        _piece = piece;
        piece.Visible = handling && _handle > 0.5f && p > 0.16f && p < 0.7f;
        piece.Position = new Vector3(0f, 0.36f - 0.31f * Mathf.Cos(arm), -0.31f * Mathf.Sin(arm)); // between the hands
    }

    /// <summary>One piece of the goods, as carried in both hands.</summary>
    Node3D BuildPiece(string kind)
    {
        var root = new Node3D { Name = "piece_" + kind, Visible = false };
        if (kind == "wood")
        {
            var along = new Vector3(0f, 0f, Mathf.Pi / 2);
            Part(root, new CylinderMesh { TopRadius = 0.06f, BottomRadius = 0.06f, Height = 0.46f, RadialSegments = 8, Rings = 1 }, Bark, 0f, 0f, 0f, along);
            Part(root, new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.05f, Height = 0.475f, RadialSegments = 8, Rings = 1 }, LogEnd, 0f, 0f, 0f, along);
        }
        else if (kind == "stone") Part(root, new SphereMesh { Radius = 0.12f, Height = 0.2f, RadialSegments = 7, Rings = 4 }, Stone, 0f, 0f, 0f);
        else
        {
            Part(root, new SphereMesh { Radius = 0.12f, Height = 0.24f, RadialSegments = 9, Rings = 5 }, Sack, 0f, 0f, 0f);
            Part(root, new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.025f, Height = 0.07f, RadialSegments = 7, Rings = 1 }, Sack, 0f, 0.14f, 0f);
            Part(root, new CylinderMesh { TopRadius = 0.034f, BottomRadius = 0.034f, Height = 0.02f, RadialSegments = 7, Rings = 1 }, Rope, 0f, 0.112f, 0f);
        }
        return root;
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

    // 0.36 (playtest: "the spear looks odd, they strike with it like with a club"): a level thrust. arm + wrist ≈ 3.4 rad
    // keeps the shaft (built at 1.25 rad in the hand) pointing forward; the hand draws back low, then shoots forward
    // at HitPhase with the body leaning in.
    static readonly float[] ThrustArm = { 1.0f, 0.55f, 1.6f, 1.0f };
    static readonly float[] ThrustWrist = { 2.35f, 2.85f, 1.85f, 2.35f };
    static readonly float[] ThrustLean = { -0.05f, 0.12f, -0.32f, -0.05f };
    static readonly float[] ThrustPush = { 0f, -0.04f, 0.12f, 0f };

    static void Thrust(float phase, out float arm, out float wrist, out float lean, out float push)
    {
        int seg = 0;
        while (seg < KeyPhase.Length - 2 && phase >= KeyPhase[seg + 1]) seg++;
        float u = Mathf.Clamp((phase - KeyPhase[seg]) / (KeyPhase[seg + 1] - KeyPhase[seg]), 0f, 1f);
        u = seg == 1 ? u * u : u * u * (3f - 2f * u); // the thrust accelerates
        arm = Mathf.Lerp(ThrustArm[seg], ThrustArm[seg + 1], u);
        wrist = Mathf.Lerp(ThrustWrist[seg], ThrustWrist[seg + 1], u);
        lean = Mathf.Lerp(ThrustLean[seg], ThrustLean[seg + 1], u);
        push = Mathf.Lerp(ThrustPush[seg], ThrustPush[seg + 1], u);
    }

    /// <summary>0.36: true when this gnome's blow is a thrust (spear; tests).</summary>
    public bool Thrusts => _tool == "spear";

    // ---------------------------------------------------------------- 0.33: strikes synced with the authority

    float _strikeT = -1f, _strikeLen = 1f;

    /// <summary>0.33: true while a blow started by <see cref="StartStrike"/> plays.</summary>
    public bool Striking => _strikeT >= 0f;
    /// <summary>0.33: blows started by the authority (UnitStrikeEvent; tests).</summary>
    public int StrikesShown { get; private set; }

    /// <summary>
    /// 0.33: one blow (bow: one draw and loose) that reaches its hit (<see cref="HitPhase"/>) after
    /// <paramref name="windup"/> seconds, when the authority applies the damage (UnitStrikeEvent).
    /// </summary>
    public void StartStrike(float windup) => StartStrike(windup, 0f);

    /// <summary>0.37: a blow that started <paramref name="elapsed"/> s ago (the model came later).</summary>
    /// <param name="tick">0.37: simulation tick of the blow's UnitStrikeEvent (GameEvent.Tick; -1 = unknown).</param>
    public void StartStrike(float windup, float elapsed, long tick = -1)
    {
        _strikeLen = Mathf.Max(0.15f, windup) / HitPhase;
        _strikeT = Mathf.Clamp(elapsed, 0f, _strikeLen);
        _workPhase = _strikeT / _strikeLen;
        StrikeTick = tick;
        StrikesShown++;
    }

    /// <summary>0.37: simulation tick at which the last blow started (its UnitStrikeEvent; -1 = unknown).</summary>
    public long StrikeTick { get; private set; } = -1;

    /// <summary>
    /// 0.37: phase (0..1) of the last blow at simulation tick <paramref name="tick"/>, from its start tick and length;
    /// -1 without a known start. The animation itself runs on the frame time; tests check the swing in ticks with this.
    /// </summary>
    public float PhaseAtTick(long tick) => StrikeTick < 0 ? -1f
        : Mathf.Clamp((float)((tick - StrikeTick) * Gnomeworks.Net.GameAuthority.TickSeconds / _strikeLen), 0f, 1f);

    // Bow keys (arm X: + = forward/up): both arms up front, the left hand draws the string back to the chin until
    // the release at HitPhase, then lets go and comes back.
    static readonly float[] BowPhase = { 0f, 0.6f, 0.68f, 1f };
    static readonly float[] BowArmL = { 1.45f, 1.05f, 1.55f, 1.45f };
    static readonly float[] BowArmLz = { 0.45f, 0.75f, 0.35f, 0.45f };

    static void BowDraw(float phase, out float armR, out float armL, out float armLz, out float wrist, out float lean)
    {
        int seg = 0;
        while (seg < BowPhase.Length - 2 && phase >= BowPhase[seg + 1]) seg++;
        float u = Mathf.Clamp((phase - BowPhase[seg]) / (BowPhase[seg + 1] - BowPhase[seg]), 0f, 1f);
        u = u * u * (3f - 2f * u);
        armR = 1.5f;
        armL = Mathf.Lerp(BowArmL[seg], BowArmL[seg + 1], u);
        armLz = Mathf.Lerp(BowArmLz[seg], BowArmLz[seg + 1], u);
        wrist = -1.45f; // the bow stands upright in the stretched hand
        lean = seg == 0 ? -0.05f * u : -0.05f;
    }

    // ---------------------------------------------------------------- 0.33: soldier gear (SoldierLook)

    /// <summary>0.33: pivots for gear of other looks (SoldierLook): head, torso, left arm, right hand.</summary>
    public Node3D HeadPivot => _head;
    public Node3D TorsoPivot => _torso;
    public Node3D LeftArmPivot => _arm[0];
    public Node3D RightArmPivot => _arm[1];
    /// <summary>0.33: wears soldier gear (the cap is hidden then).</summary>
    public bool Geared => _geared;
    /// <summary>0.33: the look key SoldierLook applied last (null = the worker look).</summary>
    public string LookKey { get; set; }

    /// <summary>
    /// 0.33: soldier gear: one mesh each on the head (helmet), the torso (armour, tunic, quiver), the left arm
    /// (shield, sleeve) and the right arm (sleeve); all null = the worker look with its cap again (unless
    /// <paramref name="hideCap"/>). Meshes carry their own (vertex colour) material.
    /// </summary>
    public void SetGear(Mesh head, Mesh torso, Mesh leftArm, Mesh rightArm, bool hideCap = false)
    {
        if (_body == null) return;
        var meshes = new[] { head, torso, leftArm, rightArm };
        _geared = hideCap;
        for (int i = 0; i < _gear.Length; i++)
        {
            _gear[i].Mesh = meshes[i];
            _gear[i].Visible = meshes[i] != null;
            _geared |= meshes[i] != null;
        }
        foreach (var part in _capParts) part.Visible = !_geared;
        if (_headMesh != null) _headMesh.Mesh = HeadMesh(_geared);
    }

    // ---------------------------------------------------------------- 0.33: merged limbs

    static readonly Dictionary<string, ArrayMesh> Merged = new();
    static StandardMaterial3D _vertexMat;

    /// <summary>0.33: material of the merged meshes (vertex colours as albedo, like the crowd).</summary>
    public static StandardMaterial3D VertexColorMaterial() =>
        _vertexMat ??= new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.85f };

    /// <summary>Replaces the direct mesh children of <paramref name="pivot"/> by one merged mesh (cached by <paramref name="key"/>).</summary>
    static MeshInstance3D MergeChildren(Node3D pivot, string key, bool team = false)
    {
        var parts = pivot.GetChildren().OfType<MeshInstance3D>().Where(m => m.Mesh != null).ToList();
        if (parts.Count < 2) return null;
        if (!Merged.TryGetValue(key, out var mesh))
        {
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            foreach (var mi in parts)
                Append(st, mi.Mesh, mi.Transform, team ? Colors.White : (mi.Mesh.SurfaceGetMaterial(0) as StandardMaterial3D)?.AlbedoColor ?? Colors.White);
            mesh = st.Commit();
            if (!team) mesh.SurfaceSetMaterial(0, VertexColorMaterial());
            Merged[key] = mesh;
        }
        foreach (var mi in parts)
        {
            pivot.RemoveChild(mi);
            mi.Free();
        }
        var merged = new MeshInstance3D { Name = "Merged", Mesh = mesh };
        pivot.AddChild(merged);
        return merged;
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
    internal static void Reduce(PrimitiveMesh mesh)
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
    public static (ArrayMesh Body, ArrayMesh Cap) BakeCrowd() => BakeCrowd(null, null);

    /// <summary>
    /// 0.33: the crowd bake of a dressed gnome: <paramref name="tool"/> in the hand (rest pose), and
    /// <paramref name="dress"/> adds gear (SoldierLook) and returns its team-coloured parts (baked white
    /// into the cap mesh, tinted by the instance colour).
    /// </summary>
    public static (ArrayMesh Body, ArrayMesh Cap) BakeCrowd(string tool, Func<WorkerModel, IEnumerable<MeshInstance3D>> dress)
    {
        var model = new WorkerModel();
        var team = new List<MeshInstance3D>();
        _lowPoly = true;
        try
        {
            model.Build();
            if (tool != null)
            {
                model._tool = tool;
                model.ApplyTool();
                model._hand.Rotation = new Vector3(1.0f, 0f, 0f); // the rest pose of Animate
            }
            if (dress != null) team.AddRange(dress(model));
        }
        finally
        {
            _lowPoly = false;
        }
        var caps = new HashSet<MeshInstance3D>(model._capParts.Where(c => c.Visible));
        caps.UnionWith(team);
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

    internal static void Append(SurfaceTool st, Mesh mesh, Transform3D xf, Color color)
    {
        var arrays = mesh.SurfaceGetArrays(0);
        var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
        var indices = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
        var colors = arrays[(int)Mesh.ArrayType.Color].VariantType == Variant.Type.Nil ? null : arrays[(int)Mesh.ArrayType.Color].AsColorArray(); // 0.33: merged and gear meshes
        var nb = xf.Basis.Inverse().Transposed();
        void Vertex(int i)
        {
            st.SetColor(colors != null && i < colors.Length ? colors[i] * color : color);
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
        mat = new StandardMaterial3D { AlbedoColor = color, Roughness = 0.85f, VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true };
        Materials[color] = mat;
        return mat;
    }
}
