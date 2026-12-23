using System;
using Godot;

namespace Gnomeworks.World;

/// <summary>
/// The player character (concept 8.1). One control scheme: WASD relative to the camera or a
/// right click to walk there; the figure faces where it walks (or the node it works on). The
/// mouse-aimed facing of K22 comes back with combat (roadmap stage 33). The position is kept in world
/// coordinates (double) and turned into render coordinates through the floating origin of
/// the <see cref="WorldView"/>. Ground contact uses the finest terrain triangulation; slopes
/// steeper than <see cref="MaxGrade"/> block the way uphill (the figure slides along them),
/// tree trunks and larger rocks push it aside, and deeper water switches to swimming.
/// </summary>
public partial class PlayerCharacter : Node3D
{
    public const float Radius = 0.3f;
    public const float WalkSpeed = 4.2f, RunSpeed = 7.6f, SwimSpeed = 2.0f, SwimFastSpeed = 3.0f;
    /// <summary>Steepest climbable slope as rise per metre (0.35: 40°, WalkRules.MaxGrade; before 48°).</summary>
    public const float MaxGrade = Gnomeworks.Game.WalkRules.MaxGrade;
    const float SwimEnterDepth = 1.35f, SwimLeaveDepth = 1.15f;
    const float EdgeMargin = 24f;
    const float WaterLevel = 0f;

    public double WorldX { get; private set; }
    public double WorldZ { get; private set; }
    /// <summary>Height of the feet.</summary>
    public float Elevation { get; private set; }
    /// <summary>Rotation around the vertical axis; 0 faces -Z (north).</summary>
    public float Facing
    {
        get => _facing;
        set => (_facing, _look) = (value, null);
    }

    float _facing;
    /// <summary>World point he turns to while he stands (what he uses or works on); walking on ends it.</summary>
    (double X, double Z)? _look;

    /// <summary>Turns him smoothly to a point and keeps him looking there until he walks on.</summary>
    void LookAt(double x, double z) => _look = (x, z);

    float? FacingTo(double x, double z)
    {
        double dx = x - WorldX, dz = z - WorldZ;
        return dx * dx + dz * dz < 1e-4 ? null : Mathf.Atan2((float)-dx, (float)-dz);
    }
    public bool Swimming { get; private set; }
    public bool HasTarget { get; private set; }
    public double TargetX { get; private set; }
    public double TargetZ { get; private set; }
    /// <summary>Measured speed over ground in m/s (smoothed).</summary>
    public float GroundSpeed { get; private set; }
    /// <summary>
    /// 0.45: game speed of the world (Main sets it from GameSpeed44: 0 = paused, 1–3; always 1 for a client or a host
    /// with guests). His frame time is scaled by it, so he walks, works and animates with the workers.
    /// </summary>
    public float SimRate { get; set; } = 1f;
    /// <summary>His own game time in seconds (frame time × <see cref="SimRate"/>; tests).</summary>
    public double HeroTime => _time;
    public bool InputEnabled { get; set; }
    /// <summary>Test hook: hover and click at this screen position instead of the mouse cursor.</summary>
    public Vector2? AimOverride { get; set; }
    /// <summary>
    /// Build mode (stage 20, set by the build menu): while not null, world clicks and keys go to
    /// this handler first (true = consumed); commands and hover are off.
    /// </summary>
    public Func<InputEvent, bool> BuildInput { get; set; }
    /// <summary>Worker selection and orders (0.11, UnitView): world clicks and keys go here after build mode (true = consumed).</summary>
    public Func<InputEvent, bool> UnitInput { get; set; }
    /// <summary>True while the build menu places or removes buildings (no gathering hover or clicks).</summary>
    public bool InBuildMode => BuildInput != null;

    /// <summary>0.34: "Sprinten: Umschalten" is on and the sprint key was pressed (sprints whenever he can).</summary>
    public bool SprintLatched { get; private set; }
    /// <summary>0.34: the hero runs at sprint speed this frame (tests).</summary>
    public bool Sprinting { get; private set; }

