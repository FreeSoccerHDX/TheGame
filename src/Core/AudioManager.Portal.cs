using Godot;

namespace ModularSandbox.Core;

// 0.40: sounds that belong to a node and can be ended early (the warm-up of a portal, World/PortalFx.cs); the pooled voices of
// PlayAt cannot be stopped one by one.
public partial class AudioManager
{
    /// <summary>Starts a positional sound as a child of <paramref name="parent"/> (same mix and fall-off as PlayAt); null = not loaded or too far to hear.</summary>
    public static AudioStreamPlayer3D Emit(Node3D parent, string id, Vector3 at, float volumeDb = 0f)
    {
        var m = Instance;
        if (m == null || parent == null || !parent.IsInsideTree() || !m._sounds.TryGetValue(id, out var set) || set.Streams.Length == 0) return null;
        if (m.Culled(parent.ToGlobal(at))) return null;
        var p = new AudioStreamPlayer3D
        {
            Bus = BusSfx, Stream = m.Pick(set), Position = at, VolumeDb = set.Db + volumeDb, UnitSize = UnitSize, MaxDb = 0f, MaxDistance = 500f,
            AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance, AttenuationFilterCutoffHz = 6000f, AttenuationFilterDb = -12f,
            DopplerTracking = AudioStreamPlayer3D.DopplerTrackingEnum.Disabled,
        };
        parent.AddChild(p);
        p.Play();
        m._lastStartMsec = Time.GetTicksMsec();
        return p;
    }

    /// <summary>Fades a sound of <see cref="Emit"/> out and frees it.</summary>
    public static void Hush(AudioStreamPlayer3D p, float seconds)
    {
        if (p == null || !GodotObject.IsInstanceValid(p) || !p.IsInsideTree()) return;
        var tween = p.CreateTween();
        tween.TweenProperty(p, "volume_db", -50f, seconds);
        tween.TweenCallback(Callable.From(p.QueueFree));
    }
}
