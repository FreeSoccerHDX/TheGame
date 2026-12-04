using System;
using Godot;

namespace ModularSandbox.World;

/// <summary>Steering modes of K22, switchable at any time.</summary>
public enum ControlMode
{
    /// <summary>WASD relative to the camera; the figure faces the mouse cursor.</summary>
    Direct,
    /// <summary>The figure faces where it walks (right click or WASD) instead of the cursor.</summary>
    ClickToMove,
}

/// <summary>
/// The player character (concept 8.1, steering K22). The position is kept in world
/// coordinates (double) and turned into render coordinates through the floating origin of
/// the <see cref="WorldView"/>. Ground contact uses the finest terrain triangulation; slopes
/// steeper than <see cref="MaxGrade"/> block the way uphill (the figure slides along them),
/// tree trunks and larger rocks push it aside, and deeper water switches to swimming.
/// </summary>
public partial class PlayerCharacter : Node3D
{
    public const float Radius = 0.3f;
    public const float WalkSpeed = 4.2f, RunSpeed = 7.6f, SwimSpeed = 2.0f, SwimFastSpeed = 3.0f;
    /// <summary>Steepest climbable slope as rise per metre (about 48°).</summary>
    public const float MaxGrade = 1.1f;
    const float SwimEnterDepth = 1.35f, SwimLeaveDepth = 1.15f;
    const float EdgeMargin = 24f;
    const float WaterLevel = 0f;

    public double WorldX { get; private set; }
    public double WorldZ { get; private set; }
    /// <summary>Height of the feet.</summary>
    public float Elevation { get; private set; }
    /// <summary>Rotation around the vertical axis; 0 faces -Z (north).</summary>
    public float Facing { get; set; }
    public ControlMode Mode { get; private set; }
    public bool Swimming { get; private set; }
    public bool HasTarget { get; private set; }
    public double TargetX { get; private set; }
    public double TargetZ { get; private set; }
    /// <summary>Measured speed over ground in m/s (smoothed).</summary>
    public float GroundSpeed { get; private set; }
    public bool InputEnabled { get; set; }
    /// <summary>Test hook: aim at this screen position instead of the mouse cursor.</summary>
    public Vector2? AimOverride { get; set; }

    public event Action<ControlMode> ModeChanged;

    WorldView _view;
    WorldGenerator _gen;
    ObstacleField _obstacles;
    CharacterModel _model;
    MeshInstance3D _marker;
    Vector2 _velocity;
    float _yOffset;
    float _time;
    float _stuckTime;
    bool _clickHeld;
    double _repick;

    public void Init(WorldView view, double x, double z, float facing, ControlMode mode)
    {
        _view = view;
        _gen = view.Generator;
        _obstacles = new ObstacleField(_gen, view.Session?.Changes);
        InitGathering(view);
        WorldX = x;
        WorldZ = z;
        Facing = facing;
        Mode = mode;
    }

    public override void _Ready()
    {
        _model = new CharacterModel { Name = "Model" };
        AddChild(_model);
        _marker = CreateMarker();
        AddChild(_marker);
        Teleport(WorldX, WorldZ);
    }

    public float GroundAt(double x, double z) => TileBuilder.SurfaceHeight(_gen, x, z);

    /// <summary>Distance to the edge of the nearest tree trunk or rock (for tests).</summary>
    public double ObstacleClearance() => _obstacles.Clearance(WorldX, WorldZ);

    public void Teleport(double x, double z)
    {
        StopGathering();
        StopPickup();
        (x, z) = ClampWorld(x, z);
        (x, z) = _obstacles.Resolve(x, z, Radius);
        WorldX = x;
        WorldZ = z;
        _velocity = Vector2.Zero;
        _yOffset = 0f;
        GroundSpeed = 0f;
        ClearTarget();
        float ground = GroundAt(x, z);
        Swimming = WaterLevel - ground > SwimEnterDepth;
        Elevation = TargetElevation(ground);
        UpdateTransform();
    }

    public void SetMode(ControlMode mode)
    {
        if (mode == Mode) return;
        Mode = mode;
        StopGathering();
        StopPickup();
        _clickHeld = false;
        if (mode == ControlMode.Direct) ClearTarget();
        ModeChanged?.Invoke(mode);
    }

    public void SetMoveTarget(double x, double z)
    {
        (TargetX, TargetZ) = ClampWorld(x, z);
        HasTarget = true;
        _stuckTime = 0f;
    }

    public void ClearTarget()
    {
        HasTarget = false;
        if (_marker != null) _marker.Visible = false;
    }

    /// <summary>Re-applies the render position after a floating-origin shift.</summary>
    public void OnOriginChanged() => UpdateTransform();

    // ---------------------------------------------------------------- frame

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _time += dt;
        Vector2 wish = ReadWish(delta, out bool sprint, out bool moveInput);
        if (UpdateGathering(dt, delta, moveInput)) wish = Vector2.Zero;

