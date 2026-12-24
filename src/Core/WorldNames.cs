using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gnomeworks.Core;

/// <summary>
/// Godot-free helpers of the world list in the main menu (0.13): world names (clean, unique,
/// rename in metadata.json), the delete guard and the size of a save on disk. Renaming only
/// changes the display name in metadata.json; the folder (World_###) stays, so every path and
/// "--world=NAME" lookup keeps working with the new name.
/// </summary>
public static class WorldNames
{
    public const int MaxLength = 40;

    /// <summary>Trimmed, control characters removed, inner whitespace collapsed, at most <see cref="MaxLength"/> characters.</summary>
    public static string Clean(string name)
    {
        var sb = new StringBuilder();
        bool space = false;
        foreach (char c in name ?? "")
        {
            if (char.IsWhiteSpace(c))
            {
                space = sb.Length > 0;
                continue;
            }
            if (char.IsControl(c)) continue;
            if (space) sb.Append(' ');
            space = false;
            sb.Append(c);
        }
        string s = sb.ToString();
        if (s.Length > MaxLength) s = s[..MaxLength].TrimEnd();
        return s;
    }

    /// <summary>True if another world (not <paramref name="self"/>) already has this name (case-insensitive).</summary>
    public static bool IsTaken(IEnumerable<(string Folder, string Name)> worlds, string name, string self)
    {
        string clean = Clean(name);
        foreach (var (folder, other) in worlds)
        {
            if (SamePath(folder, self)) continue;
            if (string.Equals(Clean(other), clean, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>
    /// Why a new name cannot be used ("" = fine). Same rules as the rename field shows them.
    /// </summary>
    public static string Problem(IEnumerable<(string Folder, string Name)> worlds, string name, string self)
    {
        string clean = Clean(name);
        if (clean.Length == 0) return "Bitte einen Namen eingeben.";
        if (IsTaken(worlds, clean, self)) return $"Eine andere Welt heißt schon „{clean}“.";
        return "";
    }

    /// <summary>
    /// Sets "name" in &lt;folder&gt;/metadata.json and keeps every other field as it is (also fields
    /// this version does not know). Written atomically: temp file, validate, replace. Returns the
    /// cleaned name. Throws if the file is missing or unreadable or the name is empty.
    /// </summary>
    public static string RenameMetadata(string folder, string newName)
    {
        string clean = Clean(newName);
        if (clean.Length == 0) throw new ArgumentException("empty world name", nameof(newName));
        string path = Path.Combine(folder, "metadata.json");
        var node = JsonNode.Parse(File.ReadAllText(path)) as JsonObject
                   ?? throw new InvalidDataException("metadata.json is not an object");
        // The save system writes camelCase; drop other spellings so only one name remains.
        foreach (var key in new List<string>(KeysOf(node)))
            if (key != "name" && string.Equals(key, "name", StringComparison.OrdinalIgnoreCase)) node.Remove(key);
        node["name"] = clean;
        string json = node.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, json, new UTF8Encoding(false));
        using (JsonDocument.Parse(File.ReadAllText(tmp))) { }
        Gnomeworks.Game.SaveWriter.Commit(tmp, path); // retries while something else reads the old file
        return clean;
    }

    static IEnumerable<string> KeysOf(JsonObject o)
    {
        foreach (var kv in o) yield return kv.Key;
    }

    /// <summary>
    /// True if <paramref name="folder"/> lies strictly inside <paramref name="root"/> (a direct or
    /// deeper sub-folder, never the root itself or a sibling such as "Saves2" next to "Saves").
    /// </summary>
    public static bool IsInside(string root, string folder)
    {
        if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(folder)) return false;
        string r = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        string f = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (f.Length <= r.Length + 1) return false;
        if (!f.StartsWith(r, StringComparison.OrdinalIgnoreCase)) return false;
        char sep = f[r.Length];
        return sep == Path.DirectorySeparatorChar || sep == Path.AltDirectorySeparatorChar;
    }

    /// <summary>Bytes of all files below <paramref name="folder"/> (0 if missing).</summary>
    public static long FolderBytes(string folder)
    {
        if (!Directory.Exists(folder)) return 0;
        long sum = 0;
        foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            try { sum += new FileInfo(f).Length; } catch (IOException) { }
        }
        return sum;
    }

    /// <summary>"512 KB", "3,4 MB", "1,2 GB" (German number format).</summary>
    public static string FormatBytes(long bytes)
    {
        var de = global::Gnomeworks.Game.GermanFormat.Culture;
        if (bytes < 1024 * 1024) return $"{Math.Max(1, (bytes + 1023) / 1024).ToString(de)} KB";
        if (bytes < 1024L * 1024 * 1024) return (bytes / (1024.0 * 1024)).ToString("0.0", de) + " MB";
        return (bytes / (1024.0 * 1024 * 1024)).ToString("0.0", de) + " GB";
    }

    static bool SamePath(string a, string b) =>
        !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) &&
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);
}
