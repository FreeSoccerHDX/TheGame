using System;
using Godot;

namespace Gnomeworks.World;

// 0.48 looks of the small machines and stations: chest, furnace, saw, water wheel, burner generator, power pole and lamp.
// Moving or switched parts keep their node names (PowerView: "Wheel", "Glow", "Bulb", "Light"); front towards −Z.
static partial class Look48
{
    public static Node3D Chest()
    {
        var root = new Node3D();
        var rng = Start(500);
        const float w = 0.84f, d = 0.56f, y = 0.07f, h = 0.4f;
        foreach (float x in new[] { -0.36f, 0.36f })
        foreach (float z in new[] { -0.22f, 0.22f }) Box(root, 0.12f, 0.08f, 0.12f, WoodDark, new Vector3(x, 0.04f, z));
        Box(root, w - 0.02f, h, d - 0.02f, WoodDark, new Vector3(0, y + h / 2, 0));
        for (int s = 0; s < 4; s++) // lying boards
        {
            float len = s % 2 == 0 ? w : d;
            var face = Face(root, s, w, d, y);
            for (int i = 0; i < 3; i++) Box(face, len, h / 3 - 0.012f, 0.03f, Pick(rng, Boards), new Vector3(0, (i + 0.5f) * h / 3, -0.002f - i % 2 * 0.009f));
        }
        // Vaulted lid of staves on round end boards.
        const float r = d / 2 + 0.02f, squash = 0.72f;
        float ly = y + h + 0.015f;
        const int staves = 8;
        for (int i = 0; i < staves; i++)
        {
            float a0 = Mathf.Pi * i / staves, a1 = Mathf.Pi * (i + 1) / staves;
            Vector3 p0 = new(0, ly + Mathf.Sin(a0) * r * squash, Mathf.Cos(a0) * r), p1 = new(0, ly + Mathf.Sin(a1) * r * squash, Mathf.Cos(a1) * r);
            Beam(root, p0, p1, w + 0.02f, Pick(rng, Boards), 0.04f + i % 2 * 0.008f);
            Beam(root, p0, p1, 0.1f, Iron, 0.068f); // middle band over the lock
            foreach (float x in new[] { -1f, 1f })
            {
                var mid = (p0 + p1) / 2;
                Box(root, 0.03f, (mid.Y - ly) * 0.97f, r * 1.8f / staves, WoodDark, new Vector3(x * (w / 2 - 0.016f), ly + (mid.Y - ly) / 2, mid.Z * 0.92f));
            }
        }
        // The pair of bands at the sides runs on down the body.
        foreach (float x in new[] { -0.29f, 0.29f })
        {
            for (int i = 0; i < staves; i++)
            {
                float a0 = Mathf.Pi * i / staves, a1 = Mathf.Pi * (i + 1) / staves;
                Beam(root, new Vector3(x, ly + Mathf.Sin(a0) * r * squash, Mathf.Cos(a0) * r), new Vector3(x, ly + Mathf.Sin(a1) * r * squash, Mathf.Cos(a1) * r), 0.075f, Iron, 0.068f);
            }
            foreach (float z in new[] { -1f, 1f }) Box(root, 0.075f, h, 0.03f, Iron, new Vector3(x, y + h / 2, z * (d / 2 + 0.02f)));
        }
        Box(root, w + 0.05f, 0.045f, d + 0.07f, WoodDark, new Vector3(0, ly - 0.005f, 0));
        foreach (float x in new[] { -1f, 1f })
        {
            foreach (float z in new[] { -1f, 1f })
            {
                Box(root, 0.09f, 0.1f, 0.09f, Brass, new Vector3(x * (w / 2 - 0.02f), y + 0.04f, z * (d / 2 - 0.02f)));
                Box(root, 0.08f, 0.08f, 0.08f, Brass, new Vector3(x * (w / 2 - 0.015f), y + h - 0.06f, z * (d / 2 - 0.015f)));
            }
            Ring(root, 0.055f, 0.085f, Iron, new Vector3(x * (w / 2 + 0.035f), y + h * 0.55f, 0), new Vector3(0, 0, 90), 10); // handles
        }
        // Brass lock with a keyhole.
        Box(root, 0.16f, 0.17f, 0.04f, Brass, new Vector3(0, y + h - 0.05f, -d / 2 - 0.035f));
        Cyl(root, 0.024f, 0.024f, 0.02f, Dark, new Vector3(0, y + h - 0.035f, -d / 2 - 0.053f), new Vector3(90, 0, 0), 8);
        Box(root, 0.018f, 0.06f, 0.018f, Dark, new Vector3(0, y + h - 0.075f, -d / 2 - 0.052f));
        return root;
    }

