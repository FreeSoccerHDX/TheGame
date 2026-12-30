using System;
using Godot;

namespace Gnomeworks.World;

static partial class Look48
{
    /// <summary>0.52.1: the model for every look, null = not drawn anew. Its model number is 930.</summary>
    static Func<Look, Node3D> StoneHouseRise => StoneHouseLevels;

    static readonly StandardMaterial3D StoneHouseBlue = C(0.25f, 0.39f, 0.52f);

    /// <summary>Light stone walls with a few standing-out stones and strong corners.</summary>
    static void StoneHouseBody(Node3D root, float w, float h, float d, float y, float cx, float cz, Random rng)
    {
        Box(root, w, h, d, Ashlars[1], new Vector3(cx, y + h / 2, cz));
        for (int s = 0; s < 4; s++) StoneWall(Face(root, s, w, d, y, cx, cz), (s % 2 == 0 ? w : d) - 0.5f, h, Ashlars, rng, 0.42f, 0.3f);
        int n = Math.Max(2, Mathf.RoundToInt(h / 0.42f));
        foreach (float sx in DwellSides)
        foreach (float sz in DwellSides)
            for (int i = 0; i < n; i++)
            {
                bool wide = i % 2 == 0;
                Box(root, wide ? 0.42f : 0.26f, h / n - 0.02f, wide ? 0.26f : 0.42f, StoneLight,
                    new Vector3(cx + sx * (w / 2 - (wide ? 0.15f : 0.08f)), y + (i + 0.5f) * h / n, cz + sz * (d / 2 - (wide ? 0.08f : 0.15f))));
            }
    }

    static void StoneHouseSill(Node3D root, float w, float d, float y, float cx, float cz) => Box(root, w + 0.22f, 0.15f, d + 0.22f, StoneLight, new Vector3(cx, y, cz));

    /// <summary>A low garden wall along X between two posts.</summary>
    static void StoneHouseFence(Node3D root, float x0, float x1, float z)
    {
        Box(root, x1 - x0, 0.45f, 0.22f, Stone, new Vector3((x0 + x1) / 2, 0.225f, z));
        Box(root, x1 - x0, 0.08f, 0.3f, StoneLight, new Vector3((x0 + x1) / 2, 0.48f, z));
        foreach (float x in new[] { x0, x1 }) Box(root, 0.3f, 0.72f, 0.33f, StoneDark, new Vector3(x, 0.36f, z));
    }

