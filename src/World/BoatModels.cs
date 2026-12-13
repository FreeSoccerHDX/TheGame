using System;
using System.Collections.Generic;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// 0.40 low-poly boats (agent W): hulls from cross sections, built once per kind as merged meshes with vertex colours. The
/// origin lies on the water line amidships, the bow points to -Z. The floor inside lies above the water line (higher than
/// the rocking), so the water plane never shows inside the hull. Sails and oars are nodes of their own (BoatView moves them).
/// </summary>
public static class BoatModels
{
    static readonly Color Plank = new(0.50f, 0.33f, 0.18f), PlankDark = new(0.36f, 0.23f, 0.13f), Rim = new(0.66f, 0.47f, 0.27f),
        Floor = new(0.60f, 0.44f, 0.27f), Inside = new(0.42f, 0.28f, 0.16f), Mast = new(0.55f, 0.40f, 0.24f), Canvas = new(0.93f, 0.89f, 0.78f),
        Rope = new(0.35f, 0.27f, 0.17f), Crate = new(0.62f, 0.45f, 0.26f), Iron = new(0.30f, 0.31f, 0.33f);

    /// <summary>Shape of one kind: height of the floor above the water line, of the side, depth below.</summary>
    readonly record struct Shape(float L, float W, float Floor, float Side, float Deep, float Sheer, float Stern);

    static Shape ShapeOf(string kind)
    {
        var s = BoatRules.Get(kind);
        return kind switch
        {
            BoatRules.Large => new Shape(s.Length, s.Width, 0.42f, 1.15f, 0.65f, 0.75f, 0.74f),
            BoatRules.Fishing => new Shape(s.Length, s.Width, 0.14f, 0.42f, 0.25f, 0.18f, 0.62f),
            _ => new Shape(s.Length, s.Width, 0.18f, 0.58f, 0.33f, 0.28f, 0.66f),
        };
    }

    static readonly Dictionary<string, ArrayMesh> Hulls = new();
    static StandardMaterial3D _mat, _canvas;

    /// <summary>Vertex colours, both sides drawn (the hull is one shell).</summary>
    public static StandardMaterial3D Material() => _mat ??= new StandardMaterial3D
    { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.9f, CullMode = BaseMaterial3D.CullModeEnum.Disabled };

    static StandardMaterial3D CanvasMaterial() => _canvas ??= new StandardMaterial3D
    { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 1f, CullMode = BaseMaterial3D.CullModeEnum.Disabled, BacklightEnabled = true, Backlight = new Color(0.25f, 0.23f, 0.18f) };