    /// <summary>The furnace's masonry (2×2), fire hole at the front; MachineModels adds the glow and the light.</summary>
    public static Node3D Furnace()
    {
        var root = new Node3D();
        var rng = Start(501);
        StoneBody(root, 1.84f, 0.16f, 1.84f, 0f, Masonry, rng, 0, 0, 0.16f, false);
        // Domed brick body with staggered courses.
        const int courses = 7, sides = 12;
        for (int c = 0; c < courses; c++)
        {
            float t = c / (float)courses, r = 0.76f * Mathf.Sqrt(1f - t * t * 0.72f), y = 0.16f + (c + 0.5f) * 0.17f;
            Cyl(root, r - 0.03f, r - 0.02f, 0.175f, C(0.47f, 0.27f, 0.20f), new Vector3(0, y, 0.08f), null, sides * 2);
            _detail = true;
            for (int i = 0; i < sides; i++)
            {
                float a = Mathf.Tau * (i + c % 2 * 0.5f) / sides;
                Box(root, r * 0.505f, 0.15f, 0.14f, Pick(rng, Bricks), new Vector3(Mathf.Sin(a) * (r - 0.05f), y, 0.08f + Mathf.Cos(a) * (r - 0.05f)), new Vector3(0, Mathf.RadToDeg(a), 0));
            }
            _detail = false;
        }
        // Iron band, chimney with a collar.
        Cyl(root, 0.775f, 0.785f, 0.06f, Iron, new Vector3(0, 0.84f, 0.08f), null, 24);
        Cyl(root, 0.3f, 0.48f, 0.16f, StoneDark, new Vector3(0, 1.38f, 0.08f), null, 12);
        for (int i = 0; i < 4; i++) Cyl(root, 0.21f - i * 0.008f, 0.23f - i * 0.008f, 0.14f, Bricks[i % Bricks.Length], new Vector3(0, 1.5f + i * 0.13f, 0.08f), null, 12);
        Cyl(root, 0.25f, 0.23f, 0.08f, Iron, new Vector3(0, 2.0f, 0.08f), null, 12);
        Cyl(root, 0.15f, 0.15f, 0.02f, Dark, new Vector3(0, 2.045f, 0.08f), null, 10);
        // Stone fire place at the front with an arch and a grate.
        foreach (float s in new[] { -1f, 1f }) Box(root, 0.2f, 0.52f, 0.36f, Stone, new Vector3(s * 0.37f, 0.42f, -0.68f));
        for (int i = 0; i < 7; i++)
        {
            float a = Mathf.Pi * (i + 0.5f) / 7;
            Box(root, 0.19f, 0.19f, 0.38f + i % 2 * 0.02f, i == 3 ? StoneLight : Masonry[i % 3], new Vector3(Mathf.Cos(a) * 0.36f, 0.66f + Mathf.Sin(a) * 0.29f, -0.68f), new Vector3(0, 0, Mathf.RadToDeg(a)));
        }
        Box(root, 0.56f, 0.72f, 0.1f, Dark, new Vector3(0, 0.5f, -0.6f));
        for (int i = 0; i < 4; i++) Box(root, 0.03f, 0.36f, 0.03f, Iron, new Vector3(-0.18f + i * 0.12f, 0.36f, -0.82f));
        Box(root, 0.52f, 0.04f, 0.045f, Iron, new Vector3(0, 0.54f, -0.82f));
        Box(root, 0.74f, 0.06f, 0.24f, StoneDark, new Vector3(0, 0.18f, -0.84f));
        // Bellows, coal, finished bars.
        var bellows = Group(root, new Vector3(0.74f, 0.16f, -0.58f), 32);
        Box(bellows, 0.2f, 0.04f, 0.4f, Wood, new Vector3(0, 0.1f, 0));
        Box(bellows, 0.17f, 0.13f, 0.34f, C(0.42f, 0.22f, 0.14f), new Vector3(0, 0.18f, 0));
        Box(bellows, 0.2f, 0.04f, 0.4f, Wood, new Vector3(0, 0.27f, 0.01f), new Vector3(8, 0, 0));
        Rocks(root, new Vector3(-0.72f, 0.16f, -0.68f), 0.13f, 0.1f, 8, new[] { Coal, C(0.18f, 0.18f, 0.20f) }, rng);
        for (int i = 0; i < 3; i++) Box(root, 0.26f, 0.06f, 0.09f, i == 2 ? Copper : Steel, new Vector3(0.79f, 0.19f + (i == 2 ? 0.065f : 0), 0.62f + (i == 2 ? 0.055f : i * 0.11f)));
        return root;
    }

