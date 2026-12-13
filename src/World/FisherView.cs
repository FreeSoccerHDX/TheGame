using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// 0.40 the fisher's jetties (agent F): one wooden jetty per finished fisher's hut with navigable water (FishingRules.SiteOf,
/// the same calculation as on the authority, from the generator's heights), also a pale one under the build preview. It
/// knows how high the deck is (UnitView: workers walk on it) and what the water there yields (building window, preview).
/// Child "Fishers" of the <see cref="WorldView"/>.
/// </summary>
public partial class FisherView : Node3D
{
    const float DrawDistance = 700f, DeckTop = 0.5f, Width = 1.3f;

    sealed class Jetty
    {
        public long Id;
        public int X, Z, Rotation, W;
        public FishingSite Site;
        public Node3D Node;
        public float FootTop;
    }

    WorldView _view;
    BuildingStore _store;
    WaterMap _water;
    readonly Dictionary<long, Jetty> _jetties = new();
    readonly Dictionary<(int, int, int), (FishingSite Site, string Problem, FishingYield Yield)> _spots = new();
    readonly Dictionary<long, (FishingYield Yield, double At, int Boats)> _yields = new();
    double _scan = 1;
    Node3D _ghost;
    (int, int, int, bool)? _ghostKey;
    int _ghostFrame;

    /// <summary>The view of the world shown now (windows, build menu).</summary>
    public static FisherView Current { get; private set; }

    public static FisherView For(WorldView view, BuildingStore store) => new() { Name = "Fishers", _view = view, _store = store };

    public override void _EnterTree() => Current = this;
    public override void _ExitTree() { if (Current == this) Current = null; }

    /// <summary>Water depths of this world for the picture and the texts (the authority has its own map).</summary>
    public WaterMap Water
    {
        get
        {
            var gen = _view.Generator;
            const double edge = 32; // as Main.BoatEdge
            return _water ??= new WaterMap((x, z) => gen.Height(x, z), (x, z) => gen.Caves?.InCave(x, z) == true)
            { Bounds = (gen.MinX + edge, gen.MinZ + edge, gen.MaxX - edge, gen.MaxZ - edge) };
        }
    }

    /// <summary>Jetties drawn now (tests).</summary>
    public int Count => _jetties.Values.Count(j => j.Node != null);

    /// <summary>Jetty and fishing spots of a hut, null = none (it fishes from the bank) or another building.</summary>
    public FishingSite SiteOf(Building b)
    {
        if (b?.Def != FoodRules.Fisher || _view?.Generator == null) return null;
        var f = b.GetFootprint();
        if (_jetties.TryGetValue(b.Id, out var j) && j.X == b.X && j.Z == b.Z && j.Rotation == b.Rotation && j.W == f.W) return j.Site;
        Drop(b.Id);
        var gen = _view.Generator;
        _jetties[b.Id] = j = new Jetty { Id = b.Id, X = b.X, Z = b.Z, Rotation = b.Rotation, W = f.W, Site = FishingRules.SiteOf(f, b.Rotation, Water, (x, z) => gen.Height(x, z), out _) };
        if (j.Site != null) j.FootTop = Mathf.Max(DeckTop, gen.Height(j.Site.FootX, j.Site.FootZ) + 0.06f);
        return j.Site;
    }

    /// <summary>The hut (also one of the build preview, id 0) has navigable water.</summary>
    public bool HasBoats(Building b) =>
        b?.Def == FoodRules.Fisher && (b.Id != 0 ? SiteOf(b) : Preview(BuildingDatabase.Get(b.Def), b.X, b.Z, b.Rotation).Site) != null;

    /// <summary>What one more or the existing boats of this hut bring now (kept for a few seconds).</summary>
    public FishingYield YieldOf(Building b)
    {
        if (SiteOf(b) is not { } site) return default;
        double now = _view.Session?.Changes?.Now ?? 0;
        int boats = Math.Max(1, UpgradeRules.WorkerSlots(b, BuildingDatabase.Get(b.Def)));
        if (_yields.TryGetValue(b.Id, out var y) && Math.Abs(now - y.At) < 20 && y.Boats == boats) return y.Yield;
        var yield = FishingRules.Expect(site, boats, s => FishingRules.UsedBy(_store.All, s.CellX, s.CellZ, now));
        _yields[b.Id] = (yield, now, boats);
        return yield;
    }

