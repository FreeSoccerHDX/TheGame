using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gnomeworks.Game;

namespace Gnomeworks.LangTool;

/// <summary>tools/LangTool/areas.json: which area a source file belongs to and what is no player text.</summary>
public sealed class LangConfig
{
    public sealed class Area { public string Name { get; set; } = ""; public string[] Files { get; set; } = Array.Empty<string>(); }

    /// <summary>In order: a file belongs to the first area with a pattern it fits ("*" = any characters).</summary>
    public List<Area> Areas { get; set; } = new();
    /// <summary>Files without player texts (test code, web admin page, debug tools).</summary>
    public string[] NoTexts { get; set; } = Array.Empty<string>();
    public HashSet<string> DataFields { get; set; } = new();
    public HashSet<string> SkipCalls { get; set; } = new();
    public HashSet<string> SkipFields { get; set; } = new();
    /// <summary>Single words that look like an internal name but are shown.</summary>
    public HashSet<string> Words { get; set; } = new();
    /// <summary>Keys that are never shown.</summary>
    public HashSet<string> Ignore { get; set; } = new();
    public string[] IgnoreLike { get; set; } = Array.Empty<string>();
    /// <summary>Texts nobody has translated yet; the check fails if there are more. 0 = complete.</summary>
    public int OpenAllowed { get; set; }

    internal List<Regex> IgnorePatterns = new();
    List<(Regex Files, string Area)> _rules;

    public static LangConfig Load(string root)
    {
        var c = JsonSerializer.Deserialize<LangConfig>(File.ReadAllText(Path.Combine(root, "tools/LangTool/areas.json")),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        c.IgnorePatterns = c.IgnoreLike.Select(p => new Regex(p, RegexOptions.CultureInvariant)).ToList();
        return c;
    }

    /// <summary>The area of a file; null = no player texts.</summary>
    public string AreaOf(string file)
    {
        static Regex Like(string p) => new("^" + Regex.Escape(p).Replace("\\*", ".*") + "$", RegexOptions.CultureInvariant);
        _rules ??= NoTexts.Select(p => (Like(p), (string)null)).Concat(Areas.SelectMany(a => a.Files.Select(p => (Like(p), a.Name)))).ToList();
        foreach (var (files, area) in _rules) if (files.IsMatch(file)) return area;
        throw new InvalidOperationException($"{file}: kein Bereich in tools/LangTool/areas.json");
    }
}

/// <summary>
/// The translation files data/lang/en/&lt;area&gt;.json: { "source file": { "German": "English" } }; "" = still open.
/// The section "*" holds texts the scan cannot see (units, key names); it is never touched.
/// </summary>
public sealed class LangFiles
{
    public const string Folder = "data/lang/en", Always = "*";

    public sealed record Entry(string Area, string Section, string Key, string English);

    public List<Entry> Entries { get; } = new();
    public List<string> Problems { get; } = new();

    public static LangFiles Load(string root)
    {
        var files = new LangFiles();
        string folder = Path.Combine(root, Folder);
        if (!Directory.Exists(folder)) return files;
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string path in Directory.GetFiles(folder, "*.json").OrderBy(p => Path.GetFileName(p) != "basis.json").ThenBy(p => p, StringComparer.Ordinal))
        {
            string area = Path.GetFileNameWithoutExtension(path);
            JsonDocument doc;
            try { doc = JsonDocument.Parse(File.ReadAllText(path)); }
            catch (JsonException e) { files.Problems.Add($"{area}.json ist kein gültiges JSON: {e.Message}"); continue; }
            using (doc)
                foreach (var section in doc.RootElement.EnumerateObject())
                foreach (var t in section.Value.EnumerateObject())
                {
                    if (seen.TryGetValue(t.Name, out string first) && first == "basis" && area != first) continue; // update drops it
                    if (!seen.TryAdd(t.Name, area)) files.Problems.Add($"doppelt in {seen[t.Name]}.json und {area}.json: {t.Name}");
                    else files.Entries.Add(new(area, section.Name, t.Name, t.Value.GetString() ?? ""));
                }
        }
        return files;
    }

