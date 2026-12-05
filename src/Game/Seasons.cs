using System;
using System.Collections.Generic;
using System.Globalization;

namespace ModularSandbox.Game;

// 0.19 seasons and weather level 2 (roadmap stage 50, concept 7.1). Godot-free: compiled into tools/CoreTests.
// The world calendar: four seasons of SeasonDays world days each (world_config.json "seasonDays", default 3);
// day 1 is the first day of spring. The season follows from the world clock alone (WorldClock.Season), so a
// 0.18 save starts in the season of its day count, and every process computes the same season from the same
// clock (clients get SeasonDays with the snapshot/TimeEvent). Weather level 2: the deterministic schedule of
// stage 29 now depends on the season and on the climate zone of the place (from the biome climate of the
// world generator), adds snow, and gives a forecast for tomorrow. Gameplay effects are modifiers (concept 7.1:
// "Wettereffekte sind Modifikatoren"): crop growth, births of animals, apples, hunger, walking speed, field
// work and sight.

/// <summary>Climate zone of a place: picks how the base weather of the schedule looks there.</summary>
public enum WeatherZone : byte
{
    /// <summary>Grassland and forest: the schedule as it is.</summary>
    Temperate = 0,
    /// <summary>Tundra, snow fields, high mountains: snow instead of rain (except in summer).</summary>
    Cold = 1,
    /// <summary>Steppe and desert: rain mostly stays a cloudy sky, no morning fog.</summary>
    Dry = 2,
    /// <summary>Moist forests and coasts: more rain.</summary>
    Wet = 3,
}

/// <summary>Calendar, day length and the gameplay modifiers of the four seasons.</summary>
public static class SeasonRules
{
    public const int Spring = 0, Summer = 1, Autumn = 2, Winter = 3;
    /// <summary>World days of one season in a new world and in worlds older than 0.19.</summary>
    public const int DefaultSeasonDays = 3;
    public const int MaxSeasonDays = 60;

    public static int ClampDays(int days) => Math.Clamp(days, 1, MaxSeasonDays);

    /// <summary>Season index (0 = spring) of a world day (day 1 = first day of spring).</summary>
    public static int SeasonOf(int day, int seasonDays) => EventRules.SeasonOf(day, ClampDays(seasonDays));
    /// <summary>Season index at <paramref name="totalHours"/> since day 1, 00:00.</summary>
    public static int SeasonAt(double totalHours, int seasonDays) => SeasonOf(DayOf(totalHours), seasonDays);
    public static int DayOf(double totalHours) => (int)Math.Floor(Math.Max(0, totalHours) / 24.0) + 1;
    /// <summary>Day of the season, 1..seasonDays.</summary>
    public static int DayInSeason(int day, int seasonDays) => (Math.Max(1, day) - 1) % ClampDays(seasonDays) + 1;
    /// <summary>First world day of the next season <paramref name="season"/> at or after <paramref name="day"/>.</summary>
    public static int NextStartOf(int season, int day, int seasonDays)
    {
        int n = ClampDays(seasonDays);
        int d = Math.Max(1, day);
        for (int i = 0; i < 4 * n + 1; i++, d++)
            if (SeasonOf(d, n) == ((season % 4) + 4) % 4 && DayInSeason(d, n) == 1) return d;
        return day;
    }

    public static string Key(int season) => EventRules.SeasonKeys[((season % 4) + 4) % 4];
    public static string Name(int season) => EventRules.SeasonName(season);
    /// <summary>Season index of a key or German name ("winter", "Herbst"), -1 if unknown.</summary>
    public static int Parse(string text) => EventRules.SeasonIndex((text ?? "").Trim());

    /// <summary>Position in the year 0..1 (0 = start of spring).</summary>
    public static double YearPosition(double totalHours, int seasonDays)
    {
        double year = 4.0 * ClampDays(seasonDays) * 24.0;
        double p = Math.Max(0, totalHours) % year / year;
        return p;
    }

    /// <summary>Daylight hours of each season (spring, summer, autumn, winter).</summary>
    public static readonly double[] SeasonDaylight = { 12.5, 15.0, 11.5, 9.0 };

    /// <summary>
    /// Hours of daylight: spring 12.5, summer 15, autumn 11.5, winter 9; held through most of a season and blended into
    /// the next over its last quarter (so the first day of a world has a normal 12.5-hour day).
    /// </summary>
    public static double DaylightHours(double totalHours, int seasonDays)
    {
        double p = YearPosition(totalHours, seasonDays) * 4.0;
        int s = Math.Min(3, (int)p);
        double into = p - s;
        double t = Math.Clamp((into - 0.75) / 0.25, 0, 1);
        t = t * t * (3 - 2 * t);
        return SeasonDaylight[s] + (SeasonDaylight[(s + 1) % 4] - SeasonDaylight[s]) * t;
    }

