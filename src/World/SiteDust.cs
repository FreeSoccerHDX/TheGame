using Godot;

namespace ModularSandbox.World;

/// <summary>A small one-shot puff of wood dust and chips where a hammer hits a construction site (0.13).</summary>
public static class SiteDust
{
    static StandardMaterial3D _mat;
    static QuadMesh _mesh;

    /// <summary>Puffs at a render position under <paramref name="parent"/> (frees itself after a second).</summary>
    public static void Puff(Node parent, Vector3 at)
    {
        if (parent == null || !GodotObject.IsInstanceValid(parent) || !parent.IsInsideTree()) return;
        _mat ??= new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
            VertexColorUseAsAlbedo = true,
        };
        _mesh ??= new QuadMesh { Size = new Vector2(0.09f, 0.09f), Material = _mat };
        var p = new CpuParticles3D
        {
            Name = "SiteDust",
            Position = at,
            Amount = 10,
            Lifetime = 0.6,
            OneShot = true,
            Explosiveness = 0.95f,
            Mesh = _mesh,
            Direction = Vector3.Up,
            Spread = 70f,
            InitialVelocityMin = 0.6f,
            InitialVelocityMax = 1.6f,
            Gravity = new Vector3(0f, -4f, 0f),
            ScaleAmountMin = 0.6f,
            ScaleAmountMax = 1.4f,
            Color = new Color(0.78f, 0.66f, 0.48f, 0.85f),
            Emitting = true,
        };
        parent.AddChild(p);
        p.GetTree().CreateTimer(1.0).Timeout += () =>
        {
            if (GodotObject.IsInstanceValid(p)) p.QueueFree();
        };
    }
}
