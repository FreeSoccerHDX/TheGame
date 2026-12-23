using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.30 3D model of the Schießstand (drawn for 4×3), drawn by Look48.ArcheryRange (0.48).
public static class MilitaryModels
{
    /// <summary>Model for a military building id, or null.</summary>
    public static Node3D Create(string id, BuildingDef def) => id is MilitaryRules.ArcheryRange or "archery_range" ? Look48.ArcheryRange() : null;
}
