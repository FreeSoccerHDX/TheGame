using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// 0.49: life on the ground near the camera: grass tufts, flowers and pebbles (only a look, nothing in the game knows them).
/// Chunks of <see cref="Chunk"/> m around the camera's focus, each with one MultiMesh per kind; where a plant stands is
/// worked out from the place alone (worker thread), then everything under buildings and paths is left out. How dense and
/// how far follows the graphics preset (GraphicsQuality.Preset.Meadow, MeadowRange); from high above nothing is drawn.
/// </summary>
public partial class MeadowView : Node3D
{
    const int Chunk = 16;
    /// <summary>Tufts tried per square metre at density 1.</summary>
    const float Density = 1.7f;
    /// <summary>From this camera distance on the meadow shrinks away, gone at the second (m).</summary>
    const float FarBegin = 55f, FarEnd = 95f;
    const int Kinds = 4; // grass, tall grass, flower, pebbles
    static readonly float[] KindHeight = { 0.6f, 0.9f, 0.7f, 0.3f };

    struct Plant
    {
        public float X, Y, Z, Yaw, Size, Flower;
        public byte Kind;
        public Color Ground;
    }

    sealed class Tile
    {
        public Task<Plant[]> Work;
        public Plant[] Plants;
        public Node3D Node;
        public bool Dirty;
        public int Shown, Edits;
    }

    static readonly Mesh[] Meshes = new Mesh[Kinds];
    static ShaderMaterial _material;
    static readonly StringName PFocus = "focus", PHero = "hero", PRange = "range";

    WorldView _view;
    readonly Dictionary<(int, int), Tile> _tiles = new();
    readonly List<(int, int)> _drop = new();
    readonly HashSet<(int, int)> _taken = new();
    readonly List<Building> _near = new();
    long _originX = long.MinValue, _originZ;
    float _density = -1f;
    double _timer;

    /// <summary>Plants and stones drawn around the camera (tests).</summary>
    public int Shown { get; private set; }
    /// <summary>All chunks around the camera are there (tests).</summary>
    public bool Settled { get; private set; }

    /// <summary>Plants drawn on cells that a building or path covers (tests; 0).</summary>
    public int OnBuildings()
    {
        int wrong = 0;
        foreach (var ((kx, kz), t) in _tiles)
        {
            if (t.Node == null) continue;
            var covered = new HashSet<(int, int)>();
            foreach (var b in _view.Session.Buildings.Near((kx + 0.5) * Chunk, (kz + 0.5) * Chunk, Chunk + 12))
                if (b.Level == 0) covered.UnionWith(b.GetFootprint().Cells());
            foreach (var mmi in t.Node.GetChildren())
            {
                if (mmi is not MultiMeshInstance3D { Multimesh: { } mm }) continue;
                for (int i = 0; i < mm.InstanceCount; i++)
                {
                    var o = mm.GetInstanceTransform(i).Origin;
                    int x = (int)Math.Floor((double)kx * Chunk + o.X), z = (int)Math.Floor((double)kz * Chunk + o.Z);
                    if (covered.Contains((x, z))) wrong++;
                }
            }
        }
        return wrong;
    }

    public static MeadowView For(WorldView view) => new() { Name = "Meadow", _view = view };

    public override void _Ready()
    {
        if (_view.Session?.Buildings is not { } b) return;
        b.Added += Touched;
        b.Removed += Touched;
        b.Changed += Touched;
    }

    public override void _ExitTree()
    {
        if (_view.Session?.Buildings is not { } b) return;
        b.Added -= Touched;
        b.Removed -= Touched;
        b.Changed -= Touched;
    }

    void Touched(Building b)
    {
        var f = b.GetFootprint();
        for (int kz = Floor(f.Z0 - 1); kz <= Floor(f.Z1 + 1); kz++)
        for (int kx = Floor(f.X0 - 1); kx <= Floor(f.X1 + 1); kx++)
            if (_tiles.TryGetValue((kx, kz), out var t)) t.Dirty = true;
    }

    static int Floor(double x) => (int)Math.Floor(x / Chunk);

