using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Gnomeworks.Game;

namespace Gnomeworks.CoreTests;

/// <summary>0.49 (package G): default keys, UI size, window and monitor, background, map colours, windows that free the mouse.</summary>
public static class Controls49Tests
{
    public static void Register(Action<string, Action> add)
    {
        add("controls49: no key is the default of two actions, none is a digit; the camera can be turned without a middle button", DefaultKeys);
        add("controls49: digits are fixed keys, the key bar of a beginner names turning, zooming and the free camera", Fixed);
        add("controls49: UI sizes are shares of Auto, bigger ones too, and 1280×720 units stay visible", UiSizes);
        add("controls49: the window comes back to its place, never larger than its monitor or off every one", Windows);
        add("controls49: the mouse stays in the window only while playing", Mouse);
        add("controls49: background: the world stands still only alone, 30 frames at most, loading keeps its speed", Background);
        add("controls49: own, allied, neutral and hostile stay apart on the map, also with red-green weakness", Colors);
        add("controls49: every window of the HUD frees the mouse in first person", NeedMouse);
    }

    static string Root => Path.GetFullPath(Path.Combine(Program.DataFolder, ".."));

    static void DefaultKeys()
    {
        string src = File.ReadAllText(Path.Combine(Root, "src", "Core", "InputSetup.cs"));
        var owner = new Dictionary<string, string>();
        var actions = new Dictionary<string, List<string>>();
        foreach (Match m in Regex.Matches(src, "^\\s*new\\(\"(\\w+)\", .*?new\\[\\] \\{ (.*?) \\}\\)", RegexOptions.Multiline))
        {
            string action = m.Groups[1].Value;
            var codes = Regex.Matches(m.Groups[2].Value, "\"([^\"]+)\"").Select(c => c.Groups[1].Value).ToList();
            actions[action] = codes;
            foreach (string code in codes)
            {
                Assert.True(FixedKeys.UseOf(code) == null, $"{action}: '{code}' is a fixed key");
                Assert.True(owner.TryAdd(code, action), $"'{code}' is the default of {owner.GetValueOrDefault(code)} and {action}");
            }
        }
        Assert.True(actions.Count >= 45, $"read the actions of InputSetup ({actions.Count})");
        foreach (string a in new[] { "cam_rot_left", "cam_rot_right", "cam_tilt_up", "cam_tilt_down", "ability_1", "ability_2", "toggle_fullscreen", "village_alarm" })
            Assert.True(actions.TryGetValue(a, out var c) && c.Count > 0, a + " has a default key");
    }

    static void Fixed()
    {
        for (int d = 0; d <= 9; d++) Assert.True(FixedKeys.UseOf($"key:{d}") != null, $"digit {d}");
        foreach (string free in new[] { "key:F3", "key:Kp 4", "key:A", "mouse:1", "key:", null }) Assert.True(FixedKeys.UseOf(free) == null, $"'{free}' is free");
        Assert.True(FixedKeys.List.All(k => k.Keys.Length > 0 && k.Text.Length > 0), "texts");
        var items = OnboardRules.KeyBarItems(OnboardKeyContext.World, a => a == "cam_free" ? "Z" : "");
        foreach (var want in new[] { ("Mitteltaste", "Kamera drehen"), ("Mausrad", "zoomen"), ("Z", "freie Kamera") })
            Assert.True(items.Contains(want), $"key bar: {want}");
    }

