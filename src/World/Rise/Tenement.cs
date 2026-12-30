using System;
using System.Collections.Generic;
using Godot;

namespace Gnomeworks.World;

static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 931.</summary>
    static Func<Look, Node3D> TenementRise => TenementLevels;

    static readonly StandardMaterial3D DwellBrick = C(0.68f, 0.34f, 0.24f), DwellBrickDark = C(0.50f, 0.25f, 0.18f), DwellYard = C(0.55f, 0.46f, 0.33f);
    static readonly float[] DwellSides = { -1f, 1f };

    // ---------------------------------------------------------------- parts shared by the big dwellings

    /// <summary>A block with sloping sides: w × d at the foot, wTop × dTop at the top; <paramref name="foot"/> = middle of its underside.</summary>
    static MeshInstance3D DwellHip(Node3D parent, float w, float d, float wTop, float dTop, float rise, Material mat, Vector3 foot)
    {
        var v = new List<Vector3>();
        var n = new List<Vector3>();
        Vector3 P(int x, int z, int top) => new(x * (top > 0 ? wTop : w) / 2, top * rise / 2, z * (top > 0 ? dTop : d) / 2);
        void Tri(Vector3 a, Vector3 b, Vector3 c)
        {
            var normal = (c - a).Cross(b - a);
            if (normal.LengthSquared() < 1e-12f) return;
            if (normal.Dot(a + b + c) < 0) (b, c, normal) = (c, b, -normal);
            normal = normal.Normalized();
            v.Add(a); v.Add(b); v.Add(c);
            n.Add(normal); n.Add(normal); n.Add(normal);
        }
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 e) { Tri(a, b, c); Tri(a, c, e); }
        foreach (int s in new[] { -1, 1 })
        {
            Quad(P(-1, s, -1), P(1, s, -1), P(1, s, 1), P(-1, s, 1));
            Quad(P(s, -1, -1), P(s, 1, -1), P(s, 1, 1), P(s, -1, 1));
            Quad(P(-1, -1, s), P(1, -1, s), P(1, 1, s), P(-1, 1, s));
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        Vector3[] vertices = v.ToArray(), normals = n.ToArray();
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        MeshShapes.Remember(mesh, vertices, normals);
        return Add(parent, mesh, mat, foot + new Vector3(0, rise / 2, 0));
    }

    /// <summary>A hipped roof of stepped rows of tiles.</summary>
    static void DwellRoof(Node3D parent, float w, float d, float wTop, float dTop, float rise, int rows, StandardMaterial3D[] tones, Vector3 foot)
    {
        for (int i = 0; i < rows; i++)
        {
            float a = i / (float)rows, b = (i + 1f) / rows, lip = i > 0 ? 0.09f : 0f;
            DwellHip(parent, Mathf.Lerp(w, wTop, a) + lip, Mathf.Lerp(d, dTop, a) + lip, Mathf.Lerp(w, wTop, b), Mathf.Lerp(d, dTop, b), rise / rows + 0.01f,
                tones[i % tones.Length], foot + new Vector3(0, i * rise / rows, 0));
        }
    }

    /// <summary>A window of few parts; its middle at x, y of the face.</summary>
    static void DwellPane(Node3D face, float x, float y, float w, float h, Material frame, StandardMaterial3D shutters = null)
    {
        Box(face, w + 0.16f, h + 0.16f, 0.08f, frame, new Vector3(x, y, -0.02f));
        Box(face, w, h, 0.06f, Glass, new Vector3(x, y, -0.05f));
        Box(face, 0.05f, h - 0.02f, 0.04f, Iron, new Vector3(x, y, -0.08f));
        Box(face, w - 0.02f, 0.05f, 0.03f, Iron, new Vector3(x, y + h * 0.14f, -0.08f));
        Box(face, w + 0.28f, 0.09f, 0.2f, frame, new Vector3(x, y - h / 2 - 0.08f, -0.05f));
        if (shutters == null) return;
        foreach (float s in DwellSides) Box(face, w * 0.45f, h + 0.06f, 0.06f, shutters, new Vector3(x + s * (w * 0.73f + 0.09f), y, -0.035f));
    }

    /// <summary>Rows of windows on one side of a body whose lowest floor begins at y.</summary>
    static void DwellPanes(Node3D root, int side, float w, float d, float cx, float cz, float y, int from, int floors, float floor, float[] xs, float pw, float ph, Material frame, float skipX = 99f)
    {
        var face = Face(root, side, w, d, y, cx, cz);
        for (int i = from; i < floors; i++)
            foreach (float x in xs)
                if (i > 0 || Mathf.Abs(x - skipX) > 0.1f) DwellPane(face, x, i * floor + floor * 0.55f, pw, ph, frame);
    }

    /// <summary>A brick body: dark foot, corner pillars, a band above every floor and a strong one under the roof.</summary>
    static void DwellBody(Node3D root, float w, float d, float cx, float cz, float y, int floors, float floor, Material corner, Material band, Material cornice)
    {
        float h = floors * floor;
        Box(root, w, h, d, DwellBrick, new Vector3(cx, y + h / 2, cz));
        Box(root, w + 0.07f, 0.5f, d + 0.07f, DwellBrickDark, new Vector3(cx, y + 0.25f, cz));
        foreach (float sx in DwellSides)
        foreach (float sz in DwellSides)
            Box(root, 0.36f, h - 0.02f, 0.36f, corner, new Vector3(cx + sx * (w / 2 - 0.1f), y + h / 2, cz + sz * (d / 2 - 0.1f)));
        for (int i = 1; i <= floors; i++)
            Box(root, w + (i == floors ? 0.36f : 0.24f), i == floors ? 0.26f : 0.13f, d + (i == floors ? 0.36f : 0.24f), i == floors ? cornice : band, new Vector3(cx, y + i * floor - 0.05f, cz));
    }

    /// <summary>The double door under a canopy with a lamp on both sides; wall face at z = 0.</summary>
    static void DwellDoor(Node3D face, float x, float canopy = 0.62f)
    {
        var n = Group(face, new Vector3(x, 0, 0));
        Box(n, 1.4f, 1.72f, 0.12f, Iron, new Vector3(0, 0.86f, -0.05f));
        foreach (float s in DwellSides)
        {
            Box(n, 0.56f, 1.55f, 0.1f, WoodDark, new Vector3(s * 0.31f, 0.79f, -0.09f));
            Box(n, 0.32f, 0.5f, 0.08f, Glass, new Vector3(s * 0.31f, 1.16f, -0.12f));
            Box(n, 0.06f, 0.26f, 0.07f, Brass, new Vector3(s * 0.09f, 0.72f, -0.16f));
            Box(n, 0.18f, 1.78f, 0.26f, Brass, new Vector3(s * 0.76f, 0.89f, -0.08f));
            Box(n, 0.07f, 0.07f, 0.2f, Iron, new Vector3(s * 1.0f, 1.3f, -0.1f));
            Cyl(n, 0.09f, 0.11f, 0.26f, LampGlass, new Vector3(s * 1.0f, 1.46f, -0.18f), null, 8);
        }
        Box(n, 1.95f, 0.13f, canopy, Copper, new Vector3(0, 1.84f, -canopy / 2 + 0.05f));
    }

    static void DwellRailing(Node3D root, float w, float d, float cx, float cz, float y, int px, int pz)
    {
        foreach (float s in DwellSides)
        {
            for (int i = 0; i <= px; i++) Box(root, 0.06f, 0.55f, 0.06f, Iron, new Vector3(cx - w / 2 + i * w / px, y + 0.275f, cz + s * d / 2));
            for (int i = 1; i < pz; i++) Box(root, 0.06f, 0.55f, 0.06f, Iron, new Vector3(cx + s * w / 2, y + 0.275f, cz - d / 2 + i * d / pz));
            Box(root, w + 0.1f, 0.07f, 0.1f, Brass, new Vector3(cx, y + 0.56f, cz + s * d / 2));
            Box(root, 0.09f, 0.06f, d - 0.1f, Brass, new Vector3(cx + s * w / 2, y + 0.56f, cz));
        }
    }

    /// <summary>A balcony on a wall face, its floor at y.</summary>
    static void DwellBalcony(Node3D face, float x, float y, float w, float deep, bool brackets = true)
    {
        Box(face, w, 0.12f, deep + 0.05f, StoneLight, new Vector3(x, y, -deep / 2 + 0.025f));
        int n = Mathf.Max(3, Mathf.RoundToInt(w / 0.35f));
        for (int i = 0; i <= n; i++) Box(face, 0.05f, 0.56f, 0.05f, Iron, new Vector3(x - w / 2 + 0.05f + i * (w - 0.1f) / n, y + 0.32f, -deep + 0.05f));
        Box(face, w, 0.07f, 0.09f, Brass, new Vector3(x, y + 0.62f, -deep + 0.05f));
        foreach (float s in DwellSides)
        {
            Box(face, 0.07f, 0.06f, deep - 0.03f, Brass, new Vector3(x + s * (w / 2 - 0.045f), y + 0.61f, -deep / 2 + 0.04f));
            if (brackets) Beam(face, new Vector3(x + s * (w / 2 - 0.2f), y - 0.4f, 0.02f), new Vector3(x + s * (w / 2 - 0.2f), y - 0.03f, -deep * 0.75f), 0.09f, Iron);
        }
    }

    static void DwellPipe(Node3D root, float x, float z, float from, float to, float r = 0.09f)
    {
        Cyl(root, r, r, to - from, Copper, new Vector3(x, (from + to) / 2, z));
        int rings = Math.Max(2, (int)((to - from) / 2f) + 1);
        for (int i = 0; i < rings; i++) Cyl(root, r + 0.05f, r + 0.05f, 0.1f, Brass, new Vector3(x, from + 0.15f + i * (to - from - 0.3f) / (rings - 1), z));
    }

    /// <summary>A copper water tank on iron legs.</summary>
    static void DwellTank(Node3D root, Vector3 foot, float r, float h)
    {
        foreach (float sx in DwellSides)
        foreach (float sz in DwellSides) Box(root, 0.1f, 0.5f, 0.1f, Iron, foot + new Vector3(sx * r * 0.6f, 0.25f, sz * r * 0.6f));
        Cyl(root, r, r, h, Copper, foot + new Vector3(0, 0.45f + h / 2, 0), null, 14);
        foreach (float t in new[] { 0.15f, 0.85f }) Cyl(root, r + 0.03f, r + 0.03f, 0.09f, Brass, foot + new Vector3(0, 0.45f + h * t, 0), null, 14);
        Cyl(root, 0.05f, r + 0.07f, 0.35f, Iron, foot + new Vector3(0, 0.62f + h, 0), null, 14);
    }

    static void DwellClock(Node3D face, float x, float y, float r)
    {
        Cyl(face, r, r, 0.16f, Brass, new Vector3(x, y, -0.06f), new Vector3(90, 0, 0), 20);
        for (int i = 0; i < 12; i++)
        {
            float a = Mathf.Tau * i / 12;
            Box(face, r * 0.26f, r * 0.26f, 0.12f, Brass, new Vector3(x + Mathf.Sin(a) * r * 1.06f, y + Mathf.Cos(a) * r * 1.06f, -0.06f), new Vector3(0, 0, -Mathf.RadToDeg(a)));
        }
        Cyl(face, r * 0.8f, r * 0.8f, 0.06f, LampGlass, new Vector3(x, y, -0.14f), new Vector3(90, 0, 0), 20);
        Box(face, 0.07f, r * 0.62f, 0.04f, Iron, new Vector3(x, y + r * 0.26f, -0.18f));
        Box(face, r * 0.46f, 0.07f, 0.03f, Iron, new Vector3(x - r * 0.18f, y, -0.18f));
    }

    /// <summary>A dormer standing in a steep roof, looking out of the face.</summary>
    static void DwellDormer(Node3D face, float x, float y, float deep, Material wall, Material roof, Material frame)
    {
        Box(face, 0.92f, 1.0f, deep, wall, new Vector3(x, y + 0.5f, deep / 2));
        DwellPane(face, x, y + 0.52f, 0.48f, 0.56f, frame);
        DwellHip(face, 1.16f, deep + 0.24f, 0.2f, deep - 0.3f, 0.34f, roof, new Vector3(x, y + 0.98f, deep / 2));
    }

    static void DwellTree(Node3D root, float x, float z, float h)
    {
        Cyl(root, 0.06f, 0.09f, h * 0.6f, WoodDark, new Vector3(x, h * 0.3f, z), null, 7);
        Ball(root, h * 0.27f, Leaf, new Vector3(x, h * 0.72f, z), new Vector3(1, 1.15f, 1));
        Ball(root, h * 0.19f, LeafLight, new Vector3(x + h * 0.06f, h * 0.93f, z - h * 0.05f));
    }

    // ---------------------------------------------------------------- tenement (8 × 6)

    /// <summary>1 = a low brick house of two floors with a drying yard; 2 = three floors under a mansard roof and a side wing with a terrace;
    /// 3 = four floors over the whole plot, two corner pavilions with pointed roofs and a clock tower.</summary>
    static Node3D TenementLevels(Look k)
    {
        var root = new Node3D();
        var rng = Start(931);
        int level = Math.Clamp(k.Step, 0, 2);
        const float y = 0.3f;
        Box(root, 7.9f, 0.06f, 5.9f, DwellYard, new Vector3(0, 0.03f, 0));
        if (level == 0)
        {
            const float w = 5.4f, d = 4.0f, cx = -0.7f, cz = 0.3f, fl = 1.95f, eave = y + 2 * fl;
            Box(root, w + 0.4f, y, d + 0.4f, StoneDark, new Vector3(cx, y / 2, cz));
            DwellBody(root, w, d, cx, cz, y, 2, fl, DwellBrickDark, Stone, WoodDark);
            DwellDoor(Face(root, 0, w, d, y, 0, cz), 0);
            DwellPanes(root, 0, w, d, cx, cz, y, 0, 2, fl, new[] { -1.9f, -0.75f, 0.7f, 1.95f }, 0.6f, 0.85f, WoodLight, 0.7f);
            foreach (int s in new[] { 1, 3 }) DwellPanes(root, s, w, d, cx, cz, y, 0, 2, fl, new[] { -1f, 1f }, 0.6f, 0.85f, WoodLight);
            DwellPanes(root, 2, w, d, cx, cz, y, 0, 2, fl, new[] { -1.7f, 0f, 1.7f }, 0.6f, 0.85f, WoodLight);
            Gable(Group(root, new Vector3(cx, 0, cz)), w, d, eave + 0.06f, 1.25f, 0.2f, 0.25f, 4, 0.7f, 0.06f, Slate, DwellBrick, WoodDark, rng);
            foreach (float x in new[] { -2.3f, 0.9f }) Chimney(root, new Vector3(x, eave + 0.7f, cz + 0.6f), 0.5f, 1.3f, Bricks, rng);
            Box(root, 1.9f, 0.15f, 0.5f, Stone, new Vector3(0, 0.1f, -2.05f));
            // The drying yard with a coal bunker.
            foreach (float z in new[] { -2.3f, 1.0f })
            {
                Box(root, 0.12f, 1.9f, 0.12f, WoodDark, new Vector3(3.1f, 0.95f, z));
                Box(root, 1.1f, 0.1f, 0.1f, WoodDark, new Vector3(3.1f, 1.8f, z));
            }
            foreach (float x in new[] { 2.7f, 3.5f }) Box(root, 0.03f, 0.03f, 3.3f, Rope, new Vector3(x, 1.86f, -0.65f));
            StandardMaterial3D[] cloth = { Cream, C(0.45f, 0.60f, 0.72f), Cream, Red };
            for (int i = 0; i < 4; i++) Box(root, 0.04f, i % 2 == 0 ? 1.0f : 0.7f, 0.62f, cloth[i], new Vector3(i % 2 == 0 ? 2.7f : 3.5f, i % 2 == 0 ? 1.37f : 1.52f, -1.8f + i * 0.75f));
            Box(root, 1.3f, 0.6f, 1.1f, DwellBrickDark, new Vector3(3.1f, 0.3f, 2.1f));
            Rocks(root, new Vector3(3.1f, 0.6f, 2.1f), 0.4f, 0.24f, 8, new[] { Coal, C(0.18f, 0.18f, 0.20f) }, rng);
            return root;
        }
        if (level == 1)
        {
            const float w = 5.6f, d = 4.9f, cx = -0.85f, cz = 0.1f, fl = 2.05f, eave = y + 3 * fl, ww = 1.75f, wd = 4.1f, wx = cx + w / 2 + ww / 2 - 0.05f, wz = 0.35f, terrace = y + 2 * fl;
            Box(root, 7.6f, y, 5.3f, StoneDark, new Vector3(0, y / 2, cz));
            DwellBody(root, w, d, cx, cz, y, 3, fl, DwellBrickDark, Stone, Brass);
            DwellBody(root, ww, wd, wx, wz, y, 2, fl, DwellBrickDark, Stone, Copper);
            var front = Face(root, 0, w, d, y, 0, cz);
            DwellDoor(front, 0);
            DwellPanes(root, 0, w, d, cx, cz, y, 0, 3, fl, new[] { -2.05f, -1.0f, 0.85f, 2.1f }, 0.62f, 0.95f, Brass, 0.85f);
            DwellBalcony(front, 0, fl + 0.12f, 2.1f, 0.4f, false);
            foreach (int s in new[] { 1, 3 }) DwellPanes(root, s, w, d, cx, cz, y, s == 1 ? 2 : 0, 3, fl, new[] { -1.3f, 1.3f }, 0.62f, 0.95f, Brass);
            DwellPanes(root, 2, w, d, cx, cz, y, 0, 3, fl, new[] { -1.8f, 0f, 1.8f }, 0.62f, 0.95f, Brass);
            DwellPanes(root, 0, ww, wd, wx, wz, y, 0, 2, fl, new[] { 0.05f }, 0.85f, 1.05f, Brass);
            DwellPanes(root, 1, ww, wd, wx, wz, y, 0, 2, fl, new[] { -1.1f, 1.1f }, 0.7f, 0.95f, Brass);
            DwellRailing(root, ww - 0.1f, wd - 0.1f, wx, wz, terrace + 0.07f, 3, 6);
            DwellTank(root, new Vector3(wx, terrace + 0.07f, 1.5f), 0.45f, 0.9f);
            const float rise = 1.6f, foot = eave + 0.07f;
            DwellRoof(root, w + 0.3f, d + 0.3f, w - 1.2f, d - 1.4f, rise, 4, Slate, new Vector3(cx, foot, cz));
            Box(root, w - 1.05f, 0.14f, d - 1.25f, Copper, new Vector3(cx, foot + rise + 0.05f, cz));
            foreach (int s in new[] { 0, 2 })
                foreach (float x in new[] { -1.8f, 0f, 1.8f }) DwellDormer(Face(root, s, w, d, foot, cx, cz), x, 0.08f, 0.9f, DwellBrickDark, Copper, Brass);
            foreach (float x in new[] { -2.6f, 0.9f }) Chimney(root, new Vector3(x, foot + rise, cz + 0.8f), 0.52f, 1.1f, Bricks, rng);
            Box(root, 1.9f, 0.15f, 0.4f, Stone, new Vector3(0, 0.1f, -2.7f));
            return root;
        }
        {
            const float w = 7.3f, d = 4.7f, cz = 0.4f, fl = 1.95f, eave = y + 4 * fl, pw = 2.0f, pd = 2.2f, px = 2.8f, pz = -1.7f, rise = 1.5f, foot = eave + 0.07f;
            Box(root, 7.8f, y, 5.75f, StoneDark, new Vector3(0, y / 2, 0));
            DwellBody(root, w, d, 0, cz, y, 4, fl, DwellBrickDark, Stone, Brass);
            var front = Face(root, 0, w, d, y, 0, cz);
            DwellDoor(front, 0, 0.7f);
            for (int i = 1; i < 4; i++)
            {
                DwellPane(front, -0.75f, i * fl + 1.1f, 0.7f, 1.3f, Brass);
                DwellPane(front, 0.75f, i * fl + 1.1f, 0.7f, 1.3f, Brass);
                DwellBalcony(front, 0, i * fl + 0.12f, 3.1f, 0.6f);
            }
            foreach (int s in new[] { 1, 3 }) DwellPanes(root, s, w, d, 0, cz, y, 0, 4, fl, s == 1 ? new[] { 0.3f, 1.6f } : new[] { -1.6f, -0.3f }, 0.7f, 1.0f, Brass);
            DwellPanes(root, 2, w, d, 0, cz, y, 0, 4, fl, new[] { -2.7f, -1.35f, 0f, 1.35f, 2.7f }, 0.7f, 1.0f, Brass);
            foreach (float sx in DwellSides)
            {
                float x = sx * px;
                DwellBody(root, pw, pd, x, pz, y, 4, fl, Brass, StoneLight, Copper);
                DwellPanes(root, 0, pw, pd, x, pz, y, 0, 4, fl, new[] { -0.42f, 0.42f }, 0.55f, 1.05f, Brass);
                DwellPanes(root, sx > 0 ? 1 : 3, pw, pd, x, pz, y, 0, 4, fl, new[] { 0f }, 0.75f, 1.05f, Brass);
                // An attic room and a pointed roof on every pavilion.
                Box(root, pw - 0.2f, 1.0f, pd - 0.2f, DwellBrick, new Vector3(x, foot + 0.5f, pz));
                DwellPane(Face(root, 0, pw - 0.2f, pd - 0.2f, foot, x, pz), 0, 0.5f, 0.6f, 0.5f, Brass);
                DwellRoof(root, pw + 0.12f, pd + 0.12f, 0.12f, 0.12f, 2.0f, 5, Slate, new Vector3(x, foot + 0.98f, pz));
                Cyl(root, 0.03f, 0.05f, 0.6f, Brass, new Vector3(x, foot + 3.2f, pz), null, 7);
                Ball(root, 0.11f, Brass, new Vector3(x, foot + 3.2f, pz));
            }
            DwellRoof(root, w + 0.3f, d + 0.3f, w - 1.2f, d - 1.5f, rise, 4, Slate, new Vector3(0, foot, cz));
            Box(root, w - 1.05f, 0.14f, d - 1.35f, Copper, new Vector3(0, foot + rise + 0.05f, cz));
            foreach (float x in new[] { -2.4f, -0.8f, 0.8f, 2.4f }) DwellDormer(Face(root, 2, w, d, foot, 0, cz), x, 0.08f, 0.9f, DwellBrickDark, Copper, Brass);
            // The clock tower over the entrance.
            const float tw = 2.1f, th = 2.7f, tz = -0.85f;
            Box(root, tw, th, tw, DwellBrick, new Vector3(0, foot + th / 2, tz));
            foreach (float sx in DwellSides)
            foreach (float sz in DwellSides) Box(root, 0.26f, th - 0.02f, 0.26f, Brass, new Vector3(sx * (tw / 2 - 0.07f), foot + th / 2, tz + sz * (tw / 2 - 0.07f)));
            foreach (int s in new[] { 0, 1, 3 }) DwellClock(Face(root, s, tw, tw, foot, 0, tz), 0, 1.82f, 0.62f);
            DwellPane(Face(root, 0, tw, tw, foot, 0, tz), 0, 0.62f, 0.9f, 0.6f, Brass);
            Box(root, tw + 0.35f, 0.2f, tw + 0.35f, Copper, new Vector3(0, foot + th + 0.05f, tz));
            DwellRoof(root, tw + 0.15f, tw + 0.15f, 0.15f, 0.15f, 1.5f, 4, CopperTiles, new Vector3(0, foot + th + 0.14f, tz));
            Cyl(root, 0.03f, 0.05f, 0.7f, Brass, new Vector3(0, foot + th + 1.9f, tz), null, 7);
            Ball(root, 0.13f, Brass, new Vector3(0, foot + th + 1.9f, tz));
            foreach (float x in new[] { -2.4f, 2.4f }) Chimney(root, new Vector3(x, foot + rise, 1.4f), 0.55f, 1.2f, Bricks, rng);
            DwellTank(root, new Vector3(-1.2f, foot + rise + 0.1f, 1.1f), 0.5f, 0.8f);
            foreach (float s in DwellSides) DwellPipe(root, s * 1.72f, cz - d / 2 - 0.14f, y, eave - 0.2f, 0.08f);
            Box(root, 1.9f, 0.15f, 0.8f, Stone, new Vector3(0, y + 0.02f, -2.4f));
        }
        return root;
    }
}
