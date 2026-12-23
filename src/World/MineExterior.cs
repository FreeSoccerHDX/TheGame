using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.38 (agent D): the outside of the mine, drawn anew ("Minen-Details von außen 600 % besser, vor allem der Teil, der zum Berg
// connected"). One builder makes the whole exterior as three meshes (lit rock and timber with vertex colours, the unshaded
// dark tunnel, the glowing lamps): about 3 draw calls and ~3 000 triangles per mine, built once per mine and rebuilt only when
// its footprint, base height, level, vein, construction stage or the ground around it change. Materials are shared.
//
// The rock mass is a height field over the footprint, the strip up to the wall (MineBodyRules fill boxes) and a margin
// around it, sampled from the real terrain (local heights T): inside the mine body it is max(the hill over the portal, the
// terrain dilated forward + 0.3 m), so it always lies on or above the cliff and meets it without a seam (two continuous
// height fields cannot leave a gap); outside the body it is clamped to the terrain (a thin skin on unwalkable steep faces,
// buried on walkable ground), so nothing solid-looking stands where the hero can walk (the hitbox = the body boxes). The
// outermost ring is buried, the front of the mass is a rough rock face with the tunnel mouth cut out. The portal (posts,
// lintel, knee braces, raking shores, crown log, sign), the dark tunnel with timber sets and rails going in, the cart, the
// ore heap under a lean-to, the spoil heap, tools, lanterns and rubble stand in the 1 m yard of the footprint in front of
// the face. Level 2 adds iron straps, a second lantern, a barrow and pit props; level 3 a stone portal and a winch on top.
// Iron veins colour the ore heap, the cart load and streaks around the mouth rust red, coal veins black.
// Local frame as every building model: origin at the footprint centre on the base, front (portal) towards −Z, W along X.
public static class MineExterior
{
    /// <summary>The rock face with the tunnel mouth (local z; the footprint's front edge is at −D/2).</summary>
    public const float FaceZ = -1.0f;
    const float OpenHalf = 0.75f, OpenH = 2.05f, HillAtFace = 3.1f;
    const float Step = 0.5f;

    /// <summary>What to build.</summary>
    public sealed class Spec
    {
        public float W = 5f, D = 4f;
        /// <summary>Terrain height (m, relative to the base) at local (x, z).</summary>
        public Func<float, float, float> T = (_, _) => 0f;
        /// <summary>Solid rectangles in local coordinates (x0, z0, x1, z1): the footprint and the fill boxes.</summary>
        public List<(float X0, float Z0, float X1, float Z1)> Body = new();
        /// <summary>How high the wall behind rises (m).</summary>
        public float Rise = 4f;
        /// <summary>0 = level 1, 1 = level 2, 2 = level 3.</summary>
        public int Tier;
        public VeinKind Ore;
        /// <summary>0..2 = under construction (stages), 3 = finished.</summary>
        public int Stage = 3;
        public int Seed;
        /// <summary>How far the grid reaches behind the back edge (m).</summary>
        public float Behind = MineBodyRules.MaxFill + 2f;
        /// <summary>How far the grid reaches beside the footprint (m).</summary>
        public float Beside = MineBodyRules.Shoulder + 1f;
    }

    // ---------------------------------------------------------------- materials (shared)

    static StandardMaterial3D _lit, _dark, _glow;

    /// <summary>
    /// The rock mass: the terrain's own rock texture (layer "Fels" of its Texture2DArray, the same world projection, tint,
    /// macro noise and saturation as terrain.gdshader), so it meets the cliff without a colour seam; COLOR.rgb tints each
    /// facet (low-poly look, ore streaks), COLOR.a blends in the grass layer (flat tops), snow in winter like the terrain.
    /// </summary>
    static ShaderMaterial Mass => MassOf(Gnomeworks.Game.Biome.Grassland);

    static readonly ShaderMaterial[] _masses = new ShaderMaterial[Gnomeworks.Game.BiomeRules.Count];

    /// <summary>The rock mass with the ground of a biome on its flat tops.</summary>
    static ShaderMaterial MassOf(Gnomeworks.Game.Biome biome)
    {
        if (_masses[(int)biome] is { } known) return known;
        var terrain = TerrainMaterials.Terrain;
        var m = new ShaderMaterial { Shader = _massShader ??= new Shader { Code = MassShader } };
        m.SetShaderParameter("ground_tex", terrain.GetShaderParameter("ground_tex"));
        m.SetShaderParameter("macro_noise", terrain.GetShaderParameter("macro_noise"));
        var (layer, tint) = biome switch
        {
            Gnomeworks.Game.Biome.Forest => (WorldGenerator.Forest, Vector3.One),
            Gnomeworks.Game.Biome.Jungle => (WorldGenerator.Jungle, Vector3.One),
            Gnomeworks.Game.Biome.Savanna => (WorldGenerator.DryGrass, new Vector3(1.13f, 0.97f, 0.62f)),
            Gnomeworks.Game.Biome.Desert => (WorldGenerator.Sand, new Vector3(1.07f, 0.98f, 0.82f)),
            Gnomeworks.Game.Biome.Snow => (WorldGenerator.Snow, new Vector3(0.80f, 0.84f, 0.89f)),
            _ => (WorldGenerator.Grass, Vector3.One),
        };
        bool seasons = biome is Gnomeworks.Game.Biome.Grassland or Gnomeworks.Game.Biome.Forest;
        m.SetShaderParameter("top_layer", (float)layer);
        m.SetShaderParameter("top_tint", tint);
        m.SetShaderParameter("seasonal", seasons ? 1f : 0f);
        m.SetShaderParameter("snow_always", biome == Gnomeworks.Game.Biome.Snow ? 1f : 0f);
        return _masses[(int)biome] = m;
    }

    static Shader _massShader;

    /// <summary>Gives a built exterior the ground of the biome it stands in.</summary>
    public static void Dress(Node3D set, Gnomeworks.Game.Biome biome)
    {
        if (set == null || biome == Gnomeworks.Game.Biome.Grassland) return;
        foreach (var child in set.FindChildren("*", "MeshInstance3D", true, false))
            if (child is MeshInstance3D mi && mi.MaterialOverride == Mass) mi.MaterialOverride = MassOf(biome);
    }

    const string MassShader = @"shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, diffuse_burley, specular_schlick_ggx;
uniform sampler2DArray ground_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D macro_noise : filter_linear_mipmap, repeat_enable;
global uniform vec4 season_ground;
uniform float top_layer = 0.0;
uniform vec3 top_tint = vec3(1.0);
uniform float seasonal = 1.0;
uniform float snow_always = 0.0;
varying vec3 v_world;
void vertex() {
	v_world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}
vec3 layer(float i, vec2 uv, vec2 uvl) {
	return mix(texture(ground_tex, vec3(uv, i)).rgb, texture(ground_tex, vec3(uvl, i)).rgb, 0.42);
}
void fragment() {
	vec2 uv = v_world.xz / 16.0;
	vec2 uvl = v_world.xz / 64.0 + vec2(0.31, 0.67);
	vec3 rock = layer(4.0, uv, uvl) * vec3(1.08, 1.0, 0.88);
	vec3 grass = layer(top_layer, uv, uvl) * top_tint * mix(vec3(1.0), season_ground.rgb, seasonal);
	float white = max(season_ground.a * seasonal, snow_always);
	vec3 col = mix(rock * COLOR.rgb, grass, clamp(COLOR.a, 0.0, 1.0));
	vec3 wn = normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz);
	if (white > 0.001) {
		vec3 snow = layer(5.0, uv, uvl);
		float n = texture(macro_noise, v_world.xz / 64.0).r;
		float cover = smoothstep(0.6, 0.85, wn.y) * smoothstep(n * 0.6, n * 0.6 + 0.3, white);
		col = mix(col, snow * vec3(0.80, 0.84, 0.89), cover);
	}
	float m1 = texture(macro_noise, v_world.xz / 128.0).r;
	float m2 = texture(macro_noise, v_world.xz / 32.0 + vec2(0.37, 0.71)).r;
	col *= 1.0 + (m1 - 0.5) * 0.48 + (m2 - 0.5) * 0.08;
	float lum = dot(col, vec3(0.299, 0.587, 0.114));
	ALBEDO = mix(vec3(lum), col, 0.86);
	ROUGHNESS = 0.93;
	SPECULAR = 0.25;
}
";

    static StandardMaterial3D Lit => _lit ??= new StandardMaterial3D
    {
        VertexColorUseAsAlbedo = true,
        VertexColorIsSrgb = true,
        Roughness = 0.93f,
    };

    static StandardMaterial3D Dark => _dark ??= new StandardMaterial3D
    {
        VertexColorUseAsAlbedo = true,
        VertexColorIsSrgb = true,
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
    };

    static StandardMaterial3D Glow => _glow ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(1f, 0.8f, 0.45f),
        EmissionEnabled = true,
        Emission = new Color(1f, 0.68f, 0.28f),
        EmissionEnergyMultiplier = 2.6f,
    };

    // ---------------------------------------------------------------- colours

    static readonly Color RockA = new(0.50f, 0.47f, 0.43f), RockB = new(0.38f, 0.36f, 0.33f), RockC = new(0.60f, 0.57f, 0.52f);
    static readonly Color Moss = new(0.33f, 0.45f, 0.21f), Grass = new(0.36f, 0.50f, 0.23f), Dirt = new(0.36f, 0.29f, 0.21f);
    static readonly Color Wood = new(0.52f, 0.36f, 0.20f), WoodDark = new(0.33f, 0.22f, 0.13f), WoodOld = new(0.42f, 0.33f, 0.24f);
    static readonly Color Iron = new(0.22f, 0.22f, 0.24f), Rust = new(0.42f, 0.24f, 0.15f), Rope = new(0.62f, 0.53f, 0.36f);
    static readonly Color Spoil = new(0.47f, 0.42f, 0.36f), Stone = new(0.64f, 0.62f, 0.58f), Hewn = new(0.58f, 0.55f, 0.50f);

    static Color OreColor(VeinKind k) => k switch
    {
        VeinKind.Iron => new Color(0.56f, 0.29f, 0.17f),
        VeinKind.Coal => new Color(0.10f, 0.10f, 0.11f),
        _ => Stone,
    };

    // ---------------------------------------------------------------- noise

    static float Hash(int x, int z, int s)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + z * 668265263 + s * 1442695041);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / (float)0xFFFFFF * 2f - 1f;
        }
    }

    static float Noise(float x, float z, int s)
    {
        int x0 = Mathf.FloorToInt(x), z0 = Mathf.FloorToInt(z);
        float fx = x - x0, fz = z - z0;
        fx = fx * fx * (3 - 2 * fx);
        fz = fz * fz * (3 - 2 * fz);
        float a = Mathf.Lerp(Hash(x0, z0, s), Hash(x0 + 1, z0, s), fx);
        float b = Mathf.Lerp(Hash(x0, z0 + 1, s), Hash(x0 + 1, z0 + 1, s), fx);
        return Mathf.Lerp(a, b, fz);
    }

    static float Smooth(float a, float b, float v) => Mathf.SmoothStep(a, b, v);

    // ---------------------------------------------------------------- mesh kit

    /// <summary>Flat-shaded triangles with a colour each (one surface).</summary>
    sealed class Kit
    {
        readonly List<Vector3> _v = new();
        readonly List<Vector3> _n = new();
        readonly List<Color> _c = new();
        public int Triangles => _v.Count / 3;

        /// <summary>A triangle whose front faces <paramref name="outward"/> (Godot: clockwise seen from the front).</summary>
        public void Tri(Vector3 a, Vector3 b, Vector3 c, Color col, Vector3 outward)
        {
            var m = (b - a).Cross(c - a);
            if (m.LengthSquared() < 1e-10f) return;
            if (m.Dot(outward) > 0)
            {
                (b, c) = (c, b);
                m = -m;
            }
            var n = (-m).Normalized();
            _v.Add(a);
            _v.Add(b);
            _v.Add(c);
            for (int i = 0; i < 3; i++)
            {
                _n.Add(n);
                _c.Add(col);
            }
        }

        /// <summary>The same with the grass share (alpha) per corner (0.40).</summary>
        public void Tri(Vector3 a, Vector3 b, Vector3 c, Color col, Vector3 outward, float ga, float gb, float gc)
        {
            int at = _c.Count;
            Tri(a, b, c, col, outward);
            if (_c.Count == at) return;
            for (int i = at; i < at + 3; i++) _c[i] = new Color(col.R, col.G, col.B, _v[i] == a ? ga : _v[i] == b ? gb : gc);
        }

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col, Vector3 outward)
        {
            Tri(a, b, c, col, outward);
            Tri(a, c, d, col, outward);
        }

        /// <summary>A box: centre, half sizes, basis (rotation).</summary>
        public void Box(Vector3 centre, Vector3 half, Basis basis, Color col, bool bottom = false)
        {
            Vector3 X = basis.X * half.X, Y = basis.Y * half.Y, Z = basis.Z * half.Z;
            Vector3 P(int sx, int sy, int sz) => centre + X * sx + Y * sy + Z * sz;
            Quad(P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1), col, basis.Y);
            if (bottom) Quad(P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1), P(-1, -1, 1), col * 0.8f, -basis.Y);
            Quad(P(-1, -1, -1), P(1, -1, -1), P(1, 1, -1), P(-1, 1, -1), col * 0.93f, -basis.Z);
            Quad(P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1), col * 0.93f, basis.Z);
            Quad(P(-1, -1, -1), P(-1, -1, 1), P(-1, 1, 1), P(-1, 1, -1), col * 0.88f, -basis.X);
            Quad(P(1, -1, -1), P(1, -1, 1), P(1, 1, 1), P(1, 1, -1), col * 0.88f, basis.X);
        }

        public void Box(Vector3 centre, Vector3 size, Color col, Vector3? rotDeg = null, bool bottom = false) =>
            Box(centre, size * 0.5f, rotDeg is { } r ? Basis.FromEuler(r * (Mathf.Pi / 180f)) : Basis.Identity, col, bottom);

        /// <summary>A square beam from <paramref name="a"/> to <paramref name="b"/>.</summary>
        public void Beam(Vector3 a, Vector3 b, float thick, Color col, float width = -1)
        {
            var dir = b - a;
            float len = dir.Length();
            if (len < 1e-4f) return;
            var y = dir / len;
            var x = Mathf.Abs(y.Y) > 0.9f ? Vector3.Right : y.Cross(Vector3.Up).Normalized();
            var z = x.Cross(y).Normalized();
            Box((a + b) * 0.5f, new Vector3((width > 0 ? width : thick) * 0.5f, len * 0.5f, thick * 0.5f), new Basis(x, y, z), col);
        }

        /// <summary>A round log or rod from <paramref name="a"/> to <paramref name="b"/> (<paramref name="sides"/>-gon, with caps).</summary>
        public void Rod(Vector3 a, Vector3 b, float r, Color col, int sides = 6)
        {
            var dir = b - a;
            float len = dir.Length();
            if (len < 1e-4f) return;
            var y = dir / len;
            var x = Mathf.Abs(y.Y) > 0.9f ? Vector3.Right : y.Cross(Vector3.Up).Normalized();
            var z = x.Cross(y).Normalized();
            var mid = (a + b) * 0.5f;
            for (int i = 0; i < sides; i++)
            {
                float a0 = i * Mathf.Tau / sides, a1 = (i + 1) * Mathf.Tau / sides;
                var o0 = (x * Mathf.Cos(a0) + z * Mathf.Sin(a0)) * r;
                var o1 = (x * Mathf.Cos(a1) + z * Mathf.Sin(a1)) * r;
                Quad(a + o0, a + o1, b + o1, b + o0, col * (0.88f + 0.12f * Mathf.Cos(a0 + 0.6f)), o0 + o1);
                Tri(a, a + o0, a + o1, col * 0.8f, -y);
                Tri(b, b + o0, b + o1, col * 0.95f, y);
            }
        }

        static readonly Vector3[] Ico = MakeIco();
        static readonly int[] IcoF =
        {
            0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
            3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
        };

        static Vector3[] MakeIco()
        {
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            var v = new[]
            {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1),
            };
            for (int i = 0; i < v.Length; i++) v[i] = v[i].Normalized();
            return v;
        }

        /// <summary>A lumpy faceted rock (jittered icosahedron), squashed by <paramref name="scale"/>.</summary>
        public void Lump(Vector3 centre, float r, Vector3 scale, Color col, int seed, float yaw = 0f, float jitter = 0.28f, float shade = 0.12f)
        {
            var p = new Vector3[12];
            var basis = new Basis(Vector3.Up, yaw);
            for (int i = 0; i < 12; i++)
            {
                float k = 1f + jitter * Hash(i, seed, 7);
                var v = Ico[i] * k * r;
                p[i] = centre + basis * new Vector3(v.X * scale.X, v.Y * scale.Y, v.Z * scale.Z);
            }
            for (int f = 0; f < 20; f++)
            {
                var a = p[IcoF[f * 3]];
                var b = p[IcoF[f * 3 + 1]];
                var c = p[IcoF[f * 3 + 2]];
                var mid = (a + b + c) / 3f;
                float tone = 1f + shade * Hash(f, seed, 3);
                Tri(a, b, c, col * tone, mid - centre);
            }
        }

        public MeshInstance3D Commit(string name, Material mat, bool shadows = true)
        {
            if (_v.Count == 0) return null;
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = _v.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = _n.ToArray();
            arrays[(int)Mesh.ArrayType.Color] = _c.ToArray();
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            return new MeshInstance3D
            {
                Name = name, // named: StaticBatch leaves it alone (it would replace the vertex colours)
                Mesh = mesh,
                MaterialOverride = mat,
                CastShadow = shadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
            };
        }
    }

    // ---------------------------------------------------------------- build

    /// <summary>Triangles of the last built exterior (tests, profiler notes).</summary>
    public static int LastTriangles { get; private set; }

    /// <summary>The rock height field of one build (grid lines and heights relative to the base).</summary>
    sealed class Field
    {
        public List<float> Xs, Zs;
        public float[,] H;

        /// <summary>Bilinear height at local (x, z); NaN outside the grid.</summary>
        public float At(float x, float z)
        {
            int i = Xs.FindLastIndex(v => v <= x), j = Zs.FindLastIndex(v => v <= z);
            if (i < 0 || j < 0 || i >= Xs.Count - 1 || j >= Zs.Count - 1) return float.NaN;
            float fx = (x - Xs[i]) / (Xs[i + 1] - Xs[i]), fz = (z - Zs[j]) / (Zs[j + 1] - Zs[j]);
            return Mathf.Lerp(Mathf.Lerp(H[i, j], H[i + 1, j], fx), Mathf.Lerp(H[i, j + 1], H[i + 1, j + 1], fx), fz);
        }
    }

    /// <summary>0.49: the triangles of an exterior, not yet a node.</summary>
    public sealed class Shape
    {
        internal readonly object Mass, Lit, Dark, Glow;
        public readonly float Rise;

        internal Shape(object mass, object lit, object dark, object glow, float rise) => (Mass, Lit, Dark, Glow, Rise) = (mass, lit, dark, glow, rise);
    }

    /// <summary>Builds the exterior as a node with up to three meshes ("Rock", "Tunnel", "Lamps").</summary>
    public static Node3D Build(Spec s, string name) => Commit(Compute(s), name);

    /// <summary>0.49: the expensive part (heights and triangles, 20–100 ms), on any thread.</summary>
    public static Shape Compute(Spec s)
    {
        var mass = new Kit();
        var lit = new Kit();
        var dark = new Kit();
        var glow = new Kit();
        var field = RockMass(s, mass, dark);
        Tunnel(s, lit, dark);
        Portal(s, lit, glow);
        Yard(s, lit, glow);
        if (s.Tier >= 2 && s.Stage >= 3) Winch(s, lit, field);
        return new Shape(mass, lit, dark, glow, s.Rise);
    }

    /// <summary>0.49: the node of a computed exterior (main thread).</summary>
    public static Node3D Commit(Shape shape, string name)
    {
        Kit mass = (Kit)shape.Mass, lit = (Kit)shape.Lit, dark = (Kit)shape.Dark, glow = (Kit)shape.Glow;
        var root = new Node3D { Name = name };
        LastTriangles = mass.Triangles + lit.Triangles + dark.Triangles + glow.Triangles;
        root.SetMeta("triangles", LastTriangles);
        if (mass.Commit("Rock", Mass) is { } m) root.AddChild(m);
        if (lit.Commit("Props", Lit) is { } a) root.AddChild(a);
        if (dark.Commit("Tunnel", Dark, false) is { } b) root.AddChild(b);
        if (glow.Commit("Lamps", Glow, false) is { } c) root.AddChild(c);
        return root;
    }

    // ---------------------------------------------------------------- rock mass

    /// <summary>Grid lines along X: every half metre, plus the tunnel mouth's edges.</summary>
    static List<float> XLines(float half)
    {
        var xs = new List<float>();
        for (float x = -half; x <= half + 1e-3f; x += Step) xs.Add(MathF.Round(x * 2f) / 2f);
        foreach (float e in new[] { -OpenHalf, OpenHalf })
            if (!xs.Contains(e)) xs.Add(e);
        xs.Sort();
        return xs;
    }

    static bool InBody(Spec s, float x, float z, float shrink)
    {
        foreach (var (x0, z0, x1, z1) in s.Body)
            if (x > x0 + shrink && x < x1 - shrink && z > z0 + shrink && z < z1 - shrink) return true;
        return false;
    }

    /// <summary>The height of the rock mass (relative to the base) on the grid (also used by the tour's gap check through the mesh).</summary>
    static float[,] Heights(Spec s, List<float> xs, List<float> zs, float[,] t)
    {
        int nx = xs.Count, nz = zs.Count;
        var h = new float[nx, nz];
        float cap = Mathf.Max(s.Rise + 0.35f, HillAtFace + 0.2f);
        // Per node: in the body (box edges included), steep (unwalkable) ground.
        var inB = new bool[nx, nz];
        var steep = new bool[nx, nz];
        for (int i = 0; i < nx; i++)
        for (int j = 0; j < nz; j++)
        {
            inB[i, j] = InBody(s, xs[i], zs[j], -0.01f);
            int i0 = Math.Max(0, i - 1), i1 = Math.Min(nx - 1, i + 1), j0 = Math.Max(0, j - 1), j1 = Math.Min(nz - 1, j + 1);
            float gx = (t[i1, j] - t[i0, j]) / Mathf.Max(0.01f, xs[i1] - xs[i0]);
            float gz = (t[i, j1] - t[i, j0]) / Mathf.Max(0.01f, zs[j1] - zs[j0]);
            steep[i, j] = Mathf.Sqrt(gx * gx + gz * gz) > 0.8f;
        }
        for (int i = 0; i < nx; i++)
        for (int j = 0; j < nz; j++)
        {
            float x = xs[i], z = zs[j], tt = t[i, j];
            // The terrain dilated forward (the wall leans over its foot as a rock buttress); distances to walkable ground
            // outside the body and to the body.
            float dil = float.MinValue, dWalk = 3f, dBody = 3f;
            for (int a = Math.Max(0, i - 6); a <= Math.Min(nx - 1, i + 6); a++)
            for (int b = Math.Max(0, j - 6); b <= Math.Min(nz - 1, j + 6); b++)
            {
                float dx = xs[a] - x, dz = zs[b] - z;
                float d = Mathf.Sqrt(dx * dx + dz * dz);
                if (d > 3f) continue;
                if (d <= 2.5f) dil = Mathf.Max(dil, t[a, b] - 1.25f * d);
                if (!inB[a, b] && !steep[a, b]) dWalk = Mathf.Min(dWalk, d);
                if (inB[a, b]) dBody = Mathf.Min(dBody, d);
            }
            // The hill over the portal: rising backwards, falling off beside the footprint.
            float side = Smooth(s.W / 2f - 1.2f, s.W / 2f + 0.9f, Mathf.Abs(x));
            float hill = (HillAtFace + 0.45f * (z - FaceZ)) * (1f - 0.45f * side);
            hill = Mathf.Min(hill, cap);
            float lumps = 0.3f * Noise(x * 0.62f + s.Seed * 0.13f, z * 0.62f, s.Seed) + 0.08f * Noise(x * 1.7f, z * 1.7f, s.Seed + 1);
            float raw = Mathf.Max(hill, dil + 0.3f) + lumps;
            float v;
            if (inB[i, j])
            {
                // A flank towards walkable ground beside the body: low skin at the edge, at least 1.6 m within 0.6 m (solid to
                // the eye where the hitbox starts), then tapering up to the full mass over 2.5 m (0.38: no vertical cliff).
                float full = Mathf.Max(0f, raw - tt - 0.35f);
                float w = Mathf.Clamp(dWalk / 0.6f, 0f, 1f);
                v = tt + 0.35f + Mathf.Min(Mathf.Max(full, 1.25f), Mathf.Max(1.25f * w, full * Smooth(0f, 2.5f, dWalk)));
            }
            else if (steep[i, j])
                v = Mathf.Min(raw, Mathf.Lerp(raw, tt + 0.6f - 0.45f * dBody, Smooth(0.3f, 1.8f, dBody))); // over the unwalkable wall: the mass runs on, then a skin
            else v = tt - 0.3f; // walkable ground outside: buried
            if (i == 0 || j == nz - 1 || i == nx - 1) v = Mathf.Min(v, tt - 0.45f); // the rim is buried
            h[i, j] = v;
        }
        return h;
    }

    // Tints of the rock mass (×the terrain's rock texture); alpha = grass.
    static readonly Color TintA = new(1f, 1f, 1f, 0f), TintB = new(0.78f, 0.78f, 0.8f, 0f), TintC = new(1.16f, 1.13f, 1.08f, 0f);
    static readonly Color TintMoss = new(0.72f, 0.95f, 0.6f, 0f), TintRubble = new(1.05f, 0.97f, 0.88f, 0f);

    static Color OreTint(VeinKind k) => k switch
    {
        VeinKind.Iron => new Color(1.35f, 0.72f, 0.5f, 0f),
        VeinKind.Coal => new Color(0.3f, 0.3f, 0.33f, 0f),
        _ => TintA,
    };

    static Color RockColour(Spec s, Vector3 c, Vector3 n)
    {
        float band = Mathf.Sin(c.Y * 2.1f + 1.3f * Noise(c.X * 0.8f, c.Z * 0.8f, s.Seed + 5));
        var col = band > 0.45f ? TintC : band < -0.5f ? TintB : TintA;
        col = col.Lerp(TintB, Mathf.Clamp(0.3f - c.Y * 0.1f, 0f, 0.3f)); // darker low down
        if (n.Y > 0.7f && Noise(c.X * 1.1f, c.Z * 1.1f, s.Seed + 11) > 0.3f) col = col.Lerp(TintMoss, 0.3f); // moss patches
        float k = 0.93f + 0.12f * Hash((int)(c.X * 7), (int)(c.Z * 7 + c.Y * 3), s.Seed);
        return new Color(col.R * k, col.G * k, col.B * k, col.A);
    }

    static Field RockMass(Spec s, Kit lit, Kit dark)
    {
        float halfX = s.W / 2f + s.Beside;
        var xs = XLines(halfX);
        var zs = new List<float>();
        for (float z = FaceZ; z <= s.D / 2f + s.Behind + 1e-3f; z += Step) zs.Add(z);
        int nx = xs.Count, nz = zs.Count;
        var t = new float[nx, nz];
        for (int i = 0; i < nx; i++)
        for (int j = 0; j < nz; j++)
            t[i, j] = s.T(xs[i], zs[j]);
        var h = Heights(s, xs, zs, t);
        Vector3 P(int i, int j) => new(xs[i], h[i, j], zs[j]);
        // Grass (0..1) at a node: flat, high and well above the terrain.

        var grass = new float[nx, nz];
        for (int i = 0; i < nx; i++)
        for (int j = 0; j < nz; j++)
        {
            int i0 = Math.Max(0, i - 1), i1 = Math.Min(nx - 1, i + 1), j0 = Math.Max(0, j - 1), j1 = Math.Min(nz - 1, j + 1);
            float gx = (h[i1, j] - h[i0, j]) / Mathf.Max(0.01f, xs[i1] - xs[i0]), gz = (h[i, j1] - h[i, j0]) / Mathf.Max(0.01f, zs[j1] - zs[j0]);
            float flat = 1f / Mathf.Sqrt(1f + gx * gx + gz * gz);
            grass[i, j] = Smooth(0.78f, 0.93f, flat) * Smooth(1.9f, 2.7f, h[i, j]) * Smooth(0.1f, 0.5f, h[i, j] - t[i, j])
                * (0.75f + 0.25f * Noise(xs[i] * 0.9f, zs[j] * 0.9f, s.Seed + 9));
        }
        float Grown(Vector3 v) => grass[xs.IndexOf(v.X), zs.IndexOf(v.Z)];
        // Top: the height field (flat shaded; quads split along the shorter diagonal).
        for (int i = 0; i < nx - 1; i++)
        for (int j = 0; j < nz - 1; j++)
        {
            Vector3 a = P(i, j), b = P(i + 1, j), c = P(i + 1, j + 1), d = P(i, j + 1);
            float ta = t[i, j], tb = t[i + 1, j], tc = t[i + 1, j + 1], td = t[i, j + 1];
            if (a.Y < ta && b.Y < tb && c.Y < tc && d.Y < td) continue; // all under the terrain: not drawn
            bool diag = Mathf.Abs(a.Y - c.Y) < Mathf.Abs(b.Y - d.Y);
            var (p, q, r, u) = diag ? (a, b, c, d) : (b, c, d, a);
            foreach (var (x1, x2, x3) in new[] { (p, q, r), (p, r, u) })
            {
                var m = (x2 - x1).Cross(x3 - x1);
                var n = m.Y < 0 ? -m : m;
                var cen = (x1 + x2 + x3) / 3f;
                var col = RockColour(s, cen, n.Normalized());
                // 0.40: the grass comes per corner, so it fades into the rock (whole facets of grass beside rock looked like
                // the meadow flickering through the mass).
                lit.Tri(x1, x2, x3, col, n, Grown(x1), Grown(x2), Grown(x3));
            }
        }
        // Front: a rough rock face from below the ground up to the top, the tunnel mouth cut out.
        int rows = 6;
        for (int i = 0; i < nx - 1; i++)
        {
            float x0 = xs[i], x1 = xs[i + 1];
            float top0 = h[i, 0], top1 = h[i + 1, 0];
            float bot0 = Mathf.Min(0f, t[i, 0]) - 0.6f, bot1 = Mathf.Min(0f, t[i + 1, 0]) - 0.6f;
            if (top0 < t[i, 0] && top1 < t[i + 1, 0]) continue;
            bool mouth = (x0 + x1) * 0.5f > -OpenHalf && (x0 + x1) * 0.5f < OpenHalf;
            if (mouth)
            {
                bot0 = OpenH;
                bot1 = OpenH;
            }
            Vector3 V(float x, float bot, float top, int r)
            {
                float k = r / (float)rows;
                float y = Mathf.Lerp(bot, top, k);
                float dz = 0f;
                bool nearMouth = Mathf.Abs(x) < OpenHalf + 0.45f && y < OpenH + 0.55f;
                if (r > 0 && r < rows && !nearMouth) dz = 0.2f * Noise(x * 1.9f, y * 1.9f, s.Seed + 3) - 0.08f; // rough: in and out
                if (Mathf.Abs(x) < 2.2f) dz = Mathf.Max(dz, 0f); // 0.40: only in behind the portal (rock came through the crown log and the sign)
                return new Vector3(x, y, FaceZ + dz);
            }
            for (int r = 0; r < rows; r++)
            {
                Vector3 a = V(x0, bot0, top0, r), b = V(x1, bot1, top1, r), c = V(x1, bot1, top1, r + 1), d = V(x0, bot0, top0, r + 1);
                var cen = (a + b + c + d) / 4f;
                var col = RockColour(s, cen, Vector3.Back);
                if (s.Ore != VeinKind.None && Noise(cen.X * 1.4f, cen.Y * 1.6f, s.Seed + 21) > 0.3f) col = OreTint(s.Ore); // the vein shows in the face
                lit.Quad(a, b, c, d, col, Vector3.Forward);
            }
        }
        // Rock cheeks either side of the yard, leaning on the face.
        foreach (float side in new[] { -1f, 1f })
        {
            float x = side * (s.W / 2f - 0.35f);
            float tz = s.T(x, FaceZ - 0.5f);
            lit.Lump(new Vector3(x, tz + 0.55f, FaceZ - 0.35f), 0.75f, new Vector3(0.75f, 1.25f, 0.8f), side < 0 ? TintB : TintA, s.Seed + (side < 0 ? 31 : 37), side * 0.4f);
            lit.Lump(new Vector3(x - side * 0.25f, tz + 1.55f, FaceZ - 0.05f), 0.55f, new Vector3(1.1f, 0.9f, 0.7f), TintA, s.Seed + (side < 0 ? 41 : 43), side * 1.1f);
            lit.Lump(new Vector3(x + side * 0.05f, tz + 0.2f, FaceZ - 0.95f), 0.42f, new Vector3(1.0f, 0.7f, 0.9f), TintC, s.Seed + (side < 0 ? 47 : 53), side * 2f);
        }
        // Scree along the flanks beside walkable ground (0.38): boulders half on the edge break up the side of the mass.
        int scree = 0;
        for (int i = 1; i < nx - 1 && scree < 18; i++)
        for (int j = 1; j < nz - 1 && scree < 18; j++)
        {
            float x = xs[i], z = zs[j];
            if (!InBody(s, x, z, -0.01f) || z < FaceZ + 0.2f || Mathf.Abs(x) < OpenHalf + 0.9f) continue;
            bool edge = false;
            float ox = 0f, oz = 0f;
            foreach (var (di, dj) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
            {
                int a = i + di, b = j + dj;
                if (InBody(s, xs[a], zs[b], -0.01f) || t[a, b] - t[i, j] > 0.6f) continue; // body, or the wall rising
                edge = true;
                ox += xs[a] - x;
                oz += zs[b] - z;
            }
            if (!edge || Hash(i, j, s.Seed + 91) < -0.2f) continue;
            var dir = new Vector3(ox, 0f, oz).Normalized();
            float r = 0.38f + 0.22f * Mathf.Abs(Hash(i, j, s.Seed + 93));
            var at = new Vector3(x, t[i, j] + r * 0.35f, z) + dir * 0.1f;
            lit.Lump(at, r, new Vector3(1.1f, 0.75f + 0.3f * Mathf.Abs(Hash(j, i, s.Seed + 95)), 1f), scree % 3 == 0 ? TintB : scree % 3 == 1 ? TintA : TintRubble, s.Seed + 500 + scree, Hash(i, j, s.Seed + 97) * 3f);
            scree++;
        }
        // Rubble at the foot of the face and along the sides (low: walkable outside the body).
        for (int k = 0; k < 22; k++)
        {
            float u = Hash(k, s.Seed, 61), v = Hash(k, s.Seed, 67);
            Vector3 at;
            if (k < 10) at = new Vector3(u * (s.W / 2f + 0.6f), 0f, FaceZ - 0.15f - 0.25f * (v + 1f)); // the foot of the face
            else if (k < 16) at = new Vector3((s.W / 2f + 0.15f + 0.35f * (v + 1f)) * (k % 2 == 0 ? -1 : 1), 0f, -s.D / 2f + (u + 1f) * 1.6f); // beside
            else at = new Vector3(u * 1.8f, 0f, -s.D / 2f - 0.3f - 0.5f * (v + 1f)); // spilled in front
            if (Mathf.Abs(at.X) < OpenHalf + 0.25f && at.Z > -s.D / 2f && k < 10) at.X += Mathf.Sign(at.X == 0 ? 1 : at.X) * (OpenHalf + 0.3f); // not on the rails
            if (Mathf.Abs(at.X) < 0.55f && k >= 16) at.X = Mathf.Sign(at.X == 0 ? 1 : at.X) * (0.75f + Mathf.Abs(u)); // not on the rails
            float r = k < 10 ? 0.16f + 0.12f * Mathf.Abs(v) : 0.1f + 0.08f * Mathf.Abs(u);
            at.Y = s.T(at.X, at.Z) + r * 0.25f;
            lit.Lump(at, r, new Vector3(1.1f, 0.7f, 1f), (k % 3 == 0 ? TintC : k % 3 == 1 ? TintA : TintRubble), s.Seed + 100 + k, u * 3f);
        }
        return new Field { Xs = xs, Zs = zs, H = h };
    }

    // ---------------------------------------------------------------- tunnel

    /// <summary>
    /// 0.42: height of the tunnel floor (local y): the ground just outside the mouth, so floor and rails inside meet the
    /// rails outside (they follow the terrain) instead of standing on the base, which is higher where the yard slopes down.
    /// </summary>
    public static float MouthFloor(Spec s)
    {
        float y = Mathf.Clamp(s.T(0, FaceZ - 0.15f), -1.5f, 0.8f);
        // The floor (1 cm over y) must not lie in the plane of the ground under the tunnel (zfight r42a: gaps of -4..+1 mm
        // where that ground is a few mm over the yard): ground within a few mm of it lifts the floor 1 cm over that ground.
        for (int round = 0; round < 4; round++)
        {
            float near = float.MinValue;
            for (float z = FaceZ; z <= FaceZ + TunnelDepth + 0.05f; z += 0.25f)
                for (float x = -OpenHalf; x <= OpenHalf + 0.01f; x += 0.25f)
                    if (s.T(x, z) is var t && t > y + 0.002f && t < y + 0.02f) near = Mathf.Max(near, t);
            if (near == float.MinValue) break;
            y = near + 0.002f;
        }
        return Mathf.Min(y, 0.8f);
    }

    const float TunnelDepth = 2.8f;

    static void Tunnel(Spec s, Kit lit, Kit dark)
    {
        float z0 = FaceZ + 0.01f, depth = TunnelDepth, z1 = z0 + depth;
        float fy = MouthFloor(s), wb = Mathf.Min(0f, fy); // 0.42: floor at the mouth's ground, walls reach down to it
        int segs = 5;
        Color Shade(float z) => new Color(0.10f, 0.08f, 0.06f).Lerp(new Color(0.006f, 0.005f, 0.004f), Mathf.Clamp((z - z0) / (depth * 0.8f), 0f, 1f));
        for (int k = 0; k < segs; k++)
        {
            float za = z0 + depth * k / segs, zb = z0 + depth * (k + 1) / segs;
            Color ca = Shade(za), cb = Shade(zb);
            // Walls, ceiling and floor face inwards; one colour per segment (from the mouth to black).
            var col = ca.Lerp(cb, 0.5f);
            dark.Quad(new Vector3(-OpenHalf, wb, za), new Vector3(-OpenHalf, wb, zb), new Vector3(-OpenHalf, OpenH, zb), new Vector3(-OpenHalf, OpenH, za), col, Vector3.Right);
            dark.Quad(new Vector3(OpenHalf, wb, za), new Vector3(OpenHalf, wb, zb), new Vector3(OpenHalf, OpenH, zb), new Vector3(OpenHalf, OpenH, za), col, Vector3.Left);
            dark.Quad(new Vector3(-OpenHalf, OpenH, za), new Vector3(OpenHalf, OpenH, za), new Vector3(OpenHalf, OpenH, zb), new Vector3(-OpenHalf, OpenH, zb), col * 0.8f, Vector3.Down);
            dark.Quad(new Vector3(-OpenHalf, fy + 0.01f, za), new Vector3(OpenHalf, fy + 0.01f, za), new Vector3(OpenHalf, fy + 0.01f, zb), new Vector3(-OpenHalf, fy + 0.01f, zb), col * 1.1f, Vector3.Up);
        }
        dark.Quad(new Vector3(-OpenHalf, wb, z1), new Vector3(OpenHalf, 0, z1), new Vector3(OpenHalf, OpenH, z1), new Vector3(-OpenHalf, OpenH, z1), new Color(0.004f, 0.004f, 0.003f), Vector3.Forward);
        if (s.Stage < 1) return;
        // Timber sets inside, darker the deeper they stand.
        for (int k = 0; k < 3; k++)
        {
            float z = FaceZ + 0.55f + k * 0.75f;
            float dim = 0.42f - k * 0.13f;
            var c = WoodDark * dim;
            lit.Box(new Vector3(-OpenHalf + 0.09f, (OpenH + wb) / 2f, z), new Vector3(0.16f, OpenH - wb, 0.16f), c);
            lit.Box(new Vector3(OpenHalf - 0.09f, (OpenH + wb) / 2f, z), new Vector3(0.16f, OpenH - wb, 0.16f), c);
            lit.Box(new Vector3(0, OpenH - 0.08f, z), new Vector3(OpenHalf * 2f, 0.16f, 0.17f), c);
        }
        if (s.Stage < 2) return;
        // Rails and sleepers going in (darker inside).
        for (float z = FaceZ + 0.2f; z < z1 - 0.2f; z += 0.45f)
            lit.Box(new Vector3(0, fy + 0.035f, z), new Vector3(0.95f, 0.07f, 0.13f), WoodDark * 0.35f);
        foreach (float x in new[] { -0.3f, 0.3f })
            lit.Box(new Vector3(x, fy + 0.1f, (FaceZ + z1) / 2f), new Vector3(0.06f, 0.06f, z1 - FaceZ - 0.2f), Iron * 0.5f);
    }

    // ---------------------------------------------------------------- portal

    static void Portal(Spec s, Kit lit, Kit glow)
    {
        float zp = FaceZ - 0.14f;
        var sill = s.T(0, zp);
        // Construction stage 0: only a rough mouth, a timber pile and tools (Yard).
        if (s.Stage < 1) return;
        // Posts (leaning in a little) on stone footings.
        foreach (float side in new[] { -1f, 1f })
        {
            float x = side * (OpenHalf + 0.13f), foot = Mathf.Min(0f, s.T(x, zp));
            lit.Box(new Vector3(x, foot + 0.04f, zp), new Vector3(0.38f, 0.2f, 0.38f), Hewn);
            lit.Beam(new Vector3(x + side * 0.05f, foot + 0.1f, zp), new Vector3(x - side * 0.02f, OpenH + 0.18f, zp), 0.27f, Wood * (side < 0 ? 0.95f : 1f));
            if (s.Tier >= 1 && s.Stage >= 3)
                foreach (float y in new[] { 0.55f, 1.45f }) // iron straps
                    lit.Box(new Vector3(x + side * 0.03f, y, zp), new Vector3(0.31f, 0.06f, 0.31f), Iron);
        }
        if (s.Stage < 2) return;
        // Cap (lintel), knee braces, raking shores outside the posts.
        lit.Box(new Vector3(0, OpenH + 0.17f, zp), new Vector3(OpenHalf * 2f + 0.85f, 0.32f, 0.36f), WoodDark);
        foreach (float side in new[] { -1f, 1f })
        {
            lit.Beam(new Vector3(side * (OpenHalf + 0.02f), OpenH - 0.42f, zp - 0.02f), new Vector3(side * (OpenHalf - 0.38f), OpenH + 0.02f, zp - 0.02f), 0.13f, Wood * 0.9f);
            lit.Beam(new Vector3(side * (OpenHalf + 0.62f), s.T(side * 1.4f, zp - 0.65f) - 0.05f, zp - 0.62f), new Vector3(side * (OpenHalf + 0.2f), 1.45f, zp - 0.05f), 0.16f, WoodOld);
            // Lagging boards between post and rock above the cap.
            lit.Box(new Vector3(side * 0.5f, OpenH + 0.46f, FaceZ - 0.06f), new Vector3(0.62f, 0.24f, 0.07f), WoodOld * 0.9f, new Vector3(0, 0, side * 3f));
        }
        // Crown log across the face above the cap, its ends in the rock; the sign on it.
        lit.Rod(new Vector3(-1.75f, OpenH + 0.62f, FaceZ - 0.08f), new Vector3(1.75f, OpenH + 0.58f, FaceZ - 0.08f), 0.15f, WoodDark, 7);
        if (s.Stage < 3) return;
        lit.Box(new Vector3(0, OpenH + 0.98f, FaceZ - 0.18f), new Vector3(1.25f, 0.42f, 0.07f), Wood * 1.12f, new Vector3(-6, 0, 1.5f));
        lit.Box(new Vector3(0, OpenH + 0.98f, FaceZ - 0.225f), new Vector3(1.33f, 0.5f, 0.03f), WoodDark);
        lit.Beam(new Vector3(-0.22f, OpenH + 0.82f, FaceZ - 0.24f), new Vector3(0.22f, OpenH + 1.14f, FaceZ - 0.24f), 0.045f, Iron); // crossed hammer and pick
        lit.Beam(new Vector3(0.22f, OpenH + 0.82f, FaceZ - 0.24f), new Vector3(-0.22f, OpenH + 1.14f, FaceZ - 0.24f), 0.045f, Iron);
        lit.Box(new Vector3(-0.2f, OpenH + 1.14f, FaceZ - 0.25f), new Vector3(0.16f, 0.06f, 0.05f), Iron * 1.3f, new Vector3(0, 0, -35));
        lit.Box(new Vector3(0.2f, OpenH + 1.14f, FaceZ - 0.25f), new Vector3(0.18f, 0.05f, 0.05f), Iron * 1.3f, new Vector3(0, 0, 35));
        // Lanterns: on an arm of the right post (level 2: the left one too), one hanging inside.
        foreach (float side in s.Tier >= 1 ? new[] { 1f, -1f } : new[] { 1f })
        {
            float x = side * (OpenHalf + 0.13f);
            lit.Beam(new Vector3(x, 1.78f, zp - 0.1f), new Vector3(x + side * 0.05f, 1.78f, zp - 0.42f), 0.04f, Iron);
            Lantern(lit, glow, new Vector3(x + side * 0.05f, 1.52f, zp - 0.42f));
        }
        Lantern(lit, glow, new Vector3(0, OpenH - 0.4f, FaceZ + 0.6f));
        // Level 3: a portal of hewn stone around the timber (jambs and an arch row with a keystone).
        if (s.Tier >= 2)
        {
            foreach (float side in new[] { -1f, 1f })
                for (int k = 0; k < 5; k++)
                {
                    float y = 0.22f + k * 0.44f;
                    lit.Box(new Vector3(side * (OpenHalf + 0.52f + (k % 2) * 0.04f), y, FaceZ - 0.1f), new Vector3(0.42f + (k % 2) * 0.08f, 0.4f, 0.42f), Hewn * (0.92f + 0.08f * (k % 2)));
                }
            for (int k = -3; k <= 3; k++)
            {
                float a = k * 0.21f;
                var c = new Vector3(Mathf.Sin(a) * 1.45f, OpenH + 0.2f + Mathf.Cos(a) * 0.55f, FaceZ - 0.12f);
                lit.Box(c, new Vector3(0.36f, k == 0 ? 0.5f : 0.42f, k == 0 ? 0.5f : 0.44f), k == 0 ? Stone * 1.05f : Hewn, new Vector3(0, 0, -Mathf.RadToDeg(a)));
            }
        }
    }

    static void Lantern(Kit lit, Kit glow, Vector3 at)
    {
        lit.Box(at + new Vector3(0, 0.13f, 0), new Vector3(0.2f, 0.04f, 0.2f), Iron);
        lit.Box(at - new Vector3(0, 0.13f, 0), new Vector3(0.18f, 0.04f, 0.18f), Iron);
        foreach (var (dx, dz) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
            lit.Box(at + new Vector3(dx * 0.075f, 0, dz * 0.075f), new Vector3(0.025f, 0.24f, 0.025f), Iron);
        glow.Box(at, new Vector3(0.12f, 0.18f, 0.12f), Colors.White);
    }

    // ---------------------------------------------------------------- yard

    static void Yard(Spec s, Kit lit, Kit glow)
    {
        float front = -s.D / 2f;
        var ore = OreColor(s.Ore);
        // Trodden ground: a dirt pad over the yard and the worker spot before the portal (follows the terrain).
        for (float x = -1.5f; x < 1.5f - 1e-3f; x += 0.5f)
        for (float z = front - 1.0f; z < FaceZ - 1e-3f; z += 0.5f)
        {
            Vector3 G(float px, float pz) => new(px, s.T(px, pz) + 0.04f, pz); // 0.40: under the contact shadow (BuildingView.GroundShadowLift), like the paths
            float fade = Mathf.Abs(x + 0.25f) > 1.1f || z < front - 0.6f ? 0.9f : 1f;
            lit.Quad(G(x, z), G(x + 0.5f, z), G(x + 0.5f, z + 0.5f), G(x, z + 0.5f), Dirt * fade * (0.95f + 0.08f * Hash((int)(x * 2), (int)(z * 2), s.Seed)), Vector3.Up);
        }
        // Rails on sleepers out of the tunnel to the worker spot (on the ground: walkable).
        if (s.Stage >= 2)
        {
            float zEnd = front - 1.1f, fy = MouthFloor(s);
            float RailY(float x, float z) => z > FaceZ - 0.15f ? fy : s.T(x, z); // 0.42: joins the tunnel rails at the mouth
            for (float z = FaceZ - 0.25f; z > zEnd; z -= 0.45f)
                lit.Box(new Vector3(0, s.T(0, z) + 0.035f, z), new Vector3(0.95f, 0.07f, 0.13f), WoodDark * (0.9f + 0.1f * Hash((int)(z * 9), 3, s.Seed)));
            foreach (float x in new[] { -0.3f, 0.3f })
                for (float z = FaceZ + 0.05f; z > zEnd + 0.01f; z -= 0.5f)
                {
                    float z2 = Mathf.Max(zEnd, z - 0.5f);
                    lit.Beam(new Vector3(x, RailY(x, z) + 0.1f, z), new Vector3(x, RailY(x, z2) + 0.1f, z2), 0.06f, Iron * 1.2f);
                }
            // A buffer stop at the end.
            lit.Box(new Vector3(0, s.T(0, zEnd) + 0.18f, zEnd - 0.05f), new Vector3(0.8f, 0.14f, 0.14f), WoodDark);
        }
        // Construction: a pile of timber and the tools.
        if (s.Stage < 3)
        {
            for (int k = 0; k < 5; k++)
                lit.Rod(new Vector3(-2.2f, s.T(-1.8f, front + 0.5f) + 0.12f + (k / 3) * 0.2f, front + 0.25f + (k % 3) * 0.22f), new Vector3(-0.9f, s.T(-1.3f, front + 0.5f) + 0.12f + (k / 3) * 0.2f, front + 0.25f + (k % 3) * 0.22f), 0.1f, k % 2 == 0 ? Wood : WoodOld, 6);
            Pick(lit, new Vector3(1.6f, s.T(1.6f, front + 0.6f), front + 0.6f), 0.4f);
            return;
        }
        // The cart on the rails just out of the mouth, loaded (ore by the vein).
        {
            float z = FaceZ - 0.75f, y = s.T(0, z) + 0.1f;
            foreach (float x in new[] { -0.3f, 0.3f })
            foreach (float dz in new[] { -0.24f, 0.24f })
                lit.Rod(new Vector3(x - 0.04f, y + 0.12f, z + dz), new Vector3(x + 0.04f, y + 0.12f, z + dz), 0.12f, Iron, 8);
            lit.Box(new Vector3(0, y + 0.26f, z), new Vector3(0.62f, 0.1f, 0.78f), Iron * 0.9f);
            lit.Box(new Vector3(0, y + 0.5f, z), new Vector3(0.78f, 0.4f, 0.96f), Wood * 0.85f, new Vector3(0, 0, 0), true);
            lit.Box(new Vector3(0, y + 0.71f, z), new Vector3(0.82f, 0.05f, 1.0f), Iron);
            for (int k = 0; k < 6; k++)
                lit.Lump(new Vector3(-0.2f + (k % 3) * 0.2f, y + 0.76f + (k / 3) * 0.05f, z - 0.2f + (k / 3) * 0.35f), 0.12f, Vector3.One, k % 2 == 0 ? ore : (s.Ore == VeinKind.None ? RockC : ore * 0.85f), s.Seed + 200 + k);
        }
        // Left: the ore heap under a lean-to roof, a barrel and a pick.
        {
            float hx = -s.W / 2f + 0.75f, hz = front + 0.55f, ty = s.T(hx, hz);
            lit.Lump(new Vector3(hx, ty + 0.05f, hz), 0.55f, new Vector3(1.15f, 0.62f, 0.95f), s.Ore == VeinKind.None ? Stone * 0.95f : ore, s.Seed + 300, 0.4f);
            for (int k = 0; k < 7; k++)
                lit.Lump(new Vector3(hx + 0.42f * Hash(k, s.Seed, 71), ty + 0.3f + 0.12f * Mathf.Abs(Hash(k, s.Seed, 73)), hz + 0.32f * Hash(k, s.Seed, 79)), 0.13f, Vector3.One, k % 3 == 0 ? RockC : ore, s.Seed + 310 + k);
            // Lean-to: two posts at the front, the roof sloping back onto the rock face.
            float px0 = -s.W / 2f + 0.12f, px1 = -OpenHalf - 0.45f, pz = front + 0.12f, roofF = 1.95f, roofB = 2.35f;
            foreach (float px in new[] { px0, px1 })
                lit.Beam(new Vector3(px, s.T(px, pz) - 0.1f, pz), new Vector3(px, roofF, pz), 0.11f, WoodOld); // 0.40: thinner than the beam they carry (same faces flickered)
            lit.Beam(new Vector3(px0 - 0.1f, roofF, pz), new Vector3(px1 + 0.1f, roofF, pz), 0.14f, WoodDark);
            float rl = Mathf.Sqrt((FaceZ - pz) * (FaceZ - pz) + (roofB - roofF) * (roofB - roofF)) + 0.3f;
            float tilt = Mathf.RadToDeg(Mathf.Atan2(roofB - roofF, FaceZ - pz));
            for (int k = 0; k < 4; k++)
            {
                float bx = px0 + (px1 - px0) * (k + 0.5f) / 4f;
                lit.Box(new Vector3(bx, (roofF + roofB) / 2f + 0.07f, (pz + FaceZ) / 2f - 0.1f), new Vector3((px1 - px0) / 4f - 0.02f, 0.05f, rl), k % 2 == 0 ? Wood * 0.9f : WoodOld, new Vector3(-tilt, 0, 0));
            }
            lit.Rod(new Vector3(px1 + 0.25f, s.T(px1 + 0.25f, FaceZ - 0.3f), FaceZ - 0.3f), new Vector3(px1 + 0.25f, s.T(px1 + 0.25f, FaceZ - 0.3f) + 0.55f, FaceZ - 0.3f), 0.2f, WoodDark, 8); // barrel
            lit.Rod(new Vector3(px1 + 0.25f, s.T(px1 + 0.25f, FaceZ - 0.3f) + 0.12f, FaceZ - 0.3f), new Vector3(px1 + 0.25f, s.T(px1 + 0.25f, FaceZ - 0.3f) + 0.16f, FaceZ - 0.3f), 0.215f, Iron, 8);
            lit.Rod(new Vector3(px1 + 0.25f, s.T(px1 + 0.25f, FaceZ - 0.3f) + 0.42f, FaceZ - 0.3f), new Vector3(px1 + 0.25f, s.T(px1 + 0.25f, FaceZ - 0.3f) + 0.46f, FaceZ - 0.3f), 0.215f, Iron, 8);
            Pick(lit, new Vector3(px1 - 0.05f, s.T(px1, pz + 0.1f), pz + 0.12f), -0.2f);
        }
        // Right: the spoil heap (waste rock) spilling out, a shovel stuck in it.
        {
            float hx = s.W / 2f - 0.8f, hz = front + 0.6f, ty = s.T(hx, hz);
            lit.Lump(new Vector3(hx, ty - 0.05f, hz), 0.75f, new Vector3(1.05f, 0.72f, 1.0f), Spoil, s.Seed + 400, 1.1f, 0.22f, 0.16f);
            for (int k = 0; k < 9; k++)
                lit.Lump(new Vector3(hx + 0.55f * Hash(k, s.Seed, 83), ty + 0.15f + 0.3f * Mathf.Abs(Hash(k, s.Seed, 89)), hz + 0.45f * Hash(k, s.Seed, 97)), 0.1f + 0.06f * Mathf.Abs(Hash(k, s.Seed, 101)), Vector3.One, k % 2 == 0 ? Spoil * 1.1f : RockB, s.Seed + 410 + k);
            lit.Beam(new Vector3(hx - 0.1f, ty + 0.35f, hz - 0.1f), new Vector3(hx - 0.32f, ty + 1.25f, hz - 0.28f), 0.045f, WoodOld); // shovel
            lit.Box(new Vector3(hx - 0.06f, ty + 0.3f, hz - 0.06f), new Vector3(0.22f, 0.26f, 0.03f), Iron * 1.2f, new Vector3(-12, 40, 14));
            if (s.Tier >= 1)
            {
                // Level 2: a wheelbarrow and a stack of pit props.
                float bx = hx - 0.25f, bz = front + 0.05f, by = s.T(bx, bz);
                lit.Box(new Vector3(bx, by + 0.38f, bz), new Vector3(0.5f, 0.22f, 0.62f), Wood * 0.9f, new Vector3(-8, 25, 0), true);
                lit.Rod(new Vector3(bx - 0.18f, by + 0.15f, bz - 0.45f), new Vector3(bx - 0.12f, by + 0.15f, bz - 0.45f), 0.15f, Iron, 8);
                for (int k = 0; k < 4; k++)
                    lit.Rod(new Vector3(s.W / 2f - 0.15f, s.T(s.W / 2f - 0.3f, FaceZ - 0.3f) + 0.1f + (k / 2) * 0.17f, FaceZ - 0.12f - 0.05f * k), new Vector3(s.W / 2f - 0.15f - 0.06f * k, s.T(s.W / 2f - 0.3f, FaceZ - 0.3f) + 0.1f + (k / 2) * 0.17f + 1.3f, FaceZ - 0.35f), 0.08f, WoodOld, 6);
            }
        }
    }

    static void Pick(Kit lit, Vector3 foot, float yaw)
    {
        var top = foot + new Basis(Vector3.Up, yaw) * new Vector3(0.12f, 0.85f, 0.3f);
        lit.Beam(foot, top, 0.045f, WoodOld);
        lit.Box(top, new Vector3(0.48f, 0.06f, 0.06f), Iron * 1.3f, new Vector3(0, Mathf.RadToDeg(yaw), 12));
    }

    // ---------------------------------------------------------------- level 3: a winch on top

    static void Winch(Spec s, Kit lit, Field field)
    {
        float z = 0.6f;
        float y = Mathf.Min(Mathf.Min(field.At(-0.7f, z), field.At(0.7f, z)), Mathf.Min(field.At(0, z - 0.45f), field.At(0, z + 0.45f)));
        if (!float.IsFinite(y)) y = HillAtFace;
        foreach (float side in new[] { -1f, 1f })
        {
            lit.Beam(new Vector3(side * 0.85f, y - 0.3f, z - 0.45f), new Vector3(side * 0.6f, y + 1.35f, z), 0.13f, WoodDark);
            lit.Beam(new Vector3(side * 0.85f, y - 0.3f, z + 0.45f), new Vector3(side * 0.6f, y + 1.35f, z), 0.13f, WoodDark);
        }
        lit.Rod(new Vector3(-0.75f, y + 1.3f, z), new Vector3(0.75f, y + 1.3f, z), 0.05f, Iron, 6);
        lit.Rod(new Vector3(-0.3f, y + 1.3f, z), new Vector3(0.3f, y + 1.3f, z), 0.22f, Wood, 10); // drum with rope
        lit.Rod(new Vector3(-0.28f, y + 1.3f, z), new Vector3(0.28f, y + 1.3f, z), 0.235f, Rope, 10);
        lit.Beam(new Vector3(0, y + 1.1f, z - 0.2f), new Vector3(0, OpenH + 1.3f, FaceZ - 0.1f), 0.03f, Rope);
        lit.Beam(new Vector3(0.62f, y + 1.3f, z), new Vector3(0.95f, y + 1.0f, z), 0.06f, Iron); // crank
    }
}
