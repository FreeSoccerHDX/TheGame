using System;
using System.Collections.Generic;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.17 worker intelligence (roadmap stage 39, concept 8.4; rules in src/Game/Intelligence.cs).
// The level of a team's workers is the highest level the "Führung" skills of the team's heroes give (K8, K16; all heroes
// play in VillageRules.DefaultTeam, which owns the workers, so the owner's level counts, K47). 0.36: the team's research
// gives it (worker techs in the town centre, fixed order); old saves' skills are migrated once (MigrateLegacyWorkerSkills). It is checked four times a
// second (a handful of heroes, no per-worker work). Level 3: BuildBoard asks for inputs below 90 % instead of 50 %
// (InputShareOf), ToolsAtDropOff swaps a nearly worn tool for a fresh one from the stockpile (SwapWornTool), and the
// team's if-then rules are evaluated once a second (EvaluateRules: one stockpile lookup per rule, one pass over the units
// only for "Feinde im Dorf"): holding priority rules override the team's job priorities (JobPriority, the job board
// follows), level 4 squad rules recruit workers who then prefer that category on the board (Unit.Squad, ManageSquads:
// one pass over the units per second, only while a squad exists), alarm rules sound the town centre alarm and give the
// all-clear after CalmSeconds without enemies. The per-worker tick is untouched: everything works on the board's scan
// and the once-a-second evaluation, so 10 000 workers in the coarse simulation cost nothing extra.
// State: VillageTeamData.Rules (level, rules, active rules, rule alarm; saved with village.json, in the snapshot) and
// WorkerRulesEvent after every change; SetWorkerRulesCommand replaces the rules (adding needs level 3).
public sealed partial class GameAuthority
{
    /// <summary>Squad members prefer jobs of their category by this factor (and others by its inverse).</summary>
    const double SquadBoost = 4;
    const double LevelCheckSeconds = 0.25;

    sealed class TeamIntel
    {
        public int Level = IntelligenceRules.BaseLevel;
        public readonly int[] Override = { -1, -1, -1, -1, -1 };
        public readonly double[] Calm = new double[IntelligenceRules.MaxRules];
        public bool RuleAlarm;
        /// <summary>The player gave the all-clear during a rule's alarm: no new alarm until that rule lets go.</summary>
        public bool AlarmSuppressed;
        /// <summary>A squad rule holds or units still carry a squad mark (ManageSquads runs).</summary>
        public bool Squads;
    }

    readonly Dictionary<int, TeamIntel> _intel = new();
    readonly List<int> _intelTeams = new();
    double _intelTimer, _levelTimer = LevelCheckSeconds;
    VillageStore _intelFor;

    /// <summary>The rules or their state changed: team, new data (logs).</summary>
    public event Action<int, WorkerRulesData> WorkerRulesChanged;
    /// <summary>A worker swapped a nearly worn tool at the drop-off: unit, old item, new item (tests, logs).</summary>
    public event Action<Unit, string, string> UnitToolSwapped;
    /// <summary>Squad members recruited so far (tests, logs).</summary>
    public int SquadRecruits { get; private set; }

    /// <summary>Worker intelligence level of a team (0..4; 0.30: from the world's start level up).</summary>
    public int IntelligenceOf(int team) => IntelOf(team).Level;

    /// <summary>Rules, active rules and level of a team (null = none yet).</summary>
    public WorkerRulesData WorkerRulesOf(int team) => Village?.RulesOf(team);

    /// <summary>Share of an input's amount below which carriers bring more (level 3: 90 %, else 50 %).</summary>
    public double InputShareOf(int team) => IntelligenceRules.InputShare(IntelligenceOf(team));

    /// <summary>True when the job board asks carriers for more of an input of a production building now.</summary>
    public bool InputJobOpen(Building b, string item)
    {
        var def = BuildingDatabase.Get(b?.Def);
        if (def?.Inputs == null || b.Construction != null) return false;
        foreach (var input in def.Inputs)
            if (input?.Item == item && input.Amount > 0)
                return StoredCount(b, item) < input.Amount * InputShareOf(VillageRules.TeamOf(b));
        return false;
    }

    TeamIntel IntelOf(int team)
    {
        if (!ReferenceEquals(_intelFor, Village))
        {
            _intelFor = Village;
            _intel.Clear();
        }
        if (_intel.TryGetValue(team, out var st)) return st;
        _intel[team] = st = new TeamIntel { Level = HeroTeamLevel(team) };
        var d = Village?.RulesOf(team);
        if (d != null)
        {
            st.RuleAlarm = d.RuleAlarm;
            var ov = IntelligenceRules.Overrides(d, st.Level);
            Array.Copy(ov, st.Override, ov.Length);
            st.Squads = true; // look at saved squad marks once
        }
        return st;
    }

