using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>Far decoration of one kind on one tile, built on a worker thread.</summary>
public sealed class FarLayerData
{
    public int Kind;
    public int Count;
    /// <summary>MultiMesh buffer: per instance 12 floats transform (row-major 3×4) and 4 floats colour.</summary>
    /// <summary>Rented (ArrayPool, longer than needed); null once it is shown.</summary>
    public float[] Buffer;
    /// <summary>Grid cell of every instance relative to the tile, (gz - gz0) * span + (gx - gx0); ascending.</summary>
    public ushort[] Cells;
    /// <summary>Bounds of all instances in tile-local coordinates (MultiMesh custom AABB).</summary>
    public Aabb Bounds;
    /// <summary>Instances built hidden (size 0) or shrunk because of world changes (null if none).</summary>
    public List<(int Index, float Size)> Modified;
}

/// <summary>Far decoration of one tile (index = kind: conifer, broadleaf, rock; null where empty).</summary>
public sealed class FarTileData
{
    public TileKey Key;
    public readonly FarLayerData[] Layers = new FarLayerData[TreeKinds.LayerCount];
    /// <summary>Rocks built smaller than full size (partly mined; regeneration may still change them).</summary>
    public List<ResourceId> ShrunkRocks;
    public double BuildMs;
    public string Error;
}

/// <summary>
/// Simplified trees and rocks for coarse terrain tiles (see <see cref="TerrainStreamer.DetailRange"/>).
/// Same spots, size, turn and tint as the near decoration (<see cref="DecorRules"/>), but meshes
/// with a fraction of the triangles (conifer 3 cones, broadleaf 3 blobs, rock one lump) and one
/// material each that tints trunk and crown in one draw call. No shadows. The outer edge of the
/// range fades: every instance carries a random threshold (instance colour alpha) and shrinks
/// into the ground when the camera distance passes it, so the forest thins out smoothly instead
/// of ending at tile borders.
/// </summary>
public static partial class FarDecor
{
    /// <summary>Trees get far meshes from this tile level on (finer levels show the near meshes).</summary>
    public const int TreeMinLevel = TileBuilder.TreeMaxLevel + 1;
    /// <summary>Rocks get far meshes from this tile level on.</summary>
    public const int RockMinLevel = TileBuilder.RockMaxLevel + 1;

    /// <summary>Distance (m, horizontal from the camera) where the far decoration starts to thin out and where it ends, per detail range.</summary>
    public static (float Begin, float End) Range(int detailRange) => detailRange switch
    {
        <= 0 => (0f, 0f),
        1 => (700f, 900f),
        2 => (1250f, 1550f),
        _ => (2050f, 2400f),
    };

    /// <summary>Smallest rock shown on a tile of this level (small rocks are below a pixel far away).</summary>
    static float MinRockScale(int level) => level <= 2 ? 0f : level == 3 ? 0.55f : 0.85f;

    // ------------------------------------------------------------------ placement (worker threads)

