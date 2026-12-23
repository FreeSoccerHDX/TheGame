using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.36 3D model of the Holzfällerhütte (4×4), drawn by Look48.WoodcutterHut (0.48).
public static class WoodcutterModels
{
    /// <summary>Model of the woodcutter hut, or null for other ids.</summary>
    public static Node3D Create(string id, BuildingDef def) => id is ForestryRules.WoodcutterHut or "woodcutter_hut" ? Look48.WoodcutterHut() : null;
}
