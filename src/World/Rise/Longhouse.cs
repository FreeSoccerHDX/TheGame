using System;
using Godot;

namespace Gnomeworks.World;

// The longhouse (drawn 8 × 5). 1 = a low, plain log longhouse with thatch in a fenced yard, 2 = a bigger hall with shingles,
// a carved porch and a high cross wing at one end, 3 = the feast hall: a raised nave with side aisles between two gable towers.
static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 929.</summary>
    static Func<Look, Node3D> LonghouseRise => LonghouseLevels;

    static Node3D LonghouseLevels(Look k)
    {
        var root = new Node3D();
        var rng = Start(929);
        switch (k.Step)
        {
            case 0: LonghouseLow(root, rng); break;
            case 1: LonghouseGreat(root, rng); break;
            default: LonghouseFeast(root, rng); break;
        }
        return root;
    }

    /// <summary>A dragon head on the end of a ridge, looking along +X of its yaw.</summary>
    static void LonghouseDragon(Node3D root, Vector3 at, float yaw, Material wood)
    {
        var head = Group(root, at, yaw);
        Beam(head, new Vector3(-0.1f, 0, 0), new Vector3(0.18f, 0.52f, 0), 0.17f, wood);
        Box(head, 0.4f, 0.17f, 0.18f, wood, new Vector3(0.28f, 0.56f, 0), new Vector3(0, 0, -12));
        Box(head, 0.3f, 0.06f, 0.13f, Red, new Vector3(0.31f, 0.45f, 0), new Vector3(0, 0, -26));
        foreach (float z in new[] { -1f, 1f }) Beam(head, new Vector3(0.16f, 0.6f, z * 0.06f), new Vector3(-0.04f, 0.84f, z * 0.1f), 0.05f, WoodDark);
    }

    /// <summary>A carved post with coloured rings, from its foot up.</summary>
    static void LonghousePost(Node3D root, Vector3 foot, float h, float r)
    {
        Cyl(root, r, r * 1.1f, h, WoodLight, foot + new Vector3(0, h / 2, 0), null, 8);
        foreach (float t in new[] { 0.12f, 0.5f, 0.85f }) Cyl(root, r * 1.3f, r * 1.3f, 0.1f, t < 0.4f ? Red : Gold, foot + new Vector3(0, h * t, 0), null, 8);
    }

    static void LonghouseLow(Node3D root, Random rng)
    {
        const float w = 5.3f, d = 2.5f, y = 0.12f, h = 1.5f;
        Box(root, 7.6f, 0.06f, 4.6f, Soil, new Vector3(0, 0.03f, 0));
        var hall = Group(root, new Vector3(0, 0, 0.4f));
        Box(hall, w + 0.24f, 0.12f, d + 0.24f, StoneDark, new Vector3(0, 0.08f, 0));
        LogWalls(hall, w, d, y, h, 6, 0.3f, rng);
        float ridge = Gable(hall, w, d, y + h, 1.3f, 0.26f, 0.26f, 5, 0.55f, 0.1f, Thatch, Boards[2], WoodDark, rng, 0.3f);
        var front = Group(hall, new Vector3(0, y, -d / 2 - 0.13f));
        Door(front, 0, 0, 0.95f, 1.22f, WoodDark, WoodLight);
        foreach (float x in new[] { -1.5f, 1.5f }) Window(front, x, 0.8f, 0.42f, 0.38f);
        Box(hall, 1.25f, 0.1f, 0.34f, StoneLight, new Vector3(0, 0.09f, -d / 2 - 0.4f));
        foreach (float s in new[] { -1f, 1f }) RoundShield(Group(hall, new Vector3(s * (w / 2 + 0.03f), y + h, 0), s * -90), 0, 0.42f, 0.28f, Red, -0.09f);
        Box(hall, 0.6f, 0.3f, 0.4f, WoodDark, new Vector3(0, ridge + 0.08f, 0)); // smoke vent with a lid
        foreach (float s in new[] { -1f, 1f }) Box(hall, 0.76f, 0.06f, 0.4f, Boards[0], new Vector3(0, ridge + 0.31f, s * 0.155f), new Vector3(s * 28, 0, 0));
        // Yard: a fence with the way in the middle, firewood at one end, a rack with hides at the other.
        foreach (float s in new[] { -1f, 1f })
        {
            HouseFence(root, new Vector3(s * 3.72f, 0.05f, -2.2f), new Vector3(s * 3.72f, 0.05f, 2.2f), 4);
            HouseFence(root, new Vector3(s * 3.72f, 0.05f, -2.2f), new Vector3(s * 1.1f, 0.05f, -2.2f), 3);
        }
        Logs(root, new Vector3(3.3f, 0.06f, 0.5f), 0, 3, 0.1f, 1.3f, rng);
        foreach (float z in new[] { -0.6f, 1.2f }) Box(root, 0.09f, 1.1f, 0.09f, WoodDark, new Vector3(-3.3f, 0.6f, z));
        Box(root, 0.07f, 0.07f, 2.0f, Wood, new Vector3(-3.3f, 1.12f, 0.3f));
        foreach (var (z, m) in new[] { (-0.15f, Bark[2]), (0.72f, Rope) }) Box(root, 0.05f, 0.62f, 0.6f, m, new Vector3(-3.3f, 0.8f, z));
        Barrel(root, new Vector3(1.95f, 0.06f, -1.3f), 0.17f, 0.46f, Water);
    }

    static void LonghouseGreat(Node3D root, Random rng)
    {
        const float w = 6.0f, d = 3.1f, x0 = -0.65f, z0 = 0.3f, y = 0.3f, h = 1.8f, rise = 1.85f, wx = 2.75f, ww = 1.95f, wd = 4.2f, wh = 2.5f, wrise = 1.6f;
        StoneBody(root, 7.7f, y, 4.6f, 0f, Masonry, rng, 0, 0, 0.3f, false);
        Box(root, w - 0.02f, h, d - 0.02f, Boards[2], new Vector3(x0, y + h / 2, z0));
        foreach (int s in new[] { 0, 2, 3 })
        {
            float len = s == 3 ? d : w;
            var face = Face(root, s, w, d, y, x0, z0);
            BoardWall(face, len, h, Boards, rng, 0.33f);
            StoneWall(Group(face, new Vector3(0, 0, -0.05f)), len, 0.6f, Masonry, rng, 0.3f, 1f);
            Box(face, len + 0.1f, 0.15f, 0.18f, WoodDark, new Vector3(0, h - 0.08f, -0.03f - s % 2 * 0.01f));
            int posts = s == 3 ? 2 : 6;
            for (int i = 0; i <= posts; i++)
                if (s != 3 || i == 1) Box(face, 0.18f, h, 0.2f, WoodDark, new Vector3(-len / 2 + i * len / posts, h / 2, -0.05f));
            var win = Group(face, new Vector3(0, 0, -0.05f));
            foreach (float x in s == 0 ? new[] { -1.5f, -2.5f } : s == 2 ? new[] { -0.5f, 1.5f, 2.5f } : new[] { -0.75f, 0.75f }) Window(win, x, 1.1f, 0.46f, 0.46f);
        }
        float ridge = Gable(Group(root, new Vector3(x0, 0, z0)), w, d, y + h, rise, 0.28f, 0.3f, 6, 0.55f, 0.07f, Bark, Boards[0], WoodLight, rng);
        var gable = Face(root, 3, w, d, y + h, x0, z0);
        Box(gable, 0.15f, 1.65f, 0.12f, WoodDark, new Vector3(0, 0.82f, 0.01f));
        Box(gable, 1.6f, 0.13f, 0.14f, WoodDark, new Vector3(0, 0.75f, 0.02f));
        RoundShield(gable, 0, 0.75f, 0.32f, Red, -0.09f);
        LonghouseDragon(root, new Vector3(x0 - w / 2 - 0.12f, ridge + 0.1f, z0), 180, WoodLight);
        // The cross wing: higher than the hall, its gable to the front.
        Box(root, ww, wh, wd, Plaster, new Vector3(wx, y + wh / 2, 0));
        for (int s = 0; s < 4; s++)
        {
            if (s == 3) continue;
            float len = s % 2 == 0 ? ww : wd;
            var face = Face(root, s, ww, wd, y, wx);
            StoneWall(Group(face, new Vector3(0, 0, -0.03f)), len, 0.9f, Masonry, rng, 0.3f, 1f);
            Frame(face, len, wh, 0.98f, true, 0.16f);
            var win = Group(face, new Vector3(0, 0, -0.02f));
            foreach (float x in s == 1 ? new[] { -1.1f, 0f, 1.1f } : new[] { 0f }) Window(win, x, 1.65f, 0.5f, 0.62f);
        }
        float high = Gable(Group(root, new Vector3(wx, 0, 0), 90), wd, ww, y + wh, wrise, 0.14f, 0.16f, 5, 0.55f, 0.07f, Bark, Boards[0], WoodLight, rng);
        foreach (int s in new[] { 0, 2 })
        {
            var face = Face(root, s, ww, wd, y + wh, wx);
            Box(face, 1.1f, 0.13f, 0.14f, WoodDark, new Vector3(0, 0.62f, 0.02f));
            Box(face, 0.14f, 1.4f, 0.12f, WoodDark, new Vector3(0, 0.7f, 0.01f));
            RoundShield(face, 0, 0.62f, 0.3f, s == 0 ? Red : Gold, -0.09f);
        }
        LonghouseDragon(root, new Vector3(wx, high + 0.1f, -wd / 2 + 0.05f), 90, WoodLight);
        // Carved porch over the door.
        float zf = z0 - d / 2;
        Door(Group(root, new Vector3(0, y, zf - 0.06f)), 0, 0, 1.05f, 1.42f, WoodDark, WoodLight);
        FrontGable(root, 0, -1.35f, 1.65f, 1.75f, y + 1.7f, 0.85f, 4, 0.45f, Bark, Boards[1], WoodLight, rng);
        foreach (float s in new[] { -1f, 1f })
        {
            LonghousePost(root, new Vector3(s * 0.76f, y, -2.05f), 1.72f, 0.11f);
            Lantern(root, new Vector3(s * 0.76f, y + 1.25f, -2.24f), 1.3f);
        }
        RoundShield(Group(root, new Vector3(0, y + 1.98f, -2.175f)), 0, 0, 0.2f, Gold, -0.06f);
        Box(root, 1.5f, 0.15f, 0.2f, StoneLight, new Vector3(0, 0.075f, -2.38f));
        Chimney(root, new Vector3(-1.6f, y + h + 0.7f, z0 + 0.7f), 0.52f, 1.9f, Masonry, rng);
        Barrel(root, new Vector3(-1.2f, y, -1.65f), 0.18f, 0.48f);
        Barrel(root, new Vector3(-1.6f, y, -1.68f), 0.16f, 0.42f, Water);
        Box(root, 1.0f, 0.06f, 0.26f, WoodLight, new Vector3(-2.8f, y + 0.36f, -1.65f));
        foreach (float x in new[] { -3.2f, -2.4f }) Box(root, 0.07f, 0.34f, 0.2f, WoodDark, new Vector3(x, y + 0.17f, -1.65f));
    }

    static void LonghouseFeast(Node3D root, Random rng)
    {
        const float y = 0.4f, nw = 5.3f, nd = 2.4f, top = 3.7f, rise = 1.85f, ad = 3.8f, ah = 1.55f, tx = 3.05f, tw = 1.5f, td = 4.15f, th = 2.75f, trise = 1.5f, lower = 1.55f;
        StoneBody(root, 7.8f, y, 4.6f, 0f, Masonry, rng, 0, 0, 0.4f, false);
        // Side aisles under lean-to roofs, the nave with its row of windows above them.
        Box(root, nw, ah, ad, Joint, new Vector3(0, y + ah / 2, 0));
        Box(root, nw, top - y, nd, Plaster, new Vector3(0, (y + top) / 2, 0));
        foreach (int s in new[] { 0, 2 })
        {
            float o = s == 0 ? -1f : 1f;
            var low = Face(root, s, nw, ad, y);
            StoneWall(low, nw, ah, Ashlars, rng, 0.5f, 1f);
            foreach (float x in s == 0 ? new[] { -1.65f, 1.65f } : new[] { -1.5f, 0f, 1.5f }) Window(Group(low, new Vector3(0, 0, -0.02f)), x, 0.85f, 0.5f, 0.66f);
            HalfRoof(root, 0, 4.7f, o * (ad / 2 + 0.2f), y + ah - 0.12f, o * nd / 2, 2.72f, 2, 0.6f, 0.06f, Slate, WoodDark, rng);
            var clear = Face(root, s, nw, nd, 2.7f);
            for (int i = 0; i <= 5; i++) Box(clear, 0.14f, top - 2.7f, 0.14f, WoodDark, new Vector3((i - 2.5f) * 0.9f, (top - 2.7f) / 2, 0.012f));
            foreach (float at in new[] { 0.07f, 0.88f }) Box(clear, 4.6f, 0.13f, 0.14f, WoodDark, new Vector3(0, at, 0.02f));
            for (int i = 0; i < 5; i++)
                if (i != 2 && (s == 0 || i % 2 == 0) || s != 0 && i == 2) Window(clear, (i - 2) * 0.9f, 0.46f, 0.46f, 0.46f, null, false);
        }
        float ridge = Gable(root, nw, nd, top, rise, 0.2f, 0.16f, 6, 0.55f, 0.065f, Slate, Boards[0], Gold, rng);
        foreach (float s in new[] { -1f, 1f })
        {
            var gable = Face(root, s > 0 ? 1 : 3, nw, nd, top);
            RoundShield(gable, 0, 0.95f, 0.3f, Red, -0.05f);
            LonghouseDragon(root, new Vector3(s * (nw / 2 + 0.12f), ridge + 0.1f, 0), s > 0 ? 0 : 180, Gold);
            // Gable towers across both ends: stone below, timber above.
            Box(root, tw, th, td, Plaster, new Vector3(s * tx, y + th / 2, 0));
            foreach (int side in new[] { 0, s > 0 ? 1 : 3, 2 })
            {
                float len = side % 2 == 0 ? tw : td;
                var face = Face(root, side, tw, td, y, s * tx);
                StoneWall(Group(face, new Vector3(0, 0, -0.03f)), len, lower, Ashlars, rng, 0.5f, 1f);
                Frame(Group(face, new Vector3(0, lower, 0)), len, th - lower, 0, false, 0.16f);
                foreach (float x in side % 2 == 0 ? new[] { 0f } : new[] { -1f, 1f })
                {
                    Window(Group(face, new Vector3(0, 0, -0.04f)), x, 0.85f, 0.46f, 0.66f);
                    if (side != 0) Window(face, x, lower + 0.62f, 0.46f, 0.5f, null, false);
                }
                if (side == 0) WallBanner(face, 0, th - 0.1f, 0.62f, 1.2f, Red);
            }
            float high = Gable(Group(root, new Vector3(s * tx, 0, 0), 90), td, tw, y + th, trise, 0.14f, 0.1f, 5, 0.6f, 0.065f, Slate, Boards[0], Gold, rng);
            foreach (int side in new[] { 0, 2 }) RoundShield(Face(root, side, tw, td, y + th, s * tx), 0, 0.5f, 0.27f, Gold, -0.05f);
            LonghouseDragon(root, new Vector3(s * tx, high + 0.1f, -td / 2 + 0.05f), 90, Gold);
            Chimney(root, new Vector3(s * 1.5f, top + 0.6f, 0.65f), 0.46f, 1.75f, Masonry, rng);
        }
        Cupola(root, new Vector3(0, ridge, 0), 1.2f, CopperTiles, Ashlars[1], LampGlass);
        // The great carved porch.
        Door(Group(root, new Vector3(0, y, -ad / 2 - 0.05f)), 0, 0, 1.25f, 1.45f, C(0.62f, 0.24f, 0.18f), WoodLight);
        FrontGable(root, 0, -1.68f, 1.15f, 2.2f, y + 1.95f, 1.2f, 4, 0.45f, Slate, Boards[1], Gold, rng);
        Box(root, 2.2f, 0.16f, 0.16f, WoodDark, new Vector3(0, y + 1.88f, -2.12f));
        foreach (float x in new[] { -0.98f, -0.78f, 0.78f, 0.98f }) LonghousePost(root, new Vector3(x, y, -2.12f), 1.82f, 0.085f);
        RoundShield(Group(root, new Vector3(0, y + 2.4f, -2.255f)), 0, 0, 0.27f, Red, -0.06f);
        foreach (float s in new[] { -1f, 1f }) Lantern(root, new Vector3(s * 0.88f, y + 1.35f, -2.27f), 1.3f);
        for (int i = 0; i < 2; i++) Box(root, 1.9f + i * 0.2f, 0.27f - i * 0.13f, 0.16f, i == 0 ? StoneLight : Stone, new Vector3(0, 0.135f - i * 0.065f, -2.33f - i * 0.15f));
    }
}
