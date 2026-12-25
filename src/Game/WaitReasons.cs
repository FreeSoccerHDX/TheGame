using System;

namespace Gnomeworks.Game;

// 0.36 worker status (agent F; playtest "Mehr Status bei Arbeitern, z. B. 'Wartet auf Setzlinge' beim Förster").
// Godot-free. Unit.WaitReason carries one of these texts (or another German text set by other features) while the
// worker waits; the authority sets it every step the state lasts (GameAuthority.SetWaitReason) and clears it when no
// step set it for a moment. The unit panel shows "<job> – <reason>" with a longer explanation as tooltip.

/// <summary>German texts and explanations of the reasons a worker waits (Unit.WaitReason).</summary>
public static class WaitReasons
{
    public const string Saplings = "Wartet auf Setzlinge";
    public const string NoSpot = "Kein freier Platz im Bereich";
    public const string DesertGround = "In der Wüste wachsen keine Bäume";
    public const string StoreFull = "Lager voll";
    public const string NoTree = "Kein Baum im Bereich";
    public const string NoWayToTree = "Kein Weg zu den Bäumen im Bereich";
    public const string NoRock = "Kein Stein im Bereich";
    public const string NoTreeHut = "Kein Baum im Bereich der Holzfällerhütten";
    public const string Material = "Wartet auf Material";
    /// <summary>0.39: a builder at an upgrade whose last materials are being carried by others.</summary>
    public const string OnTheWay = "Material ist unterwegs";
    /// <summary>0.39: the toolmaker has nothing to make (a worker sent there by the player; others take other work).</summary>
    public const string EnoughTools = "Genug Werkzeug im Lager";
    public const string Sleeping = "Schläft";
    public const string GoingToSleep = "Geht schlafen";
    public const string Fleeing = "Flieht vor Gefahr";
    public const string Sheltering = "Wartet, bis die Gefahr vorbei ist";
    public const string NoWork = "Keine Arbeit";
    public const string AllOff = "Keine Arbeit (alle Aufgaben aus)";
    public const string WaitsOrder = "Wartet auf Befehl";
    /// <summary>No way on foot: water without a ford, a cliff without a ramp (GameAuthority.Routes.cs).</summary>
    public const string NoWay = "Kommt dort nicht hin – Wasser oder Felsen im Weg";
    public const string NoDropOff = "Kein Lager erreichbar";
    public const string Starving = "Hungert – nirgends im Dorf liegt Essen";
    public const string Storm = "Unwetter – wartet ab";
    /// <summary>The building's own storage has no room for more products.</summary>
    public const string OutputFull = TransportRules.TextOutputFull;
    public const string Winter = "Winter – das Getreide wächst nicht";
    public const string Growing = "Das Getreide wächst noch";
    public const string NothingNow = "Gerade nichts zu tun";
    /// <summary>Idle just after an order or a job, before he looks for new work.</summary>
    public const string Looking = "Sucht gleich Arbeit";
    public const string NothingThere = "Nichts zu holen im Bereich";
    // 0.49: open work this worker cannot take (GameAuthority.IdleWhy49.cs).
    public const string NoWayToSite = "Kein Weg zur Baustelle";
    public const string NoWayToWork = "Kein Weg zur nächsten Arbeit";
    public const string DangerThere = "Gefahr am Arbeitsort";
    public const string EnoughCarriers = "Nur Waren zu tragen – es gibt genug Träger";
    /// <summary>The player stopped him ("Stopp").</summary>
    public const string Stopped = "Angehalten – wartet auf Befehl";

    /// <summary>Open work lies too far away for a worker who looks for it himself; the distance in tens of metres.</summary>
    public static string TooFar(bool site, double metres) => site ? $"Baustelle zu weit weg ({Tens(metres)} m)" : $"Nächste Arbeit zu weit weg ({Tens(metres)} m)";

    /// <summary>The way around water or cliffs is too long.</summary>
    public static string LongWay(bool site, double metres) => site ? $"Weg zur Baustelle zu lang ({Tens(metres)} m)" : $"Weg zur nächsten Arbeit zu lang ({Tens(metres)} m)";

    /// <summary>0.51: the storehouse as the build menu calls it.</summary>
    static string StoreName => BuildingDatabase.Get(VillageRules.Storehouse)?.Name ?? "Lager";

    static string Tens(double metres) => ((long)Math.Round(metres / 10) * 10).ToString(GermanFormat.Culture);

