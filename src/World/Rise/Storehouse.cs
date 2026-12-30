using System;
using Godot;

namespace Gnomeworks.World;

// The storehouse on 4 × 4. "Lagerplatz" (Store) decides which hall stands there: a shed, a wide barn, a half-timbered storey on
// stone, a tall granary with two silos, a brick warehouse with a stepped gable and a tower. "Laden" (Speed) owns the front
// right corner (x > 0.1, z < -0.85): a plain gate, a hoisting porch over a ramp, a treadwheel crane on a platform.
// Every hall has its front wall at StoreFront, its floor at StoreFloor and a gate at StoreGate, so both lines fit together.
static partial class Look48
{
    /// <summary>0.52.1: the model for every look. Its model number is 933.</summary>
    static Func<Look, Node3D> StorehouseRise => StorehouseLevels;

    const float StoreFront = -0.85f, StoreFloor = 0.3f, StoreGate = 0.75f, StoreDoor = -0.3f;

    static Node3D StorehouseLevels(Look k)
    {
        var root = new Node3D();
        var rng = Start(933);
        int size = Mathf.Clamp(k.Store, 0, 4), load = Mathf.Clamp(k.Speed, 0, 2);
        StoreYard(root, size, load, rng);
        switch (size)
        {
            case 0: StoreShed(root, rng); break;
            case 1: StoreBarn(root, rng); break;
            case 2: StoreTwoStoreys(root, rng); break;
            case 3: StoreGranary(root, rng); break;
            default: StoreWarehouse(root, rng); break;
        }
        // The people's door with its steps, the sign in front of it.
        var front = Group(root, new Vector3(0, StoreFloor, StoreFront));
        Door(front, StoreDoor, 0, 0.5f, 0.98f, size >= 3 ? C(0.27f, 0.42f, 0.36f) : Boards[2], size >= 3 ? StoneLight : WoodDark);
        Box(root, 0.66f, 0.29f, 0.26f, StoneLight, new Vector3(StoreDoor - 0.03f, 0.145f, StoreFront - 0.12f));
        Box(root, 0.6f, 0.15f, 0.26f, Stone, new Vector3(StoreDoor - 0.03f, 0.075f, StoreFront - 0.36f));
        StoreSign(root, new Vector3(-0.7f, 0, -1.78f));
        // The gate: closed and plain, or slid half open with the dark hall behind it.
        if (load == 0)
        {
            Door(front, StoreGate, 0, 0.94f, 1.0f, WoodLight, WoodDark);
            Box(root, 1.1f, 0.16f, 0.36f, Stone, new Vector3(StoreGate, 0.08f, StoreFront - 0.2f));
        }
        else
        {
            Box(front, 0.96f, 1.0f, 0.05f, Dark, new Vector3(StoreGate, 0.5f, -0.03f));
            foreach (float s in new[] { -1f, 1f }) Box(front, 0.09f, 1.02f, 0.12f, WoodDark, new Vector3(StoreGate + s * 0.512f, 0.51f, -0.04f));
            Box(front, 1.2f, 0.08f, 0.14f, Iron, new Vector3(StoreGate, 1.05f, -0.06f));
            for (int i = 0; i < 3; i++) Box(front, 0.15f, 0.96f, 0.05f, i == 1 ? Wood : WoodLight, new Vector3(StoreGate + 0.08f + i * 0.155f, 0.52f, -0.09f - i % 2 * 0.01f));
        }
        if (load == 1) StorePorch(root, size, rng);
        if (load == 2) StoreCrane(root, rng);
        return root;
    }

    // ---------------------------------------------------------------- the halls

