using Godot;

namespace Gnomeworks.World;

// 0.45 the Burg (8×8 m, gate at the front, −Z): four round corner towers with pointed roofs, curtain walls with
// battlements, a gatehouse with a portcullis and a high keep in the courtyard. The "Guard" node holds four archers on the
// corner towers; the view shows them while the castle is manned.
public static partial class DefenseModels
{
    static Node3D Castle(float height)
    {
        var root = new Node3D();
        const float half = 3.0f, wall = 3.3f, tower = 5.0f, KeepZ = 0.5f;
        // Courtyard and curtain walls.
        Box(root, new Vector3(6.8f, 0.16f, 6.8f), StoneDark, new Vector3(0, 0.02f, 0));
        for (int side = 0; side < 4; side++)
        {
            var w = new Node3D { RotationDegrees = new Vector3(0, side * 90, 0) };
            root.AddChild(w);
            Box(w, new Vector3(5.6f, wall + 0.6f, 0.65f), StoneLight, new Vector3(0, (wall - 0.6f) * 0.5f, -half));
            Box(w, new Vector3(5.6f, 0.35f, 0.85f), StoneDark, new Vector3(0, 0.12f, -half));
            Box(w, new Vector3(5.6f, 0.12f, 0.75f), StoneMid, new Vector3(0, wall - 0.35f, -half));
            for (int i = 0; i < 7; i++)
                Box(w, new Vector3(0.38f, 0.5f, 0.26f), StoneMid, new Vector3(-1.95f + i * 0.65f, wall + 0.25f, -half - 0.19f));
            if (side == 0) continue;
            foreach (float x in new[] { -1.2f, 0f, 1.2f }) Box(w, new Vector3(0.12f, 0.75f, 0.06f), StoneDark, new Vector3(x, 1.8f, -half - 0.33f));
        }
        // Gatehouse: two pillars, arch beam, dark opening with a portcullis.
        foreach (float x in new[] { -1.0f, 1.0f }) Box(root, new Vector3(0.7f, wall + 1.1f, 1.2f), StoneMid, new Vector3(x, (wall + 1.1f) * 0.5f, -half - 0.1f));
        Box(root, new Vector3(2.78f, 1.0f, 1.28f), StoneLight, new Vector3(0, wall + 0.4f, -half - 0.1f));
        foreach (float x in new[] { -1.1f, -0.37f, 0.37f, 1.1f }) Box(root, new Vector3(0.4f, 0.4f, 1.12f), StoneMid, new Vector3(x, wall + 1.1f, -half - 0.1f));
        Box(root, new Vector3(1.4f, 2.5f, 0.1f), StakeDark, new Vector3(0, 1.25f, -half - 0.68f));
        foreach (float x in new[] { -0.5f, -0.25f, 0f, 0.25f, 0.5f }) Box(root, new Vector3(0.06f, 2.4f, 0.06f), Iron, new Vector3(x, 1.25f, -half - 0.75f));
        foreach (float y in new[] { 0.6f, 1.3f, 2.0f }) Box(root, new Vector3(1.35f, 0.06f, 0.05f), Iron, new Vector3(0, y, -half - 0.75f));
        foreach (float x in new[] { -1.0f, 1.0f }) Box(root, new Vector3(0.46f, 1.5f, 0.04f), Cloth, new Vector3(x, 2.5f, -half - 0.73f));
        // Keep with battlements, windows and the clan's flag.
        float keep = height - 2.2f;
        Box(root, new Vector3(2.8f, keep, 2.8f), StoneLight, new Vector3(0, keep * 0.5f, KeepZ));
        Box(root, new Vector3(3.1f, 0.4f, 3.1f), StoneDark, new Vector3(0, 0.2f, KeepZ));
        for (float y = 2.2f; y < keep - 0.6f; y += 1.8f) Box(root, new Vector3(2.88f, 0.1f, 2.88f), StoneMid, new Vector3(0, y, KeepZ));
        Box(root, new Vector3(3.3f, 0.35f, 3.3f), StoneDark, new Vector3(0, keep, KeepZ));
        for (int side = 0; side < 4; side++)
        {
            var w = new Node3D { Position = new Vector3(0, 0, KeepZ), RotationDegrees = new Vector3(0, side * 90, 0) };
            root.AddChild(w);
            foreach (float x in new[] { -1.35f, -0.67f, 0f, 0.67f, 1.35f }) Box(w, new Vector3(0.38f, 0.5f, 0.28f), StoneMid, new Vector3(x, keep + 0.4f, -1.5f));
            foreach (float x in new[] { -0.65f, 0.65f }) Box(w, new Vector3(0.24f, 0.7f, 0.06f), StoneDark, new Vector3(x, keep - 1.4f, -1.42f));
        }
        Cyl(root, 0.05f, 0.05f, 2.2f, Beam, new Vector3(0, keep + 1.2f, KeepZ), null, 6);
        Box(root, new Vector3(1.1f, 0.62f, 0.03f), Cloth, new Vector3(0.57f, keep + 1.95f, KeepZ));
        // Corner towers.
        var guard = new Node3D { Name = "Guard", Visible = false };
        for (int i = 0; i < 4; i++)
        {
            float x = i % 2 == 0 ? -half : half, z = i < 2 ? -half : half;
            Cyl(root, 0.82f, 0.92f, tower + 0.6f, StoneLight, new Vector3(x, (tower - 0.6f) * 0.5f, z), null, 12);
            Cyl(root, 0.96f, 0.98f, 0.45f, StoneDark, new Vector3(x, 0.15f, z), null, 12);
            Cyl(root, 0.89f, 0.89f, 0.1f, StoneMid, new Vector3(x, 2.4f, z), null, 12);
            Cyl(root, 0.98f, 0.84f, 0.4f, StoneDark, new Vector3(x, tower, z), null, 12);
            for (int k = 0; k < 8; k++)
            {
                float a = k * Mathf.Tau / 8f;
                Box(root, new Vector3(0.38f, 0.42f, 0.18f), StoneMid, new Vector3(x + Mathf.Sin(a) * 0.88f, tower + 0.4f, z + Mathf.Cos(a) * 0.88f), new Vector3(0, Mathf.RadToDeg(a), 0));
            }
            if (z > 0) // the rear towers are roofed, the front ones stay open for the archers
            {
                foreach (float sx in new[] { -0.5f, 0.5f })
                foreach (float sz in new[] { -0.5f, 0.5f })
                    Box(root, new Vector3(0.12f, 1.5f, 0.12f), Beam, new Vector3(x + sx, tower + 0.9f, z + sz));
                Cyl(root, 0.02f, 1.12f, 1.5f, Roof, new Vector3(x, tower + 2.4f, z), null, 12);
            }
            var g = new Node3D { Position = new Vector3(x, tower + 0.2f, z), RotationDegrees = new Vector3(0, z < 0 ? 0 : 180, 0) };
            guard.AddChild(g);
            Cyl(g, 0.16f, 0.2f, 0.75f, Cloth, new Vector3(0, 0.38f, 0), null, 8);
            g.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.15f, Height = 0.3f, RadialSegments = 10, Rings = 6 }, MaterialOverride = Skin, Position = new Vector3(0, 0.9f, 0) });
            Cyl(g, 0.17f, 0.17f, 0.06f, Iron, new Vector3(0, 1.02f, 0), null, 10);
            Box(g, new Vector3(0.05f, 0.95f, 0.05f), Bow, new Vector3(0.12f, 0.6f, -0.28f));
            Box(g, new Vector3(0.24f, 0.07f, 0.07f), Skin, new Vector3(0.06f, 0.62f, -0.2f));
        }
        root.AddChild(guard);
        return root;
    }
}
