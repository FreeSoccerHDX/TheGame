using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gnomeworks.Game;

// Research and ages (0.12, roadmap stage 37 pulled forward; concept 10.1–10.4). Godot-free (also
// compiled into CoreTests).
//
// Data: data/ages.json (ordered list of ages, Siedlung → … → Gnomen-Hochtechnik; advancing
// costs stockpile resources and time at the town centre and may require techs and finished buildings)
// and data/techs.json (technologies with area, age, research building, cost, time, prerequisites and
// effects). Both are mod-loadable like the other data files (ModRules.DataFiles).
//
// Effects are generic: a numeric modifier {"modifier": key, "value": v} adds v to the team's sum of
// that key (see TechRules.Key* and docs/MODDING.md), "unlocks" lists building or recipe ids that stay
// locked until the tech is researched. Buildings name their age ("age") and techs they need
// ("requires") in buildings.json; buildings without "age" belong to the first age.
//
// State per team (TechTeamData: current age, researched techs, research queue with one running job per
// building) lives in TechStore: the authority's state (saved as entities/tech.json, in the snapshot,
// TechEvent with the whole team state on every change) and the client's mirror.

/// <summary>One effect of a tech or an age: a numeric modifier (key + value).</summary>
public sealed class TechEffect
{
    /// <summary>Modifier key, e.g. "worker.carry" (see TechRules).</summary>
    public string Modifier { get; set; }
    public double Value { get; set; }
}

/// <summary>An age from data/ages.json (file order = age order; 0.44: the values per age are in Ages44.cs).</summary>
public sealed partial class AgeDef
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string Description { get; set; } = "";
    /// <summary>Cost of advancing into this age, taken from the village stockpile (keys like VillageRules.Food).</summary>
    public List<BuildCost> Cost { get; set; } = new();
    /// <summary>Seconds the advance takes in the building.</summary>
    public float Seconds { get; set; }
    /// <summary>Techs that must be researched before advancing.</summary>
    public List<string> Requires { get; set; } = new();
    /// <summary>Building types the team must own (finished) before advancing.</summary>
    public List<string> Buildings { get; set; } = new();
    /// <summary>0.49: building types of which the team must own one, no matter which (finished); the first is what an AI village builds.</summary>
    public List<string> BuildingsAny { get; set; } = new();
    /// <summary>Where the advance runs (default: the town centre).</summary>
    public string Building { get; set; }
    /// <summary>Modifiers the age itself grants.</summary>
    public List<TechEffect> Effects { get; set; } = new();
    /// <summary>Position in the age order (0 = first age; set by the loader).</summary>
    [JsonIgnore] public int Index { get; set; }
}

/// <summary>A technology from data/techs.json.</summary>
public sealed class TechDef
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string Description { get; set; } = "";
    /// <summary>Research area (concept 10.2): automation, logistics, combat, agriculture, exploration, magic.</summary>
    public string Area { get; set; }
    /// <summary>Age the team must have reached (null = first age).</summary>
    public string Age { get; set; }
    /// <summary>Building type that researches it (default: the town centre).</summary>
    public string Building { get; set; }
    /// <summary>Picture of the tech: an item id, or a file of assets/icons such as "tech_ram.png" (optional).</summary>
    public string Icon { get; set; }
    public List<BuildCost> Cost { get; set; } = new();
    public float Seconds { get; set; } = 30f;
    /// <summary>Prerequisite techs (researched before this one can be queued).</summary>
    public List<string> Requires { get; set; } = new();
    public List<TechEffect> Effects { get; set; } = new();
    /// <summary>Building or recipe ids that stay locked until this tech is researched.</summary>
    public List<string> Unlocks { get; set; } = new();
    /// <summary>0.36: worker intelligence level 1..4 this tech gives the team (0 = none; the former "Führung" skills, Intelligence.cs).</summary>
    public int WorkerLevel { get; set; }
}

/// <summary>All ages and techs (loaded by GameData from data/ages.json and data/techs.json).</summary>
public static class TechDatabase
{
    static List<AgeDef> _ages = new();
    static List<TechDef> _techs = new();
    static readonly Dictionary<string, AgeDef> AgeById = new(StringComparer.Ordinal);
    static readonly Dictionary<string, TechDef> TechById = new(StringComparer.Ordinal);
    static readonly Dictionary<string, List<string>> UnlockedByMap = new(StringComparer.Ordinal);
    static List<string> _ageWarnings = new(), _techWarnings = new(), _checkWarnings = new();

    public static IReadOnlyList<AgeDef> Ages => _ages;
    public static IReadOnlyList<TechDef> All => _techs;
    /// <summary>Problems of the last loads and <see cref="Validate"/>.</summary>
    public static IReadOnlyList<string> Warnings => _ageWarnings.Concat(_techWarnings).Concat(_checkWarnings).ToList();

    public static AgeDef GetAge(string id) => id != null && AgeById.TryGetValue(id, out var a) ? a : null;
    public static TechDef Get(string id) => id != null && TechById.TryGetValue(id, out var t) ? t : null;

    /// <summary>Index of an age in the order, -1 if unknown.</summary>
    public static int AgeIndex(string id) => GetAge(id)?.Index ?? -1;

    /// <summary>Techs whose "unlocks" list names this building or recipe id.</summary>
    public static IReadOnlyList<string> UnlockedBy(string id) =>
        id != null && UnlockedByMap.TryGetValue(id, out var l) ? l : (IReadOnlyList<string>)Array.Empty<string>();

    /// <summary>Forgets every age and tech (tests).</summary>
    public static void Clear()
    {
        _ages = new List<AgeDef>();
        _techs = new List<TechDef>();
        AgeById.Clear();
        TechById.Clear();
        UnlockedByMap.Clear();
        _ageWarnings = new List<string>();
        _techWarnings = new List<string>();
        _checkWarnings = new List<string>();
    }

