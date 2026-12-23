using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gnomeworks.Game;

// Data mods (roadmap stage 5, concept 13.2 "Modding-Ebenen", level 1: data only).
// A mod is a folder with mod.json and data/*.json in the formats of the game's own data files;
// its entries add new ids or replace existing ones (whole entry). Pure C#: file access lives in
// Core/ModLoader.cs, this file holds the rules (manifest, order, merge, hash, compatibility).

/// <summary>mod.json of a mod.</summary>
public sealed class ModDescriptor
{
    /// <summary>Stable id (letters, digits, '.', '_', '-'), e.g. "example".</summary>
    public string Id { get; set; }
    public string Name { get; set; }
    public string Version { get; set; } = "1.0";
    public string Description { get; set; } = "";
    public bool Enabled { get; set; } = true;
    /// <summary>0.18 script mods (optional): script files in scripts/ to run, in this order; null = every scripts/*.lua by name.</summary>
    public List<string> Scripts { get; set; }
}

/// <summary>Id, version and content hash of an active mod (sent by the server on join).</summary>
public sealed record ModRef(string Id, string Version, string Hash, string Name = null)
{
    public override string ToString() => $"{Id} {Version} [{Hash}]";
}

/// <summary>The raw content of a mod folder (read by the loader).</summary>
public sealed class ModSource
{
    /// <summary>Folder (absolute OS path) the mod came from.</summary>
    public string Folder { get; set; }
    /// <summary>"res" (bundled with the game) or "user" (user mods folder).</summary>
    public string Origin { get; set; } = "user";
    public string ManifestJson { get; set; }
    /// <summary>0.49: replaces "enabled" of mod.json (tests switch the example mod on), null = as written there.</summary>
    public bool? EnabledOverride { get; set; }
    /// <summary>Data file name ("items.json") → text.</summary>
    public Dictionary<string, string> DataFiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>File names inside icons/ (e.g. "bench.png").</summary>
    public HashSet<string> IconFiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>0.18: script file name inside scripts/ ("dawn.lua") → text.</summary>
    public Dictionary<string, string> ScriptFiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>A mod that passed the manifest check.</summary>
public sealed class LoadedMod
{
    public ModDescriptor Manifest { get; init; }
    public ModSource Source { get; init; }
    public string Hash { get; init; }
    public string Id => Manifest.Id;
    public ModRef Ref => new(Manifest.Id, Manifest.Version, Hash, Manifest.Name);
    public override string ToString() => $"{Manifest.Name} {Manifest.Version}";
}

/// <summary>Rules of the mod system.</summary>
public static class ModRules
{
    /// <summary>Data files a mod may contain (in load order).</summary>
    public static readonly string[] DataFiles = { "items.json", "resources.json", "recipes.json", "buildings.json", "entities.json", "ages.json", "techs.json", "troops.json", "events.json", "wiki.json" }; // 0.17: events, 0.42: help wiki, 0.45: troops

    static readonly JsonNodeOptions NodeOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>The wrapper key of a data file ("items.json" → "items"), null if mods cannot change that file.</summary>
    public static string WrapperKey(string fileName)
    {
        foreach (var f in DataFiles)
        {
            if (string.Equals(f, fileName, StringComparison.OrdinalIgnoreCase)) return f[..^5];
        }
        return null;
    }

    public static bool IsValidId(string id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 64) return false;
        foreach (char c in id)
        {
            if (!(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '.' or '_' or '-')) return false;
        }
        return true;
    }

