using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

/// <summary>A rectangle on the desktop in pixels (a window or the usable part of a monitor).</summary>
public readonly record struct DesktopArea(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;

    /// <summary>Pixels both have in common.</summary>
    public long Overlap(DesktopArea o) =>
        Math.Max(0L, Math.Min(Right, o.Right) - Math.Max(X, o.X)) * Math.Max(0L, Math.Min(Bottom, o.Bottom) - Math.Max(Y, o.Y));
}

/// <summary>0.49: the window as the player left it (settings.json "window"); null before the first windowed run.</summary>
public sealed class WindowPlace
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Maximized { get; set; }
}

/// <summary>0.49: when the mouse may not leave the window (option "Maus im Fenster halten").</summary>
public static class MouseHoldRules
{
    public static readonly string[] Names = { "Aus", "Im Vollbild", "Immer" };
    public const int Off = 0, InFullscreen = 1, Always = 2;

    /// <summary>Only while playing in the focused window: menus and other programs keep the mouse free.</summary>
    public static bool Holds(int mode, bool fullscreen, bool playing, bool focused) =>
        focused && playing && (mode == Always || (mode == InFullscreen && fullscreen));
}

/// <summary>0.49: where the window goes (WindowKeeper; Godot-free, CoreTests).</summary>
public static class WindowRules
{
    /// <summary>Size of the window before the player chose one.</summary>
    public const int DefaultWidth = 1600, DefaultHeight = 900;
    /// <summary>Room for the title bar above the picture and the frame around it.</summary>
    public const int TitleBar = 32, Frame = 8;

    /// <summary>
    /// The window for <paramref name="saved"/> (null = the default size) on the monitors' usable areas: never larger than its
    /// monitor and always with its title bar on it. A place on a monitor that is gone, or without a saved one, becomes the
    /// middle of monitor <paramref name="screen"/> (an unknown number = the first).
    /// </summary>
    public static DesktopArea Place(WindowPlace saved, IReadOnlyList<DesktopArea> monitors, int screen, int minWidth, int minHeight)
    {
        int w = saved is { Width: > 0 } ? saved.Width : DefaultWidth, h = saved is { Height: > 0 } ? saved.Height : DefaultHeight;
        if (monitors == null || monitors.Count == 0) return new DesktopArea(saved?.X ?? 0, saved?.Y ?? 0, w, h);
        int home = -1;
        if (saved is { Width: > 0, Height: > 0 })
        {
            long best = 0;
            var at = new DesktopArea(saved.X, saved.Y, w, h);
            for (int i = 0; i < monitors.Count; i++)
                if (monitors[i].Overlap(at) is var o && o > best) (best, home) = (o, i);
        }
        var m = monitors[home >= 0 ? home : Math.Clamp(screen, 0, monitors.Count - 1)];
        w = Math.Max(Math.Min(w, m.Width - 2 * Frame), Math.Min(minWidth, m.Width));
        h = Math.Max(Math.Min(h, m.Height - TitleBar - Frame), Math.Min(minHeight, m.Height));
        if (home < 0) return new DesktopArea(m.X + (m.Width - w) / 2, m.Y + TitleBar + Math.Max(0, m.Height - TitleBar - h) / 2, w, h);
        int x = Math.Clamp(saved.X, m.X, Math.Max(m.X, m.Right - w)), y = Math.Clamp(saved.Y, m.Y + TitleBar, Math.Max(m.Y + TitleBar, m.Bottom - h));
        return new DesktopArea(x, y, w, h);
    }
}

/// <summary>0.49: what the game does while another program has the focus (options "Im Hintergrund …").</summary>
public static class BackgroundRules
{
    /// <summary>Highest frame rate in the background.</summary>
    public const int Fps = 30;

    /// <summary>The world stands still: only for a player alone (nobody else plays in it or may join).</summary>
    public static bool Pauses(bool option, bool background, bool alone) => option && background && alone;

    /// <summary>Frame rate cap (0 = none) from the player's own <paramref name="limit"/>; loading a world keeps its speed.</summary>
    public static int MaxFps(int limit, bool option, bool background, bool loading) =>
        !option || !background || loading ? limit : limit > 0 ? Math.Min(limit, Fps) : Fps;
}