        float ground = GroundAt(WorldX, WorldZ);
        float depth = WaterLevel - ground;
        float max = Swimming ? (sprint ? SwimFastSpeed : SwimSpeed) : (sprint ? RunSpeed : WalkSpeed);
        if (!Swimming && depth > 0f) max *= Mathf.Lerp(1f, 0.5f, Mathf.Clamp(depth / SwimEnterDepth, 0f, 1f));
        var desired = wish * max;
        _velocity = _velocity.Lerp(desired, 1f - Mathf.Exp(-dt * (desired == Vector2.Zero ? 14f : 9f)));

        double ox = WorldX, oz = WorldZ;
        Move(_velocity * dt, ground);
        float moved = (float)Math.Sqrt((WorldX - ox) * (WorldX - ox) + (WorldZ - oz) * (WorldZ - oz));
        GroundSpeed = Mathf.Lerp(GroundSpeed, dt > 0f ? moved / dt : 0f, 1f - Mathf.Exp(-dt * 12f));

        if (HasTarget && wish != Vector2.Zero)
        {
            // Click target that cannot be reached (cliff, obstacle): give up after a moment.
            _stuckTime = moved < 0.25f * max * dt ? _stuckTime + dt : 0f;
            if (_stuckTime > 0.7f) ClearTarget();
        }

        UpdateElevation(dt);
        UpdateFacing(dt);
        UpdateTransform();

