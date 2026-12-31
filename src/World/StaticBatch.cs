using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Gnomeworks.World;

/// <summary>
/// 0.31 static batching of building models. A procedural building is two to four dozen primitive
/// meshes; each was its own draw call in the depth pre-pass, the colour pass and every shadow cascade
/// (80 buildings: about 2 200 mesh nodes, 5 000 draw calls at far zoom, render thread 6–8 ms).
/// <see cref="Bake"/> merges the plain parts of a model into one mesh per surface look (roughness,
/// metallic, culling, shadow casting); the albedo colour of each part becomes its vertex colour, as in
/// the palisade baking of DefenseModels. The look stays the same.
/// Only parts nothing else can refer to are merged: unnamed leaf <see cref="MeshInstance3D"/> nodes
/// (Godot's automatic "@…" names) whose ancestors up to the model root are unnamed plain Node3D, with a
/// plain opaque StandardMaterial3D (no texture, emission, transparency), no metadata, no overlay and
/// default visibility settings. Named parts (doors, sails, lights, the archer, crop rows, scaffolds…),
/// custom nodes and mod models stay as they are.
/// </summary>
public static class StaticBatch
{
    /// <summary>Off: models keep all their parts (A/B comparison in the tour, --no-batch).</summary>
    public static bool Enabled = true;
    /// <summary>0.48: resource name of a mesh that is fine detail (shingles, single stones, boards) over a plain body.</summary>
    public const string DetailMark = "detail48";
    /// <summary>0.48: node with the baked detail: no shadows, ends at the preset's PartRange (BuildingViewLod47.cs).</summary>
    public const string DetailName = "BatchedDetail";

    /// <summary>0.48: baked meshes by key: buildings of one type share them, so the renderer draws them as instances.</summary>
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (int Parts, List<(string Name, ArrayMesh Mesh, GeometryInstance3D.ShadowCastingSetting Cast, uint Layers)> Meshes)> Shared = new();
    public static int MeshesShared;

    /// <summary>Mesh nodes merged and baked meshes created since the start (tour log).</summary>
    public static int PartsMerged, MeshesBaked;
    /// <summary>0.49: meshes read back from the graphics card (slow).</summary>
    public static int ReadBacks;

    readonly struct Look : IEquatable<Look>
    {
        public readonly float Roughness, Metallic, Specular;
        public readonly BaseMaterial3D.CullModeEnum Cull;
        public readonly BaseMaterial3D.DiffuseModeEnum Diffuse;
        public readonly BaseMaterial3D.SpecularModeEnum SpecularMode;
        public readonly GeometryInstance3D.ShadowCastingSetting Shadow;
        public readonly uint Layers;
        public readonly bool Detail;

        public Look(StandardMaterial3D m, GeometryInstance3D g, bool detail)
        {
            Detail = detail;
            Roughness = m.Roughness;
            Metallic = m.Metallic;
            Specular = m.MetallicSpecular;
            Cull = m.CullMode;
            Diffuse = m.DiffuseMode;
            SpecularMode = m.SpecularMode;
            Shadow = detail ? GeometryInstance3D.ShadowCastingSetting.Off : g.CastShadow;
            Layers = g.Layers;
        }

        /// <summary>Only the shine differs from other ordinary looks: they fit into one surface.</summary>
        public bool Ordinary => Cull == BaseMaterial3D.CullModeEnum.Back && Diffuse == BaseMaterial3D.DiffuseModeEnum.Burley
            && SpecularMode == BaseMaterial3D.SpecularModeEnum.SchlickGgx;

        public bool Equals(Look o) => Roughness == o.Roughness && Metallic == o.Metallic && Specular == o.Specular && Cull == o.Cull
            && Diffuse == o.Diffuse && SpecularMode == o.SpecularMode && Shadow == o.Shadow && Layers == o.Layers && Detail == o.Detail;

        public override bool Equals(object obj) => obj is Look o && Equals(o);
        public override int GetHashCode() => HashCode.Combine(Roughness, Metallic, Specular, Cull, Diffuse, SpecularMode, Shadow, (Layers, Detail));
    }