    static readonly Dictionary<Color, StandardMaterial3D> TeamMats = new();
    static StandardMaterial3D TeamMaterial(Color c)
    {
        if (!TeamMats.TryGetValue(c, out var m))
            TeamMats[c] = m = new StandardMaterial3D { AlbedoColor = c, Roughness = 1f, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
        return m;
    }

    /// <summary>A finished boat: Hull (rocks), Sails (grow with the speed), Oars, and the places to sit.</summary>
    public sealed class Parts
    {
        public Node3D Root;
        public readonly List<Node3D> Sails = new();
        public readonly List<Node3D> Oars = new();
        public readonly List<MeshInstance3D> Team = new();
        public Vector3[] Seats = Array.Empty<Vector3>();
        /// <summary>Top of the masts (bars and labels go above it).</summary>
        public float Top;
    }

    public static Parts Build(string kind, int team)
    {
        var s = ShapeOf(kind);
        var parts = new Parts { Root = new Node3D { Name = "Hull" } };
        parts.Root.AddChild(new MeshInstance3D { Name = "Body", Mesh = Hull(kind, s), MaterialOverride = Material() });
        var color = TeamMaterial(SoldierLook.TeamColor(team));
        switch (kind)
        {
            case BoatRules.Large:
                Sail(parts, color, new Vector3(0, s.Floor, -s.L * 0.16f), 7.2f, 4.2f, 3.4f);
                Sail(parts, color, new Vector3(0, s.Floor + 0.3f, s.L * 0.22f), 6.0f, 3.4f, 2.7f);
                parts.Top = 8.6f;
                break;
            case BoatRules.Fishing:
                Oars(parts, s);
                parts.Top = 1.9f;
                break;
            default:
                Sail(parts, color, new Vector3(0, s.Floor, -s.L * 0.12f), 4.1f, 2.3f, 2.2f);
                parts.Top = 5.0f;
                break;
        }
        parts.Seats = Seats(kind, s);
        return parts;
    }

    static Vector3[] Seats(string kind, Shape s)
    {
        if (kind == BoatRules.Fishing) return new[] { new Vector3(0, s.Floor - 0.1f, 0.15f), new Vector3(0, s.Floor - 0.1f, -0.95f) };
        if (kind == BoatRules.Small)
            return new[] { new Vector3(0, s.Floor, s.L * 0.33f), new Vector3(-0.42f, s.Floor, s.L * 0.1f), new Vector3(0.42f, s.Floor, s.L * 0.1f), new Vector3(0, s.Floor, -s.L * 0.27f) };
        var list = new List<Vector3> { new(0, s.Floor + 0.62f, s.L * 0.41f) }; // the helm on the raised stern
        foreach (float z in new[] { 0.10f, -0.02f, -0.1f, -0.22f })
        {
            list.Add(new Vector3(-s.W * 0.28f, s.Floor, s.L * z));
            list.Add(new Vector3(s.W * 0.28f, s.Floor, s.L * z));
        }
        list.Add(new Vector3(0, s.Floor, s.L * 0.05f));
        list.Add(new Vector3(-0.35f, s.Floor, -s.L * 0.3f));
        list.Add(new Vector3(0.35f, s.Floor, -s.L * 0.3f));
        return list.ToArray();
    }

    // ---------------------------------------------------------------- hull

    static float Half(Shape s, float t) => s.W * 0.5f * (t < 0.5f ? Mathf.Lerp(s.Stern, 1f, Mathf.Sin(t * Mathf.Pi)) : 1f - Mathf.Pow((t - 0.5f) * 2f, 2.3f) * 0.97f);
    static float Edge(Shape s, float t) => s.Side + s.Sheer * Mathf.Pow(Mathf.Abs(2f * t - 0.9f), 2.2f) * (t > 0.45f ? 1f : 0.7f);
    static float Keel(Shape s, float t) => -s.Deep * (1f - Mathf.Pow(Mathf.Abs(2f * t - 0.85f), 3f) * 0.75f);

    static ArrayMesh Hull(string kind, Shape s)
    {
        if (Hulls.TryGetValue(kind, out var mesh)) return mesh;
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        const int N = 10;
        float wall = kind == BoatRules.Large ? 0.14f : 0.08f;
        Vector3[][] outer = new Vector3[N + 1][], inner = new Vector3[N + 1][];
        for (int i = 0; i <= N; i++)
        {
            float t = (float)i / N, z = s.L * (0.5f - t), w = Mathf.Max(0.03f, Half(s, t)), edge = Edge(s, t), keel = Keel(s, t);
            outer[i] = new[] { new Vector3(0, keel, z), new Vector3(w * 0.62f, keel * 0.6f, z), new Vector3(w * 0.9f, 0.04f, z), new Vector3(w * 0.97f, edge * 0.55f, z), new Vector3(w, edge, z) };
            float iw = Mathf.Max(0.01f, w - wall);
            inner[i] = new[] { new Vector3(iw, edge, z), new Vector3(Mathf.Max(0.01f, iw * 0.9f), s.Floor, z) };
        }
        Color[] bands = { PlankDark, PlankDark, Plank, Plank.Lightened(0.06f) };
        for (int i = 0; i < N; i++)
            foreach (int side in new[] { 1, -1 })
            {
                for (int k = 0; k < 4; k++) Quad(st, outer[i][k], outer[i + 1][k], outer[i + 1][k + 1], outer[i][k + 1], side, bands[k]);
                Quad(st, outer[i][4], outer[i + 1][4], inner[i + 1][0], inner[i][0], side, Rim);
                Quad(st, inner[i][0], inner[i + 1][0], inner[i + 1][1], inner[i][1], side, Inside);
                Quad(st, inner[i][1], inner[i + 1][1], inner[i + 1][1] with { X = 0 }, inner[i][1] with { X = 0 }, side, i % 2 == 0 ? Floor : Floor.Darkened(0.05f));
            }
        // Stern board, outside and inside.
        foreach (int side in new[] { 1, -1 })
        {
            for (int k = 0; k < 4; k++)
                Quad(st, outer[0][k] with { X = 0 }, outer[0][k], outer[0][k + 1], outer[0][k + 1] with { X = 0 }, side, bands[k].Darkened(0.06f));
            Quad(st, inner[0][1] with { X = 0, Z = s.L * 0.5f - wall }, inner[0][1] with { Z = s.L * 0.5f - wall }, inner[0][0] with { Z = s.L * 0.5f - wall }, inner[0][0] with { X = 0, Z = s.L * 0.5f - wall }, side, Inside);
            Quad(st, outer[0][4] with { X = 0 }, outer[0][4], inner[0][0] with { Z = s.L * 0.5f - wall }, inner[0][0] with { X = 0, Z = s.L * 0.5f - wall }, side, Rim);
        }
        Details(st, kind, s);
        st.GenerateNormals();
        mesh = st.Commit();
        return Hulls[kind] = mesh;
    }

    static void Details(SurfaceTool st, string kind, Shape s)
    {
        float W(float t) => Half(s, t) * 2f;
        void Bench(float z, float y) => Box(st, new Vector3(0, y, z), new Vector3(W(0.5f - z / s.L) * 0.86f, 0.06f, 0.28f), Rim.Darkened(0.12f));
        // Stem post at the bow.
        float bow = -s.L * 0.5f, top = Edge(s, 1f);
        Box(st, new Vector3(0, top * 0.5f + 0.08f, bow + 0.02f), new Vector3(0.12f, top + 0.35f, 0.16f), PlankDark);
        switch (kind)
        {
            case BoatRules.Large:
            {
                // Raised stern deck with a rail and the helm, hatch, crates, shields of planks along the rim.
                float zs = s.L * 0.40f, y = s.Floor + 0.6f;
                Box(st, new Vector3(0, y - 0.3f, zs), new Vector3(W(0.1f) * 0.86f, 0.62f, s.L * 0.17f), Floor.Darkened(0.12f));
                Box(st, new Vector3(0, y + 0.45f, s.L * 0.335f), new Vector3(0.07f, 0.75f, 0.07f), Mast);
                Box(st, new Vector3(0, y + 0.75f, s.L * 0.335f), new Vector3(0.62f, 0.07f, 0.07f), Mast);
                Box(st, new Vector3(0, y + 0.75f, s.L * 0.335f), new Vector3(0.07f, 0.62f, 0.07f), Mast);
                Box(st, new Vector3(0, s.Floor + 0.06f, -s.L * 0.06f), new Vector3(1.1f, 0.1f, 1.1f), PlankDark);
                Box(st, new Vector3(0.75f, s.Floor + 0.26f, s.L * 0.19f), new Vector3(0.52f, 0.52f, 0.52f), Crate);
                Box(st, new Vector3(0.72f, s.Floor + 0.2f, s.L * 0.12f), new Vector3(0.4f, 0.4f, 0.4f), Crate.Darkened(0.12f));
                Box(st, new Vector3(0, top + 0.5f, bow - 0.55f), new Vector3(0.1f, 0.1f, 1.6f), Mast, pitch: 0.35f);
                Box(st, new Vector3(-Half(s, 0.82f) - 0.03f, 0.75f, -s.L * 0.32f), new Vector3(0.07f, 0.5f, 0.09f), Iron); // anchor
                Box(st, new Vector3(-Half(s, 0.82f) - 0.03f, 0.52f, -s.L * 0.32f), new Vector3(0.07f, 0.09f, 0.42f), Iron);
                break;
            }
            case BoatRules.Fishing:
                Bench(0.15f, s.Floor + 0.16f);
                Bench(-0.95f, s.Floor + 0.16f);
                break;
            default:
                Bench(s.L * 0.33f, s.Floor + 0.2f);
                Bench(s.L * 0.1f, s.Floor + 0.2f);
                Bench(-s.L * 0.27f, s.Floor + 0.2f);
                Box(st, new Vector3(0, s.Side + 0.2f, s.L * 0.46f), new Vector3(0.06f, 0.06f, 0.8f), Mast, pitch: -0.2f); // tiller
                break;
        }
        Box(st, new Vector3(0, s.Side * 0.3f, s.L * 0.5f + 0.06f), new Vector3(0.07f, s.Side + s.Deep, 0.34f), PlankDark); // rudder
    }

    // ---------------------------------------------------------------- sails and oars

    static void Sail(Parts parts, Material team, Vector3 foot, float height, float width, float drop)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        Box(st, foot + new Vector3(0, height * 0.5f, 0), new Vector3(0.13f, height, 0.13f), Mast);
        float yard = foot.Y + height * 0.86f;
        Box(st, new Vector3(0, yard, foot.Z - 0.1f), new Vector3(width + 0.3f, 0.1f, 0.1f), Mast);
        st.GenerateNormals();
        parts.Root.AddChild(new MeshInstance3D { Name = "Mast", Mesh = st.Commit(), MaterialOverride = Material() });

        // The cloth hangs from the yard, bulged forward; BoatView scales it from furled (0.14) to full (1).
        var sail = new Node3D { Name = "Sail", Position = new Vector3(0, yard - 0.04f, foot.Z - 0.15f) };
        parts.Root.AddChild(sail);
        parts.Sails.Add(sail);
        var cloth = new SurfaceTool();
        cloth.Begin(Mesh.PrimitiveType.Triangles);
        var stripe = new SurfaceTool();
        stripe.Begin(Mesh.PrimitiveType.Triangles);
        const int C = 6, R = 4;
        Vector3 P(int c, int r)
        {
            float u = (float)c / C * 2f - 1f, v = (float)r / R;
            float belly = (1f - u * u) * Mathf.Sin(v * Mathf.Pi * 0.75f) * width * 0.17f + v * 0.1f;
            return new Vector3(u * width * 0.5f * (1f - 0.08f * v), -v * drop, -belly);
        }
        for (int r = 0; r < R; r++)
        for (int c = 0; c < C; c++)
            Quad(c is 2 or 3 ? stripe : cloth, P(c, r), P(c + 1, r), P(c + 1, r + 1), P(c, r + 1), 1, Canvas);
        cloth.GenerateNormals();
        stripe.GenerateNormals();
        sail.AddChild(new MeshInstance3D { Name = "Cloth", Mesh = cloth.Commit(), MaterialOverride = CanvasMaterial() });
        var mi = new MeshInstance3D { Name = "Stripe", Mesh = stripe.Commit(), MaterialOverride = team };
        sail.AddChild(mi);
        parts.Team.Add(mi);
        // Pennant on the mast top.
        var flag = new SurfaceTool();
        flag.Begin(Mesh.PrimitiveType.Triangles);
        var tip = foot + new Vector3(0, height, 0);
        flag.AddVertex(tip + new Vector3(0, 0.02f, 0.05f));
        flag.AddVertex(tip + new Vector3(0, -0.34f, 0.05f));
        flag.AddVertex(tip + new Vector3(0, -0.16f, 0.85f));
        flag.GenerateNormals();
        var pen = new MeshInstance3D { Name = "Pennant", Mesh = flag.Commit(), MaterialOverride = team };
        parts.Root.AddChild(pen);
        parts.Team.Add(pen);
    }