    /// <summary>Replaces the ages with those of {"ages": [...]} (malformed JSON throws and keeps the old ones). Call <see cref="Validate"/> afterwards.</summary>
    public static void LoadAgesFromJson(string json)
    {
        var warnings = new List<string>();
        var list = GameJson.ReadList<AgeDef>(json, "ages", warnings);
        var result = new List<AgeDef>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var a in list)
        {
            if (string.IsNullOrWhiteSpace(a.Id))
            {
                warnings.Add("age without id skipped");
                continue;
            }
            a.Id = a.Id.Trim();
            if (!seen.Add(a.Id))
            {
                warnings.Add($"{a.Id}: defined twice, the later entry wins");
                result.RemoveAll(x => x.Id == a.Id);
            }
            if (string.IsNullOrWhiteSpace(a.Name)) a.Name = a.Id;
            a.Description ??= "";
            a.Cost = NormalizeCost(a.Id, a.Cost, warnings);
            a.Requires = CleanIds(a.Requires);
            a.Buildings = CleanIds(a.Buildings);
            a.BuildingsAny = CleanIds(a.BuildingsAny); // 0.49
            a.Effects = NormalizeEffects(a.Id, a.Effects, warnings);
            AgeRules.Normalize(a, warnings); // 0.44
            if (!(a.Seconds >= 0f) || !float.IsFinite(a.Seconds)) a.Seconds = 0f;
            result.Add(a);
        }
        for (int i = 0; i < result.Count; i++) result[i].Index = i;
        _ages = result;
        AgeById.Clear();
        foreach (var a in result) AgeById[a.Id] = a;
        _ageWarnings = warnings;
    }

    /// <summary>Replaces the techs with those of {"techs": [...]} (malformed JSON throws and keeps the old ones). Call <see cref="Validate"/> afterwards.</summary>
    public static void LoadTechsFromJson(string json)
    {
        var warnings = new List<string>();
        var list = GameJson.ReadList<TechDef>(json, "techs", warnings);
        var result = new List<TechDef>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in list)
        {
            if (string.IsNullOrWhiteSpace(t.Id))
            {
                warnings.Add("tech without id skipped");
                continue;
            }
            t.Id = t.Id.Trim();
            if (!seen.Add(t.Id))
            {
                warnings.Add($"{t.Id}: defined twice, the later entry wins");
                result.RemoveAll(x => x.Id == t.Id);
            }
            if (string.IsNullOrWhiteSpace(t.Name)) t.Name = t.Id;
            t.Description ??= "";
            t.Cost = NormalizeCost(t.Id, t.Cost, warnings);
            t.Requires = CleanIds(t.Requires);
            t.Unlocks = CleanIds(t.Unlocks);
            t.Effects = NormalizeEffects(t.Id, t.Effects, warnings);
            if (!(t.Seconds > 0f) || !float.IsFinite(t.Seconds))
            {
                warnings.Add($"{t.Id}: seconds {t.Seconds} invalid, using 30");
                t.Seconds = 30f;
            }
            if (string.IsNullOrWhiteSpace(t.Area)) t.Area = null;
            if (string.IsNullOrWhiteSpace(t.Age)) t.Age = null;
            if (string.IsNullOrWhiteSpace(t.Building)) t.Building = null;
            t.WorkerLevel = Math.Clamp(t.WorkerLevel, 0, IntelligenceRules.MaxLevel); // 0.36
            result.Add(t);
        }
        _techs = result;
        TechById.Clear();
        foreach (var t in result) TechById[t.Id] = t;
        _techWarnings = warnings;
        Validate();
    }

    /// <summary>
    /// Cross-checks ages, techs and buildings (call after all three are loaded): unknown ages, research
    /// buildings and prerequisites are reported and corrected (first age, town centre, dropped); techs in
    /// a prerequisite cycle can never be researched and are removed; a prerequisite of a later age than
    /// its tech is reported. Building "age" and "requires" fields are checked too. Returns the problems.
    /// </summary>
    public static IReadOnlyList<string> Validate()
    {
        var w = new List<string>();
        bool checkBuildings = BuildingDatabase.All.Count > 0;
        foreach (var t in _techs)
        {
            if (t.Age != null && GetAge(t.Age) == null)
            {
                w.Add($"{t.Id}: unknown age \"{t.Age}\", using the first age");
                t.Age = null;
            }
            if (t.Building != null && checkBuildings && BuildingDatabase.Get(t.Building) == null)
            {
                w.Add($"{t.Id}: unknown research building \"{t.Building}\", using the town centre");
                t.Building = null;
            }
            foreach (var r in t.Requires.ToList())
            {
                if (r == t.Id || Get(r) == null)
                {
                    w.Add($"{t.Id}: unknown prerequisite \"{r}\" dropped");
                    t.Requires.Remove(r);
                }
            }
            if (t.Area != null && !TechRules.Areas.ContainsKey(t.Area)) w.Add($"{t.Id}: unknown area \"{t.Area}\"");
        }
        // Prerequisite cycles: depth-first search, every tech on a cycle is removed.
        var state = new Dictionary<string, int>(StringComparer.Ordinal); // 1 = visiting, 2 = done
        var cyclic = new HashSet<string>(StringComparer.Ordinal);
        var stack = new List<string>();
        void Visit(string id)
        {
            state[id] = 1;
            stack.Add(id);
            foreach (var r in Get(id)?.Requires ?? new List<string>())
            {
                if (!state.TryGetValue(r, out int s)) Visit(r);
                else if (s == 1)
                {
                    int from = stack.LastIndexOf(r);
                    for (int i = from; i < stack.Count; i++) cyclic.Add(stack[i]);
                }
            }
            stack.RemoveAt(stack.Count - 1);
            state[id] = 2;
        }
        foreach (var t in _techs)
            if (!state.ContainsKey(t.Id)) Visit(t.Id);
        if (cyclic.Count > 0)
        {
            w.Add($"prerequisite cycle: {string.Join(", ", cyclic.OrderBy(x => x, StringComparer.Ordinal))} removed");
            _techs = _techs.Where(t => !cyclic.Contains(t.Id)).ToList();
            foreach (var id in cyclic) TechById.Remove(id);
            foreach (var t in _techs) t.Requires.RemoveAll(cyclic.Contains);
        }
        foreach (var t in _techs)
        {
            int age = Math.Max(0, AgeIndex(t.Age));
            foreach (var r in t.Requires)
                if (Math.Max(0, AgeIndex(Get(r)?.Age)) > age) w.Add($"{t.Id}: prerequisite \"{r}\" belongs to a later age");
            foreach (var u in t.Unlocks)
                if (checkBuildings && BuildingDatabase.Get(u) == null && RecipeDatabase.Get(u) == null && MilitaryRules.Get(u) == null && ItemDatabase.Get(u) == null) w.Add($"{t.Id}: unlocks unknown id \"{u}\""); // 0.33: troop kinds
        }
        foreach (var a in _ages)
        {
            foreach (var r in a.Requires.ToList())
                if (Get(r) == null)
                {
                    w.Add($"{a.Id}: unknown required tech \"{r}\" dropped");
                    a.Requires.Remove(r);
                }
            if (checkBuildings)
            {
                foreach (var b in a.Buildings.Concat(a.BuildingsAny).ToList())
                    if (BuildingDatabase.Get(b) == null)
                    {
                        w.Add($"{a.Id}: unknown required building \"{b}\" dropped");
                        a.Buildings.Remove(b);
                        a.BuildingsAny.Remove(b);
                    }
                if (a.Building != null && BuildingDatabase.Get(a.Building) == null)
                {
                    w.Add($"{a.Id}: unknown building \"{a.Building}\", using the town centre");
                    a.Building = null;
                }
            }
        }
        foreach (var b in BuildingDatabase.All)
        {
            if (b.Age != null && _ages.Count > 0 && GetAge(b.Age) == null) w.Add($"{b.Id}: unknown age \"{b.Age}\" (treated as the first age)");
            foreach (var r in b.Requires ?? new List<string>())
                if (Get(r) == null) w.Add($"{b.Id}: requires unknown tech \"{r}\" (ignored)");
        }
        UnlockedByMap.Clear();
        foreach (var t in _techs)
            foreach (var u in t.Unlocks)
            {
                if (!UnlockedByMap.TryGetValue(u, out var l)) UnlockedByMap[u] = l = new List<string>();
                if (!l.Contains(t.Id)) l.Add(t.Id);
            }
        _checkWarnings = w;
        return w;
    }

    static List<string> CleanIds(List<string> ids) =>
        (ids ?? new List<string>()).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).Distinct().ToList();

    static List<BuildCost> NormalizeCost(string owner, List<BuildCost> cost, List<string> warnings)
    {
        var result = new List<BuildCost>();
        bool checkItems = ItemDatabase.All.Count > 0;
        foreach (var c in cost ?? new List<BuildCost>())
        {
            if (c == null || string.IsNullOrWhiteSpace(c.Item) || c.Amount <= 0)
            {
                warnings.Add($"{owner}.cost: entry without item or amount skipped");
                continue;
            }
            if (checkItems && c.Item != VillageRules.Food && ItemDatabase.Get(c.Item) == null)
            {
                warnings.Add($"{owner}.cost: unknown item \"{c.Item}\" skipped");
                continue;
            }
            var same = result.FirstOrDefault(x => x.Item == c.Item);
            if (same != null) same.Amount += c.Amount;
            else result.Add(new BuildCost { Item = c.Item, Amount = c.Amount });
        }
        return result;
    }

    static List<TechEffect> NormalizeEffects(string owner, List<TechEffect> effects, List<string> warnings)
    {
        var result = new List<TechEffect>();
        foreach (var e in effects ?? new List<TechEffect>())
        {
            if (e == null || string.IsNullOrWhiteSpace(e.Modifier) || !double.IsFinite(e.Value))
            {
                warnings.Add($"{owner}.effects: entry without modifier or value skipped");
                continue;
            }
            result.Add(new TechEffect { Modifier = e.Modifier.Trim(), Value = e.Value });
        }
        return result;
    }
}