    public override void _Process(double delta)
    {
        using var prof = Profiler.Scope("meadow");
        var q = GraphicsQuality.Current;
        float distance = _view.Rig.Distance;
        float range = q.MeadowRange * (1f - Mathf.SmoothStep(FarBegin, FarEnd, distance));
        bool on = q.Meadow > 0f && range > 4f && _view.Player?.InCave != true;
        if (Visible != on) Visible = on;
        if (!on)
        {
            Settled = true;
            return;
        }
        if (_density != q.Meadow)
        {
            _density = q.Meadow;
            Clear();
        }
        var focus = _view.Rig.Focus;
        _material ??= new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/meadow.gdshader") };
        _material.SetShaderParameter(PFocus, focus);
        _material.SetShaderParameter(PRange, range);
        _material.SetShaderParameter(PHero, _view.Player?.Position ?? new Vector3(0f, -1000f, 0f));
        if (_originX != _view.OriginX || _originZ != _view.OriginZ)
        {
            (_originX, _originZ) = (_view.OriginX, _view.OriginZ);
            foreach (var ((kx, kz), t) in _tiles)
                if (t.Node != null) Place(t.Node, kx, kz);
        }
        _timer -= delta;
        if (_timer > 0 && Settled) return;
        _timer = 0.2;
        UpdateTiles(focus.X + _view.OriginX, focus.Z + _view.OriginZ, q.MeadowRange);
    }

    void UpdateTiles(double cx, double cz, float range)
    {
        int edits = TerrainEditStore.AnyRevision;
        int reach = (int)Math.Ceiling(range / Chunk);
        int fx = Floor(cx), fz = Floor(cz), started = 0, built = 0;
        bool settled = true;
        for (int dz = -reach; dz <= reach; dz++)
        for (int dx = -reach; dx <= reach; dx++)
        {
            int kx = fx + dx, kz = fz + dz;
            if (Away(kx, kz, cx, cz) > range) continue;
            if (!_tiles.TryGetValue((kx, kz), out var t)) _tiles[(kx, kz)] = t = new Tile { Edits = edits };
            if (t.Edits != edits) // the ground was dug or filled somewhere
            {
                t.Edits = edits;
                t.Plants = null;
                t.Work = null;
            }
            if (t.Plants == null)
            {
                settled = false;
                if (t.Work == null)
                {
                    if (started++ >= 6) continue;
                    var gen = _view.Generator;
                    float density = _density;
                    t.Work = Task.Run(() => Grow(gen, kx, kz, density));
                }
                if (!t.Work.IsCompleted) continue;
                t.Plants = t.Work.IsCompletedSuccessfully ? t.Work.Result : Array.Empty<Plant>();
                t.Work = null;
                t.Dirty = true;
            }
            if (!t.Dirty) continue;
            if (built++ >= 4)
            {
                settled = false;
                continue;
            }
            t.Dirty = false;
            Build(t, kx, kz);
        }
        _drop.Clear();
        int shown = 0;
        foreach (var (k, t) in _tiles)
        {
            if (Away(k.Item1, k.Item2, cx, cz) > range + Chunk) _drop.Add(k);
            else shown += t.Shown;
        }
        foreach (var k in _drop)
        {
            _tiles[k].Node?.QueueFree();
            _tiles.Remove(k);
        }
        Shown = shown;
        Settled = settled;
    }

    static double Away(int kx, int kz, double x, double z)
    {
        double dx = Math.Max(0, Math.Abs((kx + 0.5) * Chunk - x) - Chunk * 0.5), dz = Math.Max(0, Math.Abs((kz + 0.5) * Chunk - z) - Chunk * 0.5);
        return Math.Sqrt(dx * dx + dz * dz);
    }

    void Clear()
    {
        foreach (var t in _tiles.Values) t.Node?.QueueFree();
        _tiles.Clear();
        Settled = false;
    }

    void Place(Node3D node, int kx, int kz) => node.Position = new Vector3((float)((long)kx * Chunk - _view.OriginX), 0f, (float)((long)kz * Chunk - _view.OriginZ));

    // ---------------------------------------------------------------- what grows where

    static float Hash(int x, int z, int k)
    {
        uint h = (uint)(x * 73856093) ^ (uint)(z * 19349663) ^ (uint)(k * 83492791);
        h = (h ^ (h >> 13)) * 1274126177u;
        h ^= h >> 16;
        return (h & 0xFFFFFF) / (float)0x1000000;
    }

