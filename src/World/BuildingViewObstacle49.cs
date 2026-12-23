using System.Collections.Generic;
using System.Linq;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.49 what stands in the way of the building being placed: a red frame around the building, red rings around trees and
// rocks that block, orange rings around those that are cleared first; and red boxes over the pieces of a wall or path the
// demolish tool would take (Strg).
public partial class BuildingView
{
    static Color ObstacleRed => UI.MapPaint.Bad;
    static Color ClearOrange => UI.MapPaint.Careful;

    MeshInstance3D _obstacleFrames;
    MultiMeshInstance3D _blockRings, _clearRings, _removeBoxes;
    readonly List<long> _framed = new();
    readonly List<ResourceId> _ringed = new();
    (long, long, bool) _obstacleAt;

    /// <summary>Buildings framed as obstacles right now (tests).</summary>
    public IReadOnlyList<long> ObstacleBuildings => _obstacleFrames is { Visible: true } ? _framed : System.Array.Empty<long>();
    /// <summary>Trees and rocks ringed right now, blocking or to be cleared (tests).</summary>
    public IReadOnlyList<ResourceId> ObstacleNodes => _ringed;
    /// <summary>Pieces shown as "goes with this click" (tests).</summary>
    public int RemovalShown => _removeBoxes is { Visible: true } ? _removeBoxes.Multimesh.VisibleInstanceCount : 0;

    /// <summary>The obstacles of one previewed spot (<paramref name="blocked"/> = it is refused).</summary>
    public void ShowObstacle(SpotInfo spot, bool blocked)
    {
        if (spot == null) HideObstacle();
        else ShowObstacles(blocked ? new[] { spot } : System.Array.Empty<SpotInfo>(), blocked ? System.Array.Empty<ResourceId>() : spot.Nodes);
    }

    /// <summary>The obstacles of a drawn line and what it clears.</summary>
    public void ShowObstacles(IEnumerable<SpotInfo> blockers, IEnumerable<ResourceId> clears)
    {
        var frames = blockers.Where(s => s.Building != 0).Select(s => s.Building).Distinct().ToList();
        var red = blockers.Where(s => s.Node != null).Select(s => s.Node.Value).Distinct().ToList();
        var orange = clears.Distinct().ToList();
        var at = (_view.OriginX, _view.OriginZ, true);
        if (at == _obstacleAt && frames.SequenceEqual(_framed) && _ringed.SequenceEqual(red.Concat(orange))) return;
        _obstacleAt = at;
        _framed.Clear();
        _framed.AddRange(frames);
        _ringed.Clear();
        _ringed.AddRange(red);
        _ringed.AddRange(orange);
        if (_frameRed != null) _frameRed.AlbedoColor = ObstacleRed; // the colour help may have changed
        DrawFrames();
        DrawRings(ref _blockRings, "BlockRings", red, ObstacleRed);
        DrawRings(ref _clearRings, "ClearRings", orange, ClearOrange);
        Tint(_blockRings, ObstacleRed);
        Tint(_clearRings, ClearOrange);
    }

    static void Tint(MultiMeshInstance3D node, Color color)
    {
        if (node?.Multimesh.Mesh is PrimitiveMesh { Material: StandardMaterial3D m }) m.AlbedoColor = color;
    }

    public void HideObstacle()
    {
        _obstacleAt = default;
        _framed.Clear();
        _ringed.Clear();
        if (_obstacleFrames != null) _obstacleFrames.Visible = false;
        if (_blockRings != null) _blockRings.Visible = false;
        if (_clearRings != null) _clearRings.Visible = false;
    }

