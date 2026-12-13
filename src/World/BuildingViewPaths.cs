using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 0.38 paths: the finished path cells of a 16 m chunk are drawn as ONE mesh (gravel following the ground, pebbles),
// together with their soft look (PathLook): a fading edge into every free neighbour cell, rounded outer corners and a
// gravel chamfer where the path turns or two cells touch diagonally. A building placed or removed next to a path, a new
// path cell or a terrain edit marks the chunks around it for a rebuild (a few chunks per frame). Construction sites of
// paths keep their own surface (BuildingViewWays.cs). Visual only: the speed bonus stays on the path cells.
// 0.38: no blend into cells of trees, rocks and other nodes either; felling, mining or planting one rebuilds too.
public partial class BuildingView
{
    const int PathChunk = 16;
    const int PathChunksPerFrame = 6;

    readonly Dictionary<(int, int), MeshInstance3D> _pathChunks = new();
    readonly HashSet<(int, int)> _pathDirty = new();
    readonly HashSet<(int X, int Z, int Side)> _pathEdges = new();
    readonly HashSet<(int X, int Z, int Corner)> _pathChamfers = new();
    readonly List<Building> _pathNear = new();
    static StandardMaterial3D _pathFadeMaterial;
    long _pathOriginX = long.MinValue, _pathOriginZ = long.MinValue;
    TerrainEditStore _pathEdits;
    WorldChanges _pathNodes;

    /// <summary>Chunk meshes rebuilt so far (tests).</summary>
    public int PathChunkBuilds { get; private set; }
    /// <summary>Path chunks waiting for a rebuild (tests wait for 0).</summary>
    public int PathChunksPending => _pathDirty.Count;
    /// <summary>A soft edge is drawn from path cell (x, z) towards side 0..3 (PathLook.Sides; tests).</summary>
    public bool PathEdgeDrawn(int x, int z, int side) => _pathEdges.Contains((x, z, side));
    /// <summary>A gravel chamfer is drawn in free cell (x, z) at corner 0..3 (PathLook.Corners; tests).</summary>
    public bool PathChamferDrawn(int x, int z, int corner) => _pathChamfers.Contains((x, z, corner));
    /// <summary>Soft edges drawn in all (tests).</summary>
    public int PathEdgesDrawn => _pathEdges.Count;

    static (int, int) PathChunkOf(int x, int z) => ((int)Math.Floor(x / (double)PathChunk), (int)Math.Floor(z / (double)PathChunk));

    /// <summary>A building appeared, changed or went: the path chunks around its footprint (one cell more) look again.</summary>
    void PathsTouched(Building b)
    {
        if (b == null) return;
        var f = b.GetFootprint();
        var (k0x, k0z) = PathChunkOf(f.X0 - 1, f.Z0 - 1);
        var (k1x, k1z) = PathChunkOf(f.X1, f.Z1);
        for (int kz = k0z; kz <= k1z; kz++)
        for (int kx = k0x; kx <= k1x; kx++)
            if (_pathChunks.ContainsKey((kx, kz)) || WayRules.IsPath(b.Def)) _pathDirty.Add((kx, kz));
    }

    void OnPathTerrain(TerrainEdit e, bool heights)
    {
        if (!heights) return; // a planned edit changes nothing yet
        foreach (var k in _pathChunks.Keys) _pathDirty.Add(k);
    }

    /// <summary>
    /// 0.38: a tree or rock was felled, mined, cleared or planted: the path chunks around its grid cell (it lies inside
    /// it) look again (a blend edge may now run into that cell or stop before it).
    /// </summary>
    void OnPathNode(ResourceId id)
    {
        if (_pathChunks.Count == 0) return;
        int grid = id.Kind == ResourceKind.Tree ? ResourceId.TreeGrid : ResourceId.RockGrid;
        long x0 = id.GX * grid - 3, z0 = id.GZ * grid - 3, x1 = (id.GX + 1) * grid + 3, z1 = (id.GZ + 1) * grid + 3;
        var (k0x, k0z) = PathChunkOf((int)x0, (int)z0);
        var (k1x, k1z) = PathChunkOf((int)x1, (int)z1);
        for (int kz = k0z; kz <= k1z; kz++)
        for (int kx = k0x; kx <= k1x; kx++)
            if (_pathChunks.ContainsKey((kx, kz))) _pathDirty.Add((kx, kz));
    }

