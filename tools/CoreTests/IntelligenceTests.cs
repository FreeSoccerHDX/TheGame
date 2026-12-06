using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.17 worker intelligence levels 3-4 (roadmap stage 39): Führung skills, plan-ahead, rules, squads, rule alarm.</summary>
public static class IntelligenceTests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood", Axe = "item.stone_axe", Grain = "item.grain";

    public static void Register(Action<string, Action> add)
    {
        add("intelligence 0.17: rules – levels from skills, plan-ahead share, tool swap, hysteresis, cleaning, overrides", Rules);
        add("intelligence 0.17: Führung skills raise the team's level; rules need level 3 (refused before)", Levels);
        add("intelligence 0.17: level 3 – a priority rule sends idle workers to chop and lets go above its margin", PriorityRule);
        add("intelligence 0.17: level 3 – inputs are fetched from 90 %, worn tools are swapped at the drop-off", PlanAhead);
        add("intelligence 0.17: level 4 – a squad rule recruits exactly its workers, who work its category; removing it releases them", Squads);
        add("intelligence 0.17: level 4 – an alarm rule shelters the workers while wolves are in the village, all-clear after the calm", RuleAlarm);
        add("intelligence 0.17: rules are saved with the village, old saves load, snapshot and event reach the mirror", SaveAndSync);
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
        foreach (var s in skills) w.A.Handle(Me, new LearnSkillCommand(s));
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
        Assert.Equal(2, IntelligenceRules.LevelOf(Array.Empty<string>()), "base level 2 (job board)");
        Assert.Equal(3, IntelligenceRules.LevelOf(new[] { "builder.hands", "leader.planning" }), "Vorausschauende Arbeiter: 3");
        Assert.Equal(4, IntelligenceRules.LevelOf(new[] { "leader.planning", "leader.coordination" }), "Koordination: 4");
        Assert.True(SkillDatabase.Trees.Any(t => t.Name == "Führung" && t.Nodes.All(n => n.Intelligence >= 1)), "tree Führung (K8; 0.30: levels 1-4)");
        Assert.True(SkillRules.EffectLines(SkillDatabase.Node("leader.coordination")).Contains("Arbeiter-Intelligenz Stufe 4 – Koordination"), "effect line");
        Assert.Near(0.5, IntelligenceRules.InputShare(2), 1e-9, "level 2: inputs from 50 %");
        Assert.Near(0.9, IntelligenceRules.InputShare(3), 1e-9, "level 3: from 90 %");
        int max = ToolWear.Max(Axe);
        Assert.False(IntelligenceRules.SwapsTool(2, Axe, max - 1), "level 2 never swaps");
        Assert.True(IntelligenceRules.SwapsTool(3, Axe, max - 1), "level 3 swaps a nearly worn tool");
        Assert.False(IntelligenceRules.SwapsTool(3, Axe, 0), "a fresh one stays");

        var stock = Rule(Wood, true, 50, IntelligenceRules.ActionPriority, "wood", 5);
        Assert.Equal(3, IntelligenceRules.RequiredLevel(stock), "priority rules: level 3");
        Assert.Equal(4, IntelligenceRules.RequiredLevel(Rule(Wood, true, 50, IntelligenceRules.ActionSquad, "wood", 2)), "squads: level 4");
        Assert.Equal(4, IntelligenceRules.RequiredLevel(Rule(IntelligenceRules.Enemies, false, 0, IntelligenceRules.ActionAlarm)), "alarm: level 4");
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
        Assert.Equal(IntelligenceRules.MaxRules, IntelligenceRules.Clean(Enumerable.Repeat(stock, 20)).Count, "at most 8 rules");

        var d = new WorkerRulesData { Rules = { stock, Rule(Wood, true, 80, IntelligenceRules.ActionPriority, "wood", 1), Rule("item.stone", true, 9, IntelligenceRules.ActionPriority, "stone", 4) }, Active = { 0, 1 } };
        var o = IntelligenceRules.Overrides(d, 3);
        Assert.True(o[(int)JobCategory.Wood] == 1 && o[(int)JobCategory.Stone] == -1 && o[(int)JobCategory.Food] == -1, "the later holding rule wins; free rules set nothing");
        Assert.True(IntelligenceRules.Overrides(d, 2).All(v => v == -1), "below level 3 nothing");
        Assert.Equal("Wenn Holz < 50, dann Vorrang Holz: Sehr hoch", IntelligenceRules.Text(stock), "rule text");
    }

    static void Levels()
    {
        var w = Setup();
        Assert.Equal(2, w.A.IntelligenceOf(Team), "a new team: level 2");
        w.A.Handle(Me, new SetWorkerRulesCommand(new List<WorkerRule> { Rule(Wood, true, 50, IntelligenceRules.ActionPriority, "wood", 5) }));
        Assert.True(w.Sink.Events.OfType<NoticeEvent>().Any(n => n.Text == IntelligenceRules.TextNeedsRules), "rules refused at level 2");
        Assert.True((w.A.WorkerRulesOf(Team)?.Rules.Count ?? 0) == 0, "nothing stored");
        w.A.GainXp(Me, SkillRules.XpToReach(4));
        w.A.Handle(Me, new LearnSkillCommand("leader.planning"));
        Run(w, 0.5);
        Assert.Equal(3, w.A.IntelligenceOf(Team), "Vorausschauende Arbeiter: level 3");
        Assert.Equal(3, w.A.WorkerRulesOf(Team)?.Level ?? 0, "level stored with the village");
        Assert.True(w.Sink.Events.OfType<WorkerRulesEvent>().Any(e => e.Rules.Level == 3), "level sent");
        Assert.True(w.Sink.Events.OfType<NoticeEvent>().Any(n => n.Text.StartsWith("Arbeiter-Intelligenz Stufe 3 – Regeln")), "level notice");
        w.A.Handle(Me, new SetWorkerRulesCommand(new List<WorkerRule> { Rule(Wood, true, 50, IntelligenceRules.ActionPriority, "wood", 5) }));
        Assert.Equal(1, w.A.WorkerRulesOf(Team).Rules.Count, "accepted at level 3");
        w.A.Handle(Me, new LearnSkillCommand("leader.coordination"));
        Run(w, 0.5);
        Assert.Equal(4, w.A.IntelligenceOf(Team), "Koordination: level 4");
        w.A.Village.Add(Team, VillageRules.Food, 100);
        w.A.Handle(Me, new ResetSkillsCommand());
        Run(w, 0.5);
        Assert.Equal(2, w.A.IntelligenceOf(Team), "reset: back to 2");
        Assert.Equal(1, w.A.WorkerRulesOf(Team).Rules.Count, "rules stay (inactive)");
        Assert.Equal(0, w.A.JobPriority(Team, JobCategory.Wood), "but set nothing");
        w.A.Handle(Me, new SetWorkerRulesCommand(new List<WorkerRule>()));
        Assert.Equal(0, w.A.WorkerRulesOf(Team).Rules.Count, "removing is always allowed");
    }

    static void PriorityRule()
    {
        var w = Setup(4, "leader.planning");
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
        var mill = w.A.Buildings.Add(new Building { Def = "building.mill", X = 20, Z = 0, Team = Team });
        int want = BuildingDatabase.Get("building.mill").Inputs.First(i => i.Item == Grain).Amount;
        w.A.InsertInto(mill, Grain, want * 2 / 3);
        Assert.False(w.A.InputJobOpen(mill, Grain), "level 2: two thirds of the grain is enough");
        long id = w.A.SpawnWorker(Team, 3, 3);
        var u = w.A.Units.Get(id);
        u.SetTool(0, Axe, ToolWear.Max(Axe) - 2);
        w.A.Village.Add(Team, Axe, 1);
        Assert.False(w.A.SwapWornTool(u, "axe"), "level 2 does not swap");
        w.A.GainXp(Me, SkillRules.XpToReach(4));
        w.A.Handle(Me, new LearnSkillCommand("leader.planning"));
        Run(w, 0.5);
        Assert.True(w.A.InputJobOpen(mill, Grain), "level 3: carriers bring grain from 90 % down");
        string swapped = null;
        w.A.UnitToolSwapped += (unit, old, fresh) => swapped = fresh;
        Assert.True(w.A.SwapWornTool(u, "axe"), "level 3 swaps the worn axe");
        Assert.True(u.ToolIn(0) == Axe && u.WearIn(0) == 0 && swapped == Axe, "a fresh axe in the slot");
        Assert.Equal(0, w.A.Village.Count(Team, Axe), "taken from the stockpile");
        Assert.False(w.A.SwapWornTool(u, "axe"), "a fresh tool is not swapped again");
    }

    static void Squads()
    {
        var w = Setup(5, "leader.planning", "leader.coordination");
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
        var w = Setup(5, "leader.planning", "leader.coordination");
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
        var w = Setup(4, "leader.planning");
        w.A.Handle(Me, new SetWorkerRulesCommand(new List<WorkerRule> { Rule(Wood, true, 50, IntelligenceRules.ActionPriority, "wood", 5) }));
        string folder = Program.NewTempFolder("intelligence");
        w.A.Village.Save(folder);
        var back = new VillageStore();
        back.Load(folder);
        var r = back.RulesOf(Team);
        Assert.True(back.LastError == null && r != null && r.Level == 3 && r.Rules.Count == 1 && r.Rules[0].SameAs(w.A.WorkerRulesOf(Team).Rules[0]) && r.IsActive(0), "round trip");
        // A 0.16 village file has no rules.
        string old = Program.NewTempFolder("intelligenceold");
        File.WriteAllText(Path.Combine(old, VillageStore.FileName), "{\"version\":2,\"teams\":[{\"team\":1,\"items\":{\"item.wood\":5}}]}");
        var o = new VillageStore();
        o.Load(old);
        Assert.True(o.LastError == null && o.RulesOf(Team) == null && o.Count(Team, Wood) == 5, "old file loads without rules");
        // A loaded world: the authority keeps the rule holding and its priority.
        var w2 = Setup(4, "leader.planning");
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
