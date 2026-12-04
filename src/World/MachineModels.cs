using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 3D models of the machines (roadmap stage 23): furnace (stone block with a glowing opening and a
// warm light) and saw (table with a round blade). Hooked into BuildingModels.Create.
public static class MachineModels
{
    static StandardMaterial3D _stone, _stoneDark, _glow, _wood, _woodDark, _blade;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f, float metal = 0f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough, Metallic = metal };

    /// <summary>Model for a machine model id, or null (not a machine).</summary>
    public static Node3D Create(string id, BuildingDef def) => id switch
    {
        "building.furnace" or "furnace" => Furnace(),
        "building.saw" or "saw" => Saw(),
        _ => null,
    };

    static MeshInstance3D Box(Node3D parent, Vector3 size, Material mat, Vector3 pos)
    {
        var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat, Position = pos };
        parent.AddChild(mi);
        return mi;
    }

    /// <summary>2×2 m furnace, centred on the footprint, opening towards +Z.</summary>
    static Node3D Furnace()
    {
        var root = new Node3D();
        var stone = Mat(ref _stone, new Color(0.55f, 0.53f, 0.50f));
        var dark = Mat(ref _stoneDark, new Color(0.36f, 0.35f, 0.33f));
        _glow ??= new StandardMaterial3D
        {
            AlbedoColor = new Color(1f, 0.5f, 0.15f),
            EmissionEnabled = true,
            Emission = new Color(1f, 0.45f, 0.1f),
            EmissionEnergyMultiplier = 2.5f,
        };
        Box(root, new Vector3(1.8f, 0.15f, 1.8f), dark, new Vector3(0, 0.075f, 0));
        Box(root, new Vector3(1.6f, 1.1f, 1.6f), stone, new Vector3(0, 0.7f, 0));
        Box(root, new Vector3(1.3f, 0.2f, 1.3f), dark, new Vector3(0, 1.35f, 0));
        Box(root, new Vector3(0.35f, 0.5f, 0.35f), stone, new Vector3(0.4f, 1.6f, -0.35f)); // chimney
        Box(root, new Vector3(0.7f, 0.45f, 0.06f), _glow, new Vector3(0, 0.55f, 0.79f)); // opening
        Box(root, new Vector3(0.9f, 0.1f, 0.12f), dark, new Vector3(0, 0.82f, 0.8f));
        var light = new OmniLight3D
        {
            Name = "FurnaceLight",
            LightColor = new Color(1f, 0.55f, 0.25f),
            OmniRange = 4f,
            LightEnergy = 1.2f,
            ShadowEnabled = false,
            Position = new Vector3(0, 0.6f, 1.2f),
        };
        root.AddChild(light);
        return root;
    }

    /// <summary>2×1 m saw table with a round blade.</summary>
    static Node3D Saw()
    {
        var root = new Node3D();
        var wood = Mat(ref _wood, new Color(0.62f, 0.44f, 0.26f));
        var woodDark = Mat(ref _woodDark, new Color(0.36f, 0.24f, 0.14f));
        var blade = Mat(ref _blade, new Color(0.78f, 0.80f, 0.83f), 0.3f, 0.85f);
        foreach (var x in new[] { -0.8f, 0.8f })
            foreach (var z in new[] { -0.35f, 0.35f })
                Box(root, new Vector3(0.1f, 0.8f, 0.1f), woodDark, new Vector3(x, 0.4f, z));
        Box(root, new Vector3(1.9f, 0.1f, 0.9f), wood, new Vector3(0, 0.85f, 0));
        var disc = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.32f, BottomRadius = 0.32f, Height = 0.02f, RadialSegments = 24, Rings = 1 },
            MaterialOverride = blade,
            Position = new Vector3(0.1f, 0.95f, 0),
            RotationDegrees = new Vector3(90, 0, 0),
        };
        root.AddChild(disc);
        Box(root, new Vector3(0.5f, 0.12f, 0.3f), woodDark, new Vector3(-0.55f, 0.96f, 0)); // log on the table
        return root;
    }
}
