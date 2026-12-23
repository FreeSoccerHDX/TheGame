using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.Core;

// 0.49: worlds that cannot be read stay in the list; a world whose folder cannot be written is saved at another place;
// the capture code is warmed up while a world loads.
public static partial class SaveSystem
{
    /// <summary>World folders whose files do not all belong to one save (writer thread reads, main thread sets).</summary>
    static readonly ConcurrentDictionary<string, bool> MixedFolders = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Player files of guests that could not be written yet (path → content). Main thread.</summary>
    static readonly Dictionary<string, byte[]> UnsavedPlayers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Tests: this part of the save cannot be captured.</summary>
    internal static string TestBreakPart;

    /// <summary>A player file of this world is still unsaved after its write failed.</summary>
    public static bool HasUnsavedPlayers(SaveInfo save) => UnsavedPlayers.Keys.Any(p => WorldNames.IsInside(save.FolderPath, p));

    /// <summary>Forgets the guests' unsaved files of a world (left without saving).</summary>
    public static void DropUnsavedPlayers(SaveInfo save)
    {
        foreach (var p in UnsavedPlayers.Keys.Where(p => WorldNames.IsInside(save.FolderPath, p)).ToList()) UnsavedPlayers.Remove(p);
    }

    // ---------------------------------------------------------------- damaged worlds

    /// <summary>List entry of a damaged world no backup describes; null for a folder that is no world.</summary>
    static SaveInfo Unreadable(string dir)
    {
        string why = WorldBackups.UnreadableReason(dir);
        if (why == null) return null;
        GD.PushWarning($"[save] unreadable save {dir}: {why}");
        var meta = TryJson<WorldMetadata>(Path.Combine(dir, "metadata.json"));
        if (meta == null)
        {
            var when = Directory.GetLastWriteTimeUtc(dir);
            meta = new WorldMetadata { CreatedUtc = Directory.GetCreationTimeUtc(dir), LastPlayedUtc = when, GameVersion = "" };
        }
        if (string.IsNullOrWhiteSpace(meta.Name)) meta.Name = Path.GetFileName(dir);
        return new SaveInfo { FolderPath = dir, Meta = meta, Config = TryJson<WorldConfig>(Path.Combine(dir, "world_config.json")) ?? new WorldConfig(), Unreadable = why };
    }

    // ---------------------------------------------------------------- worlds outside the saves folder

