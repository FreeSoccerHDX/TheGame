using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

/// <summary>
/// 0.42: the display driver of the Linux build. project.godot asks for Wayland (Godot falls back to X11 by itself when
/// there is no Wayland session); the player can switch to X11 in the options. That choice is a line in override.cfg next
/// to the program, which Godot reads before it opens the window, so it works however the game is started (menu entry,
/// start.sh, the binary itself). Godot-free (CoreTests); the game side is src/Core/DisplayDriver.cs.
/// </summary>
public static class DisplayDriverRules
{
    public const string FileName = "override.cfg", Section = "display", Key = "display_server/driver.linuxbsd";
    public const string Wayland = "wayland", X11 = "x11";

    /// <summary>Names of the choices; index 0 = automatic (Wayland, else X11), 1 = X11.</summary>
    public static readonly string[] ChoiceNames = { "Automatisch (Wayland)", "X11" };

    /// <summary>The driver set in an override.cfg text, or null.</summary>
    public static string Read(string text)
    {
        string section = "";
        foreach (var raw in Lines(text))
        {
            string line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']')) { section = line[1..^1].Trim(); continue; }
            if (section != Section || !line.StartsWith(Key, StringComparison.Ordinal)) continue;
            string rest = line[Key.Length..].TrimStart();
            if (!rest.StartsWith('=')) continue;
            return rest[1..].Trim().Trim('"').Trim().ToLowerInvariant();
        }
        return null;
    }

    /// <summary>
    /// The override.cfg text with <paramref name="driver"/> set (null = the line removed). Other settings in the file stay;
    /// returns "" when nothing else is left (then the file can go).
    /// </summary>
    public static string Write(string text, string driver)
    {
        var lines = Lines(text).ToList();
        var output = new List<string>();
        string section = "";
        int sectionAt = -1;
        foreach (var raw in lines)
        {
            string line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1].Trim();
                output.Add(raw);
                if (section == Section) sectionAt = output.Count;
                continue;
            }
            if (section == Section && line.StartsWith(Key, StringComparison.Ordinal) && line[Key.Length..].TrimStart().StartsWith('=')) continue;
            if (line.StartsWith("; Gnomeworks:", StringComparison.Ordinal)) continue;
            output.Add(raw);
        }
        if (!string.IsNullOrEmpty(driver))
        {
            string entry = $"{Key}=\"{driver}\"";
            if (sectionAt < 0)
            {
                if (output.Count > 0 && output[^1].Trim().Length > 0) output.Add("");
                output.Add($"[{Section}]");
                sectionAt = output.Count;
            }
            output.Insert(sectionAt, entry);
        }
        // Drop a [display] header with nothing below it, and trailing empty lines.
        for (int i = output.Count - 1; i >= 0; i--)
        {
            if (output[i].Trim() != $"[{Section}]") continue;
            bool empty = output.Skip(i + 1).TakeWhile(l => !l.TrimStart().StartsWith('[')).All(l => l.Trim().Length == 0);
            if (empty) output.RemoveAt(i);
        }
        while (output.Count > 0 && output[^1].Trim().Length == 0) output.RemoveAt(output.Count - 1);
        if (output.All(l => l.Trim().Length == 0 || l.TrimStart().StartsWith(';'))) return "";
        return "; Gnomeworks: Anzeige-Treiber aus den Optionen (Linux). Datei löschen = Automatisch (Wayland).\n" + string.Join("\n", output) + "\n";
    }

    static IEnumerable<string> Lines(string text) => (text ?? "").Replace("\r", "").Split('\n');
}
