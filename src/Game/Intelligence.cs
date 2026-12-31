using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// Worker intelligence: how much the workers of a team do on their own. The level comes from the world's start level
// ("Neue Welt") and village research (town centre, data/techs.json "workerLevel" 1..5, in this order). The player may hold
// single workers lower (Unit.Mind, unit panel "Arbeiter-Stufe"); the lower of both counts (Effective).
//   0 Befehle:            an order is done once (one tree, pile, field round, site), then the worker waits. At a workplace he
//                         is employed and stays; what he makes stays there until somebody is sent to carry it.
//   1 Wiederholen:        the order is repeated in its surroundings (next tree, pile, site; the same field). No job board.
//   2 Dorf koordiniert:   idle workers take jobs from the board by priority, everybody only his own; carriers fetch a
//                         product when a building's output is full and bring material when it is used up (Transport.cs).
//   3 Selbstständig:      carriers set out earlier (75 % full, 25 % left), worn tools are swapped in time.
//   4 Programmierbar:     if-then rules of the player: priorities, least and most workers, squads, pauses, alarm.
//   5 Vernetzt:           0.46: every job goes to the free worker with the shortest way to it (GameAuthority.Network46.cs),
//                         and jobs are offered twice as far.
// The rules are saved with the village (VillageTeamData.Rules) and synced with WorkerRulesEvent; the authority side is
// src/Net/GameAuthority.Intelligence.cs. Godot-free (also compiled into CoreTests).

/// <summary>One if-then rule of a team: "Wenn &lt;Subject&gt; &lt; / &gt; &lt;Amount&gt;, dann &lt;Action&gt;".</summary>
public sealed class WorkerRule
{
    /// <summary>Stockpile key (item id, "village.food", "village.water") or one of IntelligenceRules.Enemies, Idle, Workers, Output, Season, Night.</summary>
    public string Subject { get; set; } = "item.wood";
    /// <summary>What the subject is about: a job category (Workers), a building id or null = any (Output), "0".."3" (Season).</summary>
    public string Param { get; set; }
    /// <summary>True: "kleiner als", false: "größer als". Season and Night: true = "nicht".</summary>
    public bool Below { get; set; } = true;
    public int Amount { get; set; } = 50;
    /// <summary>Stock subjects: <see cref="Amount"/> is percent of the storage capacity.</summary>
    public bool Percent { get; set; }
    /// <summary>One of IntelligenceRules.Action….</summary>
    public string Action { get; set; } = IntelligenceRules.ActionPriority;
    /// <summary>Job category key (JobRules.Keys) of a priority, least, most or squad rule.</summary>
    public string Category { get; set; } = "wood";
    /// <summary>Priority 0..5 (priority rule) or a number of workers.</summary>
    public int Value { get; set; } = JobRules.VeryHigh;
    /// <summary>Building id of a pause or run rule.</summary>
    public string Building { get; set; }

    public WorkerRule Clone() => (WorkerRule)MemberwiseClone();

    public bool SameAs(WorkerRule o) => o != null && Subject == o.Subject && Param == o.Param && Below == o.Below && Amount == o.Amount && Percent == o.Percent
                                        && Action == o.Action && Category == o.Category && Value == o.Value && Building == o.Building;
}

/// <summary>The rules of a team and their state (saved in village.json, sent with WorkerRulesEvent and the snapshot).</summary>
public sealed class WorkerRulesData
{
    /// <summary>Intelligence level of the team's workers (the authority keeps it up to date from the research).</summary>
    public int Level { get; set; } = IntelligenceRules.StartLevel;
    public List<WorkerRule> Rules { get; set; } = new();
    /// <summary>Indices of the rules that hold right now.</summary>
    public List<int> Active { get; set; } = new();
    /// <summary>True while a rule's alarm keeps the workers in the town centre.</summary>
    public bool RuleAlarm { get; set; }
    /// <summary>The level the team started with (world option "Arbeiter").</summary>
    public int Start { get; set; } = IntelligenceRules.StartLevel;
    /// <summary>Carriers the player wants (null = the village decides by the priority of "Transport", TransportRules.Quota).</summary>
    public int? Porters { get; set; }
    /// <summary>0.51 the clan's choice for "Feierabend" in the running world (NightRestCommand); null = as the world was made (WorldConfig.NightRest).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? NightRest { get; set; }

