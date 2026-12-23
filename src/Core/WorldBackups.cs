using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Gnomeworks.Core;

/// <summary>One full world backup (backups/&lt;yyyyMMdd-HHmmss-fff&gt;_&lt;reason&gt;.zip).</summary>
/// <param name="GameVersion">Game version stored in the backup's metadata.json ("" if unknown).</param>
public sealed record BackupInfo(string Path, string FileName, DateTime CreatedUtc, long Bytes, string Reason, string GameVersion, string WorldName)
{
    /// <summary>German label of the reason for the "Sicherungen" list.</summary>
    public string ReasonText => WorldBackups.ReasonText(Reason);
}

/// <summary>
/// 0.19 (roadmap stage 48): full world backups as zip files in the world's backups/ folder
/// (concept chapter 17: "Autosave darf keine halbfertigen Dateien hinterlassen", "Backup vor dem
/// ersten Upgrade"). A backup is written to a temp file, checked and then moved (atomic). Rotation
/// keeps the newest <c>keep</c> automatic backups (interval and shutdown); the other kinds
/// (manual, before an update, before a restore) keep their newest <see cref="SpecialKept"/> each.
/// Also the save health check (unreadable JSON, truncated files) used before a world is loaded.
/// Godot-free (compiled into tools/CoreTests).
/// </summary>
public static class WorldBackups
{
    public const string FolderName = "backups";
    public const string Extension = ".zip";
    /// <summary>Kinds of backups (part of the file name).</summary>
    public const string Auto = "auto", Shutdown = "beenden", Manual = "manuell", BeforeUpdate = "vor-update", BeforeRestore = "vor-wiederherstellung";
    /// <summary>0.49: the state a save is about to replace (<see cref="CreateRolling"/>).</summary>
    public const string Rolling = "zwischenstand";
    /// <summary>How many backups of each non-rotating kind are kept.</summary>
    public const int SpecialKept = 5;
    /// <summary>0.49: rolling copies kept, and the least time between the states of two of them (saving three times in a minute must not push the older ones out).</summary>
    public const int RollingKept = 3;
    public static readonly TimeSpan RollingGap = TimeSpan.FromMinutes(2);

    static int KeptOf(string reason) => reason == Rolling ? RollingKept : SpecialKept;
    const string StampFormat = "yyyyMMdd-HHmmss-fff";

    /// <summary>Kinds that share the rotation of the configurable count (interval and clean shutdown).</summary>
    public static bool IsRotating(string reason) => reason is Auto or Shutdown;

    public static string ReasonText(string reason) => reason switch
    {
        Auto => "Automatisch",
        Shutdown => "Beim Beenden",
        Manual => "Von Hand",
        BeforeUpdate => "Vor Versions-Update",
        BeforeRestore => "Vor Wiederherstellung",
        Rolling => "Zwischenstand",
        _ => string.IsNullOrEmpty(reason) ? "Sicherung" : reason,
    };

    public static string BackupFolder(string worldFolder) => Path.Combine(worldFolder, FolderName);