    /// <summary>
    /// The "sun time" of a clock time for a day with <paramref name="daylight"/> hours of light: sunrise
    /// (12 - daylight/2) maps to 06:00, sunset to 18:00, the night is stretched between. The sun, moon and night
    /// factor use it, so winter days are short and summer days long while the clock runs evenly.
    /// </summary>
    public static double SolarHour(double hourOfDay, double daylight)
    {
        double l = Math.Clamp(daylight, 1.0, 23.0);
        double h = WorldClock.Mod24(hourOfDay);
        double rise = 12.0 - l / 2.0, set = 12.0 + l / 2.0;
        if (h >= rise && h <= set) return 6.0 + (h - rise) / l * 12.0;
        double into = WorldClock.Mod24(h - set);
        return WorldClock.Mod24(18.0 + into / (24.0 - l) * 12.0);
    }

    // ---------------------------------------------------------------- gameplay modifiers

    /// <summary>Growth speed of crops (1 = FoodRules.GrowSeconds): spring 1, summer 1.25, autumn 0.6, winter 0 (no growth).</summary>
    public static double CropGrowth(int season) => (((season % 4) + 4) % 4) switch { Summer => 1.25, Autumn => 0.6, Winter => 0.0, _ => 1.0 };
    /// <summary>Speed of births in herds: spring 1 (the breeding season), summer 0.75, autumn 0.4, winter 0.</summary>
    public static double HerdBirth(int season) => (((season % 4) + 4) % 4) switch { Summer => 0.75, Autumn => 0.4, Winter => 0.0, _ => 1.0 };
    /// <summary>Apples per picked tree: more in autumn, few in winter.</summary>
    public static int Apples(int season, int normal) => (((season % 4) + 4) % 4) switch { Autumn => normal + 1, Winter => Math.Max(1, normal / 3), _ => normal };
    /// <summary>Hunger speed of workers: winter 1.3 (the cold costs food), else 1.</summary>
    public static double Hunger(int season) => ((season % 4) + 4) % 4 == Winter ? 1.3 : 1.0;

    /// <summary>
    /// Snow on the ground 0..1: grows over the first third of winter, stays, and melts in the first sixth of
    /// spring; snowfall right now adds a little (visuals and the walking speed).
    /// </summary>
    public static double SnowCover(double totalHours, int seasonDays, bool snowing = false)
    {
        int n = ClampDays(seasonDays);
        double seasonHours = n * 24.0;
        double inYear = YearPosition(totalHours, n) * 4.0 * seasonHours;
        int season = (int)(inYear / seasonHours) % 4;
        double into = (inYear - season * seasonHours) / seasonHours; // 0..1 in the season
        double cover = season switch
        {
            Winter => Math.Clamp(into / 0.33, 0, 1),
            Spring => 1.0 - Math.Clamp(into / 0.16, 0, 1),
            _ => 0.0,
        };
        if (season == Spring && totalHours < seasonHours) cover = 0; // the very first spring of a world starts green
        if (snowing) cover = Math.Max(cover, 0.35);
        return cover;
    }

    /// <summary>German tooltip of the season display.</summary>
    public static string Tooltip(int season, int day, int seasonDays)
    {
        int n = ClampDays(seasonDays);
        int left = n - DayInSeason(day, n);
        string next = Name(season + 1);
        string effects = (((season % 4) + 4) % 4) switch
        {
            Summer => "Lange Tage, Felder wachsen schneller, öfter Gewitter.",
            Autumn => "Felder wachsen langsamer, mehr Äpfel, viel Regen und Nebel.",
            Winter => "Kurze Tage, Schnee bremst, Felder wachsen nicht, kaum Äpfel, keine Jungtiere, Arbeiter brauchen mehr Essen.",
            _ => "Felder wachsen normal, Tiere bekommen Junge, Regenschauer.",
        };
        string rest = left <= 0 ? $"Morgen beginnt der {next}." : $"Noch {left} {(left == 1 ? "Tag" : "Tage")} bis {next}.";
        return $"{Name(season)}: {effects}\n{rest}";
    }