    /// <summary>Parses mod.json; null (and a warning) when it is missing, broken or has no valid id.</summary>
    public static ModDescriptor ParseManifest(string json, string where, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            warnings.Add($"{where}: mod.json missing");
            return null;
        }
        ModDescriptor m;
        try
        {
            m = JsonSerializer.Deserialize<ModDescriptor>(GameJson.StripBom(json), GameJson.Read);
        }
        catch (JsonException e)
        {
            warnings.Add($"{where}: mod.json is not valid JSON ({e.Message})");
            return null;
        }
        if (m == null || !IsValidId(m.Id?.Trim()))
        {
            warnings.Add($"{where}: mod.json without a valid id (letters, digits, . _ -)");
            return null;
        }
        m.Id = m.Id.Trim();
        if (string.IsNullOrWhiteSpace(m.Name)) m.Name = m.Id;
        if (string.IsNullOrWhiteSpace(m.Version)) m.Version = "1.0";
        m.Description ??= "";
        return m;
    }

    /// <summary>
    /// Content hash of a mod: SHA-256 over id, version and the data files (sorted by name, line
    /// endings normalised), first 12 hex digits. Icons are not part of it (cosmetic).
    /// </summary>
    public static string Hash(ModDescriptor m, IReadOnlyDictionary<string, string> dataFiles)
    {
        var sb = new StringBuilder();
        sb.Append(m.Id).Append('\n').Append(m.Version).Append('\n');
        foreach (var (name, text) in dataFiles.OrderBy(kv => kv.Key.ToLowerInvariant(), StringComparer.Ordinal))
        {
            sb.Append(name.ToLowerInvariant()).Append('\n');
            sb.Append(GameJson.StripBom(text ?? "").Replace("\r\n", "\n").Replace('\r', '\n')).Append('\n');
        }
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(bytes, 0, 6).ToLowerInvariant();
    }

    /// <summary>
    /// Active mods from the sources: manifest checked, disabled ones left out, ordered by id. Two
    /// sources with the same id: the user folder wins over the bundled one (warning).
    /// </summary>
    public static List<LoadedMod> Resolve(IEnumerable<ModSource> sources, List<string> warnings, List<ModDescriptor> disabled = null)
    {
        var byId = new Dictionary<string, LoadedMod>(StringComparer.OrdinalIgnoreCase);
        foreach (var src in sources.OrderBy(s => s.Origin == "user" ? 1 : 0))
        {
            var m = ParseManifest(src.ManifestJson, src.Folder, warnings);
            if (m == null) continue;
            if (!(src.EnabledOverride ?? m.Enabled))
            {
                disabled?.Add(m);
                byId.Remove(m.Id);
                continue;
            }
            if (byId.ContainsKey(m.Id)) warnings.Add($"{m.Id}: found twice, using {src.Folder}");
            foreach (var name in src.DataFiles.Keys)
            {
                if (WrapperKey(name) == null) warnings.Add($"{m.Id}: data/{name} is not a known data file, ignored");
            }
            var files = src.DataFiles.Where(kv => WrapperKey(kv.Key) != null).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
            byId[m.Id] = new LoadedMod { Manifest = m, Source = src, Hash = Hash(m, ScriptRules.WithScripts(files, src)) }; // 0.18: scripts count too
        }
        return byId.Values.OrderBy(x => x.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Merges the entries of the mods' version of <paramref name="fileName"/> into the base JSON:
    /// same id = the mod's entry replaces the earlier one in place, new id = appended. Mods in the
    /// given order (later wins). Icon file names that exist in the mod's icons/ folder become
    /// absolute paths. Other top-level fields of the base (e.g. handcraftMultiplier) stay.
    /// Broken mod files are skipped with a warning. Returns the base unchanged if no mod has the file.
    /// </summary>
    public static string Merge(string fileName, string baseJson, IReadOnlyList<LoadedMod> mods, List<string> warnings)
    {
        string key = WrapperKey(fileName);
        if (key == null || mods == null || !mods.Any(m => m.Source.DataFiles.ContainsKey(fileName))) return baseJson;

        var docOptions = GameJson.Document;
        JsonNode root;
        try
        {
            root = JsonNode.Parse(GameJson.StripBom(baseJson ?? ""), NodeOptions, docOptions);
        }
        catch (JsonException)
        {
            return baseJson; // the database reports the broken base file itself
        }
        JsonArray list = ArrayOf(root, key, out var wrapped);
        if (list == null) return baseJson;

        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < list.Count; i++)
        {
            string id = IdOf(list[i]);
            if (id != null) index[id] = i;
        }

        foreach (var mod in mods)
        {
            if (!mod.Source.DataFiles.TryGetValue(fileName, out var text)) continue;
            JsonArray modList;
            try
            {
                modList = ArrayOf(JsonNode.Parse(GameJson.StripBom(text), NodeOptions, docOptions), key, out _);
            }
            catch (JsonException e)
            {
                warnings.Add($"{mod.Id}: data/{fileName} is not valid JSON, skipped ({e.Message})");
                continue;
            }
            if (modList == null)
            {
                warnings.Add($"{mod.Id}: data/{fileName} has no \"{key}\" list, skipped");
                continue;
            }
            foreach (var entry in modList)
            {
                string id = IdOf(entry);
                if (id == null)
                {
                    warnings.Add($"{mod.Id}: data/{fileName}: entry without id skipped");
                    continue;
                }
                var copy = entry.DeepClone();
                RewriteIcon(copy.AsObject(), mod);
                if (index.TryGetValue(id, out int at)) list[at] = copy;
                else
                {
                    list.Add(copy);
                    index[id] = list.Count - 1;
                }
            }
        }
        return (wrapped ? root : list).ToJsonString();
    }

    static JsonArray ArrayOf(JsonNode root, string key, out bool wrapped)
    {
        wrapped = false;
        if (root is JsonArray a) return a;
        if (root is JsonObject o)
        {
            foreach (var (name, value) in o)
            {
                if (string.Equals(name, key, StringComparison.OrdinalIgnoreCase) && value is JsonArray inner)
                {
                    wrapped = true;
                    return inner;
                }
            }
        }
        return null;
    }

    static string IdOf(JsonNode node)
    {
        if (node is not JsonObject o) return null;
        foreach (var (name, value) in o)
        {
            if (string.Equals(name, "id", StringComparison.OrdinalIgnoreCase) && value is JsonValue v && v.TryGetValue(out string s) && !string.IsNullOrWhiteSpace(s))
                return s.Trim();
        }
        return null;
    }

    static void RewriteIcon(JsonObject o, LoadedMod mod)
    {
        string iconKey = o.Select(p => p.Key).FirstOrDefault(k => string.Equals(k, "icon", StringComparison.OrdinalIgnoreCase));
        if (iconKey == null || o[iconKey] is not JsonValue v || !v.TryGetValue(out string file) || string.IsNullOrWhiteSpace(file)) return;
        if (!mod.Source.IconFiles.Contains(file) || string.IsNullOrEmpty(mod.Source.Folder)) return;
        o[iconKey] = System.IO.Path.Combine(mod.Source.Folder, "icons", file).Replace('\\', '/');
    }

    /// <summary>German text for the menu: "Mods: 1 geladen – Beispiel-Mod 1.0" ("Mods: keine" when empty).</summary>
    public static string Summary(IReadOnlyList<LoadedMod> mods) =>
        mods == null || mods.Count == 0 ? "Mods: keine" : $"Mods: {mods.Count} geladen – {string.Join(", ", mods.Select(m => m.ToString()))}";

    /// <summary>Compact list for logs and tests: "example 1.0 [hash], …" or "none".</summary>
    public static string ListText(IEnumerable<ModRef> mods)
    {
        var list = (mods ?? Enumerable.Empty<ModRef>()).OrderBy(m => m.Id, StringComparer.Ordinal).Select(m => m.ToString()).ToList();
        return list.Count == 0 ? "none" : string.Join(", ", list);
    }

    /// <summary>
    /// Compares the server's mods with the own ones (id, version, hash). Null = they match, else a
    /// German text for the player ("Mods passen nicht zum Server: …").
    /// </summary>
    public static string Mismatch(IEnumerable<ModRef> server, IEnumerable<ModRef> own)
    {
        var s = (server ?? Enumerable.Empty<ModRef>()).Where(m => m != null).ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);
        var o = (own ?? Enumerable.Empty<ModRef>()).Where(m => m != null).ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);
        var parts = new List<string>();
        foreach (var m in s.Values.OrderBy(m => m.Id, StringComparer.Ordinal))
        {
            if (!o.TryGetValue(m.Id, out var mine)) parts.Add($"dir fehlt „{Label(m)}“");
            else if (mine.Version != m.Version) parts.Add($"„{Label(m)}“ hat eine andere Version (Server {m.Version}, du {mine.Version})");
            else if (!string.Equals(mine.Hash, m.Hash, StringComparison.OrdinalIgnoreCase)) parts.Add($"„{Label(m)}“ hat anderen Inhalt");
        }
        foreach (var m in o.Values.OrderBy(m => m.Id, StringComparer.Ordinal))
        {
            if (!s.ContainsKey(m.Id)) parts.Add($"der Server hat „{Label(m)}“ nicht");
        }
        return parts.Count == 0 ? null : "Mods passen nicht zum Server: " + string.Join("; ", parts) + ".";
    }

    static string Label(ModRef m) => $"{(string.IsNullOrWhiteSpace(m.Name) ? m.Id : m.Name)} {m.Version}";
}

