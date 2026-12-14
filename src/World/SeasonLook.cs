using System;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// 0.19 seasons (roadmap stage 50), purely optical: tints grass and tree crowns by season (autumn colours), lays
/// snow on flat ground, crowns (0.32: the far trees too) and building roofs in winter (global shader parameters <c>season_ground</c> and
/// <c>season_leaf</c>, read by terrain.gdshader, canopy_crown.gdshader and snow_overlay.gdshader), shows falling
/// snow around the camera focus and plays the thunder of a lightning strike. Updated a few times a second.
/// </summary>
public partial class SeasonLook : Node
{
    public const float UpdateRate = 5f;
    static readonly StringName GroundParam = "season_ground";
    static readonly StringName RoofParam = "season_roof";
    static readonly StringName LeafParam = "season_leaf";
    static readonly StringName LeafShiftParam = "season_leaf_shift";
    static bool _registered;

    /// <summary>The clock (the session's in game, the menu's fixed clock).</summary>
    public Func<WorldClock> Source { get; set; }
    /// <summary>World position the camera looks at (regional snowfall); null = home climate.</summary>
    public Func<(double X, double Z)?> Place { get; set; }
    /// <summary>Camera focus in render coordinates (snowfall follows it); null = no snowfall.</summary>
    public Func<Vector3?> Focus { get; set; }
    /// <summary>Root of the building views (roof snow); null = none.</summary>
    public Func<Node> Buildings { get; set; }
    /// <summary>Weather effects on (option "Wettereffekte"); off = no falling snow.</summary>
    public bool WeatherEnabled { get; set; } = true;
    /// <summary>0.32: the main camera (the snowfall volume sits in front of it) and its distance to the focus.</summary>
    public Func<Camera3D> Camera { get; set; }
    public Func<float> CameraDistance { get; set; }
    /// <summary>0.32: true while the hero is underground (no snowfall in caves).</summary>
    public Func<bool> Sheltered { get; set; }
    /// <summary>0.32 (tests): centre of the snowfall volume.</summary>
    public Vector3 SnowCentre { get; private set; }

    /// <summary>Last applied values (tests, debug).</summary>
    public Vector4 Ground { get; private set; } = new(1, 1, 1, 0);
    public Vector4 Leaf { get; private set; } = new(1, 1, 1, 0);
    public bool Snowing { get; private set; }
    public int RoofOverlays { get; private set; }

    GpuParticles3D _snow;
    AudioStreamPlayer _thunder;
    ShaderMaterial _overlay;
    double _accum = double.MaxValue, _overlayTimer;
    float _snowNow = -1f, _roofNow = -1f;
    bool _overlaysOn;

    // Tints by season: they hold through most of a season and blend into the next in its last quarter.
    static readonly Vector3[] GroundTint =
    {
        new(1f, 1.02f, 0.97f), // spring: fresh (almost the look before 0.19)
        new(1.12f, 1.02f, 0.72f), // summer: a little dry
        new(1.32f, 0.92f, 0.5f), // autumn: brownish, yellow
        new(0.9f, 0.9f, 0.94f), // winter: pale
    };
    // Colour the crowns turn to (times their brightness) and how far broadleaf crowns turn.
    static readonly Vector3[] LeafTint =
    {
        new(1f, 1f, 1f),
        new(1f, 1f, 1f),
        new(3.3f, 1.45f, 0.3f), // autumn leaves: orange, some red and yellow from the instance colours
        new(1.9f, 1.25f, 0.8f), // winter: brown, bare-looking
    };
    static readonly float[] LeafShift = { 0f, 0f, 1f, 0.8f };
    public float LeafShiftNow { get; private set; }

    /// <summary>Registers the global shader parameters (once per process, before the terrain and crown shaders load).</summary>
    public static void EnsureGlobals()
    {
        if (_registered) return;
        _registered = true;
        Add(GroundParam, new Vector4(1, 1, 1, 0));
        Add(LeafParam, new Vector4(1, 1, 1, 0));
        Add(LeafShiftParam, 0f);
        Add(RoofParam, 0f);
    }

    static void Add(StringName name, Variant value)
    {
        if (ProjectSettings.HasSetting("shader_globals/" + name)) return;
        var type = value.VariantType == Variant.Type.Float ? RenderingServer.GlobalShaderParameterType.Float : RenderingServer.GlobalShaderParameterType.Vec4;
        RenderingServer.GlobalShaderParameterAdd(name, type, value);
    }

    public override void _Ready()
    {
        EnsureGlobals();
        _snow = CreateSnow();
        AddChild(_snow);
        _thunder = new AudioStreamPlayer { Name = "Thunder", Bus = "Ambience", VolumeDb = -4f };
        const string path = "res://assets/audio/sfx/thunder.wav";
        if (ResourceLoader.Exists(path)) _thunder.Stream = GD.Load<AudioStream>(path);
        AddChild(_thunder);
        if (ResourceLoader.Exists("res://shaders/snow_overlay.gdshader"))
            _overlay = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/snow_overlay.gdshader") };
    }

    /// <summary>Applies the current season right now (after a jump in time; tests).</summary>
    public void Refresh()
    {
        _snowNow = _roofNow = -1f;
        _accum = double.MaxValue;
        _overlayTimer = 99;
        Apply(1.0);
    }

    /// <summary>Thunder (a little later for far strikes).</summary>
    public void Thunder(float distance)
    {
        if (_thunder?.Stream == null) return;
        _thunder.VolumeDb = -4f - Mathf.Clamp(distance / 20f, 0f, 14f);
        _thunder.PitchScale = 1f;
        _thunder.Play();
    }

    double _rumbleTimer = 6.0;
    /// <summary>0.31: distant rumbles played so far (tests).</summary>
    public int Rumbles { get; private set; }