    public WorkerRulesData Clone() => new()
    {
        Level = Level,
        Rules = (Rules ?? new List<WorkerRule>()).Where(r => r != null).Select(r => r.Clone()).ToList(),
        Active = new List<int>(Active ?? new List<int>()),
        RuleAlarm = RuleAlarm,
        Start = Start,
        Porters = Porters,
        NightRest = NightRest,
    };

    public bool IsActive(int index) => Active != null && Active.Contains(index);
}

/// <summary>Numbers, texts and the pure rule logic of worker intelligence (authority, client windows and tests).</summary>
public static class IntelligenceRules
{
    /// <summary>The level as long as nothing else is known (no rules yet, worlds saved without one).</summary>
    public const int StartLevel = 0;
    /// <summary>Levels (file header); <see cref="MaxStart"/> = the highest a world may start with.</summary>
    public const int OrdersLevel = 0, RepeatLevel = 1, BoardLevel = 2, PlanLevel = 3, ProgramLevel = 4, NetworkLevel = 5, MaxLevel = NetworkLevel, MaxStart = BoardLevel;
    /// <summary>0.52.1: start level of a new world without another choice: workers repeat orders, "Dorf koordiniert" is the first step to research.</summary>
    public const int WorldStart = RepeatLevel;
    /// <summary>Unit.Mind values: 0 = the team's level, 1..3 = held at level 0..2.</summary>
    public const byte MindTeam = 0;
    public const string ActionPriority = "priority", ActionLeast = "least", ActionMost = "most", ActionSquad = "squad",
        ActionPause = "pause", ActionRun = "run", ActionAlarm = "alarm";
    public static readonly string[] Actions = { ActionPriority, ActionLeast, ActionMost, ActionSquad, ActionPause, ActionRun, ActionAlarm };
    /// <summary>Subject "Feinde im Dorf": hostile units within <see cref="VillageRadius"/> of a drop-off of the team.</summary>
    public const string Enemies = "enemies";
    /// <summary>Subjects about the village itself: idle workers, workers in a category, buildings with a full output, season, night.</summary>
    public const string Idle = "idle", Workers = "workers", Output = "output", Season = "season", Night = "night";
    /// <summary>Rules of a team, and how many of them the player may add himself (0.54: the rest is room for RulePresets).</summary>
    public const int MaxRules = 28, MaxOwnRules = 16;
    public const int MaxSquad = 20, MaxWorkers = 999;
    public const int MaxAmount = 100000;
    /// <summary>The rules are looked at this often (seconds of play time).</summary>
    public const double EvalSeconds = 1.0;
    /// <summary>Enemies within this distance (m) of a town centre or storehouse count as "im Dorf".</summary>
    public const double VillageRadius = 40;
    /// <summary>A rule about enemies, workers or outputs lets go only after this many seconds without its condition (no flapping).</summary>
    public const double CalmSeconds = 10;
    /// <summary>A "least workers" rule takes workers from other jobs at most this often (s).</summary>
    public const double PullSeconds = 30;
    /// <summary>Level 3: a tool with less durability left than this share is swapped at the drop-off (ToolMakingRules.LowShare).</summary>
    public const float ToolSwapShare = ToolMakingRules.LowShare;

    public const string TextNeedsRules = "Regeln brauchen Arbeiter-Stufe 4 „Programmierbar“ (Forschung im Dorfzentrum)";
    public const string TextPaused = "Pausiert (Arbeiterregel)";
    public const string TextSaved = "Regeln übernommen";

    /// <summary>German name of a level.</summary>
    public static string Name(int level) => level switch
    {
        <= OrdersLevel => "Befehle",
        RepeatLevel => "Wiederholen",
        BoardLevel => "Dorf koordiniert",
        PlanLevel => "Selbstständig",
        ProgramLevel => "Programmierbar",
        _ => "Vernetzt",
    };

