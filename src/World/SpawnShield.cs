using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// 0.36 spawn protection on a hero who stood up again (RespawnRules.ProtectSeconds; the authority ignores hits on him
/// for that time): a pale golden, softly pulsing bubble around the figure and "Geschützt 4 s" above it, fading out at the
/// end. The own hero gets it on HeroRespawnEvent, other heroes on HeroDownEvent(not Down) - no extra network event.
/// </summary>
public partial class SpawnShield : Node3D
{
    const string NodeName = "SpawnShield";
    MeshInstance3D _bubble;
    Label3D _label;
    StandardMaterial3D _mat;
    float _left;

    /// <summary>Seconds of protection still shown (tests).</summary>
    public float Left => _left;

    /// <summary>Puts a fresh shield on the figure (replaces an old one).</summary>
    public static SpawnShield Attach(Node3D figure, float seconds = (float)RespawnRules.ProtectSeconds)
    {
        if (figure == null || !GodotObject.IsInstanceValid(figure)) return null;
        if (figure.GetNodeOrNull<SpawnShield>(NodeName) is { } old)
        {
            figure.RemoveChild(old);
            old.QueueFree();
        }
        var s = new SpawnShield { Name = NodeName, _left = seconds };
        figure.AddChild(s);
        return s;
    }

    /// <summary>The shield on a figure, or null (tests).</summary>
    public static SpawnShield Of(Node3D figure) => figure?.GetNodeOrNull<SpawnShield>(NodeName);

    public override void _Ready()
    {
        _mat = new StandardMaterial3D
        {
            AlbedoColor = new Color(1f, 0.86f, 0.45f, 0.22f),
            EmissionEnabled = true,
            Emission = new Color(1f, 0.8f, 0.35f),
            EmissionEnergyMultiplier = 0.6f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            NoDepthTest = false,
        };
        _bubble = new MeshInstance3D
        {
            Name = "Bubble",
            Mesh = new SphereMesh { Radius = 0.75f, Height = 2.0f, RadialSegments = 24, Rings = 12 },
            MaterialOverride = _mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = new Vector3(0f, 0.95f, 0f),
        };
        AddChild(_bubble);
        _label = new Label3D
        {
            Name = "Label",
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            NoDepthTest = true,
            Shaded = false,
            FontSize = 36,
            OutlineSize = 10,
            PixelSize = 0.008f,
            Modulate = new Color(1f, 0.9f, 0.55f),
            OutlineModulate = new Color(0.1f, 0.07f, 0.02f, 0.9f),
            Position = new Vector3(0f, 2.35f, 0f),
            RenderPriority = 11,
            OutlineRenderPriority = 10,
        };
        AddChild(_label);
        Update(0f);
    }

    public override void _Process(double delta)
    {
        _left -= (float)delta;
        if (_left <= 0f)
        {
            QueueFree();
            return;
        }
        Update((float)delta);
    }

    float _t;

    void Update(float dt)
    {
        _t += dt;
        float fade = Mathf.Clamp(_left / 0.8f, 0f, 1f);
        float pulse = 0.5f + 0.5f * Mathf.Sin(_t * 5f);
        if (_mat != null) _mat.AlbedoColor = new Color(1f, 0.86f, 0.45f, (0.14f + 0.12f * pulse) * fade);
        if (_bubble != null) _bubble.Scale = Vector3.One * (1f + 0.04f * pulse);
        if (_label != null)
        {
            _label.Text = $"Geschützt {Mathf.CeilToInt(_left)} s";
            _label.Modulate = new Color(1f, 0.9f, 0.55f, fade);
        }
    }
}
