using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.14 combat: weapons in the hero's right hand (same convention as the tools: the handle runs along -Y
// from the wrist, the striking end points to +Z). The swing uses the axe keys.
public partial class CharacterModel
{
    static readonly Color ClubHead = new(0.5f, 0.35f, 0.2f);
    static readonly Color Flint = new(0.36f, 0.38f, 0.44f);
    static readonly Color Fur = new(0.55f, 0.5f, 0.44f);

    /// <summary>Holzkeule: a short grip and a thick knotted head.</summary>
    Node3D BuildClub()
    {
        var root = new Node3D { Name = "Club" };
        Part(root, new CylinderMesh { TopRadius = 0.022f, BottomRadius = 0.03f, Height = 0.5f, RadialSegments = 6, Rings = 1 }, Wood, 0f, -0.2f, 0f);
        Part(root, new CapsuleMesh { Radius = 0.075f, Height = 0.28f, RadialSegments = 8, Rings = 3 }, ClubHead, 0f, -0.52f, 0.01f);
        Part(root, new SphereMesh { Radius = 0.03f, Height = 0.06f, RadialSegments = 6, Rings = 3 }, WoodDark, 0.05f, -0.5f, 0.05f);
        Part(root, new SphereMesh { Radius = 0.028f, Height = 0.056f, RadialSegments = 6, Rings = 3 }, WoodDark, -0.05f, -0.58f, 0.04f);
        return root;
    }

    /// <summary>Speer: a long shaft held near its middle, a flint point at the far end (+Z after the strike).</summary>
    Node3D BuildSpear()
    {
        var root = new Node3D { Name = "Spear" };
        Part(root, new CylinderMesh { TopRadius = 0.018f, BottomRadius = 0.018f, Height = 1.6f, RadialSegments = 6, Rings = 1 }, Wood, 0f, -0.35f, 0f);
        Part(root, new CylinderMesh { TopRadius = 0.026f, BottomRadius = 0.026f, Height = 0.18f, RadialSegments = 6, Rings = 1 }, Fur, 0f, 0f, 0f);
        Part(root, new CylinderMesh { TopRadius = 0.0f, BottomRadius = 0.045f, Height = 0.2f, RadialSegments = 4, Rings = 1 }, Flint, 0f, -1.24f, 0f,
            rotation: new Vector3(Mathf.Pi, 0f, 0f), scale: new Vector3(1f, 1f, 0.45f));
        Part(root, new CylinderMesh { TopRadius = 0.024f, BottomRadius = 0.024f, Height = 0.05f, RadialSegments = 6, Rings = 1 }, Cord, 0f, -1.13f, 0f);
        return root;
    }

    // 0.34 weapons (agent D): the sword, the bow and a rake for the gear slots; also built for the first-person hand.
    static readonly Color Steel = new(0.72f, 0.75f, 0.8f);
    static readonly Color BowString = new(0.9f, 0.86f, 0.76f);

    /// <summary>Schwert: leather grip, brass cross guard, a long steel blade to the striking end.</summary>
    Node3D BuildSword()
    {
        var root = new Node3D { Name = "Sword" };
        Part(root, new CylinderMesh { TopRadius = 0.02f, BottomRadius = 0.022f, Height = 0.16f, RadialSegments = 6, Rings = 1 }, LeatherDark, 0f, 0f, 0f);
        Part(root, new SphereMesh { Radius = 0.03f, Height = 0.06f, RadialSegments = 6, Rings = 3 }, Brass, 0f, 0.09f, 0f);
        Part(root, new BoxMesh { Size = new Vector3(0.05f, 0.035f, 0.2f) }, Brass, 0f, -0.09f, 0f);
        Part(root, new BoxMesh { Size = new Vector3(0.012f, 0.62f, 0.055f) }, Steel, 0f, -0.42f, 0f);
        Part(root, new CylinderMesh { TopRadius = 0.0f, BottomRadius = 0.028f, Height = 0.08f, RadialSegments = 4, Rings = 1 }, Steel, 0f, -0.77f, 0f,
            rotation: new Vector3(Mathf.Pi, 0f, 0f), scale: new Vector3(0.45f, 1f, 1f));
        return root;
    }

