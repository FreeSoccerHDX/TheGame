using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ModularSandbox.Game;

// 0.18 (roadmap stage 44): extended mod manifest. mod.json keeps its old fields (id, name, version,
// description, enabled; see ModDescriptor in Mods.cs) and may add optional ones: author, gameVersion,
// dependencies, optionalDependencies, conflicts, loadBefore, loadAfter. Old mods without them keep
// working. Pure C#; the resolver (ModResolver.cs) uses this to order and check the mods.

/// <summary>A semantic version "major.minor.patch[-pre]" ("1.0" = 1.0.0, a leading "v" is allowed).</summary>
public readonly record struct SemVersion(int Major, int Minor, int Patch, string Pre = "") : IComparable<SemVersion>
{
    public static bool TryParse(string text, out SemVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string t = text.Trim();
        if (t.StartsWith('v') || t.StartsWith('V')) t = t[1..];
        int plus = t.IndexOf('+');
        if (plus >= 0) t = t[..plus]; // build metadata does not count
        string pre = "";
        int dash = t.IndexOf('-');
        if (dash >= 0)
        {
            pre = t[(dash + 1)..];
            t = t[..dash];
            if (pre.Length == 0) return false;
        }
        var parts = t.Split('.');
        if (parts.Length is < 1 or > 3) return false;
        var nums = new int[3];
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length == 0 || !parts[i].All(char.IsAsciiDigit) || !int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out nums[i])) return false;
        }
        version = new SemVersion(nums[0], nums[1], nums[2], pre);
        return true;
    }

    public static SemVersion? Parse(string text) => TryParse(text, out var v) ? v : null;

    public int CompareTo(SemVersion other)
    {
        int c = Major.CompareTo(other.Major);
        if (c == 0) c = Minor.CompareTo(other.Minor);
        if (c == 0) c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;
        bool a = string.IsNullOrEmpty(Pre), b = string.IsNullOrEmpty(other.Pre);
        if (a && b) return 0;
        if (a) return 1; // a release is newer than its pre-release
        if (b) return -1;
        return ComparePre(Pre, other.Pre);
    }

    static int ComparePre(string x, string y)
    {
        var xs = x.Split('.');
        var ys = y.Split('.');
        for (int i = 0; i < Math.Min(xs.Length, ys.Length); i++)
        {
            bool xn = int.TryParse(xs[i], out int xi), yn = int.TryParse(ys[i], out int yi);
            int c = xn && yn ? xi.CompareTo(yi) : xn ? -1 : yn ? 1 : string.CompareOrdinal(xs[i], ys[i]);
            if (c != 0) return c;
        }
        return xs.Length.CompareTo(ys.Length);
    }

    public static bool operator <(SemVersion a, SemVersion b) => a.CompareTo(b) < 0;
    public static bool operator >(SemVersion a, SemVersion b) => a.CompareTo(b) > 0;
    public static bool operator <=(SemVersion a, SemVersion b) => a.CompareTo(b) <= 0;
    public static bool operator >=(SemVersion a, SemVersion b) => a.CompareTo(b) >= 0;

    public override string ToString() => $"{Major}.{Minor}.{Patch}{(string.IsNullOrEmpty(Pre) ? "" : "-" + Pre)}";
}

/// <summary>
/// A version range: "*" or empty = any; comparators ">=1.2", ">1.2", "<=2", "<2", "=1.2.3", "^1.2"
/// (same major; for 0.x the same minor), "~1.2" (same minor); a bare version "1.2" means "at least
/// 1.2". Comparators separated by spaces or commas must all hold; "||" separates alternatives.
/// </summary>
public sealed class VersionRange
{
    readonly List<List<(string Op, SemVersion V)>> _alternatives;

    public string Text { get; }
    public bool IsAny => _alternatives.Count == 0;

    VersionRange(string text, List<List<(string, SemVersion)>> alternatives)
    {
        Text = text;
        _alternatives = alternatives;
    }

    public static readonly VersionRange Any = new("*", new());

