using Godot;

namespace Gnomeworks.World;

// 0.49 (package K): the Gewächshaus (6x6): a glass house with a brass frame on a stone foot; beds with little apple trees, warm
// tubes under the ridge that glow while somebody works, a tank and a fan more per level. Part of IndustryModels46.
public static partial class IndustryModels46
{
    static StandardMaterial3D _pane, _leaf, _leafLight, _apple, _soil;

    static StandardMaterial3D Pane => _pane ??= new StandardMaterial3D
    {
        AlbedoColor = new Color(0.72f, 0.92f, 0.94f, 0.26f), Roughness = 0.08f, Metallic = 0.1f,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
    };
    static StandardMaterial3D Leaf => Mat(ref _leaf, new Color(0.25f, 0.50f, 0.20f));
    static StandardMaterial3D LeafLight => Mat(ref _leafLight, new Color(0.42f, 0.64f, 0.26f));
    static StandardMaterial3D AppleRed => Mat(ref _apple, new Color(0.82f, 0.16f, 0.12f), 0.5f);
    static StandardMaterial3D Soil => Mat(ref _soil, new Color(0.27f, 0.18f, 0.12f), 1f);

    static Node3D Greenhouse()
    {
        var root = new Node3D();
        const float half = 2.5f, front = -1.9f, back = 2.6f, mid = (front + back) / 2, depth = back - front;
        const float foot = 0.55f, eaves = 2.1f, rise = 1.75f, ridge = eaves + rise;
        float slope = Mathf.Sqrt(half * half + rise * rise), tilt = Mathf.RadToDeg(Mathf.Atan2(rise, half));

        Box(root, 5.8f, 0.1f, 5.8f, SmeltModels.StoneDark, 0, 0.05f, 0);
        // Stone foot, open at the door.
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.24f, foot, depth + 0.24f, SmeltModels.Stone, s * half, 0.1f + foot / 2, mid);
            Box(root, 1.745f, foot, 0.24f, SmeltModels.Stone, s * (half - 0.9975f), 0.1f + foot / 2 - 0.004f, front);
        }
        Box(root, half * 2 - 0.2f, foot, 0.24f, SmeltModels.Stone, 0, 0.1f + foot / 2 - 0.004f, back);

        // Glass: side walls, both ends with their gables, the roof.
        float wall = eaves - foot - 0.1f, wallY = foot + 0.1f + wall / 2;
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.03f, wall, depth - 0.1f, Pane, s * half, wallY, mid);
            Box(root, slope, 0.03f, depth + 0.1f, Pane, s * half / 2, eaves + rise / 2, mid, new Vector3(0, 0, -s * tilt));
            Box(root, 1.6f, wall, 0.03f, Pane, s * (half - 0.95f), wallY, front);
        }
        Box(root, half * 2 - 0.1f, wall, 0.03f, Pane, 0, wallY, back);
        foreach (float z in new[] { front, back })
            root.AddChild(new MeshInstance3D { Mesh = new PrismMesh { Size = new Vector3(half * 2 - 0.1f, rise - 0.04f, 0.03f) }, MaterialOverride = Pane, Position = new Vector3(0, eaves + rise / 2 - 0.02f, z) });

        // Brass frame: posts and rafters every 1.1 m, eaves, a purlin on each side and the ridge.
        const int bays = 4;
        for (int i = 0; i <= bays; i++)
        {
            float z = front + depth * i / bays;
            foreach (float s in new[] { -1f, 1f })
            {
                Box(root, 0.09f, eaves - foot, 0.09f, Brass, s * half, foot + (eaves - foot) / 2 + 0.05f, z);
                Box(root, slope, 0.08f, 0.08f, Brass, s * half / 2, eaves + rise / 2 + 0.03f, z, new Vector3(0, 0, -s * tilt));
            }
        }
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.13f, 0.11f, depth + 0.26f, Brass, s * half, eaves + 0.03f, mid);
            Box(root, 0.07f, 0.07f, depth + 0.16f, Brass, s * half * 0.5f, eaves + rise * 0.5f + 0.07f, mid);
        }
        Box(root, 0.16f, 0.14f, depth + 0.3f, Brass, 0, ridge + 0.05f, mid);
        foreach (float z in new[] { front, back }) Box(root, half * 2, 0.08f, 0.1f, Brass, 0, eaves + 0.012f, z);

        // Door: a brass frame, two glass leaves standing open.
        foreach (float s in new[] { -1f, 1f })
        {
            Box(root, 0.1f, eaves - 0.1f, 0.13f, Brass, s * 0.62f, 0.1f + (eaves - 0.1f) / 2, front);
            Box(root, 0.03f, 1.7f, 0.56f, Pane, s * 0.64f, 1.0f, front - 0.36f);
            foreach (float y in new[] { 0.17f, 1.86f }) Box(root, 0.06f, 0.07f, 0.58f, Brass, s * 0.64f, y, front - 0.36f);
        }

        // Beds with little apple trees, a path between them.
        Box(root, 1.0f, 0.04f, depth - 0.3f, SmeltModels.Stone, 0, 0.12f, mid);
        foreach (float s in new[] { -1f, 1f })
        {
            float x = s * 1.42f;
            Box(root, 1.5f, 0.36f, depth - 0.5f, SmeltModels.Wood, x, 0.28f, mid + 0.02f);
            Box(root, 1.36f, 0.06f, depth - 0.64f, Soil, x, 0.47f, mid + 0.02f);
            for (int i = 0; i < 4; i++)
            {
                float z = front + 0.72f + i * 1.02f, h = 0.62f + 0.12f * ((i + (s > 0 ? 1 : 0)) % 3);
                Cyl(root, 0.05f, 0.07f, h, SmeltModels.WoodDark, x, 0.48f + h / 2, z, null, 6);
                float r = 0.42f + 0.05f * (i % 2);
                root.AddChild(Ball(r, i % 2 == 0 ? Leaf : LeafLight, x, 0.5f + h + r * 0.55f, z));
                for (int k = 0; k < 4; k++)
                {
                    float a = k * 1.57f + i * 0.6f + 0.4f;
                    root.AddChild(Ball(0.085f, AppleRed, x + Mathf.Cos(a) * r * 0.95f, 0.5f + h + r * (0.35f + 0.22f * (k % 2)), z + Mathf.Sin(a) * r * 0.95f, 8));
                }
            }
            // Warm tubes over the beds glow while somebody works.
            Lamp(Cyl(root, 0.06f, 0.06f, depth - 0.6f, GlowOff, s * 1.1f, eaves + 0.42f, mid, new Vector3(90, 0, 0), 8), "coil");
            foreach (float z in new[] { front + 0.6f, back - 0.6f }) Cyl(root, 0.02f, 0.02f, 0.55f, SmeltModels.Iron, s * 1.1f, eaves + 0.72f, z, null, 6);
        }
        // A basket of apples and a watering can at the door.
        Cyl(root, 0.3f, 0.23f, 0.34f, SmeltModels.WoodDark, -1.35f, 0.27f, front - 0.5f, null, 10);
        for (int k = 0; k < 5; k++) root.AddChild(Ball(0.1f, AppleRed, -1.35f + Mathf.Cos(k * 1.26f) * 0.14f, 0.47f, front - 0.5f + Mathf.Sin(k * 1.26f) * 0.14f, 8));
        Cyl(root, 0.13f, 0.17f, 0.3f, Copper, 1.25f, 0.25f, front - 0.55f, null, 10);
        Cyl(root, 0.025f, 0.035f, 0.42f, Copper, 1.45f, 0.36f, front - 0.55f, new Vector3(0, 0, -52), 6);

        // Level 2: a water tank at the back left with its pipe along the wall.
        var two = Level(root, 2);
        Cyl(two, 0.42f, 0.42f, 1.5f, Boiler, -2.3f, 0.86f, front - 0.52f, null, 14);
        foreach (float y in new[] { 0.35f, 1.35f }) Cyl(two, 0.46f, 0.46f, 0.08f, Brass, -2.3f, y, front - 0.52f, null, 14);
        two.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.42f, Height = 0.42f, RadialSegments = 14, Rings = 4, IsHemisphere = true }, MaterialOverride = Brass, Position = new Vector3(-2.3f, 1.605f, front - 0.52f) });
        Cyl(two, 0.05f, 0.05f, depth, Copper, -half - 0.2f, 1.0f, mid, new Vector3(90, 0, 0), 8);
        // Level 3: a coil at the door and a fan in the front gable.
        var three = Level(root, 3);
        Coil(three, 2.3f, 0.1f, front - 0.5f, 1.15f);
        Gear(three, 0.42f, 10, Brass, new Vector3(0, eaves + 0.72f, front - 0.16f), 0, 1.4f, 0.09f);
        Cyl(three, 0.05f, 0.05f, 0.3f, SmeltModels.Iron, 0, eaves + 0.72f, front - 0.02f, new Vector3(90, 0, 0), 8);
        return root;
    }

    static MeshInstance3D Ball(float r, Material m, float x, float y, float z, int sides = 12) =>
        new() { Mesh = new SphereMesh { Radius = r, Height = r * 1.8f, RadialSegments = sides, Rings = sides / 2 }, MaterialOverride = m, Position = new Vector3(x, y, z) };
}
