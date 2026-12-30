using System;
using Godot;

namespace Gnomeworks.World;

// 0.52.1: the town centre grows with its village: one model for every age of ages.json (0 Siedlung … 9 Gnomentechnik), all on
// the same terrace (drawn for 4×4, front −Z, door in the middle, flag at the right), so the entrance never moves.
static partial class Look48
{
    static readonly StandardMaterial3D[] CopperGreen = { C(0.36f, 0.58f, 0.50f), C(0.31f, 0.52f, 0.45f), C(0.42f, 0.64f, 0.55f) };
    static readonly StandardMaterial3D BrassBright = Metal(0.92f, 0.72f, 0.32f);

    /// <summary>The town centre of an age index.</summary>
    public static Node3D TownCenter(int age) => age switch
    {
        <= 0 => MeetingHall(),
        1 => VillageHall(),
        2 => TownCenter(), // the town hall of 0.48
        3 => IronHall(),
        4 => KeepHall(),
        5 => GuildHall(),
        6 => ClockHall(),
        7 => SteamHall(),
        8 => ElectricHall(),
        _ => GnomeHall(),
    };

    // ---------------------------------------------------------------- shared parts

    const float HallY = 0.45f, HallW = 3.0f;

    /// <summary>The stone terrace with its stair, flower tubs, crates and the clan's flag.</summary>
    static void Terrace(Node3D root, Random rng, StandardMaterial3D[] stones, Material slab, bool flag = true)
    {
        StoneBody(root, 3.84f, 0.38f, 3.84f, 0f, stones, rng, 0, 0, 0.19f);
        Box(root, 3.7f, 0.08f, 3.7f, slab, new Vector3(0, 0.41f, 0));
        for (int i = 0; i < 3; i++) Box(root, 1.3f + i * 0.14f, 0.13f, 0.16f, i % 2 == 0 ? StoneLight : Stone, new Vector3(0, 0.365f - i * 0.13f, -1.93f - i * 0.12f));
        if (flag) Flag(root, new Vector3(1.7f, HallY, -1.7f), 2.9f, 0.75f, 0.46f, Red, Gold);
        foreach (float x in new[] { -1.02f, 1.02f })
        {
            Box(root, 0.28f, 0.17f, 0.24f, Wood, new Vector3(x, HallY + 0.085f, -1.74f));
            Plant(root, new Vector3(x, HallY + 0.15f, -1.74f), 0.13f, x < 0 ? Red : Gold, rng);
        }
    }

    /// <summary>A porch on two columns with a gable that shows the town's golden cog, the door behind it.</summary>
    static void Porch(Node3D root, Random rng, StandardMaterial3D[] tones, Material column, Material gable, StandardMaterial3D door)
    {
        Door(Face(root, 0, HallW, HallW, HallY), 0, 0, 0.78f, 1.05f, door, StoneLight, true);
        foreach (float s in new[] { -1f, 1f })
        {
            Cyl(root, 0.075f, 0.09f, 1.3f, column, new Vector3(s * 0.62f, HallY + 0.65f, -1.8f), null, 10);
            foreach (float cy in new[] { 0.05f, 1.27f }) Box(root, 0.25f, 0.1f, 0.25f, Stone, new Vector3(s * 0.62f, HallY + cy, -1.8f));
            Box(root, 0.11f, 0.11f, 0.5f, WoodDark, new Vector3(s * 0.62f, HallY + 1.37f, -1.62f));
            Lantern(root, new Vector3(s * 0.62f, HallY + 1.02f, -1.94f), 1.1f);
        }
        Gable(Group(root, new Vector3(0, 0, -1.56f), 90), 0.66f, 1.36f, HallY + 1.42f, 0.55f, 0.05f, 0.12f, 4, 0.24f, 0.05f, tones, gable, WoodDark, rng);
        CogSign(Group(root, new Vector3(0, HallY + 1.6f, -1.88f)), 0, 0, 0.14f, null, -0.03f);
    }

    /// <summary>A clock on a wall face.</summary>
    static void Clock(Node3D face, float y, float r)
    {
        Cyl(face, r, r, 0.06f, Cream, new Vector3(0, y, -0.02f), new Vector3(90, 0, 0), 18);
        Ring(face, r * 0.94f, r * 1.18f, Brass, new Vector3(0, y, -0.035f), new Vector3(90, 0, 0), 18);
        for (int i = 0; i < 12; i++)
        {
            float a = Mathf.Tau * i / 12;
            Box(face, r * 0.08f, r * (i % 3 == 0 ? 0.22f : 0.12f), 0.02f, Dark, new Vector3(Mathf.Sin(a) * r * 0.76f, y + Mathf.Cos(a) * r * 0.76f, -0.053f), new Vector3(0, 0, -Mathf.RadToDeg(a)));
        }
        Beam(face, new Vector3(0, y, -0.058f), new Vector3(-r * 0.36f, y + r * 0.3f, -0.058f), r * 0.1f, Dark, 0.012f);
        Beam(face, new Vector3(0, y, -0.07f), new Vector3(r * 0.2f, y + r * 0.66f, -0.07f), r * 0.08f, Dark, 0.012f);
    }

