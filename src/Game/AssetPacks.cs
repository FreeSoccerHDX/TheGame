using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ModularSandbox.Game;

// Asset packs (roadmap stage 45, concept 13.2 level 2: assets). A mod may ship icons, textures, sounds,
// music and simple models (glTF/glb) in its assets/ folder. The folder mirrors the game's res://assets/
// tree: a file there replaces the game file with the same path (the extension may differ, e.g. an .ogg
// for a .wav); new files are new assets. The optional "assets" section of mod.json gives the pack its
// own version and maps ids to files ("icons", "sounds", "models", "textures"). Pure C#: the Godot side
// (loading, fallback, caching) is Core/ModAssets.cs. Mods without assets are no asset pack.

/// <summary>Id, version and content hash of an active asset pack (sent by the server on join).</summary>
public sealed record AssetPackRef(string Id, string Version, string Hash, string Name = null, int Files = 0)
{
    public override string ToString() => $"{Id} {Version} [{Hash}]";
}

/// <summary>The optional "assets" section of mod.json.</summary>
public sealed class AssetSection
{
    /// <summary>Version of the pack (default: the mod's version).</summary>
    public string Version { get; set; }
    /// <summary>Item or building id → file in assets/ (e.g. "item.flint": "icons/flint_blue.png").</summary>
    public Dictionary<string, string> Icons { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Sound id (Sfx, e.g. "chop_wood") → file in assets/.</summary>
    public Dictionary<string, string> Sounds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Building id or "model" value of buildings.json → .glb/.gltf in assets/.</summary>
    public Dictionary<string, string> Models { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Building id → texture laid over the building's model (or a game texture path → file).</summary>
    public Dictionary<string, string> Textures { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>One asset pack: a mod with an assets/ folder or an "assets" section.</summary>
public sealed class AssetPack
{
    public string Id { get; init; }
    public string Name { get; init; }
    public string Version { get; init; }
    public string Hash { get; init; }
    /// <summary>Absolute folder of the pack's files (&lt;mod&gt;/assets).</summary>
    public string Root { get; init; }
    /// <summary>Known asset files: relative path, lower case, '/' → relative path as on disk.</summary>
    public Dictionary<string, string> Files { get; init; } = new(StringComparer.Ordinal);
    public AssetSection Section { get; init; } = new();
    public AssetPackRef Ref => new(Id, Version, Hash, Name, Files.Count);
    public override string ToString() => $"{Name} {Version}";

    /// <summary>Absolute path of a relative file of the pack (null when the pack does not have it).</summary>
    public string PathOf(string relative)
    {
        string key = AssetRules.Normalize(relative);
        return key != null && Files.TryGetValue(key, out var onDisk) ? System.IO.Path.Combine(Root ?? "", onDisk).Replace('\\', '/') : null;
    }
}

/// <summary>A file that may replace a game asset: which pack, which absolute file.</summary>
public sealed record AssetCandidate(string PackId, string PackName, string File);

/// <summary>Rules of asset packs: manifest section, file kinds, content hash, override order, compatibility.</summary>
public static class AssetRules
{
    public const string Folder = "assets";
    public static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".webp" };
    public static readonly string[] AudioExtensions = { ".ogg", ".wav" };
    public static readonly string[] ModelExtensions = { ".glb", ".gltf" };
    /// <summary>Largest file a pack may contain (bigger ones are ignored with a warning).</summary>
    public const long MaxFileBytes = 32L * 1024 * 1024;

    static readonly JsonNodeOptions NodeOptions = new() { PropertyNameCaseInsensitive = true };

    public static bool IsImage(string file) => HasExtension(file, ImageExtensions);
    public static bool IsAudio(string file) => HasExtension(file, AudioExtensions);
    public static bool IsModel(string file) => HasExtension(file, ModelExtensions);
    public static bool IsKnown(string file) => IsImage(file) || IsAudio(file) || IsModel(file);

    static bool HasExtension(string file, string[] list)
    {
        string ext = System.IO.Path.GetExtension(file ?? "").ToLowerInvariant();
        return list.Contains(ext);
    }

    /// <summary>"Assets\\Icons\\Flint.PNG" → "icons/flint.png"; strips res://assets/ and assets/; null for empty or "..".</summary>
    public static string Normalize(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string p = path.Trim().Replace('\\', '/').ToLowerInvariant();
        if (p.StartsWith("res://")) p = p[6..];
        while (p.StartsWith("/")) p = p[1..];
        if (p.StartsWith(Folder + "/")) p = p[(Folder.Length + 1)..];
        if (p.Length == 0 || p.Split('/').Any(s => s == "..")) return null;
        return p;
    }

    /// <summary>Normalized path without its extension ("icons/flint.png" → "icons/flint").</summary>
    public static string Stem(string path)
    {
        string p = Normalize(path);
        if (p == null) return null;
        int slash = p.LastIndexOf('/'), dot = p.LastIndexOf('.');
        return dot > slash ? p[..dot] : p;
    }

    /// <summary>Stem of an id-based path ("models/" + "building.hut" → "models/building.hut"; ids may contain dots, file names keep their extension rule).</summary>
    public static string IdStem(string prefix, string id)
    {
        string n = Normalize(prefix + id);
        return n != null && IsKnown(n) ? Stem(n) : n;
    }

    /// <summary>
    /// Reads the optional "assets" section of mod.json. Null when there is none (or mod.json is broken:
    /// the manifest check reports that). Unknown file kinds in the maps are warned and dropped.
    /// </summary>
    public static AssetSection ParseSection(string manifestJson, string modId, List<string> warnings)
    {
        JsonNode root;
        try
        {
            root = JsonNode.Parse(GameJson.StripBom(manifestJson ?? ""), NodeOptions, GameJson.Document);
        }
        catch (JsonException)
        {
            return null;
        }
        if (root is not JsonObject o) return null;
        var node = o.FirstOrDefault(p => string.Equals(p.Key, "assets", StringComparison.OrdinalIgnoreCase)).Value;
        if (node == null) return null;
        if (node is not JsonObject a)
        {
            warnings?.Add($"{modId}: „assets“ in mod.json ist kein Objekt und wird ignoriert");
            return null;
        }
        var s = new AssetSection();
        foreach (var (key, value) in a)
        {
            switch (key.ToLowerInvariant())
            {
                case "version":
                    s.Version = value is JsonValue v && v.TryGetValue(out string ver) ? ver?.Trim() : value?.ToJsonString();
                    break;
                case "icons": ReadMap(value, s.Icons, IsImage, modId, "icons", warnings); break;
                case "sounds": ReadMap(value, s.Sounds, IsAudio, modId, "sounds", warnings); break;
                case "models": ReadMap(value, s.Models, IsModel, modId, "models", warnings); break;
                case "textures": ReadMap(value, s.Textures, IsImage, modId, "textures", warnings); break;
            }
        }
        return s;
    }

    static void ReadMap(JsonNode node, Dictionary<string, string> into, Func<string, bool> kind, string modId, string name, List<string> warnings)
    {
        if (node is not JsonObject o)
        {
            warnings?.Add($"{modId}: „assets.{name}“ ist kein Objekt und wird ignoriert");
            return;
        }
        foreach (var (id, value) in o)
        {
            string file = value is JsonValue v && v.TryGetValue(out string f) ? f : null;
            if (string.IsNullOrWhiteSpace(id) || Normalize(file) == null || !kind(file))
            {
                warnings?.Add($"{modId}: assets.{name}.{id} = „{file}“ ist keine passende Datei und wird ignoriert");
                continue;
            }
            into[id.Trim()] = Normalize(file);
        }
    }

    /// <summary>
    /// Builds the pack of a mod from its "assets" section and the files under &lt;mod&gt;/assets
    /// (<paramref name="relativeFiles"/>, relative to that folder). Null when the mod has neither
    /// (an old mod without assets). Unknown file kinds, too big files and map entries that name a
    /// missing file are warned and left out. <paramref name="read"/> gives a file's bytes for the hash.
    /// </summary>
    public static AssetPack Build(string modId, string modName, string modVersion, string modFolder, string manifestJson,
        IEnumerable<string> relativeFiles, Func<string, byte[]> read, List<string> warnings, Func<string, long> size = null)
    {
        var section = ParseSection(manifestJson, modId, warnings);
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        string root = string.IsNullOrEmpty(modFolder) ? Folder : System.IO.Path.Combine(modFolder, Folder).Replace('\\', '/');
        foreach (var rel in relativeFiles ?? Enumerable.Empty<string>())
        {
            string key = Normalize(rel);
            if (key == null) continue;
            if (!IsKnown(key))
            {
                warnings?.Add($"{modId}: assets/{rel.Replace('\\', '/')} hat ein unbekanntes Format und wird ignoriert");
                continue;
            }
            if (size != null && size(System.IO.Path.Combine(root, rel)) > MaxFileBytes)
            {
                warnings?.Add($"{modId}: assets/{rel.Replace('\\', '/')} ist größer als {MaxFileBytes / (1024 * 1024)} MB und wird ignoriert");
                continue;
            }
            files[key] = rel.Replace('\\', '/');
        }
        if (section == null && files.Count == 0) return null;
        section ??= new AssetSection();
        foreach (var map in new[] { ("icons", section.Icons), ("sounds", section.Sounds), ("models", section.Models), ("textures", section.Textures) })
        {
            foreach (var (id, file) in map.Item2.ToList())
            {
                if (files.ContainsKey(file)) continue;
                warnings?.Add($"{modId}: assets.{map.Item1}.{id} verweist auf die fehlende Datei assets/{file} – das Spiel nutzt das Standard-Asset");
                map.Item2.Remove(id);
            }
        }
        string version = string.IsNullOrWhiteSpace(section.Version) ? (string.IsNullOrWhiteSpace(modVersion) ? "1.0" : modVersion) : section.Version;
        section.Version = version;
        string hash = Hash(version, section, files.Keys.Select(k => (k, SafeRead(read, System.IO.Path.Combine(root, files[k])))));
        return new AssetPack { Id = modId, Name = string.IsNullOrWhiteSpace(modName) ? modId : modName, Version = version, Hash = hash, Root = root, Files = files, Section = section };
    }

    static byte[] SafeRead(Func<string, byte[]> read, string path)
    {
        try
        {
            return read?.Invoke(path) ?? Array.Empty<byte>();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Encoding.UTF8.GetBytes("unreadable");
        }
    }

    /// <summary>
    /// Content hash of a pack: SHA-256 over the version, the id maps (sorted) and every file (sorted by
    /// relative path, lower case; path, length, bytes); the first 12 hex digits.
    /// </summary>
    public static string Hash(string version, AssetSection section, IEnumerable<(string Path, byte[] Bytes)> files)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Text(string t) => sha.AppendData(Encoding.UTF8.GetBytes(t));
        Text("assets\n" + (version ?? "") + "\n");
        if (section != null)
        {
            foreach (var (name, map) in new[] { ("icons", section.Icons), ("sounds", section.Sounds), ("models", section.Models), ("textures", section.Textures) })
            {
                foreach (var (id, file) in map.OrderBy(kv => kv.Key.ToLowerInvariant(), StringComparer.Ordinal))
                    Text($"{name}:{id.ToLowerInvariant()}={file}\n");
            }
        }
        foreach (var (path, bytes) in (files ?? Enumerable.Empty<(string, byte[])>()).OrderBy(f => Normalize(f.Item1), StringComparer.Ordinal))
        {
            var b = bytes ?? Array.Empty<byte>();
            Text($"{Normalize(path)}\n{b.Length}\n");
            sha.AppendData(b);
        }
        return Convert.ToHexString(sha.GetHashAndReset(), 0, 6).ToLowerInvariant();
    }

    /// <summary>
    /// First magic bytes of a file that fit its extension (PNG, JPEG, WebP, Ogg, RIFF/WAVE, glb, glTF
    /// JSON). Broken files are refused before Godot tries them (no engine errors, clean fallback).
    /// </summary>
    public static bool LooksValid(string file, byte[] head)
    {
        if (head == null || head.Length < 4) return false;
        bool Starts(params byte[] m) => head.Length >= m.Length && m.Select((x, i) => head[i] == x).All(x => x);
        bool Ascii(int at, string s) => head.Length >= at + s.Length && Encoding.ASCII.GetString(head, at, s.Length) == s;
        return System.IO.Path.GetExtension(file ?? "").ToLowerInvariant() switch
        {
            ".png" => Starts(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A),
            ".jpg" or ".jpeg" => Starts(0xFF, 0xD8, 0xFF),
            ".webp" => Ascii(0, "RIFF") && Ascii(8, "WEBP"),
            ".ogg" => Ascii(0, "OggS"),
            ".wav" => Ascii(0, "RIFF") && Ascii(8, "WAVE"),
            ".glb" => Ascii(0, "glTF"),
            ".gltf" => Encoding.UTF8.GetString(head).TrimStart('﻿', ' ', '\t', '\r', '\n').StartsWith("{"),
            _ => false,
        };
    }

    /// <summary>
    /// Tries the candidates in order (latest pack first) and returns the first that loads. Every
    /// failure is reported with a German warning; null when none works (the caller keeps the game's
    /// own asset). Never throws for a broken file.
    /// </summary>
    public static T FirstLoaded<T>(IEnumerable<AssetCandidate> candidates, Func<string, T> load, Action<string> warn, string what) where T : class
    {
        foreach (var c in candidates ?? Enumerable.Empty<AssetCandidate>())
        {
            T result = null;
            string reason = null;
            try
            {
                result = load(c.File);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException or FormatException)
            {
                reason = e.Message;
            }
            if (result != null) return result;
            warn?.Invoke(Warning(c, what, reason));
        }
        return null;
    }

    /// <summary>German warning: „Asset-Paket „X“: assets/icons/flint.png (Icon item.flint) kann nicht geladen werden – Standard wird verwendet“.</summary>
    public static string Warning(AssetCandidate c, string what, string reason = null) =>
        $"Asset-Paket „{c.PackName}“: {Shorten(c.File)} ({what}) kann nicht geladen werden{(string.IsNullOrEmpty(reason) ? "" : $" ({reason})")} – Standard wird verwendet";

    static string Shorten(string file)
    {
        string f = (file ?? "").Replace('\\', '/');
        int at = f.LastIndexOf("/" + Folder + "/", StringComparison.OrdinalIgnoreCase);
        return at >= 0 ? f[(at + 1)..] : System.IO.Path.GetFileName(f);
    }

    /// <summary>Compact list for logs and tests: "asset_example 1.0 [hash], …" or "none".</summary>
    public static string ListText(IEnumerable<AssetPackRef> packs)
    {
        var list = (packs ?? Enumerable.Empty<AssetPackRef>()).Where(p => p != null).OrderBy(p => p.Id, StringComparer.Ordinal).Select(p => p.ToString()).ToList();
        return list.Count == 0 ? "none" : string.Join(", ", list);
    }

    /// <summary>
    /// Compares the server's asset packs with the own ones (version and hash). Null = they match, else
    /// a German text for the player that names the pack, the server's and the own version.
    /// </summary>
    public static string Mismatch(IEnumerable<AssetPackRef> server, IEnumerable<AssetPackRef> own)
    {
        var s = Index(server);
        var o = Index(own);
        var parts = new List<string>();
        foreach (var p in s.Values.OrderBy(p => p.Id, StringComparer.Ordinal))
        {
            if (!o.TryGetValue(p.Id, out var mine)) parts.Add($"dir fehlt „{Label(p)}“ (Server Version {p.Version})");
            else if (mine.Version != p.Version || !string.Equals(mine.Hash, p.Hash, StringComparison.OrdinalIgnoreCase))
                parts.Add($"„{Label(p)}“: Server Version {p.Version} [{p.Hash}], du Version {mine.Version} [{mine.Hash}]");
        }
        foreach (var p in o.Values.OrderBy(p => p.Id, StringComparer.Ordinal))
        {
            if (!s.ContainsKey(p.Id)) parts.Add($"der Server hat „{Label(p)}“ nicht (du Version {p.Version})");
        }
        return parts.Count == 0 ? null : "Asset-Pakete passen nicht zum Server: " + string.Join("; ", parts) + ".";
    }

    static Dictionary<string, AssetPackRef> Index(IEnumerable<AssetPackRef> list)
    {
        var d = new Dictionary<string, AssetPackRef>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in list ?? Enumerable.Empty<AssetPackRef>())
            if (p != null && !string.IsNullOrEmpty(p.Id)) d[p.Id] = p;
        return d;
    }

    static string Label(AssetPackRef p) => string.IsNullOrWhiteSpace(p.Name) ? p.Id : p.Name;
}

/// <summary>
/// Override resolution over the active packs in mod load order: a later pack wins over an earlier one,
/// the game's own asset comes last. Every query lists the candidates latest pack first, so a broken
/// file falls back to the next pack and finally to the game.
/// </summary>
public sealed class AssetTable
{
    readonly List<AssetPack> _packs;

