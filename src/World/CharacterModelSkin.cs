using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Net;
using static Gnomeworks.World.SkinShape;

namespace Gnomeworks.World;

// The hero's look (Net/HeroSkin.cs, chosen in UI/SkinEditor.cs): sizes, colours and exchangeable parts of the gnome.
//
// Rule that keeps every part attached: a part hangs on a joint and is scaled round a pivot that lies inside the body, and
// every solid of the part overlaps the body or another solid of the same part at that pivot. So no size, angle or
// animation can lift it off. What follows a curved surface (mouths) or depends on another value (glasses) is computed
// instead of scaled. SkinSheet (src/Tour) checks this for random looks: --skin-check.
public partial class CharacterModel
{
    HeroSkin _skin = HeroSkin.Default;
    Node3D _figure;
    readonly Dictionary<string, Node3D> _named = new();
    readonly Dictionary<string, Color> _modelColors = new();
    readonly List<Node3D> _skinParts = new();
    Node3D _spinner, _cape, _tail;
    readonly Node3D[] _wings = new Node3D[2];
    float _wingRate, _wingSwing, _beardLean;

    /// <summary>Meshes of the exchangeable parts, shared by all figures (the materials are each figure's own).</summary>
    static readonly Dictionary<string, (ArrayMesh Mesh, string[] Materials)> PartMeshes = new();

    static readonly Vector3 HeadPivot = new(0f, 0.95f, 0f), TorsoPivot = new(0f, 0.45f, 0f), BeardPivot = new(0f, 1.05f, -0.12f);

    /// <summary>The look shown now.</summary>
    public HeroSkin Skin => _skin;
    /// <summary>Height of the figure's highest point above his feet in the rest pose (name tag, preview camera).</summary>
    public float TopHeight { get; private set; } = 1.75f;

    /// <summary>Dresses the figure; before _Ready the look is applied when the figure is built.</summary>
    public void SetSkin(HeroSkin skin)
    {
        skin ??= HeroSkin.Default;
        if (skin.Equals(_skin)) return;
        _skin = skin;
        if (_figure != null) ApplySkin();
    }

    /// <summary>Called once by Build: remembers the exchangeable nodes of the glb.</summary>
    void SetupSkin(Node3D figure)
    {
        _figure = figure;
        foreach (string name in new[] { "Coat", "Hair", "Hat", "Nose", "Moustache", "Ear_L", "Ear_R", "Eye_L", "Eye_R", "Brow_L", "Brow_R", "Glove_L", "Glove_R", "Foot_L", "Foot_R", "Beard" })
            _named[name] = (Node3D)figure.FindChild(name, true, false);
        // The beard mesh is scaled on its own: a joint above it carries the swing and what else hangs there (mouths).
        var mesh = _named["Beard"];
        var joint = new Node3D { Name = "BeardJoint", Position = mesh.Position };
        _head.AddChild(joint);
        mesh.Owner = null;
        _head.RemoveChild(mesh);
        joint.AddChild(mesh);
        mesh.Position = Vector3.Zero;
        _beard = joint;
        // The boots get their own copy of the leather, so shoes and belt can differ.
        foreach (string name in new[] { "Shin_L", "Shin_R", "Foot_L", "Foot_R" })
        {
            var m = (MeshInstance3D)figure.FindChild(name, true, false);
            for (int i = 0; i < m.Mesh.GetSurfaceCount(); i++)
            {
                var source = (StandardMaterial3D)m.Mesh.SurfaceGetMaterial(i);
                if (source.ResourceName != "sole") m.SetSurfaceOverrideMaterial(i, ModelMaterial(source, "boot_" + source.ResourceName));
            }
        }
        foreach (var (name, mat) in _modelMaterials) _modelColors[name] = mat.AlbedoColor;
    }

    // ---------------------------------------------------------------- colours

    /// <summary>A chosen colour, or null for the part's usual one.</summary>
    Color? Chosen(SkinSlot slot) => _skin[slot] is > 0 and var i ? Color.FromHtml(HeroSkin.Palette[i - 1]) : null;

    /// <summary>0.49: colours of the hand and the sleeve (the first-person hand shows them).</summary>
    public (Color Skin, Color Sleeve) HandColors => _modelMaterials.Count == 0 ? (new Color(0.87f, 0.66f, 0.52f), new Color(0.35f, 0.42f, 0.25f))
        : (_modelMaterials["skin"].AlbedoColor, _modelMaterials["coat"].AlbedoColor);

    void ApplySkinColors()
    {
        Color Usual(string name) => _modelColors[name];
        void Set(string name, Color c) => _modelMaterials[name].AlbedoColor = c;

        var skin = Chosen(SkinSlot.SkinColor);
        Set("skin", skin ?? Usual("skin"));
        Set("nose", skin is { } s ? s.Darkened(0.08f).Lerp(new Color(0.85f, 0.3f, 0.3f), 0.18f) : Usual("nose"));
        var hat = Chosen(SkinSlot.HatColor) ?? TunicColor(_colorIndex);
        Set("hat", hat);
        var coat = Chosen(SkinSlot.CoatColor);
        Set("coat", coat ?? Usual("coat"));
        Set("coat_dark", coat?.Darkened(0.3f) ?? Usual("coat_dark"));
        Set("pants", Chosen(SkinSlot.PantsColor) ?? Usual("pants"));
        var feet = Chosen(SkinSlot.FeetColor);
        Set("boot_leather", feet ?? Usual("boot_leather"));
        Set("boot_leather_light", feet?.Lightened(0.3f) ?? Usual("boot_leather_light"));
        Set("beard", Chosen(SkinSlot.BeardColor) ?? Usual("beard"));

        var extra = Chosen(SkinSlot.ExtraColor) ?? new Color("B23A2E");
        SkinMaterial("hatmetal").AlbedoColor = hat;
        SkinMaterial("extra").AlbedoColor = extra;
        SkinMaterial("extra_dark").AlbedoColor = extra.Darkened(0.3f);
        SkinMaterial("extra_light").AlbedoColor = extra.Lightened(0.35f);
    }

    /// <summary>A material of the skin parts: one of the glb's (skin, beard, hat …) or a fixed one.</summary>
    StandardMaterial3D SkinMaterial(string name)
    {
        if (_modelMaterials.TryGetValue(name, out var mat)) return mat;
        var (hex, metallic, roughness) = name switch
        {
            "steel" => ("8E979F", 0.6f, 0.35f),
            "gold" => ("E8B23C", 0.45f, 0.3f),
            "hatmetal" => ("E8B23C", 0.35f, 0.32f),
            "bone" => ("EDE3CB", 0f, 0.6f),
            "red" => ("D8262C", 0f, 0.35f),
            "pink" => ("EE8FA4", 0f, 0.7f),
            "lips" => ("B4433F", 0f, 0.5f),
            "mouth" => ("3A1013", 0f, 0.9f),
            "black" => ("141216", 0f, 0.55f),
            "gloss" => ("101014", 0.1f, 0.12f),
            "iris" => ("3B8E5A", 0f, 0.25f),
            "orange" => ("F0831E", 0f, 0.55f),
            "green" => ("4C9A3B", 0f, 0.8f),
            "blue" => ("2F6FC4", 0f, 0.8f),
            "yellow" => ("F7C52B", 0f, 0.6f),
            "wood" => ("7A5230", 0f, 0.9f),
            _ => ("FFFFFF", 0f, 0.7f),
        };
        mat = WithXray(new StandardMaterial3D { ResourceName = name, AlbedoColor = new Color(hex), Metallic = metallic, Roughness = roughness });
        _modelMaterials[name] = mat;
        return mat;
    }

    // ---------------------------------------------------------------- putting it together

    /// <summary>
    /// Adds a part to a joint. <paramref name="jointAt"/> and <paramref name="pivot"/> are figure coordinates, and so are the
    /// shapes; <paramref name="key"/> names the finished mesh in the shared cache.
    /// </summary>
    Node3D Dress(Node3D joint, Vector3 jointAt, Vector3 pivot, string key, Action<SkinMesh> shapes, bool cached = true)
    {
        if (!cached || !PartMeshes.TryGetValue(key, out var part))
        {
            var mesh = new SkinMesh();
            shapes(mesh);
            part = mesh.Build(pivot);
            if (cached) PartMeshes[key] = part;
        }
        var node = new MeshInstance3D { Name = "Skin_" + key.Replace(':', '_'), Mesh = part.Mesh, Position = pivot - jointAt };
        for (int i = 0; i < part.Materials.Length; i++) node.SetSurfaceOverrideMaterial(i, SkinMaterial(part.Materials[i]));
        joint.AddChild(node);
        _skinParts.Add(node);
        return node;
    }

    static Vector3 Flip(Vector3 p, bool left) => left ? p with { X = -p.X } : p;

    void ApplySkin()
    {
        foreach (var part in _skinParts)
        {
            part.GetParent().RemoveChild(part);
            part.QueueFree();
        }
        _skinParts.Clear();
        _spinner = _cape = _tail = _wings[0] = _wings[1] = null;

        float F(SkinSlot slot) => _skin.Factor(slot);
        _figure.Scale = Vector3.One * F(SkinSlot.Height); // round the point between the feet
        _head.Scale = Vector3.One * F(SkinSlot.HeadSize); // round the neck, inside the collar

        DressBody(F(SkinSlot.Belly));
        DressFeet();
        DressBack(F(SkinSlot.Belly));
        DressHat();
        DressHair();
        DressBeard();
        DressFace();
        _beardLean = LeanOf(F(SkinSlot.Belly), F(SkinSlot.HeadSize), _skin[SkinSlot.Beard] == 1 ? 0f : F(SkinSlot.BeardLength));
        _beard.Rotation = new Vector3(_beardLean, 0f, 0f);
        ApplyColors();
        if (_quiver != null) _quiver.Transform = QuiverPlace(); // 0.52: at the belt of the new belly
        TopHeight = F(SkinSlot.Height) * (HeadPivot.Y + F(SkinSlot.HeadSize) * TopOf(_head));
    }

