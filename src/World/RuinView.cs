using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// Ruins of destroyed buildings (BuildingStore.Ruins): scorched ground, the burnt lower part of the old model, fallen
/// beams and rubble. A fresh ruin burns for a while (RuinRules.BurnSeconds). Also draws fire and smoke on badly damaged
/// buildings, so danger is seen before anything falls. Only view; nothing here blocks or is simulated.
/// </summary>
public partial class RuinView : Node3D
{
    public const double ShowRange = 160, HideRange = 190;
    /// <summary>Damaged buildings smoke below this health and burn below the second one (DefenseRules.WreckedShare: out of order).</summary>
    const float SmokeBelow = 0.5f, FireBelow = 0.25f;
    const double DamageRange = 90;
    const int MaxFires = 14;

    WorldView _view;
    BuildingStore _store;
    readonly Dictionary<long, (Node3D Root, double X, double Z)> _shown = new();
    readonly Dictionary<long, double> _burning = new();
    readonly Dictionary<long, (Node3D Fx, int Stage)> _damage = new();
    double _time, _scan;

    /// <summary>Ruins shown, burning ones, damaged buildings with smoke or fire (tests).</summary>
    public int ShownCount => _shown.Count;
    public int BurningCount => _burning.Count;
    public int DamageFires => _damage.Count;

    public static RuinView For(WorldView view, WorldSession session) => new() { Name = "Ruins", _view = view, _store = session?.Buildings };

    public override void _Ready()
    {
        if (_store != null) _store.Ruins.Changed += OnRuin;
    }

    public override void _ExitTree()
    {
        if (_store != null) _store.Ruins.Changed -= OnRuin;
    }

    void OnRuin(Ruin r, bool added)
    {
        Remove(r.Id);
        if (!added) _burning.Remove(r.Id);
    }

    /// <summary>A ruin that just came about burns from now on.</summary>
    public void Ignite(long id)
    {
        _burning[id] = _time + RuinRules.BurnSeconds;
        Remove(id);
    }

    void Remove(long id)
    {
        if (_shown.Remove(id, out var s)) s.Root.QueueFree();
    }

    public override void _Process(double delta)
    {
        if (_view == null || _store == null) return;
        _time += delta;
        foreach (var (root, x, z) in _shown.Values) root.Position = new Vector3((float)(x - _view.OriginX), root.Position.Y, (float)(z - _view.OriginZ));
        _scan -= delta;
        if (_scan > 0) return;
        _scan = 0.25;
        double fx = _view.FocusWorldX, fz = _view.FocusWorldZ;
        foreach (var r in _store.Ruins.All)
        {
            var f = r.Footprint;
            double d = Math.Sqrt((f.CenterX - fx) * (f.CenterX - fx) + (f.CenterZ - fz) * (f.CenterZ - fz));
            bool shown = _shown.ContainsKey(r.Id);
            if (!shown && d < ShowRange) Build(r, f);
            else if (shown && d > HideRange) Remove(r.Id);
        }
        foreach (long id in _burning.Where(kv => kv.Value <= _time).Select(kv => kv.Key).ToList())
        {
            _burning.Remove(id);
            Remove(id); // built again without the fire
        }
        ShowDamage(fx, fz);
    }

    void ShowDamage(double fx, double fz)
    {
        var want = new HashSet<long>();
        foreach (var b in _store.Near(fx, fz, DamageRange))
        {
            if (b.Construction != null || b.Damage < 1f || want.Count >= MaxFires) continue;
            var def = BuildingDatabase.Get(b.Def);
            if (def == null || DefenseRules.IsWall(def) || DefenseRules.IsGate(def)) continue;
            float left = DefenseRules.Fraction(b);
            if (left >= SmokeBelow) continue;
            want.Add(b.Id);
            int stage = left < FireBelow ? 2 : 1;
            var f = b.GetFootprint(def);
            if (_damage.TryGetValue(b.Id, out var had) && had.Stage != stage)
            {
                had.Fx.QueueFree();
                _damage.Remove(b.Id);
                had = default;
            }
            if (had.Fx == null)
            {
                var fx3 = new Node3D { Name = $"Burn{b.Id}" };
                AddChild(fx3);
                float size = Mathf.Min(f.W, f.D);
                fx3.AddChild(Smoke(size * 0.3f, stage == 2 ? 14 : 9));
                if (stage == 2) fx3.AddChild(Flames(size * 0.28f, 18));
                _damage[b.Id] = had = (fx3, stage);
            }
            had.Fx.Position = new Vector3((float)(f.CenterX - _view.OriginX), Ground(f) + def.Height * 0.65f, (float)(f.CenterZ - _view.OriginZ));
        }
        foreach (long id in _damage.Keys.Where(k => !want.Contains(k)).ToList())
            if (_damage.Remove(id, out var gone)) gone.Fx.QueueFree();
    }