    /// <summary>One plain sentence: what the workers do at a level.</summary>
    public static string Description(int level) => level switch
    {
        <= OrdersLevel => "Arbeiter tun nur, was du befiehlst: ein Ziel einmal, dann warten sie; im Betrieb bleiben sie und arbeiten.",
        RepeatLevel => "Arbeiter wiederholen deinen Befehl in der Umgebung: nächster Baum, nächste Baustelle, dasselbe Feld.",
        BoardLevel => "Untätige Arbeiter holen sich selbst Arbeit nach deiner Priorität; Träger laufen, wenn ein Ausgang voll oder Material verbraucht ist.",
        PlanLevel => "Arbeiter denken voraus: Träger laufen schon bei 75 % vollem Ausgang und 25 % Material, Werkzeug wird rechtzeitig getauscht.",
        NetworkLevel => "Das Dorf denkt gemeinsam: Jeden Auftrag übernimmt der freie Arbeiter mit dem kürzesten Weg, auch vom anderen Ende des Dorfes.",
        _ => "Arbeiter befolgen deine Wenn-dann-Regeln: Priorität, Mindest- und Höchstzahl, Trupps, Pausen und Alarm.",
    };

    /// <summary>What a level adds to the one before (research, tooltips).</summary>
    public static string Adds(int level) => level switch
    {
        <= OrdersLevel => "",
        RepeatLevel => "Befehle werden in der Umgebung wiederholt",
        BoardLevel => "Arbeitsverteilung nach Priorität und Träger für volle Betriebe",
        PlanLevel => "Träger laufen früher, Werkzeug wird rechtzeitig getauscht",
        NetworkLevel => "Der Arbeiter mit dem kürzesten Weg bekommt den Auftrag, Aufträge reichen doppelt so weit",
        _ => "Wenn-dann-Regeln, Trupps, Pausen und automatischer Alarm",
    };

    /// <summary>"Stufe 3 – Selbstständig".</summary>
    public static string LevelText(int level) => $"Stufe {Math.Clamp(level, 0, MaxLevel)} – {Name(level)}";

    /// <summary>A start level the world option offers (others are clamped).</summary>
    public static int ClampStart(int start) => Math.Clamp(start, 0, MaxStart);

    /// <summary>the level a worker is held at (Unit.Mind 1..3 = 0..2), or -1 = the team's level.</summary>
    public static int CapOf(byte mind) => mind is >= 1 and <= 3 ? mind - 1 : -1;

    /// <summary>Unit.Mind for a cap (-1 = the team's level, 0..2 = held there).</summary>
    public static byte MindOf(int cap) => cap is >= 0 and <= BoardLevel ? (byte)(cap + 1) : MindTeam;

    /// <summary>the level a worker acts on: the team's level, or lower if the player holds it there.</summary>
    public static int Effective(int teamLevel, byte mind)
    {
        int cap = CapOf(mind);
        int level = Math.Clamp(teamLevel, 0, MaxLevel);
        return cap >= 0 ? Math.Min(level, cap) : level;
    }

    /// <summary>true when the job board may give the worker work (level 2 and up).</summary>
    public static bool UsesBoard(int level) => level >= BoardLevel;

    /// <summary>true when a finished order is repeated in its work area (level 1 and up).</summary>
    public static bool Repeats(int level) => level >= RepeatLevel;

    /// <summary>unit panel: the choices of "Arbeiter-Stufe" (cap, label, tooltip).</summary>
    public static readonly (int Cap, string Label, string Tooltip)[] MindChoices =
    {
        (-1, "Wie das Dorf", "Der Arbeiter arbeitet auf der vollen Arbeiter-Stufe des Dorfes."),
        (OrdersLevel, "Befehle", $"Arbeiter-Stufe 0: {Description(OrdersLevel)}\nGut als Reserve, die das Dorf nie verplant."),
        (RepeatLevel, "Wiederholen", $"Arbeiter-Stufe 1: {Description(RepeatLevel)}"),
        (BoardLevel, "Dorf koordiniert", $"Arbeiter-Stufe 2: {Description(BoardLevel)}"),
    };

    /// <summary>"Wie das Dorf" / "Nur Befehle" … for a Unit.Mind value.</summary>
    public static string MindText(byte mind)
    {
        int cap = CapOf(mind);
        foreach (var c in MindChoices)
            if (c.Cap == cap) return c.Label;
        return MindChoices[0].Label;
    }

