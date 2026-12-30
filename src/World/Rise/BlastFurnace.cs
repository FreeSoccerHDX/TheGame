using System;
using System.Collections.Generic;
using Godot;

namespace Gnomeworks.World;

// The blast furnace (5 × 4): a small brick shaft with a wooden hoist, the banded shaft with a stove and a casting roof, the great
// steel-clad furnace with three stoves, a cast house and an exhaust stack. IndustryModels46 moves the skip and lights the melt.
static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 922.</summary>
    static Func<Look, Node3D> BlastFurnaceRise => BlastFurnaceLevels;

    static Node3D BlastFurnaceLevels(Look k)
    {
        var root = new Node3D();
        var rng = Start(922);
        var fires = new List<(Vector3 Size, Vector3 At)>();
        if (k.Step == 0) BlastFurnaceSmall(root, fires, rng);
        else if (k.Step == 1) BlastFurnaceBanded(root, fires, rng);
        else BlastFurnaceGreat(root, fires, rng);
        SmelterFires(root, SteamModels.FireName, SmeltModels.CoalMat, fires);
        return root;
    }

    /// <summary>Level 1: a low shaft on trodden ground, charged over a wooden hoist.</summary>
    static void BlastFurnaceSmall(Node3D root, List<(Vector3, Vector3)> fires, Random rng)
    {
        const float y = 0.06f, x = 0.95f, z = 0.45f;
        Box(root, 4.7f, y, 3.7f, SmelterGround, new Vector3(0, y / 2, 0));
        BlastFurnaceShaft(root, new Vector3(x, y, z), 0.92f, 0.6f, 0.78f, 0.56f, 2.5f, 2, 0.72f, 0.45f, false, rng);
        BlastFurnaceTap(root, new Vector3(x, y, z - 0.86f), 2, 0.75f, fires, rng);
        SmelterSmoke(root, new Vector3(x, 3.15f, z));
        SmelterGlow(root, new Vector3(x, 0.8f, -1.2f), 4f);
        BlastFurnaceHoist(root, new Vector3(-1.45f, 0.5f, 0.85f), new Vector3(0.22f, 2.62f, 0.85f), Wood, y, new[] { 0.3f, 0.72f }, new Vector3(-1.75f, y, 0.1f), rng);
        Heap(root, new Vector3(-1.5f, y, -1.15f), 0.4f, 0.24f, 14, SmelterCoal, rng);
        SmelterBars(root, new Vector3(-0.4f, y, -1.2f), 3, 0.6f);
        SmelterFence(root, new Vector3(-2.2f, y, 1.7f), new Vector3(2.2f, y, 1.7f), 6, 0.5f);
    }

    /// <summary>Level 2: a paved yard, the shaft half as high again, a hot-blast stove, a roof over the casting bed.</summary>
    static void BlastFurnaceBanded(Node3D root, List<(Vector3, Vector3)> fires, Random rng)
    {
        const float y = 0.08f, x = 1.15f, z = 0.55f;
        Yard(root, 4.85f, 3.85f, 0, y, 1.2f, rng);
        BlastFurnaceShaft(root, new Vector3(x, y, z), 1.17f, 0.8f, 1.02f, 0.72f, 3.75f, 4, 0.98f, 0.8f, false, rng);
        BlastFurnaceTap(root, new Vector3(x, y, z - 1.08f), 3, 1.0f, fires, rng);
        SmelterSmoke(root, new Vector3(x, 4.8f, z));
        SmelterGlow(root, new Vector3(x, 0.8f, -1.3f), 4.5f);
        BlastFurnaceHoist(root, new Vector3(-1.75f, 0.62f, 1.1f), new Vector3(0.2f, 3.85f, 1.1f), Wood, y, new[] { 0.24f, 0.55f, 0.82f }, new Vector3(-2.05f, y, 0.2f), rng);
        // The roof over the casting bed leans on the hearth.
        foreach (float s in new[] { -1f, 1f }) Box(root, 0.12f, 1.62f, 0.12f, WoodDark, new Vector3(x + s * 0.95f, y + 0.81f, -1.35f));
        foreach (float s in new[] { -1f, 1f }) Beam(root, new Vector3(x + s * 0.95f, 1.72f, -1.5f), new Vector3(x + s * 0.72f, 2.12f, -0.2f), 0.1f, WoodDark);
        Box(root, 2.1f, 0.12f, 0.12f, WoodDark, new Vector3(x, 1.7f, -1.36f));
        HalfRoof(root, x, 2.2f, -1.55f, 1.76f, -0.3f, 2.2f, 4, 0.34f, 0.05f, Slate, WoodDark, rng);
        var two = Group(root, Vector3.Zero);
        two.Name = "Level2";
        BlastFurnaceStove(two, new Vector3(-0.75f, y, 0.2f), 0.4f, 2.7f);
        PipeRun(two, 0.11f, Copper, new[] { new Vector3(-0.75f, 1.5f, 0.2f), new Vector3(0.3f, 1.5f, 0.3f) });
        SmelterBay(root, new Vector3(-1.75f, y, -1.25f), 1.1f, 0.85f, SmelterCoal, rng);
        SmelterBars(root, new Vector3(-0.55f, y, -1.35f), 4, 0.7f);
    }

    /// <summary>Level 3: a tall shaft in a steel jacket with four gas uptakes, three stoves, a brick cast house, an exhaust stack.</summary>
    static void BlastFurnaceGreat(Node3D root, List<(Vector3, Vector3)> fires, Random rng)
    {
        const float y = 0.1f, x = 1.12f, z = 0.55f;
        Yard(root, 4.95f, 3.95f, 0, y, 0.8f, rng);
        BlastFurnaceShaft(root, new Vector3(x, y, z), 1.33f, 1.3f, 1.18f, 0.82f, 4.7f, 5, 1.12f, 0.75f, true, rng);
        // Uptakes from the throat into the gas dome, the main down to the stoves.
        for (int i = 0; i < 4; i++)
        {
            float a = Mathf.Tau * (i + 0.5f) / 4, c = Mathf.Cos(a), s = Mathf.Sin(a);
            PipeRun(root, 0.09f, Copper, new[] { new Vector3(x + c * 0.45f, 5.05f, z + s * 0.45f), new Vector3(x + c * 0.82f, 5.5f, z + s * 0.82f), new Vector3(x + c * 0.82f, 5.95f, z + s * 0.82f), new Vector3(x, 6.3f, z) });
        }
        Ball(root, 0.24f, Brass, new Vector3(x, 6.3f, z), null, 10);
        SmelterSmoke(root, new Vector3(-2.08f, 6.0f, 1.6f), new Vector3(x, 5.75f, z));
        SmelterGlow(root, new Vector3(x, 0.8f, -1.75f), 5.5f);
        BlastFurnaceHoist(root, new Vector3(-1.6f, 0.62f, 1.1f), new Vector3(0.0f, 4.78f, 1.1f), Iron, y, new[] { 0.24f, 0.52f, 0.8f }, new Vector3(-2.1f, y, 0.75f), rng);
        // The cast house over the casting bed: brick walls, an open front, a vent on the ridge.
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.18f, 1.6f, 1.05f, Bricks[1], new Vector3(x + s * 1.16f, y + 0.8f, -1.15f));
            Box(root, 0.28f, 1.66f, 0.26f, StoneLight, new Vector3(x + s * 1.16f, y + 0.83f, -1.66f));
            for (int i = 0; i < 5; i++) Box(root, 0.21f, 0.13f, 0.8f, Bricks[i % 2 * 2], new Vector3(x + s * 1.165f, y + 0.18f + i * 0.31f, -1.1f));
        }
        Box(root, 2.66f, 0.22f, 0.32f, WoodDark, new Vector3(x, y + 1.7f, -1.66f));
        Gable(Group(root, new Vector3(x, 0, -1.15f)), 2.45f, 1.05f, y + 1.8f, 0.5f, 0.06f, 0.12f, 3, 0.34f, 0.05f, CopperTiles, Bricks[0], WoodDark, rng);
        Box(root, 1.1f, 0.26f, 0.3f, Iron, new Vector3(x, 2.5f, -1.15f));
        Box(root, 1.25f, 0.07f, 0.46f, Copper, new Vector3(x, 2.66f, -1.15f));
        BlastFurnaceTap(root, new Vector3(x, y, z - 1.23f), 4, 0.85f, fires, rng);
        // The stoves in a row; their blast main.
        var three = Group(root, Vector3.Zero);
        three.Name = "Level3";
        foreach (float sx in new[] { -0.55f, -1.27f, -1.99f }) BlastFurnaceStove(three, new Vector3(sx, y, 0.12f), 0.34f, 3.7f);
        PipeRun(three, 0.12f, Copper, new[] { new Vector3(-1.99f, 1.3f, -0.36f), new Vector3(-0.35f, 1.3f, -0.36f), new Vector3(0.35f, 1.3f, 0.1f) });
        foreach (float sx in new[] { -0.55f, -1.27f, -1.99f }) Cyl(three, 0.09f, 0.09f, 0.26f, Copper, new Vector3(sx, 1.3f, -0.26f), new Vector3(90, 0, 0), 8);
        PipeRun(three, 0.13f, Copper, new[] { new Vector3(x - 0.5f, 5.2f, z), new Vector3(-0.55f, 5.2f, 0.12f), new Vector3(-0.55f, 4.0f, 0.12f) });
        // The exhaust stack at the back.
        StoneBody(root, 0.62f, 0.7f, 0.62f, y, Ashlars, rng, -2.08f, 1.6f, 0.23f, false);
        SmelterShaft(root, new Vector3(-2.08f, y + 0.7f, 1.6f), 0.27f, 0.18f, 4.75f, 3, rng);
        Cyl(root, 0.27f, 0.2f, 0.16f, Iron, new Vector3(-2.08f, 5.6f, 1.6f), null, 14);
        Cyl(root, 0.15f, 0.15f, 0.03f, Dark, new Vector3(-2.08f, 5.69f, 1.6f), null, 10);
        SmelterBay(root, new Vector3(-1.8f, y, -1.3f), 1.1f, 0.85f, SmelterCoal, rng);
        SmelterBars(root, new Vector3(-0.6f, y, -1.4f), 5, 0.8f);
    }

    /// <summary>Hearth of masonry, shaft (brick, or steel plates with rivets), charging platform with a railing, throat of iron up to <paramref name="top"/> + throat.</summary>
    static void BlastFurnaceShaft(Node3D root, Vector3 at, float hearth, float hearthHigh, float r0, float r1, float top, int bands, float deck, float throat, bool clad, Random rng)
    {
        RoundCourses(root, at, hearthHigh, Mathf.RoundToInt(hearthHigh / 0.27f), 12, t => Mathf.Lerp(hearth, hearth - 0.07f, t), Joint, clad ? Ashlars : Masonry, rng);
        float y0 = at.Y + hearthHigh, h = top - y0;
        Vector3 Up(float y) => new(at.X, y, at.Z);
        Cyl(root, r0 + 0.08f, hearth, 0.1f, StoneDark, Up(y0 + 0.04f), null, 18);
        if (clad)
        {
            var plate = Metal(0.33f, 0.40f, 0.44f);
            Cyl(root, Mathf.Lerp(r0, r1, 0.5f), r0, h / 2, plate, Up(y0 + h / 4), null, 18);
            Cyl(root, r1, Mathf.Lerp(r0, r1, 0.5f) - 0.03f, h / 2, plate, Up(y0 + h * 0.75f), null, 18);
            for (int b = 0; b < bands; b++)
            {
                float t = (b + 0.5f) / bands, r = Mathf.Lerp(r0, r1, t) + 0.04f;
                Cyl(root, r, r + 0.01f, 0.14f, b % 2 == 0 ? Brass : Iron, Up(y0 + t * h), null, 18);
                if (b % 2 == 0) Rivets(root, Up(y0 + t * h + 0.16f), r - 0.045f, 10, 1, 0.036f, Steel);
            }
            // The bustle pipe that blows the hot air in.
            float ring = r0 + 0.2f;
            Ring(root, ring - 0.11f, ring + 0.11f, Copper, Up(y0 + 0.22f), null, 18);
        }
        else SmelterShaft(root, Up(y0 + 0.06f), r0, r1, h - 0.06f, bands, rng);
        Cyl(root, deck - 0.03f, r1, 0.28f, clad ? Brass : Iron, Up(top - 0.1f), null, 16);
        Cyl(root, deck, deck, 0.08f, clad ? Copper : hearthHigh > 0.7f ? Copper : Wood, Up(top + 0.07f), null, 16);
        for (int i = 0; i < 10; i++)
        {
            float a = Mathf.Tau * i / 10;
            Cyl(root, 0.02f, 0.02f, 0.34f, Iron, new Vector3(at.X + Mathf.Cos(a) * (deck - 0.05f), top + 0.27f, at.Z + Mathf.Sin(a) * (deck - 0.05f)), null, 5);
        }
        Ring(root, deck - 0.07f, deck - 0.03f, Brass, Up(top + 0.44f), null, 16);
        float n = deck * 0.42f;
        Cyl(root, n, n * 1.35f, throat, Iron, Up(top + 0.1f + throat / 2), null, 14);
        Cyl(root, n + 0.08f, n + 0.08f, 0.12f, Iron, Up(top + 0.1f + throat), null, 14);
        Cyl(root, n - 0.05f, n - 0.05f, 0.03f, Dark, Up(top + 0.165f + throat), null, 12);
    }

    /// <summary>The tap hole with its arch and the casting bed before it: <paramref name="n"/> channels that glow while iron is cast.</summary>
    static void BlastFurnaceTap(Node3D root, Vector3 foot, int n, float len, List<(Vector3, Vector3)> fires, Random rng)
    {
        Box(root, 1.0f, 1.0f, 0.3f, Joint, foot + new Vector3(0, 0.5f, 0.12f));
        SmelterMouth(root, foot, 0.56f, 0.62f, fires);
        float w = n * 0.27f + 0.12f, z = foot.Z - 0.34f - len / 2;
        Box(root, w, 0.12f, len, Joint, new Vector3(foot.X, foot.Y + 0.06f, z));
        for (int i = 0; i < n; i++)
            IndustryModels46.Channel(root, new Vector3(0.17f, 0.05f, len - 0.1f), new Vector3(foot.X + (i - (n - 1) / 2f) * 0.27f, foot.Y + 0.125f, z));
        foreach (float s in new[] { -1f, 1f }) Box(root, 0.12f, 0.19f, len + 0.02f, StoneLight, new Vector3(foot.X + s * (w / 2 + 0.05f), foot.Y + 0.095f, z));
        Box(root, w + 0.26f, 0.21f, 0.12f, Stone, new Vector3(foot.X, foot.Y + 0.105f, z - len / 2 - 0.05f));
    }

    /// <summary>A hot-blast stove: a riveted boiler standing on a stone ring, with a brass dome.</summary>
    static void BlastFurnaceStove(Node3D root, Vector3 at, float r, float h)
    {
        var plate = Metal(0.24f, 0.38f, 0.35f);
        Cyl(root, r + 0.05f, r + 0.07f, 0.24f, Stone, at + new Vector3(0, 0.12f, 0), null, 14);
        Cyl(root, r, r, h - 0.2f, plate, at + new Vector3(0, 0.2f + (h - 0.2f) / 2, 0), null, 14);
        for (int i = 0; i < 3; i++) Cyl(root, r + 0.025f, r + 0.025f, 0.08f, Brass, at + new Vector3(0, h * (0.3f + i * 0.33f), 0), null, 12);
        Ball(root, r * 0.98f, Brass, at + new Vector3(0, h, 0), new Vector3(1, 0.75f, 1), 10);
        Cyl(root, 0.06f, 0.06f, 0.2f, Iron, at + new Vector3(0, h + r * 0.75f + 0.06f, 0), null, 8);
    }

    /// <summary>The inclined hoist from low to high on trestles, its winch house at <paramref name="winch"/>; the skip and the winch wheel move.</summary>
    static void BlastFurnaceHoist(Node3D root, Vector3 low, Vector3 high, Material rail, float ground, float[] trestles, Vector3 winch, Random rng)
    {
        var dir = (high - low).Normalized();
        var n = new Vector3(-dir.Y, dir.X, 0);
        Vector3 from = low - dir * 0.2f - n * 0.24f, to = high + dir * 0.15f - n * 0.24f;
        float angle = Mathf.RadToDeg(Mathf.Atan2(dir.Y, dir.X));
        foreach (float s in new[] { -0.21f, 0.21f })
        {
            Beam(root, from + new Vector3(0, 0, s), to + new Vector3(0, 0, s), 0.1f, rail);
            Beam(root, from + n * 0.06f + new Vector3(0, 0, s), to + n * 0.06f + new Vector3(0, 0, s), 0.035f, Steel);
        }
        int ties = Mathf.RoundToInt(from.DistanceTo(to) / 0.4f);
        for (int i = 0; i < ties; i++) Box(root, 0.09f, 0.06f, 0.62f, WoodDark, from.Lerp(to, (i + 0.4f) / ties) - n * 0.07f, new Vector3(0, 0, angle));
        // The lower end rests on a sill.
        Box(root, 0.3f, from.Y - ground, 0.66f, Stone, new Vector3(from.X + 0.05f, (from.Y + ground) / 2 - 0.03f, low.Z));
        foreach (float t in trestles)
        {
            var at = from.Lerp(to, t);
            float h = at.Y - 0.14f;
            foreach (float s in new[] { -1f, 1f })
            {
                Beam(root, new Vector3(at.X, ground, low.Z + s * 0.4f), new Vector3(at.X, h, low.Z + s * 0.25f), 0.11f, rail == Wood ? WoodDark : rail);
                Box(root, 0.24f, 0.12f, 0.24f, StoneLight, new Vector3(at.X, ground + 0.06f, low.Z + s * 0.4f));
            }
            Box(root, 0.13f, 0.1f, 0.7f, WoodDark, new Vector3(at.X, h, low.Z));
            if (h > 1.5f) Beam(root, new Vector3(at.X, 0.35f, low.Z - 0.38f), new Vector3(at.X, h - 0.3f, low.Z + 0.27f), 0.06f, Wood);
        }
        IndustryModels46.HoistParts(root, low, high, winch + new Vector3(0, 0.62f, -0.34f));
        var top = to + n * 0.2f;
        foreach (float s in new[] { -0.21f, 0.21f }) Beam(root, to + new Vector3(0, 0, s), top + new Vector3(0, 0, s), 0.06f, Iron);
        Cyl(root, 0.15f, 0.15f, 0.5f, Brass, top, new Vector3(90, 0, 0), 14);
        Beam(root, top + n * 0.14f, winch + new Vector3(0, 1.0f, 0.1f), 0.022f, Rope);
        // Winch house.
        Box(root, 0.56f, 0.72f, 0.5f, Boards[2], winch + new Vector3(0, 0.36f, 0));
        for (int s = 0; s < 4; s++) BoardWall(Face(root, s, 0.56f, 0.5f, winch.Y, winch.X, winch.Z), s % 2 == 0 ? 0.56f : 0.5f, 0.7f, Boards, rng, 0.14f);
        Gable(Group(root, new Vector3(winch.X, 0, winch.Z)), 0.56f, 0.5f, winch.Y + 0.72f, 0.28f, 0.08f, 0.08f, 3, 0.2f, 0.04f, Slate, Boards[1], WoodDark, rng);
    }
}