    /// <summary>Vertex-coloured material per look (shared by all baked meshes). 0.49: locked, models are prepared on a worker thread too (ModelStore49.cs).</summary>
    static readonly Dictionary<(float, float, float, BaseMaterial3D.CullModeEnum, BaseMaterial3D.DiffuseModeEnum, BaseMaterial3D.SpecularModeEnum), StandardMaterial3D> Materials = new();

    sealed class Group
    {
        public readonly List<Vector3> Vertices = new();
        public readonly List<Vector3> Normals = new();
        public readonly List<Color> Colors = new();
        public readonly List<int> Indices = new();
        /// <summary>0.49: some of its parts are glass that glows at night (NightGlass49.cs).</summary>
        public bool Glass;
    }

    /// <summary>Merges the plain parts of <paramref name="model"/> (see the class remarks). Returns the number of parts merged.</summary>
    /// <param name="key">0.48: models with the same key look the same: they share one set of baked meshes.</param>
    public static int Bake(Node3D model, string key = null)
    {
        if (model == null || !Enabled) return 0;
        var parts = new List<(MeshInstance3D Mi, Transform3D Xf)>();
        Collect(model, Transform3D.Identity, parts);
        return Merge(model, parts, key, false);
    }

    /// <summary>Node metadata: a mesh made of small parts only; it ends and throws shadows like each of them did (BuildingViewLod47.cs).</summary>
    public const string SmallPartsMeta = "smallParts";

    /// <summary>
    /// <see cref="Bake"/>, and the parts of doors, sails, looms or animals too: what moves together becomes one mesh below the named
    /// node that moves it. Only for models that are copied before they are used: their animations find the nodes by name, so
    /// nobody holds on to one of the merged parts. Small parts stay apart from large ones, glass and lamps stay as they are.
    /// </summary>
    public static int BakeCopied(Node3D model)
    {
        int n = Bake(model);
        if (model == null || !Enabled) return n;
        foreach (var child in model.GetChildren()) Moving(child, Transform3D.Identity);
        return n;

        void Moving(Node node, Transform3D parent)
        {
            if (node is not Node3D n3) return;
            var xf = parent * n3.Transform;
            // Coils change the material of their parts while they work (BuildingViewLate46.cs).
            if (n3.GetType() == typeof(Node3D) && !Unnamed(n3) && n3.GetScript().VariantType == Variant.Type.Nil && !n3.Name.ToString().Contains("Coil"))
            {
                var parts = new List<(MeshInstance3D Mi, Transform3D Xf)>();
                Collect(n3, Transform3D.Identity, parts);
                parts.RemoveAll(p => !PlainMesh(p.Mi) || HasGlass(p.Mi, xf * p.Xf));
                n += MergeBySize(n3, parts, xf, null);
            }
            foreach (var c in n3.GetChildren()) Moving(c, xf);
        }
    }

    /// <summary>
    /// Merges the plain parts below a node that moves as a whole (the sails of a mill, the head of a hen); nodes with a name or a
    /// script below it stay. Parts of the same <paramref name="key"/> look the same and share their meshes.
    /// </summary>
    public static int BakePart(Node3D part, string key)
    {
        if (part == null || !Enabled) return 0;
        var parts = new List<(MeshInstance3D Mi, Transform3D Xf)>();
        Collect(part, Transform3D.Identity, parts);
        parts.RemoveAll(p => !PlainMesh(p.Mi) || HasGlass(p.Mi, p.Xf));
        return MergeBySize(part, parts, Transform3D.Identity, key);
    }