        var forward = new Vector2(-Mathf.Sin(Facing), -Mathf.Cos(Facing));
        bool backward = _velocity.Dot(forward) < -0.3f * _velocity.Length();
        _model.Animate(dt, GroundSpeed, Swimming, backward, _working ? _phase : -1f);
        UpdateMarker();
    }

    Vector2 ReadWish(double delta, out bool sprint, out bool moveInput)
    {
        sprint = false;
        moveInput = false;
        if (!InputEnabled)
        {
            _clickHeld = false;
            return Vector2.Zero;
        }

        sprint = Input.IsActionPressed("move_sprint");
        Vector2 wish = Vector2.Zero;
        Vector2 move = Input.GetVector("move_left", "move_right", "move_forward", "move_back");
        if (move != Vector2.Zero)
        {
            moveInput = true;
            ClearTarget();
            float yaw = _view.Rig.Yaw;
            var forward = new Vector2(-Mathf.Sin(yaw), -Mathf.Cos(yaw));
            var right = new Vector2(Mathf.Cos(yaw), -Mathf.Sin(yaw));
            wish = right * move.X - forward * move.Y;
            if (wish.LengthSquared() > 1f) wish = wish.Normalized();
            return wish;
        }

        if (_clickHeld)
        {
            // Holding "move_to" keeps following the cursor.
            if (!Input.IsActionPressed("move_to")) _clickHeld = false;
            else if ((_repick -= delta) <= 0)
            {
                _repick = 0.1;
                PickTarget(GetViewport().GetMousePosition());
            }
        }

        if (HasTarget)
        {
            var to = new Vector2((float)(TargetX - WorldX), (float)(TargetZ - WorldZ));
            float dist = to.Length();
            if (dist < 0.2f) ClearTarget();
            else wish = to / dist * Mathf.Min(1f, dist / 0.6f);
        }
        return wish;
    }

    void Move(Vector2 step, float ground)
    {
        float len = step.Length();
        if (len < 1e-6f) return;
        float factor = Climb(step / len, ground);
        if (factor <= 0f)
        {
            // Too steep: slide along the contour line instead.
            step = SlideAlongSlope(step, ground);
            len = step.Length();
            if (len < 1e-6f) return;
            factor = Climb(step / len, ground);
            if (factor <= 0f) return;
        }
        step *= factor;
        var (nx, nz) = _obstacles.Resolve(WorldX + step.X, WorldZ + step.Y, Radius);
        (WorldX, WorldZ) = ClampWorld(nx, nz);
    }

    /// <summary>Speed factor for walking in <paramref name="dir"/>: 0 = too steep, below 1 = uphill.</summary>
    float Climb(Vector2 dir, float ground)
    {
        const float probe = 0.5f;
        float ahead = GroundAt(WorldX + dir.X * probe, WorldZ + dir.Y * probe);
        if (WaterLevel - ahead > SwimLeaveDepth) return 1f; // deep water: swim
        float grade = (ahead - ground) / probe;
        if (grade > MaxGrade) return 0f;
        if (Swimming) return 1f;
        return grade > 0f ? Mathf.Clamp(1f - grade * 0.45f, 0.5f, 1f) : 1f;
    }

    Vector2 SlideAlongSlope(Vector2 step, float ground)
    {
        const double e = 0.5;
        float gx = GroundAt(WorldX + e, WorldZ) - GroundAt(WorldX - e, WorldZ);
        float gz = GroundAt(WorldX, WorldZ + e) - GroundAt(WorldX, WorldZ - e);
        var contour = new Vector2(-gz, gx);
        if (contour.LengthSquared() < 1e-8f) return Vector2.Zero;
        contour = contour.Normalized();
        return contour * step.Dot(contour);
    }

    void UpdateElevation(float dt)
    {
        float ground = GroundAt(WorldX, WorldZ);
        float depth = WaterLevel - ground;
        bool was = Swimming;
        if (!Swimming && depth > SwimEnterDepth) Swimming = true;
        else if (Swimming && depth < SwimLeaveDepth) Swimming = false;
        float target = TargetElevation(ground);
        if (Swimming != was) _yOffset = Elevation - target;
        _yOffset *= Mathf.Exp(-dt * 6f);
        Elevation = target + _yOffset;
    }

    float TargetElevation(float ground) => Swimming
        ? WaterLevel - CharacterModel.ChestHeight + 0.06f + Mathf.Sin(_time * 2.1f) * 0.03f
        : ground;

    void UpdateFacing(float dt)
    {
        float desired = Facing;
        float? aim = WorkFacing() ?? (InputEnabled && Mode == ControlMode.Direct ? AimYaw() : null);
        if (aim.HasValue) desired = aim.Value;
        else if (_velocity.Length() > 0.4f) desired = Mathf.Atan2(-_velocity.X, -_velocity.Y);
        Facing = Mathf.Wrap(Mathf.LerpAngle(Facing, desired, 1f - Mathf.Exp(-dt * 14f)), -Mathf.Pi, Mathf.Pi);
    }

    /// <summary>Yaw towards the mouse cursor, projected onto a plane at chest height.</summary>
    float? AimYaw()
    {
        var cam = _view.Rig.Camera;
        var vp = GetViewport();
        Vector2 screen = AimOverride ?? vp.GetMousePosition();
        if (!vp.GetVisibleRect().HasPoint(screen)) return null;
        Vector3 o = cam.ProjectRayOrigin(screen), d = cam.ProjectRayNormal(screen);
        float planeY = Position.Y + 1.0f;
        if (Mathf.Abs(d.Y) < 1e-4f) return null;
        float t = (planeY - o.Y) / d.Y;
        if (t <= 0f) return null;
        var hit = o + d * t;
        float dx = hit.X - Position.X, dz = hit.Z - Position.Z;
        if (dx * dx + dz * dz < 0.16f) return null;
        return Mathf.Atan2(-dx, -dz);
    }

    void UpdateTransform()
    {
        if (_view == null) return;
        Position = new Vector3((float)(WorldX - _view.OriginX), Elevation, (float)(WorldZ - _view.OriginZ));
        Rotation = new Vector3(0f, Facing, 0f);
    }

    (double, double) ClampWorld(double x, double z) => (
        Math.Clamp(x, _gen.MinX + EdgeMargin, _gen.MaxX - EdgeMargin),
        Math.Clamp(z, _gen.MinZ + EdgeMargin, _gen.MaxZ - EdgeMargin));

    // ---------------------------------------------------------------- click target

    void PickTarget(Vector2 screen)
    {
        if (_view.PickGround(screen, out double x, out double z)) SetMoveTarget(x, z);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!InputEnabled) return;
        if (e.IsActionPressed("toggle_control_mode"))
        {
            SetMode(Mode == ControlMode.Direct ? ControlMode.ClickToMove : ControlMode.Direct);
            GetViewport().SetInputAsHandled();
        }
        else if (e.IsActionPressed("move_to"))
        {
            // Walk there (holding keeps following the cursor); cancels gathering and pickup.
            StopGathering();
            StopPickup();
            PickTarget(ScreenOf(e));
            _clickHeld = true;
            _repick = 0.15;
            GetViewport().SetInputAsHandled();
        }
        else if (e.IsActionPressed("interact"))
        {
            // Item pile: go there and pick it up; tree or rock: go there and gather it.
            _hoverTimer = 0;
            Interact(ScreenOf(e));
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _Input(InputEvent e)
    {
        // Releases are seen even over the UI, so a held button never sticks.
        if (e.IsActionReleased("move_to")) _clickHeld = false;
    }

    Vector2 ScreenOf(InputEvent e) => e is InputEventMouse m ? m.Position : AimOverride ?? GetViewport().GetMousePosition();

    static MeshInstance3D CreateMarker()
    {
        var mesh = new TorusMesh { InnerRadius = 0.3f, OuterRadius = 0.42f, Rings = 28, RingSegments = 6 };
        mesh.Material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(1f, 0.86f, 0.45f, 0.9f),
            NoDepthTest = true,
        };
        return new MeshInstance3D
        {
            Name = "TargetMarker",
            Mesh = mesh,
            TopLevel = true,
            Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
    }

    void UpdateMarker()
    {
        // Walking to a tree, rock or pile: the selection highlight already marks the goal.
        if (!HasTarget || _job != null || _pileJob != null)
        {
            if (_marker.Visible) _marker.Visible = false;
            return;
        }
        float y = Mathf.Max(GroundAt(TargetX, TargetZ), WaterLevel) + 0.08f;
        float pulse = 1f + 0.12f * Mathf.Sin(_time * 6f);
        _marker.GlobalTransform = new Transform3D(
            new Basis(Vector3.Up, _time * 1.5f).Scaled(new Vector3(pulse, 0.35f, pulse)),
            new Vector3((float)(TargetX - _view.OriginX), y, (float)(TargetZ - _view.OriginZ)));
        _marker.Visible = true;
    }
}
