using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Gnomeworks.Game;

// Generic entities (roadmap stage 5 "Test-Entity"): data type (data/entities.json) → placed
// entity (EntityStore, saved in entities/entities.json) → view (EntityView) → network (snapshot).
// The first and only type is the signpost at the world spawn. Pure C#.

/// <summary>An entity type from entities.json.</summary>
public sealed class EntityDef
{
    /// <summary>Stable id "entity.…", never rename (saves refer to it).</summary>
    public string Id { get; set; }
    /// <summary>German display name.</summary>
    public string Name { get; set; }
    public string Description { get; set; } = "";
    /// <summary>Model id for the view ("signpost"); unknown = a simple post.</summary>
    public string Model { get; set; }
    /// <summary>Default text shown above the entity (German); an entity may have its own.</summary>
    public string Label { get; set; } = "";
    /// <summary>Placed automatically at the spawn of a new world.</summary>
    public bool AtSpawn { get; set; }
}

/// <summary>All entity types (loaded by GameData from data/entities.json plus mods).</summary>
public static class EntityDatabase
{
    static Dictionary<string, EntityDef> _byId = new(StringComparer.Ordinal);
    static List<EntityDef> _all = new();

    public static IReadOnlyList<EntityDef> All => _all;
    public static IReadOnlyList<string> Warnings { get; private set; } = Array.Empty<string>();

    /// <summary>{"entities": [...]} or a bare array; a later entry with the same id wins.</summary>
    public static void LoadFromJson(string json)
    {
        var warnings = new List<string>();
        var defs = GameJson.ReadList<EntityDef>(json, "entities", warnings);
        var byId = new Dictionary<string, EntityDef>(StringComparer.Ordinal);
        var order = new List<EntityDef>();
        foreach (var def in defs)
        {
            if (string.IsNullOrWhiteSpace(def.Id))
            {
                warnings.Add("entity without id skipped");
                continue;
            }
            def.Id = def.Id.Trim();
            if (string.IsNullOrWhiteSpace(def.Name)) def.Name = def.Id;
            def.Description ??= "";
            def.Label ??= "";
            if (byId.TryGetValue(def.Id, out var old))
            {
                warnings.Add($"{def.Id}: defined twice, the later entry wins");
                order[order.IndexOf(old)] = def;
            }
            else order.Add(def);
            byId[def.Id] = def;
        }
        _byId = byId;
        _all = order;
        Warnings = warnings.AsReadOnly();
    }

    public static EntityDef Get(string id) => id != null && _byId.TryGetValue(id, out var d) ? d : null;
}

/// <summary>A placed entity: id, type and world position.</summary>
public sealed class Entity
{
    public long Id { get; set; }
    /// <summary>Entity type id (EntityDef.Id).</summary>
    public string Type { get; set; }
    public double X { get; set; }
    public double Z { get; set; }
    /// <summary>Rotation around the vertical axis in radians.</summary>
    public float Facing { get; set; }
    /// <summary>Own label text, null = the type's label.</summary>
    public string Label { get; set; }

    public Entity Clone() => (Entity)MemberwiseClone();

    /// <summary>Text above the entity: own label, else the type's label, else its name.</summary>
    public string DisplayLabel()
    {
        if (!string.IsNullOrWhiteSpace(Label)) return Label;
        var def = EntityDatabase.Get(Type);
        return def == null ? Type : !string.IsNullOrWhiteSpace(def.Label) ? def.Label : def.Name;
    }
}

/// <summary>The entities of a world (authority store on single player/host/server, a copy from the snapshot on a client).</summary>
public sealed class EntityStore
{
    public const string FileName = "entities.json";
    const int FileVersion = 1;

    readonly Dictionary<long, Entity> _byId = new();
    long _nextId = 1;

    public IReadOnlyCollection<Entity> All => _byId.Values;
    /// <summary>True when Load found a file (an empty file counts: the world was already set up).</summary>
    public bool FromFile { get; private set; }
    public string LastError { get; private set; }

    public Entity Add(Entity e)
    {
        e.Id = _nextId++;
        _byId[e.Id] = e;
        return e;
    }

    public Entity Get(long id) => _byId.TryGetValue(id, out var e) ? e : null;

    /// <summary>Copy of a snapshot list (client side).</summary>
    public static EntityStore FromList(IEnumerable<Entity> list)
    {
        var store = new EntityStore();
        foreach (var e in list ?? Enumerable.Empty<Entity>())
        {
            if (e == null) continue;
            store._byId[e.Id] = e.Clone();
            store._nextId = Math.Max(store._nextId, e.Id + 1);
        }
        return store;
    }

    /// <summary>Places every type with atSpawn = true near (x, z) (a new world, or an old one without entities file).</summary>
    public int PlaceSpawnEntities(double x, double z)
    {
        int n = 0;
        foreach (var def in EntityDatabase.All.Where(d => d.AtSpawn))
        {
            if (_byId.Values.Any(e => e.Type == def.Id)) continue;
            // A little to the north-east of the spawn point, so the player does not stand inside it.
            Add(new Entity { Type = def.Id, X = x + 3.0 + n * 2.0, Z = z - 3.0, Facing = 0.6f });
            n++;
        }
        return n;
    }

    sealed class FileDto
    {
        public int Version { get; set; }
        public long NextId { get; set; }
        public List<Entity> Entities { get; set; } = new();
    }

    /// <summary>Loads entities/entities.json (missing file = none, FromFile false).</summary>
    public void Load(string entitiesFolder)
    {
        _byId.Clear();
        _nextId = 1;
        FromFile = false;
        LastError = null;
        if (string.IsNullOrEmpty(entitiesFolder)) return;
        string path = Path.Combine(entitiesFolder, FileName);
        if (!File.Exists(path)) return;
        FromFile = true;
        try
        {
            var file = JsonSerializer.Deserialize<FileDto>(GameJson.StripBom(File.ReadAllText(path)), GameJson.Read);
            if (file == null || file.Version > FileVersion)
            {
                LastError = $"{FileName}: unreadable or newer version, skipped";
                return;
            }
            foreach (var e in file.Entities ?? new List<Entity>())
            {
                if (e == null || string.IsNullOrWhiteSpace(e.Type) || !double.IsFinite(e.X) || !double.IsFinite(e.Z)) continue;
                _byId[e.Id] = e;
                _nextId = Math.Max(_nextId, e.Id + 1);
            }
            _nextId = Math.Max(_nextId, file.NextId);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            SaveFile.MarkUnreadable(path);
            LastError = $"{FileName}: unreadable, skipped ({ex.Message})";
        }
    }

    /// <summary>Writes entities/entities.json atomically.</summary>
    public void Save(string entitiesFolder) => CaptureSave(entitiesFolder).WriteNow();

    /// <summary>0.20 async save: entities/entities.json serialised now (main thread), written by the <see cref="SaveWriter"/>.</summary>
    public SaveFile CaptureSave(string entitiesFolder)
    {
        var dto = new FileDto { Version = FileVersion, NextId = _nextId, Entities = _byId.Values.OrderBy(e => e.Id).ToList() };
        string json = JsonSerializer.Serialize(dto, GameJson.WriteIndented);
        return new SaveFile(Path.Combine(entitiesFolder, FileName), GameJson.Utf8(json));
    }
}
