using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 0.36 gates at 45° (BuildAngle): a diagonal gate covers the square around its diagonal and its node is turned by
// 45°. The gate model is 3 m wide, the diagonal of its 3×3 square 4.24 m: a short wall piece on each side
// ("DiagonalWings", palisade stakes or masonry) runs on to the square's corners, where the diagonal arms of the
// neighbouring wall segments (WallJoin, DefenseModels.Joined) end, so a gate in a diagonal wall has no gap.
public partial class BuildingView
{
    const string WingsName = "DiagonalWings";

    /// <summary>Diagonal gates showing their wall wings (tests).</summary>
    public int DiagonalGatesShown { get; private set; }

    void UpdateDiagonalGate(Node3D node, Building b, BuildingDef def)
    {
        bool want = BuildAngle.Diagonal(b.Rotation) && DefenseRules.IsGate(def) && (node == _ghost || b.Construction == null);
        var wings = node.GetNodeOrNull<Node3D>(WingsName);
        if (!want)
        {
            if (wings != null)
            {
                node.RemoveChild(wings);
                wings.QueueFree();
                if (node != _ghost) DiagonalGatesShown--;
            }
            return;
        }
        if (wings != null) return;
        float gateWidth = def.SizeX, half = (def.SizeX + def.SizeZ - 1) * 0.7071f;
        wings = DefenseModels.DiagonalWings(DefenseRules.TierOf(def) >= 1, gateWidth * 0.5f, half);
        wings.Name = WingsName;
        if (node == _ghost) ApplyGhostMaterial(wings);
        else DiagonalGatesShown++;
        node.AddChild(wings);
    }
}
