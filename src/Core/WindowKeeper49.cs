using System;
using System.Collections.Generic;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.Core;

/// <summary>
/// 0.49: everything between the game and the desktop. Fullscreen (option, F11, Alt+Enter), the monitor, size and place of the
/// window (kept in the settings), the mouse that stays in the window, and what happens while another program has the focus
/// (world stands still, no sound, fewer frames; the options "Im Hintergrund …"). Child of Main, before the UI, so the key
/// capture of the options sees its keys first. <see cref="Scripted"/> runs (tours, tests, benchmarks) change neither window,
/// mouse nor sound of the PC: they only keep the state.
/// </summary>
public partial class WindowKeeper : Node
{
    /// <summary>Seconds a new place of the window must stay before it is saved.</summary>
    const double SaveAfter = 1.5;

    /// <summary>An automated run: it keeps its window, hears everything and never waits for the focus.</summary>
    public static bool Scripted { get; set; }
    static WindowKeeper _me;

    /// <summary>Main: a game runs and takes the mouse (no menu over it).</summary>
    public Func<bool> Playing { get; set; }
    /// <summary>Main: a world is being loaded (full frame rate, also in the background).</summary>
    public Func<bool> Loading { get; set; }
    /// <summary>Main: the player is alone in the world.</summary>
    public Func<bool> Alone { get; set; }

    bool _background, _muted, _dirty;
    double _saveIn;
    Label _note;

    /// <summary>Another program has the focus (tests may set it in a scripted run).</summary>
    public bool Background
    {
        get => _background;
        set
        {
            if (_background == value) return;
            _background = value;
            Apply();
        }
    }

    /// <summary>The world stands still because the game is in the background.</summary>
    public bool Paused => BackgroundRules.Pauses(GameSettings.Current.BackgroundPause, _background, Alone?.Invoke() == true);
    /// <summary>The sound is off because of the background (tests).</summary>
    public bool Muted => _background && GameSettings.Current.BackgroundMute;
    /// <summary>The mouse may not leave the window now (tests).</summary>
    public bool HoldsMouse => MouseHoldRules.Holds(GameSettings.Current.MouseHold, GameSettings.Current.Fullscreen, Playing?.Invoke() == true, !_background);
    /// <summary>The note "Angehalten" is on screen (tests).</summary>
    public bool NoteShown => _note?.Visible == true;

    static bool HasWindow => DisplayServer.GetName() != "headless";
    /// <summary>Wayland places windows itself.</summary>
    static bool MayPlace => DisplayServer.GetName() != "Wayland";

    public override void _EnterTree()
    {
        // Test copies (tools/test_window.cfg): Godot opens every window at least partly on a screen, so move it out here.
        if (ProjectSettings.HasSetting("gnomeworks/test_window") && HasWindow && MayPlace) DisplayServer.WindowSetPosition(new Vector2I(3000, 6000));
    }

