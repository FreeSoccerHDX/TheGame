using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>Low-poly decoration meshes built from primitives (main thread, created once).</summary>
/// <remarks>
/// Tree crowns (surface 1 of the conifer and broadleaf meshes) use the canopy shader
/// (shaders/canopy_crown.gdshader): same look as the other parts, plus <see cref="CanopyFade"/>.
/// </remarks>
public static partial class Decorations
{
    const string CrownShaderPath = "res://shaders/canopy_crown.gdshader";

    static readonly Mesh[] Meshes = new Mesh[Gnomeworks.Game.TreeKinds.LayerCount];
    static Shader _crownShader;
    static bool _crownShaderTried;

    /// <summary>Near mesh of a decoration layer (TreeKind, TileBuilder.RockKind, TileBuilder.StumpKind).</summary>
    public static Mesh Get(int kind) => Meshes[kind] ??= kind switch
    {
        TileBuilder.RockKind => BuildRock(),
        TileBuilder.StumpKind => BuildStump(),
        (int)Gnomeworks.Game.TreeKind.Conifer => BuildConifer(),
        (int)Gnomeworks.Game.TreeKind.Broadleaf => BuildBroadleaf(),
        _ => BuildBiomePlant((Gnomeworks.Game.TreeKind)kind),
    };

    static StandardMaterial3D Mat(Color albedo, float roughness = 0.9f) => new()
    {
        AlbedoColor = albedo,
        VertexColorUseAsAlbedo = true, // multimesh instance colour tints each object
        Roughness = roughness,
    };

    /// <summary>
    /// Crown material: looks like <see cref="Mat"/> (albedo × instance colour, same roughness),
    /// and fades where the crown hides the player character. Plain <see cref="Mat"/> without the shader.
    /// </summary>
    static Material CrownMat(Color albedo, float roughness = 0.9f)
    {
        var shader = CrownShader();
        if (shader == null) return Mat(albedo, roughness);
        var mat = new ShaderMaterial { Shader = shader };
        mat.SetShaderParameter("albedo", albedo);
        mat.SetShaderParameter("roughness", roughness);
        return mat;
    }

    static Shader CrownShader()
    {
        if (_crownShaderTried) return _crownShader;
        _crownShaderTried = true;
        CanopyFade.EnsureGlobals(); // the shader's global uniforms must exist before it compiles
        _crownShader = ResourceLoader.Exists(CrownShaderPath) ? GD.Load<Shader>(CrownShaderPath) : null;
        if (_crownShader == null) GD.PushWarning($"[decor] {CrownShaderPath} missing: tree crowns do not fade");
        return _crownShader;
    }

    /// <summary>True for a tree crown material (canopy shader).</summary>
    public static bool IsCrown(Material material) => material is ShaderMaterial sm && sm.Shader != null && sm.Shader == _crownShader;

    /// <summary>
    /// Copy of a crown material for a stand-alone mesh (effect proxy): <paramref name="tint"/> is
    /// the MultiMesh instance colour, which multiplies the albedo there (linear, like COLOR).
    /// </summary>
    public static ShaderMaterial CrownCopy(Material crown, Color tint)
    {
        var mat = (ShaderMaterial)crown.Duplicate();
        mat.SetShaderParameter("tint", new Vector3(tint.R, tint.G, tint.B));
        return mat;
    }

    /// <summary>Fades a crown copy out (1 = solid, 0 = gone), dithered like the canopy fade.</summary>
    public static void SetCrownOpacity(Material crown, float opacity)
    {
        if (crown is ShaderMaterial sm) sm.SetShaderParameter("opacity", Mathf.Clamp(opacity, 0f, 1f));
    }

    static Transform3D At(float x, float y, float z) => Transform3D.Identity.Translated(new Vector3(x, y, z));

