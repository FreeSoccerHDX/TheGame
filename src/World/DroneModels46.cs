using System.Collections.Generic;
using Godot;

namespace Gnomeworks.World;

/// <summary>What a drone looks like: the cargo claw, the builder's tool arm, or the war drone's coil gun.</summary>
public enum DroneLook { Carrier, Builder, War }

/// <summary>
/// 0.46: the gnomes' drone, reusable for every kind: a riveted brass kettle with a copper belt, a glowing eye, four arms with
/// propellers and two skids. About 1.2 m wide, origin where the skids touch the ground, front towards −Z.
/// Many drones: draw <see cref="Body"/> and <see cref="Rotor"/> (at <see cref="RotorSpots"/>) as MultiMeshes with
/// <see cref="Material"/> (DroneView46). A single one: <see cref="Create"/> and turn the children "Rotor0".."Rotor3" about Y.
/// </summary>
public static class DroneModels46
{
    /// <summary>Middle of the propellers.</summary>
    public static readonly Vector3[] RotorSpots =
    {
        new(-0.47f, 0.71f, -0.47f), new(0.47f, 0.71f, -0.47f), new(0.47f, 0.71f, 0.47f), new(-0.47f, 0.71f, 0.47f),
    };
    /// <summary>Where a carried load hangs (its top).</summary>
    public const float LoadTop = 0.2f;
    /// <summary>Muzzle of the war drone.</summary>
    public static readonly Vector3 Muzzle = new(0f, 0.3f, -0.66f);

    static readonly Color Brass = new(0.82f, 0.61f, 0.25f), BrassDark = new(0.6f, 0.43f, 0.17f), Copper = new(0.72f, 0.38f, 0.22f),
        Iron = new(0.28f, 0.29f, 0.32f), Wood = new(0.5f, 0.34f, 0.2f), Glow = new(0.5f, 0.95f, 1f), Blade = new(0.66f, 0.5f, 0.32f);

    static readonly Dictionary<DroneLook, ArrayMesh> _bodies = new();
    static ArrayMesh _rotor, _crate;

    /// <summary>The crate a carrier drone holds: white with darker slats, tinted by the goods (instance colour); origin at its centre, 0.42 × 0.34 × 0.42 m.</summary>
    public static Mesh Crate()
    {
        if (_crate != null) return _crate;
        var b = new Baker();
        b.Box(0.38f, 0.3f, 0.38f, Colors.White, Vector3.Zero);
        var slat = new Color(0.55f, 0.55f, 0.55f);
        foreach (float y in new[] { -0.14f, 0.14f }) b.Box(0.42f, 0.06f, 0.42f, slat, new Vector3(0f, y, 0f));
        return _crate = b.Done();
    }

    public static Material Material() => WorkerModel.VertexColorMaterial();

    sealed class Baker
    {
        readonly SurfaceTool _st = new();
        public Baker() => _st.Begin(Mesh.PrimitiveType.Triangles);
        public void Add(PrimitiveMesh mesh, Color color, Vector3 at, Vector3? rotation = null, Vector3? scale = null) =>
            WorkerModel.Append(_st, mesh, new Transform3D(Basis.FromEuler(rotation ?? Vector3.Zero) * Basis.FromScale(scale ?? Vector3.One), at), color);
        public void Box(float x, float y, float z, Color c, Vector3 at, Vector3? rotation = null) => Add(new BoxMesh { Size = new Vector3(x, y, z) }, c, at, rotation);
        public void Rod(float radius, float length, Color c, Vector3 at, Vector3? rotation = null, int sides = 8, float top = -1) =>
            Add(new CylinderMesh { TopRadius = top < 0 ? radius : top, BottomRadius = radius, Height = length, RadialSegments = sides, Rings = 0 }, c, at, rotation);
        public ArrayMesh Done() => _st.Commit();
    }