    /// <summary>"select" in a cave on the exit or the chest (CaveView), before everything else (true = consumed).</summary>
    public Func<Vector2, bool> WorldInteract { get; set; }
    /// <summary>The hero's right click on world objects of other parts (cave mouths; true = consumed).</summary>
    public Func<Vector2, bool> WorldCommand { get; set; }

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
    int _colorIndex;
    /// <summary>Visual offset (shown minus simulated position) left by a small server correction; decays to zero.</summary>
    Vector2 _corr;
    float _corrY;

    public void Init(WorldView view, double x, double z, float facing)
    {
        _view = view;
        _gen = view.Generator;
        _obstacles?.Detach();
        _obstacles = new ObstacleField(_gen, view.Session?.Changes, view.Session?.Buildings);
        InitGathering(view);
        InitNavigation(view);
        WorldX = x;
        WorldZ = z;
        Facing = facing;
    }

    public override void _Ready()
    {
        _model = new CharacterModel { Name = "Model" };
        _model.SetColorIndex(_colorIndex);
        _model.SetSkin(Net.HeroSkin.Parse(Core.GameSettings.Current.Skin)); // the look from the skin editor
        AddChild(_model);
        _marker = CreateMarker();
        AddChild(_marker);
        _dots = CreateDots();
        AddChild(_dots);
        Teleport(WorldX, WorldZ);
    }

    public float GroundAt(double x, double z) => TileBuilder.SurfaceHeight(_gen, x, z);

    /// <summary>Distance to the edge of the nearest tree trunk or rock (for tests).</summary>
    public double ObstacleClearance() => _obstacles.Clearance(WorldX, WorldZ);

    public void Teleport(double x, double z)
    {
        StopGathering();
        StopPickup();
        StopDrinking();
        StopUsing();
        ResetAir();
        EndRoll49(); // 0.49
        (x, z) = ClampWorld(x, z);
        (x, z) = _obstacles.Resolve(x, z, Radius);
        WorldX = x;
        WorldZ = z;
        _velocity = Vector2.Zero;
        _yOffset = 0f;
        _corr = Vector2.Zero;
        _corrY = 0f;
        GroundSpeed = 0f;
        ClearTarget();
        ResetLevel();
        float ground = GroundAt(x, z);
        Swimming = WaterLevel - ground > SwimEnterDepth;
        Elevation = TargetElevation(ground);
        UpdateTransform();
    }

    /// <summary>Walks straight to (x, z) (no pathfinding; scripted tests). Clicks use <see cref="WalkTo"/>.</summary>
    public void SetMoveTarget(double x, double z)
    {
        ClearPath();
        (TargetX, TargetZ) = ClampWorld(x, z);
        HasTarget = true;
        _stuckTime = 0f;
    }

    public void ClearTarget()
    {
        HasTarget = false;
        ClearPath();
        if (_marker != null) _marker.Visible = false;
    }

    /// <summary>Re-applies the render position after a floating-origin shift.</summary>
    public void OnOriginChanged() => UpdateTransform();

    // ---------------------------------------------------------------- multiplayer

    /// <summary>Corrections closer than this blend over <see cref="CorrectionBlendTime"/>; farther ones teleport.</summary>
    public const float CorrectionSnapDistance = 3f;
    /// <summary>Time (s) in which a small correction has visually caught up (about 95 %).</summary>
    public const float CorrectionBlendTime = 0.15f;

    /// <summary>
    /// Movement and animation state to send to the server. Tool = the tool in the hand (stays
    /// about a second after work ends, like on screen); WorkPhase = swing phase 0..1 while
    /// standing at the node and swinging, -1 otherwise (also while walking to it).
    /// </summary>
    public Net.MoveState CaptureMoveState(uint seq) =>
        new(WorldX, WorldZ, Elevation, Mathf.Wrap(Facing, -Mathf.Pi, Mathf.Pi), GroundSpeed, Swimming,
            _toolShown, _working ? Mathf.Clamp(_phase, 0f, 1f) : -1f, seq, Level, Airborne);

