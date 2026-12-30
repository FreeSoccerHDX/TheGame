using System;
using System.Collections.Generic;
using Godot;

namespace Gnomeworks.World;

// The smelter (5 × 5): one squat furnace beside a wooden shed, two furnaces with a stone hall between them, three with a great
// hall, galleries and gas pipes. The shared parts of the smithy, the smelter and the blast furnace stand here, too.
static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 920.</summary>
    static Func<Look, Node3D> SmelterRise => SmelterLevels;

    static readonly StandardMaterial3D SmelterGround = C(0.50f, 0.41f, 0.29f);
    static readonly StandardMaterial3D[] SmelterOre = { C(0.52f, 0.28f, 0.19f), C(0.45f, 0.24f, 0.17f), StoneDark }, SmelterCoal = { Coal, Coal, C(0.19f, 0.19f, 0.21f) };

    static Node3D SmelterLevels(Look k)
    {
        var root = new Node3D();
        var rng = Start(920);
        var fires = new List<(Vector3 Size, Vector3 At)>();
        if (k.Step == 0) SmelterSmall(root, fires, rng);
        else if (k.Step == 1) SmelterDouble(root, fires, rng);
        else SmelterGreat(root, fires, rng);
        SmelterFires(root, SteamModels.FireName, SmeltModels.CoalMat, fires);
        return root;
    }

    /// <summary>Level 1: a shed of boards on a stone foot and one furnace on trodden ground.</summary>
    static void SmelterSmall(Node3D root, List<(Vector3, Vector3)> fires, Random rng)
    {
        const float y = 0.06f, w = 2.2f, d = 2.2f, cx = -0.72f, cz = 0.3f, h = 1.62f;
        Box(root, 4.8f, y, 4.7f, SmelterGround, new Vector3(0, y / 2, 0));
        Box(root, w, h, d, Boards[2], new Vector3(cx, y + h / 2, cz));
        for (int s = 0; s < 4; s++)
        {
            var face = Face(root, s, w, d, y, cx, cz);
            BoardWall(Group(face, new Vector3(0, 0.5f, 0)), w, h - 0.5f, Boards, rng, 0.22f);
            StoneWall(Group(face, new Vector3(0, 0, -0.02f)), w, 0.54f, Masonry, rng, 0.27f, 1f);
            Frame(face, w, h, 0f, false, 0.14f);
        }
        FrontGable(root, cx, cz, d, w, y + h, 0.85f, 5, 0.32f, Boards, Boards[1], WoodDark, rng);
        var front = Face(root, 0, w, d, y, cx, cz);
        SmelterDoor(front, 0.3f, 0.85f, 1.3f);
        Window(front, -0.6f, 0.95f, 0.36f, 0.4f);
        Window(Face(root, 3, w, d, y, cx, cz), 0f, 0.95f, 0.5f, 0.4f);
        SmelterFurnace(root, new Vector3(1.28f, y, 0.4f), 0.84f, 0.85f, 0.76f, 0.5f, 3.0f, 2, false, fires, rng);
        SmelterSmoke(root, new Vector3(1.28f, 3.45f, 0.4f));
        SmelterGlow(root, new Vector3(1.0f, 0.9f, -1.1f), 4.5f);
        Heap(root, new Vector3(1.7f, y, -1.65f), 0.42f, 0.26f, 16, SmelterOre, rng);
        SmelterBars(root, new Vector3(-1.6f, y, -1.6f), 3, 0.6f);
        Crate(root, new Vector3(0.62f, y, -1.35f), 0.42f, 12);
        Box(root, 0.34f, 0.08f, 0.34f, Coal, new Vector3(0.62f, y + 0.43f, -1.35f), new Vector3(0, 12, 0));
        SmelterFence(root, new Vector3(-2.25f, y, -1.9f), new Vector3(-2.25f, y, 2.15f), 5);
        SmelterFence(root, new Vector3(-2.25f, y, 2.15f), new Vector3(2.25f, y, 2.15f), 5);
    }

    /// <summary>Level 2: a stone hall with its gable to the front between two furnaces.</summary>
    static void SmelterDouble(Node3D root, List<(Vector3, Vector3)> fires, Random rng)
    {
        const float y = 0.08f, w = 2.3f, d = 3.5f, cz = 0.25f, h = 2.2f;
        Yard(root, 4.85f, 4.8f, 0f, y, 0.8f, rng);
        StoneBody(root, w, h, d, y, Masonry, rng, 0, cz, 0.275f);
        FrontGable(root, 0, cz, d, w, y + h, 1.15f, 6, 0.36f, Slate, Boards[2], WoodDark, rng);
        var front = Face(root, 0, w, d, y, 0, cz);
        SmelterDoor(front, 0f, 1.0f, 1.55f);
        RoundWindow(front, 0f, h + 0.38f, 0.22f, WoodDark);
        foreach (float s in new[] { -1f, 1f })
        {
            SmelterFurnace(root, new Vector3(s * 1.64f, y, 0.45f), 0.76f, 1.15f, 0.72f, 0.45f, 4.35f, 3, false, fires, rng);
            Window(Face(root, s > 0 ? 1 : 3, w, d, y, 0, cz), -s * 1.3f, 1.2f, 0.5f, 0.5f);
            Lantern(root, new Vector3(s * 0.8f, 1.5f, cz - d / 2 - 0.12f), 1.3f);
        }
        SmelterSmoke(root, new Vector3(-1.64f, 4.8f, 0.45f), new Vector3(1.64f, 4.8f, 0.45f));
        SmelterGlow(root, new Vector3(0, 1.0f, -1.9f), 5.5f);
        Heap(root, new Vector3(1.72f, y, -1.6f), 0.5f, 0.28f, 22, SmelterOre, rng);
        SmelterBars(root, new Vector3(-1.65f, y, -1.75f), 4, 0.7f);
        SmelterBay(root, new Vector3(1.75f, y, 1.75f), 1.1f, 0.9f, SmelterCoal, rng);
        Logs(root, new Vector3(-1.75f, y, 1.8f), 90, 4, 0.13f, 1.0f, rng);
    }

    /// <summary>Level 3: a two-storey hall, two tall furnaces beside it, the great one behind it with a gallery and gas pipes.</summary>
    static void SmelterGreat(Node3D root, List<(Vector3, Vector3)> fires, Random rng)
    {
        const float y = 0.1f, w = 2.5f, d = 2.5f, cz = -0.75f, h = 2.9f;
        Yard(root, 4.95f, 4.95f, 0f, y, 0.6f, rng);
        SmelterWalls(root, w, h, d, y, 0, cz, 0.415f, rng, 0);
        foreach (int s in new[] { 1, 3 }) StoneWall(Face(root, s, w, d, y, 0, cz), d - 0.2f, h, Ashlars, rng, 0.415f, 0.35f);
        foreach (int s in new[] { 0, 1, 3 }) Box(Face(root, s, w, d, y, 0, cz), (s == 0 ? w : d) + 0.14f, 0.13f, 0.16f, StoneLight, new Vector3(0, 1.85f, 0));
        FrontGable(root, 0, cz, d, w, y + h, 1.15f, 6, 0.36f, CopperTiles, Ashlars[1], WoodDark, rng);
        var front = Face(root, 0, w, d, y, 0, cz);
        SmelterDoor(front, 0f, 1.1f, 1.5f);
        foreach (float x in new[] { -0.62f, 0f, 0.62f }) Window(front, x, 2.4f, 0.36f, 0.6f);
        RoundWindow(front, 0f, h + 0.42f, 0.24f, Brass);
        foreach (float s in new[] { -1f, 1f })
        {
            SmelterFurnace(root, new Vector3(s * 1.72f, y, -0.45f), 0.74f, 1.35f, 0.7f, 0.46f, 4.9f, 4, true, fires, rng);
            Lantern(root, new Vector3(s * 0.85f, 1.45f, cz - d / 2 - 0.12f), 1.4f);
            // A bunker of stone behind each side furnace; its roof leans on the great furnace's plinth.
            SmelterWalls(root, 1.3f, 1.7f, 1.9f, y, s * 1.75f, 1.42f, 0.425f, rng, s > 0 ? 1 : 3, 2);
            Gable(Group(root, new Vector3(s * 1.75f, 0, 1.42f), 90), 1.9f, 1.3f, y + 1.7f, 0.55f, 0.05f, 0.08f, 3, 0.36f, 0.05f, CopperTiles, Ashlars[2], WoodDark, rng);
            Window(Face(root, s > 0 ? 1 : 3, 1.3f, 1.9f, y, s * 1.75f, 1.42f), 0, 1.1f, 0.6f, 0.45f);
            // Gas pipes from the side furnaces to the great one.
            PipeRun(root, 0.12f, Copper, new[] { new Vector3(s * 1.72f, 4.55f, -0.45f), new Vector3(s * 1.72f, 4.55f, 1.4f), new Vector3(s * 0.55f, 4.55f, 1.4f) });
        }
        SmelterFurnace(root, new Vector3(0, y, 1.42f), 1.04f, 2.2f, 0.98f, 0.62f, 6.3f, 4, true, null, rng);
        var top = new Vector3(0, 5.35f, 1.42f);
        Cyl(root, 1.05f, 0.74f, 0.26f, Iron, top + new Vector3(0, -0.13f, 0), null, 18);
        Cyl(root, 1.08f, 1.08f, 0.07f, Copper, top + new Vector3(0, 0.03f, 0), null, 18);
        for (int i = 0; i < 12; i++) Cyl(root, 0.022f, 0.022f, 0.36f, Iron, top + new Vector3(Mathf.Sin(i * Mathf.Tau / 12) * 1.02f, 0.24f, Mathf.Cos(i * Mathf.Tau / 12) * 1.02f), null, 5);
        Ring(root, 0.995f, 1.045f, Brass, top + new Vector3(0, 0.42f, 0), null, 18);
        SmelterSmoke(root, new Vector3(0, 6.8f, 1.42f), new Vector3(-1.72f, 5.4f, -0.45f), new Vector3(1.72f, 5.4f, -0.45f));
        SmelterGlow(root, new Vector3(0, 1.0f, -2.2f), 6f);
        Heap(root, new Vector3(1.8f, y, -1.95f), 0.4f, 0.26f, 18, SmelterOre, rng);
        SmelterBars(root, new Vector3(-1.75f, y, -1.95f), 4, 0.75f);
    }

    // ---------------------------------------------------------------- shared by the three fire buildings

    /// <summary>A furnace: a square masonry plinth with a glowing mouth in front, a round brick shaft with iron bands, a collar on top.</summary>
    static void SmelterFurnace(Node3D root, Vector3 at, float half, float plinth, float r0, float r1, float top, int bands, bool rich, List<(Vector3, Vector3)> fires, Random rng)
    {
        StoneBody(root, 2 * half, plinth, 2 * half, at.Y, rich ? Ashlars : Masonry, rng, at.X, at.Z, plinth / Mathf.Round(plinth / (rich ? 0.44f : 0.3f)));
        float y0 = at.Y + plinth;
        Cyl(root, r0 + 0.02f, half + 0.03f, 0.1f, StoneLight, new Vector3(at.X, y0 + 0.05f, at.Z), null, 14);
        SmelterShaft(root, new Vector3(at.X, y0 + 0.06f, at.Z), r0, r1, top - y0 - 0.06f, bands, rng);
        Cyl(root, r1 + 0.16f, r1 + 0.03f, 0.2f, rich ? Copper : Iron, new Vector3(at.X, top + 0.1f, at.Z), null, 14);
        Cyl(root, r1 + 0.16f, r1 + 0.16f, 0.12f, Iron, new Vector3(at.X, top + 0.25f, at.Z), null, 14);
        Cyl(root, r1 - 0.02f, r1 - 0.02f, 0.03f, Dark, new Vector3(at.X, top + 0.315f, at.Z), null, 14);
        if (fires != null) SmelterMouth(root, new Vector3(at.X, at.Y, at.Z - half), Mathf.Min(0.62f, half * 0.75f), Mathf.Min(0.72f, plinth * 0.66f), fires);
    }

    /// <summary>A body of dressed stone with corner stones; only the given sides get single stones (the others are hidden).</summary>
    static void SmelterWalls(Node3D root, float w, float h, float d, float y, float cx, float cz, float course, Random rng, params int[] sides)
    {
        Box(root, w, h, d, Joint, new Vector3(cx, y + h / 2, cz));
        foreach (int s in sides) StoneWall(Face(root, s, w, d, y, cx, cz), (s % 2 == 0 ? w : d) - 0.2f, h, Ashlars, rng, course);
        int n = Mathf.RoundToInt(h / 0.36f);
        foreach (float x in new[] { -1f, 1f })
        foreach (float z in new[] { -1f, 1f })
            for (int i = 0; i < n; i++)
                Box(root, i % 2 == 0 ? 0.32f : 0.2f, h / n - 0.02f, i % 2 == 0 ? 0.2f : 0.32f, StoneLight,
                    new Vector3(cx + x * (w / 2 - (i % 2 == 0 ? 0.13f : 0.07f)), y + (i + 0.5f) * h / n, cz + z * (d / 2 - (i % 2 == 0 ? 0.07f : 0.13f))));
    }

    /// <summary>A round brick shaft of plain courses with single bricks standing out, and iron bands.</summary>
    static void SmelterShaft(Node3D root, Vector3 at, float r0, float r1, float height, int bands, Random rng)
    {
        int n = Mathf.RoundToInt(height / 0.27f);
        float step = height / n;
        for (int c = 0; c < n; c++)
        {
            float r = Mathf.Lerp(r0, r1, (c + 0.5f) / n), cy = (c + 0.5f) * step;
            Cyl(root, r - c % 2 * 0.02f, r - c % 2 * 0.02f, step + 0.004f, Bricks[(c * 2 + c / 3) % Bricks.Length], at + new Vector3(0, cy, 0), null, 12);
            _detail = true;
            for (int i = 0; i < 2; i++)
            {
                float a = i * Mathf.Pi + R(rng, 0, Mathf.Pi);
                Box(root, r * 0.42f, step - 0.05f, 0.1f, Pick(rng, Bricks), at + new Vector3(Mathf.Sin(a) * (r - 0.045f), cy, Mathf.Cos(a) * (r - 0.045f)), new Vector3(0, Mathf.RadToDeg(a), 0));
            }
            _detail = false;
        }
        for (int b = 0; b < bands; b++)
        {
            float t = (b + 0.5f) / bands, r = Mathf.Lerp(r0, r1, t) + 0.035f;
            Cyl(root, r, r + 0.01f, 0.1f, Iron, at + new Vector3(0, t * height, 0), null, 12);
        }
    }

    /// <summary>A mouth in a wall that looks to the front (−z): jambs, a brick arch, black inside; its embers join <paramref name="fires"/>.</summary>
    static void SmelterMouth(Node3D root, Vector3 foot, float w, float h, List<(Vector3, Vector3)> fires)
    {
        foreach (float s in new[] { -1f, 1f }) Box(root, 0.16f, h, 0.24f, StoneLight, foot + new Vector3(s * (w / 2 + 0.07f), h / 2, -0.06f));
        for (int i = 0; i < 5; i++)
        {
            float a = Mathf.Pi * (i + 0.5f) / 5;
            Box(root, 0.17f, w * 0.42f, 0.27f + i % 2 * 0.04f, Bricks[i % 3], foot + new Vector3(Mathf.Cos(a) * (w / 2 + 0.05f), h + Mathf.Sin(a) * w * 0.3f, -0.07f), new Vector3(0, 0, Mathf.RadToDeg(a)));
        }
        Box(root, w + 0.02f, h + 0.1f, 0.1f, Dark, foot + new Vector3(0, h / 2 + 0.05f, -0.02f));
        Box(root, w + 0.36f, 0.12f, 0.36f, StoneDark, foot + new Vector3(0, 0.06f, -0.14f));
        fires.Add((new Vector3(w * 0.86f, h * 0.72f, 0.05f), foot + new Vector3(0, 0.12f + h * 0.36f, -0.085f)));
    }

    /// <summary>All fires of a building as one part with the name the game lights: every hearth glows at once.</summary>
    static MeshInstance3D SmelterFires(Node3D root, string name, Material cold, List<(Vector3 Size, Vector3 At)> fires)
    {
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        foreach (var (size, at) in fires) tool.AppendFrom(new BoxMesh { Size = size }, 0, new Transform3D(Basis.Identity, at));
        var mi = new MeshInstance3D { Name = name, Mesh = tool.Commit(), MaterialOverride = cold };
        root.AddChild(mi);
        return mi;
    }

    /// <summary>Smoke over one or several stacks (SteamModels.Animate moves it).</summary>
    static void SmelterSmoke(Node3D root, params Vector3[] tops)
    {
        SteamModels.AddSmoke(root, tops[0]);
        for (int i = 1; i < tops.Length; i++) SteamModels.MoreSmoke(root, tops[i]);
    }

    static void SmelterGlow(Node3D root, Vector3 at, float range) =>
        root.AddChild(new OmniLight3D { Name = SmeltModels.LightName, Position = at, LightColor = new Color(1f, 0.55f, 0.2f), OmniRange = range, LightEnergy = 1.6f, Visible = false });

    /// <summary>A plank door that stands ajar before a dark opening, named Door; x on the face, on the ground.</summary>
    static void SmelterDoor(Node3D face, float x, float w, float h, float t = 0.14f)
    {
        Box(face, w, h, 0.05f, Dark, new Vector3(x, h / 2, -0.04f));
        foreach (float s in new[] { -1f, 1f }) Box(face, t, h, t + 0.06f, WoodDark, new Vector3(x + s * (w + t) / 2, h / 2, -0.05f));
        Box(face, w + 2.6f * t, t, t + 0.1f, WoodDark, new Vector3(x, h + t / 2, -0.05f));
        var door = Group(face, new Vector3(x + w / 2, 0, -0.12f), -35);
        door.Name = "Door";
        for (int i = 0; i < 4; i++) Box(door, w / 4 - 0.01f, h - 0.06f, 0.05f, Boards[i % 2], new Vector3(-(i + 0.5f) * w / 4, h / 2 + 0.01f, 0));
        foreach (float q in new[] { 0.22f, 0.78f }) Box(door, w * 0.94f, h * 0.06f, 0.03f, Iron, new Vector3(-w / 2, h * q, -0.035f));
        Box(face, w + 0.3f, 0.06f, 0.34f, StoneLight, new Vector3(x, 0.02f, -0.2f));
    }

    /// <summary>Stacked metal bars on two bearers.</summary>
    static void SmelterBars(Node3D root, Vector3 at, int n, float len)
    {
        foreach (float z in new[] { -0.3f, 0.3f }) Box(root, n * 0.2f, 0.06f, 0.08f, WoodDark, at + new Vector3(0, 0.03f, z * len));
        for (int row = 0; row < n - 1; row++)
        for (int i = 0; i < n - row; i++)
            Box(root, 0.17f, 0.11f, len, (i + row) % 2 == 0 ? Steel : Metal(0.63f, 0.66f, 0.71f), at + new Vector3((i - (n - row - 1) / 2f) * 0.2f, 0.11f + row * 0.112f, (i + row) % 2 * 0.03f));
    }

    /// <summary>A bay of planks, open to the front, with a heap in it.</summary>
    static void SmelterBay(Node3D root, Vector3 at, float w, float d, StandardMaterial3D[] goods, Random rng)
    {
        foreach (var (x, z, a, b) in new[] { (0f, d / 2, w, 0.08f), (-w / 2, 0f, 0.08f, d), (w / 2, 0f, 0.08f, d) })
            for (int i = 0; i < 2; i++) Box(root, a - i * 0.012f, 0.22f, b - i * 0.012f, Boards[i + 1], at + new Vector3(x, 0.11f + i * 0.22f, z));
        Heap(root, at, Mathf.Min(w, d) * 0.4f, 0.24f, 16, goods, rng);
    }

    /// <summary>A plain fence of posts and two rails.</summary>
    static void SmelterFence(Node3D root, Vector3 a, Vector3 b, int posts, float h = 0.55f)
    {
        for (int i = 0; i < posts; i++) Box(root, 0.09f, h, 0.09f, WoodDark, a.Lerp(b, i / (posts - 1f)) + new Vector3(0, h / 2, 0));
        foreach (float y in new[] { 0.45f, 0.82f }) Beam(root, a + new Vector3(0, h * y, 0), b + new Vector3(0, h * y, 0), 0.05f, Wood);
    }
}
