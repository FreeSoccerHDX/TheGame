using Godot;

namespace Gnomeworks.World;

// 0.31: the camera in first person (caves and dungeons; mandatory since 0.34, CaveFirstPerson.cs).
// The camera sits at the hero's eyes and looks along Yaw (the same yaw WASD walks by) and LookPitch; the mouse turns
// it while captured (CaveFirstPerson.cs captures it). Zoom, tilt keys and the free camera do nothing meanwhile.
public partial class CameraRig
{
    /// <summary>Eye height above the hero's feet (m).</summary>
    public const float EyeHeight = 1.55f;
    /// <summary>Look up/down limits in first person (degrees; negative = down).</summary>
    public const float MinLookPitch = -75f, MaxLookPitch = 70f;

    /// <summary>0.31: first person: the camera at the hero's eyes (only with a follow target).</summary>
    public bool FirstPerson { get; private set; }
    /// <summary>0.31: up/down look angle in first person (degrees; negative = down).</summary>
    public float LookPitch { get; private set; } = -8f;
    /// <summary>0.31: mouse sensitivity in first person (radians per pixel; 0.34: set from GameSettings.MouseSensitivity by CaveFirstPerson).</summary>
    public float LookSensitivity = 0.0032f;
    /// <summary>0.31: the mouse turns the view only while true (CaveFirstPerson: captured, no window open).</summary>
    public bool MouseLook { get; set; }

    /// <summary>0.31: first person on or off. Off: the strategy camera glides back to the hero.</summary>
    public void SetFirstPerson(bool on)
    {
        if (on && FollowTarget == null) on = false;
        if (FirstPerson == on) return;
        FirstPerson = on;
        _lookTarget = null;
        if (on)
        {
            SetFreeMode(false);
            LookPitch = -8f;
            Yaw = _targetYaw;
        }
        else
        {
            _targetYaw = Yaw;
            Focus = FollowTarget?.Invoke() ?? Focus;
            Apply();
        }
    }

    /// <summary>Turns the first-person view (radians, degrees); tests and the mouse.</summary>
    public void Look(float yawDelta, float pitchDelta)
    {
        Yaw = _targetYaw = Mathf.Wrap(Yaw + yawDelta, -Mathf.Pi, Mathf.Pi);
        LookPitch = Mathf.Clamp(LookPitch + pitchDelta, MinLookPitch, MaxLookPitch);
    }

    void ProcessFirstPerson(float dt)
    {
        if (InputEnabled)
        {
            float turn = UI.TextFocus.Axis("cam_rot_left", "cam_rot_right");
            float tilt = UI.TextFocus.Axis("cam_tilt_down", "cam_tilt_up");
            if (turn != 0f || tilt != 0f) Look(-turn * 1.7f * dt, tilt * 60f * dt);
        }
        var hero = FollowTarget();
        Focus = hero;
        Camera.Near = MinNear; // 0.40: the zoomed-out view pushes it further away (CameraRig.NearPlane)
        Camera.Position = hero + new Vector3(0f, EyeHeight, 0f) + ShakeOffset(dt); // 0.40: heavy steps nearby (CameraRigShake.cs)
        Camera.Rotation = new Vector3(Mathf.DegToRad(LookPitch), Yaw, 0f);
    }

    /// <summary>Mouse look; swallows zoom and the free camera key. True = handled.</summary>
    bool FirstPersonInput(InputEvent e)
    {
        if (e is InputEventMouseMotion mm && MouseLook)
        {
            Look(-mm.Relative.X * LookSensitivity, -mm.Relative.Y * LookSensitivity * Mathf.RadToDeg(1f));
            return true;
        }
        if (e is InputEventMouseButton mb && mb.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown) return true;
        if (e.IsActionPressed("cam_free")) return true;
        return false;
    }
}
