using System;
using System.Collections.Generic;
using Godot;

namespace Gnomeworks.World;

/// <summary>
/// 0.48 building blocks of the richer building models (Look48*.cs): layered shingle and thatch roofs, masonry with single
/// stones, board and log walls, timber framing, windows, doors and small props. Every part is a plain mesh with a flat
/// colour and one of two finishes (matt, metal), so StaticBatch bakes a whole building into two surfaces: the detail costs
/// vertices, not draw calls. Faces never share a plane (at least 8 mm apart), otherwise they flicker at a distance.
/// </summary>
static partial class Look48
{
    // ---------------------------------------------------------------- materials

    static readonly System.Collections.Concurrent.ConcurrentDictionary<Color, StandardMaterial3D> Matt = new(), Shiny = new();

    static StandardMaterial3D C(float r, float g, float b)
    {
        var c = new Color(r, g, b);
        return Matt.GetOrAdd(c, static c => new StandardMaterial3D { AlbedoColor = c, Roughness = 0.9f });
    }

    /// <summary>0.49: glass that glows at night (NightGlass49.cs).</summary>
    static StandardMaterial3D Pane(string mark) => new() { AlbedoColor = new Color(0.98f, 0.82f, 0.46f), Roughness = 0.9f, ResourceName = mark };

    static StandardMaterial3D Metal(float r, float g, float b)
    {
        var c = new Color(r, g, b);
        return Shiny.GetOrAdd(c, static c => new StandardMaterial3D { AlbedoColor = c, Roughness = 0.45f, Metallic = 0.5f });
    }

    static readonly StandardMaterial3D Wood = C(0.55f, 0.37f, 0.21f), WoodDark = C(0.31f, 0.20f, 0.12f), WoodLight = C(0.74f, 0.57f, 0.36f), Cut = C(0.82f, 0.67f, 0.45f),
        Stone = C(0.57f, 0.56f, 0.53f), StoneDark = C(0.41f, 0.40f, 0.38f), StoneLight = C(0.69f, 0.67f, 0.62f), Plaster = C(0.88f, 0.83f, 0.72f),
        Dark = C(0.09f, 0.08f, 0.08f), Glass = Pane(NightGlass.WindowMark), LampGlass = Pane(NightGlass.LampMark), Rope = C(0.78f, 0.68f, 0.48f), Red = C(0.74f, 0.19f, 0.14f), Leaf = C(0.27f, 0.52f, 0.22f),
        LeafLight = C(0.44f, 0.66f, 0.28f), Cream = C(0.93f, 0.89f, 0.79f), Soil = C(0.36f, 0.26f, 0.17f), Water = C(0.26f, 0.50f, 0.68f), Coal = C(0.13f, 0.13f, 0.14f),
        Gold = C(0.90f, 0.70f, 0.24f), Joint = C(0.49f, 0.48f, 0.45f);
    static readonly StandardMaterial3D Iron = Metal(0.25f, 0.26f, 0.29f), Steel = Metal(0.72f, 0.74f, 0.78f), Brass = Metal(0.86f, 0.64f, 0.26f), Copper = Metal(0.80f, 0.45f, 0.26f);

