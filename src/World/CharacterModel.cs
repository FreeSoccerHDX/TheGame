using System;
using System.Collections.Generic;
using Godot;

namespace Gnomeworks.World;

/// <summary>
/// Low-poly player figure (about 1.8 m) built from primitives, with procedural idle, walk,
/// run and swim animation and a one-handed tool swing (axe / pickaxe in the right hand).
/// Faces -Z; the origin lies between the feet. Every material has the x-ray pass, so the
/// figure stays visible behind trees and hills. The tunic takes the player colour
/// (<see cref="SetColorIndex"/>); used for the local player and for other players' figures.
/// </summary>
public partial class CharacterModel : Node3D
{
    static readonly Color Skin = new(0.86f, 0.64f, 0.5f);
    static readonly Color Hair = new(0.27f, 0.17f, 0.1f);
    static readonly Color Tunic = new(0.68f, 0.2f, 0.15f);
    static readonly Color TunicDark = new(0.52f, 0.15f, 0.12f);
    static readonly Color Pants = new(0.28f, 0.26f, 0.24f);
    static readonly Color Boots = new(0.25f, 0.16f, 0.1f);
    static readonly Color Leather = new(0.48f, 0.32f, 0.18f);
    static readonly Color LeatherDark = new(0.35f, 0.23f, 0.13f);
    static readonly Color Scarf = new(0.88f, 0.72f, 0.3f);
    static readonly Color Bedroll = new(0.44f, 0.52f, 0.42f);
    static readonly Color Brass = new(0.8f, 0.7f, 0.4f);
    static readonly Color Eye = new(0.08f, 0.06f, 0.05f);
    static readonly Color Wood = new(0.6f, 0.43f, 0.26f);
    static readonly Color WoodDark = new(0.42f, 0.29f, 0.17f);
    static readonly Color Stone = new(0.56f, 0.56f, 0.54f);
    static readonly Color StoneDark = new(0.47f, 0.47f, 0.46f);
    static readonly Color Cord = new(0.17f, 0.12f, 0.08f);

    /// <summary>Height of the pivot used for leaning; the water line while swimming.</summary>
    public const float ChestHeight = 1.25f;
    /// <summary>Phase of a tool swing (0..1) at which the tool hits.</summary>
    public const float StrikePhase = 0.55f;
    const float HipHeight = 0.94f;
    /// <summary>Stencil value written by the figure's materials and tested by its x-ray pass (shaders/fx_xray.gdshader).</summary>
    const int XrayStencil = 64;

    Node3D _body, _hips, _torso, _head;
    readonly Node3D[] _leg = new Node3D[2], _knee = new Node3D[2], _arm = new Node3D[2], _elbow = new Node3D[2];
    readonly Dictionary<Color, StandardMaterial3D> _materials = new();
    ShaderMaterial _xray;
    float _phase, _time, _move, _run, _swim, _air;

    // Player colour (Net.PlayerPalette): the tunic and its darker hem are tinted, the rest stays.
    int _colorIndex;
    Color? _silhouette;

    // Tool in the right hand: _hand is the wrist pivot at the right hand; a tool's handle runs
    // along -Y (continuing the forearm at wrist angle 0) and its edge / pick points to +Z, the
    // direction the head moves in during the downward strike.
    Node3D _hand;
    readonly Dictionary<string, Node3D> _tools = new();
    string _toolClass;
    Node3D _activeTool;
    float _work, _workPhase;

    /// <summary>Currently shown tool class ("axe", "pickaxe") or null.</summary>
    public string ToolClass => _toolClass;

    public override void _Ready() => Build();

    // ---------------------------------------------------------------- construction

    void Build()
    {
        _xray = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/fx_xray.gdshader") };

        _body = Pivot(this, 0f, ChestHeight, 0f);
        _hips = Pivot(_body, 0f, HipHeight - ChestHeight, 0f);
        Part(_hips, new BoxMesh { Size = new Vector3(0.34f, 0.16f, 0.22f) }, Pants, 0f, 0.0f, 0f);

        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f; // left = -X (the figure faces -Z)
            _leg[i] = Pivot(_hips, side * 0.1f, -0.02f, 0f);
            Part(_leg[i], new CapsuleMesh { Radius = 0.08f, Height = 0.5f, RadialSegments = 8, Rings = 2 }, Pants, 0f, -0.22f, 0f);
            _knee[i] = Pivot(_leg[i], 0f, -0.45f, 0f);
            Part(_knee[i], new CapsuleMesh { Radius = 0.07f, Height = 0.44f, RadialSegments = 8, Rings = 2 }, Pants, 0f, -0.2f, 0f);
            Part(_knee[i], new BoxMesh { Size = new Vector3(0.14f, 0.13f, 0.27f) }, Boots, 0f, -0.42f, -0.04f);
            Part(_knee[i], new CylinderMesh { TopRadius = 0.085f, BottomRadius = 0.085f, Height = 0.1f, RadialSegments = 8, Rings = 1 }, Boots, 0f, -0.33f, 0f);
        }

