using System;
using Godot;

namespace Gnomeworks.World;

static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 921.</summary>
    static Func<Look, Node3D> MechanicsWorkshopRise => MechanicsWorkshopLevels;

    static readonly StandardMaterial3D MechanicsBlue = C(0.24f, 0.44f, 0.48f);

    /// <summary>
    /// The mechanics' workshop (4 × 4): a boarded hut; a half-timbered house with a drilling shed at its side; a stone house of two storeys
    /// with a clockwork tower. The gears on the gable are "Spin" nodes (IndustryModels46.Animate), the higher levels' lie in "Level2"/"Level3".
    /// </summary>
    static Node3D MechanicsWorkshopLevels(Look k)
    {
        var rng = Start(921);
        var root = new Node3D();
        if (k.Step <= 0) MechanicsHut(root, rng);
        else if (k.Step == 1) MechanicsHouse(root, rng);
        else MechanicsWorks(root, rng);
        return root;
    }

    static void MechanicsGear(Node3D parent, float x, float y, float wall, float r, int teeth, Material mat, int spin, float speed, float depth, float shaft = 0.5f)
    {
        Cyl(parent, 0.045f, 0.045f, shaft - 0.03f, Iron, new Vector3(x, y, wall + 0.065f - shaft / 2), new Vector3(90, 0, 0), 8);
        IndustryModels46.Gear(parent, r, teeth, mat, new Vector3(x, y, wall + 0.1f - shaft), spin, speed, depth);
    }

    /// <summary>The workbench with finished gears; its top at 0.9 m.</summary>
    static void MechanicsBench(Node3D root, float x, float z)
    {
        for (int i = 0; i < 3; i++) Box(root, 1.05f, 0.08f, 0.165f, Boards[i], new Vector3(x, 0.82f, z - 0.17f + i * 0.17f));
        foreach (float s in new[] { -1f, 1f })
        {
            foreach (float q in new[] { -1f, 1f }) Box(root, 0.09f, 0.74f, 0.09f, WoodDark, new Vector3(x + s * 0.42f, 0.42f, z + q * 0.17f));
            Box(root, 0.06f, 0.07f, 0.34f, WoodDark, new Vector3(x + s * 0.42f, 0.32f, z));
        }
        Box(root, 0.88f, 0.04f, 0.34f, Boards[3], new Vector3(x, 0.36f, z));
        Crate(root, new Vector3(x + 0.12f, 0.38f, z), 0.24f, 10);
        IndustryModels46.Gear(root, 0.19f, 9, Brass, new Vector3(x - 0.24f, 0.9f, z), depth: 0.07f).RotationDegrees = new Vector3(90, 0, 0);
        IndustryModels46.Gear(root, 0.13f, 8, Steel, new Vector3(x + 0.12f, 0.9f, z + 0.06f), depth: 0.07f).RotationDegrees = new Vector3(90, 20, 0);
        Box(root, 0.14f, 0.16f, 0.24f, Iron, new Vector3(x + 0.38f, 0.93f, z - 0.08f));
    }

    /// <summary>A box of iron bars.</summary>
    static void MechanicsBars(Node3D root, float x, float y, float z)
    {
        Box(root, 0.74f, 0.32f, 0.44f, WoodLight, new Vector3(x, y + 0.16f, z));
        foreach (float s in new[] { -1f, 1f }) Box(root, 0.07f, 0.37f, 0.5f, Wood, new Vector3(x + s * 0.34f, y + 0.18f, z));
        for (int i = 0; i < 4; i++) Box(root, 0.11f, 0.1f, 0.38f, i % 2 == 0 ? Steel : Iron, new Vector3(x - 0.22f + i * 0.145f, y + 0.33f + i % 2 * 0.025f, z));
    }

    /// <summary>A pillar drill, 1.6 m high.</summary>
    static void MechanicsDrill(Node3D root, float x, float y, float z)
    {
        Box(root, 0.46f, 0.1f, 0.4f, Iron, new Vector3(x, y + 0.05f, z));
        Cyl(root, 0.06f, 0.06f, 1.5f, Steel, new Vector3(x + 0.1f, y + 0.8f, z + 0.08f), null, 8);
        Box(root, 0.42f, 0.26f, 0.24f, BoilerGreen, new Vector3(x, y + 1.42f, z));
        Cyl(root, 0.03f, 0.05f, 0.45f, Steel, new Vector3(x - 0.13f, y + 1.1f, z), null, 8);
        Box(root, 0.36f, 0.06f, 0.3f, Brass, new Vector3(x - 0.06f, y + 0.72f, z));
    }

    static void MechanicsHut(Node3D root, Random rng)
    {
        const float w = 2.7f, d = 1.9f, h = 1.65f, front = -0.35f, cz = front + d / 2, y = 0.06f;
        Box(root, 3.7f, 0.05f, 3.6f, Soil, new Vector3(0, 0.025f, 0));
        for (int i = 0; i < 4; i++) Box(root, 0.9f - i % 2 * 0.14f, 0.05f, 0.3f, Masonry[i], new Vector3(i % 2 * 0.05f, 0.05f, -1.6f + i * 0.34f));
        Box(root, w, h, d, WoodDark, new Vector3(0, y + h / 2, cz));
        for (int s = 0; s < 4; s++)
        {
            float len = s % 2 == 0 ? w : d;
            var face = Face(root, s, w, d, y, 0, cz);
            BoardWall(Group(face, new Vector3(0, 0.22f, 0)), len, h - 0.24f, Boards, rng, 0.24f);
            Box(face, len + 0.13f, 0.24f, 0.14f, StoneDark, new Vector3(0, 0.12f, -0.01f - s % 2 * 0.01f));
            foreach (float q in new[] { -1f, 1f }) Box(face, 0.13f, h, 0.13f, WoodDark, new Vector3(q * (len / 2 - 0.02f), h / 2, 0.005f - s % 2 * 0.012f));
            if (s == 0) Box(face, 0.86f, 1.42f, 0.1f, Dark, new Vector3(0, 0.71f, -0.012f));
            else Window(face, 0, 0.98f, 0.5f, 0.44f, MechanicsBlue);
        }
        SmeltModels.Door(root, front - 0.05f, 0.8f, 1.4f);
        var fr = Face(root, 0, w, d, y, 0, cz);
        Window(fr, -0.93f, 0.98f, 0.38f, 0.44f);
        Window(fr, 0.93f, 0.98f, 0.38f, 0.44f);
        Gable(Group(root, new Vector3(0, 0, cz), 90), d, w, y + h, 0.8f, 0.2f, 0.18f, 4, 0.36f, 0.055f, Bark, Wood, WoodDark, rng);
        Chimney(root, new Vector3(-0.8f, y + h + 0.1f, 1.15f), 0.32f, 1.0f, Masonry, rng);
        MechanicsGear(root, 0, 2.02f, front, 0.36f, 12, Brass, 0, 0.8f, 0.12f);
        MechanicsGear(root, 0.54f, 1.8f, front, 0.21f, 7, Iron, 1, -1.45f, 0.07f);
        MechanicsBench(root, -1.15f, -1.2f);
        MechanicsBars(root, 1.2f, 0.05f, -1.3f);
        // Material and a bit of fence on the free ground.
        Logs(root, new Vector3(1.62f, 0.05f, 0.75f), 0, 2, 0.1f, 1.2f, rng);
        for (int i = 0; i < 5; i++) Box(root, 0.08f, 0.55f, 0.08f, WoodDark, new Vector3(-1.7f + i * 0.85f, 0.27f, 1.72f));
        foreach (float q in new[] { 0.24f, 0.44f }) Box(root, 3.5f, 0.06f, 0.05f, Wood, new Vector3(0, q, 1.67f));
    }

    static void MechanicsHouse(Node3D root, Random rng)
    {
        const float w = 2.75f, d = 2.35f, cx = -0.45f, front = -0.45f, cz = front + d / 2, y = 0.09f, h = 2.2f;
        Yard(root, 3.8f, 3.8f, 0, 0.09f, 1.35f, rng);
        Box(root, w, h, d, Plaster, new Vector3(cx, y + h / 2, cz));
        for (int s = 0; s < 4; s++)
        {
            float len = s % 2 == 0 ? w : d;
            var face = Face(root, s, w, d, y, cx, cz);
            if (s != 0)
            {
                BrickFoot(Group(face, new Vector3(0, 0, -0.03f)), len, 0.52f, rng);
                Frame(face, len, h, 0.62f, true, 0.15f);
                if (s != 1) Window(face, 0, 1.35f, 0.6f, 0.55f, MechanicsBlue);
                continue;
            }
            Frame(face, len, h, 0, false, 0.15f);
            foreach (var (x, fw) in new[] { (-0.62f, 1.0f), (1.17f, 0.32f) }) BrickFoot(Group(face, new Vector3(x + (x > 1 ? 0f : 0.03f), 0, -0.03f)), fw, 0.52f, rng);
            Box(face, 0.98f, 1.7f, 0.05f, Dark, new Vector3(-cx, 0.85f, -0.012f));
            Window(face, -0.62f, 1.3f, 0.55f, 0.65f);
        }
        SmeltModels.Door(root, front - 0.05f, 0.92f, 1.7f);
        float top = y + h;
        Gable(Group(root, new Vector3(cx, 0, cz), 90), d, w, top, 1.35f, 0.22f, 0.2f, 6, 0.36f, 0.055f, Slate, Plaster, WoodDark, rng, 0.12f);
        Chimney(root, new Vector3(cx - 0.85f, top + 0.2f, 1.3f), 0.38f, 1.55f, Bricks, rng);
        // The drilling shed: open to the front, a steep lean-to against the house.
        const float sx = 0.92f, reach = 0.95f, z0 = -0.4f, z1 = 1.8f;
        foreach (float z in new[] { z0 + 0.06f, z1 - 0.06f }) Box(root, 0.13f, 1.65f, 0.13f, WoodDark, new Vector3(sx + reach - 0.07f, y + 0.82f, z));
        Box(root, 0.1f, 0.12f, z1 - z0, WoodDark, new Vector3(sx + reach - 0.07f, y + 1.67f, (z0 + z1) / 2));
        Box(root, reach - 0.1f, 1.7f, 0.08f, Boards[1], new Vector3(sx + reach / 2, y + 0.85f, z1 - 0.06f));
        Box(root, 0.07f, 0.8f, z1 - z0 - 0.2f, Boards[2], new Vector3(sx + reach - 0.07f, y + 0.4f, (z0 + z1) / 2));
        Shakes(Group(root, new Vector3(0, 0, (z0 + z1) / 2), 90), new Vector3(0, y + 1.68f, sx + reach + 0.12f), new Vector3(0, y + 2.16f, sx - 0.02f), z1 - z0 + 0.24f, 3, 0.36f, 0.055f, Slate, rng);
        MechanicsDrill(root, 1.36f, y, 0.05f);
        Crate(root, new Vector3(1.36f, y, 1.15f), 0.5f, 5);
        var two = FactoryPart(root, 2);
        MechanicsGear(root, cx, top + 0.38f, front, 0.5f, 14, Brass, 0, 0.8f, 0.14f);
        MechanicsGear(root, cx + 0.74f, top + 0.12f, front, 0.27f, 8, Iron, 1, -1.45f, 0.07f);
        MechanicsGear(two, cx - 0.74f, top + 0.12f, front, 0.27f, 8, Copper, 0, -1.45f, 0.07f);
        MechanicsBench(root, -1.2f, -1.35f);
        MechanicsBars(root, 1.25f, y, -1.45f);
        Lantern(root, new Vector3(-0.72f, 1.9f, front - 0.14f), 1.4f);
    }

    static void MechanicsWorks(Node3D root, Random rng)
    {
        const float w = 2.6f, d = 2.6f, cx = -0.55f, front = -0.7f, cz = front + d / 2, y = 0.1f, h1 = 2.0f, h2 = 1.45f, out_ = 0.14f;
        Yard(root, 3.9f, 3.9f, 0, 0.1f, 1.2f, rng);
        // Ground floor of dressed stone, upper floor half-timbered and a little wider.
        StoneBody(root, w, h1, d, y, Masonry, rng, cx, cz, 0.33f);
        float up = y + h1, w2 = w + 2 * out_, d2 = d + 2 * out_, top = up + h2;
        Box(root, w2, h2, d2, Plaster, new Vector3(cx, up + h2 / 2, cz));
        Box(root, w2 + 0.1f, 0.14f, d2 + 0.1f, WoodDark, new Vector3(cx, up + 0.03f, cz));
        for (int s = 0; s < 4; s++)
        {
            float len = s % 2 == 0 ? w2 : d2;
            var face = Face(root, s, w2, d2, up, cx, cz);
            Frame(face, len, h2, 0.45f, s != 0, 0.14f);
            if (s == 1) continue; // the tower
            foreach (float x in s == 0 ? new[] { -0.85f, 0f, 0.85f } : new[] { -0.6f, 0.6f }) Window(face, x, 0.84f, 0.42f, 0.5f);
        }
        var low = Face(root, 0, w, d, y, 0, cz);
        Box(low, 0.98f, 1.7f, 0.08f, Dark, new Vector3(0, 0.85f, -0.01f));
        Window(low, -1.2f, 1.1f, 0.62f, 0.75f);
        SmeltModels.Door(root, front - 0.07f, 0.92f, 1.7f);
        foreach (float x in new[] { -1.7f, -0.7f, 0.62f }) Beam(root, new Vector3(x, up - 0.36f, front - 0.01f), new Vector3(x, up, front - out_ - 0.02f), 0.1f, WoodDark);
        Gable(Group(root, new Vector3(cx, 0, cz), 90), d2, w2, top, 1.5f, 0.16f, 0.12f, 6, 0.42f, 0.055f, CopperTiles, Plaster, WoodDark, rng, 0.14f);
        Chimney(root, new Vector3(cx - 0.8f, top + 0.3f, 1.45f), 0.42f, 1.6f, Bricks, rng);
        // The clockwork tower: stone, an iron belt, a lit top room and a brass dome with a coil.
        const float tx = 1.28f, tz = 0.35f, r = 0.68f;
        float tall = 4.7f;
        Frustum(root, r * 0.94f, r * 1.04f, tall, Stone, new Vector3(tx, y + tall / 2, tz), 8);
        Frustum(root, r * 1.14f, r * 1.2f, 0.4f, StoneDark, new Vector3(tx, y + 0.2f, tz), 8);
        foreach (float q in new[] { 1.55f, 3.0f }) Frustum(root, r * 1.08f, r * 1.08f, 0.12f, Iron, new Vector3(tx, q, tz), 8);
        for (int i = 0; i < 8; i++)
        {
            var side = Group(root, new Vector3(tx, 0, tz), i * 45f);
            float flat = r * 0.96f * Mathf.Cos(Mathf.Pi / 8);
            if (i % 2 == 0) Window(Group(side, new Vector3(0, 0, -flat + 0.01f)), 0, 4.2f, 0.28f, 0.5f, null, false);
        }
        Frustum(root, r * 1.22f, r * 1.08f, 0.16f, WoodDark, new Vector3(tx, y + tall + 0.04f, tz), 8);
        Cyl(root, r * 1.02f, r * 1.02f, 0.12f, Copper, new Vector3(tx, y + tall + 0.16f, tz), null, 18);
        Add(root, new SphereMesh { Radius = 0.64f, Height = 0.64f, RadialSegments = 16, Rings = 6, IsHemisphere = true }, Brass, new Vector3(tx, y + tall + 0.2f, tz));
        var two = FactoryPart(root, 2);
        var three = FactoryPart(root, 3);
        IndustryModels46.Coil(three, tx, y + tall + 0.78f, tz, 0.6f);
        float face0 = front - out_;
        MechanicsGear(root, cx, top + 0.58f, face0, 0.6f, 16, Brass, 0, 0.7f, 0.14f, 0.4f);
        MechanicsGear(root, cx + 0.83f, top + 0.25f, face0, 0.28f, 8, Iron, 1, -1.5f, 0.07f, 0.4f);
        MechanicsGear(two, cx - 0.83f, top + 0.25f, face0, 0.28f, 8, Copper, 0, -1.5f, 0.07f, 0.4f);
        MechanicsGear(three, tx, 2.35f, tz - 0.56f, 0.46f, 13, Copper, 0, 1.1f, 0.12f, 0.4f);
        MechanicsBench(root, -1.25f, -1.5f);
        MechanicsDrill(root, 1.45f, y, -0.95f);
        MechanicsBars(root, 1.4f, y, -1.6f);
    }
}
