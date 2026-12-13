using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 0.37 paths ("Weg", WayRules.KindPath): a gravel strip that follows the ground of its cell exactly (the same two
// triangles as the terrain tile), a few centimetres above it, instead of a flat box; with darker pebbles scattered on it.
public partial class BuildingView
{
    const string PathSurfaceName = "PathSurface";
    static StandardMaterial3D _pathMaterial;
    static readonly Color Gravel = new(0.56f, 0.5f, 0.41f), GravelDark = new(0.44f, 0.39f, 0.32f);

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
        _pathMaterial ??= new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 1f, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
        st.SetMaterial(_pathMaterial);
        double cx = f.CenterX, cz = f.CenterZ;
        for (int x = f.X0; x < f.X1; x++)
        for (int z = f.Z0; z < f.Z1; z++)
        {
            Vector3 P(double px, double pz) => new((float)(px - cx), ground(px, pz) - floor + 0.04f, (float)(pz - cz));
            var a = P(x, z);
            var bb = P(x + 1, z);
            var c = P(x, z + 1);
            var d = P(x + 1, z + 1);
            st.SetColor((x + z) % 2 == 0 ? Gravel : GravelDark.Lerp(Gravel, 0.5f));
            st.SetNormal(Vector3.Up);
            st.AddVertex(a);
            st.AddVertex(bb);
            st.AddVertex(c);
            st.AddVertex(d);
            st.AddVertex(c);
            st.AddVertex(bb);
            // Pebbles: small dark specks on the gravel (fixed per cell).
            uint h = (uint)(x * 73856093 ^ z * 19349663);
            for (int i = 0; i < 4; i++)
            {
                h = h * 1664525u + 1013904223u;
                double px = x + 0.15 + (h >> 8 & 0xFF) / 255.0 * 0.7, pz = z + 0.15 + (h >> 16 & 0xFF) / 255.0 * 0.7;
                var p = P(px, pz) + new Vector3(0, 0.008f, 0);
                const float r = 0.06f;
                st.SetColor(GravelDark);
                st.AddVertex(p + new Vector3(-r, 0, -r));
                st.AddVertex(p + new Vector3(r, 0, -r));
                st.AddVertex(p + new Vector3(0, 0, r));
            }
        }
        return st.Commit();
    }
}