    public static bool TryParse(string text, out VersionRange range)
    {
        range = Any;
        string t = (text ?? "").Trim();
        if (t.Length == 0 || t == "*" || t.Equals("x", StringComparison.OrdinalIgnoreCase)) return true;
        var alternatives = new List<List<(string, SemVersion)>>();
        foreach (var alt in t.Split("||"))
        {
            var set = new List<(string, SemVersion)>();
            // ">= 1.2" (with a space) is one comparator: glue operators to their version first.
            var tokens = alt.Replace(",", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            for (int i = 0; i < tokens.Count - 1; i++)
            {
                if (tokens[i] is ">=" or "<=" or ">" or "<" or "=" or "==" or "^" or "~")
                {
                    tokens[i] += tokens[i + 1];
                    tokens.RemoveAt(i + 1);
                }
            }
            if (tokens.Count == 0) return false;
            foreach (var tok in tokens)
            {
                if (tok is "*" or "x" or "X") continue;
                string op = tok.StartsWith(">=") ? ">=" : tok.StartsWith("<=") ? "<=" : tok.StartsWith("==") ? "=" : tok[0] is '>' or '<' or '=' or '^' or '~' ? tok[0].ToString() : "";
                string ver = tok[(tok.StartsWith("==") ? 2 : op.Length)..];
                if (!SemVersion.TryParse(ver, out var v)) return false;
                switch (op)
                {
                    case "^":
                        set.Add((">=", v));
                        set.Add(("<", v.Major > 0 ? new SemVersion(v.Major + 1, 0, 0) : new SemVersion(0, v.Minor + 1, 0)));
                        break;
                    case "~":
                        set.Add((">=", v));
                        set.Add(("<", new SemVersion(v.Major, v.Minor + 1, 0)));
                        break;
                    case "":
                        set.Add((">=", v));
                        break;
                    default:
                        set.Add((op, v));
                        break;
                }
            }
            alternatives.Add(set);
        }
        if (alternatives.Any(a => a.Count == 0)) alternatives.Clear(); // "1.0 || *" = any
        range = new VersionRange(t, alternatives);
        return true;
    }

    /// <summary>True when <paramref name="version"/> lies in the range. An unparsable version only matches "any".</summary>
    public bool Contains(string version)
    {
        if (IsAny) return true;
        return SemVersion.TryParse(version, out var v) && Contains(v);
    }

    public bool Contains(SemVersion v) => IsAny || _alternatives.Any(set => set.All(c => c.Op switch
    {
        ">=" => v >= c.V,
        ">" => v > c.V,
        "<=" => v <= c.V,
        "<" => v < c.V,
        _ => v.CompareTo(c.V) == 0,
    }));

    /// <summary>German text for messages: "beliebige Version" or the range as written.</summary>
    public string Describe() => IsAny ? "beliebige Version" : Text;

    public override string ToString() => Text;
}

/// <summary>A dependency or conflict: mod id and accepted versions.</summary>
public sealed record ModDependency(string Id, VersionRange Range, int Line = 0)
{
    public override string ToString() => Range.IsAny ? Id : $"{Id} {Range.Text}";
}

/// <summary>Severity of a mod manager message.</summary>
public enum ModSeverity { Info, Warning, Error }

/// <summary>A message of the resolver or the data check (German text, optional file and line).</summary>
public sealed record ModMessage(ModSeverity Severity, string ModId, string Text, string File = null, int Line = 0)
{
    /// <summary>"mods/x/mod.json:3", "data/items.json" or "".</summary>
    public string Where => string.IsNullOrEmpty(File) ? "" : Line > 0 ? $"{File}:{Line}" : File;

    public string SeverityLabel => Severity switch { ModSeverity.Error => "Fehler", ModSeverity.Warning => "Warnung", _ => "Hinweis" };