    /// <summary>
    /// Places the far decoration of a tile: trees from <see cref="TreeMinLevel"/>, rocks from
    /// <see cref="RockMinLevel"/> on. World changes (may be null) are baked in: depleted nodes are
    /// built hidden, partly mined rocks smaller. Thread-safe.
    /// </summary>
    public static FarTileData Build(WorldGenerator gen, TileKey key, WorldChanges changes)
    {
        var sw = Stopwatch.StartNew();
        var data = new FarTileData { Key = key };
        long x0 = key.WorldX, z0 = key.WorldZ;
        int size = key.Size;

        var builders = _builders ??= new Builder[TreeKinds.LayerCount];
        if (key.Level >= TreeMinLevel)
        {
            Span<bool> used = stackalloc bool[TreeKinds.LayerCount];
            long gx0 = x0 / DecorRules.TreeGrid, gz0 = z0 / DecorRules.TreeGrid;
            int span = size / DecorRules.TreeGrid;
            for (int j = 0; j < span; j++)
            for (int i = 0; i < span; i++)
            {
                long gx = gx0 + i, gz = gz0 + j;
                if (!DecorRules.TryTree(gen, gx, gz, out var tree)) continue;
                var t = TileBuilder.TreeTransform(tree, new Vector3((float)(tree.X - x0), tree.Ground, (float)(tree.Z - z0)));
                int kind = (int)tree.Kind;
                if (!ShownFar(tree.Kind, key.Level)) continue;
                if (!used[kind])
                {
                    used[kind] = true;
                    (builders[kind] ??= new Builder()).Reset();
                }
                builders[kind].Add(t, tree.Tint with { A = FadeThreshold(gen.Seed, gx, gz) }, (ushort)(j * span + i),
                    1.5f * tree.Info.CrownRadius * tree.Scale, 1.3f * tree.Info.Height * tree.Scale * tree.Stretch);
            }
            for (int kind = 0; kind < used.Length; kind++)
                if (used[kind]) data.Layers[kind] = builders[kind].Finish(kind);
        }

        if (key.Level >= RockMinLevel)
        {
            var rocks = (builders[TileBuilder.RockKind] ??= new Builder()).Reset();
            float minScale = MinRockScale(key.Level);
            long gx0 = x0 / DecorRules.RockGrid, gz0 = z0 / DecorRules.RockGrid;
            int span = size / DecorRules.RockGrid;
            for (int j = 0; j < span; j++)
            for (int i = 0; i < span; i++)
            {
                long gx = gx0 + i, gz = gz0 + j;
                if (minScale > 0f && Vegetation.MaxRockScale(gen.Seed, gx, gz) < minScale) continue;
                if (!DecorRules.TryRock(gen, gx, gz, out var rock) || rock.Scale < minScale) continue;
                var t = TileBuilder.RockTransform(rock, new Vector3((float)(rock.X - x0), rock.Ground, (float)(rock.Z - z0)));
                rocks.Add(t, TileBuilder.RockColor(rock) with { A = FadeThreshold(gen.Seed, gx, gz) }, (ushort)(j * span + i), 1.7f * rock.Scale, 0.9f * rock.Scale);
            }
            data.Layers[TileBuilder.RockKind] = rocks.Finish(TileBuilder.RockKind);
        }

        if (changes != null && changes.Count > 0) BakeChanges(gen, key, changes, data);
        data.BuildMs = sw.Elapsed.TotalMilliseconds;
        return data;
    }

    /// <summary>Random threshold in [0, 1) of a grid cell for the fade at the end of the range.</summary>
    static float FadeThreshold(int seed, long gx, long gz) => (float)SplitMix64.Unit(SplitMix64.Hash(seed, gx, gz, 13), 0) * 0.999f;

    /// <summary>Applies the touched nodes in the tile to the built instances (hidden or shrunk).</summary>
    static void BakeChanges(WorldGenerator gen, TileKey key, WorldChanges changes, FarTileData data)
    {
        foreach (var (id, _) in changes.InArea(key.WorldX, key.WorldZ, key.WorldX + key.Size, key.WorldZ + key.Size))
        {
            if (id.Kind == ResourceKind.Tree)
            {
                for (int kind = 0; kind < data.Layers.Length; kind++)
                {
                    if (kind == TileBuilder.RockKind) continue;
                    var layer = data.Layers[kind];
                    int i = IndexOf(layer, key, id);
                    if (i < 0) continue;
                    if (changes.TryGet(id, out var st) && ForestryRules.HidesNatural(st)) Collapse(layer, i); // 0.13: planted trees
                    break;
                }
                continue;
            }
            var rocks = data.Layers[TileBuilder.RockKind];
            int r = IndexOf(rocks, key, id);
            if (r < 0 || !DecorRules.TryRock(gen, id.GX, id.GZ, out var rock)) continue;
            float size = TerrainStreamer.RockSize(changes, id, rock);
            if (size <= 0f)
            {
                Collapse(rocks, r);
            }
            else if (size < 1f)
            {
                var t = TileBuilder.RockTransform(rock, new Vector3((float)(rock.X - key.WorldX), rock.Ground, (float)(rock.Z - key.WorldZ)), size);
                WriteTransform(rocks.Buffer, r, t);
                (rocks.Modified ??= new List<(int, float)>()).Add((r, size));
                (data.ShrunkRocks ??= new List<ResourceId>()).Add(id);
            }
        }
    }