/// <summary>One research or age advance in the queue of a building.</summary>
public sealed class ResearchJob
{
    /// <summary>Tech id or age id.</summary>
    public string Id { get; set; }
    /// <summary>Building that works on it (one running job per building, the others wait).</summary>
    public long BuildingId { get; set; }
    /// <summary>Seconds of research done (at speed 1).</summary>
    public double Progress { get; set; }
    /// <summary>
    /// 0.36: progress seconds per real second the authority currently gives this job (research speed and the tests'
    /// age scale; 0 = waiting). Set by the authority's tick and sent with every TechEvent, so the displays move on at the
    /// server's speed between the half-second updates instead of guessing it. Not needed in saves (0 = unknown).
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double Rate { get; set; }

    public ResearchJob Clone() => new() { Id = Id, BuildingId = BuildingId, Progress = Progress, Rate = Rate };
}

/// <summary>Research state of one team (save file and network form).</summary>
public sealed class TechTeamData
{
    public int Team { get; set; }
    /// <summary>Current age id (null = the first age).</summary>
    public string Age { get; set; }
    public List<string> Researched { get; set; } = new();
    public List<ResearchJob> Queue { get; set; } = new();
    /// <summary>0.36: the team's worker intelligence level as the authority last saw it (null = 2; research window: the ladder of the worker techs).</summary>
    public int? WorkerLevel { get; set; }
    public bool Has(string techId) => techId != null && Researched.Contains(techId);

    public TechTeamData Clone() => new()
    {
        Team = Team,
        Age = Age,
        WorkerLevel = WorkerLevel,
        Researched = new List<string>(Researched ?? new List<string>()),
        Queue = (Queue ?? new List<ResearchJob>()).Where(j => j != null).Select(j => j.Clone()).ToList(),
    };
}

/// <summary>State of a tech for a team (research window).</summary>
public enum TechStatus
{
    Done,
    Researching,
    Queued,
    Available,
    Locked,
}

/// <summary>Rules of research and ages (shared by the authority and the client's window).</summary>
public static class TechRules
{
    /// <summary>Researches one building may hold (the first runs; 0.49: the advance into an age does not count, it has its own lane).</summary>
    public const int MaxQueuePerBuilding = 5;