    /// <summary>Small parts and large parts as a mesh of their own: the small ones end earlier (BuildingViewLod47.cs).</summary>
    static int MergeBySize(Node3D node, List<(MeshInstance3D Mi, Transform3D Xf)> parts, Transform3D place, string key)
    {
        bool IsSmall((MeshInstance3D Mi, Transform3D Xf) p)
        {
            var size = p.Mi.Mesh.GetAabb().Size * (place * p.Xf).Basis.Scale.Abs();
            return Mathf.Max(size.X, Mathf.Max(size.Y, size.Z)) < BuildingView.SmallPart;
        }
        var small = parts.FindAll(IsSmall);
        var large = parts.FindAll(p => !IsSmall(p)); // both before the first merge: it frees the parts
        return Merge(node, small, key == null ? null : key + ":small", true) + Merge(node, large, key, false);
    }

    static bool HasGlass(MeshInstance3D mi, Transform3D xf)
    {
        for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
            if (NightGlass.Mark((StandardMaterial3D)mi.GetActiveMaterial(s), xf.Origin) < 1f) return true;
        return false;
    }

    static int Merge(Node3D model, List<(MeshInstance3D Mi, Transform3D Xf)> parts, string key, bool small)
    {
        int least = small && key != null ? 1 : 2; // a single part still gains from a shared mesh
        if (parts.Count < least) return 0;
        if (key != null && Shared.TryGetValue(key, out var shared) && shared.Parts == parts.Count)
        {
            int n0 = 0;
            foreach (var (mi, _) in parts)
            {
                if (!PlainMesh(mi)) continue;
                Drop(mi);
                n0++;
            }
            foreach (var (name, mesh, cast, mask) in shared.Meshes)
            {
                var copy = new MeshInstance3D { Name = small ? name.Replace("Batched", "BatchedSmall") : name, Mesh = mesh, CastShadow = cast, Layers = mask };
                if (small) copy.SetMeta(SmallPartsMeta, true);
                model.AddChild(copy);
                MeshesShared++;
            }
            PartsMerged += n0;
            return n0;
        }

        var groups = new Dictionary<Look, Group>();
        var merged = new List<MeshInstance3D>();
        foreach (var (mi, xf) in parts)
        {
            var mesh = mi.Mesh;
            int surfaces = mesh.GetSurfaceCount();
            if (!PlainMesh(mi)) continue; // every surface must have a plain look, or the part stays
            bool detail = mesh.ResourceName == DetailMark;
            var normalBasis = xf.Basis.Inverse().Transposed();
            for (int s = 0; s < surfaces; s++)
            {
                var mat = (StandardMaterial3D)mi.GetActiveMaterial(s);
                var look = new Look(mat, mi, detail);
                if (!groups.TryGetValue(look, out var g)) groups[look] = g = new Group();
                var (verts, normals, index) = MeshShapes.Of(mesh, s) ?? ReadBack(mesh, s);
                int start = g.Vertices.Count;
                var colour = mat.AlbedoColor;
                colour.A = NightGlass.Mark(mat, xf.Origin); // 0.49: windows and lamps glow at night
                g.Glass |= colour.A < 1f;
                for (int v = 0; v < verts.Length; v++)
                {
                    g.Vertices.Add(xf * verts[v]);
                    g.Normals.Add(normals != null && v < normals.Length ? (normalBasis * normals[v]).Normalized() : Vector3.Up);
                    g.Colors.Add(colour);
                }
                if (index != null)
                    foreach (int i in index) g.Indices.Add(start + i);
                else
                    for (int i = 0; i < verts.Length; i++) g.Indices.Add(start + i);
            }
            merged.Add(mi);
        }
        foreach (var (mi, _) in parts) MeshShapes.Forget(mi.Mesh);
        if (merged.Count < least) return 0;

        var looks = new List<Look>(groups.Keys);
        // One node per shadow setting / layer mask. Within it one surface for all ordinary looks (roughness, metallic and specular are
        // written into the corners) and one for each unusual one (both sides drawn, another kind of light).
        var byNode = new Dictionary<(GeometryInstance3D.ShadowCastingSetting, uint, bool), ArrayMesh>();
        foreach (var node in looks.GroupBy(x => (x.Shadow, x.Layers, x.Detail)))
        {
            var target = byNode[node.Key] = new ArrayMesh();
            var ordinary = node.Where(x => x.Ordinary).ToList();
            bool glass = ordinary.Exists(x => groups[x].Glass);
            if (glass || ordinary.Count > 1) AddSurface(target, ordinary, NightGlass.Baked(glass));
            else ordinary.Clear();
            foreach (var look in node)
                if (!ordinary.Contains(look)) AddSurface(target, new List<Look> { look }, groups[look].Glass ? NightGlass.Baked(true) : MaterialFor(look));
        }

        void AddSurface(ArrayMesh target, List<Look> of, Material material)
        {
            var all = new Group();
            var shine = new List<Vector2>();
            var specular = new List<Vector2>();
            foreach (var look in of)
            {
                var g = groups[look];
                int first = all.Vertices.Count;
                all.Vertices.AddRange(g.Vertices);
                all.Normals.AddRange(g.Normals);
                all.Colors.AddRange(g.Colors);
                foreach (int i in g.Indices) all.Indices.Add(first + i);
                if (material is not ShaderMaterial) continue;
                shine.AddRange(Enumerable.Repeat(new Vector2(look.Roughness, look.Metallic), g.Vertices.Count));
                specular.AddRange(Enumerable.Repeat(new Vector2(look.Specular, 0f), g.Vertices.Count));
            }
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = all.Vertices.ToArray();
            arrays[(int)Mesh.ArrayType.Normal] = all.Normals.ToArray();
            arrays[(int)Mesh.ArrayType.Color] = all.Colors.ToArray();
            arrays[(int)Mesh.ArrayType.Index] = all.Indices.ToArray();
            if (shine.Count > 0)
            {
                arrays[(int)Mesh.ArrayType.TexUV] = shine.ToArray();
                arrays[(int)Mesh.ArrayType.TexUV2] = specular.ToArray();
            }
            target.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            target.SurfaceSetMaterial(target.GetSurfaceCount() - 1, material);
        }

        foreach (var mi in merged) Drop(mi);
        int n = 0;
        var made = new List<(string, ArrayMesh, GeometryInstance3D.ShadowCastingSetting, uint)>();
        foreach (var ((cast, mask, detail), mesh) in byNode)
        {
            string name = detail ? DetailName : n == 0 ? "Batched" : $"Batched{n}";
            var node = new MeshInstance3D { Name = small ? name.Replace("Batched", "BatchedSmall") : name, Mesh = mesh, CastShadow = cast, Layers = mask };
            if (small) node.SetMeta(SmallPartsMeta, true);
            model.AddChild(node);
            made.Add((name, mesh, cast, mask));
            if (!detail) n++;
            MeshesBaked++;
        }
        if (key != null) Shared[key] = (parts.Count, made);
        PartsMerged += merged.Count;
        return merged.Count;
    }

