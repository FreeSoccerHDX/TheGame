using System;
using System.Globalization;

namespace ModularSandbox.Game;

// Day/night cycle and weather stage 1 (roadmap stage 29). Godot-free: compiled into tools/CoreTests.
// The world owner (single player, host, dedicated server) advances the WorldClock in
// GameAuthority.Tick, saves it in metadata.json (WorldMetadata.WorldHours) and sends it to clients
// (WorldSnapshot.Clock on join, TimeEvent every few seconds). Clients extrapolate in between.
// Weather is optical only and follows a deterministic schedule from world seed + time, so every
// process computes the same weather from the same clock.

/// <summary>Weather states of stage 1 (optical only, no gameplay effect).</summary>
public enum WeatherKind : byte
{
    Clear = 0,
    Cloudy = 1,
    Fog = 2,
    Rain = 3,
    Storm = 4,
}

/// <summary>How strongly each optical effect is active (0..1); blended between two states during a transition.</summary>
public readonly record struct WeatherMix(float Clouds, float Fog, float Rain, float Storm)
{
    public static WeatherMix Of(WeatherKind kind) => kind switch
    {
        WeatherKind.Cloudy => new WeatherMix(0.7f, 0.08f, 0f, 0f),
        WeatherKind.Fog => new WeatherMix(0.45f, 1f, 0f, 0f),
        WeatherKind.Rain => new WeatherMix(0.85f, 0.3f, 0.75f, 0f),
        WeatherKind.Storm => new WeatherMix(1f, 0.38f, 1f, 1f),
        _ => new WeatherMix(0f, 0f, 0f, 0f),
    };

    public static WeatherMix Lerp(WeatherMix a, WeatherMix b, float t) => new(
        a.Clouds + (b.Clouds - a.Clouds) * t,
        a.Fog + (b.Fog - a.Fog) * t,
        a.Rain + (b.Rain - a.Rain) * t,
        a.Storm + (b.Storm - a.Storm) * t);
}

/// <summary>Weather at one moment: blending from <see cref="From"/> to <see cref="To"/> (Blend 0..1, smoothed).</summary>
public readonly record struct WeatherSample(WeatherKind From, WeatherKind To, float Blend)
{
    /// <summary>The state that dominates right now (for texts).</summary>
    public WeatherKind Current => Blend >= 0.5f ? To : From;
    public bool InTransition => From != To && Blend < 1f;
    public WeatherMix Mix => From == To ? WeatherMix.Of(To) : WeatherMix.Lerp(WeatherMix.Of(From), WeatherMix.Of(To), Blend);
}

/// <summary>
/// Deterministic weather plan: the time line is cut into slots of <see cref="SlotHours"/> in-game
/// hours; each slot gets a state from a hash of (seed, slot index). The first part of a slot blends
/// from the previous slot's state.
/// </summary>
public static class WeatherSchedule
{
    /// <summary>In-game hours of one weather slot (3 real minutes with the default 24-minute day).</summary>
    public const double SlotHours = 3.0;
    /// <summary>Real seconds a change of weather takes.</summary>
    public const double TransitionSeconds = 45.0;

    /// <summary>The state of slot <paramref name="slot"/> (weights: clear 42, cloudy 26, fog 10, rain 16, storm 6; fog only in the morning).</summary>
    public static WeatherKind StateOf(int seed, long slot)
    {
        ulong h = Mix64(unchecked((ulong)(uint)seed * 0x9E3779B97F4A7C15UL ^ (ulong)slot * 0xD1B54A32D192ED03UL ^ 0x5A17EA7EUL));
        int roll = (int)(h % 100UL);
        var kind = roll < 42 ? WeatherKind.Clear
            : roll < 68 ? WeatherKind.Cloudy
            : roll < 78 ? WeatherKind.Fog
            : roll < 94 ? WeatherKind.Rain
            : WeatherKind.Storm;
        if (kind == WeatherKind.Fog)
        {
            // Fog forms in the early hours; later in the day the same roll gives clouds.
            double startHour = WorldClock.Mod24(slot * SlotHours);
            if (startHour < 3.0 || startHour >= 10.0) kind = WeatherKind.Cloudy;
        }
        return kind;
    }

