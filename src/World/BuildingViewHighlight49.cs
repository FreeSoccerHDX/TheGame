using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.49 building under the mouse: the outline trees and rocks have (SelectionHighlight: stencil mask, thin line, faint halo)
// instead of a yellow glass box. Every opaque mesh of the building gets a welded copy that follows it (sails turn with
// their outline); the copies are made beside the game loop once per mesh and kept. Paths and fields only get a rim on the
// ground.
public partial class BuildingView
{
    static readonly Color UseColor = new(1.0f, 0.9f, 0.64f), RemoveColor = new(1.0f, 0.2f, 0.12f);
    const float UseTint = 0.035f, RemoveTint = 0.42f;
    /// <summary>Flat things: a rim on the ground instead of an outline (m).</summary>
    const float FlatHeight = 0.35f;
    /// <summary>Welded meshes kept.</summary>
    const int MaxWelded = 400;

    sealed class Welded
    {
        public Task<(Vector3[] Vertices, Vector3[] Normals, int[] Indices)> Work;
        public ArrayMesh Mesh;
        public bool Done;
    }

    static readonly Dictionary<ulong, Welded> _welded = new();
    readonly List<(MeshInstance3D Source, MeshInstance3D Copy, Welded Mesh)> _outlined = new();
    readonly List<MeshInstance3D> _outlineNodes = new();
    Node3D _outlineRoot;
    ShaderMaterial _outlineTint, _outlineMask, _outlineLine, _outlineHalo, _rimMaterial;
    MeshInstance3D _rim;
    long _outlineOf;
    ulong _outlineModel;
    float _outlineTime;

    /// <summary>Meshes drawn with an outline now, and the rim on the ground is shown (tests).</summary>
    public int OutlinedParts
    {
        get
        {
            int n = 0;
            if (_outlineRoot is not { Visible: true }) return 0;
            foreach (var (_, copy, _) in _outlined)
                if (copy.Visible) n++;
            return n;
        }
    }
    public bool GroundRimShown => _rim is { Visible: true };

    /// <summary>Outlines a building (hover or the use target); <paramref name="remove"/> = red (tear-down mode). Null hides it.</summary>
    public void SetHighlight(Building building, bool remove)
    {
        if (building?.Id != _highlighted?.Id) _outlineTime = 0f;
        _highlighted = building;
        _highlightRemove = remove;
        UpdateHighlight(0);
    }

    void HideHighlight()
    {
        if (_outlineRoot != null) _outlineRoot.Visible = false;
        if (_rim != null) _rim.Visible = false;
        _outlineOf = 0;
    }

    // 0.51: names made once; a string became a new StringName on every call, eleven times a frame.
    static readonly StringName TintColorName = "tint_color", TintName = "tint", EnergyName = "energy", ColorName = "color", AlphaName = "alpha", WidthName = "width_px";

    void UpdateHighlight(double delta)
    {
        var b = _highlighted;
        if (b == null || !_nodes.TryGetValue(b.Id, out var entry) || !entry.Node.Visible)
        {
            if (_outlineOf != 0) HideHighlight();
            return;
        }
        _outlineTime += (float)delta;
        var def = BuildingDatabase.Get(b.Def);
        float breathe = 0.5f + 0.5f * Mathf.Sin(_outlineTime * Mathf.Tau * 0.75f);
        float alpha = Mathf.Min(1f, _outlineTime / 0.1f + 0.3f) * (0.78f + 0.22f * breathe);
        var color = _highlightRemove ? RemoveColor : UseColor;
        if (b.Construction == null && (WayRules.IsPath(def) || def is { Height: <= FlatHeight }) || def?.Id == FoodRules.Field)
        {
            ShowRim(entry.Building, def, color, alpha);
            return;
        }
        if (_rim != null) _rim.Visible = false;
        EnsureOutline();
        ulong model = ModelStamp(entry.Node);
        if (_outlineOf != b.Id || _outlineModel != model)
        {
            _outlineOf = b.Id;
            _outlineModel = model;
            CollectOutline(entry.Node);
        }
        _outlineRoot.Visible = true;
        foreach (var (source, copy, welded) in _outlined)
        {
            if (!welded.Done && welded.Work.IsCompleted) FinishWeld(welded);
            bool show = welded.Mesh != null && IsInstanceValid(source) && source.IsVisibleInTree();
            if (show)
            {
                if (copy.Mesh != welded.Mesh) copy.Mesh = welded.Mesh;
                copy.GlobalTransform = source.GlobalTransform;
            }
            copy.Visible = show;
        }
        float width = 0.9f + 0.2f * breathe;
        _outlineTint.SetShaderParameter(TintColorName, color);
        _outlineTint.SetShaderParameter(TintName, _highlightRemove ? RemoveTint : UseTint);
        _outlineTint.SetShaderParameter(EnergyName, _highlightRemove ? 1f : 1.25f);
        for (int i = 0; i < 2; i++)
        {
            var (m, px, share) = i == 0 ? (_outlineLine, 2f, 1f) : (_outlineHalo, 4.5f, 0.32f);
            m.SetShaderParameter(ColorName, color);
            m.SetShaderParameter(EnergyName, 1.25f);
            m.SetShaderParameter(AlphaName, alpha * share);
            m.SetShaderParameter(WidthName, px * width);
        }
    }

    /// <summary>Changes when the building gets another model or parts (a finished site, an upgrade).</summary>
    static ulong ModelStamp(Node3D node)
    {
        ulong h = 17;
        for (int i = 0, n = node.GetChildCount(); i < n; i++) h = h * 31 + node.GetChild(i).GetInstanceId();
        return h;
    }

