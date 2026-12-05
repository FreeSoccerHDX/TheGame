using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularSandbox.Game;

// 0.17 worker intelligence (roadmap stage 39, concept 8.4). The intelligence level of a team's workers comes from the
// hero skill tree "Führung" (data/skills.json: nodes with "intelligence": 3 or 4; K8). It applies to every unit of the
// team (K16); the level of the team that owns the units counts (K47). Levels 0-2 are the job board of 0.11/0.12
// (direct orders, repeated work, own choice of open jobs by priority): every team starts at level 2.
//   3 Regeln:       workers plan ahead (inputs of production buildings are brought from 90 % down instead of 50 %;
//                   a nearly worn tool is swapped for a fresh one from the stockpile at the drop-off) and follow the
//                   player's if-then rules with thresholds ("Holz < 50 → Holz: Sehr hoch").
//   4 Koordination: rules may also form squads ("Nahrung < 40 → Trupp von 3 Arbeitern: Nahrung") and sound the alarm
//                   ("Feinde im Dorf > 0 → Alarm": everybody shelters in the town centre and mans the towers,
//                   automatic all-clear once the village was calm for a while).
// The rules are saved with the village (VillageTeamData.Rules) and synced with WorkerRulesEvent; the authority side is
// src/Net/GameAuthority.Intelligence.cs. Godot-free (also compiled into CoreTests).

/// <summary>One if-then rule of a team: "Wenn &lt;Subject&gt; &lt; / &gt; &lt;Amount&gt;, dann &lt;Action&gt;".</summary>
public sealed class WorkerRule
{
    /// <summary>Stockpile key (item id, "village.food", "village.water") or <see cref="IntelligenceRules.Enemies"/>.</summary>
    public string Subject { get; set; } = "item.wood";
    /// <summary>True: "kleiner als", false: "größer als".</summary>
    public bool Below { get; set; } = true;
    public int Amount { get; set; } = 50;
    /// <summary><see cref="IntelligenceRules.ActionPriority"/>, <see cref="IntelligenceRules.ActionSquad"/> or <see cref="IntelligenceRules.ActionAlarm"/>.</summary>
    public string Action { get; set; } = IntelligenceRules.ActionPriority;
    /// <summary>Job category key (JobRules.Keys) of a priority or squad rule.</summary>
    public string Category { get; set; } = "wood";
    /// <summary>Priority 0..5 (priority rule) or squad size (squad rule).</summary>
    public int Value { get; set; } = JobRules.VeryHigh;

    public WorkerRule Clone() => (WorkerRule)MemberwiseClone();

    public bool SameAs(WorkerRule o) => o != null && Subject == o.Subject && Below == o.Below && Amount == o.Amount && Action == o.Action
                                        && Category == o.Category && Value == o.Value;
}

/// <summary>The rules of a team and their state (saved in village.json, sent with WorkerRulesEvent and the snapshot).</summary>
public sealed class WorkerRulesData
{
    /// <summary>Intelligence level of the team's workers (the authority keeps it up to date from the heroes' skills).</summary>
    public int Level { get; set; } = IntelligenceRules.BaseLevel;
    public List<WorkerRule> Rules { get; set; } = new();
    /// <summary>Indices of the rules that hold right now.</summary>
    public List<int> Active { get; set; } = new();
    /// <summary>True while a rule's alarm keeps the workers in the town centre.</summary>
    public bool RuleAlarm { get; set; }

    public WorkerRulesData Clone() => new()
    {
        Level = Level,
        Rules = (Rules ?? new List<WorkerRule>()).Where(r => r != null).Select(r => r.Clone()).ToList(),
        Active = new List<int>(Active ?? new List<int>()),
        RuleAlarm = RuleAlarm,
    };

    public bool IsActive(int index) => Active != null && Active.Contains(index);
}

