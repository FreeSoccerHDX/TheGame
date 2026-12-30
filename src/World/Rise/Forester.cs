using System;
using Godot;

namespace Gnomeworks.World;

static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 904.</summary>
    static Func<Look, Node3D> ForesterRise => ForesterLevels;

    static readonly StandardMaterial3D ForesterGreen = C(0.30f, 0.45f, 0.25f);
    static readonly StandardMaterial3D[] ForesterShingles = { C(0.27f, 0.45f, 0.27f), C(0.23f, 0.39f, 0.24f), C(0.32f, 0.51f, 0.30f) },
        ForesterPatina = { C(0.30f, 0.56f, 0.45f), C(0.26f, 0.50f, 0.41f), C(0.36f, 0.62f, 0.50f) };

    /// <summary>
    /// The forester (2 × 2): green roofs and a tree nursery. I: a mossy tent-roofed hut with one bed. II: a half-timbered house
    /// beside a nursery that climbs up in steps. III: a stone lodge with a high lookout tower and nursery terraces.
    /// </summary>
    static Node3D ForesterLevels(Look k)
    {
        var root = new Node3D();
        var rng = Start(904);
        Box(root, 1.94f, 0.03f, 1.94f, Soil, new Vector3(0, 0.015f, 0));
        if (k.Step <= 0) ForesterOne(root, rng);
        else if (k.Step == 1) ForesterTwo(root, rng);
        else ForesterThree(root, rng);
        return root;
    }

    static void ForesterOne(Node3D root, Random rng)
    {
        // The roof reaches down to the ground.
        const float x = -0.26f, z = 0.34f, w = 1.04f, d = 0.98f;
        Box(root, w + 0.1f, 0.12f, d + 0.06f, StoneDark, new Vector3(x, 0.06f, z));
        Box(root, w - 0.04f, 0.16f, d - 0.03f, Wood, new Vector3(x, 0.14f, z));
        Gable(Group(root, new Vector3(x, 0, z), 90), d, w, 0.2f, 1.28f, 0.1f, 0.04f, 6, 0.24f, 0.05f, Moss, Boards[1], WoodDark, rng, 0.13f);
        var front = Group(root, new Vector3(x, 0, z - d / 2));
        Door(front, 0, 0.1f, 0.32f, 0.7f, ForesterGreen, WoodDark);
        RoundWindow(front, 0, 1.08f, 0.075f, WoodLight);
        Box(front, 0.5f, 0.08f, 0.2f, StoneLight, new Vector3(0, 0.05f, -0.15f));
        ForesterBed(root, new Vector3(0.66f, 0, 0.06f), 0.52f, 1.5f, 0.1f, 2, 5, 0.27f, rng);
        // Tools and a pot.
        ForesterPot(root, new Vector3(-0.78f, 0.03f, -0.5f), 0.36f);
        Cyl(root, 0.075f, 0.09f, 0.15f, Copper, new Vector3(0.1f, 0.1f, -0.74f), null, 9);
        Beam(root, new Vector3(0.14f, 0.07f, -0.74f), new Vector3(0.27f, 0.2f, -0.74f), 0.03f, Copper);
    }

    static void ForesterTwo(Node3D root, Random rng)
    {
        const float w = 1.16f, d = 1.16f, x = -0.36f, z = 0.32f, top = 1.46f;
        StoneBody(root, w, 0.5f, d, 0f, Masonry, rng, x, z, 0.16f);
        Box(root, w - 0.06f, top - 0.48f, d - 0.06f, Plaster, new Vector3(x, (top + 0.48f) / 2, z));
        for (int s = 0; s < 4; s++) Frame(Face(root, s, w - 0.06f, d - 0.06f, 0.48f, x, z), w - 0.06f, top - 0.49f, 0.07f, s != 0, 0.1f);
        Gable(Group(root, new Vector3(x, 0, z)), w, d, top, 0.86f, 0.12f, 0.16f, 6, 0.24f, 0.05f, ForesterShingles, Boards[0], WoodDark, rng, 0.12f);
        Chimney(root, new Vector3(x - 0.28f, 1.7f, z + 0.3f), 0.22f, 0.86f, Masonry, rng);
        var front = Face(root, 0, w, d, 0f, x, z);
        Door(front, 0.12f, 0.06f, 0.42f, 0.88f, ForesterGreen, WoodDark);
        Box(front, 0.62f, 0.08f, 0.26f, StoneLight, new Vector3(0.12f, 0.05f, -0.15f));
        Window(front, -0.34f, 0.94f, 0.22f, 0.32f);
        Window(Face(root, 3, w, d, 0f, x, z), 0, 0.98f, 0.3f, 0.32f, ForesterGreen);
        ForesterSign(Face(root, 3, w, d, top, x, z), 0.2f);
        // The nursery climbs up beside the house: small ones in front, the biggest at the back.
        for (int i = 0; i < 3; i++) ForesterBed(root, new Vector3(0.64f, 0, -0.62f + i * 0.58f), 0.64f, 0.54f, 0.14f + i * 0.24f, 3, 2, 0.26f + i * 0.13f, rng);
        ForesterPot(root, new Vector3(-0.8f, 0.03f, -0.5f), 0.46f);
        ForesterPot(root, new Vector3(0.16f, 0.03f, -0.8f), 0.36f);
    }

    static void ForesterThree(Node3D root, Random rng)
    {
        // The lodge: stone below, a jettied half-timbered floor above.
        const float w = 1.0f, d = 1.12f, x = -0.48f, z = 0.36f, stone = 1.02f, top = 1.72f;
        StoneBody(root, w, stone, d, 0f, Masonry, rng, x, z, 0.17f);
        const float w2 = w + 0.1f, d2 = d + 0.12f;
        Box(root, w2, top - stone + 0.02f, d2, Plaster, new Vector3(x, (top + stone) / 2, z));
        for (int s = 0; s < 4; s++) Frame(Face(root, s, w2, d2, stone - 0.02f, x, z), s % 2 == 0 ? w2 : d2, top - stone, 0.09f, true, 0.1f);
        Gable(Group(root, new Vector3(x, 0, z)), w2, d2, top, 0.78f, 0.1f, 0.14f, 6, 0.22f, 0.05f, ForesterPatina, Boards[0], WoodDark, rng, 0.12f);
        Chimney(root, new Vector3(x - 0.3f, 2.0f, z + 0.3f), 0.24f, 0.95f, Masonry, rng);
        var front = Face(root, 0, w, d, 0f, x, z);
        Door(front, 0.08f, 0.08f, 0.42f, 0.76f, ForesterGreen, StoneLight);
        Box(front, 0.74f, 0.1f, 0.3f, StoneLight, new Vector3(0.08f, 0.055f, -0.17f));
        var up = Face(root, 0, w2, d2, stone, x, z);
        foreach (float s in new[] { -0.25f, 0.25f }) Window(up, s, 0.38f, 0.24f, 0.3f);
        Window(Face(root, 3, w2, d2, stone, x, z), 0, 0.38f, 0.26f, 0.3f);
        ForesterSign(Face(root, 3, w2, d2, top, x, z), 0.2f);
        // The lookout tower over the tree tops.
        const float tx = 0.66f, tz = 0.5f, high = 2.32f;
        StoneBody(root, 0.62f, high, 0.62f, 0f, Masonry, rng, tx, tz, 0.19f);
        foreach (int s in new[] { 0, 1, 2 }) Slit(Face(root, s, 0.62f, 0.62f, 0f, tx, tz), 0, 1.72f, 0.34f);
        foreach (float sx in new[] { -1f, 1f })
        foreach (float sz in new[] { -1f, 1f })
        {
            Beam(root, new Vector3(tx + sx * 0.29f, high - 0.24f, tz + sz * 0.29f), new Vector3(tx + sx * 0.38f, high + 0.02f, tz + sz * 0.38f), 0.06f, WoodDark);
            Box(root, 0.075f, 0.66f, 0.075f, WoodDark, new Vector3(tx + sx * 0.38f, high + 0.37f, tz + sz * 0.38f));
        }
        Box(root, 0.9f, 0.08f, 0.9f, WoodDark, new Vector3(tx, high + 0.04f, tz));
        for (int s = 0; s < 4; s++)
        {
            var side = Face(root, s, 0.76f, 0.76f, high + 0.08f, tx, tz);
            Box(side, 0.7f, 0.24f, 0.05f, s % 2 == 0 ? Boards[1] : Boards[0], new Vector3(0, 0.12f, 0.003f));
            Box(side, 0.76f, 0.05f, 0.09f, WoodLight, new Vector3(0, 0.26f, 0));
            Box(side, 0.8f, 0.07f, 0.07f, WoodDark, new Vector3(0, 0.6f, 0.004f * s));
        }
        Spire(root, new Vector3(tx, high + 0.68f, tz), 0.72f, 0.03f, 0.72f, 4, 4, ForesterPatina);
        Vane(root, new Vector3(tx, high + 1.36f, tz), 0.55f);
        Cyl(root, 0.04f, 0.055f, 0.34f, Brass, new Vector3(tx, high + 0.42f, tz - 0.34f), new Vector3(80, 0, 0), 8); // the spyglass
        Box(root, 0.05f, 0.34f, 0.05f, Iron, new Vector3(tx, high + 0.23f, tz - 0.31f));
        // Nursery terraces before the tower.
        for (int i = 0; i < 2; i++) ForesterBed(root, new Vector3(0.58f, 0, -0.68f + i * 0.5f), 0.76f, 0.48f, 0.16f + i * 0.26f, 3, 1, 0.42f + i * 0.14f, rng, true);
        ForesterPot(root, new Vector3(-0.8f, 0.03f, -0.46f), 0.62f);
        ForesterPot(root, new Vector3(0.05f, 0.03f, -0.82f), 0.42f);
    }

    /// <summary>A bed of young trees, edged with trunks or walled with stone.</summary>
    static void ForesterBed(Node3D root, Vector3 at, float w, float d, float h, int nx, int nz, float tree, Random rng, bool stone = false)
    {
        var n = Group(root, at);
        Box(n, w - 0.06f, h, d - 0.06f, Soil, new Vector3(0, h / 2, 0));
        if (stone)
            foreach (float s in new[] { -1f, 1f })
            {
                Box(n, w, h + 0.03f, 0.08f, Masonry[1], new Vector3(0, (h + 0.03f) / 2, s * (d / 2 - 0.04f)));
                Box(n, 0.08f, h + 0.02f, d - 0.14f, Masonry[0], new Vector3(s * (w / 2 - 0.04f), (h + 0.02f) / 2, 0));
                Box(n, w + 0.04f, 0.04f, 0.12f, StoneLight, new Vector3(0, h + 0.04f, s * (d / 2 - 0.04f)));
            }
        else
        {
            int rows = Math.Max(1, Mathf.RoundToInt(h / 0.11f));
            float r = h / rows * 0.54f;
            for (int i = 0; i < rows; i++)
            foreach (float s in new[] { -1f, 1f })
            {
                float y = h / rows * (i + 0.5f);
                Cyl(n, r, r, w + 0.04f, Bark[(i + 2) % 3], new Vector3(0, y + 0.01f, s * (d / 2 - 0.04f)), new Vector3(0, 0, 90), 7);
                Cyl(n, r, r, d + 0.04f, Bark[i % 3], new Vector3(s * (w / 2 - 0.04f), y + 0.025f, 0), new Vector3(90, 0, 0), 7);
            }
        }
        for (int i = 0; i < nx; i++)
        for (int j = 0; j < nz; j++)
            FoodModels.Sapling(n, new Vector3((i - (nx - 1) / 2f) * (w - 0.1f) / nx, h - 0.01f, (j - (nz - 1) / 2f) * (d - 0.1f) / nz), tree * R(rng, 0.88f, 1.12f));
    }

    static void ForesterPot(Node3D root, Vector3 at, float tree)
    {
        Cyl(root, 0.11f, 0.08f, 0.17f, RedTiles[0], at + new Vector3(0, 0.085f, 0), null, 9);
        FoodModels.Sapling(root, at + new Vector3(0, 0.15f, 0), tree);
    }

    /// <summary>A carved fir on a gable.</summary>
    static void ForesterSign(Node3D gable, float y)
    {
        for (int i = 0; i < 3; i++) Add(gable, new PrismMesh { Size = new Vector3(0.3f - i * 0.07f, 0.2f, 0.05f) }, LeafLight, new Vector3(0, y + i * 0.12f, -0.02f - i * 0.009f));
    }
}