    /// <summary>Worlds saved at another place that are still there.</summary>
    static IEnumerable<string> WorldsElsewhere() =>
        (GameSettings.Current?.WorldFolders ?? new List<string>()).Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d) && !WorldNames.IsInside(Root, d)).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The world's own folder cannot be written: saves the running world into a new folder below <paramref name="parent"/>.
    /// Everything the game has in memory is written from there; the files only the disk knows (mods, guests who are not
    /// online) are copied. The result is checked like a loaded world, and the world list shows it from now on.
    /// <paramref name="done"/> runs on the main thread with the result and the new folder.
    /// </summary>
    public static void SaveElsewhere(SaveInfo save, PlayerState player, double addPlaySeconds, World.WorldSession session, string parent, Action<SaveResult, string> done)
    {
        string source = save.FolderPath;
        string target = FreeFolder(parent, save);
        session?.Changes.MarkAllChanged();
        var batch = CaptureWorld(save, player, addPlaySeconds, session);
        batch.Add(JsonFile(Path.Combine(source, "world_config.json"), save.Config));
        foreach (var (path, bytes) in UnsavedPlayers)
            if (WorldNames.IsInside(source, path)) batch.Add(new SaveFile(path, bytes));
        var files = batch.Files.ToList();
        var missing = batch.Missing.ToList();
        Writer.EnqueueJob(target, "save elsewhere", () =>
        {
            foreach (var sub in SubFolders) Directory.CreateDirectory(Path.Combine(target, sub));
            var own = files.Select(f => Path.GetFullPath(f.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            missing.AddRange(CopyRest(source, target, own));
            foreach (var f in files) new SaveFile(Path.Combine(target, Path.GetRelativePath(source, f.Path)), f.Content(), f.Validate).WriteNow();
            var problems = WorldBackups.CheckWorld(target);
            if (problems.Count > 0) throw new InvalidDataException(string.Join("; ", problems));
            return target;
        }, r =>
        {
            foreach (var w in r.Warnings) GD.PushWarning($"[save] {w}");
            if (r.Ok)
            {
                var folders = GameSettings.Current.WorldFolders ??= new List<string>();
                if (!folders.Contains(target, StringComparer.OrdinalIgnoreCase)) folders.Add(target);
                GameSettings.Current.Save();
                GD.Print($"[save] {save.FolderName}: saved at another place: {target}{(missing.Count > 0 ? ", without " + string.Join(", ", missing) : "")}");
            }
            else
            {
                foreach (var f in files) f.Failed?.Invoke(); // the regions stay marked for the next try
                try { if (Directory.Exists(target)) Directory.Delete(target, true); } // a half copy is no world
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { GD.PushWarning($"[save] {target}: {e.Message}"); }
                GD.PushWarning($"[save] {save.FolderName}: not saved at another place ({target}): {r.Error}");
            }
            done?.Invoke(r.Ok ? new SaveResult { Ok = true, Missing = missing, Files = files.Count, WriteMs = r.WriteMs, CaptureMs = batch.CaptureMs } : r, target);
        });
    }

    /// <summary>Copies the files of a world that are not in <paramref name="own"/> (no backups, no temp files); returns the parts that could not be read.</summary>
    static List<string> CopyRest(string source, string target, HashSet<string> own)
    {
        var lost = new List<string>();
        if (!Directory.Exists(source)) return lost;
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(source, file);
            if (own.Contains(Path.GetFullPath(file)) || rel.StartsWith(WorldBackups.FolderName + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || rel.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || rel.EndsWith(".unreadable", StringComparison.OrdinalIgnoreCase)) continue;
            string to = Path.Combine(target, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            byte[] bytes;
            try { bytes = File.ReadAllBytes(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                string part = rel.StartsWith("players") ? "players" : Path.GetFileName(rel);
                if (!lost.Contains(part)) lost.Add(part);
                continue;
            }
            File.WriteAllBytes(to, bytes); // a full or locked target ends the whole save
        }
        return lost;
    }

    /// <summary>"&lt;parent&gt;/Gnomeworks &lt;world name&gt;" (with a number when taken).</summary>
    static string FreeFolder(string parent, SaveInfo save)
    {
        string name = string.Concat((save.Meta.Name ?? "").Select(c => Path.GetInvalidFileNameChars().Contains(c) || c is ':' or '/' or '\\' or '*' or '?' or '"' or '<' or '>' or '|' ? '_' : c)).Trim().TrimEnd('.');
        string start = Path.Combine(Path.GetFullPath(parent), "Gnomeworks " + (name.Length == 0 ? save.FolderName : name));
        string dir = start;
        for (int i = 2; Directory.Exists(dir) || File.Exists(dir); i++) dir = $"{start} ({i})";
        return dir;
    }

    // ---------------------------------------------------------------- warm-up

    /// <summary>
    /// The first full save of a session took 100–140 ms on the main thread, nearly all of it the runtime compiling the
    /// capture and JSON code of every store. The loading worker runs that code once on the freshly loaded world and throws
    /// the result away. Nothing is written; the regions stay marked as before.
    /// </summary>
    public static void WarmUpCapture(SaveInfo save, PlayerState player, World.WorldSession session)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var batch = new SaveBatch(save.FolderPath, "warm-up");
        CaptureStores(batch, save, session);
        batch.Add(JsonFile(PlayerPath(save, null), player));
        batch.Add(JsonFile(Path.Combine(save.FolderPath, "metadata.json"), save.Meta));
        foreach (var f in batch.Files) f.Failed?.Invoke();
        GD.Print(FormattableString.Invariant($"[save] warm-up: {batch.Files.Count} parts in {System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0.0} ms (loading thread)"));
    }
}