/// <summary>Numbers, texts and the pure rule logic of worker intelligence (authority, client windows and tests).</summary>
public static class IntelligenceRules
{
    public const int BaseLevel = 2, MaxLevel = 4;
    public const int RulesLevel = 3, CoordinationLevel = 4;
    public const string ActionPriority = "priority", ActionSquad = "squad", ActionAlarm = "alarm";
    /// <summary>Subject "Feinde im Dorf": hostile units within <see cref="VillageRadius"/> of a drop-off of the team.</summary>
    public const string Enemies = "enemies";
    public const int MaxRules = 8;
    public const int MaxSquad = 20;
    public const int MaxAmount = 100000;
    /// <summary>The rules are looked at this often (seconds of play time).</summary>
    public const double EvalSeconds = 1.0;
    /// <summary>Enemies within this distance (m) of a town centre or storehouse count as "im Dorf".</summary>
    public const double VillageRadius = 40;
    /// <summary>An enemy rule lets go only after this many calm seconds (no automatic all-clear while wolves come and go).</summary>
    public const double CalmSeconds = 10;
    /// <summary>Level 3: inputs of production buildings are brought below this share of the wanted amount (level 2: JobRules.UrgentShare).</summary>
    public const double PlanAheadShare = 0.9;
    /// <summary>Level 3: a tool with less durability left than this share is swapped at the drop-off (ToolMakingRules.LowShare).</summary>
    public const float ToolSwapShare = ToolMakingRules.LowShare;

    public const string TextNeedsRules = "Regeln brauchen Arbeiter-Intelligenz Stufe 3 (Skillbaum „Führung“, Taste K)";
    public const string TextSaved = "Regeln übernommen";
    public const string TextToolSwapped = "Abgenutztes Werkzeug rechtzeitig getauscht";

    /// <summary>German name of a level ("Befehlsempfänger" … "Koordination").</summary>
    public static string Name(int level) => level switch
    {
        <= 0 => "Befehlsempfänger",
        1 => "Wiederholung",
        2 => "Aufgabenwahl",
        3 => "Regeln",
        _ => "Koordination",
    };

    /// <summary>What the workers do at a level (tooltips, character window).</summary>
    public static string Description(int level) => level switch
    {
        <= 0 => "Führen nur direkte Befehle aus und warten danach.",
        1 => "Wiederholen eine zugewiesene Aufgabe.",
        2 => "Suchen sich offene Arbeit nach deinem Vorrang selbst aus.",
        3 => "Planen voraus: holen Nachschub, bevor ein Vorrat ausgeht, tauschen abgenutzte Werkzeuge rechtzeitig und befolgen deine Wenn-Dann-Regeln.",
        _ => "Stimmen sich ab: bilden Trupps für knappe Arbeit und schlagen bei Feinden im Dorf selbst Alarm.",
    };

    /// <summary>"Stufe 3 – Regeln".</summary>
    public static string LevelText(int level) => $"Stufe {Math.Clamp(level, 0, MaxLevel)} – {Name(level)}";

    /// <summary>The level the learned skill nodes give (at least <see cref="BaseLevel"/>).</summary>
    public static int LevelOf(IEnumerable<string> skills)
    {
        int level = BaseLevel;
        foreach (var id in skills ?? Enumerable.Empty<string>())
            if (SkillDatabase.Node(id) is { } n && n.Intelligence > level) level = n.Intelligence;
        return Math.Clamp(level, BaseLevel, MaxLevel);
    }

    /// <summary>Share of an input's wanted amount below which carriers bring more (level 3 plans ahead).</summary>
    public static double InputShare(int level) => level >= RulesLevel ? PlanAheadShare : JobRules.UrgentShare;

    /// <summary>True when a worker of this level swaps a tool with this much durability left at the drop-off.</summary>
    public static bool SwapsTool(int level, string item, int wear) =>
        level >= RulesLevel && item != null && ToolWear.Max(item) > 0 && ToolWear.Fraction(item, wear) < ToolSwapShare;

    /// <summary>Level a rule needs: priority rules 3; squads, alarms and the subject "Feinde im Dorf" 4.</summary>
    public static int RequiredLevel(WorkerRule r) =>
        r == null ? MaxLevel : r.Action is ActionSquad or ActionAlarm || r.Subject == Enemies ? CoordinationLevel : RulesLevel;

    /// <summary>A stock rule lets go only this far beyond its threshold (no flapping around it).</summary>
    public static int Margin(WorkerRule r) => r == null || r.Subject == Enemies ? 0 : Math.Max(1, r.Amount / 10);

    /// <summary>True when the condition is met ("Holz &lt; 50" and 49 Holz).</summary>
    public static bool Condition(WorkerRule r, int value) => r != null && (r.Below ? value < r.Amount : value > r.Amount);