    /// <summary>Every frame: rebuilds a few marked chunks and follows floating-origin shifts.</summary>
    void UpdatePathLayer()
    {
        if (_view?.Generator == null || _store == null) return;
        if (!ReferenceEquals(_pathEdits, _view.Generator.Edits))
        {
            if (_pathEdits != null) _pathEdits.Changed -= OnPathTerrain;
            _pathEdits = _view.Generator.Edits;
            if (_pathEdits != null) _pathEdits.Changed += OnPathTerrain;
        }
        if (!ReferenceEquals(_pathNodes, _view.Session?.Changes))
        {
            if (_pathNodes != null) _pathNodes.Changed -= OnPathNode;
            _pathNodes = _view.Session?.Changes;
            if (_pathNodes != null) _pathNodes.Changed += OnPathNode;
        }
        if (_pathDirty.Count > 0)
        {
            int n = 0;
            foreach (var k in new List<(int, int)>(_pathDirty))
            {
                if (n++ >= PathChunksPerFrame) break;
                _pathDirty.Remove(k);
                BuildPathChunk(k.Item1, k.Item2);
            }
        }
        if (_view.OriginX != _pathOriginX || _view.OriginZ != _pathOriginZ)
        {
            _pathOriginX = _view.OriginX;
            _pathOriginZ = _view.OriginZ;
            foreach (var ((kx, kz), mi) in _pathChunks) PlacePathChunk(mi, kx, kz);
        }
    }

    void UnhookPathLayer()
    {
        if (_pathEdits != null) _pathEdits.Changed -= OnPathTerrain;
        _pathEdits = null;
        if (_pathNodes != null) _pathNodes.Changed -= OnPathNode;
        _pathNodes = null;
    }

    /// <summary>0.38: the cell of a node's centre and every cell its circle (at least 0.25 m) reaches into.</summary>
    static void MarkNodeCells(HashSet<(int, int)> taken, double x, double z, float radius)
    {
        double r = Math.Max(0.25, radius);
        int cx0 = (int)Math.Floor(x - r), cx1 = (int)Math.Floor(x + r), cz0 = (int)Math.Floor(z - r), cz1 = (int)Math.Floor(z + r);
        for (int cz = cz0; cz <= cz1; cz++)
        for (int cx = cx0; cx <= cx1; cx++)
        {
            double dx = Math.Clamp(x, cx, cx + 1) - x, dz = Math.Clamp(z, cz, cz + 1) - z;
            if (dx * dx + dz * dz < r * r) taken.Add((cx, cz));
        }
    }

    void PlacePathChunk(MeshInstance3D mi, int kx, int kz) =>
        mi.Position = new Vector3((float)(kx * PathChunk - _view.OriginX), 0f, (float)(kz * PathChunk - _view.OriginZ));

    /// <summary>True for a finished path on level 0 (drawn by the chunk layer, not by its own node).</summary>
    static bool ChunkPath(Building b) => b != null && b.Level == 0 && b.Construction == null && WayRules.IsPath(b.Def);