    static void Collapse(FarLayerData layer, int i)
    {
        int k = i * Stride;
        for (int c = 0; c < 12; c++)
            if (c != 3 && c != 7 && c != 11) layer.Buffer[k + c] = 0f; // keep the origin
        (layer.Modified ??= new List<(int, float)>()).Add((i, 0f));
    }

    /// <summary>Index of a node's instance in a far layer of the tile, or -1.</summary>
    public static int IndexOf(FarLayerData layer, TileKey key, ResourceId id) =>
        layer == null ? -1 : IndexOf(layer.Cells, layer.Count, key, id);

    /// <summary>Index of a node's instance in sorted cell indices of a tile, or -1.</summary>
    public static int IndexOf(ushort[] cells, int count, TileKey key, ResourceId id)
    {
        if (cells == null) return -1;
        int grid = id.Grid;
        int span = key.Size / grid;
        long i = id.GX - key.WorldX / grid, j = id.GZ - key.WorldZ / grid;
        if (i < 0 || j < 0 || i >= span || j >= span) return -1;
        int cell = (int)(j * span + i);
        int idx = Array.BinarySearch(cells, 0, count, (ushort)cell);
        return idx >= 0 ? idx : -1;
    }

    public const int Stride = 16;

    static void WriteTransform(float[] b, int index, in Transform3D t)
    {
        int k = index * Stride;
        b[k + 0] = t.Basis.Column0.X; b[k + 1] = t.Basis.Column1.X; b[k + 2] = t.Basis.Column2.X; b[k + 3] = t.Origin.X;
        b[k + 4] = t.Basis.Column0.Y; b[k + 5] = t.Basis.Column1.Y; b[k + 6] = t.Basis.Column2.Y; b[k + 7] = t.Origin.Y;
        b[k + 8] = t.Basis.Column0.Z; b[k + 9] = t.Basis.Column1.Z; b[k + 10] = t.Basis.Column2.Z; b[k + 11] = t.Origin.Z;
    }

    /// <summary>Instance builders of the current worker thread, reused so the growing buffers are not garbage for every tile.</summary>
    [ThreadStatic] static Builder[] _builders;

    /// <summary>Growing instance buffer of one layer.</summary>
    sealed class Builder
    {
        float[] _buf = new float[256 * Stride];
        ushort[] _cells = new ushort[256];
        int _count;
        Vector3 _min, _max;

        public Builder Reset()
        {
            _count = 0;
            _min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            _max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            return this;
        }

        /// <summary>Adds an instance; <paramref name="radius"/> and <paramref name="height"/> bound it around its origin.</summary>
        public void Add(in Transform3D t, Color color, ushort cell, float radius, float height)
        {
            if (_count == _cells.Length)
            {
                Array.Resize(ref _cells, _count * 2);
                Array.Resize(ref _buf, _count * 2 * Stride);
            }
            WriteTransform(_buf, _count, t);
            int k = _count * Stride + 12;
            _buf[k] = color.R; _buf[k + 1] = color.G; _buf[k + 2] = color.B; _buf[k + 3] = color.A;
            _cells[_count++] = cell;
            var o = t.Origin;
            _min = _min.Min(new Vector3(o.X - radius, o.Y - 1f, o.Z - radius));
            _max = _max.Max(new Vector3(o.X + radius, o.Y + height, o.Z + radius));
        }

