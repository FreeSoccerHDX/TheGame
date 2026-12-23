using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gnomeworks.Game;

// 0.42 help wiki ("?" in the HUD, F1; src/UI/WikiWindow.cs). Godot-free: the hand-written entries of data/wiki.json
// (moddable: mods add or replace entries by id in a "wiki" list), entries generated from the game data (every
// building and item with its cost, purpose and recipes), the search and the links (names of other entries in a text
// become clickable). Entry text is plain text: "**fett**", paragraphs with an empty line, "- " for list lines.

public sealed class WikiCategory
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class WikiEntry
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Category { get; set; } = "";
    public string Text { get; set; } = "";
    /// <summary>Picture under assets/wiki/ (file name), optional.</summary>
    public string Image { get; set; }
    /// <summary>Caption under the picture.</summary>
    public string Caption { get; set; }
    /// <summary>Other words that link here ("Förstern", "Försterhütte").</summary>
    public List<string> Aliases { get; set; } = new();
    /// <summary>Entries shown under "Siehe auch".</summary>
    public List<string> See { get; set; } = new();
    /// <summary>Building or item id the entry was generated from (null = hand-written).</summary>
    [JsonIgnore] public string Source { get; set; }
    /// <summary>Icon file of a generated entry (assets/icons).</summary>
    [JsonIgnore] public string Icon { get; set; }
}

public sealed class WikiData
{
    public List<WikiCategory> Categories { get; set; } = new();
    public List<WikiEntry> Wiki { get; set; } = new();
}

/// <summary>One search hit.</summary>
public sealed record WikiHit(WikiEntry Entry, int Rank);

public static class WikiDatabase
{
    public const string CategoryBuildings = "gebaeude", CategoryGoods = "rohstoffe", CategoryGear = "ausruestung";

    static WikiData _hand = new();
    static List<WikiEntry> _all = new();
    static Dictionary<string, WikiEntry> _byId = new(StringComparer.Ordinal);
    static List<WikiCategory> _categories = new();
    static List<(string Term, string Id)> _terms = new();

    public static List<string> Warnings { get; } = new();
    public static IReadOnlyList<WikiEntry> All => _all;
    public static IReadOnlyList<WikiCategory> Categories => _categories;
    public static WikiEntry Get(string id) => id != null && _byId.TryGetValue(id, out var e) ? e : null;
    public static string CategoryName(string id) => _categories.FirstOrDefault(c => c.Id == id)?.Name ?? id ?? "";

    /// <summary>Reads data/wiki.json (JSON with comments) and builds the entries with the game data loaded now.</summary>
    public static void LoadFromJson(string json)
    {
        Warnings.Clear();
        var read = JsonSerializer.Deserialize<WikiData>(GameJson.StripBom(json), GameJson.Read) ?? new WikiData();
        read.Categories = (read.Categories ?? new List<WikiCategory>()).Where(c => c != null && !string.IsNullOrWhiteSpace(c.Id)).ToList();
        read.Wiki = (read.Wiki ?? new List<WikiEntry>()).Where(e => e != null).ToList();
        _hand = read;
        Rebuild();
    }

