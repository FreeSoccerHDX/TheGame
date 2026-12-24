using System;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.LangTool;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.49 English version: recognising finished German texts (Game/Lang49.cs), collecting texts from code (tools/LangTool) and
/// the state of data/lang/en: no wrong placeholders, no orphans, no more open texts than allowed in tools/LangTool/areas.json.
/// </summary>
public static class Lang49Tests
{
    public static void Register(Action<string, Action> add)
    {
        add("language 0.49: texts, formats, inserted names, plural, untouched player names", Formats);
        add("language 0.49: parts of a text – lines, sentences, colour tags, brackets, numbers with words", Parts);
        add("language 0.49: numbers, percentages and dates in English; versions and addresses stay", Numbers);
        add("language 0.49: unknown texts stay German and are reported, German mode returns the same text", Unknown);
        add("language 0.49: the scan finds formats, inline choices and joined texts, and skips log lines and names", Scan);
        add("language 0.49: data/lang/en has no mistakes or orphans and at most the allowed number of open texts", Files);
        add("language 0.49: looking up a text costs little time and shown again no memory", Cost);
    }

    static LangBook Book()
    {
        var b = new LangBook("en");
        void A(string de, string en) => b.Add(de, en);
        A("Holz", "Wood"); A("Stein", "Stone"); A("Lager", "Storage"); A("Turm", "Tower"); A("Kosten", "Cost"); A("Tage", "days"); A("fehlt", "missing");
        A("{0} Arbeiter", "{0} {0|worker|workers}");
        A("{0} ist fertig.", "{0} is finished.");
        A("{0} ist beigetreten", "{0!} joined");
        A("Noch {0} Tage bis {1}", "{0} {0|day|days} left until {1}");
        A("Winter", "winter");
        A("Im Umkreis von {0} fehlt {1}", "{1} is missing within {0}");
        A("{0} fehlt", "{0} is missing");
        A("Drücke {key:command}, um zu laufen.", "Press {key:command} to walk.");
        A("Rechtsklick", "Right click");
        A("Das geht nicht.", "That does not work.");
        A("Klicke „{0}“ an", "Click “{0}”");
        A("Nur Befehle: ein Ziel, dann warten sie; sonst nichts.", "Orders only: one target, then they wait.");
        A("{0} s warten · Klick: {1} bauen", "wait {0} s · Click: build {1}"); A("fällen", "chop");
        A("{0}lager", "{0} storage"); A("Lager ist voll: {0}", "Storage is full: {0}");
        return b;
    }

    static void Shows(string english, string german, string what) => Assert.Equal(english, Book().Show(german), what);

    static void Formats()
    {
        Shows("Wood", "Holz", "a text");
        Shows("wood", "holz", "small first letter");
        Shows("WOOD", "HOLZ", "capitals");
        Shows("1 worker", "1 Arbeiter", "singular");
        Shows("1,234 workers", "1.234 Arbeiter", "plural with an English number");
        Shows("Tower is finished.", "Turm ist fertig.", "the inserted name is translated");
        Shows("Holz joined", "Holz ist beigetreten", "a player called Holz keeps the name");
        Shows("3 days left until winter", "Noch 3 Tage bis Winter", "two values");
        Shows("Wood is missing within 12.5 m", "Im Umkreis von 12,5 m fehlt Holz", "order changed; the longer format wins");
        Shows("Press Right click to walk.", "Drücke Rechtsklick, um zu laufen.", "a named placeholder");
        Shows("Click “Storage”", "Klicke „Lager“ an", "quotation marks");
        Shows("Wood storage", "Holzlager", "a value glued to a word");
        Shows("That does not work!", "Das geht nicht!", "other punctuation at the end");
    }

    static void Parts()
    {
        Shows("Cost:\n5 Wood, 3 Stone", "Kosten:\n5 Holz, 3 Stein", "lines and lists");
        Shows("3 Wood, 1 worker", "3 Holz, 1 Arbeiter", "each amount of a list has its own number");
        Shows("[b]Cost:[/b] [color=#ff0000]12 Wood[/color]", "[b]Kosten:[/b] [color=#ff0000]12 Holz[/color]", "tags");
        Shows("**Cost:** 5 Wood", "**Kosten:** 5 Holz", "wiki marks");
        Shows("Tower is finished. That does not work.", "Turm ist fertig. Das geht nicht.", "two sentences");
        Shows("Storage (1 worker)", "Lager (1 Arbeiter)", "brackets");
        Shows("+5 Wood · Tower", "+5 Holz · Turm", "signs");
        Shows("Tower and Storage", "Turm und Lager", "and");
        Shows("Tower: Orders only: one target, then they wait.\nStorage", "Turm: Nur Befehle: ein Ziel, dann warten sie; sonst nichts.\nLager", "a known text with commas inside a longer one");
        Shows("Storage – Tower: Orders only: one target, then they wait.\nTower – Storage: Orders only: one target, then they wait.",
            "Lager – Turm: Nur Befehle: ein Ziel, dann warten sie; sonst nichts.\nTurm – Lager: Nur Befehle: ein Ziel, dann warten sie; sonst nichts.", "line by line");
        Shows("Click: build Tower\nwait 5 s", "Klick: Turm bauen\n5 s warten", "parts of an entry on their own");
        Shows("Chop (3 workers)", "Fällen (3 Arbeiter)", "a verb with a capital letter");
        Shows("4 Wood (6 Stone, 0 Tower), 2 Stone", "4 Holz (6 Stein, 0 Turm), 2 Stein", "lists in brackets");
        Shows("Storage (1 worker): 5 Wood", "Lager (1 Arbeiter): 5 Holz", "after a bracket");
        Shows("Storage (1 worker) Wood", "Lager (1 Arbeiter) Holz", "a word after a bracket");
        Shows("Tower is missing:", "Turm fehlt:", "a format with other punctuation");
        Shows("Träger und Lager", "Träger und Lager", "no half sentences");
        Shows("  Wood ", "  Holz ", "spaces stay");
        Shows("/give <Holz> [Stein] – Cost", "/give <Holz> [Stein] – Kosten", "a chat command stays as it is");
        Shows("Tower: Storage is full: Wood", "Turm: Lager ist voll: Holz", "a format after a known start and a colon"); // was "Tower: Lager ist voll: Wood"
    }

