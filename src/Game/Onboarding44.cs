using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Gnomeworks.Game;

// 0.44 (agent C) "Einstieg": the task list of a new world, the first-time tips and the key bar. Godot-free (also
// compiled into CoreTests). Data: data/tasks.json; the UI lives in src/UI/Onboard44*.cs, the binding in
// src/Main/MainOnboard44.cs. Everything is read from state the client already has (village stock, buildings, research
// of the local team), so it works the same in single player, as host and as a client; nothing goes over the network.

/// <summary>A goal of the task list (data/tasks.json).</summary>
public sealed class OnboardTaskDef
{
    public string Id { get; set; }
    public string Text { get; set; }
    public string Hint { get; set; }
    /// <summary>stock, build, jobs, research, age, wonder (<see cref="OnboardRules"/>).</summary>
    public string Kind { get; set; }
    public string Key { get; set; }
    public List<string> Keys { get; set; }
    public int Amount { get; set; }
    /// <summary>0.46: age index from which the task is in the list (0 = from the start).</summary>
    public int FromAge { get; set; }
}

/// <summary>A first-time tip (data/tasks.json): shown once per profile when its event happens first.</summary>
public sealed class OnboardTipDef
{
    public string Id { get; set; }
    public string Title { get; set; }
    public string Text { get; set; }
}

/// <summary>Tasks and tips of data/tasks.json.</summary>
public static class OnboardDatabase
{
    public const string FileName = "tasks.json";
    static List<OnboardTaskDef> _tasks = new();
    static List<OnboardTipDef> _tips = new();

    public static IReadOnlyList<OnboardTaskDef> Tasks => _tasks;
    public static IReadOnlyList<OnboardTipDef> Tips => _tips;
    public static List<string> Warnings { get; private set; } = new();

    public static OnboardTipDef Tip(string id) => _tips.FirstOrDefault(t => t.Id == id);

    public static void LoadFromJson(string json)
    {
        var warnings = new List<string>();
        var tasks = new List<OnboardTaskDef>();
        foreach (var t in GameJson.ReadList<OnboardTaskDef>(json, "tasks", warnings))
        {
            if (string.IsNullOrWhiteSpace(t.Id) || tasks.Any(o => o.Id == t.Id))
            {
                warnings.Add($"task '{t.Id}' without id or twice: skipped");
                continue;
            }
            if (!OnboardRules.Kinds.Contains(t.Kind))
            {
                warnings.Add($"task '{t.Id}': unknown kind '{t.Kind}'");
                continue;
            }
            t.Text = string.IsNullOrWhiteSpace(t.Text) ? t.Id : t.Text.Trim();
            t.Hint ??= "";
            t.Keys ??= new List<string>();
            if (t.Key != null && !t.Keys.Contains(t.Key)) t.Keys.Add(t.Key);
            if (t.Amount <= 0 && t.Kind is OnboardRules.Stock or OnboardRules.Build or OnboardRules.Research or OnboardRules.Age) t.Amount = 1;
            tasks.Add(t);
        }
        var tips = new List<OnboardTipDef>();
        foreach (var t in GameJson.ReadList<OnboardTipDef>(json, "tips", warnings))
        {
            if (string.IsNullOrWhiteSpace(t.Id) || tips.Any(o => o.Id == t.Id))
            {
                warnings.Add($"tip '{t.Id}' without id or twice: skipped");
                continue;
            }
            t.Title ??= "";
            t.Text ??= "";
            tips.Add(t);
        }
        _tasks = tasks;
        _tips = tips;
        Warnings = warnings;
    }
}

/// <summary>The profile part of the onboarding (GameSettings.Onboard, settings.json).</summary>
public sealed class OnboardSettings
{
    /// <summary>Task list shown (option "Aufgabenliste").</summary>
    public bool Tasks { get; set; } = true;
    /// <summary>First-time tips (option "Tipps").</summary>
    public bool Tips { get; set; } = true;
    /// <summary>Key bar: <see cref="OnboardRules.KeyBarAuto"/>, On or Off (option "Tastenleiste").</summary>
    public int KeyBar { get; set; }
    /// <summary>Simulated seconds played with the key bar on "automatisch" (it hides at <see cref="OnboardRules.KeyBarAutoSeconds"/>).</summary>
    public double KeyBarSeconds { get; set; }
    /// <summary>Ids of the tips already shown.</summary>
    public List<string> TipsSeen { get; set; } = new();

    public void Sanitize()
    {
        if (KeyBar is < OnboardRules.KeyBarAuto or > OnboardRules.KeyBarOff) KeyBar = OnboardRules.KeyBarAuto;
        if (!(KeyBarSeconds >= 0) || !double.IsFinite(KeyBarSeconds)) KeyBarSeconds = 0;
        TipsSeen = (TipsSeen ?? new List<string>()).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().ToList();
    }
}