    // Modifier keys of the base game (docs/MODDING.md). Percent keys: +25 = 25 % faster/more.
    /// <summary>Extra items a worker carries (added to UnitRules.CarryCapacity).</summary>
    public const string KeyCarry = "worker.carry";
    /// <summary>Percent gather speed of workers; "worker.gatherSpeed.tree" / ".rock" add per node kind.</summary>
    public const string KeyGather = "worker.gatherSpeed";
    /// <summary>Percent walking speed of workers.</summary>
    public const string KeyMove = "worker.moveSpeed";
    /// <summary>Percent construction speed (workers and hero).</summary>
    public const string KeyBuild = "build.speed";
    /// <summary>Percent storage capacity bonus of the village stockpile (read by the storage limits).</summary>
    public const string KeyStorage = "storage.capacity";
    /// <summary>Percent research and age advance speed.</summary>
    public const string KeyResearch = "research.speed";
    /// <summary>0.15: percent training speed of new workers (town centre).</summary>
    public const string KeyTrain = "worker.trainSpeed";
    /// <summary>0.15: percent work speed of production buildings (mill, saw, furnace and other machines).</summary>
    public const string KeyProduction = "production.speed";
    /// <summary>0.49: percent more grain of a harvest (Dreifelderwirtschaft).</summary>
    public const string KeyFieldYield = "field.yield";
    /// <summary>0.15: percent longer tool life (workers and hero): wear per strike is divided by the factor.</summary>
    public const string KeyToolDurability = "tool.durability";
    /// <summary>0.15: percent range of the team's watchtowers.</summary>
    public const string KeyTowerRange = "tower.range";
    /// <summary>0.15: percent arrow damage of the team's watchtowers.</summary>
    public const string KeyTowerDamage = "tower.damage";
    /// <summary>0.15: percent effective hit points of walls, gates and towers (damage they take is divided by the factor).</summary>
    public const string KeyWallHealth = "wall.health";
    /// <summary>0.15: percent weapon damage of the hero.</summary>
    public const string KeyHeroDamage = "hero.damage";

    public const string TextQueueFull = "Die Forschungs-Warteschlange ist voll";
    public const string TextAlreadyDone = "Bereits erforscht";
    public const string TextAlreadyQueued = "Wird bereits erforscht";

    /// <summary>Research areas (concept 10.2) with their German names.</summary>
    public static readonly IReadOnlyDictionary<string, string> Areas = new Dictionary<string, string>
    {
        ["automation"] = "Automation",
        ["logistics"] = "Logistik",
        ["combat"] = "Kampf",
        ["agriculture"] = "Landwirtschaft",
        ["exploration"] = "Erkundung",
        ["magic"] = "Runen und Magie",
    };

    public static string AreaName(string area) => area != null && Areas.TryGetValue(area, out var n) ? n : area ?? "";

    /// <summary>Multiplier of a percent modifier sum: 1 + percent / 100, at least 0.1.</summary>
    public static double Factor(double percent) => Math.Max(0.1, 1.0 + percent / 100.0);

    /// <summary>True for an age id (ages and techs share the research queue and its commands).</summary>
    public static bool IsAge(string id) => TechDatabase.GetAge(id) != null;

    /// <summary>Index of the team's current age (0 = first; unknown or no age = 0).</summary>
    public static int AgeIndex(TechTeamData t) => Math.Max(0, TechDatabase.AgeIndex(t?.Age));

    /// <summary>The team's current age (the first one if none is set), or null when no ages are loaded.</summary>
    public static AgeDef CurrentAge(TechTeamData t) => TechDatabase.GetAge(t?.Age) ?? (TechDatabase.Ages.Count > 0 ? TechDatabase.Ages[0] : null);

    /// <summary>The age after the team's current one, or null at the last age.</summary>
    public static AgeDef NextAge(TechTeamData t)
    {
        int i = AgeIndex(t) + 1;
        return i < TechDatabase.Ages.Count ? TechDatabase.Ages[i] : null;
    }

    public static string AgeName(string id) => TechDatabase.GetAge(id)?.Name ?? id ?? "";

    /// <summary>German name of a tech, age, building or recipe id.</summary>
    public static string NameOf(string id) =>
        TechDatabase.Get(id)?.Name ?? TechDatabase.GetAge(id)?.Name ?? BuildingDatabase.Get(id)?.Name ?? RecipeDatabase.Get(id)?.Name ?? MilitaryRules.Get(id)?.Plural ?? ItemDatabase.Get(id)?.Name ?? id ?? ""; // 0.33: troop kinds

    /// <summary>Building type that works on a tech or age advance (default: the town centre).</summary>
    public static string BuildingOf(string id) =>
        TechDatabase.Get(id)?.Building ?? TechDatabase.GetAge(id)?.Building ?? VillageRules.TownCenter;

    public static List<BuildCost> CostOf(string id) => TechDatabase.Get(id)?.Cost ?? TechDatabase.GetAge(id)?.Cost ?? new List<BuildCost>();

    /// <summary>Seconds a tech or age advance takes at speed 1 (at least 0.1).</summary>
    public static double SecondsOf(string id) => Math.Max(0.1, TechDatabase.Get(id)?.Seconds ?? TechDatabase.GetAge(id)?.Seconds ?? 1f);

    /// <summary>Sum of a modifier key over the researched techs and the reached ages of a team.</summary>
    public static double ModifierSum(TechTeamData t, string key)
    {
        if (t == null || string.IsNullOrEmpty(key)) return 0;
        double sum = 0;
        foreach (var id in t.Researched)
            foreach (var e in TechDatabase.Get(id)?.Effects ?? new List<TechEffect>())
                if (e.Modifier == key) sum += e.Value;
        int age = AgeIndex(t);
        for (int i = 0; i <= age && i < TechDatabase.Ages.Count; i++)
            foreach (var e in TechDatabase.Ages[i].Effects)
                if (e.Modifier == key) sum += e.Value;
        return sum;
    }

    /// <summary>Techs a building or recipe needs: its own "requires" plus every tech that lists it in "unlocks".</summary>
    public static IEnumerable<string> RequiredTechs(string id)
    {
        var own = BuildingDatabase.Get(id)?.Requires ?? Enumerable.Empty<string>();
        return own.Where(r => TechDatabase.Get(r) != null).Concat(TechDatabase.UnlockedBy(id)).Distinct();
    }

