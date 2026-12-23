using Godot;
using Gnomeworks.Game;
using Gnomeworks.UI;

namespace Gnomeworks.World;

/// <summary>
/// 0.49: a name floating in the world stays readable: whatever the distance, its text is between
/// <see cref="HudLayoutRules.LabelMin"/> and <see cref="HudLayoutRules.LabelMax"/> UI units high (it used to shrink to a few
/// pixels or fill half the screen), and it is hidden beyond a range from the camera. Child node of the <see cref="Label3D"/> it
/// looks after (<see cref="Limit"/>).
/// </summary>
public partial class WorldLabel : Node
{
    /// <summary>Metres from the camera beyond which names are hidden (the map shows them).</summary>
    public const float DefaultRange = 200f;

    Label3D _label;
    float _natural;

    public static Label3D Limit(Label3D label, float range = DefaultRange)
    {
        if (range > 0)
        {
            label.VisibilityRangeEnd = range;
            label.VisibilityRangeEndMargin = range * 0.1f;
            label.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Self;
        }
        label.AddChild(new WorldLabel { Name = "Size", _label = label, _natural = label.PixelSize });
        return label;
    }

    public override void _Process(double delta)
    {
        if (!_label.IsVisibleInTree() || _label.GetViewport()?.GetCamera3D() is not { } cam) return;
        float unit = UnitsPerMetre(cam, _label.GlobalPosition);
        if (unit <= 0) return; // behind the camera
        float want = _natural * HudLayoutRules.LabelScale(_label.FontSize * _natural, unit);
        if (Mathf.Abs(want / _label.PixelSize - 1f) > 0.03f) _label.PixelSize = want; // small steps only: every change rebuilds the text
    }

    /// <summary>UI units one metre has on the screen at <paramref name="at"/>; 0 behind the camera.</summary>
    public static float UnitsPerMetre(Camera3D cam, Vector3 at)
    {
        float depth = (at - cam.GlobalPosition).Dot(-cam.GlobalBasis.Z);
        return depth <= 0.2f ? 0f : cam.GetViewport().GetVisibleRect().Size.Y / (2f * depth * Mathf.Tan(Mathf.DegToRad(cam.Fov) * 0.5f));
    }

    /// <summary>Height of a label's text on the screen in UI units (tests).</summary>
    public static float ShownHeight(Label3D label, Camera3D cam) => label.FontSize * label.PixelSize * UnitsPerMetre(cam, label.GlobalPosition);
}