    static void StoreYard(Node3D root, int size, int load, Random rng)
    {
        Box(root, 3.92f, 0.06f, 3.92f, size >= 3 ? StoneDark : Soil, new Vector3(0, 0.03f, 0));
        if (size >= 3)
            for (int i = 0; i < 12; i++) // paving in the yard, as far as no platform covers it
                if (load < 2 || i % 4 == 0)
                    Box(root, 0.6f, 0.03f, 0.3f, Pick(rng, Masonry), new Vector3(-0.42f + i % 4 * 0.66f - i / 4 % 2 * 0.2f, 0.062f + R(rng, 0, 0.008f), -1.8f + i / 4 * 0.33f));
        if (size == 0)
        {
            // A fence round the empty rest of the plot.
            void Rail(Vector3 a, Vector3 b, int posts)
            {
                for (int i = 0; i <= posts; i++) Box(root, 0.1f, 0.62f, 0.1f, WoodDark, a.Lerp(b, i / (float)posts) + new Vector3(0, 0.31f, 0));
                foreach (float y in new[] { 0.28f, 0.5f }) Beam(root, a + new Vector3(0, y, 0), b + new Vector3(0, y, 0), 0.06f, Wood);
            }
            Rail(new Vector3(-1.88f, 0, 1.88f), new Vector3(1.88f, 0, 1.88f), 4);
            Rail(new Vector3(-1.88f, 0, 1.88f), new Vector3(-1.88f, 0, -1.1f), 3);
            Logs(root, new Vector3(-1.42f, 0.06f, 0.55f), 0, 3, 0.125f, 1.5f, rng);
            Barrel(root, new Vector3(1.8f, 0.06f, 0.1f), 0.18f, 0.5f);
        }
        if (size > 2) return;
        // Goods that found no room inside.
        Crate(root, new Vector3(-1.55f, 0.06f, -1.3f), 0.5f, 6);
        Crate(root, new Vector3(-1.53f, 0.56f, -1.3f), 0.38f, -14);
        Barrel(root, new Vector3(-1.08f, 0.06f, -1.2f), 0.19f, 0.54f);
        Sack(root, new Vector3(-1.2f, 0.06f, -1.68f), 0.17f, Rope);
        Sack(root, new Vector3(-1.62f, 0.06f, -1.74f), 0.15f, Thatch[1]);
    }

    /// <summary>The tied sack in an iron wreath, on a post.</summary>
    static void StoreSign(Node3D root, Vector3 foot)
    {
        Box(root, 0.1f, 1.5f, 0.1f, WoodDark, foot + new Vector3(0, 0.75f, 0));
        var sign = Group(root, foot + new Vector3(0, 1.3f, -0.07f));
        Cyl(sign, 0.25f, 0.25f, 0.05f, WoodLight, Vector3.Zero, new Vector3(90, 0, 0), 16);
        Ring(sign, 0.22f, 0.28f, Iron, new Vector3(0, 0, -0.012f), new Vector3(90, 0, 0), 16);
        Ball(sign, 0.13f, Thatch[1], new Vector3(0, -0.04f, -0.03f), new Vector3(1f, 1f, 0.3f));
        Cyl(sign, 0.065f, 0.035f, 0.07f, Thatch[1], new Vector3(0, 0.11f, -0.035f), null, 7);
        Box(sign, 0.09f, 0.025f, 0.05f, Red, new Vector3(0, 0.08f, -0.05f));
    }

    /// <summary>Boarded walls between corner posts on a stone plinth.</summary>
    static void StoreBoards(Node3D root, float x, float z, float w, float d, float top, Random rng)
    {
        Box(root, w + 0.1f, StoreFloor, d + 0.1f, Stone, new Vector3(x, StoreFloor / 2, z));
        for (int s = 0; s < 4; s++) StoneWall(Face(root, s, w + 0.1f, d + 0.1f, 0.03f, x, z), (s % 2 == 0 ? w : d) + 0.06f, StoreFloor - 0.05f, Masonry, rng, 0.13f, 0.9f);
        Box(root, w, top - StoreFloor, d, Boards[2], new Vector3(x, (top + StoreFloor) / 2, z));
        for (int s = 0; s < 4; s++) BoardWall(Face(root, s, w, d, StoreFloor, x, z), s % 2 == 0 ? w : d, top - StoreFloor, Boards, rng, 0.24f);
        foreach (float a in new[] { -1f, 1f })
        foreach (float b in new[] { -1f, 1f })
            Box(root, 0.15f, top - StoreFloor, 0.15f, WoodDark, new Vector3(x + a * w / 2, (top + StoreFloor) / 2, z + b * d / 2));
    }