    /// <summary>A bell between four posts under a roof; returns the height of the eave.</summary>
    static float Belfry(Node3D root, float y, float half, float h, Material post)
    {
        foreach (float x in new[] { -half, half })
        foreach (float z in new[] { -half, half }) Box(root, 0.13f, h, 0.13f, post, new Vector3(x, y + h / 2, z));
        Box(root, 0.09f, 0.16f, 0.09f, post, new Vector3(0, y + h - 0.06f, 0));
        Cyl(root, 0.06f, 0.17f, 0.24f, Brass, new Vector3(0, y + h - 0.24f, 0), null, 10);
        Cyl(root, 0.19f, 0.19f, 0.03f, Brass, new Vector3(0, y + h - 0.36f, 0), null, 10);
        Box(root, 2 * half + 0.24f, 0.09f, 2 * half + 0.24f, WoodDark, new Vector3(0, y + h + 0.03f, 0));
        return y + h + 0.07f;
    }

    /// <summary>A dome of stepped rings with ribs.</summary>
    static void Dome(Node3D root, Vector3 foot, float r, float rise, Material skin, Material rib, int sides = 14)
    {
        const int rows = 6;
        for (int i = 0; i < rows; i++)
        {
            float a0 = Mathf.Pi / 2 * i / rows, a1 = Mathf.Pi / 2 * (i + 1) / rows;
            Cyl(root, Mathf.Max(0.02f, r * Mathf.Cos(a1)), r * Mathf.Cos(a0), rise * (Mathf.Sin(a1) - Mathf.Sin(a0)) + 0.006f, skin,
                foot + new Vector3(0, rise * (Mathf.Sin(a0) + Mathf.Sin(a1)) / 2, 0), null, sides);
        }
        for (int k = 0; k < 6; k++)
            for (int i = 0; i < 4; i++)
            {
                float a0 = Mathf.Pi / 2 * i / 4, a1 = Mathf.Pi / 2 * (i + 1) / 4, turn = 60 * k + 30;
                Beam(root, foot + Turn(turn, r * 1.01f * Mathf.Cos(a0)) + new Vector3(0, rise * 1.01f * Mathf.Sin(a0), 0),
                    foot + Turn(turn, r * 1.01f * Mathf.Cos(a1)) + new Vector3(0, rise * 1.01f * Mathf.Sin(a1), 0), 0.05f, rib);
            }
        Cyl(root, r * 1.06f, r * 1.06f, 0.07f, rib, foot, null, sides);
        Ball(root, 0.09f, BrassBright, foot + new Vector3(0, rise + 0.05f, 0), null, 8);
    }

    /// <summary>A coil on a post with a glowing head.</summary>
    static void Coil(Node3D root, Vector3 foot, float h, Material head)
    {
        Cyl(root, 0.07f, 0.12f, h, Iron, foot + new Vector3(0, h / 2, 0), null, 8);
        for (int i = 0; i < 5; i++) Ring(root, 0.07f, 0.19f - i * 0.018f, Copper, foot + new Vector3(0, h * (0.32f + i * 0.13f), 0), null, 14);
        Ball(root, 0.13f, head, foot + new Vector3(0, h + 0.06f, 0), null, 10);
    }

    /// <summary>Two storeys of one body with windows on every side; returns the eave.</summary>
    static float Storeys(Node3D root, Random rng, float h1, float h2, Action<Node3D, float, float> lower, Action<Node3D, float, float> upper, float grow, StandardMaterial3D shutters, float proud = 0.05f)
    {
        float y2 = HallY + h1, w2 = HallW + grow;
        for (int s = 0; s < 4; s++)
        {
            var low = Face(root, s, HallW, HallW, HallY);
            lower(low, HallW, h1);
            foreach (float x in s == 0 ? new[] { -1.08f, 1.08f } : new[] { -0.85f, 0f, 0.85f }) Window(Group(low, new Vector3(0, 0, -0.05f)), x, h1 * 0.6f, 0.34f, 0.5f, shutters);
            var up = Face(root, s, w2, w2, y2);
            upper(up, w2, h2);
            foreach (float x in new[] { -0.95f, 0f, 0.95f })
                if (s != 0 || x != 0) Window(Group(up, new Vector3(0, 0, -proud)), x, h2 * 0.55f, 0.36f, 0.5f, shutters);
        }
        Box(root, w2 + 0.16f, 0.12f, w2 + 0.16f, StoneLight, new Vector3(0, y2, 0));
        return y2 + h2;
    }

