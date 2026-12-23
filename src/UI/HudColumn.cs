using System;
using Godot;

namespace Gnomeworks.UI;

/// <summary>
/// 0.31 (agent U): the right HUD column below the clock, stacked top to bottom without overlaps at every window size:
/// (0.33) the minimap with the compass (and the FPS line under it) at its left, then the event line or card (EventPanel),
/// then the profiler overlay. Each part reports where it ends; the next one starts below.
/// All values are in HUD coordinates (the HUD parts are full-rect children of the HUD at its origin).
/// 0.33 (agent U): the column stays on the screen: the event card is at most <see cref="Gnomeworks.Game.HudLayoutRules.CardRoom"/>
/// high (it scrolls); the profiler goes below the column when it fits there, else left of the event card, and never
/// runs off the bottom edge (<see cref="ProfilerPlace"/>).
/// </summary>
public static class HudColumn
{
    /// <summary>First free line below the clock row: minimap and compass start here (0.49: follows the clock, HudLayout49.cs).</summary>
    public static float Top => HudLayout.ClockRowBottom + Gap;
    public const float Gap = Gnomeworks.Game.HudLayoutRules.Gap;
    /// <summary>Height of the FPS line under the compass.</summary>
    const float FpsHeight = 20;
    /// <summary>0.49: bottom of the compass and its FPS line; without a minimap the column starts below it.</summary>
    public static float CompassBottom => Top + Gnomeworks.Game.HudLayoutRules.CompassSize + (Gnomeworks.Core.GameSettings.Current.ShowFps ? FpsHeight : 0f);

    static float _eventsBottom, _eventsLeft;
    static ulong _eventsFrame;
    static float _minimapBottom;

    /// <summary>
    /// 0.33: the minimap (with its target line) reports its bottom whenever it lays out (0 = hidden). The column below
    /// (events, profiler) then starts under it.
    /// </summary>
    public static void ReportMinimap(float bottom, float side = 0)
    {
        _minimapBottom = bottom;
        MapSide = bottom > 0 ? side : 0f;
    }

    /// <summary>0.49: width of the map shown now (the compass stands left of it); 0 = none, the compass stands at the edge.</summary>
    public static float MapSide { get; private set; }

    /// <summary>0.33: where the column below the minimap (without one: below the compass) starts.</summary>
    public static float ColumnTop => Mathf.Max(MapSide > 0 ? Top : CompassBottom + Gap, _minimapBottom > 0 ? _minimapBottom + Gap : 0f);

    /// <summary>Where the column's first part ends above the events (0.42: the idle button went into the top bar).</summary>
    public static float IdleBottom => ColumnTop - Gap;

    /// <summary>Where the event button or card starts.</summary>
    public static float EventsTop => IdleBottom + Gap;

    /// <summary>EventPanel reports the bottom of its shown button or card each frame (0 = nothing shown).</summary>
    public static void ReportEvents(float bottom, float left = 0)
    {
        _eventsBottom = bottom;
        _eventsLeft = left; // 0.33: left edge of the button/card (the profiler may go beside it)
        _eventsFrame = Engine.GetProcessFrames();
    }

    /// <summary>Where the profiler overlay starts: below the event button/card, else below the idle button.</summary>
    public static float ProfilerTop
    {
        get
        {
            float below = IdleBottom;
            if (Engine.GetProcessFrames() - _eventsFrame <= 2 && _eventsBottom > below) below = _eventsBottom;
            return below + Gap;
        }
    }

    static float _profilerBottom;
    static ulong _profilerFrame;

    /// <summary>0.33 (N2): the profiler reports its bottom each frame while it stands in the column (right edge at the
    /// column; 0 = beside the event card or hidden), so the pickup feed stays below it.</summary>
    public static void ReportProfiler(float bottom)
    {
        _profilerBottom = bottom;
        _profilerFrame = Engine.GetProcessFrames();
    }

    /// <summary>
    /// 0.33 (N2): the lowest point of the right column (minimap, idle button, event button/card, profiler in the column):
    /// the pickup feed at the bottom right only uses the room below it (<see cref="Gnomeworks.Game.HudLayoutRules.FeedRoom"/>).
    /// </summary>
    public static float ColumnBottom
    {
        get
        {
            ulong now = Engine.GetProcessFrames();
            float bottom = Mathf.Max(_minimapBottom, IdleBottom);
            if (now - _eventsFrame <= 2) bottom = Mathf.Max(bottom, _eventsBottom);
            if (now - _profilerFrame <= 2) bottom = Mathf.Max(bottom, _profilerBottom);
            return bottom;
        }
    }

    /// <summary>More than one line of its text: a table that just grew by a line still ends on the screen.</summary>
    const float ProfilerMargin = 20;

    /// <summary>The most height the profiler has on a screen this high (it shows fewer rows on a low one).</summary>
    public static float ProfilerRoom(float screenHeight) => screenHeight - Top - ProfilerMargin;

    /// <summary>
    /// 0.33: where the profiler goes (top, distance of its right edge from the screen's right edge): below the column
    /// when it fits there; else left of the event button/card, at the column's top; never off the bottom edge.
    /// </summary>
    public static (float Top, float Right) ProfilerPlace(float height, float screenWidth, float screenHeight)
    {
        const float right = Gnomeworks.Game.HudLayoutRules.RightEdge, margin = ProfilerMargin;
        float below = ProfilerTop;
        if (below + height <= screenHeight - Gnomeworks.Game.MinimapContentRules.ColumnBottomReserve) return (below, right); // 0.33 (N2): the feed keeps a row
        bool events = Engine.GetProcessFrames() - _eventsFrame <= 2 && _eventsBottom > 0 && _eventsLeft > 0;
        if (events)
        {
            float top = IdleBottom + Gap;
            return (Math.Max(Top, Math.Min(top, screenHeight - height - margin)), screenWidth - _eventsLeft + Gap * 2);
        }
        return (Math.Max(Top, Math.Min(below, screenHeight - height - margin)), right);
    }
}
