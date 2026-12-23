using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gnomeworks.Game;

// 0.18 (roadmap stage 44): checks the data files of the active mods against the known schemas of
// the game's data files: broken JSON, entries without id, missing required fields, references to
// items/buildings/techs/ages/recipes/events that neither the game nor an active mod defines.
// Pure C#; results are ModMessages with file and line for the mod manager.

/// <summary>Ids of the game and the mods by kind ("item", "building", "tech", ...).</summary>
public sealed class ModIdIndex
{
    readonly Dictionary<string, HashSet<string>> _byKind = new(StringComparer.Ordinal);
    /// <summary>Ids the base game defines (to tell "replaces" from "adds").</summary>
    readonly Dictionary<string, HashSet<string>> _base = new(StringComparer.Ordinal);

    public bool Has(string kind, string id)
    {
        if (string.IsNullOrEmpty(id)) return false;
        if (kind == "item" && id.StartsWith("village.", StringComparison.Ordinal)) return true; // stockpile-only goods (Nahrung, Wasser)
        return _byKind.TryGetValue(kind, out var set) && set.Contains(id);
    }

    public bool IsBase(string kind, string id) => _base.TryGetValue(kind, out var set) && set.Contains(id);

    public void Add(string kind, string id, bool isBase = false)
    {
        if (string.IsNullOrEmpty(id)) return;
        if (!_byKind.TryGetValue(kind, out var set)) _byKind[kind] = set = new HashSet<string>(StringComparer.Ordinal);
        set.Add(id);
        if (!isBase) return;
        if (!_base.TryGetValue(kind, out var b)) _base[kind] = b = new HashSet<string>(StringComparer.Ordinal);
        b.Add(id);
    }

    public int Count(string kind) => _byKind.TryGetValue(kind, out var set) ? set.Count : 0;

    /// <summary>Adds the ids of a data file text (broken text adds nothing).</summary>
    public void AddFile(string fileName, string json, bool isBase)
    {
        var schema = ModValidator.SchemaOf(fileName);
        if (schema == null) return;
        try
        {
            var list = ModValidator.TryList(fileName, json, out _);
            if (list == null) return;
            foreach (var e in list)
            {
                string id = ModValidator.StringField(e as JsonObject, "id");
                if (id != null) Add(schema.Kind, id, isBase);
            }
        }
        catch (Exception x) when (x is InvalidOperationException or ArgumentException or FormatException)
        {
            // unreadable entries (e.g. a property twice) add no ids; the file check reports them
        }
    }
}

/// <summary>Required fields and references of one data file.</summary>
public sealed record DataSchema(string File, string Kind, string[] Required, (string Path, string Kind)[] Refs);

public static class ModValidator
{
    /// <summary>
    /// The schemas of the moddable data files (ModRules.DataFiles). Paths: "cost[].item" = field item
    /// of every element of the list cost; "requires[]" = every string of the list requires.
    /// </summary>
    public static readonly DataSchema[] Schemas =
    {
        new("items.json", "item", new[] { "id", "name" }, new[] { ("workerCost[].item", "item"), ("workerStation", "building") }),
        new("resources.json", "resource", new[] { "id", "name" }, new[] { ("perUnit[].item", "item"), ("onDepleted[].item", "item") }),
        new("recipes.json", "recipe", new[] { "id", "outputs" }, new[] { ("inputs[].item", "item"), ("outputs[].item", "item") }),
        new("buildings.json", "building", new[] { "id", "name" }, new[] { ("cost[].item", "item"), ("trainCost[].item", "item"), ("age", "age"), ("requires[]", "tech") }),
        new("entities.json", "entity", new[] { "id", "name" }, Array.Empty<(string, string)>()),
        new("ages.json", "age", new[] { "id", "name" }, new[] { ("cost[].item", "item"), ("upgradeLevel2[].item", "item"), ("upgradeLevel3[].item", "item"), ("requires[]", "tech"), ("buildings[]", "building"), ("building", "building") }),
        new("techs.json", "tech", new[] { "id", "name" }, new[] { ("age", "age"), ("building", "building"), ("cost[].item", "item"), ("requires[]", "tech"), ("unlocks[]", "building|recipe|item"), ("icon", "item") }),
        new("troops.json", "troop", new[] { "id", "name", "building" }, new[] { ("building", "building"), ("tech", "tech"), ("age", "age"), ("cost[].item", "item") }), // 0.45
        new("events.json", "event", new[] { "id", "title" }, new[] { ("next[].event", "event"), ("choices[].next[].event", "event"), ("choices[].cost[].item", "item") }),
        new("wiki.json", "wiki", new[] { "id" }, Array.Empty<(string, string)>()), // 0.42 help wiki ("see" may name generated entries)
    };

