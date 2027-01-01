using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Gnomeworks.Game;

// 0.17 event system and event chains (roadmap stage 43, concept 12.3). Godot-free: the event definitions of
// data/events.json (moddable like the other data files: mods add or replace entries by id), the pure rules
// (conditions, seasons, weighted choice, costs, texts) and the saved state (WorldEventStore,
// entities/worldevents.json). The authority runs them in GameAuthority.WorldEvents.cs.
//
// An event has trigger conditions (day, age, season, weather, night, population, stock), a weight, a chance
// and a cooldown; random events are rolled every CheckSeconds, follow-up events ("next") are scheduled with a
// delay and fire when their own conditions hold (a chain: wolf tracks -> attack -> reward). Effects reuse the
// existing systems: enemies (wolves, bandits), the weather override, the village stock, a worker buff through
// the modifier pipeline, new workers, a cave entrance shown on the map. Some events ask the team: 2–3 choices
// with an optional stock cost and their own effects and follow-ups; the first answer counts, after
// ChoiceSeconds the default choice is taken.

/// <summary>A stock condition: the team's stockpile holds at least Min and at most Max of Item (village.food = Nahrung points).</summary>
public sealed class EventStockCondition
{
    public string Item { get; set; }
    public int? Min { get; set; }
    public int? Max { get; set; }
}

/// <summary>Trigger conditions of an event; every given part must hold (missing = any).</summary>
public sealed class EventConditionDef
{
    /// <summary>World day (WorldClock.Day, from 1).</summary>
    public int? MinDay { get; set; }
    public int? MaxDay { get; set; }
    /// <summary>Age index of the team (0 = first age).</summary>
    public int? MinAge { get; set; }
    public int? MaxAge { get; set; }
    /// <summary>Season keys (spring, summer, autumn, winter).</summary>
    public List<string> Seasons { get; set; }
    /// <summary>Weather keys (clear, cloudy, fog, rain, storm).</summary>
    public List<string> Weather { get; set; }
    /// <summary>True = only at night, false = only by day.</summary>
    public bool? Night { get; set; }
    /// <summary>Workers of the team.</summary>
    public int? MinPopulation { get; set; }
    public int? MaxPopulation { get; set; }
    public List<EventStockCondition> Stock { get; set; }
    /// <summary>Follow-ups: every enemy spawned by the chain so far is gone (killed or fled).</summary>
    public bool EnemiesCleared { get; set; }
}

/// <summary>
/// One effect: "spawn" (Enemy, Count, Distance from the town centre; bandits raid at once), "weather" (Weather for
/// Seconds), "stock" (Item, Amount ±, or Percent of the stock, e.g. -0.25), "buff" (Keys of the modifier pipeline,
/// Percent, Seconds, Label), "workers" (Count new workers at the town centre), "revealCave" (the clan learns of the
/// nearest cave it has not found; its chest holds more).
/// </summary>
public sealed class EventEffectDef
{
    public string Type { get; set; }
    public string Enemy { get; set; }
    public int Count { get; set; }
    public double Distance { get; set; } = 45;
    public string Weather { get; set; }
    public double Seconds { get; set; }
    public string Item { get; set; }
    public int Amount { get; set; }
    public double Percent { get; set; }
    public List<string> Keys { get; set; }
    public string Label { get; set; }
    /// <summary>0.36 "harvest": the foods the workers produce, one of them in the stockpile is picked.</summary>
    public List<string> Items { get; set; }
}

/// <summary>A follow-up event: after DelaySeconds (with Chance) Event fires once its conditions hold; dropped after ExpireSeconds more (0 = EventData.FollowUpExpireSeconds).</summary>
public sealed class EventFollowUp
{
    public string Event { get; set; }
    public double DelaySeconds { get; set; }
    public double Chance { get; set; } = 1;
    public double ExpireSeconds { get; set; }
}

/// <summary>A stock cost of a choice.</summary>
public sealed class EventCost
{
    public string Item { get; set; }
    public int Amount { get; set; }
}

/// <summary>One answer of an event that asks the team: German text, stock cost, effects, follow-ups, result text.</summary>
public sealed class EventChoiceDef
{
    public string Text { get; set; }
    public List<EventCost> Cost { get; set; } = new();
    public List<EventEffectDef> Effects { get; set; } = new();
    public List<EventFollowUp> Next { get; set; } = new();
    public string Result { get; set; }
}