    /// <summary>
    /// Why a team may not place this building yet: "Benötigt: Zeitalter Dorf" (its "age" is later than the
    /// team's), "Benötigt: Forschung Zimmerei" (a required or unlocking tech is missing), or null.
    /// Buildings without "age" belong to the first age.
    /// </summary>
    public static string BuildingLock(BuildingDef def, TechTeamData t)
    {
        if (def == null) return null;
        int need = TechDatabase.AgeIndex(def.Age);
        if (need > AgeIndex(t)) return $"Benötigt: Zeitalter {AgeName(def.Age)}";
        return TechLock(def.Id, t);
    }

    /// <summary>"Benötigt: Forschung …" when a recipe is still locked by a tech, else null.</summary>
    public static string RecipeLock(string recipeId, TechTeamData t) =>
        TechLock(recipeId, t) ?? (RecipeDatabase.Get(recipeId)?.MainOutput is { } made ? TechLock(made, t) : null); // 0.49: a tech that unlocks the item unlocks its recipe

    static string TechLock(string id, TechTeamData t)
    {
        var own = BuildingDatabase.Get(id)?.Requires?.Where(r => TechDatabase.Get(r) != null).ToList() ?? new List<string>();
        foreach (var r in own)
            if (t?.Has(r) != true) return $"Benötigt: Forschung {NameOf(r)}";
        var by = TechDatabase.UnlockedBy(id);
        if (by.Count > 0 && !by.Any(r => t?.Has(r) == true)) return $"Benötigt: Forschung {string.Join(" oder ", by.Select(NameOf))}";
        return null;
    }

    /// <summary>Why a tech cannot be queued (ignoring cost and building): done, queued, age, prerequisites; null = fine.</summary>
    public static string TechProblem(TechDef tech, TechTeamData t)
    {
        if (tech == null) return "Unbekannte Forschung";
        if (t?.Has(tech.Id) == true) return TextAlreadyDone;
        if (t?.Queue?.Any(j => j.Id == tech.Id) == true) return TextAlreadyQueued;
        if (Math.Max(0, TechDatabase.AgeIndex(tech.Age)) > AgeIndex(t)) return $"Benötigt: Zeitalter {AgeName(tech.Age)}";
        if (WorkerTechProblem(tech, t) is { } worker) return worker; // 0.36: the worker intelligence ladder
        var missing = tech.Requires.Where(r => t?.Has(r) != true).ToList();
        if (missing.Count > 0) return $"Benötigt: {string.Join(", ", missing.Select(NameOf))}";
        return null;
    }

    /// <summary>
    /// Why the team cannot start advancing into <paramref name="age"/> (ignoring cost): only the next age,
    /// one advance at a time, required techs and finished buildings of the team; null = fine.
    /// </summary>
    public static string AgeProblem(AgeDef age, TechTeamData t, IEnumerable<Building> buildings, int team)
    {
        if (age == null) return "Unbekanntes Zeitalter";
        int current = AgeIndex(t);
        if (age.Index <= current) return "Dieses Zeitalter ist bereits erreicht";
        if (age.Index != current + 1) return $"Benötigt: Zeitalter {TechDatabase.Ages[current + 1].Name}";
        if (t?.Queue?.Any(j => IsAge(j.Id)) == true) return "Der Aufstieg läuft bereits";
        var missing = age.Requires.Where(r => t?.Has(r) != true).Select(NameOf).ToList();
        var list = buildings?.ToList() ?? new List<Building>();
        foreach (var b in age.Buildings)
            if (!Owns(b)) missing.Add(NameOf(b));
        if (age.BuildingsAny.Count > 0 && !age.BuildingsAny.Any(Owns)) missing.Add(AnyText(age)); // 0.49
        bool Owns(string b) => list.Any(x => x.Def == b && x.Construction == null && VillageRules.TeamOf(x) == team);
        return missing.Count > 0 ? $"Benötigt: {string.Join(", ", missing)}" : null;
    }

    /// <summary>0.49: "Holzgenerator oder Wasserrad", the buildings of which one is enough for the age ("" = none).</summary>
    public static string AnyText(AgeDef age) => string.Join(" oder ", (age?.BuildingsAny ?? new List<string>()).Select(NameOf));

    /// <summary>0.49: everything an age asks for besides its cost, for the research window.</summary>
    public static List<string> AgeNeeds(AgeDef age)
    {
        var needs = age.Requires.Concat(age.Buildings).Select(NameOf).ToList();
        if (age.BuildingsAny.Count > 0) needs.Add(AnyText(age));
        return needs;
    }

    /// <summary>"Es fehlt: 20 Holz (5 im Lager)" when the stockpile cannot pay, else null.</summary>
    public static string MissingCost(IEnumerable<BuildCost> cost, IReadOnlyDictionary<string, int> stock)
    {
        return PayRules.Missing(cost, new PaySource(item => VillageRules.CountIn(stock, item), null)); // 0.39: names the place
    }

    /// <summary>Status of a tech for a team; <paramref name="reason"/> explains Locked.</summary>
    public static TechStatus StatusOf(TechDef tech, TechTeamData t, out string reason)
    {
        reason = null;
        if (tech == null) return TechStatus.Locked;
        if (t?.Has(tech.Id) == true) return TechStatus.Done;
        if (GivenWorkerLevel(tech, t)) return TechStatus.Done; // 0.36: a level the workers already have (world start)
        var job = t?.Queue?.FirstOrDefault(j => j.Id == tech.Id);
        if (job != null) return IsRunning(job, t) ? TechStatus.Researching : TechStatus.Queued;
        reason = TechProblem(tech, t);
        return reason == null ? TechStatus.Available : TechStatus.Locked;
    }

    // ---------------------------------------------------------------- 0.36: worker intelligence as research

    /// <summary>"Nicht nötig: …" when the workers already have the tech's level (the world started there).</summary>
    public const string TextWorkerLevelGiven = "Nicht nötig: Die Arbeiter haben diese Stufe schon";

    /// <summary>The team's worker intelligence level as its tech data knows it (null = <see cref="IntelligenceRules.StartLevel"/>).</summary>
    public static int WorkerLevelOf(TechTeamData t) => Math.Clamp(t?.WorkerLevel ?? IntelligenceRules.StartLevel, 0, IntelligenceRules.MaxLevel);