    /// <summary>
    /// The server rejected our position: move to (x, z). Closer than <see cref="CorrectionSnapDistance"/>
    /// the position is taken at once but the figure (and the camera following it) glides there
    /// within <see cref="CorrectionBlendTime"/>; gathering and walking go on. Farther it is a
    /// teleport (stops gathering and pickup, camera jumps along).
    /// </summary>
    public void ApplyCorrection(double x, double z)
    {
        if (_gen == null) return;
        var (cx, cz) = ClampWorld(x, z);
        float before = OnStructure ? _surface : Elevation;
        ResetAir();
        (cx, cz) = _obstacles.Resolve(cx, cz, Radius);
        double shownX = WorldX + _corr.X, shownZ = WorldZ + _corr.Y;
        double dx = shownX - cx, dz = shownZ - cz;
        if (dx * dx + dz * dz >= CorrectionSnapDistance * CorrectionSnapDistance || !IsInsideTree())
        {
            _corr = Vector2.Zero;
            _corrY = 0f;
            if (_view != null && _view.Player == this && IsInsideTree()) _view.TeleportPlayer(cx, cz); // also rebases and snaps the camera
            else Teleport(cx, cz);
            if (!Swimming && KeepStructure(WorldX, WorldZ, before)) // 0.38: back onto the wall walk or stairs it stood on
            {
                Elevation = _surface;
                UpdateTransform();
            }
            return;
        }
        float shownY = Elevation + _corrY;
        WorldX = cx;
        WorldZ = cz;
        _corr = new Vector2((float)dx, (float)dz);
        float ground = GroundAt(cx, cz);
        // Same rule as UpdateElevation: the swim state follows the new spot (with hysteresis).
        if (!Swimming && WaterLevel - ground > SwimEnterDepth) Swimming = true;
        else if (Swimming && WaterLevel - ground < SwimLeaveDepth) Swimming = false;
        _yOffset = 0f;
        ResetLevel(); // a correction puts the figure on the ground (stage 11) ...
        // 0.38: ... unless it stands on a structure there (wall walk, stairs, platform) within a step of its height: a
        // correction on the Wehrgang dropped the hero into the wall below, where the ground pushed him out to its foot.
        if (!Swimming && KeepStructure(cx, cz, before)) Elevation = _surface;
        else Elevation = TargetElevation(ground);
        _corrY = shownY - Elevation;
        UpdateTransform();
    }

    /// <summary>Colour of the figure (PlayerInfo.ColorIndex); 0 = the single-player look.</summary>
    public void SetColorIndex(int index)
    {
        _colorIndex = index;
        _model?.SetColorIndex(index);
    }

    /// <summary>Palette index set by <see cref="SetColorIndex"/>.</summary>
    public int ColorIndex => _colorIndex;

    void DecayCorrection(float dt)
    {
        if (_corr == Vector2.Zero && _corrY == 0f) return;
        float k = Mathf.Exp(-dt * 3f / CorrectionBlendTime); // e^-3 ≈ 5 % left after the blend time
        _corr *= k;
        _corrY *= k;
        if (_corr.LengthSquared() < 1e-6f) _corr = Vector2.Zero;
        if (Mathf.Abs(_corrY) < 1e-3f) _corrY = 0f;
    }

    // ---------------------------------------------------------------- frame

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("hero"); // 0.15 profiler; 0.31 with sub-sections
        delta *= SimRate; // 0.45: the game speed (paused: he stands still)
        float dt = (float)delta;
        _time += dt;
        if (UpdateAboard(dt, delta)) // 0.40: the ship carries him (PlayerAboard.cs)
        {
            UpdateDeath(dt);
            return;
        }
        Vector2 wish;
        bool sprint, moveInput;
        using (Gnomeworks.Game.Profiler.Scope("hero.input")) wish = ReadWish(delta, out sprint, out moveInput);
        UpdateLeaving(dt); // 0.40 (PlayerStepAside.cs)
        _leapInput = moveInput; // 0.40: a jump goes over the edge of a wall only with the movement keys (PlayerLevels.cs)
        if (wish != Vector2.Zero) _look = null;
        UpdateDefend(dt, moveInput); // 0.49 (PlayerDefend49.cs)
        if (Rolling) wish = Vector2.Zero; // 0.49: the roll moves him (PlayerDodge49.cs)
        else if (UpdateGathering(dt, delta, moveInput)) wish = Vector2.Zero;

