using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// 0.14 ramps in the 3D world: planned ramps (their site is still being built) show as a see-through ribbon
/// along the future surface; a finished ramp rebuilds the terrain tiles it touches (the ground itself then
/// shows it). The same ribbon is the build menu's preview (<see cref="Ribbon"/>).
/// </summary>
public partial class RampView : Node3D
{
    public static readonly Color PlannedColor = new(0.95f, 0.72f, 0.3f);
    public static readonly Color ValidColor = new(0.35f, 0.9f, 0.45f);
    public static readonly Color InvalidColor = new(0.95f, 0.3f, 0.25f);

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
        }
        foreach (var (id, e) in planned)
        {
            if (_shown.ContainsKey(id)) continue;
            var node = new MeshInstance3D { Name = $"Ramp_{id}", Mesh = Ribbon(e, PlannedColor), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            AddChild(node);
            _shown[id] = (node, e);
        }
        Place();
    }

    public override void _Process(double delta) => Place();

    /// <summary>Follows the floating origin.</summary>
    void Place()
    {
        if (_view == null) return;
        foreach (var (node, e) in _shown.Values) node.Position = new Vector3((float)(e.X0 - _view.OriginX), 0f, (float)(e.Z0 - _view.OriginZ));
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