    public override void _Ready()
    {
        _me = this;
        var layer = new CanvasLayer { Layer = 20 };
        AddChild(layer);
        _note = new Label
        {
            Text = "Angehalten, solange ein anderes Fenster aktiv ist\nAbschalten: Einstellungen, Seite „Grafik & Leistung“, „Im Hintergrund anhalten“", Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _note.AddThemeFontOverride("font", UI.UiTheme.Bold);
        _note.AddThemeFontSizeOverride("font_size", 20);
        _note.AddThemeStyleboxOverride("normal", UI.UiTheme.Box(UI.UiTheme.Panel, 8, new Color(1, 1, 1, 0.12f), 1, 20, 12));
        _note.SetAnchorsPreset(Control.LayoutPreset.Center);
        _note.GrowHorizontal = _note.GrowVertical = Control.GrowDirection.Both;
        layer.AddChild(_note);
        GameSettings.Changed += Apply;
    }

    public override void _ExitTree()
    {
        GameSettings.Changed -= Apply;
        if (_dirty) GameSettings.Current.Save();
        if (_me == this) _me = null;
    }

    public override void _Notification(int what)
    {
        if (Scripted) return;
        if (what == NotificationApplicationFocusOut) Background = true;
        else if (what == NotificationApplicationFocusIn) Background = false;
    }

    // ---------------------------------------------------------------- background, mouse

    void Apply()
    {
        ApplyFps(GameSettings.Current);
        bool mute = Muted;
        if (mute == _muted && !mute) return;
        _muted = mute;
        if (Scripted) return;
        int master = AudioServer.GetBusIndex(AudioManager.BusMaster);
        if (mute) AudioServer.SetBusMute(master, true); // again after every change of the volumes
        else AudioManager.SetBusVolume(AudioManager.BusMaster, GameSettings.Current.MasterVolume);
    }

    /// <summary>The frame rate cap of now: the player's limit, in the background at most BackgroundRules.Fps.</summary>
    public static void ApplyFps(GameSettings s)
    {
        int fps = BackgroundRules.MaxFps(s.LimitFps ? s.FpsLimit : 0, s.BackgroundSlow, _me?._background == true, _me?.Loading?.Invoke() == true);
        if (Engine.MaxFps != fps) Engine.MaxFps = fps;
    }

    public override void _Process(double delta)
    {
        if (_background) ApplyFps(GameSettings.Current); // a world may start or finish loading meanwhile
        bool note = Paused && Playing?.Invoke() == true;
        if (_note.Visible != note) _note.Visible = note;
        if (Scripted || !HasWindow) return;
        if (Input.MouseMode is Input.MouseModeEnum.Visible or Input.MouseModeEnum.Confined) // first person captures it (CaveFirstPerson)
        {
            var mode = HoldsMouse ? Input.MouseModeEnum.Confined : Input.MouseModeEnum.Visible;
            if (Input.MouseMode != mode) Input.MouseMode = mode;
        }
        Remember(delta);
    }

    // ---------------------------------------------------------------- keys

    public override void _Input(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } k) return;
        bool altEnter = k.AltPressed && !k.CtrlPressed && k.Keycode is (Key.Enter or Key.KpEnter);
        bool key = e.IsActionPressed("toggle_fullscreen") && !(UI.TextFocus.Typing && k.Unicode >= ' '); // a letter bound to it stays a letter in text fields
        if (!altEnter && !key) return;
        Toggle();
        GetViewport().SetInputAsHandled();
    }

    /// <summary>Fullscreen on or off, kept in the settings.</summary>
    public static void Toggle()
    {
        var s = GameSettings.Current;
        s.Fullscreen = !s.Fullscreen;
        s.Apply();
        s.Save();
    }

    // ---------------------------------------------------------------- window

    static bool IsFull(DisplayServer.WindowMode m) => m is DisplayServer.WindowMode.Fullscreen or DisplayServer.WindowMode.ExclusiveFullscreen;

    static DesktopArea AreaOf(int screen)
    {
        var r = DisplayServer.ScreenGetUsableRect(screen);
        return new DesktopArea(r.Position.X, r.Position.Y, r.Size.X, r.Size.Y);
    }

    /// <summary>Usable areas of the monitors, in the order of the system.</summary>
    public static List<DesktopArea> Monitors()
    {
        var list = new List<DesktopArea>();
        for (int i = 0; HasWindow && i < DisplayServer.GetScreenCount(); i++) list.Add(AreaOf(i));
        return list;
    }

    /// <summary>The window stands as the settings say; false until the first call (start of the game).</summary>
    static bool _placed;

    /// <summary>Fullscreen or window as the settings say (GameSettings.Apply); the first call also puts the window back in its place.</summary>
    public static void ApplyMode(GameSettings s)
    {
        if (Scripted || !HasWindow) return;
        var mode = DisplayServer.WindowGetMode();
        bool full = IsFull(mode), first = !_placed;
        _placed = true;
        if (s.Fullscreen)
        {
            if (full) return;
            if (first && s.Monitor >= 0 && s.Monitor < DisplayServer.GetScreenCount() && MayPlace) DisplayServer.WindowSetCurrentScreen(s.Monitor);
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Fullscreen);
        }
        else if (full || first) Restore(s);
    }

    /// <summary>A window at its last place, or in the middle of the monitor.</summary>
    static void Restore(GameSettings s)
    {
        if (IsFull(DisplayServer.WindowGetMode())) DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
        int screen = s.Monitor >= 0 ? s.Monitor : DisplayServer.WindowGetCurrentScreen();
        var at = WindowRules.Place(s.Window, Monitors(), screen, UI.UiScale.MinWindowSize.X, UI.UiScale.MinWindowSize.Y);
        DisplayServer.WindowSetSize(new Vector2I(at.Width, at.Height));
        if (MayPlace) DisplayServer.WindowSetPosition(new Vector2I(at.X, at.Y));
        if (s.Window?.Maximized == true) DisplayServer.WindowSetMode(DisplayServer.WindowMode.Maximized);
    }

    /// <summary>Option "Bildschirm": the game moves to that monitor, a window into its middle.</summary>
    public static void MoveTo(int screen)
    {
        var s = GameSettings.Current;
        s.Monitor = screen;
        if (s.Window != null) s.Window = new WindowPlace { Width = s.Window.Width, Height = s.Window.Height, X = int.MinValue / 2, Y = int.MinValue / 2 }; // the size stays, the place is new
        if (Scripted || !HasWindow || !MayPlace || screen >= DisplayServer.GetScreenCount()) return;
        if (IsFull(DisplayServer.WindowGetMode()))
        {
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
            DisplayServer.WindowSetCurrentScreen(screen);
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Fullscreen);
        }
        else Restore(s);
    }

    /// <summary>Keeps monitor, size and place of the window; written once it stands still.</summary>
    void Remember(double delta)
    {
        var s = GameSettings.Current;
        var mode = DisplayServer.WindowGetMode();
        if (mode == DisplayServer.WindowMode.Minimized) return;
        bool changed = false;
        int screen = DisplayServer.WindowGetCurrentScreen();
        if (screen >= 0 && s.Monitor != screen)
        {
            s.Monitor = screen;
            changed = true;
        }
        if (!IsFull(mode) && !s.Fullscreen)
        {
            bool max = mode == DisplayServer.WindowMode.Maximized;
            var size = DisplayServer.WindowGetSize();
            var at = DisplayServer.WindowGetPosition();
            var w = s.Window;
            // Maximized: the size and place before it stay for the way back.
            if (max ? w is not { Maximized: true } : w == null || w.Maximized || w.X != at.X || w.Y != at.Y || w.Width != size.X || w.Height != size.Y)
            {
                s.Window = max && w != null ? new WindowPlace { X = w.X, Y = w.Y, Width = w.Width, Height = w.Height, Maximized = true }
                    : new WindowPlace { X = at.X, Y = at.Y, Width = size.X, Height = size.Y, Maximized = max };
                changed = true;
            }
        }
        if (changed)
        {
            _dirty = true;
            _saveIn = SaveAfter;
        }
        if (!_dirty || (_saveIn -= delta) > 0) return;
        _dirty = false;
        s.Save();
    }
}
