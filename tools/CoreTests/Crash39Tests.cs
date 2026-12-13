using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.CoreTests;

/// <summary>0.39: crash log (src/Game/CrashReports.cs): session marker, what counts as a crash, Windows events, report and trimming.</summary>
public static class Crash39Tests
{
    public static void Register(Action<string, Action> add)
    {
        add("crash: the session marker keeps the newest state, survives a cut write and goes away on a normal end", Marker);
        add("crash: tests, servers and benchmarks are not watched, --crash-dir switches it on", Watched);
        add("crash: running instance, Windows shutdown and crash are told apart", Judge);
        add("crash: the Windows event of this process is found (stack overflow in coreclr.dll)", Events);
        add("crash: the report names everything and hides the user folder", Report);
        add("crash: log tail cuts and counts lines, the log of a session is found by its tag", Logs);
        add("crash: the newest 10 reports stay, the exception log is cut", Trim);
    }

    static string Folder() => Directory.CreateTempSubdirectory("crash39_").FullName;

    static readonly DateTime Beat = new(2026, 12, 12, 20, 4, 10, DateTimeKind.Utc);

    static SessionInfo Info() => new()
    {
        Session = "abc123", Pid = 26064, ProcessStartUtc = Beat.AddHours(-2), StartedUtc = Beat.AddHours(-2), BeatUtc = Beat, Exe = @"C:\Games\Sandbox.exe",
        Version = "0.39.0", Os = "Windows 11", Gpu = "Testkarte", UiScale = 1.25, Window = "1920 × 1080", Scene = "Spiel", World = "Meine Welt", Net = "Einzelspieler", X = 12.34, Z = -5, InCave = true,
    };

