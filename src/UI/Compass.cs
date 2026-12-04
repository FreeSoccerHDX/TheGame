using Godot;

namespace ModularSandbox.UI;

/// <summary>Small compass: the red needle points north (−Z) relative to the camera yaw.</summary>
public partial class Compass : Control
{
    float _yaw = float.NaN;

    public void SetYaw(float yaw)
    {
        if (Mathf.Abs(yaw - _yaw) < 0.001f) return;
        _yaw = yaw;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var c = Size / 2f;
        float r = Mathf.Min(c.X, c.Y) - 2f;
        DrawCircle(c, r, new Color(0.04f, 0.08f, 0.11f, 0.78f));
        DrawArc(c, r, 0f, Mathf.Tau, 48, new Color(1, 1, 1, 0.18f), 1.5f, true);

        // At yaw 0 the camera looks north, so north is up on screen; turning the camera turns the needle.
        // North on screen = (sin yaw, −cos yaw) for the rig's camera orientation.
        float a = float.IsNaN(_yaw) ? 0f : _yaw;
        var dir = new Vector2(Mathf.Sin(a), -Mathf.Cos(a));
        var side = new Vector2(-dir.Y, dir.X);
        DrawColoredPolygon(new[] { c + dir * (r - 16), c + side * 6, c - side * 6 }, new Color(0.86f, 0.3f, 0.27f));
        DrawColoredPolygon(new[] { c - dir * (r - 16), c - side * 6, c + side * 6 }, new Color(0.85f, 0.88f, 0.9f));
        var labelPos = c + dir * (r - 8) + new Vector2(-4.5f, 5f);
        DrawString(ThemeDB.FallbackFont, labelPos, "N", HorizontalAlignment.Left, -1, 13, UiTheme.Text);
    }
}
