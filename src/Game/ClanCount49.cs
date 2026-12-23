using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

/// <summary>0.49 German sentences with what a clan owns (questions before it is given up); each amount in its own right form.</summary>
public static class ClanCount
{
    static string Things(Net.ClanCountEvent c)
    {
        var parts = new List<string>();
        if (c.Buildings > 0) parts.Add(c.Buildings == 1 ? "1 Gebäude" : $"{UI(c.Buildings)} Gebäude");
        if (c.Workers > 0) parts.Add(c.Workers == 1 ? "1 Arbeiter" : $"{UI(c.Workers)} Arbeiter");
        if (c.Soldiers > 0) parts.Add(c.Soldiers == 1 ? "1 Soldat" : $"{UI(c.Soldiers)} Soldaten");
        if (c.Goods > 0) parts.Add(c.Goods == 1 ? "1 Ware im Lager" : $"{UI(c.Goods)} Waren im Lager");
        return parts.Count == 0 ? "" : parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " und " + parts[^1];
    }

    static string UI(int n) => n.ToString("N0", GermanFormat.Culture);

    static bool One(Net.ClanCountEvent c) => c.Buildings + c.Workers + c.Soldiers + c.Goods == 1;

    public static string Moves(Net.ClanCountEvent c, string to) =>
        Things(c) is { Length: > 0 } t ? $"{t} {(One(c) ? "geht" : "gehen")} an „{to}“." : "Der Clan besitzt noch nichts.";

    public static string Stays(Net.ClanCountEvent c) =>
        Things(c) is { Length: > 0 } t ? $"{t} {(One(c) ? "bleibt" : "bleiben")} beim Clan, ebenso die Forschung." : "Die Forschung bleibt beim Clan.";
}