/// <summary>The task list state of one world (world_state/tasks.json; a client keeps it per server).</summary>
public sealed class OnboardTaskState
{
    public const string FileName = "tasks.json";
    /// <summary>Ids of the ticked tasks (a tick stays even if the state goes back, e.g. the wood is used up).</summary>
    public List<string> Done { get; set; } = new();
    /// <summary>The list is folded to its title line.</summary>
    public bool Collapsed { get; set; }

    public bool IsDone(string id) => Done.Contains(id);

    /// <summary>All tasks of the data ticked.</summary>
    public bool AllDone(IReadOnlyList<OnboardTaskDef> tasks) => tasks.All(t => Done.Contains(t.Id));

    /// <summary>Reads the file; missing or broken = a new list.</summary>
    public static OnboardTaskState Load(string path)
    {
        try
        {
            if (path != null && File.Exists(path))
            {
                var s = JsonSerializer.Deserialize<OnboardTaskState>(File.ReadAllText(path), GameJson.Read);
                if (s != null)
                {
                    s.Done = (s.Done ?? new List<string>()).Where(d => !string.IsNullOrWhiteSpace(d)).Distinct().ToList();
                    return s;
                }
            }
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
        }
        return new OnboardTaskState();
    }

    /// <summary>Writes the file (folder created); false on an error.</summary>
    public bool Save(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        try
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, JsonSerializer.Serialize(this, GameJson.WriteIndented), new UTF8Encoding(false));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }
}

/// <summary>Where the hero is and what he does, for the keys of the key bar.</summary>
public enum OnboardKeyContext
{
    World,
    Build,
    Demolish,
    Cave,
    Units,
}

/// <summary>Rules of the task list, the tips and the key bar.</summary>
public static class OnboardRules
{
    public const string Stock = "stock", Build = "build", Jobs = "jobs", Research = "research", Age = "age", Wonder = "wonder";
    public static readonly HashSet<string> Kinds = new() { Stock, Build, Jobs, Research, Age, Wonder };

    /// <summary>0.46: the tasks in the list of a team at its age (the great goal of the last age comes late).</summary>
    public static List<OnboardTaskDef> Visible(IReadOnlyList<OnboardTaskDef> tasks, TechTeamData tech)
    {
        int age = tech == null ? 0 : TechRules.AgeIndex(tech);
        return tasks.Where(t => t.FromAge <= age).ToList();
    }

    public const int KeyBarAuto = 0, KeyBarOn = 1, KeyBarOff = 2;
    /// <summary>Names of the key bar choices in the options (index = mode).</summary>
    public static readonly string[] KeyBarChoices = { "Automatisch", "An", "Aus" };
    /// <summary>"Automatisch": the key bar hides after 30 minutes of play (simulated time).</summary>
    public const double KeyBarAutoSeconds = 30 * 60;

    /// <summary>
    /// Progress of a task for <paramref name="team"/>: (have, need); done when have ≥ need. "have" is capped at need
    /// for the display ("Holz sammeln 12/20").
    /// </summary>
    public static (int Have, int Need) Progress(OnboardTaskDef task, VillageStore village, IEnumerable<Building> buildings, TechTeamData tech, int team)
    {
        if (task == null) return (0, 1);
        int need = Math.Max(1, task.Amount);
        int have = task.Kind switch
        {
            Stock => task.Keys.Sum(k => village?.Count(team, k) ?? 0),
            Build => (buildings ?? Enumerable.Empty<Building>()).Count(b => b != null && b.Team == team && b.Construction == null && task.Keys.Contains(b.Def)),
            Jobs => JobsChanged(village, team) ? 1 : 0,
            Research => tech?.Researched?.Count(id => !TechRules.IsAge(id)) ?? 0,
            Age => tech == null ? 0 : TechRules.AgeIndex(tech),
            Wonder => (buildings ?? Enumerable.Empty<Building>()).Where(b => b != null && WonderRules.Is(b.Def) && VillageRules.TeamOf(b) == team).Select(WonderRules.Done).DefaultIfEmpty(0).Max(), // 0.46
            _ => 0,
        };
        return (Math.Clamp(have, 0, need), need);
    }

    public static bool IsDone(OnboardTaskDef task, VillageStore village, IEnumerable<Building> buildings, TechTeamData tech, int team)
    {
        var (have, need) = Progress(task, village, buildings, tech, team);
        return have >= need;
    }

