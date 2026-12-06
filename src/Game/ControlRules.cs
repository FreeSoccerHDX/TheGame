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
/// Smooth progress of a research job seen through occasional updates (0.15): a client gets the progress only every
/// half second, the authority's speed may change (research speed, workers in the building). Between updates the
/// shown value moves on at the observed rate (at most <see cref="MaxAhead"/> seconds ahead of the last update), a job
/// that did not move for <see cref="StallSeconds"/> counts as paused. Pure: the caller passes the clock.
/// </summary>
public sealed class ProgressClock
{
    /// <summary>Seconds of extrapolation past the last update.</summary>
    public const double MaxAhead = 1.5;
    /// <summary>Seconds without any change after which the job counts as paused.</summary>
    public const double StallSeconds = 2.5;

    string _id;
    double _lastValue = double.NaN, _lastAt, _changedAt;
    double _rate;

    /// <summary>Progress units per second last observed (0 = paused or unknown).</summary>
    public double Rate => _rate;
    /// <summary>The job did not move for a while.</summary>
    public bool Paused { get; private set; }

    /// <summary>
    /// Feeds the current state: job id, progress (seconds of research), the clock; <paramref name="defaultRate"/>
    /// is used until two updates showed the real rate. Returns the progress to show.
    /// </summary>
    public double Observe(string id, double progress, double now, double defaultRate)
    {
        if (id != _id || double.IsNaN(_lastValue) || progress < _lastValue - 1e-9)
        {
            _id = id;
            _lastValue = progress;
            _lastAt = _changedAt = now;
            _rate = Math.Max(0, defaultRate);
            Paused = false;
            return progress;
        }
        if (progress > _lastValue + 1e-9)
        {
            double dt = now - _changedAt;
            if (dt > 1e-3)
            {
                double seen = (progress - _lastValue) / dt;
                _rate = _rate <= 0 ? seen : _rate * 0.5 + seen * 0.5;
            }
            _lastValue = progress;
            _changedAt = now;
            Paused = false;
        }
        else if (now - _changedAt > StallSeconds)
        {
            Paused = true;
        }
        _lastAt = now;
        return Shown(now);
    }

    /// <summary>The progress to show at <paramref name="now"/>: the last update moved on at the rate (not while paused).</summary>
    public double Shown(double now)
    {
        if (double.IsNaN(_lastValue)) return 0;
        if (Paused) return _lastValue;
        return _lastValue + _rate * Math.Clamp(now - _changedAt, 0, MaxAhead);
    }

    /// <summary>Seconds left to <paramref name="total"/> at the observed rate, or null while paused or unknown.</summary>
    public double? Remaining(double total, double now)
    {
        if (Paused || _rate <= 1e-6) return null;
        return Math.Max(0, total - Shown(now)) / _rate;
    }
}