    /// <summary>Smooth noise 0..1 with waves of <paramref name="size"/> m: meadows have thick and thin places.</summary>
    static float Patch(double x, double z, double size, int k)
    {
        double px = x / size, pz = z / size;
        int ix = (int)Math.Floor(px), iz = (int)Math.Floor(pz);
        float fx = (float)(px - ix), fz = (float)(pz - iz);
        fx = fx * fx * (3 - 2 * fx);
        fz = fz * fz * (3 - 2 * fz);
        return Mathf.Lerp(Mathf.Lerp(Hash(ix, iz, k), Hash(ix + 1, iz, k), fx), Mathf.Lerp(Hash(ix, iz + 1, k), Hash(ix + 1, iz + 1, k), fx), fz);
    }

    /// <summary>Mean colour (linear) of the ground layers grass, forest floor, savanna, sand, rock, snow, earth, jungle.</summary>
    static readonly Color[] Layer =
    {
        new Color(0.375f, 0.565f, 0.262f).SrgbToLinear(), new Color(0.315f, 0.36f, 0.19f).SrgbToLinear(), new Color(0.70f, 0.60f, 0.29f).SrgbToLinear(), new Color(0.84f, 0.74f, 0.53f).SrgbToLinear(),
        new Color(0.44f, 0.43f, 0.41f).SrgbToLinear(), new Color(0.80f, 0.85f, 0.90f).SrgbToLinear(), new Color(0.43f, 0.33f, 0.22f).SrgbToLinear(), new Color(0.17f, 0.34f, 0.16f).SrgbToLinear(),
    };

    static Plant[] Grow(WorldGenerator gen, int kx, int kz, float density)
    {
        var list = new List<Plant>();
        double x0 = (double)kx * Chunk, z0 = (double)kz * Chunk;
        if (gen.InCave(x0 + Chunk / 2, z0 + Chunk / 2)) return Array.Empty<Plant>();
        Span<float> w = stackalloc float[WorldGenerator.MaterialCount];
        // One try per cell of a jittered grid: even cover without rows.
        int n = Math.Max(1, (int)Math.Round(Chunk * Math.Sqrt(Density * density)));
        double step = (double)Chunk / n;
        for (int j = 0; j < n; j++)
        for (int i = 0; i < n; i++)
        {
            int hx = kx * 64 + i, hz = kz * 64 + j;
            double x = x0 + (i + Hash(hx, hz, 1)) * step, z = z0 + (j + Hash(hx, hz, 2)) * step;
            float h = TileBuilder.SurfaceHeight(gen, x, z);
            if (h < 0.7f) continue;
            float ex = TileBuilder.SurfaceHeight(gen, x + 0.7, z) - h, ez = TileBuilder.SurfaceHeight(gen, x, z + 0.7) - h;
            float slope = 1f - 0.7f / Mathf.Sqrt(0.49f + ex * ex + ez * ez);
            if (slope > 0.16f || gen.AtCaveMouth(x, z) || gen.InSettlement(x, z)) continue;
            gen.Materials(x, z, h, slope, w);
            float grass = w[0], forest = w[1], dry = w[2], jungle = w[7], bare = w[3] + w[4] + w[6];
            float thick = Patch(x, z, 9, 3) * 0.65f + Patch(x, z, 3.1, 4) * 0.35f, pick = Hash(hx, hz, 5);
            float green = grass + forest * 0.55f + jungle * 0.8f + dry * 0.75f;
            var plant = new Plant
            {
                X = (float)(x - x0), Y = h, Z = (float)(z - z0), Yaw = Hash(hx, hz, 6) * Mathf.Tau, Size = 0.75f + 0.5f * Hash(hx, hz, 7),
            };
            bool alive = grass + forest > 0.5f;
            if (Hash(hx, hz, 8) < 0.02f + 0.05f * (bare + w[5] * 0.5f)) plant.Kind = 3;
            else if (pick < green * Mathf.SmoothStep(0.26f, 0.7f, thick))
            {
                // Flowers stand together in patches of one colour or two.
                float bloom = Patch(x, z, 13, 9) * 0.7f + Patch(x, z, 4.3, 10) * 0.3f;
                bool flower = grass > 0.55f && bloom > 0.57f && Hash(hx, hz, 11) < (bloom - 0.49f) * 2.4f;
                plant.Kind = (byte)(flower ? 2 : dry > 0.5f || Hash(hx, hz, 12) < 0.16f + 0.3f * jungle ? 1 : 0);
                if (flower) plant.Flower = Math.Min(5, (int)(Patch(x, z, 21, 13) * 4.2f + Hash(hx, hz, 14) * 1.9f));
            }
            else continue;
            var c = new Color(0f, 0f, 0f);
            for (int k = 0; k < w.Length; k++) c += Layer[k] * w[k];
            plant.Ground = c;
            if (alive) plant.Flower += 0.5f;
            list.Add(plant);
        }
        return list.ToArray();
    }

