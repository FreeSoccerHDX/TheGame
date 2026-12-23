using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gnomeworks.Game;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.49 player texts: singular and plural from one helper (Plural, ItemDatabase.Amount), ages and buildings that exist,
/// one word for one thing, "du", no developer words, no "(en)". Checks data/*.json and the string literals of src.
/// </summary>
public static class Texts49Tests
{
    public static void Register(Action<string, Action> add)
    {
        add("texts 0.49: every item has a plural; amounts read right (1 Brett, 3 Steinäxte, 1.250 Holz)", Amounts);
        add("texts 0.49: Plural picks whole variants and fills further values", Variants);
        add("texts 0.49: every age named in data and code exists", Ages);
        add("texts 0.49: the hint for the weapon bench names the research and its real building", BenchHint);
        add("texts 0.49: one word for one thing, du, no developer words, no bracket plurals", Words);
    }

    static void Amounts()
    {
        Program.LoadRealData();
        foreach (var it in ItemDatabase.All) Assert.False(string.IsNullOrWhiteSpace(it.Plural), $"{it.Id}: no \"plural\" in items.json");
        Assert.Equal("1 Steinaxt", ItemDatabase.Amount("item.stone_axe", 1), "one");
        Assert.Equal("3 Steinäxte", ItemDatabase.Amount("item.stone_axe", 3), "many");
        Assert.Equal("0 Steinäxte", ItemDatabase.Amount("item.stone_axe", 0), "none");
        Assert.Equal("1 Brett", ItemDatabase.Amount("item.planks", 1), "a name that is a plural already");
        Assert.Equal("5 Bretter", ItemDatabase.Amount("item.planks", 5), "planks");
        Assert.Equal("1.250 Holz", VillageRules.Amount("item.wood", 1250), "German number");
        Assert.Equal("20 Nahrung", VillageRules.Amount(VillageRules.Food, 20), "food");
        Assert.Equal("2 item.none", ItemDatabase.Amount("item.none", 2), "unknown id");
    }

    static void Variants()
    {
        Assert.Equal("1 Ladung da", Plural.Text(1, "{0} Ladung da", "{0} Ladungen da"), "one");
        Assert.Equal("0 Ladungen da", Plural.Text(0, "{0} Ladung da", "{0} Ladungen da"), "zero is plural");
        Assert.Equal("A: 2 Punkte (B)", Plural.Text(2, "{1}: {0} Punkt ({2})", "{1}: {0} Punkte ({2})", "A", "B"), "further values");
    }

    static string Root => Path.GetFullPath(Path.Combine(Program.DataFolder, ".."));
    static readonly Regex Literal = new("\"(?:[^\"\\\\\\n]|\\\\.)*\"", RegexOptions.CultureInvariant);
    static readonly Regex Comment = new(@"\s//\s.*$", RegexOptions.CultureInvariant);

    /// <summary>All texts a player can read: strings of data/*.json (not the search words of the wiki) and literals of the game's sources.</summary>
    static IEnumerable<(string Where, string Text)> PlayerTexts()
    {
        var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        foreach (string file in Directory.EnumerateFiles(Program.DataFolder, "*.json"))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file), options);
            foreach (string s in Strings(doc.RootElement)) yield return (Path.GetFileName(file), s);
        }
        foreach (string file in Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            string name = Path.GetFileName(file);
            if (name.StartsWith("Tour") || file.Replace('\\', '/').Contains("/Tour/")) continue;
            int n = 0;
            foreach (string line in File.ReadLines(file))
            {
                n++;
                string t = line.TrimStart();
                if (t.StartsWith("//") || t.Contains("GD.Print") || t.Contains("GD.Push")) continue;
                foreach (Match m in Literal.Matches(Comment.Replace(line, ""))) yield return ($"{name}:{n}", m.Value);
            }
        }
    }

    static IEnumerable<string> Strings(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.String: yield return e.GetString(); break;
            case JsonValueKind.Array:
                foreach (var x in e.EnumerateArray()) foreach (string s in Strings(x)) yield return s;
                break;
            case JsonValueKind.Object:
                foreach (var p in e.EnumerateObject().Where(p => p.Name != "aliases")) foreach (string s in Strings(p.Value)) yield return s;
                break;
        }
    }

    static readonly string[] OtherTimes = { "Jahreszeit", "Spielzeit", "Uhrzeit", "Tageszeit", "Abklingzeit", "Echtzeit", "Bauzeit", "Laufzeit", "Ruhezeit", "Erntezeit", "Regenzeit", "Zeit", "Entladezeit", "Jederzeit", "Mahlzeit", "Arbeitszeit" };

    static void Ages()
    {
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        var names = TechDatabase.Ages.Select(a => a.Name).ToHashSet();
        var wrong = new List<string>();
        foreach (var (where, text) in PlayerTexts())
        {
            foreach (Match m in Regex.Matches(text, @"[A-ZÄÖÜ][a-zäöüß]*zeit\b"))
                if (!names.Contains(m.Value) && !OtherTimes.Contains(m.Value)) wrong.Add($"{where}: {m.Value}");
        }
        Assert.True(wrong.Count == 0, "no such age: " + string.Join("; ", wrong.Distinct()));
    }

    static void BenchHint()
    {
        Program.LoadRealData();
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
        Assert.Equal("Dafür brauchst du eine Waffenwerkbank in der Nähe (Forschung „Waffenhandwerk“, Gebäude „Kriegsakademie“)",
            StationRules.NeedText(WeaponRules.BenchStation), "weapon bench");
    }

    /// <summary>What no player text says any more, and what it says instead.</summary>
    static readonly (string Pattern, string Instead)[] Banned =
    {
        (@"(?<!\{[^{}]*)[a-zäöü]\((en|e|n|s|er|r|innen)\)", "Plural.Text with whole variants"),
        (@"\{\([^{}]*== 1 \? """" : ""[a-z]{1,3}""\)\}", "Plural.Text with whole variants"),
        ("Vorrang", "Priorität"),
        ("Intelligenz", "Arbeiter-Stufe"),
        ("Lagerhaus", "Lager"),
        ("Bergwerk", "Mine"),
        (@"\b(euch|euer|eure[mnrs]?)\b", "du/dein"),
        ("Fraktion", "Clan or Siedlung"),
        ("Gastgeber", "Host"),
        ("Teamfarbe|vom Team|Das Team", "Clan"),
        (@"(Umschalt|Strg|Alt) \+ [A-ZÄÖÜ0-9{]", "Umschalt+Klick without spaces"),
        (@"seit 0\.\d", "no version numbers in descriptions"),
        ("Spielfigur|deine Figur", "Held"),
        (@"[Ss]print(et|taste|-Art)|\b(oder|mit|auch|und) Enter\b|\bEnter (öffnet|speichert)", "rennen, Eingabe"),
        ("Abrissmodus|Bau-Tab", "Abreißen / Baumenü, Reiter"),
    };

    static void Words()
    {
        var wrong = new List<string>();
        foreach (var (where, text) in PlayerTexts())
            foreach (var (pattern, instead) in Banned)
                if (Regex.IsMatch(text, pattern)) wrong.Add($"{where}: {text[..Math.Min(90, text.Length)]} ({instead})");
        Assert.True(wrong.Count == 0, wrong.Count + " texts: " + string.Join("\n  ", wrong.Take(40)));
    }
}