    /// <summary>Builds the entry list again (hand entries plus the buildings and items of the loaded data).</summary>
    public static void Rebuild()
    {
        var list = new List<WikiEntry>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        _categories = _hand.Categories.Select(c => new WikiCategory { Id = c.Id, Name = string.IsNullOrWhiteSpace(c.Name) ? c.Id : c.Name }).ToList();
        void EnsureCategory(string id, string name)
        {
            if (_categories.All(c => c.Id != id)) _categories.Add(new WikiCategory { Id = id, Name = name });
        }
        var hand = new Dictionary<string, WikiEntry>(StringComparer.Ordinal);
        foreach (var e in _hand.Wiki)
        {
            if (string.IsNullOrWhiteSpace(e.Id))
            {
                Warnings.Add("entry without id skipped");
                continue;
            }
            if (hand.ContainsKey(e.Id))
            {
                Warnings.Add($"{e.Id}: duplicate id, later entry skipped");
                continue;
            }
            hand[e.Id] = e;
        }
        // Generated: every building of the build menu and every item; a hand entry with the same id gives the text.
        foreach (var b in BuildingDatabase.All.Where(b => b != null && string.IsNullOrEmpty(b.ReplacedBy) && !string.IsNullOrWhiteSpace(b.Name)))
        {
            hand.TryGetValue(b.Id, out var h);
            EnsureCategory(CategoryBuildings, "Gebäude");
            list.Add(new WikiEntry
            {
                Id = b.Id, Title = b.Name, Category = h?.Category is { Length: > 0 } c ? c : CategoryBuildings, Source = b.Id, Icon = b.Icon,
                Text = WikiFacts.Building(b, h?.Text), Image = h?.Image, Caption = h?.Caption,
                Aliases = h?.Aliases ?? new List<string>(), See = h?.See ?? new List<string>(),
            });
            ids.Add(b.Id);
        }
        foreach (var it in ItemDatabase.All.Where(i => i != null && !string.IsNullOrWhiteSpace(i.Name)).OrderBy(i => i.Name, StringComparer.CurrentCulture))
        {
            hand.TryGetValue(it.Id, out var h);
            bool gear = it.Category is ItemDef.CategoryTool or ItemDef.CategoryRune or ItemDef.CategoryEquipment;
            string cat = h?.Category is { Length: > 0 } c ? c : gear ? CategoryGear : CategoryGoods;
            EnsureCategory(gear ? CategoryGear : CategoryGoods, gear ? "Ausrüstung" : "Rohstoffe");
            list.Add(new WikiEntry
            {
                Id = it.Id, Title = it.Name, Category = cat, Source = it.Id, Icon = it.Icon,
                Text = WikiFacts.Item(it, h?.Text), Image = h?.Image, Caption = h?.Caption,
                Aliases = h?.Aliases ?? new List<string>(), See = h?.See ?? new List<string>(),
            });
            ids.Add(it.Id);
        }
        foreach (var e in hand.Values)
        {
            if (ids.Contains(e.Id)) continue;
            if (string.IsNullOrWhiteSpace(e.Title) && string.IsNullOrWhiteSpace(e.Text)) continue; // extra words for a building or item that is not there
            e.Title = string.IsNullOrWhiteSpace(e.Title) ? e.Id : e.Title;
            e.Text ??= "";
            e.Aliases ??= new List<string>();
            e.See ??= new List<string>();
            if (string.IsNullOrWhiteSpace(e.Category)) e.Category = _categories.FirstOrDefault()?.Id ?? "grundlagen";
            EnsureCategory(e.Category, e.Category);
            list.Add(new WikiEntry { Id = e.Id, Title = e.Title, Category = e.Category, Text = WikiFacts.Filled(e.Text), Image = e.Image, Caption = e.Caption, Aliases = e.Aliases, See = e.See }); // the file's text keeps its placeholders for the next Rebuild
            ids.Add(e.Id);
        }
        foreach (var e in list)
            foreach (var s in e.See.Where(s => !ids.Contains(s)))
                Warnings.Add($"{e.Id}: \"siehe auch\" {s} unknown");
        // Order: categories as in the file, hand entries in file order first, then the generated ones by name.
        var order = _categories.Select((c, i) => (c.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var handOrder = _hand.Wiki.Select((e, i) => (e.Id, i)).GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First().i);
        _all = list.OrderBy(e => order.TryGetValue(e.Category, out int o) ? o : 999)
            .ThenBy(e => e.Source == null ? 0 : 1)
            .ThenBy(e => e.Source == null && handOrder.TryGetValue(e.Id, out int i) ? i : 0)
            .ThenBy(e => e.Title, StringComparer.CurrentCulture).ToList();
        _byId = _all.ToDictionary(e => e.Id, StringComparer.Ordinal);
        // Link terms: titles and aliases, longest first; a term belongs to the first entry that names it (hand entries,
        // then buildings, then items).
        var terms = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var e in _all.OrderBy(e => e.Source == null ? 0 : BuildingDatabase.Get(e.Source) != null ? 1 : 2))
            foreach (var t in new[] { e.Title }.Concat(e.Aliases).Where(t => !string.IsNullOrWhiteSpace(t) && t.Length >= 3))
                terms.TryAdd(t.Trim(), e.Id);
        _terms = terms.Select(kv => (kv.Key, kv.Value)).OrderByDescending(x => x.Key.Length).ThenBy(x => x.Key, StringComparer.Ordinal).ToList();
    }

