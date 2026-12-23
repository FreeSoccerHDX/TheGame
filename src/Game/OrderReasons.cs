using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

/// <summary>
/// Why an ordered worker does not (or not properly) do what the player clicked: German texts for the note at the clicked
/// spot (OrderNoteEvent) and for the worker himself (Unit.WaitReason). Explanations: WaitReasons.Hint.
/// </summary>
public static class OrderReasons
{
    /// <summary>Play seconds a refused order stays named as the reason of the idle worker.</summary>
    public const double KeepSeconds = 60;
    /// <summary>The first wait reason within this many play seconds after an order is also shown at the clicked spot.</summary>
    public const double AnnounceSeconds = 45;
    /// <summary>The same text at the same spot is not shown again within this many play seconds.</summary>
    public const double RepeatSeconds = 8;

    public const string NoWay = "Kein Weg dorthin";
    public const string NotYours = "Gehört einem anderen Clan";
    public const string Unfinished = "Gebäude ist noch nicht fertig";
    public const string PierFirst = "Erst muss das Stück davor stehen";
    public const string Broken = "Gebäude ist zu stark beschädigt";
    public const string NoPlaces = "Hier gibt es keine Arbeitsplätze";
    public const string TreeGone = "Der Baum steht nicht mehr";
    public const string RockGone = "Der Stein ist nicht mehr da";
    public const string SaplingGrows = "Hier wächst erst ein Setzling";
    public const string PileGone = "Hier liegt nichts mehr";
    public const string NoTreeNear = "Kein weiterer Baum in der Nähe";
    public const string NoRockNear = "Kein weiterer Stein in der Nähe";
    public const string OnlyWorkers = "Hier können nur Arbeiter arbeiten";
    public const string Displaced = "Platz an einen anderen Arbeiter abgegeben";

    /// <summary>The name a worker is called by in texts and windows (0.49: his own name, before: "Arbeiter #12").</summary>
    public static string NameOf(Unit u) => GnomeNames.Full(u);

    /// <summary>Every place is taken by workers the player placed himself.</summary>
    public static string Taken(IReadOnlyList<Unit> by)
    {
        if (by == null || by.Count == 0) return "Kein freier Arbeitsplatz";
        if (by.Count == 1) return $"Platz belegt durch {NameOf(by[0])} (von dir eingesetzt)";
        string list = string.Join(", ", by.Take(3).Select(NameOf)) + (by.Count > 3 ? " …" : "");
        return $"Alle {by.Count} Plätze belegt durch {list} (von dir eingesetzt)";
    }

    public static bool IsTaken(string reason) => reason != null && (reason.StartsWith("Platz belegt", System.StringComparison.Ordinal) || reason.StartsWith("Alle ", System.StringComparison.Ordinal) && reason.Contains("Plätze belegt"));

    /// <summary>The worker has no tool of the class and the store has none: he works on, slowly.</summary>
    public static string ToolMissing(string toolClass) => $"{UnitRules.GameToolName(toolClass)} fehlt – arbeitet langsam von Hand";

    /// <summary>Inputs that are used up ("Es fehlt: Getreide").</summary>
    public static string InputMissing(IEnumerable<string> items) => "Es fehlt: " + string.Join(" oder ", items.Select(ItemDatabase.NameOf));

    /// <summary>The store takes no more of an item.</summary>
    public static string StoreFullOf(string item) => item == null ? WaitReasons.StoreFull : $"{WaitReasons.StoreFull}: {ItemDatabase.NameOf(item)}";

    /// <summary>The team switched a kind of work off although there is some to do.</summary>
    public static string CategoryOff(JobCategory c) => $"Aufgabe „{JobRules.NameOf(c)}“ steht auf „Aus“";
}
