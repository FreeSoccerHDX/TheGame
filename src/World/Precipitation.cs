using Godot;

namespace ModularSandbox.World;

/// <summary>
/// 0.32 camera-relative rain and snow (playtest feedback "rain only falls just above the hero's head when zoomed
/// out"). The particle volume no longer sits over the camera focus but in front of the camera itself, so at
/// every zoom and pitch the streaks fill the view: at near zoom the volume reaches down to the hero and the ground
/// around him, at far zoom the rain falls between the camera and the ground, so it seems to rain everywhere
/// although only a ~50 m volume is drawn. The particles live in world space (camera pans and walking do not drag
/// the rain along), and only the emitter is moved every frame (no allocation). Rain streaks use their own shader:
/// a thin quad along the particle's velocity (storm wind slants it) that turns to the camera around that axis and
/// never gets thinner than about a pixel, so they read at every pitch and distance.
/// </summary>
public static class Precipitation
{
    /// <summary>Distance (m) from the camera to the centre of the volume, along the view direction.</summary>
    public static float CentreDistance(float focusDistance) => Mathf.Clamp(focusDistance * 0.7f, 9f, 22f);

    /// <summary>Centre of the precipitation volume for a camera (render coordinates).</summary>
    public static Vector3 Centre(Camera3D camera, float focusDistance)
    {
        var t = camera.GlobalTransform;
        return t.Origin - t.Basis.Z * CentreDistance(focusDistance);
    }

    /// <summary>Tests only: the 0.31 placement over the camera focus (before/after shots).</summary>
    public static bool LegacyPlacement { get; set; }

    /// <summary>Half size of the rain emission box (m).</summary>
    public static readonly Vector3 RainExtents = new(24f, 14f, 24f);
    /// <summary>Half size of the snow emission box (m).</summary>
    public static readonly Vector3 SnowExtents = new(22f, 12f, 22f);

    const string RainShader = @"
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled, skip_vertex_transform;

uniform vec4 color : source_color = vec4(0.68, 0.74, 0.82, 0.26);
uniform float streak_len = 0.9;
uniform float streak_width = 0.022;
// Metres per pixel per metre of distance (FOV 50° at 900 px is ~0.00104): streaks stay at least ~1.3 px wide.
uniform float min_px = 0.0014;
uniform float light = 1.0; // daylight (DayNightCycle): unlit streaks must not glow at night

varying float v_alpha;

void vertex() {
	vec3 origin = MODEL_MATRIX[3].xyz;
	vec3 axis = normalize(MODEL_MATRIX[1].xyz); // particle_flag_align_y: Y follows the velocity
	vec3 to_cam = CAMERA_POSITION_WORLD - origin;
	float d = max(length(to_cam), 0.001);
	vec3 side = cross(axis, to_cam / d);
	float sl = length(side);
	side = sl > 0.02 ? side / sl : normalize(INV_VIEW_MATRIX[0].xyz);
	float w = max(streak_width, d * min_px);
	vec3 world = origin + side * VERTEX.x * w + axis * VERTEX.y * streak_len;
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
	// Streaks right at the lens would be big bars: fade them; far ones (thin) a little stronger.
	v_alpha = color.a * smoothstep(1.2, 4.0, d) * mix(1.0, 1.5, smoothstep(15.0, 45.0, d));
}

void fragment() {
	ALBEDO = color.rgb * light;
	// Soft ends along the streak (UV.y 0..1).
	ALPHA = v_alpha * smoothstep(0.0, 0.25, UV.y) * smoothstep(1.0, 0.6, UV.y);
}
";

    static Shader _rainShader;
    static ShaderMaterial _rainMaterial;
    static StandardMaterial3D _snowMaterial;
    static readonly Color SnowColor = new(0.97f, 0.98f, 1f, 0.85f);
    static float _light = 1f;

