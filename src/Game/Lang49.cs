using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Gnomeworks.Game;

/// <summary>
/// 0.49: the second language. The whole game (code, data, saves, network) works with German texts; only what the player
/// sees is translated, when it is shown. Controls and Label3D ask Godot's TranslationServer by themselves, which asks
/// <see cref="T"/> (Core/LangService49.cs), so <c>label.Text</c> stays German, no logic can depend on the language,
/// switching works at once, and a German server's messages reach an English guest in English.
/// Call <see cref="T"/> only where no control shows the text: DrawString, measuring, searching, sorting.
/// </summary>
public static class L
{
    static volatile LangBook _book;

    /// <summary>The loaded dictionary; null = German, texts are shown as they are.</summary>
    public static LangBook Book => _book;
    public static bool Translated => _book != null;
    /// <summary>"de" or "en".</summary>
    public static string Code => _book?.Code ?? "de";

    public static void Use(LangBook book) => _book = book;

    /// <summary>The German text in the player's language; parts nobody translated stay German.</summary>
    public static string T(string german)
    {
        var book = _book;
        return book == null || string.IsNullOrEmpty(german) ? german : book.Show(german);
    }

    /// <summary>First start: German for a German system, else English.</summary>
    public static string ForSystem(string locale) =>
        locale != null && locale.StartsWith("de", StringComparison.OrdinalIgnoreCase) ? "de" : "en";
}

/// <summary>
/// Finds the translation of a finished German text. Keys are German texts; "{0}" (or "{key:jump}") stands for an inserted
/// value. The text itself is looked up first, then the formats it fits ("3 Häuser fertig" → "{0} Häuser fertig"), then its
/// parts (lines, sentences, "Holz: 5", "[b]…[/b]"). Inserted values are translated the same way, numbers get the English form.
/// In a translation "{0!}" inserts a value untouched (names of players, clans and worlds) and "{0|worker|workers}" picks
/// the singular or plural for the number {0}.
/// </summary>
public sealed class LangBook
{
    const int CacheSize = 8192, MaxDepth = 6, MaxTries = 12;

    /// <summary>A text piece, translated; Missing = the parts without a translation (null = none).</summary>
    readonly record struct Shown(string Text, string Missing);

    sealed class Format
    {
        public string[] Literals;   // Literals[0] {Names[0]} Literals[1] …
        public string[] Names;
        public string English;
        public bool Lines;          // has a line break itself; the others are only tried on single lines, no value runs over two
        public int Letters;         // letters in the literals: the more, the better the format describes a text
    }

    readonly Dictionary<string, string> _texts = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> _upper = new(StringComparer.Ordinal);
    readonly Dictionary<string, Format> _formats = new(StringComparer.Ordinal);
    readonly Dictionary<string, List<Format>> _byWord = new(StringComparer.Ordinal);
    readonly List<Format> _wordless = new();
    readonly Dictionary<string, Shown> _cache = new(StringComparer.Ordinal);
    readonly List<(string German, string English)> _added = new();
    readonly object _lock = new();
    bool _built;

    public LangBook(string code) => Code = code;

    public string Code { get; }
    public int Count => _texts.Count + _formats.Count;
    /// <summary>Test runs: gets every shown text with its untranslated parts.</summary>
    public Action<string, string> Missing { get; set; }

    /// <summary>A placeholder of a key or a translation: name, then "!" or "|one|many".</summary>
    public static readonly Regex Placeholder = new(@"\{([A-Za-z0-9_:.]+)(?:(!)|\|([^|{}]*)\|([^|{}]*))?\}", RegexOptions.CultureInvariant);

