using System.Collections.Generic;
using System.Linq;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// 0.13: placements beyond the reach that wait until the hero has walked there (Main, MainConstruction.cs)
/// are shown as translucent yellow ghosts with their footprint, so the player sees where he will build.
/// </summary>
public partial class BuildingView
{
    static readonly Color PendingColor = new(1f, 0.86f, 0.35f, 0.38f);
    readonly Dictionary<PendingPlacement, Node3D> _pending = new();
    StandardMaterial3D _pendingMaterial;

    /// <summary>Pending ghosts shown (tests).</summary>
    public int PendingGhosts => _pending.Count;

    /// <summary>Shows exactly these pending placements (call again to move them with the origin; empty hides all).</summary>
    public void ShowPending(IReadOnlyList<PendingPlacement> list)
    {
        list ??= System.Array.Empty<PendingPlacement>();
        foreach (var key in _pending.Keys.Where(k => !list.Contains(k)).ToList())
        {
            _pending[key].QueueFree();
            _pending.Remove(key);
        }
        foreach (var pp in list)
        {
            var def = BuildingDatabase.Get(pp.Def);
            if (def == null) continue;
            if (!_pending.TryGetValue(pp, out var node))
            {
                _pendingMaterial ??= new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    CullMode = BaseMaterial3D.CullModeEnum.Back,
                    AlbedoColor = PendingColor,
                };
                node = new Node3D { Name = "Pending" };
                var model = CreateModel(def);
                ApplyPendingMaterial(model);
                node.AddChild(model);
                for (int cz = 0; cz < def.SizeZ; cz++)
                for (int cx = 0; cx < def.SizeX; cx++)
                {
                    node.AddChild(new MeshInstance3D
                    {
                        Mesh = new BoxMesh { Size = new Vector3(0.94f, 0.04f, 0.94f) },
                        MaterialOverride = _pendingMaterial,
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                        Position = new Vector3(cx - def.SizeX * 0.5f + 0.5f, 0.03f, cz - def.SizeZ * 0.5f + 0.5f),
                    });
                }
                AddChild(node);
                _pending[pp] = node;
            }
            PlaceBuilding(node, new Building { Def = pp.Def, X = pp.X, Z = pp.Z, Rotation = pp.Rotation, Level = pp.Level });
        }
    }

    void ApplyPendingMaterial(Node node)
    {
        if (node is GeometryInstance3D g)
        {
            g.MaterialOverride = _pendingMaterial;
            g.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }
        if (node is Light3D light) light.Visible = false;
        if (node is GpuParticles3D or CpuParticles3D) ((Node3D)node).Visible = false;
        foreach (var child in node.GetChildren()) ApplyPendingMaterial(child);
    }
}