    static void Oars(Parts parts, Shape s)
    {
        foreach (int side in new[] { -1, 1 })
        {
            var oar = new Node3D { Name = side < 0 ? "OarL" : "OarR", Position = new Vector3(side * s.W * 0.48f, s.Side + 0.04f, -0.25f) };
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            Box(st, new Vector3(side * 0.45f, 0, 0), new Vector3(1.9f, 0.05f, 0.05f), Mast);
            Box(st, new Vector3(side * 1.5f, 0, 0), new Vector3(0.5f, 0.03f, 0.17f), Rim);
            st.GenerateNormals();
            oar.AddChild(new MeshInstance3D { Mesh = st.Commit(), MaterialOverride = Material() });
            parts.Root.AddChild(oar);
            parts.Oars.Add(oar);
        }
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>A quad, mirrored for side -1; flat shaded (GenerateNormals with separate vertices).</summary>
    static void Quad(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d, int side, Color color)
    {
        if (side < 0) (a, b, c, d) = (Mirror(d), Mirror(c), Mirror(b), Mirror(a));
        foreach (var v in new[] { a, b, c, a, c, d })
        {
            st.SetColor(color);
            st.SetSmoothGroup(uint.MaxValue);
            st.AddVertex(v);
        }
    }

    static Vector3 Mirror(Vector3 v) => v with { X = -v.X };

    internal static void Box(SurfaceTool st, Vector3 at, Vector3 size, Color color, float pitch = 0f)
    {
        var b = new Basis(Vector3.Right, pitch);
        Vector3 V(float x, float y, float z) => at + b * new Vector3(x * size.X * 0.5f, y * size.Y * 0.5f, z * size.Z * 0.5f);
        Quad(st, V(-1, 1, -1), V(1, 1, -1), V(1, 1, 1), V(-1, 1, 1), 1, color);
        Quad(st, V(-1, -1, 1), V(1, -1, 1), V(1, -1, -1), V(-1, -1, -1), 1, color.Darkened(0.1f));
        Quad(st, V(-1, 1, 1), V(1, 1, 1), V(1, -1, 1), V(-1, -1, 1), 1, color);
        Quad(st, V(1, 1, -1), V(-1, 1, -1), V(-1, -1, -1), V(1, -1, -1), 1, color);
        Quad(st, V(1, 1, 1), V(1, 1, -1), V(1, -1, -1), V(1, -1, 1), 1, color);
        Quad(st, V(-1, 1, -1), V(-1, 1, 1), V(-1, -1, 1), V(-1, -1, -1), 1, color);
    }
}
