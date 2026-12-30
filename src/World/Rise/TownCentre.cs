using System;
using Godot;

namespace Gnomeworks.World;

// 0.52.1: the town centre grows with its village, one body of its own for every age of ages.json (0 Siedlung … 9 Gnomentechnik),
// each wider, higher and grander than the one before. Drawn for 4×4 (real plot 6×6), front −Z. The hall stands around x = TownX;
// the strip along −X belongs to the storage line (Look.Store), so both combine freely. The four corners stay free: the clan's
// banner of a shared world (TownBanners) stands in one of them, whichever way the building is turned.
static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 934.</summary>
    static Func<Look, Node3D> TownCentreRise => TownCentreLevels;

    const float TownX = 0.24f;

    static Node3D TownCentreLevels(Look k)
    {
        var root = new Node3D();
        var rng = Start(934);
        int age = Math.Clamp(k.Step, 0, 9);
        float yard = age switch { 0 => 0.1f, 1 => 0.12f, 2 => 0.3f, 3 => 0.38f, _ => 0.45f };
        if (age < 2) TownEarth(root, rng, age);
        else TownTerrace(root, rng, yard, age < 4 ? Masonry : age < 9 ? Ashlars : new[] { Cream, C(0.86f, 0.84f, 0.78f), C(0.80f, 0.79f, 0.75f) }, age);
        var hall = Group(root, new Vector3(TownX, 0, 0.12f));
        switch (age)
        {
            case 0: TownLogHall(hall, rng, yard); break;
            case 1: TownVillageHall(hall, rng, yard); break;
            case 2: TownRedHall(hall, rng, yard); break;
            case 3: TownIronHall(hall, rng, yard, k.Store == 0); break;
            case 4: TownCastle(hall, rng, yard); break;
            case 5: TownGuild(hall, rng, yard); break;
            case 6: TownClockwork(hall, rng, yard); break;
            case 7: TownSteam(hall, rng, yard); break;
            case 8: TownElectric(hall, rng, yard); break;
            default: TownGnome(hall, rng, yard); break;
        }
        TownStore(root, rng, age, Math.Clamp(k.Store, 0, 4), yard);
        return root;
    }

    // ---------------------------------------------------------------- ground

    /// <summary>Beaten earth with field stones around it (the first two ages).</summary>
    static void TownEarth(Node3D root, Random rng, int age)
    {
        Box(root, 3.84f, 0.1f, 3.84f, Soil, new Vector3(0, 0.05f, 0));
        if (age == 1) Box(root, 1.0f, 0.03f, 0.9f, Stone, new Vector3(TownX, 0.11f, -1.5f)); // the first paving
        for (int i = 0; i < 24; i++)
        {
            float t = i / 24f * 4f, u = (t % 1f - 0.5f) * 3.6f;
            if ((int)t == 0 && Mathf.Abs(u - TownX) < 0.8f) continue;
            var at = (int)t switch { 0 => new Vector3(u, 0.1f, -1.84f), 1 => new Vector3(1.84f, 0.1f, u), 2 => new Vector3(-u, 0.1f, 1.84f), _ => new Vector3(-1.84f, 0.1f, -u) };
            Ball(root, R(rng, 0.09f, 0.14f), Pick(rng, Masonry), at, new Vector3(1.2f, 0.85f, 1f), 6);
        }
    }

    /// <summary>The stone terrace over the whole plot with a wide stair in front of the hall.</summary>
    static void TownTerrace(Node3D root, Random rng, float y, StandardMaterial3D[] stones, int age)
    {
        const float front = -1.62f, back = 1.92f;
        StoneBody(root, 3.84f, y - 0.07f, back - front, 0f, stones, rng, 0, (front + back) / 2, 0.19f, false);
        Box(root, 3.9f, 0.08f, back - front + 0.06f, StoneLight, new Vector3(0, y - 0.04f, (front + back) / 2));
        int n = Mathf.RoundToInt(y / 0.12f);
        for (int i = 1; i < n; i++)
        {
            float h = y - i * y / n;
            Box(root, 1.35f + age * 0.06f, h, 0.13f, i % 2 == 0 ? StoneLight : Stone, new Vector3(TownX, h / 2, front - 0.03f - (i - 0.5f) * 0.13f));
        }
    }

    // ---------------------------------------------------------------- parts

    /// <summary>A window of few parts for the big halls: dark frame, lit pane, bars and sill.</summary>
    static void TownPane(Node3D face, float x, float y, float w, float h, Material frame)
    {
        Box(face, w + 0.12f, h + 0.12f, 0.08f, frame, new Vector3(x, y, -0.015f));
        Box(face, w, h, 0.04f, Glass, new Vector3(x, y, -0.05f));
        Box(face, 0.035f, h - 0.02f, 0.03f, frame, new Vector3(x, y, -0.07f));
        Box(face, w - 0.02f, 0.035f, 0.022f, frame, new Vector3(x, y + h * 0.12f, -0.07f));
    }

    /// <summary>One storey's windows: <paramref name="front"/> at the front, <paramref name="side"/> on the other sides; the door's place stays free.</summary>
    static void TownPanes(Node3D hall, float w, float d, float y, int front, int side, float pw, float ph, Material frame, float doorFree = 0f, float cx = 0f, float cz = 0f)
    {
        for (int s = 0; s < 4; s++)
        {
            var face = Face(hall, s, w, d, y, cx, cz);
            int n = s == 0 || s == 2 ? front : side;
            float len = s % 2 == 0 ? w : d;
            for (int i = 0; i < n; i++)
            {
                float x = ((i + 0.5f) / n - 0.5f) * len * 0.96f;
                if (s != 0 || Mathf.Abs(x) >= doorFree) TownPane(face, x, 0, pw, ph, frame);
            }
        }
    }

    /// <summary>A brick body: single bricks of other tones and light corner stones on a plain core.</summary>
    static void TownBricks(Node3D hall, float w, float h, float d, float y, Random rng, Material corner, float cx = 0f, float cz = 0f, int marks = 12)
    {
        Box(hall, w, h, d, Bricks[0], new Vector3(cx, y + h / 2, cz));
        for (int s = 0; s < 4; s++)
        {
            var face = Face(hall, s, w, d, y, cx, cz);
            float len = s % 2 == 0 ? w : d;
            _detail = true;
            for (int i = 0; i < marks; i++)
                Box(face, 0.24f, 0.09f, 0.03f, Bricks[1 + i % 3], new Vector3(R(rng, -len / 2 + 0.3f, len / 2 - 0.3f), 0.13f + (h - 0.24f) * (i + 0.5f) / marks, -0.003f - i % 3 * 0.003f));
            _detail = false;
            foreach (float x in new[] { -1f, 1f }) Box(face, 0.2f, h, 0.1f, corner, new Vector3(x * (len / 2 - 0.08f), h / 2, -0.01f - s % 2 * 0.014f));
        }
    }

    /// <summary>The door under a porch on two columns; the gable shows the town's golden cog. <paramref name="balcony"/>: a railed balcony instead of the gable.</summary>
    static void TownPorch(Node3D hall, Random rng, float z, float y, float w, float h, StandardMaterial3D[] tones, Material column, Material gable, StandardMaterial3D leaf, bool balcony = false)
    {
        Door(Group(hall, new Vector3(0, y, z)), 0, 0, w, h, leaf, StoneLight, true);
        float half = w / 2 + 0.24f, cz = z - 0.32f, top = h + 0.32f;
        foreach (float s in new[] { -1f, 1f })
        {
            Cyl(hall, 0.075f, 0.095f, top, column, new Vector3(s * half, y + top / 2, cz), null, 10);
            foreach (float cy in new[] { 0.05f, top - 0.04f }) Box(hall, 0.25f, 0.1f, 0.25f, Stone, new Vector3(s * half, y + cy, cz));
            Box(hall, 0.11f, 0.11f, 0.4f, WoodDark, new Vector3(s * half, y + top + 0.06f, z - 0.2f));
            Lantern(hall, new Vector3(s * half, y + h * 0.8f, cz - 0.14f), 1.1f);
        }
        if (balcony)
        {
            Box(hall, 2 * half + 0.4f, 0.12f, 0.6f, StoneLight, new Vector3(0, y + top + 0.17f, z - 0.24f));
            for (int i = 0; i < 7; i++) Box(hall, 0.06f, 0.3f, 0.06f, WoodDark, new Vector3((i / 6f - 0.5f) * (2 * half + 0.3f), y + top + 0.37f, z - 0.5f));
            Box(hall, 2 * half + 0.38f, 0.06f, 0.09f, WoodLight, new Vector3(0, y + top + 0.55f, z - 0.5f));
            foreach (float s in new[] { -1f, 1f }) Box(hall, 0.06f, 0.06f, 0.5f, WoodLight, new Vector3(s * (half + 0.15f), y + top + 0.54f, z - 0.25f));
            CogSign(Group(hall, new Vector3(0, y + top + 0.17f, z - 0.55f)), 0, 0, 0.17f, null, -0.02f);
            return;
        }
        Gable(Group(hall, new Vector3(0, 0, z - 0.16f), 90), 0.5f, 2 * half + 0.1f, y + top + 0.1f, 0.5f, 0.05f, 0.1f, 3, 0.26f, 0.05f, tones, gable, WoodDark, rng);
        CogSign(Group(hall, new Vector3(0, y + top + 0.27f, z - 0.42f)), 0, 0, 0.14f, null, -0.03f);
    }

    /// <summary>A square clock tower: walls, corner strips, a clock on every side; returns the height of its cornice.</summary>
    static float TownClockTower(Node3D hall, Vector3 foot, float w, float h, float clockY, Material wall, Material trim)
    {
        Box(hall, w, h, w, wall, foot + new Vector3(0, h / 2, 0));
        for (int s = 0; s < 4; s++)
        {
            var face = Face(hall, s, w, w, foot.Y, foot.X, foot.Z);
            foreach (float x in new[] { -1f, 1f }) Box(face, 0.13f, h, 0.1f, trim, new Vector3(x * (w / 2 - 0.05f), h / 2, 0.012f - s % 2 * 0.012f));
            Clock(Group(face, new Vector3(0, 0, -0.03f)), clockY, w * 0.32f);
        }
        Box(hall, w + 0.24f, 0.12f, w + 0.24f, trim, foot + new Vector3(0, h + 0.04f, 0));
        return foot.Y + h + 0.1f;
    }

    static void TownFinial(Node3D hall, Vector3 at, float h, float r)
    {
        Cyl(hall, 0.02f, 0.035f, h, Iron, at + new Vector3(0, h / 2 - 0.05f, 0), null, 5);
        Ball(hall, r, BrassBright, at + new Vector3(0, h - 0.02f, 0));
    }

    // ---------------------------------------------------------------- the ages

    /// <summary>Siedlung: a small log hall under thatch, the clan's totem and flag beside it.</summary>
    static void TownLogHall(Node3D hall, Random rng, float g)
    {
        const float w = 2.0f, d = 1.7f, h = 1.0f;
        float y = g + 0.08f;
        Box(hall, w + 0.35f, 0.1f, d + 0.35f, StoneDark, new Vector3(0, g + 0.03f, 0.1f));
        var body = Group(hall, new Vector3(0, 0, 0.1f));
        LogWalls(body, w, d, y, h, 5, 0.18f, rng);
        float ridge = Gable(body, w, d, y + h, 0.95f, 0.2f, 0.24f, 5, 0.42f, 0.09f, Thatch, Boards[2], WoodDark, rng, 0.26f);
        Cupola(body, new Vector3(0, ridge, 0), 0.55f, Thatch); // smoke vent
        float front = 0.1f - d / 2 - 0.1f;
        Door(Group(hall, new Vector3(0, y, front)), 0, 0, 0.62f, 0.85f, C(0.60f, 0.24f, 0.18f), WoodLight);
        foreach (float x in new[] { -0.68f, 0.68f }) Window(Group(hall, new Vector3(0, y, front)), x, 0.56f, 0.28f, 0.28f);
        Box(hall, 0.9f, 0.09f, 0.35f, StoneLight, new Vector3(0, g + 0.02f, front - 0.2f));
        var totem = new Vector3(1.32f, 0, -1.2f);
        Cyl(hall, 0.13f, 0.15f, 1.45f, Bark[1], totem + new Vector3(0, 0.73f, 0), null, 9);
        for (int i = 0; i < 3; i++) Cyl(hall, 0.17f, 0.17f, 0.1f, i % 2 == 0 ? Red : Gold, totem + new Vector3(0, 0.45f + i * 0.4f, 0), null, 9);
        Beam(hall, totem + new Vector3(-0.34f, 1.42f, 0), totem + new Vector3(0.34f, 1.42f, 0), 0.11f, WoodLight);
        Flag(hall, new Vector3(-1.05f, g - 0.02f, -1.35f), 1.9f, 0.6f, 0.36f, Red, Gold);
        Logs(hall, new Vector3(1.45f, g, 0.4f), 0, 3, 0.08f, 0.9f, rng);
    }

    /// <summary>Dorf: a half-timbered hall under a high thatched roof, a cross gable over the door, an open belfry on the ridge.</summary>
    static void TownVillageHall(Node3D hall, Random rng, float g)
    {
        const float w = 2.6f, d = 2.1f, h = 1.5f;
        float y = g + 0.22f;
        StoneBody(hall, w + 0.24f, 0.26f, d + 0.24f, g - 0.04f, Masonry, rng, 0, 0.1f, 0.26f, false);
        var body = Group(hall, new Vector3(0, 0, 0.1f));
        Box(body, w, h, d, Plaster, new Vector3(0, y + h / 2, 0));
        var green = C(0.32f, 0.50f, 0.30f);
        for (int s = 0; s < 4; s++)
        {
            var face = Face(body, s, w, d, y);
            float len = s % 2 == 0 ? w : d;
            Frame(face, len, h, 0.4f, true, 0.14f);
            foreach (float x in s == 0 ? new[] { -0.86f, 0.86f } : new[] { -0.5f, 0.5f }) Window(face, x, 0.82f, 0.32f, 0.4f, green);
        }
        float ridge = Gable(body, w, d, y + h, 1.2f, 0.18f, 0.24f, 6, 0.42f, 0.09f, Thatch, Plaster, WoodDark, rng);
        FrontGable(body, 0, -d / 2 - 0.12f, 1.1f, 1.15f, y + h + 0.62f, 0.5f, 3, 0.34f, Thatch, Plaster, WoodDark, rng);
        Box(body, 1.0f, 0.74f, 0.8f, Plaster, new Vector3(0, y + h + 0.26f, -d / 2 + 0.3f));
        Window(Group(body, new Vector3(0, y + h + 0.42f, -d / 2 - 0.1f)), 0, 0, 0.36f, 0.3f);
        Door(Group(body, new Vector3(0, y, -d / 2)), 0, 0, 0.7f, 0.98f, WoodDark, WoodLight, true);
        for (int i = 0; i < 2; i++) Box(body, 1.1f, 0.2f - i * 0.1f, 0.16f, i == 0 ? StoneLight : Stone, new Vector3(0, g + 0.1f - i * 0.05f, -d / 2 - 0.19f - i * 0.15f));
        Box(body, 0.84f, 0.3f, 0.84f, WoodDark, new Vector3(0, ridge - 0.02f, 0));
        float top = Belfry(body, ridge + 0.12f, 0.3f, 0.5f, WoodDark);
        Spire(body, new Vector3(0, top, 0), 0.7f, 0.03f, 0.55f, 3, 4, Thatch);
        Ball(body, 0.07f, WoodLight, new Vector3(0, top + 0.58f, 0), null, 7);
        Flag(hall, new Vector3(1.2f, g - 0.02f, -1.5f), 2.5f, 0.55f, 0.42f, Red, Gold);
    }

    /// <summary>Town age: a stone ground floor, a jettied timber storey with a balcony, a red hipped roof and a belfry in the middle.</summary>
    static void TownRedHall(Node3D hall, Random rng, float y)
    {
        const float w = 2.75f, d = 2.3f, h1 = 1.2f, h2 = 0.95f, z = 0.12f;
        StoneBody(hall, w - 0.16f, h1, d - 0.16f, y, Masonry, rng, 0, z, 0.25f);
        TownPanes(hall, w - 0.16f, d - 0.16f, y + 0.72f, 3, 2, 0.34f, 0.46f, WoodDark, 0.5f, 0, z);
        Box(hall, w, h2, d, Plaster, new Vector3(0, y + h1 + h2 / 2, z));
        for (int s = 0; s < 4; s++)
        {
            var face = Face(hall, s, w, d, y + h1, 0, z);
            Frame(face, s % 2 == 0 ? w : d, h2, 0.26f, true, 0.14f);
            foreach (float x in s % 2 == 0 ? new[] { -0.72f, 0f, 0.72f } : new[] { -0.45f, 0.45f }) Window(face, x, 0.62f, 0.32f, 0.42f, C(0.60f, 0.22f, 0.17f));
        }
        float eave = y + h1 + h2 - 0.04f;
        var roof = Group(hall, new Vector3(0, eave, z));
        roof.Scale = new Vector3(1f, 1f, 0.86f);
        Spire(roof, Vector3.Zero, 2.22f, 0.66f, 0.95f, 5, 4, RedTiles);
        foreach (float x in new[] { -0.72f, 0.72f })
        {
            Box(hall, 0.46f, 0.46f, 0.6f, Plaster, new Vector3(x, eave + 0.26f, -0.62f));
            FrontGable(hall, x, -1.0f, 0.7f, 0.56f, eave + 0.44f, 0.28f, 2, 0.26f, RedTiles, Plaster, WoodDark, rng);
            TownPane(Group(hall, new Vector3(x, eave + 0.28f, -0.93f)), 0, 0, 0.22f, 0.24f, WoodDark);
        }
        Box(hall, 0.98f, 0.12f, 0.98f, WoodDark, new Vector3(0, eave + 0.98f, z));
        var bell = Group(hall, new Vector3(0, 0, z));
        float top = Belfry(bell, eave + 1.03f, 0.35f, 0.5f, WoodDark);
        Spire(bell, new Vector3(0, top, 0), 0.8f, 0.03f, 0.62f, 4, 4, RedTiles);
        TownFinial(bell, new Vector3(0, top + 0.62f, 0), 0.22f, 0.08f);
        TownPorch(hall, rng, z - d / 2 + 0.08f, y, 0.72f, 0.92f, RedTiles, StoneLight, Plaster, WoodDark, true);
    }

    /// <summary>Eisenzeit: a long hall of squared stone, its steep slate gable to the front, beside a square tower bound in iron.</summary>
    static void TownIronHall(Node3D hall, Random rng, float y, bool alone)
    {
        const float w = 1.95f, d = 2.6f, h = 1.85f, cx = -0.4f, z = 0.16f;
        var body = Group(hall, new Vector3(cx, 0, z));
        StoneBody(body, w, h, d, y, Ashlars, rng, 0, 0, 0.3f);
        for (int s = 0; s < 4; s++)
        {
            var face = Face(body, s, w, d, y);
            Box(face, (s % 2 == 0 ? w : d) + 0.1f, 0.12f, 0.12f, Iron, new Vector3(0, h - 0.2f, -0.03f - s % 2 * 0.012f));
        }
        foreach (float x in new[] { -0.68f, 0.68f }) TownPane(Group(body, new Vector3(x, y + 0.85f, -d / 2 - 0.02f)), 0, 0, 0.26f, 0.6f, Iron);
        foreach (int s in new[] { 1, 3 })
            foreach (float x in new[] { -0.8f, 0f, 0.8f }) TownPane(Group(Face(body, s, w, d, y), new Vector3(0, 0, -0.02f)), x, 0.95f, 0.32f, 0.7f, Iron);
        // The high roof, its gable to the front.
        float ridge = Gable(Group(body, Vector3.Zero, 90), d, w, y + h, 1.75f, 0.14f, 0.18f, 7, 0.4f, 0.06f, Slate, Ashlars[2], Iron, rng, 0.2f);
        RoundWindow(Group(body, new Vector3(0, y + h + 0.62f, -d / 2 - 0.01f)), 0, 0, 0.26f, Iron);
        Box(body, 0.08f, 0.5f, 0.08f, Iron, new Vector3(0, ridge + 0.2f, -d / 2 - 0.06f));
        Ball(body, 0.1f, Brass, new Vector3(0, ridge + 0.5f, -d / 2 - 0.06f));
        // The tower: battered foot, iron bands, a platform on brackets, a pointed roof.
        const float tx = 1.0f, tz = -0.55f, tw = 0.92f, th = 3.85f;
        Box(hall, tw + 0.2f, 0.5f, tw + 0.2f, StoneDark, new Vector3(tx, y + 0.25f, tz));
        StoneBody(hall, tw, th, tw, y, Ashlars, rng, tx, tz, 0.32f);
        foreach (float b in new[] { 1.1f, 2.2f }) Box(hall, tw + 0.1f, 0.12f, tw + 0.1f, Iron, new Vector3(tx, y + b, tz));
        for (int s = 0; s < 4; s++) foreach (float b in new[] { 1.65f, 2.75f }) Slit(Group(Face(hall, s, tw, tw, y, tx, tz), new Vector3(0, 0, -0.03f)), 0, b, 0.5f);
        Box(hall, tw + 0.34f, 0.16f, tw + 0.34f, Iron, new Vector3(tx, y + th, tz));
        for (int s = 0; s < 4; s++) Merlons(Face(hall, s, tw + 0.3f, tw + 0.3f, y + th + 0.08f, tx, tz), tw + 0.2f, 3, 0.26f, 0.12f, 0.07f);
        Spire(hall, new Vector3(tx, y + th + 0.06f, tz), 0.66f, 0.03f, 1.15f, 5, 4, Slate);
        TownFinial(hall, new Vector3(tx, y + th + 1.2f, tz), 0.3f, 0.08f);
        // A forge-black wing behind the tower.
        Box(hall, 0.85f, 1.2f, 1.45f, Ashlars[2], new Vector3(0.98f, y + 0.6f, 0.7f));
        Shakes(Group(hall, new Vector3(0, 0, 0.72f), -90), new Vector3(0, y + 1.1f, -1.5f), new Vector3(0, y + 1.65f, -0.5f), 1.54f, 3, 0.36f, 0.05f, Slate, rng);
        foreach (float a in new[] { 0.4f, 1.0f }) TownPane(Face(hall, 1, 0.85f, 0, y, 0.98f, 0), a, 0.65f, 0.26f, 0.44f, Iron);
        var gate = Group(hall, new Vector3(cx, 0, 0));
        TownPorch(gate, rng, z - d / 2, y, 0.72f, 0.95f, Slate, Iron, Ashlars[2], WoodDark);
        foreach (float x in new[] { -0.82f, 1.95f }) // fire baskets
        {
            if (x < 0 && !alone) continue; // the storage stands there
            var at = new Vector3(cx + x - (x > 0 ? 0.62f : 0f), y, -1.5f);
            Cyl(hall, 0.03f, 0.05f, 0.55f, Iron, at + new Vector3(0, 0.27f, 0), null, 6);
            Cyl(hall, 0.15f, 0.08f, 0.16f, Iron, at + new Vector3(0, 0.6f, 0), null, 8);
            Ball(hall, 0.11f, LampGlass, at + new Vector3(0, 0.7f, 0), null, 7);
        }
    }

    /// <summary>Ritterzeit: a castle, four round towers around a battlemented ward, a gatehouse, the great keep high above.</summary>
    static void TownCastle(Node3D hall, Random rng, float y)
    {
        const float w = 2.35f, h = 2.0f, z = 0.14f, t = 1.13f;
        float top = y + h;
        StoneBody(hall, w, h, w, y, Ashlars, rng, 0, z, 0.33f, false);
        Box(hall, w + 0.16f, 0.14f, w + 0.16f, StoneDark, new Vector3(0, top, z));
        for (int s = 0; s < 4; s++)
        {
            Merlons(Face(hall, s, w + 0.14f, w + 0.14f, top + 0.06f, 0, z), w * 0.72f, 4, 0.3f, 0.18f, 0.09f);
            if (s == 0) continue;
            var face = Group(Face(hall, s, w, w, y, 0, z), new Vector3(0, 0, -0.03f));
            WallBanner(face, 0, 1.75f, 0.46f, 0.95f, Red);
            foreach (float x in new[] { -0.52f, 0.52f }) Slit(face, x, 1.0f, 0.5f);
        }
        foreach (float x in new[] { -1f, 1f })
        foreach (float q in new[] { -1f, 1f })
        {
            var at = new Vector3(x * t, y, z + q * t);
            float th = q > 0 ? 3.1f : 2.7f; // the back pair rises higher
            Cyl(hall, 0.33f, 0.37f, th, StoneLight, at + new Vector3(0, th / 2, 0), null, 12);
            foreach (float b in new[] { 0.12f, 1.3f }) Cyl(hall, 0.4f, 0.4f, 0.1f, Stone, at + new Vector3(0, b, 0), null, 12);
            Cyl(hall, 0.43f, 0.33f, 0.3f, Stone, at + new Vector3(0, th, 0), null, 12);
            Spire(hall, at + new Vector3(0, th + 0.14f, 0), 0.52f, 0.02f, 0.95f, 4, 12, Slate);
            Ball(hall, 0.065f, Gold, at + new Vector3(0, th + 1.12f, 0), null, 7);
            for (int i = 0; i < 2; i++) Box(hall, 0.1f, 0.34f, 0.08f, Dark, at + new Vector3(x * 0.1f, 1.0f + i * 1.1f, q * 0.33f));
        }
        // The keep with corner turrets on brackets.
        const float kw = 1.4f, kh = 2.15f, kz = z + 0.22f;
        float up = top + kh;
        StoneBody(hall, kw, kh, kw, top + 0.05f, Ashlars, rng, 0, kz, 0.33f);
        TownPanes(hall, kw + 0.04f, kw + 0.04f, top + 0.75f, 2, 2, 0.26f, 0.46f, StoneDark, 0, 0, kz);
        TownPanes(hall, kw + 0.04f, kw + 0.04f, top + 1.55f, 2, 2, 0.26f, 0.46f, StoneDark, 0, 0, kz);
        Box(hall, kw + 0.26f, 0.16f, kw + 0.26f, StoneDark, new Vector3(0, up + 0.06f, kz));
        for (int s = 0; s < 4; s++) Merlons(Face(hall, s, kw + 0.24f, kw + 0.24f, up + 0.13f, 0, kz), kw + 0.14f, 4, 0.26f, 0.15f, 0.08f);
        Spire(hall, new Vector3(0, up + 0.12f, kz), 0.98f, 0.04f, 1.25f, 6, 4, Slate);
        Flag(hall, new Vector3(0, up + 1.2f, kz), 0.9f, 0.62f, 0.36f, Red, Gold);
        // The gatehouse.
        const float gz = z - w / 2 - 0.12f;
        StoneBody(hall, 1.12f, 1.75f, 0.34f, y, Ashlars, rng, 0, gz, 0.33f, false);
        Merlons(Group(hall, new Vector3(0, y + 1.75f, gz - 0.17f)), 1.1f, 4, 0.22f, 0.16f, 0.09f);
        Door(Group(hall, new Vector3(0, y, gz - 0.19f)), 0, 0, 0.74f, 0.98f, WoodDark, StoneDark, true);
        CogSign(Group(hall, new Vector3(0, y, gz - 0.19f)), 0, 1.48f, 0.17f);
        foreach (float x in new[] { -0.72f, 0.72f }) Torch(Group(Face(hall, 0, w, w, y, 0, z), new Vector3(0, 0, -0.03f)), x, 1.05f);
    }

    /// <summary>Gildenzeit: two tall guild houses side by side, their stepped timber gables to the front, the clock tower rising between them.</summary>
    static void TownGuild(Node3D hall, Random rng, float y)
    {
        const float w = 2.7f, d = 2.45f, h1 = 1.35f, h2 = 1.0f, h3 = 0.95f, z = 0.18f;
        var red = C(0.60f, 0.22f, 0.17f);
        StoneBody(hall, w, h1, d, y, Ashlars, rng, 0, z, 0.27f);
        TownPanes(hall, w, d, y + 0.78f, 3, 2, 0.4f, 0.56f, WoodDark, 0.5f, 0, z);
        float at = y + h1, w2 = w, d2 = d;
        foreach (float h in new[] { h2, h3 })
        {
            w2 += 0.12f; d2 += 0.12f;
            Box(hall, w2, h, d2, Plaster, new Vector3(0, at + h / 2, z));
            for (int s = 0; s < 4; s++)
            {
                var face = Face(hall, s, w2, d2, at, 0, z);
                Frame(face, s % 2 == 0 ? w2 : d2, h, 0.22f, true, 0.13f);
                if (s % 2 == 0) Box(face, 0.14f, h, 0.13f, WoodDark, new Vector3(0, h / 2, 0.006f));
                foreach (float x in s % 2 == 0 ? new[] { -0.9f, -0.45f, 0.45f, 0.9f } : new[] { -0.7f, 0f, 0.7f }) TownPane(face, x, h * 0.58f, 0.27f, 0.42f, h == h2 ? red : WoodDark);
            }
            at += h;
        }
        foreach (float s in new[] { -1f, 1f }) // the twin roofs
        {
            Gable(Group(hall, new Vector3(s * w2 / 4, 0, z), 90), d2, w2 / 2 - 0.16f, at, 1.35f, 0.14f, 0.1f, 6, 0.46f, 0.06f, RedTiles, Plaster, WoodDark, rng);
            TownPane(Group(hall, new Vector3(s * w2 / 4, at + 0.45f, z - d2 / 2 - 0.02f)), 0, 0, 0.26f, 0.34f, red);
        }
        Box(hall, 0.16f, 0.1f, d2 + 0.1f, WoodDark, new Vector3(0, at + 0.02f, z));
        float top = TownClockTower(hall, new Vector3(0, at - 0.1f, z - 0.35f), 1.0f, 1.85f, 1.38f, Plaster, WoodDark);
        Spire(hall, new Vector3(0, top, z - 0.35f), 0.86f, 0.03f, 1.35f, 6, 4, CopperGreen);
        TownFinial(hall, new Vector3(0, top + 1.33f, z - 0.35f), 0.35f, 0.09f);
        TownPorch(hall, rng, z - d / 2, y, 0.76f, 0.95f, RedTiles, StoneLight, Plaster, WoodDark, true);
        var arms = new[] { Red, Gold, ClanGreen, Blue };
        var front = Face(hall, 0, w, d2 - 0.12f, y + h1 + h2, 0, z);
        for (int i = 0; i < 4; i++) RoundShield(front, new[] { -1.12f, -0.67f, 0.67f, 1.12f }[i], 0.06f, 0.14f, arms[i], -0.12f);
    }

    /// <summary>Mechanikzeit: a cream palace in copper frames under a mighty dome, small domes on its corners, a gear clock over the door.</summary>
    static void TownClockwork(Node3D hall, Random rng, float y)
    {
        const float w = 2.75f, d = 2.5f, h = 3.1f, z = 0.18f;
        var blue = C(0.25f, 0.42f, 0.50f);
        StoneBody(hall, w + 0.06f, 0.4f, d + 0.06f, y, Ashlars, rng, 0, z, 0.2f, false);
        Box(hall, w, h, d, Cream, new Vector3(0, y + h / 2, z));
        for (int s = 0; s < 4; s++)
        {
            var face = Face(hall, s, w, d, y, 0, z);
            float len = s % 2 == 0 ? w : d;
            foreach (float x in new[] { -0.5f, -0.17f, 0.17f, 0.5f })
                Box(face, 0.15f, h - 0.4f, 0.12f, Copper, new Vector3(x * (len - 0.1f), 0.4f + (h - 0.4f) / 2, -0.012f - s % 2 * 0.012f));
            Box(face, len + 0.1f, 0.1f, 0.14f, Brass, new Vector3(0, 1.5f, -0.02f - s % 2 * 0.012f));
        }
        TownPanes(hall, w, d, y + 0.92f, 3, 3, 0.42f, 0.66f, blue, 0.5f, 0, z);
        TownPanes(hall, w, d, y + 2.1f, 3, 3, 0.42f, 0.74f, blue, 0.5f, 0, z);
        float top = y + h;
        Box(hall, w + 0.26f, 0.16f, d + 0.26f, Brass, new Vector3(0, top + 0.04f, z));
        Box(hall, w + 0.02f, 0.24f, d + 0.02f, Cream, new Vector3(0, top + 0.22f, z));
        foreach (float x in new[] { -1f, 1f })
        foreach (float q in new[] { -1f, 1f })
        {
            var at = new Vector3(x * 1.1f, top + 0.3f, z + q * 0.98f);
            Cyl(hall, 0.25f, 0.27f, 0.6f, Cream, at + new Vector3(0, 0.3f, 0), null, 10);
            Box(hall, 0.16f, 0.3f, 0.56f, Glass, at + new Vector3(0, 0.32f, 0));
            Cyl(hall, 0.32f, 0.32f, 0.07f, Brass, at + new Vector3(0, 0.62f, 0), null, 10);
            Ball(hall, 0.29f, Copper, at + new Vector3(0, 0.64f, 0), new Vector3(1, 1.15f, 1), 12);
            Ball(hall, 0.07f, BrassBright, at + new Vector3(0, 1.02f, 0), null, 7);
        }
        // Drum, dome and lantern.
        Cyl(hall, 0.96f, 1.0f, 1.25f, Cream, new Vector3(0, top + 0.9f, z), null, 16);
        for (int i = 0; i < 8; i++)
        {
            var turn = new Vector3(0, 90 - i * 45f - 22.5f, 0);
            Box(hall, 0.34f, 0.7f, 0.08f, Glass, new Vector3(0, top + 1.02f, z) + Turn(i * 45f + 22.5f, 0.95f), turn);
            Box(hall, 0.1f, 1.2f, 0.1f, Copper, new Vector3(0, top + 0.92f, z) + Turn(i * 45f, 0.98f), new Vector3(0, 90 - i * 45f, 0));
        }
        Cyl(hall, 1.12f, 1.12f, 0.1f, Brass, new Vector3(0, top + 1.54f, z), null, 16);
        Dome(hall, new Vector3(0, top + 1.6f, z), 1.04f, 1.08f, Copper, Brass, 16);
        Cyl(hall, 0.2f, 0.24f, 0.4f, LampGlass, new Vector3(0, top + 2.82f, z), null, 8);
        Cyl(hall, 0.02f, 0.3f, 0.32f, Copper, new Vector3(0, top + 3.16f, z), null, 10);
        Vane(hall, new Vector3(0, top + 3.25f, z), 1.0f);
        // The gear clock and its train of wheels.
        var front = Face(hall, 0, w, d, y, 0, z);
        CogSign(front, 0, 2.38f, 0.56f, Brass, -0.14f);
        Clock(Group(front, new Vector3(0, 0, -0.18f)), 2.38f, 0.4f);
        CogSign(front, -0.72f, 1.62f, 0.28f, Copper, -0.12f);
        CogSign(front, 0.72f, 1.62f, 0.28f, Copper, -0.12f);
        TownPorch(hall, rng, z - d / 2 - 0.02f, y, 0.78f, 0.95f, CopperTiles, BrassBright, Cream, blue);
    }

    /// <summary>Dampfzeit: three storeys of red brick under a slate mansard, two great chimneys, a clock tower in front, boiler and pipes at the side.</summary>
    static void TownSteam(Node3D hall, Random rng, float y)
    {
        const float w = 2.6f, d = 2.2f, h = 3.3f, z = 0.38f;
        TownBricks(hall, w, h, d, y, rng, StoneLight, 0, z, 16);
        foreach (float b in new[] { 0.12f, 1.3f, 2.3f }) Box(hall, w + 0.16f, b < 1 ? 0.24f : 0.12f, d + 0.16f, b < 1 ? Stone : StoneLight, new Vector3(0, y + b, z));
        TownPanes(hall, w, d, y + 0.8f, 4, 3, 0.34f, 0.6f, Iron, 0.5f, 0, z);
        TownPanes(hall, w, d, y + 1.8f, 4, 3, 0.34f, 0.56f, Iron, 0.5f, 0, z);
        TownPanes(hall, w, d, y + 2.78f, 4, 3, 0.34f, 0.56f, Iron, 0.5f, 0, z);
        float top = y + h;
        Box(hall, w + 0.28f, 0.16f, d + 0.28f, StoneLight, new Vector3(0, top + 0.03f, z));
        var roof = Group(hall, new Vector3(0, top + 0.1f, z));
        roof.Scale = new Vector3(1, 1, 0.86f);
        Spire(roof, Vector3.Zero, 1.94f, 1.5f, 0.8f, 4, 4, Slate);
        Box(hall, 2.2f, 0.1f, 1.9f, Iron, new Vector3(0, top + 0.92f, z));
        foreach (float x in new[] { -1f, 1f }) // chimneys on the boiler house at the back
        {
            var foot = new Vector3(x * 0.78f, top + 0.5f, z + 0.5f);
            Box(hall, 0.62f, 0.75f, 0.62f, Bricks[1], foot + new Vector3(0, 0.35f, 0));
            Cyl(hall, 0.19f, 0.26f, 2.9f, Bricks[2], foot + new Vector3(0, 2.1f, 0), null, 12);
            foreach (float b in new[] { 1.3f, 2.4f }) Cyl(hall, 0.255f, 0.255f, 0.1f, Iron, foot + new Vector3(0, b, 0), null, 12);
            Cyl(hall, 0.28f, 0.2f, 0.24f, Bricks[1], foot + new Vector3(0, 3.55f, 0), null, 12);
            Cyl(hall, 0.17f, 0.17f, 0.04f, Dark, foot + new Vector3(0, 3.68f, 0), null, 12);
        }
        // The clock tower stands on the ground, in front of the hall; the door is in its foot.
        const float tw = 1.05f, th = 5.05f, tz = z - d / 2 - 0.12f;
        TownBricks(hall, tw, th - 1.2f, tw, y, rng, StoneLight, 0, tz + 0.3f, 10);
        Box(hall, tw + 0.16f, 0.14f, tw + 0.16f, StoneLight, new Vector3(0, y + th - 1.2f, tz + 0.3f));
        float cap = TownClockTower(hall, new Vector3(0, y + th - 1.15f, tz + 0.3f), tw, 1.25f, 0.64f, Bricks[1], Iron);
        Spire(hall, new Vector3(0, cap, tz + 0.3f), 0.92f, 0.05f, 1.5f, 6, 4, CopperGreen);
        TownFinial(hall, new Vector3(0, cap + 1.46f, tz + 0.3f), 0.4f, 0.1f);
        foreach (float b in new[] { 1.95f, 2.85f }) TownPane(Group(hall, new Vector3(0, y + b, tz + 0.3f - tw / 2 - 0.01f)), 0, 0, 0.4f, 0.6f, Iron);
        TownPorch(hall, rng, tz + 0.3f - tw / 2, y, 0.7f, 0.95f, Slate, Iron, Bricks[0], WoodDark);
        // Boiler at the side, pipes into the wall and up to the roof.
        var boiler = new Vector3(w / 2 + 0.24f, y, z);
        foreach (float q in new[] { -0.5f, 0.5f }) Box(hall, 0.4f, 0.2f, 0.16f, Iron, boiler + new Vector3(0, 0.1f, q));
        Cyl(hall, 0.24f, 0.24f, 1.5f, BoilerGreen, boiler + new Vector3(0, 0.4f, 0), new Vector3(90, 0, 0), 14);
        foreach (float q in new[] { -0.6f, 0f, 0.6f }) Cyl(hall, 0.255f, 0.255f, 0.07f, Brass, boiler + new Vector3(0, 0.4f, q), new Vector3(90, 0, 0), 14);
        foreach (float q in new[] { -0.36f, 0.36f })
            PipeRun(hall, 0.06f, Copper, new[] { boiler + new Vector3(0, 0.6f, q), boiler + new Vector3(0, 2.05f, q), boiler + new Vector3(-0.28f, 2.05f, q) });
    }

    /// <summary>Elektrozeit: a stepped tower of brick and brass with tall lit windows, coils on its setbacks, a light and an aerial on top.</summary>
    static void TownElectric(Node3D hall, Random rng, float y)
    {
        const float z = 0.2f;
        var steps = new[] { (W: 2.75f, D: 2.45f, H: 2.0f), (W: 2.0f, D: 1.8f, H: 2.0f), (W: 1.3f, D: 1.2f, H: 1.75f) };
        float at = y;
        for (int i = 0; i < 3; i++)
        {
            var (w, d, h) = steps[i];
            Box(hall, w, h, d, i == 2 ? Cream : Bricks[0], new Vector3(0, at + h / 2, z));
            int n = 3 - i + (i == 2 ? 1 : 0);
            for (int s = 0; s < 4; s++)
            {
                var face = Face(hall, s, w, d, at, 0, z);
                float len = s % 2 == 0 ? w : d;
                for (int f = 0; f <= n; f++) // brass fins run past the edge of every step
                    if (i > 0 || s != 0 || f is 0 or 3) Box(face, 0.13f, h + 0.22f, 0.16f, Brass, new Vector3((f / (float)n - 0.5f) * (len - 0.08f), h / 2 + 0.11f, -0.02f - s % 2 * 0.014f));
                for (int p = 0; p < n; p++)
                {
                    float x = ((p + 0.5f) / n - 0.5f) * (len - 0.08f);
                    if (i == 0 && s == 0 && p == 1) continue;
                    float tall = i == 2 ? 0.62f : h - 0.55f;
                    TownPane(face, x, i == 2 ? 0.42f : h / 2 - 0.02f, len / n - 0.34f, tall, Iron);
                    if (i < 2) Box(face, len / n - 0.22f, 0.16f, 0.09f, StoneLight, new Vector3(x, h / 2 - 0.05f, -0.055f));
                }
                if (i == 2) Clock(Group(face, new Vector3(0, 0, -0.06f)), 1.24f, 0.38f);
            }
            at += h;
            Box(hall, w + 0.1f, 0.14f, d + 0.1f, StoneLight, new Vector3(0, at, z));
        }
        // Coils on the first and second step.
        foreach (float x in new[] { -1f, 1f })
        foreach (float q in new[] { -1f, 1f })
        {
            Coil(hall, new Vector3(x * 1.17f, y + 2.05f, z + q * 1.04f), 1.05f, LampGlass);
            Cyl(hall, 0.09f, 0.12f, 0.4f, Brass, new Vector3(x * 0.8f, y + 4.25f, z + q * 0.74f), null, 8);
            Ball(hall, 0.13f, LampGlass, new Vector3(x * 0.8f, y + 4.52f, z + q * 0.74f), null, 9);
        }
        // The light under its copper cap and the aerial.
        Cyl(hall, 0.44f, 0.5f, 0.16f, Brass, new Vector3(0, at + 0.13f, z), null, 12);
        Cyl(hall, 0.36f, 0.36f, 0.5f, LampGlass, new Vector3(0, at + 0.45f, z), null, 12);
        for (int i = 0; i < 6; i++) Box(hall, 0.06f, 0.52f, 0.06f, Brass, new Vector3(0, at + 0.45f, z) + Turn(i * 60, 0.37f));
        Dome(hall, new Vector3(0, at + 0.72f, z), 0.46f, 0.4f, Copper, Brass, 12);
        Cyl(hall, 0.03f, 0.07f, 1.15f, Iron, new Vector3(0, at + 1.65f, z), null, 6);
        for (int i = 0; i < 3; i++) Ring(hall, 0.2f - i * 0.05f, 0.27f - i * 0.05f, Copper, new Vector3(0, at + 1.5f + i * 0.24f, z), null, 14);
        for (int i = 0; i < 3; i++) Box(hall, 0.44f - i * 0.1f, 0.03f, 0.03f, Iron, new Vector3(0, at + 1.5f + i * 0.24f, z));
        Ball(hall, 0.12f, LampGlass, new Vector3(0, at + 2.25f, z), null, 9);
        TownPorch(hall, rng, z - 2.45f / 2, y, 0.8f, 1.0f, CopperTiles, BrassBright, Cream, C(0.25f, 0.42f, 0.50f));
    }

    /// <summary>Gnomentechnik: a round white hall under a glass dome, a slender tower through it that carries a glowing orb with rings and a great crystal.</summary>
    static void TownGnome(Node3D hall, Random rng, float y)
    {
        const float z = 0.2f, r = 1.42f, h = 1.55f;
        var mid = Group(hall, new Vector3(0, 0, z));
        Cyl(mid, r + 0.08f, r + 0.12f, 0.22f, Teal[0], new Vector3(0, y + 0.11f, 0), null, 24);
        Cyl(mid, r - 0.04f, r, h, Cream, new Vector3(0, y + h / 2, 0), null, 24);
        for (int i = 0; i < 12; i++)
        {
            float a = i * 30f;
            if (i == 9) continue; // the door
            var turn = new Vector3(0, 90 - a - 180, 0);
            RoundWindow(Group(mid, new Vector3(0, y + 0.86f, 0) + Turn(a, r - 0.03f), 90 - a - 180), 0, 0, 0.23f, BrassBright);
            Box(mid, 0.11f, h, 0.12f, BrassBright, new Vector3(0, y + h / 2, 0) + Turn(a + 15f, r - 0.03f), new Vector3(0, 90 - a - 15f, 0));
        }
        float up = y + h;
        Cyl(mid, r + 0.14f, r + 0.14f, 0.14f, BrassBright, new Vector3(0, up + 0.04f, 0), null, 24);
        Dome(mid, new Vector3(0, up + 0.12f, 0), r - 0.1f, 1.05f, LampGlass, BrassBright, 18);
        // The tower through the dome.
        Cyl(mid, 0.4f, 0.72f, 3.4f, Cream, new Vector3(0, up + 1.9f, 0), null, 16);
        for (int i = 0; i < 4; i++)
        {
            Beam(mid, new Vector3(0, up + 0.9f, 0) + Turn(i * 90 + 45, 0.68f), new Vector3(0, up + 3.55f, 0) + Turn(i * 90 + 45, 0.42f), 0.1f, BrassBright);
            float yy = up + 1.45f + i * 0.55f, rr = Mathf.Lerp(0.72f, 0.4f, (yy - up - 0.2f) / 3.4f);
            for (int k = 0; k < 4; k++) Box(mid, 0.2f, 0.34f, 0.06f, Glass, new Vector3(0, yy, 0) + Turn(k * 90, rr), new Vector3(0, 90 - k * 90, 0));
            Cyl(mid, rr + 0.02f, rr + 0.05f, 0.07f, Teal[1], new Vector3(0, yy + 0.27f, 0), null, 16);
        }
        // The orb: a brass bowl, a glowing globe, two rings, the crystal.
        float o = up + 4.15f;
        Cyl(mid, 0.78f, 0.36f, 0.42f, BrassBright, new Vector3(0, o - 0.5f, 0), null, 16);
        Cyl(mid, 0.84f, 0.84f, 0.08f, Teal[0], new Vector3(0, o - 0.27f, 0), null, 16);
        Ball(mid, 0.74f, LampGlass, new Vector3(0, o + 0.05f, 0), new Vector3(1, 0.95f, 1), 18);
        Ring(mid, 0.72f, 0.82f, BrassBright, new Vector3(0, o + 0.05f, 0), new Vector3(90, 0, 0), 24);
        Ring(mid, 0.72f, 0.82f, BrassBright, new Vector3(0, o + 0.05f, 0), new Vector3(90, 90, 0), 24);
        Cyl(mid, 0.2f, 0.34f, 0.26f, BrassBright, new Vector3(0, o + 0.82f, 0), null, 12);
        Shard(mid, new Vector3(0, o + 0.88f, 0), 1.45f, 0.26f);
        for (int i = 0; i < 3; i++) Shard(mid, new Vector3(0, o + 0.86f, 0) + Turn(i * 120 + 30, 0.14f), 0.7f, 0.12f, 18f);
        // Four pylons with crystals around the hall, joined to the dome's rim by brass arms.
        for (int i = 0; i < 4; i++)
        {
            var at = Turn(i * 90 + 45, 1.62f);
            Cyl(mid, 0.12f, 0.2f, 2.5f, Cream, at + new Vector3(0, y + 1.25f, 0), null, 10);
            foreach (float b in new[] { 0.1f, 1.3f, 2.47f }) Cyl(mid, 0.21f, 0.21f, 0.1f, BrassBright, at + new Vector3(0, y + b, 0), null, 10);
            Beam(mid, at + new Vector3(0, y + 2.0f, 0), Turn(i * 90 + 45, 1.1f) + new Vector3(0, up + 0.7f, 0), 0.08f, BrassBright);
            Shard(mid, at + new Vector3(0, y + 2.46f, 0), 0.75f, 0.15f);
        }
        TownPorch(hall, rng, z - r + 0.04f, y, 0.78f, 1.0f, Teal, BrassBright, Cream, Teal[1]);
        Box(hall, 1.1f, 1.45f, 0.3f, Cream, new Vector3(0, y + 0.725f, z - r + 0.21f));
    }

    // ---------------------------------------------------------------- storage

    /// <summary>The storage line's own bright roofs: no hall has this colour, so its size is seen from afar at every age.</summary>
    static readonly StandardMaterial3D[] TownStoreRoof = { C(0.10f, 0.62f, 0.64f), C(0.08f, 0.55f, 0.58f), C(0.16f, 0.69f, 0.70f) };

    /// <summary>
    /// The storage line on the strip along −X, up to the front edge and against the hall's side: 0 a few goods; 1 an open shed behind big stacks;
    /// 2 a closed barn as high as the hall's ground floor; 3 a two-storey warehouse with front gable, great gate and hoist; 4 the warehouse
    /// under a tall granary tower, from the steam age on with a pair of silos.
    /// </summary>
    static void TownStore(Node3D root, Random rng, int age, int level, float y)
    {
        if (level == 0)
        {
            Crate(root, new Vector3(-1.37f, y, -1.36f), 0.32f, 6);
            Barrel(root, new Vector3(-1.8f, y, -1.4f), 0.12f, 0.34f);
            return;
        }
        Material wall = age switch { 0 => Boards[1], 1 or 2 or 5 => Plaster, 3 or 4 => Ashlars[1], 7 or 8 => Bricks[2], _ => Cream };
        Material post = age switch { <= 2 or 5 => WoodDark, 3 or 4 or 7 => Iron, 6 => Copper, _ => BrassBright };
        Material foot = age == 0 ? WoodDark : Stone;
        float floor = new[] { 1.05f, 1.3f, 1.3f, 1.45f, 1.5f, 1.45f, 1.5f, 1.45f, 1.55f, 1.5f }[age]; // the hall's ground floor
        float right = age == 9 ? -1.12f : -1.02f, w = right + 1.94f, x = (right - 1.94f) / 2;
        const float back = 1.55f;
        if (level == 1)
        {
            const float front = -0.35f, len = back - front, mid = (front + back) / 2;
            float low = floor * 0.8f, high = floor * 1.12f;
            Box(root, w + 0.04f, 0.06f, len + 0.06f, WoodLight, new Vector3(x, y + 0.03f, mid));
            for (int i = 0; i < 3; i++)
            {
                float pz = Mathf.Lerp(front + 0.05f, back - 0.05f, i / 2f);
                Box(root, 0.1f, low, 0.1f, post, new Vector3(x - w / 2 + 0.05f, y + low / 2, pz));
                Box(root, 0.1f, high, 0.1f, post, new Vector3(x + w / 2 - 0.05f, y + high / 2, pz));
                Beam(root, new Vector3(x - w / 2 + 0.05f, y + low - 0.04f, pz), new Vector3(x + w / 2 - 0.05f, y + high - 0.04f, pz), 0.08f, post);
            }
            Shakes(Group(root, new Vector3(x, 0, mid), 90), new Vector3(0, y + low - 0.03f, -w / 2 - 0.04f), new Vector3(0, y + high + 0.05f, w / 2 + 0.03f), len + 0.18f, 3, 0.36f, 0.05f, TownStoreRoof, rng);
            for (int i = 0; i < 3; i++)
            {
                Barrel(root, new Vector3(x - 0.24f, y + 0.06f, 0f + i * 0.5f), 0.17f, 0.5f);
                Crate(root, new Vector3(x + 0.2f, y + 0.06f, 0f + i * 0.5f), 0.42f, 0);
            }
            // The stacks at the front corner: crates in steps, sacks before them.
            foreach (var (cx, cy, cz, turn) in new[] { (-0.23f, 0, -0.68f, 0f), (0.22f, 0, -0.68f, 0f), (-0.23f, 0, -1.13f, 0f), (0.22f, 0, -1.13f, 0f), (-0.21f, 1, -0.7f, 4f), (0.2f, 1, -0.72f, -4f), (0f, 2, -0.7f, 8f) })
                Crate(root, new Vector3(x + cx, y + cy * 0.43f, cz), 0.43f, turn);
            Sack(root, new Vector3(x - 0.2f, y + 0.43f, -1.13f), 0.16f, Rope);
            foreach (float sx in new[] { -0.27f, 0.02f, 0.3f }) Sack(root, new Vector3(x + sx, y, -1.46f), 0.13f, Rope);
            return;
        }
        if (level == 2)
        {
            const float gate = -1.0f;
            TownStoreHouse(root, rng, x, w, gate, back, y, floor, 0.62f, wall, post, foot, 4);
            TownStoreGate(Group(root, new Vector3(x, y, gate)), Mathf.Min(floor - 0.22f, 1.05f));
            Crate(root, new Vector3(x + 0.27f, y, -1.38f), 0.34f, 6);
            Barrel(root, new Vector3(x - 0.3f, y, -1.4f), 0.14f, 0.4f);
            return;
        }
        // Two storeys up to the front edge of the terrace.
        const float edge = -1.52f;
        bool silos = level == 4 && age >= 7, fore = level == 4 && age <= 2; // beside the low halls the tower itself stands at the front
        float h = age == 0 ? 1.5f : Mathf.Min(floor * 1.75f, 2.6f), start = fore ? -0.72f : edge, end = silos ? -0.66f : back;
        TownStoreHouse(root, rng, x, w, start, end, y, h, 0.66f, wall, post, foot, silos ? 1 : fore ? 4 : 5);
        Box(root, w + 0.07f, 0.11f, end - start + 0.07f, post, new Vector3(x, y + h * 0.55f, (start + end) / 2)); // the upper floor
        if (!fore)
        {
            TownStoreGate(Group(root, new Vector3(x, y, edge)), Mathf.Min(h * 0.55f - 0.18f, 1.05f));
            TownStoreHoist(root, new Vector3(x, y, edge), h * 0.79f, h * 0.27f, h + 0.26f, h * 0.62f);
        }
        if (level == 3) return;
        float tall = new[] { 2.75f, 3.6f, 3.95f, 4.6f, 5.1f, 5.3f, 5.5f, 5.7f, 6.2f, 6.1f }[age];
        if (!silos)
        {
            // The granary tower rises out of the warehouse; it keeps clear of the corners where the clan's banner may hang.
            float tz = fore ? -1.08f : 0f, tw = fore ? 0.88f : 0.8f, tx = fore ? x : -1.56f, rise = age == 0 ? 0.6f : 0.95f, th = tall - rise, head = age == 0 ? 0.5f : 0.75f;
            Box(root, tw, th, tw, wall, new Vector3(tx, y + th / 2, tz));
            Box(root, tw + 0.14f, head, tw + 0.14f, age is 3 or 4 ? StoneLight : age == 0 ? Boards[0] : Plaster, new Vector3(tx, y + th - head / 2, tz));
            foreach (float b in new[] { th - head, th - 0.05f }) Box(root, tw + 0.22f, 0.11f, tw + 0.22f, post, new Vector3(tx, y + b, tz));
            foreach (float sx in new[] { -1f, 1f })
            foreach (float sz in new[] { -1f, 1f }) Box(root, 0.12f, th - head, 0.12f, post, new Vector3(tx + sx * (tw / 2 - 0.03f), y + (th - head) / 2, tz + sz * (tw / 2 - 0.03f)));
            for (int s = 0; s < 4; s++)
            {
                if (s == 1) continue; // the hall's side
                if (s > 0 || !fore) TownPane(Face(root, s, tw + 0.14f, tw + 0.14f, y, tx, tz), 0, th - head / 2, 0.3f, head * 0.45f, WoodDark);
                for (float b = s == 0 && fore ? 9f : h + (fore ? 0.2f : 0.95f); b < th - head - 0.25f; b += 0.7f) Slit(Group(Face(root, s, tw, tw, y, tx, tz), new Vector3(0, 0, -0.02f)), 0, b, 0.34f);
            }
            if (fore)
            {
                Box(root, tw + 0.09f, 0.15f, tw + 0.09f, foot, new Vector3(tx, y + 0.075f, tz));
                TownStoreGate(Group(root, new Vector3(tx, y, tz - tw / 2)), 0.95f);
                TownStoreHoist(root, new Vector3(tx, y, tz - tw / 2 - 0.07f), th - head / 2, head * 0.62f, th - 0.02f, th - head - 0.3f);
            }
            Spire(root, new Vector3(tx, y + th, tz), 0.82f, 0.03f, rise, 5, 4, TownStoreRoof);
            Ball(root, 0.08f, BrassBright, new Vector3(tx, y + tall + 0.02f, tz), null, 7);
            return;
        }
        Material skin = age == 7 ? BoilerGreen : age == 8 ? Steel : Cream, band = age == 7 ? Brass : age == 8 ? Iron : BrassBright;
        const float r = 0.35f, bx = -1.61f;
        for (int i = 0; i < 2; i++)
        {
            float sh = tall - 0.6f - (1 - i) * 0.55f;
            var at = new Vector3(bx, y, -0.26f + i * 0.74f);
            Cyl(root, r, r, sh, skin, at + new Vector3(0, sh / 2, 0), null, 16);
            for (int b = 0; b < 6; b++) Cyl(root, r + 0.025f, r + 0.025f, 0.09f, band, at + new Vector3(0, 0.06f + b * (sh - 0.06f) / 5, 0), null, 16);
            Cyl(root, 0.05f, r + 0.08f, 0.5f, TownStoreRoof[i], at + new Vector3(0, sh + 0.28f, 0), null, 16);
            Ball(root, 0.09f, age == 9 ? CrystalBlue : BrassBright, at + new Vector3(0, sh + 0.55f, 0), null, 8);
            Box(root, 0.05f, sh * 0.7f, 0.15f, age == 7 ? Brass : LampGlass, at + new Vector3(-r - 0.01f, sh * 0.5f, 0)); // level gauge
        }
        float link = y + tall - 1.5f;
        PipeRun(root, 0.07f, age == 7 ? Copper : Brass, new[] { new Vector3(bx, link, 0f), new Vector3(bx, link, 0.24f) });
        PipeRun(root, 0.07f, age == 7 ? Copper : Brass, new[] { new Vector3(bx, y + 1.0f, -0.8f), new Vector3(bx, y + 1.0f, -0.5f) });
        // The pump house behind them.
        Box(root, w - 0.1f, 0.95f, 0.6f, wall, new Vector3(x, y + 0.475f, 1.22f));
        Box(root, w, 0.1f, 0.7f, TownStoreRoof[0], new Vector3(x, y + 1.0f, 1.22f));
    }

    /// <summary>A closed storehouse between two z with its gables to front and back: walls, corner posts, hatches on the outer side, the bright roof.</summary>
    static void TownStoreHouse(Node3D root, Random rng, float x, float w, float z0, float z1, float y, float h, float rise, Material wall, Material post, Material foot, int bays)
    {
        float l = z1 - z0, c = (z0 + z1) / 2;
        Box(root, w, h, l, wall, new Vector3(x, y + h / 2, c));
        Box(root, w + 0.09f, 0.15f, l + 0.09f, foot, new Vector3(x, y + 0.075f, c));
        foreach (float sx in new[] { -1f, 1f })
        foreach (float sz in new[] { -1f, 1f }) Box(root, 0.13f, h, 0.13f, post, new Vector3(x + sx * (w / 2 - 0.035f), y + h / 2, c + sz * (l / 2 - 0.035f)));
        for (int i = 0; i < bays; i++)
        {
            float bz = z0 + (i + 0.5f) * l / bays;
            Box(root, 0.06f, 0.32f, 0.3f, WoodDark, new Vector3(x - w / 2 - 0.005f, y + h * 0.77f, bz));
            for (int b = 0; b < 2; b++) Box(root, 0.05f, 0.28f, 0.04f, WoodLight, new Vector3(x - w / 2 - 0.02f, y + h * 0.77f, bz - 0.06f + b * 0.12f));
            if (i > 0) Box(root, 0.07f, h, 0.1f, post, new Vector3(x - w / 2, y + h / 2, z0 + i * l / bays));
        }
        Gable(Group(root, new Vector3(x, 0, c), 90), l, w - 0.12f, y + h, rise, 0.08f, 0.05f, 4, 0.36f, 0.05f, TownStoreRoof, wall, WoodDark, rng);
    }

    /// <summary>A loading hatch in a wall under a hoist: beam, rope and a crate on its way up. Heights over <paramref name="wall"/>'s foot.</summary>
    static void TownStoreHoist(Node3D root, Vector3 wall, float hatch, float size, float beam, float crate)
    {
        Box(root, 0.4f, size, 0.07f, WoodDark, wall + new Vector3(0, hatch, -0.02f));
        Box(root, 0.32f, size * 0.78f, 0.03f, Dark, wall + new Vector3(0, hatch, -0.055f));
        Beam(root, wall + new Vector3(0, beam, 0.3f), wall + new Vector3(0, beam, -0.4f), 0.1f, WoodDark);
        Cyl(root, 0.015f, 0.015f, beam - crate - 0.2f, Rope, wall + new Vector3(0, (beam + crate + 0.2f) / 2, -0.33f), null, 5);
        Crate(root, wall + new Vector3(0, crate - 0.06f, -0.33f), 0.27f);
    }

    /// <summary>A double gate with crossed boards.</summary>
    static void TownStoreGate(Node3D face, float h)
    {
        Box(face, 0.72f, h + 0.06f, 0.07f, WoodDark, new Vector3(0, h / 2 + 0.03f, -0.035f));
        foreach (float s in new[] { -1f, 1f })
        {
            Box(face, 0.29f, h - 0.04f, 0.05f, WoodLight, new Vector3(s * 0.16f, h / 2, -0.07f));
            Beam(face, new Vector3(s * 0.04f, 0.08f, -0.1f), new Vector3(s * 0.28f, h - 0.1f, -0.1f), 0.06f, WoodDark, 0.03f);
        }
    }
}
