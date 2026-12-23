using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>0.49: the pose of the dodge roll on a figure: once over the shoulders forward, tucked in the middle (own and other heroes).</summary>
public static class RollPose
{
    /// <summary>Applies the pose at time <paramref name="t"/> of the roll; past its end the model stands upright again.</summary>
    public static void Apply(Node3D model, float yaw, float t, float height)
    {
        float k = Mathf.Clamp(t / DodgeRules.Seconds, 0f, 1f);
        if (k >= 1f)
        {
            Reset(model, yaw);
            return;
        }
        float turn = -Mathf.Tau * Mathf.SmoothStep(0f, 1f, k);
        float tuck = 1f - 0.35f * Mathf.Sin(Mathf.Pi * k);
        float pivot = height * 0.5f * tuck;
        var forward = new Vector3(-Mathf.Sin(yaw), 0f, -Mathf.Cos(yaw));
        model.Rotation = new Vector3(turn, yaw, 0f);
        model.Scale = new Vector3(1f, tuck, 1f);
        model.Position = Vector3.Up * (pivot - pivot * Mathf.Cos(turn)) + forward * (pivot * Mathf.Sin(turn));
    }

    public static void Reset(Node3D model, float yaw)
    {
        model.Rotation = new Vector3(0f, yaw, 0f);
        model.Scale = Vector3.One;
        model.Position = Vector3.Zero;
    }
}