    /// <summary>0.33: drops the shared rain shader and materials at exit (Main._ExitTree); a static reference past engine
    /// shutdown shows as "ObjectDB instances leaked" / "resources still in use".</summary>
    public static void Release()
    {
        _rainMaterial = null;
        _rainShader = null;
        _snowMaterial = null;
    }

    /// <summary>Daylight 0..1 for the unshaded streaks and flakes (night: dim grey instead of glowing white).</summary>
    public static void SetLight(float light)
    {
        light = Mathf.Clamp(light, 0.05f, 1f);
        if (Mathf.Abs(light - _light) < 0.01f) return;
        _light = light;
        _rainMaterial?.SetShaderParameter("light", light);
        if (_snowMaterial != null) _snowMaterial.AlbedoColor = new Color(SnowColor.R * light, SnowColor.G * light, SnowColor.B * light, SnowColor.A);
    }

    /// <summary>Rain: streaks fall at 22–27 m/s; the whole box emits (a pan never leaves an empty view).</summary>
    public static GpuParticles3D CreateRain()
    {
        var process = new ParticleProcessMaterial
        {
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box,
            EmissionBoxExtents = RainExtents,
            Direction = new Vector3(0.08f, -1f, 0.04f),
            Spread = 2f,
            InitialVelocityMin = 22f,
            InitialVelocityMax = 27f,
            Gravity = Vector3.Zero,
            ParticleFlagAlignY = true,
        };
        _rainShader ??= new Shader { Code = RainShader };
        var mat = new ShaderMaterial { Shader = _rainShader };
        mat.SetShaderParameter("light", _light);
        _rainMaterial = mat;
        var mesh = new QuadMesh { Size = new Vector2(1f, 1f), Material = mat };
        return new GpuParticles3D
        {
            Name = "Rain",
            Amount = 4000,
            Lifetime = 1.0,
            Preprocess = 1.0,
            LocalCoords = false,
            Emitting = false,
            ProcessMaterial = process,
            DrawPass1 = mesh,
            // Local box of the emitter: the emission box plus the ~27 m the streaks fall.
            VisibilityAabb = new Aabb(new Vector3(-36f, -48f, -36f), new Vector3(72f, 66f, 72f)),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
    }

    /// <summary>Snow: slow flakes that drift; the whole box emits.</summary>
    public static GpuParticles3D CreateSnow()
    {
        var process = new ParticleProcessMaterial
        {
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box,
            EmissionBoxExtents = SnowExtents,
            Direction = new Vector3(0.15f, -1f, 0.05f),
            Spread = 18f,
            InitialVelocityMin = 1.6f,
            InitialVelocityMax = 2.6f,
            Gravity = new Vector3(0f, -0.4f, 0f),
        };
        var mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(SnowColor.R * _light, SnowColor.G * _light, SnowColor.B * _light, SnowColor.A),
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
            BillboardKeepScale = true,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        _snowMaterial = mat;
        var mesh = new QuadMesh { Size = new Vector2(0.09f, 0.09f), Material = mat };
        return new GpuParticles3D
        {
            Name = "Snow",
            Amount = 3000,
            Lifetime = 6.0,
            Preprocess = 6.0,
            LocalCoords = false,
            Emitting = false,
            ProcessMaterial = process,
            DrawPass1 = mesh,
            VisibilityAabb = new Aabb(new Vector3(-34f, -40f, -34f), new Vector3(68f, 56f, 68f)),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
    }

    /// <summary>
    /// Moves an emitter to the volume in front of the camera (or, without a camera, over the focus like before
    /// 0.32). Returns the centre used.
    /// </summary>
    public static Vector3 Place(GpuParticles3D emitter, Camera3D camera, Vector3 focus, float focusDistance)
    {
        var c = LegacyPlacement ? focus + new Vector3(0f, 16f, 0f)
            : camera != null && GodotObject.IsInstanceValid(camera) && camera.IsInsideTree()
            ? Centre(camera, focusDistance)
            : focus + new Vector3(0f, 10f, 0f);
        emitter.GlobalPosition = c;
        return c;
    }
}
