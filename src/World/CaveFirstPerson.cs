using System;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// 0.31, mandatory since 0.34: caves and dungeons in first person. While the hero is in a cave (and not knocked down) the
/// camera sits at the hero's eyes (CameraRig.FirstPerson), the hero's own figure is hidden (other players see it
/// normally), the cave gets a ceiling (CaveView.Ceiling) and the mouse is captured for looking around
/// (GameSettings.MouseSensitivity). Every click then aims at the crosshair in the middle of the screen (attack an enemy,
/// use the exit or the chest or a bag within reach; 0.39: farther away only a hint, no walk by a click), WASD walks along the view. The mouse is freed while a window is
/// open, the game is paused or Alt is held. Leaving the cave returns to the normal camera. No key and no option switch it
/// (the 0.31 option "Höhlen in Ich-Perspektive" and key X are gone; old settings files just keep an ignored field).
/// </summary>
public partial class CaveFirstPerson : Node
{
    public const string TextEnter = "Ich-Perspektive: Bewegungstasten = laufen, Maus = umsehen, Linksklick = angreifen, in Reichweite benutzen und aufheben, Alt = Mauszeiger frei";
    /// <summary>Look speed in radians per pixel at MouseSensitivity 1.0 (0.34: 80 % of the 0.31 speed).</summary>
    public const float BaseLookSensitivity = 0.0032f * 0.8f;

    WorldView _view;
    CaveView _caves;
    bool _captured, _aimSet;
    int _lastCave = -1;

    /// <summary>Main: a window or menu needs the mouse (no capture then).</summary>
    public Func<bool> UiBlocking { get; set; }
    /// <summary>A short message for the player (feed).</summary>
    public Action<string, bool> Notice { get; set; }
    /// <summary>True while the first-person view is on (tests, HUD, the hotbar).</summary>
    public bool Active { get; private set; }
    /// <summary>Scripted runs (tour, MP tests): no mouse capture and the script aims itself (no crosshair aim override).</summary>
    public bool Scripted { get; set; }
    /// <summary>The mouse would be captured now (first person, no window, no Alt); tests check it in scripted runs.</summary>
    public bool WantsCapture { get; private set; }
    /// <summary>The mouse is captured now.</summary>
    public bool Captured => _captured;

    public static CaveFirstPerson For(WorldView view, CaveView caves) => new() { Name = "CaveFirstPerson", _view = view, _caves = caves };

    /// <summary>Mouse look speed for a sensitivity factor (GameSettings.MouseSensitivity; clamped to 0.1–5).</summary>
    public static float LookSpeed(float factor) =>
        BaseLookSensitivity * (float.IsFinite(factor) && factor > 0f ? Math.Clamp(factor, 0.1f, 5f) : 1f);

    /// <summary>0.40: footsteps of the heroes in the cave.</summary>
    public CaveFootsteps Footsteps { get; private set; }

    public override void _Ready()
    {
        Footsteps = CaveFootsteps.For(_view, this);
        AddChild(Footsteps);
    }

    public override void _Input(InputEvent e)
    {
        // Captured mouse: every click aims at the crosshair (the middle of the screen), for the hero, the units and the caves.
        if (_forwarding || !(_captured || AimTest) || e is not InputEventMouseButton mb) return;
        var centre = Centre();
        if (mb.Position.DistanceSquaredTo(centre) < 1f) return;
        var copy = (InputEventMouseButton)mb.Duplicate();
        copy.Position = centre;
        copy.GlobalPosition = centre;
        GetViewport().SetInputAsHandled();
        // 0.38.1: the position is already in UI units (local). Without inLocalCoords the viewport divides it by the UI
        // scale again, so with a scale other than 1 the copy never hit the centre, was pushed again and again and the
        // game died of a stack overflow. _forwarding makes a loop impossible whatever the coordinates are.
        _forwarding = true;
        try
        {
            GetViewport().PushInput(copy, true);
        }
        finally
        {
            _forwarding = false;
        }
        ClicksForwarded++;
    }

    bool _forwarding;
    /// <summary>Test hook (0.38.1): aim clicks at the crosshair as with a captured mouse, also in scripted runs.</summary>
    public bool AimTest { get; set; }
    /// <summary>Clicks sent on to the crosshair so far (tests).</summary>
    public int ClicksForwarded { get; private set; }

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
            if (cave >= 0 && _lastCave < 0) Notice?.Invoke(TextEnter, false);
            _lastCave = cave;
        }
        bool want = cave >= 0 && !p.Downed;
        if (want != Active)
        {
            Active = want;
            rig.SetFirstPerson(want);
            _caves.Ceiling = want;
            if (p.GetNodeOrNull<Node3D>("Model") is { } model) model.Visible = !want;
            if (want) rig.Look(p.Facing - rig.Yaw, 0f); // look where the hero looks
        }
        WantsCapture = Active && UiBlocking?.Invoke() != true && !Input.IsKeyPressed(Key.Alt) && _view.InputEnabled;
        bool capture = WantsCapture && !Scripted;
        if (capture != _captured)
        {
            _captured = capture;
            Input.MouseMode = capture ? Input.MouseModeEnum.Captured : Input.MouseModeEnum.Visible;
        }
        rig.MouseLook = _captured;
        rig.LookSensitivity = LookSpeed(GameSettings.Current.MouseSensitivity); // 0.34
        // The hover (what the crosshair points at) and clicks of the hero use the middle of the screen.
        if (Active && !Scripted)
        {
            p.AimOverride = Centre();
            _aimSet = true;
        }
        else if (_aimSet)
        {
            p.AimOverride = null;
            _aimSet = false;
        }
        if (Active && p.GroundSpeed < 0.3f && !p.HasTarget && !p.IsAttacking) p.Facing = rig.Yaw; // the figure turns with the view (other players see it)
    }

    public override void _ExitTree()
    {
        if (_captured) Input.MouseMode = Input.MouseModeEnum.Visible;
        _captured = false;
        if (_view?.Rig != null && IsInstanceValid(_view.Rig)) _view.Rig.SetFirstPerson(false);
        if (_aimSet && _view?.Player != null && IsInstanceValid(_view.Player)) _view.Player.AimOverride = null;
    }
}
