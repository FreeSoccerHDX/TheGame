using System;
using Godot;

namespace Gnomeworks.World;

// 0.48: second round of new looks: the wooden houses, the longhouse, the workshops' halls, the stable, the watchtower and the
// wooden gate. The workshop functions build the hall only; the machines, fires and lights stay in their own model classes.
static partial class Look48
{
    // ---------------------------------------------------------------- shared parts

    /// <summary>A wall of thickness <paramref name="t"/> behind a face (−z = outside).</summary>
    static void Slab(Node3D face, float w, float h, float t, Material m) => Box(face, w, h, t, m, new Vector3(0, h / 2, t / 2));

    /// <summary>A roof along X over a hall: eaves at (zf, ye) and (zb, ye), ridge at (zt, yt); solid gables, shingles, barge boards, ridge beam.</summary>
    static void HallRoof(Node3D root, float cx, float w, float over, float zf, float zt, float zb, float ye, float yt, int rowsF, int rowsB, float seg, float thick,
        StandardMaterial3D[] tones, Material gable, Material trim, Random rng)
    {
        Add(root, new PrismMesh { Size = new Vector3(zb - zf, yt - ye, w), LeftToRight = (zb - zt) / (zb - zf) }, gable, new Vector3(cx, (ye + yt) / 2, (zf + zb) / 2), new Vector3(0, 90, 0));
        HalfRoof(root, cx, w + 2 * over, zf, ye, zt, yt, rowsF, seg, thick, tones, trim, rng);
        HalfRoof(root, cx, w + 2 * over, zb, ye, zt, yt, rowsB, seg, thick, tones, trim, rng);
        Box(root, w + 2 * over + 0.14f, 0.12f, 0.15f, trim, new Vector3(cx, yt + thick * 0.9f, zt));
    }

    /// <summary>One side of a roof with its barge boards.</summary>
    static void HalfRoof(Node3D root, float cx, float width, float ze, float ye, float zt, float yt, int rows, float seg, float thick, StandardMaterial3D[] tones, Material trim, Random rng)
    {
        Shakes(root, new Vector3(cx, ye, ze), new Vector3(cx, yt, zt), width, rows, seg, thick, tones, rng);
        foreach (float s in new[] { -1f, 1f })
        {
            float x = cx + s * (width / 2 + 0.025f + (ze < zt ? 0.01f : 0f));
            Beam(root, new Vector3(x, ye + 0.02f, ze), new Vector3(x, yt + 0.02f, zt), 0.08f, trim, 0.06f);
        }
    }

    /// <summary>Walls of round logs crossing at the corners, cut ends lighter.</summary>
    static void LogWalls(Node3D root, float w, float d, float y, float h, int rows, float over, Random rng)
    {
        float r = h / rows * 0.52f, step = h / rows;
        Box(root, w - r, h, d - r, WoodDark, new Vector3(0, y + h / 2, 0));
        for (int i = 0; i < rows; i++)
        foreach (float s in new[] { -1f, 1f })
        {
            var a = new Vector3(0, y + step * (i + 0.5f), s * d / 2);
            Cyl(root, r, r, w + over, Pick(rng, Bark), a, new Vector3(0, 0, 90), 8);
            Cyl(root, r * 0.78f, r * 0.78f, w + over + 0.03f, Cut, a, new Vector3(0, 0, 90), 8);
            if (i == rows - 1) continue;
            var b = new Vector3(s * w / 2, y + step * (i + 1f), 0);
            Cyl(root, r, r, d + over, Pick(rng, Bark), b, new Vector3(90, 0, 0), 8);
            Cyl(root, r * 0.78f, r * 0.78f, d + over + 0.03f, Cut, b, new Vector3(90, 0, 0), 8);
        }
    }

    /// <summary>A box of flowers under a window.</summary>
    static void FlowerBox(Node3D face, float x, float y, float w, Material flower)
    {
        Box(face, w, 0.13f, 0.17f, Wood, new Vector3(x, y, -0.15f));
        int n = Mathf.RoundToInt(w / 0.13f);
        for (int i = 0; i < n; i++)
        {
            float at = x - w / 2 + (i + 0.5f) * w / n;
            Ball(face, 0.075f, i % 2 == 0 ? Leaf : LeafLight, new Vector3(at, y + 0.08f, -0.15f), null, 6);
            Ball(face, 0.04f, i % 3 == 2 ? Cream : flower, new Vector3(at, y + 0.15f, -0.17f - i % 2 * 0.03f), null, 5);
        }
    }

    /// <summary>A round shield with a boss on a wall face.</summary>
    static void RoundShield(Node3D face, float x, float y, float r, Material field, float z = -0.1f)
    {
        Cyl(face, r, r, 0.05f, field, new Vector3(x, y, z), new Vector3(90, 0, 0), 14);
        Box(face, r * 0.35f, r * 0.35f, 0.13f, WoodDark, new Vector3(x, y, z + 0.075f)); // 0.52.1: held by the wall
        Box(face, r * 0.4f, r * 1.8f, 0.02f, Cream, new Vector3(x, y, z - 0.024f));
        Ring(face, r * 0.88f, r * 1.1f, Iron, new Vector3(x, y, z - 0.012f), new Vector3(90, 0, 0), 14);
        Ball(face, r * 0.28f, Brass, new Vector3(x, y, z - 0.035f), null, 7);
    }

