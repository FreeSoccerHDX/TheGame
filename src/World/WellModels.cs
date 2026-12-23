using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 3D model of the well (0.13, 2×2), drawn in Look48Village.cs since 0.48. Hooked into BuildingModels.Create.
public static class WellModels
{
    /// <summary>Model of the well, or null for other ids.</summary>
    public static Node3D Create(string id, BuildingDef def) => id is VillageRules.Well or "well" ? Look48.Well() : null;
}
