using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// Day/night cycle and weather stage 1 (roadmap stage 29), purely optical: drives the sun/moon
/// light, sky, ambient light and fog from a <see cref="WorldClock"/>, shows rain particles around
/// the camera focus and plays a soft rain loop. Lighting is updated at <see cref="UpdateRate"/> Hz
/// (time and weather change slowly); nothing is allocated per update.
/// </summary>
public partial class DayNightCycle : Node
{
    public const float UpdateRate = 15f;

    /// <summary>Where the time comes from (the session's clock in game, a fixed clock in the menu).</summary>
    public Func<WorldClock> Source { get; set; }
    /// <summary>Camera focus in render coordinates (rain follows it); null = no rain.</summary>
    public Func<Vector3?> Focus { get; set; }
    /// <summary>Weather effects on (option "Wettereffekte"); off = always clear sky visuals.</summary>
    public bool WeatherEnabled { get; set; } = true;

    // Last applied values (debug window, tests).
    /// <summary>Direct light now: sun plus moon energy.</summary>
    public float SunEnergy => (_sun?.Visible == true ? _sun.Energy : 0f) + (_moon?.Visible == true ? _moon.Energy : 0f);
    public float NightFactor { get; private set; }
    /// <summary>0.16: 0..1 while the camera is in a cave: sun, moon and ambient light dim (torches light it).</summary>
    public float CaveDim { get; set; }
    public WeatherMix Mix { get; private set; }
    /// <summary>0.16 grounding: camera distance (m) of the strategy camera; the shadow range follows it. Null = fixed range.</summary>
    public Func<float> CameraDistance { get; set; }
    /// <summary>0.19: world position the camera looks at (regional weather); null = the temperate home climate.</summary>
    public Func<(double X, double Z)?> Place { get; set; }
    /// <summary>0.19: lightning flash 0..1 (set by a LightningEvent, fades by itself).</summary>
    public float Flash { get; set; }
    /// <summary>0.32: the main camera; the rain volume sits in front of it (Precipitation). Null = over the focus.</summary>
    public Func<Camera3D> Camera { get; set; }
    /// <summary>0.32 (tests): rain particles are emitting, and the centre of their volume.</summary>
    public bool Raining { get; private set; }
    public Vector3 RainCentre { get; private set; }
    /// <summary>0.32 (tests): the rain emitter (amount, ratio).</summary>
    public GpuParticles3D RainEmitter => _rain;

    DirectionalLight3D _sunNode; // carries the option "Schatten" (Main.ApplySettings)
    SteppedLight _sun, _moon;
    DirectionalLight3D _disc; // the sun in the sky: moves smoothly, lights nothing
    double _lastHour = double.NaN;
    float _range = -1f;
    /// <summary>0.42 (tests): the shadow range now and its last change as a share of the one before.</summary>
    public float ShadowRangeNow => _range;
    public float LastRangeStep { get; private set; }

    /// <summary>0.42: shadow range (m) for a camera distance: near shadows sharp, far views still shaded.</summary>
    public static float ShadowRange(float cameraDistance) => Mathf.Clamp(cameraDistance * 1.5f + 60f, 120f, 440f);
    /// <summary>Sun and moon (tests).</summary>
    public SteppedLight Sun => _sun;
    Godot.Environment _env;
    ProceduralSkyMaterial _sky;
    GpuParticles3D _rain;
    AudioStreamPlayer _rainSound;
    double _accum = double.MaxValue;

    static readonly StringName FogDepthBegin = "fog_depth_begin";
    static readonly StringName FogDepthEnd = "fog_depth_end";
    static readonly StringName LightLevel = "light_level";