    /// <summary>
    /// 0.31: while a thunderstorm comes (or is there) the thunder rolls far away now and then – quiet and deep, no
    /// flash; lightning (LightningEvent) strikes only once the storm is fully there (GameAuthority.LightningFromStorm).
    /// </summary>
    void DistantThunder(float storm, double dt)
    {
        if (!WeatherEnabled || storm < 0.04f || _thunder?.Stream == null)
        {
            _rumbleTimer = Math.Max(_rumbleTimer, 4.0);
            return;
        }
        _rumbleTimer -= dt;
        if (_rumbleTimer > 0 || _thunder.Playing) return;
        _rumbleTimer = 9.0 + GD.Randf() * 12.0;
        _thunder.VolumeDb = -26f + 10f * Mathf.Clamp(storm, 0f, 1f);
        _thunder.PitchScale = 0.62f + GD.Randf() * 0.12f;
        _thunder.Play();
        Rumbles++;
    }

    public override void _Process(double delta)
    {
        _accum += delta;
        _overlayTimer += delta;
        if (Snowing) PlaceSnow(); // 0.32: every frame, the volume stays in front of the camera
        if (_accum < 1.0 / UpdateRate) return;
        double dt = Math.Min(_accum, 1.0);
        _accum = 0;
        Apply(dt);
    }

    void Apply(double dt)
    {
        var clock = Source?.Invoke();
        if (clock == null) return;
        int n = clock.SeasonDays;
        double seasonHours = n * 24.0;
        double inYear = SeasonRules.YearPosition(clock.TotalHours, n) * 4.0 * seasonHours;
        int season = (int)(inYear / seasonHours) % 4;
        float into = (float)((inYear - season * seasonHours) / seasonHours);
        float blend = Smooth(0.75f, 1f, into);
        var ground = GroundTint[season].Lerp(GroundTint[(season + 1) % 4], blend);
        var leaf = LeafTint[season].Lerp(LeafTint[(season + 1) % 4], blend);
        LeafShiftNow = Mathf.Lerp(LeafShift[season], LeafShift[(season + 1) % 4], blend);

        var at = Place?.Invoke();
        var weather = at is { } p ? clock.WeatherAt(p.X, p.Z) : clock.Weather;
        float falling = WeatherEnabled ? weather.Mix.Snow : 0f;
        DistantThunder(weather.Mix.Storm, dt); // 0.31
        float target = (float)SeasonRules.SnowCover(clock.TotalHours, n, falling > 0.5f);
        // Snow settles and melts over a few seconds instead of popping (a debug jump snaps at once: Refresh).
        _snowNow = _snowNow < 0f ? target : Mathf.MoveToward(_snowNow, target, (float)dt * 0.25f);
        // Roofs wear the snow of the region the camera looks at: always in the snow land, never in hot regions.
        float roof = (float)BiomeRules.SnowCover(at is { } q ? clock.ZoneAt(q.X, q.Z) : WeatherZone.Temperate, _snowNow);
        _roofNow = _roofNow < 0f ? roof : Mathf.MoveToward(_roofNow, roof, (float)dt * 0.7f);
        RenderingServer.GlobalShaderParameterSet(RoofParam, _roofNow);
        Ground = new Vector4(ground.X, ground.Y, ground.Z, _snowNow);
        Leaf = new Vector4(leaf.X, leaf.Y, leaf.Z, _snowNow * 0.85f);
        RenderingServer.GlobalShaderParameterSet(GroundParam, Ground);
        RenderingServer.GlobalShaderParameterSet(LeafParam, Leaf);
        RenderingServer.GlobalShaderParameterSet(LeafShiftParam, LeafShiftNow);

        // Falling snow in front of the camera (0.32; before: over the camera focus), none in caves.
        Snowing = falling > 0.02f && Focus?.Invoke() != null && Sheltered?.Invoke() != true;
        if (_snow != null)
        {
            if (Snowing)
            {
                PlaceSnow();
                _snow.AmountRatio = Mathf.Clamp(falling, 0.1f, 1f);
            }
            if (_snow.Emitting != Snowing) _snow.Emitting = Snowing;
        }

        // Snow on the roofs: an overlay on the building meshes while there is snow (checked every 2 s for new buildings).
        if (_overlayTimer >= 2.0)
        {
            _overlayTimer = 0;
            bool want = _roofNow > 0.02f && _overlay != null;
            if (want || _overlaysOn)
            {
                RoofOverlays = 0;
                var root = Buildings?.Invoke();
                if (root != null && IsInstanceValid(root)) SetOverlays(root, want);
                _overlaysOn = want;
            }
        }
    }

    void SetOverlays(Node node, bool on)
    {
        foreach (var child in node.GetChildren())
        {
            if (child.Name == "Ghost" || child.Name == "Highlight") continue; // placement preview, selection
            if (child is MeshInstance3D mi && mi.Visible)
            {
                if (on && mi.MaterialOverlay == null) mi.MaterialOverlay = _overlay;
                else if (!on && mi.MaterialOverlay == _overlay) mi.MaterialOverlay = null;
                if (mi.MaterialOverlay == _overlay) RoofOverlays++;
            }
            if (child.GetChildCount() > 0) SetOverlays(child, on);
        }
    }

    static GpuParticles3D CreateSnow() => Precipitation.CreateSnow(); // 0.32: camera-relative volume

    void PlaceSnow()
    {
        var focus = Focus?.Invoke();
        if (_snow == null || focus == null) return;
        SnowCentre = Precipitation.Place(_snow, Camera?.Invoke(), focus.Value, CameraDistance?.Invoke() ?? 30f);
    }

    static float Smooth(float a, float b, float x)
    {
        float t = Mathf.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
