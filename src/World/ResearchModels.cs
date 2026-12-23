using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 3D models of the 0.15 research buildings: Kaserne and Labor (3×3), drawn in Look48Village.cs since 0.48.
// Hooked into BuildingModels.Create.
public static class ResearchModels
{
    /// <summary>Model for a research building id, or null.</summary>
    public static Node3D Create(string id, BuildingDef def) => id switch
    {
        "building.barracks" or "barracks" => Look48.Barracks(),
        "building.laboratory" or "laboratory" => Look48.Laboratory(),
        _ => null,
    };
}