    static StandardMaterial3D Glow(Color color, bool through = false) => new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        AlbedoColor = color,
        Transparency = color.A < 1f || through ? BaseMaterial3D.TransparencyEnum.Alpha : BaseMaterial3D.TransparencyEnum.Disabled,
        NoDepthTest = through,
        RenderPriority = through ? 5 : 0,
    };

    static StandardMaterial3D _frameRed, _frameCore;

    void DrawFrames()
    {
        if (_obstacleFrames == null)
            AddChild(_obstacleFrames = new MeshInstance3D { Name = "ObstacleFrames", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        // A red frame with a pale core: seen through the red preview that stands in it.
        SurfaceTool st = new(), core = new();
        st.Begin(Mesh.PrimitiveType.Triangles);
        core.Begin(Mesh.PrimitiveType.Triangles);
        var beam = new BoxMesh { Size = Vector3.One };
        int drawn = 0;
        foreach (long id in _framed)
        {
            if (_store?.Get(id) is not { } b) continue;
            var def = BuildingDatabase.Get(b.Def);
            PickBox(b, def, PickBase(b, def), out var lo, out var hi);
            lo -= new Vector3(0.08f, -0.25f, 0.08f);
            hi += new Vector3(0.08f, 0.05f, 0.08f);
            const float t = 0.14f, thin = 0.05f;
            var size = hi - lo;
            void Beam(Vector3 centre, Vector3 s)
            {
                st.AppendFrom(beam, 0, new Transform3D(Basis.FromScale(s), centre));
                core.AppendFrom(beam, 0, new Transform3D(Basis.FromScale(new Vector3(s.X <= t ? thin : s.X, s.Y <= t ? thin : s.Y, s.Z <= t ? thin : s.Z)), centre));
                drawn++;
            }
            foreach (float y in new[] { lo.Y, hi.Y })
            {
                foreach (float z in new[] { lo.Z, hi.Z }) Beam(new Vector3((lo.X + hi.X) * 0.5f, y, z), new Vector3(size.X + t, t, t));
                foreach (float x in new[] { lo.X, hi.X }) Beam(new Vector3(x, y, (lo.Z + hi.Z) * 0.5f), new Vector3(t, t, size.Z + t));
            }
            foreach (float x in new[] { lo.X, hi.X })
            foreach (float z in new[] { lo.Z, hi.Z }) Beam(new Vector3(x, (lo.Y + hi.Y) * 0.5f, z), new Vector3(t, size.Y, t));
        }
        ArrayMesh mesh = null;
        if (drawn > 0)
        {
            mesh = core.Commit(st.Commit());
            mesh.SurfaceSetMaterial(0, _frameRed ??= Glow(ObstacleRed, through: true));
            if (_frameCore == null)
            {
                _frameCore = Glow(new Color(1f, 0.95f, 0.88f), through: true);
                _frameCore.RenderPriority = 6;
            }
            mesh.SurfaceSetMaterial(1, _frameCore);
        }
        _obstacleFrames.Mesh = mesh;
        _obstacleFrames.Visible = drawn > 0;
    }

    MultiMeshInstance3D Many(string name, PrimitiveMesh mesh, Material mat)
    {
        mesh.Material = mat;
        var node = new MultiMeshInstance3D
        {
            Name = name,
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            ExtraCullMargin = 2000,
        };
        AddChild(node);
        return node;
    }

    static void Fill(MultiMeshInstance3D node, List<Transform3D> list)
    {
        if (node.Multimesh.InstanceCount < list.Count) node.Multimesh.InstanceCount = list.Count;
        for (int i = 0; i < list.Count; i++) node.Multimesh.SetInstanceTransform(i, list[i]);
        node.Multimesh.VisibleInstanceCount = list.Count;
        node.Visible = list.Count > 0;
    }

    void DrawRings(ref MultiMeshInstance3D node, string name, List<ResourceId> ids, Color color)
    {
        if (node == null && ids.Count == 0) return;
        node ??= Many(name, new TorusMesh { InnerRadius = 0.82f, OuterRadius = 1f, Rings = 24, RingSegments = 4 }, Glow(color, true));
        var list = new List<Transform3D>();
        foreach (var id in ids)
        {
            if (_view.Resources?.Get(id) is not { } n) continue;
            float r = n.IsTree ? 0.95f : Mathf.Clamp(n.ReachRadius + 0.25f, 0.8f, 2.8f);
            list.Add(new Transform3D(Basis.FromScale(new Vector3(r, 0.5f, r)), new Vector3((float)(n.X - _view.OriginX), n.Ground + 0.12f, (float)(n.Z - _view.OriginZ))));
        }
        Fill(node, list);
    }

    /// <summary>Red boxes over these buildings: a click or the end of the frame tears them down. Null or empty = none.</summary>
    public void ShowRemoval(IReadOnlyList<Building> buildings)
    {
        if (buildings == null || buildings.Count == 0)
        {
            if (_removeBoxes != null) _removeBoxes.Visible = false;
            return;
        }
        _removeBoxes ??= Many("RemoveBoxes", new BoxMesh { Size = Vector3.One }, Glow(new Color(1f, 0.25f, 0.2f, 0.45f)));
        var list = new List<Transform3D>();
        foreach (var b in buildings)
        {
            var def = BuildingDatabase.Get(b.Def);
            var f = b.GetFootprint(def);
            float h = (def?.Height ?? 1f) + 0.12f, y = PickBase(b, def);
            list.Add(new Transform3D(Basis.FromScale(new Vector3((float)f.W + 0.06f, h, (float)f.D + 0.06f)),
                new Vector3((float)(f.CenterX - _view.OriginX), y + h * 0.5f - 0.02f, (float)(f.CenterZ - _view.OriginZ))));
        }
        Fill(_removeBoxes, list);
    }
}