    public static Node3D Saw()
    {
        var root = new Node3D();
        var rng = Start(502);
        // Sturdy trestle frame with braces and a lower shelf.
        foreach (float x in new[] { -0.78f, 0.78f })
        {
            foreach (float z in new[] { -1f, 1f }) Beam(root, new Vector3(x, 0, z * 0.41f), new Vector3(x, 0.8f, z * 0.31f), 0.1f, WoodDark);
            Box(root, 0.08f, 0.08f, 0.72f, Wood, new Vector3(x, 0.24f, 0));
        }
        foreach (float z in new[] { -1f, 1f })
        {
            Box(root, 1.72f, 0.12f, 0.07f, Wood, new Vector3(0, 0.74f, z * 0.34f));
            Beam(root, new Vector3(-0.72f, 0.3f, z * 0.36f), new Vector3(-0.3f, 0.7f, z * 0.345f), 0.06f, WoodDark);
            Beam(root, new Vector3(0.72f, 0.3f, z * 0.36f), new Vector3(0.3f, 0.7f, z * 0.345f), 0.06f, WoodDark);
        }
        Box(root, 1.5f, 0.05f, 0.1f, Wood, new Vector3(0, 0.25f, 0));
        // Table boards around an iron plate with the blade in its slot.
        for (int i = 0; i < 4; i++) Box(root, 1.88f, 0.07f, 0.205f, Boards[i], new Vector3(0, 0.835f, -0.33f + i * 0.22f));
        Box(root, 0.92f, 0.03f, 0.42f, Iron, new Vector3(0.1f, 0.872f, 0));
        Box(root, 0.76f, 0.012f, 0.05f, Dark, new Vector3(0.1f, 0.892f, 0));
        const float bx = 0.1f, by = 0.9f, br = 0.33f;
        Cyl(root, br, br, 0.018f, Steel, new Vector3(bx, by, 0), new Vector3(90, 0, 0), 28);
        for (int i = 0; i < 20; i++)
        {
            float a = Mathf.Tau * i / 20;
            Box(root, 0.055f, 0.055f, 0.024f, Steel, new Vector3(bx + Mathf.Cos(a) * br, by + Mathf.Sin(a) * br, 0), new Vector3(0, 0, Mathf.RadToDeg(a) + 28));
        }
        Cyl(root, 0.075f, 0.075f, 0.05f, Brass, new Vector3(bx, by + 0.03f, 0), new Vector3(90, 0, 0), 10);
        // Drive under the table: shaft, pulley, belt and a copper motor.
        Cyl(root, 0.03f, 0.03f, 0.5f, Iron, new Vector3(bx, 0.62f, 0.14f), new Vector3(90, 0, 0), 8);
        Cyl(root, 0.13f, 0.13f, 0.06f, WoodDark, new Vector3(bx, 0.62f, 0.24f), new Vector3(90, 0, 0), 14);
        Cyl(root, 0.15f, 0.15f, 0.34f, Copper, new Vector3(0.55f, 0.43f, 0.06f), new Vector3(90, 0, 0), 14);
        foreach (float z in new[] { -0.06f, 0.18f }) Cyl(root, 0.163f, 0.163f, 0.035f, Iron, new Vector3(0.55f, 0.43f, z), new Vector3(90, 0, 0), 14);
        foreach (float o in new[] { -0.1f, 0.1f }) Beam(root, new Vector3(bx, 0.62f + o, 0.27f), new Vector3(0.55f, 0.43f + o, 0.27f), 0.022f, Dark, 0.05f);
        // Fence rail, a half sawn log, boards and saw dust.
        Box(root, 1.5f, 0.07f, 0.045f, Brass, new Vector3(0, 0.915f, 0.31f));
        Cyl(root, 0.1f, 0.1f, 0.62f, Bark[0], new Vector3(-0.56f, 0.97f, 0), new Vector3(0, 0, 90), 10);
        Cyl(root, 0.082f, 0.082f, 0.645f, Cut, new Vector3(-0.56f, 0.97f, 0), new Vector3(0, 0, 90), 10);
        for (int i = 0; i < 3; i++) Box(root, 0.7f, 0.028f, 0.15f, i % 2 == 0 ? Cut : WoodLight, new Vector3(0.55f, 0.89f + i * 0.03f, -0.29f), new Vector3(0, i * 3 - 3, 0));
        Ball(root, 0.24f, Cut, new Vector3(0.05f, 0.0f, -0.05f), new Vector3(1.3f, 0.45f, 0.9f), 9);
        Logs(root, new Vector3(-0.42f, 0.27f, 0), 90, 2, 0.06f, 0.55f, rng);
        return root;
    }

