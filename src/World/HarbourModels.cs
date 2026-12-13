using System;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 0.40 (agent W): 3D models of the Hafen (6×5: boat shed with an open front, slipway with a hull on the stocks, crane,
// timber and barrels) and of one cell of the Steg (planks on beams, posts only on some cells). Both are drawn at full
// size as merged meshes with vertex colours: a harbour is two draw calls, a pier cell one or two.
// Conventions as in BuildingModels: origin at the footprint centre, front (water side) towards −Z. A pier's origin lies
// on the water line; its deck is PierRules.Deck above it.
public static class HarbourModels
{
    public const string PostsName = "Posts", CraneName = "Crane";

    static readonly Color Wood = new(0.55f, 0.38f, 0.22f), WoodDark = new(0.33f, 0.21f, 0.12f), Light = new(0.70f, 0.52f, 0.32f), Plank = new(0.62f, 0.46f, 0.29f),
        Stone = new(0.55f, 0.53f, 0.49f), StoneDark = new(0.40f, 0.39f, 0.37f), Roof = new(0.30f, 0.39f, 0.46f), RoofDark = new(0.24f, 0.31f, 0.38f),
        Rope = new(0.72f, 0.63f, 0.43f), Iron = new(0.33f, 0.34f, 0.37f), Canvas = new(0.90f, 0.86f, 0.74f);

    static ArrayMesh _shed, _crane, _deck, _posts, _beams;

    public static Node3D Create(string id, BuildingDef def) => id switch
    {
        HarbourRules.Harbour or "harbour" => Harbour(),
        PierRules.Pier or "pier" => Pier(),
        _ => null,
    };

    static Node3D Harbour()
    {
        var root = new Node3D();
        root.AddChild(new MeshInstance3D { Name = "Shed", Mesh = _shed ??= ShedMesh(), MaterialOverride = BoatModels.Material() });
        root.AddChild(new MeshInstance3D { Name = CraneName, Mesh = _crane ??= CraneMesh(), MaterialOverride = BoatModels.Material(), Position = new Vector3(2.35f, 0f, -1.55f) });
        return root;
    }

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

    static void Box(SurfaceTool st, Vector3 size, Color c, Vector3 at, Vector3 deg = default)
    {
        var b = Basis.FromEuler(deg * (Mathf.Pi / 180f));
        Vector3 P(float x, float y, float z) => at + b * new Vector3(x * size.X * 0.5f, y * size.Y * 0.5f, z * size.Z * 0.5f);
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

    /// <summary>A beam between two points.</summary>
    static void Beam(SurfaceTool st, Vector3 a, Vector3 b, float thick, Color c)
    {
        var d = b - a;
        float yaw = Mathf.RadToDeg(Mathf.Atan2(d.X, d.Z)), pitch = -Mathf.RadToDeg(Mathf.Atan2(d.Y, new Vector2(d.X, d.Z).Length()));
        Box(st, new Vector3(thick, thick, d.Length()), c, (a + b) * 0.5f, new Vector3(pitch, yaw, 0));
    }

    static ArrayMesh ShedMesh() => Make(st =>
    {
        // Stone floor, and a timber slip that runs out of the open front.
        Box(st, new Vector3(5.8f, 0.24f, 3.24f), Stone, new Vector3(0, 0.08f, 0.8f));
        Box(st, new Vector3(5.9f, 0.16f, 3.3f), StoneDark, new Vector3(0, 0.0f, 0.8f));
        for (int i = 0; i < 8; i++) Box(st, new Vector3(2.5f, 0.1f, 0.18f), i % 2 == 0 ? Wood : Plank, new Vector3(-0.75f, 0.1f - i * 0.004f, -0.85f - i * 0.21f));
        foreach (float x in new[] { -1.5f, 0f }) Box(st, new Vector3(0.14f, 0.12f, 4.6f), WoodDark, new Vector3(x, 0.24f, -0.1f), new Vector3(1.5f, 0, 0));
        // Posts and walls: back and sides closed, the front open.
        foreach (float x in new[] { -2.75f, 0.95f, 2.75f })
        foreach (float z in new[] { -0.7f, 2.3f })
            Box(st, new Vector3(0.2f, 2.5f, 0.2f), WoodDark, new Vector3(x, 1.4f, z));
        for (int i = 0; i < 9; i++)
        {
            float y = 0.32f + i * 0.26f;
            var c = i % 2 == 0 ? Wood : Wood.Lightened(0.07f);
            Box(st, new Vector3(5.5f, 0.25f, 0.09f), c, new Vector3(0, y, 2.32f));
            foreach (float x in new[] { -2.78f, 2.78f }) Box(st, new Vector3(0.09f, 0.25f, 3.0f), c, new Vector3(x, y, 0.8f));
            if (i != 0) Box(st, new Vector3(1.7f, 0.25f, 0.09f), c, new Vector3(1.85f, y, -0.7f)); // the closed part of the front
        }
        Box(st, new Vector3(0.78f, 1.75f, 0.1f), Light, new Vector3(1.85f, 1.1f, -0.77f)); // door
        Box(st, new Vector3(0.1f, 0.1f, 0.08f), Iron, new Vector3(2.12f, 1.1f, -0.84f));
        // Roof: ridge along X, blue-grey shingles, the front eave reaches over the slip.
        foreach (float s in new[] { -1f, 1f })
            for (int i = 0; i < 4; i++)
            {
                float t = (i + 0.5f) / 4f;
                Box(st, new Vector3(6.2f - i % 2 * 0.03f, 0.12f, 0.66f), i % 2 == 0 ? Roof : RoofDark, new Vector3(0, 4.1f - t * 1.45f + i * 0.015f, 0.8f + s * t * 2.15f), new Vector3(s * 34f, 0, 0));
            }
        Box(st, new Vector3(6.3f, 0.16f, 0.24f), WoodDark, new Vector3(0, 4.16f, 0.8f));
        foreach (float x in new[] { -2.75f, 2.75f }) // gables
            for (int i = 0; i < 5; i++) Box(st, new Vector3(0.08f, 0.26f, 3.1f * (1f - i * 0.2f)), Wood.Darkened(0.08f), new Vector3(x, 2.75f + i * 0.26f, 0.8f));
        Box(st, new Vector3(3.9f, 0.18f, 0.18f), WoodDark, new Vector3(-0.9f, 2.6f, -0.7f));
        // A hull on the stocks: keel, ribs, the first planks.
        Box(st, new Vector3(0.14f, 0.16f, 3.5f), Light, new Vector3(-0.75f, 0.5f, 0.35f));
        for (int i = 0; i < 6; i++)
        {
            float z = -1.15f + i * 0.6f, w = 0.72f - Mathf.Abs(i - 2.8f) * 0.12f;
            foreach (float s in new[] { -1f, 1f })
            {
                Beam(st, new Vector3(-0.75f, 0.5f, z), new Vector3(-0.75f + s * w * 0.8f, 0.72f, z), 0.07f, Light);
                Beam(st, new Vector3(-0.75f + s * w * 0.8f, 0.72f, z), new Vector3(-0.75f + s * w, 1.3f, z), 0.07f, Light);
            }
        }
        for (int i = 0; i < 4; i++)
            foreach (float s in new[] { -1f, 1f })
            {
                float W(int k) => 0.76f - Mathf.Abs(k - 1.9f) * 0.13f;
                Beam(st, new Vector3(-0.75f + s * W(i), 0.86f, -1.15f + i * 0.78f), new Vector3(-0.75f + s * W(i + 1), 0.86f, -0.37f + i * 0.78f), 0.16f, Plank);
            }
        // Timber, barrels, a rope coil and a rolled sail.
        for (int i = 0; i < 5; i++) Box(st, new Vector3(0.2f, 0.08f, 1.9f), i % 2 == 0 ? Light : Plank, new Vector3(-2.35f + (i % 3) * 0.22f, 0.27f + i / 3 * 0.09f, -0.0f));
        foreach (var (x, z) in new[] { (1.55f, 1.8f), (2.2f, 1.7f), (1.9f, 1.15f) })
        {
            Box(st, new Vector3(0.44f, 0.6f, 0.44f), Wood, new Vector3(x, 0.5f, z));
            Box(st, new Vector3(0.44f, 0.58f, 0.44f), Wood.Darkened(0.05f), new Vector3(x, 0.49f, z), new Vector3(0, 45, 0));
            Box(st, new Vector3(0.48f, 0.06f, 0.48f), Iron, new Vector3(x, 0.62f, z), new Vector3(0, 22, 0));
        }
        for (int i = 0; i < 3; i++) Box(st, new Vector3(0.5f - i * 0.08f, 0.09f, 0.5f - i * 0.08f), Rope.Darkened(i * 0.05f), new Vector3(1.05f, 0.14f + i * 0.09f, -1.5f), new Vector3(0, i * 30, 0));
        Box(st, new Vector3(0.24f, 0.24f, 2.0f), Canvas, new Vector3(0.5f, 0.34f, 1.2f));
        foreach (float x in new[] { -2.6f, 1.1f }) Box(st, new Vector3(0.22f, 0.9f, 0.22f), WoodDark, new Vector3(x, 0.35f, -2.25f)); // mooring posts
    });

    static ArrayMesh CraneMesh() => Make(st =>
    {
        Box(st, new Vector3(0.7f, 0.2f, 0.7f), StoneDark, new Vector3(0, 0.1f, 0));
        Box(st, new Vector3(0.22f, 3.3f, 0.22f), WoodDark, new Vector3(0, 1.7f, 0));
        Beam(st, new Vector3(0, 3.1f, 0.25f), new Vector3(-0.25f, 3.75f, -1.75f), 0.16f, Wood);
        Beam(st, new Vector3(0, 1.9f, -0.05f), new Vector3(-0.12f, 3.42f, -0.85f), 0.11f, Wood);
        Beam(st, new Vector3(-0.24f, 3.72f, -1.66f), new Vector3(-0.24f, 1.5f, -1.66f), 0.04f, Rope);
        Box(st, new Vector3(0.14f, 0.2f, 0.14f), Iron, new Vector3(-0.24f, 1.42f, -1.66f));
        Box(st, new Vector3(0.5f, 0.3f, 0.3f), Wood, new Vector3(0, 0.95f, 0.22f)); // winch
        Box(st, new Vector3(0.34f, 0.2f, 0.34f), Rope, new Vector3(0, 0.95f, 0.22f));
    });

    static ArrayMesh DeckMesh() => Make(st =>
    {
        float top = PierRules.Deck;
        for (int i = 0; i < 4; i++)
            Box(st, new Vector3(0.235f, 0.07f, 1.0f), (i % 2 == 0 ? Plank : Wood.Lightened(0.05f)).Darkened(i == 3 ? 0.06f : 0f), new Vector3(-0.375f + i * 0.25f, top - 0.035f, 0));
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
    });
}