/// <summary>An event of data/events.json.</summary>
public sealed class EventDef
{
    public string Id { get; set; }
    public string Title { get; set; }
    public string Text { get; set; }
    /// <summary>Rolled by chance (false = only as a follow-up or by debug command).</summary>
    public bool Random { get; set; }
    public double Weight { get; set; } = 1;
    /// <summary>Chance once picked (0..1).</summary>
    public double Chance { get; set; } = 1;
    /// <summary>World seconds before this event can be rolled again.</summary>
    public double CooldownSeconds { get; set; } = 1800;
    public EventConditionDef Conditions { get; set; } = new();
    public List<EventEffectDef> Effects { get; set; } = new();
    /// <summary>2–3 answers (empty = no question).</summary>
    public List<EventChoiceDef> Choices { get; set; } = new();
    /// <summary>Answer taken when nobody decides in time (-1 = the last one).</summary>
    public int DefaultChoice { get; set; } = -1;
    /// <summary>Follow-ups of an event without choices (choices have their own).</summary>
    public List<EventFollowUp> Next { get; set; } = new();
}

/// <summary>Content of data/events.json.</summary>
public sealed class EventData
{
    /// <summary>World seconds between two rolls for a random event.</summary>
    public double CheckSeconds { get; set; } = 120;
    /// <summary>Chance of a random event per roll (scaled with Intensity).</summary>
    public double BaseChance { get; set; } = 0.35;
    /// <summary>A new world has no random event before this many world seconds.</summary>
    public double FirstRollSeconds { get; set; } = 600;
    /// <summary>Entries kept in the event log (open questions are never dropped).</summary>
    public int LogSize { get; set; } = 30;
    /// <summary>Seconds the team has to answer; then the default answer is taken.</summary>
    public double ChoiceSeconds { get; set; } = 180;
    /// <summary>Default time a due follow-up waits for its conditions before it is dropped.</summary>
    public double FollowUpExpireSeconds { get; set; } = 900;
    public List<EventDef> Events { get; set; } = new();
}

/// <summary>data/events.json; built-in defaults (no events) until a file is loaded.</summary>
public static class EventDatabase
{
    public static readonly string[] EffectTypes = { "spawn", "weather", "stock", "buff", "workers", "revealCave", "harvest" }; // 0.36: harvest

    static EventData _data = new();
    static Dictionary<string, EventDef> _byId = new(StringComparer.Ordinal);

    public static EventData Data => _data;
    public static IReadOnlyList<EventDef> All => _data.Events;
    public static List<string> Warnings { get; } = new();

    public static EventDef Get(string id) => id != null && _byId.TryGetValue(id, out var d) ? d : null;