    public override string ToString() => $"{SeverityLabel}: {(string.IsNullOrEmpty(ModId) ? "" : ModId + ": ")}{Text}{(Where.Length > 0 ? $" ({Where})" : "")}";
}

/// <summary>
/// The optional 0.18 fields of mod.json (the old ones stay in <see cref="ModDescriptor"/>). Unknown
/// fields are ignored, so asset or script fields of other stages do not disturb this parser.
/// </summary>
public sealed class ModManifestInfo
{
    public string Author { get; set; } = "";
    /// <summary>Accepted game versions (null = any).</summary>
    public VersionRange GameVersion { get; set; }
    public List<ModDependency> Dependencies { get; } = new();
    public List<ModDependency> OptionalDependencies { get; } = new();
    public List<ModDependency> Conflicts { get; } = new();
    /// <summary>Mods this one should load before / after (hints; ignored when they would form a cycle).</summary>
    public List<string> LoadBefore { get; } = new();
    public List<string> LoadAfter { get; } = new();
    /// <summary>The version field parsed (null when it is no semantic version).</summary>
    public SemVersion? Version { get; set; }

    static readonly JsonNodeOptions NodeOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>
    /// Reads the optional fields from the text of mod.json. Problems (bad ranges, wrong types) go to
    /// <paramref name="messages"/> with the line in <paramref name="file"/>. The JSON must already be valid.
    /// </summary>
    public static ModManifestInfo Parse(string json, string modId, string file, List<ModMessage> messages)
    {
        var info = new ModManifestInfo();
        string text = GameJson.StripBom(json ?? "");
        JsonObject root;
        try
        {
            root = JsonNode.Parse(text, NodeOptions, GameJson.Document) as JsonObject;
        }
        catch (JsonException)
        {
            return info;
        }
        if (root == null) return info;

        info.Author = Str(root, "author") ?? "";
        string version = Str(root, "version");
        if (!string.IsNullOrWhiteSpace(version))
        {
            info.Version = SemVersion.Parse(version);
            if (info.Version == null)
                messages.Add(new ModMessage(ModSeverity.Warning, modId, $"Version „{version}“ ist keine gültige Versionsnummer (z. B. 1.2.0); Versionsprüfungen gegen diese Mod schlagen fehl", file, LineOf(text, "version")));
        }
        string game = Str(root, "gameVersion");
        if (!string.IsNullOrWhiteSpace(game))
        {
            if (VersionRange.TryParse(game, out var r)) info.GameVersion = r;
            else messages.Add(new ModMessage(ModSeverity.Error, modId, $"„gameVersion“: „{game}“ ist kein gültiger Versionsbereich (z. B. >=0.18)", file, LineOf(text, "gameVersion")));
        }
        ReadDeps(root, text, "dependencies", info.Dependencies, modId, file, messages);
        ReadDeps(root, text, "optionalDependencies", info.OptionalDependencies, modId, file, messages);
        ReadDeps(root, text, "conflicts", info.Conflicts, modId, file, messages);
        ReadIds(root, text, "loadBefore", info.LoadBefore, modId, file, messages);
        ReadIds(root, text, "loadAfter", info.LoadAfter, modId, file, messages);
        return info;
    }

    static JsonNode Field(JsonObject o, string name)
    {
        foreach (var (k, v) in o)
        {
            if (string.Equals(k, name, StringComparison.OrdinalIgnoreCase)) return v;
        }
        return null;
    }

    static string Str(JsonObject o, string name) =>
        Field(o, name) is JsonValue v && v.TryGetValue(out string s) ? s.Trim() : null;