    /// <summary>
    /// The next state of a rule: a free rule holds as soon as its condition is met; a holding rule lets go when the value is
    /// beyond the threshold by <see cref="Margin"/> and (enemies) after <see cref="CalmSeconds"/> without its condition.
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
        return r.Subject == Enemies && calm < CalmSeconds;
    }

    /// <summary>A rule as the authority accepts it (clamped values; null if it makes no sense).</summary>
    public static WorkerRule Clean(WorkerRule r)
    {
        if (r == null || string.IsNullOrWhiteSpace(r.Subject) || r.Subject.Length > 64) return null;
        var c = r.Clone();
        c.Subject = c.Subject.Trim();
        c.Amount = Math.Clamp(c.Amount, 0, MaxAmount);
        c.Action = c.Action is ActionSquad or ActionAlarm ? c.Action : ActionPriority;
        if (c.Action == ActionAlarm)
        {
            c.Category = null;
            c.Value = 0;
            return c;
        }
        if (JobRules.Parse(c.Category) == null) return null;
        c.Value = c.Action == ActionSquad ? Math.Clamp(c.Value, 1, MaxSquad) : Math.Clamp(c.Value, 0, JobRules.MaxPriority);
        return c;
    }

    /// <summary>The rules as the authority accepts them (at most <see cref="MaxRules"/>, nonsense dropped).</summary>
    public static List<WorkerRule> Clean(IEnumerable<WorkerRule> rules) =>
        (rules ?? Enumerable.Empty<WorkerRule>()).Select(Clean).Where(r => r != null).Take(MaxRules).ToList();

    /// <summary>German name of a subject ("Holz", "Nahrung", "Feinde im Dorf").</summary>
    public static string SubjectName(string subject) => subject == Enemies ? "Feinde im Dorf" : VillageRules.NameOf(subject);

    /// <summary>Subjects the rule window offers: the stockpile bar keys and the enemies.</summary>
    public static readonly string[] Subjects = { "item.wood", "item.stone", VillageRules.Food, VillageRules.Water, "item.planks", "item.grain", Enemies };

    /// <summary>"dann Holz: Sehr hoch" / "dann Trupp von 3 Arbeitern: Nahrung" / "dann Alarm".</summary>
    public static string ActionText(WorkerRule r)
    {
        if (r == null) return "";
        if (r.Action == ActionAlarm) return "Alarm";
        string cat = JobRules.Parse(r.Category) is { } c ? JobRules.NameOf(c) : r.Category;
        return r.Action == ActionSquad ? $"Trupp von {r.Value} Arbeiter{(r.Value == 1 ? "" : "n")}: {cat}" : $"Vorrang {cat}: {JobRules.PriorityText(r.Value)}";
    }

    /// <summary>"Wenn Holz &lt; 50, dann Vorrang Holz: Sehr hoch".</summary>
    public static string Text(WorkerRule r) => r == null ? "" : $"Wenn {SubjectName(r.Subject)} {(r.Below ? "<" : ">")} {r.Amount}, dann {ActionText(r)}";

    /// <summary>The priority each category gets from the holding priority rules (-1 = none; the later rule wins).</summary>
    public static int[] Overrides(WorkerRulesData d, int level)
    {
        var o = new int[JobRules.CategoryCount];
        Array.Fill(o, -1);
        if (d?.Rules == null || level < RulesLevel) return o;
        for (int i = 0; i < d.Rules.Count; i++)
        {
            var r = d.Rules[i];
            if (r == null || r.Action != ActionPriority || !d.IsActive(i) || RequiredLevel(r) > level) continue;
            if (JobRules.Parse(r.Category) is { } c) o[(int)c] = Math.Clamp(r.Value, 0, JobRules.MaxPriority);
        }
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

    /// <summary>"Intelligenz Stufe 3 – Regeln" plus the active rules ("2 Regeln aktiv").</summary>
    public static string Summary(WorkerRulesData d)
    {
        int level = d?.Level ?? BaseLevel;
        int rules = d?.Rules?.Count ?? 0, active = d?.Active?.Count ?? 0;
        string s = $"Arbeiter-Intelligenz {LevelText(level)}";
        if (level < RulesLevel) return s;
        s += rules == 0 ? " · keine Regeln" : $" · {rules} Regel{(rules == 1 ? "" : "n")}, {active} aktiv";
        if (d?.RuleAlarm == true) s += " · Alarm durch Regel";
        return s;
    }
}