    static readonly StandardMaterial3D[]
        Boards = { Wood, C(0.60f, 0.41f, 0.24f), C(0.50f, 0.33f, 0.19f), C(0.57f, 0.39f, 0.23f) },
        Masonry = { Stone, C(0.62f, 0.60f, 0.56f), C(0.51f, 0.50f, 0.48f), StoneLight, C(0.55f, 0.52f, 0.47f) },
        Bricks = { C(0.62f, 0.31f, 0.22f), C(0.56f, 0.27f, 0.19f), C(0.68f, 0.36f, 0.26f), C(0.59f, 0.33f, 0.25f) },
        Thatch = { C(0.76f, 0.62f, 0.32f), C(0.70f, 0.56f, 0.28f), C(0.81f, 0.67f, 0.37f) },
        RedTiles = { C(0.66f, 0.29f, 0.20f), C(0.59f, 0.24f, 0.17f), C(0.72f, 0.35f, 0.24f) },
        Slate = { C(0.33f, 0.38f, 0.46f), C(0.28f, 0.33f, 0.41f), C(0.38f, 0.44f, 0.52f) },
        Bark = { C(0.40f, 0.27f, 0.17f), C(0.34f, 0.23f, 0.14f), C(0.46f, 0.32f, 0.20f) },
        Moss = { C(0.33f, 0.41f, 0.22f), C(0.40f, 0.36f, 0.22f), C(0.28f, 0.37f, 0.20f), C(0.38f, 0.45f, 0.25f) },
        Teal = { C(0.30f, 0.46f, 0.50f), C(0.26f, 0.41f, 0.46f), C(0.36f, 0.52f, 0.55f) },
        CopperTiles = { C(0.72f, 0.42f, 0.26f), C(0.66f, 0.38f, 0.23f), C(0.43f, 0.60f, 0.52f), C(0.77f, 0.47f, 0.30f) };

    // ---------------------------------------------------------------- primitives

    /// <summary>Parts made now are fine detail over a body of the same colour: hidden at a distance, no shadows (StaticBatch.DetailMark).</summary>
    [ThreadStatic] static bool _detail; // 0.49: per thread, models are prepared on a worker thread too (ModelStore49.cs)

    [ThreadStatic] static short[] _settle;
    [ThreadStatic] static int _part, _settled;

    /// <summary>Dev tool (ModelSheet --sheet-settle): the parts of the model being built, in order; null in the game.</summary>
    public static List<MeshInstance3D> Trace;
    /// <summary>The model built last.</summary>
    public static int Model { get; private set; }

    /// <summary>
    /// Begins a model: its random numbers (always the same ones) and its shifts from Look48Settle.cs, which move parts by a few
    /// millimetres so that no two faces lie in one plane and flicker.
    /// </summary>
    static Random Start(int model)
    {
        Model = model + 1000 * _level; // 0.52.1: a level has its own shifts (Look48Levels52.cs)
        _part = _settled = 0;
        _settle = Trace == null ? Settle.GetValueOrDefault(Model) ?? Settle.GetValueOrDefault(model) : null;
        return new Random(model);
    }

