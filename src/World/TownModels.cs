using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// Models of a faction town that no player building has: whole ring sections (one MultiMesh of stakes or merlons each,
/// so a full ring costs a few dozen draw calls), the open gate, and the scaffold around a building under way.
/// </summary>
public static class TownModels
{
    static readonly Color Wood = new(0.46f, 0.33f, 0.2f), Dark = new(0.3f, 0.21f, 0.13f), Stone = new(0.58f, 0.56f, 0.53f), StoneDark = new(0.46f, 0.44f, 0.42f);
    static StandardMaterial3D _wood, _dark, _stone, _stoneDark, _earth;

    static StandardMaterial3D Mat(ref StandardMaterial3D m, Color c) => m ??= new StandardMaterial3D { AlbedoColor = c, Roughness = 0.92f };

    /// <summary>Is this kind drawn here (along its footprint, not turned)?</summary>
    public static bool Own(string kind) => kind is "wall" or "stonewall" or "gate" or "stonegate";

    /// <summary>A ring piece, centred on its footprint.</summary>
    public static Node3D Ring(string kind, Footprint f)
    {
        var root = new Node3D { Name = "Model" };
        bool along = f.W >= f.D, stone = kind.StartsWith("stone");
        float len = Math.Max(f.W, f.D);
        if (!along) root.AddChild(new Node3D { Name = "Turn", Rotation = new Vector3(0f, Mathf.Pi * 0.5f, 0f) });
        var at = along ? root : root.GetChild<Node3D>(0);
        if (kind is "gate" or "stonegate")
        {
            foreach (float s in new[] { -1f, 1f })
            {
                var post = stone ? new Vector3(0.6f, 3.6f, 1.1f) : new Vector3(0.4f, 3.4f, 0.4f);
                at.AddChild(Box(post, stone ? Mat(ref _stone, Stone) : Mat(ref _dark, Dark), new Vector3(s * (len * 0.5f - post.X * 0.5f), post.Y * 0.5f, 0f)));
                // The open leaf, turned inwards.
                at.AddChild(Box(new Vector3(0.12f, 2.4f, 1.5f), Mat(ref _wood, Wood), new Vector3(s * (len * 0.5f - post.X - 0.1f), 1.25f, 0.9f)));
            }
            at.AddChild(Box(new Vector3(len, 0.45f, stone ? 1.1f : 0.45f), stone ? Mat(ref _stone, Stone) : Mat(ref _dark, Dark), new Vector3(0f, 3.4f, 0f)));
            return root;
        }
        if (stone)
        {
            at.AddChild(Box(new Vector3(len, 2.7f, 0.9f), Mat(ref _stone, Stone), new Vector3(0f, 1.35f, 0f)));
            at.AddChild(Box(new Vector3(len, 0.5f, 1f), Mat(ref _stoneDark, StoneDark), new Vector3(0f, 0.25f, 0f)));
            at.AddChild(Row(new BoxMesh { Size = new Vector3(0.55f, 0.5f, 0.9f) }, Mat(ref _stone, Stone), len, 1.1f, 2.95f, 0f));
            return root;
        }
        at.AddChild(Row(new CylinderMesh { TopRadius = 0.04f, BottomRadius = 0.17f, Height = 2.6f, RadialSegments = 6, Rings = 1 }, Mat(ref _wood, Wood), len, 0.34f, 1.3f, 0.12f));
        foreach (float y in new[] { 0.7f, 1.6f })
            at.AddChild(Box(new Vector3(len, 0.12f, 0.1f), Mat(ref _dark, Dark), new Vector3(0f, y, 0.18f)));
        return root;
    }

    /// <summary>Stakes, trodden ground and a scaffold around a building under way.</summary>
    public static Node3D Scaffold(Footprint f)
    {
        var root = new Node3D { Name = "Scaffold" };
        root.AddChild(Box(new Vector3(f.W, 0.06f, f.D), Mat(ref _earth, new Color(0.4f, 0.32f, 0.22f)), new Vector3(0f, 0.05f, 0f)));
        foreach (float sx in new[] { -1f, 1f })
        foreach (float sz in new[] { -1f, 1f })
            root.AddChild(Box(new Vector3(0.12f, 2.8f, 0.12f), Mat(ref _dark, Dark), new Vector3(sx * f.W * 0.5f, 1.4f, sz * f.D * 0.5f)));
        foreach (float sz in new[] { -1f, 1f })
            root.AddChild(Box(new Vector3(f.W, 0.08f, 0.1f), Mat(ref _wood, Wood), new Vector3(0f, 2.1f, sz * f.D * 0.5f)));
        for (int i = 0; i < 3; i++)
            root.AddChild(Box(new Vector3(1.6f, 0.14f, 0.2f), Mat(ref _wood, Wood), new Vector3(f.W * 0.5f + 0.6f, 0.1f + i * 0.14f, -0.3f + i * 0.1f)));
        return root;
    }

    static MeshInstance3D Box(Vector3 size, Material mat, Vector3 pos) => new() { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat, Position = pos };

    static MultiMeshInstance3D Row(Mesh mesh, Material mat, float length, float step, float y, float jitter)
    {
        int n = Math.Max(1, (int)Math.Round(length / step));
        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh, InstanceCount = n };
        for (int i = 0; i < n; i++)
        {
            float h = jitter * ((i * 7919 % 17) / 8f - 1f);
            mm.SetInstanceTransform(i, new Transform3D(Basis.Identity, new Vector3((i + 0.5f) * length / n - length * 0.5f, y + h, 0f)));
        }
        return new MultiMeshInstance3D { Multimesh = mm, MaterialOverride = mat };
    }
}
