using Godot;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// The card of the thing the player clicked with the left button (PlayerCharacter.InspectAt): name and facts, standing
/// above the thing in the world. It closes with a click elsewhere, Esc, or when the thing is gone.
/// </summary>
public partial class InfoCard : PanelContainer
{
    readonly Label _title, _facts;
    double _refresh;
    (string Title, string Facts, double X, double Z, float Height)? _shown;

    public WorldView World { get; set; }
    /// <summary>The text of the open card, "" = closed (tests).</summary>
    public string Text => Visible ? $"{_title.Text}\n{_facts.Text}".TrimEnd() : "";

    public InfoCard()
    {
        Name = "InfoCard";
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
        AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Overlay with { A = 0.92f }, 7, UiTheme.AccentHover with { A = 0.7f }, 1, 12, 7), 8, 0.3f));
        var box = UiTheme.VBox(1);
        box.MouseFilter = MouseFilterEnum.Ignore;
        AddChild(box);
        _title = UiTheme.Label("", 16, UiTheme.Text, bold: true);
        _facts = UiTheme.Label("", 14, UiTheme.TextDim);
        foreach (var l in new[] { _title, _facts })
        {
            l.MouseFilter = MouseFilterEnum.Ignore;
            box.AddChild(l);
        }
    }

    public override void _Process(double delta)
    {
        var p = World != null && IsInstanceValid(World) ? World.Player : null;
        if (p == null || !IsInstanceValid(p) || p.InspectKey == null || !p.InputEnabled || p.InBuildMode || p.InCave)
        {
            Visible = false;
            _refresh = 0;
            return;
        }
        if ((_refresh -= delta) <= 0 || !Visible)
        {
            _refresh = 0.2;
            _shown = p.Inspected();
            if (_shown is { } now)
            {
                _title.Text = now.Title;
                _facts.Text = InteractionPanel.Lines(now.Facts);
                _facts.Visible = _facts.Text.Length > 0;
            }
        }
        if (_shown is not { } at || World.Rig?.Camera is not { } cam)
        {
            Visible = false;
            return;
        }
        var point = new Vector3((float)(at.X - World.OriginX), Mathf.Max(p.GroundAt(at.X, at.Z), 0f) + at.Height, (float)(at.Z - World.OriginZ));
        Visible = !cam.IsPositionBehind(point);
        if (!Visible) return;
        Size = GetCombinedMinimumSize();
        var room = GetViewportRect().Size;
        var pos = cam.UnprojectPosition(point) - new Vector2(Size.X * 0.5f, Size.Y + 6f);
        GlobalPosition = new Vector2(Mathf.Clamp(pos.X, 8f, Mathf.Max(8f, room.X - Size.X - 8f)), Mathf.Clamp(pos.Y, 8f, Mathf.Max(8f, room.Y - Size.Y - 8f))).Round();
    }
}