    /// <summary>The next level, what it adds and how to get it, or null at the top.</summary>
    public static string NextText(int level)
    {
        if (level >= MaxLevel) return null;
        var tech = TechRules.WorkerTech(level + 1);
        return $"Danach: {LevelText(level + 1)} – {Adds(level + 1)}. Forschung im Dorfzentrum{(tech != null ? $": „{tech.Name}“" : "")}";
    }

    /// <summary>What a player reads shortly after the start while his workers do not look for work themselves.</summary>
    public static string StartHint(int level) => level >= BoardLevel ? null : $"Deine Arbeiter stehen auf {LevelText(level)}.\n{Description(level)}\n{NextText(level)}";

    /// <summary>Tooltip of the level line: what the level means and how to reach the next one.</summary>
    public static string Tooltip(WorkerRulesData d)
    {
        int level = d?.Level ?? StartLevel;
        string s = $"{LevelText(level)}: {Description(level)}";
        if (NextText(level) is { } next) s += "\n" + next;
        s += "\nEinzelne Arbeiter kannst du in ihrer Leiste bei „Arbeiter-Stufe“ niedriger halten.";
        return s;
    }

    /// <summary>"Arbeiter-Stufe 2 – Aufgabenwahl" for a worker (with "(gehalten: Nur Befehle)" when held below the team).</summary>
    public static string UnitText(int teamLevel, byte mind)
    {
        int eff = Effective(teamLevel, mind);
        string s = $"Arbeiter-{LevelText(eff)}";
        if (CapOf(mind) >= 0) s += $" (gehalten: {MindText(mind)})";
        return s;
    }

    /// <summary>True when a worker of this level swaps a tool with this much durability left at the drop-off.</summary>
    public static bool SwapsTool(int level, string item, int wear) =>
        level >= PlanLevel && item != null && ToolWear.Max(item) > 0 && ToolWear.Fraction(item, wear) < ToolSwapShare;

    /// <summary>The subject is a stockpile key (count or percent of the capacity).</summary>
    public static bool IsStock(string subject) => subject is not (Enemies or Idle or Workers or Output or Season or Night);
    /// <summary>The subject is true or false (value 1 or 0): no number to compare.</summary>
    public static bool IsState(string subject) => subject is Season or Night;

    /// <summary>A stock rule lets go only this far beyond its threshold (no flapping around it).</summary>
    public static int Margin(WorkerRule r) => r == null || !IsStock(r.Subject) ? 0 : Math.Max(1, r.Amount / 10);

    /// <summary>True when the condition is met ("Holz &lt; 50" and 49 Holz).</summary>
    public static bool Condition(WorkerRule r, int value) => r != null && (r.Below ? value < r.Amount : value > r.Amount);

    /// <summary>
    /// The next state of a rule: a free rule holds as soon as its condition is met; a holding rule lets go when the value is
    /// beyond the threshold by <see cref="Margin"/> and (enemies, workers, outputs) after <see cref="CalmSeconds"/> without its condition.
    /// <paramref name="calm"/> counts the seconds the condition has not been met (updated here).
    /// </summary>
    public static bool Step(WorkerRule r, int value, bool held, ref double calm, double dt)
    {
        if (r == null) return false;
        bool cond = Condition(r, value);
        calm = cond ? 0 : calm + Math.Max(0, dt);
        if (!held) return cond;
        if (cond) return true;
        int m = Margin(r);
        bool beyond = r.Below ? value >= (long)r.Amount + m : value <= (long)r.Amount - m;
        if (!beyond) return true;
        return !IsStock(r.Subject) && !IsState(r.Subject) && calm < CalmSeconds;
    }

