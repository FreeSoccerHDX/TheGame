using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Gnomeworks.Net;

/// <summary>
/// 0.42 where a dedicated server keeps its files (docs/SERVER.md, "Datenordner"): everything in one folder next to the
/// start script – <c>Server/</c> beside "Server starten.cmd" / start-server.sh (they pass <c>--data-dir</c>), and for the
/// exported game started with <c>--server</c> directly the folder <c>Server</c> beside the program. Inside: server.json,
/// bans.json, settings.json, <c>Welten/</c> (worlds with their backups), <c>mods/</c> and <c>logs/</c>. Switches for a single
/// part (--saves, --settings, --config, --mods) still win. Run from the source folder without --data-dir the server
/// keeps the user folder (tests). Godot-free (CoreTests).
/// </summary>
public static class ServerDataDir
{
    public const string FolderName = "Server";
    public const string WorldsFolder = "Welten";
    public const string ModsFolder = "mods";
    public const string LogsFolder = "logs";
    public const string SettingsFile = "settings.json";
    public const string LogFile = "server.log";
    /// <summary>Older logs kept beside the current one (server-JJJJMMTT-HHMMSS.log).</summary>
    public const int LogsKept = 10;

    /// <summary>The data folder: --data-dir, else for the exported game the folder "Server" beside the program; null = the user folder.</summary>
    public static string Resolve(string dataDirArg, bool exported, string programDir)
    {
        if (!string.IsNullOrWhiteSpace(dataDirArg)) return Path.GetFullPath(dataDirArg.Trim());
        if (exported && !string.IsNullOrWhiteSpace(programDir)) return Path.GetFullPath(Path.Combine(programDir, FolderName));
        return null;
    }

    public static string Worlds(string dir) => Path.Combine(dir, WorldsFolder);
    public static string Settings(string dir) => Path.Combine(dir, SettingsFile);
    public static string Mods(string dir) => Path.Combine(dir, ModsFolder);
    public static string Logs(string dir) => Path.Combine(dir, LogsFolder);

    /// <summary>
    /// Before a new server.log: the last one becomes server-&lt;time of its last write&gt;.log, and only the newest
    /// <paramref name="keep"/> of those stay. Returns the path of the new log.
    /// </summary>
    public static string RotateLog(string logsDir, int keep = LogsKept)
    {
        Directory.CreateDirectory(logsDir);
        string current = Path.Combine(logsDir, LogFile);
        if (File.Exists(current))
        {
            string stamp = File.GetLastWriteTime(current).ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            string target = Path.Combine(logsDir, $"server-{stamp}.log");
            for (int i = 2; File.Exists(target); i++) target = Path.Combine(logsDir, $"server-{stamp}-{i}.log");
            File.Move(current, target);
        }
        var old = Directory.GetFiles(logsDir, "server-*.log").OrderByDescending(f => Path.GetFileName(f), StringComparer.Ordinal).ToList();
        foreach (var f in old.Skip(Math.Max(0, keep)))
        {
            try { File.Delete(f); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return current;
    }

    /// <summary>
    /// Server files of the time before 0.42 in the user folder: server.json and bans.json (the worlds lay beside them in
    /// Saves/, together with the single-player worlds of that user, so only the server's own files count). Empty = none.
    /// </summary>
    public static List<string> OldData(string userDir)
    {
        var found = new List<string>();
        if (string.IsNullOrEmpty(userDir) || !Directory.Exists(userDir)) return found;
        foreach (string f in new[] { "server.json", "bans.json" })
            if (File.Exists(Path.Combine(userDir, f))) found.Add(Path.Combine(userDir, f));
        return found;
    }
}