    // Base look (the 0.7 daylight look of Main.BuildEnvironment).
    static readonly Color DayTop = new(0.24f, 0.44f, 0.72f);
    static readonly Color DayHorizon = new(0.68f, 0.78f, 0.86f);
    static readonly Color DayGround = new(0.2f, 0.27f, 0.3f);
    static readonly Color NightTop = new(0.02f, 0.035f, 0.085f);
    static readonly Color NightHorizon = new(0.075f, 0.1f, 0.17f);
    static readonly Color NightGround = new(0.03f, 0.04f, 0.06f);
    static readonly Color DuskHorizon = new(0.92f, 0.52f, 0.3f);
    static readonly Color SunDay = new(1f, 0.96f, 0.9f);
    static readonly Color SunLow = new(1f, 0.58f, 0.32f);
    static readonly Color Moon = new(0.6f, 0.7f, 1f);
    static readonly Color NightAmbient = new(0.36f, 0.45f, 0.68f);
    /// <summary>0.49: ambient light around sunset and sunrise, and how much stronger it is then.</summary>
    static readonly Color DuskAmbient = new(0.86f, 0.64f, 0.60f);
    const float DuskBoost = 0.55f;
    /// <summary>0.49: how dark the sun and moon shadows are (1 = clear sky).</summary>
    public float ShadowStrength { get; private set; } = 1f;
    /// <summary>0.38: ambient light and haze in caves.</summary>
    static readonly Color CaveAmbient = new(0.56f, 0.53f, 0.5f), CaveFog = new(0.1f, 0.09f, 0.08f);
    const float CaveAmbientEnergy = 0.42f;
    static readonly Color CloudGrey = new(0.55f, 0.58f, 0.62f);
    const float DayFogBegin = 1100f, DayFogEnd = 2350f;
    const float DayYaw = -38f; // sun yaw at 10:00 (0.7 look)

    public void Init(DirectionalLight3D sun, Godot.Environment env)
    {
        _sunNode = sun;
        _env = env;
        _sky = env?.Sky?.SkyMaterial as ProceduralSkyMaterial;
        if (_env != null)
        {
            _env.AmbientLightColor = NightAmbient;
            // 0.16 grounding: ambient occlusion darkens the ground where buildings, trees and units meet it
            // (radius in metres, tuned to 2..6 m buildings). Follows the option "Schatten" (Apply).
            _env.SsaoRadius = 1.6f;
            _env.SsaoIntensity = 2.2f;
            _env.SsaoPower = 1.6f;
            _env.SsaoDetail = 0.4f;
            _env.SsaoHorizon = 0.06f;
            _env.SsaoLightAffect = 0.15f;
        }
        if (sun == null) return;
        // The sky draws a disc for every light it sees: one node only for it, so the blending lights never show two suns.
        sun.SkyMode = DirectionalLight3D.SkyModeEnum.LightOnly;
        var second = new DirectionalLight3D { Name = "Sun2", SkyMode = DirectionalLight3D.SkyModeEnum.LightOnly, ShadowEnabled = sun.ShadowEnabled };
        _disc = new DirectionalLight3D { Name = "SunDisc", SkyMode = DirectionalLight3D.SkyModeEnum.SkyOnly, ShadowEnabled = false };
        TightShadows(sun);
        TightShadows(second);
        AddChild(second);
        AddChild(_disc);
        _sun = new SteppedLight(sun, second);
    }

    /// <summary>0.16 grounding: low biases so shadows start right at the wall (no "peter-panning" gap).</summary>
    static void TightShadows(DirectionalLight3D light)
    {
        light.ShadowBias = 0.04f;
        // 0.40: 0.9 left dark hatching on walls the light only grazes (it crept along with the camera).
        light.ShadowNormalBias = 2f;
        light.DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits;
        light.DirectionalShadowSplit1 = 0.08f;
        light.DirectionalShadowSplit2 = 0.22f;
        light.DirectionalShadowSplit3 = 0.5f;
        light.DirectionalShadowBlendSplits = true; // 0.42: no visible seam where one cascade hands over to the next
    }

    public override void _Ready()
    {
        // The moon: a second light that fades in at dusk while the sun fades out (no dark gap).
        // 0.16: it casts shadows too (with the sun's shadow option), so buildings stay anchored at night.
        _moon = new SteppedLight(MoonNode("Moon"), MoonNode("Moon2"));
        _rain = CreateRain();
        AddChild(_rain);
        _rainSound = new AudioStreamPlayer { Name = "RainSound", Bus = "Ambience", VolumeDb = -80f };
        const string path = "res://assets/audio/sfx/rain_loop.wav";
        if (ResourceLoader.Exists(path) && GD.Load<AudioStream>(path) is AudioStreamWav wav)
        {
            wav.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
            wav.LoopBegin = 0;
            wav.LoopEnd = (int)(wav.GetLength() * wav.MixRate);
            _rainSound.Stream = wav;
        }
        AddChild(_rainSound);
    }