    public static Node3D WaterWheel()
    {
        var root = new Node3D();
        var rng = Start(503);
        // A-shaped trestles on stone feet with bearings.
        foreach (float x in new[] { -0.86f, 0.86f })
        {
            foreach (float z in new[] { -1f, 1f })
            {
                Beam(root, new Vector3(x, 0.12f, z * 0.62f), new Vector3(x, 1.26f, z * 0.05f), 0.13f, WoodDark);
                Box(root, 0.24f, 0.2f, 0.28f, z < 0 ? Stone : StoneLight, new Vector3(x, 0.1f, z * 0.65f));
            }
            Box(root, 0.09f, 0.1f, 0.86f, Wood, new Vector3(x, 0.48f, 0));
            Box(root, 0.18f, 0.2f, 0.26f, Iron, new Vector3(x, 1.2f, 0));
        }
        var wheel = new Node3D { Name = "Wheel", Position = new Vector3(0, 1.2f, 0) };
        root.AddChild(wheel);
        Cyl(wheel, 0.06f, 0.06f, 1.96f, Iron, Vector3.Zero, new Vector3(0, 0, 90));
        Cyl(wheel, 0.17f, 0.17f, 0.92f, WoodDark, Vector3.Zero, new Vector3(0, 0, 90), 8);
        foreach (float x in new[] { -0.34f, 0.34f }) Cyl(wheel, 0.19f, 0.19f, 0.07f, Iron, new Vector3(x, 0, 0), new Vector3(0, 0, 90), 12);
        const int n = 16;
        Vector3 At(float x, float r, float i) => new(x, Mathf.Cos(Mathf.Tau * i / n) * r, Mathf.Sin(Mathf.Tau * i / n) * r);
        for (int i = 0; i < n; i++)
        {
            foreach (float x in new[] { -0.42f, 0.42f })
            {
                Beam(wheel, At(x, 0.88f, i), At(x, 0.88f, i + 1), 0.13f, Boards[i % 4], 0.07f).Basis = Rim(At(x, 0.88f, i), At(x, 0.88f, i + 1));
                if (i % 2 == 0) Beam(wheel, At(x, 0.1f, i), At(x, 0.86f, i), 0.07f, Wood);
            }
            var paddle = Box(wheel, 0.78f, 0.24f, 0.035f, i % 2 == 0 ? WoodLight : Cut, At(0, 0.88f, i + 0.5f), new Vector3(Mathf.RadToDeg(Mathf.Tau * (i + 0.5f) / n), 0, 0));
            paddle.RotateObjectLocal(Vector3.Right, 0.3f);
        }
        // Take-off: a brass cog on the axle end.
        Cyl(wheel, 0.2f, 0.2f, 0.05f, Brass, new Vector3(0.7f, 0, 0), new Vector3(0, 0, 90), 14);
        for (int i = 0; i < 6; i++) Box(wheel, 0.045f, 0.5f, 0.055f, Brass, new Vector3(0.7f, 0, 0), new Vector3(i * 30, 0, 0));
        Rocks(root, new Vector3(-0.8f, 0, 0.05f), 0.16f, 0.1f, 4, Masonry, rng);
        return root;

        static Basis Rim(Vector3 a, Vector3 b) // wide side of the rim boards towards the axle
        {
            var y = (b - a).Normalized();
            var z = Vector3.Right;
            return new Basis(y.Cross(z), y, z);
        }
    }