    // ---------------------------------------------------------------- the ages

    /// <summary>Siedlung: a log hall under thatch on beaten earth, the clan's totem beside the door.</summary>
    static Node3D MeetingHall()
    {
        var root = new Node3D();
        var rng = Start(720);
        const float w = 2.9f, d = 2.5f, y = 0.2f, h = 1.5f;
        Box(root, 3.84f, 0.1f, 3.84f, Soil, new Vector3(0, 0.05f, 0));
        for (int i = 0; i < 28; i++) // field stones around the place
        {
            float t = i / 28f * 4f, u = (t % 1f - 0.5f) * 3.6f;
            var at = (int)t switch { 0 => new Vector3(u, 0.1f, -1.85f), 1 => new Vector3(1.85f, 0.1f, u), 2 => new Vector3(-u, 0.1f, 1.85f), _ => new Vector3(-1.85f, 0.1f, -u) };
            if ((int)t == 0 && Mathf.Abs(u) < 0.75f) continue;
            Ball(root, R(rng, 0.13f, 0.19f), Pick(rng, Masonry), at, new Vector3(1.2f, 0.85f, 1f), 6);
        }
        Box(root, 3.3f, 0.14f, 2.9f, StoneDark, new Vector3(0, 0.14f, 0.15f));
        var hall = Group(root, new Vector3(0, 0, 0.15f));
        LogWalls(hall, w, d, y, h, 6, 0.32f, rng);
        float ridge = Gable(hall, w, d, y + h, 1.35f, 0.28f, 0.32f, 6, 0.42f, 0.09f, Thatch, Boards[2], WoodDark, rng, 0.34f);
        Door(Group(root, new Vector3(0, y, -1.24f)), 0, 0, 0.8f, 1.2f, C(0.60f, 0.24f, 0.18f), WoodLight);
        foreach (float x in new[] { -0.95f, 0.95f }) Window(Group(root, new Vector3(0, y, -1.24f)), x, 0.86f, 0.34f, 0.36f, C(0.60f, 0.24f, 0.18f));
        foreach (int s in new[] { 1, 3 }) Window(Face(root, s, w + 0.3f, d, y, 0, 0.15f), 0, 0.9f, 0.4f, 0.4f);
        Box(root, 1.1f, 0.1f, 0.4f, StoneLight, new Vector3(0, 0.13f, -1.5f));
        Cupola(root, new Vector3(0, ridge, 0.15f), 0.75f, Thatch); // smoke vent
        // The totem and the clan's flag.
        var totem = new Vector3(-1.45f, 0, -1.45f);
        Cyl(root, 0.15f, 0.17f, 1.7f, Bark[1], totem + new Vector3(0, 0.9f, 0), null, 9);
        for (int i = 0; i < 3; i++)
        {
            Cyl(root, 0.19f, 0.19f, 0.1f, i % 2 == 0 ? Red : Gold, totem + new Vector3(0, 0.5f + i * 0.5f, 0), null, 9);
            foreach (float s in new[] { -1f, 1f }) Ball(root, 0.035f, Cream, totem + new Vector3(s * 0.07f, 0.74f + i * 0.48f, -0.15f), null, 6);
        }
        Beam(root, totem + new Vector3(-0.42f, 1.72f, 0), totem + new Vector3(0.42f, 1.72f, 0), 0.12f, WoodLight);
        Flag(root, new Vector3(1.55f, 0.08f, -1.5f), 2.6f, 0.7f, 0.42f, Red, Gold);
        Logs(root, new Vector3(1.72f, 0.1f, 0.4f), 0, 2, 0.09f, 1.0f, rng);
        Basket(root, new Vector3(-0.8f, 0.1f, -1.6f), 0.15f, Red, rng);
        Barrel(root, new Vector3(0.82f, 0.1f, -1.58f), 0.14f, 0.38f, Water);
        return root;
    }