    /// <summary>A rule as the authority accepts it (clamped values; null if it makes no sense).</summary>
    public static WorkerRule Clean(WorkerRule r)
    {
        if (r == null || string.IsNullOrWhiteSpace(r.Subject) || r.Subject.Length > 64) return null;
        var c = r.Clone();
        c.Subject = c.Subject.Trim();
        c.Amount = Math.Clamp(c.Amount, 0, MaxAmount);
        c.Percent &= IsStock(c.Subject) && c.Subject != VillageRules.Food; // all food together has no capacity
        if (c.Percent) c.Amount = Math.Min(c.Amount, 100);
        switch (c.Subject)
        {
            case Workers:
                if (JobRules.Parse(c.Param) == null) return null;
                break;
            case Output:
                if (string.IsNullOrEmpty(c.Param)) c.Param = null;
                else if (!TransportRules.Applies(BuildingDatabase.Get(c.Param))) return null;
                break;
            case Season:
                if (!int.TryParse(c.Param, out int season) || season is < 0 or > 3) return null;
                break;
            default:
                c.Param = null;
                break;
        }
        if (IsState(c.Subject)) c.Amount = c.Below ? 1 : 0; // value 1 = it is so: "< 1" = not, "> 0" = yes
        if (Array.IndexOf(Actions, c.Action) < 0) c.Action = ActionPriority;
        if (c.Action is ActionPause or ActionRun)
        {
            if (!CanPause(BuildingDatabase.Get(c.Building))) return null;
            c.Category = null;
            c.Value = 0;
            return c;
        }
        c.Building = null;
        if (c.Action == ActionAlarm)
        {
            c.Category = null;
            c.Value = 0;
            return c;
        }
        if (JobRules.Parse(c.Category) == null) return null;
        c.Value = c.Action switch
        {
            ActionSquad => Math.Clamp(c.Value, 1, MaxSquad),
            ActionLeast or ActionMost => Math.Clamp(c.Value, 0, MaxWorkers),
            _ => Math.Clamp(c.Value, 0, JobRules.MaxPriority),
        };
        return c;
    }

    /// <summary>A building type a rule may pause: workers are employed there (no towers).</summary>
    public static bool CanPause(BuildingDef def) => def != null && def.WorkerSlots > 0 && !DefenseRules.IsTower(def);

    /// <summary>The rules as the authority accepts them (at most <see cref="MaxRules"/>, nonsense dropped).</summary>
    public static List<WorkerRule> Clean(IEnumerable<WorkerRule> rules) =>
        (rules ?? Enumerable.Empty<WorkerRule>()).Select(Clean).Where(r => r != null).Take(MaxRules).ToList();

    /// <summary>German name of a subject ("Holz", "Nahrung", "Feinde im Dorf").</summary>
    public static string SubjectName(string subject) => subject switch
    {
        Enemies => "Feinde im Dorf",
        Idle => "Untätige Arbeiter",
        Workers => "Arbeiter bei",
        Output => "Ausgang voll",
        Season => "Jahreszeit",
        Night => "Nacht",
        _ => VillageRules.NameOf(subject),
    };

    /// <summary>Subjects the rule window offers: stockpile keys, then the village itself.</summary>
    public static readonly string[] Subjects = { "item.wood", "item.stone", VillageRules.Food, VillageRules.Water, "item.planks", "item.grain", Workers, Idle, Output, Season, Night, Enemies };

    static string BuildingName(string id) => BuildingDatabase.Get(id)?.Name ?? id;
    static string CategoryName(string key) => JobRules.Parse(key) is { } c ? JobRules.NameOf(c) : key;
    static string WorkersText(int n) => Plural.Workers(n);

    /// <summary>"Priorität Holz: Sehr hoch" / "mindestens 3 Arbeiter: Nahrung" / "Mühle pausieren" / "Alarm".</summary>
    public static string ActionText(WorkerRule r) => r?.Action switch
    {
        null => "",
        ActionAlarm => "Alarm",
        ActionPause => $"{BuildingName(r.Building)} pausieren",
        ActionRun => $"{BuildingName(r.Building)} weiter betreiben",
        ActionSquad => Plural.Text(r.Value, "Trupp von {0} Arbeiter: {1}", "Trupp von {0} Arbeitern: {1}", CategoryName(r.Category)),
        ActionLeast => $"mindestens {WorkersText(r.Value)}: {CategoryName(r.Category)}",
        ActionMost => $"höchstens {WorkersText(r.Value)}: {CategoryName(r.Category)}",
        _ => $"Priorität {CategoryName(r.Category)}: {JobRules.PriorityText(r.Value)}",
    };