    /// <summary>A little gable roof standing out of a wall or roof towards the front (its ridge along Z).</summary>
    static void FrontGable(Node3D root, float x, float z, float depth, float width, float top, float rise, int rows, float seg, StandardMaterial3D[] tones, Material gable, Material trim, Random rng) =>
        Gable(Group(root, new Vector3(x, 0, z), 90), depth, width, top, rise, 0.06f, 0.12f, rows, seg, 0.05f, tones, gable, trim, rng);

    // ---------------------------------------------------------------- halls of the workshops

    /// <summary>The stable's boxes along the back (5 × 4); StableModels adds the horse, hay, trough and paddock.</summary>
    public static Node3D StableHall()
    {
        var root = new Node3D();
        var rng = Start(519);
        const float h = 2.24f, y = 0.1f, x0 = 2.42f, zb = 1.9f, zf = 0.1f;
        StoneBody(root, 4.9f, y, 1.96f, 0f, Masonry, rng, 0, 0.94f, 0.1f, false);
        StandardMaterial3D[] barn = { C(0.52f, 0.22f, 0.15f), C(0.58f, 0.26f, 0.17f), C(0.47f, 0.19f, 0.13f) };
        void Wall(Vector3 at, float yaw, float w)
        {
            var face = Group(root, at, yaw);
            Slab(face, w, h, 0.1f, barn[2]);
            BoardWall(face, w, h, barn, rng, 0.2f);
            StoneWall(Group(face, new Vector3(0, 0, -0.045f)), w, 0.4f, Masonry, rng, 0.2f, 1f);
            Box(face, w, 0.1f, 0.05f, Cream, new Vector3(0, 1.3f, -0.05f));
        }
        Wall(new Vector3(0, y, zb), 180, 4.84f);
        Wall(new Vector3(-x0, y, 1.0f), 90, 1.8f);
        Wall(new Vector3(x0, y, 1.0f), -90, 1.8f);
        foreach (float x in new[] { -x0, x0 }) Box(root, 0.15f, h, 0.15f, Cream, new Vector3(x, y + h / 2, zb));
        foreach (float x in new[] { -2.36f, -0.8f, 0.8f, 2.36f })
        {
            Box(root, 0.17f, h, 0.17f, Cream, new Vector3(x, y + h / 2, zf));
            if (Mathf.Abs(x) < 1) Box(root, 0.08f, 1.3f, 1.6f, Boards[1], new Vector3(x, 0.76f, 1.0f));
            foreach (float s in new[] { -1f, 1f })
                if (Mathf.Abs(x + s) < 2.4f) Beam(root, new Vector3(x + s * 0.05f, 1.86f, zf), new Vector3(x + s * 0.4f, 2.2f, zf), 0.08f, Cream);
        }
        foreach (float x in new[] { -1.58f, 0f, 1.58f }) // half doors with a white cross
        {
            var door = Group(root, new Vector3(x, 0.14f, zf - 0.02f));
            Slab(door, 1.38f, 0.92f, 0.04f, barn[2]);
            foreach (float at in new[] { 0.2f, 0.72f }) Box(door, 1.5f, 0.06f, 0.03f, Iron, new Vector3(0, at, 0.025f)); // 0.52.1: hinges to the posts
            BoardWall(door, 1.38f, 0.92f, barn, rng, 0.23f);
            foreach (float at in new[] { 0.06f, 0.86f }) Box(door, 1.38f, 0.1f, 0.05f, Cream, new Vector3(0, at, -0.05f));
            foreach (float s in new[] { -1f, 1f })
            {
                Box(door, 0.1f, 0.92f, 0.055f, Cream, new Vector3(s * 0.64f, 0.46f, -0.05f));
                Beam(door, new Vector3(-s * 0.58f, 0.1f, -0.045f - s * 0.006f), new Vector3(s * 0.58f, 0.82f, -0.045f - s * 0.006f), 0.08f, Cream, 0.04f);
            }
        }
        // Low roof falling to the front, a loft hatch with a hoist and a lantern turret with a golden horseshoe.
        const float ef = -0.36f, et = 2.14f, ye = 2.3f, yt = 2.98f;
        Add(root, new PrismMesh { Size = new Vector3(et - ef, yt - ye, 4.86f), LeftToRight = 0f }, barn[0], new Vector3(0, (ye + yt) / 2, (ef + et) / 2), new Vector3(0, 90, 0));
        HalfRoof(root, 0, 5.1f, ef, ye, et, yt, 6, 0.38f, 0.06f, Bark, Cream, rng);
        Box(root, 5.2f, 0.12f, 0.12f, Cream, new Vector3(0, yt + 0.04f, et));
        Box(root, 0.62f, 0.62f, 0.62f, barn[1], new Vector3(0, 3.0f, 1.0f));
        for (int s = 0; s < 4; s++)
        {
            var face = Face(root, s, 0.62f, 0.62f, 2.82f, 0, 1.0f);
            for (int i = 0; i < 3; i++) Box(face, 0.4f, 0.045f, 0.04f, Cream, new Vector3(0, 0.16f + i * 0.09f, -0.012f), new Vector3(-20, 0, 0));
        }
        foreach (float x in new[] { -0.31f, 0.31f })
        foreach (float z in new[] { 0.69f, 1.31f }) Box(root, 0.08f, 0.6f, 0.08f, Cream, new Vector3(x, 3.0f, z));
        Spire(root, new Vector3(0, 3.28f, 1.0f), 0.62f, 0.03f, 0.46f, 3, 4, Bark);
        Ball(root, 0.055f, Brass, new Vector3(0, 3.78f, 1.0f), null, 7);
        for (int i = 0; i < 7; i++) // horseshoe over the middle box
        {
            float a = Mathf.Pi * (0.85f + i * 1.3f / 6f);
            Box(root, 0.05f, 0.085f, 0.035f, Brass, new Vector3(Mathf.Cos(a) * 0.14f, 2.2f - Mathf.Sin(a + Mathf.Pi) * 0.14f, -0.02f), new Vector3(0, 0, Mathf.RadToDeg(a)));
        }
        Barrel(root, new Vector3(-2.12f, 0.02f, -0.28f), 0.16f, 0.42f, Water);
        foreach (float x in new[] { -0.8f, 0.8f }) Lantern(root, new Vector3(x, 1.7f, -0.06f), 1.1f);
        return root;
    }