    /// <summary>0: a low shed on two thirds of the plot.</summary>
    static void StoreShed(Node3D root, Random rng)
    {
        const float x = 0.3f, w = 2.5f, d = 1.95f, z = StoreFront + d / 2, top = 1.45f;
        StoreBoards(root, x, z, w, d, top, rng);
        Gable(Group(root, new Vector3(x, 0, z)), w, d, top, 0.62f, 0.16f, 0.16f, 5, 0.36f, 0.06f, Bark[..], Boards[3], WoodDark, rng);
    }

    /// <summary>1: a barn over the whole width under a broken (gambrel) roof.</summary>
    static void StoreBarn(Node3D root, Random rng)
    {
        const float w = 3.64f, d = 2.62f, z = StoreFront + d / 2, top = 1.6f, half = d / 2 + 0.08f, knee = 0.84f, low = 0.92f, high = 0.5f;
        StoreBoards(root, 0, z, w, d, top, rng);
        var roof = Group(root, new Vector3(0, top, z));
        // Gables: a block, two half gables beside it, a gable on top.
        Box(roof, w, low, knee * 2, Boards[3], new Vector3(0, low / 2, 0));
        Add(roof, new PrismMesh { Size = new Vector3(knee * 2, high, w) }, Boards[3], new Vector3(0, low + high / 2, 0), new Vector3(0, 90, 0));
        foreach (float s in new[] { -1f, 1f })
        {
            Add(roof, new PrismMesh { Size = new Vector3(half - knee, low, w - 0.01f), LeftToRight = s > 0 ? 1f : 0f }, Boards[3], new Vector3(0, low / 2, s * (half + knee) / 2), new Vector3(0, 90, 0));
            const float slope = low / (half - knee), over = 0.12f;
            Shakes(roof, new Vector3(0, -over * slope, s * (half + over)), new Vector3(0, low, s * knee), w + 0.3f, 5, 0.42f, 0.07f, Thatch, rng);
            Shakes(roof, new Vector3(0, low - 0.03f, s * (knee + 0.06f)), new Vector3(0, low + high, 0), w + 0.36f, 4, 0.42f, 0.07f, Thatch, rng);
            foreach (float x in new[] { -1f, 1f })
            {
                Beam(roof, new Vector3(x * (w / 2 + 0.17f), -over * slope, s * (half + over)), new Vector3(x * (w / 2 + 0.17f), low + 0.03f, s * knee), 0.07f, Cream, 0.06f);
                Beam(roof, new Vector3(x * (w / 2 + 0.2f), low, s * (knee + 0.05f)), new Vector3(x * (w / 2 + 0.2f + s * 0.008f), low + high + 0.02f, 0), 0.07f, Cream, 0.06f);
            }
            // A loft hatch in each gable.
            var gable = Face(root, s > 0 ? 1 : 3, w, d, top, 0, z);
            Door(gable, 0, 0.12f, 0.6f, 0.62f, WoodLight, Cream);
            foreach (float a in new[] { -1f, 1f }) Window(Face(root, s > 0 ? 1 : 3, w, d, 0, 0, z), a * 0.7f, 1.0f, 0.34f, 0.36f);
        }
        Box(roof, w + 0.46f, 0.1f, 0.13f, WoodDark, new Vector3(0, low + high + 0.055f, 0));
        Window(Group(root, new Vector3(0, 0, StoreFront)), -1.15f, 1.0f, 0.4f, 0.4f);
        foreach (float a in new[] { -1f, 1f }) Window(Face(root, 2, w, d, 0, 0, z), a, 1.0f, 0.4f, 0.4f);
    }