    /// <summary>
    /// 0.36: the level the team's research gives (worker techs, data/techs.json "workerLevel"; before 0.36 the heroes'
    /// "Führung" skills); 0.30: from the world's start level up.
    /// </summary>
    int HeroTeamLevel(int team) => Math.Clamp(Math.Max(StartLevelOf(team), TechRules.ResearchedWorkerLevel(Tech?.Of(team))), 0, IntelligenceRules.MaxLevel);

    /// <summary>
    /// 0.36: once after loading a save from before 0.36: the levels the heroes had learned as "Führung" skills become
    /// researched worker techs of the default team (the skills themselves are gone and their points are free again).
    /// </summary>
    void MigrateLegacyWorkerSkills()
    {
        int legacy = Heroes?.LegacyWorkerLevel ?? 0;
        if (legacy <= 0 || Tech == null) return;
        Heroes.LegacyWorkerLevel = 0;
        const int team = VillageRules.DefaultTeam;
        var t = Tech.Team(team);
        bool changed = false;
        for (int level = StartLevelOf(team) + 1; level <= legacy; level++)
            if (TechRules.WorkerTech(level) is { } tech && !t.Researched.Contains(tech.Id))
            {
                t.Researched.Add(tech.Id);
                changed = true;
            }
        if (changed)
        {
            Tech.Raise(team);
            BroadcastTech(team);
        }
        Sink?.Broadcast(new NoticeEvent(IntelligenceRules.TextLegacyMoved, false));
        foreach (int netId in _players.Keys) SendProgress(netId); // the freed skill points
        LegacyWorkerSkillsMigrated?.Invoke(legacy);
    }

    /// <summary>0.36: old "Führung" skills up to this level became research (tests, logs).</summary>
    public event Action<int> LegacyWorkerSkillsMigrated;

    /// <summary>0.36: the research window shows the worker ladder from the team's level (TechTeamData.WorkerLevel).</summary>
    void SyncTechWorkerLevel(int team, int level)
    {
        if (Tech == null) return;
        var t = Tech.Team(team);
        if (t.WorkerLevel == level) return;
        t.WorkerLevel = level;
        BroadcastTech(team);
    }

    /// <summary>Priority a holding rule gives a category of the team (-1 = none; JobPriority).</summary>
    int RulePriority(int team, JobCategory c) =>
        _intel.Count > 0 && ReferenceEquals(_intelFor, Village) && _intel.TryGetValue(team, out var st) ? st.Override[(int)c] : -1;

    /// <summary>True while squads of the team exist (the board then also runs with every priority off).</summary>
    bool TeamHasSquads(int team) => _intel.Count > 0 && _intel.TryGetValue(team, out var st) && st.Squads;

    /// <summary>The category the unit's squad prefers, or -1.</summary>
    int SquadCategoryOf(Unit u) =>
        u.Squad > 0 && IntelligenceRules.SquadCategory(Village?.RulesOf(u.Team), u.Squad) is { } c ? (int)c : -1;

    // ---------------------------------------------------------------- commands

