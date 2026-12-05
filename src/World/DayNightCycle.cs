using System;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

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
    public float SunEnergy => (_sun?.Visible == true ? _sun.LightEnergy : 0f) + (_moon?.Visible == true ? _moon.LightEnergy : 0f);
    public float NightFactor { get; private set; }
    /// <summary>0.16: 0..1 while the camera is in a cave: sun, moon and ambient light dim (torches light it).</summary>
    public float CaveDim { get; set; }
    public WeatherMix Mix { get; private set; }

    DirectionalLight3D _sun;
    DirectionalLight3D _moon;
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
    static readonly Color CloudGrey = new(0.55f, 0.58f, 0.62f);
    const float DayFogBegin = 1100f, DayFogEnd = 2350f;
    const float DayYaw = -38f; // sun yaw at 10:00 (0.7 look)

    public void Init(DirectionalLight3D sun, Godot.Environment env)
    {
        _sun = sun;
        _env = env;
        _sky = env?.Sky?.SkyMaterial as ProceduralSkyMaterial;
        if (_env != null)
        {
            _env.AmbientLightColor = NightAmbient;
        }
    }

    public override void _Ready()
    {
        // The moon: a second, shadowless light that fades in at dusk while the sun fades out (no dark gap).
        _moon = new DirectionalLight3D
        {
            Name = "Moon",
            LightColor = Moon,
            LightEnergy = 0f,
            ShadowEnabled = false,
            SkyMode = DirectionalLight3D.SkyModeEnum.LightOnly,
            Visible = false,
        };
        AddChild(_moon);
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

    /// <summary>Applies the current time and weather right now (after a jump in time; tests).</summary>
    public void Refresh()
    {
        _accum = double.MaxValue;
        Apply(1.0);
    }

    public override void _Process(double delta)
    {
        using var prof = ModularSandbox.Game.Profiler.Scope("daynight"); // 0.15 profiler
        _accum += delta;
        if (_accum < 1.0 / UpdateRate) return;
        double dt = Math.Min(_accum, 1.0);
        _accum = 0;
        Apply(dt);
    }

    void Apply(double dt)
    {
        var clock = Source?.Invoke();
        if (clock == null || _sun == null || _env == null) return;
        double hour = clock.HourOfDay;
        float e = (float)WorldClock.SunElevation(hour);
        var mix = WeatherEnabled ? clock.Weather.Mix : WeatherMix.Of(WeatherKind.Clear);
        Mix = mix;
        float clouds = mix.Clouds, fog = mix.Fog;
        float overcast = Mathf.Max(clouds, fog * 0.85f); // dims and softens direct light

        float dayF = Smooth(-0.16f, 0.2f, e);   // 0 night .. 1 day (sky, ambient)
        float duskF = 1f - Smooth(0.02f, 0.3f, Mathf.Abs(e - 0.03f));
        NightFactor = 1f - dayF;

        // ---- sun and moon (the sun stays a grazing light just after sunset, the moon fades in meanwhile)
        float yaw = DayYaw + (float)((hour - 10.0) * 15.0);
        float sunPitch = -Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(e, 0.03f, 1f)));
        _sun.RotationDegrees = new Vector3(sunPitch, yaw, 0f);
        _sun.LightColor = SunLow.Lerp(SunDay, Smooth(0.02f, 0.4f, e));
        float sunEnergy = 1.05f * Smooth(-0.1f, 0.15f, e) * (1f - 0.8f * overcast) * (1f - 0.88f * Mathf.Clamp(CaveDim, 0f, 1f));
        _sun.LightEnergy = sunEnergy;
        if (_sun.Visible != sunEnergy > 0.002f) _sun.Visible = sunEnergy > 0.002f;
        if (_moon != null)
        {
            float moonPitch = -Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(-e, 0.25f, 1f)));
            _moon.RotationDegrees = new Vector3(moonPitch, yaw + 180f, 0f);
            float moonEnergy = 0.3f * Smooth(-0.05f, 0.2f, -e) * (1f - 0.6f * overcast) * (1f - Mathf.Clamp(CaveDim, 0f, 1f));
            _moon.LightEnergy = moonEnergy;
            if (_moon.Visible != moonEnergy > 0.002f) _moon.Visible = moonEnergy > 0.002f;
        }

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
        _env.AmbientLightSkyContribution = Mathf.Lerp(0.3f, 1f, dayF);
        _env.AmbientLightEnergy = Mathf.Lerp(0.85f, 1f, dayF) * (1f + 0.2f * overcast * dayF) * (1f - 0.7f * Mathf.Clamp(CaveDim, 0f, 1f));
        _env.FogLightColor = horizon.Lerp(CloudGrey * Mathf.Lerp(0.18f, 1f, dayF), fog * 0.6f);
        float f = Mathf.Clamp(fog, 0f, 1f);
        _env.Set(FogDepthBegin, Mathf.Lerp(DayFogBegin, 6f, f));
        _env.Set(FogDepthEnd, Mathf.Lerp(DayFogEnd, 110f, Mathf.Sqrt(f)));
        TerrainMaterials.Water.SetShaderParameter(LightLevel, Mathf.Lerp(0.25f, 1f, dayF));

        // ---- rain around the camera focus, and its sound
        float rain = mix.Rain;
        var focus = Focus?.Invoke();
        bool raining = rain > 0.02f && focus.HasValue;
        if (_rain != null)
        {
            if (raining)
            {
                _rain.GlobalPosition = focus.Value + new Vector3(0f, 16f, 0f);
                _rain.AmountRatio = Mathf.Clamp(rain, 0.05f, 1f);
            }
            if (_rain.Emitting != raining) _rain.Emitting = raining;
        }
        if (_rainSound?.Stream != null)
        {
            float target = raining ? Mathf.LinearToDb(Mathf.Clamp(rain * 0.7f, 0.0001f, 1f)) : -80f;
            float k = 1f - Mathf.Exp(-(float)dt * 1.5f);
            _rainSound.VolumeDb = Mathf.Lerp(_rainSound.VolumeDb, target, k);
            bool play = _rainSound.VolumeDb > -60f || raining;
            if (play != _rainSound.Playing)
            {
                if (play) _rainSound.Play();
                else _rainSound.Stop();
            }
        }
    }

    static GpuParticles3D CreateRain()
    {
        var process = new ParticleProcessMaterial
        {
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box,
            EmissionBoxExtents = new Vector3(30f, 2f, 30f),
            Direction = new Vector3(0.08f, -1f, 0.04f),
            Spread = 2f,
            InitialVelocityMin = 22f,
            InitialVelocityMax = 27f,
            Gravity = Vector3.Zero,
        };
        var mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(0.66f, 0.72f, 0.8f, 0.2f),
            BillboardMode = BaseMaterial3D.BillboardModeEnum.FixedY,
            BillboardKeepScale = true,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        var mesh = new QuadMesh { Size = new Vector2(0.03f, 0.8f), Material = mat };
        return new GpuParticles3D
        {
            Name = "Rain",
            Amount = 3000,
            Lifetime = 1.1,
            Preprocess = 1.0,
            LocalCoords = false,
            Emitting = false,
            ProcessMaterial = process,
            DrawPass1 = mesh,
            VisibilityAabb = new Aabb(new Vector3(-40f, -45f, -40f), new Vector3(80f, 60f, 80f)),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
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