        _torso = Pivot(_hips, 0f, 0.12f, 0f);
        Part(_torso, new CylinderMesh { TopRadius = 0.21f, BottomRadius = 0.17f, Height = 0.56f, RadialSegments = 10, Rings = 1 }, Tunic, 0f, 0.22f, 0f, scale: new Vector3(1f, 1f, 0.74f));
        Part(_torso, new CylinderMesh { TopRadius = 0.19f, BottomRadius = 0.235f, Height = 0.2f, RadialSegments = 10, Rings = 1 }, TunicDark, 0f, -0.12f, 0f, scale: new Vector3(1f, 1f, 0.8f));
        Part(_torso, new CylinderMesh { TopRadius = 0.185f, BottomRadius = 0.185f, Height = 0.06f, RadialSegments = 10, Rings = 1 }, LeatherDark, 0f, -0.01f, 0f, scale: new Vector3(1f, 1f, 0.8f));
        Part(_torso, new BoxMesh { Size = new Vector3(0.07f, 0.06f, 0.03f) }, Brass, 0f, -0.01f, -0.15f);
        Part(_torso, new BoxMesh { Size = new Vector3(0.1f, 0.12f, 0.06f) }, Leather, 0.15f, -0.06f, -0.08f); // belt pouch
        Part(_torso, new CylinderMesh { TopRadius = 0.11f, BottomRadius = 0.16f, Height = 0.09f, RadialSegments = 10, Rings = 1 }, Scarf, 0f, 0.52f, 0f, scale: new Vector3(1f, 1f, 0.85f));

        // Backpack with bedroll: readable from above and shows which way the figure faces.
        Part(_torso, new BoxMesh { Size = new Vector3(0.3f, 0.36f, 0.16f) }, Leather, 0f, 0.25f, 0.2f);
        Part(_torso, new BoxMesh { Size = new Vector3(0.31f, 0.1f, 0.17f) }, LeatherDark, 0f, 0.4f, 0.2f);
        Part(_torso, new CylinderMesh { TopRadius = 0.075f, BottomRadius = 0.075f, Height = 0.38f, RadialSegments = 8, Rings = 1 }, Bedroll, 0f, 0.5f, 0.22f, rotation: new Vector3(0f, 0f, Mathf.Pi / 2f));

