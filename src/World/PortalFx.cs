using System;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// 0.40 light and sound of one hero's portal journey, at the start and at the target portal, on every client
/// (MainPortalGate.cs creates it from PortalGateEvent). Warm-up: the gate fills with energy, the runes light up from the
/// feet to the keystone, sparks swirl inwards, a light grows and a beam rises into the sky. Departure: both gates flare, the
/// beams fade. Cancel: everything goes out within half a second. Positions are kept in world metres and recomputed every
/// frame (floating origin). Cheap: beyond <see cref="NearRange"/> an end is the beam only; sparks need the option
/// "Wettereffekte" and are fewer at the lowest decoration range; nothing casts shadows.
/// </summary>
public partial class PortalFx : Node3D
{
    /// <summary>Beyond this distance to the camera (m) an end shows only its beam.</summary>
    public const float NearRange = 160f;
    public const float BeamHeight = 420f;
    /// <summary>The beam starts just above the keystone (it would cut through the stones below).</summary>
    const float BeamFoot = 5.45f;
    const float FadeOutSeconds = 1.8f, CancelSeconds = 0.5f;

    enum Phase { Warming, Done, Cancelled }

    sealed class End
    {
        public long Id;
        public double X, Z;
        public float Y;
        public Node3D Root, Near;
        public MeshInstance3D Beam, Gate, Ring;
        public MultiMesh Runes;
        public CpuParticles3D Sparks;
        public OmniLight3D Light;
        public AudioStreamPlayer3D Drone;
    }

    static StandardMaterial3D _sparkMat;
    static QuadMesh _sparkMesh;
    static ShaderMaterial _beamMat, _ringMat, _runeMat;

    WorldView _view;
    readonly End[] _ends = new End[2];
    Phase _phase;
    float _seconds, _time, _after;

    public int NetId { get; private set; }
    /// <summary>0..1 of the warm-up (tests).</summary>
    public float Progress => Mathf.Clamp(_time / Mathf.Max(_seconds, 0.01f), 0f, 1f);
    public bool Warming => _phase == Phase.Warming;
    /// <summary>Brightness of the beams 0..1 (tests).</summary>
    public float BeamPower { get; private set; }
    /// <summary>Ends that show more than the beam now (tests).</summary>
    public int NearEnds { get; private set; }
    /// <summary>Ends whose warm-up drone plays (tests).</summary>
    public int Drones { get; private set; }
    /// <summary>World position of the start (0) or target (1) beam (tests).</summary>
    public (double X, double Z) EndAt(int i) => (_ends[i].X, _ends[i].Z);

    const string BeamCode = @"shader_type spatial;
render_mode unshaded, cull_disabled, blend_add, depth_draw_never, shadows_disabled, fog_disabled;
instance uniform float power = 0.0;
varying float up;
void vertex() { up = clamp(VERTEX.y / 420.0 + 0.5, 0.0, 1.0); }
void fragment() {
    float facing = abs(dot(normalize(NORMAL), normalize(VIEW)));
    float body = pow(facing, 2.0);
    float rise = 1.0 - smoothstep(power * 1.25 - 0.2, power * 1.25, up);
    float flow = 0.84 + 0.16 * sin(up * 260.0 - TIME * 14.0) * sin(up * 90.0 - TIME * 9.0);
    float top = pow(1.0 - up, 1.3);
    float foot = smoothstep(-0.0004, 0.0012, up);
    ALBEDO = mix(vec3(0.10, 0.10, 1.0), vec3(0.42, 0.50, 1.0), pow(facing, 6.0));
    ALPHA = clamp(body * rise * flow * top * foot * min(power * 1.5, 1.0) * 0.95, 0.0, 1.0);
}";
    const string RingCode = @"shader_type spatial;
render_mode unshaded, cull_disabled, blend_add, depth_draw_never, shadows_disabled;
instance uniform float power = 0.0;
void fragment() {
    vec2 p = UV * 2.0 - 1.0;
    float r = length(p);
    float a = atan(p.y, p.x);
    float ring = (1.0 - smoothstep(0.0, 0.05, abs(r - 0.92))) + (1.0 - smoothstep(0.0, 0.03, abs(r - 0.62)));
    float marks = step(0.35, sin(a * 12.0 + TIME * 1.5)) * (1.0 - smoothstep(0.04, 0.10, abs(r - 0.77)));
    float glow = (1.0 - smoothstep(0.0, 1.0, r)) * 0.35;
    ALBEDO = vec3(0.16, 0.22, 1.0);
    ALPHA = clamp((ring + marks * 0.8 + glow) * power, 0.0, 1.0) * step(r, 1.0);
}";
    const string RuneCode = @"shader_type spatial;
render_mode unshaded, cull_disabled, blend_add, depth_draw_never, shadows_disabled;
void fragment() {
    vec2 p = UV * 2.0 - 1.0;
    ALBEDO = COLOR.rgb;
    ALPHA = exp(-dot(p, p) * 3.5) * COLOR.a * (1.0 - smoothstep(0.8, 1.0, length(p)));
}";

