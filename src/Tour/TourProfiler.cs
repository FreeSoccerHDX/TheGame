using System.Threading.Tasks;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.UI;

namespace ModularSandbox;

// Automated tour (--shots): 0.15 performance overlays (F2 + F frame, F2 + T tick).
public partial class Main
{
    /// <summary>
    /// Holds F2 and presses F and T (pushed key events): both overlays turn on, the debug window
    /// stays as it was. A short F2 tap still opens and closes the debug window. Screenshots of both
    /// overlays (with the debug window and its hint line), the tables in the log, then both off again.
    /// </summary>
    async Task TourProfiler(string dir)
    {
        var prof = _hud.Profiling;
        bool frame0 = prof.FrameOn, tick0 = prof.TickOn;
        if (frame0) prof.SetFrame(false);
        if (tick0) prof.SetTick(false);
        bool debug0 = _hud.Debug.IsOpen;

        // A short F2 tap toggles the debug window (on release).
        PushKey(Key.F2, true);
        await Frames(2);
        bool notYet = _hud.Debug.IsOpen == debug0;
        PushKey(Key.F2, false);
        await Frames(2);
        bool tapped = _hud.Debug.IsOpen != debug0;
        if (_hud.Debug.IsOpen != debug0) _hud.ToggleDebug();
        GD.Print($"[auto] profiler: F2 tap toggles the debug window on release: {notYet} {tapped} ok={notYet && tapped}");

        // F2 held + F + T: both overlays, debug window unchanged.
        if (!_hud.Debug.IsOpen) _hud.ToggleDebug();
        PushKey(Key.F2, true);
        PushKey(Key.F, true);
        PushKey(Key.F, false);
        PushKey(Key.T, true);
        PushKey(Key.T, false);
        PushKey(Key.F2, false);
        await Frames(3);
        bool on = prof.FrameOn && prof.TickOn && Profiler.Enabled && GameSettings.Current.ProfilerFrame && GameSettings.Current.ProfilerTick;
        GD.Print($"[auto] profiler: F2+F and F2+T turn both overlays on, debug window stays open: frame {prof.FrameOn} tick {prof.TickOn} enabled {Profiler.Enabled} debug {_hud.Debug.IsOpen} ok={on && _hud.Debug.IsOpen}");

        await Wait(3.0);
        _hud.Debug.Refresh();
        await Shot(dir, "profiler_beide");
        string frameText = prof.FrameDump, tickText = prof.TickDump;
        GD.Print($"[auto] profiler frame overlay:\n{frameText}");
        GD.Print($"[auto] profiler tick overlay:\n{tickText}");
        var f = Profiler.Frame;
        var t = Profiler.Tick;
        bool frameOk = f.WindowSamples > 30 && f.AvgMs > 0 && f.Find("terrain") != null && f.Find("unitview") != null && f.Find("authority") != null
            && frameText.Contains("FPS") && frameText.Contains("Gelände");
        bool tickOk = t.WindowSamples > 30 && t.Find("units") != null && t.Find("units.step") is { CallsPerSecond: > 20 and < 40 }
            && tickText.Contains("Takte/s") && tickText.Contains("Einheiten");
        string hint = _hud.Debug.Dump();
        bool hintOk = hint.Contains("+F Bild-Profiler (an)") && hint.Contains("+T Takt-Profiler (an)");
        GD.Print(System.FormattableString.Invariant($"[auto] profiler: frame {f.Rate:0} FPS avg {f.AvgMs:0.00} ms covered {f.CoveredMs:0.00} ms, {f.Sections.Count} sections; tick {t.Rate:0}/s avg {t.AvgMs:0.000} ms, unit steps {t.Find("units.step")?.CallsPerSecond ?? 0:0.0}/s, {t.Sections.Count} sections; hint in F2 window {hintOk} ok={frameOk && tickOk && hintOk}"));

        // Only the tick overlay, debug window closed.
        _hud.ToggleDebug();
        PushKey(Key.F2, true);
        PushKey(Key.F, true);
        PushKey(Key.F, false);
        PushKey(Key.F2, false);
        await Frames(3);
        bool tickOnly = !prof.FrameOn && prof.TickOn && !_hud.Debug.IsOpen;
        await Wait(1.0);
        await Shot(dir, "profiler_takt");
        GD.Print($"[auto] profiler: F2+F turns the frame overlay off again, debug window stays closed: ok={tickOnly}");

        prof.SetTick(false);
        await Frames(2);
        bool off = !Profiler.Enabled && !prof.FrameOn && !prof.TickOn;
        GD.Print($"[auto] profiler: both off, recording stopped: ok={off}");
        if (frame0) prof.SetFrame(true);
        if (tick0) prof.SetTick(true);
        if (_hud.Debug.IsOpen != debug0) _hud.ToggleDebug();
    }

    void PushKey(Key key, bool pressed) =>
        GetViewport().PushInput(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed });
}