    /// <summary>2: a half-timbered storey over a stone ground floor.</summary>
    static void StoreTwoStoreys(Node3D root, Random rng)
    {
        const float w = 3.6f, d = 2.6f, z = StoreFront + d / 2, mid = 1.72f, top = 2.95f, uw = 3.72f, ud = 2.76f;
        StoneBody(root, w, mid, d, 0, Masonry, rng, 0, z, 0.22f);
        StoreTimber(root, 0, z, uw, ud, mid, top, 4, 3, rng);
        Gable(Group(root, new Vector3(0, 0, z)), uw, ud, top, 1.15f, 0.14f, 0.12f, 6, 0.4f, 0.06f, RedTiles, Plaster, WoodDark, rng);
        var front = Group(root, new Vector3(0, 0, z - ud / 2));
        Door(front, StoreGate, mid + 0.14f, 0.7f, 0.86f, WoodLight, WoodDark); // the upper hatch
        foreach (float x in new[] { -1.35f, -0.45f }) Window(front, x, 2.36f, 0.4f, 0.52f, Red);
        Window(Group(root, new Vector3(0, 0, StoreFront)), -1.2f, 1.05f, 0.42f, 0.44f);
        foreach (float x in new[] { -1.35f, -0.45f, 0.45f, 1.35f }) StoreWindow(Face(root, 2, uw, ud, 0, 0, z), x, 2.36f, 0.4f, 0.52f);
        foreach (int s in new[] { 1, 3 })
        {
            var side = Face(root, s, uw, ud, 0, 0, z);
            foreach (float x in new[] { -0.62f, 0.62f }) Window(side, x, 2.36f, 0.38f, 0.5f);
            Window(side, 0, 3.42f, 0.34f, 0.4f);
        }
    }

    /// <summary>A plastered storey with its frame: posts every bay, sill, rail and top beam.</summary>
    static void StoreTimber(Node3D root, float x, float z, float w, float d, float low, float top, int bays, int sideBays, Random rng)
    {
        float h = top - low;
        Box(root, w, h - 0.03f, d, Plaster, new Vector3(x, low + h / 2, z));
        for (int s = 0; s < 4; s++)
        {
            float wide = s % 2 == 0 ? w : d;
            var face = Face(root, s, w, d, low, x, z);
            Frame(face, wide, h, 0, false, 0.13f);
            int n = s % 2 == 0 ? bays : sideBays;
            for (int i = 1; i < n; i++) Box(face, 0.1f, h - 0.2f, 0.1f, WoodDark, new Vector3(-wide / 2 + i * wide / n, h / 2, 0.024f));
        }
    }

    /// <summary>A roof that leans with its high side against a wall at +X; walls stand from x0 to x1.</summary>
    static void StoreLeanTo(Node3D root, float x0, float x1, float z0, float z1, float low, float high, Material fill, StandardMaterial3D[] tones, Random rng)
    {
        float w = z1 - z0, d = x1 - x0, slope = (high - low) / d;
        var n = Group(root, new Vector3((x0 + x1) / 2, 0, (z0 + z1) / 2), 90);
        Add(n, new PrismMesh { Size = new Vector3(d, high - low, w), LeftToRight = 0f }, fill, new Vector3(0, (low + high) / 2, 0), new Vector3(0, 90, 0));
        Shakes(n, new Vector3(0, low - 0.12f * slope + 0.02f, -d / 2 - 0.12f), new Vector3(0, high + 0.02f, d / 2), w + 0.12f, 4, 0.36f, 0.06f, tones, rng);
    }