    /// <summary>Takes a merged part out of the model.</summary>
    static void Drop(MeshInstance3D mi)
    {
        MeshShapes.Forget(mi.Mesh);
        bool shown = mi.IsInsideTree();
        mi.GetParent()?.RemoveChild(mi);
        if (shown) mi.QueueFree();
        else mi.Free();
    }

    /// <summary>The arrays of a mesh from the graphics card: the processor waits for it (about 1 ms), so only for shapes MeshShapes does not know.</summary>
    public static MeshShapes.Shape ReadBack(Mesh mesh, int surface)
    {
        ReadBacks++;
        var arrays = mesh.SurfaceGetArrays(surface);
        var normals = arrays[(int)Mesh.ArrayType.Normal];
        var index = arrays[(int)Mesh.ArrayType.Index];
        return new MeshShapes.Shape(arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array(),
            normals.VariantType == Variant.Type.Nil ? null : normals.AsVector3Array(), index.VariantType == Variant.Type.Nil ? null : index.AsInt32Array());
    }

    static StandardMaterial3D MaterialFor(in Look look)
    {
        var key = (look.Roughness, look.Metallic, look.Specular, look.Cull, look.Diffuse, look.SpecularMode);
        lock (Materials)
        {
            if (!Materials.TryGetValue(key, out var m))
                Materials[key] = m = new StandardMaterial3D
                {
                    VertexColorUseAsAlbedo = true,
                    VertexColorIsSrgb = true,
                    Roughness = look.Roughness,
                    Metallic = look.Metallic,
                    MetallicSpecular = look.Specular,
                    CullMode = look.Cull,
                    DiffuseMode = look.Diffuse,
                    SpecularMode = look.SpecularMode,
                };
            return m;
        }
    }

