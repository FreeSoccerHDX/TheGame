using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 3D models of the village buildings (0.11): town centre (4×4 timber hall with a stone base, a
// hipped roof and a banner; 0.37 scaled to 6×6), storehouse (0.37: 4×4 open hall with logs, stones, sacks and barrels),
// house (0.37: 4×4 timber-framed house with a thatched gable roof) and the construction site of any building
// (foundation, scaffold posts and a body that grows with the progress). Same conventions as
// BuildingModels: origin at the footprint centre on the ground, front towards −Z. Hooked into
// BuildingModels.Create; the site is used by BuildingView for buildings with Construction set.
public static partial class VillageModels
{
    /// <summary>Node name of a construction site model (BuildingView swaps it for the real model when finished).</summary>
    public const string SiteName = "Site";
    const string ProgressName = "Progress";

    static StandardMaterial3D _wood, _woodDark, _woodLight, _stone, _stoneDark, _thatch, _plaster, _banner, _dirt, _basket, _food, _glass;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough };

    static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.55f, 0.37f, 0.21f));
    static StandardMaterial3D WoodDark => Mat(ref _woodDark, new Color(0.30f, 0.19f, 0.11f));
    static StandardMaterial3D WoodLight => Mat(ref _woodLight, new Color(0.76f, 0.60f, 0.38f));
    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.56f, 0.55f, 0.52f));
    static StandardMaterial3D StoneDark => Mat(ref _stoneDark, new Color(0.40f, 0.39f, 0.37f));
    static StandardMaterial3D Thatch => Mat(ref _thatch, new Color(0.74f, 0.60f, 0.30f), 1f);
    static StandardMaterial3D Plaster => Mat(ref _plaster, new Color(0.86f, 0.81f, 0.70f));
    static StandardMaterial3D Banner => Mat(ref _banner, new Color(0.70f, 0.18f, 0.14f));
    static StandardMaterial3D Dirt => Mat(ref _dirt, new Color(0.46f, 0.38f, 0.28f), 1f);
    static StandardMaterial3D Basket => Mat(ref _basket, new Color(0.66f, 0.50f, 0.26f));
    static StandardMaterial3D FoodRed => Mat(ref _food, new Color(0.78f, 0.20f, 0.14f));
    static StandardMaterial3D Glass => Mat(ref _glass, new Color(0.95f, 0.80f, 0.45f), 0.4f);

    /// <summary>Model for a village model id, or null.</summary>
    public static Node3D Create(string id, BuildingDef def, int tier = 0) => id switch
    {
        "building.town_center" or "town_center" => TownCenter(),
        "building.storehouse" or "storehouse" => Storehouse(),
        "building.house" or "house" => tier switch { 0 => Hut(), 1 => House(), _ => BigHouse() }, // 0.45: a look per level (HouseModels45.cs)
        HousingRules.Longhouse or "longhouse" => LongHouse(),
        HousingRules.StoneHouse or "stone_house" => StoneHouse(),
        HousingRules.Tenement or "tenement" => Tenement(tier), // 0.46 (HouseModels46.cs)
        HousingRules.ApartmentBlock or "apartment_block" => ApartmentBlock(tier),
        "building.school" or "school" => School(), // 0.12: research building
        _ => null,
    };

    static MeshInstance3D Box(Node3D parent, Vector3 size, Material mat, Vector3 pos, Vector3? rotDeg = null)
    {
        var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat, Position = pos };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        parent.AddChild(mi);
        return mi;
    }

    static MeshInstance3D Cyl(Node3D parent, float top, float bottom, float height, Material mat, Vector3 pos, Vector3? rotDeg = null, int sides = 8)
    {
        var mi = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = top, BottomRadius = bottom, Height = height, RadialSegments = sides, Rings = 1 },
            MaterialOverride = mat,
            Position = pos,
        };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        parent.AddChild(mi);
        return mi;
    }

    /// <summary>A gable roof with its ridge along X: a solid triangular prism with an overhang and a ridge beam.</summary>
    static void GableRoof(Node3D parent, float width, float depth, float baseY, float rise, Material roof, Material ridge)
    {
        parent.AddChild(new MeshInstance3D
        {
            Mesh = new PrismMesh { Size = new Vector3(depth + 0.35f, rise, width + 0.3f) },
            MaterialOverride = roof,
            Position = new Vector3(0, baseY + rise / 2, 0),
            RotationDegrees = new Vector3(0, 90, 0),
        });
        Box(parent, new Vector3(width + 0.4f, 0.1f, 0.1f), ridge, new Vector3(0, baseY + rise, 0));
    }

    // ---------------------------------------------------------------- town centre (4×4, about 3.6 m)

    static Node3D TownCenter()
    {
        var root = new Node3D();
        // Stone base with steps at the front.
        Box(root, new Vector3(3.9f, 0.35f, 3.9f), StoneDark, new Vector3(0, 0.175f, 0));
        Box(root, new Vector3(3.6f, 0.12f, 3.6f), Stone, new Vector3(0, 0.41f, 0));
        Box(root, new Vector3(1.2f, 0.18f, 0.35f), Stone, new Vector3(0, 0.09f, -2.05f));
        // Plastered walls with dark timber framing.
        const float wallY = 0.47f, wallH = 1.7f, w = 3.2f;
        Box(root, new Vector3(w, wallH, w), Plaster, new Vector3(0, wallY + wallH / 2, 0));
        foreach (var x in new[] { -w / 2, 0f, w / 2 })
        foreach (var z in new[] { -w / 2, w / 2 })
        {
            Box(root, new Vector3(0.16f, wallH, 0.16f), WoodDark, new Vector3(x, wallY + wallH / 2, z));
            Box(root, new Vector3(0.16f, wallH, 0.16f), WoodDark, new Vector3(z, wallY + wallH / 2, x));
        }
        Box(root, new Vector3(w + 0.1f, 0.14f, w + 0.1f), WoodDark, new Vector3(0, wallY + wallH, 0));
        Box(root, new Vector3(w + 0.04f, 0.1f, w + 0.04f), WoodDark, new Vector3(0, wallY + 0.75f, 0));
        // Door and windows at the front (−Z), windows at the sides.
        Box(root, new Vector3(0.8f, 1.2f, 0.08f), WoodDark, new Vector3(0, wallY + 0.6f, -w / 2 - 0.03f));
        Box(root, new Vector3(0.1f, 1.2f, 0.1f), Wood, new Vector3(0, wallY + 0.6f, -w / 2 - 0.06f));
        foreach (var x in new[] { -0.95f, 0.95f })
            Box(root, new Vector3(0.45f, 0.4f, 0.06f), Glass, new Vector3(x, wallY + 1.15f, -w / 2 - 0.03f));
        foreach (var s in new[] { -1f, 1f })
            Box(root, new Vector3(0.06f, 0.4f, 0.45f), Glass, new Vector3(s * (w / 2 + 0.03f), wallY + 1.15f, 0));
        // Hipped roof: a four-sided pyramid, and a small upper roof.
        float roofY = wallY + wallH + 0.07f;
        Cyl(root, 0.35f, 2.75f, 1.3f, Thatch, new Vector3(0, roofY + 0.65f, 0), new Vector3(0, 45, 0), 4);
        Cyl(root, 0f, 0.55f, 0.5f, WoodDark, new Vector3(0, roofY + 1.5f, 0), new Vector3(0, 45, 0), 4);
        // Banner pole at the front corner.
        Cyl(root, 0.05f, 0.06f, 3.4f, WoodDark, new Vector3(1.7f, 1.7f, -1.7f), null, 6); // inside the slab edge (0.40)
        Box(root, new Vector3(0.7f, 0.45f, 0.03f), Banner, new Vector3(2.07f, 3.05f, -1.7f));
        // Crates and a bench by the door.
        Box(root, new Vector3(0.45f, 0.4f, 0.45f), Wood, new Vector3(-1.4f, 0.67f, -1.95f));
        Box(root, new Vector3(0.35f, 0.3f, 0.35f), WoodLight, new Vector3(-1.4f, 1.02f, -1.95f), new Vector3(0, 20, 0));
        return root;
    }

    // ---------------------------------------------------------------- storehouse (0.37: 4×4, about 3.4 m)

    static Node3D Storehouse()
    {
        // 0.37: drawn anew for the 4×4 footprint (was a 2×2 shed): an open hall with a lean-to roof, a plank back wall,
        // half-high side walls and the goods of the village inside (logs, stones, sacks, barrels, crates, apples).
        var root = new Node3D();
        Box(root, new Vector3(3.9f, 0.14f, 3.9f), WoodDark, new Vector3(0, 0.07f, 0)); // plank floor
        foreach (var x in new[] { -1.45f, 0f, 1.45f })
            Box(root, new Vector3(3.95f, 0.04f, 0.05f), Wood, new Vector3(0, 0.155f, x)); // floor seams
        const float front = 3.15f, back = 2.45f, px = 1.8f, pz = 1.75f;
        foreach (var x in new[] { -px, 0f, px })
        {
            Box(root, new Vector3(0.2f, front, 0.2f), Wood, new Vector3(x, front / 2, -pz));
            Box(root, new Vector3(0.2f, back, 0.2f), Wood, new Vector3(x, back / 2, pz));
        }
        // Beams across the posts, a plank back wall and half-high side walls.
        Box(root, new Vector3(3.9f, 0.2f, 0.22f), WoodDark, new Vector3(0, front - 0.1f, -pz));
        Box(root, new Vector3(3.9f, 0.2f, 0.22f), WoodDark, new Vector3(0, back - 0.1f, pz));
        Box(root, new Vector3(3.5f, back - 0.25f, 0.08f), WoodLight, new Vector3(0, (back - 0.25f) / 2 + 0.14f, pz + 0.02f));
        for (int i = 1; i < 6; i++)
            Box(root, new Vector3(0.03f, back - 0.3f, 0.1f), WoodDark, new Vector3(-1.75f + i * 0.583f, (back - 0.3f) / 2 + 0.15f, pz - 0.03f));
        foreach (var s in new[] { -1f, 1f })
        {
            Box(root, new Vector3(0.08f, 1.1f, 3.4f), WoodLight, new Vector3(s * (px + 0.02f), 0.69f, 0));
            Box(root, new Vector3(0.12f, 0.12f, 3.6f), WoodDark, new Vector3(s * (px + 0.02f), 1.28f, 0));
            // Diagonal braces between the side posts.
            Box(root, new Vector3(0.1f, 0.1f, 1.6f), Wood, new Vector3(s * (px + 0.03f), 2.05f, -0.85f), new Vector3(28, 0, 0));
        }
        // Lean-to roof sloping down to the back (+Z) on the beams, with an eaves board at the high front.
        float slope = Mathf.RadToDeg(Mathf.Atan2(front - back, 2 * pz));
        float midY = (front + back) / 2 + 0.06f;
        Box(root, new Vector3(4.3f, 0.12f, 4.35f), WoodDark, new Vector3(0, midY, 0), new Vector3(slope, 0, 0));
        for (int i = 0; i < 7; i++)
            Box(root, new Vector3(0.05f, 0.05f, 4.36f), Wood, new Vector3(-1.95f + i * 0.65f, midY + 0.08f, 0), new Vector3(slope, 0, 0)); // shingle ribs
        Box(root, new Vector3(4.34f, 0.16f, 0.12f), Wood, new Vector3(0, front + 0.12f, -2.12f));
        // Logs stacked at the left wall.
        for (int row = 0; row < 4; row++)
            for (int i = 0; i < 4 - row; i++)
                Cyl(root, 0.17f, 0.17f, 1.5f, Wood, new Vector3(-1.4f + i * 0.34f + row * 0.17f, 0.32f + row * 0.29f, 0.55f), new Vector3(90, 0, 0), 7);
        // Stones at the back right, sacks and barrels at the front right, crates in the middle.
        Cyl(root, 0.32f, 0.5f, 0.45f, Stone, new Vector3(1.15f, 0.37f, 1.05f), null, 6);
        Cyl(root, 0.18f, 0.32f, 0.35f, StoneDark, new Vector3(1.25f, 0.75f, 1.0f), null, 5);
        Cyl(root, 0.2f, 0.28f, 0.3f, Stone, new Vector3(0.55f, 0.3f, 1.25f), null, 6);
        foreach (var (x, z) in new[] { (1.2f, -0.2f), (1.45f, 0.25f) })
            Cyl(root, 0.24f, 0.24f, 0.7f, Wood, new Vector3(x, 0.5f, z), null, 10);
        Cyl(root, 0.25f, 0.25f, 0.04f, WoodDark, new Vector3(1.2f, 0.86f, -0.2f), null, 10);
        foreach (var (x, z, r) in new[] { (0.75f, -0.95f, 10f), (1.15f, -1.2f, -15f) })
            Add(root, new SphereMesh { Radius = 0.26f, Height = 0.5f, RadialSegments = 8, Rings = 4 }, Basket, new Vector3(x, 0.4f, z), r);
        Box(root, new Vector3(0.6f, 0.5f, 0.6f), Wood, new Vector3(0.05f, 0.41f, 0.9f));
        Box(root, new Vector3(0.5f, 0.42f, 0.5f), WoodLight, new Vector3(0.05f, 0.87f, 0.9f), new Vector3(0, 18, 0));
        Box(root, new Vector3(0.55f, 0.45f, 0.55f), WoodLight, new Vector3(-0.15f, 0.39f, -0.2f), new Vector3(0, -10, 0));
        // A basket of apples at the open front.
        Cyl(root, 0.3f, 0.24f, 0.36f, Basket, new Vector3(-0.6f, 0.34f, -1.1f), null, 10);
        foreach (var (dx, dz) in new[] { (-0.09f, 0f), (0.1f, 0.06f), (0f, -0.1f), (0.04f, 0.08f) })
            Add(root, new SphereMesh { Radius = 0.09f, Height = 0.18f, RadialSegments = 8, Rings = 4 }, FoodRed, new Vector3(-0.6f + dx, 0.55f, -1.1f + dz));
        return root;
    }

    static void Add(Node3D parent, Mesh mesh, Material mat, Vector3 pos, float yaw = 0f) =>
        parent.AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Position = pos, RotationDegrees = new Vector3(0, yaw, 0) });

    // ---------------------------------------------------------------- house (0.37: 4×4, about 4.2 m)

    static Node3D House()
    {
        // 0.37: drawn anew for the 4×4 footprint (was 2×2): a timber-framed house on a stone plinth, a door the hero
        // fits through, windows with shutters, a thatched gable roof with a chimney, firewood and a flower box.
        var root = new Node3D();
        Box(root, new Vector3(3.8f, 0.3f, 3.8f), StoneDark, new Vector3(0, 0.15f, 0));
        Box(root, new Vector3(1.1f, 0.15f, 0.4f), Stone, new Vector3(-0.6f, 0.075f, -2.05f)); // door step
        const float wallY = 0.3f, wallH = 2.1f, w = 3.3f, d = 3.1f;
        Box(root, new Vector3(w, wallH, d), Plaster, new Vector3(0, wallY + wallH / 2, 0));
        // Dark timber frame: corner posts, a middle post per side, sill and top beams, braces on the front.
        foreach (var x in new[] { -w / 2, w / 2 })
        foreach (var z in new[] { -d / 2, d / 2 })
            Box(root, new Vector3(0.18f, wallH, 0.18f), WoodDark, new Vector3(x, wallY + wallH / 2, z));
        foreach (var z in new[] { -d / 2, d / 2 })
        {
            Box(root, new Vector3(0.14f, wallH, 0.14f), WoodDark, new Vector3(0.35f, wallY + wallH / 2, z * 1.01f));
            Box(root, new Vector3(w + 0.1f, 0.16f, 0.14f), WoodDark, new Vector3(0, wallY + 0.08f, z * 1.01f));
            Box(root, new Vector3(w + 0.1f, 0.16f, 0.14f), WoodDark, new Vector3(0, wallY + wallH - 0.08f, z * 1.01f));
            Box(root, new Vector3(w + 0.1f, 0.1f, 0.12f), WoodDark, new Vector3(0, wallY + 1.15f, z * 1.01f));
        }
        foreach (var x in new[] { -w / 2, w / 2 })
        {
            Box(root, new Vector3(0.14f, wallH, 0.14f), WoodDark, new Vector3(x * 1.01f, wallY + wallH / 2, 0));
            Box(root, new Vector3(0.14f, 0.16f, d + 0.1f), WoodDark, new Vector3(x * 1.01f, wallY + wallH - 0.08f, 0));
            Box(root, new Vector3(0.12f, 0.1f, d + 0.1f), WoodDark, new Vector3(x * 1.01f, wallY + 1.15f, 0));
        }
        Box(root, new Vector3(0.1f, 1.2f, 0.1f), WoodDark, new Vector3(1.05f, wallY + 1.7f, -d / 2 - 0.04f), new Vector3(0, 0, 50));
        // Door (front left, 1.8 m) with a frame and a lamp, windows with shutters at the front and both sides.
        Box(root, new Vector3(0.95f, 1.85f, 0.08f), Wood, new Vector3(-0.6f, wallY + 0.925f, -d / 2 - 0.04f));
        Box(root, new Vector3(1.15f, 0.12f, 0.12f), WoodDark, new Vector3(-0.6f, wallY + 1.9f, -d / 2 - 0.06f));
        foreach (var x in new[] { -1.1f, -0.1f })
            Box(root, new Vector3(0.1f, 1.9f, 0.12f), WoodDark, new Vector3(x, wallY + 0.95f, -d / 2 - 0.06f));
        Box(root, new Vector3(0.06f, 0.06f, 0.06f), Stone, new Vector3(-0.3f, wallY + 0.95f, -d / 2 - 0.1f)); // handle
        Window(root, new Vector3(1.0f, wallY + 1.45f, -d / 2 - 0.04f), 0f);
        foreach (var z in new[] { -0.75f, 0.75f })
        {
            Window(root, new Vector3(w / 2 + 0.04f, wallY + 1.45f, z), 90f);
            Window(root, new Vector3(-w / 2 - 0.04f, wallY + 1.45f, z), 90f);
        }
        // Flower box under the front window.
        Box(root, new Vector3(0.85f, 0.18f, 0.2f), Wood, new Vector3(1.0f, wallY + 0.95f, -d / 2 - 0.14f));
        foreach (var x in new[] { 0.75f, 1.0f, 1.25f })
            Add(root, new SphereMesh { Radius = 0.09f, Height = 0.16f, RadialSegments = 8, Rings = 4 }, FoodRed, new Vector3(x, wallY + 1.08f, -d / 2 - 0.14f));
        // Thatched gable roof (ridge along X) with dark gable boards, a stone chimney.
        GableRoof(root, w + 0.45f, d + 0.4f, wallY + wallH, 1.65f, Thatch, WoodDark);
        Box(root, new Vector3(0.5f, 1.6f, 0.5f), Stone, new Vector3(1.05f, wallY + wallH + 1.35f, 0.75f));
        Box(root, new Vector3(0.6f, 0.12f, 0.6f), StoneDark, new Vector3(1.05f, wallY + wallH + 2.2f, 0.75f));
        // Firewood stacked against the left side.
        for (int row = 0; row < 3; row++)
            for (int i = 0; i < 4 - row; i++)
                Cyl(root, 0.1f, 0.1f, 0.5f, Wood, new Vector3(-w / 2 - 0.3f, 0.4f + row * 0.18f, -0.9f + i * 0.21f + row * 0.1f), new Vector3(0, 0, 90), 7);
        return root;
    }

    /// <summary>A small window (glass, frame, cross bar and two open shutters) on a wall; yaw 90° = on a side wall.</summary>
    static void Window(Node3D root, Vector3 at, float yaw)
    {
        var n = new Node3D { Position = at, RotationDegrees = new Vector3(0, yaw, 0) };
        Box(n, new Vector3(0.55f, 0.6f, 0.05f), Glass, Vector3.Zero);
        Box(n, new Vector3(0.67f, 0.08f, 0.08f), WoodDark, new Vector3(0, 0.33f, 0));
        Box(n, new Vector3(0.67f, 0.08f, 0.08f), WoodDark, new Vector3(0, -0.33f, 0));
        Box(n, new Vector3(0.05f, 0.6f, 0.07f), WoodDark, Vector3.Zero);
        foreach (var s in new[] { -1f, 1f })
            Box(n, new Vector3(0.28f, 0.62f, 0.05f), Wood, new Vector3(s * 0.45f, 0, 0));
        root.AddChild(n);
    }

    // ---------------------------------------------------------------- school (3×3, about 3.2 m; 0.12 research building)

    static Node3D School()
    {
        var root = new Node3D();
        Box(root, new Vector3(2.9f, 0.25f, 2.9f), StoneDark, new Vector3(0, 0.125f, 0));
        Box(root, new Vector3(0.9f, 0.14f, 0.3f), Stone, new Vector3(0, 0.07f, -1.55f));
        const float wallY = 0.25f, wallH = 1.45f, w = 2.5f, d = 2.3f;
        Box(root, new Vector3(w, wallH, d), Plaster, new Vector3(0, wallY + wallH / 2, 0));
        foreach (var x in new[] { -w / 2, w / 2 })
        foreach (var z in new[] { -d / 2, d / 2 })
            Box(root, new Vector3(0.14f, wallH, 0.14f), WoodDark, new Vector3(x, wallY + wallH / 2, z));
        Box(root, new Vector3(w + 0.08f, 0.12f, d + 0.08f), WoodDark, new Vector3(0, wallY + wallH, 0));
        // Door in the middle of the front (−Z), tall windows beside it and at the sides.
        Box(root, new Vector3(0.6f, 1.0f, 0.06f), WoodDark, new Vector3(0, wallY + 0.5f, -d / 2 - 0.03f));
        foreach (var x in new[] { -0.8f, 0.8f })
            Box(root, new Vector3(0.36f, 0.6f, 0.05f), Glass, new Vector3(x, wallY + 0.85f, -d / 2 - 0.03f));
        foreach (var s in new[] { -1f, 1f })
        foreach (var z in new[] { -0.5f, 0.5f })
            Box(root, new Vector3(0.05f, 0.6f, 0.36f), Glass, new Vector3(s * (w / 2 + 0.03f), wallY + 0.85f, z));
        GableRoof(root, w + 0.2f, d + 0.2f, wallY + wallH + 0.06f, 1.0f, StoneDark, Wood);
        // Bell tower on the ridge with a small pyramid roof and a bell.
        float ridge = wallY + wallH + 1.06f;
        Box(root, new Vector3(0.5f, 0.55f, 0.5f), Wood, new Vector3(0, ridge + 0.1f, 0));
        Cyl(root, 0f, 0.45f, 0.45f, StoneDark, new Vector3(0, ridge + 0.6f, 0), new Vector3(0, 45, 0), 4);
        Cyl(root, 0.06f, 0.13f, 0.18f, FoodRed, new Vector3(0, ridge + 0.1f, -0.26f), null, 8);
        // A slate board by the door.
        Box(root, new Vector3(0.5f, 0.38f, 0.05f), StoneDark, new Vector3(-1.0f, 0.55f, -1.32f), new Vector3(-12, 0, 0));
        return root;
    }

    // ---------------------------------------------------------------- construction site

    /// <summary>Site of any building type: foundation, scaffold posts with beams, a stack of planks and a body growing with <paramref name="progress"/> (0..1).</summary>
    public static Node3D Site(BuildingDef def, float progress)
    {
        var root = new Node3D { Name = SiteName };
        float w = def?.SizeX ?? 1, d = def?.SizeZ ?? 1, h = Mathf.Clamp(def?.Height ?? 1f, 0.5f, 4f);
        Box(root, new Vector3(w * 0.96f, 0.08f, d * 0.96f), Dirt, new Vector3(0, 0.04f, 0));
        Box(root, new Vector3(w * 0.86f, 0.12f, d * 0.86f), StoneDark, new Vector3(0, 0.1f, 0));
        float px = w * 0.46f, pz = d * 0.46f, post = h * 0.95f + 0.2f;
        foreach (var x in new[] { -px, px })
        foreach (var z in new[] { -pz, pz })
            Box(root, new Vector3(0.09f, post, 0.09f), WoodLight, new Vector3(x, post / 2, z));
        foreach (var y in new[] { post * 0.5f, post - 0.05f })
        {
            Box(root, new Vector3(w * 0.94f, 0.07f, 0.07f), WoodLight, new Vector3(0, y, -pz));
            Box(root, new Vector3(w * 0.94f, 0.07f, 0.07f), WoodLight, new Vector3(0, y, pz));
            Box(root, new Vector3(0.07f, 0.07f, d * 0.94f), WoodLight, new Vector3(-px, y, 0));
            Box(root, new Vector3(0.07f, 0.07f, d * 0.94f), WoodLight, new Vector3(px, y, 0));
        }
        // Diagonal braces on the front.
        float diag = Mathf.Sqrt(w * w * 0.8f + post * post * 0.25f);
        Box(root, new Vector3(diag, 0.06f, 0.06f), WoodLight, new Vector3(0, post * 0.25f + 0.07f /* 0.40: the foot ends above the foundation's top */, -pz - 0.02f), new Vector3(0, 0, Mathf.RadToDeg(Mathf.Atan2(post * 0.5f, w * 0.9f))));
        // Plank stack beside the site.
        for (int i = 0; i < 4; i++)
            Box(root, new Vector3(0.9f, 0.05f, 0.18f), Wood, new Vector3(0, 0.2f + i * 0.055f, -pz + 0.25f), new Vector3(0, i * 6f, 0));
        // The growing body (scaled by SetProgress).
        var body = new MeshInstance3D
        {
            Name = ProgressName,
            Mesh = new BoxMesh { Size = new Vector3(w * 0.78f, 1f, d * 0.78f) },
            MaterialOverride = Wood,
        };
        body.SetMeta("height", h * 0.85f);
        root.AddChild(body);
        SetProgress(root, progress);
        return root;
    }

    /// <summary>Updates the growing body of a site model.</summary>
    public static void SetProgress(Node3D site, float progress)
    {
        if (site?.GetNodeOrNull<MeshInstance3D>(ProgressName) is not { } body) return;
        float full = (float)body.GetMeta("height", 1f);
        float h = Mathf.Max(0.02f, full * Mathf.Clamp(progress, 0f, 1f));
        body.Scale = new Vector3(1f, h, 1f);
        body.Position = new Vector3(0, 0.16f + h / 2, 0);
    }
}
