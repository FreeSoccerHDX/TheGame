using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// Models of the conveyor belt and the inserter (roadmap stage 25), same conventions as
/// BuildingModels: origin at the cell centre on the ground, front (moving direction) towards −Z.
/// The belt surface scrolls in a shader at ConveyorRules.Speed; the inserter has an "Arm" pivot
/// that ConveyorView swings from back (+Z) to front (−Z).
/// </summary>
public static class ConveyorModels
{
    /// <summary>Height of the belt surface (items lie on it).</summary>
    public const float BeltTop = 0.2f;
    /// <summary>Height of the inserter's hand.</summary>
    public const float HandY = 0.62f;
    public const float ArmLength = 0.45f;

    static StandardMaterial3D _frame, _metal, _base;
    static ShaderMaterial _beltMat;

    const string BeltShader = @"
shader_type spatial;
uniform float speed = 2.0;
void fragment() {
    // Chevrons pointing to −Z (UV.y grows towards +Z on a PlaneMesh), 4 per cell, scrolling forward.
    float v = UV.y - abs(UV.x - 0.5) * 0.5 + TIME * speed;
    float s = step(0.5, fract(v * 4.0));
    ALBEDO = mix(vec3(0.10, 0.10, 0.11), vec3(0.22, 0.22, 0.24), s);
    ROUGHNESS = 0.8;
}";

    static StandardMaterial3D Mat(ref StandardMaterial3D slot, Color c, float metal = 0f) =>
        slot ??= new StandardMaterial3D { AlbedoColor = c, Roughness = metal > 0 ? 0.5f : 0.9f, Metallic = metal };

    static void Box(Node3D parent, Vector3 size, Material mat, Vector3 pos) =>
        parent.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat, Position = pos });

    /// <summary>The model for a conveyor building id, or null when it is none.</summary>
    public static Node3D Create(string id) => id switch
    {
        ConveyorRules.Belt or "conveyor" => Belt(),
        ConveyorRules.Inserter or "inserter" => Inserter(),
        ConveyorRules.Sorter or "sorter" => Sorter(),
        _ => null,
    };

    static Node3D Belt()
    {
        var root = new Node3D();
        var frame = Mat(ref _frame, new Color(0.55f, 0.37f, 0.21f));
        var metal = Mat(ref _metal, new Color(0.45f, 0.45f, 0.48f), 0.6f);
        // Side rails and legs.
        foreach (float x in new[] { -0.44f, 0.44f })
        {
            Box(root, new Vector3(0.08f, 0.1f, 1f), frame, new Vector3(x, BeltTop - 0.02f, 0));
            foreach (float z in new[] { -0.38f, 0.38f }) Box(root, new Vector3(0.06f, BeltTop - 0.05f, 0.06f), frame, new Vector3(x, (BeltTop - 0.05f) / 2, z));
        }
        // Rollers at both ends.
        foreach (float z in new[] { -0.46f, 0.46f })
            root.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.05f, Height = 0.82f, RadialSegments = 8 },
                MaterialOverride = metal,
                Position = new Vector3(0, BeltTop - 0.06f, z),
                RotationDegrees = new Vector3(0, 0, 90),
            });
        _beltMat ??= new ShaderMaterial { Shader = new Shader { Code = BeltShader } };
        _beltMat.SetShaderParameter("speed", ConveyorRules.Speed / 4f);
        root.AddChild(new MeshInstance3D
        {
            Name = "Surface",
            Mesh = new PlaneMesh { Size = new Vector2(0.8f, 1f) },
            MaterialOverride = _beltMat,
            Position = new Vector3(0, BeltTop, 0),
        });
        return root;
    }

    static Node3D Sorter()
    {
        var root = Belt();
        var basis = Mat(ref _base, new Color(0.85f, 0.62f, 0.15f));
        // Gate posts and a bar marking the left exit (−X at rotation 0).
        Box(root, new Vector3(0.06f, 0.45f, 0.06f), basis, new Vector3(-0.44f, 0.42f, -0.3f));
        Box(root, new Vector3(0.06f, 0.45f, 0.06f), basis, new Vector3(0.44f, 0.42f, -0.3f));
        Box(root, new Vector3(0.94f, 0.06f, 0.06f), basis, new Vector3(0f, 0.66f, -0.3f));
        Box(root, new Vector3(0.3f, 0.04f, 0.3f), basis, new Vector3(-0.48f, BeltTop - 0.04f, -0.2f));
        return root;
    }

    static Node3D Inserter()
    {
        var root = new Node3D();
        var metal = Mat(ref _metal, new Color(0.45f, 0.45f, 0.48f), 0.6f);
        var basis = Mat(ref _base, new Color(0.85f, 0.62f, 0.15f));
        root.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.22f, BottomRadius = 0.28f, Height = 0.18f, RadialSegments = 10 },
            MaterialOverride = basis,
            Position = new Vector3(0, 0.09f, 0),
        });
        Box(root, new Vector3(0.1f, HandY - 0.1f, 0.1f), metal, new Vector3(0, 0.1f + (HandY - 0.1f) / 2, 0));
        var arm = new Node3D { Name = "Arm", Position = new Vector3(0, HandY, 0) };
        Box(arm, new Vector3(0.07f, 0.07f, ArmLength), basis, new Vector3(0, 0, -ArmLength / 2));
        Box(arm, new Vector3(0.16f, 0.1f, 0.05f), metal, new Vector3(0, -0.04f, -ArmLength));
        root.AddChild(arm);
        return root;
    }
}
