using System;
using System.Globalization;

namespace Gnomeworks.Game;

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
    /// <summary>0.19: snowfall (winter, cold zones).</summary>
    Snow = 5,
}

/// <summary>How strongly each optical effect is active (0..1); blended between two states during a transition.</summary>
public readonly record struct WeatherMix(float Clouds, float Fog, float Rain, float Storm, float Snow = 0f)
{
    public static WeatherMix Of(WeatherKind kind) => kind switch
    {
        WeatherKind.Cloudy => new WeatherMix(0.7f, 0.08f, 0f, 0f),
        WeatherKind.Fog => new WeatherMix(0.45f, 1f, 0f, 0f),
        WeatherKind.Rain => new WeatherMix(0.85f, 0.3f, 0.75f, 0f),
        WeatherKind.Storm => new WeatherMix(1f, 0.38f, 1f, 1f),
        WeatherKind.Snow => new WeatherMix(0.8f, 0.4f, 0f, 0f, 1f),
        _ => new WeatherMix(0f, 0f, 0f, 0f),
    };

    public static WeatherMix Lerp(WeatherMix a, WeatherMix b, float t) => new(
        a.Clouds + (b.Clouds - a.Clouds) * t,
        a.Fog + (b.Fog - a.Fog) * t,
        a.Rain + (b.Rain - a.Rain) * t,
        a.Storm + (b.Storm - a.Storm) * t,
        a.Snow + (b.Snow - a.Snow) * t);

    /// <summary>
    /// 0.31: a gradual change from <paramref name="a"/> to <paramref name="b"/> (t 0..1 over the transition): the effects
    /// do not move together. Coming weather: clouds and fog gather first, then rain and snow start, the storm (wind,
    /// thunder, lightning) comes last. Going weather: the storm calms first, then the rain stops, the clouds clear last.
    /// </summary>
    public static WeatherMix Ramp(WeatherMix a, WeatherMix b, float t)
    {
        static float Ch(float from, float to, float t, float riseStart, float riseEnd, float fallStart, float fallEnd)
        {
            bool rising = to >= from;
            float s0 = rising ? riseStart : fallStart, s1 = rising ? riseEnd : fallEnd;
            float k = Math.Clamp((t - s0) / (s1 - s0), 0f, 1f);
            k = k * k * (3f - 2f * k);
            return from + (to - from) * k;
        }
        t = Math.Clamp(t, 0f, 1f);
        return new WeatherMix(
            Ch(a.Clouds, b.Clouds, t, 0f, 0.55f, 0.45f, 1f),
            Ch(a.Fog, b.Fog, t, 0.05f, 0.65f, 0.3f, 1f),
            Ch(a.Rain, b.Rain, t, 0.3f, 0.85f, 0.15f, 0.7f),
            Ch(a.Storm, b.Storm, t, 0.5f, 1f, 0f, 0.5f),
            Ch(a.Snow, b.Snow, t, 0.3f, 0.85f, 0.15f, 0.7f));
    }

    /// <summary>
    /// 0.33: the weather this mix looks like (HUD texts and icon during a change): a thunderstorm only from storm
    /// strength <see cref="StormShownFrom"/> on (when lightning can strike), then snow, rain, fog, clouds. The pure
    /// states give themselves.
    /// </summary>
    public WeatherKind Visible() => Storm >= StormShownFrom ? WeatherKind.Storm
        : Snow >= 0.5f ? WeatherKind.Snow
        : Rain >= 0.4f ? WeatherKind.Rain
        : Fog >= 0.6f ? WeatherKind.Fog
        : Clouds >= 0.35f ? WeatherKind.Cloudy
        : WeatherKind.Clear;

    /// <summary>0.33: storm strength from which the sky counts as a thunderstorm (= GameAuthority.LightningFromStorm).</summary>
    public const float StormShownFrom = 0.7f;
}

