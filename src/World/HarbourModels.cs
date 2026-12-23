using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.40 (agent W): 3D models of the Hafen (6×5: boat shed with an open front, slipway with a hull on the stocks, crane,
// timber and barrels) and of one cell of the Steg (planks on beams, posts only on some cells). Both are drawn at full
// size as merged meshes with vertex colours: a harbour is two draw calls, a pier cell one or two.
// Conventions as in BuildingModels: origin at the footprint centre, front (water side) towards −Z. A pier's origin lies
// on the water line; its deck is PierRules.Deck above it.
public static class HarbourModels
{
    public const string PostsName = "Posts";

    static readonly Color WoodDark = new(0.33f, 0.21f, 0.12f), Rope = new(0.72f, 0.63f, 0.43f), Iron = new(0.30f, 0.31f, 0.34f);
    static readonly Color[] Tones = { new(0.62f, 0.46f, 0.29f), new(0.55f, 0.38f, 0.22f), new(0.67f, 0.50f, 0.32f), new(0.58f, 0.42f, 0.26f), new(0.51f, 0.35f, 0.21f) };

    static ArrayMesh _deck, _posts, _beams;

    public static Node3D Create(string id, BuildingDef def) => id switch
    {
        HarbourRules.Harbour or "harbour" => Look48.HarbourShed(),
        PierRules.Pier or "pier" => Pier(),
        _ => null,
    };

    static Node3D Pier()
    {
        var root = new Node3D();
        root.AddChild(new MeshInstance3D { Name = "Deck", Mesh = _deck ??= DeckMesh(), MaterialOverride = BoatModels.Material() });
        root.AddChild(new MeshInstance3D { Name = PostsName, Mesh = _posts ??= PostsMesh(), MaterialOverride = BoatModels.Material() });
        return root;
    }

    /// <summary>A pier cell under construction: posts and the two beams.</summary>
    public static Node3D PierSite()
    {
        var root = new Node3D { Name = VillageModels.SiteName };
        root.AddChild(new MeshInstance3D { Name = "Beams", Mesh = _beams ??= Make(Beams), MaterialOverride = BoatModels.Material() });
        root.AddChild(new MeshInstance3D { Name = PostsName, Mesh = _posts ??= PostsMesh(), MaterialOverride = BoatModels.Material() });
        return root;
    }

    /// <summary>A pier cell shows posts only every third cell, staggered from row to row.</summary>
    public static bool HasPosts(int x, int z) => ((x + z) % 3 + 3) % 3 == 0;

    // ---------------------------------------------------------------- meshes

    static ArrayMesh Make(Action<SurfaceTool> draw)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        draw(st);
        st.GenerateNormals();
        return st.Commit();
    }

    static void Box(SurfaceTool st, Vector3 size, Color c, Vector3 at)
    {
        Vector3 P(float x, float y, float z) => at + new Vector3(x * size.X * 0.5f, y * size.Y * 0.5f, z * size.Z * 0.5f);
        void Face(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3)
        {
            st.SetSmoothGroup(uint.MaxValue);
            st.SetColor(c);
            foreach (var v in new[] { p0, p1, p2, p0, p2, p3 }) st.AddVertex(v);
        }
        Face(P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1));
        Face(P(-1, -1, 1), P(1, -1, 1), P(1, -1, -1), P(-1, -1, -1));
        Face(P(-1, 1, 1), P(1, 1, 1), P(1, -1, 1), P(-1, -1, 1));
        Face(P(1, 1, -1), P(-1, 1, -1), P(-1, -1, -1), P(1, -1, -1));
        Face(P(1, 1, 1), P(1, 1, -1), P(1, -1, -1), P(1, -1, 1));
        Face(P(-1, 1, -1), P(-1, 1, 1), P(-1, -1, 1), P(-1, -1, -1));
    }

    static ArrayMesh DeckMesh() => Make(st =>
    {
        float top = PierRules.Deck;
        // Planks of slightly different width, length and tone with nail heads (0.48).
        float[] edge = { -0.5f, -0.29f, -0.1f, 0.13f, 0.31f, 0.5f };
        for (int i = 0; i < 5; i++)
        {
            float w = edge[i + 1] - edge[i], x = (edge[i] + edge[i + 1]) * 0.5f, y = top - 0.035f - i % 2 * 0.006f;
            Box(st, new Vector3(w - 0.018f, 0.07f, 1f), Tones[i], new Vector3(x, y, 0));
            foreach (float z in new[] { -0.3f, 0.3f }) Box(st, new Vector3(0.03f, 0.012f, 0.03f), Iron, new Vector3(x, y + 0.038f, z + (i % 2 - 0.5f) * 0.04f));
        }
        Beams(st);
    });

    static void Beams(SurfaceTool st)
    {
        foreach (float z in new[] { -0.3f, 0.3f }) Box(st, new Vector3(1.0f, 0.13f, 0.11f), WoodDark, new Vector3(0, PierRules.Deck - 0.13f, z));
    }

    static ArrayMesh PostsMesh() => Make(st =>
    {
        const float below = 5.4f;
        float top = PierRules.Deck + 0.28f;
        Box(st, new Vector3(0.17f, below + top, 0.17f), WoodDark, new Vector3(0.36f, (top - below) * 0.5f, 0.36f));
        Box(st, new Vector3(0.21f, 0.07f, 0.21f), Rope, new Vector3(0.36f, top - 0.1f, 0.36f));
        Box(st, new Vector3(0.2f, 0.05f, 0.2f), Tones[1], new Vector3(0.36f, top + 0.01f, 0.36f));
    });
}