    /// <summary>The highest worker level the team's researched techs give (0 = none).</summary>
    public static int ResearchedWorkerLevel(TechTeamData t)
    {
        int level = 0;
        foreach (var id in t?.Researched ?? new List<string>())
            if (TechDatabase.Get(id) is { WorkerLevel: > 0 } d && d.WorkerLevel > level) level = d.WorkerLevel;
        return level;
    }

    /// <summary>The worker tech of a level (null = none loaded).</summary>
    public static TechDef WorkerTech(int level) => level <= 0 ? null : TechDatabase.All.FirstOrDefault(d => d.WorkerLevel == level);

    /// <summary>True when a worker tech's level is already reached without it (not researched: the world started there).</summary>
    public static bool GivenWorkerLevel(TechDef tech, TechTeamData t) =>
        tech is { WorkerLevel: > 0 } && t?.Has(tech.Id) != true && WorkerLevelOf(t) >= tech.WorkerLevel;

    /// <summary>
    /// Fixed order of the worker techs: a level already reached is not needed, a level needs the one below it
    /// (researched or given by the world start); null = fine or not a worker tech.
    /// </summary>
    public static string WorkerTechProblem(TechDef tech, TechTeamData t)
    {
        if (tech is not { WorkerLevel: > 0 }) return null;
        int level = WorkerLevelOf(t);
        if (level >= tech.WorkerLevel) return TextWorkerLevelGiven;
        if (level < tech.WorkerLevel - 1) return $"Benötigt: {WorkerTech(tech.WorkerLevel - 1)?.Name ?? IntelligenceRules.LevelText(tech.WorkerLevel - 1)}";
        return null;
    }

    /// <summary>True for the first job of its building (the one being worked on); 0.49: an advance and a research run side by side.</summary>
    public static bool IsRunning(ResearchJob job, TechTeamData t) =>
        job != null && t?.Queue?.FirstOrDefault(j => SameLane(j, job)) == job;

    /// <summary>0.49: the two jobs wait for each other: same building, both research or both an advance into an age (which has its own lane).</summary>
    public static bool SameLane(ResearchJob a, ResearchJob b) => a != null && b != null && a.BuildingId == b.BuildingId && IsAge(a.Id) == IsAge(b.Id);

    /// <summary>0.49: jobs of one lane (research, or the advance) in a building.</summary>
    public static int LaneLength(TechTeamData t, long building, bool age) =>
        t?.Queue?.Count(j => j != null && j.BuildingId == building && IsAge(j.Id) == age) ?? 0;

    /// <summary>German text of an effect: "+5 Tragekraft der Arbeiter", "+15 % Sammelgeschwindigkeit".</summary>
    public static string EffectText(TechEffect e)
    {
        if (e == null) return "";
        string v = e.Value.ToString("+0.##;-0.##", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',');
        return e.Modifier switch
        {
            KeyCarry => $"{v} Tragekraft der Arbeiter",
            KeyGather => $"{v} % Sammelgeschwindigkeit",
            KeyGather + ".tree" => $"{v} % Holzfällen",
            KeyGather + ".rock" => $"{v} % Steinabbau",
            KeyMove => $"{v} % Laufgeschwindigkeit der Arbeiter",
            KeyBuild => $"{v} % Baugeschwindigkeit",
            KeyStorage => $"{v} % Lagerkapazität (Dorfzentrum und alle Lager)",
            StoreRules.KeyLevels => $"Schaltet eine Ausbaustufe „Lagerplatz“ frei (jedes Lager einzeln ausbauen, +{StoreRules.PercentPerLevel} % Platz)", // 0.36
            KeyResearch => $"{v} % Forschungsgeschwindigkeit",
            KeyTrain => $"{v} % Ausbildungstempo neuer Arbeiter",
            KeyProduction => $"{v} % Arbeitstempo von Mühle, Säge und Ofen",
            KeyFieldYield => $"{v} % Getreide je Ernte", // 0.49
            KeyToolDurability => $"{v} % Haltbarkeit der Werkzeuge",
            KeyTowerRange => $"{v} % Reichweite der Wachtürme",
            KeyTowerDamage => $"{v} % Schaden der Wachtürme",
            KeyWallHealth => $"{v} % Haltbarkeit von Palisaden, Toren und Türmen",
            KeyHeroDamage => $"{v} % Waffenschaden des Helden",
            DroneRules.KeyCarry => "Drohnen tragen Waren im Umkreis ihres Hafens", // 0.46
            DroneRules.KeyBuild => "Drohnen bauen und reparieren im Umkreis ihres Hafens",
            DroneRules.KeyNet => "Drohnenhäfen geben Waren aneinander weiter",
            DrillRules.KeySpeed => $"{v} % Tempo der Bohrtürme", // 0.46
            DrillRules.KeySurvey => "Bohrtürme auch abseits von Felswänden, wo der Boden erkundet ist",
            DrillRules.KeyGold => "Bohrtürme erreichen Goldvorkommen der Erz-Karte",
            DepositRules.KeyRefresh => $"Vorkommen im erkundeten Gebiet wachsen um {v.Replace("+", "")} % je Stunde nach",
            CartRules.KeyLoad => $"{v} % Tragkraft mit Handkarren", // 0.45
            MilitaryRules.KeyDamage => $"{v} % Schaden der Truppen", // 0.30 military
            MilitaryRules.KeyArmour => $"{v} Rüstung der Truppen",
            MilitaryRules.KeyHealth => $"{v} % Leben der Truppen",
            MilitaryRules.KeyRange => $"{v} % Reichweite der Bogenschützen",
            PortalRules.KeyFee => $"{v} % Portal-Reisekosten", // 0.37 portals
            PortalRules.KeyRange => $"{v} % Reichweite der Portale",
            _ => $"{e.Modifier} {v}",
        };
    }

