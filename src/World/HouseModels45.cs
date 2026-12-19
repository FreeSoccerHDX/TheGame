using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.45 models of the dwellings (rules: src/Game/Housing45.cs). One building, three looks by Building.Tier: the Hütte
// (low log hut with a thatched roof), the Haus (VillageModels.House, timber frame) and the Großes Haus (two floors, tiled
// roof with a dormer). The Langhaus (8×5, curved thatch on low log walls) and the Steinhaus (6×6, two floors of ashlar,
// slate roof). Same conventions as VillageModels: origin at the footprint centre on the ground, front towards −Z.
public static partial class VillageModels
{
    static StandardMaterial3D _tile, _tileDark, _slate, _slateDark, _ashlar, _ashlarDark, _log;

    static StandardMaterial3D Tile => Mat(ref _tile, new Color(0.62f, 0.29f, 0.19f));
    static StandardMaterial3D TileDark => Mat(ref _tileDark, new Color(0.44f, 0.20f, 0.14f));
    static StandardMaterial3D Slate => Mat(ref _slate, new Color(0.30f, 0.36f, 0.44f), 0.8f);
    static StandardMaterial3D SlateDark => Mat(ref _slateDark, new Color(0.20f, 0.24f, 0.30f), 0.8f);
    static StandardMaterial3D Ashlar => Mat(ref _ashlar, new Color(0.70f, 0.66f, 0.58f));
    static StandardMaterial3D AshlarDark => Mat(ref _ashlarDark, new Color(0.52f, 0.48f, 0.42f));
    static StandardMaterial3D Log => Mat(ref _log, new Color(0.47f, 0.31f, 0.18f));

    /// <summary>A plank door with frame and handle on the front wall at (x, z), standing on y.</summary>
    static void Door(Node3D root, float x, float y, float z, float width = 0.9f, float height = 1.8f)
    {
        Box(root, new Vector3(width, height, 0.08f), WoodDark, new Vector3(x, y + height / 2, z - 0.03f));
        for (int i = 0; i < 3; i++)
            Box(root, new Vector3(width / 3 - 0.04f, height - 0.1f, 0.05f), Wood, new Vector3(x + (i - 1) * width / 3, y + height / 2, z - 0.07f));
        foreach (var s in new[] { -1f, 1f })
            Box(root, new Vector3(0.12f, height + 0.1f, 0.14f), WoodLight, new Vector3(x + s * (width / 2 + 0.06f), y + height / 2, z - 0.05f));
        Box(root, new Vector3(width + 0.36f, 0.14f, 0.16f), WoodLight, new Vector3(x, y + height + 0.08f, z - 0.05f));
        Box(root, new Vector3(0.07f, 0.07f, 0.07f), Stone, new Vector3(x + width * 0.33f, y + height * 0.5f, z - 0.12f));
    }

    static void Chimney(Node3D root, float x, float z, float bottom, float top, float side = 0.5f)
    {
        Box(root, new Vector3(side, top - bottom, side), Stone, new Vector3(x, (bottom + top) / 2, z));
        Box(root, new Vector3(side + 0.12f, 0.12f, side + 0.12f), StoneDark, new Vector3(x, top, z));
    }

    // ---------------------------------------------------------------- level 1: Hütte

    static Node3D Hut()
    {
        var root = new Node3D();
        const float w = 2.9f, d = 2.6f, wallH = 1.75f;
        Box(root, new Vector3(3.6f, 0.1f, 3.5f), Dirt, new Vector3(0, 0.05f, 0));
        // Log walls: round logs stacked, the ends cross at the corners.
        const int rows = 7;
        float r = wallH / rows / 2;
        Box(root, new Vector3(w - 0.1f, wallH, d - 0.1f), WoodDark, new Vector3(0, 0.1f + wallH / 2, 0));
        for (int i = 0; i < rows; i++)
        {
            float y = 0.1f + r + i * 2 * r;
            foreach (var s in new[] { -1f, 1f })
            {
                Cyl(root, r, r, w + 0.3f, i % 2 == 0 ? Log : Wood, new Vector3(0, y, s * d / 2), new Vector3(0, 0, 90), 7);
                Cyl(root, r, r, d + 0.3f, i % 2 == 0 ? Wood : Log, new Vector3(s * w / 2, y, 0), new Vector3(90, 0, 0), 7);
            }
        }
        Door(root, 0f, 0.1f, -d / 2 - 0.12f, 0.85f, 1.55f);
        Window(root, new Vector3(w / 2 + 0.14f, 1.2f, 0f), 90f);
        // Deep thatched roof, a smoke hole instead of a chimney.
        GableRoof(root, w + 0.45f, d + 0.5f, 0.1f + wallH, 1.35f, Thatch, WoodDark);
        Box(root, new Vector3(0.5f, 0.28f, 0.4f), WoodDark, new Vector3(0.5f, 0.1f + wallH + 1.36f, 0));
        // A chopping block and a water barrel beside the door.
        Cyl(root, 0.2f, 0.22f, 0.4f, WoodLight, new Vector3(-1.2f, 0.3f, -1.62f));
        Cyl(root, 0.2f, 0.18f, 0.55f, Wood, new Vector3(1.25f, 0.38f, -1.62f), null, 10);
        return root;
    }