    /// <summary>1 = a cottage of one floor with a garden; 2 = two floors with a gabled cross wing;
    /// 3 = the manor: high hipped roof, a big round tower, a wing, a portico with a terrace.</summary>
    static Node3D StoneHouseLevels(Look k)
    {
        var root = new Node3D();
        var rng = Start(930);
        int level = Math.Clamp(k.Step, 0, 2);
        var blue = StoneHouseBlue;
        Box(root, 5.9f, 0.05f, 5.9f, DwellYard, new Vector3(0, 0.025f, 0));
        if (level == 0)
        {
            const float w = 4.1f, d = 3.5f, y = 0.28f, h = 2.2f, cz = 0.45f, eave = y + h;
            Box(root, w + 0.35f, y, d + 0.35f, StoneDark, new Vector3(0, y / 2, cz));
            StoneHouseBody(root, w, h, d, y, 0, cz, rng);
            var front = Face(root, 0, w, d, y, 0, cz);
            Door(front, 0, 0, 0.86f, 1.42f, blue, StoneLight, true);
            foreach (float x in new[] { -1.32f, 1.32f }) DwellPane(front, x, 1.15f, 0.55f, 0.72f, WoodDark, blue);
            foreach (int s in new[] { 1, 3 })
            {
                foreach (float x in new[] { -0.85f, 0.85f }) DwellPane(Face(root, s, w, d, y, 0, cz), x, 1.15f, 0.5f, 0.7f, WoodDark);
                DwellPane(Face(root, s, w, d, eave, 0, cz), 0, 0.6f, 0.45f, 0.5f, WoodDark);
            }
            foreach (float x in new[] { -1.1f, 1.1f }) DwellPane(Face(root, 2, w, d, y, 0, cz), x, 1.15f, 0.55f, 0.72f, WoodDark, blue);
            Gable(Group(root, new Vector3(0, 0, cz)), w, d, eave, 1.9f, 0.2f, 0.25f, 5, 0.55f, 0.06f, Slate, Ashlars[2], WoodDark, rng);
            Chimney(root, new Vector3(1.25f, eave + 0.9f, cz + 0.5f), 0.55f, 1.6f, Masonry, rng);
            // The front garden behind a low wall, the wood pile at the side.
            StoneHouseFence(root, -2.75f, -0.8f, -2.72f);
            StoneHouseFence(root, 0.8f, 2.75f, -2.72f);
            for (int i = 0; i < 3; i++) Box(root, 0.8f + i % 2 * 0.15f, 0.06f, 0.36f, StoneLight, new Vector3(i % 2 * 0.08f, 0.06f, -2.55f + i * 0.46f));
            foreach (float s in DwellSides)
            {
                Box(root, 1.5f, 0.1f, 0.75f, Soil, new Vector3(s * 1.75f, 0.08f, -2.05f));
                for (int i = 0; i < 3; i++) Plant(root, new Vector3(s * (1.25f + i * 0.5f), 0.12f, -2.05f), 0.2f, i % 2 == 0 ? Red : Gold, rng);
            }
            Logs(root, new Vector3(2.6f, 0.05f, 0.7f), 0, 3, 0.12f, 1.3f, rng);
            return root;
        }
        if (level == 1)
        {
            const float w = 3.8f, d = 4.2f, y = 0.32f, h = 4.2f, cx = -0.8f, cz = 0.55f, eave = y + h, ww = 2.1f, wd = 5.1f, wx = 1.7f, wz = 0.1f;
            Box(root, w + 0.3f, y, d + 0.3f, StoneDark, new Vector3(cx, y / 2, cz));
            Box(root, ww + 0.28f, y + 0.02f, wd + 0.3f, StoneDark, new Vector3(wx, y / 2 + 0.01f, wz));
            StoneHouseBody(root, w, h, d, y, cx, cz, rng);
            StoneHouseBody(root, ww, h, wd, y, wx, wz, rng);
            StoneHouseSill(root, w, d, y + 2.15f, cx, cz);
            StoneHouseSill(root, ww, wd, y + 2.16f, wx, wz);
            var front = Face(root, 0, w, d, y, 0, cz);
            const float dx = -0.15f;
            Door(front, dx, 0, 0.9f, 1.45f, blue, StoneLight, true);
            foreach (float yy in new[] { 1.15f, 3.2f }) DwellPane(front, -1.85f, yy, 0.56f, 0.8f, WoodDark, blue);
            DwellPane(front, dx, 3.2f, 0.56f, 0.8f, WoodDark, blue);
            // A porch roof on two posts.
            foreach (float s in DwellSides) Box(root, 0.13f, 1.98f, 0.13f, WoodDark, new Vector3(dx + s * 0.66f, 0.99f, cz - d / 2 - 0.8f));
            DwellHip(root, 1.6f, 1.05f, 0.9f, 0.3f, 0.35f, Slate[0], new Vector3(dx, 1.97f, cz - d / 2 - 0.45f));
            var wing = Face(root, 0, ww, wd, y, wx, wz);
            DwellPane(wing, 0, 1.15f, 1.15f, 1.0f, WoodDark);
            FlowerBox(wing, 0, 0.42f, 1.3f, Red);
            DwellPane(wing, 0, 3.2f, 0.62f, 0.85f, WoodDark, blue);
            RoundWindow(Face(root, 0, ww, wd, eave, wx, wz), 0, 0.55f, 0.24f, StoneLight);
            foreach (float yy in new[] { 1.15f, 3.2f })
            {
                foreach (float x in new[] { -1.5f, 0f, 1.5f }) DwellPane(Face(root, 1, ww, wd, y, wx, wz), x, yy, 0.55f, 0.8f, WoodDark);
                foreach (float x in new[] { -1.1f, 1.1f }) DwellPane(Face(root, 3, w, d, y, cx, cz), x, yy, 0.55f, 0.8f, WoodDark);
                foreach (float x in new[] { -0.9f, 0.7f }) DwellPane(Face(root, 2, w, d, y, cx, cz), x, yy, 0.55f, 0.8f, WoodDark);
                DwellPane(Face(root, 2, ww, wd, y, wx, wz), 0, yy, 0.55f, 0.8f, WoodDark);
            }
            Gable(Group(root, new Vector3(cx, 0, cz)), w, d, eave, 2.0f, 0.16f, 0.22f, 6, 0.6f, 0.06f, Slate, Ashlars[2], WoodDark, rng);
            FrontGable(root, wx, wz, wd, ww, eave + 0.02f, 1.55f, 4, 0.6f, Slate, Ashlars[2], WoodDark, rng);
            Chimney(root, new Vector3(-2.0f, eave + 1.0f, cz + 0.6f), 0.55f, 1.75f, Masonry, rng);
            Chimney(root, new Vector3(1.0f, eave + 0.7f, cz + 0.75f), 0.55f, 2.05f, Masonry, rng);
            StoneHouseFence(root, -2.75f, -1.1f, -2.72f);
            Box(root, 1.5f, 0.1f, 0.9f, Soil, new Vector3(-2.0f, 0.08f, -2.0f));
            for (int i = 0; i < 3; i++) Plant(root, new Vector3(-2.5f + i * 0.5f, 0.12f, -2.0f), 0.22f, i % 2 == 0 ? Cream : Red, rng);
            Box(root, 1.3f, 0.2f, 1.1f, Stone, new Vector3(dx, 0.1f, -2.0f));
            return root;
        }
        {
            const float w = 5.2f, d = 3.9f, y = 0.5f, h = 4.7f, cz = 0.8f, eave = y + h, ww = 1.95f, wd = 2.4f, wx = 1.82f, wz = -1.55f, rise = 2.1f;
            var tones = Slate;
            Box(root, w + 0.4f, y, d + 0.3f, StoneDark, new Vector3(0, y / 2, cz));
            Box(root, ww + 0.2f, y + 0.02f, wd + 0.2f, StoneDark, new Vector3(wx, y / 2 + 0.01f, wz));
            StoneHouseBody(root, w, h, d, y, 0, cz, rng);
            StoneHouseBody(root, ww, h + 0.3f, wd, y, wx, wz, rng);
            StoneHouseSill(root, w, d, y + 2.4f, 0, cz);
            StoneHouseSill(root, ww, wd, y + 2.41f, wx, wz);
            StoneHouseSill(root, w + 0.12f, d + 0.06f, eave, 0, cz);
            var front = Face(root, 0, w, d, y, 0, cz);
            Door(front, 0, 0, 0.95f, 1.6f, blue, StoneLight, true);
            DwellPane(front, 0, 3.55f, 0.8f, 1.35f, Brass);
            // Portico: two columns carry the balcony; a wide stair leads up.
            const float bz = -1.9f, by = y + 2.35f;
            Box(root, 1.6f, y - 0.02f, 1.1f, StoneLight, new Vector3(0, y / 2 - 0.01f, -1.65f));
            for (int i = 0; i < 2; i++) Box(root, 1.6f, 0.34f - i * 0.17f, 0.26f, i == 0 ? Stone : StoneLight, new Vector3(0, 0.17f - i * 0.085f, -2.32f - i * 0.25f));
            foreach (float s in DwellSides) Cyl(root, 0.11f, 0.14f, by - y, StoneLight, new Vector3(s * 0.66f, (y + by) / 2, bz - 0.12f), null, 10);
            Box(root, 1.65f, 0.16f, 1.1f, StoneLight, new Vector3(0, by + 0.03f, -1.62f));
            for (int i = 0; i <= 6; i++) Box(root, 0.06f, 0.5f, 0.06f, StoneLight, new Vector3(-0.75f + i * 0.25f, by + 0.34f, -2.1f));
            Box(root, 1.65f, 0.09f, 0.14f, StoneLight, new Vector3(0, by + 0.6f, -2.1f));
            // The wing with its own gable.
            var wing = Face(root, 0, ww, wd, y, wx, wz);
            DwellPane(wing, 0, 1.25f, 1.05f, 1.15f, Brass);
            DwellPane(wing, 0, 3.6f, 0.62f, 1.05f, Brass, blue);
            RoundWindow(Face(root, 0, ww, wd, eave + 0.3f, wx, wz), 0, 0.6f, 0.26f, Brass);
            foreach (float yy in new[] { 1.25f, 3.6f })
            {
                DwellPane(Face(root, 1, ww, wd, y, wx, wz), -0.3f, yy, 0.6f, 1.0f, Brass);
                foreach (int s in new[] { 1, 3 })
                    foreach (float x in new[] { 0f, 1.15f }) DwellPane(Face(root, s, w, d, y, 0, cz), s == 1 ? x : -x, yy, 0.6f, 1.0f, Brass);
                foreach (float x in new[] { -1.7f, 0f, 1.7f }) DwellPane(Face(root, 2, w, d, y, 0, cz), x, yy, 0.6f, 1.0f, Brass);
            }
            // High hipped roof with dormers and a crest.
            DwellRoof(root, w + 0.5f, d + 0.45f, w - 2.3f, 0.4f, rise, 6, tones, new Vector3(0, eave + 0.07f, cz));
            Crest(root, new Roof(0, cz, w - 2.4f, eave - 0.045f, rise, d));
            foreach (int s in new[] { 0, 2 })
                foreach (float x in s == 0 ? new[] { 0.14f } : new[] { -1.4f, 0f, 1.4f }) DwellDormer(Face(root, s, w, d, eave, 0, cz), x, 0.2f, 1.0f, StoneLight, Copper, Brass);
            FrontGable(root, wx, wz + 0.5f, wd + 1.0f, ww, eave + 0.3f, 1.6f, 5, 0.6f, tones, Ashlars[2], WoodDark, rng);
            foreach (float x in new[] { -1.0f, 1.45f }) Chimney(root, new Vector3(x, eave + 1.3f, cz + 0.55f), 0.58f, 1.85f, Masonry, rng);
            // The great tower at the left corner.
            const float r = 1.12f, th = 6.75f;
            var at = new Vector3(-1.85f, 0, -1.65f);
            Frustum(root, r + 0.08f, r + 0.16f, y + 0.03f, StoneDark, at + new Vector3(0, (y + 0.03f) / 2, 0), 12);
            Frustum(root, r, r, th - y, Ashlars[1], at + new Vector3(0, (th + y) / 2, 0), 12);
            foreach (float ty in new[] { y + 2.41f, eave - 0.02f }) Frustum(root, r + 0.1f, r + 0.1f, 0.16f, StoneLight, at + new Vector3(0, ty, 0), 12);
            Frustum(root, r + 0.2f, r + 0.02f, 0.3f, StoneLight, at + new Vector3(0, th - 0.05f, 0), 12);
            foreach (float a in new[] { -30f, 0f, 30f, 90f })
                foreach (float ty in new[] { y + 1.25f, y + 3.6f, y + 5.3f })
                {
                    float rad = Mathf.DegToRad(a);
                    if (a == -30f && ty < y + 5f) continue; // the portico is close
                    DwellPane(Group(root, at + new Vector3(-Mathf.Sin(rad), 0, -Mathf.Cos(rad)) * (r * 0.966f), a), 0, ty, 0.36f, 0.9f, Brass);
                }
            Spire(root, at + new Vector3(0, th + 0.1f, 0), r + 0.33f, 0.04f, 2.6f, 7, 12, tones);
            Cyl(root, 0.03f, 0.05f, 0.9f, Brass, at + new Vector3(0, th + 3.05f, 0), null, 7);
            Ball(root, 0.13f, Brass, at + new Vector3(0, th + 2.8f, 0));
            Box(root, 0.6f, 0.34f, 0.04f, blue, at + new Vector3(0.32f, th + 3.3f, 0));
        }
        return root;
    }
}