    /// <summary>Highest point of the visible meshes below a joint, in the joint's space (without its own rotation).</summary>
    static float TopOf(Node3D joint)
    {
        float top = 0f;
        void Visit(Node3D node, Transform3D at)
        {
            if (!node.Visible) return;
            if (node is MeshInstance3D m && m.Mesh != null) top = Mathf.Max(top, (at * m.Mesh.GetAabb()).End.Y);
            foreach (var child in node.GetChildren())
                if (child is Node3D n) Visit(n, at * n.Transform);
        }
        Visit(joint, Transform3D.Identity);
        return top;
    }

    /// <summary>How far the beard leans forward (radians) so that its tip lies on the belly and never sinks in.</summary>
    static float LeanOf(float belly, float head, float length)
    {
        if (length <= 0f) return 0f;
        for (float lean = 0f; lean < 1.2f; lean += 0.03f)
        {
            bool clear = true;
            for (float part = 0.4f; part <= 1f && clear; part += 0.2f)
            {
                // Middle line of the beard, from the chin to the tip, relative to the beard's joint.
                float y = -0.485f * length * part, z = -0.142f * part;
                float wy = 0.95f + head * (0.1f + y * Mathf.Cos(lean) - z * Mathf.Sin(lean));
                float wz = head * (-0.12f + y * Mathf.Sin(lean) + z * Mathf.Cos(lean));
                float coat = wy is > 0.32f and < 0.95f ? 0.25f * Mathf.Sqrt(Mathf.Max(0f, 1f - Mathf.Pow((wy - 0.55f) / 0.42f, 2f))) * belly : 0f;
                clear = wz < -coat + 0.03f;
            }
            if (clear) return lean;
        }
        return 1.2f;
    }

    void DressBody(float belly)
    {
        _named["Coat"].Scale = new Vector3(belly, 1f, belly);
        float shift = (belly - 1f) * 0.2f; // the shoulders move with the coat's side
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            _arm[i].Position = _arm[i].Position with { X = side * (0.25f + shift) };
            _named[i == 0 ? "Glove_L" : "Glove_R"].Scale = Vector3.One * _skin.Factor(SkinSlot.HandSize); // round the bar it grips
        }
        _bellySpread = BellySpread + Mathf.Max(0f, belly - 1f) * 0.5f;

