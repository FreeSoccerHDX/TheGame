using Godot;

namespace Gnomeworks.World;

// 0.45 the Burg (8×8 m, gate at the front, −Z): four round corner towers with pointed roofs, curtain walls with
// battlements, a gatehouse with a portcullis and a high keep in the courtyard. The "Guard" node holds four archers on the
// corner towers; the view shows them while the castle is manned.
public static partial class DefenseModels
{
    static Node3D Castle(float height)
    {
        var root = Look48.CastleBody(height); // 0.48
        const float half = 3.0f, tower = 5.0f;
        // An archer on every corner tower.
        var guard = new Node3D { Name = "Guard", Visible = false };
        for (int i = 0; i < 4; i++)
        {
            float x = i % 2 == 0 ? -half : half, z = i < 2 ? -half : half;
            var g = new Node3D { Position = new Vector3(x, tower + 0.2f, z), RotationDegrees = new Vector3(0, z < 0 ? 0 : 180, 0) };
            guard.AddChild(g);
            Cyl(g, 0.16f, 0.2f, 0.75f, Cloth, new Vector3(0, 0.38f, 0), null, 8);
            g.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.15f, Height = 0.3f, RadialSegments = 10, Rings = 6 }, MaterialOverride = Skin, Position = new Vector3(0, 0.9f, 0) });
            Cyl(g, 0.17f, 0.17f, 0.06f, Iron, new Vector3(0, 1.02f, 0), null, 10);
            Box(g, new Vector3(0.05f, 0.95f, 0.05f), Bow, new Vector3(0.12f, 0.6f, -0.28f));
            Box(g, new Vector3(0.24f, 0.07f, 0.07f), Skin, new Vector3(0.06f, 0.62f, -0.2f));
        }
        root.AddChild(guard);
        BakeLater("castle/Guard", guard);
        return root;
    }
}
