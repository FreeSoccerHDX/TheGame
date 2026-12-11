using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularSandbox.Game;

/// <summary>What a right click ("move_to") on the world does (0.15, <see cref="ControlRules.RouteRightClick"/>).</summary>
public enum RightClickRoute
{
    /// <summary>Nothing (free camera without a selection).</summary>
    None,
    /// <summary>The selected workers get an order.</summary>
    OrderWorkers,
    /// <summary>The hero walks there.</summary>
    HeroWalk,
}

/// <summary>How a build preview looks (0.15): green = fine, orange = fine but the hero walks there first, red = blocked.</summary>
public enum PlacementLook
{
    Ok,
    Far,
    Blocked,
}

/// <summary>Ghost colour and the lines of the hint at the mouse for one previewed spot (0.15).</summary>
public sealed record PlacementFeedback(PlacementLook Look, IReadOnlyList<string> Lines)
{
    /// <summary>All lines, one per row ("" for none).</summary>
    public string Text => string.Join("\n", Lines);
}

/// <summary>
/// Pure rules of the 0.15 controls: who gets a right click (selected workers or the hero), the compass's
/// rotation steps, the look of a placement preview (too far = orange, real blockers = red) and the time
/// display of a running age advance.
/// </summary>
public static class ControlRules
{
    // ---------------------------------------------------------------- right click

    /// <summary>
    /// Right click on the world: with selected workers it orders them (unless <paramref name="heroOverride"/>,
    /// Alt held, lets the hero walk anyway); without a selection the hero walks, except in the free camera
    /// where the hero stands still – 0.34: unless he was selected there (<paramref name="heroSelected"/>, a click on him).
    /// </summary>
    public static RightClickRoute RouteRightClick(int selected, bool freeCamera, bool heroOverride, bool heroSelected = false)
    {
        if (selected > 0 && !heroOverride) return RightClickRoute.OrderWorkers;
        return freeCamera && !heroSelected ? RightClickRoute.None : RightClickRoute.HeroWalk;
    }

    // ---------------------------------------------------------------- compass

    /// <summary>A quarter turn (90°) in radians.</summary>
    public const float QuarterTurn = MathF.PI / 2f;
    /// <summary>An eighth turn (45°, compass with Shift).</summary>
    public const float EighthTurn = MathF.PI / 4f;

    /// <summary>
    /// The next camera yaw (radians) of a compass click: the next multiple of <paramref name="step"/> after
    /// <paramref name="yaw"/> (yaw 0 = looking north); a yaw just off a multiple counts as on it, so every click turns
    /// by a whole step. <paramref name="backwards"/> turns the other way. Kept close to <paramref name="yaw"/>
    /// (no wrapping), so the camera eases the short way.
    /// </summary>
    public static float NextCompassYaw(float yaw, float step, bool backwards = false)
    {
        if (step <= 0f) return yaw;
        const float eps = 0.02f; // ~1° (in steps): a nearly snapped yaw is snapped
        float k = yaw / step;
        float n = backwards ? MathF.Ceiling(k - eps) - 1f : MathF.Floor(k + eps) + 1f;
        return n * step;
    }

    /// <summary>The yaw nearest to <paramref name="yaw"/> that looks north (a multiple of a full turn).</summary>
    public static float NorthYaw(float yaw) => MathF.Round(yaw / MathF.Tau) * MathF.Tau;

    /// <summary>Yaw in degrees 0..360 (0 = north, tests and tooltips).</summary>
    public static float YawDegrees(float yaw)
    {
        float d = yaw * 180f / MathF.PI % 360f;
        if (d < 0f) d += 360f;
        return d >= 359.95f ? 0f : d;
    }

    /// <summary>Direction the camera looks at a yaw: "Norden", "Nordosten", … (8 directions).</summary>
    public static string FacingName(float yaw)
    {
        // The rig looks along (−sin yaw, −cos yaw) in (x, z); north = −Z, east = +X.
        float fx = -MathF.Sin(yaw), fz = -MathF.Cos(yaw);
        float deg = MathF.Atan2(fx, -fz) * 180f / MathF.PI; // 0 = north (−Z), 90 = east (+X)
        if (deg < 0f) deg += 360f;
        string[] names = { "Norden", "Nordosten", "Osten", "Südosten", "Süden", "Südwesten", "Westen", "Nordwesten" };
        return names[(int)MathF.Round(deg / 45f) % 8];
    }

    // ---------------------------------------------------------------- placement feedback

    /// <summary>Hint for a spot that is fine but beyond the reach: the hero walks there and places it.</summary>
    public const string TextFarWalk = "Zu weit weg – der Held läuft hin";

