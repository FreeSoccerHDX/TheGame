using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ModularSandbox.CoreTests;

/// <summary>0.13 game cursors: the hotspot table of src/UI/GameCursor.cs matches HOTSPOTS of tools/generate_cursors.py, every image exists in all sizes.</summary>
public static class CursorTests
{
    public static void Register(Action<string, Action> add)
    {
        add("cursor: GameCursor hotspots match tools/generate_cursors.py HOTSPOTS; every image exists in all sizes", HotspotsMatch);
    }

    static Dictionary<string, (int X, int Y)> Parse(string text, string pattern)
    {
        var map = new Dictionary<string, (int, int)>();
        foreach (Match m in Regex.Matches(text, pattern))
            map[m.Groups[1].Value] = (int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
        return map;
    }

    static void HotspotsMatch()
    {
        string root = Path.GetDirectoryName(Program.DataFolder);
        string py = File.ReadAllText(Path.Combine(root, "tools", "generate_cursors.py"));
        string cs = File.ReadAllText(Path.Combine(root, "src", "UI", "GameCursor.cs"));
        int pyStart = py.IndexOf("HOTSPOTS = {", StringComparison.Ordinal);
        Assert.True(pyStart >= 0, "HOTSPOTS in the generator");
        string pyBlock = py.Substring(pyStart, py.IndexOf('}', pyStart) - pyStart);
        int csStart = cs.IndexOf("Dictionary<string, Vector2> Hotspots", StringComparison.Ordinal);
        Assert.True(csStart >= 0, "Hotspots in GameCursor");
        string csBlock = cs.Substring(csStart, cs.IndexOf("};", csStart, StringComparison.Ordinal) - csStart);
        var gen = Parse(pyBlock, @"""(\w+)"":\s*\((\d+),\s*(\d+)\)");
        var game = Parse(csBlock, @"\[""(\w+)""\]\s*=\s*new\((\d+),\s*(\d+)\)");
        Assert.True(gen.Count >= 10, $"generator table read ({gen.Count})");
        foreach (var (name, hs) in gen)
            Assert.True(game.TryGetValue(name, out var g) && g == hs, $"hotspot of '{name}': generator {hs}, game {(game.TryGetValue(name, out var g2) ? g2.ToString() : "missing")}");
        foreach (var name in game.Keys)
            Assert.True(gen.ContainsKey(name), $"'{name}' is in the generator table");
        var sizes = Regex.Match(cs, @"Sizes = \{([^}]*)\}").Groups[1].Value.Split(',').Select(s => int.Parse(s.Trim())).ToList();
        Assert.True(sizes.Count > 0 && sizes.All(s => s <= 256), "sizes read, at most 256 px");
        foreach (var name in gen.Keys)
            foreach (int s in sizes)
                Assert.True(File.Exists(Path.Combine(root, "assets", "cursors", $"{name}_{s}.png")), $"image {name}_{s}.png");
    }
}