    /// <summary>3: a tall granary of three floors; two silos and a lean-to stand at its side.</summary>
    static void StoreGranary(Node3D root, Random rng)
    {
        const float x0 = -0.76f, x1 = 1.88f, w = x1 - x0, x = (x0 + x1) / 2, d = 2.65f, z = StoreFront + d / 2, mid = 1.6f, top = 3.5f;
        StoneBody(root, w, mid, d, 0, Masonry, rng, x, z, 0.22f);
        StoreTimber(root, x, z, w + 0.08f, d + 0.12f, mid, 2.56f, 3, 3, rng);
        StoreTimber(root, x, z, w + 0.1f, d + 0.14f, 2.56f, top, 3, 3, rng);
        Gable(Group(root, new Vector3(x, 0, z)), w + 0.06f, d + 0.12f, top, 1.15f, 0.06f, 0.12f, 6, 0.4f, 0.06f, Slate, Plaster, WoodDark, rng);
        var front = Group(root, new Vector3(0, 0, z - d / 2 - 0.07f));
        foreach (float y in new[] { mid + 0.12f, 2.68f })
        {
            Door(front, x, y, 0.62f, 0.7f, WoodLight, WoodDark);
            foreach (float s in new[] { -0.88f, 0.88f }) Window(front, x + s, y + 0.4f, 0.36f, 0.42f);
        }
        foreach (int s in new[] { 1, 3 })
            foreach (float a in new[] { -0.88f, 0f, 0.88f })
                if (s == 1 || a < 0.5f) Window(Face(root, s, w + 0.1f, d, 0, x, z), a, 3.06f, 0.34f, 0.42f); // a silo stands before the last one
        foreach (float a in new[] { -0.88f, 0f, 0.88f })
        foreach (float y in new[] { 2.08f, 3.02f }) StoreWindow(Face(root, 2, w, d + 0.13f, 0, x, z), a, y, 0.34f, 0.42f);
        // The silos: staves in iron hoops on a stone foot, tied to the hall; a chute at the foot, a walk from top to top.
        const float sx = -1.42f, r = 0.5f;
        foreach (float sz in new[] { -1.38f, -0.3f })
        {
            Cyl(root, r + 0.03f, r + 0.05f, 0.4f, Stone, new Vector3(sx, 0.2f, sz), null, 14);
            Cyl(root, r, r, 3.4f, Cream, new Vector3(sx, 2.05f, sz), null, 14);
            for (int i = 0; i < 6; i++) Cyl(root, r + 0.025f, r + 0.025f, 0.07f, Iron, new Vector3(sx, 0.7f + i * 0.58f, sz), null, 14);
            Spire(root, new Vector3(sx, 3.74f, sz), r + 0.1f, 0.06f, 0.72f, 4, 14, Teal);
            Ball(root, 0.07f, Brass, new Vector3(sx, 4.5f, sz), null, 7);
        }
        foreach (float y in new[] { 1.4f, 3.2f }) Box(root, 0.5f, 0.1f, 0.14f, Iron, new Vector3(-0.92f, y, -0.3f));
        Box(root, 0.2f, 0.1f, 0.5f, Iron, new Vector3(sx, 3.2f, -0.84f));
        Box(root, 0.2f, 0.1f, 0.5f, Iron, new Vector3(sx, 1.4f, -0.84f));
        Box(root, 0.24f, 0.26f, 0.12f, Iron, new Vector3(sx, 0.72f, -1.38f - r - 0.02f));
        StoneBody(root, 1.1f, 1.5f, 1.45f, 0, Masonry, rng, -1.33f, 1.07f, 0.24f, false);
        StoreLeanTo(root, -1.88f, -0.78f, 0.35f, 1.79f, 1.5f, 2.1f, Boards[2], Slate, rng);
        Window(Face(root, 3, 1.1f, 1.45f, 0, -1.33f, 1.07f), 0, 0.95f, 0.5f, 0.44f);
    }

