using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// Ground contact shadows (0.16 grounding, purely optical): every placed building and construction
/// site standing on the ground gets a soft dark, slightly earthy patch on the terrain around its
/// footprint, so it does not seem to hover even when the light is flat (night, overcast). The patch is
/// a small mesh on the terrain grid points (same triangulation as the terrain, so it never cuts into
/// slopes) with one shared unshaded material; the falloff is computed in the shader from the distance
/// to the footprint (no texture). The build preview gets none. The mesh depends on the footprint and
/// the ground under it: it is rebuilt when the footprint changes or (0.18) a finished terrain edit
/// (ramp) changes the ground around it. 0.18: wall and palisade segments (1 × 1, side by side) get a
/// lighter, narrower patch (<see cref="WallShadowWeight"/>), so the overlapping patches of a wall line
/// add up to about the strength of a building's instead of a dark stripe.
/// </summary>
public partial class BuildingView
{
    const string GroundShadowName = "GroundShadow";
    /// <summary>Strength (alpha) of the patch next to the walls.</summary>
    public const float GroundShadowAlpha = 0.8f;
    /// <summary>0.40: height of the patch above the ground (m): over paths (0.04, pebbles 0.048) and a mine's yard, under every floor (from 0.08).</summary>
    public const float GroundShadowLift = 0.056f;
    /// <summary>0.18: share of the strength for one wall segment (its neighbours' patches overlap it).</summary>
    public const float WallShadowWeight = 0.45f;
    /// <summary>0.18: fade width of a wall segment's patch (m).</summary>
    const float WallShadowFade = 1.2f;

    /// <summary>Tests: ground shadow meshes rebuilt because the terrain under them changed (0.18).</summary>
    public int GroundShadowTerrainRebuilds { get; private set; }

    /// <summary>Tests: weight of a building's contact shadow (1 = full, <see cref="WallShadowWeight"/> for wall segments; -1 = none).</summary>
    public float GroundShadowWeightOf(long id) =>
        _nodes.TryGetValue(id, out var e) && e.Node.GetNodeOrNull<Node3D>(GroundShadowName) is { } n && n.HasMeta("weight") ? (float)n.GetMeta("weight") : -1f;

    static ShaderMaterial _groundShadowMaterial;

    /// <summary>The shared material (all buildings).</summary>
    static ShaderMaterial GroundShadowMaterial => _groundShadowMaterial ??= CreateGroundShadowMaterial();

    /// <summary>Tests: strength of all contact shadows at once (0 = off, for before/after shots).</summary>
    public static float GroundShadowStrength
    {
        get => (float)GroundShadowMaterial.GetShaderParameter("strength");
        set => GroundShadowMaterial.SetShaderParameter("strength", value);
    }

    /// <summary>Tests: the building shows a contact shadow.</summary>
    public bool HasGroundShadow(long id) => _nodes.TryGetValue(id, out var e) && e.Node.GetNodeOrNull<Node3D>(GroundShadowName) != null;

    /// <summary>Tests: the build preview shows a contact shadow (it should not).</summary>
    public bool GhostHasGroundShadow => _ghost != null && _ghost.GetNodeOrNull<Node3D>(GroundShadowName) != null;

