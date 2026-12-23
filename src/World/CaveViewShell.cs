using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// 0.38 real caves in the view: the rock shell (uneven walls and ceiling of CaveShape, meshed by CaveMesher on a worker
/// thread once per cave, one mesh per 16 m chunk for walls and for ceiling) with a rock material (vertex colours, a
/// triplanar grain and bump), the decoration of CaveDecor as one MultiMesh per kind, and a soft lantern light at the
/// hero in first person so no place where you fight is pitch black. The ceiling parts follow <see cref="Ceiling"/>
/// (hidden for the strategy camera).
/// </summary>
public partial class CaveView
{
    sealed record ShellData(CaveMeshData Mesh, CaveDecor Decor);

    readonly Dictionary<int, Task<ShellData>> _shellTasks = new();
    Node3D _shell;
    int _shellSite = -1;
    readonly List<MeshInstance3D> _ceilingParts = new();
    OmniLight3D _lantern;
    double _prewarmCheck;

    /// <summary>The rock shell of the cave the hero is in is shown (tests).</summary>
    public bool ShellReady => _shell != null && IsInstanceValid(_shell) && _shellSite == _insideSite && _insideSite >= 0;
    /// <summary>Triangles, mesh hash and decoration of the shown shell (tests, MP check).</summary>
    public int ShellTriangles { get; private set; }
    public uint ShellHash { get; private set; }
    public int DecoShown { get; private set; }
    /// <summary>The mesh data of the shown shell (tests: rays against the real triangles).</summary>
    public CaveMeshData ShellMesh { get; private set; }
    /// <summary>The lantern light at the hero is on (tests).</summary>
    public bool LanternOn => _lantern != null && _lantern.Visible;

    static StandardMaterial3D _shellMat, _stalMat, _mushStem, _mushCap, _glowCap, _stoneMat, _boneMat, _vineMat, _webMat, _mossMat, _crystalA, _crystalB;
    static ShaderMaterial _puddleMat; // 0.40

    /// <summary>Starts (or finds) the build of a cave's shell on a worker thread.</summary>
    Task<ShellData> ShellTask(CaveSite s)
    {
        if (_shellTasks.TryGetValue(s.Id, out var t)) return t;
        t = Task.Run(() =>
        {
            var shape = s.Shape;
            return new ShellData(CaveMesher.Build(shape), shape.Decor);
        });
        _shellTasks[s.Id] = t;
        return t;
    }

    /// <summary>Builds the shell of the nearest cave in advance while the hero walks up to its mouth.</summary>
    void PrewarmShells(double delta)
    {
        if ((_prewarmCheck -= delta) > 0) return;
        _prewarmCheck = 1.0;
        var p = _view.Player;
        if (p == null || _caves == null) return;
        foreach (var s in _caves.Open)
            if (Dist(p.WorldX, p.WorldZ, s.EntranceX, s.EntranceZ) < 90) ShellTask(s);
    }

    void UpdateShell(double delta)
    {
        PrewarmShells(delta);
        if (_insideSite < 0 || _inside == null)
        {
            if (_lantern != null) _lantern.Visible = false;
            return;
        }
        if (_shellSite != _insideSite)
        {
            var site = _caves.Get(_insideSite);
            var task = ShellTask(site);
            if (task.IsCompleted)
            {
                if (task.IsFaulted) GD.PushError($"[cave] shell of cave {site.Id} failed: {task.Exception?.GetBaseException().Message}");
                else CreateShell(site, task.Result);
                _shellSite = _insideSite;
            }
        }
        // The lantern: a soft warm light at the hero (first person), so walls and enemies stay readable between the torches.
        var p = _view.Player;
        if (_lantern == null)
        {
            _lantern = new OmniLight3D
            {
                Name = "CaveLantern", LightColor = new Color(1f, 0.86f, 0.7f), LightEnergy = 0.55f, OmniRange = 9f, OmniAttenuation = 1.4f,
                ShadowEnabled = false, LightSpecular = 0.25f,
            };
            AddChild(_lantern);
        }
        _lantern.Visible = p != null;
        var (lr, lg, lb) = _caves.Get(_insideSite)?.Theme?.LanternRgb ?? (1f, 0.86f, 0.7f); // 0.49
        _lantern.LightColor = new Color(lr, lg, lb);
        if (p != null) _lantern.Position = p.Position + new Vector3(0f, 2.1f, 0f);
    }

