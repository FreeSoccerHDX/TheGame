using System;
using System.Runtime.CompilerServices;
using Godot;
using Godot.NativeInterop;

namespace Gnomeworks.World;

/// <summary>What one surface of a mesh is made of, by <see cref="Mesh.ArrayType"/>: ordinary C# arrays (see <see cref="MeshSurfaces"/>).</summary>
public sealed class SurfaceArrays
{
    readonly Array[] _parts = new Array[(int)Mesh.ArrayType.Max];

    /// <summary>Vector3[], Vector2[], Color[], float[] or int[]; null = the surface has none.</summary>
    public Array this[int type]
    {
        get => _parts[type];
        set => _parts[type] = value;
    }

    /// <summary>A copy of what the engine returned for a surface.</summary>
    public static SurfaceArrays From(Godot.Collections.Array arrays)
    {
        var copy = new SurfaceArrays();
        for (int i = 0; i < copy._parts.Length; i++)
        {
            var part = arrays[i];
            copy._parts[i] = part.VariantType switch
            {
                Variant.Type.Nil => null,
                Variant.Type.PackedVector3Array => part.AsVector3Array(),
                Variant.Type.PackedVector2Array => part.AsVector2Array(),
                Variant.Type.PackedColorArray => part.AsColorArray(),
                Variant.Type.PackedFloat32Array => part.AsFloat32Array(),
                Variant.Type.PackedInt32Array => part.AsInt32Array(),
                _ => throw new ArgumentException($"{(Mesh.ArrayType)i}: {part.VariantType}"),
            };
        }
        return copy;
    }
}

/// <summary>
/// The only way the game hands arrays to a mesh. Godot.Collections.Array and the Variants put into it are not safe beside other
/// threads (Godot 4.7.2): they give the engine raw pointers to C# objects, which the garbage collector may move (DangerousSelfRef)
/// or free (the bindings do not keep arguments alive) at that moment. It ended the game now and then while a world loaded
/// (0xC0000005). Here the values lie on the stack, and the one object the call needs is pinned and disposed of at once.
/// </summary>
public static class MeshSurfaces
{
    sealed class Pinnable
    {
        public byte Data;
    }

    // Left out, the bindings would make new ones for each call. These live on, and the engine only gets copies of their pointers.
    static readonly Godot.Collections.Array<Godot.Collections.Array> NoShapes = new();
    static readonly Godot.Collections.Dictionary NoLods = new();

    /// <summary>Adds a surface of triangles; any thread. <paramref name="blendShape"/>: positions and normals of one blend shape.</summary>
    public static unsafe void AddTriangles(this ArrayMesh mesh, SurfaceArrays arrays, SurfaceArrays blendShape = null)
    {
        var all = Collect(arrays);
        fixed (byte* _ = &Unsafe.As<Pinnable>(all).Data)
        {
            if (blendShape == null) mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, all, NoShapes, NoLods);
            else
            {
                var shape = Collect(blendShape);
                fixed (byte* __ = &Unsafe.As<Pinnable>(shape).Data)
                {
                    var list = ListOf(VariantUtils.CreateFromArray(shape));
                    fixed (byte* ___ = &Unsafe.As<Pinnable>(list).Data)
                    {
                        var shapes = new Godot.Collections.Array<Godot.Collections.Array>(list);
                        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, all, shapes, NoLods);
                        GC.KeepAlive(shapes);
                        list.Dispose();
                    }
                    shape.Dispose();
                }
            }
            all.Dispose();
        }
        GC.KeepAlive(mesh);
    }

    static unsafe Godot.Collections.Array Collect(SurfaceArrays arrays)
    {
        NativeFuncs.godotsharp_array_new(out godot_array native);
        NativeFuncs.godotsharp_array_resize(ref native, (int)Mesh.ArrayType.Max);
        var slots = NativeFuncs.godotsharp_array_ptrw(ref native);
        for (int i = 0; i < (int)Mesh.ArrayType.Max; i++)
            switch (arrays[i])
            {
                case null: break;
                case Vector3[] v: slots[i] = VariantUtils.CreateFromPackedVector3Array(v.AsSpan()); break;
                case Vector2[] v: slots[i] = VariantUtils.CreateFromPackedVector2Array(v.AsSpan()); break;
                case Color[] v: slots[i] = VariantUtils.CreateFromPackedColorArray(v.AsSpan()); break;
                case float[] v: slots[i] = VariantUtils.CreateFromPackedFloat32Array(v.AsSpan()); break;
                case int[] v: slots[i] = VariantUtils.CreateFromPackedInt32Array(v.AsSpan()); break;
                case var other: throw new ArgumentException($"{(Mesh.ArrayType)i}: {other.GetType().Name}");
            }
        return Managed(ref native);
    }

    /// <summary>A list with one item; takes the item over.</summary>
    static unsafe Godot.Collections.Array ListOf(godot_variant item)
    {
        NativeFuncs.godotsharp_array_new(out godot_array native);
        NativeFuncs.godotsharp_array_resize(ref native, 1);
        NativeFuncs.godotsharp_array_ptrw(ref native)[0] = item;
        return Managed(ref native);
    }

    static Godot.Collections.Array Managed(ref godot_array native)
    {
        var box = VariantUtils.CreateFromArray(native);
        var result = VariantUtils.ConvertToArray(box);
        box.Dispose();
        native.Dispose();
        return result;
    }
}