    /// <summary>Bogen: an upright curved stave held in the middle, with its string.</summary>
    Node3D BuildBow()
    {
        var root = new Node3D { Name = "Bow" };
        const int n = 8;
        for (int k = 0; k < n; k++)
        {
            float t0 = (float)k / n, t1 = (float)(k + 1) / n;
            float y0 = 0.6f - 1.2f * t0, y1 = 0.6f - 1.2f * t1;
            float z0 = 0.16f * Mathf.Sin(Mathf.Pi * t0), z1 = 0.16f * Mathf.Sin(Mathf.Pi * t1);
            var a = new Vector3(0f, y0, z0);
            var b = new Vector3(0f, y1, z1);
            var mid = (a + b) * 0.5f;
            float len = a.DistanceTo(b);
            float tilt = Mathf.Atan2(z1 - z0, y0 - y1);
            Part(root, new CylinderMesh { TopRadius = 0.016f, BottomRadius = 0.016f, Height = len + 0.01f, RadialSegments = 5, Rings = 1 }, Wood,
                0f, mid.Y, mid.Z, rotation: new Vector3(-tilt, 0f, 0f));
        }
        Part(root, new CylinderMesh { TopRadius = 0.004f, BottomRadius = 0.004f, Height = 1.2f, RadialSegments = 4, Rings = 1 }, BowString, 0f, 0f, 0f);
        root.GetChild<Node3D>(root.GetChildCount() - 1).Name = "String"; // 0.42: the hero's model draws it (CharacterModelBow.cs)
        Part(root, new CylinderMesh { TopRadius = 0.022f, BottomRadius = 0.022f, Height = 0.12f, RadialSegments = 6, Rings = 1 }, LeatherDark, 0f, 0f, 0.16f);
        return root;
    }

    /// <summary>Harke: a long handle with a cross bar and tines.</summary>
    Node3D BuildRake()
    {
        var root = new Node3D { Name = "Rake" };
        Part(root, new CylinderMesh { TopRadius = 0.018f, BottomRadius = 0.02f, Height = 1.1f, RadialSegments = 6, Rings = 1 }, Wood, 0f, -0.4f, 0f);
        Part(root, new BoxMesh { Size = new Vector3(0.3f, 0.03f, 0.04f) }, WoodDark, 0f, -0.95f, 0f);
        for (int k = 0; k < 5; k++)
            Part(root, new BoxMesh { Size = new Vector3(0.015f, 0.08f, 0.015f) }, WoodDark, -0.12f + 0.06f * k, -1.0f, 0.02f);
        return root;
    }

    /// <summary>0.49: the model of an item for the first-person hand, its stone or steel in the item's own metal (HeroGear "look").</summary>
    public Node3D BuildHeldModel(ItemDef item)
    {
        var model = BuildHeldModel(item?.ToolClass);
        if (model == null || HeadColor(item.Id) is not { } head) return model;
        var bright = new StandardMaterial3D { AlbedoColor = head, Roughness = 0.35f, Metallic = 0.45f };
        var dark = new StandardMaterial3D { AlbedoColor = head.Darkened(0.2f), Roughness = 0.4f, Metallic = 0.45f };
        if (item.Id == GearRules.CrystalBlade)
        {
            bright.EmissionEnabled = true;
            (bright.Emission, bright.EmissionEnergyMultiplier) = (head, 0.55f);
        }
        foreach (var n in model.FindChildren("*", "MeshInstance3D", true, false))
            if (n is MeshInstance3D { Mesh: { } mesh } part && mesh.GetSurfaceCount() > 0 && mesh.SurfaceGetMaterial(0) is StandardMaterial3D m)
                if (m.AlbedoColor == Stone || m.AlbedoColor == Steel || m.AlbedoColor == Flint) part.SetSurfaceOverrideMaterial(0, bright);
                else if (m.AlbedoColor == StoneDark) part.SetSurfaceOverrideMaterial(0, dark);
        return model;
    }

    /// <summary>Colour of the head or blade of an iron, steel or crystal item (null = as its class looks).</summary>
    static Color? HeadColor(string item) => item == null ? null
        : item == GearRules.CrystalBlade ? new Color(0.62f, 0.42f, 1f)
        : item.Contains(".steel_") ? new Color(0.76f, 0.8f, 0.86f)
        : item.Contains(".iron_") ? new Color(0.36f, 0.39f, 0.46f)
        : item.Contains(".flint_") ? Flint : null;

    /// <summary>0.34: a separate model of a held item for the first-person hand (null for an unknown class).</summary>
    public Node3D BuildHeldModel(string toolClass) => toolClass switch
    {
        "axe" => BuildAxe(),
        "pickaxe" => BuildPickaxe(),
        "hammer" => BuildHammer(),
        "club" => BuildClub(),
        "spear" => BuildSpear(),
        "sword" => BuildSword(),
        "bow" => BuildBow(),
        "crossbow" => BuildCrossbow(), // 0.52
        "rake" => BuildRake(),
        _ => null,
    };
}
