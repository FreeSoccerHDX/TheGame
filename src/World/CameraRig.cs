using System;
using Godot;

namespace ModularSandbox.World;

/// <summary>
/// Classic top-down camera (concept: Kamera, E27): orbits a focus point on the ground,
/// rotates around the vertical axis, zooms, and tilts within fixed limits.
/// With <see cref="FollowTarget"/> set (in game) the focus follows the player character;
/// without it (free camera) WASD/arrows move the focus. Q/E rotate, R/F tilt, the mouse
/// wheel zooms, dragging with the middle mouse button rotates and tilts.
/// <see cref="LookAway"/> (0.12) pans to another point for a moment (an idle worker): any movement
/// of the hero, a jump or "cam_to_hero" (H) brings the camera back to the hero.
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
    Vector3 _lookHeroStart;

    /// <summary>Hero movement (metres) that ends a <see cref="LookAway"/>.</summary>
    public const float LookAwayMoveLimit = 0.5f;
    /// <summary>True while the camera shows another point than the hero (<see cref="LookAway"/>).</summary>
    public bool LookingAway => _lookTarget != null;

    /// <summary>
    /// Pans smoothly to <paramref name="target"/> (local position, followed while it moves; null =
    /// gone) and stays there until the hero moves, jumps, "cam_to_hero" is pressed or
    /// <see cref="ReturnToHero"/> is called. Only with a follow target (in game).
    /// </summary>
    public void LookAway(Func<Vector3?> target)
    {
        if (FollowTarget == null || target?.Invoke() == null) return;
        _lookTarget = target;
        _lookHeroStart = FollowTarget();
    }

    /// <summary>Ends <see cref="LookAway"/>: the camera glides back to the hero.</summary>
    public void ReturnToHero() => _lookTarget = null;

    public float HeightAboveFocus => Distance * Mathf.Sin(Mathf.DegToRad(Pitch));

    public override void _Ready()
    {
        Camera = new Camera3D { Name = "Camera", Fov = 50f, Near = 0.3f, Far = 6000f, Current = true };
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
        _targetPitch = Mathf.Clamp(pitch, MinPitch, MaxPitch);
    }

    public void RotateTo(float yaw) => _targetYaw = yaw;

    /// <summary>Jumps to the follow target without smoothing (after a teleport).</summary>
    public void SnapToTarget()
    {
        _lookTarget = null;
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
        _lookHeroStart += delta;
        Camera.Position += delta;
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        if (AutoOrbit) _targetYaw += dt * 0.045f;

        if (InputEnabled)
        {
            if (FollowTarget == null)
            {
                Vector2 move = Input.GetVector("move_left", "move_right", "move_forward", "move_back");
                if (move != Vector2.Zero)
                {
                    float speed = (12f + Distance * 1.1f) * (Input.IsActionPressed("move_sprint") ? 2.5f : 1f);
                    var forward = new Vector3(-Mathf.Sin(Yaw), 0f, -Mathf.Cos(Yaw));
                    var right = new Vector3(Mathf.Cos(Yaw), 0f, -Mathf.Sin(Yaw));
                    Focus += (right * move.X - forward * move.Y) * speed * dt;
                }
            }
            _targetYaw += Input.GetAxis("cam_rot_left", "cam_rot_right") * 1.7f * dt;
            float tilt = Input.GetAxis("cam_tilt_down", "cam_tilt_up");
            if (tilt != 0f) _targetPitch = Mathf.Clamp(_targetPitch + tilt * 40f * dt, MinPitch, MaxPitch);
        }

        float k = 1f - Mathf.Exp(-dt * 10f);
        Yaw = Mathf.Lerp(Yaw, _targetYaw, k);
        Pitch = Mathf.Lerp(Pitch, _targetPitch, k);
        Distance = Mathf.Lerp(Distance, _targetDistance, 1f - Mathf.Exp(-dt * 8f));

        if (FollowTarget != null)
        {
            var hero = FollowTarget();
            if (_lookTarget != null)
            {
                var look = _lookTarget();
                bool moved = new Vector2(hero.X - _lookHeroStart.X, hero.Z - _lookHeroStart.Z).Length() > LookAwayMoveLimit;
                if (look == null || moved) _lookTarget = null;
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

    void Apply()
    {
        if (Camera == null) return;
        float p = Mathf.DegToRad(Pitch);
        var offset = new Vector3(Mathf.Sin(Yaw) * Mathf.Cos(p), Mathf.Sin(p), Mathf.Cos(Yaw) * Mathf.Cos(p)) * Distance;
        var pos = Focus + offset;
        float g = Mathf.Max(GroundAt?.Invoke(pos.X, pos.Z) ?? 0f, 0f);
        if (pos.Y < g + 3f) pos.Y = g + 3f;
        Camera.Position = pos;
        Camera.LookAt(Focus + new Vector3(0f, 1.2f, 0f), Vector3.Up);
    }

    public override void _Input(InputEvent e)
    {
        // Back to the hero after LookAway: "cam_to_hero" (H) or a jump (Space).
        if (_lookTarget != null && InputEnabled && (e.IsActionPressed("cam_to_hero") || e.IsActionPressed("jump"))) _lookTarget = null;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!InputEnabled) return;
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
            _targetYaw -= mm.Relative.X * 0.006f;
            _targetPitch = Mathf.Clamp(_targetPitch + mm.Relative.Y * 0.25f, MinPitch, MaxPitch);
        }
    }
}