    void ClearShell()
    {
        _shell?.QueueFree();
        _shell = null;
        _shellSite = -1;
        _ceilingParts.Clear();
        ShellTriangles = 0;
        ShellHash = 0;
        ShellMesh = null;
        DecoShown = 0;
    }

    void ApplyCeiling()
    {
        foreach (var m in _ceilingParts)
            if (IsInstanceValid(m)) m.Visible = _ceilingOn;
    }

    void CreateShell(CaveSite s, ShellData data)
    {
        _shell?.QueueFree();
        _ceilingParts.Clear();
        _shell = new Node3D { Name = "Shell" };
        _shell.SetMeta("wx", s.OriginX);
        _shell.SetMeta("wz", s.OriginZ);
        _shell.SetMeta("wy", s.Floor);
        _inside.AddChild(_shell);
        var (tr, tg, tb) = s.Theme?.TintRgb ?? (1f, 1f, 1f); // 0.49: ice, crypt … (CaveThemes49.cs)
        foreach (var part in data.Mesh.Parts)
        {
            if (part.Indices.Count == 0) continue;
            int n = part.Positions.Count / 3;
            var pos = new Vector3[n];
            var nrm = new Vector3[n];
            var col = new Color[n];
            for (int i = 0; i < n; i++)
            {
                pos[i] = new Vector3(part.Positions[i * 3], part.Positions[i * 3 + 1], part.Positions[i * 3 + 2]);
                nrm[i] = new Vector3(part.Normals[i * 3], part.Normals[i * 3 + 1], part.Normals[i * 3 + 2]);
                col[i] = new Color(Math.Min(1f, part.Colors[i * 3] * tr), Math.Min(1f, part.Colors[i * 3 + 1] * tg), Math.Min(1f, part.Colors[i * 3 + 2] * tb));
            }
            // Godot's front faces wind clockwise: the mesher's are counter-clockwise.
            var idx = new int[part.Indices.Count];
            for (int t = 0; t < idx.Length; t += 3)
            {
                idx[t] = part.Indices[t];
                idx[t + 1] = part.Indices[t + 2];
                idx[t + 2] = part.Indices[t + 1];
            }
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Godot.Mesh.ArrayType.Max);
            arrays[(int)Godot.Mesh.ArrayType.Vertex] = pos;
            arrays[(int)Godot.Mesh.ArrayType.Normal] = nrm;
            arrays[(int)Godot.Mesh.ArrayType.Color] = col;
            arrays[(int)Godot.Mesh.ArrayType.Index] = idx;
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
            var mi = new MeshInstance3D
            {
                Name = (part.Ceiling ? "Ceiling" : "Walls") + $"_{part.ChunkX}_{part.ChunkZ}", Mesh = mesh, MaterialOverride = ShellMat(),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            _shell.AddChild(mi);
            if (part.Ceiling)
            {
                _ceilingParts.Add(mi);
                mi.Visible = _ceilingOn;
            }
        }
        ShellTriangles = data.Mesh.Triangles;
        ShellHash = data.Mesh.Hash;
        ShellMesh = data.Mesh;
        DecoShown = BuildDecor(_shell, s, data.Decor);
        PlaceInside();
    }

    // ---------------------------------------------------------------- decoration

    sealed class Batch
    {
        public Mesh Mesh;
        public Material Mat;
        public readonly List<Transform3D> T = new();
        public readonly List<Color> C = new();
    }