    /// <summary>0.48: five storeys of drooping, jagged branches (flat facets), dark near the trunk and light at the tips.</summary>
    static Mesh BuildConifer()
    {
        var mesh = new ArrayMesh();
        var st = Begin();
        Limb(st, new Vector3(0, -0.2f, 0), new Vector3(0, 2.4f, 0), 0.28f, 0.16f);
        End(st, mesh, Mat(new Color(0.36f, 0.25f, 0.16f)));

        st = Begin();
        const int n = 7;
        float y = 1.35f;
        int storey = 0;
        foreach (var (radius, height) in new[] { (2.35f, 2.3f), (2.0f, 2.15f), (1.6f, 2.0f), (1.18f, 1.85f), (0.75f, 1.7f) })
        {
            float light = 0.92f + storey * 0.07f;
            var top = new Vector3(0, y + height, 0);
            Vector3 Rim(int k) // tips and notches in turn
            {
                k %= 2 * n;
                float a = (k + storey * 0.9f) * Mathf.Pi / n, u = (float)SplitMix64.Unit(SplitMix64.Hash(48, k, storey, 1), 0);
                float r = radius * (k % 2 == 0 ? 0.98f + u * 0.12f : 0.70f);
                return new Vector3(Mathf.Cos(a) * r, y + (k % 2 == 0 ? -0.1f - u * 0.16f : 0.2f), Mathf.Sin(a) * r);
            }
            for (int k = 0; k < 2 * n; k++)
            {
                Vector3 a = Rim(k), b = Rim(k + 1);
                var outward = (a + b) with { Y = 0f } + Vector3.Up;
                float tone = light * (k % 2 == 0 ? 1.06f : 0.95f);
                Shaded(st, a, b, top, outward, k % 2 == 0 ? tone * 1.22f : tone * 0.86f, k % 2 == 0 ? tone * 0.86f : tone * 1.22f, tone * 0.82f);
                if (k % 2 == 1) Shaded(st, a, b, Rim(k + 2), Vector3.Down, 0.5f, 0.6f, 0.5f); // under side
            }
            y += height * 0.52f;
            storey++;
        }
        End(st, mesh, CrownMat(new Color(0.16f, 0.34f, 0.19f)));
        return mesh;
    }

    /// <summary>0.48: a trunk with roots and forks under a crown of six leaf clumps, light on top and dark below.</summary>
    static Mesh BuildBroadleaf()
    {
        var mesh = new ArrayMesh();
        var st = Begin();
        Limb(st, new Vector3(0, 0.25f, 0), new Vector3(0.05f, 3.2f, 0), 0.25f, 0.17f);
        Limb(st, new Vector3(0, -0.25f, 0), new Vector3(0, 0.3f, 0), 0.42f, 0.25f);
        Limb(st, new Vector3(0.03f, 2.0f, 0), new Vector3(1.05f, 3.4f, 0.45f), 0.12f, 0.06f, 4);
        Limb(st, new Vector3(0.03f, 2.3f, 0), new Vector3(-0.95f, 3.5f, -0.5f), 0.11f, 0.06f, 4);
        End(st, mesh, Mat(new Color(0.38f, 0.27f, 0.17f)));

        st = Begin();
        const float low = 2.6f, high = 6.0f;
        Clump(st, new Vector3(0, 4.75f, 0), 1.65f, 2.6f, 8, 1, low, high);
        Clump(st, new Vector3(1.15f, 3.95f, 0.5f), 1.2f, 1.9f, 7, 2, low, high);
        Clump(st, new Vector3(-1.1f, 4.1f, -0.6f), 1.2f, 1.9f, 7, 3, low, high);
        Clump(st, new Vector3(-0.45f, 3.75f, 1.15f), 1.1f, 1.7f, 7, 4, low, high);
        Clump(st, new Vector3(0.5f, 3.85f, -1.2f), 1.1f, 1.7f, 7, 5, low, high);
        End(st, mesh, CrownMat(new Color(0.30f, 0.47f, 0.19f)));
        return mesh;
    }

