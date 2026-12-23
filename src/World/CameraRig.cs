using System;
using Godot;

namespace Gnomeworks.World;

/// <summary>
/// Classic top-down camera (concept: Kamera, E27): orbits a focus point on the ground,
/// rotates around the vertical axis, zooms, and tilts within fixed limits.
/// With <see cref="FollowTarget"/> set (in game) the focus follows the player character;
/// without it (free camera) WASD/arrows move the focus. Q/E rotate, R/F tilt, the mouse
/// wheel zooms, dragging with the middle mouse button rotates and tilts.
/// <see cref="LookAway"/> (0.12) pans to another point for a moment (an idle worker): a movement key, a jump or
/// "cam_to_hero" (H) brings the camera back to the hero; an order he is walking for does not (0.49).
/// <see cref="FreeMode"/> (0.13, "cam_free", Z): the camera leaves the hero, WASD pans it within
/// <see cref="FreeRadius"/> of the hero (the area that is loaded and synced; the mouse at the window edge pans too)
/// and the hero stands still;
/// Z again or H returns to the hero. 0.47 "Vogelschau": with <see cref="FreeBounds"/> set the free camera flies over the
/// clan's land instead (Game/WideCamera47.cs).
/// </summary>
public partial class CameraRig : Node3D
{
    public const float MinDistance = 8f, MaxDistance = 250f;
    public const float MinPitch = 35f, MaxPitch = 80f;

    public Camera3D Camera { get; private set; }
    public Vector3 Focus;
    public float Yaw { get; private set; }
    public float Pitch { get; private set; } = 55f;
    public float Distance { get; private set; } = 85f;
    /// <summary>Zoom distance the camera is easing towards (mouse wheel).</summary>
    public float TargetDistance => _targetDistance;
    public bool InputEnabled;
    public bool AutoOrbit;

    /// <summary>Ground height at a local (x, z).</summary>
    public Func<float, float, float> GroundAt;
    /// <summary>Keeps the focus inside the world.</summary>
    public Func<Vector3, Vector3> ClampFocus;
    /// <summary>Local position the focus follows (the player character), or null for a free camera.</summary>
    public Func<Vector3> FollowTarget;

    float _targetYaw, _targetPitch = 55f, _targetDistance = 85f;
    Func<Vector3?> _lookTarget;
    bool _lookKeysHeld;

    /// <summary>True while the camera shows another point than the hero (<see cref="LookAway"/>).</summary>
    public bool LookingAway => _lookTarget != null;

    /// <summary>
    /// Pans smoothly to <paramref name="target"/> (local position, followed while it moves; null =
    /// gone) and stays there until a movement key or a jump, "cam_to_hero" or <see cref="ReturnToHero"/>. Only with a follow
    /// target (in game). Movement keys held right now (the player runs and clicks a warning) count only once pressed again.
    /// </summary>
    public void LookAway(Func<Vector3?> target)
    {
        if (FollowTarget == null || target?.Invoke() == null) return;
        _lookTarget = target;
        _lookKeysHeld = MoveKeys != Vector2.Zero;
    }

    static Vector2 MoveKeys => UI.TextFocus.Vector("move_left", "move_right", "move_forward", "move_back");

    /// <summary>Ends <see cref="LookAway"/>: the camera glides back to the hero.</summary>
    public void ReturnToHero() => _lookTarget = null;

    /// <summary>Free camera (0.13): WASD pans the focus around the hero instead of moving the hero.</summary>
    public bool FreeMode { get; private set; }
    /// <summary>Free camera: the focus stays this close to the hero (metres; units are synced to clients within it).</summary>
    public float FreeRadius = (float)Game.UnitLod.InterestRadius;
    /// <summary>Raised when <see cref="FreeMode"/> turns on or off.</summary>
    public event Action<bool> FreeModeChanged;

    /// <summary>Turns the free camera on or off (only with a follow target, in game). Off: the camera glides back to the hero.</summary>
    public void SetFreeMode(bool on)
    {
        if (on && FollowTarget == null) return;
        _lookTarget = null;
        if (FreeMode == on) return;
        FreeMode = on;
        FreeModeChanged?.Invoke(on);
    }

    public float HeightAboveFocus => Distance * Mathf.Sin(Mathf.DegToRad(Pitch));

    public override void _Ready()
    {
        Camera = new Camera3D { Name = "Camera", Fov = 50f, Near = MinNear, Far = 6000f, Current = true };
        AddChild(Camera);
    }

