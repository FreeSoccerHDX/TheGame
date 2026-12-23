using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 3D models of the machines (roadmap stage 23): furnace (brick dome with a glowing fire hole and a warm light) and saw
// (table with a round blade); drawn in Look48Machines.cs since 0.48. Hooked into BuildingModels.Create.
public static class MachineModels
{
    static StandardMaterial3D _glow;

    /// <summary>Model for a machine model id, or null (not a machine).</summary>
    public static Node3D Create(string id, BuildingDef def) => id switch
    {
        "building.furnace" or "furnace" => Furnace(),
        "building.saw" or "saw" => Look48.Saw(),
        _ => null,
    };

    /// <summary>2×2 m furnace, centred on the footprint, fire hole towards the front (−Z).</summary>
    static Node3D Furnace()
    {
        var root = Look48.Furnace();
        _glow ??= new StandardMaterial3D
        {
            AlbedoColor = new Color(1f, 0.5f, 0.15f),
            EmissionEnabled = true,
            Emission = new Color(1f, 0.45f, 0.1f),
            EmissionEnergyMultiplier = 2.5f,
        };
        root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.52f, 0.56f, 0.04f) }, MaterialOverride = _glow, Position = new Vector3(0, 0.48f, -0.67f) });
        root.AddChild(new OmniLight3D
        {
            Name = "FurnaceLight",
            LightColor = new Color(1f, 0.55f, 0.25f),
            OmniRange = 4f,
            LightEnergy = 1.2f,
            ShadowEnabled = false,
            Position = new Vector3(0, 0.6f, -1.2f),
        });
        return root;
    }
}
