using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Gnomeworks.Game;

/// <summary>
/// World statistics (roadmap stage 5, first real user of the <see cref="EventBus"/>): counts what
/// happened in a world on the authority side and is saved with it (world_state/stats.json).
/// Pure C#.
/// </summary>
public sealed class WorldStats : IDisposable
{
    public const string FileName = "stats.json";
    const int FileVersion = 1;

    public long TreesFelled { get; set; }
    public long RocksDepleted { get; set; }
    public long ItemsGathered { get; set; }
    public long ItemsCrafted { get; set; }
    public long BuildingsBuilt { get; set; }
    public long BuildingsRemoved { get; set; }
    public long VitalsWarnings { get; set; }

    readonly List<IDisposable> _subs = new();

    /// <summary>True while subscribed to a bus.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Attached => _subs.Count > 0;

    /// <summary>Subscribes the counters to <paramref name="bus"/> (detaches from an earlier bus first).</summary>
    public WorldStats Attach(EventBus bus)
    {
        Detach();
        _subs.Add(bus.Subscribe<NodeDepleted>(e =>
        {
            if (e.Tree) TreesFelled++;
            else RocksDepleted++;
        }));
        _subs.Add(bus.Subscribe<ItemsGained>(e =>
        {
            if (e.Source == "gather") ItemsGathered += Math.Max(0, e.Count);
        }));
        _subs.Add(bus.Subscribe<ItemsCrafted>(e => ItemsCrafted += Math.Max(1, e.OutputCount)));
        _subs.Add(bus.Subscribe<BuildingPlaced>(_ => BuildingsBuilt++));
        _subs.Add(bus.Subscribe<BuildingRemoved>(_ => BuildingsRemoved++));
        _subs.Add(bus.Subscribe<VitalsLow>(_ => VitalsWarnings++));
        return this;
    }

    public void Detach()
    {
        foreach (var s in _subs) s.Dispose();
        _subs.Clear();
    }

    public void Dispose() => Detach();

    /// <summary>German one-liner for the debug window.</summary>
    public string Summary() =>
        $"Bäume gefällt {TreesFelled} · Felsen abgebaut {RocksDepleted} · gesammelt {ItemsGathered} · hergestellt {ItemsCrafted} · gebaut {BuildingsBuilt} (abgerissen {BuildingsRemoved})";

    sealed class FileDto
    {
        public int Version { get; set; }
        public WorldStats Stats { get; set; }
    }

    /// <summary>Reads folder/stats.json; missing or unreadable file = zeros.</summary>
    public static WorldStats Load(string folder)
    {
        string path = string.IsNullOrEmpty(folder) ? null : Path.Combine(folder, FileName);
        if (path == null || !File.Exists(path)) return new WorldStats();
        try
        {
            var dto = JsonSerializer.Deserialize<FileDto>(GameJson.StripBom(File.ReadAllText(path)), GameJson.Read);
            return dto?.Stats ?? new WorldStats();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            SaveFile.MarkUnreadable(path);
            return new WorldStats();
        }
    }

    /// <summary>Writes folder/stats.json atomically.</summary>
    public void Save(string folder) => CaptureSave(folder).WriteNow();

    /// <summary>0.20 async save: stats.json serialised now (main thread), written by the <see cref="SaveWriter"/>.</summary>
    public SaveFile CaptureSave(string folder)
    {
        string json = JsonSerializer.Serialize(new FileDto { Version = FileVersion, Stats = this }, GameJson.WriteIndented);
        return new SaveFile(Path.Combine(folder, FileName), GameJson.Utf8(json));
    }
}