    /// <summary>The burner generator (1×1) without its fire glow (PowerModels adds "Glow" at the front).</summary>
    public static Node3D Generator()
    {
        var root = new Node3D();
        var rng = Start(504);
        var green = C(0.17f, 0.36f, 0.30f);
        StoneBody(root, 0.88f, 0.13f, 0.88f, 0f, Masonry, rng, 0, 0, 0.13f, false);
        // Brick fire box at the front, iron boiler lying on it, brass bands and rivets.
        StoneWall(Group(root, new Vector3(0, 0.13f, -0.36f)), 0.62f, 0.42f, Bricks, rng, 0.105f, 1f);
        Box(root, 0.62f, 0.42f, 0.66f, Bricks[1], new Vector3(0, 0.34f, -0.02f));
        foreach (float s in new[] { -1f, 1f }) StoneWall(Group(root, new Vector3(s * 0.31f, 0.13f, -0.02f), -90 * s), 0.62f, 0.42f, Bricks, rng, 0.105f, 1f);
        Cyl(root, 0.27f, 0.27f, 0.76f, green, new Vector3(0, 0.74f, 0), new Vector3(90, 0, 0), 18);
        foreach (float z in new[] { -0.37f, -0.12f, 0.13f, 0.37f }) Cyl(root, 0.284f, 0.284f, 0.04f, Brass, new Vector3(0, 0.74f, z), new Vector3(90, 0, 0), 18);
        Cyl(root, 0.24f, 0.24f, 0.03f, Iron, new Vector3(0, 0.74f, -0.39f), new Vector3(90, 0, 0), 18);
        for (int i = 0; i < 8; i++) Ball(root, 0.018f, Brass, new Vector3(Mathf.Sin(i * Mathf.Pi / 4) * 0.2f, 0.74f + Mathf.Cos(i * Mathf.Pi / 4) * 0.2f, -0.405f), null, 5);
        // Pressure gauge, chimney with a hood, steam dome with a valve.
        Cyl(root, 0.085f, 0.085f, 0.04f, Cream, new Vector3(0, 0.76f, -0.42f), new Vector3(90, 0, 0), 12);
        Ring(root, 0.075f, 0.105f, Brass, new Vector3(0, 0.76f, -0.435f), new Vector3(90, 0, 0), 14);
        Beam(root, new Vector3(0, 0.75f, -0.448f), new Vector3(0.04f, 0.81f, -0.448f), 0.014f, Red);
        Cyl(root, 0.075f, 0.085f, 0.46f, Iron, new Vector3(0, 1.17f, 0.24f), null, 12);
        Cyl(root, 0.1f, 0.08f, 0.07f, Brass, new Vector3(0, 1.4f, 0.24f), null, 12);
        Cyl(root, 0.1f, 0.12f, 0.12f, Brass, new Vector3(0, 1.04f, -0.1f), null, 12);
        Ball(root, 0.1f, Brass, new Vector3(0, 1.1f, -0.1f), new Vector3(1, 0.7f, 1), 10);
        // Fire door frame.
        Box(root, 0.4f, 0.05f, 0.05f, Iron, new Vector3(0, 0.47f, -0.41f));
        Box(root, 0.4f, 0.05f, 0.05f, Iron, new Vector3(0, 0.19f, -0.41f));
        foreach (float x in new[] { -0.19f, 0.19f }) Box(root, 0.05f, 0.32f, 0.06f, Iron, new Vector3(x, 0.33f, -0.41f));
        Box(root, 0.33f, 0.24f, 0.02f, Dark, new Vector3(0, 0.33f, -0.398f));
        for (int i = 0; i < 3; i++) Box(root, 0.022f, 0.25f, 0.022f, Iron, new Vector3(-0.08f + i * 0.08f, 0.33f, -0.455f));
        // Dynamo with a copper coil at the side, coal at the other.
        for (int i = 0; i < 4; i++) Cyl(root, 0.105f, 0.105f, 0.045f, Copper, new Vector3(0.4f, 0.27f, -0.14f + i * 0.07f), new Vector3(90, 0, 0), 12);
        Cyl(root, 0.08f, 0.08f, 0.4f, Iron, new Vector3(0.4f, 0.27f, -0.03f), new Vector3(90, 0, 0), 10);
        Rocks(root, new Vector3(-0.39f, 0.12f, -0.22f), 0.05f, 0.055f, 5, new[] { Coal, C(0.18f, 0.18f, 0.20f) }, rng);
        return root;
    }