    /// <summary>The whole drone without its propellers as one mesh with vertex colours (cached).</summary>
    public static ArrayMesh Body(DroneLook look)
    {
        if (_bodies.TryGetValue(look, out var mesh)) return mesh;
        var b = new Baker();
        const float mid = 0.46f, quarter = Mathf.Pi / 2f;
        // The kettle: a round body, a belt with rivets, a cap with a gear and a small valve.
        b.Add(new SphereMesh { Radius = 0.27f, Height = 0.46f, RadialSegments = 14, Rings = 8 }, look == DroneLook.War ? BrassDark : Brass, new Vector3(0f, mid, 0f));
        b.Rod(0.285f, 0.07f, look == DroneLook.War ? Iron : Copper, new Vector3(0f, mid, 0f), null, 16);
        for (int i = 0; i < 8; i++)
        {
            float a = Mathf.Tau * (i + 0.5f) / 8;
            b.Box(0.03f, 0.03f, 0.03f, Iron, new Vector3(Mathf.Cos(a) * 0.29f, mid, Mathf.Sin(a) * 0.29f), new Vector3(0f, -a, 0f));
        }
        b.Rod(0.13f, 0.05f, Iron, new Vector3(0f, 0.695f, 0f), null, 12);
        for (int i = 0; i < 8; i++)
        {
            float a = Mathf.Tau * i / 8;
            b.Box(0.05f, 0.035f, 0.04f, Iron, new Vector3(Mathf.Cos(a) * 0.145f, 0.695f, Mathf.Sin(a) * 0.145f), new Vector3(0f, -a, 0f));
        }
        b.Rod(0.035f, 0.12f, Copper, new Vector3(0f, 0.76f, 0f));
        b.Add(new SphereMesh { Radius = 0.045f, Height = 0.09f, RadialSegments = 8, Rings = 4 }, Glow, new Vector3(0f, 0.84f, 0f));
        // The eye in front.
        b.Rod(0.115f, 0.09f, Iron, new Vector3(0f, mid + 0.05f, -0.25f), new Vector3(quarter, 0f, 0f), 12);
        b.Add(new SphereMesh { Radius = 0.09f, Height = 0.18f, RadialSegments = 10, Rings = 6 }, Glow, new Vector3(0f, mid + 0.05f, -0.28f), null, new Vector3(1f, 1f, 0.6f));
        // Arms, motors and skids.
        foreach (var spot in RotorSpots)
        {
            float yaw = Mathf.Atan2(spot.X, spot.Z);
            var dir = new Vector3(spot.X, 0f, spot.Z).Normalized();
            b.Box(0.055f, 0.045f, 0.44f, Wood, new Vector3(0f, 0.56f, 0f) + dir * 0.43f, new Vector3(0f, yaw, 0f));
            b.Rod(0.065f, 0.15f, Copper, new Vector3(spot.X, 0.6f, spot.Z), null, 10);
            b.Rod(0.02f, 0.06f, Iron, new Vector3(spot.X, 0.7f, spot.Z), null, 6);
        }
        foreach (float side in new[] { -1f, 1f })
        {
            b.Rod(0.022f, 0.66f, Iron, new Vector3(side * 0.3f, 0.022f, 0f), new Vector3(quarter, 0f, 0f), 6);
            foreach (float z in new[] { -0.16f, 0.16f }) b.Rod(0.018f, 0.36f, Iron, new Vector3(side * 0.24f, 0.2f, z), new Vector3(0f, 0f, side * 0.36f), 6);
        }
        switch (look)
        {
            case DroneLook.Carrier: // the claw under the belly
                foreach (float side in new[] { -1f, 1f }) b.Box(0.03f, 0.1f, 0.1f, Iron, new Vector3(side * 0.1f, 0.2f, 0f), new Vector3(0f, 0f, side * -0.3f));
                break;
            case DroneLook.Builder: // an arm with a hammer in front, a small tool box
                b.Rod(0.025f, 0.34f, Iron, new Vector3(0.14f, 0.27f, -0.3f), new Vector3(-1.1f, 0f, 0f), 6);
                b.Box(0.16f, 0.08f, 0.08f, BrassDark, new Vector3(0.14f, 0.2f, -0.46f));
                b.Box(0.22f, 0.1f, 0.16f, Wood, new Vector3(0f, 0.19f, 0.05f));
                break;
            case DroneLook.War: // a barrel with glowing coils
                b.Rod(0.05f, 0.5f, Iron, new Vector3(0f, 0.3f, -0.4f), new Vector3(quarter, 0f, 0f), 10);
                for (int i = 0; i < 3; i++) b.Rod(0.075f, 0.04f, i == 1 ? Copper : Glow, new Vector3(0f, 0.3f, -0.36f - i * 0.1f), new Vector3(quarter, 0f, 0f), 10);
                break;
        }
        return _bodies[look] = b.Done();
    }

    /// <summary>A propeller with two blades, origin in its middle, turning about Y (cached).</summary>
    public static ArrayMesh Rotor()
    {
        if (_rotor != null) return _rotor;
        var b = new Baker();
        b.Rod(0.04f, 0.05f, Copper, Vector3.Zero, null, 8);
        foreach (float side in new[] { -1f, 1f }) b.Box(0.27f, 0.015f, 0.07f, Blade, new Vector3(side * 0.16f, 0f, 0f), new Vector3(side * 0.25f, 0f, 0f));
        return _rotor = b.Done();
    }

    /// <summary>One drone as nodes ("Body", "Rotor0".."Rotor3").</summary>
    public static Node3D Create(DroneLook look)
    {
        var root = new Node3D { Name = "Drone" };
        root.AddChild(new MeshInstance3D { Name = "Body", Mesh = Body(look), MaterialOverride = Material() });
        for (int i = 0; i < RotorSpots.Length; i++)
            root.AddChild(new MeshInstance3D { Name = $"Rotor{i}", Mesh = Rotor(), MaterialOverride = Material(), Position = RotorSpots[i], Rotation = new Vector3(0f, i * 0.8f, 0f) });
        return root;
    }
}
