using System;
using System.IO;
using System.Linq;
using System.Text;
using Gnomeworks.LangTool;

// dotnet run --project tools/LangTool -- <command>      (from the project folder)
//   update          writes new German texts as open entries ("") into data/lang/en/<area>.json; translations stay.
//                   Entries whose German text is gone are kept and listed; "update --prune" removes them.
//   check           open, orphaned and wrong entries; exit code 1 if something is wrong
//   where <text>    source line and the C# expressions behind {0}, {1} … of every key that contains the text
//   list <area>     open keys of an area with place and values (work list for a translator)
//   show <German>   what the game shows in English for a finished German text
//   unsure          single words the scan takes for internal names (put shown ones into areas.json "words")

Console.OutputEncoding = new UTF8Encoding(false);
string root = Directory.GetCurrentDirectory();
while (root != null && !File.Exists(Path.Combine(root, "tools/LangTool/areas.json"))) root = Path.GetDirectoryName(root);
if (root == null) { Console.WriteLine("Bitte im Projektordner starten."); return 2; }
string command = args.FirstOrDefault() ?? "check", rest = string.Join(' ', args.Skip(1));
var files = LangFiles.Load(root);
if (command == "show")
{
    var book = files.Book();
    Console.WriteLine(book.Show(rest));
    if (book.Gaps(rest) is { Length: > 0 } gaps) Console.WriteLine("offen: " + gaps);
    return 0;
}
var config = LangConfig.Load(root);
var scan = LangScan.Run(root, config);
void Print(LangText t) => Console.WriteLine($"{t.File}:{t.Line}\t{t.Key.Replace("\n", "\\n")}{string.Concat(t.Values.Select((v, i) => $"\n\t\t{{{i}}} = {v}"))}");
switch (command)
{
    case "unsure":
        foreach (var (word, at) in scan.Unsure) Console.WriteLine($"{word}\t{at}");
        return 0;
    case "where":
        foreach (var t in scan.Texts.Where(t => t.Key.Contains(rest, StringComparison.OrdinalIgnoreCase))) Print(t);
        return 0;
    case "list":
        var open = files.Entries.Where(e => e.Area == rest && e.English == "").Select(e => e.Key).ToHashSet();
        foreach (var t in scan.Texts.Where(t => open.Contains(t.Key)).DistinctBy(t => t.Key)) Print(t);
        return 0;
    case "update":
        if (files.Problems.Count > 0) { files.Problems.ForEach(Console.WriteLine); return 1; }
        var (areas, gone) = files.Merged(scan, config);
        bool prune = args.Contains("--prune");
        foreach (var e in gone)
        {
            if (!prune && e.English != "") areas[e.Area].Add(e);
            if (e.English != "") Console.WriteLine($"{(prune ? "entfernt" : "verwaist")}: {e.Area} „{LangFiles.Short(e.Key)}“ = „{LangFiles.Short(e.English)}“");
        }
        LangFiles.Write(root, areas);
        foreach (var (area, list) in areas) Console.WriteLine($"{area,-12} {list.Count,5} Texte, {list.Sum(e => e.Key.Length),7} Zeichen, {list.Count(e => e.English == ""),5} offen");
        return 0;
    default:
        var state = LangCheck.Run(scan, config, files);
        foreach (string m in state.Mistakes.Take(60)) Console.WriteLine(m);
        Console.WriteLine($"{state.Texts} Texte, {state.Open} offen (erlaubt {config.OpenAllowed}), {state.Mistakes.Count} Fehler");
        return state.Mistakes.Count == 0 && state.Open <= config.OpenAllowed ? 0 : 1;
}
