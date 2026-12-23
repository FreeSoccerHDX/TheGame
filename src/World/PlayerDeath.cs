using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.World;

/// <summary>
/// 0.14: the own hero is defeated (HeroDownEvent from the authority). He falls (DeathPose) with the player death
/// sound, the input is blocked, the screen dims into a dark vignette with "Du wurdest besiegt". When the authority
/// stands him up at the town centre (HeroRespawnEvent, GameAuthority.HeroDownSeconds later) the screen is black for
/// a moment, the figure stands there and the picture fades in again.
/// </summary>
public partial class PlayerCharacter
{
    const float DimMax = 0.82f, DimSeconds = 1.6f, FadeInSeconds = 0.9f;

    bool _downed;
    float _downT, _fadeInT = -1f;
    CanvasLayer _deathLayer;
    ColorRect _deathDim;
    Label _deathText, _deathHint;

    /// <summary>Lies defeated: no input until he stands again.</summary>
    public bool Downed => _downed;
    /// <summary>Defeats seen (tests).</summary>
    public int DownsSeen { get; private set; }
    /// <summary>Darkness of the death screen 0..1 (tests).</summary>
    public float DeathDim { get; private set; }
    /// <summary>"Du wurdest besiegt" visible (tests).</summary>
    public string DeathHint => _deathHint?.Text ?? "";
    public bool DeathTextShown => _deathText != null && _deathText.Visible && _deathText.Modulate.A > 0.5f;

    void OnHeroDown(HeroDownEvent d)
    {
        if (_downed) return;
        _downed = true;
        _downT = 0f;
        _fadeInT = -1f;
        DownsSeen++;
        StopAttack();
        StopGathering();
        StopPickup();
        StopDrinking();
        StopUsing();
        EndBuildWork();
        if (HasTarget) ClearTarget();
        EndRoll49(); // 0.49
        AudioManager.Play(Sfx.PlayerDeath);
        GD.Print($"[death] own hero down at ({d.X:0.0}, {d.Z:0.0}) sound {Sfx.PlayerDeath}");
        EnsureDeathScreen();
        _deathText.Text = "Du wurdest besiegt";
        // 0.49: who it was, and lost goods only when he lost some.
        _deathHint.Text = (string.IsNullOrEmpty(d.By) ? "" : $"Besiegt von: {d.By}\n")
                          + (d.Lost ? "Deine Sachen liegen am Kampfort und sind auf der Karte markiert." : "Du hast nichts verloren.")
                          + "\nGleich stehst du am Dorfzentrum wieder auf.";
    }

    /// <summary>Stood up at the town centre (OnRespawn): pose back, black, fade in.</summary>
    void EndDown()
    {
        bool was = _downed;
        _downed = false;
        if (_model != null)
        {
            _model.Rotation = Vector3.Zero;
            _model.Position = Vector3.Zero;
        }
        if (was || DeathDim > 0f)
        {
            _fadeInT = 0f;
            SetDim(1f, 0f);
        }
    }

    void UpdateDeath(float dt)
    {
        if (_downed)
        {
            _downT += dt;
            var (tilt, lift, _) = DeathPose.At(_downT, sink: false);
            if (_model != null)
            {
                _model.Rotation = new Vector3(tilt, 0f, 0f);
                _model.Position = new Vector3(0f, lift, 0f);
            }
            SetDim(DimMax * Mathf.Clamp(_downT / DimSeconds, 0f, 1f), Mathf.Clamp((_downT - 0.5f) / 0.6f, 0f, 1f));
            return;
        }
        if (_fadeInT >= 0f)
        {
            _fadeInT += dt;
            float k = Mathf.Clamp(_fadeInT / FadeInSeconds, 0f, 1f);
            SetDim(1f - k, 0f);
            if (k >= 1f) _fadeInT = -1f;
        }
    }

    void SetDim(float dim, float text)
    {
        DeathDim = dim;
        if (_deathLayer == null)
        {
            if (dim <= 0f) return;
            EnsureDeathScreen();
        }
        _deathLayer.Visible = dim > 0.001f || text > 0.001f;
        (_deathDim.Material as ShaderMaterial)?.SetShaderParameter("dim", dim);
        _deathText.Visible = _deathHint.Visible = text > 0.001f;
        _deathText.Modulate = new Color(1f, 1f, 1f, text);
        _deathHint.Modulate = new Color(1f, 1f, 1f, text * 0.85f);
    }

    void EnsureDeathScreen()
    {
        if (_deathLayer != null) return;
        _deathLayer = new CanvasLayer { Name = "DeathScreen", Layer = 40, Visible = false };
        AddChild(_deathLayer);
        var shader = new Shader
        {
            Code = """
                shader_type canvas_item;
                uniform float dim = 0.0;
                void fragment() {
                    float edge = smoothstep(0.25, 0.85, distance(UV, vec2(0.5)));
                    float a = clamp(dim * (0.55 + 0.45 * edge) + edge * 0.35 * dim, 0.0, 1.0);
                    COLOR = vec4(0.06 * (1.0 - dim), 0.0, 0.0, a);
                }
                """,
        };
        _deathDim = new ColorRect { Name = "Dim", MouseFilter = Control.MouseFilterEnum.Ignore, Material = new ShaderMaterial { Shader = shader } };
        _deathDim.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _deathLayer.AddChild(_deathDim);
        float scale = Mathf.Max(1f, UI.UiScale.Factor);
        _deathText = new Label
        {
            Name = "Text",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _deathText.AddThemeFontSizeOverride("font_size", (int)(46 * scale));
        _deathText.AddThemeColorOverride("font_color", new Color(0.92f, 0.32f, 0.26f));
        _deathText.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f));
        _deathText.AddThemeConstantOverride("outline_size", (int)(8 * scale));
        _deathText.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _deathText.AnchorBottom = 0.6f; // 0.49: above the fallen hero, not across him
        _deathText.OffsetTop = -40 * scale;
        _deathLayer.AddChild(_deathText);
        _deathHint = new Label
        {
            Name = "Hint",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _deathHint.AddThemeFontSizeOverride("font_size", (int)(18 * scale));
        _deathHint.AddThemeColorOverride("font_color", new Color(0.9f, 0.86f, 0.8f));
        _deathHint.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _deathHint.AnchorBottom = 0.6f;
        _deathHint.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f));
        _deathHint.AddThemeConstantOverride("outline_size", (int)(5 * scale));
        _deathHint.OffsetTop = 100 * scale;
        _deathLayer.AddChild(_deathHint);
        SetDim(0f, 0f);
    }
}