    /// <summary>Adds a translation; an empty one is open and ignored. <paramref name="replace"/>: mods may change one.</summary>
    public void Add(string german, string english, bool replace = false)
    {
        german = Key(german);
        if (german.Length == 0 || string.IsNullOrWhiteSpace(english)) return;
        _built = false;
        _added.Add((german, english));
        var holes = Placeholder.Matches(german);
        if (holes.Count == 0)
        {
            if (replace) _texts[german] = english; else _texts.TryAdd(german, english);
            return;
        }
        if (!replace && _formats.ContainsKey(german)) return;
        var f = new Format { Literals = new string[holes.Count + 1], Names = new string[holes.Count], English = english };
        int at = 0;
        for (int i = 0; i < holes.Count; i++)
        {
            f.Literals[i] = german[at..holes[i].Index];
            f.Names[i] = holes[i].Groups[1].Value;
            at = holes[i].Index + holes[i].Length;
        }
        f.Literals[^1] = german[at..];
        f.Letters = f.Literals.Sum(l => l.Count(char.IsLetter));
        f.Lines = german.Contains('\n');
        _formats[german] = f;
    }

    /// <summary>The form of a text used as key: one kind of line break, no spaces around it.</summary>
    public static string Key(string german) => (german ?? "").Replace("\r\n", "\n").Trim();

    /// <summary>
    /// Lines and " · " items of a longer entry count as entries too: the game also shows them one by one or in another order.
    /// Only where both languages have the same number of them, and never instead of an entry of its own.
    /// </summary>
    void AddParts()
    {
        var whole = _added.ToArray();
        foreach (var (german, english) in whole) Parts(german, english);
        _added.Clear();
        void Parts(string german, string english)
        {
            foreach (string sep in new[] { "\n", " · " })
            {
                if (!german.Contains(sep, StringComparison.Ordinal)) continue;
                string[] g = german.Split(sep), e = english.Split(sep);
                if (g.Length != e.Length) return;
                for (int i = 0; i < g.Length; i++)
                {
                    if (Placeholder.Replace(g[i], "").Count(char.IsLetter) < 2) continue;
                    var names = Placeholder.Matches(g[i]).Select(m => m.Groups[1].Value).ToHashSet();
                    if (Placeholder.Matches(e[i]).Any(m => !names.Contains(m.Groups[1].Value))) continue;
                    Add(g[i], e[i].Trim());
                    Parts(g[i], e[i]);
                }
                return;
            }
        }
    }