    /// <summary>Wooden power pole; the wires hang at <paramref name="top"/> on the insulators.</summary>
    public static Node3D PowerPole(float top)
    {
        var root = new Node3D();
        var rng = Start(505);
        Rocks(root, Vector3.Zero, 0.17f, 0.1f, 8, Masonry, rng);
        Cyl(root, 0.065f, 0.095f, top + 0.1f, Bark[2], new Vector3(0, (top + 0.1f) / 2, 0), null, 8);
        Frustum(root, 0.01f, 0.1f, 0.09f, Iron, new Vector3(0, top + 0.13f, 0));
        foreach (float y in new[] { 0.5f, 1.9f }) Cyl(root, 0.094f, 0.096f, 0.05f, Iron, new Vector3(0, y, 0), null, 8);
        for (int i = 0; i < 5; i++) Box(root, 0.24f, 0.022f, 0.022f, Iron, new Vector3(i % 2 == 0 ? 0.06f : -0.06f, 0.75f + i * 0.25f, 0)); // climbing irons
        // Two cross arms with iron struts and ribbed insulators.
        foreach (var (y, half) in new[] { (top - 0.13f, 0.46f), (top - 0.5f, 0.32f) })
        {
            Box(root, half * 2, 0.09f, 0.08f, WoodDark, new Vector3(0, y, -0.06f));
            foreach (float s in new[] { -1f, 1f }) Beam(root, new Vector3(0, y - 0.26f, -0.075f), new Vector3(s * half * 0.72f, y - 0.03f, -0.075f), 0.028f, Iron);
            foreach (float s in new[] { -1f, 1f })
            {
                var at = new Vector3(s * (half - 0.06f), y + 0.045f, -0.06f);
                Cyl(root, 0.014f, 0.014f, 0.08f, Iron, at + new Vector3(0, 0.02f, 0), null, 5);
                Cyl(root, 0.034f, 0.05f, 0.04f, C(0.36f, 0.62f, 0.60f), at + new Vector3(0, 0.035f, 0), null, 9);
                Cyl(root, 0.024f, 0.042f, 0.04f, C(0.44f, 0.70f, 0.68f), at + new Vector3(0, 0.072f, 0), null, 9);
            }
        }
        // Warning sign with a bolt.
        Box(root, 0.2f, 0.2f, 0.02f, Gold, new Vector3(0, 1.45f, -0.1f), new Vector3(0, 0, 45));
        Beam(root, new Vector3(0.03f, 1.54f, -0.115f), new Vector3(-0.025f, 1.445f, -0.115f), 0.026f, Dark, 0.012f);
        Beam(root, new Vector3(0.025f, 1.46f, -0.117f), new Vector3(-0.03f, 1.36f, -0.117f), 0.026f, Dark, 0.012f);
        return root;
    }

    /// <summary>The electric lamp's post and cage; PowerModels adds "Bulb" (y 1.62) and "Light".</summary>
    public static Node3D LampPost()
    {
        Start(506);
        var root = new Node3D();
        Frustum(root, 0.17f, 0.2f, 0.1f, StoneLight, new Vector3(0, 0.05f, 0));
        Frustum(root, 0.09f, 0.14f, 0.16f, Iron, new Vector3(0, 0.18f, 0));
        Cyl(root, 0.034f, 0.048f, 1.18f, Iron, new Vector3(0, 0.83f, 0), null, 10);
        foreach (var (y, r) in new[] { (0.28f, 0.075f), (0.72f, 0.056f), (1.3f, 0.054f) }) Cyl(root, r, r, 0.045f, Brass, new Vector3(0, y, 0), null, 12);
        foreach (float s in new[] { -1f, 1f }) // scrolls under the lantern
        {
            Beam(root, new Vector3(0, 1.18f, 0), new Vector3(s * 0.13f, 1.36f, 0), 0.025f, Iron);
            Ring(root, 0.024f, 0.045f, Brass, new Vector3(s * 0.125f, 1.31f, 0), new Vector3(90, 0, 0), 10);
        }
        // Lantern cage around the bulb.
        Frustum(root, 0.2f, 0.09f, 0.08f, Iron, new Vector3(0, 1.41f, 0), 4);
        Box(root, 0.3f, 0.03f, 0.3f, Brass, new Vector3(0, 1.455f, 0));
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { -1f, 1f }) Beam(root, new Vector3(x * 0.125f, 1.46f, z * 0.125f), new Vector3(x * 0.155f, 1.78f, z * 0.155f), 0.022f, Iron);
        Frustum(root, 0.26f, 0.26f, 0.035f, Brass, new Vector3(0, 1.79f, 0), 4);
        Frustum(root, 0.06f, 0.25f, 0.12f, Iron, new Vector3(0, 1.865f, 0), 4);
        Ball(root, 0.035f, Brass, new Vector3(0, 1.95f, 0), null, 7);
        return root;
    }
}
