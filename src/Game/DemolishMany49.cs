using System.Collections.Generic;

namespace Gnomeworks.Game;

/// <summary>0.49: many buildings torn down or taken back with one command (GameAuthority.DemolishMany49.cs): limits and notices.</summary>
public static class DemolishManyRules
{
    /// <summary>Most buildings of one command.</summary>
    public const int Max = 600;

    public const string TextNotYours = "Abreißen dürfen das nur Mitglieder dieses Clans";
    public const string TextBegun = "Nichts zurückgenommen – der Bau hat schon angefangen";
    public const string TextNothing = "Es gibt nichts zum Zurücknehmen";

    /// <summary>
    /// The wall or path a piece belongs to: every piece of the same type and clan joined to it (also over corners), sites
    /// included, nearest first along the line, at most <see cref="Max"/>. Another building: only itself.
    /// </summary>
    public static List<Building> LineOf(Building from, BuildingStore all)
    {
        var line = new List<Building>();
        if (from == null || all == null) return line;
        line.Add(from);
        if (!WayRules.IsLine(BuildingDatabase.Get(from.Def))) return line;
        int team = VillageRules.TeamOf(from);
        var cells = new Dictionary<(int, int), Building>();
        foreach (var b in all.All)
            if (b.Def == from.Def && b.Level == from.Level && VillageRules.TeamOf(b) == team) cells[(b.X, b.Z)] = b;
        cells.Remove((from.X, from.Z));
        for (int i = 0; i < line.Count && line.Count < Max; i++)
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
                if (line.Count < Max && cells.Remove((line[i].X + dx, line[i].Z + dz), out var next)) line.Add(next);
        return line;
    }

    /// <summary>"1 Feld" / "27 Felder".</summary>
    public static string CountText(int n) => n == 1 ? "1 Feld" : $"{n} Felder";

    public static string CancelText(int n) => n == 0 ? TextNothing : n == 1 ? "Abriss angehalten" : $"{n} Abrisse angehalten";

    /// <summary>The notice after "Rückgängig": sites taken back, pieces already begun (they stay).</summary>
    public static string UndoText(int removed, int begun)
    {
        if (removed == 0) return begun > 0 ? TextBegun : TextNothing;
        string done = removed == 1 ? "1 Baustelle zurückgenommen, Material zurück" : $"{removed} Baustellen zurückgenommen, Material zurück";
        return begun == 0 ? done : begun == 1 ? $"{done} · 1 ist schon angefangen und bleibt" : $"{done} · {begun} sind schon angefangen und bleiben";
    }

    /// <summary>The notice after a tear-down of many; null = nothing happened.</summary>
    public static string RemoveText(int sites, int started, int far)
    {
        string s = sites == 0 ? null : sites == 1 ? "1 Baustelle entfernt, Material zurück" : $"{sites} Baustellen entfernt, Material zurück";
        string b = started == 0 ? null : started == 1 ? "1 Gebäude wird abgerissen" : $"{started} Gebäude werden abgerissen";
        string f = far == 0 ? null : far == 1 ? "1 ist zu weit weg" : $"{far} sind zu weit weg";
        string text = null;
        foreach (var part in new[] { s, b, f })
            if (part != null) text = text == null ? part : $"{text} · {part}";
        return text;
    }
}
