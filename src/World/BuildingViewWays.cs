using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.37 paths ("Weg", WayRules.KindPath): a gravel strip that follows the ground of its cell exactly (the same two
// triangles as the terrain tile), a few centimetres above it, instead of a flat box.
public partial class BuildingView
{
    const string PathSurfaceName = "PathSurface";
    static ShaderMaterial _pathMaterial, _pathFadeMaterial;
    /// <summary>0.49: gravel that runs on over all cells (path_look.gdshaderinc), and its soft edge.</summary>
    static ShaderMaterial PathMaterial => _pathMaterial ??= new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/path.gdshader") };
    static ShaderMaterial PathFadeMaterial => _pathFadeMaterial ??= new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/path_fade.gdshader") };

    void UpdatePathSurface(Node3D node, Building b, BuildingDef def, float floor)
    {
        foreach (var child in node.GetChildren())
            if (child is Node3D n && n.Name != PathSurfaceName) n.Visible = false;
        if (node != _ghost && ChunkPath(b)) // 0.38: finished paths are drawn by the chunk layer (BuildingViewPaths.cs)
        {
            node.GetNodeOrNull<MeshInstance3D>(PathSurfaceName)?.QueueFree();
            PathsTouched(b);
            return;
        }
        var f = b.GetFootprint(def);
        if (node.GetNodeOrNull<MeshInstance3D>(PathSurfaceName) is not { } mi)
        {
            mi = new MeshInstance3D { Name = PathSurfaceName, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            node.AddChild(mi);
        }
        // The node may be turned (rotation): build in world-aligned offsets and undo the node's yaw.
        mi.Rotation = new Vector3(0f, -node.Rotation.Y, 0f);
        mi.Mesh = PathMesh(f, floor, (x, z) => Ground(x, z));
        mi.MaterialOverride = node == _ghost ? _ghostMaterial : null;
    }

    static ArrayMesh PathMesh(Footprint f, float floor, System.Func<double, double, float> ground)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetMaterial(PathMaterial);
        double cx = f.CenterX, cz = f.CenterZ;
        for (int x = f.X0; x < f.X1; x++)
        for (int z = f.Z0; z < f.Z1; z++)
            PathCell(st, x, z, (px, pz) => new Vector3((float)(px - cx), ground(px, pz) - floor + 0.04f, (float)(pz - cz)));
        return st.Commit();
    }
}
