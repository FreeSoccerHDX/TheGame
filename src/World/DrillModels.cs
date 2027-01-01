using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.46: the Bohrturm (building.drill, 4×4, rules in src/Game/Drill46.cs): a derrick over a bore hole with a turning drill
// rod, in the gnomes' machine style. A look per level: 1 = timber, turned by a capstan with a brass gear; 2 = iron
// braces, a boiler with chimney and a driving gear train; 3 = copper coils and glowing rings at the head. The moving parts
// (DrillMotion) run while the workers drill (Building.Drilling, set by the authority; Refresh from UpgradeDecor).
// Same conventions as BuildingModels: origin at the footprint centre on the ground, front towards −Z.
public static class DrillModels
{
    const string MotionName = "DrillMotion";

    static DrillMotion MotionOf(Node3D model) => model?.GetNodeOrNull<DrillMotion>(MotionName);

    /// <summary>The drill turns while its workers drill, twice as fast with electricity.</summary>
    public static void Refresh(Node3D model, Building b)
    {
        if (b?.Def != DrillRules.Drill || MotionOf(model) is not { } m) return;
        m.Running = b.Drilling && b.Construction == null;
        m.Speed = b.Food?.Working == true ? 1 + Mathf.Clamp(b.Power, 0f, 1f) : 1f;
    }

    /// <summary>The drill of a building node turns (tests).</summary>
    public static bool Turning(Node3D buildingNode) => MotionOf(buildingNode?.GetNodeOrNull<Node3D>("Model"))?.Running == true;

    /// <summary>The level look a drill's model shows (0..2; -1 = none; tests).</summary>
    public static int TierOf(Node3D buildingNode) => MotionOf(buildingNode?.GetNodeOrNull<Node3D>("Model"))?.Tier ?? -1;

    /// <summary>The turn of the drill rod (rad; tests).</summary>
    public static float Angle(Node3D buildingNode) => MotionOf(buildingNode?.GetNodeOrNull<Node3D>("Model"))?.Angle ?? 0f;

}

/// <summary>The moving parts of a drill: the rod turns and bores up and down a little, the drive gear turns against it.</summary>
public partial class DrillMotion : Node3D
{
    public Node3D Rod, Pinion;
    public int Tier { get; init; }
    public bool Running { get; set; }
    public float Speed { get; set; } = 1f;
    public float Angle { get; private set; }

    public override void _Process(double delta)
    {
        if (!Running || Rod == null || !IsVisibleInTree()) return;
        using var prof = Profiler.Scope("fields");
        Angle += (float)delta * 1.6f * Speed;
        Rod.Rotation = new Vector3(0, -Angle, 0);
        Rod.Position = new Vector3(0, -0.06f + 0.06f * Mathf.Cos(Angle * 0.5f), 0);
        if (Pinion != null) Pinion.Rotation = new Vector3(0, Angle * 12f / 7f, 0);
    }
}
