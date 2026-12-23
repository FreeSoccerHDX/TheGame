using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.Core;

/// <summary>A report written at this start about an earlier run.</summary>
/// <summary>0.42: <paramref name="Hint"/> = advice for a known engine error; <paramref name="OfferX11"/> = the dialog offers the X11 display driver.</summary>
public sealed record CrashReport(string Path, string Text, string Cause, DateTime LocalTime, string World, string Hint = "", bool OfferX11 = false);

/// <summary>
/// 0.39 crash log, game side (rules: src/Game/CrashReports.cs). <see cref="Begin"/> puts down the marker of this process,
/// <see cref="Tick"/> and <see cref="Action"/> keep it current, <see cref="End"/> removes it on every normal way out.
/// <see cref="CheckEarlier"/> looks for markers of dead processes and writes the reports (background thread: it asks
/// the Windows event log). Unhandled C# exceptions go into crashes/fehler.log at once. Nothing is ever uploaded.
/// </summary>
public static partial class CrashLog
{
    static SessionMarker _marker;
    static SessionInfo _info;
    static Catcher _catcher;
    static double _beat;
    static readonly object Gate = new();
    static string _lastSignature;
    static long _lastLogged;
    static int _repeats;

    /// <summary>user data/crashes, or --crash-dir.</summary>
    public static string Folder { get; private set; } = "";
    public static bool Active => _marker != null;
    public static string Session => _info?.Session ?? "";

    public static void Begin(CmdArgs args)
    {
        if (_marker != null || !CrashRules.Watches(args.Has, DisplayServer.GetName() == "headless", EngineDebugger.IsActive())) return;
        Folder = args.Get("crash-dir") is { Length: > 0 } dir ? Path.GetFullPath(dir) : Path.Combine(OS.GetUserDataDir(), CrashRules.FolderName);
        try
        {
            using var me = Process.GetCurrentProcess();
            _info = SystemInfo();
            _info.Session = Guid.NewGuid().ToString("N")[..12];
            _info.Pid = me.Id;
            _info.ProcessStartUtc = me.StartTime.ToUniversalTime();
            _info.StartedUtc = _info.BeatUtc = DateTime.UtcNow;
            _info.Exe = System.Environment.ProcessPath ?? "";
            _info.Scene = "Start";
            _marker = SessionMarker.Create(Folder, _info);
        }
        catch (Exception e)
        {
            _marker = null;
            GD.PushWarning($"[crash] no session marker: {e.Message}");
            return;
        }
        GD.Print(CrashRules.LogTag + _info.Session);
        AppDomain.CurrentDomain.UnhandledException += OnDomainException;
        TaskScheduler.UnobservedTaskException += OnTaskException;
        OS.AddLogger(_catcher = new Catcher());
    }