    public static IEnumerable<WikiEntry> InCategory(string category) => _all.Where(e => e.Category == category);

    /// <summary>Entries matching a query: title (0), alias (1), text (2); umlauts and case do not matter.</summary>
    public static List<WikiHit> Search(string query)
    {
        var words = WikiRules.Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return _all.Select(e => new WikiHit(e, 0)).ToList();
        var hits = new List<WikiHit>();
        foreach (var e in _all)
        {
            string title = WikiRules.Fold(L.T(e.Title)), alias = WikiRules.Fold(string.Join(" ", e.Aliases.Select(L.T))), text = WikiRules.Fold(L.T(KeyText.Resolve(e.Text))); // 0.43: search the shown keys
            int rank = 0;
            foreach (var w in words)
            {
                int r = title.Contains(w) ? (title.StartsWith(w) ? 0 : 1) : alias.Contains(w) ? 2 : text.Contains(w) ? 3 : -1;
                if (r < 0)
                {
                    rank = -1;
                    break;
                }
                rank = Math.Max(rank, r);
            }
            if (rank >= 0) hits.Add(new WikiHit(e, rank));
        }
        return hits.OrderBy(h => h.Rank).ThenBy(h => h.Entry.Source == null ? 0 : 1).ThenBy(h => L.T(h.Entry.Title), StringComparer.CurrentCulture).ToList();
    }

    /// <summary>The terms that link to entries (longest first).</summary>
    public static IReadOnlyList<(string Term, string Id)> LinkTerms
    {
        get
        {
            if (!L.Translated) return _terms;
            if (_shownTerms == null || _termsBook != L.Book || _termsOf != _terms)
            {
                (_termsBook, _termsOf) = (L.Book, _terms);
                _shownTerms = _terms.Select(t => (Term: L.T(t.Term), t.Id)).DistinctBy(t => t.Term).OrderByDescending(t => t.Term.Length).ThenBy(t => t.Term, StringComparer.Ordinal).ToList();
            }
            return _shownTerms;
        }
    }

    // 0.49: the terms in the player's language.
    static List<(string Term, string Id)> _shownTerms;
    static object _termsBook, _termsOf;
}

/// <summary>Texts of the generated entries (cost, age, workers, recipes).</summary>
public static class WikiFacts
{
    static string Name(string item) => EventRules.ItemName(item);

    /// <summary>0.49: numbers and names from the game data in a hand-written text: "{ages:count}", "{ages:names}".</summary>
    public static string Filled(string text) => text.Contains("{ages:", StringComparison.Ordinal)
        ? text.Replace("{ages:count}", TechDatabase.Ages.Count.ToString(CultureInfo.InvariantCulture)).Replace("{ages:names}", string.Join(", ", TechDatabase.Ages.Select(a => a.Name)))
        : text;

    static string Costs(IEnumerable<BuildCost> cost) =>
        cost == null ? "" : string.Join(", ", cost.Where(c => c != null && c.Amount > 0).Select(c => $"{VillageRules.Amount(c.Item, c.Amount)}"));