    static void UiSizes()
    {
        static float F(int w, int h, int choice) => UiFactorRules.Factor(w, h, choice);
        int Of(string name) => Array.IndexOf(UiFactorRules.ChoiceNames, name);
        Assert.Equal(1f, F(1920, 1080, 0), "1080p Auto");
        Assert.Equal(1.25f, F(2560, 1440, 0), "1440p Auto");
        Assert.Equal(1.5f, F(3840, 2160, 0), "4K Auto");
        Assert.Equal(1.85f, F(3840, 2160, Of("125 %")), "4K 125 % is larger than Auto");
        Assert.Equal(3f, F(3840, 2160, Of("200 %")), "4K 200 %");
        Assert.Equal(1.25f, F(1600, 900, Of("125 %")), "125 % in the reference window as before");
        foreach (var (w, h) in new[] { (800, 450), (1280, 720), (1366, 768), (1600, 900), (1920, 1080), (2560, 1440), (3440, 1440), (3840, 2160) })
        {
            float last = 0;
            foreach (int choice in UiFactorRules.Shown)
            {
                float f = F(w, h, choice);
                Assert.True(f >= last, $"{w}×{h}: {UiFactorRules.ChoiceNames[choice]} is not smaller than the size before it");
                if (w >= 1280) Assert.True(w / f >= 1279.5f && h / f >= 719.5f, $"{w}×{h} at {UiFactorRules.ChoiceNames[choice]}: {w / f:0}×{h / f:0} units visible");
                last = f;
            }
        }
        Assert.True(UiFactorRules.Capped(1920, 1080, Of("200 %")) && !UiFactorRules.Capped(3840, 2160, Of("200 %")) && !UiFactorRules.Capped(1920, 1080, 0), "tells when it cannot grow further");
        Assert.Equal(0, UiFactorRules.Clean(Of("100 %")), "100 % is Auto");
        Assert.Equal(Of("200 %"), UiFactorRules.Clean(99), "too large a number");
    }

    static void Windows()
    {
        var full = new DesktopArea(0, 0, 1920, 1040);
        var right = new DesktopArea(1920, 0, 2560, 1400);
        var small = new DesktopArea(0, 0, 1366, 728);
        DesktopArea At(WindowPlace saved, int screen, params DesktopArea[] monitors) => WindowRules.Place(saved, monitors, screen, 800, 450);
        bool On(DesktopArea w, DesktopArea m) => w.X >= m.X && w.Y >= m.Y + WindowRules.TitleBar && w.Right <= m.Right && w.Bottom <= m.Bottom;

        var first = At(null, 0, full, right);
        Assert.True(On(first, full) && first.Width == 1600 && first.Height == 900, $"first window: {first}");
        Assert.True(On(At(null, 1, full, right), right), "middle of the second monitor");
        var tight = At(null, 0, small);
        Assert.True(On(tight, small) && tight.Width < 1366 && tight.Height < 728, $"1366×768: {tight}");
        var kept = new WindowPlace { X = 2100, Y = 200, Width = 1280, Height = 720 };
        Assert.Equal(new DesktopArea(2100, 200, 1280, 720), At(kept, 0, full, right), "back at its place, whatever monitor was asked for");
        var gone = At(kept, 1, full);
        Assert.True(On(gone, full) && gone.Width == 1280, $"its monitor is gone: {gone}");
        Assert.True(On(At(new WindowPlace { X = 1500, Y = -300, Width = 1280, Height = 720 }, 0, full), full), "half outside: pulled in, the title bar can be reached");
        var moved = At(new WindowPlace { X = int.MinValue / 2, Y = int.MinValue / 2, Width = 1000, Height = 600 }, 1, full, right);
        Assert.True(On(moved, right) && moved.Width == 1000, "another monitor chosen: its middle, same size");
        Assert.Equal(1600, WindowRules.Place(null, new List<DesktopArea>(), 0, 800, 450).Width, "no monitor known");
    }

    static void Mouse()
    {
        Assert.True(MouseHoldRules.Holds(MouseHoldRules.InFullscreen, true, true, true), "fullscreen");
        Assert.False(MouseHoldRules.Holds(MouseHoldRules.InFullscreen, false, true, true), "window");
        Assert.True(MouseHoldRules.Holds(MouseHoldRules.Always, false, true, true), "always");
        Assert.False(MouseHoldRules.Holds(MouseHoldRules.Always, true, false, true), "menu");
        Assert.False(MouseHoldRules.Holds(MouseHoldRules.Always, true, true, false), "another program");
        Assert.False(MouseHoldRules.Holds(MouseHoldRules.Off, true, true, true), "off");
    }