    /// <summary>
    /// dependencies as an object {"id": "range"}, as a list of "id" / "id range" / "id@range" strings,
    /// or as a list of {"id", "version"} objects.
    /// </summary>
    static void ReadDeps(JsonObject root, string text, string key, List<ModDependency> into, string modId, string file, List<ModMessage> messages)
    {
        var node = Field(root, key);
        if (node == null) return;
        int keyLine = LineOf(text, key);
        int keyPos = Math.Max(0, IndexOfKey(text, key));
        void Add(string id, string range)
        {
            id = (id ?? "").Trim();
            int line = LineAt(text, IndexOfQuoted(text, id, keyPos)) is int l && l > 0 ? l : keyLine;
            if (!ModRules.IsValidId(id))
            {
                messages.Add(new ModMessage(ModSeverity.Error, modId, $"„{key}“: „{id}“ ist keine gültige Mod-Id", file, line));
                return;
            }
            if (!VersionRange.TryParse(range, out var r))
            {
                messages.Add(new ModMessage(ModSeverity.Error, modId, $"„{key}“: Versionsbereich „{range}“ für „{id}“ ist ungültig (z. B. >=1.0, ^1.2)", file, line));
                return;
            }
            if (into.Any(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase))) return;
            into.Add(new ModDependency(id, r, line));
        }
        switch (node)
        {
            case JsonObject map:
                foreach (var (id, value) in map)
                {
                    string range = value is JsonValue v && v.TryGetValue(out string s) ? s : value == null ? "*" : null;
                    if (range == null)
                    {
                        messages.Add(new ModMessage(ModSeverity.Error, modId, $"„{key}“: Versionsbereich für „{id}“ muss ein Text sein (z. B. \">=1.0\")", file, keyLine));
                        continue;
                    }
                    Add(id, range);
                }
                break;
            case JsonArray list:
                foreach (var entry in list)
                {
                    if (entry is JsonValue v && v.TryGetValue(out string s))
                    {
                        s = s.Trim();
                        int cut = s.IndexOfAny(new[] { '@', ' ' });
                        if (cut < 0) Add(s, "*");
                        else Add(s[..cut], s[(cut + 1)..]);
                    }
                    else if (entry is JsonObject o)
                    {
                        Add(Str(o, "id"), Str(o, "version") ?? "*");
                    }
                    else messages.Add(new ModMessage(ModSeverity.Error, modId, $"„{key}“: Eintrag ist weder Mod-Id noch Objekt", file, keyLine));
                }
                break;
            default:
                messages.Add(new ModMessage(ModSeverity.Error, modId, $"„{key}“ muss ein Objekt {{\"mod-id\": \">=1.0\"}} oder eine Liste sein", file, keyLine));
                break;
        }
    }

    static void ReadIds(JsonObject root, string text, string key, List<string> into, string modId, string file, List<ModMessage> messages)
    {
        var node = Field(root, key);
        if (node == null) return;
        IEnumerable<JsonNode> items = node is JsonArray a ? a : new[] { node };
        foreach (var item in items)
        {
            if (item is JsonValue v && v.TryGetValue(out string s) && ModRules.IsValidId(s.Trim())) into.Add(s.Trim());
            else messages.Add(new ModMessage(ModSeverity.Warning, modId, $"„{key}“: ungültiger Eintrag wird ignoriert (erwartet: Liste von Mod-Ids)", file, LineOf(text, key)));
        }
    }

    // ---------------------------------------------------------------- line lookup helpers

    /// <summary>Position of "key" followed by ':' (a JSON property), or -1.</summary>
    public static int IndexOfKey(string text, string key, int from = 0)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(key)) return -1;
        string needle = "\"" + key + "\"";
        int i = from;
        while ((i = text.IndexOf(needle, i, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            int j = i + needle.Length;
            while (j < text.Length && char.IsWhiteSpace(text[j])) j++;
            if (j < text.Length && text[j] == ':') return i;
            i += needle.Length;
        }
        return -1;
    }

    /// <summary>Position of the quoted string "value" at or after <paramref name="from"/>, or -1.</summary>
    public static int IndexOfQuoted(string text, string value, int from = 0)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(value) || from >= text.Length) return -1;
        return text.IndexOf("\"" + value + "\"", Math.Max(0, from), StringComparison.Ordinal);
    }

    /// <summary>1-based line of a position (0 when the position is unknown).</summary>
    public static int LineAt(string text, int index)
    {
        if (index < 0 || text == null) return 0;
        int line = 1;
        for (int i = 0; i < index && i < text.Length; i++)
            if (text[i] == '\n') line++;
        return line;
    }

    /// <summary>1-based line of the property "key" (0 if not found).</summary>
    public static int LineOf(string text, string key) => LineAt(text, IndexOfKey(text, key));
}
