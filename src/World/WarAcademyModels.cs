using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.37 3D model of the Kriegsakademie (6×6): hall, corner tower and drill yard, drawn by Look48.Academy (0.48).
public static class WarAcademyModels
{
    /// <summary>Model for the Kriegsakademie id, or null.</summary>
    public static Node3D Create(string id, BuildingDef def) => id is WarAcademyRules.WarAcademy or "war_academy" ? Look48.Academy() : null;
}
