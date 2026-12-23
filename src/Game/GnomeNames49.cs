using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

/// <summary>
/// 0.49 names of the gnomes: worked out from the unit's id, so everybody (host, guests, an old world) sees the same name
/// and nothing has to be saved or sent. Two gnomes share a name only when their ids lie 4096 apart.
/// </summary>
public static class GnomeNames
{
    static readonly string[] First =
    {
        "Alrik", "Alma", "Anselm", "Berta", "Balduin", "Bruna", "Brix", "Clara", "Cord", "Dorle", "Dankwart", "Edda", "Eike", "Elsbeth", "Emmo", "Fenja",
        "Fiete", "Frida", "Fridolin", "Gerda", "Gisbert", "Greta", "Gundula", "Hanno", "Hedda", "Helge", "Henrike", "Hilda", "Ida", "Ignaz", "Ilse", "Jasper",
        "Jette", "Jolanda", "Jost", "Karla", "Knut", "Kunibert", "Lena", "Linus", "Lotte", "Ludolf", "Magda", "Malte", "Minna", "Mika", "Nele", "Norwin",
        "Odo", "Olga", "Oskar", "Pippa", "Poldi", "Quirin", "Ragna", "Rolf", "Rosalie", "Selma", "Tilda", "Tjark", "Ulf", "Veit", "Wanda", "Zita",
    };

    /// <summary>The same in every language.</summary>
    public static IReadOnlyList<string> FirstNames => First;

    static readonly string[] Last =
    {
        "Moosbart", "Kieselstein", "Wurzelbein", "Pilzhut", "Funkenfels", "Tannengrün", "Bachlauf", "Eichelfass", "Hammerschlag", "Laubfrosch", "Mohnkorn", "Nussknacker", "Rübenzahl", "Silberzopf", "Torfstecher", "Unterholz",
        "Vogelbeer", "Walderdbeer", "Zapfenpflücker", "Ackerfurche", "Birkenrinde", "Distelfink", "Erdreich", "Farnwedel", "Glimmerstaub", "Haselstrauch", "Immergrün", "Käferflügel", "Lehmgrube", "Mühlrad", "Nebelwald", "Ofenrohr",
        "Pfefferminz", "Quellwasser", "Rauchfang", "Schaufelstiel", "Talglicht", "Uferschilf", "Veilchenblau", "Wetterstein", "Zinnkrug", "Apfelkern", "Blaubeer", "Dachsbau", "Eisenkraut", "Fingerhut", "Goldader", "Honigtopf",
        "Igelstachel", "Knopfauge", "Löwenzahn", "Maulwurf", "Nachtfalter", "Pechfackel", "Rosenkohl", "Schneckenhaus", "Steinpilz", "Trollblume", "Wacholder", "Wiesengrund", "Wollsocke", "Ziegelrot", "Zwiebelturm", "Kohlenglut",
    };

    /// <summary>Different ids below this have different names.</summary>
    public const int Count = 4096;

    /// <summary>The name of the gnome with this unit id ("Fiete Moosbart").</summary>
    public static string Of(long id)
    {
        int k = (int)(((id % Count + Count) % Count * 2531 + 777) % Count); // an odd factor: every value once
        return $"{First[k / Last.Length]} {Last[k % Last.Length]}";
    }

    /// <summary>The unit is a gnome with a name (not a siege engine, a drone or an enemy).</summary>
    public static bool Has(Unit u) => u != null && !CombatRules.IsHostile(u) && !MilitaryRules.IsSiege(u) && !FlightRules.Flies(u);

    /// <summary>How texts and windows call a unit: "Fiete Moosbart", "Bogenschütze Greta Pilzhut", "Rammbock #12".</summary>
    public static string Full(Unit u)
    {
        string kind = MilitaryRules.Get(u.Kind)?.Name;
        return !Has(u) ? $"{kind ?? u.Kind} #{u.Id}" : kind == null ? Of(u.Id) : $"{kind} {Of(u.Id)}";
    }

    /// <summary>The gnome a text speaks of (the first named one of <paramref name="units"/>), or null.</summary>
    public static Unit In(string text, IEnumerable<Unit> units)
    {
        if (string.IsNullOrEmpty(text)) return null;
        Unit best = null;
        int at = int.MaxValue;
        foreach (var u in units)
        {
            if (!Has(u)) continue;
            int i = text.IndexOf(Of(u.Id), StringComparison.Ordinal);
            if (i >= 0 && i < at) (best, at) = (u, i);
        }
        return best;
    }
}