    /// <summary>Dorf: plaster and timber under a thatched tent roof with an open belfry.</summary>
    static Node3D VillageHall()
    {
        var root = new Node3D();
        var rng = Start(721);
        const float h = 1.5f;
        Terrace(root, rng, Masonry, StoneLight);
        Box(root, HallW, h, HallW, Plaster, new Vector3(0, HallY + h / 2, 0));
        var green = C(0.32f, 0.50f, 0.30f);
        for (int s = 0; s < 4; s++)
        {
            var face = Face(root, s, HallW, HallW, HallY);
            StoneWall(Group(face, new Vector3(0, 0, -0.015f)), HallW - 0.1f, 0.34f, Masonry, rng, 0.17f, 1f);
            Frame(face, HallW, h, 0.42f, true, 0.14f);
            foreach (float x in s == 0 ? new[] { -1.02f, 1.02f } : new[] { -0.62f, 0.62f }) Window(face, x, 0.95f, 0.36f, 0.46f, green);
        }
        float eave = HallY + h - 0.04f;
        Spire(root, new Vector3(0, eave, 0), 2.66f, 0.7f, 1.05f, 5, 4, Thatch);
        Box(root, 1.0f, 0.1f, 1.0f, WoodDark, new Vector3(0, eave + 1.07f, 0));
        float top = Belfry(root, eave + 1.12f, 0.36f, 0.62f, WoodDark);
        Spire(root, new Vector3(0, top, 0), 0.8f, 0.03f, 0.6f, 3, 4, Thatch);
        Ball(root, 0.07f, WoodLight, new Vector3(0, top + 0.63f, 0), null, 7);
        Porch(root, rng, Thatch, WoodLight, Boards[0], WoodDark);
        Barrel(root, new Vector3(-1.5f, HallY, -1.68f), 0.15f, 0.38f);
        return root;
    }

    /// <summary>Eisenzeit: walls of squared stone with iron bands, a shingled slate roof, fire baskets at the stair.</summary>
    static Node3D IronHall()
    {
        var root = new Node3D();
        var rng = Start(722);
        const float h = 1.7f;
        Terrace(root, rng, Masonry, StoneLight);
        StoneBody(root, HallW, h, HallW, HallY, Ashlars, rng, 0, 0, 0.24f);
        for (int s = 0; s < 4; s++)
        {
            var face = Face(root, s, HallW, HallW, HallY);
            Box(face, HallW + 0.1f, 0.09f, 0.1f, Iron, new Vector3(0, h - 0.22f, -0.03f - s % 2 * 0.012f));
            foreach (float x in s == 0 ? new[] { -1.02f, 1.02f } : new[] { -0.7f, 0.7f }) Window(Group(face, new Vector3(0, 0, -0.04f)), x, 0.95f, 0.36f, 0.5f, C(0.28f, 0.34f, 0.44f));
            if (s != 0) Box(face, 0.24f, 1.25f, 0.24f, StoneLight, new Vector3(0, 0.62f, -0.06f));
        }
        float eave = HallY + h - 0.04f;
        Spire(root, new Vector3(0, eave, 0), 2.6f, 0.74f, 1.05f, 6, 4, Slate);
        Box(root, 1.06f, 0.1f, 1.06f, WoodDark, new Vector3(0, eave + 1.07f, 0));
        float top = Belfry(root, eave + 1.12f, 0.38f, 0.74f, Iron);
        Spire(root, new Vector3(0, top, 0), 0.86f, 0.03f, 0.9f, 4, 4, Slate);
        Cyl(root, 0.02f, 0.03f, 0.3f, Iron, new Vector3(0, top + 1.0f, 0), null, 5);
        Ball(root, 0.075f, Brass, new Vector3(0, top + 1.14f, 0));
        Porch(root, rng, Slate, StoneLight, Ashlars[2], WoodDark);
        foreach (float x in new[] { -1f, 1f }) // fire baskets
        {
            var at = new Vector3(x * 1.45f, HallY, -1.7f + (x > 0 ? 0.35f : 0));
            Cyl(root, 0.03f, 0.05f, 0.55f, Iron, at + new Vector3(0, 0.27f, 0), null, 6);
            Cyl(root, 0.15f, 0.08f, 0.16f, Iron, at + new Vector3(0, 0.6f, 0), null, 8);
            Ball(root, 0.11f, LampGlass, at + new Vector3(0, 0.7f, 0), null, 7);
        }
        return root;
    }