    void Build()
    {
        AddParts();
        _built = true;
        _cache.Clear();
        _upper.Clear();
        _byWord.Clear();
        _wordless.Clear();
        foreach (var (k, v) in _texts) _upper.TryAdd(k.ToUpperInvariant(), v);
        // Each format is filed under its rarest whole word, so a text is only compared with the few formats that share it.
        var words = _formats.Values.ToDictionary(f => f, WholeWords);
        var uses = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var list in words.Values)
            foreach (string w in list) uses[w] = uses.GetValueOrDefault(w) + 1;
        foreach (var (f, list) in words)
        {
            if (list.Count == 0) { _wordless.Add(f); continue; }
            string word = list.OrderBy(w => uses[w]).ThenBy(w => w, StringComparer.Ordinal).First();
            if (!_byWord.TryGetValue(word, out var same)) _byWord[word] = same = new List<Format>();
            same.Add(f);
        }
    }

    /// <summary>Words of the literals that no inserted value can touch ("{0}lager" has none).</summary>
    static HashSet<string> WholeWords(Format f)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < f.Literals.Length; i++)
        {
            string l = f.Literals[i];
            foreach (var (from, to) in Words(l))
                if ((from > 0 || i == 0) && (to < l.Length || i == f.Literals.Length - 1)) set.Add(l[from..to]);
        }
        return set;
    }

    static IEnumerable<(int From, int To)> Words(string s)
    {
        for (int i = 0; i < s.Length;)
        {
            if (!char.IsLetter(s[i])) { i++; continue; }
            int from = i;
            while (i < s.Length && char.IsLetter(s[i])) i++;
            yield return (from, i);
        }
    }

    public string Show(string german)
    {
        Shown r;
        lock (_lock)
        {
            if (!_built) Build();
            r = Piece(german, 0);
        }
        if (r.Missing != null) Missing?.Invoke(german, r.Missing);
        return r.Text;
    }

    /// <summary>The parts of a text without a translation; "" = complete (tests, language tour).</summary>
    public string Gaps(string german)
    {
        if (string.IsNullOrEmpty(german)) return "";
        lock (_lock)
        {
            if (!_built) Build();
            return Piece(german, 0).Missing ?? "";
        }
    }

    Shown Piece(string s, int depth)
    {
        if (!HasLetter(s)) return new(Numbers(s), null);
        if (_cache.TryGetValue(s, out var r)) return r;
        r = Find(s, depth);
        if (_cache.Count >= CacheSize) _cache.Clear();
        // A piece cut off by the depth limit may do better from the top.
        if (r.Missing == null || depth == 0) _cache[s] = r;
        return r;
    }

    Shown Find(string s, int depth)
    {
        string core = s.Trim();
        if (core.Length < s.Length)
        {
            int from = s.IndexOf(core, StringComparison.Ordinal);
            var inner = Piece(core, depth);
            return new(s[..from] + inner.Text + s[(from + core.Length)..], inner.Missing);
        }
        if (s[0] == '/' && Command.IsMatch(s)) return new(s, null);
        if (Exact(s) is { } exact) return new(exact, null);
        if (depth >= MaxDepth) return new(s, s);
        var best = ByFormat(s, depth);
        if (best is { Missing: null }) return best.Value;
        int end = s.Length;
        while (end > 0 && ".:!?…,;".Contains(s[end - 1])) end--;
        if (end < s.Length && end > 0 && ByFormat(s[..end], depth) is { Missing: null } bare) return new(bare.Text + s[end..], null);
        var known = AroundKnown(s, depth);
        if (known is { Missing: null }) return known.Value;
        var split = Split(s, depth) ?? Leaf(s);
        if (known is { } k && k.Missing.Length < (split.Missing?.Length ?? 0)) split = k;
        return best is { } b && b.Missing.Length <= (split.Missing?.Length ?? 0) ? b : split;
    }

    /// <summary>The text itself, also with other punctuation at its end, in capitals or with a small first letter.</summary>
    string Exact(string s)
    {
        if (_texts.TryGetValue(s, out string e)) return e;
        int end = s.Length;
        while (end > 0 && ".:!?…,;".Contains(s[end - 1])) end--;
        if (end == 0) return null;
        string bare = end < s.Length ? s[..end] : s, tail = s[end..];
        if (tail.Length > 0 && _texts.TryGetValue(bare, out e)) return e + tail;
        if (tail.Length == 0 && _texts.TryGetValue(s + ".", out e)) return e.TrimEnd('.');
        if (bare.Length < 2) return null;
        if (bare == bare.ToUpperInvariant()) return _upper.TryGetValue(bare, out e) ? e.ToUpperInvariant() + tail : null;
        if (char.IsLower(bare[0]) && _texts.TryGetValue(char.ToUpperInvariant(bare[0]) + bare[1..], out e))
            return char.ToLowerInvariant(e[0]) + e[1..] + tail;
        if (char.IsUpper(bare[0]) && _texts.TryGetValue(char.ToLowerInvariant(bare[0]) + bare[1..], out e))
            return char.ToUpperInvariant(e[0]) + e[1..] + tail;
        return null;
    }

    // ---- formats ----

    Shown? ByFormat(string s, int depth)
    {
        List<Format> fits = null;
        bool lines = s.Contains('\n');
        void Try(List<Format> list)
        {
            foreach (var f in list)
                if ((!lines || f.Lines) && s.StartsWith(f.Literals[0], StringComparison.Ordinal) && s.EndsWith(f.Literals[^1], StringComparison.Ordinal)
                    && (fits == null || !fits.Contains(f))) (fits ??= new()).Add(f);
        }
        foreach (var (from, to) in Words(s))
            if (_byWord.TryGetValue(s[from..to], out var list)) Try(list);
        Try(_wordless);
        if (fits == null) return null;
        fits.Sort((a, b) => a.Letters != b.Letters ? b.Letters.CompareTo(a.Letters) : a.Names.Length.CompareTo(b.Names.Length));
        Shown? best = null;
        int tries = 0;
        foreach (var f in fits)
        {
            var values = new string[f.Names.Length];
            foreach (bool _ in Matches(f, s, 0, f.Literals[0].Length, values))
            {
                var r = Fill(f, values, depth);
                if (r.Missing == null) return r;
                if (best == null || r.Missing.Length < best.Value.Missing.Length) best = r;
                if (++tries >= MaxTries) return best;
            }
        }
        return best;
    }

    /// <summary>Every way the text fits the format, shortest values first; <paramref name="values"/> holds the current one.</summary>
    static IEnumerable<bool> Matches(Format f, string s, int hole, int at, string[] values)
    {
        string next = f.Literals[hole + 1];
        if (hole == f.Names.Length - 1)
        {
            int end = s.Length - next.Length;
            if (end < at) yield break;
            values[hole] = s[at..end];
            yield return true;
            yield break;
        }
        if (next.Length == 0) // two values without anything between them: the first one takes the text
        {
            values[hole] = "";
            foreach (bool _ in Matches(f, s, hole + 1, at, values))
            {
                (values[hole], values[hole + 1]) = (values[hole + 1], "");
                yield return true;
                (values[hole], values[hole + 1]) = ("", values[hole]);
            }
            yield break;
        }
        for (int i = s.IndexOf(next, at, StringComparison.Ordinal); i >= 0; i = i + 1 <= s.Length ? s.IndexOf(next, i + 1, StringComparison.Ordinal) : -1)
        {
            values[hole] = s[at..i];
            foreach (bool _ in Matches(f, s, hole + 1, i + next.Length, values)) yield return true;
        }
    }

    Shown Fill(Format f, string[] values, int depth)
    {
        var b = new StringBuilder(f.English.Length + 32);
        string missing = null;
        int at = 0;
        foreach (Match m in Placeholder.Matches(f.English))
        {
            b.Append(f.English, at, m.Index - at);
            at = m.Index + m.Length;
            int i = Array.IndexOf(f.Names, m.Groups[1].Value);
            if (i < 0) { b.Append(m.Value); continue; }
            if (m.Groups[2].Success) b.Append(values[i]);
            else if (m.Groups[3].Success)
            {
                // "3 Eisenbarren, 1" is no count: the text is a list, its items are looked up one by one.
                if (IsList(values[i])) missing = missing == null ? values[i] : missing + " ¦ " + values[i];
                b.Append(IsOne(values[i]) ? m.Groups[3].Value : m.Groups[4].Value);
            }
            else
            {
                var v = Piece(values[i], depth + 1);
                b.Append(v.Text);
                if (v.Missing != null) missing = missing == null ? v.Missing : missing + " ¦ " + v.Missing;
            }
        }
        b.Append(f.English, at, f.English.Length - at);
        return new(b.ToString(), missing);
    }

    static readonly Regex FirstNumber = new(@"\d+(?:[.,]\d+)*", RegexOptions.CultureInvariant);
    static bool IsList(string value) => value.Contains(", ", StringComparison.Ordinal) || value.Contains(" + ", StringComparison.Ordinal) || value.Contains(" · ", StringComparison.Ordinal);
    static bool IsOne(string value) => FirstNumber.Match(value) is { Success: true, Value: "1" };

    // ---- parts ----

    static readonly Regex Tag = new(@"\[/?[a-z_]+(?:[= ][^\]]*)?\]|\*\*", RegexOptions.CultureInvariant);
    /// <summary>"/give &lt;player&gt; [amount]": chat commands are English in every language.</summary>
    static readonly Regex Command = new(@"^/[a-z?]+(?: (?:--ip|[a-z]+|<[^<>]*>|\[[^\[\]]*\]))*$", RegexOptions.CultureInvariant);
    static readonly Regex Sentence = new(@"(?<=\p{L}{3}[.!?…]|[)“""%][.!?…]|[!?…]) (?=[\p{Lu}„\d{(])", RegexOptions.CultureInvariant);
    static readonly string[] Separators = { " · ", " | ", " → ", " – ", "; ", "  ", "] ", ": ", ", ", " + ", " / ", " × ", "× " };

    Shown? Split(string s, int depth)
    {
        if (s.Contains('\n')) return Join(s.Split('\n'), "\n", "\n", depth);
        if ((s.Contains('[') || s.Contains("**", StringComparison.Ordinal)) && Tag.Matches(s) is { Count: > 0 } tags)
        {
            var b = new StringBuilder();
            string missing = null;
            int at = 0;
            foreach (Match m in tags)
            {
                Append(b, s[at..m.Index], ref missing, depth);
                b.Append(m.Value);
                at = m.Index + m.Length;
            }
            Append(b, s[at..], ref missing, depth);
            return new(b.ToString(), missing);
        }
        if (Sentence.IsMatch(s)) return Join(Sentence.Split(s), " ", " ", depth);
        foreach (string sep in Separators)
            if (Outside(s, sep) is { } parts) return Join(parts, sep, sep, depth);
        if (s[0] == '(' && s[^1] == ')') return Around(s, "(", ")", depth);
        if (s[0] == '„' && s[^1] == '“') return Around(s, "“", "”", depth);
        int open = s.IndexOf(" (", StringComparison.Ordinal);
        if (open > 0)
        {
            int close = s.IndexOf(')', open);
            if (close < 0 || close == s.Length - 1) return Join(new[] { s[..open], s[(open + 1)..] }, " ", " ", depth);
            return Join(new[] { s[..(close + 1)], s[(close + 1)..] }, "", "", depth);
        }
        if (s.Contains(" und ", StringComparison.Ordinal)) return Join(s.Split(" und "), " und ", " and ", depth) is { Missing: null } both ? both : null;
        if (s.Contains(" oder ", StringComparison.Ordinal)) return Join(s.Split(" oder "), " oder ", " or ", depth) is { Missing: null } both ? both : null;
        if (s.Contains('/')) return Join(s.Split('/'), "/", "/", depth);
        return null;
    }

    const int MaxCuts = 24;

    /// <summary>
    /// A whole text of the dictionary at the start or end of a longer one ("Stufe 0 – Befehle: Arbeiter tun nur, was …"): it
    /// stays in one piece although it has commas and colons itself. The longest wins.
    /// </summary>
    Shown? AroundKnown(string s, int depth)
    {
        int length = 0, from = 0, gap = 0, cuts = 0;
        string english = null;
        void Cut(int at, int width)
        {
            if (at <= 0 || at + width >= s.Length || ++cuts > MaxCuts) return;
            if (at > length && Exact(s[..at]) is { } head) (length, from, gap, english) = (at, 0, width, head);
            int tail = s.Length - at - width;
            if (tail > length && Exact(s[(at + width)..]) is { } end) (length, from, gap, english) = (tail, at + width, width, end);
        }
        for (int i = s.IndexOf('\n'); i >= 0; i = s.IndexOf('\n', i + 1)) Cut(i, 1);
        if (s.IndexOf('\n') < 0) foreach (Match m in Sentence.Matches(s)) Cut(m.Index, 1);
        if (s.IndexOf('\n') < 0) foreach (string sep in Separators) // lines first: a cut inside a line would tear it apart
            for (int i = s.IndexOf(sep, StringComparison.Ordinal); i >= 0; i = s.IndexOf(sep, i + 1, StringComparison.Ordinal)) Cut(i, sep.Length);
        if (english == null) return null;
        // Without the separator: ": Im Weg: Truhe" would not fit "Im Weg: {0}".
        var rest = Piece(from == 0 ? s[(length + gap)..] : s[..(from - gap)], depth);
        return new(from == 0 ? english + s[length..(length + gap)] + rest.Text : rest.Text + s[(from - gap)..from] + english, rest.Missing);
    }

    Shown Around(string s, string open, string close, int depth)
    {
        var inner = Piece(s[1..^1], depth);
        return new(open + inner.Text + close, inner.Missing);
    }

    /// <summary>The pieces between a separator, not counting those in brackets ("4 Bretter (6 im Lager, 0 im Inventar), 2 Holz"); null = none.</summary>
    static string[] Outside(string s, string sep)
    {
        List<string> parts = null;
        int from = 0, deep = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '(') deep++;
            else if (s[i] == ')' && deep > 0) deep--;
            if (deep > 0 || string.CompareOrdinal(s, i, sep, 0, sep.Length) != 0) continue;
            (parts ??= new()).Add(s[from..i]);
            from = i + sep.Length;
            i = from - 1;
        }
        if (parts == null) return s.Contains(sep, StringComparison.Ordinal) && !s.Contains(" (") && !(s[0] == '(' && s[^1] == ')') ? s.Split(sep) : null;
        parts.Add(s[from..]);
        return parts.ToArray();
    }

    Shown Join(string[] parts, string german, string english, int depth)
    {
        var b = new StringBuilder();
        string missing = null;
        for (int i = 0; i < parts.Length; i++)
        {
            if (i > 0) b.Append(english);
            Append(b, parts[i], ref missing, depth);
        }
        return new(b.ToString(), missing);
    }

    void Append(StringBuilder b, string part, ref string missing, int depth)
    {
        var p = Piece(part, depth);
        b.Append(p.Text);
        if (p.Missing != null) missing = missing == null ? p.Missing : missing + " ¦ " + p.Missing;
    }

    /// <summary>"+5 Holz (3)": the words between numbers and signs; words side by side only if all of them are known.</summary>
    Shown Leaf(string s)
    {
        int from = 0, to = s.Length;
        while (!char.IsLetter(s[from])) from++;
        while (!char.IsLetter(s[to - 1])) to--;
        string core = s[from..to];
        string known = Known(core);
        if (known == null && core.Contains(' '))
        {
            var words = core.Split(' ');
            var parts = new List<string>();
            for (int i = 0; i < words.Length;)
            {
                string hit = null;
                int n = words.Length;
                for (; n > i; n--)
                {
                    string phrase = string.Join(' ', words, i, n - i);
                    if ((hit = HasLetter(phrase) ? Known(phrase) : Numbers(phrase)) != null) break;
                }
                if (hit == null) return new(s, s);
                parts.Add(hit);
                i = n;
            }
            known = string.Join(' ', parts);
        }
        return known == null ? new(s, s) : new(Numbers(s[..from]) + known + Numbers(s[to..]), null);
    }

    /// <summary>A known text, or something no language changes: a single letter (keys), a roman number.</summary>
    string Known(string s) => Exact(s) ?? (s.Length == 1 || s.All(c => c is 'I' or 'V' or 'X') ? s : null);

    static bool HasLetter(string s)
    {
        foreach (char c in s) if (char.IsLetter(c)) return true;
        return false;
    }

    // ---- numbers ----

    // 24.12.2026 | 1.234.567,8 (not an IP address or a version) | 1,5 | "50 %"
    static readonly Regex Number = new(
        @"(?<![\d.,])(?:(?<d>\d\d)\.(?<m>\d\d)\.(?<y>\d{4})|(?<t>[1-9]\d{0,2}(?:\.\d{3}){1,2})(?:,(?<f>\d+))?|(?<t>\d+),(?<f>\d+))(?![.,]?\d)|(?<=\d) (?=%)",
        RegexOptions.CultureInvariant);
    static readonly string[] Months = { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };

    /// <summary>German numbers, percentages and dates in the English form.</summary>
    public static string Numbers(string s)
    {
        if (s.IndexOfAny(NumberSigns) < 0) return s;
        return Number.Replace(s, m =>
        {
            if (m.Groups["y"].Success)
                return int.TryParse(m.Groups["m"].Value, out int month) && month is >= 1 and <= 12
                    ? $"{Months[month - 1]} {m.Groups["d"].Value.TrimStart('0')}, {m.Groups["y"].Value}" : m.Value;
            if (!m.Groups["t"].Success) return "";
            return m.Groups["t"].Value.Replace('.', ',') + (m.Groups["f"].Success ? "." + m.Groups["f"].Value : "");
        });
    }

    static readonly char[] NumberSigns = { '.', ',', '%' };
}
