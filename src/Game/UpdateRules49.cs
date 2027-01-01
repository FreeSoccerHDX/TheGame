using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Gnomeworks.Game;

/// <summary>
/// 0.49: rules of the updater without Godot and without network (UI.UpdateDialog, Core.Updater, Main.QuietUpdateCheck49).
/// A release says which world format it reads: the line "Weltformat: 3" in its notes (tools/build_release.ps1 writes it from
/// <see cref="WorldFormat.Current"/>) and "worldformat=3" in build_info.txt of the package. Worlds of another format do not
/// load there, so the player is asked before anything is installed.
/// </summary>
public static class UpdateRules
{
    static readonly Regex NotesLine = new(@"^[\s>*_\-]*Weltformat[*_]*\s*:[*_\s]*(\d+)", RegexOptions.Multiline | RegexOptions.CultureInvariant);
    static readonly Regex SourceLine = new(@"\bconst\s+int\s+Current\s*=\s*(\d+)\s*;", RegexOptions.CultureInvariant);

    /// <summary>World format named in the release notes, null when they name none.</summary>
    public static int? FormatInNotes(string notes) => Number(NotesLine.Match(notes ?? ""));

    /// <summary>World format in the text of src/Game/WorldFormat45.cs (source package), null if not found.</summary>
    public static int? FormatInSource(string code) => Number(SourceLine.Match(code ?? ""));

    static int? Number(Match m) => m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : null;

    /// <summary>True when worlds of this version do not load in a release with <paramref name="format"/> (null = the release does not say).</summary>
    public static bool BreaksWorlds(int? format, int playableWorlds) => playableWorlds > 0 && format is { } f && f != WorldFormat.Current;

    public static string WarningTitle(int worlds, string version) => worlds == 1
        ? $"Deine Welt läuft in {version} nicht weiter"
        : $"Deine {worlds} Welten laufen in {version} nicht weiter";

    public static string WarningText(int worlds, string installed, string version) => worlds == 1
        ? $"Version {version} speichert Welten anders. Deine Welt bleibt auf dem PC, lässt sich aber nur mit Version {installed} öffnen. In {version} fängst du mit einer neuen Welt an."
        : $"Version {version} speichert Welten anders. Deine Welten bleiben auf dem PC, lassen sich aber nur mit Version {installed} öffnen. In {version} fängst du mit einer neuen Welt an.";

    /// <summary>What happens to the worlds, for the line shown while the update is installed.</summary>
    public static string WorldsText(int? format) =>
        format == null ? "Deine Spielstände, Einstellungen und eigenen Mods bleiben auf dem PC."
        : format == WorldFormat.Current ? "Deine Welten laufen danach weiter, Einstellungen und eigene Mods bleiben erhalten."
        : "Einstellungen und eigene Mods bleiben erhalten. Deine bisherigen Welten bleiben auf dem PC, laufen in der neuen Version aber nicht.";

    /// <summary>The quiet check at the start runs at most once per calendar day (local time); a clock set back does not block it.</summary>
    public static bool CheckDue(DateTime? lastUtc, DateTime nowUtc) =>
        lastUtc is not { } last || last > nowUtc || last.ToLocalTime().Date != nowUtc.ToLocalTime().Date;

    // ---------------------------------------------------------------- leftovers of an installed update

    static readonly Regex HelperVersion = new(@"^\s*(?:\$NewVersion\s*=|NEW_VERSION=)\s*'([^']*)'", RegexOptions.Multiline | RegexOptions.CultureInvariant);

    /// <summary>Written by the update window after a finished installation: NEW_VERSION='x.y.z'.</summary>
    public const string InstalledFile = "installed.txt";

    /// <summary>The version an update helper (apply_update.ps1, apply_update.sh up to 0.54) or the update window (InstalledFile) installed, null if the text names none.</summary>
    public static string VersionOfHelper(string script) => HelperVersion.Match(script ?? "") is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>
    /// First start of an updated game: true when the helper in <paramref name="updateDir"/> installed
    /// <paramref name="runningVersion"/>. Then the download, the unpacked package and the helper go; of the backups only the
    /// newest stays. Files the updater does not know are left alone.
    /// </summary>
    public static bool CleanUp(string updateDir, string runningVersion, Action<string> log = null)
    {
        if (string.IsNullOrEmpty(updateDir) || !Directory.Exists(updateDir)) return false;
        var helpers = new[] { "apply_update.ps1", "apply_update.sh", InstalledFile }.Select(f => Path.Combine(updateDir, f)).Where(File.Exists).ToList();
        if (!helpers.Any(h => string.Equals(VersionOfHelper(Try(() => File.ReadAllText(h))), runningVersion, StringComparison.Ordinal))) return false;
        foreach (string dir in new[] { "download", "staging" })
        {
            string path = Path.Combine(updateDir, dir);
            if (Directory.Exists(path)) Try(() => { Directory.Delete(path, true); return ""; }, log);
        }
        foreach (string file in helpers.Append(Path.Combine(updateDir, "stale_files.txt")).Concat(Directory.GetFiles(updateDir, "backup_*.zip.tmp")).Where(File.Exists))
            Try(() => { File.Delete(file); return ""; }, log);
        KeepNewestBackup(new[] { updateDir }, log);
        log?.Invoke($"Update auf {runningVersion} ist gestartet: Download und Hilfsdateien entfernt.");
        return true;
    }

    /// <summary>Deletes all backups ("backup_*.zip") but the newest one of all folders together.</summary>
    public static void KeepNewestBackup(IEnumerable<string> folders, Action<string> log = null)
    {
        var all = folders.Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, "backup_*.zip")).OrderByDescending(File.GetLastWriteTimeUtc).ToList();
        foreach (string old in all.Skip(1)) Try(() => { File.Delete(old); return ""; }, log);
    }

    static string Try(Func<string> action, Action<string> log = null)
    {
        try
        {
            return action();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log?.Invoke($"Aufräumen: {e.Message}");
            return null;
        }
    }

    // ---------------------------------------------------------------- Windows "Apps & Features"

    /// <summary>
    /// The version the Windows settings show for the installed game (value "DisplayVersion" of the installer's uninstall key).
    /// <paramref name="read"/> and <paramref name="write"/> access that key; nothing is written when it belongs to another
    /// folder (a second copy unpacked from the zip) or is up to date.
    /// </summary>
    public static bool ShowVersion(string installDir, string version, Func<string, string> read, Action<string, string> write)
    {
        string location = read("InstallLocation");
        if (string.IsNullOrWhiteSpace(location) || !SameFolder(location, installDir) || read("DisplayVersion") == version) return false;
        write("DisplayVersion", version);
        return true;
    }

    static bool SameFolder(string a, string b)
    {
        try
        {
            static string Norm(string p) => Path.GetFullPath(p.Trim().Trim('"')).TrimEnd('\\', '/');
            return string.Equals(Norm(a), Norm(b), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException)
        {
            return false;
        }
    }
}