    // ---------------------------------------------------------------- level 3: Großes Haus

    static Node3D BigHouse()
    {
        var root = new Node3D();
        const float w = 3.4f, d = 3.1f, baseY = 0.3f, h1 = 2.0f, h2 = 1.45f;
        Box(root, new Vector3(3.8f, baseY, 3.7f), StoneDark, new Vector3(0, baseY / 2, 0));
        Box(root, new Vector3(1.3f, 0.15f, 0.3f), Stone, new Vector3(0, 0.075f, -1.85f));
        // Ground floor of stone, upper floor timber-framed and a little wider.
        Box(root, new Vector3(w, h1, d), Stone, new Vector3(0, baseY + h1 / 2, 0));
        foreach (var x in new[] { -w / 2, w / 2 })
        foreach (var z in new[] { -d / 2, d / 2 })
            for (int i = 0; i < 4; i++)
                Box(root, new Vector3(i % 2 == 0 ? 0.44f : 0.3f, 0.44f, i % 2 == 0 ? 0.3f : 0.44f), StoneDark, new Vector3(x * 0.96f, baseY + 0.25f + i * 0.5f, z * 0.96f));
        float y2 = baseY + h1;
        const float uw = w + 0.25f, ud = d + 0.25f;
        Box(root, new Vector3(uw + 0.06f, 0.18f, ud + 0.06f), WoodDark, new Vector3(0, y2 + 0.09f, 0));
        Box(root, new Vector3(uw, h2, ud), Plaster, new Vector3(0, y2 + h2 / 2, 0));
        foreach (var z in new[] { -ud / 2, ud / 2 })
        {
            foreach (var x in new[] { -uw / 2, -uw / 6, uw / 6, uw / 2 })
                Box(root, new Vector3(0.15f, h2, 0.15f), WoodDark, new Vector3(x, y2 + h2 / 2, z));
            foreach (var s in new[] { -1f, 1f }) // braces in the outer fields
                Box(root, new Vector3(0.11f, 1.4f, 0.12f), WoodDark, new Vector3(s * uw / 3, y2 + h2 / 2 + 0.06f, z), new Vector3(0, 0, s * 38));
        }
        foreach (var x in new[] { -uw / 2, uw / 2 })
            Box(root, new Vector3(0.15f, h2, 0.15f), WoodDark, new Vector3(x, y2 + h2 / 2, 0));
        Door(root, 0f, baseY, -d / 2, 0.95f, 1.6f);
        foreach (var x in new[] { -1.15f, 1.15f }) Window(root, new Vector3(x, baseY + 1.15f, -d / 2 - 0.04f), 0f);
        Window(root, new Vector3(0, y2 + 0.85f, -ud / 2 - 0.04f), 0f);
        foreach (var s in new[] { -1f, 1f })
        {
            Window(root, new Vector3(s * (w / 2 + 0.04f), baseY + 1.15f, 0), 90f);
            foreach (var z in new[] { -0.8f, 0.8f }) Window(root, new Vector3(s * (uw / 2 + 0.04f), y2 + 0.85f, z), 90f);
        }
        // Tiled roof with a dormer towards the front and a tall chimney.
        float roofY = y2 + h2;
        GableRoof(root, uw + 0.15f, ud + 0.2f, roofY, 1.5f, Tile, TileDark);
        Box(root, new Vector3(0.9f, 0.75f, 1.0f), Plaster, new Vector3(0, roofY + 0.45f, -1.05f));
        Window(root, new Vector3(0, roofY + 0.48f, -1.58f), 0f);
        root.AddChild(new MeshInstance3D
        {
            Mesh = new PrismMesh { Size = new Vector3(1.2f, 0.45f, 1.25f) }, MaterialOverride = TileDark, Position = new Vector3(0, roofY + 1.05f, -1.05f),
        });
        Chimney(root, 1.15f, 0.6f, roofY + 0.4f, roofY + 2.0f);
        return root;
    }