    static void Background()
    {
        Assert.True(BackgroundRules.Pauses(true, true, true), "alone in the background");
        Assert.False(BackgroundRules.Pauses(true, true, false), "never with others");
        Assert.False(BackgroundRules.Pauses(true, false, true), "in front");
        Assert.False(BackgroundRules.Pauses(false, true, true), "option off");
        Assert.Equal(30, BackgroundRules.MaxFps(0, true, true, false), "no limit of the player");
        Assert.Equal(20, BackgroundRules.MaxFps(20, true, true, false), "a lower one stays");
        Assert.Equal(144, BackgroundRules.MaxFps(144, true, false, false), "in front");
        Assert.Equal(144, BackgroundRules.MaxFps(144, false, true, false), "option off");
        Assert.Equal(0, BackgroundRules.MaxFps(0, true, true, true), "loading");
    }

    /// <summary>What a person without green (deuteranopia) or red cones (protanopia) sees (Viénot 1999, on linear light).</summary>
    static (double R, double G, double B) Seen((float R, float G, float B) c, bool protan)
    {
        static double Lin(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        double r = Lin(c.R), g = Lin(c.G), b = Lin(c.B);
        double yellow = protan ? 0.11238 * r + 0.88762 * g : 0.29275 * r + 0.70725 * g;
        double blue = protan ? 0.00401 * r - 0.00401 * g + b : -0.02234 * r + 0.02234 * g + b;
        static double Gam(double v) => Math.Pow(Math.Clamp(v, 0, 1), 1 / 2.4);
        return (Gam(yellow), Gam(yellow), Gam(blue));
    }

    static double Apart((double R, double G, double B) a, (double R, double G, double B) b) =>
        Math.Sqrt((a.R - b.R) * (a.R - b.R) + (a.G - b.G) * (a.G - b.G) + (a.B - b.B) * (a.B - b.B));

    static void Colors()
    {
        var sides = Enum.GetValues<MapSide>();
        foreach (bool help in new[] { false, true })
            foreach (var a in sides)
                foreach (var b in sides.Where(x => x > a))
                {
                    var (ca, cb) = (MapColors.Fill(a, help), MapColors.Fill(b, help));
                    double plain = Apart((ca.R, ca.G, ca.B), (cb.R, cb.G, cb.B));
                    Assert.True(plain > 0.35, $"{a}/{b} help {help}: {plain:0.00}");
                    if (!help) continue;
                    foreach (bool protan in new[] { false, true })
                        Assert.True(Apart(Seen(ca, protan), Seen(cb, protan)) > 0.25, $"{a}/{b} seen without {(protan ? "red" : "green")}: {Apart(Seen(ca, protan), Seen(cb, protan)):0.00}");
                }
        foreach (bool protan in new[] { false, true })
        {
            var (good, bad, careful) = (Seen(MapColors.Good(true), protan), Seen(MapColors.Bad(true), protan), Seen(MapColors.Careful(true), protan));
            Assert.True(Apart(good, bad) > 0.4 && Apart(bad, careful) > 0.25 && Apart(good, careful) > 0.4, $"building lines without {(protan ? "red" : "green")}");
        }
        Assert.Equal(MapSide.Own, MapColors.Of(3, 3, DiplomacyStance.War), "own clan");
        Assert.Equal(MapSide.Enemy, MapColors.Of(4, 3, DiplomacyStance.War), "war");
        Assert.Equal(MapSide.Ally, MapColors.Of(4, 3, DiplomacyStance.Alliance), "alliance");
        Assert.Equal(MapSide.Neutral, MapColors.Of(4, 3, DiplomacyStance.Neutral), "neutral");
        var (r, g, bl) = MapColors.Fill(MapSide.Own, false);
        Assert.True(bl > r && bl > g, "the own village is blue");
    }

    /// <summary>Windows outside the game (menus, not part of the HUD) or without first person.</summary>
    static readonly string[] OtherWindows = { "BackupsWindow", "ModManagerWindow" };

    static void NeedMouse()
    {
        int windows = 0;
        foreach (string file in Directory.GetFiles(Path.Combine(Root, "src", "UI"), "*.cs"))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"partial class (\w+Window) : (Control|PanelContainer)([^\r\n]*)"))
            {
                string name = m.Groups[1].Value;
                if (OtherWindows.Contains(name)) continue;
                windows++;
                Assert.True(m.Groups[3].Value.Contains("INeedsMouse"), $"{name} ({Path.GetFileName(file)}) must implement INeedsMouse, else first person keeps the mouse");
            }
        Assert.True(windows >= 15, $"found the windows ({windows})");
    }
}