    static void Numbers()
    {
        foreach (var (de, en) in new[] { ("1.234", "1,234"), ("1.234.567,8", "1,234,567.8"), ("0,5", "0.5"), ("50 %", "50%"), ("12,5 %", "12.5%"), ("24.12.2026", "Dec 24, 2026"),
                     ("0.49.0", "0.49.0"), ("192.168.100.200", "192.168.100.200"), ("127.0.0.1:7777", "127.0.0.1:7777"), ("12:30", "12:30"), ("1,2,3", "1,2,3"), ("3/12", "3/12") })
            Assert.Equal(en, LangBook.Numbers(de), de);
    }

    static void Unknown()
    {
        var b = Book();
        Assert.Equal("Völlig neuer Satz", b.Show("Völlig neuer Satz"), "stays German");
        Assert.Equal("Völlig neuer Satz", b.Gaps("Holz · Völlig neuer Satz"), "the gap is named");
        Assert.Equal("", b.Gaps("Holz · 5 Stein"), "complete");
        string reported = null;
        b.Missing = (text, gaps) => reported = gaps;
        b.Show("Turm: Unbekannt");
        Assert.Equal("Unbekannt", reported, "reported");
        string s = new string("Holz".ToCharArray());
        L.Use(null);
        Assert.True(ReferenceEquals(s, L.T(s)), "German: the same object");
        Assert.Equal("de", L.ForSystem("de_AT"), "Austria");
        Assert.Equal("en", L.ForSystem("fr"), "France");
    }

    static void Scan()
    {
        var config = LangConfig.Load(Root);
        string Keys(string code) => string.Join(" ¦ ", LangScan.Of("class T { void M(int n, string name, bool on) { " + code + " } }", config).Texts.Select(t => t.Key));
        Assert.Equal("Haus bauen", Keys("var x = \"Haus bauen\";"), "a text");
        Assert.Equal("{0} von {1}", Keys("var x = $\"{n:0.0} von {name}\";"), "values without their format");
        Assert.Equal("{0} Haus fertig ¦ {0} Häuser fertig", Keys("var x = $\"{n} {(n == 1 ? \"Haus\" : \"Häuser\")} fertig\";"), "both words of a choice");
        Assert.Equal("Noch {0} Tage", Keys("var x = \"Noch \" + n + \" Tage\";"), "joined texts");
        Assert.Equal("Kosten", Keys("b.Append(\"Kosten: \");"), "without the sign to the next piece");
        Assert.Equal("", Keys("GD.Print(\"Welt geladen\"); if (name == \"Haus\") { } Get(\"item.wood\"); throw new ArgumentException(\"Kein Wert\"); new Label { Name = \"Titel\" };"), "no player texts");
    }

    static string Root => Path.GetFullPath(Path.Combine(Program.DataFolder, ".."));

    static void Files()
    {
        var config = LangConfig.Load(Root);
        var state = LangCheck.Run(LangScan.Run(Root, config), config, LangFiles.Load(Root));
        Assert.True(state.Mistakes.Count == 0, $"{state.Mistakes.Count} mistakes (dotnet run --project tools/LangTool -- check):\n" + string.Join("\n", state.Mistakes.Take(8)));
        Assert.True(state.Open <= config.OpenAllowed, $"{state.Open} texts without English, allowed {config.OpenAllowed} (tools/LangTool/areas.json)");
        Assert.True(state.Texts > 4000, $"the scan finds the texts of the game ({state.Texts})");
    }

    static void Cost()
    {
        // The real files with every open text filled, so the index has the size of the finished translation.
        var config = LangConfig.Load(Root);
        var files = LangFiles.Load(Root);
        var book = new LangBook("en");
        foreach (var e in files.Merged(LangScan.Run(Root, config), config).Areas.Values.SelectMany(a => a)) book.Add(e.Key, e.English.Length > 0 ? e.English : e.Key);
        book.Show("warm");
        for (int i = 0; i < 300; i++) book.Show($"Noch {i} Tage: {i} Holz, {i} Stein");
        var time = Environment.CpuUsage.UserTime;
        for (int i = 1000; i < 3000; i++) book.Show($"Noch {i} Tage: {i} Holz, {i} Stein");
        double us = (Environment.CpuUsage.UserTime - time).TotalMilliseconds / 2;
        Assert.True(us < 1000, $"a new composed text takes {us:0} µs");
        string same = "Noch 2999 Tage: 2999 Holz, 2999 Stein";
        book.Show(same);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) book.Show(same);
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 1000, "a text shown before allocates nothing");
        Console.WriteLine($"  language: new composed text {us:0} µs, {book.Count} texts");
    }
}
