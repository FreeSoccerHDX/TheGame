using System.Collections.Generic;

namespace Gnomeworks.Game;

/// <summary>
/// 0.49 "Neue Welt": one choice instead of many fields. A difficulty only sets fields of the form (enemies, AI villages,
/// worker level at the start, hunger); the world saves those as before. Values changed under "Erweitert" that fit none of
/// them show as <see cref="Own"/>.
/// </summary>
public sealed record WorldDifficulty(string Key, string Label, string Text, EnemyMode Enemies, int AiVillages, int WorkerStart, bool Needs)
{
    public const string OwnLabel = "Eigene Einstellungen", OwnText = "Unter „Erweitert“ hast du Werte geändert.";
    /// <summary>Index of the difficulty a new form starts with, and the one for values that fit none (one past the list).</summary>
    public const int Default = 1, Own = 3;

    public static readonly IReadOnlyList<WorldDifficulty> All = new[]
    {
        new WorldDifficulty("relaxed", "Entspannt", "Keine Überfälle, nur scheue Wölfe. KI-Dörfer wachsen langsam. Arbeiter wiederholen Befehle von Anfang an.",
            EnemyMode.Peaceful, AiVillageRules.Easy, IntelligenceRules.RepeatLevel, false),
        new WorldDifficulty("normal", "Normal", "Wolfsrudel und Banditen, Überfälle wachsen mit deinem Dorf. Für das erste Spiel empfohlen.",
            EnemyMode.Normal, AiVillageRules.DefaultDifficulty, IntelligenceRules.StartLevel, false),
        new WorldDifficulty("hard", "Schwer", "Mehr und stärkere Gegner, schnelle KI-Dörfer. Dein Held muss essen und trinken.",
            EnemyMode.Strong, AiVillageRules.Hard, IntelligenceRules.StartLevel, true),
    };

    /// <summary>The difficulty these values belong to, or <see cref="Own"/>.</summary>
    public static int Of(EnemyMode enemies, int aiVillages, int workerStart, bool needs)
    {
        for (int i = 0; i < All.Count; i++)
            if (All[i] is { } d && d.Enemies == enemies && d.AiVillages == aiVillages && d.WorkerStart == workerStart && d.Needs == needs) return i;
        return Own;
    }

    public static string LabelOf(int index) => index >= 0 && index < All.Count ? All[index].Label : OwnLabel;
    public static string TextOf(int index) => index >= 0 && index < All.Count ? All[index].Text : OwnText;
}
