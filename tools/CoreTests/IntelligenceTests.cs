using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>Worker intelligence levels 3-4: research, tool swap, if-then rules (priorities, limits, pauses), squads, rule alarm.</summary>
public static class IntelligenceTests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood", Axe = "item.stone_axe", Grain = "item.grain";

    public static void Register(Action<string, Action> add)
    {
        add("intelligence: rules – tool swap, hysteresis, cleaning, texts, overrides, limits and pauses", Rules);
        add("intelligence: research raises the team's level; rules need level 4 (refused before)", Levels);
        add("intelligence: level 4 – a priority rule sends idle workers to chop and lets go above its margin", PriorityRule);
        add("intelligence: level 3 – worn tools are swapped at the drop-off", PlanAhead);
        add("intelligence: level 4 – least and most workers of a category, a paused building type, percent and worker conditions", LimitsAndPauses);
        add("intelligence: level 4 – a squad rule recruits exactly its workers, who work its category; removing it releases them", Squads);
        add("intelligence: level 4 – an alarm rule shelters the workers while wolves are in the village, all-clear after the calm", RuleAlarm);
        add("intelligence: 0.54 – ready-made rules switch on and off, own rules stay and win", Presets);
        add("intelligence: rules are saved with the village, snapshot and event reach the mirror", SaveAndSync);
    }

    static void Presets()
    {
        static void True(bool ok, string text) { if (!ok) throw new Exception(text); }
        var own = new WorkerRule { Subject = Wood, Below = true, Amount = 7, Action = IntelligenceRules.ActionPriority, Category = "wood", Value = 1 };
        var list = new List<WorkerRule> { own };
        foreach (var p in RulePresets.All)
        {
            True(p.Rules.All(r => IntelligenceRules.Clean(r) != null), p.Key + ": a rule makes no sense");
            True(!RulePresets.IsOn(p, list), p.Key + " is on by itself");
            list = IntelligenceRules.Clean(RulePresets.Switch(p, list, true));
            True(RulePresets.IsOn(p, list), p.Key + " does not switch on");
        }
        True(RulePresets.OwnCount(list) == 1 && list[^1].SameAs(own), "the own rule stays and comes last");
        True(list.Count - 1 + IntelligenceRules.MaxOwnRules <= IntelligenceRules.MaxRules, "room for all presets and the own rules");
        var d = new WorkerRulesData { Level = 4, Rules = list, Active = Enumerable.Range(0, list.Count).ToList() };
        True(IntelligenceRules.Overrides(d, 4)[(int)JobCategory.Wood] == 1, "the own rule wins");
        True(IntelligenceRules.Paused(d, 4)?.Count == 3, "three workplaces pause");
        True(RulePresets.All.All(p => RulePresets.IsActive(p, d)), "all presets work");
        foreach (var p in RulePresets.All) list = RulePresets.Switch(p, list, false);
        True(list.Count == 1 && list[0].SameAs(own), "only the own rule is left");
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    sealed class FakeNodes : INodeLookup
    {
        public readonly Dictionary<ResourceId, NodeFacts> Map = new();
        public bool TryGet(ResourceId id, out NodeFacts facts) => Map.TryGetValue(id, out facts);
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) =>
            Map.Where(kv => Math.Sqrt((kv.Value.X - x) * (kv.Value.X - x) + (kv.Value.Z - z) * (kv.Value.Z - z)) <= radius + kv.Value.ReachRadius)
               .Select(kv => (kv.Key, kv.Value)).ToList();
    }

    sealed class World
    {
        public WorldChanges Changes;
        public FakeNodes Nodes;
        public GameAuthority A;
        public Sink Sink;
    }

    static void LoadAll()
    {
        foreach (var (file, load) in new (string, Action<string>)[]
                 {
                     ("buildings.json", BuildingDatabase.LoadFromJson), ("enemies.json", EnemyDatabase.LoadFromJson),
                     ("attributes.json", AttributeDatabase.LoadFromJson), ("runes.json", RuneDatabase.LoadFromJson),
                     ("equipment.json", EquipmentDatabase.LoadFromJson), ("skills.json", SkillDatabase.LoadFromJson),
                 })
            load(File.ReadAllText(Path.Combine(Program.DataFolder, file)));
    }

    static World Setup(int heroLevel = 0, params string[] skills)
    {
        LoadAll();
        var w = new World { Changes = new WorldChanges(9) { Now = 100 }, Nodes = new FakeNodes(), Sink = new Sink() };
        w.A = new GameAuthority(w.Changes, new PileStore(), w.Nodes) { Sink = w.Sink, GroundAt = (x, z) => 2f, Events = new EventBus() };
        w.A.AddPlayer(Me, new Inventory(24), 0, 0);
        w.A.SetPlayerId(Me, "player-me");
        w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        Priorities(w);
        if (heroLevel > 1) w.A.GainXp(Me, SkillRules.XpToReach(heroLevel));
        foreach (var s in skills) WorkerResearchTests.Grant(w.A, s); // 0.36: research instead of skills
        Run(w, 0.5);
        return w;
    }

    static void Priorities(World w, int wood = 0) =>
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = wood, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = 0 });

    static void AddTrees(World w, int n)
    {
        for (int i = 0; i < n; i++)
        {
            var id = new ResourceId(ResourceKind.Tree, 300 + i, 0);
            w.Nodes.Map[id] = new NodeFacts(ResourceDatabase.Get(ResourceDatabase.BroadleafTree), 12 + (i % 4) * 3, -6 + (i / 4) * 6, 1f, 60, 0f, 0.3f);
        }
    }

    static void Run(World w, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            w.Changes.Now += 0.05;
            w.A.Tick(0.05);
            if (until != null && until()) return;
        }
    }

    static WorkerRule Rule(string subject, bool below, int amount, string action, string cat = null, int value = 0) =>
        new() { Subject = subject, Below = below, Amount = amount, Action = action, Category = cat, Value = value };

    // ---------------------------------------------------------------- tests

    static void Rules()
    {
        LoadAll();
        int max = ToolWear.Max(Axe);
        Assert.False(IntelligenceRules.SwapsTool(2, Axe, max - 1), "level 2 never swaps");
        Assert.True(IntelligenceRules.SwapsTool(3, Axe, max - 1), "level 3 swaps a nearly worn tool");
        Assert.False(IntelligenceRules.SwapsTool(3, Axe, 0), "a fresh one stays");

        var stock = Rule(Wood, true, 50, IntelligenceRules.ActionPriority, "wood", 5);
        double calm = 0;
        Assert.False(IntelligenceRules.Step(stock, 50, false, ref calm, 1), "50 is not below 50");
        Assert.True(IntelligenceRules.Step(stock, 49, false, ref calm, 1), "49 holds");
        Assert.True(IntelligenceRules.Step(stock, 52, true, ref calm, 1), "inside the margin (5) it keeps holding");
        Assert.False(IntelligenceRules.Step(stock, 55, true, ref calm, 1), "55 lets go");
        var enemy = Rule(IntelligenceRules.Enemies, false, 0, IntelligenceRules.ActionAlarm);
        calm = 0;
        Assert.True(IntelligenceRules.Step(enemy, 1, false, ref calm, 1), "an enemy: alarm");
        Assert.True(IntelligenceRules.Step(enemy, 0, true, ref calm, 5), "5 s calm: still");
        Assert.False(IntelligenceRules.Step(enemy, 0, true, ref calm, 6), "11 s calm: all-clear");

        var dirty = new List<WorkerRule>
        {
            Rule(Wood, true, -5, IntelligenceRules.ActionPriority, "wood", 9),
            Rule(Wood, true, 10, IntelligenceRules.ActionPriority, "nonsense", 2),
            Rule("", true, 10, IntelligenceRules.ActionPriority, "wood", 2),
            Rule(VillageRules.Food, true, 40, IntelligenceRules.ActionSquad, "food", 99),
            Rule(IntelligenceRules.Enemies, false, 0, IntelligenceRules.ActionAlarm, "wood", 3),
            null,
        };
        var clean = IntelligenceRules.Clean(dirty);
        Assert.Equal(3, clean.Count, "unknown category, empty subject and null dropped");
        Assert.True(clean[0].Amount == 0 && clean[0].Value == JobRules.MaxPriority, "clamped amount and priority");
        Assert.Equal(IntelligenceRules.MaxSquad, clean[1].Value, "squad size clamped");
        Assert.True(clean[2].Category == null && clean[2].Value == 0, "alarm has no category");
        Assert.Equal(IntelligenceRules.MaxRules, IntelligenceRules.Clean(Enumerable.Repeat(stock, 40)).Count, "at most MaxRules rules");

        var d = new WorkerRulesData { Rules = { stock, Rule(Wood, true, 80, IntelligenceRules.ActionPriority, "wood", 1), Rule("item.stone", true, 9, IntelligenceRules.ActionPriority, "stone", 4) }, Active = { 0, 1 } };
        var o = IntelligenceRules.Overrides(d, 4);
        Assert.True(o[(int)JobCategory.Wood] == 1 && o[(int)JobCategory.Stone] == -1 && o[(int)JobCategory.Food] == -1, "the later holding rule wins; free rules set nothing");
        Assert.True(IntelligenceRules.Overrides(d, 3).All(v => v == -1), "below level 4 nothing");
        Assert.Equal("Wenn Holz < 50, dann Priorität Holz: Sehr hoch", IntelligenceRules.Text(stock), "rule text");
        // The other conditions and actions.
        WorkerRule C(WorkerRule r) => IntelligenceRules.Clean(r);
        var share = C(new WorkerRule { Subject = Wood, Percent = true, Amount = 250, Action = IntelligenceRules.ActionPause, Building = SmeltRules.Kiln, Category = "wood", Value = 3 });
        Assert.True(share.Amount == 100 && share.Category == null && share.Value == 0, "percent at most 100, a pause has no category");
        Assert.Equal("Wenn Holz < 100 %, dann Köhlerei pausieren", IntelligenceRules.Text(share), "percent and pause text");
        Assert.Equal(null, C(new WorkerRule { Action = IntelligenceRules.ActionPause, Building = VillageRules.House }), "a house can not be paused");
        Assert.Equal(null, C(new WorkerRule { Subject = IntelligenceRules.Workers, Param = "nonsense" }), "unknown category in the condition");
        Assert.False(C(new WorkerRule { Subject = VillageRules.Food, Percent = true }).Percent, "all food together has no capacity");
        var winter = C(new WorkerRule { Subject = IntelligenceRules.Season, Param = SeasonRules.Winter.ToString(), Below = false, Amount = 7, Action = IntelligenceRules.ActionLeast, Category = "wood", Value = 3 });
        Assert.Equal("Wenn die Jahreszeit Winter ist, dann mindestens 3 Arbeiter: Holz", IntelligenceRules.Text(winter), "season and least text");
        Assert.True(IntelligenceRules.Condition(winter, 1) && !IntelligenceRules.Condition(winter, 0), "state condition");
        var l = new WorkerRulesData { Rules = { winter, C(Rule(IntelligenceRules.Idle, false, 2, IntelligenceRules.ActionMost, "stone", 1)), share }, Active = { 0, 1, 2 } };
        Assert.True(IntelligenceRules.Limits(l, 4, IntelligenceRules.ActionLeast)[(int)JobCategory.Wood] == 3 && IntelligenceRules.Limits(l, 4, IntelligenceRules.ActionMost)[(int)JobCategory.Stone] == 1, "limits");
        Assert.True(IntelligenceRules.Paused(l, 4)?.Contains(SmeltRules.Kiln) == true && IntelligenceRules.Paused(l, 3)?.Count is null or 0, "pause, only on level 4");
        l.Rules.Add(new WorkerRule { Subject = Wood, Action = IntelligenceRules.ActionRun, Building = SmeltRules.Kiln });
        l.Active.Add(3);
        Assert.True(IntelligenceRules.Paused(l, 4)?.Contains(SmeltRules.Kiln) != true, "a later \"weiter betreiben\" wins");
    }

    static void Levels()
    {
        var w = Setup();
        Assert.Equal(2, w.A.IntelligenceOf(Team), "a new team: level 2");
        w.A.Handle(Me, new SetWorkerRulesCommand(new List<WorkerRule> { Rule(Wood, true, 50, IntelligenceRules.ActionPriority, "wood", 5) }));
        Assert.True(w.Sink.Events.OfType<NoticeEvent>().Any(n => n.Text == IntelligenceRules.TextNeedsRules), "rules refused at level 2");
        Assert.True((w.A.WorkerRulesOf(Team)?.Rules.Count ?? 0) == 0, "nothing stored");
        w.A.GainXp(Me, SkillRules.XpToReach(4));
        WorkerResearchTests.Grant(w.A, "tech.workers_planning");
        Run(w, 0.5);
        Assert.Equal(3, w.A.IntelligenceOf(Team), "Selbstständig: level 3");
        Assert.Equal(3, w.A.WorkerRulesOf(Team)?.Level ?? 0, "level stored with the village");
        Assert.True(w.Sink.Events.OfType<WorkerRulesEvent>().Any(e => e.Rules.Level == 3), "level sent");
        Assert.True(w.Sink.Events.OfType<NoticeEvent>().Any(n => n.Text.StartsWith("Arbeiter-Stufe 3 – Selbstständig")), "level notice");
        w.A.Handle(Me, new SetWorkerRulesCommand(new List<WorkerRule> { Rule(Wood, true, 50, IntelligenceRules.ActionPriority, "wood", 5) }));
        Assert.Equal(0, w.A.WorkerRulesOf(Team).Rules.Count, "refused at level 3 too");
        WorkerResearchTests.Grant(w.A, "tech.workers_coordination");
        Run(w, 0.5);
        Assert.Equal(4, w.A.IntelligenceOf(Team), "Programmierbar: level 4");
        w.A.Handle(Me, new SetWorkerRulesCommand(new List<WorkerRule> { Rule(Wood, true, 50, IntelligenceRules.ActionPriority, "wood", 5) }));
        Assert.Equal(1, w.A.WorkerRulesOf(Team).Rules.Count, "accepted at level 4");
        w.A.Village.Add(Team, VillageRules.Food, 100);
        WorkerResearchTests.ResetWorkerTechs(w.A); // 0.36: research instead of a skill reset
        Run(w, 0.5);
        Assert.Equal(2, w.A.IntelligenceOf(Team), "reset: back to 2");
        Assert.Equal(1, w.A.WorkerRulesOf(Team).Rules.Count, "rules stay (inactive)");
        Assert.Equal(0, w.A.JobPriority(Team, JobCategory.Wood), "but set nothing");
        w.A.Handle(Me, new SetWorkerRulesCommand(new List<WorkerRule>()));
        Assert.Equal(0, w.A.WorkerRulesOf(Team).Rules.Count, "removing is always allowed");
    }

    static void PriorityRule()
    {
        var w = Setup(4, "tech.workers_coordination");
        AddTrees(w, 8);
        long id = w.A.SpawnWorker(Team, 5, 3);
        var u = w.A.Units.Get(id);
        Run(w, 10);
        Assert.Equal(UnitOrder.Idle, u.Order, "every priority off: idle");
        w.A.Handle(Me, new SetWorkerRulesCommand(new List<WorkerRule> { Rule(Wood, true, 50, IntelligenceRules.ActionPriority, "wood", JobRules.VeryHigh) }));
        Assert.True(w.A.WorkerRulesOf(Team).IsActive(0), "holds at once (no wood)");
        Assert.Equal(JobRules.VeryHigh, w.A.JobPriority(Team, JobCategory.Wood), "the rule sets Holz: Sehr hoch");
        Assert.Equal(0, JobRules.Priority(w.A.Village.JobsOf(Team), JobCategory.Wood), "the player's own table is untouched");
        Run(w, 15, () => u.Order == UnitOrder.Gather);
        Assert.Equal(UnitOrder.Gather, u.Order, "the idle worker goes chopping");
        w.A.VillageDeposit(Team, Wood, 52);
        Run(w, 1.5);
        Assert.True(w.A.WorkerRulesOf(Team).IsActive(0), "52 is inside the margin: still holding");
        w.A.VillageDeposit(Team, Wood, 10);
        Run(w, 1.5);
        Assert.False(w.A.WorkerRulesOf(Team).IsActive(0), "62 lets go");
        Assert.Equal(0, w.A.JobPriority(Team, JobCategory.Wood), "back to the player's priority");
        Run(w, 2, () => u.Order != UnitOrder.Gather || u.CarryCount > 0);
        Assert.True(u.Order != UnitOrder.Gather || u.CarryCount > 0, "the chopper stops (or brings its load home first)");
    }

    static void PlanAhead()
    {
        var w = Setup();
        long id = w.A.SpawnWorker(Team, 3, 3);
        var u = w.A.Units.Get(id);
        u.SetTool(0, Axe, ToolWear.Max(Axe) - 2);
        w.A.Village.Add(Team, Axe, 1);
        Assert.False(w.A.SwapWornTool(u, "axe"), "level 2 does not swap");
        w.A.GainXp(Me, SkillRules.XpToReach(4));
        WorkerResearchTests.Grant(w.A, "tech.workers_planning");
        Run(w, 0.5);
        string swapped = null;
        w.A.UnitToolSwapped += (unit, old, fresh) => swapped = fresh;
        Assert.True(w.A.SwapWornTool(u, "axe"), "level 3 swaps the worn axe");
        Assert.True(u.ToolIn(0) == Axe && u.WearIn(0) == 0 && swapped == Axe, "a fresh axe in the slot");
        Assert.Equal(0, w.A.Village.Count(Team, Axe), "taken from the stockpile");
        Assert.False(w.A.SwapWornTool(u, "axe"), "a fresh tool is not swapped again");
    }

    static void LimitsAndPauses()
    {
        var w = Setup(5, "tech.workers_coordination");
        AddTrees(w, 12);
        var ids = Enumerable.Range(0, 6).Select(i => w.A.SpawnWorker(Team, 4, -5 + i * 2)).ToList();
        int Choppers() => ids.Count(i => w.A.Units.Get(i).Order == UnitOrder.Gather);
        // Least: two go although the priority is off.
        w.A.Handle(Me, new SetWorkerRulesCommand(new List<WorkerRule> { Rule(Wood, true, 10000, IntelligenceRules.ActionLeast, "wood", 2) }));
        Run(w, 20);
        Assert.Equal(2, Choppers(), "at least 2 woodcutters: exactly two while the priority is off");
        // Most: the others stay away although the priority is very high.
        Priorities(w, JobRules.VeryHigh);
        w.A.Handle(Me, new SetWorkerRulesCommand(new List<WorkerRule> { Rule(Wood, true, 10000, IntelligenceRules.ActionMost, "wood", 3) }));
        Run(w, 20);
        Assert.Equal(3, Choppers(), "at most 3 woodcutters");
        w.A.Handle(Me, new SetWorkerRulesCommand(new List<WorkerRule> { Rule(Wood, true, 10000, IntelligenceRules.ActionMost, "wood", 1) }));
        Run(w, 60, () => Choppers() == 1);
        Assert.Equal(1, Choppers(), "a lower limit releases the surplus (after their load)");
        // A paused building type: its automatic worker leaves, nobody new comes, the player's worker waits with the reason.
        Priorities(w);
        w.A.Handle(Me, new SetWorkerRulesCommand(new List<WorkerRule>()));
        var mill = w.A.Buildings.Add(new Building { Def = FoodRules.Mill, X = 20, Z = 10, Team = Team });
        w.A.InsertInto(mill, Grain, 20);
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = JobRules.VeryHigh, ["build"] = 0, ["transport"] = 0 });
        Unit Miller() => w.A.Units.All.FirstOrDefault(u => u.Order == UnitOrder.Work && u.Target == mill.Id);
        Run(w, 60, () => Miller()?.Activity == UnitActivity.Inside);
        Assert.True(Miller() is { Auto: true }, "the board sends a miller");
        var pause = new WorkerRule { Subject = IntelligenceRules.Workers, Param = "food", Below = false, Amount = 0, Action = IntelligenceRules.ActionPause, Building = FoodRules.Mill };
        w.A.Handle(Me, new SetWorkerRulesCommand(new List<WorkerRule> { pause }));
        Assert.True(w.A.WorkerRulesOf(Team).IsActive(0), "condition: workers in a category");
        Run(w, 2);
        Assert.True(Miller() == null, "paused: the automatic miller leaves");
        pause = new WorkerRule { Subject = Wood, Percent = true, Below = true, Amount = 100, Action = IntelligenceRules.ActionPause, Building = FoodRules.Mill };
        w.A.Handle(Me, new SetWorkerRulesCommand(new List<WorkerRule> { pause }));
        Run(w, 20);
        Assert.True(Miller() == null, "and nobody comes while the rule holds (share of the store)");
        var f = mill.GetFootprint();
        w.A.Handle(Me, new UnitOrderCommand(new List<long> { ids[0] }, UnitOrder.Build, f.CenterX, f.CenterZ, null, mill.Id));
        Run(w, 40, () => Miller()?.WaitReason == IntelligenceRules.TextPaused);
        Assert.Equal(IntelligenceRules.TextPaused, Miller()?.WaitReason, "the player's miller waits and says why");
        w.A.Handle(Me, new SetWorkerRulesCommand(new List<WorkerRule>()));
        Run(w, 40, () => Miller()?.Activity == UnitActivity.Inside);
        Assert.Equal(UnitActivity.Inside, Miller()?.Activity ?? UnitActivity.Idle, "rule gone: grinds");
    }

    static void Squads()
    {
        var w = Setup(5, "tech.workers_coordination");
        Assert.Equal(4, w.A.IntelligenceOf(Team), "level 4");
        AddTrees(w, 12);
        var ids = Enumerable.Range(0, 5).Select(i => w.A.SpawnWorker(Team, 4, -4 + i * 2)).ToList();
        Run(w, 8);
        Assert.True(ids.All(i => w.A.Units.Get(i).Order == UnitOrder.Idle), "all idle without priorities");
        var rule = Rule(VillageRules.Food, true, 10000, IntelligenceRules.ActionSquad, "wood", 2);
        w.A.Handle(Me, new SetWorkerRulesCommand(new List<WorkerRule> { rule }));
        Run(w, 20, () => ids.Count(i => w.A.Units.Get(i).Order == UnitOrder.Gather) >= 2);
        var units = ids.Select(w.A.Units.Get).ToList();
        Assert.Equal(2, units.Count(x => x.Squad == 1), "exactly two squad members");
        Assert.Equal(2, units.Count(x => x.Order == UnitOrder.Gather), "they chop wood (priority off for everybody else)");
        Assert.True(units.Where(x => x.Squad == 1).All(x => x.Order == UnitOrder.Gather), "the members are the choppers");
        Assert.True(w.A.SquadRecruits >= 2, "recruits counted");
        Run(w, 5);
        Assert.Equal(2, units.Count(x => x.Squad == 1), "stable (no churn)");
        rule.Value = 1;
        w.A.Handle(Me, new SetWorkerRulesCommand(new List<WorkerRule> { rule }));
        Run(w, 1.5);
        Assert.Equal(1, units.Count(x => x.Squad == 1), "a changed rule recruits afresh: one member");
        w.A.Handle(Me, new SetWorkerRulesCommand(new List<WorkerRule>()));
        Run(w, 1.5);
        Assert.Equal(0, units.Count(x => x.Squad != 0), "rule removed: squad released");
    }

    static void RuleAlarm()
    {
        var w = Setup(5, "tech.workers_coordination");
        var ids = Enumerable.Range(0, 3).Select(i => w.A.SpawnWorker(Team, 10, i * 2)).ToList();
        w.A.Handle(Me, new SetWorkerRulesCommand(new List<WorkerRule> { Rule(IntelligenceRules.Enemies, false, 0, IntelligenceRules.ActionAlarm) }));
        Run(w, 1.5);
        Assert.False(w.A.AlarmActive(Team), "calm village: no alarm");
        long wolf = w.A.SpawnEnemy(CombatRules.Wolf, 30, 30, 30, 30);
        Run(w, 1.5);
        Assert.True(w.A.AlarmActive(Team), "a wolf within 40 m: the rule sounds the alarm");
        Assert.True(w.A.WorkerRulesOf(Team).RuleAlarm, "alarm by rule (synced)");
        Assert.True(ids.All(i => w.A.Units.Get(i).Order == UnitOrder.Flee), "every worker shelters");
        w.A.DebugKillEnemy(wolf, Me);
        Run(w, 5);
        Assert.True(w.A.AlarmActive(Team), "5 s after: still sheltering");
        Run(w, 8);
        Assert.False(w.A.AlarmActive(Team), "calm for 10 s: all-clear by itself");
        Assert.False(w.A.WorkerRulesOf(Team).RuleAlarm, "rule alarm over");
        // The player's all-clear ends a rule alarm; it does not come back while the wolf stays.
        long wolf2 = w.A.SpawnEnemy(CombatRules.Wolf, 25, 20, 25, 20);
        Run(w, 1.5);
        Assert.True(w.A.AlarmActive(Team), "second wolf: alarm");
        w.A.Handle(Me, new AlarmCommand(false));
        Run(w, 3);
        Assert.False(w.A.AlarmActive(Team), "the player's all-clear wins");
        w.A.DebugKillEnemy(wolf2, Me);
    }

    static void SaveAndSync()
    {
        var w = Setup(4, "tech.workers_coordination");
        w.A.Handle(Me, new SetWorkerRulesCommand(new List<WorkerRule> { Rule(Wood, true, 50, IntelligenceRules.ActionPriority, "wood", 5) }));
        string folder = Program.NewTempFolder("intelligence");
        w.A.Village.Save(folder);
        var back = new VillageStore();
        back.Load(folder);
        var r = back.RulesOf(Team);
        Assert.True(back.LastError == null && r != null && r.Level == 4 && r.Rules.Count == 1 && r.Rules[0].SameAs(w.A.WorkerRulesOf(Team).Rules[0]) && r.IsActive(0), "round trip");
        // A loaded world: the authority keeps the rule holding and its priority.
        var w2 = Setup(4, "tech.workers_coordination");
        w2.A.Village.ReplaceAll(back.ToData());
        Run(w2, 1.5);
        Assert.Equal(5, w2.A.JobPriority(Team, JobCategory.Wood), "loaded rule works");
        // Snapshot and event reach a client.
        var mirror = new ClientMirror(new WorldChanges(5), new PileStore(), new Inventory(8), Me + 1, _ => { });
        mirror.ApplySnapshot(w.A.Snapshot());
        Assert.True(mirror.Village.RulesOf(Team)?.Rules.Count == 1, "snapshot");
        var ev = new WorkerRulesEvent(Team, new WorkerRulesData { Level = 4, Rules = { Rule(IntelligenceRules.Enemies, false, 0, IntelligenceRules.ActionAlarm) }, RuleAlarm = true });
        var json = NetCodec.ToJson(new EventMsg(ev));
        Assert.True(json.Contains("worker-rules") && json.Contains("enemies"), "event serialises");
        mirror.Deliver(ev);
        Assert.True(mirror.Village.RulesOf(Team).Level == 4 && mirror.Village.RulesOf(Team).RuleAlarm, "event");
        // The unit's squad mark is synced and saved.
        var unit = new Unit { Id = 7, Squad = 3 };
        var copy = new Unit();
        copy.CopyFrom(unit);
        Assert.Equal(3, copy.Squad, "CopyFrom keeps the squad");
    }
}
