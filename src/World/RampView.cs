using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// 0.14 ramps in the 3D world: planned ramps (their site is still being built) show as a see-through ribbon
/// along the future surface; a finished ramp rebuilds the terrain tiles it touches (the ground itself then
/// shows it). The same ribbon is the build menu's preview (<see cref="Ribbon"/>).
/// </summary>
public partial class RampView : Node3D
{
    public static readonly Color PlannedColor = new(0.95f, 0.72f, 0.3f);
    public static Color ValidColor => UI.MapPaint.Good; // 0.49: blue and orange with the colour help
    public static Color InvalidColor => UI.MapPaint.Bad;
    /// <summary>0.37: allowed but steep (preview).</summary>
    public static Color SteepColor => Game.MapColors.ColorHelp ? UI.MapPaint.Careful : new Color(0.98f, 0.82f, 0.25f);

    WorldView _view;
    TerrainEditStore _store;
    readonly Dictionary<long, (MeshInstance3D Node, TerrainEdit Edit)> _shown = new();

    /// <summary>Planned ramps shown (tests).</summary>
    public int ShownCount => _shown.Count;
    /// <summary>Areas sent to the terrain for rebuilding (tests).</summary>
    public int RebuildRequests { get; private set; }

    public void Bind(WorldView view, TerrainEditStore store)
    {
        Unsubscribe();
        _view = view;
        _store = store;
        if (_store != null) _store.Changed += OnChanged;
        Refresh();
    }

    public override void _ExitTree() => Unsubscribe();

    void Unsubscribe()
    {
        if (_store != null) _store.Changed -= OnChanged;
        _store = null;
    }

    void OnChanged(TerrainEdit edit, bool heights)
    {
        if (!IsInstanceValid(this) || _view == null || !IsInstanceValid(_view)) return;
        if (heights) _pavingStale = true; // 0.37
        if (heights && edit != null && _view.Terrain != null)
        {
            var (x0, z0, x1, z1) = RampRules.Bounds(edit);
            _view.Terrain.RebuildArea(x0, z0, x1, z1);
            RebuildRequests++;
        }
        Refresh();
    }