/// <summary>The active mods of this process (set by the loader; read by the network layer).</summary>
public static class ModRegistry
{
    public static IReadOnlyList<ModRef> Active { get; set; } = Array.Empty<ModRef>();
}

/// <summary>0.18 script mods: which script files of a mod run (manifest field "scripts", else scripts/*.lua by name).</summary>
public static class ScriptRules
{
    /// <summary>The data files plus the mod's script files as "scripts/&lt;name&gt;" (for the content hash; unchanged without scripts).</summary>
    public static IReadOnlyDictionary<string, string> WithScripts(Dictionary<string, string> files, ModSource src)
    {
        if (src?.ScriptFiles == null || src.ScriptFiles.Count == 0) return files;
        var all = new Dictionary<string, string>(files, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, text) in src.ScriptFiles) all["scripts/" + name] = text;
        return all;
    }

    /// <summary>The scripts a mod runs, in order; warnings for listed files that do not exist.</summary>
    public static List<ScriptSource> SourcesOf(ModDescriptor m, ModSource src, List<string> warnings = null)
    {
        var list = new List<ScriptSource>();
        if (m == null || src?.ScriptFiles == null) return list;
        IEnumerable<string> names = (IEnumerable<string>)m.Scripts ?? src.ScriptFiles.Keys.Where(k => k.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)).OrderBy(k => k, StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (!src.ScriptFiles.TryGetValue(name.Trim(), out var code))
            {
                warnings?.Add($"{m.Id}: scripts/{name} not found");
                continue;
            }
            list.Add(new ScriptSource { ModId = m.Id, ModName = m.Name, File = name.Trim(), Code = code });
        }
        return list;
    }
}