    /// <summary>Longer explanation of a reason for the tooltip (null = none known).</summary>
    public static string Hint(string reason) => reason switch
    {
        Saplings => "Der Förster hat keine Setzlinge.\nTräger bringen sie aus dem Lager, sobald dort welche liegen.\nGefällte Bäume lassen Setzlinge fallen; du kannst auch selbst welche hineinlegen.",
        DesertGround => "Der Arbeitsbereich liegt in der Wüste.\nVerschiebe ihn oder baue den Förster in einer anderen Region.",
        NoSpot => "Im Arbeitsbereich ist kein freier Boden für einen Setzling.\nVerschiebe den Arbeitsbereich oder fälle Bäume darin.",
        StoreFull => $"Das Lager hat keinen Platz für das, was er bringen würde.\nBaue noch ein Gebäude „{StoreName}“ oder verbrauche Vorräte.",
        FishingRules.TextNoBoat => "Das Boot der Fischerhütte wird noch gebaut oder ist unterwegs.\nSobald es am Steg liegt, fährt er hinaus.", // 0.40
        NoWayToTree => "Wasser, Mauern oder steile Hänge trennen ihn von den Bäumen.\nVerschiebe den Arbeitsbereich oder baue einen Weg.",
        Winter => "Im Winter wächst auf dem Feld nichts.\nIm Frühling geht es weiter.",
        Growing => "Bis zur Ernte ist hier nichts zu tun.",
        Looking => "Er sieht sich nach einer neuen Aufgabe um.\nDu kannst ihm auch einen Befehl geben (Rechtsklick).",
        OrderReasons.NoWay => "Wasser, Mauern oder steile Hänge versperren den Weg.\nBaue einen Weg, eine Treppe oder ein Tor.",
        OrderReasons.NotYours => "Arbeiter arbeiten nur in Gebäuden ihres eigenen Clans.",
        OrderReasons.Broken => "Repariere es zuerst; unter 20 % Zustand arbeitet dort niemand.",
        OrderReasons.NoPlaces => "Dieses Gebäude beschäftigt niemanden.\nArbeitsplätze haben zum Beispiel Felder, Hütten, Werkstätten und Minen.",
        NoTree => "In seinem Arbeitsbereich steht kein Baum mehr, den er fällen darf.",
        NoRock => "In seinem Arbeitsbereich liegt kein Stein mehr.",
        NoTreeHut => "Es gibt Holzfällerhütten: Holzfäller fällen nur in deren Bereichen.\nIn keinem Bereich steht noch ein Baum – verschiebe einen Bereich oder baue eine weitere Hütte.",
        Material => "Der Arbeitsplatz hat keine Rohstoffe.\nTräger bringen sie, sobald das Lager welche hat.",
        OnTheWay => "Andere Arbeiter bringen gerade das letzte Material.\nSobald es da ist, baut er weiter.",
        EnoughTools => "Jeder Arbeiter hat sein Werkzeug und im Lager liegt Vorrat.\nSobald eins gebraucht wird, macht er weiter.",
        Sleeping => "Er schläft in seinem Haus und kommt zur Arbeit, wenn es weitergeht.",
        GoingToSleep => "Er hatte lange nichts zu tun oder hat Feierabend und geht in ein Haus schlafen.",
        NightRestRules.TextResting => NightRestRules.HintResting, // 0.44
        Fleeing => "Er wurde angegriffen und läuft zum nächsten sicheren Gebäude.",
        Sheltering => "Er bleibt in Sicherheit, bis dort 30 Sekunden lang keine Gefahr mehr war.",
        NoWork => "Das Dorf hat gerade keine Aufgabe für ihn.\nNeue Baustellen, Arbeitsplätze oder freie Lagerplätze geben ihm Arbeit.",
        AllOff => "Alle Arbeiten stehen auf „Aus“ (Dorfzentrum, Reiter „Arbeit“).",
        WaitsOrder => "Auf dieser Arbeiter-Stufe sucht er sich keine Arbeit selbst.\nGib ihm einen Befehl (Rechtsklick) oder erforsche „Arbeiter: Dorf koordiniert“ im Dorfzentrum.",
        OccupantRules.TextHeld => "Du hast ihn mit „Rausholen“ aus einem Gebäude geholt.\nGib ihm einen Befehl (Rechtsklick); nach einer Minute sucht er wieder selbst Arbeit.", // 0.40
        NoWay => "Zu Fuß führt kein Weg dorthin.\nBaue einen Steg übers Wasser oder eine Rampe an der Felswand.",
        NoDropOff => $"Kein Lager ist zu Fuß erreichbar.\nBaue das Gebäude „{StoreName}“ in der Nähe.",
        Starving => "Im Lager und in den Gebäuden liegt nichts zu essen.\nEr hilft nur noch bei Arbeit, die Nahrung bringt: Felder, Sammler, Jäger, Fischer und ihre Waren.\nBaue so ein Gebäude oder lege selbst Essen ins Lager.",
        Storm => "Bei Unwetter arbeitet niemand auf dem Feld.",
        NoWayToSite or NoWayToWork => "Wasser, Mauern oder steile Hänge versperren ihm den Weg.\nBaue einen Steg, eine Rampe oder ein Tor; nach einer Weile versucht er es wieder.",
        DangerThere => "Dort wurde vor Kurzem gekämpft.\nSobald 30 Sekunden lang keine Gefahr mehr war, geht er hin.",
        EnoughCarriers => "Im Dorf gibt es gerade nur Waren zu tragen, und dafür sind genug Träger da.\nMach ihn selbst zum Träger oder erhöhe die Zahl der Träger im Dorfzentrum (Reiter „Arbeit“).",
        Stopped => "Du hast ihn angehalten.\nGib ihm einen Befehl (Rechtsklick); nach einer Minute sucht er wieder selbst Arbeit.",
        NothingThere => "Im Arbeitsbereich ist gerade nichts zu holen.\nEs wächst nach; du kannst den Bereich verschieben.",
        DrillRules.TextEmpty => "Unter diesem Gebäude ist kein Erz mehr.\nDie Forschung „Vorkommen auffrischen“ lässt es nachwachsen.", // 0.46
        SmeltRules.TextNoOre => "Im Lager liegt kein Eisenerz.\nEine Mine an einer Erzader liefert es.", // 0.39 Schmelze, Köhlerei
        SmeltRules.TextNoWood => "Im Lager liegt kein Holz.",
        SmeltRules.TextNoStone => "Im Lager liegt kein Stein.\nSteinbrecher und Minen liefern ihn.", // 0.45 Ziegelei, Weberei
        SmeltRules.TextNoWool => "Im Lager liegt keine Wolle.\nSchafe auf der Weide liefern sie.",
        SmeltRules.TextReserve => "Der Rest im Lager bleibt als Bauholz liegen.\nDen Mindestbestand stellst du im Fenster des Gebäudes ein.",
        SmeltRules.TextNoBars => "Im Lager liegen keine Eisenbarren.\nDie Schmelze macht sie aus Eisenerz.", // 0.46 Mechanikwerkstatt, Hochofen, Fabrik
        SmeltRules.TextNoPlanks => "Im Lager liegen keine Bretter.\nDas Sägewerk schneidet sie aus Holz.",
        SmeltRules.TextNoCoal => "Im Lager liegt keine Kohle.\nEine Mine an einem Kohlevorkommen liefert sie.",
        SmeltRules.TextNoBricks => "Im Lager liegen keine Steinziegel.\nDie Ziegelei brennt sie aus Stein.",
        SmeltRules.TextNoFuelAllowed => "Alle Brennstoffe des Gebäudes stehen auf „Aus“.\nErlaube in seinem Fenster mindestens einen.",
        SmeltRules.TextNoRoom => "Das Lager des Gebäudes ist mit Rohstoffen voll.\nNimm im Fenster etwas heraus.",
        SmeltRules.TextNoFuel => "Von den erlaubten Brennstoffen liegt nichts im Lager.\nErlaube im Fenster des Gebäudes weitere oder liefere Nachschub.",
        TransportRules.TextOutputFull => "Der Ausgang des Gebäudes ist voll, die Arbeit steht still.\nÖffne das Gebäude und drücke „Träger schicken“. Ab Arbeiter-Stufe 2 holen Träger die Ware von selbst.",
        TransportRules.TextInputEmpty => "Das Lager hat das Material, aber niemand bringt es.\nÖffne das Gebäude und drücke „Träger schicken“. Ab Arbeiter-Stufe 2 bringen es Träger von selbst.",
        TransportRules.TextPorterFree => "Kein Ausgang ist voll und kein Material verbraucht.\nSobald es etwas zu tragen gibt, läuft er los.",
        IntelligenceRules.TextPaused => "Eine Arbeiterregel hält dieses Gebäude an (Dorfzentrum, Reiter „Arbeit“, „Arbeiterregeln“).",
        _ when IsTooFar(reason) => "Von selbst geht niemand so weit zu einer Arbeit.\nSchicke ihn mit einem Rechtsklick hin oder lass ihn in der Nähe warten.",
        _ => OrderReasons.IsTaken(reason) ? "Einen automatischen Arbeiter löst dein Befehl ab, einen von dir eingesetzten nicht.\nGib dem anderen einen neuen Befehl oder baue das Gebäude aus."
            : reason?.StartsWith(StoreFull, StringComparison.Ordinal) == true ? Hint(StoreFull)
            : reason?.StartsWith("Aufgabe „", StringComparison.Ordinal) == true ? "Es gäbe solche Arbeit, aber sie ist abgeschaltet (Dorfzentrum, Reiter „Arbeit“)."
            : null,
    };

    static bool IsTooFar(string reason) => reason != null && reason.EndsWith(" m)", StringComparison.Ordinal)
        && (reason.Contains(" zu weit weg (", StringComparison.Ordinal) || reason.Contains(" zu lang (", StringComparison.Ordinal));

    /// <summary>Tooltip of a unit's status: the reason and its explanation on separate lines ("" = no reason).</summary>
    public static string Tooltip(Unit u)
    {
        if (string.IsNullOrEmpty(u?.WaitReason)) return "";
        string hint = Hint(u.WaitReason);
        return hint == null ? u.WaitReason : $"{u.WaitReason}\n{hint}";
    }
}