    /// <summary>Starts the warm-up look between two portals; null when one of them is unknown here.</summary>
    public static PortalFx Start(WorldView view, int netId, Building from, Building to, double seconds)
    {
        if (view == null || from == null || to == null) return null;
        var fx = new PortalFx { Name = "PortalFx_" + netId, NetId = netId, _view = view, _seconds = (float)seconds };
        view.AddChild(fx);
        fx._ends[0] = fx.MakeEnd(from);
        fx._ends[1] = fx.MakeEnd(to);
        fx.Refresh();
        foreach (var e in fx._ends)
            if ((e.Drone = AudioManager.Emit(e.Near, Sfx.PortalWarmup, new Vector3(0, 2f, 0))) != null) fx.Drones++;
        return fx;
    }

    /// <summary>Height of the floor of a portal's passage (without the slab).</summary>
    public static float FloorOf(WorldView view, Building b)
    {
        float y = view.Buildings?.FloorShown(b.Id) ?? float.NaN;
        return float.IsNaN(y) ? Foundations.Floor(b.GetFootprint(), (x, z) => TileBuilder.SurfaceHeight(view.Generator, x, z)) : y;
    }

    static T Quiet<T>(T g) where T : GeometryInstance3D
    {
        g.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        return g;
    }

    static ShaderMaterial Shade(ref ShaderMaterial slot, string code) => slot ??= new ShaderMaterial { Shader = new Shader { Code = code } };