    /// <summary>"Holz &lt; 20 %" / "Arbeiter bei Holz &lt; 3" / "Jahreszeit ist Winter".</summary>
    public static string ConditionText(WorkerRule r)
    {
        if (r == null) return "";
        string cmp = $"{(r.Below ? "<" : ">")} {r.Amount}{(r.Percent ? " %" : "")}";
        return r.Subject switch
        {
            Night => r.Below ? "es Tag ist" : "es Nacht ist",
            Season => $"die Jahreszeit {(r.Below ? "nicht " : "")}{SeasonRules.Name(int.TryParse(r.Param, out int s) ? s : 0)} ist",
            Workers => $"Arbeiter bei {CategoryName(r.Param)} {cmp}",
            Output => $"{(r.Param == null ? "Betriebe" : BuildingName(r.Param))} mit vollem Ausgang {cmp}",
            _ => $"{SubjectName(r.Subject)} {cmp}",
        };
    }

    /// <summary>"Wenn Holz &lt; 50, dann Priorität Holz: Sehr hoch".</summary>
    public static string Text(WorkerRule r) => r == null ? "" : $"Wenn {ConditionText(r)}, dann {ActionText(r)}";

    static IEnumerable<WorkerRule> Holding(WorkerRulesData d, int level)
    {
        if (d?.Rules == null || level < ProgramLevel) yield break;
        for (int i = 0; i < d.Rules.Count; i++)
            if (d.Rules[i] != null && d.IsActive(i)) yield return d.Rules[i];
    }

    /// <summary>Least (<paramref name="action"/> = ActionLeast) or most workers per category by the holding rules (-1 = none; the later rule wins).</summary>
    public static int[] Limits(WorkerRulesData d, int level, string action)
    {
        var o = new int[JobRules.CategoryCount];
        Array.Fill(o, -1);
        foreach (var r in Holding(d, level))
            if (r.Action == action && JobRules.Parse(r.Category) is { } c) o[(int)c] = Math.Clamp(r.Value, 0, MaxWorkers);
        return o;
    }

    /// <summary>Building types the holding rules pause (a later "weiter betreiben" wins), or null.</summary>
    public static HashSet<string> Paused(WorkerRulesData d, int level)
    {
        HashSet<string> set = null;
        foreach (var r in Holding(d, level))
            if (r.Action == ActionPause) (set ??= new HashSet<string>()).Add(r.Building);
            else if (r.Action == ActionRun) set?.Remove(r.Building);
        return set is { Count: > 0 } ? set : null;
    }

    /// <summary>The priority each category gets from the holding priority rules (-1 = none; the later rule wins).</summary>
    public static int[] Overrides(WorkerRulesData d, int level)
    {
        var o = new int[JobRules.CategoryCount];
        Array.Fill(o, -1);
        foreach (var r in Holding(d, level))
            if (r.Action == ActionPriority && JobRules.Parse(r.Category) is { } c) o[(int)c] = Math.Clamp(r.Value, 0, JobRules.MaxPriority);
        return o;
    }

    /// <summary>Category of the squad a unit belongs to (Unit.Squad = rule index + 1), or null.</summary>
    public static JobCategory? SquadCategory(WorkerRulesData d, int squad)
    {
        if (squad <= 0 || d?.Rules == null || squad > d.Rules.Count) return null;
        var r = d.Rules[squad - 1];
        return r?.Action == ActionSquad ? JobRules.Parse(r.Category) : null;
    }

    /// <summary>"Trupp Nahrung (Regel 2)" for a unit, or null.</summary>
    public static string SquadText(WorkerRulesData d, int squad) =>
        SquadCategory(d, squad) is { } c ? $"Trupp {JobRules.NameOf(c)} (Regel {squad})" : null;

    /// <summary>"Arbeiter-Stufe 3 – Regeln" plus the active rules ("2 Regeln aktiv").</summary>
    public static string Summary(WorkerRulesData d)
    {
        int level = d?.Level ?? StartLevel;
        int rules = d?.Rules?.Count ?? 0, active = d?.Active?.Count ?? 0;
        string s = $"Arbeiter-{LevelText(level)}";
        if (level < ProgramLevel) return s;
        s += rules == 0 ? " · keine Regeln" : Plural.Text(rules, " · {0} Regel, {1} aktiv", " · {0} Regeln, {1} aktiv", active);
        if (d?.RuleAlarm == true) s += " · Alarm durch Regel";
        return s;
    }
}
