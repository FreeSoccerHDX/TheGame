using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using ModularSandbox.Core;

namespace ModularSandbox.CoreTests;

/// <summary>0.13 world list in the main menu: name cleaning, duplicate check, rename in metadata.json, delete guard.</summary>
public static class WorldNamesTests
{
    public static void Register(Action<string, Action> add)
    {
        add("menus: world names are cleaned (trim, whitespace, control chars, 40 chars)", Clean);
        add("menus: a name used by another world is refused, the own name is fine", Taken);
        add("menus: rename changes only the name in metadata.json (other fields kept, round trip)", RenameRoundTrip);
        add("menus: delete guard only accepts folders strictly inside the save root", Inside);
    }

    static void Clean()
    {
        Assert.Equal("Meine Welt", WorldNames.Clean("  Meine \t  Welt \n"), "trim and collapse");
        Assert.Equal("AB", WorldNames.Clean("A\u0001B"), "control char dropped");
        Assert.Equal("", WorldNames.Clean("   "), "blank");
        Assert.Equal("", WorldNames.Clean(null), "null");
        Assert.Equal(WorldNames.MaxLength, WorldNames.Clean(new string('x', 80)).Length, "cut to max length");
    }

    static void Taken()
    {
        var worlds = new List<(string, string)> { ("C:/s/World_001", "Alpha"), ("C:/s/World_002", "Beta") };
        Assert.True(WorldNames.IsTaken(worlds, " alpha ", "C:/s/World_002"), "other world's name (case-insensitive)");
        Assert.False(WorldNames.IsTaken(worlds, "Alpha", "C:/s/World_001"), "own name");
        Assert.Equal("", WorldNames.Problem(worlds, "Gamma", "C:/s/World_001"), "new name fine");
        Assert.True(WorldNames.Problem(worlds, "  ", "C:/s/World_001").Length > 0, "empty refused");
        Assert.True(WorldNames.Problem(worlds, "BETA", "C:/s/World_001").Length > 0, "duplicate refused");
    }

    static void RenameRoundTrip()
    {
        string folder = Path.Combine(Program.TempRoot, "rename", "World_001");
        Directory.CreateDirectory(folder);
        var opts = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var meta = new Dictionary<string, object>
        {
            ["name"] = "Alt", ["createdUtc"] = "2026-01-02T03:04:05Z", ["playTimeSeconds"] = 123.5, ["gameVersion"] = "0.12.0",
            ["worldHours"] = 30.25, ["futureField"] = "kept",
        };
        File.WriteAllText(Path.Combine(folder, "metadata.json"), JsonSerializer.Serialize(meta, opts));
        string clean = WorldNames.RenameMetadata(folder, "  Neue   Welt äöü ");
        Assert.Equal("Neue Welt äöü", clean, "returned clean name");
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "metadata.json")));
        var r = doc.RootElement;
        Assert.Equal("Neue Welt äöü", r.GetProperty("name").GetString(), "name written");
        Assert.Equal(123.5, r.GetProperty("playTimeSeconds").GetDouble(), "play time kept");
        Assert.Equal("kept", r.GetProperty("futureField").GetString(), "unknown field kept");
        Assert.Equal(30.25, r.GetProperty("worldHours").GetDouble(), "world clock kept");
        Assert.False(File.Exists(Path.Combine(folder, "metadata.json.tmp")), "no temp file left");
        WorldNames.RenameMetadata(folder, "Alt");
        using var doc2 = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "metadata.json")));
        Assert.Equal("Alt", doc2.RootElement.GetProperty("name").GetString(), "renamed back");
        bool threw = false;
        try { WorldNames.RenameMetadata(folder, "   "); } catch (ArgumentException) { threw = true; }
        Assert.True(threw, "empty name throws");
        Assert.True(WorldNames.FolderBytes(folder) > 0 && WorldNames.FormatBytes(2048) == "2 KB" && WorldNames.FormatBytes(5L * 1024 * 1024) == "5,0 MB", "size and format");
    }

    static void Inside()
    {
        string root = Path.Combine(Program.TempRoot, "Saves");
        Assert.True(WorldNames.IsInside(root, Path.Combine(root, "World_001")), "direct sub-folder");
        Assert.True(WorldNames.IsInside(root + Path.DirectorySeparatorChar, Path.Combine(root, "World_001")), "root with trailing separator");
        Assert.False(WorldNames.IsInside(root, root), "root itself");
        Assert.False(WorldNames.IsInside(root, root + "2"), "sibling with the same prefix");
        Assert.False(WorldNames.IsInside(root, Path.Combine(root, "..", "Other")), "escape with ..");
        Assert.False(WorldNames.IsInside(root, ""), "empty");
    }
}
