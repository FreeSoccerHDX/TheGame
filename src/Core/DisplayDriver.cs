using System;
using System.IO;
using System.Text;
using Godot;
using Gnomeworks.Game;

namespace Gnomeworks.Core;

/// <summary>
/// 0.42: "Anzeige-Treiber" of the Linux build (rules: src/Game/DisplayDriverRules.cs): writes or clears the driver line in
/// override.cfg next to the program. Takes effect at the next start. Only the exported Linux game offers it (an editor
/// run would write next to Godot itself); --display-driver-dir=DIR uses that folder instead (tests on Windows).
/// </summary>
public static class DisplayDriver
{
    static string _testFolder;

    /// <summary>Tests: the folder of the override.cfg (null = next to the program); the choice is then offered on any system.</summary>
    public static string TestFolder
    {
        get => _testFolder;
        set => _testFolder = string.IsNullOrEmpty(value) ? null : Path.GetFullPath(value);
    }

    /// <summary>--display-driver-dir=DIR sets <see cref="TestFolder"/>.</summary>
    public static void Configure(CmdArgs args)
    {
        TestFolder = args.Get("display-driver-dir");
        if (CanChoose) GD.Print($"[display] {Current}{(UsesX11 ? " (X11 chosen in the options)" : "")}");
    }

    /// <summary>The player can choose (exported Linux game, or a test folder).</summary>
    public static bool CanChoose => _testFolder != null || OS.GetName() == "Linux" && OS.HasFeature("template");

    public static string FilePath => Path.Combine(_testFolder ?? Path.GetDirectoryName(OS.GetExecutablePath()) ?? "", DisplayDriverRules.FileName);

    /// <summary>The next start uses X11 (override.cfg says so).</summary>
    public static bool UsesX11 => CanChoose && DisplayDriverRules.Read(ReadText()) == DisplayDriverRules.X11;

    /// <summary>The driver of this run ("Wayland", "X11", "Windows", "headless").</summary>
    public static string Current => DisplayServer.GetName();

    static string ReadText()
    {
        try
        {
            return File.Exists(FilePath) ? File.ReadAllText(FilePath) : "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    /// <summary>Sets the driver of the next start. Returns null, or a German error text (folder not writable).</summary>
    public static string Choose(bool x11)
    {
        if (!CanChoose) return "Nur unter Linux.";
        try
        {
            string text = DisplayDriverRules.Write(ReadText(), x11 ? DisplayDriverRules.X11 : null);
            if (text.Length == 0)
            {
                if (File.Exists(FilePath)) File.Delete(FilePath);
            }
            else File.WriteAllText(FilePath, text, new UTF8Encoding(false));
            GD.Print($"[display] next start: {(x11 ? "X11" : "automatic (Wayland)")} ({FilePath})");
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"[display] cannot write {FilePath}: {e.Message}");
            return $"Kann {DisplayDriverRules.FileName} im Spielordner nicht schreiben. Stattdessen mit „--display-driver x11“ starten.";
        }
    }
}