    /// <summary>Replaces the data with an events.json document (JSON with comments); broken entries are skipped with a warning.</summary>
    public static void LoadFromJson(string json)
    {
        Warnings.Clear();
        var read = JsonSerializer.Deserialize<EventData>(GameJson.StripBom(json), GameJson.Read) ?? new EventData();
        read.Events ??= new List<EventDef>();
        read.CheckSeconds = Math.Max(5, read.CheckSeconds);
        read.BaseChance = Math.Clamp(read.BaseChance, 0, 1);
        read.LogSize = Math.Clamp(read.LogSize, 5, 200);
        read.ChoiceSeconds = Math.Max(10, read.ChoiceSeconds);
        read.FollowUpExpireSeconds = Math.Max(10, read.FollowUpExpireSeconds);
        var list = new List<EventDef>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in read.Events)
        {
            if (e == null || string.IsNullOrWhiteSpace(e.Id))
            {
                Warnings.Add("event without id skipped");
                continue;
            }
            if (!ids.Add(e.Id))
            {
                Warnings.Add($"{e.Id}: duplicate id, later entry skipped");
                continue;
            }
            e.Title ??= e.Id;
            e.Text ??= "";
            e.Conditions ??= new EventConditionDef();
            e.Effects = (e.Effects ?? new List<EventEffectDef>()).Where(x => x != null).ToList();
            e.Choices = (e.Choices ?? new List<EventChoiceDef>()).Where(x => x != null).ToList();
            e.Next = (e.Next ?? new List<EventFollowUp>()).Where(x => x != null).ToList();
            e.Weight = Math.Max(0, e.Weight);
            e.Chance = Math.Clamp(e.Chance, 0, 1);
            e.CooldownSeconds = Math.Max(0, e.CooldownSeconds);
            foreach (var c in e.Choices)
            {
                c.Text ??= "";
                c.Cost = (c.Cost ?? new List<EventCost>()).Where(x => x != null && x.Amount > 0).ToList();
                c.Effects = (c.Effects ?? new List<EventEffectDef>()).Where(x => x != null).ToList();
                c.Next = (c.Next ?? new List<EventFollowUp>()).Where(x => x != null).ToList();
            }
            if (e.Choices.Count == 1 || e.Choices.Count > 3) Warnings.Add($"{e.Id}: {e.Choices.Count} choices (2–3 expected)");
            list.Add(e);
        }
        read.Events = list;
        _data = read;
        _byId = list.ToDictionary(e => e.Id, StringComparer.Ordinal);
        // References: follow-ups, effect types, items, enemies, weather and seasons.
        foreach (var e in list)
        {
            foreach (var f in e.Next.Concat(e.Choices.SelectMany(c => c.Next)))
                if (Get(f.Event) == null) Warnings.Add($"{e.Id}: follow-up \"{f.Event}\" unknown");
            foreach (var x in e.Effects.Concat(e.Choices.SelectMany(c => c.Effects)))
            {
                if (!EffectTypes.Contains(x.Type)) Warnings.Add($"{e.Id}: effect type \"{x.Type}\" unknown");
                if (x.Type == "weather" && WeatherSchedule.Parse(x.Weather) == null) Warnings.Add($"{e.Id}: weather \"{x.Weather}\" unknown");
            }
            foreach (var s in e.Conditions.Seasons ?? new List<string>())
                if (EventRules.SeasonIndex(s) < 0) Warnings.Add($"{e.Id}: season \"{s}\" unknown");
            foreach (var w in e.Conditions.Weather ?? new List<string>())
                if (WeatherSchedule.Parse(w) == null) Warnings.Add($"{e.Id}: weather \"{w}\" unknown");
        }
    }

    /// <summary>Item and enemy references (needs ItemDatabase/EnemyDatabase loaded; data tests).</summary>
    public static List<string> CheckReferences()
    {
        var w = new List<string>();
        bool Known(string item) => item == VillageRules.Food || item == VillageRules.Water || ItemDatabase.Get(item) != null;
        foreach (var e in All)
        {
            foreach (var x in e.Effects.Concat(e.Choices.SelectMany(c => c.Effects)))
            {
                if (x.Type == "stock" && !Known(x.Item)) w.Add($"{e.Id}: item \"{x.Item}\" unknown");
                if (x.Type == "spawn" && EnemyDatabase.Get(x.Enemy) == null) w.Add($"{e.Id}: enemy \"{x.Enemy}\" unknown");
                if (x.Type == "harvest") // 0.36
                    foreach (var it in x.Items ?? new List<string>())
                        if (!VillageRules.IsFood(it)) w.Add($"{e.Id}: harvest item \"{it}\" is no food");
            }
            foreach (var c in e.Choices.SelectMany(c => c.Cost))
                if (!Known(c.Item)) w.Add($"{e.Id}: cost item \"{c.Item}\" unknown");
            foreach (var s in e.Conditions.Stock ?? new List<EventStockCondition>())
                if (!Known(s.Item)) w.Add($"{e.Id}: condition item \"{s.Item}\" unknown");
        }
        return w;
    }

    /// <summary>No events (tests).</summary>
    public static void Reset()
    {
        _data = new EventData();
        _byId = new Dictionary<string, EventDef>(StringComparer.Ordinal);
        Warnings.Clear();
    }
}

/// <summary>What the conditions are checked against (filled by the authority; tests fill it by hand).</summary>
public sealed class EventContext
{
    public int Day { get; set; } = 1;
    public int Age { get; set; }
    public int Season { get; set; }
    public WeatherKind Weather { get; set; }
    public bool Night { get; set; }
    public int Population { get; set; }
    /// <summary>Stock of an item key (village.food = Nahrung points).</summary>
    public Func<string, int> Stock { get; set; } = _ => 0;
    /// <summary>Every enemy of the chain is gone.</summary>
    public bool ChainCleared { get; set; } = true;
}

/// <summary>Pure rules of the event system shared by the authority, the UI and the tests.</summary>
public static class EventRules
{
    public static readonly string[] SeasonKeys = { "spring", "summer", "autumn", "winter" };
    public static readonly string[] SeasonNames = { "Frühling", "Sommer", "Herbst", "Winter" };

