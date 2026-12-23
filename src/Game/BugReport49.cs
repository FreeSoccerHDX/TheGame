using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Gnomeworks.Game;

/// <summary>
/// 0.49 "Fehler melden" (pause menu, crash dialog): the text the player pastes into an issue on GitHub. The game sends
/// nothing: the text goes to the clipboard, the browser opens an empty form (<see cref="IssueUrl"/> carries no content).
/// Issues are public, so <see cref="Scrub"/> removes what identifies a player: the user folder, network addresses and ids.
/// </summary>
public static class BugReport
{
    /// <summary>The German form, .github/ISSUE_TEMPLATE/fehler.yml.</summary>
    public const string IssueUrl = "https://github.com/FreeSoccerHDX/TheGame/issues/new?template=fehler.yml";
    public const string CopiedNote = "Kopiert – im Browser einfügen";

    /// <summary>Report about the running game. <paramref name="world"/> = seed, map and day of the world ("" in the menu).</summary>
    public static string Text(SessionInfo s, string world, IReadOnlyList<string> log, DateTime local, string home)
    {
        string Or(string v, string none = "unbekannt") => string.IsNullOrWhiteSpace(v) ? none : v;
        string Lines(IEnumerable<string> lines) => string.Concat(lines.Select(l => $"  {l.TrimEnd()}\n"));
        var b = new StringBuilder();
        b.Append("Gnomeworks – Angaben zum Fehlerbericht\n");
        b.Append($"Version: {Or(s.Version)}\n");
        b.Append($"Zeit: {local.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)}\n");
        b.Append($"Betriebssystem: {Or(s.Os)}{(string.IsNullOrEmpty(s.Display) ? "" : $" ({s.Display})")}\n");
        b.Append($"Grafik: {Or(s.Gpu)}\n");
        b.Append($"Fenster: {Or(s.Window)}, UI-Größe {s.UiScale.ToString("0.##", GermanFormat.Culture)}\n");
        b.Append($"Bereich: {Or(s.Scene)}{(string.IsNullOrEmpty(s.Net) ? "" : ", " + s.Net)}\n");
        if (!string.IsNullOrWhiteSpace(world)) b.Append($"Welt: {world}\n");
        if (s.X is { } x && s.Z is { } z) b.Append(FormattableString.Invariant($"Held: ({x:0.0}, {z:0.0}){(s.InCave ? " in einer Höhle" : "")}\n"));
        b.Append("\nLetzte Aktionen:\n").Append(s.Actions.Count == 0 ? "  keine\n" : Lines(s.Actions));
        if (!string.IsNullOrEmpty(s.Exception)) b.Append("\nLetzte Ausnahme:\n").Append(Lines(s.Exception.Replace("\r", "").Split('\n')));
        b.Append("\nLetzte Zeilen des Protokolls:\n").Append(log == null || log.Count == 0 ? "  nicht gefunden\n" : Lines(log));
        return Scrub(b.ToString(), home);
    }

    static readonly Regex Address = new(@"(?<![\d.])(?!127\.0\.0\.1\b)(?!0\.0\.0\.0\b)(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)(?![\d.])", RegexOptions.CultureInvariant);
    static readonly Regex AddressV6 = new(@"\[[0-9a-fA-F:]*:[0-9a-fA-F:.%]*\]", RegexOptions.CultureInvariant);
    static readonly Regex Id = new(@"\b[0-9a-fA-F]{32}\b", RegexOptions.CultureInvariant);
    static readonly Regex UserFolder = new(@"(?i)([A-Z]:[\\/]+Users[\\/]+|/home/)[^\\/\s""']+", RegexOptions.CultureInvariant);

    /// <summary>The text without user folder, network addresses and player ids.</summary>
    public static string Scrub(string text, string home)
    {
        string t = CrashRules.HideHome(text ?? "", home);
        t = UserFolder.Replace(t, "~");
        t = AddressV6.Replace(t, "[Adresse]");
        t = Address.Replace(t, "[Adresse]");
        return Id.Replace(t, "[Kennung]");
    }
}
