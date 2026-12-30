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

    static StandardMaterial3D _wood, _woodDark, _woodLight, _stone, _stoneDark, _dirt, _glass;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough };

    static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.55f, 0.37f, 0.21f));
    static StandardMaterial3D WoodDark => Mat(ref _woodDark, new Color(0.30f, 0.19f, 0.11f));
    static StandardMaterial3D WoodLight => Mat(ref _woodLight, new Color(0.76f, 0.60f, 0.38f));
    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.56f, 0.55f, 0.52f));
    static StandardMaterial3D StoneDark => Mat(ref _stoneDark, new Color(0.40f, 0.39f, 0.37f));
    static StandardMaterial3D Dirt => Mat(ref _dirt, new Color(0.46f, 0.38f, 0.28f), 1f);
    static StandardMaterial3D Glass => _glass ??= new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.80f, 0.45f), Roughness = 0.4f, ResourceName = NightGlass.WindowMark }; // 0.49: glows at night

    /// <summary>Model for a village model id, or null.</summary>
    public static Node3D Create(string id, BuildingDef def, int tier = 0) => id switch
    {
        "building.town_center" or "town_center" => Look48.TownCenter(tier), // 0.48; 0.52.1: tier = age (TownCentre52.cs)
        "building.storehouse" or "storehouse" => Look48.Storehouse(),
        "building.house" or "house" => tier switch { 0 => Look48.Hut(), 1 => Look48.Cottage(), _ => Look48.Townhouse() }, // 0.45: a look per level (HouseModels45.cs)
        HousingRules.Longhouse or "longhouse" => Look48.Longhouse(tier),
        HousingRules.StoneHouse or "stone_house" => Look48.StoneHouse(tier),
        HousingRules.Tenement or "tenement" => Tenement(tier), // 0.46 (HouseModels46.cs)
        HousingRules.ApartmentBlock or "apartment_block" => ApartmentBlock(tier),
        "building.school" or "school" => Look48.School(), // 0.12: research building; 0.48 look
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
