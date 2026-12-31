using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// Worker intelligence of a team (rules in src/Game/Intelligence.cs): its level comes from the world's start level and the
// team's research, checked four times a second (no per-worker work). Level 4: the if-then rules are evaluated once a second
// (EvaluateRules: one lookup per rule, one pass over the units only for subjects that count them). Holding rules override the
// team's priorities (JobPriority), set the least and most workers of a category (LimitOf, PullWorkers), pause building types
// (RulePaused), form squads (Unit.Squad, ManageSquads) and sound the alarm until it was calm for CalmSeconds.
// Everything works on the board's scan and the once-a-second evaluation, so 10 000 workers cost nothing extra per tick.
// State: VillageTeamData.Rules (saved with village.json, in the snapshot) and WorkerRulesEvent after every change.
public sealed partial class GameAuthority
{
    /// <summary>Squad members prefer jobs of their category by this factor (and others by its inverse).</summary>
    const double SquadBoost = 4;
    const double LevelCheckSeconds = 0.25;

    sealed class TeamIntel
    {
        public int Level = IntelligenceRules.StartLevel;
        public readonly int[] Override = Unset();
        /// <summary>Least and most workers per category by the holding rules (-1 = none).</summary>
        public int[] Least = Unset(), Most = Unset();
        static int[] Unset() { var a = new int[JobRules.CategoryCount]; Array.Fill(a, -1); return a; } // 0.43: one per category (6 with "Handwerk")
        public HashSet<string> Paused;
        public double PullAt;
        /// <summary>Workers per category, counted at most once a second (SurplusWorker).</summary>
        public int[] Counted;
        public double CountedAt;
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

    /// <summary>A holding rule pauses this building type of the team.</summary>
    bool RulePaused(int team, string def) => _intel.Count > 0 && _intel.TryGetValue(team, out var st) && st.Paused?.Contains(def) == true;

    /// <summary>Least or most workers a holding rule sets for a category of the team (-1 = none).</summary>
    int LimitOf(int team, JobCategory c, bool least) =>
        _intel.Count > 0 && _intel.TryGetValue(team, out var st) ? (least ? st.Least : st.Most)[(int)c] : -1;

    TeamIntel IntelOf(int team)
    {
        if (!ReferenceEquals(_intelFor, Village))
        {
            _intelFor = Village;
            _intel.Clear();
        }
        if (_intel.TryGetValue(team, out var st)) return st;
        _intel[team] = st = new TeamIntel { Level = TeamLevel(team) };
        var d = Village?.RulesOf(team);
        if (d != null)
        {
            st.RuleAlarm = d.RuleAlarm;
            var ov = IntelligenceRules.Overrides(d, st.Level);
            Array.Copy(ov, st.Override, ov.Length);
            SetLimits(st, d, st.Level);
            st.Squads = true; // look at saved squad marks once
        }
        return st;
    }

    /// <summary>The level of a team: the world's start level or what its research gives (worker techs, data/techs.json "workerLevel").</summary>
    int TeamLevel(int team) => Math.Clamp(Math.Max(StartLevelOf(team), TechRules.ResearchedWorkerLevel(Tech?.Of(team))), 0, IntelligenceRules.MaxLevel);

    static void SetLimits(TeamIntel st, WorkerRulesData d, int level)
    {
        st.Least = IntelligenceRules.Limits(d, level, IntelligenceRules.ActionLeast);
        st.Most = IntelligenceRules.Limits(d, level, IntelligenceRules.ActionMost);
        st.Paused = IntelligenceRules.Paused(d, level);
    }

    /// <summary>the research window shows the worker ladder from the team's level (TechTeamData.WorkerLevel).</summary>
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
            case NightRestCommand n: // 0.51 (GameAuthority.NightRest44.cs)
                SetNightRest(netId, n.On);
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

    /// <summary>Replaces the rules of the player's team (adding rules needs level 4; removing all is always allowed).</summary>
    public void SetWorkerRules(int netId, List<WorkerRule> rules)
    {
        if (Village == null) return;
        int team = TeamOf(netId);
        var st = IntelOf(team);
        var clean = IntelligenceRules.Clean(rules);
        var old = Village.RulesOf(team) ?? new WorkerRulesData { Level = st.Level };
        if (clean.Count > 0 && st.Level < IntelligenceRules.ProgramLevel)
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
            int moved = k < old.Rules.Count ? clean.FindIndex(old.Rules[k].SameAs) : -1; // 0.54: a preset switched in front: the squad stays together
            u.Squad = (byte)(moved + 1);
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
        d.Start = StartLevelOf(team);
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
            TellStartLevel();
        }
        if (_intelTimer < IntelligenceRules.EvalSeconds) return;
        double step = _intelTimer;
        _intelTimer = 0;
        foreach (int team in _intelTeams) EvaluateRules(team, step);
    }

    /// <summary>Seconds after joining until a player reads what his workers can do (the loading screen is gone by then).</summary>
    const double StartHintSeconds = 25;
    readonly Dictionary<int, double> _startHints = new();