    End MakeEnd(Building b)
    {
        var f = b.GetFootprint();
        var e = new End { Id = b.Id, X = f.CenterX, Z = f.CenterZ, Y = FloorOf(_view, b), Root = new Node3D() };
        e.Root.Rotation = new Vector3(0f, -Mathf.DegToRad(BuildAngle.Degrees(b.Rotation)), 0f);
        AddChild(e.Root);
        e.Beam = Quiet(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 1f, BottomRadius = 1f, Height = BeamHeight, RadialSegments = 20, Rings = 1, CapTop = false, CapBottom = false },
            MaterialOverride = Shade(ref _beamMat, BeamCode), Position = new Vector3(0, BeamFoot + BeamHeight * 0.5f, 0),
        });
        e.Root.AddChild(e.Beam);
        e.Near = new Node3D();
        e.Root.AddChild(e.Near);
        e.Gate = Quiet(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(PortalModels.HalfOpening * 2f, PortalModels.OpeningTop) }, MaterialOverride = PortalModels.Gate,
            Position = new Vector3(0, PortalModels.OpeningTop * 0.5f, -0.05f),
        });
        e.Near.AddChild(e.Gate);
        e.Ring = Quiet(new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(3.6f, 2.6f) }, MaterialOverride = Shade(ref _ringMat, RingCode), Position = new Vector3(0, PortalModels.Slab + 0.05f, 0),
        });
        e.Near.AddChild(e.Ring);
        var spots = PortalModels.RuneSpots;
        e.Runes = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = new QuadMesh { Size = new Vector2(0.62f, 0.85f) }, InstanceCount = spots.Count,
        };
        for (int i = 0; i < spots.Count; i++)
        {
            e.Runes.SetInstanceTransform(i, new Transform3D(new Basis(Vector3.Back, spots[i].Turn), spots[i].At + new Vector3(0, 0, spots[i].Front ? -0.09f : 0.09f)));
            e.Runes.SetInstanceColor(i, new Color(0, 0, 0, 0));
        }
        e.Near.AddChild(Quiet(new MultiMeshInstance3D { Multimesh = e.Runes, MaterialOverride = Shade(ref _runeMat, RuneCode) }));
        e.Light = new OmniLight3D { LightColor = new Color(0.5f, 0.62f, 1.0f), LightEnergy = 0f, OmniRange = 13f, Position = new Vector3(0, 2.3f, -0.6f), ShadowEnabled = false };
        e.Near.AddChild(e.Light);
        if (GameSettings.Current.WeatherEffects) e.Sparks = MakeSparks(e.Near, TerrainStreamer.DetailRange == 0 ? 26 : 70);
        return e;
    }

    static CpuParticles3D MakeSparks(Node3D parent, int amount)
    {
        _sparkMat ??= new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles, VertexColorUseAsAlbedo = true, AlbedoTexture = SoftDot(),
        };
        _sparkMesh ??= new QuadMesh { Size = new Vector2(0.16f, 0.16f), Material = _sparkMat };
        var ramp = new Gradient { Colors = new[] { new Color(0.5f, 0.6f, 1f, 0f), new Color(0.6f, 0.7f, 1f, 1f), new Color(0.95f, 0.97f, 1f, 0f) }, Offsets = new[] { 0f, 0.35f, 1f } };
        var p = Quiet(new CpuParticles3D
        {
            Amount = amount, Lifetime = 1.1, Mesh = _sparkMesh, Position = new Vector3(0, 2.2f, 0), LocalCoords = true,
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Ring, EmissionRingAxis = Vector3.Back, EmissionRingRadius = 3.1f, EmissionRingInnerRadius = 2.3f, EmissionRingHeight = 1.8f,
            Direction = Vector3.Up, Spread = 180f, InitialVelocityMin = 0.1f, InitialVelocityMax = 0.4f, Gravity = Vector3.Zero,
            RadialAccelMin = -6.5f, RadialAccelMax = -3.5f, TangentialAccelMin = 3f, TangentialAccelMax = 5f,
            ScaleAmountMin = 0.5f, ScaleAmountMax = 1.4f, ColorRamp = ramp, Emitting = true,
        });
        parent.AddChild(p);
        return p;
    }

    static GradientTexture2D SoftDot() => new()
    {
        Width = 32, Height = 32, Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(1f, 0.5f),
        Gradient = new Gradient { Colors = new[] { new Color(1, 1, 1, 1), new Color(1, 1, 1, 0) }, Offsets = new[] { 0f, 1f } },
    };

    /// <summary>The traveller left: both gates flare, the beams fade; deep whoosh and bell at both ends.</summary>
    public void Depart()
    {
        if (_phase != Phase.Warming) return;
        End_(Phase.Done, 0.25f);
        AudioManager.PlayAt(Sfx.PortalDepart, _ends[0].Root.GlobalPosition + new Vector3(0, 2f, 0));
    }

    /// <summary>The arrival sound at the target (called when the own camera is there, so it is not culled as far away).</summary>
    public void SoundArrival()
    {
        Refresh();
        AudioManager.PlayAt(Sfx.PortalArrive, _ends[1].Root.GlobalPosition + new Vector3(0, 2f, 0));
    }

    public void Cancel()
    {
        if (_phase == Phase.Warming) End_(Phase.Cancelled, 0.4f);
    }

    void End_(Phase phase, float hush)
    {
        _phase = phase;
        _after = 0f;
        foreach (var e in _ends)
        {
            if (e.Sparks != null) e.Sparks.Emitting = false;
            AudioManager.Hush(e.Drone, hush);
            e.Drone = null;
        }
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        if (_phase == Phase.Warming)
        {
            _time += dt;
            if (_time > _seconds + 6f) Cancel(); // the server's answer never came
        }
        else
        {
            _after += dt;
            if (_after >= (_phase == Phase.Done ? FadeOutSeconds : CancelSeconds))
            {
                QueueFree();
                return;
            }
        }
        Refresh();
    }

    void Refresh()
    {
        float t = Progress, rise = t * t * (3f - 2f * t), flare = 0f, fade = 1f;
        if (_phase == Phase.Done)
        {
            fade = Mathf.Max(0f, 1f - _after / FadeOutSeconds);
            fade *= fade;
            flare = Mathf.Exp(-_after * 6f);
            t = rise = 1f;
        }
        else if (_phase == Phase.Cancelled) fade = Mathf.Max(0f, 1f - _after / CancelSeconds);
        BeamPower = Mathf.Clamp(rise, 0.06f, 1f) * fade;
        var cam = _view.Rig?.Camera?.GlobalPosition ?? Vector3.Zero;
        NearEnds = 0;
        foreach (var e in _ends)
        {
            if (_view.Buildings?.FloorShown(e.Id) is { } fy && !float.IsNaN(fy)) e.Y = fy;
            e.Root.Position = new Vector3((float)(e.X - _view.OriginX), e.Y, (float)(e.Z - _view.OriginZ));
            float d = new Vector2(e.Root.Position.X - cam.X, e.Root.Position.Z - cam.Z).Length();
            // Far away the beam gets wider, so it stays a visible thin line instead of flickering below a pixel.
            float wide = (0.45f + 0.55f * rise + flare * 0.9f) * Mathf.Max(1f, d / 130f);
            e.Beam.Scale = new Vector3(wide, 1f, wide);
            e.Beam.SetInstanceShaderParameter("power", BeamPower);
            bool near = d < NearRange;
            if (e.Near.Visible != near) e.Near.Visible = near;
            if (!near) continue;
            NearEnds++;
            e.Gate.SetInstanceShaderParameter("power", Mathf.Clamp(rise + flare * 0.6f, 0f, 1.4f));
            e.Gate.SetInstanceShaderParameter("fade", Mathf.Clamp(t * 1.5f, 0f, 1f) * fade);
            e.Ring.SetInstanceShaderParameter("power", rise * fade * 0.9f);
            e.Light.LightEnergy = (0.4f + rise * 3.2f + flare * 4f) * fade;
            var spots = PortalModels.RuneSpots;
            for (int i = 0; i < spots.Count; i++)
            {
                float on = spots[i].Order * 0.8f;
                float lit = Mathf.SmoothStep(on, on + 0.16f, t) * fade * (0.85f + 0.15f * Mathf.Sin(_time * 9f + i));
                e.Runes.SetInstanceColor(i, new Color(0.16f, 0.28f, 1f, lit));
            }
        }
    }
}