    // ---------------------------------------------------------------- Langhaus (8×5)

    static Node3D LongHouse()
    {
        var root = new Node3D();
        const float w = 7.2f, d = 3.9f, baseY = 0.2f, wallH = 1.9f;
        Box(root, new Vector3(7.7f, baseY, 4.5f), StoneDark, new Vector3(0, baseY / 2, 0));
        Box(root, new Vector3(1.6f, 0.1f, 0.3f), Stone, new Vector3(0, 0.05f, -2.35f));
        Box(root, new Vector3(w, wallH, d), Log, new Vector3(0, baseY + wallH / 2, 0));
        // Upright planks between strong posts.
        const int posts = 8;
        for (int i = 0; i <= posts; i++)
        {
            float x = -w / 2 + i * w / posts;
            foreach (var s in new[] { -1f, 1f })
                Box(root, new Vector3(0.2f, wallH + 0.1f, 0.2f), WoodDark, new Vector3(x, baseY + wallH / 2, s * d / 2));
        }
        foreach (var s in new[] { -1f, 1f })
        {
            Box(root, new Vector3(w + 0.2f, 0.16f, 0.16f), WoodDark, new Vector3(0, baseY + wallH - 0.1f, s * d / 2 * 1.02f));
            Box(root, new Vector3(0.16f, 0.16f, d + 0.1f), WoodDark, new Vector3(s * w / 2 * 1.005f, baseY + wallH - 0.1f, 0));
            foreach (var z in new[] { -1.1f, 1.1f }) Window(root, new Vector3(s * (w / 2 + 0.04f), baseY + 1.2f, z), 90f);
        }
        foreach (var x in new[] { -2.7f, -1.8f, 1.8f, 2.7f }) Window(root, new Vector3(x, baseY + 1.2f, -d / 2 - 0.06f), 0f);
        Door(root, 0f, baseY, -d / 2 - 0.08f, 1.2f, 1.65f);
        // Curved thatch: a steep lower and a flatter upper part, crossed gable beams like horns.
        float roofY = baseY + wallH;
        foreach (var s in new[] { -1f, 1f })
        {
            Box(root, new Vector3(w + 0.6f, 0.24f, 1.5f), Thatch, new Vector3(0, roofY + 0.45f, s * 1.75f), new Vector3(s * 48, 0, 0));
            Box(root, new Vector3(w + 0.5f, 0.24f, 1.6f), Thatch, new Vector3(0, roofY + 1.42f, s * 0.66f), new Vector3(s * 34, 0, 0));
        }
        foreach (var s in new[] { -1f, 1f }) // gable fields
        {
            root.AddChild(new MeshInstance3D
            {
                Mesh = new PrismMesh { Size = new Vector3(d, 1.75f, 0.14f) }, MaterialOverride = Wood,
                Position = new Vector3(s * (w / 2 - 0.02f), roofY + 0.87f, 0), RotationDegrees = new Vector3(0, 90, 0),
            });
            foreach (var t in new[] { -1f, 1f })
                Box(root, new Vector3(0.12f, 1.1f, 0.14f), WoodLight, new Vector3(s * (w / 2 + 0.33f), roofY + 2.0f, t * 0.24f), new Vector3(t * 32, 0, 0));
        }
        Box(root, new Vector3(w + 0.7f, 0.18f, 0.3f), WoodDark, new Vector3(0, roofY + 1.9f, 0));
        // Porch over the door, two smoke vents, shields on the front wall.
        root.AddChild(new MeshInstance3D { Mesh = new PrismMesh { Size = new Vector3(2.1f, 0.6f, 0.9f) }, MaterialOverride = Thatch, Position = new Vector3(0, roofY + 0.34f, -2.1f) });
        foreach (var x in new[] { -0.85f, 0.85f }) Box(root, new Vector3(0.14f, roofY, 0.14f), WoodLight, new Vector3(x, roofY / 2, -2.4f));
        foreach (var x in new[] { -1.9f, 1.9f }) Box(root, new Vector3(0.7f, 0.35f, 0.5f), WoodDark, new Vector3(x, roofY + 2.05f, 0));
        foreach (var (x, mat) in new[] { (-3.25f, Banner), (3.25f, Banner) })
        {
            Cyl(root, 0.3f, 0.3f, 0.08f, mat, new Vector3(x, baseY + 1.2f, -d / 2 - 0.16f), new Vector3(90, 0, 0), 14);
            Cyl(root, 0.1f, 0.1f, 0.12f, Stone, new Vector3(x, baseY + 1.2f, -d / 2 - 0.18f), new Vector3(90, 0, 0), 10);
        }
        return root;
    }