    // ---------------------------------------------------------------- wooden defence

    /// <summary>Posts, lintel and roof of the wooden gate (3 m wide); DefenseModels adds the two leaves.</summary>
    public static Node3D GateFrame()
    {
        var root = new Node3D();
        var rng = Start(521);
        foreach (float s in new[] { -1f, 1f })
        {
            float x = s * 1.36f;
            Cyl(root, 0.19f, 0.22f, 3.2f, Bark[s < 0 ? 0 : 1], new Vector3(x, 0.93f, 0), null, 9);
            Cyl(root, 0.01f, 0.19f, 0.34f, Cut, new Vector3(x, 2.7f, 0), null, 9);
            foreach (float at in new[] { 0.35f, 1.9f }) Cyl(root, 0.235f, 0.235f, 0.1f, Iron, new Vector3(x, at, 0), null, 12);
            Cyl(root, 0.24f, 0.24f, 0.2f, Rope, new Vector3(x, 2.27f, 0), null, 10);
            Box(root, 0.3f, 0.5f, 0.6f, Stone, new Vector3(x + s * 0.04f, 0.0f, 0));
            RoundShield(Group(root, new Vector3(x, 1.25f, -0.22f)), 0, 0, 0.2f, s < 0 ? Red : Gold, -0.02f);
            Lantern(root, new Vector3(s * 1.08f, 2.02f, -0.24f), 1.1f);
        }
        Box(root, 2.96f, 0.2f, 0.28f, WoodDark, new Vector3(0, 2.32f, 0));
        Box(root, 2.5f, 0.08f, 0.34f, WoodLight, new Vector3(0, 2.26f, 0));
        foreach (float x in new[] { -0.85f, 0f, 0.85f }) Box(root, 0.1f, 0.12f, 0.72f, Wood, new Vector3(x, 2.44f, 0));
        Gable(root, 2.3f, 0.5f, 2.48f, 0.3f, 0.08f, 0.1f, 2, 0.26f, 0.045f, Bark, Boards[0], WoodDark, rng);
        return root;
    }

    /// <summary>One leaf of the wooden gate hanging at its pivot, reaching along <paramref name="dir"/>; iron bands and studs on both sides.</summary>
    public static void GateLeaf(Node3D pivot, float dir)
    {
        for (int i = 0; i < 5; i++)
            Box(pivot, 0.222f, 2.0f - i % 2 * 0.06f, 0.1f, Boards[(i * 2 + (dir > 0 ? 0 : 1)) % Boards.Length], new Vector3(dir * (0.12f + i * 0.235f), 1.08f, i % 2 * 0.008f));
        foreach (float y in new[] { 0.48f, 1.68f })
        {
            Box(pivot, 1.14f, 0.11f, 0.15f, Iron, new Vector3(dir * 0.59f, y, 0.004f));
            for (int i = 0; i < 5; i++)
            foreach (float z in new[] { -0.075f, 0.083f }) Box(pivot, 0.045f, 0.045f, 0.03f, Steel, new Vector3(dir * (0.12f + i * 0.235f), y, z), new Vector3(0, 0, 45));
        }
        foreach (float z in new[] { -0.075f, 0.085f }) Beam(pivot, new Vector3(dir * 0.1f, 0.56f, z), new Vector3(dir * 1.08f, 1.6f, z), 0.1f, WoodDark, 0.05f);
        Box(pivot, 0.09f, 0.2f, 0.19f, Brass, new Vector3(dir * 1.06f, 1.08f, 0.004f));
    }
}