    /// <summary>Below level 2 every player gets the explanation of the level once after joining.</summary>
    void TellStartLevel()
    {
        foreach (int id in _players.Keys)
        {
            double left = _startHints[id] = _startHints.GetValueOrDefault(id, StartHintSeconds) - LevelCheckSeconds;
            if (left <= 0 && left > -LevelCheckSeconds)
            {
                if (IntelligenceRules.StartHint(TeamLevel(TeamOf(id))) is { } text) Sink?.Send(id, new NoticeEvent(text, false));
            }
        }
        if (_startHints.Count <= _players.Count) return;
        foreach (int id in new List<int>(_startHints.Keys))
            if (!_players.ContainsKey(id)) _startHints.Remove(id);
    }

    void CheckLevel(int team)
    {
        var st = IntelOf(team);
        int level = TeamLevel(team);
        SyncTechWorkerLevel(team, level);
        var d = Village.RulesOf(team);
        if (level == st.Level && d != null && d.Level == level && d.Start == StartLevelOf(team)) return;
        bool changed = level != st.Level;
        int before = st.Level;
        st.Level = level;
        var nd = (d ?? new WorkerRulesData()).Clone();
        nd.Level = level;
        Commit(team, nd);
        if (changed)
        {
            Sink?.Broadcast(new NoticeEvent($"Arbeiter-{IntelligenceRules.LevelText(level)}" + ": " + (level > before ? IntelligenceRules.Adds(level) : IntelligenceRules.Description(level)), false));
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
            _ruleCounts = null;
            for (int i = 0; i < d.Rules.Count && i < IntelligenceRules.MaxRules; i++)
            {
                var r = d.Rules[i];
                bool held = false;
                if (r != null && level >= IntelligenceRules.ProgramLevel)
                {
                    int value = r.Subject == IntelligenceRules.Enemies ? (enemies >= 0 ? enemies : enemies = EnemiesInVillage(team)) : RuleValue(team, r);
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
        var (least, most, paused) = (st.Least, st.Most, st.Paused);
        SetLimits(st, probe, level);
        bool limitsChanged = !SameLimits(least, st.Least) || !SameLimits(most, st.Most) || !SamePaused(paused, st.Paused);
        if (prioChanged || limitsChanged) ReplanTeam(team);
        if (JobTime >= st.PullAt || JobTime < st.PullAt - IntelligenceRules.PullSeconds) PullWorkers(team, st);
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

    static bool SameLimits(int[] a, int[] b) => a.AsSpan().SequenceEqual(b);
    static bool SamePaused(HashSet<string> a, HashSet<string> b) => a == null ? b == null : b != null && a.SetEquals(b);

    /// <summary>Workers per category and idle ones of the team being evaluated (one pass, only when a rule asks).</summary>
    int[] _ruleCounts;

    /// <summary>Workers per category, last entry: idle ones (like the village window counts them).</summary>
    int[] CountWorkersByCategory(int team)
    {
        var n = new int[JobRules.CategoryCount + 1];
        foreach (var u in Units.All)
        {
            if (u.Team != team || u.Kind != UnitRules.Worker) continue;
            if (u.Porter != 0) n[(int)JobCategory.Transport]++;
            else if (UnitRules.CountsAsIdle(u)) n[JobRules.CategoryCount]++;
            else if (JobRules.CategoryOf(u, BuildingDefOf) is { } c) n[(int)c]++;
        }
        return n;
    }

    /// <summary>An automatic worker beyond the most workers a rule allows in his category (he is taken off the count).</summary>
    bool SurplusWorker(Unit u)
    {
        if (!u.Auto || JobRules.CategoryOf(u, BuildingDefOf) is not { } c || LimitOf(u.Team, c, least: false) is not (>= 0 and var most)) return false;
        var st = IntelOf(u.Team);
        if (st.Counted == null || JobTime - st.CountedAt >= 1 || JobTime < st.CountedAt) (st.Counted, st.CountedAt) = (CountWorkersByCategory(u.Team), JobTime);
        if (st.Counted[(int)c] <= most) return false;
        st.Counted[(int)c]--;
        return true;
    }

    /// <summary>The number a rule's condition compares.</summary>
    int RuleValue(int team, WorkerRule r)
    {
        switch (r.Subject)
        {
            case IntelligenceRules.Idle:
                return (_ruleCounts ??= CountWorkersByCategory(team))[JobRules.CategoryCount];
            case IntelligenceRules.Workers:
                return JobRules.Parse(r.Param) is { } c ? (_ruleCounts ??= CountWorkersByCategory(team))[(int)c] : 0;
            case IntelligenceRules.Season:
                return r.Param == Season.ToString() ? 1 : 0;
            case IntelligenceRules.Night:
                return Clock != null && SleepRules.IsNight(Clock.Night) ? 1 : 0; // darkness, not the hours of the Feierabend
            case IntelligenceRules.Output:
                int full = 0;
                foreach (var b in Buildings.All)
                    if ((r.Param == null || b.Def == r.Param) && b.Construction == null && VillageRules.TeamOf(b) == team
                        && TransportRules.FullOutput(b, BuildingDatabase.Get(b.Def)) != null) full++;
                return full;
            default:
                int have = Village.Count(team, r.Subject);
                if (!r.Percent) return have;
                int cap = CapacityOfKey(team, r.Subject, fresh: false);
                return cap == int.MaxValue ? 0 : cap <= 0 ? 100 : (int)((long)have * 100 / cap);
        }
    }

    /// <summary>
    /// Every PullSeconds: a category with fewer workers than its "mindestens" rule wants gets them from the automatic
    /// workers of categories above their own least number (they go idle, the board sends them there first).
    /// </summary>
    void PullWorkers(int team, TeamIntel st)
    {
        int[] missing = null;
        int[] count = null;
        for (int c = 0; c < st.Least.Length; c++)
        {
            if (st.Least[c] <= 0 || c == (int)JobCategory.Transport) continue; // carriers are appointed (GameAuthority.Transport.cs)
            count ??= CountWorkersByCategory(team);
            if (count[c] < st.Least[c]) (missing ??= new int[JobRules.CategoryCount])[c] = st.Least[c] - count[c];
        }
        if (missing == null) return;
        st.PullAt = JobTime + IntelligenceRules.PullSeconds;
        int open = 0;
        for (int c = 0; c < missing.Length; c++) open += Math.Min(missing[c], Math.Max(0, OpenPlacesOf(team, (JobCategory)c)));
        open -= count[JobRules.CategoryCount]; // the idle ones go first
        if (open <= 0) return;
        foreach (var u in Units.All)
        {
            if (open <= 0) break;
            if (u.Team != team || u.Porter != 0 || u.Squad != 0 || !Recruitable(u, idleOnly: false) || u.Order == UnitOrder.Idle) continue;
            if (!IntelligenceRules.UsesBoard(WorkerLevel(u)) || JobRules.CategoryOf(u, BuildingDefOf) is not { } cat) continue;
            if (missing[(int)cat] > 0 || count[(int)cat] <= Math.Max(0, st.Least[(int)cat])) continue;
            count[(int)cat]--;
            open--;
            SetIdle(u);
            JobOf(u).NextCheck = JobTime;
        }
        FlushUnits();
    }

    /// <summary>Open places of a category on a fresh board (gathering counts as always open while the store has room).</summary>
    int OpenPlacesOf(int team, JobCategory c)
    {
        if (c == JobCategory.Wood && FreeOf(team, "item.wood", fresh: false) > 0 || c == JobCategory.Stone && FreeOf(team, "item.stone", fresh: false) > 0) return int.MaxValue;
        int n = 0;
        foreach (var job in BuildBoard(team).Jobs)
            if (job.Cat == c && !job.Blocked && !job.Full(job.Slots)) n += Math.Max(0, job.Slots - job.Taken);
        return n;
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
        var count = CountWorkersByCategory(team);
        foreach (var u in Units.All)
        {
            if (u.Team != team || CombatRules.IsHostile(u)) continue;
            if (u.Order == UnitOrder.Idle)
            {
                JobOf(u).NextCheck = JobTime;
                continue;
            }
            if (u.Order == UnitOrder.Work && RulePaused(team, BuildingDefOf(u.Target)?.Id))
            {
                if (u.Auto) SetIdle(u);
                else if (u.Activity == UnitActivity.Inside && u.Home == 0) LeaveWorkplace(u, Buildings.Get(u.Target)); // the player's worker waits at the door
                continue;
            }
            if (!u.Auto || JobRules.CategoryOf(u, BuildingDefOf) is not { } cat) continue;
            int most = LimitOf(team, cat, least: false);
            if (most >= 0 && count[(int)cat] > most && u.CarryCount <= 0 && u.Porter == 0)
            {
                count[(int)cat]--;
                SetIdle(u); // more than the rule allows
                continue;
            }
            if (JobPriority(team, cat) > 0) continue;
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
            if (level >= IntelligenceRules.ProgramLevel && r?.Action == IntelligenceRules.ActionSquad && d.IsActive(i))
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
            if (k >= n || have[k] >= need[k] || u.Kind != UnitRules.Worker || WorkerLevel(u) < IntelligenceRules.ProgramLevel) // held workers leave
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
                    if (u.Team != team || u.Squad != 0 || u.Porter != 0 || !Recruitable(u, idleOnly: pass == 0) || JobHeld(u) || WorkerLevel(u) < IntelligenceRules.ProgramLevel) continue;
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
                    if (u.Resting) { u.Resting = false; Mark(u); }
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
        if (!IntelligenceRules.SwapsTool(WorkerLevel(u), item, u.WearIn(slot))) return false;
        string fresh = StockTool(u.Team, toolClass);
        if (fresh == null || Village.Take(u.Team, fresh, 1) <= 0) return false;
        SyncVillage(u.Team, fresh);
        u.SetTool(slot, fresh, 0);
        _unitsDirty.Add(u.Id);
        UnitToolSwapped?.Invoke(u, item, fresh);
        return true;
    }
}
