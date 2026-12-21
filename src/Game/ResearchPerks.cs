using System.Collections.Generic;

namespace Gnomeworks.Game;

// 0.34 research perks: techs whose effect is a rule switch, not a numeric modifier (data/techs.json, no "effects").
// Godot-free (also compiled into CoreTests).
//
// - "Wetterkunde" (tech.weather_lore, Labor, age Handwerk): the clock shows tomorrow's forecast. Without it the clock and its
//   tooltip show only the current weather (with "… zieht auf" while it changes). Per team (clan).
// - "Gedankenlenkung" (tech.mind_control, Dorfzentrum, last age): placing, tearing down and upgrading buildings and
//   starting research work without the hero's reach, anywhere in the world. Per team (clan); the authority checks it
//   (GameAuthority.ResearchPerks.cs: PlaceBuilding, RemoveBuilding, PlaceWall skip their reach check).

/// <summary>Rule switches granted by research (0.34).</summary>
public static class ResearchPerks
{
    /// <summary>Tech "Wetterkunde": the forecast for tomorrow at the clock.</summary>
    public const string WeatherLore = "tech.weather_lore";
    /// <summary>Tech "Gedankenlenkung": no reach limit for building, tearing down, upgrading and research.</summary>
    public const string MindControl = "tech.mind_control";

    /// <summary>Tooltip hint of the clock while the forecast is unknown.</summary>
    public const string TextNoForecast = "Eine Vorhersage für morgen zeigt die Uhr erst nach der Forschung „Wetterkunde“ im Labor.";

    /// <summary>True when the team knows the forecast (researched "Wetterkunde").</summary>
    public static bool HasForecast(TechTeamData t) => t?.Has(WeatherLore) == true;

    /// <summary>True when the team builds, tears down, upgrades and researches without the hero's reach ("Gedankenlenkung").</summary>
    public static bool NoReachLimit(TechTeamData t) => t?.Has(MindControl) == true;

    /// <summary>German effect lines of the perk techs for the research cards (empty for other techs).</summary>
    public static IEnumerable<string> Lines(string techId)
    {
        switch (techId)
        {
            case WeatherLore:
                yield return "Die Uhr zeigt die Wettervorhersage für morgen";
                break;
            case MindControl:
                yield return "Bauen, Abreißen und Ausbauen ohne Reichweite – überall auf der Welt";
                yield return "Ferne Gebäude öffnen per Linksklick, auch in der freien Kamera: Forschung, Arbeit und Ausbau; Lager nur ansehen";
                break;
            case StockHistoryRules.Tech: // 0.36
                yield return "Dorfzentrum: „Lager-Verlauf“ zeigt jede Ware über 5, 10 oder 60 Minuten";
                break;
            case CollectiveRules.Tech: // 0.40
                yield return "Dorfzentrum: Reiter „Ausbauten“ – viele Gebäude auf einmal ausbauen";
                break;
            case WideCameraRules.Tech: // 0.47 "Vogelschau" (WideCamera47.cs)
                yield return WideCameraRules.TextPerk;
                break;
            default:
                if (TechDatabase.Get(techId) is { WorkerLevel: > 0 } w) // 0.36: the worker intelligence ladder
                    yield return $"Arbeiter-Intelligenz {IntelligenceRules.LevelText(w.WorkerLevel)} für alle Arbeiter des Dorfes";
                break;
        }
    }
}