    /// <summary>4: a brick warehouse with stepped gables, a stone tower and a side wing.</summary>
    static void StoreWarehouse(Node3D root, Random rng)
    {
        const float x0 = -0.76f, x1 = 1.88f, w = x1 - x0, x = (x0 + x1) / 2, d = 2.7f, z = StoreFront + d / 2, mid = 1.6f, top = 3.75f, rise = 1.55f;
        StoneBody(root, w, mid, d, 0, Masonry, rng, x, z, 0.32f);
        Box(root, w - 0.06f, top - mid, d - 0.06f, Bricks[1], new Vector3(x, (mid + top) / 2, z));
        foreach (float y in new[] { mid, 2.68f, top }) Box(root, w + 0.08f, 0.12f, d + 0.08f, StoneLight, new Vector3(x, y, z));
        foreach (float a in new[] { -1f, 1f })
        foreach (float b in new[] { -1f, 1f }) Box(root, 0.24f, top - mid, 0.24f, StoneLight, new Vector3(x + a * (w / 2 - 0.1f), (mid + top) / 2, z + b * (d / 2 - 0.1f)));
        FrontGable(root, x, z, d - 0.3f, w - 0.1f, top, rise, 7, 0.42f, Slate, Bricks[1], WoodDark, rng);
        foreach (float s in new[] { -1f, 1f })
        {
            const int n = 5;
            float at = z + s * (d / 2 - 0.1f);
            for (int i = 0; i < n; i++)
            {
                float half = w / 2 * (1f - i / (float)n) + 0.03f, low = top + 0.04f + i * rise / n, h = rise / n;
                if (i == n - 1) h += 0.12f;
                Box(root, half * 2, h, 0.22f, Bricks[i % 2 * 2], new Vector3(x, low + h / 2, at));
                foreach (float a in new[] { -1f, 1f }) Box(root, w / 2 / n + 0.08f, 0.07f, 0.3f, StoneLight, new Vector3(x + a * (half - w / 4 / n), low + h + 0.02f, at));
            }
            var face = Face(root, s < 0 ? 0 : 2, w, d - 0.02f, 0, x, z);
            RoundWindow(face, 0, top + 0.85f, 0.2f, StoneLight);
            foreach (float y in new[] { mid + 0.14f, 2.82f })
            {
                Door(face, 0, y, 0.64f, 0.78f, C(0.27f, 0.42f, 0.36f), StoneLight, false);
                foreach (float a in new[] { -0.84f, 0.84f }) StoreWindow(face, a, y + 0.42f, 0.4f, 0.56f);
            }
            // A hoist beam over the hatches, out of the gable.
            Box(root, 0.12f, 0.12f, 0.42f, WoodDark, new Vector3(x, top + 0.4f, z + s * (d / 2 + 0.12f)));
        }
        var right = Face(root, 1, w, d, 0, x, z);
        foreach (float a in new[] { -0.8f, 0f, 0.8f })
        {
            StoreWindow(right, a, 0.95f, 0.4f, 0.5f);
            foreach (float y in new[] { 2.16f, 3.24f }) StoreWindow(right, a, y, 0.4f, 0.56f);
        }
        Cupola(root, new Vector3(x, top + rise, z + 0.1f), 0.8f, CopperTiles, StoneLight);
        // The wing in front of the left wall.
        const float wx = -1.33f;
        StoneBody(root, 1.1f, 2.35f, 2.5f, 0, Masonry, rng, wx, 0.55f, 0.4f, false);
        StoreLeanTo(root, -1.88f, -0.78f, -0.7f, 1.79f, 2.35f, 3.2f, Bricks[1], Slate, rng);
        foreach (float a in new[] { -0.55f, 0.55f })
        foreach (float y in new[] { 0.95f, 1.85f }) StoreWindow(Face(root, 3, 1.1f, 2.5f, 0, wx, 0.55f), a, y, 0.38f, 0.48f);
        // The tower.
        const float tz = -1.34f, tw = 1.06f, th = 4.35f;
        StoneBody(root, tw, th, tw, 0, Masonry, rng, -1.38f, tz, 0.4f, false);
        foreach (float y in new[] { mid, 3.3f }) Box(root, tw + 0.1f, 0.12f, tw + 0.1f, StoneLight, new Vector3(-1.38f, y, tz));
        Box(root, tw + 0.2f, 0.16f, tw + 0.2f, StoneLight, new Vector3(-1.38f, th + 0.04f, tz));
        Spire(root, new Vector3(-1.38f, th + 0.12f, tz), 0.86f, 0.05f, 1.35f, 5, 4, CopperTiles);
        Vane(root, new Vector3(-1.38f, th + 1.42f, tz), 0.9f);
        for (int s = 0; s < 4; s++)
        {
            var face = Face(root, s, tw, tw, 0, -1.38f, tz);
            StoreWindow(face, 0, 3.82f, 0.36f, 0.6f);
            if (s is 0 or 3) foreach (float y in new[] { 0.95f, 2.4f }) StoreWindow(face, 0, y, 0.32f, 0.5f);
        }
    }

    /// <summary>A window in a stone surround: few parts, the warehouse has many of them.</summary>
    static void StoreWindow(Node3D face, float x, float y, float w, float h)
    {
        Box(face, w + 0.14f, h + 0.14f, 0.08f, StoneLight, new Vector3(x, y, -0.03f));
        Box(face, w, h, 0.05f, Glass, new Vector3(x, y, -0.058f));
        Box(face, 0.035f, h, 0.05f, WoodDark, new Vector3(x, y, -0.07f));
        Box(face, w, 0.035f, 0.045f, WoodDark, new Vector3(x, y + h * 0.1f, -0.07f));
    }

    // ---------------------------------------------------------------- the loading side