    static MeshInstance3D Add(Node3D parent, Mesh mesh, Material mat, Vector3 pos, Vector3? rotDeg = null)
    {
        if (_settle != null && _settled < _settle.Length && _settle[_settled] == _part)
        {
            pos += new Vector3(_settle[_settled + 1], _settle[_settled + 2], _settle[_settled + 3]) * 0.001f;
            _settled += 4;
        }
        _part++;
        if (_detail) mesh.ResourceName = StaticBatch.DetailMark;
        var mi = new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Position = pos };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        parent.AddChild(mi);
        Trace?.Add(mi);
        return mi;
    }

    static MeshInstance3D Box(Node3D parent, float x, float y, float z, Material mat, Vector3 pos, Vector3? rotDeg = null) =>
        Add(parent, new BoxMesh { Size = new Vector3(x, y, z) }, mat, pos, rotDeg);

    /// <summary>A round part with smooth sides (pipes, barrels, posts).</summary>
    static MeshInstance3D Cyl(Node3D parent, float top, float bottom, float height, Material mat, Vector3 pos, Vector3? rotDeg = null, int sides = 10) =>
        Add(parent, new CylinderMesh { TopRadius = top, BottomRadius = bottom, Height = height, RadialSegments = sides, Rings = 1 }, mat, pos, rotDeg);

    /// <summary>An edged frustum with flat shaded sides (towers, spires, hipped roofs); a flat side faces the front.</summary>
    static MeshInstance3D Frustum(Node3D parent, float top, float bottom, float height, Material mat, Vector3 pos, int sides = 8)
    {
        var v = new List<Vector3>();
        var n = new List<Vector3>();
        void Tri(Vector3 a, Vector3 b, Vector3 c)
        {
            var normal = (c - a).Cross(b - a);
            if (normal.LengthSquared() < 1e-12f) return;
            normal = normal.Normalized();
            v.Add(a); v.Add(b); v.Add(c);
            n.Add(normal); n.Add(normal); n.Add(normal);
        }
        Vector3 P(float r, float y, int i)
        {
            float a = Mathf.Tau * (i + 0.5f) / sides;
            return new Vector3(Mathf.Sin(a) * r, y, Mathf.Cos(a) * r);
        }
        float h = height / 2;
        for (int i = 0; i < sides; i++)
        {
            Vector3 b0 = P(bottom, -h, i), b1 = P(bottom, -h, i + 1), t0 = P(top, h, i), t1 = P(top, h, i + 1);
            Tri(b0, t1, b1);
            Tri(b0, t0, t1);
            Tri(new Vector3(0, h, 0), t1, t0);
            Tri(new Vector3(0, -h, 0), b0, b1);
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        Vector3[] vertices = v.ToArray(), normals = n.ToArray();
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        MeshShapes.Remember(mesh, vertices, normals); // 0.49: baking needs them again
        return Add(parent, mesh, mat, pos);
    }

    static MeshInstance3D Ball(Node3D parent, float r, Material mat, Vector3 pos, Vector3? scale = null, int sides = 8)
    {
        var mi = Add(parent, new SphereMesh { Radius = r, Height = r * 2, RadialSegments = sides, Rings = Math.Max(3, sides / 2) }, mat, pos);
        if (scale is { } s) mi.Scale = s;
        return mi;
    }

    static void Ring(Node3D parent, float inner, float outer, Material mat, Vector3 pos, Vector3? rotDeg = null, int sides = 16) =>
        Add(parent, new TorusMesh { InnerRadius = inner, OuterRadius = outer, Rings = sides, RingSegments = 6 }, mat, pos, rotDeg);

    /// <summary>A square beam between two points.</summary>
    static MeshInstance3D Beam(Node3D parent, Vector3 a, Vector3 b, float thick, Material mat, float deep = 0f)
    {
        var y = (b - a).Normalized();
        var x = Mathf.Abs(y.Dot(Vector3.Back)) > 0.95f ? Vector3.Right : y.Cross(Vector3.Back).Normalized();
        var mi = Add(parent, new BoxMesh { Size = new Vector3(thick, a.DistanceTo(b), deep > 0 ? deep : thick) }, mat, (a + b) / 2);
        mi.Basis = new Basis(x, y, x.Cross(y));
        return mi;
    }

    static Node3D Group(Node3D parent, Vector3 pos, float yaw = 0f)
    {
        var g = new Node3D { Position = pos, RotationDegrees = new Vector3(0, yaw, 0) };
        parent.AddChild(g);
        return g;
    }

    static float R(Random rng, float a, float b) => a + (float)rng.NextDouble() * (b - a);
    static T Pick<T>(Random rng, T[] all) => all[rng.Next(all.Length)];

    // ---------------------------------------------------------------- roofs

    /// <summary>One sloping roof side: overlapping rows of single shingles (or thatch bundles) from the eave up to the top edge.</summary>
    static void Shakes(Node3D parent, Vector3 eave, Vector3 top, float width, int rows, float seg, float thick, StandardMaterial3D[] tones, Random rng)
    {
        tones = RoofTones(tones); // 0.52.1
        var up = (top - eave).Normalized();
        var n = up.Cross(Vector3.Right).Normalized();
        if (n.Y < 0) n = -n;
        float row = eave.DistanceTo(top) / rows, tilt = Mathf.Asin(Mathf.Clamp(thick / row * 0.8f, 0f, 0.5f));
        var down = -up * Mathf.Cos(tilt) + n * Mathf.Sin(tilt);
        var normal = n * Mathf.Cos(tilt) + up * Mathf.Sin(tilt);
        var basis = new Basis(normal.Cross(down), normal, down);
        // The plain roof under the shingles: all that shows at a distance; it also casts the shadow.
        const float under = 0.05f, above = 0.018f; // above the gable walls, which end in the roof plane
        var slab = Add(parent, new BoxMesh { Size = new Vector3(width - 0.01f, under, eave.DistanceTo(top)) }, tones[0], (eave + top) / 2 + n * (above - under / 2));
        slab.Basis = new Basis(n.Cross(-up), n, -up);
        int count = Math.Max(1, Mathf.RoundToInt(width / seg));
        float w = width / count;
        _detail = true;
        for (int r = 0; r < rows; r++)
        {
            float x = -width / 2, shift = r % 2 == 1 && count > 1 ? w / 2 : 0f;
            for (int k = 0; x < width / 2 - 0.01f; k++)
            {
                float next = Math.Min(width / 2, -width / 2 + (k + 1) * w - shift + R(rng, -0.12f, 0.12f) * w);
                if (width / 2 - next < w * 0.3f) next = width / 2;
                float len = row * 1.22f + R(rng, 0f, 0.1f) * row;
                var at = eave + up * ((r + 0.5f) * row) + n * (thick * 0.6f + R(rng, 0f, 0.012f)) + Vector3.Right * ((x + next) / 2);
                var mi = Add(parent, new BoxMesh { Size = new Vector3(next - x - 0.006f, thick, len) }, Pick(rng, tones), at);
                mi.Basis = basis;
                x = next;
            }
        }
        _detail = false;
    }

    /// <summary>A gable roof (ridge along X) over walls of <paramref name="w"/> × <paramref name="d"/>: filled gables, shingles, barge boards, ridge beam. Returns the ridge height.</summary>
    static float Gable(Node3D parent, float w, float d, float wallTop, float rise, float overX, float overZ, int rows, float seg, float thick,
        StandardMaterial3D[] tones, Material gable, Material trim, Random rng, float horns = 0f)
    {
        d += 0.16f; // the roof planes pass above corner posts and beams that stand out of the walls
        float slope = rise / (d / 2), eaveY = wallTop - overZ * slope, half = d / 2 + overZ, ridge = wallTop + rise, width = w + 2 * overX;
        Add(parent, new PrismMesh { Size = new Vector3(d, rise, w) }, gable, new Vector3(0, wallTop + rise / 2, 0), new Vector3(0, 90, 0));
        foreach (float s in new[] { -1f, 1f })
        {
            Shakes(parent, new Vector3(0, eaveY, s * half), new Vector3(0, ridge, 0), width, rows, seg, thick, tones, rng);
            foreach (float x in new[] { -1f, 1f })
            {
                var low = new Vector3(x * (width / 2 + 0.02f), eaveY, s * half);
                var high = new Vector3(x * (width / 2 + 0.02f + (s > 0 ? 0.01f : 0f)), ridge, 0);
                Beam(parent, low, high + (high - low).Normalized() * horns, 0.07f, trim, 0.055f).Position += new Vector3(0, 0.02f, 0);
            }
        }
        Box(parent, width + 0.12f, 0.1f, 0.13f, trim, new Vector3(0, ridge + thick * 0.9f, 0));
        return ridge;
    }

    /// <summary>A tent or cone roof: stepped rings from the eave to the tip (four sides = hipped roof).</summary>
    static void Spire(Node3D parent, Vector3 eave, float bottom, float top, float rise, int rows, int sides, StandardMaterial3D[] tones)
    {
        tones = RoofTones(tones); // 0.52.1
        for (int i = 0; i < rows; i++)
        {
            float r0 = Mathf.Lerp(bottom, top, i / (float)rows), r1 = Mathf.Lerp(bottom, top, (i + 1f) / rows), h = rise / rows;
            Frustum(parent, r1 * 0.97f, r0 + (i > 0 ? 0.05f : 0f), h + 0.02f, tones[i % tones.Length], eave + new Vector3(0, h * (i + 0.5f), 0), sides);
        }
    }

    // ---------------------------------------------------------------- walls

    /// <summary>A node on one wall of a w × d body: x to the right, y up from <paramref name="y"/>, −z outwards. Side 0 = front, 1 = +X, 2 = back, 3 = −X.</summary>
    static Node3D Face(Node3D parent, int side, float w, float d, float y, float cx = 0f, float cz = 0f) => side switch
    {
        0 => Group(parent, new Vector3(cx, y, cz - d / 2)),
        1 => Group(parent, new Vector3(cx + w / 2, y, cz), -90),
        2 => Group(parent, new Vector3(cx, y, cz + d / 2), 180),
        _ => Group(parent, new Vector3(cx - w / 2, y, cz), 90),
    };

    /// <summary>Upright boards of slightly different tone and depth on a wall face.</summary>
    static void BoardWall(Node3D face, float w, float h, StandardMaterial3D[] tones, Random rng, float board = 0.2f)
    {
        int k = Math.Max(1, Mathf.RoundToInt(w / board));
        _detail = true;
        for (int i = 0; i < k; i++)
            Box(face, w / k - 0.014f, h, 0.05f, Pick(rng, tones), new Vector3(-w / 2 + (i + 0.5f) * w / k, h / 2, -0.012f - R(rng, 0f, 0.014f)));
        _detail = false;
    }

    /// <summary>Courses of single stones standing out of a wall face; about one in four places stays bare.</summary>
    static void StoneWall(Node3D face, float w, float h, StandardMaterial3D[] tones, Random rng, float course = 0.2f, float fill = 0.75f)
    {
        int rows = Math.Max(1, Mathf.RoundToInt(h / course));
        float rh = h / rows;
        _detail = true;
        for (int r = 0; r < rows; r++)
        {
            float x = -w / 2;
            while (x < w / 2 - 0.05f)
            {
                float len = Math.Min(R(rng, 1.3f, 2.3f) * rh, w / 2 - x);
                if (rng.NextDouble() < fill)
                    Box(face, len - 0.03f, rh - 0.03f, 0.05f, Pick(rng, tones), new Vector3(x + len / 2, (r + 0.5f) * rh, -0.004f - R(rng, 0f, 0.016f)));
                x += len;
            }
        }
        _detail = false;
    }

    /// <summary>Stone body with masonry on all four sides and corner stones.</summary>
    static void StoneBody(Node3D root, float w, float h, float d, float y, StandardMaterial3D[] tones, Random rng, float cx = 0f, float cz = 0f, float course = 0.2f, bool quoins = true)
    {
        Box(root, w, h, d, Joint, new Vector3(cx, y + h / 2, cz));
        for (int s = 0; s < 4; s++) StoneWall(Face(root, s, w, d, y, cx, cz), (s % 2 == 0 ? w : d) - (quoins ? 0.2f : 0f), h, tones, rng, course);
        if (!quoins) return;
        int n = Math.Max(1, Mathf.RoundToInt(h / 0.24f));
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { -1f, 1f })
            for (int i = 0; i < n; i++)
            {
                bool wide = i % 2 == 0;
                Box(root, wide ? 0.26f : 0.18f, h / n - 0.02f, wide ? 0.18f : 0.26f, StoneLight,
                    new Vector3(cx + x * (w / 2 - (wide ? 0.09f : 0.05f)), y + (i + 0.5f) * h / n, cz + z * (d / 2 - (wide ? 0.05f : 0.09f))));
            }
    }

    /// <summary>Dark timber frame on a wall face: corner posts, sill, top beam, a rail and two braces.</summary>
    static void Frame(Node3D face, float w, float h, float rail, bool braces, float t = 0.12f)
    {
        foreach (float x in new[] { -w / 2, w / 2 }) Box(face, t, h, t, WoodDark, new Vector3(x, h / 2, 0.012f));
        Box(face, w, t, t, WoodDark, new Vector3(0, t / 2, 0.02f));
        Box(face, w, t, t, WoodDark, new Vector3(0, h - t / 2, 0.02f));
        if (rail > 0) Box(face, w, t * 0.75f, t, WoodDark, new Vector3(0, rail, 0.03f));
        if (!braces) return;
        foreach (float s in new[] { -1f, 1f })
            Beam(face, new Vector3(s * (w / 2 - 0.04f), rail, 0.038f), new Vector3(s * (w / 2 - 0.42f), h - t, 0.038f), t * 0.7f, WoodDark, t);
    }

    // ---------------------------------------------------------------- windows and doors

    static void Window(Node3D face, float x, float y, float w, float h, StandardMaterial3D shutters = null, bool sill = true)
    {
        var n = Group(face, new Vector3(x, y, -0.05f));
        Box(n, w, h, 0.05f, Glass, Vector3.Zero);
        foreach (float s in new[] { -1f, 1f })
        {
            Box(n, 0.055f, h + 0.1f, 0.1f, WoodDark, new Vector3(s * (w / 2 + 0.02f), 0, 0));
            Box(n, w + 0.12f, 0.055f, 0.115f, WoodDark, new Vector3(0, s * (h / 2 + 0.02f), 0));
            if (shutters == null) continue;
            Box(n, w * 0.48f, h + 0.04f, 0.045f, shutters, new Vector3(s * (w * 0.75f + 0.06f), 0, -0.02f));
            foreach (float b in new[] { -0.28f, 0.28f }) Box(n, w * 0.42f, 0.035f, 0.02f, WoodDark, new Vector3(s * (w * 0.75f + 0.06f), b * h, -0.048f));
        }
        Box(n, 0.03f, h, 0.075f, WoodDark, Vector3.Zero);
        Box(n, w, 0.03f, 0.065f, WoodDark, new Vector3(0, h * 0.08f, 0));
        if (sill) Box(n, w + 0.2f, 0.05f, 0.18f, WoodLight, new Vector3(0, -h / 2 - 0.07f, -0.03f));
    }

    static void RoundWindow(Node3D face, float x, float y, float r, Material rim)
    {
        Cyl(face, r, r, 0.06f, Glass, new Vector3(x, y, -0.03f), new Vector3(90, 0, 0), 16);
        Ring(face, r * 0.94f, r * 1.28f, rim, new Vector3(x, y, -0.055f), new Vector3(90, 0, 0));
        Box(face, r * 2, 0.03f, 0.03f, rim, new Vector3(x, y, -0.06f));
        Box(face, 0.03f, r * 2, 0.04f, rim, new Vector3(x, y, -0.06f));
    }

    /// <summary>A plank door with frame, iron bands and handle; its foot at height <paramref name="y"/> of the face.</summary>
    static void Door(Node3D face, float x, float y, float w, float h, StandardMaterial3D leaf, Material frame, bool round = false)
    {
        var n = Group(face, new Vector3(x, y, -0.04f));
        for (int i = 0; i < 4; i++) Box(n, w / 4 - 0.012f, h, 0.05f, i % 2 == 0 ? leaf : Wood, new Vector3(-w / 2 + (i + 0.5f) * w / 4, h / 2, i % 2 * -0.01f));
        foreach (float s in new[] { -1f, 1f }) Box(n, 0.09f, h, 0.13f, frame, new Vector3(s * (w / 2 + 0.035f), h / 2, 0));
        if (round)
            for (int i = 0; i < 5; i++)
            {
                float a = Mathf.Pi * (i + 0.5f) / 5;
                Box(n, 0.13f, w * 0.38f, 0.15f, i == 2 ? StoneLight : frame, new Vector3(Mathf.Cos(a) * (w / 2 + 0.02f), h + Mathf.Sin(a) * w * 0.32f - 0.03f, 0), new Vector3(0, 0, Mathf.RadToDeg(a)));
            }
        else Box(n, w + 0.24f, 0.1f, 0.16f, frame, new Vector3(0, h + 0.04f, 0));
        foreach (float b in new[] { 0.22f, 0.78f }) Box(n, w * 0.82f, 0.05f, 0.03f, Iron, new Vector3(-w * 0.07f, h * b, -0.045f));
        Ball(n, 0.035f, Brass, new Vector3(w * 0.33f, h * 0.5f, -0.065f), null, 6);
    }

    // ---------------------------------------------------------------- props

    static void Chimney(Node3D parent, Vector3 foot, float w, float h, StandardMaterial3D[] tones, Random rng)
    {
        int n = Math.Max(2, Mathf.RoundToInt(h / 0.17f));
        for (int i = 0; i < n; i++)
        {
            float s = w + (i % 2 == 0 ? 0f : 0.03f) + R(rng, 0f, 0.012f);
            Box(parent, s, h / n, s, Pick(rng, tones), foot + new Vector3(0, (i + 0.5f) * h / n, 0));
        }
        Box(parent, w + 0.14f, 0.09f, w + 0.14f, StoneDark, foot + new Vector3(0, h + 0.03f, 0));
        Box(parent, w * 0.55f, 0.06f, w * 0.55f, Dark, foot + new Vector3(0, h + 0.06f, 0));
    }

    static void Barrel(Node3D parent, Vector3 foot, float r, float h, Material lid = null)
    {
        Cyl(parent, r, r * 0.84f, h / 2, Wood, foot + new Vector3(0, h * 0.25f, 0), null, 10);
        Cyl(parent, r * 0.84f, r, h / 2, Boards[1], foot + new Vector3(0, h * 0.75f, 0), null, 10);
        foreach (float y in new[] { 0.2f, 0.8f }) Cyl(parent, r * 0.99f, r * 0.99f, h * 0.08f, Iron, foot + new Vector3(0, h * y, 0), null, 10);
        Cyl(parent, r * 0.72f, r * 0.72f, 0.02f, lid ?? WoodDark, foot + new Vector3(0, h + 0.004f, 0), null, 10);
    }

    static void Crate(Node3D parent, Vector3 foot, float s, float yaw = 0f)
    {
        var n = Group(parent, foot, yaw);
        Box(n, s * 0.94f, s * 0.94f, s * 0.94f, WoodLight, new Vector3(0, s / 2, 0));
        foreach (float a in new[] { -1f, 1f })
        foreach (float b in new[] { -1f, 1f })
        {
            Box(n, s * 0.14f, s, s * 0.14f, Wood, new Vector3(a * s * 0.44f, s / 2, b * s * 0.44f));
            Box(n, s * 0.8f, s * 0.12f, s * 0.12f, Wood, new Vector3(0, s / 2 + a * s * 0.43f, b * s * 0.445f));
            Box(n, s * 0.12f, s * 0.12f, s * 0.8f, Wood, new Vector3(b * s * 0.445f, s / 2 + a * s * 0.43f, 0));
        }
    }

    static void Sack(Node3D parent, Vector3 foot, float r, Material mat)
    {
        Ball(parent, r, mat, foot + new Vector3(0, r * 0.95f, 0), new Vector3(1f, 1.1f, 0.9f));
        Cyl(parent, r * 0.42f, r * 0.2f, r * 0.45f, mat, foot + new Vector3(0, r * 2.1f, 0), null, 7);
        Cyl(parent, r * 0.27f, r * 0.27f, r * 0.12f, WoodDark, foot + new Vector3(0, r * 1.93f, 0), null, 7);
    }

    static void Basket(Node3D parent, Vector3 foot, float r, Material goods, Random rng)
    {
        Cyl(parent, r, r * 0.75f, r * 1.05f, Thatch[1], foot + new Vector3(0, r * 0.52f, 0), null, 9);
        Ring(parent, r * 0.88f, r * 1.12f, Thatch[2], foot + new Vector3(0, r * 1.05f, 0), null, 10);
        for (int i = 0; i < 6; i++)
        {
            float a = i * 1.05f, q = i == 5 ? 0f : r * 0.52f;
            Ball(parent, r * 0.34f, goods, foot + new Vector3(Mathf.Cos(a) * q, r * (i == 5 ? 1.32f : 1.12f) + R(rng, 0, 0.01f), Mathf.Sin(a) * q), null, 6);
        }
    }

    /// <summary>A pile of logs lying along local Z, cut ends lighter.</summary>
    static void Logs(Node3D parent, Vector3 foot, float yaw, int bottom, float r, float len, Random rng)
    {
        var n = Group(parent, foot, yaw);
        for (int row = 0; row < bottom; row++)
        for (int i = 0; i < bottom - row; i++)
        {
            var at = new Vector3((i - (bottom - row - 1) / 2f) * r * 2.04f, r + row * r * 1.76f, R(rng, -0.03f, 0.03f));
            Cyl(n, r, r, len, Pick(rng, Bark), at, new Vector3(90, 0, 0), 8);
            Cyl(n, r * 0.8f, r * 0.8f, len + 0.025f, Cut, at, new Vector3(90, 0, 0), 8);
        }
    }

    static void Lantern(Node3D parent, Vector3 pos, float s = 1f)
    {
        Box(parent, 0.1f * s, 0.14f * s, 0.1f * s, LampGlass, pos);
        Box(parent, 0.14f * s, 0.025f * s, 0.14f * s, Iron, pos + new Vector3(0, -0.08f * s, 0));
        Frustum(parent, 0.02f * s, 0.12f * s, 0.07f * s, Iron, pos + new Vector3(0, 0.105f * s, 0), 4);
    }

    static void Flag(Node3D parent, Vector3 foot, float pole, float w, float h, StandardMaterial3D cloth, StandardMaterial3D stripe)
    {
        Cyl(parent, 0.03f, 0.045f, pole, WoodDark, foot + new Vector3(0, pole / 2, 0), null, 6);
        Ball(parent, 0.06f, Brass, foot + new Vector3(0, pole + 0.03f, 0), null, 6);
        for (int i = 0; i < 3; i++) // three pieces at an angle: the cloth waves
            Box(parent, w / 3 + 0.02f, h * (1f - i * 0.06f), 0.03f, i == 1 ? stripe : cloth,
                foot + new Vector3((i + 0.5f) * w / 3 + 0.03f, pole - h / 2 - 0.05f - i * 0.02f, i == 1 ? 0.025f : 0f), new Vector3(0, i % 2 == 0 ? 14 : -14, 0));
    }

    static void WallBanner(Node3D face, float x, float top, float w, float h, StandardMaterial3D cloth)
    {
        Cyl(face, 0.025f, 0.025f, w + 0.14f, WoodDark, new Vector3(x, top, -0.1f), new Vector3(0, 0, 90), 6);
        foreach (float s in new[] { -1f, 1f }) Box(face, 0.035f, 0.035f, 0.18f, Iron, new Vector3(x + s * w * 0.42f, top, -0.02f)); // 0.52.1: held by the wall
        Box(face, w, h, 0.03f, cloth, new Vector3(x, top - h / 2, -0.1f));
        Add(face, new PrismMesh { Size = new Vector3(w, w * 0.45f, 0.03f) }, cloth, new Vector3(x, top - h - w * 0.22f, -0.1f), new Vector3(0, 0, 180));
        Box(face, w * 0.4f, w * 0.4f, 0.03f, Gold, new Vector3(x, top - h * 0.5f, -0.115f), new Vector3(0, 0, 45));
    }

    static void Plant(Node3D parent, Vector3 foot, float r, Material flower, Random rng)
    {
        Ball(parent, r, Pick(rng, new[] { Leaf, LeafLight }), foot + new Vector3(0, r * 0.6f, 0), new Vector3(1f, 0.85f, 1f), 7);
        if (flower == null) return;
        for (int i = 0; i < 3; i++) Ball(parent, r * 0.3f, flower, foot + new Vector3(Mathf.Cos(i * 2.1f) * r * 0.6f, r * 1.2f, Mathf.Sin(i * 2.1f) * r * 0.6f), null, 5);
    }

    static void Rocks(Node3D parent, Vector3 at, float spread, float r, int count, StandardMaterial3D[] tones, Random rng)
    {
        for (int i = 0; i < count; i++)
        {
            float s = R(rng, 0.6f, 1f) * r, a = R(rng, 0, Mathf.Tau), q = i == 0 ? 0 : R(rng, 0.4f, 1f) * spread;
            Ball(parent, s, Pick(rng, tones), at + new Vector3(Mathf.Cos(a) * q, s * 0.5f, Mathf.Sin(a) * q), new Vector3(1.15f, 0.8f, 1f), 6);
        }
    }
}