/// <summary>Weather at one moment: blending from <see cref="From"/> to <see cref="To"/> (Blend 0..1, smoothed).</summary>
public readonly record struct WeatherSample(WeatherKind From, WeatherKind To, float Blend)
{
    /// <summary>The state that dominates right now (gameplay modifiers; texts use <see cref="Shown"/>).</summary>
    public WeatherKind Current => Blend >= 0.5f ? To : From;
    /// <summary>
    /// 0.33: the weather the player sees right now: during a change what the staged mix looks like (a coming storm is
    /// "Bewölkt", then "Regen", and "Gewitter" only when it is there), else the state itself.
    /// </summary>
    public WeatherKind Shown => InTransition ? Mix.Visible() : To;
    /// <summary>0.33: the change still on its way (the target differs from what is seen), else null.</summary>
    public WeatherKind? Coming => InTransition && Shown != To ? To : null;
    public bool InTransition => From != To && Blend < 1f;
    public WeatherMix Mix => From == To ? WeatherMix.Of(To) : WeatherMix.Ramp(WeatherMix.Of(From), WeatherMix.Of(To), Raw); // 0.31: staged ramp
    /// <summary>0.31: the transition's progress 0..1 before smoothing (the staged ramp smooths each effect itself).</summary>
    public float Raw => Blend <= 0f ? 0f : Blend >= 1f ? 1f : InverseSmooth(Blend);

    static float InverseSmooth(float y) => 0.5f - (float)Math.Sin(Math.Asin(1.0 - 2.0 * y) / 3.0); // inverse of 3t² − 2t³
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
    /// <summary>Real seconds a change of weather takes (0.31: 90, was 45 – thunderstorms came too suddenly).</summary>
    public const double TransitionSeconds = 90.0;
    /// <summary>0.42: share (percent) of the rolled rain and thunderstorm slots that really rain (players: rain far too often).</summary>
    public const int RainKeepPercent = 30;

    /// <summary>The state of slot <paramref name="slot"/> (weights: clear 42, cloudy 26, fog 10, rain 16, storm 6; fog only in the morning).</summary>
    public static WeatherKind StateOf(int seed, long slot) => StateOf(seed, slot, SeasonRules.Spring, WeatherZone.Temperate);

    // 0.19: upper bounds of clear, cloudy, fog, rain per season (rest: storm). Spring = the plan of stage 29.
    static readonly int[][] SeasonWeights =
    {
        new[] { 42, 68, 78, 94 }, // spring
        new[] { 52, 72, 76, 88 }, // summer: sunny, more thunderstorms
        new[] { 30, 58, 76, 95 }, // autumn: clouds, fog, rain
        new[] { 32, 60, 74, 96 }, // winter: rain falls as snow
    };

    /// <summary>
    /// 0.19: the state of a slot in a season and climate zone. Same roll as stage 29 (spring in a temperate zone
    /// gives exactly the old plan); the season moves the weights, a temperate winter turns rain and storms into snow, and the
    /// zone changes the result: cold = always snow, dry = rain mostly stays clouds and no fog, wet = more rain, desert = no rain.
    /// </summary>
    public static WeatherKind StateOf(int seed, long slot, int season, WeatherZone zone)
    {
        ulong h = Mix64(unchecked((ulong)(uint)seed * 0x9E3779B97F4A7C15UL ^ (ulong)slot * 0xD1B54A32D192ED03UL ^ 0x5A17EA7EUL));
        int roll = (int)(h % 100UL);
        int roll2 = (int)((h >> 40) % 100UL);
        season = ((season % 4) + 4) % 4;
        var w = SeasonWeights[season];
        var kind = roll < w[0] ? WeatherKind.Clear
            : roll < w[1] ? WeatherKind.Cloudy
            : roll < w[2] ? WeatherKind.Fog
            : roll < w[3] ? WeatherKind.Rain
            : WeatherKind.Storm;
        if (kind == WeatherKind.Fog)
        {
            // Fog forms in the early hours; later in the day the same roll gives clouds.
            double startHour = WorldClock.Mod24(slot * SlotHours);
            if (startHour < 3.0 || startHour >= 10.0) kind = WeatherKind.Cloudy;
        }
        bool snowy = zone == WeatherZone.Cold || (season == SeasonRules.Winter && zone == WeatherZone.Temperate);
        if (snowy && kind is WeatherKind.Rain or WeatherKind.Storm) kind = WeatherKind.Snow;
        switch (zone)
        {
            case WeatherZone.Dry:
                if (kind == WeatherKind.Rain && roll2 < 70) kind = WeatherKind.Cloudy;
                else if (kind == WeatherKind.Fog) kind = WeatherKind.Clear;
                break;
            case WeatherZone.Wet:
                if (kind == WeatherKind.Cloudy && roll2 < 40) kind = WeatherKind.Rain;
                break;
            case WeatherZone.Desert:
                kind = kind is WeatherKind.Storm or WeatherKind.Rain && roll2 < 35 ? WeatherKind.Cloudy : WeatherKind.Clear;
                break;
        }
        // 0.42: rain (and thunderstorms) only in RainKeepPercent of the slots that rolled it; the rest stay cloudy.
        if (kind is WeatherKind.Rain or WeatherKind.Storm && (int)(Mix64(h ^ 0x7A1D5EEDUL) % 100UL) >= RainKeepPercent)
            kind = WeatherKind.Cloudy;
        return kind;
    }

    /// <summary>0.19: state of a slot with its season from the calendar.</summary>
    public static WeatherKind StateAt(int seed, long slot, int seasonDays, WeatherZone zone) =>
        StateOf(seed, slot, SeasonRules.SeasonAt(slot * SlotHours, seasonDays), zone);

    /// <summary>0.19: weather at <paramref name="totalHours"/> in a zone, with the seasons of <paramref name="seasonDays"/>.</summary>
    public static WeatherSample Sample(int seed, double totalHours, double transitionHours, int seasonDays, WeatherZone zone)
    {
        long slot = SlotAt(totalHours);
        var to = StateAt(seed, slot, seasonDays, zone);
        var from = StateAt(seed, slot - 1, seasonDays, zone);
        return Blend(from, to, totalHours - slot * SlotHours, transitionHours);
    }

    /// <summary>
    /// 0.19 forecast: the weather of the daytime (06:00–18:00) of world day <paramref name="day"/>: a thunderstorm,
    /// snow or rain in any of its slots wins, then fog, then clouds (two slots or more), else clear.
    /// </summary>
    public static WeatherKind Forecast(int seed, int day, int seasonDays, WeatherZone zone)
    {
        long first = SlotAt((Math.Max(1, day) - 1) * 24.0 + 6.0);
        int cloudy = 0;
        bool storm = false, snow = false, rain = false, fog = false;
        for (long s = first; s < first + 4; s++)
        {
            switch (StateAt(seed, s, seasonDays, zone))
            {
                case WeatherKind.Storm: storm = true; break;
                case WeatherKind.Snow: snow = true; break;
                case WeatherKind.Rain: rain = true; break;
                case WeatherKind.Fog: fog = true; break;
                case WeatherKind.Cloudy: cloudy++; break;
            }
        }
        return storm ? WeatherKind.Storm : snow ? WeatherKind.Snow : rain ? WeatherKind.Rain : fog ? WeatherKind.Fog
            : cloudy >= 2 ? WeatherKind.Cloudy : WeatherKind.Clear;
    }

    public static long SlotAt(double totalHours) => (long)Math.Floor(totalHours / SlotHours);

    /// <summary>Weather at <paramref name="totalHours"/>; <paramref name="transitionHours"/> = in-game hours of a change.</summary>
    public static WeatherSample Sample(int seed, double totalHours, double transitionHours)
    {
        long slot = SlotAt(totalHours);
        var to = StateOf(seed, slot);
        var from = StateOf(seed, slot - 1);
        return Blend(from, to, totalHours - slot * SlotHours, transitionHours);
    }

    static WeatherSample Blend(WeatherKind from, WeatherKind to, double into, double transitionHours)
    {
        if (from == to) return new WeatherSample(to, to, 1f);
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

    /// <summary>German name ("Klar", "Bewölkt", "Nebel", "Regen", "Gewitter", "Schnee").</summary>
    public static string Name(WeatherKind kind) => kind switch
    {
        WeatherKind.Snow => "Schnee",
        WeatherKind.Cloudy => "Bewölkt",
        WeatherKind.Fog => "Nebel",
        WeatherKind.Rain => "Regen",
        WeatherKind.Storm => "Gewitter",
        _ => "Klar",
    };

    /// <summary>
    /// 0.33: German text of what is seen, with the change on its way: "Bewölkt – Gewitter zieht auf", "Regen – klart auf",
    /// "Nebel – lichtet sich"; without a change just the name ("Gewitter").
    /// </summary>
    public static string Describe(WeatherSample sample)
    {
        var shown = sample.Shown;
        return sample.Coming is { } to ? Name(shown) + " – " + Trend(shown, to) : Name(shown);
    }

    /// <summary>0.33: how the weather changes from what is seen to the target ("Gewitter zieht auf", "klart auf", "lässt nach").</summary>
    public static string Trend(WeatherKind shown, WeatherKind to)
    {
        if (Severity(to) < Severity(shown))
            return to == WeatherKind.Clear ? "klart auf" : shown == WeatherKind.Fog ? "lichtet sich" : "lässt nach";
        return to == WeatherKind.Cloudy ? "Wolken ziehen auf" : Name(to) + " zieht auf";
    }

    static int Severity(WeatherKind k) => k switch
    {
        WeatherKind.Cloudy => 1,
        WeatherKind.Fog => 2,
        WeatherKind.Rain or WeatherKind.Snow => 3,
        WeatherKind.Storm => 4,
        _ => 0,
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
            case "snow": case "schnee": return WeatherKind.Snow;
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
/// <param name="SeasonDays">0.19: world days of one season (the world's calendar; 0 = default).</param>
/// <param name="Season">0.19: the authority's season index (for checks; clients compute the same from the clock).</param>
/// <param name="Forecast">0.19: the authority's forecast for tomorrow in the temperate zone (for checks).</param>
/// <param name="RampFrom">0.31: a forced weather (event storm) or its end is ramping in from this state; null = no ramp.</param>
/// <param name="RampSeconds">0.31: real seconds of that ramp done (clients go on counting).</param>
public sealed record WorldClockSync(double Hours, double DayMinutes, bool Frozen, WeatherKind? Override, WeatherKind Weather,
    int SeasonDays = SeasonRules.DefaultSeasonDays, int Season = 0, WeatherKind Forecast = WeatherKind.Clear,
    WeatherKind? RampFrom = null, double RampSeconds = 0);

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
    WeatherKind? _override;
    /// <summary>Forced weather; null = deterministic schedule. Setting it switches at once (debug, tests); events use <see cref="ChangeWeather"/>.</summary>
    public WeatherKind? WeatherOverride
    {
        get => _override;
        set
        {
            _override = value;
            RampFrom = null;
        }
    }

    /// <summary>0.31: a forced weather or its end ramps in from this state (null = no ramp).</summary>
    public WeatherKind? RampFrom { get; private set; }
    /// <summary>0.31: real seconds of the ramp done (counts even while the clock is frozen).</summary>
    public double RampSeconds { get; private set; }
    /// <summary>0.31: real seconds a forced weather takes to come or go (like a scheduled change).</summary>
    public static double RampDuration => WeatherSchedule.TransitionSeconds;
    /// <summary>0.31: progress 0..1 of the ramp (1 = none running).</summary>
    public float RampProgress => RampFrom == null ? 1f : (float)Math.Clamp(RampSeconds / RampDuration, 0.0, 1.0);

    /// <summary>
    /// 0.31: forces a weather (or with null returns to the schedule) gradually: the weather blends from what is shown
    /// now over <see cref="RampDuration"/> real seconds (clouds first, the storm last), like a scheduled change.
    /// </summary>
    public void ChangeWeather(WeatherKind? kind)
    {
        var now = Weather;
        var from = now.InTransition ? now.Current : now.To;
        _override = kind;
        RampFrom = from;
        RampSeconds = 0;
        if (WeatherIn(WeatherZone.Temperate).To == from) RampFrom = null; // nothing changes
    }

    int _seasonDays = SeasonRules.DefaultSeasonDays;
    /// <summary>0.19: world days of one season (world_config.json "seasonDays"; synced to clients).</summary>
    public int SeasonDays
    {
        get => _seasonDays;
        set => _seasonDays = value <= 0 ? SeasonRules.DefaultSeasonDays : SeasonRules.ClampDays(value);
    }
    /// <summary>0.19: climate zones of the world (regional weather); null = everywhere temperate.</summary>
    public WeatherZoneMap Zones { get; set; }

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
        if (!(seconds > 0) || !double.IsFinite(seconds)) return;
        if (RampFrom != null && (RampSeconds += seconds) >= RampDuration) RampFrom = null; // 0.31: real time, also while frozen
        if (Frozen) return;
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

    /// <summary>Weather now (override or schedule) in the temperate "home" climate (HUD default, events, checks).</summary>
    public WeatherSample Weather => WeatherIn(WeatherZone.Temperate);

    /// <summary>0.19: weather now in a climate zone (override or seasonal schedule).</summary>
    public WeatherSample WeatherIn(WeatherZone zone)
    {
        var sample = _override is { } w ? new WeatherSample(w, w, 1f) : WeatherSchedule.Sample(Seed, _hours, TransitionHours, _seasonDays, zone);
        // 0.31: an event weather (or its end) ramps in like a scheduled change.
        if (RampFrom is { } from && from != sample.To && RampSeconds < RampDuration)
        {
            float t = (float)Math.Clamp(RampSeconds / RampDuration, 0.0, 1.0);
            return new WeatherSample(from, sample.To, t * t * (3f - 2f * t));
        }
        return sample;
    }

    /// <summary>0.19: climate zone of a place (temperate without a zone map).</summary>
    public WeatherZone ZoneAt(double x, double z) => Zones?.At(x, z) ?? WeatherZone.Temperate;
    /// <summary>0.19: weather now at a place (regional weather).</summary>
    public WeatherSample WeatherAt(double x, double z) => WeatherIn(ZoneAt(x, z));
    /// <summary>0.19: forecast for tomorrow in a zone (the schedule; a forced weather is not foreseen).</summary>
    public WeatherKind ForecastIn(WeatherZone zone) => WeatherSchedule.Forecast(Seed, Day + 1, _seasonDays, zone);
    public WeatherKind Forecast => ForecastIn(WeatherZone.Temperate);

    /// <summary>0.19: season index now (0 spring .. 3 winter).</summary>
    public int Season => SeasonRules.SeasonOf(Day, _seasonDays);
    /// <summary>0.19: hours of daylight today (9 in winter .. 15 in summer).</summary>
    public double DaylightHours => SeasonRules.DaylightHours(_hours, _seasonDays);
    /// <summary>0.19: sun time of the clock time (sunrise = 06:00, sunset = 18:00 whatever the day length).</summary>
    public double SolarHour => SeasonRules.SolarHour(HourOfDay, DaylightHours);
    /// <summary>0.19: snow on the ground 0..1 (season; falling snow in the temperate zone adds).</summary>
    public double SnowCover => SeasonRules.SnowCover(_hours, _seasonDays, Weather.Current == WeatherKind.Snow);

    /// <summary>0.19 debug/tests: jumps to the first day of a season (the next one at or after today), keeping the time of day.</summary>
    public void JumpToSeason(int season)
    {
        if (Season == ((season % 4) + 4) % 4) return;
        int day = SeasonRules.NextStartOf(season, Day, _seasonDays);
        _hours = (day - 1) * 24.0 + HourOfDay;
    }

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
    public string Text => $"Tag {Day} · {ClockText} · {WeatherSchedule.Describe(Weather)}"; // 0.33: what is seen, with a coming change

    /// <summary>Night factor 0 (day) .. 1 (deep night), from the sun height (see <see cref="SunElevation"/>).</summary>
    public double Night => Math.Clamp((0.05 - SunElevation(SolarHour)) / 0.25, 0.0, 1.0); // 0.19: short winter days

    /// <summary>
    /// Sine of the sun's height over the horizon for a time of day: sunrise about 06:00, noon 12:00
    /// (high), sunset about 18:00, lowest at midnight. Range about -0.87..0.83.
    /// </summary>
    public static double SunElevation(double hourOfDay)
    {
        double a = (Mod24(hourOfDay) - 6.0) / 24.0 * Math.PI * 2.0;
        return Math.Sin(a) * 0.85 - 0.02;
    }

    public WorldClockSync ToSync() => new(_hours, _dayMinutes, Frozen, WeatherOverride, Weather.To, _seasonDays, Season, Forecast, RampFrom, RampSeconds);

    /// <summary>Takes over the authority's clock (client).</summary>
    public void Apply(WorldClockSync sync)
    {
        if (sync == null) return;
        DayMinutes = sync.DayMinutes;
        TotalHours = sync.Hours;
        Frozen = sync.Frozen;
        WeatherOverride = sync.Override;
        RampFrom = sync.RampFrom; // 0.31: the ramp of an event weather (null = none)
        RampSeconds = Math.Max(0, sync.RampSeconds);
        SeasonDays = sync.SeasonDays; // 0.19 (0 = default)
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
