using Godot;
using Gnomeworks.Core;

namespace Gnomeworks.World;

/// <summary>
/// 0.49: a hit on the own hero reddens the edge of the screen for a moment, strongest on the side the blow came from
/// (all around when nobody is known). "Weniger Effekte" keeps it, but faint and without a jump in brightness.
/// </summary>
public partial class HeroHitFx : CanvasLayer
{
    const float Seconds = 0.65f;
    readonly ColorRect _rect;
    readonly ShaderMaterial _mat;
    float _k;

    /// <summary>Strength now (0 = off), the side (screen right/down, zero = all around) and hits shown (tests).</summary>
    public float Strength { get; private set; }
    public Vector2 Side { get; private set; }
    public int Shown { get; private set; }

    public HeroHitFx()
    {
        Layer = 30; // over the world and the HUD, below the death screen
        Visible = false;
        _mat = new ShaderMaterial
        {
            Shader = new Shader
            {
                Code = """
                    shader_type canvas_item;
                    uniform float strength = 0.0;
                    uniform vec2 side = vec2(0.0);
                    void fragment() {
                        vec2 p = UV * 2.0 - 1.0;
                        float edge = smoothstep(0.62, 1.25, length(p * vec2(0.92, 1.0)));
                        float toward = length(side) < 0.1 ? 0.75 : 0.22 + 0.95 * smoothstep(0.15, 0.95, dot(normalize(p + 1e-4), side));
                        COLOR = vec4(0.82, 0.05, 0.03, clamp(edge * toward * strength, 0.0, 0.8));
                    }
                    """,
            },
        };
        _rect = new ColorRect { Name = "Edge", MouseFilter = Control.MouseFilterEnum.Ignore, Material = _mat };
        _rect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_rect);
    }

    public void Hit(Vector2 side, float power)
    {
        Shown++;
        Side = side;
        _k = Mathf.Max(_k, power);
        _mat.SetShaderParameter("side", side);
        Show(_k);
    }

    public override void _Process(double delta)
    {
        if (_k <= 0f) return;
        _k = Mathf.Max(0f, _k - (float)delta / Seconds);
        Show(_k);
    }

    void Show(float k)
    {
        Strength = k * (GameSettings.Current.ReducedEffects ? 0.3f : 1f);
        Visible = Strength > 0.002f;
        _mat.SetShaderParameter("strength", Strength);
    }
}