    public static string Building(BuildingDef b, string hand)
    {
        var sb = new StringBuilder();
        string text = !string.IsNullOrWhiteSpace(hand) ? hand.Trim() : (b.Description ?? "").Trim();
        if (text.Length > 0) sb.Append(text).Append("\n\n");
        var facts = new List<string>();
        string cost = Costs(b.Cost);
        if (cost.Length > 0) facts.Add($"**Kosten:** {cost}");
        if (!string.IsNullOrEmpty(b.Age)) facts.Add($"**Zeitalter:** {TechRules.AgeName(b.Age)}");
        if (b.Requires is { Count: > 0 }) facts.Add($"**Benötigt:** {string.Join(", ", b.Requires.Select(TechRules.NameOf))}");
        if (b.WorkerSlots > 0) facts.Add($"**Arbeitsplätze:** {b.WorkerSlots}");
        if (b.Population > 0) facts.Add(HousingRules.HasLevels(b) ? $"**Wohnraum:** {string.Join(" / ", b.Housing.Levels.Select(l => l.Places))} (Ausbau)" : $"**Wohnraum:** {b.Population}"); // 0.45
        if (b.PowerOutput > 0) facts.Add($"**Strom:** liefert {b.PowerOutput:0.#} kW");
        if (b.PowerUse > 0) facts.Add($"**Strom:** braucht {b.PowerUse:0.#} kW" + (b.RequiresPower ? ", steht ohne Strom still" : ""));
        facts.Add($"**Größe:** {b.SizeX} × {b.SizeZ} m");
        sb.Append(string.Join("\n", facts.Select(f => "- " + f)));
        return sb.ToString();
    }

    public static string Item(ItemDef it, string hand)
    {
        var sb = new StringBuilder();
        string text = !string.IsNullOrWhiteSpace(hand) ? hand.Trim() : (it.Description ?? "").Trim();
        if (text.Length > 0) sb.Append(text).Append("\n\n");
        var facts = new List<string>();
        var made = RecipeDatabase.All.Where(r => r.Outputs.Any(o => o.Item == it.Id)).Take(3).ToList();
        foreach (var r in made)
        {
            string where = string.IsNullOrEmpty(r.Station) ? "von Hand" : BuildingDatabase.Get(r.Station)?.Name ?? r.Station;
            string ins = string.Join(", ", r.Inputs.Select(i => $"{VillageRules.Amount(i.Item, i.Count)}"));
            int n = r.Outputs.First(o => o.Item == it.Id).Count;
            facts.Add($"**Herstellung:** {(ins.Length > 0 ? ins + " → " : "")}{ItemDatabase.Amount(it.Id, n)} ({where})");
        }
        if (it.WorkerCost is { Count: > 0 } && !string.IsNullOrEmpty(it.WorkerStation))
            facts.Add($"**Im Dorf:** {BuildingDatabase.Get(it.WorkerStation)?.Name ?? it.WorkerStation} aus {Costs(it.WorkerCost)}");
        var buildings = BuildingDatabase.All.Where(b => string.IsNullOrEmpty(b.ReplacedBy) && b.Cost.Any(c => c.Item == it.Id)).Select(b => b.Name).Distinct().ToList();
        if (buildings.Count > 0) facts.Add($"**Baustoff für:** {string.Join(", ", buildings.Take(6))}{(buildings.Count > 6 ? $" und {buildings.Count - 6} weitere" : "")}");
        var uses = RecipeDatabase.All.Where(r => r.Inputs.Any(i => i.Item == it.Id)).Select(r => r.DisplayName).Distinct().ToList();
        if (uses.Count > 0) facts.Add($"**Zutat für:** {string.Join(", ", uses.Take(6))}{(uses.Count > 6 ? $" und {uses.Count - 6} weitere" : "")}");
        if (facts.Count > 0) sb.Append(string.Join("\n", facts.Select(f => "- " + f)));
        return sb.ToString().TrimEnd();
    }
}