    /// <summary>All effect lines of a tech (modifiers, then "Schaltet frei: …").</summary>
    public static List<string> EffectLines(TechDef tech)
    {
        var lines = (tech?.Effects ?? new List<TechEffect>()).Select(EffectText).ToList();
        if (tech?.Unlocks?.Count > 0) lines.Add("Schaltet frei: " + string.Join(", ", tech.Unlocks.Select(NameOf)));
        if (tech != null) lines.AddRange(ResearchPerks.Lines(tech.Id)); // 0.34: rule switches (Wetterkunde, Gedankenlenkung)
        return lines;
    }

    // ---------------------------------------------------------------- 0.15: research buildings, costs

    /// <summary>True for a building type that researches something: the town centre (ages) and every "building" of a tech or age.</summary>
    public static bool IsResearchBuilding(string defId) =>
        defId != null && (defId == VillageRules.TownCenter || TechDatabase.All.Any(t => BuildingOf(t.Id) == defId) || TechDatabase.Ages.Any(a => BuildingOf(a.Id) == defId));

    /// <summary>Research building types in window order: the town centre first, then by the earliest age they research in.</summary>
    public static List<string> ResearchBuildings()
    {
        var list = new List<string> { VillageRules.TownCenter };
        foreach (var t in TechDatabase.All.OrderBy(t => Math.Max(0, TechDatabase.AgeIndex(t.Age))))
        {
            string b = BuildingOf(t.Id);
            if (!list.Contains(b)) list.Add(b);
        }
        foreach (var a in TechDatabase.Ages)
            if (a.Building != null && !list.Contains(a.Building)) list.Add(a.Building);
        return list;
    }

    /// <summary>Techs researched in a building type (file order).</summary>
    public static List<TechDef> TechsOf(string buildingDefId) => TechDatabase.All.Where(t => BuildingOf(t.Id) == buildingDefId).ToList();

    /// <summary>
    /// 0.31: null when <paramref name="buildingDef"/> is the building type that researches the tech or age, else the
    /// German reason ("„Fälltechnik“ wird nur in der Schule erforscht"). Unknown building = refused too.
    /// </summary>
    public static string WrongBuildingProblem(string id, string buildingDef)
    {
        string where = BuildingOf(id);
        if (buildingDef == where) return null;
        string whereName = BuildingDatabase.Get(where)?.Name ?? where;
        return IsAge(id)
            ? $"Den Aufstieg nach „{NameOf(id)}“ gibt es nur im Gebäude „{whereName}“"
            : $"„{NameOf(id)}“ wird nur im Gebäude „{whereName}“ erforscht";
    }

    /// <summary>
    /// How a cost is paid (0.15): every entry first from the village stockpile, the rest from the hero's
    /// inventory (Nahrung only from the stockpile). Null if stockpile and inventory together are short.
    /// </summary>
    public static List<(string Item, int FromStock, int FromHero)> PaymentPlan(IEnumerable<BuildCost> cost, Func<string, int> stock, Func<string, int> hero)
    {
        var plan = new List<(string, int, int)>();
        foreach (var c in cost ?? Enumerable.Empty<BuildCost>())
        {
            int s = Math.Max(0, stock?.Invoke(c.Item) ?? 0);
            int h = Math.Max(0, hero?.Invoke(c.Item) ?? 0); // 0.39: food too (PayRules.PackCount)
            int fromStock = Math.Min(s, c.Amount), fromHero = c.Amount - fromStock;
            if (fromHero > h) return null;
            plan.Add((c.Item, fromStock, fromHero));
        }
        return plan;
    }

    /// <summary>"Es fehlt: 20 Holz (5 im Lager, 0 im Inventar)" when stockpile and hero inventory together cannot pay, else null.</summary>
    public static string MissingCost(IEnumerable<BuildCost> cost, Func<string, int> stock, Func<string, int> hero)
    {
        return PayRules.Missing(cost, new PaySource(stock, hero ?? (_ => 0))); // 0.39: names the places
    }

    /// <summary>One cost line with where it comes from: "100 Holz – Lager 80 + Held 20", "50 Nahrung – Lager 50", "… (fehlen 10)".</summary>
    public static string CostLine(BuildCost c, int stock, int hero)
    {
        if (c == null) return "";
        stock = Math.Max(0, stock);
        hero = Math.Max(0, hero);
        int fromStock = Math.Min(stock, c.Amount), fromHero = Math.Min(hero, c.Amount - fromStock);
        int missing = c.Amount - fromStock - fromHero;
        string from = fromHero > 0 ? $"Lager {fromStock} + Held {fromHero}" : $"Lager {fromStock}";
        return $"{c.Amount} {VillageRules.NameOf(c.Item)} – {from}" + (missing > 0 ? $" (fehlen {missing})" : "");
    }

    /// <summary>
    /// Before/after of a storage tech (0.15 tooltip): capacity per item and of Nahrung with the team's
    /// current bonus and with this tech's bonus added. <paramref name="itemBase"/>/<paramref name="foodBase"/>
    /// are the building capacities without research (StorageRules.Capacity); int.MaxValue = no limit.
    /// </summary>
    public static string StorageBeforeAfter(int itemBase, int foodBase, double currentPercent, double addPercent)
    {
        string Line(string what, int baseCap)
        {
            if (baseCap == int.MaxValue) return $"{what}: kein Limit";
            int now = ScaledCapacity(baseCap, currentPercent), then = ScaledCapacity(baseCap, currentPercent + addPercent);
            return $"{what}: {now} → {then}";
        }
        return "Lagerkapazität aller Lager (Dorfzentrum und jedes Lager):\n" + Line("je Rohstoff", itemBase) + "\n" + Line("je Lebensmittel", foodBase); // 0.32: per food item
    }

    /// <summary>Building capacity scaled by a "storage.capacity" percent (the authority's storage limits use the same rounding).</summary>
    public static int ScaledCapacity(int baseCap, double percent) =>
        baseCap == int.MaxValue ? int.MaxValue : (int)Math.Min(int.MaxValue - 1, Math.Round(baseCap * Factor(percent)));

    /// <summary>
    /// Storage capacity of a team per stockpile key as the authority enforces it (0.15 fix: the displays
    /// showed only the building capacity, so a "storage.capacity" bonus looked like more contents than room):
    /// StorageRules.Capacity scaled by the team's research bonus.
    /// </summary>
    public static int StorageCapacity(IEnumerable<Building> buildings, TechStore tech, int team, string key) =>
        ScaledCapacity(StorageRules.Capacity(buildings, team, key), tech?.Modifier(team, KeyStorage) ?? 0);