    int BuildDecor(Node3D root, CaveSite s, CaveDecor decor)
    {
        var batches = new Dictionary<string, Batch>();
        var (tr, tg, tb) = s.Theme?.TintRgb ?? (1f, 1f, 1f);
        void Add(string key, Func<Mesh> mesh, Func<Material> mat, Transform3D t, Color c)
        {
            if (!batches.TryGetValue(key, out var b)) batches[key] = b = new Batch { Mesh = mesh(), Mat = mat() };
            b.T.Add(t);
            b.C.Add(key is "stone" or "stalagmite" or "stalactite" ? new Color(Math.Min(1f, c.R * tr), Math.Min(1f, c.G * tg), Math.Min(1f, c.B * tb)) : c); // 0.49
        }
        static Basis Rot(float yaw, float tiltX = 0f, float tiltZ = 0f) =>
            new Basis(Vector3.Up, yaw) * new Basis(Vector3.Right, tiltX) * new Basis(Vector3.Back, tiltZ);
        static Basis Sc(Basis b, float x, float y, float z) => b * Basis.FromScale(new Vector3(x, y, z));
        var rng = new Random(s.Seed * 3 + 1);
        float Shade() => 0.85f + 0.3f * (float)rng.NextDouble();
        foreach (var d in decor.Items)
        {
            var at = new Vector3(d.X, d.Y, d.Z);
            float sh = Shade();
            switch (d.Kind)
            {
                case CaveDecoKind.Stalactite:
                    Add("stalactite", () => new CylinderMesh { TopRadius = 1f, BottomRadius = 0.04f, Height = 1f, RadialSegments = 7, Rings = 3 }, StalMat,
                        new Transform3D(Sc(Rot(d.Yaw, d.Tilt), d.Size, d.Length, d.Size), at - new Vector3(0f, d.Length * 0.5f, 0f)), new Color(0.38f * sh, 0.35f * sh, 0.31f * sh));
                    break;
                case CaveDecoKind.Stalagmite:
                case CaveDecoKind.Pillar:
                {
                    bool big = d.Kind == CaveDecoKind.Pillar;
                    Add("stalagmite", () => new CylinderMesh { TopRadius = 0.06f, BottomRadius = 1f, Height = 1f, RadialSegments = 8, Rings = 3 }, StalMat,
                        new Transform3D(Sc(Rot(d.Yaw, d.Tilt), d.Size, d.Length, d.Size), at + new Vector3(0f, d.Length * 0.5f, 0f)), new Color(0.5f * sh, 0.46f * sh, 0.41f * sh));
                    if (big)
                    {
                        // A wide foot and a second, thinner spike beside it.
                        Add("stone", StoneMesh, StoneMat, new Transform3D(Sc(Rot(d.Yaw), d.Size * 1.7f, 0.35f, d.Size * 1.5f), at), new Color(0.42f * sh, 0.39f * sh, 0.35f * sh));
                        var side = new Vector3(MathF.Cos(d.Yaw), 0f, MathF.Sin(d.Yaw)) * d.Size * 0.9f;
                        Add("stalagmite", () => new CylinderMesh { TopRadius = 0.06f, BottomRadius = 1f, Height = 1f, RadialSegments = 8, Rings = 3 }, StalMat,
                            new Transform3D(Sc(Rot(d.Yaw + 1f, 0.12f), d.Size * 0.5f, d.Length * 0.45f, d.Size * 0.5f), at + side + new Vector3(0f, d.Length * 0.22f, 0f)), new Color(0.47f * sh, 0.43f * sh, 0.39f * sh));
                    }
                    break;
                }
                case CaveDecoKind.Mushroom:
                case CaveDecoKind.GlowMushroom:
                {
                    bool glow = d.Kind == CaveDecoKind.GlowMushroom;
                    Add("mushstem", () => new CylinderMesh { TopRadius = 0.8f, BottomRadius = 1f, Height = 1f, RadialSegments = 6, Rings = 1 }, MushStem,
                        new Transform3D(Sc(Rot(d.Yaw, d.Tilt * 0.5f), d.Size * 0.28f, d.Length, d.Size * 0.28f), at + new Vector3(0f, d.Length * 0.5f, 0f)), new Color(0.86f, 0.82f, 0.72f));
                    var capColor = glow
                        ? (d.Variant % 2 == 0 ? new Color(0.45f, 0.95f, 0.85f) : new Color(0.55f, 0.75f, 1f))
                        : d.Variant switch { 0 => new Color(0.55f, 0.32f, 0.2f), 1 => new Color(0.72f, 0.2f, 0.14f), 2 => new Color(0.8f, 0.68f, 0.48f), _ => new Color(0.45f, 0.36f, 0.3f) };
                    Add(glow ? "glowcap" : "mushcap", () => new SphereMesh { Radius = 1f, Height = 1f, IsHemisphere = true, RadialSegments = 10, Rings = 4 }, glow ? GlowCap : MushCap,
                        new Transform3D(Sc(Rot(d.Yaw, d.Tilt), d.Size, d.Size * 0.7f, d.Size), at + new Vector3(0f, d.Length * 0.92f, 0f)), capColor * sh);
                    break;
                }
                case CaveDecoKind.Stone:
                    Add("stone", StoneMesh, StoneMat, new Transform3D(Sc(Rot(d.Yaw, d.Tilt, d.Tilt * 0.5f), d.Size * 1.15f, d.Length, d.Size), at + new Vector3(0f, d.Length * 0.25f, 0f)),
                        new Color(0.42f * sh, 0.4f * sh, 0.37f * sh));
                    break;
                case CaveDecoKind.Bone:
                    Add("bone", () => new CylinderMesh { TopRadius = 1f, BottomRadius = 0.8f, Height = 1f, RadialSegments = 5, Rings = 1 }, BoneMat,
                        new Transform3D(Sc(Rot(d.Yaw, 0f, MathF.PI * 0.5f), d.Size, d.Length, d.Size), at), new Color(0.88f * sh, 0.85f * sh, 0.76f * sh));
                    break;
                case CaveDecoKind.Skull:
                    Add("skull", () => new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 9, Rings = 6 }, BoneMat,
                        new Transform3D(Sc(Rot(d.Yaw, d.Tilt), d.Size, d.Size * 0.85f, d.Size * 1.15f), at), new Color(0.9f, 0.87f, 0.78f));
                    Add("skulleye", () => new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 6, Rings = 3 }, StalMat,
                        new Transform3D(Sc(Rot(d.Yaw), 0.028f, 0.028f, 0.02f), at + new Basis(Vector3.Up, d.Yaw) * new Vector3(-0.035f, 0.01f, -0.1f)), new Color(0.05f, 0.05f, 0.05f));
                    Add("skulleye", () => new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 6, Rings = 3 }, StalMat,
                        new Transform3D(Sc(Rot(d.Yaw), 0.028f, 0.028f, 0.02f), at + new Basis(Vector3.Up, d.Yaw) * new Vector3(0.035f, 0.01f, -0.1f)), new Color(0.05f, 0.05f, 0.05f));
                    break;
                case CaveDecoKind.Vine:
                case CaveDecoKind.Root:
                {
                    var c = d.Kind == CaveDecoKind.Root ? new Color(0.42f * sh, 0.3f * sh, 0.2f * sh) : new Color(0.32f * sh, 0.5f * sh, 0.24f * sh);
                    string key = d.Kind == CaveDecoKind.Root ? "root" : "vine";
                    var centre = at - new Vector3(0f, d.Length * 0.5f, 0f);
                    for (int q = 0; q < 2; q++)
                        Add(key, () => new QuadMesh { Size = Vector2.One }, () => VineMat(key == "root"), new Transform3D(Sc(Rot(d.Yaw + q * MathF.PI * 0.5f), d.Size, d.Length, 1f), centre), c);
                    break;
                }
                case CaveDecoKind.Web:
                    Add("web", () => new QuadMesh { Size = Vector2.One }, WebMat, new Transform3D(Sc(Rot(d.Yaw, -d.Tilt), d.Size, d.Size, 1f), at), new Color(0.92f, 0.92f, 0.95f, 0.75f));
                    break;
                case CaveDecoKind.Puddle:
                    Add("puddle", () => new CylinderMesh { TopRadius = 1f, BottomRadius = 1f, Height = 0.01f, RadialSegments = 14, Rings = 1 }, PuddleMat,
                        new Transform3D(Sc(Rot(d.Yaw), d.Size, 1f, d.Size * 0.65f), at), new Color(1f, 1f, 1f));
                    break;
                case CaveDecoKind.Moss:
                    Add("moss", () => new QuadMesh { Size = Vector2.One }, MossMat, new Transform3D(Sc(Rot(d.Yaw, -MathF.PI * 0.5f), d.Size, d.Size * 0.8f, 1f), at),
                        new Color(0.3f * sh, 0.46f * sh, 0.2f * sh));
                    break;
                case CaveDecoKind.Crystal:
                    Add(d.Variant == 0 ? "crystalA" : "crystalB", () => new CylinderMesh { TopRadius = 0.15f, BottomRadius = 1f, Height = 1f, RadialSegments = 6, Rings = 1 },
                        d.Variant == 0 ? CrystalA : CrystalB, new Transform3D(Sc(Rot(d.Yaw, d.Tilt * 0.6f, d.Tilt * 0.4f), d.Size, d.Length, d.Size), at + new Vector3(0f, d.Length * 0.45f, 0f)),
                        new Color(1f, 1f, 1f));
                    break;
            }
        }
        int shown = 0;
        foreach (var (key, b) in batches)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = b.Mesh, InstanceCount = b.T.Count };
            for (int i = 0; i < b.T.Count; i++)
            {
                mm.SetInstanceTransform(i, b.T[i]);
                mm.SetInstanceColor(i, b.C[i]);
            }
            root.AddChild(new MultiMeshInstance3D
            {
                Name = "Deco_" + key, Multimesh = mm, MaterialOverride = b.Mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
            shown += b.T.Count;
        }
        return decor.Items.Count;
    }

    static Mesh StoneMesh() => new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 7, Rings = 4 };

    // ---------------------------------------------------------------- materials

    static StandardMaterial3D ShellMat()
    {
        if (_shellMat != null) return _shellMat;
        var bumps = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth, Frequency = 0.03f, FractalOctaves = 4, FractalType = FastNoiseLite.FractalTypeEnum.Fbm, Seed = 83 };
        var normal = new NoiseTexture2D { Width = 256, Height = 256, Seamless = true, Noise = bumps, AsNormalMap = true, BumpStrength = 3.5f, GenerateMipmaps = true };
        // No albedo texture: the colours come from the mesher (vertex colours); seen at grazing angles a triplanar
        // texture smears into streaks. A gentle bump keeps the rock grainy.
        _shellMat = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true, Roughness = 0.93f, NormalEnabled = true, NormalTexture = normal, NormalScale = 0.5f,
            Uv1Triplanar = true, Uv1Scale = new Vector3(0.35f, 0.35f, 0.35f), Uv1TriplanarSharpness = 6f,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
        return _shellMat;
    }

    static Material StalMat() => _stalMat ??= new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.75f, AlbedoColor = new Color(1f, 1f, 1f) };
    static Material StoneMat() => _stoneMat ??= new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.95f };
    static Material MushStem() => _mushStem ??= new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.8f };
    static Material MushCap() => _mushCap ??= new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.6f };
    static Material GlowCap() => _glowCap ??= new StandardMaterial3D
    {
        VertexColorUseAsAlbedo = true, Roughness = 0.5f, EmissionEnabled = true, Emission = new Color(0.35f, 0.95f, 0.85f), EmissionEnergyMultiplier = 1.1f,
    };
    static Material BoneMat() => _boneMat ??= new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.7f };
    static Material PuddleMat() => _puddleMat ??= new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/cave_puddle.gdshader") }; // 0.40: no sun, no sky in cave water
    static Material CrystalA() => _crystalA ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(0.72f, 0.5f, 1f), Roughness = 0.15f, Metallic = 0.2f, EmissionEnabled = true, Emission = new Color(0.55f, 0.3f, 1f), EmissionEnergyMultiplier = 1.2f,
    };
    static Material CrystalB() => _crystalB ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(0.5f, 0.85f, 1f), Roughness = 0.15f, Metallic = 0.2f, EmissionEnabled = true, Emission = new Color(0.25f, 0.7f, 1f), EmissionEnergyMultiplier = 1.2f,
    };

    static Material VineMat(bool root)
    {
        if (_vineMat != null) return _vineMat;
        _vineMat = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true, AlbedoTexture = VineTexture(), Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor, AlphaScissorThreshold = 0.4f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled, Roughness = 0.85f,
        };
        return _vineMat;
    }

    static Material WebMat() => _webMat ??= new StandardMaterial3D
    {
        VertexColorUseAsAlbedo = true, AlbedoTexture = WebTexture(), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        Roughness = 0.6f, EmissionEnabled = true, Emission = new Color(0.12f, 0.12f, 0.13f),
    };

    static Material MossMat() => _mossMat ??= new StandardMaterial3D
    {
        VertexColorUseAsAlbedo = true, AlbedoTexture = MossTexture(), Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor, AlphaScissorThreshold = 0.5f,
        Roughness = 1f, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };

    // ---------------------------------------------------------------- textures drawn in code

    static ImageTexture VineTexture()
    {
        const int w = 64, h = 256;
        var img = Image.CreateEmpty(w, h, true, Image.Format.Rgba8);
        img.Fill(new Color(1f, 1f, 1f, 0f));
        void Dot(float x, float y, float r, float shade)
        {
            for (int yy = (int)(y - r - 1); yy <= (int)(y + r + 1); yy++)
            for (int xx = (int)(x - r - 1); xx <= (int)(x + r + 1); xx++)
            {
                if (xx < 0 || yy < 0 || xx >= w || yy >= h) continue;
                float d = MathF.Sqrt((xx - x) * (xx - x) + (yy - y) * (yy - y));
                if (d <= r) img.SetPixel(xx, yy, new Color(shade, shade, shade, 1f));
            }
        }
        // Two strands winding down, with leaves.
        for (int strand = 0; strand < 2; strand++)
        {
            float phase = strand * 2.1f;
            for (int y = 0; y < h; y++)
            {
                float x = w * 0.5f + MathF.Sin(y * 0.045f + phase) * 9f + (strand == 0 ? -4f : 5f);
                float r = 2.4f - 1.2f * y / h;
                Dot(x, y, r, 0.75f);
                if (y % 17 == strand * 8 && y < h - 6)
                {
                    float side = (y / 17) % 2 == 0 ? 1f : -1f;
                    for (int k = 0; k < 9; k++) Dot(x + side * (2f + k * 1.2f), y + k * 0.7f, 3.2f - MathF.Abs(k - 4) * 0.5f, 0.95f);
                }
            }
        }
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    static ImageTexture WebTexture()
    {
        const int n = 256;
        var img = Image.CreateEmpty(n, n, true, Image.Format.Rgba8);
        img.Fill(new Color(1f, 1f, 1f, 0f));
        float c = n * 0.5f;
        void Plot(float x, float y, float a)
        {
            int xi = (int)x, yi = (int)y;
            if (xi < 0 || yi < 0 || xi >= n || yi >= n) return;
            var old = img.GetPixel(xi, yi);
            img.SetPixel(xi, yi, new Color(1f, 1f, 1f, MathF.Max(old.A, a)));
        }
        void Line(float x0, float y0, float x1, float y1, float a)
        {
            int steps = (int)(MathF.Max(MathF.Abs(x1 - x0), MathF.Abs(y1 - y0)) * 1.5f) + 1;
            for (int i = 0; i <= steps; i++)
            {
                float t = i / (float)steps;
                Plot(x0 + (x1 - x0) * t, y0 + (y1 - y0) * t, a);
                Plot(x0 + (x1 - x0) * t + 0.6f, y0 + (y1 - y0) * t, a * 0.5f);
            }
        }
        const int spokes = 11;
        var rnd = new Random(7);
        var ang = new float[spokes];
        var len = new float[spokes];
        for (int i = 0; i < spokes; i++)
        {
            ang[i] = (i + (float)rnd.NextDouble() * 0.4f) * MathF.Tau / spokes;
            len[i] = c * (0.86f + 0.13f * (float)rnd.NextDouble());
            Line(c, c, c + MathF.Cos(ang[i]) * len[i], c + MathF.Sin(ang[i]) * len[i], 0.95f);
        }
        // The capture spiral: straight pieces between neighbouring spokes, sagging a little.
        for (float r = 9f; r < c * 0.84f; r += 7.5f + r * 0.03f)
            for (int i = 0; i < spokes; i++)
            {
                int j = (i + 1) % spokes;
                float ra = MathF.Min(r, len[i]), rb = MathF.Min(r + 0.6f, len[j]);
                Line(c + MathF.Cos(ang[i]) * ra, c + MathF.Sin(ang[i]) * ra, c + MathF.Cos(ang[j]) * rb * 0.97f, c + MathF.Sin(ang[j]) * rb * 0.97f, 0.8f);
            }
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }

    static ImageTexture MossTexture()
    {
        const int n = 64;
        var img = Image.CreateEmpty(n, n, true, Image.Format.Rgba8);
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float dx = (x - n * 0.5f) / (n * 0.5f), dy = (y - n * 0.5f) / (n * 0.5f);
            float r = MathF.Sqrt(dx * dx + dy * dy);
            float noise = CaveNoise.Noise2(x * 0.18f, y * 0.18f, 5) * 0.35f + CaveNoise.Noise2(x * 0.5f, y * 0.5f, 6) * 0.15f;
            float a = r + noise < 0.8f ? 1f : 0f;
            float shade = 0.75f + 0.25f * (CaveNoise.Noise2(x * 0.7f, y * 0.7f, 7) * 0.5f + 0.5f);
            img.SetPixel(x, y, new Color(shade, shade, shade, a));
        }
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }
}