    static void Marker()
    {
        string dir = Folder();
        try
        {
            var info = Info();
            var m = SessionMarker.Create(dir, info);
            for (int i = 0; i < 20; i++) info.AddAction($"Klick {i}", Beat);
            m.Write(info);
            var read = SessionMarker.Read(m.FilePath);
            Assert.Equal("abc123", read?.Session, "readable while the game runs");
            Assert.Equal(CrashRules.ActionsKept, read.Actions.Count, "only the last actions stay");
            Assert.True(read.Actions[^1].EndsWith("Klick 19"), "newest action last");
            info.Scene = "Pause";
            m.Write(info);
            m.Abandon();
            Assert.Equal("Pause", SessionMarker.Read(m.FilePath)?.Scene, "newest state after a crash");
            // The write in progress is destroyed: the state before it counts. Third write = first slot.
            var bytes = File.ReadAllBytes(m.FilePath);
            bytes[200] ^= 0xFF;
            File.WriteAllBytes(m.FilePath, bytes);
            Assert.Equal("Spiel", SessionMarker.Read(m.FilePath)?.Scene, "the other slot is used");
            File.WriteAllText(m.FilePath, "x");
            Assert.True(SessionMarker.Read(m.FilePath) == null, "rubbish is not a session");

            info.Exception = new string('\u00e4', 6000) + "\n";
            var big = SessionMarker.Create(dir, info);
            Assert.True(SessionMarker.Read(big.FilePath)?.Exception.Length > 500, "a long stack trace still fits");
            big.Close();
            Assert.False(File.Exists(big.FilePath), "a normal end removes the marker");
            big.Write(info); // after the end: nothing happens
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    static void Watched()
    {
        bool W(string args, bool headless = false, bool debugger = false) => CrashRules.Watches(a => args.Split(' ').Contains(a), headless, debugger);
        Assert.True(W(""), "normal game");
        foreach (var a in new[] { "shots", "mp-test", "server", "bench-units", "load-probe" }) Assert.False(W(a), a);
        Assert.False(W("", headless: true), "headless");
        Assert.False(W("", debugger: true), "started from the editor");
        Assert.True(W("shots crash-dir"), "the crash log's own tests");
    }

    static void Judge()
    {
        var s = Info();
        Assert.Equal(CrashVerdict.StillRunning, CrashRules.Judge(s, s.ProcessStartUtc.AddMilliseconds(300), false, null), "second instance");
        Assert.Equal(CrashVerdict.Crashed, CrashRules.Judge(s, s.ProcessStartUtc.AddMinutes(90), false, null), "the process id belongs to another program now");
        Assert.Equal(CrashVerdict.Crashed, CrashRules.Judge(s, null, false, Array.Empty<DateTime>()), "gone without a trace");
        Assert.Equal(CrashVerdict.SystemEnded, CrashRules.Judge(s, null, false, new[] { Beat.AddSeconds(12) }), "Windows shut down");
        Assert.Equal(CrashVerdict.Crashed, CrashRules.Judge(s, null, false, new[] { Beat.AddMinutes(20) }), "shut down much later");
        Assert.Equal(CrashVerdict.Crashed, CrashRules.Judge(s, null, true, new[] { Beat.AddSeconds(12) }), "a crash event wins over a shutdown");
    }

    static string AppError(string exe, string module, string code, int pid, string time) =>
        "<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><Provider Name='Application Error'/><EventID>1000</EventID><TimeCreated SystemTime='" + time + "'/></System>"
        + $"<EventData><Data Name='AppName'>{exe}</Data><Data Name='AppVersion'>4.7.2.0</Data><Data Name='AppTimeStamp'>1</Data><Data Name='ModuleName'>{module}</Data><Data Name='ModuleVersion'>10</Data>"
        + $"<Data Name='ModuleTimeStamp'>2</Data><Data Name='ExceptionCode'>{code}</Data><Data Name='FaultingOffset'>00</Data><Data Name='ProcessId'>0x{pid:x}</Data></EventData></Event>\r\n";

    static void Events()
    {
        var s = Info();
        string xml = AppError("Sandbox.exe", "other.dll", "c0000005", 77, "2026-12-12T20:04:11.0000000Z")
                     + AppError("Sandbox.exe", "coreclr.dll", "c00000fd", s.Pid, "2026-12-12T20:04:12.5000000Z")
                     + "<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><Provider Name='.NET Runtime'/><TimeCreated SystemTime='2026-12-12T20:04:12Z'/><Execution ProcessID='" + s.Pid + "' ThreadID='0'/></System>"
                     + "<EventData><Data>Application: Sandbox.exe\nCoreCLR Version: 10\nStack:\n   at Main.Dig()</Data></EventData></Event>";
        var events = CrashRules.ParseEvents(xml);
        Assert.Equal(3, events.Count, "events read");
        var app = CrashRules.Match(s, events.Where(e => !CrashRules.IsDotNet(e)));
        Assert.Equal("coreclr.dll", app?.Module, "the event with this process id");
        Assert.Equal("0xc00000fd", app.Code, "code");
        Assert.True(CrashRules.Cause(app, null).StartsWith("Stapelüberlauf"), "cause in German");
        var net = CrashRules.Match(s, events.Where(CrashRules.IsDotNet));
        Assert.True(net?.Text.Contains("Main.Dig") == true, ".NET event of this process");
        s.BeatUtc = Beat.AddHours(1);
        Assert.True(CrashRules.Match(s, events) == null, "old events do not match");
        Assert.Equal(0, CrashRules.ParseEvents("<Event><broken").Count, "cut XML");
        Assert.Equal(0, CrashRules.ParseEvents(null).Count, "no output");
        Assert.Equal(3, CrashRules.ParseTimes(xml).Count, "times");
    }

    static void Report()
    {
        var s = Info();
        s.AddAction("Linksklick (640, 360)", new DateTime(2026, 12, 12, 21, 4, 9));
        s.Exception = "System.Exception: kaputt\n   at X.Y() in C:\\Users\\Erika\\game\\X.cs:line 3";
        s.Exceptions = 4;
        var app = new CrashEvent(Beat.AddSeconds(2), "Application Error", "Sandbox.exe", "0xc00000fd", "coreclr.dll", s.Pid, "");
        string t = CrashRules.Report(s, app, null, new[] { "[game] entered cave #0", "C:/Users/Erika/AppData/x" }, TimeZoneInfo.Utc, @"C:\Users\Erika");
        foreach (var part in new[] { "0.39.0", "12.12.2026 20:04:12", "Windows 11", "Testkarte", "1,25", "Meine Welt", "(12.3, -5.0) in einer Höhle", "21:04:09 Linksklick", "0xc00000fd", "coreclr.dll", "X.Y()", "4 in dieser Sitzung", "entered cave #0", "nirgendwohin" })
            Assert.True(t.Contains(part), $"report has '{part}'");
        Assert.False(t.Contains("Erika"), "no user name");
        string bare = CrashRules.Report(new SessionInfo(), null, null, null, TimeZoneInfo.Utc);
        Assert.True(bare.Contains("unbekannt") && bare.Contains("keins gefunden") && bare.Contains("nicht gefunden"), "missing parts are named");
    }

    static void Logs()
    {
        var tail = CrashRules.Tail(new[] { "a", "b", "b", "b", "", new string('x', 900), "ende" }, 3);
        Assert.Equal(3, tail.Count, "last lines");
        Assert.Equal("b  (3-mal)", tail[0], "repeats counted");
        Assert.True(tail[1].Length < 420, "long line cut");
        string dir = Folder();
        try
        {
            string a = Path.Combine(dir, "a.log"), b = Path.Combine(dir, "b.log");
            File.WriteAllLines(a, new[] { "Godot", CrashRules.LogTag + "one" });
            File.WriteAllLines(b, new[] { "Godot", CrashRules.LogTag + "two", "letzte Zeile" });
            Assert.Equal(b, CrashRules.FindLog(new[] { a, b }, "two"), "log by session");
            Assert.True(CrashRules.FindLog(new[] { a, b }, "three") == null, "no log");
            Assert.Equal("letzte Zeile", CrashRules.ReadTail(b)[^1], "tail of the file");
            Assert.Equal(0, CrashRules.ReadTail(null).Count, "no file");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    static void Trim()
    {
        string dir = Folder();
        try
        {
            var t = new DateTime(2026, 1, 1, 10, 0, 0);
            string last = "";
            for (int i = 0; i < 13; i++) last = CrashRules.Save(dir, t.AddDays(i), $"Bericht {i}");
            string twin = CrashRules.Save(dir, t.AddDays(12), "zweiter in derselben Sekunde");
            File.WriteAllText(Path.Combine(dir, "eigene Notiz.txt"), "bleibt");
            CrashRules.Trim(dir);
            var left = Directory.GetFiles(dir, CrashRules.ReportPrefix + "*").Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToList();
            Assert.Equal(CrashRules.ReportsKept, left.Count, "reports kept");
            Assert.True(File.Exists(last) && File.Exists(twin) && last != twin, "the newest ones stay, no overwriting");
            Assert.Equal(CrashRules.ReportName(t.AddDays(4)), left[0], "oldest kept");
            Assert.True(File.Exists(Path.Combine(dir, "eigene Notiz.txt")), "other files stay");
            string line = new('e', 20_000);
            for (int i = 0; i < 30; i++) CrashRules.AppendException(dir, $"{i}\n{line}");
            var log = new FileInfo(Path.Combine(dir, CrashRules.ExceptionLog));
            Assert.True(log.Length < CrashRules.ExceptionLogBytes + 50_000, $"exception log {log.Length} bytes");
            Assert.True(File.ReadAllText(log.FullName).Contains("\n29\n"), "newest entry kept");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