    // ---------------------------------------------------------------- drawing

    void Build(Tile t, int kx, int kz)
    {
        t.Node?.QueueFree();
        t.Node = null;
        t.Shown = 0;
        if (t.Plants.Length == 0) return;
        double x0 = (double)kx * Chunk, z0 = (double)kz * Chunk;
        _taken.Clear();
        _view.Session?.Buildings?.Near(x0 + Chunk * 0.5, z0 + Chunk * 0.5, Chunk * 0.75 + 2, _near);
        foreach (var b in _near)
        {
            if (b.Level != 0) continue;
            foreach (var c in b.GetFootprint().Cells()) _taken.Add(c);
        }
        var lists = new List<Plant>[Kinds];
        foreach (var p in t.Plants)
        {
            // A tuft is wider than its foot: it also keeps off the edge of the next cell.
            double x = x0 + p.X, z = z0 + p.Z;
            const double r = 0.22;
            if (_taken.Count > 0 && (Taken(x - r, z - r) || Taken(x + r, z - r) || Taken(x - r, z + r) || Taken(x + r, z + r))) continue;
            (lists[p.Kind] ??= new()).Add(p);
            t.Shown++;
        }
        if (t.Shown == 0) return;
        t.Node = new Node3D { Name = $"Meadow{kx}_{kz}" };
        for (int k = 0; k < Kinds; k++)
        {
            if (lists[k] is not { } list) continue;
            var data = new float[list.Count * 16];
            for (int i = 0; i < list.Count; i++)
            {
                var p = list[i];
                float c = Mathf.Cos(p.Yaw) * p.Size, s = Mathf.Sin(p.Yaw) * p.Size;
                int o = i * 16;
                (data[o], data[o + 1], data[o + 2], data[o + 3]) = (c, 0f, s, p.X);
                (data[o + 4], data[o + 5], data[o + 6], data[o + 7]) = (0f, p.Size, 0f, p.Y);
                (data[o + 8], data[o + 9], data[o + 10], data[o + 11]) = (-s, 0f, c, p.Z);
                (data[o + 12], data[o + 13], data[o + 14], data[o + 15]) = (p.Ground.R, p.Ground.G, p.Ground.B, p.Flower);
            }
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = Meshes[k] ??= MakeMesh(k), InstanceCount = list.Count };
            mm.Buffer = data;
            t.Node.AddChild(new MultiMeshInstance3D { Multimesh = mm, MaterialOverride = _material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, ExtraCullMargin = KindHeight[k] });
        }
        Place(t.Node, kx, kz);
        AddChild(t.Node);
    }

    bool Taken(double x, double z) => _taken.Contains(((int)Math.Floor(x), (int)Math.Floor(z)));

    /// <summary>The four plants, from tapering bent blades; vertex colour: see meadow.gdshader.</summary>
    static Mesh MakeMesh(int kind)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        var rng = new Random(490 + kind);
        float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
        void V(Vector3 p, Vector3 n, float h, float blossom, float stone)
        {
            st.SetNormal(n);
            st.SetColor(new Color(h, blossom, stone));
            st.AddVertex(p);
        }
        void Blade(Vector3 foot, float yaw, float height, float width, float bend, float top = 1f)
        {
            var dir = new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw));
            var side = new Vector3(dir.Z, 0f, -dir.X) * width * 0.5f;
            Vector3 a = foot, b = foot + dir * bend * 0.32f + Vector3.Up * height * 0.55f, c = foot + dir * bend + Vector3.Up * height;
            foreach (var (p, h) in new[] { (a - side, 0f), (b - side * 0.8f, 0.55f * top), (a + side, 0f), (a + side, 0f), (b - side * 0.8f, 0.55f * top), (b + side * 0.8f, 0.55f * top), (b - side * 0.8f, 0.55f * top), (c, top), (b + side * 0.8f, 0.55f * top) })
                V(p, Vector3.Up, h, 0f, 0f);
        }
        void Tuft(int blades, float spread, float height, float width, float bend)
        {
            for (int i = 0; i < blades; i++)
            {
                float yaw = Mathf.Tau * (i + R(-0.35f, 0.35f)) / blades, r = spread * R(0.25f, 1f);
                float h = height * R(0.65f, 1.1f);
                Blade(new Vector3(Mathf.Sin(yaw) * r, -0.03f, Mathf.Cos(yaw) * r), yaw + R(-0.6f, 0.6f), h, width * R(0.8f, 1.2f), bend * R(0.5f, 1.3f), Mathf.Min(1f, h / height));
            }
        }
        switch (kind)
        {
            case 0: Tuft(10, 0.13f, 0.30f, 0.050f, 0.15f); break;
            case 1: Tuft(11, 0.15f, 0.50f, 0.044f, 0.21f); break;
            case 2:
                Tuft(4, 0.09f, 0.16f, 0.034f, 0.09f);
                for (int i = 0; i < 3; i++)
                {
                    float a = Mathf.Tau * i / 3 + R(-0.4f, 0.4f), r = R(0.06f, 0.16f), h = R(0.24f, 0.38f);
                    var foot = new Vector3(Mathf.Sin(a) * r, -0.02f, Mathf.Cos(a) * r);
                    var head = foot + new Vector3(Mathf.Sin(a) * 0.05f, h, Mathf.Cos(a) * 0.05f);
                    Blade(foot, a, h, 0.016f, 0.05f, 0.7f);
                    // A blossom: five petals around a darker heart, tilted a little outwards.
                    var tilt = new Vector3(Mathf.Sin(a) * 0.35f, 1f, Mathf.Cos(a) * 0.35f).Normalized();
                    var u = tilt.Cross(Vector3.Right).Normalized();
                    var v = tilt.Cross(u);
                    float size = R(0.060f, 0.080f);
                    for (int k = 0; k < 5; k++)
                    {
                        float b0 = Mathf.Tau * k / 5, bm = b0 + Mathf.Tau * 0.1f, b1 = b0 + Mathf.Tau * 0.2f;
                        Vector3 P(float b, float rr) => head + (u * Mathf.Cos(b) + v * Mathf.Sin(b)) * rr;
                        V(head, Vector3.Up, 1f, 1f, 0f);
                        V(P(b0, size * 0.62f), Vector3.Up, 0.8f, 1f, 0f);
                        V(P(bm, size) + tilt * 0.008f, Vector3.Up, 0.9f, 1f, 0f);
                        V(head, Vector3.Up, 1f, 1f, 0f);
                        V(P(bm, size) + tilt * 0.008f, Vector3.Up, 0.9f, 1f, 0f);
                        V(P(b1, size * 0.62f), Vector3.Up, 0.8f, 1f, 0f);
                    }
                }
                break;
            default: // a handful of pebbles, half sunk into the ground
                for (int i = 0; i < 4; i++)
                {
                    float a = i * 1.9f + R(0f, 0.8f), r = i == 0 ? 0f : R(0.13f, 0.26f), s = i == 0 ? R(0.10f, 0.13f) : R(0.035f, 0.075f);
                    var at = new Vector3(Mathf.Sin(a) * r, 0f, Mathf.Cos(a) * r);
                    const int sides = 6;
                    float turn = R(0f, 1f), squash = R(0.5f, 0.72f);
                    Vector3 P(int k, float rr, float y) => at + new Vector3(Mathf.Sin(turn + Mathf.Tau * k / sides) * rr * 1.15f, y, Mathf.Cos(turn + Mathf.Tau * k / sides) * rr);
                    void Tri(Vector3 p0, Vector3 p1, Vector3 p2)
                    {
                        var n = (p2 - p0).Cross(p1 - p0).Normalized();
                        if (n.Dot((p0 + p1 + p2) / 3f - at) < 0f) n = -n;
                        foreach (var p in new[] { p0, p1, p2 }) V(p, n, Mathf.Clamp(p.Y / 0.08f, 0f, 1f), 0f, 1f);
                    }
                    for (int k = 0; k < sides; k++)
                    {
                        Vector3 f0 = P(k, s, -0.03f), f1 = P(k + 1, s, -0.03f), m0 = P(k, s * 0.86f, s * squash * 0.7f), m1 = P(k + 1, s * 0.86f, s * squash * 0.7f), top = at + Vector3.Up * s * squash * 1.15f;
                        Tri(f0, m0, m1);
                        Tri(f0, m1, f1);
                        Tri(m0, top, m1);
                    }
                }
                break;
        }
        return st.Commit();
    }
}