        if (_skin[SkinSlot.Shoulder] == 0) return;
        var seat = new Vector3(-0.25f - shift - Mathf.Max(0f, _skin.Factor(SkinSlot.HeadSize) - 1f) * 0.1f, 0.88f, 0f);
        bool parrot = _skin[SkinSlot.Shoulder] == 1;
        var pet = Dress(_torso, TorsoPivot, Vector3.Zero, parrot ? "parrot" : "frog", m => { if (parrot) Parrot(m); else Frog(m); });
        pet.Position = seat - TorsoPivot; // the pet's shapes stand on the origin
    }

    // ---------------------------------------------------------------- feet

    void DressFeet()
    {
        int style = _skin[SkinSlot.Feet];
        var scale = new Vector3(_skin.Factor(SkinSlot.FootWidth), 1f, _skin.Factor(SkinSlot.FootLength));
        for (int i = 0; i < 2; i++)
        {
            bool left = i == 0;
            string side = left ? "_L" : "_R";
            bool peg = style == 5 && !left;
            bool boot = style == 0 || style == 5 && left;
            _named["Foot" + side].Visible = boot;
            _named["Foot" + side].Scale = scale;
            ((MeshInstance3D)_knee[i]).Mesh = boot || style == 2 ? _bootShaft[i] : null; // the node stays: it is the knee
            if (boot) continue;

            var shinAt = Flip(new Vector3(0.125f, 0.24f, 0f), left);
            var foot = Flip(new Vector3(0.127f, 0f, 0.03f), left);
            void Leg(string key, Action<SkinMesh> shapes, bool scaled)
            {
                var node = Dress(_knee[i], shinAt, foot, key + side, m =>
                {
                    shapes(m);
                    if (left) m.Mirror();
                });
                if (scaled) node.Scale = scale;
            }

            if (peg)
            {
                Leg("peg", m =>
                {
                    m.Add("wood", Lathe(0.127f, 0.01f, 12, null, (0.03f, 0f), (0.034f, 0.012f), (0.03f, 0.03f), (0.04f, 0.13f), (0.085f, 0.17f), (0.09f, 0.215f), (0.05f, 0.23f)));
                    m.Add("steel", Torus(0.127f, 0.185f, 0.01f, 0.088f, 0.088f, 0.012f, 0.014f), Torus(0.127f, 0.022f, 0.01f, 0.034f, 0.034f, 0.008f, 0.012f));
                }, scaled: false);
                continue;
            }
            switch (style)
            {
                case 1: // bare: ankle and a foot with five toes
                    Leg("bare_leg", m => m.Add("skin", Lathe(0.127f, 0.012f, 12, null, (0.03f, 0.04f), (0.062f, 0.06f), (0.058f, 0.12f), (0.068f, 0.21f), (0.03f, 0.23f))), scaled: false);
                    Leg("bare_foot", m =>
                    {
                        m.Add("skin", Tube(Vector3.Up, 0.72f, 14, 3, new(0.127f, 0.05f, 0.09f, 0.03f), new(0.127f, 0.055f, 0.055f, 0.07f), new(0.128f, 0.055f, -0.03f, 0.072f),
                            new(0.133f, 0.045f, -0.13f, 0.085f), new(0.135f, 0.035f, -0.185f, 0.05f), new(0.135f, 0.035f, -0.2f, 0.01f)));
                        float[] r = { 0.034f, 0.025f, 0.023f, 0.021f, 0.018f };
                        for (int t = 0; t < 5; t++) m.Add("skin", Ball(0.077f + t * 0.032f, r[t] + 0.002f, -0.192f + t * t * 0.0035f, r[t]));
                    }, scaled: true);
                    break;
                case 2: // clown: huge round toe caps
                    Leg("clown_foot", m =>
                    {
                        m.Add("boot_leather", Tube(Vector3.Up, 0.8f, 14, 3, new(0.127f, 0.085f, 0.1f, 0.03f), new(0.127f, 0.085f, 0.06f, 0.085f), new(0.128f, 0.085f, -0.03f, 0.086f), new(0.132f, 0.08f, -0.12f, 0.08f)),
                            Ball(0.135f, 0.102f, -0.185f, 0.112f, 0.1f, 0.115f));
                        m.Add("white", Rings(new[] { 0f, 0.03f }.AsRings(0.132f, -0.095f, 0.112f, 0.215f)));
                        m.Add("extra", Ball(0.13f, 0.175f, -0.1f, 0.034f));
                    }, scaled: true);
                    break;
                case 3: // duck: webbed
                    Leg("duck_leg", m => m.Add("orange", Lathe(0.127f, 0.012f, 10, null, (0.02f, 0.02f), (0.042f, 0.035f), (0.034f, 0.08f), (0.036f, 0.2f), (0.05f, 0.23f), (0.02f, 0.24f))), scaled: false);
                    Leg("duck_foot", m =>
                    {
                        var web = new Vector2[] { new(-0.03f, -0.07f), new(0.03f, -0.07f), new(0.05f, 0f), new(0.118f, 0.17f), new(0.065f, 0.155f), new(0.005f, 0.225f), new(-0.06f, 0.16f), new(-0.108f, 0.175f), new(-0.05f, 0f) };
                        m.Add("orange", Plate(web, 0.028f, new Vector3(0.13f, 0.016f, 0.0f), Vector3.Right, Vector3.Forward),
                            Tube(new(0.13f, 0.03f, 0.03f, 0.03f), new(0.133f, 0.03f, -0.08f, 0.022f), new(0.135f, 0.024f, -0.21f, 0.008f)),
                            Tube(new(0.13f, 0.03f, 0.03f, 0.03f), new(0.17f, 0.028f, -0.06f, 0.018f), new(0.24f, 0.022f, -0.16f, 0.007f)),
                            Tube(new(0.13f, 0.03f, 0.03f, 0.03f), new(0.09f, 0.028f, -0.06f, 0.018f), new(0.028f, 0.022f, -0.165f, 0.007f)));
                    }, scaled: true);
                    break;
                default: // rabbit paws
                    Leg("paw_leg", m => m.Add("boot_leather", Lathe(0.127f, 0.012f, 14, a => 1f + 0.04f * Mathf.Sin(7f * a), (0.03f, 0.05f), (0.08f, 0.07f), (0.086f, 0.14f), (0.095f, 0.2f), (0.05f, 0.225f))), scaled: false);
                    Leg("paw_foot", m =>
                    {
                        m.Add("boot_leather", Ball(0.13f, 0.066f, -0.045f, 0.086f, 0.066f, 0.15f));
                        for (int t = -1; t <= 1; t++) m.Add("boot_leather", Ball(0.132f + t * 0.05f, 0.05f, -0.165f + Mathf.Abs(t) * 0.015f, 0.036f, 0.045f, 0.042f));
                        for (int t = -1; t <= 1; t++) m.Add("pink", Ball(0.132f + t * 0.05f, 0.05f, -0.202f + Mathf.Abs(t) * 0.015f, 0.018f, 0.022f, 0.012f));
                    }, scaled: true);
                    break;
            }
        }
    }

    // ---------------------------------------------------------------- back, tail

    void DressBack(float belly)
    {
        var wide = new Vector3(belly, 1f, belly);
        int back = _skin[SkinSlot.Back];
        if (back == 1)
        {
            _cape = Dress(_torso, TorsoPivot, new Vector3(0f, 0.9f, 0f), "cape", m =>
            {
                static Vector3 At(float u, float v, float grow)
                {
                    float a = Mathf.Lerp(-1.25f, 1.25f, u), y = Mathf.Lerp(0.93f, 0.14f, v);
                    float r = 0.15f + 0.2f * Mathf.Pow(v, 0.45f) + 0.03f * v + grow + 0.018f * v * Mathf.Sin(a * 9f);
                    return new Vector3(Mathf.Sin(a) * r, y, Mathf.Cos(a) * r * 0.95f);
                }
                m.Add("extra", Sheet(30, 12, (u, v) => At(u, v, 0.008f), (u, v) => At(u, v, -0.008f)));
                m.Add("extra_light", Torus(0f, 0.925f, 0f, 0.155f, 0.145f, 0.028f, 0.034f));
                m.Add("gold", Ball(0f, 0.915f, -0.17f, 0.03f));
            });
            _cape.Scale = wide;
        }
        else if (back is 2 or 3)
        {
            bool dragon = back == 2;
            _wingRate = dragon ? 2.6f : 9f;
            _wingSwing = dragon ? 0.16f : 0.22f;
            for (int i = 0; i < 2; i++)
            {
                bool left = i == 0;
                var root = Flip(new Vector3(0.07f, 0.74f, 0.19f), left);
                _wings[i] = Dress(_torso, TorsoPivot, root, (dragon ? "dragonwing" : "fairywing") + i, m =>
                {
                    if (dragon) DragonWing(m);
                    else FairyWing(m);
                    if (left) m.Mirror();
                });
                _wings[i].Position = new Vector3(root.X, root.Y, root.Z * belly) - TorsoPivot;
            }
        }
        else if (back is 4 or 5)
        {
            var pack = Dress(_torso, TorsoPivot, new Vector3(0f, 0.65f, 0f), back == 4 ? "backpack" : "shell", m =>
            {
                if (back == 4)
                {
                    m.Add("extra", Box(0f, 0.65f, 0.3f, 0.36f, 0.36f, 0.24f));
                    m.Add("extra_dark", Box(0f, 0.8f, 0.31f, 0.375f, 0.1f, 0.255f), Box(0f, 0.6f, 0.415f, 0.22f, 0.16f, 0.07f));
                    m.Add("gold", Ball(0f, 0.765f, 0.436f, 0.018f), Ball(0f, 0.6f, 0.45f, 0.014f));
                    m.Add("extra_light", Tube(new Vector4(-0.22f, 0.875f, 0.3f, 0.055f), new Vector4(0f, 0.875f, 0.3f, 0.057f), new Vector4(0.22f, 0.875f, 0.3f, 0.055f)));
                    return;
                }
                m.Add("extra", Ball(0f, 0.65f, 0.2f, 0.27f, 0.3f, 0.2f, 20, 12));
                m.Add("extra_light", Torus(0f, 0f, 0f, 0.262f, 0.292f, 0.03f, 0.035f).Turn(Vector3.Right, Mathf.Pi / 2f, Vector3.Zero).Map(p => p + new Vector3(0f, 0.65f, 0.2f)));
                for (int k = 0; k < 7; k++)
                {
                    float a = k * Mathf.Tau / 6f, r = k == 6 ? 0f : 0.135f;
                    float x = Mathf.Cos(a) * r, y = Mathf.Sin(a) * r * 1.1f;
                    float z = 0.2f + 0.2f * Mathf.Sqrt(1f - x * x / (0.27f * 0.27f) - y * y / (0.3f * 0.3f));
                    m.Add("extra_dark", Ball(x, 0.65f + y, z - 0.012f, 0.056f, 0.06f, 0.03f, 6, 6));
                }
            });
            pack.Scale = wide;
        }

        int tail = _skin[SkinSlot.Tail];
        if (tail == 0) return;
        var at = new Vector3(0f, 0.43f, 0.19f);
        _tail = Dress(_torso, TorsoPivot, at, "tail" + tail, m =>
        {
            switch (tail)
            {
                case 1:
                    var line = new Vector4[] { new(0f, 0.46f, 0.12f, 0.1f), new(0f, 0.34f, 0.3f, 0.09f), new(0f, 0.2f, 0.48f, 0.068f), new(0f, 0.17f, 0.68f, 0.048f), new(0f, 0.25f, 0.84f, 0.028f), new(0f, 0.38f, 0.92f, 0.004f) };
                    m.Add("skin", Tube(Vector3.Right, 1f, 12, 4, line));
                    for (int k = 1; k < 5; k++)
                        m.Add("extra", Tube(new Vector4(line[k].X, line[k].Y, line[k].Z, line[k].W * 0.75f),
                            new Vector4(0f, line[k].Y + line[k].W * 1.2f, line[k].Z + line[k].W * 0.5f, line[k].W * 0.4f), new Vector4(0f, line[k].Y + line[k].W * 1.9f, line[k].Z + line[k].W * 1.1f, 0.002f)));
                    break;
                case 2:
                    m.Add("extra", Ball(0f, 0.43f, 0.26f, 0.09f));
                    for (int k = 0; k < 12; k++)
                    {
                        float a = k * 2.4f, h = 1f - 1.7f * (k + 0.5f) / 12f, r = Mathf.Sqrt(Mathf.Max(0f, 1f - h * h));
                        m.Add("extra", Ball(Mathf.Cos(a) * r * 0.065f, 0.43f + h * 0.065f, 0.27f + Mathf.Sin(a) * r * 0.065f, 0.045f));
                    }
                    break;
                default:
                    m.Add("extra", Tube(Vector3.Right, 1f, 8, 5, new Vector4(0f, 0.45f, 0.15f, 0.03f), new Vector4(0f, 0.36f, 0.34f, 0.024f), new Vector4(0f, 0.2f, 0.5f, 0.02f), new Vector4(0f, 0.28f, 0.68f, 0.017f), new Vector4(0f, 0.48f, 0.7f, 0.014f)),
                        Plate(new Vector2[] { new(-0.02f, -0.02f), new(-0.085f, -0.045f), new(0f, 0.13f), new(0.085f, -0.045f), new(0.02f, -0.02f) }, 0.026f, new Vector3(0f, 0.485f, 0.7f), Vector3.Right, Vector3.Up));
                    break;
            }
        });
        _tail.Position = new Vector3(0f, at.Y, at.Z * belly) - TorsoPivot;
    }

    static void DragonWing(SkinMesh m)
    {
        var o = new Vector3(0.07f, 0.74f, 0.27f);
        var skin = new Vector2[] { new(-0.02f, -0.06f), new(0.15f, -0.12f), new(0.24f, -0.03f), new(0.36f, -0.12f), new(0.43f, 0.02f), new(0.58f, -0.02f), new(0.6f, 0.17f), new(0.5f, 0.36f), new(0.24f, 0.22f), new(-0.02f, 0.04f) };
        m.Add("extra", Plate(skin, 0.014f, o, Vector3.Right, Vector3.Up));
        Vector4 P(float x, float y, float r, float z = 0f) => new(o.X + x, o.Y + y, o.Z + z, r);
        m.Add("skin", Tube(P(0f, -0.01f, 0.045f, -0.1f), P(0.02f, 0f, 0.04f), P(0.24f, 0.22f, 0.03f), P(0.5f, 0.37f, 0.02f), P(0.57f, 0.4f, 0.003f)),
            Tube(P(0.5f, 0.365f, 0.018f), P(0.6f, 0.17f, 0.012f), P(0.585f, -0.03f, 0.004f)),
            Tube(P(0.44f, 0.33f, 0.016f), P(0.42f, 0.1f, 0.011f), P(0.36f, -0.125f, 0.004f)),
            Tube(P(0.27f, 0.23f, 0.016f), P(0.22f, 0.05f, 0.011f), P(0.15f, -0.125f, 0.004f)));
    }

    static void FairyWing(SkinMesh m)
    {
        var c = new Vector3(0.07f, 0.74f, 0.27f);
        m.Add("extra_light", Ball(0f, 0f, 0f, 0.25f, 0.13f, 0.012f, 20, 10).Map(p => c + new Vector3(p.X + 0.21f, p.Y, p.Z)).Turn(Vector3.Back, 0.75f, c),
            Ball(0f, 0f, 0f, 0.18f, 0.1f, 0.012f, 20, 10).Map(p => c + new Vector3(p.X + 0.15f, p.Y, p.Z)).Turn(Vector3.Back, -0.5f, c));
        m.Add("extra", Ball(0f, 0f, 0f, 0.13f, 0.06f, 0.018f, 16, 8).Map(p => c + new Vector3(p.X + 0.22f, p.Y, p.Z)).Turn(Vector3.Back, 0.75f, c),
            Ball(0f, 0f, 0f, 0.09f, 0.045f, 0.018f, 16, 8).Map(p => c + new Vector3(p.X + 0.16f, p.Y, p.Z)).Turn(Vector3.Back, -0.5f, c),
            Tube(new Vector4(c.X, c.Y, 0.17f, 0.022f), new Vector4(c.X, c.Y, 0.22f, 0.022f), new Vector4(c.X, c.Y, 0.28f, 0.02f)));
    }

    /// <summary>Sits on the origin, looks forward.</summary>
    static void Parrot(SkinMesh m)
    {
        m.Add("green", Ball(0f, 0.15f, 0.01f, 0.062f, 0.1f, 0.066f).Turn(Vector3.Right, -0.25f, new Vector3(0f, 0.15f, 0f)));
        m.Both("blue", () => Ball(0.056f, 0.14f, 0.025f, 0.02f, 0.08f, 0.05f));
        m.Add("red", Ball(0f, 0.27f, -0.02f, 0.056f, 0.055f, 0.056f), Tube(Vector3.Up, 0.4f, 8, 3, new Vector4(0f, 0.1f, 0.05f, 0.035f), new Vector4(0f, 0.03f, 0.1f, 0.035f), new Vector4(0f, -0.06f, 0.14f, 0.012f)));
        m.Add("yellow", Tube(new Vector4(0f, 0.275f, -0.05f, 0.026f), new Vector4(0f, 0.275f, -0.09f, 0.024f), new Vector4(0f, 0.25f, -0.112f, 0.012f), new Vector4(0f, 0.232f, -0.108f, 0.002f)));
        m.Both("white", () => Ball(0.044f, 0.285f, -0.035f, 0.016f, 0.02f, 0.02f));
        m.Both("gloss", () => Ball(0.056f, 0.285f, -0.04f, 0.009f));
        m.Both("orange", () => Tube(new Vector4(0.025f, 0.1f, 0f, 0.014f), new Vector4(0.027f, 0.04f, -0.005f, 0.012f), new Vector4(0.028f, 0.0f, -0.01f, 0.014f)));
    }

    static void Frog(SkinMesh m)
    {
        m.Add("green", Ball(0f, 0.09f, 0.01f, 0.085f, 0.07f, 0.09f), Ball(0f, 0.13f, -0.04f, 0.072f, 0.05f, 0.062f));
        m.Both("green", () => Ball(0.07f, 0.055f, 0.04f, 0.035f, 0.05f, 0.06f));
        m.Both("green", () => Tube(new Vector4(0.05f, 0.09f, -0.04f, 0.022f), new Vector4(0.065f, 0.045f, -0.06f, 0.016f), new Vector4(0.065f, 0.01f, -0.075f, 0.018f)));
        m.Both("green", () => Ball(0.042f, 0.175f, -0.045f, 0.028f));
        m.Both("white", () => Ball(0.044f, 0.18f, -0.062f, 0.018f));
        m.Both("gloss", () => Ball(0.045f, 0.181f, -0.077f, 0.009f));
        m.Add("lips", Tube(new Vector4(-0.055f, 0.133f, -0.076f, 0.003f), new Vector4(-0.03f, 0.122f, -0.093f, 0.005f), new Vector4(0f, 0.118f, -0.1f, 0.005f), new Vector4(0.03f, 0.122f, -0.093f, 0.005f), new Vector4(0.055f, 0.133f, -0.076f, 0.003f)));
    }

    // ---------------------------------------------------------------- hat and hair

    static readonly Vector3 HatPivot = new(0f, 1.21f, 0.01f);

    void DressHat()
    {
        float size = _skin.Factor(SkinSlot.HatSize), height = _skin.Factor(SkinSlot.HatHeight);
        var scale = new Vector3(size, size * height, size);
        int style = _skin[SkinSlot.Hat];
        _named["Hat"].Visible = style == 0;
        _named["Hat"].Scale = scale;
        if (style < 2) return;
        Dress(_head, HeadPivot, HatPivot, "hat" + style, m => Hat(m, style)).Scale = scale;
        if (style != 8) return;
        // The propeller turns round its own axis; it sits on the stick inside the cap's scale.
        _spinner = Dress(_head, HeadPivot, new Vector3(0f, 1.47f, 0.01f), "propeller", m =>
        {
            m.Add("gold", Ball(0f, 1.47f, 0.01f, 0.024f));
            m.Both("extra", () => Ball(0.095f, 1.47f, 0.01f, 0.085f, 0.007f, 0.026f).Turn(Vector3.Right, 0.3f, new Vector3(0f, 1.47f, 0.01f)));
        });
        _spinner.Position = HatPivot - HeadPivot + scale * new Vector3(0f, 0.26f, 0f);
        _spinner.Scale = Vector3.One * size;
    }

    static float HatWave(float a) => 1f + 0.02f * Mathf.Sin(5f * a);

    static void Hat(SkinMesh m, int style)
    {
        const float cz = 0.012f;
        switch (style)
        {
            case 2: // wizard: wide brim, bent cone, stars
                m.Add("hat", Lathe(0f, cz, 28, a => 1f + 0.03f * Mathf.Sin(3f * a), (0.12f, 1.19f), (0.33f, 1.18f), (0.345f, 1.188f), (0.33f, 1.2f), (0.21f, 1.225f), (0.12f, 1.24f)),
                    Tube(Vector3.Back, 1f, 18, 5, new Vector4(0f, 1.2f, cz, 0.213f), new Vector4(0f, 1.36f, 0.02f, 0.165f), new Vector4(0.005f, 1.54f, 0.04f, 0.115f), new Vector4(0.03f, 1.7f, 0.08f, 0.07f), new Vector4(0.09f, 1.8f, 0.13f, 0.035f), new Vector4(0.15f, 1.83f, 0.16f, 0.004f)));
                m.Add("gold", Torus(0f, 1.245f, cz, 0.2f, 0.2f, 0.018f, 0.026f));
                foreach (var (a, y, r) in new[] { (0.1f, 1.38f, 0.05f), (1.1f, 1.33f, 0.036f), (-0.95f, 1.42f, 0.042f), (0.35f, 1.55f, 0.034f), (2.2f, 1.42f, 0.048f), (3.4f, 1.34f, 0.042f), (-2.1f, 1.5f, 0.036f), (-0.35f, 1.3f, 0.026f) })
                {
                    float rad = Mathf.Lerp(0.213f, 0.115f, (y - 1.2f) / 0.34f), z = Mathf.Lerp(cz, 0.04f, (y - 1.2f) / 0.34f);
                    var n = new Vector3(Mathf.Sin(a), 0f, -Mathf.Cos(a));
                    m.Add("yellow", Plate(Star(r, 5), 0.036f, new Vector3(0f, y, z) + n * (rad - 0.004f), new Vector3(-n.Z, 0f, n.X), Vector3.Up));
                }
                break;
            case 3: // viking
                m.Add("steel", Lathe(0f, cz, 24, null, (0.15f, 1.19f), (0.222f, 1.195f), (0.222f, 1.25f), (0.205f, 1.32f), (0.155f, 1.385f), (0.08f, 1.42f), (0.001f, 1.43f)));
                m.Add("hatmetal", Torus(0f, 1.225f, cz, 0.218f, 0.218f, 0.02f, 0.034f),
                    Torus(0f, 0f, 0f, 0.213f, 0.213f, 0.014f, 0.024f).Turn(Vector3.Back, Mathf.Pi / 2f, Vector3.Zero).Map(p => new Vector3(p.X, 1.215f + p.Y, cz + p.Z)));
                for (int i = 0; i < 10; i++) m.Add("steel", Ball(Mathf.Cos(0.3f + i * Mathf.Tau / 10f) * 0.238f, 1.225f, cz + Mathf.Sin(0.3f + i * Mathf.Tau / 10f) * 0.238f, 0.014f));
                m.Both("bone", () => Tube(new Vector4(0.17f, 1.29f, cz, 0.055f), new Vector4(0.27f, 1.3f, cz, 0.052f), new Vector4(0.36f, 1.36f, cz, 0.04f), new Vector4(0.395f, 1.47f, cz, 0.024f), new Vector4(0.375f, 1.57f, cz, 0.003f)));
                m.Both("hatmetal", () => Tube(new Vector4(0.2f, 1.29f, cz, 0.06f), new Vector4(0.225f, 1.292f, cz, 0.064f), new Vector4(0.25f, 1.296f, cz, 0.06f)));
                break;
            case 4: // crown
            {
                const int n = 40;
                var rings = new List<Vector3[]>();
                foreach (var (r, y, zig) in new[] { (0.205f, 1.19f, 0f), (0.218f, 1.25f, 0f), (0.24f, 1.3f, 1f), (0.226f, 1.3f, 1f), (0.195f, 1.25f, 0f), (0.18f, 1.19f, 0f) })
                {
                    var ring = new Vector3[n];
                    for (int i = 0; i < n; i++)
                    {
                        float a = i * Mathf.Tau / n, tooth = 1f - Mathf.Abs(i % 5 - 2.5f) / 2.5f;
                        ring[i] = new Vector3(Mathf.Cos(a) * r, y + zig * 0.1f * (1f - tooth), cz + Mathf.Sin(a) * r);
                    }
                    rings.Add(ring);
                }
                m.Add("hatmetal", Rings(rings), Torus(0f, 1.205f, cz, 0.212f, 0.212f, 0.014f, 0.018f));
                m.Add("extra", Lathe(0f, cz, 20, null, (0.17f, 1.19f), (0.2f, 1.22f), (0.17f, 1.3f), (0.09f, 1.345f), (0.001f, 1.355f)));
                for (int i = 0; i < 8; i++)
                {
                    float a = i * Mathf.Tau / 8f;
                    m.Add(i % 2 == 0 ? "red" : "blue", Ball(Mathf.Cos(a) * 0.233f, 1.4f, cz + Mathf.Sin(a) * 0.233f, 0.02f));
                    a += Mathf.Pi / 8f;
                    m.Add(i % 2 == 0 ? "blue" : "red", Ball(Mathf.Cos(a) * 0.216f, 1.245f, cz + Mathf.Sin(a) * 0.216f, 0.019f));
                }
                break;
            }
            case 5: // top hat
                m.Add("hat", Lathe(0f, cz, 26, null, (0.12f, 1.19f), (0.31f, 1.195f), (0.32f, 1.205f), (0.31f, 1.216f), (0.2f, 1.222f), (0.188f, 1.24f), (0.186f, 1.38f), (0.205f, 1.56f), (0.2f, 1.572f), (0.05f, 1.572f)));
                m.Add("extra", Torus(0f, 1.262f, cz, 0.18f, 0.18f, 0.014f, 0.04f));
                break;
            case 6: // chef
                m.Add("hat", Lathe(0f, cz, 28, a => 1f + 0.012f * Mathf.Sin(14f * a), (0.15f, 1.19f), (0.214f, 1.195f), (0.217f, 1.3f), (0.21f, 1.34f), (0.05f, 1.35f)), Ball(0f, 1.43f, cz, 0.24f, 0.13f, 0.24f, 18, 10));
                for (int i = 0; i < 7; i++) m.Add("hat", Ball(Mathf.Cos(i * Mathf.Tau / 7f) * 0.16f, 1.42f + 0.02f * (i % 2), cz + Mathf.Sin(i * Mathf.Tau / 7f) * 0.16f, 0.125f));
                m.Add("hat", Ball(0f, 1.51f, cz, 0.15f, 0.09f, 0.15f));
                break;
            case 7: // pirate: brim turned up in front and behind, skull
            {
                static float Up(float a) => 0.05f + 0.21f * Mathf.Pow(Mathf.Abs(Mathf.Sin(a)), 1.6f); // a = 0 at his right side
                static Vector3 Brim(float a, float t, float r) =>
                    new(Mathf.Cos(a) * (0.205f + t * 0.17f + r), 1.2f + t * Up(a), 0.012f + Mathf.Sin(a) * (0.205f + t * 0.03f + r));
                var rings = new List<Vector3[]>();
                foreach (var (t, r) in new[] { (0f, -0.03f), (0f, 0.012f), (0.5f, 0.012f), (1f, 0.012f), (1f, -0.01f), (0.5f, -0.012f), (0.1f, -0.03f) })
                {
                    var ring = new Vector3[36];
                    for (int i = 0; i < 36; i++) ring[i] = Brim(i * Mathf.Tau / 36f, t, r);
                    rings.Add(ring);
                }
                m.Add("hat", Rings(rings), Lathe(0f, cz, 20, null, (0.15f, 1.19f), (0.205f, 1.2f), (0.2f, 1.3f), (0.15f, 1.38f), (0.001f, 1.4f)));
                var trim = new Vector4[37];
                for (int i = 0; i <= 36; i++)
                {
                    var p = Brim(i * Mathf.Tau / 36f, 1f, 0f);
                    trim[i] = new Vector4(p.X, p.Y, p.Z, 0.014f);
                }
                m.Add("gold", Tube(Vector3.Up, 1f, 6, 1, trim));
                m.Add("white", Ball(0f, 1.345f, -0.222f, 0.044f, 0.04f, 0.022f), Box(0f, 1.306f, -0.22f, 0.046f, 0.036f, 0.03f));
                m.Both("black", () => Ball(0.017f, 1.342f, -0.241f, 0.011f, 0.012f, 0.007f));
                m.Both("white", () => Tube(new Vector4(-0.075f, 1.262f, -0.212f, 0.012f), new Vector4(0f, 1.285f, -0.22f, 0.009f), new Vector4(0.075f, 1.308f, -0.212f, 0.012f)));
                break;
            }
            case 8: // propeller cap, worn back to front (the propeller is a node of its own)
                m.Add("hat", Lathe(0f, cz, 24, null, (0.15f, 1.19f), (0.216f, 1.195f), (0.212f, 1.27f), (0.17f, 1.345f), (0.09f, 1.385f), (0.001f, 1.395f)));
                m.Add("extra", Ball(0f, 1.212f, 0.22f, 0.155f, 0.014f, 0.13f, 18, 6), Torus(0f, 1.205f, cz, 0.21f, 0.21f, 0.012f, 0.014f));
                for (int i = 0; i < 6; i++)
                {
                    float a = i * Mathf.Tau / 6f, c = Mathf.Cos(a), s = Mathf.Sin(a);
                    m.Add("extra", Tube(new Vector4(c * 0.214f, 1.2f, cz + s * 0.214f, 0.006f), new Vector4(c * 0.21f, 1.275f, cz + s * 0.21f, 0.009f), new Vector4(c * 0.167f, 1.346f, cz + s * 0.167f, 0.009f), new Vector4(c * 0.05f, 1.39f, cz + s * 0.05f, 0.007f)));
                }
                m.Add("steel", Tube(new Vector4(0f, 1.37f, 0.01f, 0.012f), new Vector4(0f, 1.42f, 0.01f, 0.01f), new Vector4(0f, 1.475f, 0.01f, 0.01f)));
                break;
            case 9: // jester: three floppy points with bells
                m.Add("hat", Lathe(0f, cz, 24, null, (0.15f, 1.18f), (0.218f, 1.19f), (0.214f, 1.27f), (0.17f, 1.35f), (0.08f, 1.39f), (0.001f, 1.4f)));
                m.Add("extra", Torus(0f, 1.205f, cz, 0.215f, 0.215f, 0.02f, 0.03f));
                foreach (var (a, mat) in new[] { (0f, "hat"), (Mathf.Tau / 3f, "extra"), (2f * Mathf.Tau / 3f, "extra_light") })
                {
                    // a = 0 points back, the others forward to the sides.
                    var d = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                    Vector4 P(float out_, float y, float r) => new(d.X * out_, y, cz + d.Z * out_, r);
                    m.Add(mat, Tube(new Vector3(d.Z, 0f, -d.X), 1f, 14, 4, P(0.04f, 1.28f, 0.13f), P(0.13f, 1.4f, 0.11f), P(0.25f, 1.46f, 0.075f), P(0.35f, 1.41f, 0.045f), P(0.39f, 1.31f, 0.02f)));
                    m.Add("gold", Ball(d.X * 0.393f, 1.285f, cz + d.Z * 0.393f, 0.036f));
                }
                break;
            case 10: // toadstool
                m.Add("hat", Lathe(0f, cz, 28, null, (0.2f, 1.2f), (0.35f, 1.185f), (0.372f, 1.205f), (0.355f, 1.27f), (0.29f, 1.36f), (0.19f, 1.425f), (0.09f, 1.455f), (0.001f, 1.46f)));
                m.Add("bone", Lathe(0f, cz, 28, a => 1f + 0.012f * Mathf.Sin(24f * a), (0.1f, 1.17f), (0.21f, 1.175f), (0.345f, 1.19f), (0.2f, 1.215f)));
                foreach (var (a, t, r) in new[] { (0.1f, 0.35f, 0.05f), (0.95f, 0.6f, 0.04f), (1.7f, 0.3f, 0.052f), (2.6f, 0.55f, 0.046f), (3.5f, 0.3f, 0.05f), (4.4f, 0.62f, 0.042f), (5.2f, 0.32f, 0.046f), (0f, 1f, 0.05f), (5.9f, 0.72f, 0.034f) })
                {
                    float r0 = 0.36f * Mathf.Cos(t * Mathf.Pi / 2f), y = 1.21f + 0.245f * Mathf.Sin(t * Mathf.Pi / 2f);
                    m.Add("white", Ball(Mathf.Sin(a) * r0, y, cz - Mathf.Cos(a) * r0, r, r * 0.6f, r));
                }
                break;
            case 11: // Santa
                m.Add("hat", Tube(Vector3.Back, 1f, 20, 4, new Vector4(0f, 1.2f, cz, 0.215f), new Vector4(0f, 1.31f, 0.02f, 0.195f), new Vector4(0.02f, 1.44f, 0.03f, 0.15f), new Vector4(0.08f, 1.55f, 0.04f, 0.108f), new Vector4(0.17f, 1.58f, 0.045f, 0.078f), new Vector4(0.26f, 1.5f, 0.045f, 0.055f), new Vector4(0.3f, 1.38f, 0.04f, 0.035f)));
                m.Add("white", Torus(0f, 1.225f, cz, 0.215f, 0.215f, 0.036f, 0.048f), Ball(0.305f, 1.34f, 0.04f, 0.062f));
                for (int i = 0; i < 16; i++) m.Add("white", Ball(Mathf.Cos(i * Mathf.Tau / 16f) * 0.232f, 1.225f + 0.014f * (i % 2 * 2 - 1), cz + Mathf.Sin(i * Mathf.Tau / 16f) * 0.232f, 0.038f));
                break;
            case 12: // pumpkin with a face
            {
                static float Rib(float a) => 1f + 0.05f * Mathf.Abs(Mathf.Cos(4f * a)) - 0.04f;
                m.Add("hat", Lathe(0f, cz, 48, Rib, (0.12f, 1.18f), (0.21f, 1.19f), (0.265f, 1.25f), (0.28f, 1.33f), (0.255f, 1.42f), (0.19f, 1.475f), (0.09f, 1.49f), (0.02f, 1.475f)));
                m.Add("green", Tube(new Vector4(0f, 1.46f, cz, 0.034f), new Vector4(0f, 1.53f, cz, 0.026f), new Vector4(0.03f, 1.58f, cz, 0.026f), new Vector4(0.05f, 1.595f, cz, 0.018f)));
                var tri = new Vector2[] { new(-0.042f, -0.03f), new(0.042f, -0.03f), new(0f, 0.045f) };
                m.Both("black", () => Plate(tri, 0.06f, new Vector3(0.095f, 1.37f, -0.235f), Vector3.Right.Rotated(Vector3.Up, -0.35f), Vector3.Up));
                m.Add("black", Plate(new Vector2[] { new(-0.12f, 0.02f), new(-0.06f, -0.035f), new(0.06f, -0.035f), new(0.12f, 0.02f), new(0.05f, 0f), new(0.03f, 0.018f), new(0.01f, 0f), new(-0.05f, 0f) }, 0.08f, new Vector3(0f, 1.285f, -0.245f), Vector3.Right, Vector3.Up));
                break;
            }
            case 13: // antennas
                m.Both("hat", () => Tube(new Vector4(0.06f, 1.2f, 0f, 0.02f), new Vector4(0.08f, 1.36f, -0.01f, 0.013f), new Vector4(0.13f, 1.5f, -0.03f, 0.011f)));
                m.Both("hat", () => Ball(0.135f, 1.52f, -0.033f, 0.042f));
                break;
            case 14: // unicorn
            {
                var rows = new Vector4[15];
                for (int i = 0; i < 15; i++)
                {
                    float t = i / 14f;
                    rows[i] = new Vector4(0f, Mathf.Lerp(1.19f, 1.62f, t), Mathf.Lerp(-0.08f, -0.24f, t), Mathf.Lerp(0.052f, 0.004f, t) * (i % 2 == 0 ? 1f : 0.86f));
                }
                m.Add("hatmetal", Tube(Vector3.Right, 1f, 12, 2, rows));
                break;
            }
            case 16: // 0.49 clockwork crown: a gear as its rim, points, a clock face in front, a small gear on top
            {
                static float Teeth(float a) => Mathf.PosMod(a, Mathf.Tau / 12f) < Mathf.Tau / 24f ? 1.1f : 1f;
                m.Add("hatmetal", Lathe(0f, cz, 96, Teeth, (0.17f, 1.19f), (0.214f, 1.192f), (0.222f, 1.2f), (0.222f, 1.24f), (0.214f, 1.25f), (0.17f, 1.252f)),
                    Lathe(0f, cz, 28, null, (0.17f, 1.19f), (0.208f, 1.2f), (0.208f, 1.29f), (0.198f, 1.3f), (0.17f, 1.29f)));
                m.Add("extra", Lathe(0f, cz, 24, null, (0.17f, 1.2f), (0.195f, 1.27f), (0.18f, 1.34f), (0.11f, 1.39f), (0.001f, 1.4f)));
                for (int i = 1; i < 8; i++)
                {
                    // Points round the rim, none behind the clock face (a = 0 is his front).
                    float a = i * Mathf.Tau / 8f, x = Mathf.Sin(a), z = -Mathf.Cos(a);
                    m.Add("hatmetal", Tube(new Vector4(x * 0.2f, 1.27f, cz + z * 0.2f, 0.03f), new Vector4(x * 0.208f, 1.34f, cz + z * 0.208f, 0.022f), new Vector4(x * 0.215f, 1.41f, cz + z * 0.215f, 0.008f)));
                    m.Add(i % 2 == 0 ? "red" : "blue", Ball(x * 0.216f, 1.418f, cz + z * 0.216f, 0.02f));
                }
                m.Add("white", Ball(0f, 1.335f, -0.205f, 0.098f, 0.098f, 0.026f, 22, 8));
                m.Add("hatmetal", Torus(0f, 0f, 0f, 0.1f, 0.1f, 0.018f, 0.018f).Turn(Vector3.Right, Mathf.Pi / 2f, Vector3.Zero).Map(p => new Vector3(p.X, 1.335f + p.Y, -0.21f + p.Z)));
                m.Add("black", Tube(new Vector4(0f, 1.33f, -0.232f, 0.008f), new Vector4(0f, 1.4f, -0.222f, 0.005f)), Tube(new Vector4(0f, 1.335f, -0.232f, 0.008f), new Vector4(0.045f, 1.31f, -0.228f, 0.006f)));
                m.Add("gold", Ball(0f, 1.335f, -0.234f, 0.013f));
                m.Add("hatmetal", Tube(new Vector4(0f, 1.38f, cz, 0.026f), new Vector4(0f, 1.47f, cz, 0.02f)),
                    Lathe(0f, 0f, 64, a => Mathf.PosMod(a, Mathf.Tau / 8f) < Mathf.Tau / 16f ? 1.22f : 1f, (0.001f, -0.016f), (0.07f, -0.016f), (0.07f, 0.016f), (0.001f, 0.016f)).Turn(Vector3.Right, Mathf.Pi / 2f, Vector3.Zero).Map(p => new Vector3(p.X, 1.53f + p.Y, cz + p.Z)));
                m.Add("red", Ball(0f, 1.53f, cz, 0.03f));
                break;
            }
            default: // dragon horns
                m.Both("hat", () => Tube(new Vector4(0.08f, 1.2f, 0f, 0.05f), new Vector4(0.12f, 1.32f, 0.02f, 0.045f), new Vector4(0.165f, 1.42f, 0.09f, 0.033f), new Vector4(0.18f, 1.48f, 0.19f, 0.018f), new Vector4(0.16f, 1.52f, 0.27f, 0.003f)));
                break;
        }
    }

    void DressHair()
    {
        int style = _skin[SkinSlot.Hair];
        _named["Hair"].Visible = style == 0;
        if (style < 2) return;
        Dress(_head, HeadPivot, new Vector3(0f, 1.15f, 0.03f), "hair" + style, m =>
        {
            if (style == 2)
            {
                var c = new Vector3(0f, 1.2f, 0.11f);
                var r = new Vector3(0.27f, 0.23f, 0.21f);
                m.Add("beard", Ball(c.X, c.Y, c.Z, r.X, r.Y, r.Z, 18, 11));
                for (int i = 0; i < 34; i++)
                {
                    float h = 1f - 1.8f * (i + 0.5f) / 34f, a = i * 2.39996f, q = Mathf.Sqrt(1f - h * h);
                    var p = c + r * new Vector3(Mathf.Cos(a) * q, h, Mathf.Sin(a) * q);
                    if (p.Z < 0f && p.Y < 1.24f) continue; // the face stays free
                    m.Add("beard", Ball(p.X, p.Y, p.Z, 0.078f));
                }
                return;
            }
            // Mohawk: a row of spikes from the forehead to the nape, their feet deep in the head.
            for (int i = 0; i < 8; i++)
            {
                float a = Mathf.Lerp(0.6f, -2.1f, i / 7f), tall = 0.36f - 0.012f * Mathf.Abs(i - 2.5f), lean = a - 0.16f; // from straight up, + = forward
                Vector4 P(float angle, float r, float w) => new(0f, 1.105f + Mathf.Cos(angle) * r, -Mathf.Sin(angle) * r, w);
                m.Add("beard", Tube(Vector3.Right, 1.35f, 10, 3, P(a, 0.12f, 0.05f), P(a, 0.2f, 0.046f), P(Mathf.Lerp(a, lean, 0.5f), 0.29f, 0.028f), P(lean, tall, 0.002f)));
            }
        });
    }

    // ---------------------------------------------------------------- beard and face

    void DressBeard()
    {
        int beard = _skin[SkinSlot.Beard];
        var scale = new Vector3(_skin.Factor(SkinSlot.BeardWidth), _skin.Factor(SkinSlot.BeardLength), 1f);
        _named["Beard"].Visible = beard == 0;
        _named["Beard"].Scale = scale;
        if (beard >= 2)
            Dress(_beard, BeardPivot, BeardPivot, "beard" + beard, m =>
            {
                if (beard == 3)
                {
                    m.Add("beard", Tube(Vector3.Back, 1f, 12, 4, new Vector4(0f, 1.0f, -0.1f, 0.05f), new Vector4(0f, 0.94f, -0.13f, 0.062f), new Vector4(0f, 0.86f, -0.175f, 0.045f), new Vector4(0f, 0.78f, -0.205f, 0.025f), new Vector4(0.01f, 0.72f, -0.215f, 0.003f)));
                    return;
                }
                m.Add("beard", Ball(0f, 1.0f, -0.09f, 0.172f, 0.1f, 0.115f, 18, 10));
                m.Both("beard", () => Tube(Vector3.Back, 1f, 12, 1, new Vector4(0.06f, 0.99f, -0.15f, 0.06f), new Vector4(0.07f, 0.93f, -0.18f, 0.062f), new Vector4(0.075f, 0.89f, -0.195f, 0.046f), new Vector4(0.08f, 0.85f, -0.21f, 0.056f),
                    new Vector4(0.083f, 0.81f, -0.222f, 0.04f), new Vector4(0.087f, 0.77f, -0.235f, 0.05f), new Vector4(0.09f, 0.73f, -0.243f, 0.033f), new Vector4(0.092f, 0.68f, -0.25f, 0.042f), new Vector4(0.094f, 0.61f, -0.255f, 0.004f)));
                m.Both("gold", () => Torus(0.09f, 0.73f, -0.243f, 0.033f, 0.033f, 0.012f, 0.018f, 14, 6));
            }).Scale = scale;

        int moustache = _skin[SkinSlot.Moustache];
        var at = new Vector3(0f, 1.06f, -0.21f);
        // Without a beard behind it the moustache moves back onto the lip.
        var shift = new Vector3(0f, 0f, beard is 0 or 2 ? 0f : 0.042f);
        _named["Moustache"].Visible = moustache == 0;
        _named["Moustache"].Position = at + shift - HeadPivot;
        _named["Moustache"].Scale = Vector3.One * _skin.Factor(SkinSlot.MoustacheSize);
        // Its root in the upper lip: holds it when the beard behind it swings away (swimming).
        if (moustache != 1) Dress(_head, HeadPivot, at, "lip", m => m.Add("beard", Tube(Vector3.Up, 1f, 8, 1, new Vector4(0f, 1.06f, -0.15f, 0.02f), new Vector4(0f, 1.06f, -0.19f, 0.02f), new Vector4(0f, 1.06f, -0.222f, 0.016f)))).Position += shift;
        if (moustache < 2) return;
        var curl = Dress(_head, HeadPivot, at, "moustache2", m => m.Both("beard", () => Tube(Vector3.Back, 1f, 10, 4, new Vector4(-0.01f, 1.06f, -0.222f, 0.022f), new Vector4(0.045f, 1.054f, -0.226f, 0.034f), new Vector4(0.11f, 1.035f, -0.21f, 0.026f),
            new Vector4(0.17f, 1.045f, -0.19f, 0.016f), new Vector4(0.2f, 1.085f, -0.18f, 0.012f), new Vector4(0.175f, 1.12f, -0.182f, 0.01f), new Vector4(0.15f, 1.1f, -0.187f, 0.005f))));
        curl.Position += shift;
        curl.Scale = Vector3.One * _skin.Factor(SkinSlot.MoustacheSize);
    }

    /// <summary>Front of the head (an ellipsoid) at x, y in the figure's coordinates.</summary>
    static float FaceZ(float x, float y) => -0.185f * Mathf.Sqrt(Mathf.Max(0f, 1f - x * x / (0.195f * 0.195f) - (y - 1.105f) * (y - 1.105f) / 0.04f));

    /// <summary>Front of the full beard: rows y, middle z, half width, half depth as in generate_gnome_model.py.</summary>
    static readonly Vector4[] BeardRows =
    {
        new(1.075f, -0.085f, 0.13f, 0.08f), new(1.04f, -0.09f, 0.188f, 0.125f), new(0.97f, -0.112f, 0.208f, 0.15f), new(0.88f, -0.15f, 0.2f, 0.15f), new(0.79f, -0.188f, 0.168f, 0.128f), new(0.7f, -0.222f, 0.118f, 0.098f),
    };

    static float BeardZ(float x, float y)
    {
        int i = 0;
        while (i < BeardRows.Length - 2 && y < BeardRows[i + 1].X) i++;
        var row = BeardRows[i].Lerp(BeardRows[i + 1], Mathf.Clamp((BeardRows[i].X - y) / (BeardRows[i].X - BeardRows[i + 1].X), 0f, 1f));
        return row.Y - row.W * Mathf.Sqrt(Mathf.Max(0f, 1f - x * x / (row.Z * row.Z)));
    }

    void DressFace()
    {
        // Nose
        int nose = _skin[SkinSlot.Nose];
        var noseAt = new Vector3(0f, 1.108f, -0.172f);
        float noseSize = _skin.Factor(SkinSlot.NoseSize);
        var noseScale = new Vector3(noseSize, noseSize, Mathf.Min(noseSize * _skin.Factor(SkinSlot.NoseLength), 5f));
        _named["Nose"].Visible = nose == 0;
        _named["Nose"].Scale = noseScale;
        if (nose is > 0 and < 5) Dress(_head, HeadPivot, noseAt, "nose" + nose, m => Nose(m, nose)).Scale = noseScale;

        // Ears
        int ears = _skin[SkinSlot.Ears];
        float earSize = _skin.Factor(SkinSlot.EarSize), earLength = _skin.Factor(SkinSlot.EarLength), angle = Mathf.DegToRad(_skin[SkinSlot.EarAngle]);
        for (int i = 0; i < 2; i++)
        {
            bool left = i == 0;
            var ear = _named[left ? "Ear_L" : "Ear_R"];
            ear.Visible = ears == 0;
            if (ears is > 0 and < 4)
                ear = Dress(_head, HeadPivot, Flip(new Vector3(0.17f, 1.1f, 0f), left), "ear" + ears + i, m =>
                {
                    Ear(m, ears);
                    if (left) m.Mirror();
                });
            // Rabbit ears grow up, the others out to the side; hanging or standing turns them round their root.
            ear.Scale = ears == 2 ? new Vector3(earSize, earSize * earLength, earSize) : new Vector3(earSize * earLength, earSize, earSize);
            float turn = ears == 2 && angle > 0f ? angle * 0.3f : angle;
            ear.Rotation = new Vector3(0f, 0f, left ? -turn : turn);
        }

        // Eyes: they slide along the face, so their pivot always lies on its surface.
        int eyes = _skin[SkinSlot.Eyes];
        float eyeSize = _skin.Factor(SkinSlot.EyeSize), distance = _skin.Factor(SkinSlot.EyeDistance);
        float ex = 0.07f * distance;
        for (int i = 0; i < 2; i++)
        {
            bool left = i == 0;
            var at = Flip(new Vector3(ex, 1.152f, FaceZ(ex, 1.152f) + 0.002f), left);
            var eye = _named[left ? "Eye_L" : "Eye_R"];
            eye.Visible = eyes is 0 or 4;
            eye.Position = at - HeadPivot;
            eye.Scale = Vector3.One * eyeSize;
            if (eyes is 1 or 3 or 4)
            {
                var part = Dress(_head, HeadPivot, Flip(new Vector3(0.07f, 1.152f, -0.165f), left), "eye" + eyes + i, m =>
                {
                    Eye(m, eyes);
                    if (left) m.Mirror();
                });
                part.Position = at - HeadPivot;
                part.Scale = Vector3.One * eyeSize;
            }
            float bx = ex + (eyes == 1 ? 0.004f : 0f), by = 1.19f;
            var brow = _named[left ? "Brow_L" : "Brow_R"];
            brow.Position = Flip(new Vector3(bx, by, FaceZ(bx, by) + 0.004f), left) - HeadPivot;
            float brows = _skin.Factor(SkinSlot.BrowSize);
            brow.Scale = new Vector3(Mathf.Sqrt(brows), brows, brows);
        }
        if (eyes == 2)
            Dress(_head, HeadPivot, new Vector3(0f, 1.152f, FaceZ(0f, 1.152f)), "eye2", m =>
            {
                float z = FaceZ(0f, 1.152f);
                m.Add("white", Ball(0f, 1.152f, z, 0.056f));
                m.Add("iris", Ball(0f, 1.152f, z - 0.042f, 0.028f, 0.028f, 0.02f));
                m.Add("gloss", Ball(0f, 1.152f, z - 0.056f, 0.015f, 0.015f, 0.01f));
                m.Add("white", Ball(-0.008f, 1.161f, z - 0.064f, 0.005f));
            }).Scale = Vector3.One * Mathf.Min(eyeSize, 2f);

        int glasses = _skin[SkinSlot.Glasses];
        if (glasses > 0)
        {
            // Computed, not scaled: the lenses follow the eyes, the temples always end in the head behind the ears.
            float depth = eyes switch { 1 => 0.045f, 3 => 0.02f, _ => 0.016f } * eyeSize;
            Dress(_head, HeadPivot, new Vector3(0f, 1.15f, -0.1f), "glasses", m => Glasses(m, glasses, ex, eyeSize, depth), cached: false);
        }

        int mouth = _skin[SkinSlot.Mouth];
        if (mouth > 0)
        {
            int beard = _skin[SkinSlot.Beard];
            float wide = _skin.Factor(SkinSlot.BeardWidth), length = _skin.Factor(SkinSlot.BeardLength);
            // In the full beard the mouth lies on the beard's front and swings with it, else on the chin.
            Func<float, float, float> surface = beard switch
            {
                0 => (x, y) => Mathf.Min(BeardZ(x / wide, 1.05f + (y - 1.05f) / length), FaceZ(x, y)),
                2 => (x, y) => Mathf.Min(-0.09f - 0.115f * Mathf.Sqrt(Mathf.Max(0f, 1f - Mathf.Pow(x / wide / 0.172f, 2f) - Mathf.Pow((1.05f + (y - 1.05f) / length - 1f) / 0.1f, 2f))), FaceZ(x, y)),
                _ => FaceZ,
            };
            float y0 = _skin[SkinSlot.Moustache] == 1 ? 1.018f : 1.0f;
            Dress(beard is 0 or 2 ? _beard : _head, beard is 0 or 2 ? BeardPivot : HeadPivot, new Vector3(0f, y0, -0.1f), "mouth",
                m => Mouth(m, mouth, y0, _skin.Factor(SkinSlot.MouthWidth), _skin.Factor(SkinSlot.MouthHeight), surface), cached: false);
        }
    }

    static void Nose(SkinMesh m, int style)
    {
        switch (style)
        {
            case 1:
                m.Add("red", Ball(0f, 1.108f, -0.22f, 0.07f, 0.07f, 0.07f, 18, 12));
                break;
            case 2:
                m.Add("nose", Tube(Vector3.Right, 0.85f, 12, 4, new Vector4(0f, 1.125f, -0.15f, 0.045f), new Vector4(0f, 1.12f, -0.2f, 0.046f), new Vector4(0f, 1.108f, -0.27f, 0.036f), new Vector4(0f, 1.075f, -0.33f, 0.024f), new Vector4(0f, 1.04f, -0.345f, 0.006f)),
                    Ball(0.03f, 1.135f, -0.25f, 0.012f));
                break;
            case 3:
                m.Add("nose", Ball(0f, 1.108f, -0.18f, 0.068f, 0.06f, 0.05f), Plate(Disc(0.062f, 20), 0.07f, new Vector3(0f, 1.108f, -0.215f), Vector3.Right, Vector3.Up * 0.86f));
                m.Both("mouth", () => Ball(0.022f, 1.108f, -0.249f, 0.011f, 0.018f, 0.006f));
                break;
            default:
                m.Add("orange", Tube(Vector3.Up, 1f, 12, 2, new Vector4(0f, 1.108f, -0.15f, 0.036f), new Vector4(0f, 1.108f, -0.2f, 0.042f), new Vector4(0f, 1.11f, -0.27f, 0.034f), new Vector4(0f, 1.113f, -0.36f, 0.02f), new Vector4(0f, 1.118f, -0.43f, 0.003f)));
                break;
        }
    }

    static void Ear(SkinMesh m, int style)
    {
        switch (style)
        {
            case 1:
                m.Add("skin", Ball(0.225f, 1.135f, 0f, 0.075f, 0.08f, 0.026f), Ball(0.175f, 1.1f, 0f, 0.035f));
                m.Add("nose", Ball(0.232f, 1.137f, -0.016f, 0.05f, 0.055f, 0.016f));
                break;
            case 2:
                m.Add("beard", Tube(Vector3.Back, 0.4f, 12, 4, new Vector4(0.165f, 1.08f, 0f, 0.034f), new Vector4(0.175f, 1.2f, 0.01f, 0.045f), new Vector4(0.195f, 1.36f, 0.015f, 0.062f), new Vector4(0.21f, 1.52f, 0.015f, 0.052f), new Vector4(0.215f, 1.62f, 0.015f, 0.006f)));
                m.Add("pink", Tube(Vector3.Back, 0.4f, 10, 4, new Vector4(0.177f, 1.2f, -0.004f, 0.02f), new Vector4(0.195f, 1.36f, -0.008f, 0.042f), new Vector4(0.209f, 1.5f, -0.006f, 0.034f), new Vector4(0.213f, 1.57f, 0f, 0.006f)));
                break;
            default:
                m.Add("skin", Ball(0.29f, 1.09f, 0.01f, 0.15f, 0.17f, 0.022f, 20, 12), Ball(0.255f, 0.98f, 0.01f, 0.09f, 0.11f, 0.02f), Ball(0.17f, 1.1f, 0f, 0.04f));
                m.Add("nose", Ball(0.3f, 1.09f, -0.004f, 0.11f, 0.125f, 0.016f, 18, 10));
                break;
        }
    }

    static void Eye(SkinMesh m, int style)
    {
        const float x = 0.07f, y = 1.152f, z = -0.165f;
        switch (style)
        {
            case 1:
                m.Add("white", Ball(x, y, z, 0.044f));
                m.Add("gloss", Ball(x - 0.01f, y - 0.006f, z - 0.037f, 0.017f, 0.018f, 0.011f));
                break;
            case 3:
                m.Add("gloss", Ball(x, y, z, 0.034f, 0.05f, 0.028f).Turn(Vector3.Back, -0.45f, new Vector3(x, y, z)));
                m.Add("white", Ball(x - 0.008f, y + 0.018f, z - 0.0225f, 0.007f, 0.008f, 0.006f));
                break;
            default: // a heavy lid over the usual eye
                m.Add("skin", Ball(x, y + 0.011f, z - 0.003f, 0.027f, 0.02f, 0.02f));
                m.Add("nose", Ball(x, y - 0.022f, z + 0.004f, 0.024f, 0.009f, 0.012f));
                break;
        }
    }

    static void Glasses(SkinMesh m, int style, float ex, float eyeSize, float depth)
    {
        const float y = 1.15f;
        float lens = Mathf.Clamp(0.036f * eyeSize, 0.04f, 0.075f);
        float z = Mathf.Min(FaceZ(ex, y) - depth - 0.004f, FaceZ(0f, y) - 0.012f);
        switch (style)
        {
            case 1:
            case 2:
                string frame = style == 1 ? "gold" : "gloss";
                m.Both(frame, () => style == 1 ? Hoop(ex, y, z, lens, 0.006f)
                    : Ball(ex, y - 0.004f, z, lens * 1.12f, lens * 0.9f, 0.012f, 18, 10));
                // Bridge, and temples from the lens's rim along the side of the head into the hair.
                float gap = Mathf.Max(0.004f, ex - lens);
                m.Add(frame, Tube(new Vector4(-gap - 0.004f, y + 0.008f, z, 0.006f), new Vector4(0f, y + 0.016f, z - 0.004f, 0.006f), new Vector4(gap + 0.004f, y + 0.008f, z, 0.006f)));
                float side = Mathf.Max(0.205f, ex + lens);
                m.Both(frame, () => Tube(new Vector4(ex + lens - 0.004f, y + 0.006f, z, 0.007f), new Vector4(side, y + 0.006f, Mathf.Lerp(z, 0f, 0.45f), 0.007f), new Vector4(0.2f, y + 0.004f, -0.01f, 0.007f), new Vector4(0.165f, y, 0.05f, 0.007f)));
                break;
            case 3:
            {
                // The patch lies over his right eye, its strap runs round the head.
                float r = Mathf.Max(0.044f, 0.034f * eyeSize), face = FaceZ(ex, y);
                m.Add("black", Ball(ex, y, face, r, r * 1.05f, depth + 0.018f, 18, 10));
                m.Add("black", Torus(0f, y + 0.012f, 0.008f, 0.186f, 0.184f, 0.009f, 0.011f, 32, 6).Turn(Vector3.Back, 0.12f, new Vector3(0f, y, 0f)));
                break;
            }
            default:
            {
                float face = FaceZ(ex, y), r = Mathf.Max(0.038f, 0.024f * eyeSize);
                // Three little arms hold the ring on the face, however far the eye stands out.
                float ring = face - Mathf.Max(0.004f, depth * 0.5f);
                m.Add("gold", Hoop(ex, y, ring, r, 0.007f));
                foreach (float a in new[] { 0.4f, 2.5f, 4.7f })
                {
                    float px = ex + Mathf.Cos(a) * r, py = y + Mathf.Sin(a) * r;
                    m.Add("gold", Tube(new Vector4(px, py, ring, 0.006f), new Vector4(px, py, (ring + FaceZ(px, py)) / 2f, 0.005f), new Vector4(px, py, FaceZ(px, py) + 0.012f, 0.005f)));
                }
                break;
            }
        }
    }

    /// <summary>
    /// A mouth on a curved surface: <paramref name="surface"/>(x, y) is the z of the face or beard, and every outline point
    /// lies on it. Half the widest mouth stays well inside the head's width.
    /// </summary>
    static void Mouth(SkinMesh m, int style, float y0, float width, float height, Func<float, float, float> surface)
    {
        Vector4 On(float x, float y, float r, float lift = 0f) => new(x, y, surface(x, y) - lift, r);
        // Lens between a lower and an upper curve, both from corner to corner; lift = how far it stands out.
        SkinShape Lens(float half, Func<float, float> low, Func<float, float> high, float lift)
        {
            Vector3 At(float u, float v, float dz)
            {
                float x = Mathf.Lerp(-half, half, u), q = 2f * u - 1f;
                float y = Mathf.Lerp(low(q), high(q), v);
                return new Vector3(x, y, surface(x, y) + dz);
            }
            return Sheet(18, 5, (u, v) => At(u, v, -lift), (u, v) => At(u, v, 0.02f));
        }
        SkinShape Line(float half, Func<float, float> y, float r) // a drawn stroke, thin at the corners
        {
            var rows = new Vector4[13];
            for (int i = 0; i < 13; i++)
            {
                float q = i / 6f - 1f;
                rows[i] = On(q * half, y(q), r * Mathf.Lerp(1f, 0.55f, q * q), 0.001f);
            }
            return Tube(Vector3.Back, 1f, 8, 1, rows);
        }

        float w = Mathf.Min(0.062f * width, 0.132f), h = height;
        switch (style)
        {
            case 1: // smile
                m.Add("lips", Line(w, q => y0 - 0.012f * h + 0.024f * h * q * q, 0.0085f));
                break;
            case 2: // broad grin full of teeth
            {
                w = Mathf.Min(w * 1.15f, 0.136f);
                float Low(float q) => y0 - 0.034f * h + 0.05f * h * q * q;
                float High(float q) => y0 + 0.012f * h + 0.004f * h * q * q;
                m.Add("white", Lens(w * 0.99f, Low, High, 0.005f));
                m.Add("lips", Line(w, Low, 0.0085f), Line(w, High, 0.0085f));
                for (int i = -2; i <= 2; i++)
                {
                    float q = i / 3f, a = Low(q), b = High(q);
                    m.Add("mouth", Tube(On(q * w, a, 0.0022f, 0.005f), On(q * w, (a + b) / 2f, 0.0022f, 0.005f), On(q * w, b, 0.0022f, 0.005f)));
                }
                m.Add("mouth", Line(w * 0.94f, q => (Low(q) + High(q)) / 2f, 0.006f));
                break;
            }
            case 3: // astonished
            {
                float r = 0.5f * w, tall = 0.03f * h;
                float Arc(float q) => Mathf.Sqrt(Mathf.Max(0f, 1f - q * q)) * tall;
                m.Add("mouth", Lens(r, q => y0 - 0.008f - Arc(q), q => y0 - 0.008f + Arc(q), 0.003f));
                var rim = new Vector4[25];
                for (int i = 0; i < 25; i++) rim[i] = On(Mathf.Cos(i * Mathf.Tau / 24f) * r, y0 - 0.008f + Mathf.Sin(i * Mathf.Tau / 24f) * tall, 0.009f, 0.001f);
                m.Add("lips", Tube(Vector3.Back, 1f, 8, 1, rim));
                break;
            }
            case 4: // tongue out
            {
                float Low(float q) => y0 - 0.03f * h + 0.036f * h * q * q;
                float High(float q) => y0 + 0.006f * h;
                m.Add("mouth", Lens(w, Low, High, 0.003f));
                m.Add("lips", Line(w, Low, 0.008f), Line(w, High, 0.008f));
                float t = 0.03f * Mathf.Min(width, 1.7f), z = surface(0f, y0 - 0.012f * h);
                m.Add("pink", Tube(Vector3.Forward, 0.4f, 12, 4, new Vector4(0f, y0 - 0.008f * h, z + 0.02f, t * 0.8f), new Vector4(0f, y0 - 0.012f * h, z - 0.012f, t), new Vector4(0f, y0 - 0.04f * h, z - 0.03f, t * 1.05f),
                    new Vector4(0f, y0 - 0.075f * h, z - 0.03f, t * 0.85f), new Vector4(0f, y0 - 0.092f * h, z - 0.027f, t * 0.2f)));
                break;
            }
            case 5: // fangs
            {
                float Low(float q) => y0 - 0.022f * h + 0.03f * h * q * q;
                float High(float q) => y0 + 0.008f * h - 0.004f * q * q;
                m.Add("mouth", Lens(w, Low, High, 0.003f));
                m.Add("lips", Line(w, Low, 0.007f), Line(w, High, 0.008f));
                m.Both("white", () => Tube(On(w * 0.5f, High(0.5f), 0.012f, 0.002f), On(w * 0.5f, y0 - 0.014f * h, 0.0095f, 0.008f), On(w * 0.48f, y0 - 0.044f * h, 0.001f, 0.01f)));
                break;
            }
            case 6: // buck teeth
                m.Add("lips", Line(w, q => y0 - 0.004f + 0.014f * h * q * q, 0.0085f));
                m.Both("white", () => Box(0.0145f * width, y0 - 0.008f - 0.017f * h, surface(0f, y0 - 0.008f - 0.017f * h) - 0.003f, 0.028f * width, 0.046f * h, 0.026f));
                break;
            case 7: // duck's bill: two spoons rooted in the face
            {
                float z = surface(0f, y0), bw = Mathf.Min(0.088f * width, 0.17f);
                m.Add("orange", Ball(0f, y0 + 0.014f * h, z - 0.045f, bw, 0.021f * h, 0.105f, 20, 8), Ball(0f, y0 + 0.02f * h, z - 0.005f, bw * 0.8f, 0.032f * h, 0.055f, 18, 8), Ball(0f, y0 - 0.018f * h, z - 0.028f, bw * 0.84f, 0.018f * h, 0.085f, 20, 8));
                m.Both("mouth", () => Ball(0.022f, y0 + 0.042f * h, z - 0.036f, 0.007f, 0.012f * h, 0.01f));
                break;
            }
            default: // pout
            {
                float half = w * 0.62f;
                m.Both("lips", () => Tube(Vector3.Back, 1f, 10, 3, On(-0.004f, y0 + 0.002f, 0.011f * h, 0.002f), On(half * 0.45f, y0 + 0.006f * h, 0.013f * h, 0.002f), On(half, y0 - 0.006f, 0.004f, 0f)));
                m.Add("lips", Tube(Vector3.Back, 1f, 10, 3, On(-half * 0.95f, y0 - 0.008f, 0.004f, 0f), On(0f, y0 - 0.02f * h, 0.016f * h, 0.004f), On(half * 0.95f, y0 - 0.008f, 0.004f, 0f)));
                break;
            }
        }
    }

    // ---------------------------------------------------------------- movement

    float _bellySpread = BellySpread;

    /// <summary>Per frame, after the body's pose: propeller, wings, cape and tail.</summary>
    void AnimateSkin(float dt)
    {
        if (_spinner != null) _spinner.RotateY(dt * (3f + 14f * _move + 20f * _air));
        for (int i = 0; i < 2; i++)
            if (_wings[i] != null)
            {
                float flap = (0.35f + 0.65f * Mathf.Max(_move, _air)) * _wingSwing * Mathf.Sin(_time * _wingRate * (1f + _run + _air)) - 0.28f;
                _wings[i].Rotation = new Vector3(0f, i == 0 ? -flap : flap, 0f);
            }
        if (_cape != null) _cape.Rotation = new Vector3(-(0.02f + 0.16f * _move + 0.3f * _run + 0.04f * _move * Mathf.Sin(_time * 7f) + 0.012f * Mathf.Sin(_time * 1.7f)), 0f, 0f);
        if (_tail != null) _tail.Rotation = new Vector3(0f, 0.16f * Mathf.Sin(_time * 2.2f) + 0.2f * _move * Mathf.Sin(_phase), 0f);
    }
}

static class SkinRingExtensions
{
    /// <summary>A shoe sole: one oval ring per height.</summary>
    public static List<Vector3[]> AsRings(this float[] heights, float x, float z, float rx, float rz)
    {
        var rings = new List<Vector3[]>();
        foreach (float y in heights)
        {
            var ring = new Vector3[20];
            for (int i = 0; i < 20; i++) ring[i] = new Vector3(x + Mathf.Cos(i * Mathf.Tau / 20f) * rx, y, z + Mathf.Sin(i * Mathf.Tau / 20f) * rz);
            rings.Add(ring);
        }
        return rings;
    }
}
