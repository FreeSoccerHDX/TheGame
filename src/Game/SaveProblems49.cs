using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Gnomeworks.Game;

/// <summary>
/// 0.49: what went wrong with a save, in the player's words: German reasons for the usual disk problems and German names
/// for the parts of a world. Godot-free (compiled into tools/CoreTests).
/// </summary>
public static class SaveProblems
{
    // Win32 codes in the low word of HResult; the same constants of Linux (errno) come without the 0x8007 prefix.
    const int DiskFull = unchecked((int)0x80070070), HandleDiskFull = unchecked((int)0x80070027);
    const int SharingViolation = unchecked((int)0x80070020), LockViolation = unchecked((int)0x80070021);
    const int WriteProtected = unchecked((int)0x80070013), NotReady = unchecked((int)0x80070015);
    const int LinuxNoSpace = 28, LinuxReadOnly = 30, LinuxQuota = 122;

    /// <summary>A whole German sentence for the player; unknown problems keep the system's text.</summary>
    public static string Text(Exception e) => e switch
    {
        null => "Unbekannter Fehler.",
        IOException { HResult: DiskFull or HandleDiskFull or LinuxNoSpace or LinuxQuota } => "Der Datenträger ist voll.",
        IOException { HResult: SharingViolation or LockViolation } => "Eine Datei wird gerade von einem anderen Programm benutzt.",
        IOException { HResult: WriteProtected or LinuxReadOnly } => "Der Datenträger ist schreibgeschützt.",
        IOException { HResult: NotReady } or DriveNotFoundException or DirectoryNotFoundException => "Der Speicherordner ist nicht erreichbar.",
        UnauthorizedAccessException => "Das Spiel darf dort nicht schreiben (Zugriff verweigert).",
        FileNotFoundException => "Eine Datei fehlt.",
        InvalidDataException or JsonException => "Die geschriebene Datei ließ sich nicht wieder lesen.",
        _ => string.IsNullOrWhiteSpace(e.Message) ? "Unbekannter Fehler." : e.Message.Trim(),
    };

    static readonly Dictionary<string, string> Parts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chunks"] = "Bäume und Felsen", ["item_piles.json"] = "Beutel am Boden", ["buildings.json"] = "Gebäude", ["units.json"] = "Arbeiter und Einheiten",
        ["entities.json"] = "Objekte", ["ruins.json"] = "Ruinen", ["stats.json"] = "Statistik", ["village.json"] = "Dorf", ["tech.json"] = "Forschung",
        ["terrain.json"] = "Geländeänderungen", ["caves.json"] = "Höhlen", ["factions.json"] = "Lager und Siedlungen", ["heroes.json"] = "Helden",
        ["worldevents.json"] = "Ereignisse", ["teams.json"] = "Clans", ["waypoints.json"] = "Wegpunkte", ["clearmarks.json"] = "Rodungsmarken",
        ["oredug.json"] = "abgebaute Erze", ["oremap.json"] = "Erzkarte", ["boats.json"] = "Boote", ["players"] = "Mitspieler",
    };

    /// <summary>German name of a part of the save (<see cref="SaveBatch.Capture"/>); unknown parts keep their file name.</summary>
    public static string PartName(string part) => Parts.TryGetValue(part ?? "", out var name) ? name : part ?? "";

    /// <summary>"Nicht gespeichert wurden: Gebäude, Haufen." for the parts a save left out.</summary>
    public static string MissingText(IReadOnlyCollection<string> parts) =>
        parts.Count == 0 ? "" : $"Nicht gespeichert wurde: {string.Join(", ", parts.Select(PartName))}.";
}
