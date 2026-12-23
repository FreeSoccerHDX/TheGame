using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.LangTool;

/// <summary>State of the English version: used by the command "check" and by CoreTests (Lang49Tests).</summary>
public sealed record LangCheck(int Texts, int Open, List<string> Mistakes)
{
    public static LangCheck Run(LangScan scan, LangConfig config, LangFiles files)
    {
        var mistakes = files.Mistakes();
        var (areas, gone) = files.Merged(scan, config);
        mistakes.AddRange(gone.Select(e => $"verwaist in {e.Area}.json: „{LangFiles.Short(e.Key)}“ (LangTool update --prune)"));
        var all = areas.Values.SelectMany(l => l).ToList();
        return new(all.Count, all.Count(e => e.English == ""), mistakes);
    }
}
