using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Godot;
using SaveBatch = Gnomeworks.Game.SaveBatch;
using SaveFile = Gnomeworks.Game.SaveFile;
using SaveResult = Gnomeworks.Game.SaveResult;
using SaveWriter = Gnomeworks.Game.SaveWriter;

namespace Gnomeworks.Core;

/// <summary>
/// Saves live in user://Saves/World_###/ with the folder layout of concept chapter 17.
/// Every file is written atomically: temp file, validate, replace. Before each save the
/// previous files are copied into backups/ (rotation, newest three kept).
/// </summary>
public static class SaveSystem
{
    const int BackupsKept = 3;

    static readonly string[] SubFolders =
    {
        "players", "chunks", "entities", "dungeon_instances", "networks",
        "factions", "world_state", "server_state", "backups",
    };

    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static string Root { get; private set; } = "";

    /// <summary>
    /// 0.20: writes every save in the background (one writer, one batch after the other). Main pumps its completions
    /// every frame; loading, deleting, restoring and quitting wait for it (<see cref="WaitForWrites"/>).
    /// </summary>
    public static SaveWriter Writer { get; } = new();

    /// <summary>A save or backup is being written in the background (the "Speichern …" indicator).</summary>
    public static bool Writing => Writer.Busy;

    /// <summary>Blocks until every pending background write is on disk and runs its completions. Main thread.</summary>
    public static void WaitForWrites(string why = null)
    {
        if (_mainThread != 0 && System.Environment.CurrentManagedThreadId != _mainThread)
        {
            Writer.WaitWritten(); // 0.39: the loading thread only waits; the completions run on the main thread
            return;
        }
        if (!Writer.Busy)
        {
            Writer.Pump();
            return;
        }
        long t0 = Stopwatch.GetTimestamp();
        Writer.WaitIdle();
        GD.Print($"[save] waited {Stopwatch.GetElapsedTime(t0).TotalMilliseconds:0} ms for the background write{(why != null ? " (" + why + ")" : "")}");
    }

    static int _mainThread;

    public static void Init(string overrideRoot = null)
    {
        _mainThread = System.Environment.CurrentManagedThreadId;
        Root = string.IsNullOrWhiteSpace(overrideRoot)
            ? ProjectSettings.GlobalizePath("user://Saves")
            : Path.GetFullPath(overrideRoot);
        Directory.CreateDirectory(Root);
        GD.Print($"[save] root: {Root}");
    }

