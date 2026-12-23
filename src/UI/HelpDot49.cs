using System;
using Godot;
using Gnomeworks.Core;

namespace Gnomeworks.UI;

/// <summary>
/// 0.49: a small round "?" (the look of <see cref="WikiWindow.RoundButton"/>) that explains a panel. Pointing at it shows the
/// text as its tooltip; a click keeps the text open above it until the next click anywhere or Esc.
/// </summary>
public partial class HelpDot : Control
{
    const int Size0 = 26;
    readonly Button _button;
    readonly PanelContainer _open;
    readonly Label _label;
    string _text = "";

    public HelpDot()
    {
        Name = "Help";
        CustomMinimumSize = new Vector2(Size0, Size0);
        MouseFilter = MouseFilterEnum.Ignore;
        _button = WikiWindow.RoundButton("?", Size0, 13);
        _button.Pressed += () =>
        {
            AudioManager.Play(Sfx.UiClick);
            Show(!IsOpen);
        };
        AddChild(_button);
        _open = new PanelContainer { Name = "HelpText", TopLevel = true, Visible = false, MouseFilter = MouseFilterEnum.Stop };
        _open.AddThemeStyleboxOverride("panel", UiTheme.Shadowed(UiTheme.Box(UiTheme.Overlay with { A = 0.96f }, 7, UiTheme.AccentHover with { A = 0.7f }, 1, 14, 9), 8, 0.3f));
        AddChild(_open);
        _label = UiTheme.Label("", 14, UiTheme.Text);
        _open.AddChild(_label);
        VisibilityChanged += () =>
        {
            if (!IsVisibleInTree()) Show(false);
        };
    }

    /// <summary>One hint per line.</summary>
    public string Text
    {
        get => _text;
        set
        {
            if (_text == value) return;
            _text = value ?? "";
            _label.Text = _text;
            if (!IsOpen) _button.TooltipText = _text;
        }
    }

    /// <summary>The text stands open (tests).</summary>
    public bool IsOpen => _open.Visible;
    public Rect2 ButtonRect => _button.GetGlobalRect();
    public Rect2 TextRect => IsOpen ? _open.GetGlobalRect() : new Rect2();

    void Show(bool on)
    {
        if (_open.Visible == on) return;
        _open.Visible = on;
        _button.TooltipText = on ? "" : _text;
        if (on) Place();
    }

    /// <summary>Above the "?", its right edge flush with it, inside the screen.</summary>
    void Place()
    {
        _open.Size = _open.GetCombinedMinimumSize();
        var at = _button.GetGlobalRect();
        var room = GetViewportRect().Size;
        float x = Mathf.Clamp(at.End.X - _open.Size.X, 8f, Mathf.Max(8f, room.X - _open.Size.X - 8f));
        float y = Mathf.Max(8f, at.Position.Y - _open.Size.Y - 8f);
        var pos = new Vector2(x, y).Round();
        if (_open.GlobalPosition != pos) _open.GlobalPosition = pos;
    }

    public override void _Process(double delta)
    {
        if (IsOpen) Place(); // the panel slides and changes its width
    }

    public override void _Input(InputEvent e)
    {
        if (!IsOpen) return;
        if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right } && !ButtonRect.HasPoint(GetGlobalMousePosition())) Show(false);
        else if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape })
        {
            Show(false);
            GetViewport().SetInputAsHandled();
        }
    }
}
