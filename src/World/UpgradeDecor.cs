using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// 0.15 building upgrades on the model (BuildingView calls <see cref="Refresh"/> when a building is added or changes):
/// from level 2 a banner pole with one pennant per level and a shield with the level ("II", "III") stands at the
/// front right corner and stone corner blocks reinforce the footprint; while an upgrade runs a light scaffold stands
/// around the building. Also turns the sawmill blade (SawmillModels). Children of the building node, in model space
/// (origin at the footprint centre, front −Z).
/// </summary>
public static class UpgradeDecor
{
    const string MarksName = "UpgradeMarks";
    const string ScaffoldName = "UpgradeScaffold";

    static StandardMaterial3D _pole, _pennant, _shield, _stone, _scaffold;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough };

    static StandardMaterial3D Pole => Mat(ref _pole, new Color(0.30f, 0.19f, 0.11f));
    static StandardMaterial3D Pennant => Mat(ref _pennant, new Color(0.86f, 0.66f, 0.12f), 0.7f);
    static StandardMaterial3D Shield => Mat(ref _shield, new Color(0.55f, 0.14f, 0.12f));
    static StandardMaterial3D StoneMat => Mat(ref _stone, new Color(0.60f, 0.58f, 0.54f));
    static StandardMaterial3D Scaffold => Mat(ref _scaffold, new Color(0.70f, 0.55f, 0.33f));

    /// <summary>Level marks shown on a building node (tests): 0 = none (level 1).</summary>
    public static int MarksShown(Node3D buildingNode) =>
        buildingNode?.GetNodeOrNull<Node3D>(MarksName) is { } m ? (int)m.GetMeta("tier", 0) : 0;

    /// <summary>The upgrade scaffold is shown (tests).</summary>
    public static bool ScaffoldShown(Node3D buildingNode) => buildingNode?.GetNodeOrNull<Node3D>(ScaffoldName) != null;

    public static void Refresh(Node3D node, Building b)
    {
        if (node == null || b == null) return;
        var def = BuildingDatabase.Get(b.Def);
        SawmillModels.Refresh(node.GetNodeOrNull<Node3D>("Model"), b);
        DrillModels.Refresh(node.GetNodeOrNull<Node3D>("Model"), b); // 0.46: the drill turns
        WeaponModels.Refresh(node.GetNodeOrNull<Node3D>("Model"), b); // 0.34: the forge glows
        PowerPlantModels.Refresh(node.GetNodeOrNull<Node3D>("Model"), b); // 0.46: boilers and coils per level
        DronePortModels46.Refresh(node.GetNodeOrNull<Node3D>("Model"), b); // 0.46: pads and aerial per level
        ToolmakerModels.Refresh(node.GetNodeOrNull<Node3D>("Model"), b); // 0.39: light in the workshop
        IndustryModels46.Refresh(node.GetNodeOrNull<Node3D>("Model"), b); // 0.46: more machines per level
        int tier = b.Construction == null && UpgradeRules.CanUpgrade(def) && !HousingRules.HasLevels(def) && !DrillRules.IsDrill(def) && !WonderRules.Is(def) ? UpgradeRules.Tier(b) : 0; // 0.45: a house has a look per level
        var marks = node.GetNodeOrNull<Node3D>(MarksName);
        if (marks != null && (int)marks.GetMeta("tier", 0) != tier)
        {
            node.RemoveChild(marks);
            marks.QueueFree();
            marks = null;
        }
        if (marks == null && tier > 0) node.AddChild(Marks(def, tier));
        bool scaffold = b.Construction == null && b.Upgrade != null;
        var sc = node.GetNodeOrNull<Node3D>(ScaffoldName);
        if (sc != null && !scaffold)
        {
            node.RemoveChild(sc);
            sc.QueueFree();
        }
        else if (sc == null && scaffold) node.AddChild(ScaffoldFor(def, b));
    }

    static MeshInstance3D Box(Node3D parent, Vector3 size, Material mat, Vector3 pos, Vector3? rotDeg = null)
    {
        var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat, Position = pos };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        parent.AddChild(mi);
        return mi;
    }

    static Node3D Marks(BuildingDef def, int tier)
    {
        var root = new Node3D { Name = MarksName };
        root.SetMeta("tier", tier);
        float w = def.SizeX, d = def.SizeZ, h = Mathf.Clamp(def.Height, 1.5f, 4.5f);
        // Stone corner blocks (0.40: 3 cm proud of the footprint, clear of the stone plinth's sides).
        foreach (float x in new[] { -w / 2 + 0.13f, w / 2 - 0.13f })
        foreach (float z in new[] { -d / 2 + 0.13f, d / 2 - 0.13f })
            Box(root, new Vector3(0.32f, 0.22f + 0.12f * tier, 0.32f), StoneMat, new Vector3(x, (0.22f + 0.12f * tier) / 2, z));
        // Banner pole at the front right corner, a pennant per level.
        float px = w / 2 + 0.12f, pz = -d / 2 - 0.12f, poleH = h + 0.9f;
        root.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.04f, BottomRadius = 0.055f, Height = poleH, RadialSegments = 6, Rings = 1 },
            MaterialOverride = Pole,
            Position = new Vector3(px, poleH / 2, pz),
        });
        for (int i = 0; i <= tier; i++)
            root.AddChild(new MeshInstance3D
            {
                Mesh = new PrismMesh { Size = new Vector3(0.34f, 0.5f, 0.03f) },
                MaterialOverride = Pennant,
                Position = new Vector3(px + 0.27f, poleH - 0.18f - i * 0.38f, pz),
                RotationDegrees = new Vector3(0, 0, -90),
            });
        // Shield with the level in roman numerals, facing the front.
        Box(root, new Vector3(0.42f, 0.46f, 0.05f), Shield, new Vector3(px, 1.05f, pz - 0.06f));
        root.AddChild(new Label3D
        {
            Text = tier >= 2 ? "III" : "II",
            FontSize = 64,
            PixelSize = 0.004f,
            Modulate = new Color(1f, 0.86f, 0.35f),
            OutlineSize = 8,
            Position = new Vector3(px, 1.05f, pz - 0.09f),
            RotationDegrees = new Vector3(0, 180, 0),
            Shaded = false,
        });
        return root;
    }

    static Node3D ScaffoldFor(BuildingDef def, Building b)
    {
        if (WonderRules.Is(def)) // 0.46: as high as the section being built
        {
            var high = WonderModels.Scaffold(def, UpgradeRules.Tier(b));
            StaticBatch.Bake(high);
            high.Name = ScaffoldName;
            return high;
        }
        var root = new Node3D { Name = ScaffoldName };
        float w = def?.SizeX ?? 1, d = def?.SizeZ ?? 1, h = Mathf.Clamp(def?.Height ?? 2f, 1.5f, 4.5f) * 0.85f;
        float x0 = w / 2 + 0.15f, z0 = d / 2 + 0.15f;
        foreach (float x in new[] { -x0, x0 })
        foreach (float z in new[] { -z0, z0 })
            Box(root, new Vector3(0.08f, h, 0.08f), Scaffold, new Vector3(x, h / 2, z));
        foreach (float y in new[] { h * 0.45f, h * 0.92f })
        {
            foreach (float z in new[] { -z0, z0 })
                Box(root, new Vector3(w + 0.36f, 0.06f, 0.06f), Scaffold, new Vector3(0, y, z));
            foreach (float x in new[] { -x0, x0 })
                Box(root, new Vector3(0.06f, 0.06f, d + 0.36f), Scaffold, new Vector3(x, y, 0));
        }
        // Diagonal braces at the front and a walking board.
        Box(root, new Vector3(0.05f, h * 1.15f, 0.05f), Scaffold, new Vector3(-x0 / 2, h / 2, -z0), new Vector3(0, 0, Mathf.RadToDeg(Mathf.Atan2(x0, h))));
        Box(root, new Vector3(0.05f, h * 1.15f, 0.05f), Scaffold, new Vector3(x0 / 2, h / 2, -z0), new Vector3(0, 0, -Mathf.RadToDeg(Mathf.Atan2(x0, h))));
        Box(root, new Vector3(w + 0.3f, 0.04f, 0.3f), Scaffold, new Vector3(0, h * 0.45f + 0.05f, -z0 + 0.12f));
        return root;
    }
}

