using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ModularSandbox.Game;

// 0.39 clearing marks (demolish tool "Abreißen / Markieren", key Entf).
//
// A clan marks trees and rocks with the demolish tool (click or drag a rectangle); its workers then fell and mine every
// marked one completely, like they tear down a building: woodcutter huts, gatherer zones, the demand rules and the slope
// limit do not count, and a full store does not stop them (the goods lie as piles at the stump). Marks belong to a clan,
// every member sees and changes them. Authority: GameAuthority.ClearMarks.cs; saved in entities/clearmarks.json (missing
// file = no marks; worlds before 0.39 load). Marks vanish when the node is gone, whoever felled it.

/// <summary>Numbers and German texts of the clearing marks (authority, build menu, tests).</summary>
public static class ClearMarkRules
{
    /// <summary>Most nodes one rectangle (one command) marks; the nearest to its start are taken.</summary>
    public const int MaxPerRect = 200;
    /// <summary>Most marks of a clan at the same time.</summary>
    public const int MaxPerTeam = 600;
    /// <summary>Workers the job board sends to one marked node.</summary>
    public const int WorkersPerNode = 2;
    /// <summary>Urgency on the job board (the same as a tear-down).</summary>
    public const double Urgency = 0.55;
    /// <summary>Idle workers come from this far for a mark (an explicit wish: farther than JobRules.MaxJobDistance).</summary>
    public const double MaxDistance = 250;
    /// <summary>Workers per team and board scan that compare the marks (keeps thousands of idle workers cheap).</summary>
    public const int ChecksPerBoard = 64;
    /// <summary>First wait (play seconds) after a worker found no way to a marked node; doubles up to <see cref="RetryMax"/>.</summary>
    public const double RetryFirst = 10, RetryMax = 300;
    /// <summary>A worker that failed this often in a row (shut in somewhere) leaves the marks alone for <see cref="WorkerPause"/> seconds.</summary>
    public const int WorkerFails = 4;
    public const double WorkerPause = 60;
    /// <summary>A felled node opens the way: marks within this distance are tried again at once.</summary>
    public const double ReopenRadius = 12;

    public const string TextLimit = "Mehr als 600 Markierungen gehen nicht – lass die Arbeiter erst einige räumen";
    public const string TextNothing = "Hier steht nichts mehr zum Markieren";
    public const string TextNoBoard = "Markiert – Arbeiter brauchen dafür Stufe 2 (Forschung)";
    public const string TextAllOff = "Markiert – aber alle Aufgaben stehen auf „Aus“";

    /// <summary>Wait after the n-th failure (1 = the first).</summary>
    public static double RetrySeconds(int fails) => Math.Min(RetryMax, RetryFirst * Math.Pow(2, Math.Clamp(fails - 1, 0, 10)));

    /// <summary>"3 Bäume", "1 Baum, 2 Felsen" ("" for nothing).</summary>
    public static string CountText(int trees, int rocks)
    {
        string t = trees <= 0 ? "" : trees == 1 ? "1 Baum" : $"{trees} Bäume";
        string r = rocks <= 0 ? "" : rocks == 1 ? "1 Felsen" : $"{rocks} Felsen"; // "der Felsen", plural the same
        return t.Length > 0 && r.Length > 0 ? $"{t}, {r}" : t + r;
    }

    public static string CountText(IEnumerable<ResourceId> ids)
    {
        int trees = 0, rocks = 0;
        foreach (var id in ids)
            if (id.Kind == ResourceKind.Tree) trees++;
            else rocks++;
        return CountText(trees, rocks);
    }

    /// <summary>
    /// What a rectangle (or a click, one node) does: all of them marked already = remove the marks, otherwise mark the ones
    /// that are not; <paramref name="forceRemove"/> (Umschalt held) only removes. Empty list = nothing to do.
    /// </summary>
    public static (bool Remove, List<ResourceId> Ids) Plan(IReadOnlyList<ResourceId> nodes, Func<ResourceId, bool> marked, bool forceRemove)
    {
        var on = nodes.Where(marked).Distinct().ToList();
        if (forceRemove || on.Count == nodes.Distinct().Count()) return (true, on);
        return (false, nodes.Where(n => !marked(n)).Distinct().ToList());
    }
}

/// <summary>The marks of the local clan as the server sent them (ClearMarksEvent; view side).</summary>
public sealed class ClearMarkSet
{
    readonly HashSet<ResourceId> _ids = new();
    public event Action Changed;
    /// <summary>Raised by every event (views rebuild).</summary>
    public int Version { get; private set; }
    public IReadOnlyCollection<ResourceId> Ids => _ids;
    public int Count => _ids.Count;
    public bool Has(ResourceId id) => _ids.Contains(id);

    public void Apply(bool full, IEnumerable<ResourceId> added, IEnumerable<ResourceId> removed)
    {
        if (full) _ids.Clear();
        _ids.ExceptWith(removed ?? Enumerable.Empty<ResourceId>());
        _ids.UnionWith(added ?? Enumerable.Empty<ResourceId>());
        Version++;
        Changed?.Invoke();
    }
}

