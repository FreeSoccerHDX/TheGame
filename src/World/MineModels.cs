using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 3D model of the mine (0.13, src/Game/Mine.cs; 0.15: 4×4): a rock hill over the footprint with a
// timber-framed tunnel driven into it at the front (−Z), rails leading out, a mine cart with stones, a small
// stone heap and a lantern. Same conventions as BuildingModels: origin at the footprint centre on the
// ground, front towards −Z. Hooked into BuildingModels.Create. Workers walk to MineRules.Portal.
public static class MineModels
{
    static StandardMaterial3D _moss, _floor, _rock, _rockDark, _rockLight, _wood, _woodDark, _iron, _dark, _lamp, _stone;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f, float metal = 0f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough, Metallic = metal };

    static StandardMaterial3D Rock => Mat(ref _rock, new Color(0.47f, 0.45f, 0.42f));
    static StandardMaterial3D RockDark => Mat(ref _rockDark, new Color(0.36f, 0.35f, 0.33f));
    static StandardMaterial3D RockLight => Mat(ref _rockLight, new Color(0.58f, 0.56f, 0.52f));
    static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.50f, 0.34f, 0.19f));
    static StandardMaterial3D WoodDark => Mat(ref _woodDark, new Color(0.30f, 0.19f, 0.11f));
    static StandardMaterial3D Iron => Mat(ref _iron, new Color(0.26f, 0.26f, 0.28f), 0.55f, 0.6f);
    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.62f, 0.60f, 0.56f));
    static StandardMaterial3D Dark => _dark ??= new StandardMaterial3D { AlbedoColor = new Color(0.03f, 0.025f, 0.02f), Roughness = 1f, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
    static StandardMaterial3D Lamp => _lamp ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(1f, 0.78f, 0.4f),
        EmissionEnabled = true,
        Emission = new Color(1f, 0.7f, 0.3f),
        EmissionEnergyMultiplier = 2.2f,
    };

    /// <summary>Model of a mine id (or any def with a "mine" block), or null.</summary>
    public static Node3D Create(string id, BuildingDef def) =>
        id == MineRules.Mine || id == "mine" || MineRules.IsMine(def) ? Mine() : null;

    static MeshInstance3D Box(Node3D parent, Vector3 size, Material mat, Vector3 pos, Vector3? rotDeg = null)
    {
        var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat, Position = pos };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        parent.AddChild(mi);
        return mi;
    }

    /// <summary>A faceted boulder (low-poly sphere, squashed and turned).</summary>
    static void Boulder(Node3D parent, float r, Vector3 scale, Material mat, Vector3 pos, float yaw)
    {
        parent.AddChild(new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = r, Height = r * 2, RadialSegments = 6, Rings = 2 },
            MaterialOverride = mat,
            Position = pos,
            Scale = scale,
            RotationDegrees = new Vector3(0, yaw, 0),
        });
    }

    static StandardMaterial3D _face, _grassTop;

    /// <summary>
    /// 0.35: sets a placed mine into the cliff behind it (MineRules.FaceRise ≥ MineRules.MinFaceRise): rock slabs from the
    /// hill's back up to the face's height and a grass cap at the top edge, so the portal reads as driven into the level
    /// above. 0.36: deeper into the wall (MineRules.IntoWall), wider, bigger plates and a heavy portal frame. Removed again when the face is lower (open ground at rocks). Local +Z = behind the portal.
    /// </summary>
    public static void SetIntoCliff(Node3D node, float rise, float scale = 1f)
    {
        var old = node.GetNodeOrNull<Node3D>("CliffSet");
        bool want = rise >= MineRules.MinFaceRise;
        if (old != null)
        {
            if (want && old.HasMeta("rise") && Mathf.Abs((float)old.GetMeta("rise") - rise) < 0.3f && Mathf.Abs(old.Scale.X - scale) < 1e-3f) return;
            node.RemoveChild(old);
            old.QueueFree();
        }
        if (!want) return;
        // 0.37: drawn for the 4×4 mine; a bigger one scales the whole set uniformly (the face height stays: top / scale).
        scale = Mathf.Max(0.25f, scale);
        var set = new Node3D { Name = "CliffSet", Scale = new Vector3(scale, scale, scale) };
        set.SetMeta("rise", rise);
        var face = Mat(ref _face, new Color(0.44f, 0.45f, 0.5f));
        float top = Mathf.Min(rise, 16f) / scale;
        // 0.36 (playtest: "sehr schlecht an den Berg angepasst"): the rock mass reaches MineRules.IntoWall m and more into
        // the face (a cliff leans back as it rises, so the upper plates sit deeper), wider than the footprint, so no gap
        // shows between the hill and the wall from any side. Everything inside the terrain is simply hidden by it.
        const float back = 2f; // the back edge of the 4×4 footprint
        float into = MineRules.IntoWall;
        // Lower block: from inside the hill to IntoWall behind the back edge, 5.6 m wide.
        Box(set, new Vector3(5.6f, top * 0.6f + 0.6f, into + 1.6f), face, new Vector3(0f, (top * 0.6f + 0.6f) / 2 - 0.6f, back + into / 2 - 0.6f), new Vector3(-3, 0, 0));
        // Upper block, set back with the face, up to the top edge.
        // (Its top stays 0.3 m below the plateau edge, so the cliff's own rim stays on top and nothing sticks out above it.)
        Box(set, new Vector3(5.0f, top * 0.5f, into + 2.2f), face, new Vector3(0f, top * 0.75f - 0.3f, back + into / 2 + 1.0f), new Vector3(-4, 2, 0));
        // Big leaning plates on the face above the portal and at both sides (turned, so it reads as broken rock).
        Box(set, new Vector3(2.6f, top * 0.85f + 0.4f, 0.9f), face, new Vector3(-1.55f, top * 0.42f, back + 0.25f), new Vector3(-9, 14, 4));
        Box(set, new Vector3(2.5f, top * 0.8f + 0.4f, 0.9f), RockDark, new Vector3(1.6f, top * 0.4f, back + 0.3f), new Vector3(-8, -12, -3));
        Box(set, new Vector3(3.2f, 1.1f, 1.4f), RockLight, new Vector3(0.1f, Mathf.Max(3.3f, top * 0.55f), back + 0.4f), new Vector3(-12, 4, 2));
        // Side wings: from beside the portal back into the wall, so the hill grows out of the face.
        foreach (float side in new[] { -1f, 1f })
        {
            Box(set, new Vector3(1.4f, top * 0.5f + 0.8f, into + 3.6f), side < 0 ? RockDark : face,
                new Vector3(side * 2.55f, (top * 0.5f + 0.8f) / 2 - 0.5f, back + into / 2 - 1.4f), new Vector3(-4, side * 7, side * -5));
            Boulder(set, 1.25f, new Vector3(1.0f, Mathf.Max(1f, top / 3.2f), 1.1f), side < 0 ? face : RockDark,
                new Vector3(side * 2.55f, top * 0.25f, back - 0.9f), side * 25);
            Boulder(set, 0.8f, new Vector3(1.2f, 0.9f, 1.0f), RockLight, new Vector3(side * 2.5f, 0.35f, -1.2f), side * 40);
        }
        // A heavy timber frame in front of the portal and props shoring the face above it (the gallery goes into the rock).
        foreach (float x in new[] { -0.92f, 0.92f })
            Box(set, new Vector3(0.3f, 2.35f, 0.3f), WoodDark, new Vector3(x, 1.17f, -1.62f), new Vector3(0, 0, x < 0 ? 2 : -2));
        Box(set, new Vector3(2.35f, 0.32f, 0.38f), WoodDark, new Vector3(0f, 2.38f, -1.62f));
        Box(set, new Vector3(0.24f, top * 0.7f, 0.24f), Wood, new Vector3(-0.8f, 2.4f + top * 0.3f, back - 0.9f), new Vector3(-22, 0, 4));
        Box(set, new Vector3(0.24f, top * 0.7f, 0.24f), Wood, new Vector3(0.8f, 2.4f + top * 0.3f, back - 0.9f), new Vector3(-22, 0, -4));
        // Grass on the top edge, like the plateau above.
        var grass = Mat(ref _grassTop, new Color(0.33f, 0.48f, 0.22f), 1f);
        Boulder(set, 1.0f, new Vector3(3.0f, 0.3f, 1.4f), grass, new Vector3(0f, top + 0.1f, back + into + 1.6f), 0);
        node.AddChild(set);
    }

    static Node3D Mine()
    {
        // 0.15: a 4×4 hill of rock with the tunnel driven into it (the old model was a door frame before a few
        // boulders). The rock mass rises to about 3.6 m at the back and wraps the portal; the tunnel is an open,
        // black-lined gallery 1 m deep with a second timber set inside, so it reads as going into the mountain.
        var root = new Node3D();
        // The hill: a wide core and boulders piled on it (they reach a little below the ground for slopes).
        Boulder(root, 2.0f, new Vector3(1.0f, 0.95f, 0.75f), RockDark, new Vector3(0f, 0.7f, 1.0f), 10);
        Boulder(root, 1.05f, new Vector3(1.0f, 1.0f, 1.0f), Rock, new Vector3(-0.75f, 2.25f, 0.85f), 30);
        Boulder(root, 0.95f, new Vector3(1.0f, 0.95f, 1.0f), RockLight, new Vector3(0.75f, 2.45f, 1.0f), -25);
        Boulder(root, 0.65f, Vector3.One, Rock, new Vector3(0.05f, 3.05f, 1.05f), 60);
        Boulder(root, 0.95f, new Vector3(1.0f, 1.15f, 1.05f), Rock, new Vector3(-1.45f, 0.8f, -0.25f), 15);
        Boulder(root, 0.95f, new Vector3(1.0f, 1.1f, 1.0f), RockDark, new Vector3(1.45f, 0.85f, -0.2f), -35);
        Boulder(root, 0.55f, new Vector3(1.0f, 0.8f, 1.0f), RockLight, new Vector3(-1.55f, 0.3f, -1.35f), 40);
        Boulder(root, 0.5f, new Vector3(1.0f, 0.8f, 1.0f), Rock, new Vector3(1.6f, 0.28f, -1.3f), -10);
        Boulder(root, 0.7f, new Vector3(1.0f, 0.9f, 1.0f), RockDark, new Vector3(-1.5f, 1.6f, 0.6f), 5);
        Boulder(root, 0.7f, new Vector3(1.0f, 0.9f, 1.0f), Rock, new Vector3(1.5f, 1.7f, 0.55f), 50);
        // Rock face around the portal: blocks left, right and over the lintel.
        Box(root, new Vector3(0.75f, 1.95f, 0.7f), RockDark, new Vector3(-1.0f, 0.95f, -1.3f), new Vector3(0, 6, -3));
        Box(root, new Vector3(0.75f, 2.05f, 0.7f), Rock, new Vector3(1.0f, 1.0f, -1.28f), new Vector3(0, -5, 4));
        Box(root, new Vector3(2.3f, 0.75f, 0.85f), Rock, new Vector3(0f, 2.25f, -1.15f), new Vector3(8, 0, 3));
        Boulder(root, 0.55f, new Vector3(1.4f, 0.7f, 1.0f), RockLight, new Vector3(-0.35f, 2.65f, -0.95f), 20);
        // A little green on top: the mine is dug into a hill.
        var moss = Mat(ref _moss, new Color(0.30f, 0.42f, 0.20f), 1f);
        Boulder(root, 0.35f, new Vector3(1.3f, 0.5f, 1.0f), moss, new Vector3(-0.5f, 3.05f, 0.9f), 0);
        Boulder(root, 0.3f, new Vector3(1.2f, 0.5f, 1.1f), moss, new Vector3(0.65f, 3.2f, 1.25f), 40);
        Boulder(root, 0.25f, new Vector3(1.2f, 0.5f, 1.0f), moss, new Vector3(1.55f, 2.2f, 0.4f), 10);
        // The gallery: black walls, ceiling and end, open at the front.
        const float tw = 1.12f, th = 1.55f, front = -1.6f, back = -0.55f;
        float depth = back - front, mid = (back + front) / 2;
        Box(root, new Vector3(tw, th, 0.08f), Dark, new Vector3(0f, th / 2, back));
        foreach (float x in new[] { -tw / 2, tw / 2 })
            Box(root, new Vector3(0.08f, th, depth), Dark, new Vector3(x, th / 2, mid));
        Box(root, new Vector3(tw, 0.08f, depth), Dark, new Vector3(0f, th, mid));
        Box(root, new Vector3(tw, 0.03f, depth), Mat(ref _floor, new Color(0.12f, 0.10f, 0.08f), 1f), new Vector3(0f, 0.015f, mid));
        // Timber sets: the portal frame and one inside the tunnel.
        foreach (var (z, mat, scale) in new[] { (front - 0.06f, Wood, 1f), (-1.05f, WoodDark, 0.92f) })
        {
            foreach (float x in new[] { -0.6f, 0.6f })
                Box(root, new Vector3(0.2f * scale, 1.72f * scale, 0.2f), mat, new Vector3(x * scale, 0.86f * scale, z), new Vector3(0, 0, x < 0 ? 3 : -3));
            Box(root, new Vector3(1.55f * scale, 0.22f, 0.26f), mat, new Vector3(0f, 1.74f * scale, z));
        }
        foreach (float x in new[] { -0.6f, 0.6f })
            Box(root, new Vector3(0.26f, 0.12f, 0.26f), WoodDark, new Vector3(x, 0.06f, front - 0.06f));
        Box(root, new Vector3(1.2f, 0.12f, 0.1f), WoodDark, new Vector3(0f, 1.93f, front - 0.1f)); // sign board
        Box(root, new Vector3(0.18f, 0.16f, 0.2f), WoodDark, new Vector3(-0.42f, 1.6f, front - 0.06f), new Vector3(0, 0, 40)); // bracing
        Box(root, new Vector3(0.18f, 0.16f, 0.2f), WoodDark, new Vector3(0.42f, 1.6f, front - 0.06f), new Vector3(0, 0, -40));
        Box(root, new Vector3(0.5f, 0.04f, 0.03f), Iron, new Vector3(0f, 1.94f, front - 0.17f), new Vector3(0, 0, 30)); // crossed picks
        Box(root, new Vector3(0.5f, 0.04f, 0.03f), Iron, new Vector3(0f, 1.94f, front - 0.17f), new Vector3(0, 0, -30));
        // Rails from inside the tunnel out to the edge, on sleepers.
        foreach (float x in new[] { -0.22f, 0.22f })
            Box(root, new Vector3(0.05f, 0.05f, 1.45f), Iron, new Vector3(x, 0.06f, -1.27f));
        for (int i = 0; i < 5; i++)
            Box(root, new Vector3(0.65f, 0.04f, 0.12f), WoodDark, new Vector3(0f, 0.03f, -0.7f - i * 0.3f));
        // The cart with stones just outside the portal.
        var cart = new Node3D { Position = new Vector3(0f, 0f, -1.85f) };
        root.AddChild(cart);
        Box(cart, new Vector3(0.6f, 0.32f, 0.42f), Wood, new Vector3(0f, 0.3f, 0f));
        Box(cart, new Vector3(0.64f, 0.05f, 0.46f), Iron, new Vector3(0f, 0.47f, 0f));
        foreach (float x in new[] { -0.22f, 0.22f })
        foreach (float z in new[] { -0.14f, 0.14f })
            cart.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.08f, BottomRadius = 0.08f, Height = 0.05f, RadialSegments = 8, Rings = 1 },
                MaterialOverride = Iron,
                Position = new Vector3(x, 0.1f, z),
                RotationDegrees = new Vector3(0, 0, 90),
            });
        Boulder(cart, 0.13f, Vector3.One, Stone, new Vector3(-0.12f, 0.5f, 0.02f), 0);
        Boulder(cart, 0.12f, Vector3.One, RockLight, new Vector3(0.12f, 0.52f, -0.05f), 40);
        Boulder(cart, 0.1f, Vector3.One, Stone, new Vector3(0.02f, 0.58f, 0.08f), 80);
        // A heap of broken stone and a few props beside the portal.
        Boulder(root, 0.22f, Vector3.One, Stone, new Vector3(-1.1f, 0.12f, -1.85f), 0);
        Boulder(root, 0.18f, Vector3.One, RockLight, new Vector3(-0.9f, 0.1f, -1.9f), 30);
        Boulder(root, 0.16f, Vector3.One, Stone, new Vector3(-1.02f, 0.3f, -1.82f), 70);
        for (int i = 0; i < 3; i++)
            Box(root, new Vector3(0.09f, 0.09f, 1.1f), WoodDark, new Vector3(1.05f + i * 0.11f, 0.05f + (i == 1 ? 0.09f : 0f), -1.85f), new Vector3(0, 90, 0));
        // A lantern on the right post.
        Box(root, new Vector3(0.05f, 0.05f, 0.18f), Iron, new Vector3(0.78f, 1.35f, front - 0.12f));
        Box(root, new Vector3(0.12f, 0.16f, 0.12f), Lamp, new Vector3(0.82f, 1.22f, front - 0.2f));
        return root;
    }
}
