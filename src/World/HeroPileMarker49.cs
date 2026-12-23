using Godot;
using Gnomeworks.UI;

namespace Gnomeworks.World;

/// <summary>0.49: marks the goods the own hero left behind when he was defeated: a name with the distance, visible through everything (HeroPileEvent).</summary>
public partial class HeroPileMarker : Node3D
{
    public const string Title = "Deine Sachen";
    WorldView _view;
    Label3D _label;
    double _timer;

    public double X { get; private set; }
    public double Z { get; private set; }
    /// <summary>The text shown (tests).</summary>
    public string Text => _label?.Text ?? "";

    public static HeroPileMarker For(WorldView view, double x, double z) => new() { Name = "HeroPileMarker", _view = view, X = x, Z = z };

    public void MoveTo(double x, double z) => (X, Z, _timer) = (x, z, 0);

    public override void _Ready()
    {
        _label = new Label3D
        {
            FontSize = 30, OutlineSize = 10, PixelSize = 0.0012f, FixedSize = true, NoDepthTest = true, Shaded = false,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, Modulate = new Color(1f, 0.86f, 0.45f), OutlineModulate = new Color(0.1f, 0.06f, 0.02f, 0.95f),
            RenderPriority = 7, OutlineRenderPriority = 6, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_label);
    }

    public override void _Process(double delta)
    {
        if (_view?.Generator == null) return;
        Position = new Vector3((float)(X - _view.OriginX), Mathf.Max(TileBuilder.SurfaceHeight(_view.Generator, X, Z), 0f) + 1.5f, (float)(Z - _view.OriginZ));
        if ((_timer -= delta) > 0 || _view.Player is not { } p) return;
        _timer = 0.25;
        _label.Visible = !p.Downed; // the text of the defeat stands there
        int metres = Mathf.RoundToInt((float)System.Math.Sqrt((p.WorldX - X) * (p.WorldX - X) + (p.WorldZ - Z) * (p.WorldZ - Z)));
        _label.Text = metres < 4 ? Title : $"{Title} ({metres} m)";
    }
}