    public const string TextDecided = "Darüber wurde bereits entschieden";
    /// <summary>0.33: an answer to another clan's event.</summary>
    public const string TextOtherClan = "Dieses Ereignis betrifft einen anderen Clan";

    /// <summary>
    /// 0.33: team of an event entry, follow-up or roll (0 = the co-op village: team 1). Every
    /// clan has its own events (questions, answers, follow-ups, rewards, cooldowns); team 1 keeps the old keys.
    /// </summary>
    public static int TeamOf(int team) => team > 0 ? team : VillageRules.DefaultTeam;

    /// <summary>0.33: cooldown key of an event for a team ("event.x" for team 1 as before, "event.x@3" for clan 3).</summary>
    public static string CooldownKey(string id, int team) =>
        TeamOf(team) == VillageRules.DefaultTeam ? id ?? "" : (id ?? "") + "@" + TeamOf(team).ToString(CultureInfo.InvariantCulture);

    /// <summary>0.33: does the entry belong to <paramref name="team"/>?</summary>
    public static bool Of(EventEntry e, int team) => e != null && TeamOf(e.Team) == TeamOf(team);
    public const string TextTooPoor = "Das kannst du nicht bezahlen";

    /// <summary>Season index (0 = spring) of a world day.</summary>
    public static int SeasonOf(int day, int seasonDays) => ((Math.Max(1, day) - 1) / Math.Max(1, seasonDays)) % 4;