    /// <summary>Build preview: the site of a hut at this cell (null = not possible there, with the reason) and its yield.</summary>
    public (FishingSite Site, string Problem, FishingYield Yield) Preview(BuildingDef def, int x, int z, int rotation)
    {
        var key = (x, z, rotation);
        if (_spots.TryGetValue(key, out var known)) return known;
        if (_spots.Count > 400) _spots.Clear();
        var gen = _view.Generator;
        var site = FishingRules.SiteOf(Footprint.Of(def, x, z, rotation), rotation, Water, (px, pz) => gen.Height(px, pz), out string problem);
        double now = _view.Session?.Changes?.Now ?? 0;
        return _spots[key] = (site, problem, FishingRules.Expect(site, 1, s => FishingRules.UsedBy(_store.All, s.CellX, s.CellZ, now)));
    }

    /// <summary>Shows the jetty of the build preview this frame (it vanishes when nobody asks again).</summary>
    public void ShowPreview(BuildingDef def, int x, int z, int rotation, bool ok)
    {
        var site = Preview(def, x, z, rotation).Site;
        _ghostFrame = 3;
        var key = (x, z, rotation, ok);
        if (_ghostKey == key && _ghost != null)
        {
            _ghost.Visible = true;
            return;
        }
        _ghost?.QueueFree();
        _ghost = null;
        _ghostKey = key;
        if (site == null) return;
        _ghost = Build(site, Mathf.Max(DeckTop, _view.Generator.Height(site.FootX, site.FootZ) + 0.06f), new StandardMaterial3D
        {
            AlbedoColor = ok ? new Color(0.55f, 0.95f, 0.6f, 0.55f) : new Color(1f, 0.45f, 0.4f, 0.5f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Back,
        });
        AddChild(_ghost);
        Put(_ghost, site);
    }

    /// <summary>The jetty of the build preview is on the screen (tests).</summary>
    public bool PreviewShown => _ghost is { Visible: true };

    /// <summary>Height of the deck at a world position, null beside a jetty.</summary>
    public float? DeckAt(double x, double z)
    {
        foreach (var j in _jetties.Values)
        {
            if (j.Site is not { } s || j.Node == null) continue;
            double dx = x - s.FootX, dz = z - s.FootZ;
            if (Math.Abs(dx) > 30 || Math.Abs(dz) > 30) continue;
            double along = dx * s.DirX + dz * s.DirZ, side = Math.Abs(dz * s.DirX - dx * s.DirZ);
            if (side > Width * 0.5 + 0.15 || along < -0.3 || along > s.Length + 0.1) continue;
            return Top(j.FootTop, (float)along);
        }
        return null;
    }

    static float Top(float foot, float along) => Mathf.Lerp(foot, DeckTop, Mathf.Clamp(along / 2.5f, 0f, 1f));

    // ---------------------------------------------------------------- frame

    public override void _Process(double delta)
    {
        if (_view == null || _store == null) return;
        _scan += delta;
        if (_scan >= 0.4)
        {
            _scan = 0;
            Scan();
        }
        foreach (var j in _jetties.Values)
            if (j.Node != null)
            {
                Put(j.Node, j.Site);
                j.Node.Visible = new Vector2(j.Node.Position.X - _view.Rig.Focus.X, j.Node.Position.Z - _view.Rig.Focus.Z).Length() < DrawDistance;
            }
        if (_ghost == null) return;
        if (_ghostFrame-- <= 0) _ghost.Visible = false;
    }

    void Put(Node3D node, FishingSite site) => node.Position = new Vector3((float)(site.FootX - _view.OriginX), 0, (float)(site.FootZ - _view.OriginZ));

    void Scan()
    {
        foreach (var b in _store.All)
        {
            if (b.Def != FoodRules.Fisher) continue;
            var site = SiteOf(b);
            var j = _jetties[b.Id];
            if (site == null || b.Construction != null || j.Node != null) continue;
            j.Node = Build(site, j.FootTop, null);
            AddChild(j.Node);
        }
        if (_jetties.Count == 0) return;
        foreach (long id in _jetties.Keys.Where(id => _store.Get(id) == null).ToList())
        {
            Drop(id);
            _yields.Remove(id);
        }
    }

    void Drop(long id)
    {
        if (_jetties.Remove(id, out var j)) j.Node?.QueueFree();
    }

    // ---------------------------------------------------------------- model

    static readonly Color Plank = new(0.60f, 0.45f, 0.28f), PlankB = new(0.54f, 0.39f, 0.24f), Post = new(0.36f, 0.25f, 0.15f), Rope = new(0.78f, 0.70f, 0.50f), Net = new(0.45f, 0.52f, 0.42f);

    /// <summary>The jetty from its foot (origin, at water level) along the site's direction: planks, posts, a rail post with a rope, a hanging net.</summary>
    Node3D Build(FishingSite site, float footTop, Material ghost)
    {
        var root = new Node3D { Name = "Jetty", Rotation = new Vector3(0, BoatMotion.HeadingTo(site.DirX, site.DirZ), 0) };
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        float len = (float)site.Length;
        int i = 0;
        for (float at = 0.14f; at < len; at += 0.3f, i++)
            BoatModels.Box(st, new Vector3(0, Top(footTop, at) - 0.04f, -at), new Vector3(Width * (i % 5 == 2 ? 1.06f : 1f), 0.07f, 0.26f), i % 3 == 1 ? PlankB : Plank);
        foreach (int side in new[] { -1, 1 })
        {
            for (float at = 0.2f; at < len; at += 1f)
            {
                float a = Top(footTop, at), b = Top(footTop, Mathf.Min(len, at + 1f));
                BoatModels.Box(st, new Vector3(side * 0.45f, (a + b) * 0.5f - 0.14f, -Mathf.Min(len - 0.1f, at + 0.4f)), new Vector3(0.1f, 0.12f, 1.02f), Post);
            }
            for (float at = 1.2f; at < len + 0.6f; at += 2.1f)
            {
                float z = Mathf.Min(at, len - 0.15f), top = Top(footTop, z);
                float bottom = -Mathf.Min(3.5f, Water.DepthAt(site.FootX + site.DirX * z, site.FootZ + site.DirZ * z)) - 0.4f, up = top + (z > len - 2.4f ? 0.45f : 0.12f);
                BoatModels.Box(st, new Vector3(side * (Width * 0.5f + 0.05f), (up + bottom) * 0.5f, -z), new Vector3(0.14f, up - bottom, 0.14f), Post);
                if (z > len - 2.4f) BoatModels.Box(st, new Vector3(side * (Width * 0.5f + 0.05f), up - 0.14f, -z), new Vector3(0.19f, 0.08f, 0.19f), Rope);
            }
        }
        // A net drying on a frame at the start, a basket beside it.
        float ny = Top(footTop, 0.6f);
        foreach (float z in new[] { 0.35f, 1.85f }) BoatModels.Box(st, new Vector3(-Width * 0.5f + 0.06f, ny + 0.55f, -z), new Vector3(0.07f, 1.15f, 0.07f), Post);
        BoatModels.Box(st, new Vector3(-Width * 0.5f + 0.06f, ny + 1.08f, -1.1f), new Vector3(0.06f, 0.06f, 1.6f), Post);
        for (int k = 0; k < 7; k++) BoatModels.Box(st, new Vector3(-Width * 0.5f + 0.06f, ny + 0.72f, -0.45f - k * 0.21f), new Vector3(0.015f, 0.7f, 0.025f), Net);
        for (int k = 0; k < 4; k++) BoatModels.Box(st, new Vector3(-Width * 0.5f + 0.06f, ny + 0.45f + k * 0.18f, -1.1f), new Vector3(0.015f, 0.025f, 1.4f), Net);
        st.GenerateNormals();
        root.AddChild(new MeshInstance3D
        {
            Name = "Planks", Mesh = st.Commit(), MaterialOverride = ghost ?? BoatModels.Material(),
            CastShadow = ghost != null ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On,
        });
        return root;
    }

    // ---------------------------------------------------------------- texts

    /// <summary>Building window: boats out and at the jetty, then what the water yields (null = not a fisher's hut).</summary>
    public string StatusText(Building b)
    {
        if (b?.Def != FoodRules.Fisher) return null;
        double now = _view.Session?.Changes?.Now ?? 0;
        if (SiteOf(b) == null) return $"{FoodRules.StatusText(b, now)}\n{FishingRules.TextBank}";
        int boats = 0, away = 0;
        foreach (var o in _view.Session?.Boats?.OfHome(b.Id) ?? Enumerable.Empty<Boat>())
        {
            if (o.Kind != BoatRules.Fishing) continue;
            boats++;
            if (o.Task != FishingTask.Moored) away++;
        }
        string text = boats == 0 ? "Boote werden gebaut" : away == 0 ? (boats == 1 ? "Das Boot liegt am Steg" : $"{boats} Boote liegen am Steg") : $"Boote draußen: {away} von {boats}";
        return $"{text}\n{FishingRules.Text(YieldOf(b), rate: true)}";
    }
}