        /// <summary>Copies the instances into exactly sized arrays (the builder is reused).</summary>
        public FarLayerData Finish(int kind)
        {
            if (_count == 0) return null;
            var cells = _cells.AsSpan(0, _count).ToArray();
            var buffer = System.Buffers.ArrayPool<float>.Shared.Rent(_count * Stride);
            _buf.AsSpan(0, _count * Stride).CopyTo(buffer);
            return new FarLayerData { Kind = kind, Count = _count, Buffer = buffer, Cells = cells, Bounds = new Aabb(_min, _max - _min) };
        }
    }

    // ------------------------------------------------------------------ meshes and material (main thread)

    /// <summary>Far meshes by kind × grade (0 = level-3 tiles, 1 = coarser tiles).</summary>
    static readonly Mesh[] Meshes = new Mesh[TreeKinds.LayerCount * 2];
    static Shader _shader;
    static readonly List<ShaderMaterial> Materials = new();
    static (float Begin, float End) _fade = (1250f, 1550f);

    /// <summary>Far mesh of a decoration kind (conifer, broadleaf or rock) for tiles of a level.</summary>
    /// <remarks>
    /// Level-3 tiles (trees 5–10 px wide at the farthest zoom) get the tiers of the conifer and a
    /// three-sided trunk; coarser tiles (trees at most 5 px) a single cone or blob on a spike.
    /// </remarks>
    public static Mesh Get(int kind, int level = TreeMinLevel)
    {
        int grade = level > TreeMinLevel && kind != TileBuilder.RockKind ? 1 : 0;
        return Meshes[kind * 2 + grade] ??= kind switch
        {
            TileBuilder.RockKind => BuildRock(),
            (int)TreeKind.Conifer => BuildConifer(grade),
            (int)TreeKind.Broadleaf => BuildBroadleaf(grade),
            _ => BuildBiomePlant((TreeKind)kind, grade),
        };
    }

    /// <summary>Sets where the far decoration thins out and ends (all far materials).</summary>
    public static void SetFade(float begin, float end)
    {
        _fade = (begin, end);
        foreach (var m in Materials)
        {
            m.SetShaderParameter("fade_begin", begin);
            m.SetShaderParameter("fade_end", end);
        }
    }

    /// <summary>Tests only: switches the season look of the far trees off (the 0.31 look, before/after shots) or on.</summary>
    public static void SetSeasonal(bool on)
    {
        foreach (var m in Materials)
            if (!m.GetMeta("rock", false).AsBool())
                m.SetShaderParameter("seasonal", on ? 1f : 0f);
    }

    /// <summary>Far tree materials (tests).</summary>
    public static int MaterialCount => Materials.Count;

    /// <summary>Releases the meshes and materials (call at exit so nothing outlives the engine).</summary>
    public static void Clear()
    {
        Array.Clear(Meshes);
        Materials.Clear();
        _shader = null;
    }

