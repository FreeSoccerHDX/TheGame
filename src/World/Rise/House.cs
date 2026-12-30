using System;
using Godot;

namespace Gnomeworks.World;

// The house (drawn 4 × 4). 1 = a small thatched log hut beside a fenced vegetable garden, 2 = a timber-framed cottage with
// a two-storeyed gable wing and a porch in the corner, 3 = a town house: stone below, jettied timber floor, red tiles.
static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 928.</summary>
    static Func<Look, Node3D> HouseRise => HouseLevels;

    static Node3D HouseLevels(Look k)
    {
        var root = new Node3D();
        var rng = Start(928);
        switch (k.Step)
        {
            case 0: HouseHut(root, rng); break;
            case 1: HouseCottage(root, rng); break;
            default: HouseTown(root, rng); break;
        }
        return root;
    }

    /// <summary>A fence of posts and two rails along a straight line on the ground.</summary>
    static void HouseFence(Node3D root, Vector3 a, Vector3 b, int fields, float h = 0.5f)
    {
        for (int i = 0; i <= fields; i++)
        {
            var at = a.Lerp(b, i / (float)fields);
            Box(root, 0.09f, h, 0.09f, WoodDark, at + new Vector3(0, h / 2, 0));
        }
        foreach (float y in new[] { 0.45f, 0.8f }) Beam(root, a + new Vector3(0, h * y, 0), b + new Vector3(0, h * y, 0), 0.055f, Wood, 0.05f);
    }

    static void HouseHut(Node3D root, Random rng)
    {
        const float w = 2.2f, d = 1.9f, y = 0.12f, h = 1.5f, rise = 1.15f;
        Box(root, 3.7f, 0.06f, 3.7f, Soil, new Vector3(0, 0.03f, 0));
        var hut = Group(root, new Vector3(0.45f, 0, 0.35f));
        Box(hut, w + 0.2f, 0.12f, d + 0.2f, StoneDark, new Vector3(0, 0.08f, 0));
        LogWalls(hut, w, d, y, h, 6, 0.3f, rng);
        float ridge = Gable(hut, w, d, y + h, rise, 0.24f, 0.24f, 5, 0.42f, 0.09f, Thatch, Boards[2], WoodDark, rng, 0.25f);
        var green = C(0.42f, 0.55f, 0.26f);
        Door(Group(hut, new Vector3(0, y, -d / 2 - 0.13f)), 0, 0, 0.72f, 1.25f, green, WoodLight);
        Box(hut, 0.95f, 0.1f, 0.34f, StoneLight, new Vector3(0, 0.09f, -d / 2 - 0.38f));
        foreach (float s in new[] { -1f, 1f }) Window(Group(hut, new Vector3(s * (w / 2 + 0.12f), y, 0), s * -90), 0, 0.85f, 0.4f, 0.4f, green);
        Box(hut, 0.38f, 0.26f, 0.32f, WoodDark, new Vector3(0.4f, ridge + 0.06f, 0)); // smoke vent with a lid
        foreach (float s in new[] { -1f, 1f }) Box(hut, 0.5f, 0.05f, 0.32f, Boards[0], new Vector3(0.4f, ridge + 0.25f, s * 0.12f), new Vector3(s * 28, 0, 0));
        // The rest of the plot: a fenced vegetable garden, firewood and a chopping block.
        foreach (float x in new[] { -1.55f, -1.1f })
        {
            Box(root, 0.3f, 0.12f, 1.9f, C(0.29f, 0.20f, 0.13f), new Vector3(x, 0.1f, 0.55f));
            for (int i = 0; i < 6; i++) Ball(root, 0.12f, i % 2 == 0 ? Leaf : LeafLight, new Vector3(x, 0.2f, -0.25f + i * 0.32f), null, 6);
        }
        HouseFence(root, new Vector3(-1.82f, 0.05f, -1.75f), new Vector3(-1.82f, 0.05f, 1.75f), 4);
        HouseFence(root, new Vector3(-1.82f, 0.05f, 1.75f), new Vector3(1.8f, 0.05f, 1.75f), 4);
        HouseFence(root, new Vector3(-1.82f, 0.05f, -1.75f), new Vector3(-0.45f, 0.05f, -1.75f), 2);
        Cyl(root, 0.18f, 0.2f, 0.34f, Bark[0], new Vector3(-0.85f, 0.22f, -1.2f), null, 9);
        Cyl(root, 0.15f, 0.15f, 0.35f, Cut, new Vector3(-0.85f, 0.23f, -1.2f), null, 9);
        Box(root, 0.04f, 0.14f, 0.2f, Steel, new Vector3(-0.85f, 0.45f, -1.2f), new Vector3(-14, 30, 0));
        Beam(root, new Vector3(-0.83f, 0.5f, -1.16f), new Vector3(-0.68f, 0.6f, -0.88f), 0.045f, WoodLight);
        Logs(root, new Vector3(1.45f, 0.06f, -1.35f), 90, 3, 0.09f, 0.6f, rng);
    }

    static void HouseCottage(Node3D root, Random rng)
    {
        const float w = 3.2f, d = 2.2f, z = 0.45f, y = 0.26f, h = 2.0f, wx = 0.85f, ww = 1.6f, wd = 2.05f, wz = -0.525f, h2 = 0.72f, zf = z - d / 2;
        StoneBody(root, 3.7f, y, 3.5f, 0f, Masonry, rng, 0, 0, 0.15f);
        Box(root, w, h, d, Plaster, new Vector3(0, y + h / 2, z));
        Box(root, ww, h + h2, wd, Plaster, new Vector3(wx, y + (h + h2) / 2, wz));
        var green = C(0.32f, 0.50f, 0.30f);
        // The house along X.
        foreach (int s in new[] { 0, 1, 2, 3 })
        {
            float len = s % 2 == 0 ? w : d;
            var face = Face(root, s, w, d, y, 0, z);
            if (s != 0) StoneWall(Group(face, new Vector3(0, 0, -0.015f)), len - 0.1f, 0.4f, Masonry, rng, 0.2f, 1f);
            Frame(face, len, h, 0.5f, s != 0, 0.14f);
            if (s == 0) continue;
            foreach (float x in s == 1 ? new[] { -0.45f } : new[] { -0.62f, 0.62f }) Window(face, x, 1.2f, 0.44f, 0.52f, s == 2 ? null : green);
        }
        Gable(Group(root, new Vector3(0, 0, z)), w, d, y + h, 1.5f, 0.24f, 0.22f, 6, 0.42f, 0.07f, Bark, Plaster, WoodDark, rng);
        var end = Face(root, 3, w, d, y + h, 0, z);
        Box(end, 0.12f, 1.25f, 0.1f, WoodDark, new Vector3(0, 0.62f, 0.012f));
        Box(end, 1.2f, 0.11f, 0.12f, WoodDark, new Vector3(0, 0.6f, 0.02f));
        // The wing towards the front with a floor above.
        foreach (int s in new[] { 0, 1, 3 })
        {
            float len = s == 0 ? ww : wd;
            var face = Face(root, s, ww, wd, y, wx, wz);
            var up = Face(root, s, ww, wd, y + h - 0.25f, wx, wz);
            Frame(up, len, h2 + 0.25f, 0, false, 0.13f);
            if (s == 3) continue;
            Frame(face, len, h - 0.25f, 0.5f, false, 0.14f);
            StoneWall(Group(face, new Vector3(0, 0, -0.015f)), len - 0.1f, 0.4f, Masonry, rng, 0.2f, 1f);
            Window(face, s == 0 ? 0 : 0.35f, 1.12f, 0.5f, 0.54f, green);
            if (s != 0) continue;
            FlowerBox(face, 0, 0.66f, 0.72f, Red);
            Window(up, 0, 0.52f, 0.44f, 0.5f, green);
        }
        Gable(Group(root, new Vector3(wx, 0, wz), 90), wd, ww, y + h + h2, 1.2f, 0.22f, 0.2f, 5, 0.42f, 0.07f, Bark, Plaster, WoodDark, rng);
        var top = Face(root, 0, ww, wd, y + h + h2, wx, wz);
        Box(top, 0.95f, 0.11f, 0.12f, WoodDark, new Vector3(0, 0.45f, 0.02f));
        Box(top, 0.12f, 1.0f, 0.1f, WoodDark, new Vector3(0, 0.5f, 0.012f));
        // Door in the corner under a lean-to porch.
        Door(Face(root, 0, w, d, y, 0, z), -0.72f, 0, 0.78f, 1.32f, green, WoodDark);
        HalfRoof(root, -0.82f, 1.7f, -1.6f, 1.62f, zf + 0.02f, 1.98f, 3, 0.4f, 0.06f, Bark, WoodDark, rng);
        foreach (float x in new[] { -1.55f, -0.08f }) Box(root, 0.12f, 1.38f, 0.12f, WoodDark, new Vector3(x, y + 0.68f, -1.45f));
        Box(root, 1.6f, 0.1f, 0.12f, WoodDark, new Vector3(-0.82f, 1.6f, -1.45f));
        Box(root, 1.0f, 0.13f, 0.24f, StoneLight, new Vector3(-0.75f, 0.065f, -1.86f));
        Chimney(root, new Vector3(-0.95f, y + h + 0.45f, z + 0.5f), 0.44f, 1.85f, Masonry, rng);
        Barrel(root, new Vector3(-1.45f, y, -1.12f), 0.15f, 0.44f, Water);
        foreach (float x in new[] { 0.35f, 1.35f }) Plant(root, new Vector3(x, 0.02f, -1.86f), 0.14f, x < 1 ? Gold : Red, rng);
        Logs(root, new Vector3(-1.72f, y, 0.6f), 0, 1, 0.08f, 0.9f, rng);
    }

    static void HouseTown(Node3D root, Random rng)
    {
        const float w = 3.3f, d = 3.0f, y = 0.28f, h1 = 1.9f, h2 = 1.5f, uw = w + 0.3f, ud = d + 0.3f, y2 = y + h1, eave = y2 + h2;
        StoneBody(root, 3.8f, y, 3.6f, 0f, Masonry, rng, 0, 0, 0.28f, false);
        StoneBody(root, w, h1, d, y, Ashlars, rng, 0, 0, 0.32f);
        Box(root, uw, h2, ud, Plaster, new Vector3(0, y2 + h2 / 2, 0));
        var red = C(0.62f, 0.24f, 0.18f);
        for (int s = 0; s < 4; s++)
        {
            float len = s % 2 == 0 ? uw : ud;
            var up = Face(root, s, uw, ud, y2);
            Frame(up, len, h2, 0.34f, true, 0.13f);
            for (int i = 0; i < 6; i++) Box(up, 0.12f, 0.11f, 0.26f, Wood, new Vector3(-len / 2 + (i + 0.5f) * len / 6, -0.06f, 0.05f));
            foreach (float x in new[] { -0.82f, 0.82f }) Window(up, x, 0.88f, 0.42f, 0.54f, red);
            var low = Face(root, s, w, d, y);
            foreach (float x in s == 0 ? new[] { -1.08f, 1.08f } : new[] { -0.6f, 0.6f }) Window(low, x, 1.08f, 0.42f, 0.52f);
            if (s != 0) continue;
            Window(up, 0, 0.88f, 0.4f, 0.54f);
            FlowerBox(up, 0, 0.42f, 0.62f, Gold);
        }
        Door(Face(root, 0, w, d, y), 0, 0, 0.82f, 1.35f, red, StoneLight, true);
        foreach (float s in new[] { -1f, 1f }) Lantern(root, new Vector3(s * 0.64f, y + 1.35f, -d / 2 - 0.14f), 1.2f);
        Box(root, 1.2f, 0.14f, 0.2f, StoneLight, new Vector3(0, 0.07f, -1.88f));
        Gable(root, uw, ud, eave, 1.6f, 0.15f, 0.16f, 6, 0.42f, 0.055f, RedTiles, Plaster, WoodDark, rng);
        foreach (int s in new[] { 1, 3 })
        {
            var gable = Face(root, s, uw, ud, eave);
            Box(gable, 0.12f, 1.4f, 0.1f, WoodDark, new Vector3(0, 0.7f, 0.012f));
            Box(gable, 1.6f, 0.11f, 0.12f, WoodDark, new Vector3(0, 0.7f, 0.02f));
            foreach (float x in new[] { -0.32f, 0.32f }) Window(gable, x, 0.36f, 0.24f, 0.32f, null, false);
        }
        Dormer(root, new Roof(0, 0, uw, eave, 1.6f, ud + 0.16f), 0, 1.0f, RedTiles, rng);
        Chimney(root, new Vector3(1.2f, eave + 0.5f, 0.65f), 0.42f, 1.7f, Bricks, rng);
        Chimney(root, new Vector3(-1.25f, eave + 0.5f, 0.65f), 0.36f, 1.5f, Bricks, rng);
        foreach (float x in new[] { -1.35f, 1.35f }) Plant(root, new Vector3(x, 0.26f, -1.66f), 0.16f, x < 0 ? Red : Cream, rng);
    }
}
