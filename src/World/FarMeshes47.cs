using System;
using Godot;

namespace Gnomeworks.World;

/// <summary>
/// 0.47: simplified meshes for far figures (UnitView, beyond the crowd radius of the graphics preset). A crowd mesh is
/// indexed and reduced with Godot's mesh simplifier (ImporterMesh.GenerateLods, meshoptimizer); the coarsest level
/// that keeps at least <see cref="KeepShare"/> of the triangles is used. Vertex colours stay, so the material is the
/// same. Without a usable level the mesh is returned as it is.
/// </summary>
public static class FarMeshes
{
    /// <summary>Share of the triangles a far mesh keeps at least (a gnome 150–400 m away is a few pixels tall).</summary>
    const float KeepShare = 0.12f;

    /// <summary>Triangles before and after of the last simplified mesh (bench line).</summary>
    public static int LastBefore, LastAfter;

    public static ArrayMesh Simplified(ArrayMesh mesh)
    {
        if (mesh == null || mesh.GetSurfaceCount() == 0) return mesh;
        try
        {
            var st = new SurfaceTool();
            st.CreateFrom(mesh, 0);
            st.Index();
            var arrays = st.CommitToArrays();
            var indices = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            if (indices == null || indices.Length < 3) return mesh;
            var im = new ImporterMesh();
            // Everything the engine reads stays alive until it is done (MeshSurfaces.cs).
            var noShapes = new Godot.Collections.Array<Godot.Collections.Array>();
            var noLods = new Godot.Collections.Dictionary();
            var noBones = new Godot.Collections.Array();
            im.AddSurface(Mesh.PrimitiveType.Triangles, arrays, noShapes, noLods);
            im.GenerateLods(25f, 60f, noBones);
            System.GC.KeepAlive(arrays);
            System.GC.KeepAlive(noShapes);
            System.GC.KeepAlive(noLods);
            System.GC.KeepAlive(noBones);
            int lods = im.GetSurfaceLodCount(0);
            int[] best = null;
            for (int i = 0; i < lods; i++)
            {
                var lod = im.GetSurfaceLodIndices(0, i);
                if (lod == null || lod.Length < 3) continue;
                if (lod.Length >= indices.Length * KeepShare) best = lod; // levels get coarser; keep the last one above the share
            }
            if (best == null || best.Length >= indices.Length) return mesh;
            var fewer = SurfaceArrays.From(arrays);
            fewer[(int)Mesh.ArrayType.Index] = best;
            var far = new ArrayMesh();
            far.AddTriangles(fewer);
            if (mesh.SurfaceGetMaterial(0) is { } mat) far.SurfaceSetMaterial(0, mat);
            if (indices.Length / 3 >= LastBefore) // the largest one (the body)
            {
                LastBefore = indices.Length / 3;
                LastAfter = best.Length / 3;
            }
            return far;
        }
        catch (Exception e)
        {
            GD.PushWarning($"[farmesh] simplify failed: {e.Message}");
            return mesh;
        }
    }
}