    public void SetView(Vector3 focus, float yaw, float pitch, float distance)
    {
        Focus = focus;
        Yaw = _targetYaw = yaw;
        Pitch = _targetPitch = Mathf.Clamp(pitch, MinPitch, MaxPitch);
        Distance = _targetDistance = Mathf.Clamp(distance, MinDistance, MaxDistance);
        Focus.Y = FollowTarget?.Invoke().Y ?? Mathf.Max(GroundAt?.Invoke(Focus.X, Focus.Z) ?? 0f, 0f);
        Apply();
    }

    public void ZoomTo(float distance, float pitch)
    {
        _targetDistance = Mathf.Clamp(distance, MinDistance, MaxDistance);
        _targetPitch = Mathf.Clamp(pitch, MinPitch, PitchLimit);
    }

    /// <summary>0.36: highest pitch ZoomTo may ask for (88° for the top-down view while a work area is placed; MaxPitch otherwise).</summary>
    public float PitchLimit = MaxPitch;
    /// <summary>0.36: the pitch and distance the camera eases to (to restore a view later).</summary>
    public float TargetPitch => _targetPitch;

    public void RotateTo(float yaw) => _targetYaw = yaw;

    /// <summary>Yaw the camera is easing towards (0.15: compass steps).</summary>
    public float TargetYaw => _targetYaw;

    /// <summary>
    /// 0.15 compass click: eases to the next multiple of <paramref name="step"/> (radians; yaw 0 = north), or with
    /// <paramref name="north"/> to the nearest view to the north.
    /// </summary>
    public void StepYaw(float step, bool north = false) =>
        _targetYaw = north ? Game.ControlRules.NorthYaw(_targetYaw) : Game.ControlRules.NextCompassYaw(_targetYaw, step);

    /// <summary>Jumps to the follow target without smoothing (after a teleport).</summary>
    public void SnapToTarget()
    {
        _lookTarget = null;
        SetFreeMode(false);
        if (FollowTarget == null) return;
        Focus = FollowTarget();
        Yaw = _targetYaw;
        Pitch = _targetPitch;
        Distance = _targetDistance;
        Apply();
    }

    public void ShiftOrigin(Vector3 delta)
    {
        Focus += delta;
        Camera.Position += delta;
    }

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("camera"); // 0.15 profiler
        float dt = (float)delta;
        if (AutoOrbit) _targetYaw += dt * 0.045f;

        if (InputEnabled)
        {
            if (FollowTarget == null)
            {
                Vector2 move = UI.TextFocus.Vector("move_left", "move_right", "move_forward", "move_back");
                if (move != Vector2.Zero)
                {
                    float speed = (12f + Distance * 1.1f) * (UI.TextFocus.Pressed("move_sprint") ? 2.5f : 1f);
                    var forward = new Vector3(-Mathf.Sin(Yaw), 0f, -Mathf.Cos(Yaw));
                    var right = new Vector3(Mathf.Cos(Yaw), 0f, -Mathf.Sin(Yaw));
                    Focus += (right * move.X - forward * move.Y) * speed * dt;
                }
            }
            _targetYaw += UI.TextFocus.Axis("cam_rot_left", "cam_rot_right") * 1.7f * dt;
            float tilt = UI.TextFocus.Axis("cam_tilt_down", "cam_tilt_up");
            if (tilt != 0f) _targetPitch = Mathf.Clamp(_targetPitch + tilt * 40f * dt, MinPitch, MaxPitch);
        }

        float k = 1f - Mathf.Exp(-dt * 10f);
        Yaw = Mathf.Lerp(Yaw, _targetYaw, k);
        Pitch = Mathf.Lerp(Pitch, _targetPitch, k);
        Distance = Mathf.Lerp(Distance, _targetDistance, 1f - Mathf.Exp(-dt * 8f));