        using (Gnomeworks.Game.Profiler.Scope("hero.move"))
        {
            float ground = GroundAt(WorldX, WorldZ);
            float depth = WaterLevel - ground;
            // Hunger and thirst (stage 19): no sprinting when low, slower at 0 (from the local or mirrored values).
            if (sprint && !CanSprint) sprint = false; // 0.34: a toggled sprint stays latched and resumes by itself
            Sprinting = sprint && wish != Vector2.Zero;
            float max = Swimming ? (sprint ? SwimFastSpeed : SwimSpeed) : (sprint ? RunSpeed : WalkSpeed);
            max *= _attackPace; // 0.40: swinging on the move, closing in on an enemy (PlayerCombat.cs)
            max *= VitalsSpeedFactor * HeroMoveFactor; // 0.16: "Laufgeschwindigkeit" (PlayerRunes.cs)
            if (!Swimming && _view != null) max *= _view.Ways.PathFactor(WorldX, WorldZ); // 0.37: faster on paths (Ways.cs)
            if (!Swimming && depth > 0f) max *= Mathf.Lerp(1f, 0.5f, Mathf.Clamp(depth / SwimEnterDepth, 0f, 1f));
            var desired = wish * max;
            _velocity = _velocity.Lerp(desired, 1f - Mathf.Exp(-dt * (desired == Vector2.Zero ? 14f : 9f)));
            if (RollVelocity(dt) is { } roll) _velocity = roll; // 0.49

            double ox = WorldX, oz = WorldZ;
            UpdateFeetAbove();
            Move(_velocity * dt, ground);
            float moved = (float)Math.Sqrt((WorldX - ox) * (WorldX - ox) + (WorldZ - oz) * (WorldZ - oz));
            GroundSpeed = Mathf.Lerp(GroundSpeed, dt > 0f ? moved / dt : 0f, 1f - Mathf.Exp(-dt * 12f));

            if (HasTarget && wish != Vector2.Zero)
            {
                // Click target that cannot be reached (cliff, obstacle): give up after a moment.
                _stuckTime = moved < 0.25f * max * dt ? _stuckTime + dt : 0f;
                if (_stuckTime > 0.3f && TrySidestep()) _stuckTime = 0f; // 0.38: a small step aside first (PlayerSidestep.cs)
                if (_stuckTime > 0.7f && !RepathWhenStuck()) ClearTarget();
            }
        }

        using (Gnomeworks.Game.Profiler.Scope("hero.elevation"))
        {
            UpdateElevation(dt);
            UpdateFacing(dt);
            DecayCorrection(dt);
            UpdateTransform();
        }