    /// <summary>Shows a ribbon for every planned ramp, drops those of finished or removed ones.</summary>
    void Refresh()
    {
        var planned = new Dictionary<long, TerrainEdit>();
        foreach (var e in _store?.All ?? new List<TerrainEdit>())
            if (!e.Done) planned[e.Id] = e;
        foreach (var id in new List<long>(_shown.Keys))
        {
            if (planned.TryGetValue(id, out var e) && ReferenceEquals(e, _shown[id].Edit)) continue;
            _shown[id].Node.QueueFree();
            _shown.Remove(id);
            _dugShown.Remove(id);
        }
        foreach (var (id, e) in planned)
        {
            if (_shown.ContainsKey(id)) continue;
            if (PadRules.IsPad(e)) // 0.37: a planned levelling shows its target plate (RampViewWays.cs)
            {
                var plate = new MeshInstance3D { Name = $"Level_{id}", Mesh = Plate(e, PlannedColor), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                AddChild(plate);
                _shown[id] = (plate, e);
                continue;
            }
            var node = new MeshInstance3D { Name = $"Ramp_{id}", Mesh = Ribbon(e, PlannedColor), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            // 0.31: the dig site along the whole corridor: pegs with a cord on both edges and the dug strip that grows
            // from the bottom with the site's progress (the 2×2 site itself stands on the corridor's foot).
            if (_view?.Generator is { } gen)
            {
                Func<double, double, float> ground = (x, z) => gen.Height(x, z);
                node.AddChild(new MeshInstance3D { Name = "Pegs", Mesh = Pegs(e, ground) });
                node.AddChild(new MeshInstance3D { Name = "Dug", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            }
            AddChild(node);
            _shown[id] = (node, e);
        }
        Place();
    }

    public override void _Process(double delta)
    {
        Place();
        PlacePaving(); // 0.37: finished stone ramps (RampViewWays.cs)
        _worksTimer -= delta;
        if (_worksTimer > 0) return;
        _worksTimer = 0.25;
        UpdateDug();
    }

    /// <summary>Follows the floating origin.</summary>
    void Place()
    {
        if (_view == null) return;
        foreach (var (node, e) in _shown.Values) node.Position = new Vector3((float)(e.X0 - _view.OriginX), 0f, (float)(e.Z0 - _view.OriginZ));
    }

    // ---------------------------------------------------------------- 0.31 dig site on the corridor

    readonly Dictionary<long, float> _dugShown = new();
    double _worksTimer;

    /// <summary>Share of the corridor shown as dug for a planned ramp (its site's progress; tests), or -1.</summary>
    public float DugShown(long id) => _dugShown.TryGetValue(id, out var f) ? f : -1f;

    /// <summary>Planned ramps showing pegs along their corridor (tests).</summary>
    public int PegsShown
    {
        get
        {
            int n = 0;
            foreach (var (node, _) in _shown.Values) if (node.GetNodeOrNull<MeshInstance3D>("Pegs")?.Mesh != null) n++;
            return n;
        }
    }

    void UpdateDug()
    {
        var buildings = _view?.Session?.Buildings;
        var gen = _view?.Generator;
        if (buildings == null || gen == null) return;
        foreach (var (id, (node, e)) in _shown)
        {
            if (node.GetNodeOrNull<MeshInstance3D>("Dug") is not { } dug) continue;
            var site = buildings.Get(e.Site);
            float progress = site == null ? 0f : VillageRules.Progress(site);
            float shown = _dugShown.TryGetValue(id, out var f) ? f : -1f;
            if (Math.Abs(progress - shown) < 0.02f && !(progress >= 1f && shown < 1f)) continue;
            _dugShown[id] = progress;
            dug.Mesh = progress <= 0.005f ? null : DugStrip(e, progress, (x, z) => gen.Height(x, z));
        }
    }

    /// <summary>0.37: drops the static materials (Main._ExitTree; otherwise leak warnings at exit).</summary>
    public static void Release()
    {
        _worksMaterial = null;
        _material = null;
    }

    static StandardMaterial3D _worksMaterial;

    static StandardMaterial3D WorksMaterial => _worksMaterial ??= new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.95f, CullMode = BaseMaterial3D.CullModeEnum.Disabled };

    static readonly Color Earth = new(0.42f, 0.31f, 0.2f), EarthLight = new(0.52f, 0.4f, 0.27f), PegColor = new(0.72f, 0.55f, 0.34f), CordColor = new(0.9f, 0.86f, 0.72f);

    /// <summary>The surface the works lie on: the ground now, or the ramp's future surface where it is filled up.</summary>
    static float WorksHeight(TerrainEdit e, double t, double x, double z, Func<double, double, float> ground) =>
        Math.Max(ground(x, z), RampRules.Profile(e, t));

    /// <summary>Freshly dug earth from the bottom end up to <paramref name="progress"/> of the corridor (relative to X0, Z0).</summary>
    public static ArrayMesh DugStrip(TerrainEdit e, float progress, Func<double, double, float> ground)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetMaterial(WorksMaterial);
        double len = e.Length;
        if (len < 0.05) return st.Commit();
        double ux = (e.X1 - e.X0) / len, uz = (e.Z1 - e.Z0) / len;
        double half = e.Width * 0.5 - 0.25, end = len * Math.Clamp(progress, 0f, 1f);
        int nt = Math.Max(1, (int)Math.Ceiling(end / 0.8)), ns = 4;
        Vector3 P(double t, double s)
        {
            double x = e.X0 + ux * t - uz * s, z = e.Z0 + uz * t + ux * s;
            return new Vector3((float)(ux * t - uz * s), WorksHeight(e, t, x, z, ground) + 0.06f, (float)(uz * t + ux * s));
        }
        for (int i = 0; i < nt; i++)
        for (int j = 0; j < ns; j++)
        {
            double t0 = end * i / nt, t1 = end * (i + 1) / nt, s0 = -half + 2 * half * j / ns, s1 = -half + 2 * half * (j + 1) / ns;
            var a = P(t0, s0);
            var b = P(t1, s0);
            var c = P(t1, s1);
            var d = P(t0, s1);
            st.SetColor((i + j) % 3 == 0 ? EarthLight : Earth);
            st.SetNormal(Vector3.Up);
            st.AddVertex(a);
            st.AddVertex(c);
            st.AddVertex(b);
            st.AddVertex(a);
            st.AddVertex(d);
            st.AddVertex(c);
        }
        return st.Commit();
    }

    /// <summary>Pegs every 2 m on both edges of the corridor with a cord between them (relative to X0, Z0).</summary>
    public static ArrayMesh Pegs(TerrainEdit e, Func<double, double, float> ground)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetMaterial(WorksMaterial);
        double len = e.Length;
        if (len < 0.05) return st.Commit();
        double ux = (e.X1 - e.X0) / len, uz = (e.Z1 - e.Z0) / len;
        double half = e.Width * 0.5;
        int n = Math.Max(1, (int)Math.Round(len / 2));
        foreach (double side in new[] { -half, half })
        {
            Vector3? last = null;
            for (int i = 0; i <= n; i++)
            {
                double t = len * i / n;
                double x = e.X0 + ux * t - uz * side, z = e.Z0 + uz * t + ux * side;
                float g = ground(x, z);
                var foot = new Vector3((float)(ux * t - uz * side), g, (float)(uz * t + ux * side));
                AddBox(st, new Transform3D(Basis.Identity, foot + new Vector3(0, 0.3f, 0)), new Vector3(0.07f, 0.75f, 0.07f), PegColor);
                var top = foot + new Vector3(0, 0.55f, 0);
                if (last is { } l && (top - l).Length() > 0.05f)
                {
                    var dir = (top - l).Normalized();
                    var basis = Basis.LookingAt(dir, Mathf.Abs(dir.Y) > 0.95f ? Vector3.Right : Vector3.Up);
                    AddBox(st, new Transform3D(basis, (top + l) * 0.5f), new Vector3(0.02f, 0.02f, (top - l).Length()), CordColor);
                }
                last = top;
            }
        }
        return st.Commit();
    }

    static void AddBox(SurfaceTool st, Transform3D xf, Vector3 size, Color c)
    {
        var h = size * 0.5f;
        Vector3[] n = { Vector3.Right, Vector3.Left, Vector3.Up, Vector3.Down, Vector3.Back, Vector3.Forward };
        foreach (var normal in n)
        {
            // Two axes across the face.
            var u = Mathf.Abs(normal.Y) > 0.5f ? Vector3.Right : Vector3.Up;
            var v = normal.Cross(u);
            var centre = normal * h;
            Vector3 Corner(float a, float b) => xf * (centre + u * h * a + v * h * b);
            var p0 = Corner(-1, -1);
            var p1 = Corner(1, -1);
            var p2 = Corner(1, 1);
            var p3 = Corner(-1, 1);
            st.SetColor(c);
            st.SetNormal((xf.Basis * normal).Normalized());
            st.AddVertex(p0);
            st.AddVertex(p2);
            st.AddVertex(p1);
            st.AddVertex(p0);
            st.AddVertex(p3);
            st.AddVertex(p2);
        }
    }

    /// <summary>
    /// 0.31: the 2×2 construction site of a ramp (it stands on the corridor's foot, the works along the corridor come
    /// from the ramp view): a heap of dug earth that grows with the progress (VillageModels.SetProgress), a barrow,
    /// a shovel and a pick stuck in the ground, a few planks.
    /// </summary>
    public static Node3D SiteModel(BuildingDef def, float progress)
    {
        var root = new Node3D { Name = VillageModels.SiteName };
        void Box(Vector3 size, Color c, Vector3 pos, Vector3? rot = null)
        {
            var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = new StandardMaterial3D { AlbedoColor = c, Roughness = 0.95f }, Position = pos };
            if (rot is { } r) mi.RotationDegrees = r;
            root.AddChild(mi);
        }
        Box(new Vector3(1.9f, 0.08f, 1.9f), Earth, new Vector3(0, 0.04f, 0)); // 0.40: above the contact shadow
        // The barrow: a tub on a wheel with two handles.
        Box(new Vector3(0.55f, 0.28f, 0.8f), new Color(0.45f, 0.3f, 0.18f), new Vector3(0.55f, 0.36f, -0.35f), new Vector3(-6, 20, 0));
        Box(new Vector3(0.06f, 0.06f, 0.7f), PegColor, new Vector3(0.4f, 0.3f, 0.2f), new Vector3(-10, 20, 0));
        Box(new Vector3(0.06f, 0.06f, 0.7f), PegColor, new Vector3(0.75f, 0.3f, 0.07f), new Vector3(-10, 20, 0));
        Box(new Vector3(0.08f, 0.3f, 0.3f), new Color(0.25f, 0.2f, 0.15f), new Vector3(0.43f, 0.15f, -0.72f), new Vector3(0, 20, 0));
        // Shovel and pick stuck in the earth.
        Box(new Vector3(0.05f, 1.1f, 0.05f), PegColor, new Vector3(-0.55f, 0.55f, 0.45f), new Vector3(12, 0, -8));
        Box(new Vector3(0.22f, 0.26f, 0.03f), new Color(0.3f, 0.3f, 0.32f), new Vector3(-0.6f, 0.1f, 0.45f), new Vector3(12, 0, -8));
        Box(new Vector3(0.05f, 0.9f, 0.05f), PegColor, new Vector3(-0.2f, 0.45f, 0.7f), new Vector3(-15, 0, 10));
        Box(new Vector3(0.5f, 0.05f, 0.05f), new Color(0.3f, 0.3f, 0.32f), new Vector3(-0.28f, 0.88f, 0.82f), new Vector3(-15, 0, 10));
        // A few planks to shore up the cut.
        for (int i = 0; i < 3; i++)
            Box(new Vector3(1.1f, 0.05f, 0.2f), new Color(0.62f, 0.45f, 0.27f), new Vector3(-0.35f, 0.108f + i * 0.055f, -0.55f), new Vector3(0, -25 + i * 8, 0));
        // The heap of earth (grows with the progress).
        var heap = new MeshInstance3D
        {
            Name = "Progress",
            Mesh = new SphereMesh { Radius = 0.7f, Height = 1f, RadialSegments = 10, Rings = 5, IsHemisphere = false },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = EarthLight, Roughness = 1f },
        };
        heap.SetMeta("height", 0.9f);
        root.AddChild(heap);
        VillageModels.SetProgress(root, progress);
        return root;
    }

    static StandardMaterial3D _material;

    static StandardMaterial3D Material => _material ??= new StandardMaterial3D
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        VertexColorUseAsAlbedo = true,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        NoDepthTest = true,
        RenderPriority = 2,
    };

    /// <summary>
    /// The ramp's future surface as a see-through ribbon in coordinates relative to its bottom end (X0, Z0):
    /// a light strip, solid edges and a cross line every 2 m, all following the even rise of the ramp.
    /// </summary>
    public static ArrayMesh Ribbon(TerrainEdit e, Color color)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetMaterial(Material);
        double len = e.Length;
        if (len < 0.05)
        {
            // Only the start point so far: a small square marker.
            Quad(st, e, -0.6, 0.6, -0.6, 0.6, new Color(color, 0.9f));
            return st.Commit();
        }
        float half = e.Width * 0.5f;
        int n = Math.Max(1, (int)Math.Ceiling(len));
        for (int i = 0; i < n; i++)
        {
            double t0 = len * i / n, t1 = len * (i + 1) / n;
            Quad(st, e, t0, t1, -half, half, new Color(color, 0.3f));
            Quad(st, e, t0, t1, -half, -half + 0.18, new Color(color, 0.95f));
            Quad(st, e, t0, t1, half - 0.18, half, new Color(color, 0.95f));
        }
        for (double t = 0; t <= len + 1e-6; t += 2)
            Quad(st, e, Math.Max(0, t - 0.06), Math.Min(len, t + 0.06), -half, half, new Color(color, 0.7f));
        return st.Commit();
    }

    /// <summary>A quad over [t0, t1] along and [s0, s1] across the ramp, on its profile (+ a few cm).</summary>
    static void Quad(SurfaceTool st, TerrainEdit e, double t0, double t1, double s0, double s1, Color c)
    {
        double len = Math.Max(e.Length, 1e-6);
        double ux = e.Length < 1e-6 ? 0 : (e.X1 - e.X0) / len, uz = e.Length < 1e-6 ? 1 : (e.Z1 - e.Z0) / len;
        Vector3 P(double t, double s) => new((float)(ux * t - uz * s), RampRules.Profile(e, t) + 0.08f, (float)(uz * t + ux * s));
        var a = P(t0, s0);
        var b = P(t1, s0);
        var cc = P(t1, s1);
        var d = P(t0, s1);
        st.SetColor(c);
        st.AddVertex(a);
        st.AddVertex(b);
        st.AddVertex(cc);
        st.AddVertex(a);
        st.AddVertex(cc);
        st.AddVertex(d);
    }
}