/// <summary>Marked nodes per clan: the authority's store (entities/clearmarks.json).</summary>
public sealed class ClearMarkStore
{
    public const string FileName = "clearmarks.json";
    const int FileVersion = 1;

    readonly SortedDictionary<int, HashSet<ResourceId>> _teams = new();
    static readonly HashSet<ResourceId> None = new();

    public string LastError { get; private set; }
    public bool FromFile { get; private set; }

    /// <summary>Teams with marks.</summary>
    public IReadOnlyCollection<int> Teams => _teams.Keys;
    public int Count => _teams.Values.Sum(s => s.Count);
    public int CountOf(int team) => Of(team).Count;
    /// <summary>Marks of a clan (do not change; empty if none).</summary>
    public IReadOnlySet<ResourceId> Of(int team) => _teams.TryGetValue(team, out var s) ? s : None;
    public bool Has(int team, ResourceId id) => _teams.TryGetValue(team, out var s) && s.Contains(id);

    /// <summary>Adds a mark; false if it was there or the clan's limit is reached.</summary>
    public bool Add(int team, ResourceId id)
    {
        if (!_teams.TryGetValue(team, out var s)) _teams[team] = s = new HashSet<ResourceId>();
        return s.Count < ClearMarkRules.MaxPerTeam && s.Add(id);
    }

    public bool Remove(int team, ResourceId id)
    {
        if (!_teams.TryGetValue(team, out var s) || !s.Remove(id)) return false;
        if (s.Count == 0) _teams.Remove(team);
        return true;
    }

    public bool Clear(int team) => _teams.Remove(team);

    sealed class FileDto
    {
        public int Version { get; set; }
        /// <summary>Team id → marked nodes ("T:12,-7", "R:3,4").</summary>
        public Dictionary<string, List<string>> Teams { get; set; } = new();
    }

    /// <summary>Loads entities/clearmarks.json (missing file = no marks; worlds before 0.39).</summary>
    public void Load(string entitiesFolder)
    {
        FromFile = false;
        LastError = null;
        _teams.Clear();
        if (string.IsNullOrEmpty(entitiesFolder)) return;
        string path = Path.Combine(entitiesFolder, FileName);
        if (!File.Exists(path)) return;
        try
        {
            var file = JsonSerializer.Deserialize<FileDto>(GameJson.StripBom(File.ReadAllText(path)), GameJson.Read)
                       ?? throw new InvalidDataException("empty document");
            if (file.Version > FileVersion) throw new InvalidDataException($"version {file.Version} is newer than {FileVersion}");
            foreach (var (key, list) in file.Teams ?? new Dictionary<string, List<string>>())
            {
                if (!int.TryParse(key, out int team) || list == null) continue;
                foreach (string text in list)
                    if (ResourceId.TryParse(text, out var id)) Add(team, id);
            }
            FromFile = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException)
        {
            _teams.Clear();
            LastError = $"{FileName}: unreadable, skipped ({e.Message})";
        }
    }

    /// <summary>Async save (0.20 pattern): serialised now, written by the SaveWriter. Null when there is nothing to keep.</summary>
    public SaveFile CaptureSave(string entitiesFolder)
    {
        if (string.IsNullOrEmpty(entitiesFolder)) throw new ArgumentException("no entities folder given");
        string path = Path.Combine(entitiesFolder, FileName);
        if (Count == 0 && !File.Exists(path)) return null;
        var file = new FileDto { Version = FileVersion };
        foreach (var (team, set) in _teams)
            if (set.Count > 0)
                file.Teams[team.ToString(System.Globalization.CultureInfo.InvariantCulture)] =
                    set.OrderBy(i => i.Kind).ThenBy(i => i.GX).ThenBy(i => i.GZ).Select(i => i.ToString()).ToList();
        int count = file.Teams.Values.Sum(l => l.Count);
        string json = JsonSerializer.Serialize(file, GameJson.WriteIndented);
        return new SaveFile(path, GameJson.Utf8(json), tmp =>
        {
            var back = JsonSerializer.Deserialize<FileDto>(File.ReadAllText(tmp), GameJson.Read);
            if (back == null || back.Version != FileVersion || (back.Teams?.Values.Sum(l => l.Count) ?? 0) != count)
                throw new InvalidDataException("validation of the written clearing marks failed");
        });
    }

    /// <summary>Writes entities/clearmarks.json now (only when there is something to keep); problems go to LastError.</summary>
    public void Save(string entitiesFolder)
    {
        LastError = null;
        if (string.IsNullOrEmpty(entitiesFolder)) return;
        try
        {
            var f = CaptureSave(entitiesFolder);
            if (f == null) return;
            Directory.CreateDirectory(entitiesFolder);
            f.WriteNow();
            f.Written?.Invoke();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException or ArgumentException)
        {
            LastError = $"{FileName}: not saved ({e.Message})";
        }
    }
}