    void EnsureOutline()
    {
        if (_outlineRoot != null) return;
        CanopyFade.EnsureGlobals(); // the outline shader reads the canopy fade's global parameters
        _outlineRoot = new Node3D { Name = "Highlight" };
        AddChild(_outlineRoot);
        var outline = GD.Load<Shader>("res://shaders/highlight_outline.gdshader");
        _outlineMask = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/highlight_mask.gdshader"), RenderPriority = 1 };
        _outlineLine = new ShaderMaterial { Shader = outline, RenderPriority = 2 };
        _outlineHalo = new ShaderMaterial { Shader = outline, RenderPriority = 3 };
        _outlineTint = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/highlight_tint.gdshader"), RenderPriority = 0 };
        _outlineTint.NextPass = _outlineMask;
        _outlineMask.NextPass = _outlineLine;
        _outlineLine.NextPass = _outlineHalo;
    }

    void CollectOutline(Node3D node)
    {
        _outlined.Clear();
        Walk(node);
        for (int i = _outlined.Count; i < _outlineNodes.Count; i++) _outlineNodes[i].Visible = false;

        void Walk(Node n)
        {
            if (n is MeshInstance3D { Visible: true, Mesh: not null, Skin: null } mi && mi.Name != GroundShadowName && Solid(mi))
            {
                int i = _outlined.Count;
                if (i == _outlineNodes.Count)
                {
                    var made = new MeshInstance3D
                    {
                        MaterialOverride = _outlineTint, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                        GIMode = GeometryInstance3D.GIModeEnum.Disabled, Visible = false,
                    };
                    _outlineRoot.AddChild(made);
                    _outlineNodes.Add(made);
                }
                var copy = _outlineNodes[i];
                copy.Visible = false;
                copy.VisibilityRangeEnd = mi.VisibilityRangeEnd;
                _outlined.Add((mi, copy, WeldedOf(mi.Mesh)));
            }
            foreach (var c in n.GetChildren())
                if (c is not Node3D { Visible: false }) Walk(c);
        }
    }

    /// <summary>Opaque and lit: no flames, bars, shadows or glass panes.</summary>
    static bool Solid(MeshInstance3D mi)
    {
        if (mi.Transparency > 0.5f || mi.Mesh is ArrayMesh a && a.SurfaceGetPrimitiveType(0) != Mesh.PrimitiveType.Triangles) return false;
        return mi.GetActiveMaterial(0) switch
        {
            BaseMaterial3D m => m.Transparency is BaseMaterial3D.TransparencyEnum.Disabled or BaseMaterial3D.TransparencyEnum.AlphaScissor && m.BillboardMode == BaseMaterial3D.BillboardModeEnum.Disabled,
            ShaderMaterial => NightGlass.HasGlass(mi.Mesh),
            null => true,
            _ => false,
        };
    }

    static Welded WeldedOf(Mesh mesh)
    {
        ulong id = mesh.GetInstanceId();
        if (_welded.TryGetValue(id, out var w)) return w;
        if (_welded.Count >= MaxWelded) _welded.Clear();
        var parts = SelectionHighlight.WeldInput(mesh);
        return _welded[id] = new Welded { Work = Task.Run(() => SelectionHighlight.WeldData(parts)) };
    }

    static void FinishWeld(Welded w)
    {
        w.Done = true;
        if (w.Work.Status != TaskStatus.RanToCompletion || w.Work.Result.Indices.Length == 0) return;
        w.Mesh = SelectionHighlight.WeldMesh(w.Work.Result);
    }

    /// <summary>The rim along the footprint, on a sheet over the ground.</summary>
    void ShowRim(Building b, BuildingDef def, Color color, float alpha)
    {
        if (_outlineRoot != null) _outlineRoot.Visible = false;
        if (_rim == null)
        {
            _rimMaterial = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/highlight_cell.gdshader"), RenderPriority = 1 };
            _rim = new MeshInstance3D { Name = "Highlight", MaterialOverride = _rimMaterial, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            AddChild(_rim);
        }
        var f = b.GetFootprint(def);
        float floor = _nodes[b.Id].Node.Position.Y;
        if (_outlineOf != b.Id || _rim.Mesh == null)
        {
            _outlineOf = b.Id;
            _outlineModel = 0;
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            bool ground = b.Level == 0;
            const float margin = 0.3f;
            int nx = (f.W + 1) * 2, nz = (f.D + 1) * 2;
            Vector3 P(int i, int k)
            {
                double px = Mathf.Lerp(f.X0 - margin, f.X1 + margin, i / (float)nx), pz = Mathf.Lerp(f.Z0 - margin, f.Z1 + margin, k / (float)nz);
                return new Vector3((float)(px - f.CenterX), (ground ? Ground(px, pz) - floor : 0f) + 0.07f, (float)(pz - f.CenterZ));
            }
            for (int k = 0; k < nz; k++)
            for (int i = 0; i < nx; i++)
                foreach (var (di, dk) in new[] { (0, 0), (1, 0), (0, 1), (1, 1), (0, 1), (1, 0) }) st.AddVertex(P(i + di, k + dk));
            _rim.Mesh = st.Commit();
            _rimMaterial.SetShaderParameter("half_size", new Vector2(f.W * 0.5f + 0.02f, f.D * 0.5f + 0.02f));
        }
        _rim.Position = new Vector3((float)(f.CenterX - _view.OriginX), floor, (float)(f.CenterZ - _view.OriginZ));
        _rimMaterial.SetShaderParameter(ColorName, color);
        _rimMaterial.SetShaderParameter(AlphaName, alpha);
        _rimMaterial.SetShaderParameter("fill", _highlightRemove ? 0.3f : 0.05f);
        _rim.Visible = true;
    }
}
