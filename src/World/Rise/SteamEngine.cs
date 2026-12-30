using System;
using Godot;

namespace Gnomeworks.World;

// The steam engine, drawn 3 × 2 (ModelSizes scales it to 5 × 3), front towards −Z. Level 1: a small portable engine in the open.
// Level 2: a half-timbered boiler house, a big boiler and a brick stack. Level 3: a copper-roofed engine tower, two boilers
// one above the other, a flywheel as high as a house and a round factory chimney. The nodes "Fire", "Flywheel" and "Smoke"
// are moved by SteamModels.Animate; the wires of the power net end at the insulator (0, 2.52, 0).
static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 916.</summary>
    static Func<Look, Node3D> SteamEngineRise => SteamEngineLevels;

    static Node3D SteamEngineLevels(Look k)
    {
        var root = new Node3D();
        var rng = Start(916);
        Box(root, 3.26f, 0.05f, 1.94f, PlantEarth, new Vector3(0, 0.025f, 0));
        if (k.Step <= 0) SteamEngineSmall(root, rng);
        else if (k.Step == 1) SteamEngineHouse(root, rng);
        else SteamEngineTower(root, rng);
        return root;
    }

    static void SteamEngineSmall(Node3D root, Random rng)
    {
        const float x = -0.62f, z = 0.12f, by = 0.8f;
        StoneBody(root, 2.2f, 0.16f, 1.3f, 0f, Masonry, rng, 0f, z, 0.16f, false);
        // Brick firebox, the boiler lying against it on a stone cradle.
        PlantBricks(root, 0.66f, 0.86f, 0.9f, 0.14f, x, z, rng, 0.14f, 0.7f);
        Box(root, 0.76f, 0.08f, 1.0f, StoneDark, new Vector3(x, 1.03f, z));
        SteamEngineFire(root, new Vector3(x, 0.52f, z - 0.45f), 0.36f, 0.3f);
        SteamEngineBoiler(root, -0.305f, 0.62f, by, z, 0.33f, 3);
        StoneBody(root, 0.2f, 0.36f, 0.6f, 0.14f, Masonry, rng, 0.36f, z, 0.14f, false);
        Cyl(root, 0.1f, 0.12f, 0.22f, Brass, new Vector3(0.02f, 1.2f, z), null, 12);
        Ball(root, 0.1f, Brass, new Vector3(0.02f, 1.31f, z), null, 10);
        // A thin iron stack on the firebox.
        SteamEngineStack(root, new Vector3(x, 1.06f, z + 0.2f), 1.6f, 0.105f);
        SteamModels.AddSmoke(root, new Vector3(x, 2.75f, z + 0.2f));
        // Cylinder on the boiler, the flywheel in its bearing.
        SteamEngineCylinder(root, new Vector3(0.36f, 1.2f, z - 0.05f), 0.36f, 0.085f, new Vector3(0.92f, 0.68f, z - 0.05f));
        SteamEngineWheel(root, new Vector3(0.92f, 0.68f, z - 0.05f), 0.46f, 0.14f, 6);
        // The yard: firewood and coal.
        Logs(root, new Vector3(1.38f, 0.05f, -0.2f), 0, 3, 0.085f, 0.8f, rng);
        Heap(root, new Vector3(-1.3f, 0.05f, -0.5f), 0.22f, 0.15f, 14, PlantCoal, rng);
        SteamEngineWire(root, new Vector3(x, 2.4f, z + 0.2f));
    }

    static void SteamEngineHouse(Node3D root, Random rng)
    {
        const float hx = -0.93f, hz = 0.1f, w = 1.14f, d = 1.54f, z = -0.1f, by = 1.02f;
        StoneBody(root, 3.1f, 0.18f, 1.84f, 0f, Masonry, rng, 0, 0, 0.18f, false);
        // Boiler house: stone below, half-timber above, a steep slate gable to the front.
        StoneBody(root, w, 0.95f, d, 0.17f, Masonry, rng, hx, hz, 0.17f);
        Box(root, w - 0.04f, 0.72f, d - 0.04f, Plaster, new Vector3(hx, 1.46f, hz));
        for (int s = 0; s < 4; s++) Frame(Face(root, s, w - 0.04f, d - 0.04f, 1.1f, hx, hz), s % 2 == 0 ? w - 0.04f : d - 0.04f, 0.72f, 0.3f, s % 2 == 1, 0.09f);
        FrontGable(root, hx, hz, d, w, 1.82f, 0.72f, 5, 0.24f, Slate, Plaster, WoodDark, rng);
        var front = Face(root, 0, w - 0.04f, d - 0.04f, 1.1f, hx, hz);
        Window(front, 0f, 0.38f, 0.32f, 0.36f);
        RoundWindow(front, 0f, 0.98f, 0.12f, WoodDark);
        Window(Face(root, 3, w - 0.04f, d - 0.04f, 1.1f, hx, hz), 0f, 0.4f, 0.36f, 0.34f);
        SteamEngineFire(root, new Vector3(hx, 0.6f, hz - d / 2), 0.46f, 0.38f);
        // The boiler on two cradles.
        SteamEngineBoiler(root, -0.4f, 0.84f, by, z, 0.48f, 4);
        foreach (float x in new[] { 0.02f, 0.68f }) StoneBody(root, 0.22f, 0.5f, 0.8f, 0.17f, Masonry, rng, x, z, 0.15f, false);
        Cyl(root, 0.15f, 0.18f, 0.26f, Brass, new Vector3(0.34f, 1.6f, z), null, 14);
        Ball(root, 0.15f, Brass, new Vector3(0.34f, 1.73f, z), null, 12);
        SteamEngineCylinder(root, new Vector3(0.6f, 1.74f, z - 0.25f), 0.5f, 0.13f, new Vector3(1.32f, 0.95f, z));
        PipeRun(root, 0.04f, Copper, new[] { new Vector3(0.34f, 1.82f, z), new Vector3(0.34f, 2.06f, z), new Vector3(0.6f, 2.06f, z - 0.25f), new Vector3(0.6f, 1.82f, z - 0.25f) });
        // Square brick stack against the house.
        Chimney(root, new Vector3(-0.12f, 0.17f, 0.66f), 0.42f, 3.25f, Bricks, rng);
        foreach (float y in new[] { 1.2f, 2.9f }) Box(root, 0.54f, 0.08f, 0.54f, StoneLight, new Vector3(-0.12f, y, 0.66f));
        SteamModels.AddSmoke(root, new Vector3(-0.12f, 3.55f, 0.66f));
        SteamEngineWheel(root, new Vector3(1.32f, 0.95f, z), 0.7f, 0.17f, 8);
        Logs(root, new Vector3(0.3f, 0.18f, -0.75f), 90, 3, 0.085f, 0.8f, rng);
        Heap(root, new Vector3(-1.32f, 0.18f, -0.78f), 0.14f, 0.13f, 8, PlantCoal, rng);
        SteamEngineWire(root, new Vector3(-0.12f, 2.4f, 0.46f));
    }

    static void SteamEngineTower(Node3D root, Random rng)
    {
        const float hx = -0.88f, hz = 0.14f, w = 1.42f, d = 1.5f, z = -0.06f, low = 0.8f, high = 1.76f;
        StoneBody(root, 3.28f, 0.2f, 1.96f, 0f, Ashlars, rng, 0, 0, 0.2f, false);
        // The engine tower: dressed stone, brick with stone corners and cornices, a hipped copper roof with a lantern.
        StoneBody(root, w + 0.06f, 0.95f, d + 0.06f, 0.18f, Ashlars, rng, hx, hz, 0.19f, false);
        PlantBricks(root, w - 0.04f, 1.65f, d - 0.04f, 1.1f, hx, hz, rng, 0.17f, 0.45f);
        foreach (float sx in new[] { -1f, 1f }) foreach (float sz in new[] { -1f, 1f })
            Box(root, 0.18f, 1.62f, 0.18f, StoneLight, new Vector3(hx + sx * (w / 2 - 0.035f), 1.93f, hz + sz * (d / 2 - 0.035f)));
        Box(root, w + 0.16f, 0.1f, d + 0.16f, StoneLight, new Vector3(hx, 1.16f, hz));
        Box(root, w + 0.2f, 0.13f, d + 0.2f, StoneLight, new Vector3(hx, 2.78f, hz));
        Spire(root, new Vector3(hx, 2.83f, hz), 1.2f, 0.42f, 0.62f, 4, 4, CopperTiles);
        Box(root, 0.46f, 0.36f, 0.46f, WoodDark, new Vector3(hx, 3.6f, hz));
        for (int s = 0; s < 4; s++) Box(Face(root, s, 0.46f, 0.46f, 3.6f, hx, hz), 0.3f, 0.22f, 0.04f, Glass, new Vector3(0, 0, -0.01f));
        Spire(root, new Vector3(hx, 3.77f, hz), 0.43f, 0.03f, 0.4f, 2, 4, CopperTiles);
        Ball(root, 0.07f, Brass, new Vector3(hx, 4.2f, hz), null, 10);
        foreach (int s in new[] { 0, 3 })
        {
            var face = Face(root, s, w - 0.04f, d - 0.04f, 1.1f, hx, hz);
            foreach (float x in new[] { -0.29f, 0.29f })
            {
                Window(face, x, 0.86f, 0.3f, 0.92f);
                Box(face, 0.46f, 0.1f, 0.12f, StoneLight, new Vector3(x, 1.43f, -0.05f));
            }
        }
        SteamEngineFire(root, new Vector3(hx, 0.63f, hz - d / 2 - 0.03f), 0.54f, 0.42f);
        // Two boilers one above the other in an iron rack.
        SteamEngineBoiler(root, -0.21f, 0.84f, low, z, 0.44f, 4);
        SteamEngineBoiler(root, -0.21f, 0.84f, high, z, 0.44f, 4);
        foreach (float x in new[] { 0.1f, 0.72f })
        {
            StoneBody(root, 0.2f, 0.34f, 0.8f, 0.18f, Ashlars, rng, x, z, 0.17f, false);
            foreach (float s in new[] { -1f, 1f }) Box(root, 0.08f, 2.0f, 0.08f, Iron, new Vector3(x, 1.18f, z + s * 0.5f));
            foreach (float y in new[] { 1.28f, 2.18f }) Box(root, 0.07f, 0.1f, 1.08f, Iron, new Vector3(x, y, z));
        }
        PipeRun(root, 0.06f, Copper, new[] { new Vector3(0.98f, low, z), new Vector3(1.08f, low, z), new Vector3(1.08f, high, z), new Vector3(0.98f, high, z) });
        Cyl(root, 0.17f, 0.2f, 0.26f, Brass, new Vector3(0.42f, 2.28f, z), null, 14);
        Ball(root, 0.17f, Brass, new Vector3(0.42f, 2.41f, z), null, 12);
        SteamEngineCylinder(root, new Vector3(0.55f, 2.24f, z - 0.3f), 0.55f, 0.13f, new Vector3(1.36f, 1.16f, z));
        // Round factory chimney with stone bands on a square foot.
        var c = new Vector3(0.32f, 0, 0.68f);
        StoneBody(root, 0.62f, 0.9f, 0.56f, 0.18f, Ashlars, rng, c.X, c.Z, 0.18f, false);
        PlantStack(root, c + new Vector3(0, 1.06f, 0), 4.0f, 0.27f, 0.19f);
        SteamModels.AddSmoke(root, c + new Vector3(0, 5.15f, 0));
        SteamEngineWheel(root, new Vector3(1.36f, 1.16f, z), 0.92f, 0.2f, 8);
        Logs(root, new Vector3(0.42f, 0.2f, -0.76f), 90, 3, 0.085f, 0.8f, rng);
        Heap(root, new Vector3(-1.38f, 0.2f, -0.8f), 0.14f, 0.13f, 8, PlantCoal, rng);
        SteamEngineWire(root, new Vector3(0, 2.16f, z));
    }

    /// <summary>The fire hole on a front wall: iron frame, an open door and the "Fire" node.</summary>
    static void SteamEngineFire(Node3D root, Vector3 at, float w, float h)
    {
        Box(root, w, h, 0.06f, Dark, at + new Vector3(0, 0, -0.035f)).Name = SteamModels.FireName;
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, w + 0.16f, 0.08f, 0.12f, Iron, at + new Vector3(0, s * (h / 2 + 0.03f), -0.03f));
            Box(root, 0.08f, h, 0.1f, Iron, at + new Vector3(s * (w / 2 + 0.03f), 0, -0.03f));
        }
        var leaf = Group(root, at + new Vector3(-w / 2 - 0.05f, 0, -0.07f), 118);
        Box(leaf, w * 0.95f, h, 0.035f, Iron, new Vector3(-w * 0.48f, 0, 0));
        Box(leaf, w * 0.85f, 0.05f, 0.06f, Brass, new Vector3(-w * 0.46f, 0, 0));
    }

    /// <summary>A boiler along X from x0 to x1 with a domed end, brass bands and rivets.</summary>
    static void SteamEngineBoiler(Node3D root, float x0, float x1, float y, float z, float r, int bands)
    {
        Cyl(root, r, r, x1 - x0, BoilerGreen, new Vector3((x0 + x1) / 2, y, z), new Vector3(0, 0, 90), 22);
        Ball(root, r - 0.01f, BoilerDark, new Vector3(x1, y, z), new Vector3(0.3f, 1f, 1f), 16);
        for (int i = 0; i < bands; i++)
        {
            float x = Mathf.Lerp(x0 + 0.1f, x1 - 0.03f, i / (bands - 1f));
            Cyl(root, r + 0.02f, r + 0.02f, 0.07f, Brass, new Vector3(x, y, z), new Vector3(0, 0, 90), 22);
            Rivets(root, new Vector3(x, y, z), r + 0.025f, 12, 0, 0.02f, Copper);
        }
    }

    static void SteamEngineStack(Node3D root, Vector3 foot, float h, float r)
    {
        Cyl(root, r, r * 1.2f, h, Iron, foot + new Vector3(0, h / 2, 0), null, 14);
        foreach (float t in new[] { 0.06f, 0.5f }) Cyl(root, r * 1.35f, r * 1.35f, 0.07f, Copper, foot + new Vector3(0, h * t, 0), null, 14);
        Cyl(root, r * 1.7f, r * 1.1f, 0.14f, Copper, foot + new Vector3(0, h, 0), null, 14);
        Cyl(root, r * 1.3f, r * 1.3f, 0.02f, Dark, foot + new Vector3(0, h + 0.07f, 0), null, 12);
    }

    /// <summary>Brass cylinder along X on two saddles with its piston rod over the flywheel at <paramref name="wheel"/> and the crank down to its hub.</summary>
    static void SteamEngineCylinder(Node3D root, Vector3 at, float len, float r, Vector3 wheel)
    {
        Cyl(root, r, r, len, Brass, at, new Vector3(0, 0, 90), 14);
        foreach (float s in new[] { -1f, 1f })
        {
            Cyl(root, r * 1.25f, r * 1.25f, 0.06f, Copper, at + new Vector3(s * len / 2, 0, 0), new Vector3(0, 0, 90), 14);
            Box(root, 0.08f, r + 0.2f, r * 1.4f, Iron, at + new Vector3(s * len * 0.3f, -(r + 0.2f) / 2, 0));
        }
        float from = at.X + len / 2, end = wheel.X + 0.13f;
        Cyl(root, 0.032f, 0.032f, end - from + 0.04f, Steel, new Vector3((from + end) / 2, at.Y, at.Z), new Vector3(0, 0, 90), 8);
        Beam(root, new Vector3(end, at.Y + 0.04f, at.Z), new Vector3(end, wheel.Y - 0.06f, wheel.Z), 0.045f, Steel);
    }

    /// <summary>The "Flywheel" (turns about X) with its axle and bearing block on the base at <paramref name="ground"/>.</summary>
    static void SteamEngineWheel(Node3D root, Vector3 at, float r, float ground, int spokes)
    {
        Box(root, 0.16f, at.Y - ground - 0.06f, 0.3f, Stone, new Vector3(at.X - 0.13f, (at.Y + ground - 0.06f) / 2, at.Z));
        Box(root, 0.18f, 0.16f, 0.24f, Iron, new Vector3(at.X - 0.13f, at.Y, at.Z));
        Cyl(root, 0.05f, 0.05f, 0.34f, Steel, at + new Vector3(-0.12f, 0, 0), new Vector3(0, 0, 90), 8);
        var wheel = new Node3D { Name = "Flywheel", Position = at };
        root.AddChild(wheel);
        Ring(wheel, r - 0.12f, r, Iron, Vector3.Zero, new Vector3(0, 0, 90), 28);
        for (int i = 0; i < spokes / 2; i++) Box(wheel, 0.05f + i * 0.004f, (r - 0.06f) * 2, 0.07f, Red, Vector3.Zero, new Vector3(i * 360f / spokes, 0, 0));
        Cyl(wheel, 0.11f, 0.11f, 0.15f, Brass, Vector3.Zero, new Vector3(0, 0, 90), 12);
    }

    /// <summary>An iron bracket from <paramref name="from"/> to the insulator where the wires of the power net end.</summary>
    static void SteamEngineWire(Node3D root, Vector3 from)
    {
        var at = new Vector3(0, 2.4f, 0);
        Beam(root, from, at, 0.05f, Iron);
        for (int i = 0; i < 2; i++) Cyl(root, 0.045f, 0.065f, 0.06f, Cream, at + new Vector3(0, 0.03f + i * 0.055f, 0), null, 10);
    }
}
