using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.39 crash log in the game flow (src/Core/CrashLog.cs): the marker starts with the game, every way out ends it
// (QuitWhenSaved, the updater, _ExitTree), the menu shows the dialog about an earlier crash.
// Test hooks: --crash-dir=DIR uses another folder (and switches the crash log on in scripted runs), --crash-logs=DIR the log files of another folder;
// --simulate-crash=kill|overflow|exception|native lets the game die three seconds after the start;
// --crash-wait quits normally once the check at the start is done.
public partial class Main
{
    CrashDialog _crashDialog;
    State _crumbState;
    bool _crumbCave;

    void SetupCrashLog(Control root)
    {
        DisplayDriver.Configure(_args); // 0.42
        CrashLog.Begin(_args);
        _crashDialog = new CrashDialog();
        root.AddChild(_crashDialog);
        root.MoveChild(_crashDialog, _loading.GetIndex()); // over the menu, below the loading screen
        _crashDialog.Closed += () =>
        {
            if (_state == State.Menu && _menu.Visible) _menu.FocusFirst();
        };
        if (!CrashLog.Active) return;
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new CrashCrumbs { Name = "CrashCrumbs" });
        var check = CheckEarlierCrash(CrashLog.Folder, _args.Get("crash-logs") ?? CrashLog.LogFolder());
        if (_args.Get("simulate-crash") is { Length: > 0 } how) _ = SimulateCrash(how);
        if (_args.Has("crash-wait")) _ = QuitAfterCheck(check);
    }

    /// <summary>--crash-wait: quits normally when the check is done (tests).</summary>
    async Task QuitAfterCheck(Task<List<CrashReport>> check)
    {
        while (!check.IsCompleted) await Frames(5);
        GD.Print($"[crash] check done: {check.Result.Count} report(s), dialog open {_crashDialog.IsOpen}");
        await Frames(30);
        QuitWhenSaved();
    }

    /// <summary>Looks for crashed runs in the background and shows the newest one in the menu.</summary>
    async Task<List<CrashReport>> CheckEarlierCrash(string folder, string logs)
    {
        var reports = await Task.Run(() => CrashLog.CheckEarlier(folder, logs));
        for (int i = 0; i < 20 && reports.Count == 0 && CrashLog.MaybeDying; i++) // up to five minutes
        {
            await ToSignal(GetTree().CreateTimer(15), SceneTreeTimer.SignalName.Timeout);
            reports = await Task.Run(() => CrashLog.CheckEarlier(folder, logs));
        }
        if (reports.Count == 0) return reports;
        // Not over a game: whoever was faster than the check sees it when he is back in the menu.
        while (_state != State.Menu || _overlay.IsOpen) await Frames(10);
        _crashDialog.Open(reports[0], reports.Count);
        return reports;
    }

    /// <summary>Every frame: a sign of life once a second; at once when the scene or the cave changes.</summary>
    void TickCrashLog(double delta)
    {
        if (!CrashLog.Active) return;
        bool cave = _world?.Player?.InCave == true;
        if (_state != _crumbState || cave != _crumbCave)
        {
            _crumbState = _state;
            _crumbCave = cave;
            CrashLog.BeatNow();
        }
        CrashLog.Tick(delta, FillCrashInfo);
    }

    void FillCrashInfo(SessionInfo info)
    {
        info.Scene = _state switch
        {
            State.Menu => "Hauptmenü",
            State.Loading => "Laden",
            State.Playing => "Spiel",
            State.Paused => "Pause",
            _ => "Server",
        };
        bool game = _state is State.Playing or State.Paused || _state == State.Loading && !PreparingWorld;
        info.World = game ? _worldName : "";
        info.Net = !game ? "" : _net == NetMode.Host ? "Mehrspieler (Host)" : _net == NetMode.Client ? "Mehrspieler (Gast)" : "Einzelspieler";
        var p = game ? _world?.Player : null;
        info.X = p?.WorldX;
        info.Z = p?.WorldZ;
        info.InCave = p?.InCave == true;
        info.UiScale = GetWindow().ContentScaleFactor;
        info.Window = $"{GetWindow().Size.X} × {GetWindow().Size.Y}";
    }

    async Task SimulateCrash(string how)
    {
        await ToSignal(GetTree().CreateTimer(3), SceneTreeTimer.SignalName.Timeout);
        CrashLog.Action("simulated crash", how);
        GD.Print($"[crash] simulated crash: {how}");
        switch (how)
        {
            case "overflow":
                GD.Print(Dig(1));
                break;
            case "native":
                System.Runtime.InteropServices.Marshal.GetDelegateForFunctionPointer<Action>(new IntPtr(0x1234))(); // code at a bad address: an access violation nothing can catch
                break;
            case "exception":
                new System.Threading.Thread(() => throw new InvalidOperationException("simulated crash")).Start();
                break;
            default:
                Process.GetCurrentProcess().Kill();
                break;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Dig(int depth) => depth < 0 ? 0 : Dig(depth + 1) + depth;
}

/// <summary>
/// Notes clicks and keys before the game handles them: last child of the root, so its _Input runs first. Typed text is
/// never noted (only "Texteingabe"), nor are mouse motion and releases.
/// </summary>
public partial class CrashCrumbs : Node
{
    public override void _Ready() => ProcessMode = ProcessModeEnum.Always;

    public override void _Input(InputEvent e)
    {
        switch (e)
        {
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right or MouseButton.Middle } mb:
                string button = mb.ButtonIndex switch { MouseButton.Left => "Linksklick", MouseButton.Right => "Rechtsklick", _ => "Mittelklick" };
                CrashLog.Action($"{button} ({mb.Position.X:0}, {mb.Position.Y:0}){Target()}");
                break;
            case InputEventKey { Pressed: true, Echo: false } key:
                bool typing = GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit;
                CrashLog.Action(typing ? "Texteingabe" : $"Taste {OS.GetKeycodeString(key.PhysicalKeycode != Key.None ? key.PhysicalKeycode : key.Keycode)}");
                break;
        }
    }

    /// <summary>The button under the mouse (" auf „Speichern“").</summary>
    string Target()
    {
        var c = GetViewport().GuiGetHoveredControl();
        if (c == null) return "";
        return c is Button { Text.Length: > 0 } b ? $" auf „{b.Text}“" : $" auf {c.Name}";
    }
}
