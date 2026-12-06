using System;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// 0.31: caves and dungeons in first person. While the hero is in a cave and the view is on (option "Höhlen in
/// Ich-Perspektive", default off; the key "cave_view" (X) switches it inside a cave), the camera sits at the hero's
/// eyes (CameraRig.FirstPerson), the hero's figure is hidden, the cave gets a ceiling (CaveView.Ceiling) and the mouse
/// is captured for looking around. Every click then aims at the crosshair in the middle of the screen (attack an enemy,
/// use the exit or the chest, walk with a right click), WASD walks along the view. The mouse is freed while a window is
/// open, the game is paused or Alt is held. Leaving the cave returns to the normal camera.
/// </summary>
public partial class CaveFirstPerson : Node
{
    public const string TextOn = "Ich-Perspektive (X: zurück zur normalen Kamera, Alt: Mauszeiger)";
    public const string TextOff = "Normale Kamera (X: Ich-Perspektive)";
    public const string TextOnlyInCaves = "Die Ich-Perspektive gibt es nur in Höhlen";

    WorldView _view;
    CaveView _caves;
    bool _toggled, _captured, _aimSet;
    int _lastCave = -1;

    /// <summary>Main: a window or menu needs the mouse (no capture then).</summary>
    public Func<bool> UiBlocking { get; set; }
    /// <summary>A short message for the player (feed).</summary>
    public Action<string, bool> Notice { get; set; }
    /// <summary>True while the first-person view is on (tests, HUD).</summary>
    public bool Active { get; private set; }
    /// <summary>Tests: no mouse capture (a headless or hidden window).</summary>
    public bool NoCapture { get; set; }

    public static CaveFirstPerson For(WorldView view, CaveView caves) => new() { Name = "CaveFirstPerson", _view = view, _caves = caves };

    /// <summary>Switches the view inside a cave (the key; tests). False outside a cave.</summary>
    public bool Toggle()
    {
        if (_caves == null || _caves.HeroCave < 0)
        {
            Notice?.Invoke(TextOnlyInCaves, true);
            return false;
        }
        _toggled = !_toggled;
        Update();
        Notice?.Invoke(Active ? TextOn : TextOff, false);
        return true;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (_view?.InputEnabled != true || !e.IsActionPressed("cave_view") || e.IsEcho()) return;
        Toggle();
        GetViewport().SetInputAsHandled();
    }

    public override void _Input(InputEvent e)
    {
        // Captured mouse: every click aims at the crosshair (the middle of the screen), for the hero, the units and the caves.
        if (!_captured || e is not InputEventMouseButton mb) return;
        var centre = Centre();
        if (mb.Position.DistanceSquaredTo(centre) < 1f) return;
        var copy = (InputEventMouseButton)mb.Duplicate();
        copy.Position = centre;
        copy.GlobalPosition = centre;
        GetViewport().SetInputAsHandled();
        GetViewport().PushInput(copy);
    }

    Vector2 Centre() => GetViewport().GetVisibleRect().Size * 0.5f;

    public override void _Process(double delta) => Update();

    void Update()
    {
        var rig = _view?.Rig;
        var p = _view?.Player;
        if (rig == null || p == null || _caves == null)
        {
            Active = false;
            return;
        }
        int cave = _caves.HeroCave;
        if (cave != _lastCave)
        {
            _lastCave = cave;
            _toggled = false; // every cave visit starts with the option's choice
        }
        bool want = cave >= 0 && !p.Downed && (GameSettings.Current.CaveFirstPerson ^ _toggled);
        if (want != Active)
        {
            Active = want;
            rig.SetFirstPerson(want);
            _caves.Ceiling = want;
            if (p.GetNodeOrNull<Node3D>("Model") is { } model) model.Visible = !want;
            if (want) rig.Look(p.Facing - rig.Yaw, 0f); // look where the hero looks
        }
        bool capture = Active && !NoCapture && UiBlocking?.Invoke() != true && !Input.IsKeyPressed(Key.Alt) && _view.InputEnabled;
        if (capture != _captured)
        {
            _captured = capture;
            Input.MouseMode = capture ? Input.MouseModeEnum.Captured : Input.MouseModeEnum.Visible;
        }
        rig.MouseLook = _captured;
        // The hover (what the crosshair points at) and clicks of the hero use the middle of the screen.
        if (Active)
        {
            p.AimOverride = Centre();
            _aimSet = true;
            if (p.GroundSpeed < 0.3f && !p.HasTarget) p.Facing = rig.Yaw; // the figure turns with the view (other players see it)
        }
        else if (_aimSet)
        {
            p.AimOverride = null;
            _aimSet = false;
        }
    }

    public override void _ExitTree()
    {
        if (_captured) Input.MouseMode = Input.MouseModeEnum.Visible;
        _captured = false;
        if (_view?.Rig != null && IsInstanceValid(_view.Rig)) _view.Rig.SetFirstPerson(false);
        if (_aimSet && _view?.Player != null && IsInstanceValid(_view.Player)) _view.Player.AimOverride = null;
    }
}