        _head = Pivot(_torso, 0f, 0.56f, 0f);
        Part(_head, new CylinderMesh { TopRadius = 0.055f, BottomRadius = 0.06f, Height = 0.08f, RadialSegments = 8, Rings = 1 }, Skin, 0f, 0.02f, 0f);
        Part(_head, new SphereMesh { Radius = 0.13f, Height = 0.27f, RadialSegments = 12, Rings = 6 }, Skin, 0f, 0.15f, 0f);
        Part(_head, new SphereMesh { Radius = 0.142f, Height = 0.142f, IsHemisphere = true, RadialSegments = 12, Rings = 4 }, Hair, 0f, 0.175f, 0.012f);
        Part(_head, new BoxMesh { Size = new Vector3(0.24f, 0.15f, 0.09f) }, Hair, 0f, 0.13f, 0.085f);
        Part(_head, new BoxMesh { Size = new Vector3(0.035f, 0.055f, 0.045f) }, Skin, 0f, 0.135f, -0.13f);
        for (int i = 0; i < 2; i++)
            Part(_head, new SphereMesh { Radius = 0.019f, Height = 0.038f, RadialSegments = 6, Rings = 3 }, Eye, i == 0 ? -0.047f : 0.047f, 0.165f, -0.118f);

        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            _arm[i] = Pivot(_torso, side * 0.25f, 0.44f, 0f);
            Part(_arm[i], new SphereMesh { Radius = 0.088f, Height = 0.176f, RadialSegments = 8, Rings = 4 }, Tunic, 0f, 0f, 0f);
            Part(_arm[i], new CapsuleMesh { Radius = 0.066f, Height = 0.36f, RadialSegments = 8, Rings = 2 }, Tunic, 0f, -0.15f, 0f);
            _elbow[i] = Pivot(_arm[i], 0f, -0.31f, 0f);
            Part(_elbow[i], new CapsuleMesh { Radius = 0.056f, Height = 0.3f, RadialSegments = 8, Rings = 2 }, Leather, 0f, -0.13f, 0f);
            Part(_elbow[i], new SphereMesh { Radius = 0.062f, Height = 0.124f, RadialSegments = 8, Rings = 4 }, Skin, 0f, -0.29f, 0f);
        }

        _hand = Pivot(_elbow[1], 0f, -0.29f, 0f);
        _hand.Name = "RightHand";
        _hand.Rotation = new Vector3(RestWrist, 0f, 0f);
        _handL = Pivot(_elbow[0], 0f, -0.29f, 0f); // 0.42: the bow is held in the left hand (CharacterModelBow.cs)
        _handL.Name = "LeftHand";
        ApplyTool();
        ApplyColors();
    }

    // ---------------------------------------------------------------- player colour

    /// <summary>Palette index of the figure (Net.PlayerInfo.ColorIndex); 0 = the single-player red.</summary>
    public int ColorIndex => _colorIndex;

    /// <summary>Tints tunic and sleeves with a player colour (Net.PlayerPalette); 0 = the single-player look.</summary>
    public void SetColorIndex(int index)
    {
        _colorIndex = ((index % Net.NetConst.ColorCount) + Net.NetConst.ColorCount) % Net.NetConst.ColorCount;
        ApplyColors(); // before _Ready the colour is applied when the figure is built
    }

    /// <summary>
    /// Colour of the silhouette drawn where something hides the figure; null = the default warm
    /// tone (local player). Other players use their own colour, so they can be told apart behind trees.
    /// </summary>
    public void SetSilhouetteColor(Color? color)
    {
        _silhouette = color;
        ApplyColors();
    }

    /// <summary>Tunic colour of a palette index (index 0 is exactly the single-player tunic).</summary>
    public static Color TunicColor(int index)
    {
        if (index == 0) return Tunic;
        var (r, g, b) = Net.PlayerPalette.Rgb(index);
        return new Color(r, g, b);
    }

    /// <summary>Darker shade of <see cref="TunicColor"/> for the hem (same ratio as the single-player look).</summary>
    public static Color TunicDarkColor(int index) => index == 0 ? TunicDark : TunicColor(index).Darkened(0.235f);

    void ApplyColors()
    {
        if (_xray == null) return;
        // The tunic materials are shared by all tunic parts of this figure (Material caches by colour key).
        Material(Tunic).AlbedoColor = TunicColor(_colorIndex);
        Material(TunicDark).AlbedoColor = TunicDarkColor(_colorIndex);
        // Nil removes the override: the shader's own default colour applies again.
        _xray.SetShaderParameter(SilhouetteParam, _silhouette is { } c ? c : new Variant());
    }

    static readonly StringName SilhouetteParam = "color";

    // ---------------------------------------------------------------- tools

    /// <summary>Stone axe: wooden handle (~0.58 m), wedge-shaped stone head, cord lashing.</summary>
    Node3D BuildAxe()
    {
        var root = new Node3D { Name = "Axe" };
        Part(root, new CylinderMesh { TopRadius = 0.021f, BottomRadius = 0.024f, Height = 0.58f, RadialSegments = 6, Rings = 1 }, Wood, 0f, -0.215f, 0f);
        Part(root, new CylinderMesh { TopRadius = 0.027f, BottomRadius = 0.027f, Height = 0.03f, RadialSegments = 6, Rings = 1 }, WoodDark, 0f, 0.07f, 0f);

        const float hy = -0.44f; // head height on the handle
        // Stone head: thick butt behind the handle, body round the handle, then a wedge that
        // thins to a sharp, flared edge at +Z. Rings: (z, half height, half thickness).
        var head = Wedge(new[]
        {
            new Vector3(-0.07f, 0.034f, 0.026f),
            new Vector3(-0.035f, 0.045f, 0.036f),
            new Vector3(0.045f, 0.052f, 0.036f),
            new Vector3(0.2f, 0.082f, 0.004f),
        });
        head.SurfaceSetMaterial(0, Material(Stone));
        root.AddChild(new MeshInstance3D { Mesh = head, Position = new Vector3(0f, hy, 0f) });

        // Lashing: bands round the handle above and below the head, crossed bands over the stone.
        var band = new CylinderMesh { TopRadius = 0.031f, BottomRadius = 0.031f, Height = 0.024f, RadialSegments = 6, Rings = 1 };
        Part(root, band, Cord, 0f, hy + 0.065f, 0f);
        Part(root, (CylinderMesh)band.Duplicate(), Cord, 0f, hy - 0.065f, 0f);
        Part(root, new BoxMesh { Size = new Vector3(0.076f, 0.018f, 0.112f) }, Cord, 0f, hy, -0.004f, rotation: new Vector3(0.55f, 0f, 0f));
        Part(root, new BoxMesh { Size = new Vector3(0.076f, 0.018f, 0.112f) }, Cord, 0f, hy, -0.004f, rotation: new Vector3(-0.55f, 0f, 0f));
        return root;
    }

    /// <summary>Stone pickaxe: wooden handle (~0.62 m), pointed double-ended stone head, lashing.</summary>
    Node3D BuildPickaxe()
    {
        var root = new Node3D { Name = "Pickaxe" };
        Part(root, new CylinderMesh { TopRadius = 0.021f, BottomRadius = 0.024f, Height = 0.62f, RadialSegments = 6, Rings = 1 }, Wood, 0f, -0.24f, 0f);
        Part(root, new CylinderMesh { TopRadius = 0.027f, BottomRadius = 0.027f, Height = 0.03f, RadialSegments = 6, Rings = 1 }, WoodDark, 0f, 0.07f, 0f);

        const float hy = -0.5f;
        Part(root, new BoxMesh { Size = new Vector3(0.062f, 0.075f, 0.085f) }, Stone, 0f, hy, 0f);
        // Two points, curved slightly towards the hand: the striking one (+Z) is the longer.
        const float tilt = 0.2f;
        float sn = Mathf.Sin(tilt), cs = Mathf.Cos(tilt);
        const float front = 0.22f, back = 0.17f;
        Part(root, new CylinderMesh { TopRadius = 0.003f, BottomRadius = 0.034f, Height = front, RadialSegments = 6, Rings = 1 }, Stone,
            0f, hy + sn * (0.035f + front * 0.5f), cs * (0.035f + front * 0.5f), rotation: new Vector3(Mathf.Pi / 2f - tilt, 0f, 0f));
        Part(root, new CylinderMesh { TopRadius = 0.003f, BottomRadius = 0.032f, Height = back, RadialSegments = 6, Rings = 1 }, StoneDark,
            0f, hy + sn * (0.035f + back * 0.5f), -cs * (0.035f + back * 0.5f), rotation: new Vector3(-(Mathf.Pi / 2f - tilt), 0f, 0f));

        var band = new CylinderMesh { TopRadius = 0.031f, BottomRadius = 0.031f, Height = 0.024f, RadialSegments = 6, Rings = 1 };
        Part(root, band, Cord, 0f, hy + 0.055f, 0f);
        Part(root, (CylinderMesh)band.Duplicate(), Cord, 0f, hy - 0.055f, 0f);
        Part(root, new BoxMesh { Size = new Vector3(0.07f, 0.018f, 0.098f) }, Cord, 0f, hy, 0f, rotation: new Vector3(0.6f, 0f, 0f));
        Part(root, new BoxMesh { Size = new Vector3(0.07f, 0.018f, 0.098f) }, Cord, 0f, hy, 0f, rotation: new Vector3(-0.6f, 0f, 0f));
        return root;
    }

    /// <summary>Claw hammer (0.13): wooden handle (~0.4 m), iron head with a face and a split claw.</summary>
    Node3D BuildHammer()
    {
        var root = new Node3D { Name = "Hammer" };
        Part(root, new CylinderMesh { TopRadius = 0.018f, BottomRadius = 0.022f, Height = 0.42f, RadialSegments = 6, Rings = 1 }, Wood, 0f, -0.15f, 0f);
        Part(root, new CylinderMesh { TopRadius = 0.024f, BottomRadius = 0.024f, Height = 0.03f, RadialSegments = 6, Rings = 1 }, WoodDark, 0f, 0.05f, 0f);
        const float hy = -0.36f;
        Part(root, new BoxMesh { Size = new Vector3(0.05f, 0.05f, 0.09f) }, StoneDark, 0f, hy, 0.02f);
        Part(root, new CylinderMesh { TopRadius = 0.03f, BottomRadius = 0.03f, Height = 0.05f, RadialSegments = 8, Rings = 1 }, Stone,
            0f, hy, 0.085f, rotation: new Vector3(Mathf.Pi / 2f, 0f, 0f));
        Part(root, new BoxMesh { Size = new Vector3(0.04f, 0.022f, 0.1f) }, StoneDark, 0f, hy + 0.012f, -0.07f, rotation: new Vector3(-0.35f, 0f, 0f));
        return root;
    }

    /// <summary>
    /// Flat-shaded convex solid along +Z from rectangular cross-sections (z, half height along Y,
    /// half thickness along X), capped at both ends.
    /// </summary>
    static ArrayMesh Wedge(Vector3[] rings)
    {
        int n = rings.Length;
        var v = new Vector3[n * 4];
        var centre = Vector3.Zero;
        for (int k = 0; k < n; k++)
        {
            var (z, h, t) = (rings[k].X, rings[k].Y, rings[k].Z);
            v[k * 4 + 0] = new Vector3(-t, -h, z);
            v[k * 4 + 1] = new Vector3(t, -h, z);
            v[k * 4 + 2] = new Vector3(t, h, z);
            v[k * 4 + 3] = new Vector3(-t, h, z);
            for (int c = 0; c < 4; c++) centre += v[k * 4 + c];
        }
        centre /= v.Length;

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetSmoothGroup(uint.MaxValue); // flat normals
        void Tri(Vector3 a, Vector3 b, Vector3 c)
        {
            // Godot's front faces are clockwise seen from outside: (b-a)×(c-a) points inwards.
            var outward = (a + b + c) / 3f - centre;
            if ((b - a).Cross(c - a).Dot(outward) > 0f) (b, c) = (c, b);
            st.AddVertex(a);
            st.AddVertex(b);
            st.AddVertex(c);
        }
        for (int k = 0; k < n - 1; k++)
        for (int c = 0; c < 4; c++)
        {
            Vector3 a0 = v[k * 4 + c], a1 = v[k * 4 + (c + 1) % 4], b0 = v[(k + 1) * 4 + c], b1 = v[(k + 1) * 4 + (c + 1) % 4];
            Tri(a0, a1, b1);
            Tri(a0, b1, b0);
        }
        int last = (n - 1) * 4;
        Tri(v[0], v[1], v[2]);
        Tri(v[0], v[2], v[3]);
        Tri(v[last], v[last + 1], v[last + 2]);
        Tri(v[last], v[last + 2], v[last + 3]);
        st.GenerateNormals();
        return st.Commit();
    }

    void ApplyTool()
    {
        if (_hand == null) return;
        Node3D next = null;
        if (!string.IsNullOrEmpty(_toolClass) && !_tools.TryGetValue(_toolClass, out next))
        {
            next = _toolClass switch
            {
                "axe" => BuildAxe(),
                "pickaxe" => BuildPickaxe(),
                "hammer" => BuildHammer(), // 0.13: construction (PlayerBuilding.cs)
                "club" => BuildClub(), // 0.14 combat (CharacterModelWeapons.cs)
                "spear" => BuildSpear(),
                "sword" => BuildSword(), // 0.34 weapons (CharacterModelWeapons.cs)
                "bow" => BuildBow(),
                _ => null,
            };
            if (next != null)
            {
                if (_toolClass == "bow") HoldBow(next); // 0.42: in the left hand, the string towards the figure
                else _hand.AddChild(next);
                _tools[_toolClass] = next;
            }
        }
        foreach (var tool in _tools.Values) tool.Visible = tool == next;
        _activeTool = next;
    }

    static Node3D Pivot(Node3D parent, float x, float y, float z)
    {
        var node = new Node3D { Position = new Vector3(x, y, z) };
        parent.AddChild(node);
        return node;
    }

    void Part(Node3D parent, PrimitiveMesh mesh, Color color, float x, float y, float z, Vector3? rotation = null, Vector3? scale = null)
    {
        mesh.Material = Material(color);
        parent.AddChild(new MeshInstance3D
        {
            Mesh = mesh,
            Position = new Vector3(x, y, z),
            Rotation = rotation ?? Vector3.Zero,
            Scale = scale ?? Vector3.One,
        });
    }

    StandardMaterial3D Material(Color color)
    {
        if (_materials.TryGetValue(color, out var mat)) return mat;
        mat = new StandardMaterial3D
        {
            AlbedoColor = color,
            Roughness = 0.82f,
            NextPass = _xray,
            // Marks the figure's own pixels, so its x-ray silhouette never covers itself.
            StencilMode = BaseMaterial3D.StencilModeEnum.Custom,
            StencilFlags = (int)BaseMaterial3D.StencilFlagsEnum.Write,
            StencilCompare = BaseMaterial3D.StencilCompareEnum.Always,
            StencilReference = XrayStencil,
        };
        _materials[color] = mat;
        return mat;
    }

    // ---------------------------------------------------------------- animation

    /// <summary>Shows a tool in the right hand: "axe", "pickaxe" or null (empty hand).</summary>
    public void SetTool(string toolClass)
    {
        _toolClass = string.IsNullOrEmpty(toolClass) ? null : toolClass;
        ApplyTool(); // before _Ready the choice is applied when the figure is built
    }

    /// <summary>
    /// Advances the procedural animation. <paramref name="speed"/> is the ground speed in m/s;
    /// <paramref name="backward"/> plays the stride in reverse (walking away from the aim direction).
    /// <paramref name="workPhase"/>: -1 = not working, otherwise the phase 0..1 of a tool swing
    /// (the hit lands at <see cref="StrikePhase"/>).
    /// </summary>
    public void Animate(float dt, float speed, bool swimming, bool backward, float workPhase = -1f, bool airborne = false)
    {
        if (_body == null) return;
        _time += dt;
        // Jump pose weight (0.10): knees tucked, arms up; fades in fast and out a little slower.
        _air = Mathf.Lerp(_air, airborne && !swimming ? 1f : 0f, 1f - Mathf.Exp(-dt * (airborne ? 14f : 10f)));
        if (!airborne && _air < 0.002f) _air = 0f;
        float k = 1f - Mathf.Exp(-dt * 8f);
        _move = Mathf.Lerp(_move, Mathf.Clamp(speed / 1.2f, 0f, 1f), k);
        _run = Mathf.Lerp(_run, Mathf.Clamp((speed - 4.6f) / 2.4f, 0f, 1f), k);
        _swim = Mathf.Lerp(_swim, swimming ? 1f : 0f, 1f - Mathf.Exp(-dt * 5f));

        float stride = swimming ? 1.6f : Mathf.Lerp(1.55f, 2.5f, _run);
        float rate = speed / stride * Mathf.Tau;
        if (swimming) rate = Mathf.Max(rate, 2.4f); // keep paddling while floating
        _phase = Mathf.PosMod(_phase + rate * dt * (backward ? -1f : 1f), Mathf.Tau);

        // Work weight: fades the swing in and out, so starting and stopping never snaps.
        bool working = workPhase >= 0f && !swimming;
        if (working) _workPhase = Mathf.Clamp(workPhase, 0f, 1f);
        else if (_work > 0f && _workPhase > StrikePhase) _workPhase = Mathf.Min(1f, _workPhase + dt * 1.2f); // finish the recovery
        _work = Mathf.Lerp(_work, working ? 1f : 0f, 1f - Mathf.Exp(-dt * (working ? 9f : 7f)));
        if (!working && _work < 0.002f) _work = 0f;

        float s = Mathf.Sin(_phase), c = Mathf.Cos(_phase);
        float breath = Mathf.Sin(_time * 1.9f);
        float still = 1f - _move;
        float legAmp = Mathf.Lerp(0.5f, 0.85f, _run) * _move;
        float armAmp = Mathf.Lerp(0.42f, 0.75f, _run) * _move;
        float kneeAmp = Mathf.Lerp(0.55f, 1.15f, _run) * _move;
        float stroke = 0.5f + 0.5f * s; // 0..1 over a swim stroke

        Span<float> pose = stackalloc float[Channels];
        if (_work > 0f) SamplePose(KeysOf(_toolClass), _workPhase, pose); // 0.34: pulling saplings, drinking; 0.36: the spear thrusts
        float w = _work;
        float bend = pose[Bend];

        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            float sign = i == 0 ? 1f : -1f; // legs and arms swing in opposite phase
            float swing = s * sign;          // + = leg in front
            float swingVel = c * sign;       // + = leg swinging forward

            float legWalk = swing * legAmp;
            float kneeWalk = -(0.06f + Mathf.Max(0f, swingVel) * kneeAmp);
            float armWalk = -swing * armAmp + 0.03f * breath * still;
            float armSpreadWalk = side * (0.09f + 0.02f * breath * still);
            float elbowWalk = 0.2f + 0.7f * _run + Mathf.Max(0f, -swing) * 0.25f * _move;

            float legSwim = -0.3f + swing * 0.3f;
            float kneeSwim = -0.25f - 0.3f * Mathf.Max(0f, swingVel);
            float armSwim = 1.35f + 0.25f * c;
            float armSpreadSwim = side * (0.25f + 0.6f * stroke);
            float elbowSwim = 0.25f + 0.6f * (1f - stroke);

            var leg = new Vector3(Mathf.Lerp(legWalk, legSwim, _swim), 0f, side * 0.03f);
            var knee = new Vector3(Mathf.Lerp(kneeWalk, kneeSwim, _swim), 0f, 0f);
            var arm = new Vector3(Mathf.Lerp(armWalk, armSwim, _swim), 0f, Mathf.Lerp(armSpreadWalk, armSpreadSwim, _swim));
            var elbow = new Vector3(Mathf.Lerp(elbowWalk, elbowSwim, _swim), 0f, 0f);

            if (w > 0f)
            {
                // Stable stance: left foot forward, right foot back, knees bend into the hit.
                var workLeg = i == 0 ? new Vector3(0.2f, 0f, -0.08f) : new Vector3(-0.16f, 0f, 0.08f);
                var workKnee = new Vector3(i == 0 ? -(0.16f + 0.22f * bend) : -(0.1f + 0.16f * bend), 0f, 0f);
                var workArm = i == 1 ? new Vector3(pose[ArmRX], BowArmY(i), pose[ArmRZ]) : new Vector3(pose[ArmLX], BowArmY(i), pose[ArmLZ]);
                var workElbow = new Vector3(i == 1 ? pose[ElbowR] : pose[ElbowL], 0f, 0f);
                float stand = w * (1f - _move); // 0.40: the legs walk on while he swings on the move
                leg = leg.Lerp(workLeg, stand);
                knee = knee.Lerp(workKnee, stand);
                arm = arm.Lerp(workArm, w);
                elbow = elbow.Lerp(workElbow, w);
            }

            if (_air > 0f)
            {
                // In the air: one knee up in front, the other leg trailing, arms raised to the sides.
                var airLeg = new Vector3(i == 0 ? 0.55f : -0.15f, 0f, side * 0.06f);
                var airKnee = new Vector3(i == 0 ? -1.0f : -0.55f, 0f, 0f);
                var airArm = new Vector3(i == 0 ? 0.5f : -0.2f, 0f, side * 0.55f);
                var airElbow = new Vector3(0.5f, 0f, 0f);
                float a = _air * (1f - w);
                leg = leg.Lerp(airLeg, a);
                knee = knee.Lerp(airKnee, a);
                arm = arm.Lerp(airArm, a);
                elbow = elbow.Lerp(airElbow, a);
            }

            _leg[i].Rotation = leg;
            _knee[i].Rotation = knee;
            _arm[i].Rotation = arm;
            _elbow[i].Rotation = elbow;
        }

        float land = 1f - _swim;
        float bob = (Mathf.Abs(c) - 1f) * 0.06f * _move * land + 0.006f * breath * still * land;
        float twist = s * 0.12f * _move * land;
        float bodyY = ChestHeight + bob;
        var torso = new Vector3(-(0.05f * _move + 0.16f * _run) * land, twist, 0f);
        var head = new Vector3(0.05f * _run * land + 0.5f * _swim, -twist * 0.7f, 0f);
        float wrist = RestWrist - 0.35f * _run;
        if (w > 0f)
        {
            bodyY = Mathf.Lerp(bodyY, ChestHeight - 0.012f - 0.03f * bend + 0.004f * breath, w);
            torso = torso.Lerp(new Vector3(pose[TorsoX], pose[TorsoY], 0f), w);
            head = head.Lerp(new Vector3(pose[HeadX], -0.75f * pose[TorsoY], 0f), w);
            wrist = Mathf.Lerp(wrist, pose[Wrist], w);
        }
        _body.Position = new Vector3(0f, bodyY, 0f);
        _body.Rotation = new Vector3(-0.6f * _swim, 0f, 0f);
        _torso.Rotation = torso;
        _head.Rotation = head;
        _hand.Rotation = new Vector3(wrist, 0f, 0f);
        if (_activeTool != null) _activeTool.Visible = _swim < 0.5f; // stowed while swimming
        if (_bow != null && _activeTool == _bow) AnimateBow(w); // 0.42 (CharacterModelBow.cs)
    }

    // ---------------------------------------------------------------- work swing

    // Channels of a work pose (radians, Bend 0..1). Arm X: + = forward/up; elbow X: + = bend;
    // wrist: + = tool head tilts forward (towards local -Z); torso X: - = lean forward; torso Y: + = turn left.
    const int TorsoX = 0, TorsoY = 1, HeadX = 2, ArmRX = 3, ArmRZ = 4, ElbowR = 5, Wrist = 6, ArmLX = 7, ArmLZ = 8, ElbowL = 9, Bend = 10, Channels = 11;
    const float RestWrist = 0.5f;

    // Keys: ready (hold) → wind-up peak → strike (StrikePhase) → follow-through → back to ready.
    static readonly float[] KeyPhases = { 0f, 0.1f, 0.42f, StrikePhase, 0.66f, 1f };

    //                                   TorsoX TorsoY HeadX  ArmRX  ArmRZ ElbowR Wrist  ArmLX  ArmLZ  ElbowL Bend
    static readonly float[] AxeReady = { -0.06f, 0.05f, -0.25f, 0.30f, 0.14f, 0.50f, 0.45f, 0.12f, -0.12f, 0.35f, 0.2f };
    static readonly float[] AxeWind = { 0.08f, -0.50f, -0.40f, 2.70f, 0.40f, 1.45f, 1.00f, 0.90f, -0.20f, 0.55f, 0.1f };
    static readonly float[] AxeHit = { -0.30f, 0.28f, -0.08f, 1.05f, 0.04f, 0.12f, 1.15f, -0.20f, -0.32f, 0.30f, 1f };
    static readonly float[] AxeFollow = { -0.33f, 0.33f, -0.06f, 0.85f, 0.00f, 0.18f, 0.95f, -0.26f, -0.36f, 0.35f, 0.95f };
    static readonly float[][] AxeKeys = { AxeReady, AxeReady, AxeWind, AxeHit, AxeFollow, AxeReady };

    static readonly float[] PickReady = { -0.08f, 0.04f, -0.28f, 0.28f, 0.14f, 0.45f, 0.35f, 0.12f, -0.12f, 0.35f, 0.2f };
    static readonly float[] PickWind = { 0.12f, -0.30f, -0.45f, 2.85f, 0.22f, 1.65f, 0.90f, 0.80f, -0.22f, 0.50f, 0.1f };
    static readonly float[] PickHit = { -0.45f, 0.14f, -0.02f, 0.92f, 0.03f, 0.10f, 0.72f, -0.18f, -0.30f, 0.30f, 1f };
    static readonly float[] PickFollow = { -0.50f, 0.17f, 0.00f, 0.78f, 0.00f, 0.14f, 0.60f, -0.24f, -0.34f, 0.35f, 1f };
    static readonly float[][] PickaxeKeys = { PickReady, PickReady, PickWind, PickHit, PickFollow, PickReady };

    // 0.13 hammering at a construction site: a short overhead swing from the elbow, bent over the work.
    static readonly float[] HammerReady = { -0.25f, 0.10f, -0.10f, 0.55f, 0.10f, 0.90f, 0.70f, 0.55f, -0.15f, 0.60f, 0.45f };
    static readonly float[] HammerWind = { -0.15f, -0.05f, -0.25f, 1.95f, 0.20f, 1.70f, 1.20f, 0.60f, -0.18f, 0.65f, 0.4f };
    static readonly float[] HammerHit = { -0.42f, 0.12f, 0.05f, 0.70f, 0.05f, 0.35f, 1.05f, 0.50f, -0.20f, 0.60f, 0.6f };
    static readonly float[] HammerFollow = { -0.44f, 0.12f, 0.06f, 0.62f, 0.04f, 0.40f, 0.95f, 0.50f, -0.20f, 0.60f, 0.6f };
    static readonly float[][] HammerKeys = { HammerReady, HammerReady, HammerWind, HammerHit, HammerFollow, HammerReady };

    // 0.34 pulling a sapling (PlayerSaplingPull.cs): bend down, grip low with both hands, pull up and back, stand.
    static readonly float[] PullReady = { -0.10f, 0.00f, -0.20f, 0.35f, 0.10f, 0.45f, 0.50f, 0.35f, -0.10f, 0.45f, 0.3f };
    static readonly float[] PullDown = { -0.85f, 0.05f, 0.25f, 0.95f, 0.08f, 0.15f, 0.30f, 0.95f, -0.08f, 0.15f, 1f };
    static readonly float[] PullGrip = { -0.95f, 0.00f, 0.30f, 0.80f, 0.05f, 0.30f, 0.20f, 0.80f, -0.05f, 0.30f, 1f };
    static readonly float[] PullUp = { 0.12f, -0.05f, -0.15f, 0.55f, 0.12f, 1.55f, 0.60f, 0.55f, -0.12f, 1.55f, 0.35f };
    static readonly float[][] PullKeys = { PullReady, PullReady, PullDown, PullGrip, PullUp, PullReady };
    // 0.34 drinking at a well (PlayerWellDrink.cs): bent over the bucket, both hands scoop, come up to the mouth
    // with the head tipped back for a sip, then down again – no swing, no hit.
    /// <summary>Tool class of the drinking gesture (empty hands, DrinkKeys).</summary>
    public const string DrinkTool = "drink";
    static readonly float[] DrinkScoop = { -0.38f, 0.00f, -0.32f, 0.78f, -0.12f, 0.30f, 0.30f, 0.78f, 0.12f, 0.30f, 0.55f };
    static readonly float[] DrinkLift = { -0.05f, 0.00f, 0.00f, 0.80f, -0.30f, 1.85f, 0.60f, 0.80f, 0.30f, 1.85f, 0.25f };
    static readonly float[] DrinkSip = { 0.06f, 0.00f, 0.38f, 0.95f, -0.32f, 2.10f, 0.70f, 0.95f, 0.32f, 2.10f, 0.15f };
    static readonly float[][] DrinkKeys = { DrinkScoop, DrinkScoop, DrinkLift, DrinkSip, DrinkSip, DrinkScoop };

    // 0.36 (playtest: "attacking with the spear looks odd, he strikes like with a club"): a thrust. The spear stays level
    // (arm + elbow + wrist ≈ 1.55 rad points the shaft's tip forward), the hand draws back to the hip, then the arm
    // shoots straight forward with the body leaning in; the left hand guides the shaft in front.
    static readonly float[] SpearReady = { -0.08f, 0.15f, -0.10f, 0.35f, 0.12f, 0.90f, 0.30f, 0.55f, -0.15f, 0.90f, 0.25f };
    static readonly float[] SpearDraw = { 0.06f, -0.35f, -0.15f, -0.15f, 0.20f, 1.45f, 0.25f, 0.70f, -0.20f, 1.00f, 0.20f };
    static readonly float[] SpearThrust = { -0.32f, 0.30f, 0.05f, 1.30f, 0.02f, 0.05f, 0.20f, 1.20f, -0.10f, 0.30f, 1.00f };
    static readonly float[] SpearHold = { -0.30f, 0.28f, 0.04f, 1.20f, 0.02f, 0.12f, 0.23f, 1.10f, -0.10f, 0.35f, 0.90f };
    static readonly float[][] SpearKeys = { SpearReady, SpearReady, SpearDraw, SpearThrust, SpearHold, SpearReady };

    /// <summary>0.36: the keys of a tool's work swing (the spear thrusts).</summary>
    static float[][] KeysOf(string toolClass) => toolClass switch
    {
        "pickaxe" => PickaxeKeys,
        "hammer" => HammerKeys,
        "pull" => PullKeys,
        DrinkTool => DrinkKeys,
        "spear" => SpearKeys,
        "bow" => BowKeys, // 0.42 (CharacterModelBow.cs)
        _ => AxeKeys,
    };

    /// <summary>0.36: true when the figure's swing is a thrust (tests).</summary>
    public bool Thrusts => _toolClass == "spear";

    static void SamplePose(float[][] keys, float phase, Span<float> pose)
    {
        int seg = 0;
        while (seg < KeyPhases.Length - 2 && phase >= KeyPhases[seg + 1]) seg++;
        float u = Mathf.Clamp((phase - KeyPhases[seg]) / (KeyPhases[seg + 1] - KeyPhases[seg]), 0f, 1f);
        u = seg switch
        {
            2 => u * u,                   // strike: accelerates into the hit
            3 => 1f - (1f - u) * (1f - u), // follow-through: brakes after the hit
            _ => u * u * (3f - 2f * u),    // hold, wind-up, recovery: ease in and out
        };
        float[] a = keys[seg], b = keys[seg + 1];
        for (int ch = 0; ch < Channels; ch++) pose[ch] = Mathf.Lerp(a[ch], b[ch], u);
    }
}
