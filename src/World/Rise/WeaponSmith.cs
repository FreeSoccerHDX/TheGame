using System;
using System.Collections.Generic;
using Godot;

namespace Gnomeworks.World;

// The weapon smith (drawn for 3 × 3, stands on 5 × 5): a hut with an open forge, a two-storey smithy with a forge wing for two
// fires, a stone armoury with forges on both sides and a tower. WeaponModels lights "ForgeFire" and "ForgeLight".
static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 918.</summary>
    static Func<Look, Node3D> WeaponSmithRise => WeaponSmithLevels;

    static Node3D WeaponSmithLevels(Look k)
    {
        var root = new Node3D();
        var rng = Start(918);
        var fires = new List<(Vector3 Size, Vector3 At)>();
        if (k.Step == 0) WeaponSmithHut(root, fires, rng);
        else if (k.Step == 1) WeaponSmithHouse(root, fires, rng);
        else WeaponSmithArmoury(root, fires, rng);
        SmelterFires(root, WeaponModels.FireName, WeaponModels.ColdFire, fires);
        return root;
    }

    /// <summary>Level 1: a low hut of boards; the forge stands under the open end of its roof.</summary>
    static void WeaponSmithHut(Node3D root, List<(Vector3, Vector3)> fires, Random rng)
    {
        const float y = 0.04f, h = 1.1f, cz = 0.25f, d = 1.6f, w = 1.2f, cx = -0.55f;
        Box(root, 2.9f, y, 2.9f, SmelterGround, new Vector3(0, y / 2, 0));
        Box(root, w, h, d, Boards[2], new Vector3(cx, y + h / 2, cz));
        foreach (int s in new[] { 0, 2, 3 })
        {
            float len = s == 3 ? d : w;
            var face = Face(root, s, w, d, y, cx, cz);
            BoardWall(Group(face, new Vector3(0, 0.36f, 0)), len, h - 0.36f, Boards, rng, 0.15f);
            StoneWall(Group(face, new Vector3(0, 0, -0.015f)), len, 0.38f, Masonry, rng, 0.19f, 1f);
            Frame(face, len, h, 0f, false, 0.09f);
        }
        // The open forge bay: posts, a low back wall.
        foreach (float z in new[] { cz - d / 2 + 0.05f, cz + d / 2 - 0.05f }) Box(root, 0.1f, h, 0.1f, WoodDark, new Vector3(0.95f, y + h / 2, z));
        Box(root, 0.94f, 0.7f, 0.1f, Stone, new Vector3(0.5f, y + 0.35f, cz + d / 2 - 0.06f));
        foreach (float z in new[] { cz - d / 2 + 0.05f, cz + d / 2 - 0.05f }) Box(root, 1.05f, 0.09f, 0.1f, WoodDark, new Vector3(0.5f, y + h - 0.04f, z));
        Gable(Group(root, new Vector3(-0.075f, 0, cz)), 2.15f, d, y + h, 0.55f, 0.09f, 0.13f, 5, 0.24f, 0.04f, Boards, Boards[0], WoodDark, rng);
        WeaponSmithForge(root, new Vector3(0.5f, y, cz - 0.3f), 0.62f, y + h, 2.6f, 0.36f, fires, rng);
        WeaponSmithGlow(root, new Vector3(0.5f, 0.8f, -0.6f), 3.5f);
        SmelterDoor(Face(root, 0, w, d, y, cx, cz), 0.2f, 0.5f, 0.86f, 0.08f);
        WeaponSmithSign(root, new Vector3(-0.35f, 1.42f, -0.72f), 0.75f);
        WeaponSmithRack(root, new Vector3(-0.93f, y, cz - d / 2), 2);
        Cyl(root, 0.13f, 0.15f, 0.26f, WoodDark, new Vector3(0.62f, y + 0.13f, -0.95f));
        Anvil(root, new Vector3(0.62f, y + 0.26f, -0.95f), 1.1f);
        Barrel(root, new Vector3(1.2f, y, -0.6f), 0.13f, 0.34f, Water);
        Heap(root, new Vector3(1.15f, y, 1.15f), 0.2f, 0.14f, 12, SmelterCoal, rng);
        SmelterFence(root, new Vector3(-1.38f, y, 1.38f), new Vector3(1.38f, y, 1.38f), 5, 0.34f);
        SmelterFence(root, new Vector3(-1.38f, y, -1.3f), new Vector3(-1.38f, y, 1.38f), 5, 0.34f);
    }

    /// <summary>Level 2: stone below, timber frame above; a wing on the right with two forges.</summary>
    static void WeaponSmithHouse(Node3D root, List<(Vector3, Vector3)> fires, Random rng)
    {
        const float y = 0.06f, h = 1.15f, up = 0.85f, cx = -0.5f, w = 1.7f, d = 2.1f, cz = 0.15f;
        Yard(root, 2.95f, 2.95f, 0, y, 0.4f, rng);
        StoneBody(root, w, h, d, y, Masonry, rng, cx, cz, 0.19f);
        float yu = y + h, wu = w + 0.12f, du = d + 0.16f;
        Box(root, wu, up, du, Plaster, new Vector3(cx, yu + up / 2, cz));
        for (int s = 0; s < 4; s++) Frame(Face(root, s, wu, du, yu, cx, cz), s % 2 == 0 ? wu : du, up, 0.36f, true, 0.09f);
        Gable(Group(root, new Vector3(cx, 0, cz)), wu, du, yu + up, 0.8f, 0.08f, 0.12f, 6, 0.26f, 0.045f, Slate, Boards[0], WoodDark, rng);
        var upper = Face(root, 0, wu, du, yu, cx, cz);
        foreach (float x in new[] { -0.55f, 0.55f }) Window(upper, x, 0.55f, 0.28f, 0.3f);
        Window(Face(root, 3, wu, du, yu, cx, cz), 0, 0.55f, 0.34f, 0.3f);
        SmelterDoor(Face(root, 0, w, d, y, cx, cz), 0.3f, 0.62f, 0.95f, 0.09f);
        WeaponSmithRack(root, new Vector3(-1.0f, y, cz - d / 2), 3);
        WeaponSmithSign(root, new Vector3(cx, 1.74f, cz - du / 2 - 0.31f), 0.95f);
        // Forge wing, open to the front.
        const float x0 = 0.35f, x1 = 1.42f, zf = -0.75f, zb = 1.2f;
        float mx = (x0 + x1) / 2, ww = x1 - x0;
        Box(root, ww, h, 0.12f, Joint, new Vector3(mx, y + h / 2, zb - 0.06f));
        StoneWall(Group(root, new Vector3(mx, y, zb), 180), ww, h, Masonry, rng, 0.19f);
        Box(root, 0.12f, h, zb + 0.1f, Joint, new Vector3(x1 - 0.06f, y + h / 2, (zb - 0.1f) / 2));
        StoneWall(Group(root, new Vector3(x1, y, (zb - 0.1f) / 2), -90), zb + 0.1f, h, Masonry, rng, 0.19f);
        Box(root, 0.12f, h, 0.12f, WoodDark, new Vector3(x1 - 0.06f, y + h / 2, zf + 0.06f));
        Box(root, ww, 0.12f, 0.12f, WoodDark, new Vector3(mx, y + h - 0.06f, zf + 0.06f));
        Gable(Group(root, new Vector3(mx + 0.03f, 0, (zf + zb) / 2)), ww, zb - zf, y + h, 0.5f, 0.05f, 0.1f, 5, 0.26f, 0.045f, Slate, Boards[0], WoodDark, rng);
        foreach (float x in new[] { 0.62f, 1.08f }) WeaponSmithForge(root, new Vector3(x, y, -0.1f), 0.42f, y + h, 2.75f, 0.3f, fires, rng);
        WeaponSmithGlow(root, new Vector3(0.85f, 0.85f, -0.7f), 4f);
        // The house's own hearth.
        Chimney(root, new Vector3(-0.95f, 2.3f, 0.62f), 0.36f, 1.2f, Bricks, rng);
        Cyl(root, 0.14f, 0.16f, 0.28f, WoodDark, new Vector3(0.85f, y + 0.14f, -0.95f));
        Anvil(root, new Vector3(0.85f, y + 0.28f, -0.95f), 1.3f);
        Barrel(root, new Vector3(1.28f, y, -1.15f), 0.14f, 0.38f, Water);
        Lantern(root, new Vector3(0.24f, 0.95f, cz - d / 2 - 0.1f), 0.9f);
    }

    /// <summary>Level 3: a hall of dressed stone with a great gable to the front, a forge wing on both sides, the armoury tower at the back.</summary>
    static void WeaponSmithArmoury(Node3D root, List<(Vector3, Vector3)> fires, Random rng)
    {
        const float y = 0.08f, h = 1.35f, up = 0.95f, w = 1.5f, d = 2.6f, cz = 0.05f;
        Yard(root, 2.98f, 2.98f, 0, y, 0.3f, rng);
        StoneBody(root, w, h, d, y, Ashlars, rng, 0, cz, 0.225f);
        float yu = y + h, wu = w + 0.14f, du = d + 0.12f;
        Box(root, wu + 0.06f, 0.1f, du + 0.06f, StoneLight, new Vector3(0, yu, cz));
        Box(root, wu, up, du, Plaster, new Vector3(0, yu + up / 2, cz));
        for (int s = 0; s < 4; s++) Frame(Face(root, s, wu, du, yu, 0, cz), s % 2 == 0 ? wu : du, up, 0.4f, true, 0.1f);
        FrontGable(root, 0, cz, du, wu, yu + up, 0.95f, 6, 0.27f, Teal, Ashlars[1], WoodDark, rng);
        var upper = Face(root, 0, wu, du, yu, 0, cz);
        foreach (float x in new[] { -0.5f, 0.5f }) Window(upper, x, 0.6f, 0.26f, 0.34f);
        SmelterDoor(Face(root, 0, w, d, y, 0, cz), 0f, 0.72f, 1.05f, 0.1f);
        WeaponSmithSign(root, new Vector3(0, yu + up + 0.24f, cz - du / 2 - 0.3f), 1.35f);
        foreach (float s in new[] { -1f, 1f })
        {
            // Wing: side and back walls, an open front with a stone pillar, a lean-to roof against the hall.
            const float wing = 0.72f, zf = -0.85f, zb = 1.3f, hw = 1.05f;
            float mx = s * (w / 2 + wing / 2), wall = s * (w / 2 + wing - 0.06f), mz = (zf + zb) / 2;
            Box(root, 0.12f, hw, zb - zf, Joint, new Vector3(wall, y + hw / 2, mz));
            StoneWall(Face(root, s > 0 ? 1 : 3, 0.12f, zb - zf, y, wall, mz), zb - zf, hw, Ashlars, rng, 0.21f);
            Box(root, wing, hw, 0.12f, Joint, new Vector3(mx, y + hw / 2, zb - 0.06f));
            StoneWall(Group(root, new Vector3(mx, y, zb), 180), wing, hw, Ashlars, rng, 0.21f);
            Box(root, 0.18f, hw, 0.18f, StoneLight, new Vector3(wall, y + hw / 2, zf + 0.05f));
            Box(root, wing, 0.13f, 0.14f, WoodDark, new Vector3(mx, y + hw - 0.02f, zf + 0.06f));
            var lean = Group(root, new Vector3(0, 0, mz), s > 0 ? -90 : 90); // its −z looks outwards
            HalfRoof(lean, 0, zb - zf + 0.2f, -(w / 2 + wing + 0.1f), y + hw + 0.02f, -(w / 2 - 0.02f), y + hw + 0.5f, 3, 0.27f, 0.045f, Teal, WoodDark, rng);
            WeaponSmithForge(root, new Vector3(s * 1.1f, y, -0.25f), 0.5f, y + hw + 0.1f, 3.2f, 0.34f, fires, rng);
            Lantern(root, new Vector3(s * 0.55f, 1.05f, cz - d / 2 - 0.1f), 1f);
        }
        WeaponSmithGlow(root, new Vector3(0, 0.95f, -1.5f), 5f);
        // The tower stands on its own feet behind the right wing's forge.
        const float tx = 0.92f, tz = 0.92f;
        SquareTower(root, tx, tz, y, 3.5f, 14, 0.52f, 0.47f, rng);
        float ty = y + 3.5f;
        Box(root, 1.16f, 0.12f, 1.16f, StoneLight, new Vector3(tx, ty + 0.05f, tz));
        for (int s = 0; s < 4; s++)
        {
            Window(Face(root, s, 0.97f, 0.97f, ty - 0.55f, tx, tz), 0, 0, 0.26f, 0.4f);
            Merlons(Face(root, s, 1.1f, 1.1f, ty + 0.1f, tx, tz), 1.1f, 4, 0.2f, 0.12f, 0.06f);
        }
        Spire(root, new Vector3(tx, ty + 0.1f, tz), 0.66f, 0.05f, 1.05f, 5, 4, CopperTiles);
        Ball(root, 0.08f, Gold, new Vector3(tx, ty + 1.2f, tz), null, 8);
        Chimney(root, new Vector3(-0.35f, 2.4f, 0.85f), 0.36f, 1.35f, Bricks, rng); // the hall's hearth
        WeaponSmithRack(root, new Vector3(-0.56f, y, cz - d / 2), 1);
    }

    /// <summary>A forge that looks to the front: a stone block with embers, a brick back, a hood and the chimney up to <paramref name="top"/>.</summary>
    static void WeaponSmithForge(Node3D root, Vector3 at, float w, float ceiling, float top, float stack, List<(Vector3, Vector3)> fires, Random rng)
    {
        Box(root, w, 0.4f, 0.5f, Stone, at + new Vector3(0, 0.2f, 0));
        Box(root, w + 0.05f, 0.05f, 0.55f, StoneLight, at + new Vector3(0, 0.42f, 0));
        Box(root, w, 0.45f, 0.14f, Bricks[1], at + new Vector3(0, 0.66f, 0.19f));
        fires.Add((new Vector3(w * 0.72f, 0.09f, 0.3f), at + new Vector3(0, 0.48f, -0.06f)));
        fires.Add((new Vector3(w * 0.6f, 0.24f, 0.05f), at + new Vector3(0, 0.6f, 0.105f)));
        float hood = at.Y + 0.84f, high = Mathf.Max(0.12f, ceiling - hood);
        Frustum(root, stack * 0.7f, w * 0.7f, high, StoneDark, new Vector3(at.X, hood + high / 2, at.Z + 0.02f), 4);
        Chimney(root, new Vector3(at.X, hood + high - 0.04f, at.Z + 0.02f), stack, top - hood - high, Bricks, rng);
    }

    static void WeaponSmithGlow(Node3D root, Vector3 at, float range) =>
        root.AddChild(new OmniLight3D { Name = "ForgeLight", Position = at, LightColor = new Color(1f, 0.55f, 0.2f), OmniRange = range, LightEnergy = 1.4f, Visible = false });

    /// <summary>The sign of all levels: a shield with two crossed swords on arms that reach back to the building.</summary>
    static void WeaponSmithSign(Node3D root, Vector3 at, float s)
    {
        var sign = Group(root, at);
        sign.Scale = new Vector3(s, s, s);
        foreach (float x in new[] { -0.14f, 0.14f }) Beam(sign, new Vector3(x, -0.05f, 0.03f), new Vector3(x, -0.1f, 0.34f), 0.06f, WoodDark);
        foreach (float q in new[] { -1f, 1f })
        {
            float z = q * 0.012f;
            Beam(sign, new Vector3(-q * 0.34f, -0.34f, z), new Vector3(q * 0.4f, 0.42f, z), 0.075f, Cream, 0.022f);
            Beam(sign, new Vector3(-q * 0.4f, -0.22f, z - 0.004f), new Vector3(-q * 0.22f, -0.4f, z - 0.004f), 0.05f, Brass, 0.05f);
            Beam(sign, new Vector3(-q * 0.4f, -0.4f, z), new Vector3(-q * 0.3f, -0.3f, z), 0.05f, WoodDark, 0.04f);
        }
        Cyl(sign, 0.24f, 0.24f, 0.05f, Red, new Vector3(0, 0, -0.05f), new Vector3(90, 0, 0), 16);
        Ring(sign, 0.21f, 0.27f, Brass, new Vector3(0, 0, -0.055f), new Vector3(90, 0, 0), 16);
        Ball(sign, 0.07f, Brass, new Vector3(0, 0, -0.08f), null, 7);
    }

    /// <summary>Swords hanging on a board at a front wall; foot = ground at the wall.</summary>
    static void WeaponSmithRack(Node3D root, Vector3 foot, int n)
    {
        Box(root, n * 0.18f + 0.06f, 0.06f, 0.16f, WoodDark, foot + new Vector3(0, 0.78f, -0.07f));
        for (int i = 0; i < n; i++)
        {
            float x = (i - (n - 1) / 2f) * 0.18f;
            Box(root, 0.045f, 0.56f, 0.02f, Steel, foot + new Vector3(x, 0.52f, -0.14f));
            Box(root, 0.13f, 0.035f, 0.045f, Brass, foot + new Vector3(x, 0.82f, -0.14f));
            Box(root, 0.035f, 0.14f, 0.035f, i == 1 ? Red : WoodDark, foot + new Vector3(x, 0.9f, -0.14f));
        }
    }
}