    /// <summary>Climate zone from the generator's temperature and moisture (0..1) at a place above water.</summary>
    public static WeatherZone ZoneOf(float temperature, float moisture)
    {
        if (temperature < 0.3f) return WeatherZone.Cold;
        if (temperature > 0.55f && moisture < 0.45f) return WeatherZone.Dry;
        if (moisture > 0.68f) return WeatherZone.Wet;
        return WeatherZone.Temperate;
    }

    public static string ZoneName(WeatherZone z) => z switch
    {
        WeatherZone.Cold => "kalt",
        WeatherZone.Dry => "trocken",
        WeatherZone.Wet => "feucht",
        _ => "gemäßigt",
    };
}

/// <summary>Weather modifiers of gameplay (level 2). All factors are 1 for clear weather.</summary>
public static class WeatherEffects
{
    /// <summary>Walking speed of units: snow on the ground or falling 0.85, mud in rain 0.9, else 1.</summary>
    public static double Move(WeatherKind now, double snowCover)
    {
        if (now == WeatherKind.Snow || snowCover > 0.5) return 0.85;
        if (now is WeatherKind.Rain or WeatherKind.Storm) return 0.9;
        return 1.0;
    }

    /// <summary>Field work (sowing, harvesting, tending): stops in a thunderstorm.</summary>
    public static bool FieldWorkStops(WeatherKind now) => now == WeatherKind.Storm;
    /// <summary>Time factor of field work: rain and snow 1.3 (slower), else 1.</summary>
    public static double FieldWorkTime(WeatherKind now) => now is WeatherKind.Rain or WeatherKind.Snow ? 1.3 : 1.0;
    /// <summary>Sight (tower range, enemy aggro): fog −30 % (concept 7.1), heavy snow −15 %.</summary>
    public static double Sight(WeatherKind now) => now switch { WeatherKind.Fog => 0.7, WeatherKind.Snow => 0.85, WeatherKind.Storm => 0.9, _ => 1.0 };

    /// <summary>Game seconds between lightning strikes near a player or town centre during a thunderstorm.</summary>
    public const double LightningMin = 25, LightningMax = 50;
    /// <summary>Share of a tree's wood a strike destroys (a weak tree falls).</summary>
    public const double LightningDamage = 0.5;
    /// <summary>A strike hits a tree within this distance of a player or town centre.</summary>
    public const double LightningRange = 45;
}

/// <summary>Climate zones by place, cached per cell of <see cref="CellSize"/> metres (the climate changes slowly).</summary>
public sealed class WeatherZoneMap
{
    public const int CellSize = 256;
    const int CacheLimit = 8192;

    readonly Func<double, double, WeatherZone> _zoneAt;
    readonly Dictionary<long, WeatherZone> _cache = new();

    public WeatherZoneMap(Func<double, double, WeatherZone> zoneAt) => _zoneAt = zoneAt;

    /// <summary>From the world generator: temperature and moisture of the cell centre; water is temperate.</summary>
    public static WeatherZoneMap FromGenerator(ModularSandbox.World.WorldGenerator gen) => gen == null ? null : new WeatherZoneMap((x, z) =>
    {
        float h = gen.Height(x, z);
        if (h < -0.4f) return WeatherZone.Temperate;
        gen.Climate(x, z, h, out float t, out float m);
        return SeasonRules.ZoneOf(t, m);
    });

    public WeatherZone At(double x, double z)
    {
        if (!double.IsFinite(x) || !double.IsFinite(z)) return WeatherZone.Temperate;
        long cx = (long)Math.Floor(x / CellSize), cz = (long)Math.Floor(z / CellSize);
        long key = (cx << 32) ^ (cz & 0xFFFFFFFFL);
        if (_cache.TryGetValue(key, out var zone)) return zone;
        if (_cache.Count >= CacheLimit) _cache.Clear();
        zone = _zoneAt((cx + 0.5) * CellSize, (cz + 0.5) * CellSize);
        _cache[key] = zone;
        return zone;
    }
}

/// <summary>Short German texts of the forecast ("Vorhersage: morgen Regen").</summary>
public static class Forecasts
{
    public static string Word(WeatherKind kind) => kind switch
    {
        WeatherKind.Clear => "klar",
        WeatherKind.Cloudy => "bewölkt",
        _ => WeatherSchedule.Name(kind),
    };

    public static string Text(WeatherKind tomorrow) => "Vorhersage: morgen " + Word(tomorrow);

    public static string Line(WeatherKind kind) => kind.ToString().ToLower(CultureInfo.InvariantCulture);
}