        if (FirstPerson && FollowTarget != null) // 0.31: caves in first person (CameraRigFirstPerson.cs)
        {
            ProcessFirstPerson(dt);
            return;
        }
        if (FollowTarget != null && FreeMode)
        {
            ProcessFree(dt);
        }
        else if (FollowTarget != null)
        {
            var hero = FollowTarget();
            if (_lookTarget != null)
            {
                var look = _lookTarget();
                bool keys = InputEnabled && MoveKeys != Vector2.Zero;
                if (!keys) _lookKeysHeld = false;
                if (look == null || (keys && !_lookKeysHeld)) _lookTarget = null;
                else Focus = Focus.Lerp(look.Value, 1f - Mathf.Exp(-dt * 4f)); // a smooth pan to the other point
            }
            // Follow closely, so the figure stays centred even when running.
            if (_lookTarget == null) Focus = Focus.Lerp(hero, 1f - Mathf.Exp(-dt * 9f));
        }
        else
        {
            if (ClampFocus != null) Focus = ClampFocus(Focus);
            float ground = Mathf.Max(GroundAt?.Invoke(Focus.X, Focus.Z) ?? 0f, 0f);
            Focus.Y = Mathf.Lerp(Focus.Y, ground, 1f - Mathf.Exp(-dt * 6f));
        }
        Apply();
    }

    /// <summary>Free camera: WASD pans the focus (a LookAway pans there until a key moves the camera), kept near the hero.</summary>
    void ProcessFree(float dt)
    {
        var hero = FollowTarget();
        Vector2 move = InputEnabled ? UI.TextFocus.Vector("move_left", "move_right", "move_forward", "move_back") : Vector2.Zero;
        if (move == Vector2.Zero && InputEnabled) move = EdgePan();
        if (move != Vector2.Zero)
        {
            _lookTarget = null;
            float speed = (12f + Distance * 1.1f) * (UI.TextFocus.Pressed("move_sprint") ? 2.5f : 1f);
            var forward = new Vector3(-Mathf.Sin(Yaw), 0f, -Mathf.Cos(Yaw));
            var right = new Vector3(Mathf.Cos(Yaw), 0f, -Mathf.Sin(Yaw));
            Focus += (right * move.X - forward * move.Y) * speed * dt;
        }
        else if (_lookTarget != null)
        {
            var look = _lookTarget();
            if (look == null) _lookTarget = null;
            else Focus = Focus.Lerp(look.Value, 1f - Mathf.Exp(-dt * 4f));
        }
        Focus = ClampFree(Focus, hero);
        if (ClampFocus != null) Focus = ClampFocus(Focus);
        float ground = Mathf.Max(GroundAt?.Invoke(Focus.X, Focus.Z) ?? 0f, 0f);
        Focus.Y = Mathf.Lerp(Focus.Y, ground, 1f - Mathf.Exp(-dt * 6f));
    }

    /// <summary>Free camera: pixels at the window edge where the mouse pans the camera (0 = off).</summary>
    public float EdgePanMargin = 6f;
    bool _mouseInWindow = true;

    /// <summary>Pan direction from the mouse at the window edge (only while the window has focus and the mouse is in it).</summary>
    Vector2 EdgePan()
    {
        if (EdgePanMargin <= 0f || !_mouseInWindow || !DisplayServer.WindowIsFocused()) return Vector2.Zero;
        var vp = GetViewport();
        var r = vp.GetVisibleRect();
        var m = vp.GetMousePosition();
        if (!r.HasPoint(m)) return Vector2.Zero;
        var dir = Vector2.Zero;
        if (m.X < r.Position.X + EdgePanMargin) dir.X = -1f;
        else if (m.X > r.End.X - EdgePanMargin) dir.X = 1f;
        if (m.Y < r.Position.Y + EdgePanMargin) dir.Y = -1f;
        else if (m.Y > r.End.Y - EdgePanMargin) dir.Y = 1f;
        return dir.LengthSquared() > 1f ? dir.Normalized() : dir;
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMMouseExit) _mouseInWindow = false;
        else if (what == NotificationWMMouseEnter) _mouseInWindow = true;
    }

    /// <summary>
    /// 0.47 "Vogelschau" (Game/WideCamera47.cs, set by Main.TickWideCamera): keeps the free camera's focus (local focus,
    /// local hero → allowed local focus) instead of <see cref="ClampToHero"/>; null = the hero circle.
    /// </summary>
    public Func<Vector3, Vector3, Vector3> FreeBounds;
    /// <summary>0.47: the buildings whose land the wide free camera may fly over (the map draws it); null without the research.</summary>
    public System.Collections.Generic.IReadOnlyList<Gnomeworks.Game.WideCameraRules.Anchor> FreeAnchors;
    /// <summary>0.47: true while the free camera flies over the clan's land, not only around the hero.</summary>
    public bool WideFree => FreeBounds != null;

    Vector3 ClampFree(Vector3 focus, Vector3 hero) => FreeBounds?.Invoke(focus, hero) ?? ClampToHero(focus, hero);

    /// <summary>A focus at most <see cref="FreeRadius"/> (horizontally) from the hero.</summary>
    public Vector3 ClampToHero(Vector3 focus, Vector3 hero)
    {
        var off = new Vector2(focus.X - hero.X, focus.Z - hero.Z);
        float len = off.Length();
        if (len <= FreeRadius || len < 1e-4f) return focus;
        off *= FreeRadius / len;
        return new Vector3(hero.X + off.X, focus.Y, hero.Z + off.Y);
    }

    /// <summary>Free camera: pans the focus to a local point (map clicks), clamped near the hero.</summary>
    public void PanTo(Vector3 local)
    {
        if (!FreeMode || FollowTarget == null) return;
        _lookTarget = null;
        Focus = ClampFree(new Vector3(local.X, Focus.Y, local.Z), FollowTarget());
    }

    /// <summary>Near plane close up and in first person (m).</summary>
    public const float MinNear = 0.3f;

    /// <summary>
    /// 0.40: the near plane moves out with the zoom. The depth buffer's step grows with distance² / near: with a fixed
    /// 0.3 m it was over a centimetre at 250 m, as much as many details stand out (they flickered). Never further than the
    /// camera's clearance above the ground allows, so nothing close below it is cut off.
    /// </summary>
    public static float NearPlane(float distance, float clearance) =>
        Mathf.Clamp(Mathf.Min(distance * 0.05f, clearance * 0.2f), MinNear, 4f); // 4 m: rain and snow fall from 5 m in front of the lens on

    void Apply()
    {
        if (Camera == null) return;
        float p = Mathf.DegToRad(Pitch);
        var offset = new Vector3(Mathf.Sin(Yaw) * Mathf.Cos(p), Mathf.Sin(p), Mathf.Cos(Yaw) * Mathf.Cos(p)) * Distance;
        var pos = Focus + offset;
        float g = Mathf.Max(GroundAt?.Invoke(pos.X, pos.Z) ?? 0f, 0f);
        if (pos.Y < g + 3f) pos.Y = g + 3f;
        Camera.Position = pos;
        Camera.Near = NearPlane(Distance, pos.Y - g);
        Camera.LookAt(Focus + new Vector3(0f, 1.2f, 0f), Vector3.Up);
    }

    public override void _Input(InputEvent e)
    {
        if (UI.TextFocus.Typing) return; // 0.42: letters typed into a text field
        // Back to the hero after LookAway: "cam_to_hero" (H) or a jump (Space).
        if (_lookTarget != null && InputEnabled && (e.IsActionPressed("cam_to_hero") || e.IsActionPressed("jump"))) _lookTarget = null;
        // Free camera (0.13): H returns to the hero as well.
        if (FreeMode && InputEnabled && e.IsActionPressed("cam_to_hero")) SetFreeMode(false);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!InputEnabled) return;
        if (FirstPerson && FirstPersonInput(e)) return; // 0.31 (CameraRigFirstPerson.cs)
        if (FollowTarget != null && e.IsActionPressed("cam_free") && !e.IsEcho())
        {
            SetFreeMode(!FreeMode);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (e is InputEventMouseButton mb && mb.Pressed)
        {
            // The wheel over a window or panel scrolls that UI only; zoom only over the open world.
            // (Windows let the wheel pass through when their list cannot scroll further.)
            if (mb.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown && GetViewport().GuiGetHoveredControl() != null) return;
            if (mb.ButtonIndex == MouseButton.WheelUp) _targetDistance = Mathf.Clamp(_targetDistance * 0.88f, MinDistance, MaxDistance);
            else if (mb.ButtonIndex == MouseButton.WheelDown) _targetDistance = Mathf.Clamp(_targetDistance / 0.88f, MinDistance, MaxDistance);
        }
        else if (e is InputEventMouseMotion mm && (mm.ButtonMask & MouseButtonMask.Middle) != 0)
        {
            float k = Core.GameSettings.MouseLookFactor; // 0.34: "Mausempfindlichkeit" (1.0 = 80 % of the old speed)
            _targetYaw -= mm.Relative.X * 0.006f * k;
            _targetPitch = Mathf.Clamp(_targetPitch + mm.Relative.Y * 0.25f * k, MinPitch, MaxPitch);
        }
    }
}