    public AssetTable(IEnumerable<AssetPack> packsInLoadOrder) => _packs = (packsInLoadOrder ?? Enumerable.Empty<AssetPack>()).Where(p => p != null).ToList();

    public IReadOnlyList<AssetPack> Packs => _packs;
    public bool IsEmpty => _packs.Count == 0;

    /// <summary>Replacements of the game file <paramref name="gamePath"/> ("res://assets/textures/x.png", "icons/x.png"); any extension of the same kind.</summary>
    public List<AssetCandidate> ForPath(string gamePath)
    {
        var list = new List<AssetCandidate>();
        string stem = AssetRules.Stem(gamePath);
        if (stem == null || _packs.Count == 0) return list;
        Func<string, bool> kind = AssetRules.IsImage(gamePath) ? AssetRules.IsImage : AssetRules.IsAudio(gamePath) ? AssetRules.IsAudio : AssetRules.IsModel(gamePath) ? AssetRules.IsModel : AssetRules.IsKnown;
        for (int i = _packs.Count - 1; i >= 0; i--) AddPathHits(_packs[i], stem, kind, list);
        return list;
    }

    static void AddPathHits(AssetPack p, string stem, Func<string, bool> kind, List<AssetCandidate> into)
    {
        foreach (var key in p.Files.Keys.Where(k => kind(k) && AssetRules.Stem(k) == stem).OrderBy(k => k, StringComparer.Ordinal))
            into.Add(new AssetCandidate(p.Id, p.Name, p.PathOf(key)));
    }