    /// <summary>The files in step with the scan: new texts open, translations kept, texts that are gone returned.</summary>
    public (Dictionary<string, List<Entry>> Areas, List<Entry> Gone) Merged(LangScan scan, LangConfig config)
    {
        var old = Entries.ToDictionary(e => e.Key, StringComparer.Ordinal);
        var result = config.Areas.ToDictionary(a => a.Name, _ => new List<Entry>());
        foreach (var e in Entries.Where(e => e.Section == Always)) (result.TryGetValue(e.Area, out var l) ? l : result[e.Area] = new()).Add(e);
        var used = new HashSet<string>(Entries.Where(e => e.Section == Always).Select(e => e.Key), StringComparer.Ordinal);
        int Order(string file) => config.Areas.FindIndex(a => a.Name == config.AreaOf(file));
        foreach (var same in scan.Texts.GroupBy(t => t.Key, StringComparer.Ordinal))
        {
            if (!used.Add(same.Key)) continue;
            old.TryGetValue(same.Key, out var before);
            // A text that stands in several areas stays in the file it is in, so parallel translators do not meet.
            var home = same.FirstOrDefault(t => before != null && t.File == before.Section)
                ?? same.FirstOrDefault(t => before != null && config.AreaOf(t.File) == before.Area)
                ?? same.OrderBy(t => Order(t.File)).ThenBy(t => t.File, StringComparer.Ordinal).First();
            result[config.AreaOf(home.File)].Add(new(config.AreaOf(home.File), home.File, same.Key, before?.English ?? ""));
        }
        return (result, Entries.Where(e => !used.Contains(e.Key)).ToList());
    }

    static readonly JsonWriterOptions Pretty = new() { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, NewLine = "\n" };

    public static void Write(string root, Dictionary<string, List<Entry>> areas)
    {
        Directory.CreateDirectory(Path.Combine(root, Folder));
        foreach (var (area, entries) in areas)
        {
            using var stream = new MemoryStream();
            using (var w = new Utf8JsonWriter(stream, Pretty))
            {
                w.WriteStartObject();
                foreach (var section in entries.GroupBy(e => e.Section).OrderBy(g => g.Key, StringComparer.Ordinal))
                {
                    w.WriteStartObject(section.Key);
                    foreach (var e in section) w.WriteString(e.Key, e.English);
                    w.WriteEndObject();
                }
                w.WriteEndObject();
            }
            string path = Path.Combine(root, Folder, area + ".json"), text = Encoding.UTF8.GetString(stream.ToArray()) + "\n";
            if (!File.Exists(path) || File.ReadAllText(path) != text) File.WriteAllText(path, text);
        }
    }

    // ---- checks ----

    /// <summary>Wrong placeholders, forgotten German, doubled or broken files.</summary>
    public List<string> Mistakes()
    {
        var list = new List<string>(Problems);
        foreach (var e in Entries.Where(e => e.English.Length > 0))
        {
            string at = $"{e.Area}.json „{Short(e.Key)}“: ";
            var german = Names(e.Key);
            var english = Names(e.English);
            foreach (string n in english.Except(german)) list.Add(at + $"{{{n}}} gibt es im deutschen Text nicht");
            foreach (string n in german.Except(english)) list.Add(at + $"{{{n}}} fehlt");
            string rest = LangBook.Placeholder.Replace(e.English, "");
            if (rest.Contains('{') || rest.Contains('}')) list.Add(at + "Klammer { } ohne gültigen Platzhalter");
            if (e.English != e.Key && rest.IndexOfAny("äöüÄÖÜß„".ToCharArray()) >= 0) list.Add(at + "deutsche Zeichen in der Übersetzung"); // a name that stays as it is (Grünau) is fine
            if (e.English != e.English.Trim()) list.Add(at + "Leerzeichen am Rand");
            if (Tags(e.Key) != Tags(e.English)) list.Add(at + "Auszeichnungen [b], [color] … sind anders");
        }
        return list;
    }

    static HashSet<string> Names(string s) => LangBook.Placeholder.Matches(s).Select(m => m.Groups[1].Value).ToHashSet();
    static string Tags(string s) => string.Join(" ", Regex.Matches(s, @"\[/?[a-z_]+(?:=[^\]]*)?\]").Select(m => m.Value).OrderBy(x => x, StringComparer.Ordinal));
    public static string Short(string s) => (s.Length > 70 ? s[..70] + "…" : s).Replace("\n", "\\n");

    /// <summary>The dictionary the game would use; <paramref name="fillOpen"/>: open entries count as translated.</summary>
    public LangBook Book(bool fillOpen = false)
    {
        var book = new LangBook("en");
        foreach (var e in Entries) book.Add(e.Key, fillOpen && e.English == "" ? e.Key : e.English);
        return book;
    }
}
