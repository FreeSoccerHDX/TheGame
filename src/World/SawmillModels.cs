using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// The blade of the sawmill (0.15, drawn by Look48.SawmillRise): it turns while the sawyers work (Building.Food.Working);
// UpgradeDecor.Refresh passes every change of the building on.
public static class SawmillModels
{
    const string BladeName = "Blade";

    /// <summary>The blade turns while the sawmill works.</summary>
    public static void Refresh(Node3D model, Building b)
    {
        if (b?.Def == SawmillRules.Sawmill && model?.GetNodeOrNull<FoodSpinner>(BladeName) is { } blade) blade.Spinning = b.Food?.Working == true;
    }

    /// <summary>The blade of a sawmill model turns (tests).</summary>
    public static bool BladeSpinning(Node3D buildingNode) =>
        buildingNode?.GetNodeOrNull<Node3D>("Model")?.GetNodeOrNull<FoodSpinner>(BladeName)?.Spinning == true;
}
