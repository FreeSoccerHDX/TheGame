using Godot;

namespace ModularSandbox.UI;

/// <summary>
/// 0.31 (agent U): the right HUD column below the compass and the FPS line, stacked top to bottom without
/// overlaps at every window size: "Untätige Arbeiter" (UnitPanel), then the "Ereignisse" button or the event
/// card (EventPanel), then the profiler overlay. Each part reports where it ends; the next one starts below.
/// All values are in HUD coordinates (the HUD parts are full-rect children of the HUD at its origin).
/// </summary>
public static class HudColumn
{
    /// <summary>First free line below the compass (18..102) and the FPS counter (106..124).</summary>
    public const float Top = 128;
    public const float Gap = 6;

    static Button _idle;
    static float _eventsBottom;
    static ulong _eventsFrame;

    /// <summary>UnitPanel registers its "Untätige Arbeiter" button once.</summary>
    public static void RegisterIdle(Button idle) => _idle = idle;

    /// <summary>Bottom of the idle button, or <see cref="Top"/> while it is hidden.</summary>
    public static float IdleBottom => _idle != null && GodotObject.IsInstanceValid(_idle) && _idle.IsVisibleInTree()
        ? _idle.Position.Y + _idle.Size.Y : Top - Gap;

    /// <summary>Where the event button or card starts.</summary>
    public static float EventsTop => IdleBottom + Gap;

    /// <summary>EventPanel reports the bottom of its shown button or card each frame (0 = nothing shown).</summary>
    public static void ReportEvents(float bottom)
    {
        _eventsBottom = bottom;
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
}