    float Ground(Footprint f)
    {
        float H(double x, double z) => Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, x, z), 0f);
        return new[] { H(f.CenterX, f.CenterZ), H(f.X0, f.Z0), H(f.X1, f.Z0), H(f.X0, f.Z1), H(f.X1, f.Z1) }.Min();
    }

    // ---------------------------------------------------------------- the model

    static readonly Color Ash = new(0.17f, 0.15f, 0.14f), Char = new(0.13f, 0.1f, 0.085f), Beam = new(0.2f, 0.14f, 0.1f), Stone = new(0.38f, 0.36f, 0.34f);

    void Build(Ruin r, Footprint f)
    {
        var def = BuildingDatabase.Get(r.Of.Def);
        var root = new Node3D { Name = $"Ruin{r.Id}", Position = new Vector3((float)(f.CenterX - _view.OriginX), Ground(f), (float)(f.CenterZ - _view.OriginZ)) };
        AddChild(root);
        _shown[r.Id] = (root, f.CenterX, f.CenterZ);
        var rng = new Random(unchecked((int)r.Id * 7919 + r.Of.X * 31 + r.Of.Z));
        float w = f.W, d = f.D;
        // Scorched ground: overlapping flat discs, so the outline is no rectangle.
        for (int i = 0; i < 7; i++)
        {
            float rad = Mathf.Min(w, d) * (i == 0 ? 0.55f : 0.22f + 0.12f * (float)rng.NextDouble());
            double a = i * Math.Tau / 6;
            float px = i == 0 ? 0f : (float)Math.Cos(a) * w * 0.34f, pz = i == 0 ? 0f : (float)Math.Sin(a) * d * 0.34f;
            Add(root, new CylinderMesh { TopRadius = rad, BottomRadius = rad, Height = 0.05f, RadialSegments = 12, Rings = 1 }, i % 2 == 0 ? Ash : Char, new Vector3(px, 0.04f + i * 0.004f, pz), Vector3.Zero);
        }
        // Burnt walls: pieces of different height along the edge, with gaps.
        float t = 0.22f;
        for (int side = 0; side < 4; side++)
        {
            bool alongX = side < 2;
            float len = (alongX ? w : d) - 0.8f, off = ((alongX ? d : w) - 0.8f) * 0.5f * (side % 2 == 0 ? -1 : 1);
            int n = Math.Max(2, (int)(len / 0.8f));
            for (int i = 0; i < n; i++)
            {
                if (rng.NextDouble() < 0.28) continue;
                float h = 0.35f + (float)rng.NextDouble() * (i == 0 || i == n - 1 ? 1.5f : 0.8f), at = -len * 0.5f + (i + 0.5f) * len / n, size = len / n * 0.98f;
                Add(root, new BoxMesh { Size = alongX ? new Vector3(size, h, t) : new Vector3(t, h, size) }, rng.NextDouble() < 0.35 ? Stone.Darkened(0.35f) : Char,
                    alongX ? new Vector3(at, h * 0.5f, off) : new Vector3(off, h * 0.5f, at), Vector3.Zero);
            }
        }
        // Fallen beams and rubble inside.
        int beams = 2 + (int)(w * d / 8f);
        for (int i = 0; i < beams; i++)
        {
            float len = Mathf.Min(w, d) * (0.5f + 0.35f * (float)rng.NextDouble());
            Add(root, new BoxMesh { Size = new Vector3(0.18f, 0.18f, len) }, i % 3 == 0 ? Char : Beam,
                new Vector3(((float)rng.NextDouble() - 0.5f) * w * 0.5f, 0.35f + 0.15f * i / beams, ((float)rng.NextDouble() - 0.5f) * d * 0.4f),
                new Vector3(-0.12f - 0.5f * (float)rng.NextDouble(), (float)(rng.NextDouble() * Math.Tau), 0.1f));
        }
        for (int i = 0; i < beams * 3; i++)
        {
            float s = 0.16f + 0.28f * (float)rng.NextDouble();
            Add(root, new BoxMesh { Size = new Vector3(s * 1.3f, s * 0.7f, s) }, rng.NextDouble() < 0.5 ? Stone : Char,
                new Vector3(((float)rng.NextDouble() - 0.5f) * w * 0.8f, s * 0.3f, ((float)rng.NextDouble() - 0.5f) * d * 0.8f), new Vector3(0.1f, (float)(rng.NextDouble() * 6), 0.15f));
        }
        if (_burning.ContainsKey(r.Id))
        {
            float size = Mathf.Min(w, d);
            var flames = Flames(size * 0.36f, 36);
            var smoke = Smoke(size * 0.36f, 20);
            flames.Position = smoke.Position = new Vector3(0f, 0.4f, 0f);
            root.AddChild(flames);
            root.AddChild(smoke);
        }
    }

    static readonly Dictionary<Color, StandardMaterial3D> Mats = new();

    static void Add(Node3D root, Mesh mesh, Color c, Vector3 pos, Vector3 rot)
    {
        if (!Mats.TryGetValue(c, out var m)) Mats[c] = m = new StandardMaterial3D { AlbedoColor = c, Roughness = 1f };
        root.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = m, Position = pos, Rotation = rot });
    }

    // ---------------------------------------------------------------- fire and smoke

    static Mesh _puff, _flame;

    static Mesh Quad(ref Mesh mesh, float size, bool glow)
    {
        if (mesh != null) return mesh;
        var g = new Gradient { Colors = new[] { new Color(1, 1, 1, 1), new Color(1, 1, 1, 0.55f), new Color(1, 1, 1, 0) }, Offsets = new[] { 0f, 0.45f, 1f } };
        var tex = new GradientTexture2D { Gradient = g, Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(1f, 0.5f), Width = 32, Height = 32 };
        return mesh = new QuadMesh
        {
            Size = new Vector2(size, size),
            Material = new StandardMaterial3D
            {
                AlbedoTexture = tex, VertexColorUseAsAlbedo = true, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles, BlendMode = glow ? BaseMaterial3D.BlendModeEnum.Add : BaseMaterial3D.BlendModeEnum.Mix, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            },
        };
    }

    static CpuParticles3D Smoke(float radius, int amount) => new()
    {
        Name = "Smoke", Mesh = Quad(ref _puff, 1.1f, false), Amount = amount, Lifetime = 3.2, Preprocess = 2,
        EmissionShape = CpuParticles3D.EmissionShapeEnum.Sphere, EmissionSphereRadius = Math.Max(0.2f, radius), Direction = Vector3.Up, Spread = 14, Gravity = new Vector3(0.25f, 0.5f, 0f),
        InitialVelocityMin = 0.7f, InitialVelocityMax = 1.3f, ScaleAmountMin = 0.8f, ScaleAmountMax = 1.6f, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        ColorRamp = new Gradient { Colors = new[] { new Color(0.16f, 0.15f, 0.14f, 0f), new Color(0.2f, 0.19f, 0.18f, 0.6f), new Color(0.35f, 0.34f, 0.33f, 0f) }, Offsets = new[] { 0f, 0.25f, 1f } },
    };

    static CpuParticles3D Flames(float radius, int amount) => new()
    {
        Name = "Flames", Mesh = Quad(ref _flame, 0.75f, true), Amount = amount, Lifetime = 0.8, Preprocess = 1,
        EmissionShape = CpuParticles3D.EmissionShapeEnum.Sphere, EmissionSphereRadius = Math.Max(0.2f, radius), Direction = Vector3.Up, Spread = 10, Gravity = new Vector3(0f, 1.6f, 0f),
        InitialVelocityMin = 0.6f, InitialVelocityMax = 1.5f, ScaleAmountMin = 0.6f, ScaleAmountMax = 1.4f, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        ColorRamp = new Gradient { Colors = new[] { new Color(1f, 0.75f, 0.25f, 0f), new Color(1f, 0.55f, 0.15f, 0.9f), new Color(0.7f, 0.12f, 0.03f, 0f) }, Offsets = new[] { 0f, 0.3f, 1f } },
    };

    // ---------------------------------------------------------------- picking

    /// <summary>The ruin under a screen position, or null.</summary>
    public Ruin Pick(Vector2 screen)
    {
        var cam = _view?.Rig?.Camera;
        if (cam == null || _store == null || _shown.Count == 0) return null;
        Vector3 o = cam.ProjectRayOrigin(screen), d = cam.ProjectRayNormal(screen);
        Ruin best = null;
        float bestT = float.MaxValue;
        foreach (var (id, s) in _shown)
        {
            if (_store.Ruins.Get(id) is not { } r || !ConquestView.Hit(_view, o, d, r.Footprint, s.Root.Position.Y, 1.2f, out float t) || t >= bestT) continue;
            (best, bestT) = (r, t);
        }
        return best;
    }
}