    public static long SlotAt(double totalHours) => (long)Math.Floor(totalHours / SlotHours);

    /// <summary>Weather at <paramref name="totalHours"/>; <paramref name="transitionHours"/> = in-game hours of a change.</summary>
    public static WeatherSample Sample(int seed, double totalHours, double transitionHours)
    {
        long slot = SlotAt(totalHours);
        var to = StateOf(seed, slot);
        var from = StateOf(seed, slot - 1);
        if (from == to) return new WeatherSample(to, to, 1f);
        double into = totalHours - slot * SlotHours;
        double tr = Math.Clamp(transitionHours, 1e-6, SlotHours * 0.5);
        float t = (float)Math.Clamp(into / tr, 0.0, 1.0);
        t = t * t * (3f - 2f * t); // smoothstep
        return new WeatherSample(from, to, t);
    }

    static ulong Mix64(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>German name ("Klar", "Bewölkt", "Nebel", "Regen", "Gewitter").</summary>
    public static string Name(WeatherKind kind) => kind switch
    {
        WeatherKind.Cloudy => "Bewölkt",
        WeatherKind.Fog => "Nebel",
        WeatherKind.Rain => "Regen",
        WeatherKind.Storm => "Gewitter",
        _ => "Klar",
    };

    /// <summary>Parses an English or German state name ("rain", "Regen"); null if unknown.</summary>
    public static WeatherKind? Parse(string text)
    {
        switch ((text ?? "").Trim().ToLowerInvariant())
        {
            case "clear": case "klar": return WeatherKind.Clear;
            case "cloudy": case "bewölkt": case "bewoelkt": return WeatherKind.Cloudy;
            case "fog": case "nebel": return WeatherKind.Fog;
            case "rain": case "regen": return WeatherKind.Rain;
            case "storm": case "gewitter": return WeatherKind.Storm;
            default: return null;
        }
    }
}

/// <summary>What clients need to follow the world clock (snapshot on join, TimeEvent).</summary>
/// <param name="Hours">Total in-game hours since day 1, 00:00.</param>
/// <param name="DayMinutes">Real minutes of one in-game day.</param>
/// <param name="Frozen">Time stands still (tests, menu demo).</param>
/// <param name="Override">Forced weather (debug/tests); null = schedule.</param>
/// <param name="Weather">The authority's current target weather (for checks; clients compute the same from the schedule).</param>
public sealed record WorldClockSync(double Hours, double DayMinutes, bool Frozen, WeatherKind? Override, WeatherKind Weather);

/// <summary>
/// In-game time of a world: total hours since day 1 00:00 (a new world starts at 08:00 of day 1),
/// advanced by real seconds at <see cref="DayMinutes"/> real minutes per day, plus the weather.
/// </summary>
public sealed class WorldClock
{
    public const double StartHour = 8.0;
    public const double DefaultDayMinutes = 24.0;

    double _hours = StartHour;
    double _dayMinutes = DefaultDayMinutes;

    /// <summary>World seed (weather schedule).</summary>
    public int Seed { get; set; }

    /// <summary>Total in-game hours since day 1, 00:00 (never negative).</summary>
    public double TotalHours
    {
        get => _hours;
        set => _hours = double.IsFinite(value) ? Math.Max(0.0, value) : _hours;
    }

    /// <summary>Real minutes per in-game day (from balancing "dayMinutes"; at least 0.1).</summary>
    public double DayMinutes
    {
        get => _dayMinutes;
        set => _dayMinutes = double.IsFinite(value) && value >= 0.1 ? value : DefaultDayMinutes;
    }