    DirectionalLight3D MoonNode(string name)
    {
        var light = new DirectionalLight3D
        {
            Name = name, LightColor = Moon, LightEnergy = 0f, ShadowEnabled = false, SkyMode = DirectionalLight3D.SkyModeEnum.LightOnly, Visible = false,
        };
        TightShadows(light);
        AddChild(light);
        return light;
    }

    /// <summary>0.33: a rain loop still playing at quit kept its stream and playback alive past engine shutdown
    /// ("ObjectDB instances leaked", "rain_loop.wav still in use").</summary>
    public override void _ExitTree()
    {
        if (_rainSound == null) return;
        _rainSound.Stop();
        _rainSound.Stream = null;
    }

    /// <summary>Applies the current time and weather right now (after a jump in time; tests).</summary>
    public void Refresh()
    {
        _accum = double.MaxValue;
        _lastHour = double.NaN;
        Apply(1.0);
    }

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("daynight"); // 0.15 profiler
        _accum += delta;
        if (Raining) PlaceRain(); // 0.32: every frame, the volume stays in front of the camera
        // 0.42: the shadow range every frame – at the update rate it jumped a few times a second while zooming (flicker)
        if (_sunNode != null && _sun != null && _env != null) ApplyShadows();
        if (_accum < 1.0 / UpdateRate) return;
        double dt = Math.Min(_accum, 1.0);
        _accum = 0;
        Apply(dt);
    }

    void Apply(double dt)
    {
        var clock = Source?.Invoke();
        if (clock == null || _sun == null || _env == null) return;
        double hour = clock.SolarHour; // 0.19: short winter days, long summer days
        float e = (float)WorldClock.SunElevation(hour);
        var at = Place?.Invoke();
        var mix = !WeatherEnabled ? WeatherMix.Of(WeatherKind.Clear)
            : at.HasValue ? clock.WeatherAt(at.Value.X, at.Value.Z).Mix // 0.19: regional weather where the camera looks
            : clock.Weather.Mix;
        Mix = mix;
        float clouds = mix.Clouds, fog = mix.Fog;
        float overcast = Mathf.Max(clouds, fog * 0.85f); // dims and softens direct light

        float dayF = Smooth(-0.16f, 0.2f, e);   // 0 night .. 1 day (sky, ambient)
        float duskF = 1f - Smooth(0.02f, 0.3f, Mathf.Abs(e - 0.03f));
        // 0.49: warm light left in the sky around sunset and sunrise: without it the time between sun and moon was darker
        // than midnight.
        float afterglow = Smooth(-0.85f, -0.05f, e) * (1f - Smooth(0.12f, 0.5f, e));
        NightFactor = 1f - dayF;
        NightGlass.SetNight(1f - Smooth(-0.04f, 0.14f, e - 0.1f * overcast)); // 0.49: windows and lanterns; earlier under dark clouds

        // ---- sun and moon (the sun stays a grazing light just after sunset, the moon fades in meanwhile)
        float yaw = DayYaw + (float)((hour - 10.0) * 15.0);
        float sunPitch = -Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(e, 0.03f, 1f)));
        double passed = Math.Abs(hour - _lastHour);
        bool jumped = !(Math.Min(passed, 24.0 - passed) < 0.25); // a new time (tests, admin, joining), not its normal run
        _lastHour = hour;
        var sunColor = SunLow.Lerp(SunDay, Smooth(0.02f, 0.4f, e));
        float sunEnergy = 1.05f * Smooth(-0.1f, 0.15f, e) * (1f - 0.8f * overcast) * (1f - 0.88f * Mathf.Clamp(CaveDim, 0f, 1f));
        _sun.Update(sunPitch, yaw, sunColor, sunEnergy, (float)dt, jumped);
        _disc.RotationDegrees = new Vector3(sunPitch, yaw, 0f);
        (_disc.LightColor, _disc.LightEnergy, _disc.Visible) = (sunColor, sunEnergy, sunEnergy > 0.002f);
        if (_moon != null)
        {
            float moonPitch = -Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(-e, 0.45f, 1f)));
            float moonEnergy = 0.4f * Smooth(-0.14f, 0.12f, -e) * (1f - 0.6f * overcast) * (1f - Mathf.Clamp(CaveDim, 0f, 1f));
            _moon.Update(moonPitch, yaw + 180f, Moon, moonEnergy, (float)dt, jumped);
        }
        // (the shadow range follows the camera every frame in _Process)
        // 0.49: under clouds the shadows fade: no crisp sun shadows in a thunderstorm.
        ShadowStrength = 1f - 0.8f * overcast;
        Soften(_sun, ShadowStrength);
        Soften(_moon, ShadowStrength);

        // ---- sky, ambient and fog colours
        var top = NightTop.Lerp(DayTop, dayF);
        var horizon = NightHorizon.Lerp(DayHorizon, dayF).Lerp(DuskHorizon, duskF * 0.55f);
        var ground = NightGround.Lerp(DayGround, dayF);
        float grey = Mathf.Clamp(clouds * 0.75f + fog * 0.25f, 0f, 1f);
        float dim = 1f - 0.32f * clouds * dayF;
        top = Desaturate(top, grey) * dim;
        horizon = Desaturate(horizon, grey) * dim;
        if (_sky != null)
        {
            _sky.SkyTopColor = top;
            _sky.SkyHorizonColor = horizon;
            _sky.GroundHorizonColor = horizon;
            _sky.GroundBottomColor = ground;
            // Cloud cover hides the sun disc.
            _sky.SunAngleMax = 25f * (1f - 0.9f * clouds);
        }
        // 0.38: in a cave the ambient light is a dim warm grey of its own (no blue sky light through the rock), the same by
        // day and night; the torches and the hero's lantern (CaveViewShell.cs) do the rest.
        float cave = Mathf.Clamp(CaveDim, 0f, 1f);
        _env.AmbientLightSkyContribution = Mathf.Lerp(Mathf.Lerp(0.3f, 1f, dayF) * (1f - 0.55f * afterglow), 0f, cave);
        _env.AmbientLightColor = NightAmbient.Lerp(DuskAmbient, afterglow).Lerp(CaveAmbient, cave);
        _env.AmbientLightEnergy = Mathf.Lerp(Mathf.Lerp(0.64f, 1f, dayF) * (1f + 0.45f * overcast * dayF + DuskBoost * afterglow), CaveAmbientEnergy, cave)
            * (1f + 4f * Flash); // 0.19: lightning
        Flash = Mathf.Max(0f, Flash - (float)dt * 4f);
        _env.FogLightColor = horizon.Lerp(CloudGrey * Mathf.Lerp(0.18f, 1f, dayF), fog * 0.6f).Lerp(CaveFog, cave); // 0.38: dark haze in caves
        // 0.32: at far zoom rain and snowfall also thicken the haze a little, so the land beyond the drawn
        // rain volume looks wet and grey too (the streaks only fall in front of the camera).
        float far = CameraDistance == null ? 0f : Smooth(60f, 220f, CameraDistance());
        float haze = Mathf.Clamp(mix.Rain + 0.6f * mix.Snow, 0f, 1f) * far;
        float f = Mathf.Clamp(fog + 0.22f * haze, 0f, 1f);
        _env.Set(FogDepthBegin, Mathf.Lerp(DayFogBegin, 6f, f));
        _env.Set(FogDepthEnd, Mathf.Lerp(DayFogEnd, 110f, Mathf.Sqrt(f)));
        TerrainMaterials.Water.SetShaderParameter(LightLevel, Mathf.Lerp(0.25f, 1f, dayF));
        Precipitation.SetLight(Mathf.Lerp(0.22f, 1f, dayF) * (1f - 0.25f * overcast * dayF)); // 0.32: rain and snow follow the daylight

        // ---- rain in front of the camera (0.32; before: over the camera focus), and its sound.
        // No rain in a cave (the hero is underground: CaveDim).
        float rain = mix.Rain;
        bool sheltered = CaveDim > 0.5f;
        bool raining = rain > 0.02f && Focus?.Invoke() != null && !sheltered;
        Raining = raining;
        if (_rain != null)
        {
            if (raining)
            {
                PlaceRain();
                _rain.AmountRatio = Mathf.Clamp(rain, 0.05f, 1f);
                // 0.31: the wind of a coming storm drives the rain slanted (0.32: the streaks follow it).
                if (_rain.ProcessMaterial is ParticleProcessMaterial pm)
                {
                    var dir = new Vector3(0.08f + 0.4f * mix.Storm, -1f, 0.04f + 0.18f * mix.Storm);
                    if (pm.Direction.DistanceSquaredTo(dir) > 1e-4f) pm.Direction = dir;
                }
            }
            if (_rain.Emitting != raining) _rain.Emitting = raining;
        }
        if (_rainSound?.Stream != null)
        {
            // 0.32: underground the rain is only heard faintly.
            float heard = rain > 0.02f ? rain * 0.7f * (sheltered ? 0.15f : 1f) : 0f;
            float target = heard > 0.0001f ? Mathf.LinearToDb(Mathf.Clamp(heard, 0.0001f, 1f)) : -80f;
            float k = 1f - Mathf.Exp(-(float)dt * 1.5f);
            _rainSound.VolumeDb = Mathf.Lerp(_rainSound.VolumeDb, target, k);
            bool play = _rainSound.VolumeDb > -60f || heard > 0.0001f;
            if (play != _rainSound.Playing)
            {
                if (play) _rainSound.Play();
                else _rainSound.Stop();
            }
        }
    }

    /// <summary>
    /// 0.16 grounding: moon shadows and SSAO follow the sun's shadow option ("Schatten" off = the cheap
    /// look); the shadow range follows the camera distance so near shadows stay sharp.
    /// </summary>
    void ApplyShadows()
    {
        bool shadows = _sunNode.ShadowEnabled;
        // 0.42 (playtest: "the shadows flicker for a moment when zooming in or out"): the range used to jump in steps of a
        // fifth – every jump rescaled the cascades at once and the shadows popped. Now it follows the (smoothed) camera
        // distance gliding while the camera zooms; at rest it stands still (changes under 1 % are ignored), so the texel
        // grid does not crawl.
        float distance = CameraDistance?.Invoke() ?? 85f;
        float range = CameraDistance == null ? 320f : ShadowRange(distance);
        if (_range > 0f && Mathf.Abs(range - _range) < _range * 0.01f) range = _range;
        if (_range > 0f) LastRangeStep = Mathf.Abs(range - _range) / _range;
        _range = range;
        Follow(_sun, shadows, range);
        Follow(_moon, shadows, range);
        if (_env.SsaoEnabled != shadows) _env.SsaoEnabled = shadows;
    }

    static void Soften(SteppedLight light, float opacity)
    {
        if (light == null) return;
        var (a, b) = light.Lights;
        if (Mathf.Abs(a.ShadowOpacity - opacity) > 0.004f || Mathf.Abs(b.ShadowOpacity - opacity) > 0.004f) (a.ShadowOpacity, b.ShadowOpacity) = (opacity, opacity);
    }

    static void Follow(SteppedLight light, bool shadows, float range)
    {
        if (light == null) return;
        var (a, b) = light.Lights;
        Follow(a, shadows, range);
        Follow(b, shadows, range);
    }

    static void Follow(DirectionalLight3D light, bool shadows, float range)
    {
        if (light.ShadowEnabled != shadows) light.ShadowEnabled = shadows;
        if (light.DirectionalShadowMaxDistance != range) light.DirectionalShadowMaxDistance = range;
    }

    static GpuParticles3D CreateRain() => Precipitation.CreateRain(); // 0.32: camera-relative streaks

    /// <summary>0.32: moves the rain volume in front of the camera.</summary>
    void PlaceRain()
    {
        var focus = Focus?.Invoke();
        if (_rain == null || focus == null) return;
        RainCentre = Precipitation.Place(_rain, Camera?.Invoke(), focus.Value, CameraDistance?.Invoke() ?? 30f);
    }

    static float Smooth(float a, float b, float x)
    {
        float t = Mathf.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    static Color Desaturate(Color c, float amount)
    {
        float l = c.R * 0.3f + c.G * 0.55f + c.B * 0.15f;
        return c.Lerp(new Color(l, l, l), amount);
    }
}
