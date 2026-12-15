using System;
using System.Collections.Generic;
using System.Globalization;
using Gnomeworks.Game;

namespace Gnomeworks.CoreTests;

/// <summary>0.42 (agent G): German formats without ICU, UI scale damping, display driver file, engine errors in crash reports.</summary>
public static class Linux42Tests
{
    public static void Register(Action<string, Action> add)
    {
        add("linux42: German numbers and dates without culture data (invariant globalization)", Formats);
        add("linux42: the UI factor does not jump 1.00 <-> 1.25 around the 2400 px border", Damping);
        add("linux42: override.cfg gets and loses the X11 line, other settings stay", DriverFile);
        add("linux42: Vulkan and Wayland errors in the log name the cause, Linux reports show no Windows event", EngineErrors);
    }

    static void Formats()
    {
        var de = GermanFormat.Culture;
        Assert.Equal("1.234,5", 1234.5.ToString("N1", de), "N1");
        Assert.Equal("0,25", 0.25.ToString("0.00", de), "decimal comma");
        Assert.Equal("1,5", $"{1.5:0.0}", "the current culture is German");
        Assert.Equal("1,5", string.Format("{0:0.0}", 1.5f), "string.Format without culture");
        var t = new DateTime(2026, 12, 14, 18, 46, 50);
        Assert.Equal("14.12.2026 18:46:50", t.ToString(de), "date and time");
        Assert.Equal("14.12.2026", t.ToString("d", de), "short date");
        Assert.Equal("Montag, 14. Dezember 2026", t.ToString("D", de), "long date");
        Assert.Equal("50 %", 0.5.ToString("P0", de), "percent");
        Assert.True(double.Parse("2,5", de) == 2.5 && double.Parse("2.5", CultureInfo.InvariantCulture) == 2.5, "parse both ways");
        Assert.Equal("ÄRGER", "ärger".ToUpper(de), "umlauts upper case");
    }

    static void Damping()
    {
        // Auto (choice 0) as in UiScale.FactorFor for a window of w x h: quarter steps from 2400 px wide on.
        static float Auto(float w, float h)
        {
            float fit = Math.Min(w / 1600f, h / 900f);
            if (fit < 1f) return MathF.Floor(Math.Max(fit, 0.6f) * 20f + 0.001f) / 20f;
            return Math.Min(MathF.Floor((1f + (fit - 1f) * 0.5f) * 4f + 0.001f) / 4f, 1.5f);
        }
        float current = 1.25f;
        int changes = 0;
        foreach (var (w, h) in new[] { (2401, 1424), (2399, 1451), (2446, 1434), (2380, 1440), (2410, 1430), (2399, 1451) })
        {
            float next = UiScaleRules.Damped(current, Auto(w, h), m => Auto(w * m, h * m));
            if (next != current) changes++;
            current = next;
        }
        Assert.Equal(0, changes, "the log of the player: no jumps any more");
        Assert.Equal(1f, UiScaleRules.Damped(1.25f, Auto(2200, 1300), m => Auto(2200 * m, 1300 * m)), "a clearly smaller window steps down");
        Assert.Equal(1.25f, UiScaleRules.Damped(1f, Auto(2560, 1440), m => Auto(2560 * m, 1440 * m)), "1440p steps up");
        Assert.Equal(0.8f, UiScaleRules.Damped(1f, 0.8f, m => 0.8f), "small factors follow at once");
    }

    static void DriverFile()
    {
        string x11 = DisplayDriverRules.Write("", DisplayDriverRules.X11);
        Assert.Equal(DisplayDriverRules.X11, DisplayDriverRules.Read(x11), "X11 written");
        Assert.True(x11.Contains("[display]\ndisplay_server/driver.linuxbsd=\"x11\""), "Godot's key");
        Assert.Equal("", DisplayDriverRules.Write(x11, null), "automatic again: nothing left, the file goes");
        string other = "[application]\nrun/low_processor_mode=true\n";
        string both = DisplayDriverRules.Write(other, DisplayDriverRules.X11);
        Assert.True(both.Contains("run/low_processor_mode=true") && DisplayDriverRules.Read(both) == "x11", "other settings stay");
        string back = DisplayDriverRules.Write(both, null);
        Assert.True(back.Contains("run/low_processor_mode=true") && DisplayDriverRules.Read(back) == null && !back.Contains("[display]"), "only the driver line goes");
        Assert.Equal(1, DisplayDriverRules.Write(DisplayDriverRules.Write(both, "x11"), "x11").Split("driver.linuxbsd").Length - 1, "never twice");
        Assert.Equal(null, DisplayDriverRules.Read(null), "no file");
    }

    static void EngineErrors()
    {
        var log = new List<string>
        {
            "[ui] scale 1,25 (window 2446×1434, visible 1957×1147)",
            "ERROR: Couldn't get Vulkan surface present modes (VkResult error -1000000000).",
            "   at: swap_chain_resize (drivers/vulkan/rendering_device_driver_vulkan.cpp:3736)",
            "ERROR: Wayland client error code 104.",
            "   at: _wl_display_check_error (platform/linuxbsd/wayland/wayland_thread.cpp:212)",
        };
        var p = CrashRules.EngineCause(log);
        Assert.True(p != null && p.TryX11 && p.Cause.Contains("Wayland") && p.Cause.Contains("Vulkan"), "Wayland after a lost Vulkan surface");
        Assert.True(p.Hint.Contains("X11") && p.Hint.Contains("--display-driver x11"), "hint names the option and the switch");
        Assert.True(CrashRules.EngineCause(new[] { "ERROR: Vulkan: Did not create swapchain successfully. Error code: VK_ERROR_DEVICE_LOST" }) is { TryX11: false } d && d.Cause.Contains("Gerät verloren"), "device lost");
        Assert.True(CrashRules.EngineCause(new[] { "[game] entered cave #0" }) == null, "nothing known");
        var s = new SessionInfo { Os = "Bazzite 45", Exe = "/home/x/Gnomeworks/Gnomeworks.x86_64", Display = "Wayland", Version = "0.42.0" };
        string report = CrashRules.Report(s, null, null, log, TimeZoneInfo.Utc);
        Assert.False(report.Contains("Windows-Ereignis"), "no Windows event on Linux");
        Assert.True(report.Contains("Ursache: Das Fenstersystem (Wayland)") && report.Contains("Hinweis:") && report.Contains("(Wayland)"), "cause, hint and display in the report");
        var w = new SessionInfo { Os = "Windows 11", Exe = @"C:\Spiele\Gnomeworks.exe", Display = "Windows" };
        Assert.True(CrashRules.Report(w, null, null, null, TimeZoneInfo.Utc).Contains("Windows-Ereignis"), "Windows keeps its section");
    }
}
