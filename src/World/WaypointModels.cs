using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

// 0.32 3D model of the waypoint marker (WaypointRules.Marker, 1×1, about 2.2 m): a few field stones around the foot of a
// wooden post with a cross piece and a red-gold pennant, and a small sign board. Same conventions as BuildingModels:
// origin at the footprint centre on the ground, front towards −Z. Hooked into BuildingModels.Create.
public static class WaypointModels
{
    static StandardMaterial3D _stone, _stoneDark, _wood, _woodDark, _cloth, _clothEdge, _board;

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float rough = 0.9f, bool twoSided = false) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = rough, CullMode = twoSided ? BaseMaterial3D.CullModeEnum.Disabled : BaseMaterial3D.CullModeEnum.Back };

    static StandardMaterial3D Stone => Mat(ref _stone, new Color(0.56f, 0.55f, 0.52f));
    static StandardMaterial3D StoneDark => Mat(ref _stoneDark, new Color(0.40f, 0.39f, 0.37f));
    static StandardMaterial3D Wood => Mat(ref _wood, new Color(0.55f, 0.37f, 0.21f));
    static StandardMaterial3D WoodDark => Mat(ref _woodDark, new Color(0.32f, 0.20f, 0.12f));
    static StandardMaterial3D Cloth => Mat(ref _cloth, new Color(0.78f, 0.20f, 0.16f), 0.95f, true);
    static StandardMaterial3D ClothEdge => Mat(ref _clothEdge, new Color(0.95f, 0.76f, 0.26f), 0.95f, true);
    static StandardMaterial3D Board => Mat(ref _board, new Color(0.72f, 0.56f, 0.36f));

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
        var root = new Node3D();
        // Field stones around the foot.
        var stones = new (Vector3 Pos, float R, bool Dark)[]
        {
            (new Vector3(0.22f, 0.08f, 0.05f), 0.14f, false), (new Vector3(-0.18f, 0.07f, 0.16f), 0.12f, true),
            (new Vector3(-0.12f, 0.08f, -0.2f), 0.13f, false), (new Vector3(0.12f, 0.06f, 0.22f), 0.1f, true),
            (new Vector3(-0.26f, 0.06f, -0.04f), 0.1f, false),
        };
        foreach (var (pos, r, dark) in stones)
            Add(root, new SphereMesh { Radius = r, Height = r * 1.3f, RadialSegments = 6, Rings = 3 }, dark ? StoneDark : Stone, pos);
        // The post and its cross piece.
        Add(root, new CylinderMesh { TopRadius = 0.055f, BottomRadius = 0.07f, Height = 2.2f, RadialSegments = 6, Rings = 1 }, Wood, new Vector3(0, 1.1f, 0));
        Add(root, new CylinderMesh { TopRadius = 0.07f, BottomRadius = 0.05f, Height = 0.1f, RadialSegments = 6, Rings = 1 }, WoodDark, new Vector3(0, 2.24f, 0));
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
        // Sign board on the front (−Z) at eye height.
        Add(root, new BoxMesh { Size = new Vector3(0.5f, 0.26f, 0.04f) }, Board, new Vector3(0, 1.25f, -0.09f));
        Add(root, new BoxMesh { Size = new Vector3(0.54f, 0.04f, 0.05f) }, WoodDark, new Vector3(0, 1.39f, -0.09f));
        Add(root, new BoxMesh { Size = new Vector3(0.54f, 0.04f, 0.05f) }, WoodDark, new Vector3(0, 1.11f, -0.09f));
        return root;
    }
}