    static ShaderMaterial CreateGroundShadowMaterial()
    {
        var shader = new Shader
        {
            Code = """
                shader_type spatial;
                render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled, skip_vertex_transform;
                uniform vec3 tint : source_color = vec3(0.07, 0.055, 0.035);
                uniform float strength = 0.5;
                uniform sampler2D depth_tex : hint_depth_texture, filter_nearest;
                varying float v_height;
                void vertex() {
                    // 0.40: no pull towards the camera any more. It grew with the zoom (up to 8 cm) and brought the patch in
                    // front of low floors, site plates, mine yards and paths at some distances only: they flickered and
                    // changed their shade. The patch lies GroundShadowLift above the ground; the camera's near plane moves
                    // out with the zoom (CameraRig.NearPlane), so the depth buffer tells the two apart up to 250 m.
                    v_height = (MODEL_MATRIX * vec4(VERTEX, 1.0)).y;
                    VERTEX = (MODELVIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
                }
                void fragment() {
                    // UV: metres outside the footprint along x and z (negative inside); UV2.x: fade width, UV2.y: weight.
                    vec2 q = UV;
                    float d = length(max(q, vec2(0.0))) + min(max(q.x, q.y), 0.0);
                    float a = 1.0 - smoothstep(-0.3, UV2.x, d);
                    // 0.40: a floor, site plate or foundation top that lies at the patch's own height (on a slope) would
                    // flicker through it: the patch fades out where the surface behind it is less than 8 mm lower.
                    vec4 behind = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, texture(depth_tex, SCREEN_UV).r, 1.0);
                    a *= smoothstep(0.002, 0.008, v_height - (INV_VIEW_MATRIX * vec4(behind.xyz / behind.w, 1.0)).y);
                    ALBEDO = tint;
                    ALPHA = strength * a * UV2.y;
                }
                """,
        };
        var mat = new ShaderMaterial { Shader = shader, RenderPriority = -1 };
        mat.SetShaderParameter("strength", GroundShadowAlpha);
        return mat;
    }

    /// <summary>True if a building gets a contact shadow: ground level, not a platform, and tall enough (no fields or paths).</summary>
    static bool WantsGroundShadow(Building b, BuildingDef def) =>
        def != null && b.Level == 0 && !LevelRules.IsPlatform(def) && def.Height >= 0.6f;

    void UpdateGroundShadow(Node3D node, Building b, BuildingDef def)
    {
        var old = node.GetNodeOrNull<MeshInstance3D>(GroundShadowName);
        if (node == _ghost || !WantsGroundShadow(b, def))
        {
            if (old != null)
            {
                node.RemoveChild(old);
                old.QueueFree();
            }
            return;
        }
        var f = b.GetFootprint(def);
        var key = new Vector4I(f.X0, f.Z0, f.W, f.D);
        if (old == null || (Vector4I)old.GetMeta("key") != key)
        {
            if (old != null)
            {
                node.RemoveChild(old);
                old.QueueFree();
            }
            bool wall = DefenseRules.IsWall(def); // 0.18: lighter, narrower patches for wall segments
            float weight = wall ? WallShadowWeight : 1f;
            old = new MeshInstance3D
            {
                Name = GroundShadowName,
                Mesh = BuildGroundShadowMesh(f, wall ? WallShadowFade : -1f, weight),
                MaterialOverride = GroundShadowMaterial,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                GIMode = GeometryInstance3D.GIModeEnum.Disabled,
            };
            old.SetMeta("key", key);
            old.SetMeta("weight", weight);
            node.AddChild(old);
            if (IsFaded(b.Id)) old.Transparency = FadeTransparency;
        }
        // The mesh holds world heights relative to the footprint centre: cancel the node's rotation, stretch and floor height.
        var inv = node.Basis.Inverse();
        old.Transform = new Transform3D(inv, inv * new Vector3(0f, -node.Position.Y, 0f));
    }

