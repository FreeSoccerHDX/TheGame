using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

// 0.32 3D model of the waypoint marker (WaypointRules.Marker, 1×1, about 2.2 m): a few field stones around the foot of a
// wooden post with a cross piece and a red-gold pennant, and a small sign board. Same conventions as BuildingModels:
// origin at the footprint centre on the ground, front towards −Z. Hooked into BuildingModels.Create.
public static class WaypointModels
{
    static StandardMaterial3D _cloth, _clothEdge;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f, bool twoSided = false) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough, CullMode = twoSided ? BaseMaterial3D.CullModeEnum.Disabled : BaseMaterial3D.CullModeEnum.Back };

    static StandardMaterial3D Cloth => Mat(ref _cloth, new Color(0.78f, 0.20f, 0.16f), 0.95f, true);
    static StandardMaterial3D ClothEdge => Mat(ref _clothEdge, new Color(0.95f, 0.76f, 0.26f), 0.95f, true);

    /// <summary>0.33: name of the pennant mesh (its material shows the waypoint colour, or neutral cloth).</summary>
    public const string PennantName = "Pennant";

    /// <summary>Model of the marker, or null for other ids.</summary>
    public static Node3D Create(string id, BuildingDef def) => id is WaypointRules.Marker or "waypoint" ? Marker() : null;

    static MeshInstance3D Add(Node3D parent, Mesh mesh, Material mat, Vector3 pos, Vector3? rotDeg = null)
    {
        var mi = new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Position = pos };
        if (rotDeg is { } r) mi.RotationDegrees = r;
        parent.AddChild(mi);
        return mi;
    }

    static Node3D Marker()
    {
        var root = Look48.WaypointPost(); // 0.48
        // Pennant: a triangle flying east from the top of the post, with a golden edge.
        var flag = new ArrayMesh();
        var verts = new[] { new Vector3(0.05f, 2.12f, 0), new Vector3(0.05f, 1.62f, 0), new Vector3(0.78f, 1.9f, 0) };
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = new[] { Vector3.Back, Vector3.Back, Vector3.Back };
        flag.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        Add(root, flag, Cloth, Vector3.Zero).Name = PennantName; // 0.33: tinted in the waypoint colour (WaypointLabels)
        Add(root, new BoxMesh { Size = new Vector3(0.03f, 0.52f, 0.025f) }, ClothEdge, new Vector3(0.065f, 1.87f, 0)).Name = "PennantEdge";
        return root;
    }
}
