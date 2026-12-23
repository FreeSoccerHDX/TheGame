using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.49: buildings are copies of models made ahead on a worker thread (ModelStore49.cs), and their parts are merged without
// asking the graphics card (MeshShapes49.cs). Both must look exactly like a model made the plain way.
public partial class Main
{
    /// <summary>Tour step "models49" (after workers,village).</summary>
    async Task TourModels49(string dir)
    {
        var shapes = new Mesh[]
        {
            new BoxMesh { Size = new Vector3(1.2f, 0.4f, 2.1f) },
            new PrismMesh { Size = new Vector3(1.4f, 0.8f, 0.6f), LeftToRight = 0.3f },
            new CylinderMesh { TopRadius = 0.2f, BottomRadius = 0.7f, Height = 1.1f, RadialSegments = 9, Rings = 1 },
            new CylinderMesh { TopRadius = 0f, BottomRadius = 0.5f, Height = 0.9f, RadialSegments = 6, Rings = 4 },
            new SphereMesh { Radius = 0.6f, Height = 0.9f, RadialSegments = 8, Rings = 4 },
            new TorusMesh { InnerRadius = 0.4f, OuterRadius = 0.7f, Rings = 12, RingSegments = 6 },
            new CapsuleMesh { Radius = 0.3f, Height = 1.5f, RadialSegments = 8, Rings = 3 },
        };
        var wrong = shapes.Select(MeshShapes.Difference).Where(d => d != null).ToList();
        GD.Print($"[auto] models49: {shapes.Length} shapes like those of the engine{(wrong.Count > 0 ? ": " + string.Join("; ", wrong) : "")}" + $" ok={wrong.Count == 0}");

        ModelStore.Prepare();
        bool ready = await WaitUntilTrue(() => ModelStore.Ready, 120);
        int made = ModelStore.MadeHere, copied = 0, reads = StaticBatch.ReadBacks;
        var differ = new List<string>();
        foreach (var def in BuildingDatabase.All)
        {
            var copy = ModelStore.Copy(def);
            if (copy == null) continue;
            copied++;
            var plain = BuildingModels.Create(def);
            var (a, sizeA) = Describe(plain);
            var (b, sizeB) = Describe(copy);
            // The copy is baked: its corners went through the transforms of the parts once more, which costs the last bits of a float.
            if (a != b || (sizeA - sizeB).Abs() is var d && Mathf.Max(d.X, Mathf.Max(d.Y, d.Z)) > 0.001f)
                differ.Add($"{def.Id} ({a}, {sizeA} / {b}, {sizeB})");
            plain.Free();
            copy.Free();
            if (copied % 8 == 0) await Frames(1);
        }
        GD.Print($"[auto] models49: {ModelStore.Prepared} models prepared by the worker thread, {copied} kinds copied, {ModelStore.MadeHere - made} made for it here, meshes read back since the start {reads}" + $" ok={ready && copied > 50 && ModelStore.MadeHere == made}");
        GD.Print($"[auto] models49: copies like the plain models{(differ.Count > 0 ? ": " + string.Join(", ", differ.Take(6)) : "")}" + $" ok={differ.Count == 0}");

        // Triangles, outer box and names of the parts that are looked up later.
        static (string Parts, Vector3 Size) Describe(Node3D model)
        {
            int triangles = 0;
            Aabb? box = null;
            var names = new List<string>();
            void Walk(Node n, Transform3D xf)
            {
                if (n is Node3D n3) xf *= n3.Transform;
                string name = n.Name;
                if (name.Length > 0 && name[0] is not ('@' or '_') /* unnamed; a copy calls it _Node3D_12 */ && !name.StartsWith("Batched")) names.Add(name);
                if (n is MeshInstance3D { Mesh: { } mesh })
                {
                    triangles += mesh.GetFaces().Length / 3;
                    var part = new Aabb(xf * mesh.GetFaces().FirstOrDefault(), Vector3.Zero);
                    foreach (var v in mesh.GetFaces()) part = part.Expand(xf * v);
                    box = box is { } o ? o.Merge(part) : part;
                }
                foreach (var c in n.GetChildren()) Walk(c, xf);
            }
            Walk(model, Transform3D.Identity);
            names.Sort(System.StringComparer.Ordinal);
            var size = box?.Size ?? Vector3.Zero;
            return ($"{triangles} triangles, {string.Join(",", names)}", size);
        }
    }
}