    /// <summary>Time stands still (tests, menu demo world).</summary>
    public bool Frozen { get; set; }
    /// <summary>Forced weather; null = deterministic schedule.</summary>
    public WeatherKind? WeatherOverride { get; set; }

    public WorldClock() { }

    public WorldClock(int seed, double totalHours = StartHour, double dayMinutes = DefaultDayMinutes)
    {
        Seed = seed;
        TotalHours = totalHours;
        DayMinutes = dayMinutes;
    }

    /// <summary>In-game hours per real second.</summary>
    public double HoursPerSecond => 24.0 / (_dayMinutes * 60.0);
    /// <summary>Time of day, 0 ≤ h &lt; 24.</summary>
    public double HourOfDay => Mod24(_hours);
    /// <summary>Day counter, starting at 1.</summary>
    public int Day => (int)Math.Floor(_hours / 24.0) + 1;

    /// <summary>Advances by <paramref name="seconds"/> real seconds (not while frozen).</summary>
    public void Advance(double seconds)
    {
        if (Frozen || !(seconds > 0) || !double.IsFinite(seconds)) return;
        _hours += seconds * HoursPerSecond;
    }

    /// <summary>Sets the time of day, keeping the day (debug, tests, "--time=HH:MM").</summary>
    public void SetHourOfDay(double hour)
    {
        if (!double.IsFinite(hour)) return;
        _hours = (Day - 1) * 24.0 + Mod24(hour);
    }

    /// <summary>In-game hours a weather change takes.</summary>
    public double TransitionHours => WeatherSchedule.TransitionSeconds * HoursPerSecond;

    /// <summary>Weather now (override or schedule).</summary>
    public WeatherSample Weather => WeatherOverride is { } w
        ? new WeatherSample(w, w, 1f)
        : WeatherSchedule.Sample(Seed, _hours, TransitionHours);

    /// <summary>"14:30".</summary>
    public string ClockText
    {
        get
        {
            int minutes = (int)Math.Floor(HourOfDay * 60.0) % 1440;
            return (minutes / 60).ToString("00", CultureInfo.InvariantCulture) + ":" + (minutes % 60).ToString("00", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>"Tag 2 · 14:30 · Regen".</summary>
    public string Text => $"Tag {Day} · {ClockText} · {WeatherSchedule.Name(Weather.Current)}";

    /// <summary>Night factor 0 (day) .. 1 (deep night), from the sun height (see <see cref="SunElevation"/>).</summary>
    public double Night => Math.Clamp((0.05 - SunElevation(HourOfDay)) / 0.25, 0.0, 1.0);

    /// <summary>
    /// Sine of the sun's height over the horizon for a time of day: sunrise about 06:00, noon 12:00
    /// (high), sunset about 18:00, lowest at midnight. Range about -0.87..0.83.
    /// </summary>
    public static double SunElevation(double hourOfDay)
    {
        double a = (Mod24(hourOfDay) - 6.0) / 24.0 * Math.PI * 2.0;
        return Math.Sin(a) * 0.85 - 0.02;
    }

    public WorldClockSync ToSync() => new(_hours, _dayMinutes, Frozen, WeatherOverride, Weather.To);

    /// <summary>Takes over the authority's clock (client).</summary>
    public void Apply(WorldClockSync sync)
    {
        if (sync == null) return;
        DayMinutes = sync.DayMinutes;
        TotalHours = sync.Hours;
        Frozen = sync.Frozen;
        WeatherOverride = sync.Override;
    }

    /// <summary>Parses "HH:MM" or "H" into hours of the day; null if invalid.</summary>
    public static double? ParseClock(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text.Trim().Split(':');
        if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int h) || h < 0 || h > 24) return null;
        int m = 0;
        if (parts.Length > 1 && (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out m) || m < 0 || m > 59)) return null;
        return Mod24(h + m / 60.0);
    }

    public static double Mod24(double h)
    {
        double r = h % 24.0;
        return r < 0 ? r + 24.0 : r;
    }
}