    /// <summary>
    /// Patch on the terrain grid points of the footprint plus 2 m; the shadow fades out over 1.7 m (2.4 m for big
    /// buildings; <paramref name="fadeOverride"/> if positive) with the strength times <paramref name="weight"/>.
    /// </summary>
    ArrayMesh BuildGroundShadowMesh(Footprint f, float fadeOverride = -1f, float weight = 1f)
    {
        const int m = 2;
        float fade = fadeOverride > 0f ? fadeOverride : Mathf.Max(f.W, f.D) >= 4 ? 2.4f : 1.7f;
        int x0 = f.X0 - m, z0 = f.Z0 - m, nx = f.W + 2 * m, nz = f.D + 2 * m;
        double cx = f.CenterX, cz = f.CenterZ;
        float hw = f.W * 0.5f, hd = f.D * 0.5f;
        var verts = new Vector3[(nx + 1) * (nz + 1)];
        var uvs = new Vector2[verts.Length];
        var uv2 = new Vector2[verts.Length];
        for (int j = 0; j <= nz; j++)
            for (int i = 0; i <= nx; i++)
            {
                int x = x0 + i, z = z0 + j, k = j * (nx + 1) + i;
                float dx = (float)(x - cx), dz = (float)(z - cz);
                verts[k] = new Vector3(dx, Ground(x, z) + GroundShadowLift, dz);
                uvs[k] = new Vector2(Mathf.Abs(dx) - hw, Mathf.Abs(dz) - hd);
                uv2[k] = new Vector2(fade, weight);
            }
        // Same diagonal as the terrain (TileBuilder.SurfaceHeight): (x,z),(x+1,z),(x,z+1) and (x+1,z),(x+1,z+1),(x,z+1).
        var idx = new int[nx * nz * 6];
        int n = 0;
        for (int j = 0; j < nz; j++)
            for (int i = 0; i < nx; i++)
            {
                int a = j * (nx + 1) + i, b = a + 1, c = a + nx + 1, d = c + 1;
                idx[n++] = a; idx[n++] = b; idx[n++] = c;
                idx[n++] = b; idx[n++] = d; idx[n++] = c;
            }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.TexUV2] = uv2;
        arrays[(int)Mesh.ArrayType.Index] = idx;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    // ---------------------------------------------------------------- 0.18: terrain edits under standing buildings

    TerrainEditStore _shadowEdits;
    readonly List<(double X0, double Z0, double X1, double Z1)> _shadowDirty = new();
    readonly object _shadowDirtyLock = new();

    void HookTerrainShadows()
    {
        var edits = _view?.Generator?.Edits;
        if (edits == _shadowEdits) return;
        UnhookTerrainShadows();
        _shadowEdits = edits;
        if (edits != null) edits.Changed += OnShadowTerrainEdit;
    }

    void UnhookTerrainShadows()
    {
        if (_shadowEdits != null) _shadowEdits.Changed -= OnShadowTerrainEdit;
        _shadowEdits = null;
    }

    void OnShadowTerrainEdit(TerrainEdit edit, bool heights)
    {
        if (!heights || edit == null) return;
        lock (_shadowDirtyLock) _shadowDirty.Add(RampRules.Bounds(edit));
    }

    /// <summary>Once a frame: contact shadows whose patch lies in the bounds of a changed terrain edit are built again on the new ground.</summary>
    void UpdateTerrainShadows()
    {
        HookTerrainShadows();
        List<(double X0, double Z0, double X1, double Z1)> dirty;
        lock (_shadowDirtyLock)
        {
            if (_shadowDirty.Count == 0) return;
            dirty = new List<(double, double, double, double)>(_shadowDirty);
            _shadowDirty.Clear();
        }
        foreach (var (b, node) in _nodes.Values.ToList())
        {
            if (MineModels.Fitted(node) && _view?.Generator is { } gen) // 0.38: a mine's exterior and fill follow the new ground
            {
                var mdef = BuildingDatabase.Get(b.Def);
                var mf = b.GetFootprint(mdef);
                int m = MineBodyRules.MaxFill + MineBodyRules.Shoulder + 3;
                if (dirty.Any(r => r.X0 <= mf.X1 + m && r.X1 >= mf.X0 - m && r.Z0 <= mf.Z1 + m && r.Z1 >= mf.Z0 - m))
                    MineModels.Fit(node, b, mdef, gen, node.Position.Y); // the set lives in the node frame
            }
            var old = node.GetNodeOrNull<MeshInstance3D>(GroundShadowName);
            if (old == null) continue;
            var def = BuildingDatabase.Get(b.Def);
            var f = b.GetFootprint(def);
            double x0 = f.X0 - 2, z0 = f.Z0 - 2, x1 = f.X1 + 2, z1 = f.Z1 + 2;
            if (!dirty.Any(r => r.X0 <= x1 && r.X1 >= x0 && r.Z0 <= z1 && r.Z1 >= z0)) continue;
            node.RemoveChild(old);
            old.QueueFree();
            UpdateGroundShadow(node, b, def);
            GroundShadowTerrainRebuilds++;
        }
    }
}
