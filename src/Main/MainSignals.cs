using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Godot;

namespace Gnomeworks;

// 0.42: the game saves and ends cleanly on Ctrl+C (SIGINT), SIGTERM (logout, systemd, kill) and SIGHUP (terminal closed);
// on Windows the same for Ctrl+C, closing the console window (SIGHUP) and logoff/shutdown (SIGTERM) of the console build.
// Same way as closing the window (_Notification), so no crash report at the next start. The dedicated server already
// stopped on Ctrl+C (Console.CancelKeyPress): it now also stops on SIGTERM and SIGHUP via the same flag (_stopRequested).
// A second signal is not caught: a game that hangs still ends with the second Ctrl+C.
// Test hook: --simulate-signal=SIGTERM[:seconds] acts as if the signal came after that many seconds (default 5).
public partial class Main
{
    static readonly List<PosixSignalRegistration> Signals = new();
    static readonly ManualResetEventSlim SignalQuitDone = new(false);
    static volatile string _signal;
    bool _signalHandled;

    /// <summary>Why the server stops when <see cref="_stopRequested"/> is set ("Ctrl+C", "SIGTERM", ...).</summary>
    static string StopReason => _signal is null or "SIGINT" ? "Ctrl+C" : _signal;

    void SetupSignals()
    {
        if (_args.Get("simulate-signal") is { Length: > 0 } sim)
        {
            var parts = sim.Split(':');
            double after = parts.Length > 1 && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double t) ? t : 5;
            GetTree().CreateTimer(after, processAlways: true).Timeout += () =>
            {
                _signal = parts[0].ToUpperInvariant();
                _stopRequested = true;
            };
        }
        if (Signals.Count > 0) return;
        foreach (var sig in new[] { PosixSignal.SIGINT, PosixSignal.SIGTERM, PosixSignal.SIGHUP })
        {
            try
            {
                Signals.Add(PosixSignalRegistration.Create(sig, OnSignal));
            }
            catch (Exception e) when (e is PlatformNotSupportedException or IOException or InvalidOperationException)
            {
                GD.PushWarning($"[signal] {sig} not watched: {e.Message}");
            }
        }
    }

    static void OnSignal(PosixSignalContext c)
    {
        if (_signal != null) return; // the second one ends the process the usual way
        c.Cancel = true;
        _signal = c.Signal.ToString();
        _stopRequested = true;
        // Windows ends the process as soon as the handler of a closed console or a shutdown returns: wait for the save.
        if (OperatingSystem.IsWindows() && c.Signal is PosixSignal.SIGHUP or PosixSignal.SIGTERM) SignalQuitDone.Wait(TimeSpan.FromSeconds(4.5));
    }

    /// <summary>Every frame (not on the server, which checks <see cref="_stopRequested"/> itself): a signal quits like the window's close button.</summary>
    void TickSignals()
    {
        if (_signalHandled || _signal == null || _state == State.Server) return;
        _signalHandled = true;
        GD.Print($"[game] {_signal}: saving and quitting");
        Notification((int)NotificationWMCloseRequest);
    }

    /// <summary>From _ExitTree: everything is saved; a waiting Windows handler may return.</summary>
    static void SignalsDone()
    {
        SignalQuitDone.Set();
        foreach (var s in Signals) s.Dispose();
        Signals.Clear();
    }
}