    /// <summary>Ritterzeit: a keep with battlements, corner turrets and a high hall roof behind them.</summary>
    static Node3D KeepHall()
    {
        var root = new Node3D();
        var rng = Start(723);
        const float h = 2.5f, top = HallY + h;
        Terrace(root, rng, Ashlars, StoneLight, false); // its flag flies on the keep
        StoneBody(root, HallW, h, HallW, HallY, Ashlars, rng, 0, 0, 0.25f);
        Box(root, HallW + 0.2f, 0.16f, HallW + 0.2f, StoneDark, new Vector3(0, top, 0));
        for (int s = 0; s < 4; s++)
        {
            var face = Face(root, s, HallW, HallW, HallY);
            foreach (float x in s == 0 ? new[] { -1.02f, 1.02f } : new[] { -0.75f, 0.75f }) Slit(Group(face, new Vector3(0, 0, -0.03f)), x, 0.85f, 0.5f);
            foreach (float x in new[] { -0.7f, 0.7f }) Window(Group(face, new Vector3(0, 0, -0.04f)), x, 1.95f, 0.34f, 0.5f);
            if (s != 0) WallBanner(Group(face, new Vector3(0, 0, -0.03f)), 0, 2.25f, 0.44f, 1.15f, Red);
            var rim = Face(root, s, HallW + 0.1f, HallW + 0.1f, top + 0.06f);
            for (int i = 0; i < 4; i++) Box(rim, 0.36f, 0.36f, 0.18f, Ashlars[i], new Vector3(-0.9f + i * 0.6f, 0.18f, 0.08f));
        }
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { -1f, 1f })
        {
            var at = new Vector3(x * 1.5f, HallY, z * 1.5f);
            Cyl(root, 0.36f, 0.36f, h + 0.55f, StoneLight, at + new Vector3(0, (h + 0.55f) / 2, 0), null, 12);
            foreach (float y in new[] { 0.12f, 1.25f, h + 0.1f }) Cyl(root, 0.4f, 0.4f, 0.1f, Stone, at + new Vector3(0, y, 0), null, 12);
            Spire(root, at + new Vector3(0, h + 0.53f, 0), 0.52f, 0.02f, 0.85f, 4, 12, Slate);
            Ball(root, 0.06f, Gold, at + new Vector3(0, h + 1.4f, 0), null, 7);
        }
        // The inner tower with its hall roof.
        StoneBody(root, 1.5f, 0.95f, 1.5f, top + 0.05f, Ashlars, rng, 0, 0, 0.24f);
        for (int s = 0; s < 4; s++) Window(Group(Face(root, s, 1.5f, 1.5f, top), new Vector3(0, 0, -0.04f)), 0, 0.55f, 0.34f, 0.44f);
        Spire(root, new Vector3(0, top + 0.98f, 0), 1.32f, 0.04f, 1.3f, 6, 4, Slate);
        Cyl(root, 0.02f, 0.03f, 0.5f, Iron, new Vector3(0, top + 2.45f, 0), null, 5);
        Box(root, 0.36f, 0.22f, 0.02f, Red, new Vector3(0.19f, top + 2.58f, 0));
        Door(Face(root, 0, HallW, HallW, HallY), 0, 0, 0.9f, 1.15f, WoodDark, StoneLight, true);
        foreach (float x in new[] { -0.75f, 0.75f }) Torch(Group(Face(root, 0, HallW, HallW, HallY), new Vector3(0, 0, -0.03f)), x, 1.1f);
        CogSign(Group(Face(root, 0, HallW, HallW, HallY), new Vector3(0, 0, -0.03f)), 0, 1.68f, 0.2f);
        return root;
    }

    /// <summary>Gildenzeit: a stone ground floor, a jettied timber floor, a steep roof with dormers and a clock tower, the guilds' arms.</summary>
    static Node3D GuildHall()
    {
        var root = new Node3D();
        var rng = Start(724);
        const float h1 = 1.5f, h2 = 1.25f, grow = 0.24f;
        Terrace(root, rng, Ashlars, StoneLight);
        StoneBody(root, HallW, h1, HallW, HallY, Ashlars, rng, 0, 0, 0.25f);
        Box(root, HallW + grow, h2, HallW + grow, Plaster, new Vector3(0, HallY + h1 + h2 / 2, 0));
        float eave = Storeys(root, rng, h1, h2, (_, _, _) => { }, (face, w, h) => Frame(face, w, h, 0.3f, true, 0.13f), grow, C(0.60f, 0.22f, 0.17f)) - 0.04f;
        Spire(root, new Vector3(0, eave, 0), 2.62f, 0.8f, 1.3f, 7, 4, RedTiles);
        for (int s = 1; s < 4; s++) FrontGable(Group(root, Vector3.Zero, s * 90), 0, -1.15f, 0.9f, 0.8f, eave + 0.55f, 0.42f, 3, 0.26f, RedTiles, Plaster, WoodDark, rng);
        for (int s = 1; s < 4; s++) Box(Group(root, Vector3.Zero, s * 90), 0.8f, 0.6f, 0.85f, Plaster, new Vector3(0, eave + 0.3f, -1.12f));
        for (int s = 1; s < 4; s++) Window(Group(Group(root, Vector3.Zero, s * 90), new Vector3(0, eave, -1.56f)), 0, 0.34f, 0.34f, 0.34f);
        ClockTower(root, eave + 1.0f, 1.0f, 1.15f, Plaster, WoodDark, CopperGreen, rng);
        Porch(root, rng, RedTiles, StoneLight, Plaster, WoodDark);
        var arms = new[] { Red, Gold, ClanGreen, C(0.28f, 0.42f, 0.68f) };
        var front = Face(root, 0, HallW + grow, HallW + grow, HallY + h1);
        foreach (int i in new[] { 0, 1, 2, 3 }) RoundShield(front, -1.38f + i * 0.92f, 0.16f, 0.14f, arms[i], -0.1f);
        return root;
    }

    /// <summary>A square tower with a clock on each side and a pointed or domed top.</summary>
    static float ClockTower(Node3D root, float y, float w, float h, Material wall, Material trim, StandardMaterial3D[] tones, Random rng)
    {
        Box(root, w, h, w, wall, new Vector3(0, y + h / 2, 0));
        for (int s = 0; s < 4; s++)
        {
            var face = Face(root, s, w, w, y);
            foreach (float x in new[] { -1f, 1f }) Box(face, 0.12f, h, 0.1f, trim, new Vector3(x * (w / 2 - 0.05f), h / 2, 0.012f + s % 2 * 0.01f));
            Clock(Group(face, new Vector3(0, 0, -0.03f)), h * 0.6f, w * 0.29f);
        }
        Box(root, w + 0.22f, 0.1f, w + 0.22f, trim, new Vector3(0, y + h + 0.03f, 0));
        if (tones == null) return y + h + 0.08f;
        Spire(root, new Vector3(0, y + h + 0.07f, 0), w * 0.86f, 0.03f, 1.1f, 5, 4, tones);
        Cyl(root, 0.02f, 0.03f, 0.3f, Iron, new Vector3(0, y + h + 1.28f, 0), null, 5);
        Ball(root, 0.085f, BrassBright, new Vector3(0, y + h + 1.4f, 0));
        return y + h + 1.2f;
    }

    /// <summary>Mechanikzeit: the guild hall's body under copper, with a great gear clock and a brass dome.</summary>
    static Node3D ClockHall()
    {
        var root = new Node3D();
        var rng = Start(725);
        const float h1 = 1.5f, h2 = 1.3f;
        Terrace(root, rng, Ashlars, StoneLight);
        StoneBody(root, HallW, h1, HallW, HallY, Ashlars, rng, 0, 0, 0.25f);
        Box(root, HallW, h2, HallW, Cream, new Vector3(0, HallY + h1 + h2 / 2, 0));
        float eave = Storeys(root, rng, h1, h2, (_, _, _) => { }, (face, w, h) =>
        {
            foreach (float x in new[] { -1.44f, -0.48f, 0.48f, 1.44f }) Box(face, 0.13f, h, 0.1f, Copper, new Vector3(x, h / 2, -0.012f));
        }, 0f, C(0.25f, 0.42f, 0.50f), 0f) - 0.02f;
        Box(root, HallW + 0.24f, 0.12f, HallW + 0.24f, Brass, new Vector3(0, eave, 0));
        Spire(root, new Vector3(0, eave + 0.05f, 0), 2.4f, 1.02f, 0.85f, 5, 4, CopperTiles);
        Cyl(root, 0.72f, 0.76f, 0.6f, Cream, new Vector3(0, eave + 1.1f, 0), null, 14);
        for (int i = 0; i < 7; i++) Box(root, 0.16f, 0.32f, 0.06f, Glass, new Vector3(0, eave + 1.12f, 0) + Turn(i * 360f / 7, 0.735f), new Vector3(0, 90 - i * 360f / 7, 0));
        Dome(root, new Vector3(0, eave + 1.42f, 0), 0.78f, 0.72f, Copper, Brass);
        Vane(root, new Vector3(0, eave + 2.2f, 0), 0.9f);
        Porch(root, rng, CopperTiles, BrassBright, Cream, C(0.25f, 0.42f, 0.50f));
        // The gear clock over the porch and its train of wheels.
        var front = Face(root, 0, HallW, HallW, HallY + h1);
        CogSign(front, 0, 0.98f, 0.42f, Brass, -0.12f);
        Clock(Group(front, new Vector3(0, 0, -0.16f)), 0.98f, 0.27f);
        foreach (int s in new[] { 1, 2, 3 })
        {
            var side = Face(root, s, HallW, HallW, HallY + h1);
            CogSign(side, -0.48f, 0.08f, 0.26f, Copper, -0.12f);
            CogSign(side, -0.05f, -0.02f, 0.17f, Brass, -0.13f);
        }
        return root;
    }

    /// <summary>Dampfzeit: red brick with stone bands, tall chimneys, a boiler at the side and pipes up the wall.</summary>
    static Node3D SteamHall()
    {
        var root = new Node3D();
        var rng = Start(726);
        const float h1 = 1.5f, h2 = 1.4f;
        Terrace(root, rng, Ashlars, StoneLight);
        BrickBody(root, HallW, h1, HallW, HallY, 0, 0, rng);
        BrickBody(root, HallW, h2, HallW, HallY + h1, 0, 0, rng);
        float eave = Storeys(root, rng, h1, h2, (_, _, _) => { }, (_, _, _) => { }, 0f, null) - 0.02f;
        for (int s = 0; s < 4; s++)
            foreach (float x in new[] { -1f, 1f }) Box(Face(root, s, HallW, HallW, HallY), 0.22f, h1 + h2, 0.12f, StoneLight, new Vector3(x * 1.42f, (h1 + h2) / 2, -0.03f - s % 2 * 0.012f));
        Box(root, HallW + 0.26f, 0.14f, HallW + 0.26f, StoneLight, new Vector3(0, eave, 0));
        Spire(root, new Vector3(0, eave + 0.06f, 0), 2.42f, 0.95f, 0.95f, 5, 4, Slate);
        ClockTower(root, eave + 0.85f, 1.05f, 1.2f, Bricks[0], Iron, CopperGreen, rng);
        foreach (float x in new[] { -1f, 1f })
        {
            Cyl(root, 0.16f, 0.2f, 2.1f, Bricks[1], new Vector3(x * 1.12f, eave + 1.0f, 0.95f), null, 12);
            foreach (float y in new[] { 0.7f, 1.95f }) Cyl(root, 0.23f, 0.23f, 0.1f, Iron, new Vector3(x * 1.12f, eave + y, 0.95f), null, 12);
        }
        // Boiler on the terrace's left and its pipe into the upper floor.
        var boiler = new Vector3(-1.68f, HallY, 0.35f);
        Cyl(root, 0.2f, 0.2f, 1.3f, BoilerGreen, boiler + new Vector3(0, 0.26f, 0), new Vector3(90, 0, 0), 14);
        foreach (float z in new[] { -0.5f, 0f, 0.5f }) Cyl(root, 0.215f, 0.215f, 0.06f, Brass, boiler + new Vector3(0, 0.26f, z), new Vector3(90, 0, 0), 14);
        PipeRun(root, 0.055f, Copper, new[] { boiler + new Vector3(0, 0.4f, 0.3f), boiler + new Vector3(0, 2.1f, 0.3f), boiler + new Vector3(0.25f, 2.1f, 0.3f) });
        Porch(root, rng, Slate, Iron, Bricks[0], WoodDark);
        return root;
    }

    /// <summary>Elektrozeit: brick piers and wide lit windows, a railed flat roof, coils at the corners and a lit clock tower.</summary>
    static Node3D ElectricHall()
    {
        var root = new Node3D();
        var rng = Start(727);
        const float h1 = 1.55f, h2 = 1.55f, top = HallY + h1 + h2;
        Terrace(root, rng, Ashlars, StoneLight);
        BrickBody(root, HallW, h1 + h2, HallW, HallY, 0, 0, rng);
        for (int s = 0; s < 4; s++)
        {
            var face = Group(Face(root, s, HallW, HallW, HallY), new Vector3(0, 0, -0.02f));
            foreach (float x in new[] { -1.4f, -0.47f, 0.47f, 1.4f })
                if (s != 0 || Mathf.Abs(x) > 1f) Box(face, 0.18f, h1 + h2, 0.14f, Brass, new Vector3(x, (h1 + h2) / 2, -0.01f - s % 2 * 0.012f));
            foreach (float x in new[] { -0.93f, 0f, 0.93f })
            {
                if (s != 0 || x != 0) Window(Group(face, new Vector3(0, 0, -0.02f)), x, 0.88f, 0.58f, 0.86f);
                Window(Group(face, new Vector3(0, 0, -0.02f)), x, h1 + 0.82f, 0.58f, 0.86f);
            }
            Box(face, HallW + 0.12f, 0.14f, 0.16f, Iron, new Vector3(0, h1 + 0.03f, -0.02f - s % 2 * 0.012f));
        }
        Box(root, HallW + 0.36f, 0.18f, HallW + 0.36f, StoneLight, new Vector3(0, top + 0.05f, 0));
        foreach (float s in new[] { -1f, 1f }) // roof railing
        {
            for (int i = 0; i <= 6; i++)
            {
                Box(root, 0.05f, 0.34f, 0.05f, Iron, new Vector3(-1.5f + i * 0.5f, top + 0.3f, s * 1.55f));
                if (i is > 0 and < 6) Box(root, 0.05f, 0.34f, 0.05f, Iron, new Vector3(s * 1.55f, top + 0.3f, -1.5f + i * 0.5f));
            }
            Box(root, 3.16f, 0.05f, 0.07f, Brass, new Vector3(0, top + 0.47f, s * 1.55f));
            Box(root, 0.07f, 0.05f, 3.02f, Brass, new Vector3(s * 1.55f, top + 0.46f, 0));
        }
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { -1f, 1f }) Coil(root, new Vector3(x * 1.12f, top + 0.12f, z * 1.12f), 0.85f, LampGlass);
        BrickBody(root, 1.25f, 0.55f, 1.25f, top + 0.12f, 0, 0, rng);
        float y = ClockTower(root, top + 0.65f, 1.05f, 1.15f, Cream, Brass, null, rng);
        Cyl(root, 0.42f, 0.42f, 0.42f, LampGlass, new Vector3(0, y + 0.2f, 0), null, 12); // the light
        for (int i = 0; i < 6; i++) Box(root, 0.06f, 0.44f, 0.06f, Brass, new Vector3(0, y + 0.2f, 0) + Turn(i * 60, 0.43f));
        Dome(root, new Vector3(0, y + 0.43f, 0), 0.52f, 0.42f, Copper, Brass, 12);
        Porch(root, rng, CopperTiles, BrassBright, Cream, C(0.25f, 0.42f, 0.50f));
        return root;
    }

    /// <summary>Gnomentechnik: white walls in brass frames, a glowing glass dome with rings around it, crystal coils and beds of light.</summary>
    static Node3D GnomeHall()
    {
        var root = new Node3D();
        var rng = Start(728);
        const float h1 = 1.6f, h2 = 1.3f;
        Terrace(root, rng, new[] { Cream, C(0.86f, 0.84f, 0.78f), C(0.80f, 0.79f, 0.75f) }, StoneLight);
        Box(root, HallW, h1, HallW, Cream, new Vector3(0, HallY + h1 / 2, 0));
        Cyl(root, 1.42f, 1.5f, h2, Cream, new Vector3(0, HallY + h1 + h2 / 2, 0), null, 16);
        for (int s = 0; s < 4; s++)
        {
            var face = Face(root, s, HallW, HallW, HallY);
            foreach (float x in new[] { -1.42f, 1.42f }) Box(face, 0.2f, h1, 0.14f, BrassBright, new Vector3(x, h1 / 2, -0.012f - s % 2 * 0.012f));
            Box(face, HallW, 0.14f, 0.12f, Teal[0], new Vector3(0, 0.09f, -0.02f - s % 2 * 0.012f));
            foreach (float x in s == 0 ? new[] { -0.98f, 0.98f } : new[] { -0.8f, 0f, 0.8f }) RoundWindow(Group(face, new Vector3(0, 0, -0.02f)), x, 0.88f, 0.26f, BrassBright);
        }
        Box(root, HallW + 0.26f, 0.14f, HallW + 0.26f, BrassBright, new Vector3(0, HallY + h1, 0));
        float y = HallY + h1 + h2;
        for (int i = 0; i < 16; i++)
        {
            if (i % 2 == 0) Box(root, 0.36f, 0.72f, 0.08f, Glass, new Vector3(0, HallY + h1 + 0.68f, 0) + Turn(i * 22.5f + 11.25f, 1.42f), new Vector3(0, 90 - i * 22.5f - 11.25f, 0));
            else Box(root, 0.12f, h2, 0.1f, BrassBright, new Vector3(0, HallY + h1 + h2 / 2, 0) + Turn(i * 22.5f + 11.25f, 1.42f), new Vector3(0, 90 - i * 22.5f - 11.25f, 0));
        }
        Cyl(root, 1.6f, 1.6f, 0.14f, BrassBright, new Vector3(0, y + 0.03f, 0), null, 16);
        Dome(root, new Vector3(0, y + 0.1f, 0), 1.32f, 1.05f, LampGlass, BrassBright, 16);
        // A crystal on top, held by two rings.
        Cyl(root, 0.1f, 0.2f, 0.4f, BrassBright, new Vector3(0, y + 1.3f, 0), null, 10);
        Shard(root, new Vector3(0, y + 1.42f, 0), 0.95f, 0.17f);
        Ring(root, 0.36f, 0.42f, BrassBright, new Vector3(0, y + 1.75f, 0), new Vector3(0, 0, 18), 22);
        foreach (float a in new[] { 0f, 180f }) Beam(root, new Vector3(0, y + 1.46f, 0) + Turn(a, 0.08f), new Vector3(0, y + 1.75f + (a > 0 ? -0.12f : 0.12f), 0) + Turn(a, 0.38f), 0.04f, BrassBright);
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { -1f, 1f }) Coil(root, new Vector3(x * 1.4f, HallY + h1 + 0.05f, z * 1.4f), 0.95f, CrystalBlue);
        Porch(root, rng, Teal, BrassBright, Cream, Teal[1]);
        return root;
    }
}
