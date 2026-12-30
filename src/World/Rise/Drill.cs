using System;
using Godot;

namespace Gnomeworks.World;

// 0.52.1: the Bohrturm. Level 1: a low timber derrick on trodden ground, turned by a capstan. Level 2: twice the plot, a tall derrick
// on a stone footing with an engine house. Level 3: an iron tower on stone piers with an engine hall, two chimneys and glowing coils.
// The rod and the drive gear hang under a DrillMotion node "DrillMotion" on every level (DrillModels.Refresh turns them).
static partial class Look48
{
    static readonly StandardMaterial3D DrillGlow = new()
    {
        AlbedoColor = new Color(0.45f, 0.85f, 1f), EmissionEnabled = true, Emission = new Color(0.35f, 0.75f, 1f), EmissionEnergyMultiplier = 1.6f,
    };

    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 907.</summary>
    static Func<Look, Node3D> DrillRise => DrillLevels;

    static Node3D DrillLevels(Look k)
    {
        var rng = Start(907);
        var root = new Node3D();
        if (k.Step <= 0) DrillCamp(root, rng);
        else if (k.Step == 1) DrillWorks(root, rng);
        else DrillHall(root, rng);
        return root;
    }

    /// <summary>Four leaning legs with rings and crossed braces from y0 to y1, a crown with a pulley. Returns the height of the pulley's axle.</summary>
    static float DrillTower(Node3D root, float cz, float y0, float y1, float foot, float head, float first, int fields, float thick, Material leg, Material brace, float wheel)
    {
        var c = new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) };
        Vector3 Leg(int sx, int sz, float y)
        {
            float r = Mathf.Lerp(foot, head, (y - y0) / (y1 - y0));
            return new Vector3(sx * r, y, cz + sz * r);
        }
        foreach (var (sx, sz) in c) Beam(root, Leg(sx, sz, y0), Leg(sx, sz, y1), thick, leg);
        for (int i = 0; i < fields; i++)
        {
            float a = Mathf.Lerp(first, y1, i / (float)fields), b = Mathf.Lerp(first, y1, (i + 1f) / fields);
            for (int s = 0; s < 4; s++)
            {
                var (ax, az) = c[s];
                var (bx, bz) = c[(s + 1) % 4];
                Beam(root, Leg(ax, az, a), Leg(bx, bz, a), thick * 0.62f, brace);
                Beam(root, Leg(ax, az, a), Leg(bx, bz, b), thick * 0.42f, brace);
                Beam(root, Leg(bx, bz, a), Leg(ax, az, b), thick * 0.38f, brace);
            }
        }
        Box(root, 2 * head + 0.36f, 0.16f, 2 * head + 0.36f, leg, new Vector3(0, y1 + 0.06f, cz));
        float axle = y1 + 0.16f + wheel;
        foreach (float x in new[] { -0.2f, 0.2f }) Box(root, 0.1f, wheel + 0.24f, 0.26f, leg, new Vector3(x, y1 + 0.13f + (wheel + 0.24f) / 2, cz));
        Cyl(root, wheel, wheel, 0.13f, Brass, new Vector3(0, axle, cz), new Vector3(0, 0, 90), 16);
        Cyl(root, 0.05f, 0.05f, 0.56f, Iron, new Vector3(0, axle, cz), new Vector3(0, 0, 90), 8);
        return axle;
    }

    /// <summary>What turns: the rod with its screw in the bore hole, the big gear and (driven by an engine) the pinion.</summary>
    static DrillMotion DrillRig(Node3D root, int tier, float cz, float hole, float top, float gear, bool pinion)
    {
        var motion = new DrillMotion { Name = "DrillMotion", Tier = tier, Position = new Vector3(0, 0, cz) };
        root.AddChild(motion);
        var rod = new Node3D { Name = "Rod" };
        motion.AddChild(rod);
        motion.Rod = rod;
        float r = 0.075f + 0.02f * tier;
        Cyl(rod, r, r, top - hole + 0.1f, Steel, new Vector3(0, (top + hole) / 2, 0), null, 8);
        int turns = 9 + 2 * tier;
        for (int i = 0; i < turns; i++)
            Box(rod, 0.62f + 0.1f * tier, 0.035f, 0.2f, tier == 0 ? Iron : Brass, new Vector3(0, hole + 0.12f + i * 0.12f, 0), new Vector3(14, i * 40, 0));
        Box(rod, 0.3f + 0.08f * tier, 0.26f, 0.3f + 0.08f * tier, Brass, new Vector3(0, top, 0));
        DrillGear(rod, 0.5f, 12, new Vector3(0, gear, 0));
        if (!pinion) return motion;
        motion.Pinion = DrillGear(motion, 0.3f, 7, new Vector3(0, gear, 0.89f));
        Cyl(motion.Pinion, 0.05f, 0.05f, gear - 0.5f, Iron, new Vector3(0, -(gear - 0.5f) / 2, 0), null, 8);
        return motion;
    }

    static Node3D DrillGear(Node3D parent, float r, int teeth, Vector3 pos)
    {
        var g = Group(parent, pos);
        Cyl(g, r, r, 0.12f, Brass, Vector3.Zero, null, 20);
        Cyl(g, r * 0.3f, r * 0.3f, 0.2f, Iron, Vector3.Zero, null, 10);
        for (int i = 0; i < teeth; i++)
        {
            float a = Mathf.Tau * i / teeth;
            Box(g, 0.14f, 0.09f, 0.09f, Brass, new Vector3(Mathf.Cos(a) * (r + 0.04f), 0, Mathf.Sin(a) * (r + 0.04f)), new Vector3(0, -Mathf.RadToDeg(a), 0));
        }
        return g;
    }

    /// <summary>Level 1: a low derrick, the capstan the gnomes push round, what came up beside it.</summary>
    static void DrillCamp(Node3D root, Random rng)
    {
        Cyl(root, 1.5f, 1.56f, 0.08f, Soil, new Vector3(0, 0.03f, 0), null, 14);
        foreach (int sx in new[] { -1, 1 })
        foreach (int sz in new[] { -1, 1 })
            Box(root, 0.36f, 0.3f, 0.36f, Stone, new Vector3(sx * 1.03f, 0.12f, sz * 1.03f), new Vector3(0, 12 * sx, 0));
        Cyl(root, 0.52f, 0.6f, 0.3f, Stone, new Vector3(0, 0.18f, 0), null, 12);
        Cyl(root, 0.38f, 0.38f, 0.04f, Dark, new Vector3(0, 0.33f, 0), null, 12);
        float axle = DrillTower(root, 0, 0.2f, 3.6f, 1.02f, 0.3f, 2.2f, 1, 0.15f, WoodDark, Wood, 0.2f);
        var rod = DrillRig(root, 0, 0, 0.32f, 2.95f, 1.95f, false).Rod;
        Cyl(rod, 0.17f, 0.17f, 0.3f, WoodDark, new Vector3(0, 1.62f, 0), null, 10);
        for (int i = 0; i < 2; i++) Box(rod, 1.3f, 0.08f, 0.08f, WoodLight, new Vector3(0, 1.57f + i * 0.1f, 0), new Vector3(0, i * 90, 0));
        Cyl(root, 0.025f, 0.025f, axle - 3.0f, Rope, new Vector3(0, (axle + 3.0f) / 2, 0), null, 6);
        Rocks(root, new Vector3(1.38f, 0.02f, -1.3f), 0.34f, 0.24f, 7, Masonry, rng);
        Crate(root, new Vector3(-1.4f, 0, -1.32f), 0.5f, 12);
        Logs(root, new Vector3(0, 0, 1.5f), 0, 3, 0.12f, 1.4f, rng);
    }

    /// <summary>Level 2: a tall derrick on a stone footing, turned by the engine in the house behind it.</summary>
    static void DrillWorks(Node3D root, Random rng)
    {
        const float cz = -0.5f;
        DrillFooting(root, 0.3f, rng);
        Cyl(root, 0.56f, 0.64f, 0.24f, Iron, new Vector3(0, 0.44f, cz), null, 16);
        Cyl(root, 0.42f, 0.42f, 0.04f, Dark, new Vector3(0, 0.56f, cz), null, 16);
        float axle = DrillTower(root, cz, 0.3f, 5.6f, 1.25f, 0.4f, 2.5f, 3, 0.18f, WoodDark, Iron, 0.27f);
        DrillRig(root, 1, cz, 0.56f, 4.6f, 2.2f, true);
        Cyl(root, 0.03f, 0.03f, axle - 4.65f, Rope, new Vector3(0, (axle + 4.65f) / 2, cz), null, 6);
        // The engine house at the back; its shaft drives the pinion.
        const float hx = -0.25f, hz = 1.32f, w = 3.0f, d = 1.0f, h = 1.75f;
        Box(root, 0.36f, 0.3f, 0.36f, Iron, new Vector3(0, 0.45f, cz + 0.89f));
        Box(root, 0.1f, 0.1f, 0.36f, Copper, new Vector3(0, 0.47f, 0.68f));
        Box(root, w, h, d, Wood, new Vector3(hx, 0.3f + h / 2, hz));
        for (int s = 0; s < 4; s++)
        {
            var f = Face(root, s, w, d, 0.3f, hx, hz);
            float fw = s % 2 == 0 ? w : d;
            BoardWall(f, fw, h, Boards, rng, 0.25f);
            Frame(f, fw, h, 0f, false, 0.16f);
            if (s == 0) Window(f, -1.05f, 1.0f, 0.42f, 0.5f);
            else if (s != 2) Window(f, 0, 1.0f, 0.42f, 0.5f);
            else Door(f, 0, 0, 0.6f, 1.3f, WoodDark, WoodLight);
        }
        var roof = Group(root, new Vector3(hx, 0, hz));
        Gable(roof, w, d, 0.3f + h, 0.75f, 0.14f, 0.12f, 3, 0.36f, 0.05f, RedTiles, Wood, WoodDark, rng);
        // Boiler and chimney beside the house.
        Cyl(root, 0.32f, 0.32f, 1.1f, Copper, new Vector3(1.58f, 0.85f, 1.35f), null, 16);
        Ball(root, 0.32f, Brass, new Vector3(1.58f, 1.4f, 1.35f), new Vector3(1, 0.7f, 1), 14);
        foreach (float y in new[] { 0.5f, 1.2f }) Cyl(root, 0.35f, 0.35f, 0.07f, Brass, new Vector3(1.58f, y, 1.35f), null, 16);
        Cyl(root, 0.13f, 0.16f, 3.0f, Iron, new Vector3(1.58f, 2.95f, 1.4f), null, 10);
        Cyl(root, 0.19f, 0.19f, 0.12f, Iron, new Vector3(1.58f, 4.4f, 1.4f), null, 10);
        Rocks(root, new Vector3(1.5f, 0.32f, -1.5f), 0.26f, 0.26f, 8, Masonry, rng);
        Crate(root, new Vector3(-1.52f, 0.31f, -1.52f), 0.46f, 8);
    }

    static void DrillFooting(Node3D root, float h, Random rng)
    {
        Box(root, 3.8f, h - 0.04f, 3.8f, Joint, new Vector3(0, (h - 0.04f) / 2, 0));
        for (int s = 0; s < 4; s++) StoneWall(Face(root, s, 3.8f, 3.8f, 0), 3.78f, h - 0.04f, Masonry, rng, h - 0.04f, 0.95f);
        for (int i = 0; i < 8; i++) Box(root, 3.66f, 0.08f, 0.44f, i % 2 == 0 ? Wood : WoodLight, new Vector3(0, h - 0.04f, -1.6f + i * 0.457f));
    }

    /// <summary>Level 3: an iron tower on stone piers over the bore hole, the engine hall behind it with two chimneys, coils that glow.</summary>
    static void DrillHall(Node3D root, Random rng)
    {
        const float cz = -0.62f, deck = 2.35f, px = 1.28f, pz = 0.98f;
        DrillFooting(root, 0.3f, rng);
        Cyl(root, 0.66f, 0.74f, 0.26f, Copper, new Vector3(0, 0.45f, cz), null, 18);
        Cyl(root, 0.5f, 0.5f, 0.04f, Dark, new Vector3(0, 0.58f, cz), null, 18);
        // Piers and the gallery they carry.
        foreach (float sx in new[] { -1f, 1f })
        foreach (float sz in new[] { -1f, 1f })
        {
            for (int i = 0; i < 5; i++)
                Box(root, i % 2 == 0 ? 0.62f : 0.56f, 0.4f, i % 2 == 0 ? 0.56f : 0.6f, i % 2 == 0 ? StoneLight : Stone, new Vector3(sx * px, 0.48f + i * 0.4f, cz + sz * pz));
            Beam(root, new Vector3(sx * (px - 0.24f), 1.75f, cz + sz * pz), new Vector3(sx * (px - 0.72f), deck - 0.1f, cz + sz * pz), 0.14f, Iron);
        }
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 3.3f, 0.26f, 0.62f, StoneLight, new Vector3(0, deck, cz + s * pz));
            Box(root, 0.7f, 0.25f, 1.5f, StoneLight, new Vector3(s * (px + 0.02f), deck, cz));
            // A brass rail round the gallery.
            for (int i = -3; i <= 3; i++) if (s < 0) Box(root, 0.06f, 0.5f, 0.06f, Iron, new Vector3(i * 0.52f, deck + 0.36f, cz - pz - 0.22f));
            for (int i = 0; i < 4; i++) Box(root, 0.06f, 0.5f, 0.06f, Iron, new Vector3(s * 1.56f, deck + 0.36f, cz - 0.62f + i * 0.5f));
            Box(root, 0.08f, 0.08f, 2.1f, Brass, new Vector3(s * 1.56f, deck + 0.63f, cz - 0.17f));
        }
        Box(root, 3.2f, 0.08f, 0.09f, Brass, new Vector3(0, deck + 0.635f, cz - pz - 0.22f));
        float axle = DrillTower(root, cz, deck + 0.1f, 7.7f, 0.98f, 0.42f, deck + 1.35f, 4, 0.2f, Iron, Copper, 0.36f);
        DrillRig(root, 2, cz, 0.58f, 6.6f, 2.95f, true);
        Cyl(root, 0.035f, 0.035f, axle - 6.65f, Rope, new Vector3(0, (axle + 6.65f) / 2, cz), null, 6);
        foreach (float y in new[] { 5.35f, 5.75f, 6.15f }) Ring(root, 0.27f, 0.36f, DrillGlow, new Vector3(0, y, cz), null, 18);
        foreach (float y in new[] { 5.35f, 6.15f }) // the rings hang on the tower
            foreach (float s in new[] { -1f, 1f }) Beam(root, new Vector3(s * 0.33f, y, cz), new Vector3(s * 0.7f, y, cz), 0.05f, Copper);
        // The engine hall: brick, two storeys, slate.
        const float w = 3.7f, d = 1.1f, hz = 1.33f, h = 3.0f;
        Box(root, 0.4f, 2.0f, 0.24f, Iron, new Vector3(0, 1.3f, 0.7f));
        Box(root, w, h, d, Bricks[0], new Vector3(0, 0.3f + h / 2, hz));
        for (int s = 0; s < 4; s++)
        {
            var f = Face(root, s, w, d, 0.3f, 0, hz);
            float fw = s % 2 == 0 ? w : d;
            StoneWall(f, fw - 0.1f, h, Bricks, rng, 0.33f, 0.45f);
            foreach (float x in new[] { -fw / 2, fw / 2 }) Box(f, 0.24f, h, 0.1f, StoneLight, new Vector3(x * (1 - 0.18f / fw), h / 2, 0f));
            Box(f, fw + 0.06f, 0.14f, 0.12f, StoneLight, new Vector3(0, h - 0.07f, 0.01f));
            if (s == 2)
            {
                Door(f, 0, 0, 0.8f, 1.6f, Red, StoneLight, true);
                foreach (float x in new[] { -1.15f, 1.15f }) Window(f, x, 1.6f, 0.6f, 1.5f);
            }
            else if (s != 0) Window(f, 0, 1.6f, 0.5f, 1.5f);
            else foreach (float x in new[] { -1.35f, 1.35f }) Window(f, x, 2.55f, 0.5f, 0.5f);
        }
        Gable(Group(root, new Vector3(0, 0, hz)), w, d, 0.3f + h, 0.95f, 0.1f, 0.14f, 3, 0.42f, 0.05f, Slate, Bricks[0], StoneLight, rng);
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.52f, 3.0f, 0.52f, Bricks[1], new Vector3(s * 1.3f, 4.6f, hz + 0.1f));
            Box(root, 0.64f, 0.14f, 0.64f, StoneLight, new Vector3(s * 1.3f, 6.1f, hz + 0.1f));
            Box(root, 0.34f, 0.1f, 0.34f, Dark, new Vector3(s * 1.3f, 6.18f, hz + 0.1f));
            // Coils on the front corners of the gallery.
            Cyl(root, 0.09f, 0.09f, 1.3f, Iron, new Vector3(s * 1.3f, deck + 0.75f, cz - pz + 0.08f), null, 10);
            for (int i = 0; i < 4; i++) Ring(root, 0.1f, 0.22f, Copper, new Vector3(s * 1.3f, deck + 0.4f + i * 0.22f, cz - pz + 0.08f), null, 12);
            Ball(root, 0.2f, DrillGlow, new Vector3(s * 1.3f, deck + 1.5f, cz - pz + 0.08f), null, 12);
        }
    }
}