    /// <summary>Unnamed: Godot's automatic names start with '@' (nodes added without a name).</summary>
    static bool Unnamed(Node n) => n.Name.ToString().StartsWith('@');

    static void Collect(Node3D node, Transform3D parent, List<(MeshInstance3D, Transform3D)> parts)
    {
        foreach (var child in node.GetChildren())
        {
            // Only plain, unnamed, visible nodes without metadata or script (anything else may be looked up or animated).
            if (child is not Node3D n3 || !Unnamed(n3) || !n3.Visible || n3.GetMetaList().Count > 0 || n3.GetScript().VariantType != Variant.Type.Nil) continue;
            var xf = parent * n3.Transform;
            var type = n3.GetType();
            if (type == typeof(Node3D))
            {
                Collect(n3, xf, parts);
                continue;
            }
            if (type != typeof(MeshInstance3D) || n3.GetChildCount() > 0) continue;
            var mi = (MeshInstance3D)n3;
            if (mi.Mesh == null || mi.MaterialOverlay != null || mi.Transparency != 0f || mi.VisibilityRangeEnd != 0f || mi.VisibilityRangeBegin != 0f
                || mi.CastShadow == GeometryInstance3D.ShadowCastingSetting.ShadowsOnly || mi.Skin != null
                || mi.Mesh is not (PrimitiveMesh or ArrayMesh) || mi.Mesh is ArrayMesh shapes && shapes.GetBlendShapeCount() > 0)
                continue;
            parts.Add((mi, xf));
        }
    }

    /// <summary>Every surface of the part is triangles with a plain look.</summary>
    static bool PlainMesh(MeshInstance3D mi)
    {
        var mesh = mi.Mesh;
        int surfaces = mesh.GetSurfaceCount();
        for (int s = 0; s < surfaces; s++)
            if (!Plain(mi.GetActiveMaterial(s)) || mesh is ArrayMesh am && am.SurfaceGetPrimitiveType(s) != Mesh.PrimitiveType.Triangles) return false;
        return surfaces > 0;
    }

    /// <summary>A plain opaque StandardMaterial3D: only colour, roughness and metallic matter.</summary>
    static bool Plain(Material material) =>
        material is StandardMaterial3D m && material.GetType() == typeof(StandardMaterial3D) && material.NextPass == null
        && m.Transparency == BaseMaterial3D.TransparencyEnum.Disabled && m.ShadingMode == BaseMaterial3D.ShadingModeEnum.PerPixel
        && m.AlbedoTexture == null && !m.VertexColorUseAsAlbedo && !m.EmissionEnabled && !m.NormalEnabled && !m.RimEnabled
        && !m.ClearcoatEnabled && !m.AOEnabled && !m.HeightmapEnabled && !m.SubsurfScatterEnabled && !m.BacklightEnabled
        && !m.RefractionEnabled && !m.DetailEnabled && !m.AnisotropyEnabled && !m.Uv1Triplanar && !m.Grow && !m.NoDepthTest
        && m.BillboardMode == BaseMaterial3D.BillboardModeEnum.Disabled && !m.ProximityFadeEnabled
        && m.DistanceFadeMode == BaseMaterial3D.DistanceFadeModeEnum.Disabled && !m.FixedSize && !m.UseParticleTrails
        && m.MetallicTexture == null && m.RoughnessTexture == null && m.AlbedoColor.A >= 0.999f
        && m.DepthDrawMode == BaseMaterial3D.DepthDrawModeEnum.OpaqueOnly && m.BlendMode == BaseMaterial3D.BlendModeEnum.Mix;
}