/// <summary>Search folding and the BBCode of an entry (links to other entries, bold, lists).</summary>
public static class WikiRules
{
    public const string LinkPrefix = "wiki:";

    /// <summary>Lower case, umlauts folded ("Förster" → "forster", "ß" → "ss"), punctuation to spaces.</summary>
    public static string Fold(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length);
        foreach (char ch in text.ToLowerInvariant())
        {
            switch (ch)
            {
                case 'ä': sb.Append('a'); break;
                case 'ö': sb.Append('o'); break;
                case 'ü': sb.Append('u'); break;
                case 'ß': sb.Append("ss"); break;
                default: sb.Append(char.IsLetterOrDigit(ch) ? ch : ' '); break;
            }
        }
        return sb.ToString();
    }

    static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '-';

    /// <summary>
    /// The text as BBCode for a RichTextLabel: "[" escaped, **bold**, list lines with a bullet, and the first mention
    /// of every other entry (title or alias, whole words) as [url=wiki:id]…[/url]. Ids in <paramref name="linked"/>.
    /// </summary>
    public static string ToBbcode(string text, string selfId, IReadOnlyList<(string Term, string Id)> terms, List<string> linked = null)
    {
        if (string.IsNullOrEmpty(text)) return "";
        // Find links on the plain text (no overlap, first mention per entry).
        bool ignoreCase = L.Translated; // 0.49: English writes "sawmill" within a sentence
        var marks = new List<(int Start, int Length, string Id)>();
        var used = new HashSet<string>(StringComparer.Ordinal) { selfId ?? "" };
        var taken = new bool[text.Length];
        foreach (var (term, id) in terms ?? Array.Empty<(string, string)>())
        {
            if (used.Contains(id)) continue;
            int from = 0;
            while (from <= text.Length - term.Length)
            {
                int at = text.IndexOf(term, from, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
                if (at < 0) break;
                int end = at + term.Length;
                bool word = (at == 0 || !IsWordChar(text[at - 1])) && (end >= text.Length || !IsWordChar(text[end]));
                bool free = word && !Enumerable.Range(at, term.Length).Any(i => taken[i]);
                if (free)
                {
                    marks.Add((at, term.Length, id));
                    for (int i = at; i < end; i++) taken[i] = true;
                    used.Add(id);
                    break;
                }
                from = at + 1;
            }
        }
        marks.Sort((a, b) => a.Start.CompareTo(b.Start));
        linked?.AddRange(marks.Select(m => m.Id)); // in text order
        var sb = new StringBuilder(text.Length + marks.Count * 24);
        int pos = 0;
        foreach (var m in marks)
        {
            sb.Append(Escape(text[pos..m.Start]));
            sb.Append("[url=").Append(LinkPrefix).Append(m.Id).Append("][color=#8fd0ee]").Append(Escape(text.Substring(m.Start, m.Length))).Append("[/color][/url]");
            pos = m.Start + m.Length;
        }
        sb.Append(Escape(text[pos..]));
        // Bold and list lines (after the links: "**" never touches a link).
        string s = sb.ToString();
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\*\*(.+?)\*\*", "[b]$1[/b]");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"(?m)^- ", "  • ");
        return s;
    }

    static string Escape(string s) => s.Replace("[", "[lb]");

    /// <summary>The entry id of a clicked link ("wiki:building.forester" → "building.forester"), else null.</summary>
    public static string IdOfLink(string meta) =>
        meta != null && meta.StartsWith(LinkPrefix, StringComparison.Ordinal) ? meta[LinkPrefix.Length..] : null;

    /// <summary>Visible text of BBCode (tests).</summary>
    public static string Plain(string bbcode) =>
        System.Text.RegularExpressions.Regex.Replace(bbcode ?? "", @"\[(/?\w+)(=[^\]]*)?\]", m => m.Groups[1].Value == "lb" ? "[" : "");
}
