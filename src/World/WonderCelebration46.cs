using Godot;
using Gnomeworks.Core;

namespace Gnomeworks.World;

/// <summary>
/// 0.46 the celebration of a finished wonder, seen by everybody near it: a beam of light over the core, fireworks around
/// the rings, the clockwork turns fast, and a few chimes of the sounds the game has. A child of the building node
/// (origin at its foot); ends and removes itself after <see cref="Seconds"/>. View only, takes no input.
/// </summary>
public partial class WonderCelebration : Node3D
{
    public const double Seconds = 16;
    const double BurstEvery = 0.65, LastBurst = 12.5;

    static readonly Color[] Colors = { new(1f, 0.80f, 0.35f), new(0.45f, 0.95f, 1f), new(1f, 0.50f, 0.35f), new(0.70f, 1f, 0.55f), new(0.90f, 0.65f, 1f) };
    static readonly (double At, string Sfx)[] Chimes =
        { (0, Sfx.PortalArrive), (0.5, Sfx.BuildDone), (1.1, Sfx.CraftDone), (1.5, Sfx.CraftDone), (1.9, Sfx.CraftDone), (3.2, Sfx.BuildDone), (6.0, Sfx.PortalArrive), (6.6, Sfx.CraftDone), (7.0, Sfx.CraftDone) };

    double _time, _nextBurst;
    int _bursts, _chime;
    OmniLight3D _light;
    MeshInstance3D _beam;
    StandardMaterial3D _beamMat;

    /// <summary>Fireworks shown so far (tests).</summary>
    public int Bursts => _bursts;

    /// <summary>Starts it on a building node (a running one goes on).</summary>
    public static WonderCelebration Start(Node3D buildingNode)
    {
        if (buildingNode == null) return null;
        if (buildingNode.GetNodeOrNull<WonderCelebration>("Celebration") is { } old) return old;
        var c = new WonderCelebration { Name = "Celebration" };
        buildingNode.AddChild(c);
        return c;
    }

    public override void _Ready()
    {
        _light = new OmniLight3D { Position = new Vector3(0, WonderModels.CoreHeight + 4, 0), OmniRange = 45, LightEnergy = 0, ShadowEnabled = false };
        AddChild(_light);
        _beamMat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add, CullMode = BaseMaterial3D.CullModeEnum.Disabled, AlbedoColor = new Color(0.4f, 0.85f, 1f, 0),
        };
        _beam = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 1.3f, BottomRadius = 0.5f, Height = 46, RadialSegments = 20, Rings = 1, CapTop = false, CapBottom = false },
            MaterialOverride = _beamMat, Position = new Vector3(0, WonderModels.CoreHeight + 23, 0), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_beam);
        SetBoost(6f);
    }

    public override void _ExitTree() => SetBoost(1f);

    void SetBoost(float boost)
    {
        if (GetParent()?.GetNodeOrNull<WonderMotion>("Model/Motion") is { } m) m.Boost = boost;
    }

    public override void _Process(double delta)
    {
        _time += delta;
        if (_time >= Seconds)
        {
            QueueFree();
            return;
        }
        while (_chime < Chimes.Length && _time >= Chimes[_chime].At) AudioManager.PlayAt(Chimes[_chime++].Sfx, GlobalPosition + Vector3.Up * 4, 2f);
        float fade = Mathf.Clamp(Mathf.Min((float)_time / 1.5f, (float)(Seconds - _time) / 3f), 0, 1);
        _light.LightEnergy = fade * (3.2f + 1.2f * Mathf.Sin((float)_time * 5f));
        _light.LightColor = Colors[0].Lerp(Colors[1], 0.5f + 0.5f * Mathf.Sin((float)_time * 1.7f));
        _beamMat.AlbedoColor = new Color(0.4f, 0.85f, 1f, fade * (0.20f + 0.05f * Mathf.Sin((float)_time * 7f)));
        if (_time >= _nextBurst && _time < LastBurst)
        {
            Burst(_bursts++);
            _nextBurst += BurstEvery;
        }
    }

    /// <summary>One firework: a ball of sparks at a place and in a colour that follow from its number.</summary>
    void Burst(int i)
    {
        float a = i * 2.4f, r = 3.5f + i % 3 * 1.6f;
        var mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = Colors[i % Colors.Length], VertexColorUseAsAlbedo = true,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, BlendMode = BaseMaterial3D.BlendModeEnum.Add, BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
        };
        var ramp = new Gradient();
        ramp.SetColor(0, Godot.Colors.White);
        ramp.SetColor(1, new Color(1, 1, 1, 0));
        var p = new CpuParticles3D
        {
            Mesh = new QuadMesh { Size = new Vector2(0.20f, 0.20f), Material = mat },
            Position = new Vector3(Mathf.Cos(a) * r, WonderModels.CoreHeight + 3.5f + i % 4 * 1.2f, Mathf.Sin(a) * r),
            Amount = 70, OneShot = true, Explosiveness = 1, Lifetime = 1.7, Direction = Vector3.Up, Spread = 180, Gravity = new Vector3(0, -3.5f, 0),
            InitialVelocityMin = 4.5f, InitialVelocityMax = 6f, DampingMin = 1.5f, DampingMax = 2.5f, ScaleAmountMin = 0.6f, ScaleAmountMax = 1.2f,
            ColorRamp = ramp, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Emitting = true,
        };
        p.Finished += p.QueueFree;
        AddChild(p);
    }
}