    // ---------------------------------------------------------------- Steinhaus (6×6)

    static Node3D StoneHouse()
    {
        var root = new Node3D();
        const float w = 5.1f, d = 4.9f, baseY = 0.35f, h1 = 2.3f, h2 = 2.0f;
        Box(root, new Vector3(5.8f, baseY, 5.6f), StoneDark, new Vector3(0, baseY / 2, 0));
        Box(root, new Vector3(2.0f, 0.17f, 0.3f), Stone, new Vector3(0, 0.085f, -2.85f));
        float height = h1 + h2, roofY = baseY + height;
        Box(root, new Vector3(w, height, d), Ashlar, new Vector3(0, baseY + height / 2, 0));
        // Courses of the brickwork, a band between the floors and under the roof, corner stones.
        for (float y = 0.45f; y < height - 0.2f; y += 0.45f)
            Box(root, new Vector3(w + 0.02f, 0.035f, d + 0.02f), AshlarDark, new Vector3(0, baseY + y, 0));
        Box(root, new Vector3(w + 0.22f, 0.2f, d + 0.22f), AshlarDark, new Vector3(0, baseY + h1, 0));
        Box(root, new Vector3(w + 0.28f, 0.22f, d + 0.28f), AshlarDark, new Vector3(0, roofY - 0.06f, 0));
        foreach (var x in new[] { -w / 2, w / 2 })
        foreach (var z in new[] { -d / 2, d / 2 })
            for (int i = 0; i < 9; i++)
                Box(root, new Vector3(i % 2 == 0 ? 0.6f : 0.4f, 0.42f, i % 2 == 0 ? 0.4f : 0.6f), StoneDark, new Vector3(x * 0.955f, baseY + 0.25f + i * 0.47f, z * 0.955f));
        Door(root, 0f, baseY, -d / 2 - 0.04f, 1.15f, 1.8f);
        foreach (var x in new[] { -1.65f, 1.65f }) Window(root, new Vector3(x, baseY + 1.3f, -d / 2 - 0.05f), 0f);
        foreach (var x in new[] { -1.65f, 0f, 1.65f }) Window(root, new Vector3(x, baseY + h1 + 1.05f, -d / 2 - 0.05f), 0f);
        foreach (var s in new[] { -1f, 1f })
        foreach (var z in new[] { -1.2f, 1.2f })
        {
            Window(root, new Vector3(s * (w / 2 + 0.05f), baseY + 1.3f, z), 90f);
            Window(root, new Vector3(s * (w / 2 + 0.05f), baseY + h1 + 1.05f, z), 90f);
        }
        // Hipped slate roof between two stone chimneys, lanterns at the door.
        Cyl(root, 0.9f, (w + 0.5f) * 0.7071f, 1.7f, Slate, new Vector3(0, roofY + 0.9f, 0), new Vector3(0, 45, 0), 4);
        Box(root, new Vector3(1.4f, 0.14f, 1.4f), SlateDark, new Vector3(0, roofY + 1.78f, 0));
        Chimney(root, -1.7f, 1.2f, roofY + 0.2f, roofY + 2.3f, 0.6f);
        Chimney(root, 1.7f, 1.2f, roofY + 0.2f, roofY + 2.3f, 0.6f);
        foreach (var x in new[] { -0.95f, 0.95f }) Box(root, new Vector3(0.16f, 0.26f, 0.16f), Glass, new Vector3(x, baseY + 1.65f, -d / 2 - 0.14f));
        return root;
    }
}
