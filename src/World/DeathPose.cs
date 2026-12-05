using Godot;

namespace ModularSandbox.World;

/// <summary>
/// 0.14: the fall of a dying worker or a defeated hero, as a function of the seconds since death: a short stagger
/// forwards, the fall backwards (tilt around the model's X axis, 0 = upright, 90° = on the back) with a little
/// bounce, lying still, and for workers a slow sinking into the ground at the end (then the model is removed).
/// </summary>
public static class DeathPose
{
    public const float StaggerEnd = 0.3f, FallEnd = 0.85f, BounceEnd = 1.05f;
    /// <summary>Workers lie until SinkStart, then sink and fade until SinkEnd (the model is freed then).</summary>
    public const float SinkStart = 3.6f, SinkEnd = 4.8f;

    /// <summary>Tilt (radians, backwards positive), height offset of the model (m) and opacity 0..1 at <paramref name="t"/>.</summary>
    public static (float Tilt, float Lift, float Alpha) At(float t, bool sink)
    {
        float deg, lift = 0f, alpha = 1f;
        if (t < StaggerEnd)
        {
            float k = t / StaggerEnd;
            deg = -10f * Mathf.Sin(k * Mathf.Pi * 0.5f);
        }
        else if (t < FallEnd)
        {
            float k = (t - StaggerEnd) / (FallEnd - StaggerEnd);
            deg = -10f + 98f * k * k;
            lift = 0.12f * k;
        }
        else if (t < BounceEnd)
        {
            float k = (t - FallEnd) / (BounceEnd - FallEnd);
            deg = 88f - 7f * Mathf.Sin(k * Mathf.Pi);
            lift = 0.12f;
        }
        else
        {
            deg = 88f;
            lift = 0.12f;
        }
        if (sink && t > SinkStart)
        {
            float k = Mathf.Clamp((t - SinkStart) / (SinkEnd - SinkStart), 0f, 1f);
            lift -= 0.5f * k;
            alpha = 1f - k;
        }
        return (Mathf.DegToRad(deg), lift, alpha);
    }

    /// <summary>Sets the transparency of every mesh under <paramref name="node"/> (fading out).</summary>
    public static void Fade(Node node, float alpha)
    {
        if (node is GeometryInstance3D g) g.Transparency = 1f - Mathf.Clamp(alpha, 0f, 1f);
        foreach (var c in node.GetChildren()) Fade(c, alpha);
    }
}