    static void AddMapHit(AssetPack p, Dictionary<string, string> map, string id, List<AssetCandidate> into)
    {
        if (!string.IsNullOrEmpty(id) && map.TryGetValue(id, out var file) && p.PathOf(file) is { } path) into.Add(new AssetCandidate(p.Id, p.Name, path));
    }

    /// <summary>Icon of an item or building: per pack (latest first) the id map, then icons/&lt;file&gt;.</summary>
    public List<AssetCandidate> Icon(string id, string iconFile)
    {
        var list = new List<AssetCandidate>();
        string stem = string.IsNullOrWhiteSpace(iconFile) || System.IO.Path.IsPathRooted(iconFile) ? null : AssetRules.Stem("icons/" + iconFile);
        for (int i = _packs.Count - 1; i >= 0; i--)
        {
            AddMapHit(_packs[i], _packs[i].Section.Icons, id, list);
            if (stem != null) AddPathHits(_packs[i], stem, AssetRules.IsImage, list);
        }
        return list;
    }

    /// <summary>Model of a building: per pack the id map (model value, then building id), then models/&lt;model value or id&gt;.</summary>
    public List<AssetCandidate> Model(string model, string buildingId)
    {
        var list = new List<AssetCandidate>();
        for (int i = _packs.Count - 1; i >= 0; i--)
        {
            var p = _packs[i];
            foreach (var key in new[] { model, buildingId }.Where(k => !string.IsNullOrWhiteSpace(k)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                AddMapHit(p, p.Section.Models, key, list);
                AddPathHits(p, AssetRules.IdStem("models/", key), AssetRules.IsModel, list);
            }
        }
        return list.DistinctBy(c => c.File).ToList();
    }

    /// <summary>Texture laid over a building model: per pack the id map, then textures/&lt;building id&gt;.</summary>
    public List<AssetCandidate> BuildingTexture(string buildingId)
    {
        var list = new List<AssetCandidate>();
        for (int i = _packs.Count - 1; i >= 0; i--)
        {
            AddMapHit(_packs[i], _packs[i].Section.Textures, buildingId, list);
            if (!string.IsNullOrWhiteSpace(buildingId)) AddPathHits(_packs[i], AssetRules.IdStem("textures/buildings/", buildingId), AssetRules.IsImage, list);
        }
        return list;
    }

    /// <summary>
    /// Sound sets of a sound id, latest pack first: the id map's file, else audio/sfx/&lt;id&gt; plus its
    /// variants &lt;id&gt;_1 … &lt;id&gt;_9. A pack's set replaces the game's whole set.
    /// </summary>
    public List<(AssetPack Pack, List<AssetCandidate> Files)> Sounds(string soundId)
    {
        var result = new List<(AssetPack, List<AssetCandidate>)>();
        if (string.IsNullOrWhiteSpace(soundId)) return result;
        for (int i = _packs.Count - 1; i >= 0; i--)
        {
            var p = _packs[i];
            var files = new List<AssetCandidate>();
            AddMapHit(p, p.Section.Sounds, soundId, files);
            if (files.Count == 0)
            {
                AddPathHits(p, AssetRules.IdStem("audio/sfx/", soundId), AssetRules.IsAudio, files);
                for (int v = 1; v <= 9; v++) AddPathHits(p, AssetRules.IdStem("audio/sfx/", $"{soundId}_{v}"), AssetRules.IsAudio, files);
            }
            if (files.Count > 0) result.Add((p, files));
        }
        return result;
    }
}

/// <summary>The asset packs of this process (set by the loader; read by the network layer and the views).</summary>
public static class AssetPackRegistry
{
    public static IReadOnlyList<AssetPackRef> Active { get; set; } = Array.Empty<AssetPackRef>();
    public static AssetTable Table { get; set; } = new(null);
}