    public static List<SaveInfo> ListWorlds()
    {
        WaitForWrites("world list"); // 0.20: no half-replaced metadata, no temp file of the writer removed below
        var list = new List<SaveInfo>();
        if (!Directory.Exists(Root)) return list;
        // 0.43: an interrupted restore (WorldBackups.Restore) is finished or undone first; its side folders are no worlds.
        foreach (var side in Directory.GetDirectories(Root, "*" + WorldBackups.RestoreOldSuffix))
        {
            try { WorldBackups.RecoverRestore(side[..^WorldBackups.RestoreOldSuffix.Length]); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { GD.PushWarning($"[save] interrupted restore {side}: {e.Message}"); }
        }
        foreach (var dir in Directory.GetDirectories(Root))
        {
            if (dir.EndsWith(WorldBackups.RestoreOldSuffix, StringComparison.OrdinalIgnoreCase) || dir.EndsWith(WorldBackups.RestoreNewSuffix, StringComparison.OrdinalIgnoreCase)) continue;
            CleanTempFiles(dir);
            var info = TryRead(dir);
            if (info != null) list.Add(info);
            else GD.PushWarning($"[save] skipped unreadable save: {dir}");
        }
        return list.OrderByDescending(s => s.Meta.LastPlayedUtc).ToList();
    }

    /// <summary>The world of "Weiterspielen": the last played one this version can load (0.45), or null.</summary>
    public static SaveInfo LatestPlayable() => ListWorlds().FirstOrDefault(s => s.FormatProblem == null);

    public static SaveInfo CreateWorld(string name, WorldConfig config)
    {
        Directory.CreateDirectory(Root);
        int next = 1;
        foreach (var dir in Directory.GetDirectories(Root, "World_*"))
        {
            if (int.TryParse(Path.GetFileName(dir).AsSpan(6), out int n)) next = Math.Max(next, n + 1);
        }
        string folder = Path.Combine(Root, $"World_{next:000}");
        Directory.CreateDirectory(folder);
        foreach (var sub in SubFolders) Directory.CreateDirectory(Path.Combine(folder, sub));

        var now = DateTime.UtcNow;
        var meta = new WorldMetadata
        {
            Name = name,
            SchemaVersion = Game.WorldFormat.Current,
            CreatedUtc = now,
            LastPlayedUtc = now,
            GameVersion = GameVersion(),
        };
        WriteJsonAtomic(Path.Combine(folder, "metadata.json"), meta);
        WriteJsonAtomic(Path.Combine(folder, "world_config.json"), config);
        WriteJsonAtomic(Path.Combine(folder, "mod_manifest.json"), new ModManifest());
        GD.Print($"[save] created {folder} ({name}, seed {config.Seed}, {config.Width}x{config.Height})");
        return new SaveInfo { FolderPath = folder, Meta = meta, Config = config };
    }

    /// <summary>Finds a save by its world name (case-insensitive); the most recently played one if several match.</summary>
    public static SaveInfo FindWorld(string name) =>
        ListWorlds().FirstOrDefault(s => string.Equals(s.Meta.Name?.Trim(), name?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The local player's file (players/local.json), or with <paramref name="playerId"/> a guest's
    /// file players/&lt;PlayerId&gt;.json on a host or dedicated server. Null if missing or unreadable.
    /// </summary>
    public static PlayerState LoadPlayer(SaveInfo save, string playerId = null)
    {
        string path = PlayerPath(save, playerId);
        try
        {
            // 0.20: a player file still waiting in the background writer is read from there (newest state, no stall).
            if (Writer.TryGetPending(path, out var pending)) return JsonSerializer.Deserialize<PlayerState>(pending, Json);
            if (File.Exists(path)) return JsonSerializer.Deserialize<PlayerState>(File.ReadAllText(path), Json);
        }
        catch (Exception e)
        {
            GD.PushWarning($"[save] player file {Path.GetFileName(path)} unreadable, using spawn: {e.Message}");
        }
        return null;
    }

    /// <summary>
    /// Writes one player file (atomic) in the background (0.20); a world save waiting in the writer takes it along.
    /// <paramref name="playerId"/> null = players/local.json.
    /// </summary>
    public static void SavePlayer(SaveInfo save, string playerId, PlayerState player)
    {
        var batch = new SaveBatch(save.FolderPath, "player");
        batch.Add(JsonFile(PlayerPath(save, playerId), player));
        batch.Done = r =>
        {
            if (!r.Ok) GD.PushWarning($"[save] player file {playerId ?? "local"} not saved: {r.Error}");
        };
        Writer.Enqueue(batch);
    }

    /// <summary>
    /// Saves the world: resource changes per region, item piles, buildings, units, the entities files, the player
    /// and the updated metadata. <paramref name="addPlaySeconds"/> is added to the play time.
    /// <paramref name="player"/> null (dedicated server) keeps players/local.json as it is.
    /// 0.20: only the capture runs here (main thread, one point in time: small files as bytes, big ones as private
    /// copies); the files are written in the background by <see cref="Writer"/> (all temp files validated before any
    /// old file is replaced). <paramref name="done"/> runs on the main thread when they are on disk (or failed: then
    /// every old file is still there). Returns the queued batch.
    /// </summary>
    public static SaveBatch Save(SaveInfo save, PlayerState player, double addPlaySeconds, World.WorldSession session = null, Action<SaveResult> done = null)
    {
        long t0 = Stopwatch.GetTimestamp();
        string folder = save.FolderPath;
        var batch = new SaveBatch(folder, session != null ? "world" : "metadata") { Prepare = () => RotateBackup(folder) };
        if (session != null)
        {
            Capture(batch, "chunks", () => batch.AddRange(session.Changes.CaptureSave(ChunksFolder(save))));
            Capture(batch, "item_piles.json", () => batch.Add(session.Piles.CaptureSave(EntitiesFolder(save))));
            if (session.Buildings != null) Capture(batch, "buildings.json", () => batch.Add(session.Buildings.CaptureSave(EntitiesFolder(save))));
            if (session.Units != null) Capture(batch, "units.json", () => batch.Add(session.Units.CaptureSave(EntitiesFolder(save)))); // 0.11: worker units
            WorldExtras.Capture(save, session, batch);
            if (session.Clock != null) save.Meta.WorldHours = Math.Round(session.Clock.TotalHours, 5);
            if (session.Clock != null) save.Meta.Season = Game.SeasonRules.Key(session.Clock.Season); // 0.19
        }
        save.Meta.LastPlayedUtc = DateTime.UtcNow;
        save.Meta.PlayTimeSeconds += addPlaySeconds;
        save.Meta.GameVersion = GameVersion();
        save.Meta.ModifierContractVersion = Game.ModifierPipeline.ContractVersion; // 0.16: Regelvertrag 2.0
        if (player != null) batch.Add(JsonFile(PlayerPath(save, null), player));
        batch.Add(JsonFile(Path.Combine(folder, "metadata.json"), save.Meta)); // replaced last
        batch.CaptureMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        string name = save.FolderName;
        batch.Done = r =>
        {
            foreach (var w in r.Warnings) GD.PushWarning($"[save] {w}");
            if (r.Ok)
                GD.Print(FormattableString.Invariant($"[save] {name}: {r.Files} files, {r.Bytes / 1048576.0:0.00} MB written; capture {r.CaptureMs:0.0} ms (main thread), write {r.WriteMs:0} ms (background){(r.Requests > 1 ? $", {r.Requests} requests coalesced" : "")}"));
            else GD.PushWarning($"[save] {name}: not saved, the previous files stay: {r.Error}");
            done?.Invoke(r);
        };
        Writer.Enqueue(batch);
        return batch;
    }

    /// <summary>One store's part of a capture; a store that cannot be serialised is reported and keeps its old file.</summary>
    internal static void Capture(SaveBatch batch, string what, Action capture)
    {
        try
        {
            capture();
        }
        catch (Exception e)
        {
            batch.Warnings.Add($"{what}: not saved ({e.Message})");
        }
    }

    /// <summary>A JSON file of the save (indented, camelCase) with the parse check of <see cref="WriteJsonAtomic"/>.</summary>
    static SaveFile JsonFile<T>(string path, T value) =>
        new(path, new UTF8Encoding(false).GetBytes(JsonSerializer.Serialize(value, Json)), tmp =>
        {
            using (JsonDocument.Parse(File.ReadAllText(tmp))) { }
        });

    /// <summary>Loads resource changes and item piles of a save (missing files = untouched world).</summary>
    public static void LoadWorldState(SaveInfo save, Game.WorldChanges changes, Game.PileStore piles)
    {
        WaitForWrites("load"); // 0.20: never read a save while it is being written
        changes.Load(ChunksFolder(save));
        if (changes.LastError != null) GD.PushWarning($"[save] chunks: {changes.LastError}");
        try
        {
            piles.Load(EntitiesFolder(save));
        }
        catch (Exception e)
        {
            GD.PushWarning($"[save] item piles unreadable, starting without: {e.Message}");
        }
        GD.Print($"[save] world state: {changes.Count} changed resource nodes, {piles.All.Count} item piles");
    }

    /// <summary>Loads the placed buildings of a save (missing file = none).</summary>
    public static void LoadBuildings(SaveInfo save, Game.BuildingStore buildings)
    {
        WaitForWrites("load");
        try
        {
            buildings.Load(EntitiesFolder(save));
        }
        catch (Exception e)
        {
            GD.PushWarning($"[save] buildings unreadable, starting without: {e.Message}");
        }
        GD.Print($"[save] buildings: {buildings.All.Count}");
    }

    public static string ChunksFolder(SaveInfo save) => Path.Combine(save.FolderPath, "chunks");
    public static string EntitiesFolder(SaveInfo save) => Path.Combine(save.FolderPath, "entities");

    public static void DeleteWorld(SaveInfo save)
    {
        if (!WorldNames.IsInside(Root, save.FolderPath)) // 0.13: strict check (not the root, not a sibling folder)
            throw new InvalidOperationException("Refusing to delete a folder outside the save root.");
        WaitForWrites("delete");
        Directory.Delete(save.FolderPath, recursive: true);
        GD.Print($"[save] deleted {save.FolderPath}");
    }

    /// <summary>
    /// 0.13 world list: gives a save a new display name (metadata.json only; the folder and every
    /// other file stay, so the save keeps loading). Returns "" or the reason it was refused.
    /// </summary>
    public static string RenameWorld(SaveInfo save, string newName)
    {
        WaitForWrites("rename");
        var others = ListWorlds().Select(s => (s.FolderPath, s.Meta.Name));
        string problem = WorldNames.Problem(others, newName, save.FolderPath);
        if (problem.Length > 0) return problem;
        try
        {
            string clean;
            if (File.Exists(Path.Combine(save.FolderPath, "metadata.json"))) clean = WorldNames.RenameMetadata(save.FolderPath, newName);
            else
            {
                // Recovered from a backup: write the metadata we have, with the new name.
                clean = WorldNames.Clean(newName);
                save.Meta.Name = clean;
                WriteJsonAtomic(Path.Combine(save.FolderPath, "metadata.json"), save.Meta);
            }
            GD.Print($"[save] renamed {save.FolderName}: '{save.Meta.Name}' -> '{clean}'");
            save.Meta.Name = clean;
            return "";
        }
        catch (Exception e)
        {
            GD.PushWarning($"[save] rename of {save.FolderName} failed: {e.Message}");
            return "Umbenennen fehlgeschlagen: " + e.Message;
        }
    }

    static string PlayerPath(SaveInfo save, string playerId = null)
    {
        if (playerId != null && !Net.NetRules.IsValidPlayerId(playerId))
            throw new ArgumentException($"invalid player id '{playerId}'", nameof(playerId));
        return Path.Combine(save.FolderPath, "players", (playerId ?? "local") + ".json");
    }

    static SaveInfo TryRead(string dir)
    {
        var meta = TryJson<WorldMetadata>(Path.Combine(dir, "metadata.json"));
        var config = TryJson<WorldConfig>(Path.Combine(dir, "world_config.json"));
        if (meta != null && config != null) return new SaveInfo { FolderPath = dir, Meta = meta, Config = config };

        // Recovery: newest backup that holds a readable copy.
        string backups = Path.Combine(dir, "backups");
        if (Directory.Exists(backups))
        {
            foreach (var b in Directory.GetDirectories(backups).OrderByDescending(d => d))
            {
                meta ??= TryJson<WorldMetadata>(Path.Combine(b, "metadata.json"));
                config ??= TryJson<WorldConfig>(Path.Combine(b, "world_config.json"));
                if (meta != null && config != null)
                    return new SaveInfo { FolderPath = dir, Meta = meta, Config = config, Recovered = true };
            }
        }
        return null;
    }

    static T TryJson<T>(string path) where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    static void WriteJsonAtomic<T>(string path, T value)
    {
        string json = JsonSerializer.Serialize(value, Json);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, json, new UTF8Encoding(false));
        using (JsonDocument.Parse(File.ReadAllText(tmp))) { } // validate before replacing
        File.Move(tmp, path, overwrite: true);
    }

    static void RotateBackup(string folder)
    {
        string backups = Path.Combine(folder, "backups");
        Directory.CreateDirectory(backups);
        string target = Path.Combine(backups, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));
        if (Directory.Exists(target)) return;
        Directory.CreateDirectory(target);
        foreach (var file in new[] { "metadata.json", "world_config.json", Path.Combine("players", "local.json"), Path.Combine("entities", "item_piles.json") })
        {
            string src = Path.Combine(folder, file);
            if (File.Exists(src)) File.Copy(src, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        }
        // Guests of a host or dedicated server (players/<PlayerId>.json) go to backups/<time>/players/.
        string players = Path.Combine(folder, "players");
        if (Directory.Exists(players))
        {
            foreach (var src in Directory.EnumerateFiles(players, "*.json"))
            {
                if (string.Equals(Path.GetFileName(src), "local.json", StringComparison.OrdinalIgnoreCase)) continue;
                Directory.CreateDirectory(Path.Combine(target, "players"));
                File.Copy(src, Path.Combine(target, "players", Path.GetFileName(src)), overwrite: true);
            }
        }
        foreach (var old in Directory.GetDirectories(backups).OrderByDescending(d => d).Skip(BackupsKept))
        {
            try { Directory.Delete(old, true); } catch (IOException) { }
        }
    }

    static void CleanTempFiles(string dir)
    {
        foreach (var tmp in Directory.EnumerateFiles(dir, "*.tmp", SearchOption.AllDirectories))
        {
            try { File.Delete(tmp); } catch (IOException) { }
        }
    }

    /// <summary>Version of the running game (project setting application/config/version).</summary>
    public static string GameVersion() => (string)ProjectSettings.GetSetting("application/config/version", "0.1.0");

    /// <summary>Stable 32-bit seed from user text: numbers are taken as-is, other text is hashed (FNV-1a).</summary>
    public static int SeedFromText(string text)
    {
        text = (text ?? "").Trim();
        if (int.TryParse(text, out int n)) return n;
        uint h = 2166136261;
        foreach (byte b in Encoding.UTF8.GetBytes(text))
        {
            h ^= b;
            h *= 16777619;
        }
        return unchecked((int)h);
    }
}