    /// <summary>One flat triangle facing <paramref name="outward"/> with a brightness per corner (vertex colour, times the instance colour).</summary>
    static void Shaded(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 outward, float la, float lb, float lc)
    {
        var normal = (c - a).Cross(b - a);
        if (normal.LengthSquared() < 1e-10f) return;
        if (normal.Dot(outward) < 0f)
        {
            normal = -normal;
            (b, c, lb, lc) = (c, b, lc, lb);
        }
        normal = normal.Normalized();
        foreach (var (p, l) in new[] { (a, la), (b, lb), (c, lc) })
        {
            st.SetNormal(normal);
            st.SetColor(new Color(l, l, l));
            st.AddVertex(p);
        }
    }

    /// <summary>
    /// 0.48: a clump of leaves: an uneven, facetted ball (three rings), whose brightness rises with the height between
    /// <paramref name="low"/> and <paramref name="high"/> of the whole crown. 6 × <paramref name="sides"/> triangles.
    /// </summary>
    static void Clump(SurfaceTool st, Vector3 centre, float radius, float height, int sides, int seed, float low, float high)
    {
        var lat = new[] { 46f, 4f, -42f };
        Vector3 P(int ring, int i)
        {
            if (ring < 0) return centre + new Vector3(0, height * 0.5f, 0);
            if (ring > 2) return centre - new Vector3(0, height * 0.42f, 0);
            i %= sides;
            float jitter = 0.9f + (float)SplitMix64.Unit(SplitMix64.Hash(481, i, ring, seed), 0) * 0.24f;
            float a = (i + ring * 0.5f + seed * 0.37f) * Mathf.Tau / sides, l = Mathf.DegToRad(lat[ring]);
            return centre + new Vector3(Mathf.Cos(a) * Mathf.Cos(l) * radius, Mathf.Sin(l) * height * 0.5f, Mathf.Sin(a) * Mathf.Cos(l) * radius) * jitter;
        }
        float L(Vector3 p) => Mathf.Lerp(0.58f, 1.24f, Mathf.Clamp((p.Y - low) / (high - low), 0f, 1f));
        void T(Vector3 a, Vector3 b, Vector3 c) => Shaded(st, a, b, c, (a + b + c) / 3f - centre, L(a), L(b), L(c));
        for (int i = 0; i < sides; i++)
        {
            T(P(-1, 0), P(0, i), P(0, i + 1));
            for (int r = 0; r < 2; r++)
            {
                T(P(r, i), P(r, i + 1), P(r + 1, i));
                T(P(r, i + 1), P(r + 1, i + 1), P(r + 1, i));
            }
            T(P(3, 0), P(2, i), P(2, i + 1));
        }
    }

    /// <summary>Jittered low-poly sphere with flat shading.</summary>
    static Mesh BuildRock()
    {
        var sphere = new SphereMesh { Radius = 1f, Height = 1.3f, RadialSegments = 8, Rings = 4 };
        var arrays = sphere.GetMeshArrays();
        var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var idx = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
        for (int i = 0; i < verts.Length; i++)
        {
            var p = verts[i];
            // Hash the rounded position so duplicated seam vertices move together.
            ulong h = SplitMix64.Hash(7, Mathf.RoundToInt(p.X * 100), Mathf.RoundToInt(p.Y * 100), Mathf.RoundToInt(p.Z * 100));
            p *= 1f + ((float)SplitMix64.Unit(h, 0) - 0.5f) * 0.38f;
            if (p.Y < -0.25f) p.Y = -0.25f + (p.Y + 0.25f) * 0.3f; // flatter underside
            verts[i] = p;
        }

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetSmoothGroup(uint.MaxValue); // flat normals
        foreach (int k in idx) st.AddVertex(verts[k]);
        st.GenerateNormals();
        var mesh = st.Commit();
        mesh.SurfaceSetMaterial(0, Mat(new Color(0.47f, 0.44f, 0.40f), 0.95f));
        return mesh;
    }