    /// <summary>Index of a season key or German name, -1 if unknown.</summary>
    public static int SeasonIndex(string key)
    {
        for (int i = 0; i < 4; i++)
            if (string.Equals(key, SeasonKeys[i], StringComparison.OrdinalIgnoreCase) || string.Equals(key, SeasonNames[i], StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    public static string SeasonName(int index) => SeasonNames[((index % 4) + 4) % 4];

    /// <summary>True when every given condition holds in the context.</summary>
    public static bool Holds(EventConditionDef c, EventContext ctx)
    {
        if (c == null) return true;
        if (c.MinDay is { } d0 && ctx.Day < d0) return false;
        if (c.MaxDay is { } d1 && ctx.Day > d1) return false;
        if (c.MinAge is { } a0 && ctx.Age < a0) return false;
        if (c.MaxAge is { } a1 && ctx.Age > a1) return false;
        if (c.Seasons is { Count: > 0 } && !c.Seasons.Any(s => SeasonIndex(s) == ctx.Season)) return false;
        if (c.Weather is { Count: > 0 } && !c.Weather.Any(w => WeatherSchedule.Parse(w) == ctx.Weather)) return false;
        if (c.Night is { } n && n != ctx.Night) return false;
        if (c.MinPopulation is { } p0 && ctx.Population < p0) return false;
        if (c.MaxPopulation is { } p1 && ctx.Population > p1) return false;
        foreach (var s in c.Stock ?? new List<EventStockCondition>())
        {
            int have = ctx.Stock?.Invoke(s.Item) ?? 0;
            if (s.Min is { } m0 && have < m0) return false;
            if (s.Max is { } m1 && have > m1) return false;
        }
        if (c.EnemiesCleared && !ctx.ChainCleared) return false;
        return true;
    }

    /// <summary>True when the event's cooldown is over at <paramref name="now"/>.</summary>
    public static bool Ready(string id, double now, IReadOnlyDictionary<string, double> cooldowns) =>
        cooldowns == null || !cooldowns.TryGetValue(id ?? "", out double until) || now >= until;

    /// <summary>Weighted pick among the candidates with a roll in [0, 1); null if none has weight.</summary>
    public static EventDef Pick(IReadOnlyList<EventDef> candidates, double roll)
    {
        double total = candidates?.Sum(e => Math.Max(0, e.Weight)) ?? 0;
        if (total <= 0) return null;
        double at = Math.Clamp(roll, 0, 0.999999) * total;
        foreach (var e in candidates)
        {
            double w = Math.Max(0, e.Weight);
            if (at < w) return e;
            at -= w;
        }
        return candidates.LastOrDefault(e => e.Weight > 0);
    }

    /// <summary>0.39: the cost of a choice for the shared payment rules (PayRules).</summary>
    public static List<BuildCost> Price(EventChoiceDef choice) =>
        (choice?.Cost ?? new()).Select(c => new BuildCost { Item = c.Item, Amount = c.Amount }).ToList();

    /// <summary>True when the stock covers the choice's cost.</summary>
    public static bool Affordable(EventChoiceDef choice, Func<string, int> stock) =>
        choice?.Cost == null || choice.Cost.All(c => (stock?.Invoke(c.Item) ?? 0) >= c.Amount);

    /// <summary>Index of the answer taken when nobody decides (DefaultChoice, or the last).</summary>
    public static int DefaultChoice(EventDef def) =>
        def == null || def.Choices.Count == 0 ? -1 : def.DefaultChoice >= 0 && def.DefaultChoice < def.Choices.Count ? def.DefaultChoice : def.Choices.Count - 1;

    /// <summary>German name of a stock key ("Holz", "Nahrung").</summary>
    /// <summary>
    /// 0.36 "harvest" (Reiche Ernte): the food to add: one of <paramref name="items"/> (foods the workers produce) that is in
    /// the stockpile, picked with <paramref name="roll"/> (0..1); none in stock = the first known one; null = no food at all.
    /// </summary>
    public static string HarvestItem(IEnumerable<string> items, Func<string, int> stock, double roll)
    {
        var foods = (items ?? Enumerable.Empty<string>()).Where(VillageRules.IsFood).Distinct().ToList();
        if (foods.Count == 0) return null;
        var have = foods.Where(f => (stock?.Invoke(f) ?? 0) > 0).ToList();
        var pool = have.Count > 0 ? have : foods.Take(1).ToList();
        return pool[Math.Clamp((int)(roll * pool.Count), 0, pool.Count - 1)];
    }

    /// <summary>0.36: whole items of <paramref name="item"/> worth about <paramref name="points"/> Nahrung (at least 1): 240 → 8 Brot, 20 Äpfel.</summary>
    public static int HarvestCount(string item, int points) => Math.Max(1, (int)Math.Round(Math.Max(0, points) / (double)Math.Max(1, VillageRules.FoodValue(item))));

    /// <summary>
    /// 0.36 (playtest "Ereignisse haben keinen Sound"): true for an important event that gets the louder signal: a question
    /// to answer or enemies coming (a "spawn" effect); everything else gets the soft one.
    /// </summary>
    public static bool Important(EventEntry e)
    {
        if (e == null) return false;
        if (e.Open || e.Choices is { Count: > 0 }) return true;
        return EventDatabase.Get(e.Event)?.Effects?.Any(x => x.Type == "spawn") == true;
    }

    public static string ItemName(string item) =>
        item == VillageRules.Food ? "Nahrung" : item == VillageRules.Water ? "Wasser" : ItemDatabase.Get(item)?.Name ?? item ?? "";

    /// <summary>"40 Holz, 10 Stein" (empty without cost).</summary>
    public static string CostText(EventChoiceDef choice) =>
        choice?.Cost == null ? "" : string.Join(", ", choice.Cost.Select(c => VillageRules.Amount(c.Item, c.Amount)));

    /// <summary>0.42: words for placeholders an effect did not fill (nobody came, no cave, no stock).</summary>
    public static readonly IReadOnlyDictionary<string, string> FallbackVars = new Dictionary<string, string>
    {
        ["where"] = "in der Nähe", ["count"] = "einige", ["amount"] = "einige", ["cave"] = "Höhle", ["item"] = "Vorräte",
    };

    /// <summary>Replaces {name} placeholders; 0.42: never leaves one in the text (FallbackVars, else removed).</summary>
    public static string Fill(string text, IReadOnlyDictionary<string, string> vars)
    {
        if (string.IsNullOrEmpty(text)) return "";
        if (vars != null)
            foreach (var (k, v) in vars) text = text.Replace("{" + k + "}", v ?? "");
        if (text.IndexOf('{') < 0) return text;
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\{(\w+)\}", m => FallbackVars.TryGetValue(m.Groups[1].Value, out var f) ? f : "");
        return System.Text.RegularExpressions.Regex.Replace(text, @" {2,}", " ").Replace(" .", ".").Replace(" ,", ",");
    }

    /// <summary>0.42: true when a shown text still has a {placeholder}.</summary>
    public static bool HasPlaceholder(string text) =>
        !string.IsNullOrEmpty(text) && System.Text.RegularExpressions.Regex.IsMatch(text, @"\{\w+\}");

    /// <summary>"im Nordosten" for a direction (x east, z south).</summary>
    public static string Direction(double dx, double dz)
    {
        if (Math.Abs(dx) < 1e-6 && Math.Abs(dz) < 1e-6) return "hier";
        double a = Math.Atan2(dx, -dz) * 180 / Math.PI; // 0 = north, 90 = east
        string[] names = { "Norden", "Nordosten", "Osten", "Südosten", "Süden", "Südwesten", "Westen", "Nordwesten" };
        int i = (int)Math.Round(((a % 360) + 360) % 360 / 45.0) % 8;
        return "im " + names[i];
    }

    /// <summary>Sum of the active buffs' percent for a modifier key at <paramref name="now"/>.</summary>
    public static double BuffPercent(IReadOnlyList<EventBuff> buffs, int team, string key, double now)
    {
        if (buffs == null || buffs.Count == 0) return 0;
        double sum = 0;
        for (int i = 0; i < buffs.Count; i++)
        {
            var b = buffs[i];
            if (b.Until > now && (b.Team == 0 || b.Team == team) && b.Keys != null && b.Keys.Contains(key)) sum += b.Percent;
        }
        return sum;
    }

    /// <summary>"Festlaune: Arbeiter +20 % (noch 3:12)".</summary>
    public static string BuffText(EventBuff b, double now)
    {
        double left = Math.Max(0, b.Until - now);
        string sign = b.Percent >= 0 ? "+" : "−";
        return string.Create(CultureInfo.InvariantCulture, $"{b.Label}: Arbeiter {sign}{Math.Abs(b.Percent):0} % (noch {(int)(left / 60)}:{(int)(left % 60):00})");
    }

    /// <summary>"5:00" / "45 s".</summary>
    public static string Duration(double seconds) =>
        seconds >= 60 ? $"{(int)(seconds / 60)}:{(int)(seconds % 60):00} min" : $"{Math.Max(0, (int)seconds)} s";
}

/// <summary>An event that happened (the log; the open question of the team while Chosen &lt; 0 and Choices exist).</summary>
public sealed class EventEntry
{
    public long Id { get; set; }
    /// <summary>Id of the first entry of the chain (its own id for a single event).</summary>
    public long Chain { get; set; }
    public string Event { get; set; }
    /// <summary>0.33: the team (clan) the event happened to (0 = team 1). Only its members see and answer it.</summary>
    public int Team { get; set; }
    /// <summary>World seconds when it happened.</summary>
    public double Time { get; set; }
    public int Day { get; set; }
    public string Title { get; set; }
    public string Text { get; set; }
    /// <summary>What happened, one German line each ("4 Wölfe nähern sich", "−25 Nahrung").</summary>
    public List<string> Effects { get; set; } = new();
    /// <summary>Answer texts (null/empty = no question).</summary>
    public List<string> Choices { get; set; }
    /// <summary>Cost text per answer ("40 Holz"; empty = free).</summary>
    public List<string> Costs { get; set; }
    /// <summary>Chosen answer (-1 = open).</summary>
    public int Chosen { get; set; } = -1;
    /// <summary>Net id of the player who answered (0 = nobody: the default after the time ran out).</summary>
    public int ChosenBy { get; set; }
    /// <summary>World seconds until the default answer is taken.</summary>
    public double Deadline { get; set; }
    public string Result { get; set; }
    public bool HasPos { get; set; }
    public double X { get; set; }
    public double Z { get; set; }

    public bool Open => Choices is { Count: > 0 } && Chosen < 0;

    public EventEntry Clone() => new()
    {
        Id = Id, Chain = Chain, Event = Event, Team = Team, Time = Time, Day = Day, Title = Title, Text = Text,
        Effects = new List<string>(Effects ?? new List<string>()),
        Choices = Choices == null ? null : new List<string>(Choices), Costs = Costs == null ? null : new List<string>(Costs),
        Chosen = Chosen, ChosenBy = ChosenBy, Deadline = Deadline, Result = Result, HasPos = HasPos, X = X, Z = Z,
    };
}

/// <summary>A worker buff of an event (modifier keys, percent, until world seconds).</summary>
public sealed class EventBuff
{
    public List<string> Keys { get; set; } = new();
    public double Percent { get; set; }
    public double Until { get; set; }
    public string Label { get; set; }
    public string Event { get; set; }
    public int Team { get; set; }

    public EventBuff Clone() => new() { Keys = new List<string>(Keys ?? new List<string>()), Percent = Percent, Until = Until, Label = Label, Event = Event, Team = Team };
}

/// <summary>A scheduled follow-up of a chain.</summary>
public sealed class EventPending
{
    public string Event { get; set; }
    public long Chain { get; set; }
    public double Due { get; set; }
    public double Expires { get; set; }
    /// <summary>0.33: team of the chain (0 = team 1).</summary>
    public int Team { get; set; }

    public EventPending Clone() => new() { Event = Event, Chain = Chain, Due = Due, Expires = Expires, Team = Team };
}

/// <summary>Enemies a chain spawned (the "enemiesCleared" condition of its follow-ups).</summary>
public sealed class EventChainUnits
{
    public long Chain { get; set; }
    public List<long> Units { get; set; } = new();

    public EventChainUnits Clone() => new() { Chain = Chain, Units = new List<long>(Units ?? new List<long>()) };
}

/// <summary>
/// State of the event system: saved by the authority (entities/worldevents.json: everything), sent to clients
/// (snapshot: Log and Buffs only).
/// </summary>
public sealed class WorldEventsData
{
    /// <summary>Seconds on the event clock (advanced by the authority's tick; all times below use it).</summary>
    public double Clock { get; set; }
    public long NextId { get; set; } = 1;
    /// <summary>World seconds of the next random roll (0 = not set yet: FirstRollSeconds from now).</summary>
    public double NextRoll { get; set; }
    /// <summary>0.33: next random roll of each clan (team 1 uses <see cref="NextRoll"/>); a clan starts FirstRollSeconds after it is first seen.</summary>
    public Dictionary<int, double> TeamRolls { get; set; } = new();
    /// <summary>Event id → end of its cooldown; clans use "id@team" (<see cref="EventRules.CooldownKey"/>).</summary>
    public Dictionary<string, double> Cooldowns { get; set; } = new();
    public List<EventPending> Pending { get; set; } = new();
    public List<EventEntry> Log { get; set; } = new();
    public List<EventBuff> Buffs { get; set; } = new();
    public List<EventChainUnits> Chains { get; set; } = new();
    /// <summary>Weather forced by an event until WeatherUntil (null = none).</summary>
    public WeatherKind? Weather { get; set; }
    public double WeatherUntil { get; set; }

    public WorldEventsData Clone() => new()
    {
        Clock = Clock, NextId = NextId, NextRoll = NextRoll, TeamRolls = new Dictionary<int, double>(TeamRolls ?? new Dictionary<int, double>()), Cooldowns = new Dictionary<string, double>(Cooldowns ?? new Dictionary<string, double>()),
        Pending = (Pending ?? new List<EventPending>()).Select(p => p.Clone()).ToList(),
        Log = (Log ?? new List<EventEntry>()).Select(e => e.Clone()).ToList(),
        Buffs = (Buffs ?? new List<EventBuff>()).Select(b => b.Clone()).ToList(),
        Chains = (Chains ?? new List<EventChainUnits>()).Select(c => c.Clone()).ToList(),
        Weather = Weather, WeatherUntil = WeatherUntil,
    };

    /// <summary>What clients see: the log and the buffs.</summary>
    public WorldEventsData View() => new()
    {
        Clock = Clock,
        Log = (Log ?? new List<EventEntry>()).Select(e => e.Clone()).ToList(),
        Buffs = (Buffs ?? new List<EventBuff>()).Select(b => b.Clone()).ToList(),
    };
}

/// <summary>The event state of a world: the authority's (saved in entities/worldevents.json) or a client's mirror.</summary>
public sealed class WorldEventStore
{
    public const string FileName = "worldevents.json";
    const int FileVersion = 1;

    public WorldEventsData Data { get; private set; } = new();
    /// <summary>An entry was added or changed (null = only the buffs changed).</summary>
    public event Action<EventEntry> Changed;
    /// <summary>Real seconds since the clock came from the server (a client's UI adds them; the authority's store is exact).</summary>
    public DateTime ClockSynced { get; private set; } = DateTime.UtcNow;
    public string LastError { get; private set; }
    public bool FromFile { get; private set; }

    public IReadOnlyList<EventEntry> Log => Data.Log;
    public IReadOnlyList<EventBuff> Buffs => Data.Buffs;

    public EventEntry Get(long id) => Data.Log.Find(e => e.Id == id);

    /// <summary>The open question of the team (oldest first), or null.</summary>
    public EventEntry OpenQuestion => Data.Log.FirstOrDefault(e => e.Open);

    /// <summary>0.33: the open question of a team (clan), oldest first, or null.</summary>
    public EventEntry OpenQuestionOf(int team) => Data.Log.FirstOrDefault(e => e.Open && EventRules.Of(e, team));
    /// <summary>0.33: the log entries of a team (clan), oldest first.</summary>
    public IEnumerable<EventEntry> LogOf(int team) => Data.Log.Where(e => EventRules.Of(e, team));
    /// <summary>0.33: the buffs of a team (0 = everybody's).</summary>
    public IEnumerable<EventBuff> BuffsOf(int team) => Data.Buffs.Where(b => b.Team == 0 || b.Team == EventRules.TeamOf(team));

    public void Raise(EventEntry e) => Changed?.Invoke(e);

    /// <summary>Mirror: an entry from the server (replaces the one with the same id) and the buffs (null = unchanged).</summary>
    public void Upsert(EventEntry entry, List<EventBuff> buffs, double clock = -1, int logSize = 200)
    {
        if (clock >= 0)
        {
            Data.Clock = clock;
            ClockSynced = DateTime.UtcNow;
        }
        if (buffs != null) Data.Buffs = buffs.Select(b => b.Clone()).ToList();
        if (entry != null)
        {
            var copy = entry.Clone();
            int i = Data.Log.FindIndex(e => e.Id == copy.Id);
            if (i >= 0) Data.Log[i] = copy;
            else
            {
                Data.Log.Add(copy);
                Data.Log.Sort((a, b) => a.Id.CompareTo(b.Id));
                while (Data.Log.Count > logSize && Data.Log.FindIndex(e => !e.Open) is >= 0 and var drop) Data.Log.RemoveAt(drop);
            }
            Changed?.Invoke(Data.Log.Find(e => e.Id == copy.Id));
        }
        else Changed?.Invoke(null);
    }

    public void ReplaceAll(WorldEventsData data)
    {
        Data = data?.Clone() ?? new WorldEventsData();
        ClockSynced = DateTime.UtcNow;
        Data.Log.Sort((a, b) => a.Id.CompareTo(b.Id));
        Changed?.Invoke(null);
    }

    sealed class FileDto
    {
        public int Version { get; set; }
        public WorldEventsData Events { get; set; } = new();
    }

    /// <summary>Loads entities/worldevents.json (missing file = no events yet).</summary>
    public void Load(string entitiesFolder)
    {
        FromFile = false;
        LastError = null;
        Data = new WorldEventsData();
        if (string.IsNullOrEmpty(entitiesFolder)) return;
        string path = Path.Combine(entitiesFolder, FileName);
        if (!File.Exists(path)) return;
        FromFile = true;
        try
        {
            var file = JsonSerializer.Deserialize<FileDto>(GameJson.StripBom(File.ReadAllText(path)), GameJson.Read)
                       ?? throw new InvalidDataException("empty document");
            if (file.Version > FileVersion) throw new InvalidDataException($"version {file.Version} is newer than {FileVersion}");
            ReplaceAll(file.Events);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException)
        {
            Data = new WorldEventsData();
            SaveFile.MarkUnreadable(path);
            LastError = $"{FileName}: unreadable, skipped ({e.Message})";
        }
    }

    /// <summary>0.20 async save: entities/worldevents.json serialised now (main thread; small), written by the <see cref="SaveWriter"/>.</summary>
    public SaveFile CaptureSave(string entitiesFolder)
    {
        if (string.IsNullOrEmpty(entitiesFolder)) throw new ArgumentException("no entities folder given");
        var file = new FileDto { Version = FileVersion, Events = Data.Clone() };
        int count = file.Events.Log.Count;
        string json = JsonSerializer.Serialize(file, GameJson.WriteIndented);
        return new SaveFile(Path.Combine(entitiesFolder, FileName), GameJson.Utf8(json),
            tmp =>
            {
                var back = JsonSerializer.Deserialize<FileDto>(File.ReadAllText(tmp), GameJson.Read);
                if (back?.Events == null || back.Version != FileVersion || back.Events.Log.Count != count)
                    throw new InvalidDataException("validation of the written events file failed");
            });
    }

    /// <summary>Writes entities/worldevents.json now (temp file → validate → replace); problems go to LastError.</summary>
    public void Save(string entitiesFolder)
    {
        LastError = null;
        try
        {
            var f = CaptureSave(entitiesFolder);
            f.WriteNow();
            f.Written?.Invoke();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException or ArgumentException)
        {
            LastError = $"{FileName}: not saved ({e.Message})";
        }
    }
}
