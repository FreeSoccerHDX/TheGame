using System;
using Godot;

namespace Gnomeworks.World;

// 0.52.1 toolmaker: 1 = a plank hut with a lean-to roof in a yard, 2 = a timber-framed workshop with a forge under its own
// roof and a chimney, 3 = a two-storey stone house with a corner tower and a great forge chimney.
// The nodes "Door" and "WorkWindow" (ToolmakerModels.Refresh lights it) exist at every level.
static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 914.</summary>
    static Func<Look, Node3D> ToolmakerRise => ToolmakerLevels;

    static Node3D ToolmakerLevels(Look k)
    {
        var rng = Start(914);
        var root = new Node3D();
        if (k.Step <= 0) ToolmakerHut(root, rng);
        else if (k.Step == 1) ToolmakerShop(root, rng);
        else ToolmakerHouse(root, rng);
        return root;
    }

    /// <summary>Dark doorway with its frame and the open door leaf; <paramref name="z"/> = front of the wall.</summary>
    static void ToolmakerDoor(Node3D root, float x, float floor, float z, Material frame)
    {
        Box(root, 0.6f, 1.24f, 0.05f, Dark, new Vector3(x, floor + 0.62f, z - 0.012f));
        foreach (float s in new[] { -1f, 1f }) Box(root, 0.09f, 1.28f, 0.13f, frame, new Vector3(x + s * 0.34f, floor + 0.64f, z - 0.02f));
        Box(root, 0.86f, 0.1f, 0.15f, frame, new Vector3(x, floor + 1.29f, z - 0.02f));
        var door = new Node3D { Name = "Door", Position = new Vector3(x + 0.31f, 0, z - 0.09f), RotationDegrees = new Vector3(0, -60, 0) };
        root.AddChild(door);
        Box(door, 0.58f, 1.2f, 0.045f, Wood, new Vector3(-0.3f, floor + 0.62f, 0));
        foreach (float y in new[] { 0.25f, 1.0f }) Box(door, 0.52f, 0.07f, 0.03f, WoodDark, new Vector3(-0.3f, floor + y, -0.03f));
    }

    /// <summary>The window that is lit while the toolmaker works; <paramref name="z"/> = front of the wall.</summary>
    static void ToolmakerPane(Node3D root, float x, float y, float z, float w, float h)
    {
        Box(root, w, h, 0.04f, Dark, new Vector3(x, y, z - 0.045f)).Name = "WorkWindow";
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.055f, h + 0.1f, 0.11f, WoodDark, new Vector3(x + s * (w / 2 + 0.02f), y, z - 0.04f));
            Box(root, w + 0.14f, 0.055f, 0.13f, WoodDark, new Vector3(x, y + s * (h / 2 + 0.02f), z - 0.04f));
        }
        Box(root, 0.03f, h, 0.07f, WoodDark, new Vector3(x, y, z - 0.045f));
        if (h > 0.4f) Box(root, w, 0.03f, 0.06f, WoodDark, new Vector3(x, y, z - 0.045f));
    }

    static void ToolmakerGrindstone(Node3D root, Vector3 foot, float s = 1f)
    {
        var n = Group(root, foot);
        Cyl(n, 0.2f * s, 0.2f * s, 0.09f, StoneLight, new Vector3(0, 0.4f, 0), new Vector3(0, 0, 90), 16);
        Cyl(n, 0.022f, 0.022f, 0.36f, Iron, new Vector3(0, 0.4f, 0), new Vector3(0, 0, 90), 6);
        foreach (float x in new[] { -0.11f, 0.11f })
        foreach (float z in new[] { -1f, 1f }) Beam(n, new Vector3(x, 0f, z * 0.18f), new Vector3(x, 0.42f, z * 0.015f), 0.045f, WoodDark);
    }

    static void ToolmakerBlock(Node3D root, Vector3 foot)
    {
        Cyl(root, 0.18f, 0.2f, 0.4f, WoodLight, foot + new Vector3(0, 0.2f, 0));
        Beam(root, foot + new Vector3(0, 0.41f, 0.02f), foot + new Vector3(0, 0.66f, -0.24f), 0.04f, Wood);
        Box(root, 0.05f, 0.13f, 0.16f, Steel, foot + new Vector3(0, 0.44f, 0.02f));
    }

    static void ToolmakerAnvil(Node3D root, Vector3 foot, float s = 1f)
    {
        Cyl(root, 0.13f * s, 0.15f * s, 0.3f * s, Wood, foot + new Vector3(0, 0.15f * s, 0), null, 9);
        Box(root, 0.12f * s, 0.12f * s, 0.12f * s, Iron, foot + new Vector3(0, 0.35f * s, 0));
        Box(root, 0.36f * s, 0.1f * s, 0.16f * s, Iron, foot + new Vector3(0, 0.45f * s, 0));
    }

    /// <summary>The craft's sign: a crossed hammer and axe on a board.</summary>
    static void ToolmakerSign(Node3D face, float x, float y, float s)
    {
        Box(face, 0.62f * s, 0.62f * s, 0.06f, WoodDark, new Vector3(x, y, -0.07f), new Vector3(0, 0, 45));
        foreach (int i in new[] { -1, 1 })
        {
            var tool = Group(face, new Vector3(x, y, -0.115f - (i + 1) * 0.02f));
            tool.RotationDegrees = new Vector3(0, 0, i * 45);
            Box(tool, 0.07f * s, 0.86f * s, 0.035f, WoodLight, Vector3.Zero);
            if (i < 0) Box(tool, 0.34f * s, 0.17f * s, 0.07f, Steel, new Vector3(0, 0.38f * s, 0));
            else Box(tool, 0.24f * s, 0.26f * s, 0.05f, Steel, new Vector3(0.1f * s, 0.32f * s, 0));
        }
    }

    static void ToolmakerHut(Node3D root, Random rng)
    {
        Box(root, 1.88f, 0.06f, 1.88f, C(0.47f, 0.38f, 0.26f), new Vector3(0, 0.03f, 0));
        const float w = 1.36f, d = 0.95f, cx = -0.14f, zf = -0.12f, cz = zf + d / 2, y = 0.06f, h = 1.5f, rise = 0.32f;
        Box(root, w, h, d, Boards[2], new Vector3(cx, y + h / 2, cz));
        Add(root, new PrismMesh { Size = new Vector3(d, rise, w), LeftToRight = 0f }, Boards[2], new Vector3(cx, y + h + rise / 2, cz), new Vector3(0, 90, 0));
        for (int s = 0; s < 4; s++) BoardWall(Face(root, s, w, d, y, cx, cz), s % 2 == 0 ? w : d, h, Boards, rng, 0.18f);
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { -1f, 1f }) Box(root, 0.1f, h, 0.1f, WoodDark, new Vector3(cx + x * w / 2, y + h / 2, cz + z * d / 2));
        const float slope = rise / d;
        HalfRoof(root, cx, w + 0.3f, zf - 0.2f, y + h - 0.2f * slope + 0.02f, zf + d + 0.12f, y + h + rise + 0.12f * slope + 0.02f, 4, 0.28f, 0.045f, Bark, WoodDark, rng);
        ToolmakerDoor(root, 0.05f, y, zf - 0.02f, WoodDark);
        ToolmakerPane(root, -0.55f, 0.95f, zf - 0.02f, 0.28f, 0.28f);
        ToolmakerGrindstone(root, new Vector3(-0.62f, y, -0.62f));
        ToolmakerBlock(root, new Vector3(0.66f, y, -0.62f));
        Logs(root, new Vector3(0.76f, y, 0.4f), 0, 2, 0.075f, 0.85f, rng);
    }

    static void ToolmakerShop(Node3D root, Random rng)
    {
        Box(root, 1.92f, 0.08f, 1.92f, StoneDark, new Vector3(0, 0.04f, 0));
        for (int x = 0; x < 6; x++)
        for (int z = 0; z < 2; z++) Box(root, 0.29f, 0.04f, 0.3f, Pick(rng, Masonry), new Vector3(-0.78f + x * 0.312f, 0.078f + R(rng, 0, 0.012f), -0.78f + z * 0.33f));
        const float w = 1.76f, d = 1.16f, zf = -0.26f, cz = zf + d / 2, y = 0.08f, h = 1.66f;
        Box(root, w, h, d, Plaster, new Vector3(0, y + h / 2, cz));
        Box(root, w + 0.09f, 0.46f, d + 0.09f, Joint, new Vector3(0, y + 0.23f, cz)); // stone socket
        for (int s = 0; s < 4; s++)
        {
            var f = Face(root, s, w, d, y, 0, cz);
            float len = s % 2 == 0 ? w : d;
            Frame(f, len, h, s == 0 ? 0f : 0.95f, s != 0);
            if (s == 0)
                foreach (float q in new[] { -1f, 1f }) StoneWall(Group(f, new Vector3(q * 0.63f, 0.02f, -0.045f)), 0.42f, 0.42f, Masonry, rng, 0.16f, 1f);
            else StoneWall(Group(f, new Vector3(0, 0.02f, -0.045f)), len, 0.42f, Masonry, rng, 0.2f, 1f);
        }
        Window(Face(root, 3, w, d, y, 0, cz), 0, 1.28f, 0.36f, 0.34f);
        var body = Group(root, new Vector3(0, 0, cz));
        Gable(body, w, d, y + h, 0.88f, 0.12f, 0.15f, 5, 0.28f, 0.05f, RedTiles, Plaster, WoodDark, rng, 0.08f);
        ToolmakerDoor(root, 0f, y, zf - 0.03f, WoodDark);
        ToolmakerPane(root, -0.62f, 1.0f, zf - 0.02f, 0.34f, 0.46f);
        // A gable over the door carries the sign.
        Box(root, 0.86f, 0.72f, cz - zf + 0.12f, Plaster, new Vector3(0, 1.84f, (cz + zf - 0.12f) / 2));
        FrontGable(root, 0, (cz + zf - 0.12f) / 2, cz - zf + 0.12f, 0.86f, 2.18f, 0.36f, 3, 0.26f, RedTiles, Plaster, WoodDark, rng);
        Box(root, 0.96f, 0.1f, 0.14f, WoodDark, new Vector3(0, 1.5f, zf - 0.09f));
        foreach (float s in new[] { -1f, 1f }) Box(root, 0.09f, 0.64f, 0.09f, WoodDark, new Vector3(s * 0.42f, 1.86f, zf - 0.11f));
        ToolmakerSign(Group(root, new Vector3(0, 0, zf - 0.12f)), 0f, 1.88f, 0.7f);
        // The forge beside the door under a roof of its own; its chimney goes up through the main roof.
        foreach (float x in new[] { 0.46f, 0.9f }) Box(root, 0.09f, 1.12f, 0.09f, WoodDark, new Vector3(x, y + 0.56f, -0.86f));
        Box(root, 0.6f, 0.09f, 0.11f, WoodDark, new Vector3(0.68f, y + 1.13f, -0.86f));
        HalfRoof(root, 0.68f, 0.62f, -1.02f, 1.2f, zf - 0.04f, 1.56f, 3, 0.26f, 0.045f, RedTiles, WoodDark, rng);
        Box(root, 0.42f, 0.5f, 0.32f, Bricks[0], new Vector3(0.68f, y + 0.25f, zf - 0.2f));
        Box(root, 0.3f, 0.05f, 0.22f, LampGlass, new Vector3(0.68f, y + 0.51f, zf - 0.2f));
        ToolmakerAnvil(root, new Vector3(0.68f, y + 0.02f, -0.68f), 0.8f);
        Chimney(root, new Vector3(0.6f, 1.7f, cz + 0.22f), 0.3f, 1.25f, Bricks, rng);
        ToolmakerGrindstone(root, new Vector3(-0.66f, y + 0.02f, -0.7f));
    }

    static void ToolmakerHouse(Node3D root, Random rng)
    {
        Box(root, 1.96f, 0.1f, 1.96f, StoneDark, new Vector3(0, 0.05f, 0));
        for (int x = 0; x < 6; x++)
        for (int z = 0; z < 3; z++) Box(root, 0.3f, 0.04f, 0.27f, Pick(rng, Ashlars), new Vector3(-0.8f + x * 0.32f, 0.098f + R(rng, 0, 0.012f), -0.82f + z * 0.29f));
        const float w = 1.8f, d = 1.12f, zf = -0.2f, cz = zf + d / 2, y = 0.1f, h = 1.52f, first = y + h, up = 0.82f;
        StoneBody(root, w, h, d, y, Ashlars, rng, 0, cz, 0.22f);
        const float uw = w + 0.1f, ud = d + 0.16f;
        Box(root, uw, up, ud, Plaster, new Vector3(0, first + up / 2, cz));
        for (int s = 0; s < 4; s++) Frame(Face(root, s, uw, ud, first, 0, cz), s % 2 == 0 ? uw : ud, up, 0.26f, true, 0.1f);
        Window(Face(root, 0, uw, ud, first, 0, cz), -0.44f, 0.5f, 0.42f, 0.34f, null, false);
        Window(Face(root, 3, uw, ud, first, 0, cz), 0, 0.5f, 0.36f, 0.34f, null, false);
        Window(Face(root, 1, uw, ud, first, 0, cz), 0, 0.5f, 0.36f, 0.34f, null, false);
        var body = Group(root, new Vector3(0, 0, cz));
        Gable(body, uw, ud, first + up, 0.95f, 0.1f, 0.12f, 5, 0.28f, 0.05f, Slate, Plaster, WoodDark, rng);
        ToolmakerDoor(root, -0.04f, y, zf - 0.03f, StoneLight);
        ToolmakerPane(root, -0.65f, 0.92f, zf - 0.02f, 0.36f, 0.6f);
        // The corner tower at the front, with the craft's sign and a pointed roof.
        const float t = 0.62f, tx = 0.675f, tz = -0.36f, th = 2.95f;
        StoneBody(root, t, th, t, y, Ashlars, rng, tx, tz, 0.22f);
        Box(root, t + 0.14f, 0.1f, t + 0.14f, StoneLight, new Vector3(tx, y + th + 0.03f, tz));
        Spire(root, new Vector3(tx, y + th + 0.07f, tz), 0.62f, 0.03f, 1.0f, 5, 4, CopperTiles);
        Ball(root, 0.06f, Brass, new Vector3(tx, y + th + 1.09f, tz), null, 7);
        var front = Face(root, 0, t, t, y, tx, tz);
        ToolmakerSign(front, 0, 1.7f, 0.68f);
        foreach (int side in new[] { 0, 1, 3 }) Window(Face(root, side, t, t, y, tx, tz), 0, 2.5f, 0.24f, 0.34f, null, false);
        Chimney(root, new Vector3(-0.6f, first, cz + 0.34f), 0.4f, 2.05f, Bricks, rng);
        Box(root, 0.47f, 0.07f, 0.47f, Iron, new Vector3(-0.6f, 3.2f, cz + 0.34f));
        ToolmakerAnvil(root, new Vector3(-0.3f, y + 0.02f, -0.78f), 0.9f);
        ToolmakerGrindstone(root, new Vector3(-0.74f, y + 0.02f, -0.68f));
    }
}