    /// <summary>
    /// Stump of a felled tree: tapered 7-sided trunk piece (about 0.3 m radius, 0.45 m above the
    /// ground, root flare reaching 0.3 m below it), bark on the sides, a slightly slanted light cut
    /// with a bark rim and two growth rings on top. Flat shaded.
    /// </summary>
    static Mesh BuildStump()
    {
        const int n = 7;
        const float topY = 0.43f, slant = 0.12f; // cut plane: y = topY + slant * x
        var bottom = new Vector3[n];
        var middle = new Vector3[n];
        var top = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            float a = i * Mathf.Tau / n;
            ulong h = SplitMix64.Hash(31, i, 0, 5);
            float jitter = 1f + ((float)SplitMix64.Unit(h, 0) - 0.5f) * 0.14f;
            var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            bottom[i] = dir * (0.37f * (1f + ((float)SplitMix64.Unit(h, 1) - 0.5f) * 0.2f)) + new Vector3(0f, -0.3f, 0f);
            middle[i] = dir * (0.32f * jitter) + new Vector3(0f, 0.04f, 0f);
            top[i] = dir * (0.28f * jitter);
            top[i].Y = topY + slant * top[i].X;
        }

        // Bark: two stacked bands of quads.
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        var white = Colors.White;
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            var outward = (top[i] + top[j]) with { Y = 0f };
            Quad(st, bottom[i], bottom[j], middle[j], middle[i], outward, white);
            Quad(st, middle[i], middle[j], top[j], top[i], outward, white);
        }
        var mesh = new ArrayMesh();
        st.Commit(mesh);
        mesh.SurfaceSetMaterial(0, Mat(new Color(0.36f, 0.26f, 0.17f)));

        // Cut: concentric bands on the slanted plane. Vertex colours scale the light wood albedo
        // (both in linear space, the instance colour still tints everything).
        var wood = new Color(0.82f, 0.68f, 0.47f);
        var bark = WoodShade(new Color(0.33f, 0.23f, 0.15f), wood);
        var ring = WoodShade(new Color(0.62f, 0.47f, 0.30f), wood);
        var bands = new (float Outer, float Inner, Color Color)[]
        {
            (1f, 0.86f, bark), (0.86f, 0.66f, white), (0.66f, 0.57f, ring),
            (0.57f, 0.35f, white), (0.35f, 0.26f, ring), (0.26f, 0f, white),
        };
        var centre = new Vector3(0f, topY, 0f);
        var up = new Vector3(-slant, 1f, 0f);
        st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        foreach (var (outer, inner, color) in bands)
        {
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                Vector3 oi = centre.Lerp(top[i], outer), oj = centre.Lerp(top[j], outer);
                if (inner <= 0f)
                {
                    Tri(st, oi, oj, centre, up, color);
                    continue;
                }
                Quad(st, oi, oj, centre.Lerp(top[j], inner), centre.Lerp(top[i], inner), up, color);
            }
        }
        st.Commit(mesh);
        mesh.SurfaceSetMaterial(1, Mat(wood));
        return mesh;
    }

    /// <summary>Vertex colour that turns <paramref name="albedo"/> into <paramref name="target"/> (linear space).</summary>
    static Color WoodShade(Color target, Color albedo)
    {
        Color t = target.SrgbToLinear(), a = albedo.SrgbToLinear();
        return new Color(t.R / a.R, t.G / a.G, t.B / a.B);
    }

    static void Quad(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward, Color color)
    {
        Tri(st, a, b, c, outward, color);
        Tri(st, a, c, d, outward, color);
    }

    /// <summary>Flat-shaded triangle facing <paramref name="outward"/> (clockwise when seen from that side).</summary>
    static void Tri(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 outward, Color color)
    {
        var normal = (c - a).Cross(b - a);
        if (normal.Dot(outward) < 0f)
        {
            (b, c) = (c, b);
            normal = -normal;
        }
        st.SetNormal(normal.Normalized());
        st.SetColor(color);
        st.AddVertex(a);
        st.AddVertex(b);
        st.AddVertex(c);
    }
}