    bool HandleIntelligence(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case SetWorkerRulesCommand c:
                SetWorkerRules(netId, c.Rules);
                return true;
            case WorkerMindCommand m: // 0.30 levels 0-2 (GameAuthority.WorkerMind.cs)
                SetWorkerMind(netId, m.Units, m.Cap);
                return true;
            case AlarmCommand { On: false }:
                // The player's all-clear also ends a rule's alarm (the rule waits until it lets go); Combat handles the command.
                var st = IntelOf(TeamOf(netId));
                if (st.RuleAlarm)
                {
                    st.RuleAlarm = false;
                    st.AlarmSuppressed = true;
                    var d = (Village?.RulesOf(TeamOf(netId)) ?? new WorkerRulesData()).Clone();
                    d.RuleAlarm = false;
                    Commit(TeamOf(netId), d);
                }
                return false;
            default:
                return false;
        }
    }

    /// <summary>Replaces the rules of the player's team (adding rules needs level 3; removing all is always allowed).</summary>
    public void SetWorkerRules(int netId, List<WorkerRule> rules)
    {
        if (Village == null) return;
        int team = TeamOf(netId);
        var st = IntelOf(team);
        var clean = IntelligenceRules.Clean(rules);
        var old = Village.RulesOf(team) ?? new WorkerRulesData { Level = st.Level };
        if (clean.Count > 0 && st.Level < IntelligenceRules.RulesLevel)
        {
            Sink?.Send(netId, new NoticeEvent(IntelligenceRules.TextNeedsRules, true));
            Sink?.Send(netId, new WorkerRulesEvent(team, old.Clone()));
            return;
        }
        var d = old.Clone();
        d.Level = st.Level;
        d.Active = new List<int>();
        for (int i = 0; i < clean.Count; i++)
        {
            bool same = i < old.Rules.Count && old.Rules[i].SameAs(clean[i]);
            if (same && old.IsActive(i)) d.Active.Add(i);
            if (!same) st.Calm[i] = 0;
        }
        // Members of squads whose rule changed leave them (a new squad rule recruits afresh).
        bool released = false;
        foreach (var u in Units.All)
        {
            if (u.Team != team || u.Squad == 0) continue;
            int k = u.Squad - 1;
            if (k < clean.Count && k < old.Rules.Count && old.Rules[k].SameAs(clean[k])) continue;
            u.Squad = 0;
            _unitsDirty.Add(u.Id);
            released = true;
        }
        if (released) FlushUnits();
        d.Rules = clean;
        Commit(team, d);
        EvaluateRules(team, 0);
        Sink?.Send(netId, new NoticeEvent(clean.Count == 0 ? "Alle Regeln entfernt" : $"{IntelligenceRules.TextSaved} ({clean.Count})", false));
    }

    /// <summary>Saves the team's rules in the village and tells everybody.</summary>
    void Commit(int team, WorkerRulesData d)
    {
        d.Start = team == VillageRules.DefaultTeam ? WorkerStart : null; // 0.30: the clients show the ladder from the world's start
        Village.SetRules(team, d);
        Sink?.Broadcast(new WorkerRulesEvent(team, d.Clone()));
        WorkerRulesChanged?.Invoke(team, d);
    }

    // ---------------------------------------------------------------- tick

    /// <summary>Four times a second: the teams' levels; once a second: the rules.</summary>
    void TickIntelligence(double dt)
    {
        if (Village == null) return;
        _levelTimer += dt;
        _intelTimer += dt;
        if (_levelTimer < LevelCheckSeconds && _intelTimer < IntelligenceRules.EvalSeconds) return;
        _intelTeams.Clear();
        foreach (var t in Village.Teams) _intelTeams.Add(t.Team);
        if (_levelTimer >= LevelCheckSeconds)
        {
            _levelTimer = 0;
            foreach (int team in _intelTeams) CheckLevel(team);
        }
        if (_intelTimer < IntelligenceRules.EvalSeconds) return;
        double step = _intelTimer;
        _intelTimer = 0;
        foreach (int team in _intelTeams) EvaluateRules(team, step);
    }

    void CheckLevel(int team)
    {
        if (team == VillageRules.DefaultTeam) MigrateLegacyWorkerSkills(); // 0.36
        var st = IntelOf(team);
        int level = HeroTeamLevel(team);
        SyncTechWorkerLevel(team, level); // 0.36
        var d = Village.RulesOf(team);
        int? start = team == VillageRules.DefaultTeam ? WorkerStart : null;
        // 0.30: a world that starts below level 2 tells its clients once (no rules data yet) and whenever the start differs.
        bool startDiffers = (d?.Start ?? IntelligenceRules.BaseLevel) != (start ?? IntelligenceRules.BaseLevel) || (d == null && level != IntelligenceRules.BaseLevel);
        if (level == st.Level && !startDiffers && (d == null || d.Level == level)) return;
        bool changed = level != st.Level;
        int before = st.Level;
        st.Level = level;
        var nd = (d ?? new WorkerRulesData()).Clone();
        nd.Level = level;
        Commit(team, nd);
        if (changed)
        {
            Sink?.Broadcast(new NoticeEvent($"Arbeiter-Intelligenz {IntelligenceRules.LevelText(level)}" + (level >= IntelligenceRules.RulesLevel ? " – Regeln im Dorfzentrum („Arbeiterregeln“)" : ""), false));
            OnTeamLevelChanged(team, before, level); // 0.30: the job board and levels 0-1 (GameAuthority.WorkerMind.cs)
            EvaluateRules(team, 0);
        }
    }

    /// <summary>Looks at the team's rules: which hold, the priorities they set, squads and the rule alarm.</summary>
    void EvaluateRules(int team, double dt)
    {
        var st = IntelOf(team);
        var d = Village.RulesOf(team);
        int level = st.Level;
        var active = new List<int>();
        bool wantAlarm = false, wantSquads = false;
        if (d?.Rules != null)
        {
            int enemies = -1;
            for (int i = 0; i < d.Rules.Count && i < IntelligenceRules.MaxRules; i++)
            {
                var r = d.Rules[i];
                bool held = false;
                if (r != null && IntelligenceRules.RequiredLevel(r) <= level)
                {
                    int value = r.Subject == IntelligenceRules.Enemies ? (enemies >= 0 ? enemies : enemies = EnemiesInVillage(team)) : Village.Count(team, r.Subject);
                    held = IntelligenceRules.Step(r, value, d.IsActive(i), ref st.Calm[i], dt);
                }
                else st.Calm[i] = 0;
                if (!held) continue;
                active.Add(i);
                wantAlarm |= r.Action == IntelligenceRules.ActionAlarm;
                wantSquads |= r.Action == IntelligenceRules.ActionSquad;
            }
        }
        bool activeChanged = d != null && !SameList(active, d.Active);
        // Priorities: the job board follows at once (like a click in "Arbeitsverteilung").
        var probe = d?.Clone() ?? new WorkerRulesData();
        probe.Active = active;
        var ov = IntelligenceRules.Overrides(probe, level);
        bool prioChanged = false;
        for (int c = 0; c < ov.Length; c++)
            if (ov[c] != st.Override[c])
            {
                st.Override[c] = ov[c];
                prioChanged = true;
            }
        if (prioChanged) ReplanTeam(team);
        // Alarm by rule; the player's all-clear holds until the rule lets go.
        bool alarmBefore = st.RuleAlarm;
        if (!wantAlarm) st.AlarmSuppressed = false;
        if (wantAlarm && !st.RuleAlarm && !st.AlarmSuppressed)
        {
            st.RuleAlarm = true;
            Sink?.Broadcast(new NoticeEvent("Regel: Feinde im Dorf – Alarm!", true));
            if (!AlarmActive(team)) Alarm(team, true);
        }
        else if (!wantAlarm && st.RuleAlarm)
        {
            st.RuleAlarm = false;
            Alarm(team, false);
        }
        if (wantSquads || st.Squads) ManageSquads(team, probe, level);
        if (d != null && (activeChanged || alarmBefore != st.RuleAlarm || d.RuleAlarm != st.RuleAlarm))
        {
            probe.RuleAlarm = st.RuleAlarm;
            probe.Level = level;
            Commit(team, probe);
        }
    }

    static bool SameList(List<int> a, List<int> b)
    {
        if (a.Count != (b?.Count ?? 0)) return false;
        for (int i = 0; i < a.Count; i++)
            if (a[i] != b[i]) return false;
        return true;
    }

    /// <summary>Hostile units within IntelligenceRules.VillageRadius of a drop-off of the team (one pass over the units).</summary>
    int EnemiesInVillage(int team)
    {
        var feet = new List<Footprint>();
        foreach (var b in Buildings.All)
            if (VillageRules.TeamOf(b) == team && b.Construction == null && DropOffCheck(b)) feet.Add(b.GetFootprint());
        if (feet.Count == 0) return 0;
        int n = 0;
        foreach (var u in Units.All)
        {
            if (!CombatRules.IsHostile(u)) continue;
            foreach (var f in feet)
                if (f.DistanceTo(u.X, u.Z) <= IntelligenceRules.VillageRadius)
                {
                    n++;
                    break;
                }
        }
        return n;
    }

    /// <summary>The priorities changed by a rule: idle workers look again, automatic workers of categories now off stop.</summary>
    void ReplanTeam(int team)
    {
        foreach (var u in Units.All)
        {
            if (u.Team != team || CombatRules.IsHostile(u)) continue;
            if (u.Order == UnitOrder.Idle)
            {
                JobOf(u).NextCheck = JobTime;
                continue;
            }
            if (!u.Auto || JobRules.CategoryOf(u, BuildingDefOf) is not { } cat || JobPriority(team, cat) > 0) continue;
            if (SquadCategoryOf(u) == (int)cat) continue;
            if (u.Order == UnitOrder.Work && JobRules.WorkPriority(BuildingDefOf(u.Target)?.Id, 0, true) > 0) continue; // the well stays staffed
            if (u.CarryCount > 0) continue; // finishes the trip first
            SetIdle(u);
        }
        FlushUnits();
    }

    // ---------------------------------------------------------------- level 4 squads

    /// <summary>Squad rules that hold get their members (idle workers first, then automatic ones); others release theirs.</summary>
    void ManageSquads(int team, WorkerRulesData d, int level)
    {
        int n = Math.Min(d?.Rules?.Count ?? 0, IntelligenceRules.MaxRules);
        Span<int> need = stackalloc int[IntelligenceRules.MaxRules];
        Span<int> have = stackalloc int[IntelligenceRules.MaxRules];
        bool wanted = false;
        for (int i = 0; i < n; i++)
        {
            var r = d.Rules[i];
            if (level >= IntelligenceRules.CoordinationLevel && r?.Action == IntelligenceRules.ActionSquad && d.IsActive(i))
            {
                need[i] = Math.Clamp(r.Value, 1, IntelligenceRules.MaxSquad);
                wanted = true;
            }
        }
        bool any = false, dirty = false;
        foreach (var u in Units.All)
        {
            if (u.Team != team || u.Squad == 0) continue;
            int k = u.Squad - 1;
            if (k >= n || have[k] >= need[k] || u.Kind != UnitRules.Worker || WorkerLevel(u) < IntelligenceRules.CoordinationLevel) // 0.30: held workers leave
            {
                u.Squad = 0;
                _unitsDirty.Add(u.Id);
                dirty = true;
                continue;
            }
            have[k]++;
            any = true;
        }
        if (wanted)
            for (int pass = 0; pass < 2; pass++)
            {
                bool missing = false;
                for (int i = 0; i < n; i++) missing |= have[i] < need[i];
                if (!missing) break;
                foreach (var u in Units.All)
                {
                    if (u.Team != team || u.Squad != 0 || !Recruitable(u, idleOnly: pass == 0) || JobHeld(u) || WorkerLevel(u) < IntelligenceRules.CoordinationLevel) continue; // 0.30: not held ones
                    int k = -1;
                    for (int i = 0; i < n && k < 0; i++)
                        if (have[i] < need[i]) k = i;
                    if (k < 0) break;
                    u.Squad = (byte)(k + 1);
                    have[k]++;
                    any = dirty = true;
                    SquadRecruits++;
                    _unitsDirty.Add(u.Id);
                    var cat = JobRules.Parse(d.Rules[k].Category);
                    if (JobRules.CategoryOf(u, BuildingDefOf) == cat) continue; // already at it
                    if (u.Order != UnitOrder.Idle) SetIdle(u);
                    var js = JobOf(u);
                    js.NextCheck = JobTime;
                    if (u.Resting) Mark(u, () => u.Resting = false);
                }
            }
        IntelOf(team).Squads = any || wanted;
        if (dirty) FlushUnits();
    }

    /// <summary>A worker a squad may take: idle, or (second pass) on an automatic job with empty hands.</summary>
    static bool Recruitable(Unit u, bool idleOnly)
    {
        if (u.Kind != UnitRules.Worker || u.Fetching || u.FoodTrip || u.Activity == UnitActivity.Inside) return false;
        if (u.Order == UnitOrder.Idle) return true;
        if (idleOnly || !u.Auto || u.CarryCount > 0) return false;
        return u.Order is UnitOrder.Gather or UnitOrder.Haul or UnitOrder.Work or UnitOrder.Carry;
    }

    /// <summary>Score factor of a job for a squad member (1 for others).</summary>
    static double SquadFactor(int squadCat, JobCategory cat) => squadCat < 0 ? 1 : squadCat == (int)cat ? SquadBoost : 1 / SquadBoost;

    // ---------------------------------------------------------------- level 3 tools

    /// <summary>
    /// Level 3 at the drop-off: a tool with less than ToolSwapShare of its durability left is swapped for a fresh one from
    /// the stockpile (the worn one is used up for scrap), so the worker never stands with bare hands. True if swapped.
    /// </summary>
    public bool SwapWornTool(Unit u, string toolClass)
    {
        if (u == null || Village == null) return false;
        int slot = UnitRules.ToolSlotOf(toolClass);
        string item = slot >= 0 ? u.ToolIn(slot) : null;
        if (!IntelligenceRules.SwapsTool(WorkerLevel(u), item, u.WearIn(slot))) return false; // 0.30: the worker's own level
        string fresh = StockTool(u.Team, toolClass);
        if (fresh == null || Village.Take(u.Team, fresh, 1) <= 0) return false;
        SyncVillage(u.Team, fresh);
        u.SetTool(slot, fresh, 0);
        _unitsDirty.Add(u.Id);
        UnitToolSwapped?.Invoke(u, item, fresh);
        return true;
    }
}
