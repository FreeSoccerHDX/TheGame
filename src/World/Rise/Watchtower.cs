using System;
using Godot;

namespace Gnomeworks.World;

static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 911.</summary>
    static Func<Look, Node3D> WatchtowerRise => WatchtowerLevels;

    /// <summary>A hunter's stand of poles under thatch, a timber tower over a boarded store, a half-timbered tower on a stone foot.</summary>
    static Node3D WatchtowerLevels(Look k)
    {
        var rng = Start(911);
        var root = new Node3D();
        float deck = k.Step switch { 0 => WatchtowerStand(root, rng), 1 => WatchtowerTimber(root, rng), _ => WatchtowerHall(root, rng) };
        DefenseModels.Archer(root, new Vector3(0, deck, 0), false);
        return root;
    }

    static float WatchtowerStand(Node3D root, Random rng)
    {
        const float deck = 1.75f, foot = 0.66f, head = 0.56f, eave = 3.02f;
        Cyl(root, 0.98f, 1.0f, 0.06f, Soil, new Vector3(0, 0.0f, 0), null, 14);
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { -1f, 1f })
        {
            Beam(root, new Vector3(x * foot, -0.3f, z * foot), new Vector3(x * head, deck, z * head), 0.15f, Pick(rng, Bark));
            Beam(root, new Vector3(x * 0.62f, deck, z * 0.62f), new Vector3(x * 0.62f, eave + 0.06f, z * 0.62f), 0.09f, Pick(rng, Bark));
            Box(root, 0.19f, 0.12f, 0.19f, Rope, new Vector3(x * 0.575f, deck - 0.25f, z * 0.575f));
        }
        for (int s = 1; s < 4; s++) // crossed poles on the sides and at the back
        {
            var face = Group(root, Vector3.Zero, s * 90);
            foreach (float d in new[] { -1f, 1f })
                Beam(face, new Vector3(-d * 0.64f, 0.25f, -0.65f - d * 0.035f), new Vector3(d * 0.57f, deck - 0.2f, -0.57f - d * 0.035f), 0.07f, Wood);
        }
        foreach (float z in new[] { -0.56f, 0.56f }) Box(root, 1.62f, 0.11f, 0.13f, WoodDark, new Vector3(0, deck - 0.11f, z));
        for (int i = 0; i < 6; i++) Box(root, 0.255f, 0.06f, 1.5f + i * 5 % 3 * 0.05f, Pick(rng, Boards), new Vector3(-0.665f + i * 0.266f, deck - 0.03f + i % 2 * 0.006f, 0));
        for (int s = 0; s < 4; s++) // a plain railing, open at the ladder
        {
            var side = Group(root, Vector3.Zero, s * 90);
            foreach (float x in s == 0 ? new[] { -0.45f, 0.45f } : new[] { 0f })
                foreach (float y in new[] { 0.24f, 0.5f }) Box(side, x == 0 ? 1.32f : 0.4f, 0.07f, 0.06f, WoodLight, new Vector3(x, deck + y, -0.68f - s % 2 * 0.012f));
            if (s == 0) foreach (float x in new[] { -0.28f, 0.28f }) Box(side, 0.06f, 0.56f, 0.06f, Wood, new Vector3(x, deck + 0.28f, -0.66f));
            Box(side, 1.36f, 0.08f, 0.08f, WoodDark, new Vector3(0, eave, -0.62f - s % 2 * 0.012f));
        }
        Spire(root, new Vector3(0, eave, 0), 1.3f, 0.06f, 0.78f, 4, 4, Thatch);
        Cyl(root, 0.07f, 0.1f, 0.16f, Rope, new Vector3(0, eave + 0.8f, 0), null, 7);
        WatchtowerLadder(root, 0, -1.22f, -0.84f, deck);
        Logs(root, new Vector3(0.93f, 0.03f, 0.15f), 90, 2, 0.08f, 0.95f, rng);
        return deck + 0.01f;
    }

    static float WatchtowerTimber(Node3D root, Random rng)
    {
        const float deck = 3.3f, store = 1.55f, eave = 4.72f;
        Box(root, 1.9f, 0.5f, 1.9f, StoneDark, new Vector3(0, -0.12f, 0));
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { -1f, 1f })
        {
            Beam(root, new Vector3(x * 0.82f, 0.1f, z * 0.82f), new Vector3(x * 0.76f, deck, z * 0.76f), 0.2f, Pick(rng, Bark));
            Box(root, 0.13f, eave - deck + 0.06f, 0.13f, WoodDark, new Vector3(x * 0.88f, (deck + eave) / 2 + 0.03f, z * 0.88f));
        }
        // The boarded store below.
        Box(root, 1.5f, store, 1.5f, WoodDark, new Vector3(0, store / 2 + 0.1f, 0));
        for (int s = 0; s < 4; s++)
        {
            BoardWall(Face(root, s, 1.52f, 1.52f, 0.13f), 1.44f, store - 0.05f, Boards, rng, 0.24f);
            var face = Group(root, Vector3.Zero, s * 90);
            Box(face, 1.86f, 0.13f, 0.14f, WoodDark, new Vector3(0, store + 0.12f, -0.8f - s % 2 * 0.012f));
            foreach (float d in new[] { -1f, 1f })
            {
                Beam(face, new Vector3(-d * 0.74f, store + 0.2f, -0.8f - d * 0.045f), new Vector3(d * 0.7f, deck - 0.2f, -0.78f - d * 0.045f), 0.09f, Wood);
                Beam(face, new Vector3(d * 0.76f, deck - 0.5f, -0.78f), new Vector3(d * 0.76f, deck - 0.05f, -1.0f), 0.09f, WoodDark);
            }
        }
        Box(root, 1.72f, 0.07f, 1.72f, WoodDark, new Vector3(0, store + 0.14f, 0));
        Door(Face(root, 0, 1.56f, 1.56f, 0), -0.36f, 0.13f, 0.52f, 1.02f, WoodDark, WoodLight);
        WatchtowerDeck(root, deck, 1.02f, 0.45f, Boards, rng);
        for (int s = 0; s < 4; s++) Box(Group(root, Vector3.Zero, s * 90), 1.9f, 0.11f, 0.12f, WoodDark, new Vector3(0, eave, -0.88f - s % 2 * 0.012f));
        // A copy of the tiles: Dress would turn RedTiles themselves into the slate of level 3.
        Spire(root, new Vector3(0, eave, 0), 1.72f, 0.06f, 1.1f, 5, 4, (StandardMaterial3D[])RedTiles.Clone());
        WatchtowerRidges(root, eave, 1.21f, 1.1f);
        Flag(root, new Vector3(0, eave + 1.05f, 0), 0.75f, 0.5f, 0.28f, Red, Gold);
        WatchtowerLadder(root, 0.45f, -1.3f, -1.1f, deck);
        return deck + 0.09f;
    }

    static float WatchtowerHall(Node3D root, Random rng)
    {
        const float foot = 1.75f, deck = 4.45f, eave = 5.95f;
        Box(root, 1.96f, 0.7f, 1.96f, StoneDark, new Vector3(0, -0.2f, 0));
        StoneBody(root, 1.84f, foot, 1.84f, 0.1f, Masonry, rng, 0, 0, 0.29f);
        Box(root, 2.02f, 0.15f, 2.02f, StoneLight, new Vector3(0, foot + 0.14f, 0));
        var front = Face(root, 0, 1.9f, 1.9f, 0);
        Door(front, 0, 0.16f, 0.66f, 1.12f, WoodDark, StoneLight, true);
        Box(root, 0.95f, 0.16f, 0.3f, StoneLight, new Vector3(0, 0.07f, -1.1f));
        foreach (float x in new[] { -0.64f, 0.64f }) Torch(front, x, 1.2f);
        // Half-timbered storeys.
        const float wall = deck - foot - 0.25f;
        Box(root, 1.74f, wall + 0.1f, 1.74f, Plaster, new Vector3(0, foot + 0.2f + wall / 2, 0));
        for (int s = 0; s < 4; s++)
        {
            var face = Face(root, s, 1.75f, 1.75f, foot + 0.21f);
            Frame(face, 1.76f, wall, wall * 0.5f, true, 0.13f);
            Window(face, 0, wall * 0.74f, 0.42f, 0.5f, s % 2 == 0 ? Red : null);
            foreach (float x in new[] { -0.78f, 0f, 0.78f }) // brackets of the gallery
                Beam(face, new Vector3(x, wall - 0.36f, -0.02f), new Vector3(x, wall + 0.06f, -0.33f), 0.11f, WoodDark);
        }
        WatchtowerDeck(root, deck, 1.24f, null, Boards, rng);
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { -1f, 1f }) Box(root, 0.15f, eave - deck + 0.06f, 0.15f, WoodDark, new Vector3(x * 1.08f, (deck + eave) / 2 + 0.03f, z * 1.08f));
        for (int s = 0; s < 4; s++)
        {
            var side = Group(root, Vector3.Zero, s * 90);
            Box(side, 2.3f, 0.13f, 0.14f, WoodDark, new Vector3(0, eave, -1.08f - s % 2 * 0.012f));
            foreach (float d in new[] { -1f, 1f }) Beam(side, new Vector3(d * 1.06f, eave - 0.42f, -1.08f), new Vector3(d * 0.68f, eave - 0.03f, -1.08f), 0.08f, Wood);
        }
        // A steep roof with a bell turret.
        Spire(root, new Vector3(0, eave, 0), 1.88f, 0.4f, 1.3f, 5, 4, Slate);
        WatchtowerRidges(root, eave, 1.33f, 1.65f, 0.78f);
        Cupola(root, new Vector3(0, eave + 1.32f, 0), 1.15f, Slate, WoodLight);
        Flag(root, new Vector3(0, eave + 2.68f, 0), 0.8f, 0.6f, 0.34f, Red, Gold);
        foreach (float x in new[] { -0.86f, 0.86f }) WallBanner(Group(root, new Vector3(0, 0, -1.29f)), x, deck + 0.5f, 0.4f, 1.05f, Red);
        return deck + 0.09f;
    }

    /// <summary>A plank floor with a parapet of pointed boards; <paramref name="gap"/> = where the ladder arrives at the front.</summary>
    static void WatchtowerDeck(Node3D root, float deck, float half, float? gap, StandardMaterial3D[] tones, Random rng)
    {
        Box(root, half * 2 + 0.06f, 0.13f, half * 2 + 0.04f, WoodDark, new Vector3(0, deck - 0.03f, 0));
        int planks = Mathf.RoundToInt(half * 7);
        for (int i = 0; i < planks; i++)
            Box(root, half * 2 / planks - 0.01f, 0.05f, half * 2, Pick(rng, tones), new Vector3(-half + (i + 0.5f) * half * 2 / planks, deck + 0.055f + i % 2 * 0.006f, 0));
        int n = Mathf.RoundToInt(half * 9);
        float w = half * 2 / n;
        for (int s = 0; s < 4; s++)
        {
            var wall = Group(root, Vector3.Zero, s * 90);
            for (int i = 0; i < n; i++)
            {
                float x = -half + (i + 0.5f) * w, h = 0.5f + i % 2 * 0.05f;
                if (s == 0 && gap is { } g && Mathf.Abs(x - g) < 0.36f) continue;
                Box(wall, w - 0.02f, h, 0.05f, Pick(rng, tones), new Vector3(x, deck + 0.06f + h / 2, -half));
                Add(wall, new PrismMesh { Size = new Vector3(w - 0.02f, 0.1f, 0.05f) }, WoodLight, new Vector3(x, deck + 0.11f + h, -half));
            }
            float a = -half, b = s == 0 && gap is { } o ? o - 0.36f : half;
            foreach (float y in new[] { 0.2f, 0.44f }) Box(wall, b - a, 0.08f, 0.07f, WoodDark, new Vector3((a + b) / 2, deck + y, -half + 0.05f));
            if (s != 0) RoundShield(Group(wall, new Vector3(0, deck + 0.34f, -half)), 0, 0, 0.23f, s == 2 ? Gold : Red, -0.06f);
        }
    }

    /// <summary>Beams along the four edges of a tent roof, from the eave corners up to <paramref name="part"/> of the way to the tip.</summary>
    static void WatchtowerRidges(Node3D root, float eave, float half, float rise, float part = 1f)
    {
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { -1f, 1f })
        {
            float end = half * (1f - part) + 0.03f;
            Beam(root, new Vector3(x * half, eave + 0.04f, z * half), new Vector3(x * end, eave + rise * part + 0.05f, z * end), 0.09f, WoodDark);
        }
    }

    /// <summary>A ladder leaning on the edge of the deck; its rails reach past it as handholds.</summary>
    static void WatchtowerLadder(Node3D root, float x, float footZ, float topZ, float deck)
    {
        Vector3 foot = new(x, -0.1f, footZ), top = new(x, deck + 0.7f, topZ), along = top - foot;
        foreach (float s in new[] { -0.2f, 0.2f }) Beam(root, foot + new Vector3(s, 0, 0), top + new Vector3(s, 0, 0), 0.07f, WoodLight);
        for (float y = 0.32f; y < deck - 0.1f; y += 0.34f) Box(root, 0.4f, 0.05f, 0.05f, Wood, foot + along * ((y - foot.Y) / along.Y));
    }
}
