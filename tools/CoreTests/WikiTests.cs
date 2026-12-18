using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.CoreTests;

/// <summary>0.42 help wiki: data/wiki.json, generated building and item entries, links, search, pictures, mods.</summary>
public static class WikiTests
{
    public static void Register(Action<string, Action> add)
    {
        add("wiki 0.42: wiki.json loads without warnings; hand entries short and complete, every building and item has an entry", Data);
        add("wiki 0.42: links: other entries' names become links (first mention, whole words, never itself), bold and lists", Links);
        add("wiki 0.42: search ignores case and umlauts, titles first; pictures exist and are small", SearchAndPictures);
        add("wiki 0.42: a mod adds and replaces entries by id", Mods);
    }

    static void Load()
    {
        Program.LoadRealData();
        RecipeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "recipes.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
        WikiDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "wiki.json")));
    }

    static void Data()
    {
        Load();
        Assert.True(WikiDatabase.Warnings.Count == 0, "no warnings: " + string.Join("; ", WikiDatabase.Warnings));
        var names = new[] { "Grundlagen", "Steuerung", "Zusammenspiel", "Arbeiter", "Gebäude", "Rohstoffe", "Kampf", "Höhlen und Reisen", "Mehrspieler" };
        foreach (var n in names) Assert.True(WikiDatabase.Categories.Any(c => c.Name == n), $"category {n}");
        var hand = WikiDatabase.All.Where(e => e.Source == null).ToList();
        Assert.True(hand.Count >= 30, $"at least 30 hand entries ({hand.Count})");
        foreach (var e in hand)
        {
            Assert.True(e.Title.Length > 2 && e.Text.Length > 40, $"{e.Id}: title and text");
            // 0.43: "{key:action}" placeholders become the binding (mostly one letter); measured and checked as shown.
            string shown = KeyText.Resolve(e.Text, _ => "X");
            Assert.True(shown.Length <= 700, $"{e.Id}: short ({shown.Length} chars)");
            Assert.True(WikiDatabase.Categories.Any(c => c.Id == e.Category), $"{e.Id}: known category {e.Category}");
            Assert.False(shown.Contains('{') || shown.Contains('['), $"{e.Id}: no other placeholders or markup brackets");
        }
        foreach (var b in BuildingDatabase.All.Where(b => string.IsNullOrEmpty(b.ReplacedBy)))
        {
            var e = WikiDatabase.Get(b.Id);
            Assert.True(e != null && e.Title == b.Name && e.Category == WikiDatabase.CategoryBuildings, $"{b.Id}: generated entry");
            if (b.Cost.Count > 0) Assert.True(e.Text.Contains("**Kosten:**"), $"{b.Id}: cost listed");
        }
        foreach (var it in ItemDatabase.All) Assert.True(WikiDatabase.Get(it.Id) != null, $"{it.Id}: generated entry");
        var planks = WikiDatabase.Get("item.planks");
        Assert.True(planks.Text.Contains("**Herstellung:**") && planks.Text.Contains("Holz"), "planks: how they are made " + planks.Text);
        var forester = WikiDatabase.Get(FoodRules.Forester);
        Assert.True(forester.See.Contains("wiki.forestry") && forester.Aliases.Contains("Förstern"), "the hand extras reach the generated forester entry");
        Assert.True(WikiDatabase.Get("wiki.forestry")?.Image == "forestry.png", "Förster und Holzfäller has a picture");
    }

    static void Links()
    {
        Load();
        var e = WikiDatabase.Get("wiki.forestry");
        var linked = new List<string>();
        string bb = WikiRules.ToBbcode(e.Text, e.Id, WikiDatabase.LinkTerms, linked);
        Assert.True(linked.Contains(ForestryRules.WoodcutterHut) && linked.Contains(FoodRules.Forester), "Holzfällerhütte and Förster are links: " + string.Join(", ", linked));
        Assert.Equal(linked.Count, linked.Distinct().Count(), "every entry linked once");
        Assert.False(linked.Contains(e.Id), "never itself");
        Assert.True(bb.Contains("[url=wiki:" + ForestryRules.WoodcutterHut + "]"), "url tag");
        Assert.True(bb.Contains("  • "), "list lines");
        Assert.Equal(WikiRules.IdOfLink("wiki:" + FoodRules.Forester), FoodRules.Forester, "link id");
        Assert.True(WikiRules.IdOfLink("https://x") == null, "foreign meta ignored");
        // Whole words only, first mention, bold, escaped brackets.
        var terms = new List<(string, string)> { ("Holzfällerhütte", "a"), ("Holz", "b"), ("Lager", "c") };
        var ids = new List<string>();
        string t = WikiRules.ToBbcode("**Holz** im Dorflager [x], Holzfällerhütte und Holz, Lager.", "self", terms, ids);
        Assert.Equal("b,a,c", string.Join(",", ids), "in text order: Holz (inside bold), Holzfällerhütte, Lager – not Dorflager");
        Assert.Equal("Holz im Dorflager [x], Holzfällerhütte und Holz, Lager.", WikiRules.Plain(t), "plain text keeps the words: " + t);
        Assert.True(t.Contains("[b]") && t.Contains("[lb]x]"), "bold and escaped bracket: " + t);
        // Every entry renders with balanced tags.
        foreach (var x in WikiDatabase.All)
        {
            string s = WikiRules.ToBbcode(x.Text, x.Id, WikiDatabase.LinkTerms);
            int open = s.Split("[url=").Length - 1, close = s.Split("[/url]").Length - 1;
            Assert.Equal(open, close, $"{x.Id}: balanced links");
            Assert.False(s.Contains("**"), $"{x.Id}: no stray bold marks");
        }
    }

    static void SearchAndPictures()
    {
        Load();
        var a = WikiDatabase.Search("Förster").Select(h => h.Entry.Id).ToList();
        var b = WikiDatabase.Search("forster").Select(h => h.Entry.Id).ToList();
        Assert.True(a.SequenceEqual(b) && a.Count > 0, "umlauts and case do not matter");
        Assert.True(a.IndexOf("wiki.forestry") < 2 && a.Contains(FoodRules.Forester), "titles first: " + string.Join(", ", a.Take(4)));
        Assert.True(WikiDatabase.Search("zzzz").Count == 0, "nothing found");
        Assert.Equal(WikiDatabase.All.Count, WikiDatabase.Search("  ").Count, "empty query lists all");
        Assert.True(WikiDatabase.Search("strom kw").Any(h => h.Entry.Id == "building.water_wheel"), "several words");
        string folder = Path.Combine(Path.GetDirectoryName(Program.DataFolder.TrimEnd('/', '\\')) ?? "", "assets", "wiki");
        int pictures = 0;
        foreach (var e in WikiDatabase.All.Where(e => !string.IsNullOrEmpty(e.Image)))
        {
            string file = Path.Combine(folder, e.Image);
            Assert.True(File.Exists(file), $"{e.Id}: picture {file}");
            Assert.True(new FileInfo(file).Length < 200_000, $"{e.Id}: picture small");
            pictures++;
        }
        Assert.True(pictures >= 3, $"some pictures ({pictures})");
    }

    static void Mods()
    {
        Load();
        string baseJson = File.ReadAllText(Path.Combine(Program.DataFolder, "wiki.json"));
        var src = new ModSource { Folder = "C:/mods/wikimod", Origin = "user", ManifestJson = "{ \"id\": \"wikimod\", \"name\": \"W\", \"version\": \"1.0\" }" };
        src.DataFiles["wiki.json"] = "{ \"wiki\": [ { \"id\": \"mod.entry\", \"title\": \"Moddingtest\", \"category\": \"grundlagen\", \"text\": \"Ein Eintrag aus einer Mod über den Förster.\" }, { \"id\": \"wiki.hero\", \"title\": \"Held\", \"category\": \"grundlagen\", \"text\": \"Ersetzt durch eine Mod, länger als vierzig Zeichen.\" } ] }";
        var warnings = new List<string>();
        var manifest = ModRules.ParseManifest(src.ManifestJson, "wikimod", warnings);
        var mod = new LoadedMod { Manifest = manifest, Source = src, Hash = "x" };
        string merged = ModRules.Merge("wiki.json", baseJson, new[] { mod }, warnings);
        WikiDatabase.LoadFromJson(merged);
        Assert.True(WikiDatabase.Get("mod.entry")?.Title == "Moddingtest", "added");
        Assert.True(WikiDatabase.Get("wiki.hero")?.Text.StartsWith("Ersetzt") == true, "replaced");
        Assert.True(WikiDatabase.Get("wiki.forestry") != null, "the others stay");
        Assert.True(ModRules.WrapperKey("wiki.json") == "wiki", "wiki.json is a mod data file");
        WikiDatabase.LoadFromJson(baseJson);
    }
}
