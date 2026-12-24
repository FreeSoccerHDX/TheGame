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
/// Every file is written atomically: temp file, validate, replace. Before a save replaces the files, the state
/// they hold goes into a backup of kind "Zwischenstand" (0.49: the whole world, WorldBackups.CreateRolling).
/// </summary>
public static partial class SaveSystem
{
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
        foreach (var dir in Directory.GetDirectories(Root).Concat(WorldsElsewhere()))
        {
            if (dir.EndsWith(WorldBackups.RestoreOldSuffix, StringComparison.OrdinalIgnoreCase) || dir.EndsWith(WorldBackups.RestoreNewSuffix, StringComparison.OrdinalIgnoreCase)) continue;
            CleanTempFiles(dir);
            var info = TryRead(dir) ?? Unreadable(dir); // 0.49: a damaged world stays visible
            if (info != null) list.Add(info);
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
        ListWorlds().Where(s => string.Equals(s.Meta.Name?.Trim(), name?.Trim(), StringComparison.OrdinalIgnoreCase)).OrderBy(s => s.Unreadable != null).FirstOrDefault();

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
        string path = batch.Files[0].Path;
        var bytes = batch.Files[0].Bytes;
        batch.Done = r =>
        {
            foreach (var w in r.Warnings) GD.PushWarning($"[save] {w}");
            if (r.Ok) UnsavedPlayers.Remove(path);
            else
            {
                UnsavedPlayers[path] = bytes; // 0.49: kept for the next try and for a save at another place
                GD.PushWarning($"[save] player file {playerId ?? "local"} not saved: {r.Error}");
            }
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
        string folder = save.FolderPath;
        var batch = CaptureWorld(save, player, addPlaySeconds, session);
        // 0.49: a folder that holds files of two points in time (a part missing, a write that stopped halfway) is no
        // state worth keeping: the rolling copy of the last good one stays.
        batch.Prepare = () =>
        {
            if (!MixedFolders.ContainsKey(folder)) WorldBackups.CreateRolling(folder);
        };
        string name = save.FolderName;
        batch.Done = r =>
        {
            foreach (var w in r.Warnings) GD.PushWarning($"[save] {w}");
            if (r.Mixed) MixedFolders[folder] = true;
            else if (r.Complete) MixedFolders.TryRemove(folder, out _);
            if (r.Ok && !r.Complete) GD.PushWarning($"[save] {name}: incomplete, old files stay for: {string.Join(", ", r.Missing)}");
            if (r.Ok)
                GD.Print(FormattableString.Invariant($"[save] {name}: {r.Files} files, {r.Bytes / 1048576.0:0.00} MB written; capture {r.CaptureMs:0.0} ms (main thread), write {r.WriteMs:0} ms (background){(r.Requests > 1 ? $", {r.Requests} requests coalesced" : "")}"));
            else GD.PushWarning($"[save] {name}: not saved, the previous files stay: {r.Error}");
            done?.Invoke(r);
        };
        Writer.Enqueue(batch);
        return batch;
    }

    /// <summary>Everything a save of the world writes, captured now (main thread). Also counts the play time and stamps the metadata.</summary>
    static SaveBatch CaptureWorld(SaveInfo save, PlayerState player, double addPlaySeconds, World.WorldSession session)
    {
        long t0 = Stopwatch.GetTimestamp();
        var batch = new SaveBatch(save.FolderPath, session != null ? "world" : "metadata");
        if (session != null)
        {
            CaptureStores(batch, save, session);
            if (session.Clock != null) save.Meta.WorldHours = Math.Round(session.Clock.TotalHours, 5);
            if (session.Clock != null) save.Meta.Season = Game.SeasonRules.Key(session.Clock.Season); // 0.19
        }
        save.Meta.LastPlayedUtc = DateTime.UtcNow;
        save.Meta.PlayTimeSeconds += addPlaySeconds;
        save.Meta.GameVersion = GameVersion();
        save.Meta.ModifierContractVersion = Game.ModifierPipeline.ContractVersion; // 0.16: Regelvertrag 2.0
        if (player != null) batch.Add(JsonFile(PlayerPath(save, null), player));
        batch.Add(JsonFile(Path.Combine(save.FolderPath, "metadata.json"), save.Meta)); // replaced last
        batch.CaptureMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        return batch;
    }

    /// <summary>The stores of a running world. A store that cannot be serialised keeps its old file and makes the save incomplete.</summary>
    static void CaptureStores(SaveBatch batch, SaveInfo save, World.WorldSession session)
    {
        Capture(batch, "chunks", () => batch.AddRange(session.Changes.CaptureSave(ChunksFolder(save))));
        Capture(batch, "item_piles.json", () => batch.Add(session.Piles.CaptureSave(EntitiesFolder(save))));
        if (session.Buildings != null) Capture(batch, "buildings.json", () => batch.Add(session.Buildings.CaptureSave(EntitiesFolder(save))));
        if (session.Units != null) Capture(batch, "units.json", () => batch.Add(session.Units.CaptureSave(EntitiesFolder(save)))); // 0.11: worker units
        WorldExtras.Capture(save, session, batch);
    }

    /// <summary>One store's part of a capture (<see cref="SaveBatch.Capture"/>).</summary>
    internal static void Capture(SaveBatch batch, string what, Action capture)
    {
        if (TestBreakPart == what) capture = () => throw new InvalidOperationException("test");
        batch.Capture(what, capture);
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
        if (!WorldNames.IsInside(Root, save.FolderPath) && !WorldsElsewhere().Contains(save.FolderPath, StringComparer.OrdinalIgnoreCase)) // 0.13: strict check (not the root, not a sibling folder)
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

        // Recovery: the newest backup that holds a readable copy.
        foreach (var b in WorldBackups.List(dir, withDetails: false))
        {
            meta ??= ParseJson<WorldMetadata>(WorldBackups.ReadEntry(b.Path, "metadata.json"));
            config ??= ParseJson<WorldConfig>(WorldBackups.ReadEntry(b.Path, "world_config.json"));
            if (meta != null && config != null)
                return new SaveInfo { FolderPath = dir, Meta = meta, Config = config, Recovered = true };
        }
        return null;
    }

    static T ParseJson<T>(string json) where T : class
    {
        try
        {
            return json == null ? null : JsonSerializer.Deserialize<T>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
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
        SaveWriter.Commit(tmp, path); // retries while something else reads the old file
    }

    static void CleanTempFiles(string dir)
    {
        try
        {
            foreach (var tmp in Directory.EnumerateFiles(dir, "*.tmp", SearchOption.AllDirectories))
            {
                try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { GD.PushWarning($"[save] {dir}: {e.Message}"); } // one locked folder must not hide the others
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
