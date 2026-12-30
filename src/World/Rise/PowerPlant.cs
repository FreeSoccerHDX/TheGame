using System;
using Godot;

namespace Gnomeworks.World;

// The power plant (7 × 5), front towards −Z: turbine hall left, boilers right, chimneys behind them, glow coils on the roof.
// Level 1: a low hall with a slate roof, one boiler, one chimney, one coil. Level 2: a high brick hall with a copper barrel
// roof, two boilers, two chimneys, two coils. Level 3: a two-storey hall of stone and brick with a portico and a coil tower,
// three boilers, two round factory chimneys. PowerPlantModels.Animate moves "Gear", "Fire" and "Smoke", those in "Line2" (the
// second fire and chimney) and lights the parts of the node "Coils".
static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 917.</summary>
    static Func<Look, Node3D> PowerPlantRise => PowerPlantLevels;

    static readonly StandardMaterial3D PlantEarth = C(0.55f, 0.46f, 0.33f);
    static readonly StandardMaterial3D[] PlantCoal = { Coal, C(0.19f, 0.19f, 0.21f) };

    static Node3D PowerPlantLevels(Look k)
    {
        var root = new Node3D();
        var rng = Start(917);
        var coils = new Node3D { Name = PowerPlantModels.CoilsName };
        root.AddChild(coils);
        Box(root, 6.9f, 0.06f, 4.9f, PlantEarth, new Vector3(0, 0.03f, 0));
        if (k.Step <= 0) PowerPlantSmall(root, coils, rng);
        else if (k.Step == 1) PowerPlantHall(root, coils, rng);
        else PowerPlantGrand(root, coils, rng);
        return root;
    }

    static void PowerPlantSmall(Node3D root, Node3D coils, Random rng)
    {
        const float hx = -1.13f, hz = 0.5f, w = 2.7f, d = 2.6f, y = 0.22f, h = 2.0f;
        StoneBody(root, 5.1f, y, 3.7f, 0f, Masonry, rng, 0f, 0.35f, 0.22f, false);
        PlantBricks(root, w, h, d, y - 0.02f, hx, hz, rng, 0.24f, 0.45f);
        PowerPlantCorners(root, hx, hz, w, d, y, h, 0.24f);
        float ridge = Gable(Group(root, new Vector3(hx, 0, hz)), w, d, y + h - 0.02f, 0.95f, 0.16f, 0.2f, 5, 0.42f, 0.06f, Slate, Bricks[1], WoodDark, rng);
        var front = Face(root, 0, w, d, y, hx, hz);
        Door(front, -0.75f, 0f, 0.8f, 1.35f, Wood, StoneLight);
        PowerPlantGear(root, new Vector3(hx + 0.62f, 1.25f, hz - d / 2 - 0.2f), 0.6f, 10);
        Window(Face(root, 3, w, d, y, hx, hz), 0f, 1.1f, 0.9f, 0.8f);
        Window(Face(root, 2, w, d, y, hx, hz), 0f, 1.1f, 0.9f, 0.8f);
        // One boiler on its firebox, an iron chimney behind.
        const float bx = 1.45f;
        PlantBricks(root, 1.35f, 0.9f, 2.0f, y - 0.02f, bx, 0.35f, rng, 0.22f, 0.5f);
        PowerPlantFire(root, root, new Vector3(bx, 0.68f, -0.65f), 0.7f);
        PowerPlantBoiler(root, new Vector3(bx, 1.55f, 0.35f), 0.54f, 2.3f);
        PowerPlantIronStack(root, new Vector3(bx, y, 1.75f), 4.7f, 0.25f);
        SteamModels.AddSmoke(root, new Vector3(bx, 5.1f, 1.75f));
        PipeRun(root, 0.09f, Copper, new[] { new Vector3(bx, 2.2f, 0.35f), new Vector3(bx, 2.5f, 0.35f), new Vector3(0.05f, 2.5f, 0.35f) });
        PowerPlantCoil(root, coils, new Vector3(-0.35f, ridge, hz), 5.3f - ridge, 0.25f, 4);
        // The yard: coal, crates and logs lie where the plant will grow.
        Heap(root, new Vector3(2.75f, 0.06f, -1.75f), 0.55f, 0.3f, 26, PlantCoal, rng);
        Logs(root, new Vector3(-2.95f, 0.06f, 0.6f), 0, 3, 0.13f, 1.7f, rng);
        Crate(root, new Vector3(1.2f, 0.06f, -1.95f), 0.5f, 12);
    }

    static void PowerPlantHall(Node3D root, Node3D coils, Random rng)
    {
        const float hx = -1.45f, hz = 0.35f, w = 3.3f, d = 3.4f, y = 0.3f, h = 3.0f;
        StoneBody(root, 6.5f, y, 4.6f, 0f, Masonry, rng, 0, 0, 0.3f, false);
        PlantBricks(root, w, h, d, y - 0.02f, hx, hz, rng, 0.28f, 0.35f);
        PowerPlantCorners(root, hx, hz, w, d, y, h, 0.3f);
        Box(root, w + 0.3f, 0.2f, d + 0.3f, StoneLight, new Vector3(hx, y + h, hz));
        PowerPlantBarrel(root, hx, hz, w + 0.04f, 1.62f, y + h + 0.02f, 4);
        var front = Face(root, 0, w, d, y, hx, hz);
        Door(front, -0.95f, 0f, 1.0f, 1.65f, Wood, StoneLight);
        Window(front, -0.95f, 2.4f, 0.9f, 0.6f);
        PowerPlantGear(root, new Vector3(hx + 0.7f, 1.95f, hz - d / 2 - 0.22f), 0.86f, 12);
        foreach (int s in new[] { 2, 3 }) foreach (float x in new[] { -0.8f, 0.8f }) Window(Face(root, s, w, d, y, hx, hz), x, 1.65f, 0.8f, 1.5f);
        // Two boilers side by side, two chimneys.
        PlantBricks(root, 2.6f, 1.05f, 2.4f, y - 0.02f, 1.72f, 0.2f, rng, 0.26f, 0.45f);
        PowerPlantFire(root, root, new Vector3(1.08f, 0.82f, -1.0f), 0.75f);
        PowerPlantLine2(root, new Vector3(2.36f, 0.82f, -1.0f), 0.75f, new Vector3(2.36f, 6.35f, 1.85f));
        foreach (float x in new[] { 1.08f, 2.36f }) PowerPlantBoiler(root, new Vector3(x, 1.86f, 0.2f), 0.58f, 2.8f);
        PipeRun(root, 0.11f, Copper, new[] { new Vector3(2.36f, 2.55f, 0.2f), new Vector3(2.36f, 2.9f, 0.2f), new Vector3(0.15f, 2.9f, 0.2f) });
        Cyl(root, 0.1f, 0.1f, 0.4f, Copper, new Vector3(1.08f, 2.7f, 0.2f), null, 10);
        PowerPlantIronStack(root, new Vector3(1.08f, y, 1.85f), 6.6f, 0.3f);
        PowerPlantIronStack(root, new Vector3(2.36f, y, 1.85f), 5.8f, 0.3f);
        SteamModels.AddSmoke(root, new Vector3(1.08f, 7.15f, 1.85f));
        foreach (float x in new[] { hx - 0.95f, hx + 0.95f }) PowerPlantCoil(root, coils, new Vector3(x, 4.9f, hz), 1.5f, 0.3f, 4);
        PowerPlantBunker(root, new Vector3(2.3f, y, -1.75f), 1.5f, rng);
        Crate(root, new Vector3(0.45f, y, -1.8f), 0.5f, 12);
    }

    static void PowerPlantGrand(Node3D root, Node3D coils, Random rng)
    {
        const float hx = -1.28f, hz = 0.45f, w = 3.9f, d = 3.75f, y = 0.32f, low = 2.0f, up = 2.3f, y2 = y + low, top = y2 + up;
        StoneBody(root, 6.92f, y, 4.92f, 0f, Ashlars, rng, 0, 0, 0.32f, false);
        // Ground floor of dressed stone, brick above with tall windows, a copper barrel roof.
        StoneBody(root, w + 0.1f, low, d + 0.1f, y - 0.02f, Ashlars, rng, hx, hz, 0.4f, false);
        PlantBricks(root, w - 0.06f, up, d - 0.06f, y2, hx, hz, rng, 0.3f, 0.3f);
        Box(root, w + 0.3f, 0.18f, d + 0.3f, StoneLight, new Vector3(hx, y2, hz));
        PowerPlantCorners(root, hx, hz, w, d, y2, up, 0.34f);
        Box(root, w + 0.36f, 0.22f, d + 0.36f, StoneLight, new Vector3(hx, top, hz));
        PowerPlantBarrel(root, hx, hz, w + 0.04f, 1.78f, top + 0.02f, 4);
        for (int s = 0; s < 4; s++)
        {
            if (s == 1) continue;
            var wall = Face(root, s, w - 0.06f, d - 0.06f, y2, hx, hz);
            foreach (float x in s == 0 ? new[] { -1.3f, -0.35f } : new[] { -1.1f, 0f, 1.1f })
            {
                Window(wall, x, 1.12f, 0.62f, 1.4f);
                Box(wall, 0.9f, 0.14f, 0.16f, StoneLight, new Vector3(x, 1.96f, -0.06f));
            }
            if (s > 0) foreach (float x in new[] { -1.1f, 1.1f }) Window(Face(root, s, w + 0.1f, d + 0.1f, y, hx, hz), x, 1.1f, 0.7f, 0.8f);
        }
        // Portico before the door, the great gear beside it.
        var front = Face(root, 0, w + 0.1f, d + 0.1f, y, hx, hz);
        Door(front, -1.22f, 0f, 1.05f, 1.6f, WoodDark, StoneLight);
        foreach (float s in new[] { -1f, 1f })
        {
            Box(front, 0.3f, 0.14f, 0.3f, StoneLight, new Vector3(-1.22f + s * 0.74f, 0.07f, -0.62f));
            Cyl(front, 0.1f, 0.12f, 1.62f, StoneLight, new Vector3(-1.22f + s * 0.74f, 0.94f, -0.62f), null, 12);
        }
        Box(front, 1.85f, 0.2f, 0.9f, StoneLight, new Vector3(-1.22f, 1.83f, -0.42f));
        Add(front, new PrismMesh { Size = new Vector3(1.85f, 0.46f, 0.84f) }, Copper, new Vector3(-1.22f, 2.15f, -0.42f));
        PowerPlantGear(root, new Vector3(hx + 1.08f, 2.25f, hz - d / 2 - 0.36f), 1.06f, 16);
        // Three boilers: two below, the third on their backs.
        const float bx = 2.02f, half = 0.64f, bz = 0.05f;
        PlantBricks(root, 2.55f, 1.1f, 2.6f, y - 0.02f, bx, bz, rng, 0.27f, 0.3f);
        PowerPlantFire(root, root, new Vector3(bx - half, 0.86f, bz - 1.3f), 0.8f);
        PowerPlantLine2(root, new Vector3(bx + half, 0.86f, bz - 1.3f), 0.8f, new Vector3(bx + half, 8.05f, 1.9f));
        foreach (float s in new[] { -1f, 1f }) PowerPlantBoiler(root, new Vector3(bx + s * half, 1.94f, bz), 0.6f, 2.95f);
        PowerPlantBoiler(root, new Vector3(bx, 2.92f, bz), 0.6f, 2.6f);
        PipeRun(root, 0.13f, Copper, new[] { new Vector3(bx, 3.6f, bz), new Vector3(bx, 3.95f, bz), new Vector3(0.6f, 3.95f, bz) });
        StoneBody(root, 2.5f, 1.5f, 0.98f, y - 0.02f, Ashlars, rng, bx, 1.9f, 0.3f, false);
        PlantStack(root, new Vector3(bx - half, y + 1.46f, 1.9f), 7.2f, 0.46f, 0.32f);
        PlantStack(root, new Vector3(bx + half, y + 1.46f, 1.9f), 6.1f, 0.46f, 0.32f);
        SteamModels.AddSmoke(root, new Vector3(bx - half, 9.15f, 1.9f));
        // The coil tower on the roof between two smaller coils.
        PlantBricks(root, 1.3f, 1.2f, 1.3f, 5.7f, hx, hz, rng, 0.24f, 0.4f);
        for (int s = 0; s < 4; s++) RoundWindow(Face(root, s, 1.3f, 1.3f, 6.5f, hx, hz), 0, 0.02f, 0.2f, Brass);
        Box(root, 1.56f, 0.16f, 1.56f, StoneLight, new Vector3(hx, 6.95f, hz));
        PowerPlantCoil(root, coils, new Vector3(hx, 7.02f, hz), 2.3f, 0.52f, 5);
        foreach (float x in new[] { hx - 1.5f, hx + 1.5f }) PowerPlantCoil(root, coils, new Vector3(x, top + 1.76f, hz), 1.3f, 0.28f, 3);
        PowerPlantBunker(root, new Vector3(2.4f, y, -1.95f), 1.7f, rng);
        Cyl(root, 0.045f, 0.07f, 1.7f, Iron, new Vector3(0.85f, y + 0.85f, -2.2f), null, 8);
        Lantern(root, new Vector3(0.85f, y + 1.85f, -2.2f), 1.7f);
    }

    // ---------------------------------------------------------------- parts

    /// <summary>A brick body whose core has the bricks' colour, with single bricks standing out.</summary>
    static void PlantBricks(Node3D root, float w, float h, float d, float y, float cx, float cz, Random rng, float course, float fill)
    {
        Box(root, w, h, d, Bricks[1], new Vector3(cx, y + h / 2, cz));
        for (int s = 0; s < 4; s++) StoneWall(Face(root, s, w, d, y, cx, cz), s % 2 == 0 ? w : d, h, Bricks, rng, course, fill);
    }

    /// <summary>A round brick factory chimney with stone bands and a crown.</summary>
    static void PlantStack(Node3D root, Vector3 foot, float h, float bottom, float top)
    {
        Cyl(root, bottom * 1.12f, bottom * 1.2f, h * 0.06f, StoneLight, foot + new Vector3(0, h * 0.03f, 0), null, 12);
        Cyl(root, top, bottom, h, Bricks[0], foot + new Vector3(0, h / 2, 0), null, 12);
        foreach (float t in new[] { 0.36f, 0.66f, 0.88f })
        {
            float r = Mathf.Lerp(bottom, top, t) * 1.09f;
            Cyl(root, r, r, h * 0.022f, StoneLight, foot + new Vector3(0, h * t, 0), null, 12);
        }
        Cyl(root, top * 1.4f, top * 1.02f, h * 0.05f, Bricks[1], foot + new Vector3(0, h * 0.965f, 0), null, 12);
        Cyl(root, top * 1.45f, top * 1.45f, h * 0.02f, StoneLight, foot + new Vector3(0, h, 0), null, 12);
        Cyl(root, top * 0.95f, top * 0.95f, 0.02f, Dark, foot + new Vector3(0, h * 1.01f + 0.006f, 0), null, 14);
    }

    static void PowerPlantIronStack(Node3D root, Vector3 foot, float h, float r)
    {
        Cyl(root, r * 1.35f, r * 1.6f, 1.2f, Bricks[0], foot + new Vector3(0, 0.6f, 0), null, 14);
        Cyl(root, r * 1.5f, r * 1.5f, 0.12f, StoneLight, foot + new Vector3(0, 1.22f, 0), null, 14);
        Cyl(root, r * 0.8f, r, h - 1.1f, Iron, foot + new Vector3(0, 1.1f + (h - 1.1f) / 2, 0), null, 14);
        foreach (float t in new[] { 0.45f, 0.72f }) Cyl(root, r * 1.12f, r * 1.12f, 0.12f, Brass, foot + new Vector3(0, h * t, 0), null, 14);
        Cyl(root, r * 1.25f, r * 0.95f, 0.26f, Iron, foot + new Vector3(0, h, 0), null, 14);
        Cyl(root, r * 0.95f, r * 0.95f, 0.02f, Dark, foot + new Vector3(0, h + 0.135f, 0), null, 12);
    }

    static void PowerPlantCorners(Node3D root, float cx, float cz, float w, float d, float y, float h, float t)
    {
        foreach (float x in new[] { -1f, 1f }) foreach (float z in new[] { -1f, 1f })
            Box(root, t, h - 0.03f, t, StoneLight, new Vector3(cx + x * (w / 2 - t / 2 + 0.06f), y + h / 2 - 0.02f, cz + z * (d / 2 - t / 2 + 0.06f)));
    }

    /// <summary>A copper barrel roof along X with brass ribs, its middle at y.</summary>
    static void PowerPlantBarrel(Node3D root, float cx, float cz, float w, float r, float y, int ribs)
    {
        Cyl(root, r, r, w, Copper, new Vector3(cx, y, cz), new Vector3(0, 0, 90), 22);
        for (int i = 0; i < ribs; i++) Cyl(root, r + 0.05f, r + 0.05f, 0.13f, Brass, new Vector3(cx + ((float)i / (ribs - 1) - 0.5f) * (w - 0.2f), y, cz), new Vector3(0, 0, 90), 22);
    }

    /// <summary>A boiler along Z with bands, a gauge plate at the front and a steam dome.</summary>
    static void PowerPlantBoiler(Node3D root, Vector3 at, float r, float len)
    {
        Cyl(root, r, r, len, BoilerGreen, at, new Vector3(90, 0, 0), 16);
        foreach (float t in new[] { -0.42f, 0f, 0.42f }) Cyl(root, r + 0.03f, r + 0.03f, 0.09f, Brass, at + new Vector3(0, 0, t * len), new Vector3(90, 0, 0), 16);
        Cyl(root, r * 0.8f, r * 0.8f, 0.08f, Iron, at + new Vector3(0, 0, -len / 2 - 0.02f), new Vector3(90, 0, 0), 14);
        Gauge(root, at + new Vector3(0, 0, -len / 2 - 0.08f), r * 0.38f);
        Cyl(root, 0.15f, 0.19f, 0.3f, Brass, at + new Vector3(0, r + 0.1f, 0), null, 12);
    }

    /// <summary>A fire hole with the glowing "Fire" node (a child of <paramref name="owner"/>).</summary>
    static void PowerPlantFire(Node3D root, Node3D owner, Vector3 at, float w)
    {
        Box(owner, w, 0.46f, 0.06f, Dark, at + new Vector3(0, 0, -0.035f)).Name = SteamModels.FireName;
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, w + 0.22f, 0.1f, 0.16f, Iron, at + new Vector3(0, s * 0.27f, -0.05f));
            Box(root, 0.1f, 0.46f, 0.14f, Iron, at + new Vector3(s * (w / 2 + 0.04f), 0, -0.05f));
        }
        for (int i = -1; i <= 1; i++) Box(root, 0.04f, 0.46f, 0.04f, Iron, at + new Vector3(i * w / 4, 0, -0.08f));
    }

    /// <summary>The second fire and the smoke of the second chimney (PowerPlantModels.Animate).</summary>
    static void PowerPlantLine2(Node3D root, Vector3 fire, float w, Vector3 smoke)
    {
        var line = new Node3D { Name = PowerPlantModels.Line2Name };
        root.AddChild(line);
        PowerPlantFire(root, line, fire, w);
        SteamModels.AddSmoke(line, smoke);
    }

    /// <summary>The "Gear" on the hall's front (turns about Z) on an axle that reaches into the wall behind it.</summary>
    static void PowerPlantGear(Node3D root, Vector3 at, float r, int teeth)
    {
        Cyl(root, 0.13f, 0.13f, 0.5f, Iron, at + new Vector3(0, 0, 0.16f), new Vector3(90, 0, 0), 10);
        var gear = new Node3D { Name = PowerPlantModels.GearName, Position = at };
        root.AddChild(gear);
        Ring(gear, r * 0.72f, r * 0.94f, Brass, Vector3.Zero, new Vector3(90, 0, 0), 24);
        Cyl(gear, r * 0.24f, r * 0.24f, 0.24f, Brass, Vector3.Zero, new Vector3(90, 0, 0), 14);
        for (int i = 0; i < 3; i++) Box(gear, r * 1.6f, 0.13f, 0.1f - 0.02f * i, Brass, Vector3.Zero, new Vector3(0, 0, i * 60f));
        for (int i = 0; i < teeth; i++)
        {
            float a = Mathf.Tau * i / teeth;
            Box(gear, r * 0.2f, r * 0.19f, 0.15f, Brass, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0) * r * 0.96f, new Vector3(0, 0, Mathf.RadToDeg(a)));
        }
    }

    /// <summary>A glow coil: brass foot, iron post, rings and a glass ball that glow while the plant runs.</summary>
    static void PowerPlantCoil(Node3D root, Node3D coils, Vector3 foot, float height, float r, int rings)
    {
        Cyl(root, r * 1.2f, r * 1.6f, 0.3f, Brass, foot + new Vector3(0, 0.02f, 0), null, 14);
        Cyl(root, r * 0.3f, r * 0.4f, height - r, Iron, foot + new Vector3(0, (height - r) / 2, 0), null, 10);
        float step = (height - r * 1.8f - 0.35f) / rings;
        for (int i = 0; i < rings; i++)
            Glow(new TorusMesh { InnerRadius = r * 0.72f, OuterRadius = r * 1.1f, Rings = 12, RingSegments = 4 }, 0.35f + (i + 0.4f) * step);
        foreach (float s in new[] { -1f, 1f }) Beam(root, foot + new Vector3(s * r * 0.9f, 0.1f, 0), foot + new Vector3(s * r * 0.9f, 0.35f + (rings - 0.6f) * step, 0), r * 0.16f, Iron);
        Glow(new SphereMesh { Radius = r * 0.85f, Height = r * 1.7f, RadialSegments = 12, Rings = 6 }, height - r * 0.85f);

        void Glow(Mesh mesh, float y) => Add(coils, mesh, PowerPlantModels.CoilOff, foot + new Vector3(0, y, 0)).SetMeta(PowerPlantModels.GlowName, true);
    }

    /// <summary>A wooden bunker full of coal.</summary>
    static void PowerPlantBunker(Node3D root, Vector3 foot, float w, Random rng)
    {
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, w, 0.6f, 0.1f, Wood, foot + new Vector3(0, 0.3f, s * 0.4f));
            Box(root, 0.1f, 0.68f, 0.92f, WoodDark, foot + new Vector3(s * w / 2, 0.34f, 0));
        }
        Box(root, w - 0.06f, 0.44f, 0.74f, Coal, foot + new Vector3(0, 0.22f, 0));
        foreach (float s in new[] { -0.25f, 0.25f }) Heap(root, foot + new Vector3(s * w, 0.4f, 0), 0.3f, 0.24f, 9, PlantCoal, rng);
    }
}