    /// <summary>A job priority of the team differs from the start values (the player set the job board).</summary>
    public static bool JobsChanged(VillageStore village, int team)
    {
        var jobs = village?.Teams.FirstOrDefault(t => t.Team == team)?.Jobs;
        if (jobs == null) return false;
        foreach (var (key, start) in JobRules.DefaultPriorities)
            if (jobs.TryGetValue(key, out int p) && p != start) return true;
        return false;
    }

    /// <summary>Ticks every task the state now shows as done; returns the ids ticked by this call (in list order).</summary>
    public static List<string> Update(OnboardTaskState state, IReadOnlyList<OnboardTaskDef> tasks, VillageStore village, IEnumerable<Building> buildings, TechTeamData tech, int team)
    {
        var ticked = new List<string>();
        if (state == null || tasks == null) return ticked;
        var list = buildings as ICollection<Building> ?? buildings?.ToList();
        foreach (var t in tasks)
        {
            if (state.IsDone(t.Id) || !IsDone(t, village, list, tech, team)) continue;
            state.Done.Add(t.Id);
            ticked.Add(t.Id);
        }
        return ticked;
    }

    /// <summary>The line of a task: "Holz sammeln 12/20" (count only where more than one is needed and it is not done).</summary>
    public static string Line(OnboardTaskDef task, int have, int need, bool done) =>
        done || need <= 1 || task.Kind == Age ? task.Text : $"{task.Text} {have}/{need}";

    /// <summary>The tip should show now: tips on and not seen yet.</summary>
    public static bool TipDue(OnboardSettings s, string id) =>
        s != null && s.Tips && id != null && !s.TipsSeen.Contains(id) && OnboardDatabase.Tip(id) != null;

    /// <summary>Marks a tip as seen; false if it was seen before.</summary>
    public static bool MarkSeen(OnboardSettings s, string id)
    {
        if (s == null || id == null || s.TipsSeen.Contains(id)) return false;
        s.TipsSeen.Add(id);
        return true;
    }

    /// <summary>The key bar is shown by the setting (and, on "Automatisch", the time played with it).</summary>
    public static bool KeyBarVisible(OnboardSettings s) =>
        s != null && (s.KeyBar == KeyBarOn || (s.KeyBar == KeyBarAuto && s.KeyBarSeconds < KeyBarAutoSeconds));

    /// <summary>
    /// Adds simulated play seconds on "Automatisch" (other modes keep the counter); true when this call crossed the
    /// limit (the settings should be saved then).
    /// </summary>
    public static bool AddPlay(OnboardSettings s, double seconds)
    {
        if (s == null || s.KeyBar != KeyBarAuto || !(seconds > 0) || s.KeyBarSeconds >= KeyBarAutoSeconds) return false;
        s.KeyBarSeconds += seconds;
        return s.KeyBarSeconds >= KeyBarAutoSeconds;
    }

    /// <summary>
    /// (key, action) pairs of the key bar for the situation; <paramref name="describe"/> names an action's binding
    /// ("" = unbound: left out).
    /// </summary>
    public static List<(string Key, string Action)> KeyBarItems(OnboardKeyContext context, Func<string, string> describe)
    {
        var items = new List<(string, string)>();
        void Add(string action, string text)
        {
            string key = action == KeyText.Move ? KeyText.Resolve("{key:move}", describe) : describe?.Invoke(action);
            if (!string.IsNullOrEmpty(key) && key != KeyText.Unbound) items.Add((key, text));
        }
        switch (context)
        {
            case OnboardKeyContext.Build:
                Add("select", "setzen");
                Add("build_rotate", "drehen");
                Add("toggle_build", "schließen");
                break;
            case OnboardKeyContext.Demolish:
                Add("select", "abreißen/markieren");
                Add("toggle_demolish", "beenden");
                break;
            case OnboardKeyContext.Cave:
                Add(KeyText.Move, "laufen");
                Add("select", "zuschlagen/benutzen");
                Add("attack_nearest", "Gegner angreifen");
                Add(DodgeRules.Action, "ausweichen"); // 0.49
                Add("ability_1", "Kampfschrei");
                Add("toggle_inventory", "Inventar");
                break;
            case OnboardKeyContext.Units:
                Add("command", "Befehl");
                Add("troop_stance", "Haltung");
                Add("troop_hold", "Stellung halten");
                Add("troop_patrol", "Patrouille");
                Add("select_next_villager", "nächster Bewohner");
                break;
            default:
                Add(KeyText.Move, "laufen");
                Add("command", "Befehl");
                Add("select", "auswählen");
                Add("toggle_build", "Bauen");
                Add("toggle_inventory", "Inventar");
                Add("toggle_map", "Karte");
                Add("cam_to_hero", "Kamera zum Helden");
                break;
        }
        return items;
    }
}