    const string ShaderCode = @"
shader_type spatial;
render_mode cull_back, diffuse_burley, specular_schlick_ggx;

// Same look as the near decoration (StandardMaterial3D, albedo x instance tint): UV.x picks
// trunk (0) or crown (1), UV.y darkens per vertex. The instance colour alpha is a random
// threshold for the fade.
uniform vec3 albedo_trunk : source_color = vec3(0.36, 0.25, 0.16);
uniform vec3 albedo_crown : source_color = vec3(0.16, 0.34, 0.19);
uniform float roughness_trunk = 0.9;
uniform float roughness_crown = 0.9;
uniform float fade_begin = 1250.0;
uniform float fade_end = 1550.0;
// 0.32: the far trees follow the season like the near crowns (canopy_crown.gdshader, SeasonLook): autumn
// colours, winter brown and snow on top. Rocks: seasonal = 0 (the near rocks stay unchanged too).
uniform float snow = 0.0;
uniform float seasonal = 1.0;
global uniform vec4 season_leaf;
global uniform float season_leaf_shift;

varying float part;
varying float shade;

void vertex() {
	vec3 origin = (MODEL_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).xyz;
	float d = length(origin.xz - CAMERA_POSITION_WORLD.xz);
	float keep = clamp((fade_end - d) / max(fade_end - fade_begin, 1.0), 0.0, 1.0);
	// Each instance shrinks into the ground over a short part of the band once the band passes its threshold.
	VERTEX *= clamp((keep - COLOR.a) * 7.0, 0.0, 1.0);
	part = UV.x;
	shade = UV.y;
}

void fragment() {
	vec3 base = mix(albedo_trunk, albedo_crown, part) * COLOR.rgb * shade;
	float crown = part * seasonal;
	if (crown > 0.0) {
		// Same rule as canopy_crown.gdshader: broadleaf crowns turn fully, conifers only a little.
		float broadleaf = step(0.045, albedo_crown.r);
		float luma = dot(base, vec3(0.3, 0.59, 0.11));
		vec3 turned = mix(base, luma * season_leaf.rgb, season_leaf_shift * mix(0.12, 1.0, broadleaf));
		if (season_leaf.a > 0.001) {
			vec3 wn = normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz);
			turned = mix(turned, vec3(0.9, 0.93, 0.97), season_leaf.a * smoothstep(0.15, 0.65, wn.y));
		}
		base = mix(base, turned, crown);
	}
	if (part * snow > 0.0) { // snow land: snowy all year
		vec3 up = normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz);
		base = mix(base, vec3(0.9, 0.93, 0.97), part * snow * smoothstep(0.15, 0.65, up.y));
	}
	ALBEDO = base;
	ROUGHNESS = mix(roughness_trunk, roughness_crown, part);
}
";

    static ShaderMaterial Material(Color trunk, Color crown, float roughTrunk, float roughCrown)
    {
        SeasonLook.EnsureGlobals(); // 0.32: the far shader reads the season's tint and snow
        _shader ??= new Shader { Code = ShaderCode };
        var m = new ShaderMaterial { Shader = _shader };
        m.SetShaderParameter("albedo_trunk", trunk);
        m.SetShaderParameter("albedo_crown", crown);
        m.SetShaderParameter("roughness_trunk", roughTrunk);
        m.SetShaderParameter("roughness_crown", roughCrown);
        m.SetShaderParameter("fade_begin", _fade.Begin);
        m.SetShaderParameter("fade_end", _fade.End);
        Materials.Add(m);
        return m;
    }

    /// <summary>Albedo and roughness of a near decoration surface, so near and far always match.</summary>
    static (Color Albedo, float Roughness) Near(int kind, int surface, Color fallback, float roughness)
    {
        var mesh = Decorations.Get(kind);
        var material = mesh != null && surface < mesh.GetSurfaceCount() ? mesh.SurfaceGetMaterial(surface) : null;
        if (material is BaseMaterial3D b) return (b.AlbedoColor, b.Roughness);
        if (material is ShaderMaterial sm) // crowns: canopy_crown.gdshader (albedo, roughness)
        {
            var albedo = sm.GetShaderParameter("albedo");
            var rough = sm.GetShaderParameter("roughness");
            if (albedo.VariantType == Variant.Type.Color)
                return (albedo.AsColor(), rough.VariantType == Variant.Type.Float ? (float)rough.AsDouble() : roughness);
        }
        return (fallback, roughness);
    }

    sealed class MeshBuilder
    {
        readonly List<Vector3> _v = new(), _n = new();
        readonly List<Vector2> _uv = new();

        /// <summary>
        /// Triangle facing <paramref name="outward"/>, with per-vertex normals; part 0 = trunk, 1 = crown;
        /// shade darkens the albedo per vertex (1 = unchanged).
        /// </summary>
        public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, Vector3 outward, float part,
            float sa = 1f, float sb = 1f, float sc = 1f)
        {
            var face = (c - a).Cross(b - a);
            if (face.Dot(outward) < 0f)
            {
                (b, c) = (c, b);
                (nb, nc) = (nc, nb);
                (sb, sc) = (sc, sb);
            }
            _v.Add(a); _v.Add(b); _v.Add(c);
            _n.Add(na.Normalized()); _n.Add(nb.Normalized()); _n.Add(nc.Normalized());
            _uv.Add(new Vector2(part, sa)); _uv.Add(new Vector2(part, sb)); _uv.Add(new Vector2(part, sc));
        }

        /// <summary>Flat-shaded triangle.</summary>
        public void Flat(Vector3 a, Vector3 b, Vector3 c, Vector3 outward, float part)
        {
            var n = (c - a).Cross(b - a);
            if (n.Dot(outward) < 0f) n = -n;
            Tri(a, b, c, n, n, n, outward, part);
        }

        public ArrayMesh Commit(Material material)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = _v.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = _n.ToArray();
            arrays[(int)Mesh.ArrayType.TexUV] = _uv.ToArray();
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(0, material);
            return mesh;
        }
    }

    /// <summary>Tapered prism trunk (three sides, no caps).</summary>
    static void Trunk(MeshBuilder mb, float bottomRadius, float topRadius, float height)
    {
        const int n = 3;
        for (int i = 0; i < n; i++)
        {
            float a0 = i * Mathf.Tau / n + 0.5f, a1 = (i + 1) * Mathf.Tau / n + 0.5f;
            var d0 = new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0));
            var d1 = new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1));
            Vector3 b0 = d0 * bottomRadius, b1 = d1 * bottomRadius;
            Vector3 t0 = d0 * topRadius + new Vector3(0f, height, 0f), t1 = d1 * topRadius + new Vector3(0f, height, 0f);
            var outward = d0 + d1;
            mb.Tri(b0, b1, t1, d0, d1, d1, outward, 0f);
            mb.Tri(b0, t1, t0, d0, d1, d0, outward, 0f);
        }
    }

    /// <summary>Radius factor that gives a regular polygon the area of its circumscribed circle.</summary>
    static float AreaScale(int sides) => Mathf.Sqrt(Mathf.Tau / (sides * Mathf.Sin(Mathf.Tau / sides)));

    /// <summary>Thinnest trunk: three triangles meeting at the top (for trees a few pixels tall).</summary>
    static void Spike(MeshBuilder mb, float radius, float height)
    {
        var top = new Vector3(0f, height, 0f);
        for (int i = 0; i < 3; i++)
        {
            float a0 = i * Mathf.Tau / 3 + 0.5f, a1 = (i + 1) * Mathf.Tau / 3 + 0.5f;
            var d0 = new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0));
            var d1 = new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1));
            mb.Tri(d0 * radius, d1 * radius, top, d0, d1, d0 + d1, d0 + d1, 0f);
        }
    }

    /// <summary>Cone without base, smooth normals like the near <c>CylinderMesh</c> cones.</summary>
    static void Cone(MeshBuilder mb, float y, float radius, float height, int sides, float phase)
    {
        var apex = new Vector3(0f, y + height, 0f);
        radius *= AreaScale(sides) / AreaScale(7); // same base area as the seven-sided near cone
        for (int i = 0; i < sides; i++)
        {
            float a0 = phase + i * Mathf.Tau / sides, a1 = phase + (i + 1) * Mathf.Tau / sides, am = (a0 + a1) * 0.5f;
            var p0 = new Vector3(Mathf.Cos(a0) * radius, y, Mathf.Sin(a0) * radius);
            var p1 = new Vector3(Mathf.Cos(a1) * radius, y, Mathf.Sin(a1) * radius);
            Vector3 N(float a) => new(Mathf.Cos(a) * height, radius, Mathf.Sin(a) * height);
            mb.Tri(p0, p1, apex, N(a0), N(a1), N(am), N(am), 1f);
        }
    }

    /// <summary>Low-poly ellipsoid with smooth normals: apex, rings at the given latitudes (degrees), bottom apex.</summary>
    static void Blob(MeshBuilder mb, Vector3 centre, Vector3 radii, int sides, float[] latitudes, float phase, float lowShade = 1f)
    {
        var rings = new List<Vector3[]> { new[] { new Vector3(0f, 1f, 0f) } };
        foreach (float lat in latitudes)
        {
            float la = Mathf.DegToRad(lat);
            var ring = new Vector3[sides];
            for (int i = 0; i < sides; i++)
            {
                float a = phase + i * Mathf.Tau / sides;
                ring[i] = new Vector3(Mathf.Cos(a) * Mathf.Cos(la), Mathf.Sin(la), Mathf.Sin(a) * Mathf.Cos(la));
            }
            rings.Add(ring);
        }
        rings.Add(new[] { new Vector3(0f, -1f, 0f) });

        // Rings sit on a slightly larger ellipsoid, so the polygon covers the same area as the
        // ellipse (an inscribed pentagon covers only 76 % of it): far trees look as dense as near ones.
        float k = AreaScale(sides);
        Vector3 P(Vector3 u) => centre + new Vector3(u.X * k, u.Y, u.Z * k) * radii;
        Vector3 N(Vector3 u) => new(u.X / radii.X, u.Y / radii.Y, u.Z / radii.Z);
        // The near crown's lower side spheres darken its lower half; one blob gets that as a gradient.
        float S(Vector3 u) => Mathf.Lerp(lowShade, 1f, Mathf.SmoothStep(-0.7f, 0.6f, u.Y));
        for (int r = 0; r + 1 < rings.Count; r++)
        {
            var top = rings[r];
            var bottom = rings[r + 1];
            for (int i = 0; i < sides; i++)
            {
                int j = (i + 1) % sides;
                if (top.Length == 1)
                {
                    Vector3 a = top[0], b = bottom[i], c = bottom[j];
                    mb.Tri(P(a), P(b), P(c), N(a), N(b), N(c), N(a + b + c), 1f, S(a), S(b), S(c));
                }
                else if (bottom.Length == 1)
                {
                    Vector3 a = top[i], b = top[j], c = bottom[0];
                    mb.Tri(P(a), P(b), P(c), N(a), N(b), N(c), N(a + b + c), 1f, S(a), S(b), S(c));
                }
                else
                {
                    Vector3 a = top[i], b = top[j], c = bottom[j], d = bottom[i];
                    mb.Tri(P(a), P(b), P(c), N(a), N(b), N(c), N(a + b + c), 1f, S(a), S(b), S(c));
                    mb.Tri(P(a), P(c), P(d), N(a), N(c), N(d), N(a + c + d), 1f, S(a), S(c), S(d));
                }
            }
        }
    }

    /// <summary>
    /// Conifer. Grade 0: the three crown tiers of the near mesh (Decorations.BuildConifer) as
    /// five-sided cones and a three-sided trunk (21 triangles instead of about 160). Grade 1: one
    /// cone over the same height and a spike trunk (8 triangles).
    /// </summary>
    static Mesh BuildConifer(int grade)
    {
        var trunk = Near((int)TreeKind.Conifer, 0, new Color(0.36f, 0.25f, 0.16f), 0.9f);
        var crown = Near((int)TreeKind.Conifer, 1, new Color(0.16f, 0.34f, 0.19f), 0.9f);
        var mb = new MeshBuilder();
        if (grade == 0)
        {
            Trunk(mb, 0.24f, 0.18f, 2.0f);
            float y = 1.6f;
            foreach (var (radius, height) in new[] { (2.3f, 3.2f), (1.85f, 2.8f), (1.3f, 2.4f) })
            {
                Cone(mb, y, radius, height, 5, 0f);
                y += height * 0.55f;
            }
        }
        else
        {
            Spike(mb, 0.24f, 2.0f);
            Cone(mb, 1.3f, 2.25f, 6.0f, 5, 0f);
        }
        return mb.Commit(Material(trunk.Albedo, crown.Albedo, trunk.Roughness, crown.Roughness));
    }

    /// <summary>
    /// Broadleaf. The three crown spheres of the near mesh (Decorations.BuildBroadleaf) merged into
    /// one ellipsoid over the same extent. Grade 0: six sides, two rings and a three-sided trunk
    /// (30 triangles instead of about 300). Grade 1: five sides, one ring, spike trunk (13 triangles).
    /// </summary>
    static Mesh BuildBroadleaf(int grade)
    {
        var trunk = Near((int)TreeKind.Broadleaf, 0, new Color(0.38f, 0.27f, 0.17f), 0.9f);
        var crown = Near((int)TreeKind.Broadleaf, 1, new Color(0.30f, 0.47f, 0.19f), 0.9f);
        var mb = new MeshBuilder();
        var centre = new Vector3(0.08f, 4.25f, 0f);
        var radii = new Vector3(2.2f, 1.75f, 2.0f);
        if (grade == 0)
        {
            Trunk(mb, 0.28f, 0.2f, 2.9f);
            Blob(mb, centre, radii, 6, new[] { 38f, -18f }, 0.3f, 0.62f);
        }
        else
        {
            Spike(mb, 0.28f, 3.0f);
            Blob(mb, centre, radii, 5, new[] { 8f }, 0.3f, 0.72f);
        }
        return mb.Commit(Material(trunk.Albedo, crown.Albedo, trunk.Roughness, crown.Roughness));
    }

    /// <summary>Rock: one flat-shaded jittered lump (two rings and a top), like the upper half of the near rock.</summary>
    static Mesh BuildRock()
    {
        var rock = Near(TileBuilder.RockKind, 0, new Color(0.47f, 0.44f, 0.40f), 0.95f);
        var mb = new MeshBuilder();
        const int n = 6;
        var low = new Vector3[n];
        var high = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            ulong h = SplitMix64.Hash(7, i, 0, 9);
            float a0 = i * Mathf.Tau / n, a1 = a0 + Mathf.Tau / (2 * n);
            float j0 = 1f + ((float)SplitMix64.Unit(h, 0) - 0.5f) * 0.3f, j1 = 1f + ((float)SplitMix64.Unit(h, 1) - 0.5f) * 0.3f;
            low[i] = new Vector3(Mathf.Cos(a0) * 1.0f * j0, -0.22f, Mathf.Sin(a0) * 1.0f * j0);
            high[i] = new Vector3(Mathf.Cos(a1) * 0.72f * j1, 0.3f + ((float)SplitMix64.Unit(h, 2) - 0.5f) * 0.1f, Mathf.Sin(a1) * 0.72f * j1);
        }
        var top = new Vector3(0.08f, 0.62f, -0.05f);
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            var outward = low[i] + low[j] + high[i];
            mb.Flat(low[i], low[j], high[i], outward with { Y = 0.2f }, 1f);
            mb.Flat(low[j], high[j], high[i], (low[j] + high[j] + high[i]) with { Y = 0.4f }, 1f);
            mb.Flat(high[i], high[j], top, Vector3.Up + (high[i] + high[j]) * 0.3f, 1f);
        }
        var rockMaterial = Material(rock.Albedo, rock.Albedo, rock.Roughness, rock.Roughness);
        rockMaterial.SetShaderParameter("seasonal", 0f); // 0.32: rocks keep their colour
        rockMaterial.SetMeta("rock", true);
        return mb.Commit(rockMaterial);
    }
}
