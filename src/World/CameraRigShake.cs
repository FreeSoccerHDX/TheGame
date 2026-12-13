using Godot;

namespace ModularSandbox.World;

// 0.40: a slight shake of the first-person view from heavy steps and blows nearby (the cave troll). Only the place of
// the eyes moves by a few centimetres, never the direction: aiming stays exact.
public partial class CameraRig
{
    const float ShakeSeconds = 0.35f;
    float _shake, _shakeTime;

    /// <summary>Strength of the running shake in metres (0 = none) (tests).</summary>
    public float ShakeNow => _shake;

    /// <summary>Something heavy hit the ground at a place: shakes by up to <paramref name="strength"/> metres, fading to nothing at <paramref name="radius"/> metres.</summary>
    public void Shake(Vector3 at, float strength, float radius)
    {
        if (!FirstPerson || Camera == null) return;
        float s = strength * Mathf.Clamp(1f - at.DistanceTo(Camera.GlobalPosition) / radius, 0f, 1f);
        if (s <= _shake) return;
        _shake = s;
        _shakeTime = 0f;
    }

    /// <summary>The offset of this frame.</summary>
    Vector3 ShakeOffset(float dt)
    {
        if (_shake <= 0f) return Vector3.Zero;
        _shakeTime += dt;
        _shake *= Mathf.Exp(-dt * 3f / ShakeSeconds);
        if (_shake < 0.0005f) _shake = 0f;
        return new Vector3(Mathf.Sin(_shakeTime * 47f) * 0.4f, -Mathf.Cos(_shakeTime * 38f), 0f) * _shake;
    }
}