    /// <summary>Buildings whose "age" is exactly this age (the research window lists what an age unlocks).</summary>
    public static List<BuildingDef> BuildingsOfAge(AgeDef age) =>
        age == null ? new List<BuildingDef>() : BuildingDatabase.All.Where(b => Math.Max(0, TechDatabase.AgeIndex(b.Age)) == age.Index).ToList();
}

/// <summary>
/// Research state of all teams: the authority's state on a host/server (saved as entities/tech.json),
/// the mirror on a client. Keeps a cache of the modifier sums. Main thread only.
/// </summary>
public sealed class TechStore
{
    public const string FileName = "tech.json";
    const int FileVersion = 1;

    readonly Dictionary<int, TechTeamData> _teams = new();
    readonly Dictionary<(int, string), double> _modifiers = new();
    static readonly TechTeamData Empty = new();

    /// <summary>Raised with the team after any change.</summary>
    public event Action<int> Changed;

    public bool FromFile { get; private set; }
    public string LastError { get; private set; }

    public IReadOnlyCollection<TechTeamData> Teams => _teams.Values;

    /// <summary>The team's state (read only use; an empty state if the team has none yet).</summary>
    public TechTeamData Of(int team) => _teams.TryGetValue(team, out var t) ? t : Empty;

    /// <summary>The team's state for changes (created on first use).</summary>
    public TechTeamData Team(int team)
    {
        if (!_teams.TryGetValue(team, out var t)) _teams[team] = t = new TechTeamData { Team = team };
        return t;
    }

    /// <summary>Sum of a modifier key for a team (cached until the next change).</summary>
    public double Modifier(int team, string key)
    {
        if (string.IsNullOrEmpty(key)) return 0;
        if (_modifiers.TryGetValue((team, key), out double v)) return v;
        v = TechRules.ModifierSum(Of(team), key);
        _modifiers[(team, key)] = v;
        return v;
    }

    /// <summary>Call after changing a team's state from <see cref="Team"/>: clears the cache and raises Changed.</summary>
    public void Raise(int team)
    {
        _modifiers.Clear();
        Changed?.Invoke(team);
    }

    /// <summary>Replaces one team's state (mirror side: TechEvent).</summary>
    public void Set(TechTeamData data)
    {
        if (data == null || data.Team <= 0) return;
        _teams[data.Team] = Sanitize(data.Clone());
        Raise(data.Team);
    }

    public List<TechTeamData> ToData() => _teams.Values.OrderBy(t => t.Team).Select(t => t.Clone()).ToList();

    /// <summary>Replaces everything (snapshot on join, load) and raises Changed for every team.</summary>
    public void ReplaceAll(IEnumerable<TechTeamData> teams)
    {
        var old = _teams.Keys.ToList();
        _teams.Clear();
        foreach (var t in teams ?? Enumerable.Empty<TechTeamData>())
        {
            if (t == null || t.Team <= 0) continue;
            _teams[t.Team] = Sanitize(t.Clone());
        }
        _modifiers.Clear();
        foreach (var team in old.Union(_teams.Keys).ToList()) Changed?.Invoke(team);
    }

    static TechTeamData Sanitize(TechTeamData t)
    {
        t.Researched = (t.Researched ?? new List<string>()).Where(s => !string.IsNullOrEmpty(s)).Distinct().ToList();
        t.Queue = (t.Queue ?? new List<ResearchJob>()).Where(j => j != null && !string.IsNullOrEmpty(j.Id)).ToList();
        foreach (var j in t.Queue)
        {
            if (!double.IsFinite(j.Progress) || j.Progress < 0) j.Progress = 0;
            if (!double.IsFinite(j.Rate) || j.Rate < 0) j.Rate = 0; // 0.36
        }
        if (string.IsNullOrWhiteSpace(t.Age)) t.Age = null;
        return t;
    }

    sealed class FileDto
    {
        public int Version { get; set; }
        public List<TechTeamData> Teams { get; set; } = new();
    }

    /// <summary>Loads entities/tech.json (missing file = nothing researched; unreadable = empty, LastError).</summary>
    public void Load(string entitiesFolder)
    {
        _teams.Clear();
        _modifiers.Clear();
        FromFile = false;
        LastError = null;
        if (string.IsNullOrEmpty(entitiesFolder)) return;
        string path = Path.Combine(entitiesFolder, FileName);
        if (!File.Exists(path)) return;
        FromFile = true;
        try
        {
            var file = JsonSerializer.Deserialize<FileDto>(GameJson.StripBom(File.ReadAllText(path)), GameJson.Read)
                       ?? throw new InvalidDataException("empty document");
            if (file.Version > FileVersion) throw new InvalidDataException($"version {file.Version} is newer than {FileVersion}");
            ReplaceAll(file.Teams);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException)
        {
            _teams.Clear();
            LastError = $"{FileName}: unreadable, skipped ({e.Message})";
        }
    }

    /// <summary>0.20 async save: entities/tech.json serialised now (main thread; small), written by the <see cref="SaveWriter"/>.</summary>
    public SaveFile CaptureSave(string entitiesFolder)
    {
        if (string.IsNullOrEmpty(entitiesFolder)) throw new ArgumentException("no entities folder given");
        var file = new FileDto { Version = FileVersion, Teams = ToData() };
        int count = file.Teams.Count;
        string json = JsonSerializer.Serialize(file, GameJson.WriteIndented);
        return new SaveFile(Path.Combine(entitiesFolder, FileName), GameJson.Utf8(json),
            tmp =>
            {
                var back = JsonSerializer.Deserialize<FileDto>(File.ReadAllText(tmp), GameJson.Read);
                if (back == null || back.Version != FileVersion || (back.Teams?.Count ?? 0) != count)
                    throw new InvalidDataException("validation of the written tech file failed");
            });
    }

    /// <summary>Writes entities/tech.json now (temp file → validate → replace); problems go to LastError.</summary>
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
