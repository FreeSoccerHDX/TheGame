using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace Gnomeworks.Game;

// 0.39 crash log. A stack overflow or a native crash cannot be caught, so every game process keeps a small marker file in
// <user data>/crashes/ while it runs and deletes it when it ends normally. The next start finds the markers of processes
// that are gone (CrashRules.Judge) and writes a report. The marker is a memory-mapped file: the breadcrumbs (last actions,
// place) are in the system's file cache the moment they are written and survive the death of the process at no cost.
// Godot-free (compiled into CoreTests); the game side is src/Core/CrashLog.cs, the dialog src/UI/CrashDialog.cs.

/// <summary>What a running game notes about itself.</summary>
public sealed class SessionInfo
{
    public string Session { get; set; } = "";
    public int Pid { get; set; }
    /// <summary>Start time of the process (a process id can be given to another program later).</summary>
    public DateTime ProcessStartUtc { get; set; }
    public DateTime StartedUtc { get; set; }
    /// <summary>Last sign of life of the main loop.</summary>
    public DateTime BeatUtc { get; set; }
    public string Exe { get; set; } = "";
    public string Version { get; set; } = "";
    public string Os { get; set; } = "";
    public string Gpu { get; set; } = "";
    /// <summary>0.42: Godot's display server ("Windows", "Wayland", "X11").</summary>
    public string Display { get; set; } = "";
    public double UiScale { get; set; } = 1;
    public string Window { get; set; } = "";
    /// <summary>"Hauptmenü", "Laden", "Spiel", "Pause".</summary>
    public string Scene { get; set; } = "";
    public string World { get; set; } = "";
    public string Net { get; set; } = "";
    public double? X { get; set; }
    public double? Z { get; set; }
    public bool InCave { get; set; }
    /// <summary>The last actions, oldest first ("21:04:12 Linksklick (640, 360)").</summary>
    public List<string> Actions { get; set; } = new();
    /// <summary>Last unhandled exception with stack trace, and how many there were.</summary>
    public string Exception { get; set; } = "";
    public int Exceptions { get; set; }

    public void AddAction(string text, DateTime local)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        Actions.Add($"{local.ToString("HH:mm:ss", CultureInfo.InvariantCulture)} {CrashRules.Cut(text.Trim(), 120)}");
        while (Actions.Count > CrashRules.ActionsKept) Actions.RemoveAt(0);
    }
}

/// <summary>The marker of this process: two slots written in turn, so a death in the middle of a write leaves the other one.</summary>
public sealed class SessionMarker : IDisposable
{
    const int Slot = 16 * 1024, Header = 12;
    public const string Prefix = "sitzung-", Extension = ".lauf";

    readonly MemoryMappedFile _map;
    readonly MemoryMappedViewAccessor _view;
    readonly object _gate = new();
    int _seq;
    bool _closed;

    public string FilePath { get; }

    SessionMarker(string path, MemoryMappedFile map)
    {
        FilePath = path;
        _map = map;
        _view = map.CreateViewAccessor(0, Slot * 2);
    }