    void BuildPathChunk(int kx, int kz)
    {
        int x0 = kx * PathChunk, z0 = kz * PathChunk;
        _pathEdges.RemoveWhere(e => e.X >= x0 && e.X < x0 + PathChunk && e.Z >= z0 && e.Z < z0 + PathChunk);
        _pathChamfers.RemoveWhere(e => e.X >= x0 && e.X < x0 + PathChunk && e.Z >= z0 && e.Z < z0 + PathChunk);
        // The cells of the chunk and one around it: path cells and cells something else stands on.
        var path = new HashSet<(int, int)>();
        var taken = new HashSet<(int, int)>();
        _store.Near(x0 + PathChunk * 0.5, z0 + PathChunk * 0.5, PathChunk * 0.75 + 2, _pathNear);
        foreach (var b in _pathNear)
        {
            var f = b.GetFootprint();
            if (f.X1 < x0 - 1 || f.X0 > x0 + PathChunk + 1 || f.Z1 < z0 - 1 || f.Z0 > z0 + PathChunk + 1) continue;
            bool isPath = ChunkPath(b);
            if (!isPath && WayRules.IsPath(b.Def) && b.Level == 0) continue; // a path site: neither path nor blocking yet
            foreach (var c in f.Cells()) (isPath ? path : taken).Add(c);
        }
        // 0.38: trees, rocks and other resource nodes standing there (present ones; a felled tree's cleared spot is free).
        if (_view.Resources is { } nodes)
            foreach (var node in nodes.Near(x0 + PathChunk * 0.5, z0 + PathChunk * 0.5, PathChunk * 0.75 + 2))
                MarkNodeCells(taken, node.X, node.Z, Math.Max(node.ReachRadius, node.BlockRadius));
        bool IsPath(int x, int z) => path.Contains((x, z));
        bool IsFree(int x, int z) => !taken.Contains((x, z)) && Ground(x + 0.5, z + 0.5) > 0f;

        var gravel = new SurfaceTool();
        gravel.Begin(Mesh.PrimitiveType.Triangles);
        var fade = new SurfaceTool();
        fade.Begin(Mesh.PrimitiveType.Triangles);
        int quads = 0, fades = 0;
        Vector3 P(double px, double pz, float lift) => new((float)(px - x0), Ground(px, pz) + lift, (float)(pz - z0));
        Color edge = new(Gravel.R, Gravel.G, Gravel.B, 0.85f), clear = new(Gravel.R, Gravel.G, Gravel.B, 0f);
        const float GravelLift = 0.04f, FadeLift = 0.035f;
        for (int z = z0; z < z0 + PathChunk; z++)
        for (int x = x0; x < x0 + PathChunk; x++)
        {
            if (IsPath(x, z))
            {
                quads++;
                PathCell(gravel, x, z, (px, pz) => P(px, pz, GravelLift));
                double r = PathLook.EdgeReach;
                for (int s = 0; s < 4; s++)
                {
                    if (!PathLook.Edge(IsPath, IsFree, x, z, s)) continue;
                    _pathEdges.Add((x, z, s));
                    fades++;
                    var (dx, dz) = PathLook.Sides[s];
                    // The edge line of the cell on that side and the same line moved outwards by the reach.
                    double ax, az, bx, bz;
                    if (dx != 0) { ax = bx = dx > 0 ? x + 1 : x; az = z; bz = z + 1; }
                    else { az = bz = dz > 0 ? z + 1 : z; ax = x; bx = x + 1; }
                    Quad(fade, P(ax, az, FadeLift), P(bx, bz, FadeLift), P(bx + dx * r, bz + dz * r, FadeLift), P(ax + dx * r, az + dz * r, FadeLift), edge, edge, clear, clear);
                }
                for (int c = 0; c < 4; c++)
                {
                    if (!PathLook.OuterCorner(IsPath, IsFree, x, z, c)) continue;
                    var (cx, cz) = PathLook.Corners[c];
                    double px = cx > 0 ? x + 1 : x, pz = cz > 0 ? z + 1 : z;
                    var o = P(px, pz, FadeLift);
                    var a = P(px + cx * r, pz, FadeLift);
                    var m = P(px + cx * r * 0.72, pz + cz * r * 0.72, FadeLift);
                    var b = P(px, pz + cz * r, FadeLift);
                    Tri(fade, o, a, m, edge, clear, clear);
                    Tri(fade, o, m, b, edge, clear, clear);
                }
            }
            else
            {
                for (int c = 0; c < 4; c++)
                {
                    if (!PathLook.Chamfer(IsPath, IsFree, x, z, c)) continue;
                    _pathChamfers.Add((x, z, c));
                    var (cx, cz) = PathLook.Corners[c];
                    double px = cx > 0 ? x + 1 : x, pz = cz > 0 ? z + 1 : z;
                    const double t = 0.55, r = 0.3;
                    // Gravel across the corner, then a fade beyond its diagonal edge.
                    var o = P(px, pz, GravelLift);
                    var a = P(px - cx * t, pz, GravelLift);
                    var b = P(px, pz - cz * t, GravelLift);
                    Tri(gravel, o, a, b, Gravel, Gravel, Gravel);
                    quads++;
                    double k = r * 0.7071;
                    Quad(fade, P(px - cx * t, pz, FadeLift), P(px, pz - cz * t, FadeLift), P(px - cx * k, pz - cz * (t + k), FadeLift), P(px - cx * (t + k), pz - cz * k, FadeLift),
                        edge, edge, clear, clear);
                    fades++;
                }
            }
        }
        _pathChunks.TryGetValue((kx, kz), out var mi);
        if (quads == 0)
        {
            if (mi != null)
            {
                _pathChunks.Remove((kx, kz));
                mi.QueueFree();
            }
            return;
        }
        if (mi == null)
        {
            mi = new MeshInstance3D { Name = $"Paths{kx}_{kz}", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            AddChild(mi);
            _pathChunks[(kx, kz)] = mi;
        }
        PlacePathChunk(mi, kx, kz);
        _pathMaterial ??= new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 1f, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
        _pathFadeMaterial ??= new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 1f, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        };
        gravel.SetMaterial(_pathMaterial);
        var mesh = gravel.Commit();
        if (fades > 0)
        {
            fade.SetMaterial(_pathFadeMaterial);
            fade.Commit(mesh);
        }
        mi.Mesh = mesh;
        PathChunkBuilds++;
    }