        using (Gnomeworks.Game.Profiler.Scope("hero.animate"))
        {
            var forward = new Vector2(-Mathf.Sin(Facing), -Mathf.Cos(Facing));
            bool backward = _velocity.Dot(forward) < -0.3f * _velocity.Length();
            _model.Animate(dt, GroundSpeed, Swimming, backward, _working ? _phase : -1f, Airborne);
            PoseBody49(dt); // 0.49: dodge roll, flinch
        }
        using (Gnomeworks.Game.Profiler.Scope("hero.marker"))
        {
            UpdateMarker();
            UpdateDots();
        }
        using (Gnomeworks.Game.Profiler.Scope("hero.death")) UpdateDeath(dt); // 0.14: defeated: lies down, screen dims (PlayerDeath.cs)
    }

    Vector2 ReadWish(double delta, out bool sprint, out bool moveInput)
    {
        sprint = false;
        moveInput = false;
        if (!InputEnabled || Downed) // 0.14: no moving while defeated
        {
            _clickHeld = false;
            return Vector2.Zero;
        }

        sprint = ReadSprint();
        Vector2 wish = Vector2.Zero;
        // Free camera: WASD pans the camera, the hero does not follow the keys; a walk he has goes on.
        bool free = _view.Rig?.FreeMode == true;
        Vector2 move = free ? Vector2.Zero : UI.TextFocus.Vector("move_left", "move_right", "move_forward", "move_back");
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
            // Holding "command" keeps following the cursor.
            if (!Input.IsActionPressed("command") || InCave) _clickHeld = false; // 0.38.1: not on into a cave
            else if ((_repick -= delta) <= 0)
            {
                _repick = 0.1;
                StopDrinking(); // held on water: he follows the pointer instead of drinking
                PickTarget(GetViewport().GetMousePosition(), false);
            }
        }

        if (HasTarget && SidestepWish(delta) is { } side) return side; // 0.38: stuck at a wall corner (PlayerSidestep.cs)
        if (HasTarget && SteerPoint() is { } aim)
        {
            // Along the path (PlayerNavigation.cs): full speed to waypoints, slowing down at the end.
            var to = new Vector2((float)(aim.X - WorldX), (float)(aim.Z - WorldZ));
            float dist = to.Length();
            if (aim.Final && dist < 0.2f) ClearTarget();
            else if (dist > 1e-4f) wish = aim.Final ? to / dist * Mathf.Min(1f, dist / 0.6f) : to / dist;
        }
        return wish;
    }

    void Move(Vector2 step, float ground)
    {
        float len = step.Length();
        if (len < 1e-6f) return;
        if (MoveOnLevels(step)) return; // platforms and stairs (stage 11, PlayerLevels.cs)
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
        if (Swimming && Game.PierDecks.Shown?.Has(WorldX + dir.X * probe, WorldZ + dir.Y * probe) == true) return 1f; // 0.40: up onto a pier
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
        if (UpdateLevelElevation(dt)) return;
        float ground = GroundAt(WorldX, WorldZ);
        if (UpdateAirOnGround(ground, dt)) return; // jumps, falls and building tops (PlayerJump.cs)
        float depth = WaterLevel - ground;
        bool was = Swimming;
        if (!Swimming && depth > SwimEnterDepth) Swimming = true;
        else if (Swimming && depth < SwimLeaveDepth) Swimming = false;
        float target = TargetElevation(ground) + (Swimming ? 0f : _top);
        if (Swimming != was) _yOffset = Elevation - target;
        _yOffset *= Mathf.Exp(-dt * 6f);
        Elevation = target + _yOffset;
    }

    float TargetElevation(float ground) => Swimming
        ? WaterLevel - CharacterModel.ChestHeight + 0.06f + Mathf.Sin(_time * 2.1f) * 0.03f
        : ground + GateLift(ground); // 0.40: the floor of a portal's gate (PlayerGate.cs)

    void UpdateFacing(float dt)
    {
        // What he works on first; sliding to a stop after the last step must not turn him away from it again.
        float desired = _facing;
        if (WorkFacing() is { } work) desired = work;
        else if (_look is { } at) desired = FacingTo(at.X, at.Z) ?? _facing;
        else if (_velocity.Length() > 0.4f) desired = Mathf.Atan2(-_velocity.X, -_velocity.Y);
        _facing = Mathf.Wrap(Mathf.LerpAngle(_facing, desired, 1f - Mathf.Exp(-dt * 14f)), -Mathf.Pi, Mathf.Pi);
    }

    void UpdateTransform()
    {
        if (_view == null) return;
        Position = new Vector3((float)(WorldX - _view.OriginX) + _corr.X, Elevation + _corrY, (float)(WorldZ - _view.OriginZ) + _corr.Y);
        Rotation = new Vector3(0f, Facing, 0f);
    }

    (double, double) ClampWorld(double x, double z) => (
        Math.Clamp(x, _gen.MinX + EdgeMargin, _gen.MaxX - EdgeMargin),
        Math.Clamp(z, _gen.MinZ + EdgeMargin, _gen.MaxZ - EdgeMargin));

    // ---------------------------------------------------------------- click target

    public const string TextCaveWalk = "In Höhlen läufst du nur mit den Bewegungstasten";
    /// <summary>0.39: a click on a pile, the chest or the exit of a cave from too far away (no walk there).</summary>
    public const string TextCaveCloser = "Geh näher heran";

    /// <summary>0.38.1: the hero stands in a cave (no click walking there).</summary>
    public bool InCave => _gen?.Caves?.InCave(WorldX, WorldZ) == true;

    void PickTarget(Vector2 screen, bool notify)
    {
        // A platform floor under the cursor: up there over the stairs (stage 30).
        if (PickPlatform(screen, out double px, out double pz)) WalkTo(px, pz, 1, notify);
        else if (_view.PickGround(screen, out double x, out double z))
        {
            var (tx, tz) = OnStructure ? PickOnLevel(screen, x, z) : (x, z);
            WalkTo(tx, tz, -1, notify);
        }
    }

    /// <summary>0.34: held sprint key, or the latched toggle ("Sprinten: Umschalten").</summary>
    bool ReadSprint()
    {
        if (!Core.GameSettings.Current.SprintToggle)
        {
            SprintLatched = false;
            return UI.TextFocus.Pressed("move_sprint");
        }
        return SprintLatched;
    }

    /// <summary>0.34: toggles the latched sprint (the sprint key with "Sprinten: Umschalten"; tests call it too).</summary>
    public void ToggleSprint()
    {
        if (!Core.GameSettings.Current.SprintToggle) return;
        SprintLatched = !SprintLatched;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!InputEnabled || Downed) return; // 0.14
        if (e.IsActionPressed("move_sprint") && !e.IsEcho() && Core.GameSettings.Current.SprintToggle && _view.Rig?.FreeMode != true)
            (_sprintKeyDown, _sprintAsModifier) = (true, false); // 0.34: not consumed (other users of the key still see it); 0.42: toggles on release (_Input)
        if (BuildInput != null && BuildInput(e))
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        if (InCave && WorldInteract != null && e.IsActionPressed("select") && WorldInteract(ScreenOf(e))) // exits and chests
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        if (UnitInput != null && UnitInput(e))
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        if (Ship != null) // 0.40
        {
            AboardInput(e);
            return;
        }
        if (e.IsActionPressed("command"))
        {
            if (InCave) Warn(TextCaveWalk, false); // first person: he walks with the movement keys only
            else
            {
                var keys = e as InputEventWithModifiers;
                Command(ScreenOf(e), keys?.AltPressed == true, keys?.ShiftPressed == true);
            }
            GetViewport().SetInputAsHandled();
        }
        else if (e.IsActionPressed("jump") && _view.Rig?.FreeMode != true)
        {
            Jump();
            GetViewport().SetInputAsHandled();
        }
        else if (e.IsActionPressed(Gnomeworks.Game.DodgeRules.Action) && _view.Rig?.FreeMode != true) // 0.49 dodge roll
        {
            RequestDodge();
            GetViewport().SetInputAsHandled();
        }
        else if (InCave && e.IsActionPressed("select")) // outside, "select" belongs to the selection (UnitControl.cs)
        {
            _hoverTimer = 0;
            Interact(ScreenOf(e));
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _Input(InputEvent e)
    {
        // Releases are seen even over the UI, so a held button never sticks.
        if (e.IsActionReleased("command")) _clickHeld = false;
        // 0.42: Shift held for a click (Shift+click in the inventory, several buildings, repair) is a modifier, not the sprint toggle.
        if (!_sprintKeyDown) return;
        if (e is InputEventMouseButton { Pressed: true }) _sprintAsModifier = true;
        else if (e.IsActionReleased("move_sprint"))
        {
            _sprintKeyDown = false;
            if (!_sprintAsModifier && Core.GameSettings.Current.SprintToggle && _view.Rig?.FreeMode != true) ToggleSprint();
        }
    }

    bool _sprintKeyDown, _sprintAsModifier;

    /// <summary>Where an input event points: its own position, else the test aim or the mouse.</summary>
    public Vector2 ScreenOf(InputEvent e) => e is InputEventMouse m ? m.Position : AimOverride ?? GetViewport().GetMousePosition();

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
        if (!HasTarget || _job != null || _pileJob != null || _useId != 0)
        {
            if (_marker.Visible) _marker.Visible = false;
            return;
        }
        // The end of the path (the target, or the closest reachable point; a platform floor).
        double mx = TargetX, mz = TargetZ;
        float y = Mathf.Max(GroundAt(TargetX, TargetZ), WaterLevel) + 0.08f;
        if (_path is { Count: > 0 })
        {
            var end = _path[^1];
            mx = end.X;
            mz = end.Z;
            y = (end.OnStructure ? end.Height : Mathf.Max(GroundAt(mx, mz), WaterLevel)) + 0.08f;
        }
        float pulse = 1f + 0.12f * Mathf.Sin(_time * 6f);
        _marker.GlobalTransform = new Transform3D(
            new Basis(Vector3.Up, _time * 1.5f).Scaled(new Vector3(pulse, 0.35f, pulse)),
            new Vector3((float)(mx - _view.OriginX), y, (float)(mz - _view.OriginZ)));
        _marker.Visible = true;
    }
}
