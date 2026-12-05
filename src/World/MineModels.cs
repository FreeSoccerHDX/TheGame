using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 3D model of the mine (0.13, src/Game/Mine.cs): a faceted rock mound over the 3×3 footprint with a
// timber-framed tunnel portal at the front (−Z), rails leading out, a mine cart with stones, a small
// stone heap and a lantern. Same conventions as BuildingModels: origin at the footprint centre on the
// ground, front towards −Z. Hooked into BuildingModels.Create. Workers walk to MineRules.Portal.
public static class MineModels
{
    static StandardMaterial3D _rock, _rockDark, _rockLight, _wood, _woodDark, _iron, _dark, _lamp, _stone;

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

    static Node3D Mine()
    {
        var root = new Node3D();
        // The rock mound: big boulders at the back, smaller ones framing the portal.
        Boulder(root, 1.45f, new Vector3(1.15f, 1.0f, 0.95f), Rock, new Vector3(0f, 0.95f, 0.55f), 10);
        Boulder(root, 1.0f, new Vector3(1.1f, 1.05f, 1.0f), RockDark, new Vector3(-0.95f, 0.75f, 0.2f), 35);
        Boulder(root, 1.0f, new Vector3(1.0f, 1.1f, 1.1f), RockDark, new Vector3(0.95f, 0.8f, 0.25f), -20);
        Boulder(root, 0.9f, new Vector3(1.0f, 0.8f, 1.0f), RockLight, new Vector3(0.3f, 2.0f, 0.75f), 60);
        Boulder(root, 0.55f, new Vector3(1.0f, 0.9f, 1.0f), Rock, new Vector3(-1.15f, 0.35f, -0.65f), 15);
        Boulder(root, 0.5f, new Vector3(1.0f, 0.85f, 1.0f), RockLight, new Vector3(1.2f, 0.32f, -0.6f), -40);
        // The portal: a dark tunnel mouth in a timber frame.
        Box(root, new Vector3(1.0f, 1.5f, 0.3f), Dark, new Vector3(0f, 0.75f, -0.86f));
        foreach (float x in new[] { -0.6f, 0.6f })
        {
            Box(root, new Vector3(0.2f, 1.7f, 0.2f), Wood, new Vector3(x, 0.85f, -0.98f), new Vector3(0, 0, x < 0 ? 3 : -3));
            Box(root, new Vector3(0.24f, 0.12f, 0.24f), WoodDark, new Vector3(x, 0.06f, -0.98f));
        }
        Box(root, new Vector3(1.55f, 0.22f, 0.26f), Wood, new Vector3(0f, 1.74f, -0.98f));
        Box(root, new Vector3(1.2f, 0.1f, 0.12f), WoodDark, new Vector3(0f, 1.92f, -1.0f)); // sign board
        Box(root, new Vector3(0.18f, 0.16f, 0.2f), WoodDark, new Vector3(-0.42f, 1.6f, -0.98f), new Vector3(0, 0, 40)); // bracing
        Box(root, new Vector3(0.18f, 0.16f, 0.2f), WoodDark, new Vector3(0.42f, 1.6f, -0.98f), new Vector3(0, 0, -40));
        // Crossed picks on the sign.
        Box(root, new Vector3(0.5f, 0.04f, 0.03f), Iron, new Vector3(0f, 1.93f, -1.07f), new Vector3(0, 0, 30));
        Box(root, new Vector3(0.5f, 0.04f, 0.03f), Iron, new Vector3(0f, 1.93f, -1.07f), new Vector3(0, 0, -30));
        // Rails and sleepers out of the tunnel.
        foreach (float x in new[] { -0.22f, 0.22f })
            Box(root, new Vector3(0.05f, 0.05f, 1.2f), Iron, new Vector3(x, 0.06f, -1.05f));
        for (int i = 0; i < 4; i++)
            Box(root, new Vector3(0.65f, 0.04f, 0.12f), WoodDark, new Vector3(0f, 0.03f, -0.55f - i * 0.3f));
        // The cart with stones on the rails.
        var cart = new Node3D { Position = new Vector3(0f, 0f, -1.38f) };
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
        // A heap of broken stone beside the portal.
        Boulder(root, 0.2f, Vector3.One, Stone, new Vector3(-0.95f, 0.12f, -1.2f), 0);
        Boulder(root, 0.17f, Vector3.One, RockLight, new Vector3(-0.75f, 0.1f, -1.32f), 30);
        Boulder(root, 0.15f, Vector3.One, Stone, new Vector3(-0.88f, 0.28f, -1.25f), 70);
        // A lantern on the right post.
        Box(root, new Vector3(0.05f, 0.05f, 0.18f), Iron, new Vector3(0.78f, 1.35f, -1.05f));
        Box(root, new Vector3(0.12f, 0.16f, 0.12f), Lamp, new Vector3(0.82f, 1.22f, -1.12f));
        return root;
    }
}