    /// <summary>
    /// Look of a previewed spot. <paramref name="tooFar"/>: beyond the hero's reach; <paramref name="problem"/>: what
    /// else is wrong with the spot (null = nothing, reach ignored); <paramref name="canWalk"/>: a far spot can be
    /// placed after the hero walked there. Too far alone (and walkable) is orange with "Zu weit weg – der Held läuft hin";
    /// too far and blocked is red with "Zu weit weg" and the blocker below; red only for real blockers.
    /// </summary>
    public static PlacementFeedback Placement(bool tooFar, string problem, bool canWalk = true, string farText = BuildRules.TextTooFar)
    {
        if (!tooFar)
            return problem == null
                ? new PlacementFeedback(PlacementLook.Ok, Array.Empty<string>())
                : new PlacementFeedback(PlacementLook.Blocked, new[] { problem });
        if (problem == null)
            return canWalk
                ? new PlacementFeedback(PlacementLook.Far, new[] { TextFarWalk })
                : new PlacementFeedback(PlacementLook.Blocked, new[] { farText });
        return new PlacementFeedback(PlacementLook.Blocked, problem == farText ? new[] { farText } : new[] { farText, problem });
    }

    // ---------------------------------------------------------------- age advance display

    /// <summary>The age advance of a team's research queue (the running one first), or null.</summary>
    public static ResearchJob AgeJob(TechTeamData t)
    {
        var ages = t?.Queue?.Where(j => j != null && TechRules.IsAge(j.Id)).ToList();
        if (ages == null || ages.Count == 0) return null;
        return ages.FirstOrDefault(j => TechRules.IsRunning(j, t)) ?? ages[0];
    }

    /// <summary>"4:05", "1:02:03" (rounded up to whole seconds; negative = "0:00").</summary>
    public static string FormatDuration(double seconds)
    {
        if (double.IsNaN(seconds) || seconds <= 0) return "0:00";
        long s = (long)Math.Ceiling(seconds - 1e-6);
        long h = s / 3600, m = s / 60 % 60, sec = s % 60;
        return h > 0 ? $"{h}:{m:00}:{sec:00}" : $"{m}:{sec:00}";
    }

    /// <summary>"noch 4:05" or "noch ca. 12 min" for long times.</summary>
    public static string RemainingText(double seconds) =>
        seconds >= 600 ? $"noch ca. {Math.Ceiling(seconds / 60.0):0} min" : $"noch {FormatDuration(seconds)}";
}

/// <summary>
/// Smooth progress of a research job seen through occasional updates. 0.15 guessed the speed from the arrival times
/// of the half-second updates, so the bar and the time left jumped up and down with network jitter (playtest 0.36).
/// 0.36: the authority sends its real speed with every job (<see cref="ResearchJob.Rate"/>): the shown value moves on
/// at that speed, eases towards the server's value (at most <see cref="MaxAhead"/> seconds of extrapolation past the
/// last update) and NEVER goes backwards; the time left is (total − shown) / speed, so it only counts down.
/// Pure: the caller passes the clock.
/// </summary>
public sealed class ProgressClock
{
    /// <summary>Seconds of extrapolation past the last update (a stalled connection does not run away).</summary>
    public const double MaxAhead = 2.0;
    /// <summary>Seconds over which the shown value eases onto the server's estimate.</summary>
    public const double Converge = 0.6;
    /// <summary>Further behind than this many seconds of progress: jump forward at once (join, big catch-up).</summary>
    public const double SnapSeconds = 3.0;

    string _id;
    double _server = double.NaN, _serverAt, _shown, _shownAt, _rate;

    /// <summary>Progress units per second the authority reported last (0 = waiting).</summary>
    public double Rate => _rate;
    /// <summary>The authority does not advance the job right now.</summary>
    public bool Paused => _rate <= 1e-9;

    /// <summary>
    /// Feeds the current state: job id, the server's progress (seconds of research), the clock and the server's
    /// speed (<see cref="ResearchJob.Rate"/>). Returns the progress to show (never less than the last returned value
    /// of the same job; a new job or a restarted one starts over).
    /// </summary>
    public double Observe(string id, double progress, double now, double serverRate)
    {
        if (!double.IsFinite(progress)) progress = 0;
        double rate = double.IsFinite(serverRate) ? Math.Max(0, serverRate) : 0;
        if (id != _id || double.IsNaN(_server) || progress < _server - 1e-9)
        {
            _id = id;
            _server = _shown = progress;
            _serverAt = _shownAt = now;
            _rate = rate;
            return _shown;
        }
        if (progress > _server + 1e-12)
        {
            _server = progress;
            _serverAt = now;
        }
        else if (Math.Abs(rate - _rate) > 1e-9)
        {
            // Speed changed without new progress: re-anchor the estimate where it stands now.
            _server = Target(now);
            _serverAt = now;
        }
        _rate = rate;
        double dt = Math.Max(0, now - _shownAt);
        _shownAt = now;
        double target = Target(now);
        double next = _shown + _rate * dt;
        if (target - next > Math.Max(_rate * SnapSeconds, 1e-9) && _rate > 0) next = target;
        else next += (target - next) * Math.Min(1, dt / Converge);
        _shown = Math.Max(_shown, next);
        return _shown;
    }

    double Target(double now) => _server + _rate * Math.Clamp(now - _serverAt, 0, MaxAhead);

    /// <summary>The progress shown at the last <see cref="Observe"/> (0 before the first).</summary>
    public double Shown(double now) => double.IsNaN(_server) ? 0 : _shown;

    /// <summary>Seconds left to <paramref name="total"/> at the server's speed, or null while waiting.</summary>
    public double? Remaining(double total, double now)
    {
        if (Paused || double.IsNaN(_server)) return null;
        return Math.Max(0, total - _shown) / _rate;
    }
}
