using System;
using Godot;

namespace Gnomeworks.World;

static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 923.</summary>
    static Func<Look, Node3D> FactoryRise => FactoryLevels;

    static readonly StandardMaterial3D FactorySky = C(0.50f, 0.70f, 0.77f);

    /// <summary>
    /// The factory (6 × 5): a boarded shed with two saw teeth; a brick hall with three teeth, a boiler at its side and a tall stack; a
    /// two-storey works that fills the plot, with a gear tower and two stacks. IndustryModels46.Animate turns the "Spin" gears
    /// and lights the coils; what moves or glows of a higher level lies in "Level2" and "Level3".
    /// </summary>
    static Node3D FactoryLevels(Look k)
    {
        var rng = Start(923);
        var root = new Node3D();
        if (k.Step <= 0) FactoryShed(root, rng);
        else if (k.Step == 1) FactoryHall(root, rng);
        else FactoryWorks(root, rng);
        return root;
    }

    /// <summary>Holds the gears and lamps of a level (IndustryModels46.LevelShown).</summary>
    static Node3D FactoryPart(Node3D root, int level)
    {
        var part = new Node3D { Name = $"Level{level}" };
        root.AddChild(part);
        return part;
    }

    /// <summary>A gear in front of a wall at <paramref name="wall"/>, on a shaft that comes out of it.</summary>
    static void FactoryGear(Node3D parent, float x, float y, float wall, float r, int teeth, Material mat, int spin, float speed, float depth)
    {
        Cyl(parent, 0.05f, 0.05f, 0.31f, Iron, new Vector3(x, y, wall - 0.105f), new Vector3(90, 0, 0), 8);
        IndustryModels46.Gear(parent, r, teeth, mat, new Vector3(x, y, wall - 0.24f), spin, speed, depth);
    }

    /// <summary>Saw-tooth roof from x0 to x1: every tooth has its glass towards −X and falls towards +X.</summary>
    static void FactoryTeeth(Node3D root, float x0, float x1, float z0, float z1, float y, float rise, int n, StandardMaterial3D[] tones, Material wall, Material frame, Random rng)
    {
        float p = (x1 - x0) / n, d = z1 - z0, mid = (z0 + z1) / 2;
        var turned = Group(root, new Vector3(0, 0, mid), 90);
        for (int i = 0; i < n; i++)
        {
            float x = x0 + i * p;
            Add(root, new PrismMesh { Size = new Vector3(p - 0.02f, rise, d - 0.02f), LeftToRight = 0f }, wall, new Vector3(x + p / 2, y + rise / 2, mid));
            Shakes(turned, new Vector3(0, y, x + p + (i == n - 1 ? 0.14f : -0.03f)), new Vector3(0, y + rise + 0.03f, x - 0.05f), d + 0.24f, n == 3 ? 3 : 4, n == 3 ? 0.55f : 0.42f, 0.05f, tones, rng);
            Box(root, 0.05f, rise - 0.24f, d - 0.2f, FactorySky, new Vector3(x - 0.02f, y + rise / 2 + 0.03f, mid));
            int bars = Mathf.RoundToInt(d / 0.6f);
            for (int b = 0; b <= bars; b++) Box(root, 0.09f, rise - 0.08f, 0.07f, frame, new Vector3(x - 0.02f, y + rise / 2, z0 + 0.09f + b * (d - 0.18f) / bars));
            foreach (float h in new[] { 0.07f, rise - 0.07f }) Box(root, 0.11f, 0.1f, d - 0.06f, frame, new Vector3(x - 0.025f, y + h, mid));
        }
    }

    /// <summary>A tall window of small panes in an iron frame, with a stone sill and lintel.</summary>
    static void FactoryWindow(Node3D face, float x, float y, float w, float h, int cols, int rows, bool arch = false)
    {
        Box(face, w, h, 0.06f, Glass, new Vector3(x, y, -0.03f));
        if (arch)
        {
            Cyl(face, w / 2, w / 2, 0.058f, Glass, new Vector3(x, y + h / 2, -0.028f), new Vector3(90, 0, 0), 16);
            for (int i = 0; i < 7; i++)
            {
                float a = Mathf.Pi * (i + 0.5f) / 7;
                Box(face, 0.13f, w * 0.27f, 0.13f, i == 3 ? StoneLight : StoneDark, new Vector3(x + Mathf.Cos(a) * (w / 2 + 0.04f), y + h / 2 + Mathf.Sin(a) * (w / 2 + 0.04f), -0.03f), new Vector3(0, 0, Mathf.RadToDeg(a)));
            }
            Box(face, 0.04f, w / 2, 0.08f, Iron, new Vector3(x, y + h / 2 + w / 4, -0.035f));
        }
        else Box(face, w + 0.24f, 0.14f, 0.13f, StoneLight, new Vector3(x, y + h / 2 + 0.07f, -0.03f));
        Box(face, w + 0.24f, 0.1f, 0.18f, StoneLight, new Vector3(x, y - h / 2 - 0.05f, -0.04f));
        for (int i = 0; i <= cols; i++) Box(face, i % cols == 0 ? 0.07f : 0.035f, h, 0.09f, Iron, new Vector3(x - w / 2 + i * w / cols, y, -0.032f));
        for (int i = 1; i < rows + (arch ? 1 : 0); i++) Box(face, w, 0.035f, 0.084f, Iron, new Vector3(x, y - h / 2 + i * h / rows, -0.034f));
    }

    /// <summary>A gate of two wooden leaves in an iron frame, its foot on the ground of the face.</summary>
    static void FactoryGate(Node3D face, float w, float h)
    {
        Box(face, w + 0.24f, h + 0.12f, 0.1f, Iron, new Vector3(0, h / 2 + 0.06f, -0.03f));
        foreach (float s in new[] { -1f, 1f })
        {
            for (int i = 0; i < 3; i++) Box(face, w / 6 - 0.015f, h - 0.03f, 0.07f, Boards[i], new Vector3(s * (0.015f + (i + 0.5f) * w / 6), h / 2, -0.07f - i % 2 * 0.008f));
            foreach (float y in new[] { 0.2f, 0.78f }) Box(face, w / 2 - 0.06f, 0.09f, 0.04f, Iron, new Vector3(s * w / 4, h * y, -0.115f));
            Ball(face, 0.045f, Brass, new Vector3(s * 0.08f, h * 0.48f, -0.13f), null, 6);
        }
    }

    /// <summary>A round brick stack with iron bands and a brass crown; the smoke hole at foot + h.</summary>
    static void FactoryStack(Node3D root, Vector3 foot, float r, float h, bool plinth)
    {
        if (plinth)
        {
            Box(root, r * 2.5f, 0.9f, r * 2.5f, Bricks[1], foot + new Vector3(0, 0.45f, 0));
            Box(root, r * 2.7f, 0.1f, r * 2.7f, StoneLight, foot + new Vector3(0, 0.93f, 0));
        }
        int rings = Mathf.Max(3, Mathf.RoundToInt(h / 0.8f));
        for (int i = 0; i < rings; i++)
        {
            float a = Mathf.Lerp(r, r * 0.68f, i / (float)rings), b = Mathf.Lerp(r, r * 0.68f, (i + 1f) / rings);
            Cyl(root, b, a, h / rings, Bricks[i % 2 * 2], foot + new Vector3(0, (i + 0.5f) * h / rings, 0), null, 14);
            if (i > 0) Cyl(root, a + 0.025f, a + 0.03f, 0.07f, Iron, foot + new Vector3(0, i * h / rings, 0), null, 14);
        }
        Cyl(root, r * 0.92f, r * 0.74f, 0.2f, Brass, foot + new Vector3(0, h - 0.06f, 0), null, 14);
        Cyl(root, r * 0.5f, r * 0.5f, 0.03f, Dark, foot + new Vector3(0, h + 0.04f, 0), null, 12);
    }

    /// <summary>A brick wall body with a few courses that stand out, a stone foot and a stone cornice.</summary>
    static void FactoryBricks(Node3D root, float w, float h, float d, float cx, float cz, Random rng)
    {
        Box(root, w, h, d, Bricks[0], new Vector3(cx, 0.08f + h / 2, cz));
        for (int s = 0; s < 4; s++) StoneWall(Face(root, s, w, d, 0.5f, cx, cz), (s % 2 == 0 ? w : d) - 0.1f, h - 0.6f, Bricks, rng, 0.26f, 0.34f);
        Box(root, w + 0.14f, 0.42f, d + 0.14f, Stone, new Vector3(cx, 0.29f, cz));
        Box(root, w + 0.2f, 0.18f, d + 0.2f, StoneLight, new Vector3(cx, h + 0.02f, cz));
    }

    /// <summary>A belt on iron legs with gears and bars on it, along X.</summary>
    static void FactoryBelt(Node3D root, float x, float z, float len, int goods)
    {
        Box(root, len, 0.08f, 0.44f, Coal, new Vector3(x, 0.6f, z));
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, len + 0.1f, 0.13f, 0.05f, Brass, new Vector3(x, 0.61f, z + s * 0.25f));
            Box(root, 0.1f, 0.52f, 0.4f, Iron, new Vector3(x + s * (len / 2 - 0.16f), 0.33f, z));
            Cyl(root, 0.09f, 0.09f, 0.46f, Steel, new Vector3(x + s * len / 2, 0.59f, z), new Vector3(90, 0, 0), 10);
        }
        for (int i = 0; i < goods; i++)
        {
            float at = x - len / 2 + (i + 0.5f) * len / goods;
            if (i % 2 == 0) IndustryModels46.Gear(root, 0.15f, 8, i % 4 == 0 ? Brass : Steel, new Vector3(at, 0.69f, z), depth: 0.07f).RotationDegrees = new Vector3(90, 0, 0);
            else Box(root, 0.16f, 0.12f, 0.28f, Steel, new Vector3(at, 0.69f, z));
        }
    }

    static void FactoryShed(Node3D root, Random rng)
    {
        const float w = 3.9f, h = 1.75f, front = -0.85f, back = 1.75f, d = back - front, cz = (front + back) / 2;
        // Trodden ground, only the way to the gate is paved.
        Box(root, 5.7f, 0.06f, 4.7f, Soil, new Vector3(0, 0.03f, 0));
        for (int i = 0; i < 4; i++) Box(root, 1.3f - i % 2 * 0.16f, 0.05f, 0.34f, Masonry[i], new Vector3(i % 2 * 0.06f, 0.07f, -2.1f + i * 0.39f));
        // Boarded walls on a low brick foot.
        Box(root, w, h, d, WoodDark, new Vector3(0, 0.06f + h / 2, cz));
        for (int s = 0; s < 4; s++) BoardWall(Face(root, s, w, d, 0.4f, 0, cz), s % 2 == 0 ? w : d, h - 0.36f, Boards, rng, 0.3f);
        Box(root, w + 0.12f, 0.36f, d + 0.12f, Bricks[0], new Vector3(0, 0.24f, cz));
        Box(root, w + 0.16f, 0.12f, d + 0.16f, WoodDark, new Vector3(0, h + 0.02f, cz));
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { front, back }) Box(root, 0.18f, h, 0.18f, WoodDark, new Vector3(x * (w / 2 - 0.02f), 0.06f + h / 2, z));
        FactoryTeeth(root, -w / 2, w / 2, front, back, h + 0.08f, 0.8f, 2, Bark, Wood, WoodDark, rng);
        var face = Face(root, 0, w, d, 0.06f, 0, cz);
        FactoryGate(Group(face, new Vector3(0, 0, -0.05f)), 1.15f, 1.45f);
        foreach (float x in new[] { -1.28f, 1.28f }) Window(face, x, 1.0f, 0.62f, 0.56f);
        FactoryStack(root, new Vector3(1.4f, 1.6f, 1.2f), 0.25f, 2.2f, false);
        SteamModels.AddSmoke(root, new Vector3(1.4f, 3.95f, 1.2f));
        FactoryGear(root, 0.32f, 2.12f, front, 0.4f, 12, Brass, 0, 0.9f, 0.13f);
        FactoryGear(root, 0.94f, 1.99f, front, 0.24f, 7, Iron, 1, -1.45f, 0.07f);
        // The yard: a belt, crates, iron bars and coal beside the shed, a fence at the back corner.
        FactoryBelt(root, 1.75f, -1.75f, 1.5f, 3);
        Crate(root, new Vector3(-1.5f, 0.06f, -1.7f), 0.46f, 8);
        Crate(root, new Vector3(-2.1f, 0.06f, -1.55f), 0.5f, -6);
        Heap(root, new Vector3(2.45f, 0.06f, 0.1f), 0.32f, 0.22f, 12, new[] { Coal, C(0.19f, 0.19f, 0.21f) }, rng);
        Logs(root, new Vector3(-2.45f, 0.06f, 0.7f), 0, 3, 0.11f, 1.5f, rng);
        for (int i = 0; i < 6; i++) Box(root, 0.09f, 0.62f, 0.09f, WoodDark, new Vector3(-2.7f + i * 1.08f, 0.31f, 2.25f));
        foreach (float y in new[] { 0.28f, 0.5f }) Box(root, 5.5f, 0.07f, 0.05f, Wood, new Vector3(0, y, 2.2f));
        IndustryModels46.Coil(root, -0.86f, 0.06f, -1.35f, 0.7f);
    }

    static void FactoryHall(Node3D root, Random rng)
    {
        const float w = 4.4f, h = 2.75f, cx = -0.1f, front = -1.05f, back = 2.05f, d = back - front, cz = (front + back) / 2;
        Yard(root, 5.8f, 4.7f, 0, 0.08f, 1.3f, rng);
        FactoryBricks(root, w, h, d, cx, cz, rng);
        FactoryTeeth(root, cx - w / 2, cx + w / 2, front, back, h + 0.1f, 0.85f, 3, RedTiles, Bricks[1], Iron, rng);
        var face = Face(root, 0, w, d, 0.08f, 0, cz);
        foreach (float x in new[] { -2.2f, -0.88f, 0.88f, 2.0f }) Box(root, 0.24f, h - 0.1f, 0.2f, StoneDark, new Vector3(x, 0.08f + (h - 0.1f) / 2, front - 0.05f));
        FactoryGate(face, 1.35f, 1.75f);
        FactoryWindow(face, -1.54f, 1.35f, 0.9f, 1.3f, 3, 3);
        FactoryWindow(face, 1.44f, 1.35f, 0.8f, 1.3f, 3, 3);
        var side = Face(root, 3, w, d, 0.08f, cx, cz);
        foreach (float x in new[] { -0.8f, 0.8f }) FactoryWindow(side, x, 1.45f, 0.9f, 1.2f, 3, 3);
        // The boiler beside the hall: on brick cradles, fire door to the front, its flue goes into the stack behind it.
        const float bx = 2.5f;
        foreach (float z in new[] { -0.45f, 0.75f }) Box(root, 0.7f, 0.5f, 0.3f, Bricks[1], new Vector3(bx, 0.33f, z));
        Cyl(root, 0.4f, 0.4f, 2.0f, BoilerGreen, new Vector3(bx, 0.88f, 0.15f), new Vector3(90, 0, 0), 18);
        foreach (float z in new[] { -0.82f, -0.2f, 0.45f, 1.1f }) Cyl(root, 0.425f, 0.425f, 0.08f, Brass, new Vector3(bx, 0.88f, z), new Vector3(90, 0, 0), 18);
        Cyl(root, 0.2f, 0.2f, 0.08f, Iron, new Vector3(bx, 0.8f, -0.88f), new Vector3(90, 0, 0), 12);
        Gauge(root, new Vector3(bx, 1.13f, -0.87f), 0.09f);
        Cyl(root, 0.17f, 0.2f, 0.4f, Brass, new Vector3(bx, 1.4f, 0.15f), null, 12);
        PipeRun(root, 0.07f, Copper, new[] { new Vector3(bx, 1.55f, 0.15f), new Vector3(bx, 2.1f, 0.15f), new Vector3(2.0f, 2.1f, 0.15f) });
        FactoryStack(root, new Vector3(bx, 0.08f, 1.72f), 0.4f, 5.4f, true);
        SteamModels.AddSmoke(root, new Vector3(bx, 5.65f, 1.72f));
        var two = FactoryPart(root, 2);
        FactoryGear(root, 0f, 2.48f, front, 0.5f, 14, Brass, 0, 0.9f, 0.14f);
        FactoryGear(root, 0.74f, 2.72f, front, 0.27f, 8, Iron, 1, -1.45f, 0.07f);
        FactoryGear(two, -0.74f, 2.72f, front, 0.27f, 8, Copper, 0, -1.45f, 0.07f);
        FactoryBelt(root, 1.8f, -1.85f, 1.9f, 4);
        Crate(root, new Vector3(-2.35f, 0.08f, -1.75f), 0.56f, 4);
        Crate(root, new Vector3(-1.7f, 0.08f, -1.8f), 0.46f, -8);
        Crate(root, new Vector3(-2.3f, 0.64f, -1.75f), 0.4f, 14);
        IndustryModels46.Coil(root, -1.02f, 0.08f, -1.6f, 0.85f);
    }

    static void FactoryWorks(Node3D root, Random rng)
    {
        const float w = 5.6f, h = 3.9f, front = -1.0f, back = 2.3f, d = back - front, cz = (front + back) / 2;
        Yard(root, 5.9f, 4.9f, 0, 0.1f, 1.45f, rng);
        FactoryBricks(root, w, h, d, 0, cz, rng);
        Box(root, w + 0.12f, 0.14f, d + 0.12f, StoneLight, new Vector3(0, 2.12f, cz)); // between the storeys
        FactoryTeeth(root, -w / 2, w / 2, front, back, h + 0.1f, 1.0f, 3, Slate, Bricks[1], Copper, rng);
        for (int s = 0; s < 4; s++)
        {
            float len = s % 2 == 0 ? w : d;
            var face = Face(root, s, w, d, 0.08f, 0, cz);
            var xs = s == 0 ? new[] { -1.85f, 1.85f } : s == 2 ? new[] { -1.4f, 1.4f } : new[] { -0.85f, 0.85f };
            foreach (float x in xs)
            {
                FactoryWindow(face, x, 0.98f, 1.0f, 0.8f, 3, 2, s != 2);
                FactoryWindow(face, x, 2.86f, 1.0f, 0.86f, 3, 2);
            }
            foreach (float x in new[] { -1f, 1f }) Box(face, 0.3f, h - 0.08f, 0.2f, StoneLight, new Vector3(x * (len / 2 - 0.12f), (h - 0.08f) / 2, -0.03f - s % 2 * 0.012f));
        }
        // The gear tower with the gate: brick with stone corners, a lit top room and a copper roof that carries a coil.
        const float tw = 1.75f, tz0 = -1.6f, tz1 = 0.2f, td = tz1 - tz0, tz = (tz0 + tz1) / 2, th = 5.5f;
        Box(root, tw, th, td, Bricks[2], new Vector3(0, 0.08f + th / 2, tz));
        StoneWall(Face(root, 0, tw, td, 2.2f, 0, tz), tw - 0.4f, 3.2f, Bricks, rng, 0.26f, 0.34f);
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { tz0, tz1 }) Box(root, 0.28f, th, 0.28f, StoneLight, new Vector3(x * (tw / 2 - 0.08f), 0.08f + th / 2, z + (z < 0 ? 0.08f : -0.08f)));
        foreach (float y in new[] { 2.2f, 4.35f }) Box(root, tw + 0.29f, 0.14f, td + 0.29f, StoneLight, new Vector3(0, y, tz));
        Box(root, tw + 0.36f, 0.18f, td + 0.36f, StoneDark, new Vector3(0, th + 0.12f, tz));
        var gate = Face(root, 0, tw, td, 0.08f, 0, tz);
        FactoryGate(gate, 1.1f, 1.8f);
        for (int s = 0; s < 4; s++) FactoryWindow(Face(root, s, tw, td, 0.08f, 0, tz), 0, 4.86f, 0.9f, 0.56f, 3, 1);
        Spire(root, new Vector3(0, th + 0.2f, tz), 1.5f, 0.42f, 0.8f, 4, 4, CopperTiles);
        Box(root, 0.66f, 0.14f, 0.66f, Iron, new Vector3(0, th + 1.03f, tz));
        // Two stacks rise from the boilers in the back of the works.
        foreach (float x in new[] { -2.15f, 2.15f }) FactoryStack(root, new Vector3(x, 3.6f, 1.75f), 0.4f, x > 0 ? 4.0f : 3.4f, false);
        SteamModels.AddSmoke(root, new Vector3(2.15f, 7.75f, 1.75f));
        var two = FactoryPart(root, 2);
        var three = FactoryPart(root, 3);
        IndustryModels46.Coil(three, 0, th + 1.08f, tz, 0.95f);
        FactoryGear(root, 0f, 3.3f, tz0, 0.72f, 18, Brass, 0, 0.7f, 0.15f);
        FactoryGear(root, 0.66f, 2.55f, tz0, 0.25f, 7, Iron, 1, -1.9f, 0.07f);
        FactoryGear(two, -0.66f, 2.55f, tz0, 0.25f, 7, Copper, 0, -1.9f, 0.07f);
        // Brass steam main along the front.
        foreach (float s in new[] { -1f, 1f }) PipeRun(root, 0.07f, Brass, new[] { new Vector3(s * 0.86f, 2.4f, -1.16f), new Vector3(s * 2.45f, 2.4f, -1.16f), new Vector3(s * 2.45f, 0.1f, -1.16f) });
        FactoryBelt(root, 1.95f, -1.95f, 1.8f, 2);
        FactoryBelt(root, -1.95f, -1.95f, 1.8f, 2);
        foreach (float x in new[] { -1f, 1f }) Lantern(root, new Vector3(x * 0.76f, 1.75f, tz0 - 0.12f), 1.5f);
    }
}