    static readonly JsonNodeOptions NodeOptions = new() { PropertyNameCaseInsensitive = true };

    public static DataSchema SchemaOf(string fileName) =>
        Schemas.FirstOrDefault(s => string.Equals(s.File, fileName, StringComparison.OrdinalIgnoreCase));

    /// <summary>German name of a kind for messages.</summary>
    public static string KindLabel(string kind) => kind switch
    {
        "item" => "Gegenstand",
        "building" => "Gebäude",
        "tech" => "Forschung",
        "age" => "Zeitalter",
        "recipe" => "Rezept",
        "event" => "Ereignis",
        "wiki" => "Hilfe-Eintrag",
        "resource" => "Rohstoff",
        "entity" => "Objekt",
        "troop" => "Truppe",
        "building|recipe" => "Gebäude oder Rezept",
        _ => kind,
    };

    /// <summary>The entry list of a data file (wrapped or bare), null when broken (<paramref name="error"/> set).</summary>
    public static JsonArray TryList(string fileName, string json, out JsonException error)
    {
        error = null;
        string key = ModRules.WrapperKey(fileName);
        try
        {
            var root = JsonNode.Parse(GameJson.StripBom(json ?? ""), NodeOptions, GameJson.Document);
            if (root is JsonArray a) return a;
            if (root is JsonObject o && key != null)
            {
                foreach (var (name, value) in o)
                    if (string.Equals(name, key, StringComparison.OrdinalIgnoreCase) && value is JsonArray inner) return inner;
            }
            return null;
        }
        catch (JsonException e)
        {
            error = e;
            return null;
        }
    }

    internal static JsonNode Field(JsonObject o, string name)
    {
        if (o == null) return null;
        foreach (var (k, v) in o)
            if (string.Equals(k, name, StringComparison.OrdinalIgnoreCase)) return v;
        return null;
    }

