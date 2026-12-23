using System.Collections.Generic;

namespace Gnomeworks.Game;

/// <summary>
/// 0.49: keys that always do the same and cannot be bound (group "Feste Tasten" at the end of the key list). The digits
/// belong to troop groups, cave weapons and the build menu (DigitKeyRules), so no action may take one of them.
/// </summary>
public static class FixedKeys
{
    /// <summary>What to press and what it does, as the options list it.</summary>
    public static readonly IReadOnlyList<(string Keys, string Text)> List = new[]
    {
        ("Esc", "Fenster schließen, abbrechen, Pausenmenü"),
        ("Mausrad", "Zoomen; in Höhlen: Waffe wechseln"),
        ("Mittlere Maustaste ziehen", "Kamera drehen und neigen"),
        ("1–9", "Truppengruppe wählen; in Höhlen: Waffe und Werkzeug; im Baumenü: Reiter und Gebäude"),
        ("0", "Im Baumenü: zurück zu den Reitern"),
        ("Strg + 1–9", "Auswahl als Truppengruppe speichern"),
        ("Strg + Z", "Im Baumenü: letzte Baustelle rückgängig"),
        ("Umschalt + Linksklick", "Einheit zur Auswahl hinzufügen oder herausnehmen"),
        ("Doppelklick", "Alle gleichen Einheiten im Bild auswählen"),
        ("Strg + Rahmen ziehen", "Soldaten und Arbeiter zusammen auswählen"),
        ("Umschalt + Rechtsklick", "Befehl anhängen: erst nach dem laufenden Auftrag"),
        ("Alt + Rechtsklick", "Befehl nur an den Helden, auch wenn Einheiten ausgewählt sind"),
        ("Alt halten", "In Höhlen: Mauszeiger frei"),
        ("Alt + Eingabe", "Vollbild an / aus"),
    };

    /// <summary>The binding code ("key:1") is a fixed key; null = it is free to bind, else what it does.</summary>
    public static string UseOf(string code) =>
        code is { Length: 5 } && code.StartsWith("key:", System.StringComparison.Ordinal) && code[4] is >= '0' and <= '9'
            ? code[4] == '0' ? "zurück zu den Reitern im Baumenü" : "Truppengruppen, Waffen in Höhlen und Reiter im Baumenü"
            : null;
}