    /// <summary>
    /// Zips every file and folder of the world (except backups/ and temp files) into a new backup,
    /// then rotates. Returns the new backup and the number of old backups removed.
    /// </summary>
    public static (BackupInfo Backup, int Removed) Create(string worldFolder, string reason, int keep, DateTime? nowUtc = null)
    {
        if (!Directory.Exists(worldFolder)) throw new DirectoryNotFoundException(worldFolder);
        reason = CleanReason(reason);
        string dir = BackupFolder(worldFolder);
        Directory.CreateDirectory(dir);
        var now = nowUtc ?? DateTime.UtcNow;
        string name;
        do
        {
            name = now.ToString(StampFormat, CultureInfo.InvariantCulture) + "_" + reason + Extension;
            now = now.AddMilliseconds(1);
        } while (File.Exists(Path.Combine(dir, name)));
        string final = Path.Combine(dir, name);
        string tmp = Path.Combine(dir, "." + name + ".tmp");
        int files = 0;
        try
        {
            using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create, Encoding.UTF8))
            {
                foreach (var (full, rel, isDir) in WorldEntries(worldFolder))
                {
                    if (isDir) zip.CreateEntry(rel + "/");
                    else
                    {
                        AddFile(zip, full, rel);
                        files++;
                    }
                }
            }
            // Check before it counts as a backup: readable, every file inside.
            using (var check = ZipFile.OpenRead(tmp))
            {
                int inside = check.Entries.Count(e => !e.FullName.EndsWith("/"));
                if (inside != files) throw new InvalidDataException($"backup holds {inside} of {files} files");
            }
            File.Move(tmp, final);
        }
        catch
        {
            try { File.Delete(tmp); } catch (IOException) { }
            throw;
        }
        int removed = Rotate(worldFolder, keep);
        return (Read(final), removed);
    }

    /// <summary>
    /// 0.49: before a save replaces the world's files, the whole current state goes into a backup of kind
    /// <see cref="Rolling"/> (time = when that state was saved), so the "Sicherungen" list and the damaged-save dialog
    /// offer the last few saves with everything in them. Null when this state is backed up already (an interval backup
    /// after the last save), when the newest rolling copy is younger than <see cref="RollingGap"/>, or for a new world.
    /// </summary>
    public static BackupInfo CreateRolling(string worldFolder)
    {
        string meta = Path.Combine(worldFolder, "metadata.json");
        if (!File.Exists(meta)) return null;
        var saved = File.GetLastWriteTimeUtc(meta);
        foreach (var b in List(worldFolder, withDetails: false))
        {
            if (b.Reason == Rolling ? saved - b.CreatedUtc < RollingGap : b.CreatedUtc >= saved) return null;
        }
        var (made, _) = Create(worldFolder, Rolling, SpecialKept, saved);
        // The partial copies of older versions (folders with a few files) are covered by this one.
        foreach (var dir in Directory.GetDirectories(BackupFolder(worldFolder)))
        {
            if (!DateTime.TryParseExact(Path.GetFileName(dir), "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) continue;
            try { Directory.Delete(dir, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return made;
    }

    /// <summary>0.49: the text of a file inside a backup, or null (missing, unreadable backup).</summary>
    public static string ReadEntry(string backupPath, string rel)
    {
        try
        {
            using var zip = ZipFile.OpenRead(backupPath);
            if (zip.GetEntry(rel) is not { } entry) return null;
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// 0.49: why this folder of the saves folder cannot be shown as a world (a German sentence), or null when it is no
    /// world at all (an empty or foreign folder).
    /// </summary>
    public static string UnreadableReason(string folder)
    {
        bool world = File.Exists(Path.Combine(folder, "metadata.json")) || File.Exists(Path.Combine(folder, "world_config.json"))
                     || Directory.Exists(Path.Combine(folder, "entities")) || Directory.Exists(Path.Combine(folder, "chunks"));
        if (!world) return null;
        foreach (string must in new[] { "metadata.json", "world_config.json" })
        {
            string path = Path.Combine(folder, must);
            if (!File.Exists(path)) return $"Die Datei {must} fehlt.";
            try
            {
                using var s = File.OpenRead(path);
                if (CheckStream(must, s) != null) return $"Die Datei {must} ist beschädigt.";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return $"Die Datei {must} lässt sich nicht öffnen. Vielleicht benutzt sie gerade ein anderes Programm.";
            }
        }
        return "Die Beschreibung der Welt ist beschädigt.";
    }

    /// <summary>Removes the oldest backups beyond the limits; returns how many were removed.</summary>
    public static int Rotate(string worldFolder, int keep)
    {
        keep = Math.Max(1, keep);
        int removed = 0;
        foreach (var group in List(worldFolder, withDetails: false).GroupBy(b => IsRotating(b.Reason) ? "*" : b.Reason))
        {
            int limit = group.Key == "*" ? keep : KeptOf(group.Key);
            foreach (var old in group.OrderByDescending(b => b.FileName, StringComparer.Ordinal).Skip(limit))
            {
                try
                {
                    File.Delete(old.Path);
                    removed++;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        return removed;
    }

    /// <summary>The world's backups, newest first. <paramref name="withDetails"/> reads version and name from each zip.</summary>
    public static List<BackupInfo> List(string worldFolder, bool withDetails = true)
    {
        var list = new List<BackupInfo>();
        string dir = BackupFolder(worldFolder);
        if (!Directory.Exists(dir)) return list;
        foreach (var path in Directory.EnumerateFiles(dir, "*" + Extension))
        {
            var info = withDetails ? Read(path) : ReadName(path);
            if (info != null) list.Add(info);
        }
        return list.OrderByDescending(b => b.FileName, StringComparer.Ordinal).ToList();
    }

    /// <summary>Name, time, reason and size from the file name (no zip access); null for foreign files.</summary>
    static BackupInfo ReadName(string path)
    {
        string file = Path.GetFileName(path);
        string stem = Path.GetFileNameWithoutExtension(file);
        int us = stem.IndexOf('_');
        if (us < 0 || !DateTime.TryParseExact(stem[..us], StampFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var when)) return null;
        long bytes;
        try { bytes = new FileInfo(path).Length; }
        catch (IOException) { bytes = 0; }
        return new BackupInfo(path, file, DateTime.SpecifyKind(when, DateTimeKind.Utc), bytes, stem[(us + 1)..], "", "");
    }

    /// <summary>Details of one backup file (version and world name from its metadata.json); null if the name does not fit.</summary>
    public static BackupInfo Read(string path)
    {
        var info = ReadName(path);
        if (info == null) return null;
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var meta = zip.GetEntry("metadata.json");
            if (meta == null) return info;
            using var s = meta.Open();
            using var doc = JsonDocument.Parse(s);
            return info with { GameVersion = Prop(doc.RootElement, "gameVersion"), WorldName = Prop(doc.RootElement, "name") };
        }
        catch (Exception e) when (e is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            return info with { GameVersion = "?" };
        }
    }

    /// <summary>
    /// Replaces the world's files with the content of <paramref name="backupPath"/>. The current state
    /// is backed up first ("vor-wiederherstellung"), so a restore can be undone. The backup is checked
    /// before anything is changed. Returns the safety backup.
    /// </summary>
    public static BackupInfo Restore(string worldFolder, string backupPath, int keep)
    {
        var problems = CheckZip(backupPath);
        if (problems.Count > 0) throw new InvalidDataException("Die Sicherung ist beschädigt: " + string.Join("; ", problems));
        string full = Path.GetFullPath(backupPath);
        if (!full.StartsWith(Path.GetFullPath(BackupFolder(worldFolder)), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The backup does not belong to this world.");
        var (safety, _) = Create(worldFolder, BeforeRestore, keep);

        // 0.43: atomic. The backup is unpacked and checked beside the world (same drive), then the folders swap places
        // by two renames; the backups/ folder moves over by one more. A failure before the swap changes nothing; an
        // interrupted swap is finished or undone by RecoverRestore (also called before the next restore and load).
        string world = Path.TrimEndingDirectorySeparator(Path.GetFullPath(worldFolder));
        RecoverRestore(world);
        string staging = world + RestoreNewSuffix, old = world + RestoreOldSuffix;
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        try
        {
            ZipFile.ExtractToDirectory(full, staging); // refuses entries outside the folder
            var unpacked = CheckWorld(staging);
            if (unpacked.Count > 0) throw new InvalidDataException("Die Sicherung ist beschädigt: " + string.Join("; ", unpacked));
            string stagedBackups = Path.Combine(staging, FolderName);
            if (Directory.Exists(stagedBackups)) Directory.Delete(stagedBackups, true);
        }
        catch
        {
            try { Directory.Delete(staging, true); } catch (IOException) { }
            throw;
        }
        Directory.Move(world, old); // fails (nothing changed) while a file of the world is still open
        try
        {
            Directory.Move(staging, world);
        }
        catch
        {
            Directory.Move(old, world);
            throw;
        }
        RecoverRestore(world); // moves backups/ over and removes the old state
        return safety;
    }

    /// <summary>0.43: suffixes of the folders beside a world while a restore swaps them.</summary>
    public const string RestoreNewSuffix = ".restore-neu", RestoreOldSuffix = ".restore-alt";

    /// <summary>
    /// 0.43: finishes or undoes an interrupted <see cref="Restore"/>: without a world folder the old state comes back;
    /// with both, backups/ moves into the world and the old state is deleted; a half-unpacked backup is removed.
    /// True if something was done.
    /// </summary>
    public static bool RecoverRestore(string worldFolder)
    {
        string world = Path.TrimEndingDirectorySeparator(Path.GetFullPath(worldFolder));
        string staging = world + RestoreNewSuffix, old = world + RestoreOldSuffix;
        bool did = false;
        if (Directory.Exists(old))
        {
            did = true;
            if (!Directory.Exists(world)) Directory.Move(old, world);
            else
            {
                string from = Path.Combine(old, FolderName), to = Path.Combine(world, FolderName);
                if (Directory.Exists(from))
                {
                    if (!Directory.Exists(to)) Directory.Move(from, to);
                    else
                    {
                        foreach (var file in Directory.GetFiles(from))
                        {
                            string target = Path.Combine(to, Path.GetFileName(file));
                            if (!File.Exists(target)) File.Move(file, target);
                        }
                    }
                }
                try { Directory.Delete(old, true); } catch (IOException) { }
            }
        }
        if (Directory.Exists(staging))
        {
            did = true;
            try { Directory.Delete(staging, true); } catch (IOException) { }
        }
        return did;
    }

    // ---------------------------------------------------------------- health

    /// <summary>
    /// Unreadable files of a world: every .json must parse, every .json.gz must unpack and parse,
    /// metadata.json and world_config.json must exist. Empty list = healthy. Entries are
    /// "&lt;relative path&gt;: &lt;problem&gt;".
    /// </summary>
    public static List<string> CheckWorld(string worldFolder)
    {
        var problems = new List<string>();
        foreach (string must in new[] { "metadata.json", "world_config.json" })
        {
            if (!File.Exists(Path.Combine(worldFolder, must))) problems.Add($"{must}: fehlt");
        }
        foreach (var (full, rel, isDir) in WorldEntries(worldFolder))
        {
            if (isDir) continue;
            string problem;
            try
            {
                using var s = File.OpenRead(full);
                problem = CheckStream(rel, s);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                problem = e.Message;
            }
            if (problem != null) problems.Add($"{rel}: {problem}");
        }
        return problems;
    }

    /// <summary>The same check for the files inside a backup (plus: the zip itself must be readable).</summary>
    public static List<string> CheckZip(string backupPath)
    {
        var problems = new List<string>();
        try
        {
            using var zip = ZipFile.OpenRead(backupPath);
            if (zip.GetEntry("metadata.json") == null) problems.Add("metadata.json: fehlt");
            foreach (var e in zip.Entries)
            {
                if (e.FullName.EndsWith("/")) continue;
                string problem;
                try
                {
                    using var s = e.Open();
                    problem = CheckStream(e.FullName, s);
                }
                catch (Exception x) when (x is IOException or InvalidDataException)
                {
                    problem = x.Message;
                }
                if (problem != null) problems.Add($"{e.FullName}: {problem}");
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            problems.Add($"{Path.GetFileName(backupPath)}: {e.Message}");
        }
        return problems;
    }

    /// <summary>The newest backup whose content passes <see cref="CheckZip"/>, or null.</summary>
    public static BackupInfo NewestHealthy(string worldFolder) =>
        List(worldFolder).FirstOrDefault(b => CheckZip(b.Path).Count == 0);

    static string CheckStream(string rel, Stream s)
    {
        bool gz = rel.EndsWith(".json.gz", StringComparison.OrdinalIgnoreCase);
        if (!gz && !rel.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            Stream body = gz ? new GZipStream(s, CompressionMode.Decompress) : s;
            using var reader = new StreamReader(body, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            string text = reader.ReadToEnd();
            if (text.Trim().Length == 0) return "leer";
            using (JsonDocument.Parse(text)) { }
            return null;
        }
        catch (JsonException e)
        {
            return e.LineNumber is long line ? $"unlesbares JSON (Zeile {line + 1})" : "unlesbares JSON";
        }
        catch (InvalidDataException)
        {
            return "beschädigt (Archiv unvollständig)";
        }
    }


    // ---------------------------------------------------------------- versions

    /// <summary>True when <paramref name="saveVersion"/> is an older game version than <paramref name="current"/> ("0.18.0" &lt; "0.19.0").</summary>
    public static bool IsOlder(string saveVersion, string current) =>
        TryVersion(saveVersion, out var a) && TryVersion(current, out var b) && a < b;

    static bool TryVersion(string text, out Version v)
    {
        text = (text ?? "").Trim();
        int cut = text.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut > 0) text = text[..cut];
        return Version.TryParse(text, out v);
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>Every folder and file of the world except backups/, hidden staging folders and temp files (relative paths with '/').</summary>
    static IEnumerable<(string Full, string Rel, bool IsDir)> WorldEntries(string worldFolder)
    {
        var stack = new Stack<string>();
        stack.Push(worldFolder);
        while (stack.Count > 0)
        {
            string dir = stack.Pop();
            foreach (var sub in Directory.GetDirectories(dir).OrderBy(d => d, StringComparer.Ordinal))
            {
                string rel = Relative(worldFolder, sub);
                if (dir == worldFolder && (rel.Equals(FolderName, StringComparison.OrdinalIgnoreCase) || rel.StartsWith("."))) continue;
                yield return (sub, rel, true);
                stack.Push(sub);
            }
            foreach (var file in Directory.GetFiles(dir).OrderBy(f => f, StringComparer.Ordinal))
            {
                if (file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
                yield return (file, Relative(worldFolder, file), false);
            }
        }
    }

    static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    static void AddFile(ZipArchive zip, string full, string rel)
    {
        var entry = zip.CreateEntry(rel, rel.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ? CompressionLevel.NoCompression : CompressionLevel.Fastest);
        entry.LastWriteTime = File.GetLastWriteTime(full);
        // Shared read: the game may hold a file open for reading.
        using var src = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var dst = entry.Open();
        src.CopyTo(dst);
    }

    static string Prop(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object) return "";
        foreach (var p in root.EnumerateObject())
        {
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String) return p.Value.GetString();
        }
        return "";
    }

    static string CleanReason(string reason)
    {
        var sb = new StringBuilder();
        foreach (char c in (reason ?? "").ToLowerInvariant())
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '.') sb.Append(c);
            else if (c == ' ' || c == '_') sb.Append('-');
        }
        return sb.Length == 0 ? Manual : sb.ToString();
    }
}