    /// <summary>One gravel cell with its pebbles (the look of BuildingViewWays.PathMesh).</summary>
    static void PathCell(SurfaceTool st, int x, int z, Func<double, double, Vector3> p)
    {
        st.SetColor((x + z) % 2 == 0 ? Gravel : GravelDark.Lerp(Gravel, 0.5f));
        st.SetNormal(Vector3.Up);
        var a = p(x, z);
        var b = p(x + 1, z);
        var c = p(x, z + 1);
        var d = p(x + 1, z + 1);
        st.AddVertex(a);
        st.AddVertex(b);
        st.AddVertex(c);
        st.AddVertex(d);
        st.AddVertex(c);
        st.AddVertex(b);
        uint h = (uint)(x * 73856093 ^ z * 19349663);
        for (int i = 0; i < 4; i++)
        {
            h = h * 1664525u + 1013904223u;
            double px = x + 0.15 + (h >> 8 & 0xFF) / 255.0 * 0.7, pz = z + 0.15 + (h >> 16 & 0xFF) / 255.0 * 0.7;
            var q = p(px, pz) + new Vector3(0, 0.008f, 0);
            const float r = 0.06f;
            st.SetColor(GravelDark);
            st.AddVertex(q + new Vector3(-r, 0, -r));
            st.AddVertex(q + new Vector3(r, 0, -r));
            st.AddVertex(q + new Vector3(0, 0, r));
        }
    }

    static void Quad(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color ca, Color cb, Color cc, Color cd)
    {
        Tri(st, a, b, c, ca, cb, cc);
        Tri(st, a, c, d, ca, cc, cd);
    }

    /// <summary>One triangle facing up (wound like the gravel quads: a back face would be lit from below and look black).</summary>
    static void Tri(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Color ca, Color cb, Color cc)
    {
        if ((b - a).Cross(c - a).Y > 0f)
        {
            (b, c) = (c, b);
            (cb, cc) = (cc, cb);
        }
        st.SetNormal(Vector3.Up);
        st.SetColor(ca);
        st.AddVertex(a);
        st.SetNormal(Vector3.Up);
        st.SetColor(cb);
        st.AddVertex(b);
        st.SetNormal(Vector3.Up);
        st.SetColor(cc);
        st.AddVertex(c);
    }
}