/// <summary>
/// 0.15: the entrance of a building in the build preview: a bright plate on each entrance cell in front of the
/// door (EntranceRules.Cells) and an arrow pointing into the building. Model space (front −Z); the ghost node turns it.
/// </summary>
public static class EntranceMarker
{
    const string NodeName = "Entrance";
    static StandardMaterial3D _mat, _arrow;

    /// <summary>The marker for a building type with an entrance, else null.</summary>
    public static Node3D Create(BuildingDef def)
    {
        if (!EntranceRules.HasDoor(def)) return null; // 0.39: also the towers' ladder or door
        _mat ??= new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(1f, 0.82f, 0.2f, 0.55f),
            NoDepthTest = true, // 0.49: seen through the preview when the door is on the far side
            RenderPriority = 3,
        };
        _arrow ??= new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, // drawn after the plates
            AlbedoColor = new Color(1f, 0.9f, 0.3f),
            NoDepthTest = true,
            RenderPriority = 4,
        };
        var root = new Node3D { Name = NodeName };
        float z = -def.SizeZ * 0.5f - 0.5f;
        var xs = def.SizeX % 2 == 1 ? new[] { 0f } : new[] { -0.5f, 0.5f };
        foreach (float x in xs)
            root.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.94f, 0.05f, 0.94f) },
                MaterialOverride = _mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Position = new Vector3(x, 0.04f, z),
            });
        // Arrow lying flat above the plates, pointing into the building (+Z).
        root.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.16f, 0.05f, 0.55f) },
            MaterialOverride = _arrow,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = new Vector3(0, 0.1f, z - 0.12f),
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = new PrismMesh { Size = new Vector3(0.5f, 0.42f, 0.05f) },
            MaterialOverride = _arrow,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = new Vector3(0, 0.1f, z + 0.3f),
            RotationDegrees = new Vector3(90, 0, 0),
        });
        return root;
    }
}