    /// <summary>Game version, system and graphics.</summary>
    static SessionInfo SystemInfo() => new()
    {
        Version = SaveSystem.GameVersion(),
        Os = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) ? $"Windows 11 ({OS.GetVersion()})" : $"{OS.GetDistributionName()} {OS.GetVersion()}", // Windows 11 calls itself 10.0
        Gpu = $"{RenderingServer.GetVideoAdapterName()} ({RenderingServer.GetCurrentRenderingMethod()}, {RenderingServer.GetVideoAdapterApiVersion()})",
        Display = DisplayServer.GetName(),
    };

    /// <summary>0.49 "Fehler melden": the text about the running game (BugReport.Text); <paramref name="fill"/> adds the place.</summary>
    public static string ProblemText(Action<SessionInfo> fill, string world)
    {
        lock (Gate)
        {
            var s = _info ?? SystemInfo(); // no marker in scripted runs
            fill(s);
            string folder = LogFolder();
            string log = !Directory.Exists(folder) ? null : _info != null ? FindLog(folder, _info.Session)
                : new DirectoryInfo(folder).GetFiles("*.log").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName;
            return BugReport.Text(s, world, log == null ? null : CrashRules.ReadTail(log), DateTime.Now, Home);
        }
    }

    /// <summary>0.49: a text for the public issue page, without the user folder, addresses and ids.</summary>
    public static string ForPublic(string text) => BugReport.Scrub(text, Home);

    /// <summary>Every normal way out (quit, updater, window closed). Later calls do nothing.</summary>
    public static void End()
    {
        if (_marker == null) return;
        AppDomain.CurrentDomain.UnhandledException -= OnDomainException;
        TaskScheduler.UnobservedTaskException -= OnTaskException;
        if (_catcher != null) OS.RemoveLogger(_catcher);
        _catcher = null;
        _marker.Close();
        _marker = null;
    }

    // ---------------------------------------------------------------- breadcrumbs

    /// <summary>A sign of life once a second with the place (called every frame by Main).</summary>
    public static void Tick(double delta, Action<SessionInfo> fill)
    {
        if (_marker == null || (_beat -= delta) > 0) return;
        _beat = 1;
        lock (Gate)
        {
            fill(_info);
            _info.BeatUtc = DateTime.UtcNow;
            _marker.Write(_info);
        }
    }

    /// <summary>The place changed (a world starts, a cave is entered): do not wait for the next second.</summary>
    public static void BeatNow() => _beat = 0;

    /// <summary>Notes an action before it happens.</summary>
    public static void Action(string text, string detail = null)
    {
        if (_marker == null) return;
        lock (Gate)
        {
            _info.AddAction(detail == null ? text : $"{text}: {detail}", DateTime.Now);
            _info.BeatUtc = DateTime.UtcNow;
            _marker.Write(_info);
        }
    }

    // ---------------------------------------------------------------- exceptions

    static void OnDomainException(object sender, UnhandledExceptionEventArgs e) => NoteException("AppDomain", e.ExceptionObject?.ToString());
    static void OnTaskException(object sender, UnobservedTaskExceptionEventArgs e) => NoteException("Task", e.Exception?.ToString());

    /// <summary>Into fehler.log and the marker. The same exception again (every frame) is only counted, at most one entry per 30 s.</summary>
    public static void NoteException(string where, string text)
    {
        var marker = _marker;
        if (marker == null || string.IsNullOrWhiteSpace(text)) return;
        lock (Gate)
        {
            _info.Exceptions++;
            string signature = text.Length > 600 ? text[..600] : text;
            bool same = signature == _lastSignature;
            if (same && Stopwatch.GetElapsedTime(_lastLogged).TotalSeconds < 30)
            {
                _repeats++;
                return;
            }
            string entry = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{where}] {_info.Version}, {_info.Scene}{(same && _repeats > 0 ? $", {_repeats}-mal wiederholt" : "")}\n{CrashRules.Cut(text, CrashRules.ExceptionChars)}";
            _lastSignature = signature;
            _lastLogged = Stopwatch.GetTimestamp();
            _repeats = 0;
            _info.Exception = CrashRules.Cut(text, CrashRules.ExceptionChars);
            marker.Write(_info);
            try
            {
                CrashRules.AppendException(Folder, CrashRules.HideHome(entry, Home));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// Godot catches the exceptions of _Process, signals and so on itself and only logs them: they arrive here, also those
    /// the code reports with GD.PushError. Any thread; nothing may be printed from here.
    /// </summary>
    sealed partial class Catcher : Logger
    {
        public override void _LogError(string function, string file, int line, string code, string rationale, bool editorNotify, int errorType, Godot.Collections.Array<ScriptBacktrace> scriptBacktraces)
        {
            if (errorType == (int)ErrorType.Warning) return;
            string text = string.IsNullOrEmpty(rationale) ? code : rationale;
            if (text == null || !text.Contains("Exception")) return;
            NoteException("Godot", text.Contains("   at ") ? text : $"{text}\n   at {function} ({file}:{line})");
        }
    }

    // ---------------------------------------------------------------- the next start

    static string Home => System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);

    /// <summary>A process of the last check still exists but gave no sign of life for a while: it may be dying (Windows can
    /// take a minute to write its crash data), so the check is repeated (Main.CheckEarlierCrash).</summary>
    public static bool MaybeDying { get; private set; }

    /// <summary>Reports about earlier runs that did not end normally, newest first. Background thread.</summary>
    public static List<CrashReport> CheckEarlier(string folder, string logFolder)
    {
        var reports = new List<CrashReport>();
        MaybeDying = false;
        if (!Directory.Exists(folder)) return reports;
        string own = _marker == null ? "" : Path.GetFullPath(_marker.FilePath);
        foreach (var file in Directory.GetFiles(folder, SessionMarker.Prefix + "*" + SessionMarker.Extension))
        {
            if (string.Equals(Path.GetFullPath(file), own, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                var s = SessionMarker.Read(file);
                if (s == null)
                {
                    // Not readable: another game that is just starting, or the rest of an old crash.
                    if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromMinutes(5)) File.Delete(file);
                    continue;
                }
                var running = StartOf(s.Pid);
                if (CrashRules.Judge(s, running, false, null) == CrashVerdict.StillRunning)
                {
                    if (DateTime.UtcNow - s.BeatUtc > TimeSpan.FromSeconds(5)) MaybeDying = true;
                    continue;
                }
                // Windows writes its entry some seconds after the crash: a player who starts again at once waits here (in the background).
                List<CrashEvent> events;
                while (true)
                {
                    events = CrashRules.ParseEvents(Query("Application", "(EventID=1000 or EventID=1026)", s.BeatUtc.AddMinutes(-1), s.BeatUtc.AddMinutes(10)));
                    if (events.Any(e => !CrashRules.IsDotNet(e) && CrashRules.Match(s, new[] { e }) != null) || !OperatingSystem.IsWindows() || DateTime.UtcNow - s.BeatUtc > TimeSpan.FromSeconds(20)) break;
                    Thread.Sleep(1500);
                }
                var app = CrashRules.Match(s, events.Where(e => !CrashRules.IsDotNet(e)));
                var dotnet = CrashRules.Match(s, events.Where(CrashRules.IsDotNet));
                var ends = CrashRules.ParseTimes(Query("System", "(EventID=1074 or EventID=6006 or EventID=7002)", s.BeatUtc.AddMinutes(-1), s.BeatUtc + CrashRules.ShutdownWindow));
                if (CrashRules.Judge(s, running, app != null || dotnet != null, ends) == CrashVerdict.Crashed)
                {
                    var log = CrashRules.ReadTail(FindLog(logFolder, s.Session));
                    string text = CrashRules.Report(s, app, dotnet, log, null, Home);
                    var local = (app?.TimeUtc ?? s.BeatUtc).ToLocalTime();
                    string path = CrashRules.Save(folder, local, text);
                    var engine = app == null && dotnet == null ? CrashRules.EngineCause(log) : null;
                    string cause = CrashRules.Cause(app, dotnet, engine);
                    bool offerX11 = engine != null && (engine.TryX11 || s.Display == "Wayland") && DisplayDriver.CanChoose && !DisplayDriver.UsesX11;
                    reports.Add(new CrashReport(path, text, cause, local, s.World, engine?.Hint ?? "", offerX11));
                    GD.Print($"[crash] earlier run {s.Session} ended unexpectedly: {cause}; report {Path.GetFileName(path)}");
                }
                else GD.Print($"[crash] earlier run {s.Session}: the system was shut down meanwhile, no crash");
                File.Delete(file);
            }
            catch (Exception e)
            {
                GD.PushWarning($"[crash] marker {Path.GetFileName(file)}: {e.Message}");
            }
        }
        return reports.OrderByDescending(r => r.LocalTime).ToList();
    }

    /// <summary>The folder of Godot's log files.</summary>
    public static string LogFolder()
    {
        string path = (string)ProjectSettings.GetSetting("debug/file_logging/log_path", "user://logs/godot.log");
        return Path.GetDirectoryName(ProjectSettings.GlobalizePath(path)) ?? "";
    }

    static string FindLog(string folder, string session) =>
        !Directory.Exists(folder) ? null : CrashRules.FindLog(new DirectoryInfo(folder).GetFiles("*.log").OrderByDescending(f => f.LastWriteTimeUtc).Select(f => f.FullName), session);

    /// <summary>Start time of the process with this id; null = gone, or another user's program has the id now.</summary>
    static DateTime? StartOf(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.HasExited ? null : p.StartTime.ToUniversalTime();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    /// <summary>Events of a Windows log as XML (readable without admin rights); "" elsewhere or on any trouble.</summary>
    static string Query(string log, string which, DateTime fromUtc, DateTime toUtc)
    {
        if (!OperatingSystem.IsWindows()) return "";
        try
        {
            string T(DateTime t) => t.ToString("yyyy-MM-dd'T'HH:mm:ss'.000Z'", System.Globalization.CultureInfo.InvariantCulture);
            var psi = new ProcessStartInfo(Path.Combine(System.Environment.SystemDirectory, "wevtutil.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            };
            foreach (var a in new[] { "qe", log, $"/q:*[System[{which} and TimeCreated[@SystemTime>='{T(fromUtc)}' and @SystemTime<='{T(toUtc)}']]]", "/f:xml", "/rd:true", "/c:50" })
                psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            var read = p.StandardOutput.ReadToEndAsync();
            if (p.WaitForExit(8000)) return read.Wait(2000) ? read.Result : "";
            p.Kill();
            return "";
        }
        catch (Exception e)
        {
            GD.PushWarning($"[crash] event log {log}: {e.Message}");
            return "";
        }
    }
}
