using Godot;

namespace Gnomeworks.World;

// 0.49 (exploring 9): a short spray where a blow lands in first person: sparks from stone and bone, dark drops from flesh.
// The first person sees the enemy from so close that the red flash alone covered everything.
public partial class HarvestEffects
{
    static StandardMaterial3D _sparkMat;
    static BoxMesh _sparkMesh;

    /// <summary>Sprays shown so far (tests).</summary>
    public int Sparks { get; private set; }

    /// <summary>A spray of small bright pieces at a scene position, flying back along <paramref name="towards"/>.</summary>
    public void HitSparks(Vector3 at, Vector3 towards, Color color)
    {
        Sparks++;
        SyncOrigin();
        _sparkMat ??= new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true };
        _sparkMesh ??= new BoxMesh { Size = new Vector3(0.007f, 0.007f, 0.022f), Material = _sparkMat };
        AddBurst(new CpuParticles3D
        {
            Name = "HitSparks", Mesh = _sparkMesh, Amount = 18, OneShot = true, Explosiveness = 1f, Lifetime = 0.32f, LocalCoords = true,
            Direction = (towards * 0.4f + new Vector3(0f, 0.7f, 0f)).Normalized(), Spread = 75f, InitialVelocityMin = 0.8f, InitialVelocityMax = 2.2f,
            Gravity = new Vector3(0f, -9f, 0f), ScaleAmountMin = 0.6f, ScaleAmountMax = 1.3f, Color = color,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Sphere, EmissionSphereRadius = 0.05f, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        }, at.X + _view.OriginX, at.Y, at.Z + _view.OriginZ, 0.6f);
    }
}