    public static SessionMarker Create(string folder, SessionInfo info)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, $"{Prefix}{info.Pid}-{info.Session}{Extension}");
        var file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        var marker = new SessionMarker(path, MemoryMappedFile.CreateFromFile(file, null, Slot * 2, MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, leaveOpen: false));
        marker.Write(info);
        return marker;
    }

    public void Write(SessionInfo info)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(info);
        if (bytes.Length > Slot - Header) // many escaped characters: a shorter stack trace
        {
            string full = info.Exception;
            info.Exception = CrashRules.Cut(full, 1500);
            bytes = JsonSerializer.SerializeToUtf8Bytes(info);
            info.Exception = full;
            if (bytes.Length > Slot - Header) return;
        }
        lock (_gate)
        {
            if (_closed) return;
            int at = (_seq & 1) * Slot;
            _view.Write(at, 0); // invalid until complete
            _view.Write(at + 4, bytes.Length);
            _view.Write(at + 8, Sum(bytes));
            _view.WriteArray(at + Header, bytes, 0, bytes.Length);
            _view.Write(at, ++_seq);
        }
    }

    /// <summary>The newest complete state of a marker file, or null (empty, damaged, not readable).</summary>
    public static SessionInfo Read(string path)
    {
        try
        {
            var all = new byte[Slot * 2];
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (f.ReadAtLeast(all, all.Length, throwOnEndOfStream: false) < all.Length) return null;
            }
            foreach (int at in new[] { 0, Slot }.OrderByDescending(a => BitConverter.ToInt32(all, a)))
            {
                int seq = BitConverter.ToInt32(all, at), len = BitConverter.ToInt32(all, at + 4);
                if (seq <= 0 || len <= 0 || len > Slot - Header) continue;
                var bytes = all.AsSpan(at + Header, len).ToArray();
                if (Sum(bytes) != BitConverter.ToInt32(all, at + 8)) continue;
                return JsonSerializer.Deserialize<SessionInfo>(bytes);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
        }
        return null;
    }

    static int Sum(byte[] bytes)
    {
        uint h = 2166136261;
        foreach (byte b in bytes) h = unchecked((h ^ b) * 16777619);
        return unchecked((int)h);
    }

    /// <summary>A normal end: the marker goes away.</summary>
    public void Close() => Close(delete: true);

    void Close(bool delete)
    {
        lock (_gate)
        {
            if (_closed) return;
            _closed = true;
            _view.Dispose();
            _map.Dispose();
        }
        if (!delete) return;
        try
        {
            File.Delete(FilePath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Lets go of the file but leaves it, as a crash does (tests).</summary>
    public void Abandon() => Close(delete: false);

    public void Dispose() => Close();
}

/// <summary>0.42: a known engine error in the last lines of the log (Vulkan, Wayland, X11): cause, advice, and whether
/// the X11 display driver may help (Linux on Wayland).</summary>
public sealed record EngineProblem(string Cause, string Hint, bool TryX11);

/// <summary>An entry of the Windows application log about the game (event 1000 or 1026).</summary>
public sealed record CrashEvent(DateTime TimeUtc, string Provider, string App, string Code, string Module, int Pid, string Text);

public enum CrashVerdict
{
    /// <summary>The process still runs (a second window of the game).</summary>
    StillRunning,
    /// <summary>Windows was shut down or the user logged off while the game ran.</summary>
    SystemEnded,
    Crashed,
}

/// <summary>Rules and texts of the crash log.</summary>
public static class CrashRules
{
    public const int ReportsKept = 10, ActionsKept = 12, LogLines = 120, ExceptionChars = 6000;
    public const string FolderName = "crashes", ReportPrefix = "absturz-", ExceptionLog = "fehler.log";
    /// <summary>The exception log is cut to its newer half beyond this size.</summary>
    public const int ExceptionLogBytes = 256 * 1024;
    /// <summary>Printed at the start, so the log file of a session can be found again.</summary>
    public const string LogTag = "[crash] session ";
    public const string DialogTitle = "Das Spiel ist beim letzten Mal abgestürzt";
    /// <summary>A shutdown this long after the last sign of life took the game with it (Windows waits some seconds for programs).</summary>
    public static readonly TimeSpan ShutdownWindow = TimeSpan.FromSeconds(90);

    static readonly string[] Unwatched = { "shots", "mp-test", "server", "bench-units", "bench-buildclick", "bench-load", "bench-clients", "bench-perf40", "bench-city", "bench-firstuse", "load-probe", "update-test-zip" };

    /// <summary>Tests, benchmarks and servers leave no marker (--crash-dir switches it on for tests of the crash log itself).</summary>
    public static bool Watches(Func<string, bool> hasArg, bool headless, bool debugger) =>
        hasArg("crash-dir") || !headless && !debugger && !Unwatched.Any(hasArg);

    /// <summary>
    /// What happened to a process that left its marker. <paramref name="runningStartUtc"/> = start time of the process that
    /// has this id now (null = none); <paramref name="shutdownsUtc"/> = shutdowns and log-offs known to the system.
    /// </summary>
    public static CrashVerdict Judge(SessionInfo s, DateTime? runningStartUtc, bool hasCrashEvent, IEnumerable<DateTime> shutdownsUtc)
    {
        if (runningStartUtc is { } start && Math.Abs((start - s.ProcessStartUtc).TotalSeconds) < 3) return CrashVerdict.StillRunning;
        if (hasCrashEvent) return CrashVerdict.Crashed;
        if (shutdownsUtc?.Any(t => t >= s.BeatUtc.AddSeconds(-5) && t - s.BeatUtc <= ShutdownWindow) == true) return CrashVerdict.SystemEnded;
        return CrashVerdict.Crashed;
    }

    /// <summary>The event that belongs to this process: same process id, or (no id in the event) same program, around its last sign of life.</summary>
    public static CrashEvent Match(SessionInfo s, IEnumerable<CrashEvent> events)
    {
        string exe = FileName(s.Exe);
        return events?.Where(e => e.TimeUtc >= s.BeatUtc.AddMinutes(-1) && e.TimeUtc <= s.BeatUtc.AddMinutes(10)
                && (e.Pid != 0 ? e.Pid == s.Pid : exe.Length > 0 && string.Equals(FileName(e.App), exe, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(e => e.Pid != 0).ThenBy(e => Math.Abs((e.TimeUtc - s.BeatUtc).TotalSeconds)).FirstOrDefault();
    }

    /// <summary>File name of a Windows or Linux path on either system.</summary>
    static string FileName(string path) => (path ?? "").Split('\\', '/').Last();

    /// <summary>Reads the output of "wevtutil qe Application … /f:xml" (event elements in a row).</summary>
    public static List<CrashEvent> ParseEvents(string xml)
    {
        var list = new List<CrashEvent>();
        foreach (var e in Elements(xml))
        {
            XNamespace ns = e.Name.Namespace;
            string provider = (string)e.Element(ns + "System")?.Element(ns + "Provider")?.Attribute("Name") ?? "";
            var time = EventTime(e);
            var data = e.Element(ns + "EventData")?.Elements(ns + "Data").ToList() ?? new();
            string At(string name, int index) => (data.FirstOrDefault(d => (string)d.Attribute("Name") == name) ?? data.ElementAtOrDefault(index))?.Value?.Trim() ?? "";
            if (provider == "Application Error")
                list.Add(new CrashEvent(time, provider, At("AppName", 0), Code(At("ExceptionCode", 6)), At("ModuleName", 3), Hex(At("ProcessId", 8)), ""));
            else if (provider == ".NET Runtime")
            {
                string text = string.Join("\n", data.Select(d => d.Value)).Replace("\r", "").Trim();
                string app = text.Split('\n').FirstOrDefault(l => l.StartsWith("Application:", StringComparison.Ordinal))?[12..].Trim() ?? "";
                // .NET writes this entry from within the dying process.
                int pid = int.TryParse((string)e.Element(ns + "System")?.Element(ns + "Execution")?.Attribute("ProcessID"), out int id) ? id : 0;
                list.Add(new CrashEvent(time, provider, app, "", "", pid, Cut(text, ExceptionChars)));
            }
        }
        return list;
    }

    /// <summary>The .NET runtime's entry (with a stack trace), not the one of Windows (code and module).</summary>
    public static bool IsDotNet(CrashEvent e) => e.Provider == ".NET Runtime";

    /// <summary>Times of all events of such an output (shutdowns, log-offs).</summary>
    public static List<DateTime> ParseTimes(string xml) => Elements(xml).Select(EventTime).Where(t => t != default).ToList();

    static List<XElement> Elements(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return new();
        try
        {
            return XElement.Parse("<r>" + xml + "</r>").Elements().ToList();
        }
        catch (System.Xml.XmlException)
        {
            return new();
        }
    }

    static DateTime EventTime(XElement e)
    {
        XNamespace ns = e.Name.Namespace;
        string t = (string)e.Element(ns + "System")?.Element(ns + "TimeCreated")?.Attribute("SystemTime");
        return DateTime.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : default;
    }

    static int Hex(string s)
    {
        s = (s ?? "").Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s[2..];
        return int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int n) ? n : 0;
    }

    static string Code(string s) => Hex(s) == 0 ? s : "0x" + Hex(s).ToString("x8", CultureInfo.InvariantCulture);

    /// <summary>German meaning of a Windows exception code ("" = not known).</summary>
    public static string CodeText(string code) => (code ?? "").ToLowerInvariant() switch
    {
        "0xc00000fd" => "Stapelüberlauf (eine Funktion hat sich endlos selbst aufgerufen)",
        "0xc0000005" => "Zugriffsfehler (falsche Speicheradresse)",
        "0xc0000374" => "beschädigter Speicher",
        "0xc0000409" => "Abbruch durch eine Sicherheitsprüfung",
        "0xe0434352" => "nicht behandelte C#-Ausnahme",
        "0xc000001d" => "ungültiger Prozessorbefehl",
        "0xc0000006" => "Datei oder Laufwerk nicht lesbar",
        _ => "",
    };

    public static string Cut(string s, int max) => string.IsNullOrEmpty(s) || s.Length <= max ? s ?? "" : s[..max] + " …";

    /// <summary>The last lines of a log: long lines cut, repeated lines counted ("(17-mal)"), empty ones left out.</summary>
    public static List<string> Tail(IEnumerable<string> lines, int count = LogLines)
    {
        var all = new List<(string Line, int Times)>();
        foreach (var raw in lines ?? Array.Empty<string>())
        {
            string l = Cut(raw.TrimEnd(), 400);
            if (l.Length == 0) continue;
            if (all.Count > 0 && all[^1].Line == l) all[^1] = (l, all[^1].Times + 1);
            else all.Add((l, 1));
        }
        return all.Skip(Math.Max(0, all.Count - count)).Select(a => a.Times > 1 ? $"{a.Line}  ({a.Times}-mal)" : a.Line).ToList();
    }

    public static string ReportName(DateTime local) => ReportPrefix + local.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + ".txt";

    /// <summary>The report. <paramref name="home"/> (the user folder) is replaced by "~", so a copied report shows no user name.</summary>
    public static string Report(SessionInfo s, CrashEvent app, CrashEvent dotnet, IReadOnlyList<string> log, TimeZoneInfo zone = null, string home = null)
    {
        zone ??= TimeZoneInfo.Local;
        string When(DateTime utc) => utc == default ? "unbekannt"
            : TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone).ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture);
        string Or(string v, string none = "unbekannt") => string.IsNullOrWhiteSpace(v) ? none : v;
        string Indent(string text) => string.Concat(text.Replace("\r", "").Split('\n').Select(l => $"  {l}\n"));
        var b = new StringBuilder();
        b.Append("Gnomeworks – Absturzbericht\n");
        b.Append("Diese Datei bleibt auf deinem PC. Sie wird nirgendwohin geschickt.\n\n");
        b.Append($"Version: {Or(s.Version)}\n");
        b.Append($"Absturz: {When(app?.TimeUtc ?? dotnet?.TimeUtc ?? s.BeatUtc)}\n");
        b.Append($"Letztes Lebenszeichen: {When(s.BeatUtc)} (Start {When(s.StartedUtc)})\n");
        var engine = EngineCause(log);
        b.Append($"Ursache: {Cause(app, dotnet, engine)}\n");
        if (engine != null && app == null && dotnet == null) b.Append($"Hinweis: {engine.Hint}\n");
        b.Append($"Betriebssystem: {Or(s.Os)}{(string.IsNullOrEmpty(s.Display) ? "" : $" ({s.Display})")}\nGrafik: {Or(s.Gpu)}\n");
        b.Append($"UI-Größe: {s.UiScale.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',')} · Fenster {Or(s.Window)}\n");
        b.Append($"Bereich: {Or(s.Scene)}{(string.IsNullOrEmpty(s.Net) ? "" : " · " + s.Net)}\n");
        b.Append($"Welt: {Or(s.World, "keine")}\n");
        if (s.X is { } x && s.Z is { } z) b.Append(FormattableString.Invariant($"Held: ({x:0.0}, {z:0.0}){(s.InCave ? " in einer Höhle" : "")}\n"));
        b.Append("\nLetzte Aktionen:\n").Append(s.Actions.Count == 0 ? "  keine\n" : Indent(string.Join("\n", s.Actions)));
        if (OnWindows(s)) // 0.42: Linux has no such log
        {
            b.Append("\nWindows-Ereignis:\n");
            if (app == null && dotnet == null) b.Append("  keins gefunden (zum Beispiel eingefroren und über den Task-Manager beendet)\n");
            if (app != null) b.Append($"  {app.App}: {Or(app.Code)} {CodeText(app.Code)} in {Or(app.Module)}, Prozess {app.Pid}\n");
            if (dotnet != null) b.Append(Indent(dotnet.Text));
        }
        b.Append($"\nLetzte C#-Ausnahme ({s.Exceptions} in dieser Sitzung):\n").Append(string.IsNullOrEmpty(s.Exception) ? "  keine\n" : Indent(s.Exception));
        b.Append("\nLetzte Zeilen des Protokolls:\n").Append(log == null || log.Count == 0 ? "  nicht gefunden\n" : Indent(string.Join("\n", log)));
        return HideHome(b.ToString(), home);
    }

    /// <summary>One line for the dialog and the report.</summary>
    public static string Cause(CrashEvent app, CrashEvent dotnet, EngineProblem engine = null)
    {
        if (app != null && CodeText(app.Code) is { Length: > 0 } text) return text;
        if (app != null) return $"Windows meldet Fehler {app.Code} in {app.Module}";
        if (dotnet != null) return "nicht behandelte C#-Ausnahme";
        return engine?.Cause ?? "unbekannt (das Spiel wurde nicht normal beendet)";
    }

    /// <summary>A Windows run (an empty marker of an old version counts as one only on Windows itself).</summary>
    public static bool OnWindows(SessionInfo s) =>
        s.Display == "Windows" || (s.Os ?? "").StartsWith("Windows", StringComparison.Ordinal)
        || (s.Exe ?? "").EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
        || string.IsNullOrEmpty(s.Display) && string.IsNullOrEmpty(s.Os) && string.IsNullOrEmpty(s.Exe) && OperatingSystem.IsWindows();

    public const string HintX11 = "Unter Linux hilft oft der Anzeige-Treiber X11: Optionen → Grafik & Leistung → „Anzeige-Treiber: X11“ "
                                  + "(oder einmal mit „--display-driver x11“ starten). Den Grafiktreiber (Mesa) aktuell halten.";
    public const string HintDriver = "Bitte den Grafiktreiber aktualisieren. Tritt es beim Ändern der Fenstergröße auf: das Fenster nicht ständig "
                                     + "in der Größe ändern oder Vollbild verwenden.";

    /// <summary>
    /// 0.42: the engine errors Godot logs just before it dies, newest first: the Wayland connection (error 104 = the
    /// compositor closed it), a lost Vulkan device or window surface, the X11 connection, video memory.
    /// </summary>
    public static EngineProblem EngineCause(IReadOnlyList<string> log)
    {
        if (log == null || log.Count == 0) return null;
        bool Has(params string[] parts) => log.Any(l => parts.Any(p => l.Contains(p, StringComparison.OrdinalIgnoreCase)));
        bool vulkanSurface = Has("Vulkan surface", "swap_chain_resize", "VK_ERROR_SURFACE_LOST", "VkResult error -1000000000", "VK_ERROR_OUT_OF_DATE");
        bool deviceLost = Has("VK_ERROR_DEVICE_LOST", "VkResult error -4)", "device lost", "DEVICE_LOST");
        if (Has("Wayland client error", "wayland_thread.cpp", "Wayland display connection", "wl_display"))
            return new EngineProblem("Das Fenstersystem (Wayland) hat die Verbindung zum Spiel getrennt"
                                     + (vulkanSurface ? ", kurz nachdem der Grafiktreiber (Vulkan) die Fensterfläche verloren hatte" : ""),
                HintX11, true);
        if (deviceLost)
            return new EngineProblem("Der Grafiktreiber hat aufgegeben (Vulkan: Gerät verloren)", HintDriver, false);
        if (vulkanSurface)
            return new EngineProblem("Der Grafiktreiber (Vulkan) hat die Fensterfläche verloren, meist beim Ändern der Fenstergröße",
                HintDriver, Has("Wayland"));
        if (Has("X connection to", "XIO:  fatal IO error", "BadAlloc (insufficient resources"))
            return new EngineProblem("Die Verbindung zum Fenstersystem (X11) ist abgerissen", HintDriver, false);
        if (Has("VK_ERROR_OUT_OF_DEVICE_MEMORY", "VkResult error -2)", "Out of video memory"))
            return new EngineProblem("Der Grafikspeicher war voll", "Sichtweite und Schatten in den Optionen verringern; den Grafiktreiber aktualisieren.", false);
        return null;
    }

    public static string HideHome(string text, string home)
    {
        if (string.IsNullOrWhiteSpace(home) || home.Length < 4) return text;
        home = home.TrimEnd('\\', '/');
        return text.Replace(home, "~", StringComparison.OrdinalIgnoreCase).Replace(home.Replace('\\', '/'), "~", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Deletes all but the newest reports; returns how many went.</summary>
    public static int Trim(string folder, int keep = ReportsKept)
    {
        int gone = 0;
        foreach (var f in Directory.GetFiles(folder, ReportPrefix + "*.txt").OrderByDescending(Path.GetFileName, StringComparer.Ordinal).Skip(keep))
        {
            try
            {
                File.Delete(f);
                gone++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        return gone;
    }

    /// <summary>Writes a report under a free name and trims the folder.</summary>
    public static string Save(string folder, DateTime local, string text)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, ReportName(local));
        while (File.Exists(path)) path = Path.Combine(folder, ReportName(local = local.AddSeconds(1)));
        File.WriteAllText(path, text, new UTF8Encoding(false));
        Trim(folder);
        return path;
    }

    /// <summary>Appends to the exception log; beyond <see cref="ExceptionLogBytes"/> only its newer half stays.</summary>
    public static void AppendException(string folder, string entry)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, ExceptionLog);
        if (File.Exists(path) && new FileInfo(path).Length > ExceptionLogBytes)
        {
            string old = File.ReadAllText(path);
            int cut = old.IndexOf('\n', old.Length / 2);
            File.WriteAllText(path, cut < 0 ? "" : old[(cut + 1)..], new UTF8Encoding(false));
        }
        File.AppendAllText(path, entry.TrimEnd() + "\n\n", new UTF8Encoding(false));
    }

    static StreamReader OpenShared(string file) => new(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));

    /// <summary>The log file of a session among these: the one with its tag near the top.</summary>
    public static string FindLog(IEnumerable<string> files, string session)
    {
        foreach (var f in files)
        {
            try
            {
                using var s = OpenShared(f);
                for (int i = 0; i < 200 && s.ReadLine() is { } line; i++)
                    if (line.StartsWith(LogTag + session, StringComparison.Ordinal)) return f;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        return null;
    }

    /// <summary>The last lines of a log file (also one that is still open).</summary>
    public static List<string> ReadTail(string file)
    {
        if (file == null) return new();
        try
        {
            using var s = OpenShared(file);
            var keep = new Queue<string>();
            while (s.ReadLine() is { } line)
            {
                keep.Enqueue(line);
                if (keep.Count > 4000) keep.Dequeue();
            }
            return Tail(keep);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new();
        }
    }
}