    /// <summary>1: a gabled porch over a ramp, a hoist beam with a net of sacks, a hand cart beside it.</summary>
    static void StorePorch(Node3D root, int size, Random rng)
    {
        const float x = StoreGate, w = 1.36f, zf = -1.5f, top = 1.78f;
        float zb = size switch { 0 => -0.05f, 1 => -0.4f, _ => -0.86f };
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.13f, top, 0.13f, WoodDark, new Vector3(x + s * w / 2, top / 2, zf));
            Box(root, 0.24f, 0.16f, 0.24f, StoneLight, new Vector3(x + s * w / 2, 0.08f, zf));
            Beam(root, new Vector3(x + s * w / 2, top - 0.04f, zf - 0.05f), new Vector3(x + s * w / 2, top - 0.04f, StoreFront + (size == 1 ? 0.25f : 0.02f)), 0.12f, WoodDark);
            Beam(root, new Vector3(x + s * (w / 2 - 0.04f), 1.36f, zf), new Vector3(x + s * (w / 2 - 0.4f), top - 0.05f, zf), 0.09f, Wood);
        }
        Box(root, w + 0.1f, 0.13f, 0.14f, WoodDark, new Vector3(x, top - 0.02f, zf));
        FrontGable(root, x, (zf + zb) / 2, zb - zf, w, top, 0.56f, 3, 0.34f, RedTiles, WoodLight, WoodDark, rng);
        // Hoist.
        Box(root, 0.13f, 0.15f, 0.62f, WoodDark, new Vector3(x, top + 0.2f, -1.72f));
        Cyl(root, 0.09f, 0.09f, 0.06f, Brass, new Vector3(x, top + 0.09f, -1.92f), new Vector3(0, 0, 90), 12);
        Cyl(root, 0.018f, 0.018f, 0.74f, Rope, new Vector3(x, top - 0.31f, -1.95f), null, 5);
        Sack(root, new Vector3(x, 0.72f, -1.95f), 0.19f, Rope);
        // Ramp.
        Beam(root, new Vector3(x, StoreFloor - 0.05f, StoreFront), new Vector3(x, 0.05f, -1.86f), 0.9f, Wood, 0.08f);
        for (int i = 0; i < 5; i++) Box(root, 0.88f, 0.04f, 0.05f, WoodLight, new Vector3(x, 0.31f - i * 0.045f, -0.98f - i * 0.185f));
        // Hand cart.
        var cart = Group(root, new Vector3(1.72f, 0, -1.3f));
        Box(cart, 0.32f, 0.06f, 0.8f, Wood, new Vector3(0, 0.36f, 0));
        foreach (float s in new[] { -1f, 1f })
        {
            Box(cart, 0.04f, 0.2f, 0.8f, WoodLight, new Vector3(s * 0.15f, 0.47f, 0));
            Cyl(cart, 0.24f, 0.24f, 0.05f, WoodDark, new Vector3(s * 0.21f, 0.27f, 0.06f), new Vector3(0, 0, 90), 14);
            Cyl(cart, 0.07f, 0.07f, 0.08f, Iron, new Vector3(s * 0.21f, 0.27f, 0.06f), new Vector3(0, 0, 90), 8);
            Beam(cart, new Vector3(s * 0.12f, 0.36f, -0.36f), new Vector3(s * 0.12f, 0.08f, -0.66f), 0.045f, WoodDark);
        }
        Cyl(cart, 0.03f, 0.03f, 0.42f, Iron, new Vector3(0, 0.27f, 0.06f), new Vector3(0, 0, 90), 6);
        Sack(cart, new Vector3(0, 0.39f, 0.18f), 0.15f, Thatch[1]);
        Sack(cart, new Vector3(0, 0.39f, -0.16f), 0.14f, Rope);
    }

    /// <summary>2: a loading platform with a tall treadwheel crane.</summary>
    static void StoreCrane(Node3D root, Random rng)
    {
        const float x0 = 0.14f, x1 = 1.94f, zf = -1.92f, y = StoreFloor;
        StoneBody(root, x1 - x0, y - 0.05f, StoreFront - zf - 0.02f, 0, Masonry, rng, (x0 + x1) / 2, (StoreFront + zf) / 2, 0.14f, false);
        for (int i = 0; i < 6; i++) Box(root, 0.29f, 0.07f, 1.07f, Pick(rng, Boards), new Vector3(x0 + 0.15f + i * 0.3f, y - 0.03f + i % 2 * 0.008f, (StoreFront + zf) / 2 - 0.02f));
        // Mast with stays, jib with its strut and a stone counterweight.
        const float mx = 1.36f, mz = -1.44f, high = 3.7f;
        Box(root, 0.2f, high - y, 0.2f, WoodDark, new Vector3(mx, (high + y) / 2, mz));
        foreach (float b in new[] { y + 0.08f, 1.7f, high - 0.1f }) Box(root, 0.27f, 0.1f, 0.27f, Iron, new Vector3(mx, b, mz));
        foreach (float s in new[] { -1f, 1f }) Beam(root, new Vector3(mx, y + 0.02f, mz + s * 0.38f), new Vector3(mx, 1.1f, mz + s * 0.08f), 0.1f, Wood);
        Vector3 tip = new(0.32f, 4.2f, mz), tail = new(1.92f, high - 0.1f, mz);
        Beam(root, tail, tip, 0.17f, Red);
        Beam(root, new Vector3(mx - 0.05f, 2.5f, mz), new Vector3(0.66f, 3.98f, mz), 0.12f, Wood);
        Box(root, 0.34f, 0.4f, 0.36f, StoneDark, new Vector3(1.8f, high - 0.3f, mz));
        Box(root, 0.36f, 0.07f, 0.38f, Iron, new Vector3(1.8f, high - 0.3f, mz));
        Cyl(root, 0.15f, 0.15f, 0.08f, Brass, tip + new Vector3(0.02f, -0.06f, -0.11f), new Vector3(90, 0, 0), 14);
        Cyl(root, 0.02f, 0.02f, 2.5f, Rope, new Vector3(tip.X - 0.12f, 2.88f, mz - 0.11f), null, 5);
        Beam(root, tip + new Vector3(0.05f, 0.09f, -0.11f), new Vector3(mx + 0.1f, 1.0f, mz - 0.14f), 0.03f, Rope);
        var load = new Vector3(tip.X - 0.12f, 1.1f, mz - 0.11f);
        Ball(root, 0.08f, Iron, load + new Vector3(0, 0.55f, 0), null, 8);
        foreach (float s in new[] { -1f, 1f }) Beam(root, load + new Vector3(0, 0.53f, 0), load + new Vector3(s * 0.18f, 0.38f, 0), 0.025f, Rope);
        Crate(root, load, 0.4f, 0);
        // The treadwheel on its axle.
        const float wx = 1.72f, wy = y + 0.56f, wr = 0.47f;
        foreach (float s in new[] { -1f, 1f })
        {
            Ring(root, wr - 0.09f, wr, WoodLight, new Vector3(wx + s * 0.12f, wy, mz), new Vector3(0, 0, 90), 16);
            for (int i = 0; i < 3; i++) Box(root, 0.045f, wr * 1.9f, 0.05f, Wood, new Vector3(wx + s * (0.12f + i * 0.004f), wy, mz), new Vector3(i * 60, 0, 0));
        }
        for (int i = 0; i < 12; i++)
        {
            float a = Mathf.Tau * i / 12;
            Box(root, 0.24f, 0.03f, 0.13f, Boards[i % 4], new Vector3(wx, wy + Mathf.Cos(a) * (wr - 0.05f), mz + Mathf.Sin(a) * (wr - 0.05f)), new Vector3(Mathf.RadToDeg(a), 0, 0));
        }
        Cyl(root, 0.05f, 0.05f, 0.62f, Iron, new Vector3(1.64f, wy, mz), new Vector3(0, 0, 90), 8);
        Cyl(root, 0.12f, 0.12f, 0.1f, Rope, new Vector3(mx + 0.16f, wy, mz), new Vector3(0, 0, 90), 10);
        Box(root, 0.07f, wy - y + 0.08f, 0.12f, WoodDark, new Vector3(1.91f, (wy + y + 0.08f) / 2, mz));
        // Goods waiting on the platform.
        Barrel(root, new Vector3(0.36f, y + 0.02f, -1.15f), 0.15f, 0.42f);
    }
}
