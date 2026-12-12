using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularSandbox.Game;

// 0.38 (user: the notice after the conversion of an old world was too long, could not be scrolled, its button was off
// screen): every one-time conversion of an older world (0.35 terrain, 0.37 building sizes, later ones) adds a section;
// the player sees ONE dialog (ConnectionOverlay.ShowNotice): a short summary first (one line per conversion and the
// backup), then the details per conversion as lists, in a scrolling area with the button always below it.
// Godot-free (also compiled into CoreTests).

/// <summary>One conversion: heading, one summary line, detail bullets (without "• ") and the backup written before it.</summary>
public sealed record UpgradeNoticeSection(string Title, string Summary, IReadOnlyList<string> Details, string BackupFile);

/// <summary>Texts of the combined notice after converting an older world.</summary>
public static class WorldUpgradeNotice
{
    public const string Title = "Welt an die neue Version angepasst";

    /// <summary>The short part above the details: what happened in one sentence, one line per conversion, the backups.</summary>
    public static string Summary(IReadOnlyList<UpgradeNoticeSection> sections)
    {
        if (sections == null || sections.Count == 0) return "";
        var lines = new List<string>
        {
            sections.Count == 1
                ? "Diese Welt stammt aus einer älteren Version und wurde beim Laden einmal angepasst:"
                : $"Diese Welt stammt aus einer älteren Version und wurde beim Laden in {sections.Count} Schritten angepasst:",
        };
        foreach (var s in sections) lines.Add($"• {s.Title}: {s.Summary}");
        var backups = sections.Select(s => s.BackupFile).Where(b => !string.IsNullOrEmpty(b)).Distinct().ToList();
        if (backups.Count == 0) lines.Add("Eine Sicherung des alten Stands konnte nicht angelegt werden.");
        else if (backups.Count == 1) lines.Add($"Der alte Stand ist gesichert: „{backups[0]}“ (Pausenmenü → Sicherungen).");
        else lines.Add($"Der alte Stand ist gesichert: {string.Join(", ", backups.Select(b => $"„{b}“"))} (Pausenmenü → Sicherungen).");
        if (sections.Any(s => string.IsNullOrEmpty(s.BackupFile)) && backups.Count > 0)
            lines.Add("Vor einem Schritt konnte keine Sicherung angelegt werden.");
        return string.Join("\n", lines);
    }

    /// <summary>The whole notice as plain text (log, tests; the dialog shows the same parts as separate blocks).</summary>
    public static string PlainText(IReadOnlyList<UpgradeNoticeSection> sections)
    {
        if (sections == null || sections.Count == 0) return "";
        var text = Summary(sections);
        foreach (var s in sections)
            text += $"\n\n{s.Title}\n" + string.Join("\n", s.Details.Select(d => "• " + d));
        return text;
    }

    /// <summary>The details of every section for the dialog (heading, bullet lines with "• ").</summary>
    public static IReadOnlyList<(string Heading, IReadOnlyList<string> Lines)> DetailBlocks(IReadOnlyList<UpgradeNoticeSection> sections) =>
        (sections ?? Array.Empty<UpgradeNoticeSection>()).Select(s => (s.Title, (IReadOnlyList<string>)s.Details.Select(d => "• " + d).ToList())).ToList();

    internal static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";
}
