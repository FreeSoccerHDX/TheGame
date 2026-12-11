using System;

namespace ModularSandbox.Game;

// 0.36 worker status (agent F; playtest "Mehr Status bei Arbeitern, z. B. 'Wartet auf Setzlinge' beim Förster").
// Godot-free. Unit.WaitReason carries one of these texts (or another German text set by other features) while the
// worker waits; the authority sets it every step the state lasts (GameAuthority.SetWaitReason) and clears it when no
// step set it for a moment. The unit panel shows "<job> – <reason>" with a longer explanation as tooltip.

/// <summary>German texts and explanations of the reasons a worker waits (Unit.WaitReason).</summary>
public static class WaitReasons
{
    public const string Saplings = "Wartet auf Setzlinge";
    public const string EnoughSaplings = "Genug Setzlinge gepflanzt";
    public const string NoSpot = "Kein freier Platz im Bereich";
    public const string StoreFull = "Lager voll";
    public const string NoTree = "Kein Baum im Bereich";
    public const string NoRock = "Kein Stein im Bereich";
    public const string NoTreeHut = "Kein Baum im Bereich der Holzfällerhütten";
    public const string Material = "Wartet auf Material";
    public const string Sleeping = "Schläft";
    public const string GoingToSleep = "Geht schlafen";
    public const string Fleeing = "Flieht vor Gefahr";
    public const string Sheltering = "Wartet, bis die Gefahr vorbei ist";
    public const string NoWork = "Keine Arbeit";
    public const string AllOff = "Keine Arbeit (alle Aufgaben aus)";
    public const string WaitsOrder = "Wartet auf Befehl";
    public const string NoDropOff = "Kein Lager erreichbar";
    public const string Starving = "Hungert – kein Essen im Lager";
    public const string Storm = "Unwetter – wartet ab";
    public const string NothingThere = "Nichts zu holen im Bereich";

    /// <summary>Longer explanation of a reason for the tooltip (null = none known).</summary>
    public static string Hint(string reason) => reason switch
    {
        Saplings => "Der Förster hat keine Setzlinge.\nTräger bringen sie aus dem Lager, sobald dort welche liegen.\nGefällte Bäume lassen Setzlinge fallen; du kannst auch selbst welche hineinlegen.",
        EnoughSaplings => "Im Bereich wachsen schon genug Setzlinge.\nSobald welche zu Bäumen werden, pflanzt er weiter.",
        NoSpot => "Im Arbeitsbereich ist kein freier Boden für einen Setzling.\nVerschiebe den Arbeitsbereich oder fälle Bäume darin.",
        StoreFull => "Das Lager hat keinen Platz für das, was er bringen würde.\nBaue ein Lagerhaus oder verbrauche Vorräte.",
        NoTree => "In seinem Arbeitsbereich steht kein Baum mehr, den er fällen darf.",
        NoRock => "In seinem Arbeitsbereich liegt kein Stein mehr.",
        NoTreeHut => "Es gibt Holzfällerhütten: Holzfäller fällen nur in deren Bereichen.\nIn keinem Bereich steht noch ein Baum – verschiebe einen Bereich oder baue eine weitere Hütte.",
        Material => "Der Arbeitsplatz hat keine Rohstoffe.\nTräger bringen sie, sobald das Lager welche hat.",
        Sleeping => "Er schläft in seinem Haus und kommt zur Arbeit, wenn es weitergeht.",
        GoingToSleep => "Er hatte lange nichts zu tun und geht in ein Haus schlafen.",
        Fleeing => "Er wurde angegriffen und läuft zum nächsten sicheren Gebäude.",
        Sheltering => "Er bleibt in Sicherheit, bis dort 30 Sekunden lang keine Gefahr mehr war.",
        NoWork => "Das Dorf hat gerade keine Aufgabe für ihn.\nNeue Baustellen, Arbeitsplätze oder freie Lagerplätze geben ihm Arbeit.",
        AllOff => "Alle Aufgaben stehen im Aufgaben-Menü auf „Aus“.",
        WaitsOrder => "Auf dieser Intelligenz-Stufe sucht er sich keine Arbeit selbst.\nGib ihm einen Befehl (Rechtsklick).",
        NoDropOff => "Kein Lager ist zu Fuß erreichbar.\nBaue ein Lagerhaus in der Nähe.",
        Starving => "Er hat Hunger und im Lager ist nichts zu essen.\nSorge für Nahrung (Sammler, Jäger, Felder).",
        Storm => "Bei Unwetter arbeitet niemand auf dem Feld.",
        NothingThere => "Im Arbeitsbereich ist gerade nichts zu holen.\nEs wächst nach; du kannst den Bereich verschieben.",
        _ => null,
    };

    /// <summary>Tooltip of a unit's status: the reason and its explanation on separate lines ("" = no reason).</summary>
    public static string Tooltip(Unit u)
    {
        if (string.IsNullOrEmpty(u?.WaitReason)) return "";
        string hint = Hint(u.WaitReason);
        return hint == null ? u.WaitReason : $"{u.WaitReason}\n{hint}";
    }
}