    internal static string StringField(JsonObject o, string name) =>
        Field(o, name) is JsonValue v && v.TryGetValue(out string s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;

    /// <summary>The string values at a path like "cost[].item", "requires[]" or "age".</summary>
    static IEnumerable<string> Values(JsonNode node, string path)
    {
        var parts = path.Split('.');
        IEnumerable<JsonNode> current = new[] { node };
        foreach (var part in parts)
        {
            bool list = part.EndsWith("[]", StringComparison.Ordinal);
            string name = list ? part[..^2] : part;
            var next = new List<JsonNode>();
            foreach (var n in current)
            {
                var v = Field(n as JsonObject, name);
                if (v == null) continue;
                if (list && v is JsonArray arr) next.AddRange(arr.Where(x => x != null));
                else if (!list) next.Add(v);
            }
            current = next;
        }
        foreach (var n in current)
            if (n is JsonValue v && v.TryGetValue(out string s) && !string.IsNullOrWhiteSpace(s)) yield return s.Trim();
    }

    /// <summary>Checks one data file of a mod. <paramref name="known"/> must contain the ids of the game and of every active mod.</summary>
    public static void ValidateFile(string modId, string fileName, string json, ModIdIndex known, List<ModMessage> into)
    {
        string where = "data/" + fileName;
        var schema = SchemaOf(fileName);
        if (schema == null) return; // unknown files are reported by the resolver
        string text = GameJson.StripBom(json ?? "");
        var list = TryList(fileName, text, out var error);
        if (error != null)
        {
            int line = (int)(error.LineNumber ?? -1) + 1;
            long col = (error.BytePositionInLine ?? -1) + 1;
            into.Add(new ModMessage(ModSeverity.Error, modId, $"{where} ist kein gültiges JSON{(line > 0 ? $" (Zeile {line}, Zeichen {col})" : "")} – die Datei wird übersprungen", where, Math.Max(line, 0)));
            return;
        }
        if (list == null)
        {
            into.Add(new ModMessage(ModSeverity.Error, modId, $"{where} hat keine Liste „{ModRules.WrapperKey(fileName)}“ – die Datei wird übersprungen", where, 1));
            return;
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int index = 0, searchFrom = 0;
        foreach (var node in list)
        {
            index++;
            if (node is not JsonObject entry)
            {
                into.Add(new ModMessage(ModSeverity.Error, modId, $"{where}: Eintrag Nr. {index} ist kein Objekt – wird übersprungen", where, 0));
                continue;
            }
            string id = StringField(entry, "id");
            int pos = id == null ? -1 : FindIdPos(text, id, searchFrom);
            if (pos >= 0) searchFrom = pos + 1;
            int line = ModManifestInfo.LineAt(text, pos);
            if (id == null)
            {
                into.Add(new ModMessage(ModSeverity.Error, modId, $"{where}: Eintrag Nr. {index} hat kein Pflichtfeld „id“ – wird übersprungen", where, 0));
                continue;
            }
            if (!seen.Add(id)) into.Add(new ModMessage(ModSeverity.Warning, modId, $"{where}: „{id}“ ist doppelt; der letzte Eintrag gilt", where, line));
            if (known.IsBase(schema.Kind, id))
                into.Add(new ModMessage(ModSeverity.Info, modId, $"{where}: „{id}“ ersetzt den Eintrag des Spiels vollständig", where, line));
            foreach (var req in schema.Required)
            {
                if (req == "id") continue;
                var v = Field(entry, req);
                bool missing = v == null || (v is JsonValue jv && jv.TryGetValue(out string s) && string.IsNullOrWhiteSpace(s)) || (v is JsonArray arr && arr.Count == 0);
                if (missing) into.Add(new ModMessage(ModSeverity.Warning, modId, $"{where}: „{id}“ ohne Pflichtfeld „{req}“", where, line));
            }
            foreach (var (path, kind) in schema.Refs)
            {
                foreach (var target in Values(entry, path))
                {
                    var kinds = kind.Split('|');
                    if (kinds.Any(k => known.Has(k, target))) continue;
                    int refLine = ModManifestInfo.LineAt(text, ModManifestInfo.IndexOfQuoted(text, target, Math.Max(pos, 0)));
                    into.Add(new ModMessage(ModSeverity.Warning, modId,
                        $"{where}: „{id}“ verweist auf {KindLabel(kind)} „{target}“ – nicht gefunden ({path.Replace("[]", "")})", where, refLine > 0 ? refLine : line));
                }
            }
        }
    }

    /// <summary>Position of "id": "value" (any spacing) at or after <paramref name="from"/>.</summary>
    static int FindIdPos(string text, string id, int from)
    {
        int i = from;
        while ((i = ModManifestInfo.IndexOfKey(text, "id", i)) >= 0)
        {
            int colon = text.IndexOf(':', i);
            int q = colon < 0 ? -1 : text.IndexOf('"', colon + 1);
            if (q >= 0 && string.CompareOrdinal(text, q + 1, id, 0, id.Length) == 0 && q + 1 + id.Length < text.Length && text[q + 1 + id.Length] == '"') return i;
            i += 4;
        }
        return from > 0 ? FindIdPos(text, id, 0) : -1;
    }
}
