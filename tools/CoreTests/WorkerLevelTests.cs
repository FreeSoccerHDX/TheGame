using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>Worker intelligence levels 0-2: world start level, research, orders done once or repeated, held workers.</summary>
public static class WorkerLevelTests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood";

    public static void Register(Action<string, Action> add)
    {
        add("worker levels: rules – start level, effective level of held workers, texts", Rules);
        add("worker levels: a world at level 0 – no job board; Wiederholen (1) and Dorf koordiniert (2) climb the ladder", Ladder);
        add("worker levels: level 0 does a tree, a pile and a site once and then waits; level 1 goes on nearby", OrdersOnce);
        add("worker levels: level 0 – a field gets one round, a miller stays employed and waits at a full output", WorkplacesAtLevel0);
        add("worker levels: held workers (Befehle / Wiederholen) are not taken by the board, keep their job; own team only", HeldWorkers);
        add("worker levels: start and held workers are saved (sync = capture), snapshot and events reach a client", SaveAndSync);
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

    static World Setup(int start = IntelligenceRules.BoardLevel, int wood = 0)
    {
        LoadAll();
        var w = new World { Changes = new WorldChanges(9) { Now = 100 }, Nodes = new FakeNodes(), Sink = new Sink() };
        w.A = new GameAuthority(w.Changes, new PileStore(), w.Nodes) { Sink = w.Sink, GroundAt = (x, z) => 2f, Events = new EventBus(), WorkerStart = start };
        w.A.AddPlayer(Me, new Inventory(24), 0, 0);
        w.A.SetPlayerId(Me, "player-me");
        w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = wood, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = 0 });
        Run(w, 0.5);
        return w;
    }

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

    static void Rules()
    {
        LoadAll();
        Assert.Equal(0, IntelligenceRules.StartLevel, "nothing known: level 0");
        Assert.Equal(1, IntelligenceRules.WorldStart, "0.52.1: a new world starts with level 1");
        Assert.True(WorldDifficulty.All.All(d => d.WorkerStart == IntelligenceRules.WorldStart), "every difficulty too");
        var given = new VillageStore();
        given.SetRules(1, new WorkerRulesData { Level = 1, Start = 1 });
        var facts = new OnboardFacts { Team = 1, Village = given };
        OnboardTaskDef Task(int level) => new() { Id = "t", Kind = OnboardRules.Level, Amount = level };
        Assert.True(facts.Given(Task(1)) && !facts.Given(Task(2)), "no task for the level the world starts with");
        Assert.True(IntelligenceRules.ClampStart(0) == 0 && IntelligenceRules.ClampStart(3) == 2 && IntelligenceRules.ClampStart(-1) == 0, "the world option offers 0..2");
        Assert.True(IntelligenceRules.MindOf(-1) == 0 && IntelligenceRules.MindOf(0) == 1 && IntelligenceRules.MindOf(2) == 3 && IntelligenceRules.MindOf(3) == 0, "Mind values");
        Assert.True(IntelligenceRules.CapOf(0) == -1 && IntelligenceRules.CapOf(1) == 0 && IntelligenceRules.CapOf(3) == 2 && IntelligenceRules.CapOf(9) == -1, "caps");
        Assert.Equal(4, IntelligenceRules.Effective(4, 0), "not held: the team's level");
        Assert.Equal(0, IntelligenceRules.Effective(4, IntelligenceRules.MindOf(0)), "held at 0");
        Assert.Equal(1, IntelligenceRules.Effective(1, IntelligenceRules.MindOf(2)), "held at 2 in a level-1 team: 1");
        Assert.True(!IntelligenceRules.UsesBoard(1) && IntelligenceRules.UsesBoard(2) && !IntelligenceRules.Repeats(0) && IntelligenceRules.Repeats(1), "board from 2, repeat from 1");
        // 0.36: the ladder (fixed order, start level counts) is research now: WorkerResearchTests.Ladder.
        WorkerResearchTests.LoadTechs();
        Assert.Equal("Befehle|Wiederholen|Dorf koordiniert|Selbstständig|Programmierbar", string.Join("|", Enumerable.Range(0, 5).Select(IntelligenceRules.Name)), "names");
        for (int l = 0; l <= IntelligenceRules.MaxLevel; l++)
            Assert.True(IntelligenceRules.Description(l).Count(c => c == '.') == 1 && IntelligenceRules.Description(l).Length < 150, $"one plain sentence for level {l}");
        Assert.Equal("Arbeiter-Stufe 2 – Dorf koordiniert", IntelligenceRules.Summary(new WorkerRulesData { Level = 2 }), "summary 2");
        string tip = IntelligenceRules.Tooltip(new WorkerRulesData { Level = 0 });
        Assert.True(tip.Contains("Danach: Stufe 1 – Wiederholen") && tip.Contains("„Arbeiter: Wiederholen“"), "tooltip: " + tip);
        Assert.Equal("Arbeiter-Stufe 0 – Befehle (gehalten: Befehle)", IntelligenceRules.UnitText(3, IntelligenceRules.MindOf(0)), "unit text");
        Assert.Equal("Arbeiter-Stufe 3 – Selbstständig", IntelligenceRules.UnitText(3, 0), "unit text, not held");
        // The first step is within reach: its cost is in the start stock or gathered by hand, its age is the first one.
        var first = TechRules.WorkerTech(1);
        Assert.True(first.Age == TechDatabase.Ages[0].Id && first.Cost.All(c => c.Item is "item.wood" or "item.stone" or VillageRules.Food && c.Amount <= 40), "Wiederholen is cheap and open from the start");
    }

    static void Ladder()
    {
        var w = Setup(start: 0, wood: JobRules.VeryHigh);
        AddTrees(w, 8);
        Assert.Equal(0, w.A.IntelligenceOf(Team), "start level 0");
        Assert.True(w.A.WorkerRulesOf(Team) is { Level: 0, Start: 0 }, "level and start sent to the clients");
        Assert.True(w.Sink.Events.OfType<WorkerRulesEvent>().Any(e => e.Rules.Level == 0 && e.Rules.Start == 0), "event");
        var u = w.A.Units.Get(w.A.SpawnWorker(Team, 4, 3));
        Run(w, 15);
        Assert.Equal(UnitOrder.Idle, u.Order, "level 0: the board gives no work (Holz Sehr hoch)");
        w.A.GainXp(Me, SkillRules.XpToReach(4));
        // 0.36: the fixed order (level 2 before 1 refused) is checked by TechRules.WorkerTechProblem (WorkerResearchTests.Ladder).
        WorkerResearchTests.Grant(w.A, "tech.workers_repeat");
        Run(w, 0.5);
        Assert.Equal(1, w.A.IntelligenceOf(Team), "Wiederholen: level 1");
        Run(w, 10);
        Assert.Equal(UnitOrder.Idle, u.Order, "level 1: still no board");
        WorkerResearchTests.Grant(w.A, "tech.workers_choice");
        Run(w, 0.5);
        Assert.Equal(2, w.A.IntelligenceOf(Team), "Dorf koordiniert: level 2");
        Run(w, 5, () => u.Order == UnitOrder.Gather);
        Assert.True(u.Order == UnitOrder.Gather && u.Auto, "level 2: the board sends it chopping at once");
        WorkerResearchTests.Grant(w.A, "tech.workers_planning");
        Run(w, 0.5);
        Assert.Equal(3, w.A.IntelligenceOf(Team), "then level 3");
        // A reset goes back to the world's start; the chopper keeps its job as its own (not stopped).
        w.A.Village.Add(Team, VillageRules.Food, 100);
        WorkerResearchTests.ResetWorkerTechs(w.A); // 0.36: research instead of a skill reset
        Run(w, 0.5);
        Assert.Equal(0, w.A.IntelligenceOf(Team), "reset: back to the start 0");
        Assert.True(u.Order == UnitOrder.Gather && !u.Auto, "the automatic job became its own");
    }

    static void OrdersOnce()
    {
        foreach (int level in new[] { 0, 1 })
        {
            var w = Setup(start: level);
            AddTrees(w, 8);
            var u = w.A.Units.Get(w.A.SpawnWorker(Team, 6, 2));
            var tree = w.Nodes.Map.Keys.First();
            w.A.Handle(Me, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Gather, 0, 0, tree));
            int deposits = 0;
            w.A.UnitDeposited += (unit, item, offered, accepted) => { if (unit == u && accepted > 0) deposits++; };
            Run(w, 240, () => deposits >= 1);
            Assert.True(deposits == 1, $"level {level}: one load delivered");
            Run(w, 400, () => w.A.Changes.IsDepleted(tree) && u.CarryCount == 0 && (u.Order == UnitOrder.Idle || u.Activity == UnitActivity.Work));
            Assert.True(w.A.Changes.IsDepleted(tree), $"level {level}: the whole tree is used up");
            if (level == 0)
            {
                Assert.Equal(UnitOrder.Idle, u.Order, "level 0: one tree, then he waits");
                Assert.True(w.A.OrdersEndedAtLevel0 >= 1, "counted");
                Run(w, 10);
                Assert.Equal(UnitOrder.Idle, u.Order, "and stays (no board)");
            }
            else Assert.Equal(UnitOrder.Gather, u.Order, "level 1: gathers on");

            // Piles: level 0 clears the ordered one, level 1 goes on to the next nearby.
            var p1 = w.A.Piles.Drop(-6, 12, new[] { new ItemStack(Wood, 15) });
            var p2 = w.A.Piles.Drop(-10, 14, new[] { new ItemStack(Wood, 5) });
            w.A.Handle(Me, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Haul, p1.X, p1.Z, null, p1.Id));
            Run(w, 120, () => w.A.Piles.Get(p1.Id) == null && u.CarryCount == 0);
            Assert.True(w.A.Piles.Get(p1.Id) == null, $"level {level}: the whole pile is cleared");
            Run(w, 40, () => w.A.Piles.Get(p2.Id) == null);
            Assert.True(w.A.Piles.Get(p2.Id) == null == (level == 1), $"level {level}: next pile");

            // Build: two sites side by side; level 0 builds only the ordered one, level 1 goes on to the next.
            var a = w.A.Buildings.Add(new Building { Def = VillageRules.House, X = -14, Z = 8, Team = Team, Construction = 0f });
            var b = w.A.Buildings.Add(new Building { Def = VillageRules.House, X = -14, Z = 16, Team = Team, Construction = 0f });
            var work = new Dictionary<long, int>();
            w.A.BuildWorkOverride = (id, s) =>
            {
                work[id] = work.GetValueOrDefault(id) + 1;
                if (work[id] < 2) return false;
                w.A.Buildings.Get(id).Construction = null;
                return true;
            };
            var fa = a.GetFootprint();
            w.A.Handle(Me, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Build, fa.CenterX, fa.CenterZ, null, a.Id));
            Run(w, 60, () => a.Construction == null);
            Assert.True(a.Construction == null, $"level {level}: the ordered site is built");
            Run(w, 1.5);
            if (level == 0) Assert.True(u.Order == UnitOrder.Idle && b.Construction != null, "level 0: waits, the other site stays");
            else
            {
                Run(w, 60, () => b.Construction == null);
                Assert.True(b.Construction == null, "level 1: builds the next site nearby");
            }
        }
    }

    static void WorkplacesAtLevel0()
    {
        var w = Setup(start: 0);
        var mill = w.A.Buildings.Add(new Building { Def = FoodRules.Mill, X = 14, Z = 0, Team = Team });
        var def = BuildingDatabase.Get(FoodRules.Mill);
        w.A.InsertInto(mill, FoodRules.Grain, 40);
        int cap = TransportRules.OutputCap(mill, def);
        var u = w.A.Units.Get(w.A.SpawnWorker(Team, 8, 2));
        var f = mill.GetFootprint();
        w.A.Handle(Me, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Build, f.CenterX, f.CenterZ, null, mill.Id));
        Run(w, 600, () => GameAuthority.StoredCount(mill, FoodRules.Bread) >= cap);
        Run(w, 3);
        Assert.Equal(cap, GameAuthority.StoredCount(mill, FoodRules.Bread), "the bread stays in the mill up to its cap");
        Assert.True(u.Order == UnitOrder.Work && u.Target == mill.Id && u.CarryCount == 0, "the miller stays and carries nothing");
        Assert.Equal(TransportRules.TextOutputFull, u.WaitReason, "and says what to do");
        w.A.InsertInto(mill, FoodRules.Grain, 24);
        var b2 = w.A.Units.Get(w.A.SpawnWorker(Team, 8, -2));
        w.A.Handle(Me, new TransportCommand(TransportCommand.Send, mill.Id, new List<long> { b2.Id }));
        Run(w, 120, () => b2.Order == UnitOrder.Idle);
        Assert.True(w.A.Village.Count(Team, FoodRules.Bread) >= cap, $"a carrier sent by order empties it ({w.A.Village.Count(Team, FoodRules.Bread)})");
        Assert.True(b2.Order == UnitOrder.Idle && b2.PorterAt == 0, "then he waits again (level 0: once)");
        Run(w, 30, () => u.Activity == UnitActivity.Inside);
        Assert.Equal(UnitActivity.Inside, u.Activity, "the miller goes on by himself");

        // A field: sowing, growing, harvest - then the farmer waits; the grain lies at the field.
        var field = w.A.Buildings.Add(new Building { Def = FoodRules.Field, X = -16, Z = 0, Team = Team });
        var ff = field.GetFootprint();
        w.A.Handle(Me, new UnitOrderCommand(new List<long> { b2.Id }, UnitOrder.Build, ff.CenterX, ff.CenterZ, null, field.Id));
        Run(w, 3000, () => GameAuthority.StoredCount(field, FoodRules.Grain) > 0);
        Assert.True(GameAuthority.StoredCount(field, FoodRules.Grain) > 0, "harvested");
        Run(w, 30);
        Assert.True(b2.Order == UnitOrder.Idle, $"one round, then he waits ({b2.Order}, {b2.WaitReason})");
    }

    static void HeldWorkers()
    {
        var w = Setup(wood: JobRules.VeryHigh);
        AddTrees(w, 12);
        var held = w.A.Units.Get(w.A.SpawnWorker(Team, 4, 3));
        var free = w.A.Units.Get(w.A.SpawnWorker(Team, 4, -3));
        w.A.Handle(Me, new WorkerMindCommand(new List<long> { held.Id }, 0));
        Assert.Equal(IntelligenceRules.MindOf(0), held.Mind, "held at 0");
        Assert.Equal(0, w.A.WorkerLevel(held), "acts on level 0");
        Assert.True(w.Sink.Events.OfType<UnitUpsertEvent>().Any(e => e.Unit.Id == held.Id && e.Unit.Mind == IntelligenceRules.MindOf(0)), "synced");
        Run(w, 15);
        Assert.True(free.Order == UnitOrder.Gather && free.Auto, "the free worker is sent chopping");
        Assert.Equal(UnitOrder.Idle, held.Order, "the held one waits (Befehle)");
        // Held at 1 while on an automatic job: keeps the job as its own.
        w.A.Handle(Me, new WorkerMindCommand(new List<long> { free.Id }, 1));
        Assert.True(free.Order == UnitOrder.Gather && !free.Auto, "Wiederholen: keeps chopping, now as its own task");
        // Let go: the board takes the held worker at once.
        w.A.Handle(Me, new WorkerMindCommand(new List<long> { held.Id }, -1));
        Assert.Equal(0, held.Mind, "back to the team's level");
        Run(w, 3, () => held.Order == UnitOrder.Gather);
        Assert.Equal(UnitOrder.Gather, held.Order, "the board sends it at once");
        // Another team's worker: refused.
        var other = w.A.Units.Get(w.A.SpawnWorker(Team + 5, 30, 30));
        int n = w.A.SetWorkerMind(Me, new List<long> { other.Id }, 0);
        Assert.True(n == 0 && other.Mind == 0, "not your worker");
        Assert.Equal(0, w.A.SetWorkerMind(Me, new List<long> { held.Id }, 7), "cap out of range refused");
        // Squads take only workers on level 4: a held worker is not recruited (Recruitable / ManageSquads).
        var w4 = Setup(wood: 0);
        w4.A.GainXp(Me, SkillRules.XpToReach(5));
        WorkerResearchTests.Grant(w4.A, "tech.workers_planning");
        WorkerResearchTests.Grant(w4.A, "tech.workers_coordination");
        Run(w4, 0.5);
        AddTrees(w4, 12);
        var ids = Enumerable.Range(0, 3).Select(i => w4.A.SpawnWorker(Team, 4, -4 + i * 3)).ToList();
        w4.A.Handle(Me, new WorkerMindCommand(new List<long> { ids[0] }, 2));
        w4.A.Handle(Me, new SetWorkerRulesCommand(new List<WorkerRule> { new() { Subject = Wood, Below = true, Amount = 500, Action = IntelligenceRules.ActionSquad, Category = "wood", Value = 3 } }));
        Run(w4, 3);
        Assert.Equal(0, w4.A.Units.Get(ids[0]).Squad, "held at 2: no squad");
        Assert.Equal(2, ids.Skip(1).Count(id => w4.A.Units.Get(id).Squad == 1), "the others join");
    }

    static void SaveAndSync()
    {
        var w = Setup(start: 1);
        var u = w.A.Units.Get(w.A.SpawnWorker(Team, 4, 3));
        w.A.Handle(Me, new WorkerMindCommand(new List<long> { u.Id }, 0));
        Run(w, 0.5);
        // Units: Mind saved, sync Save and capture write the same bytes.
        string folder = Program.NewTempFolder("workerlevels");
        w.A.Units.Save(folder);
        byte[] sync = File.ReadAllBytes(Path.Combine(folder, UnitStore.FileName));
        string cap = Program.NewTempFolder("workerlevelscap");
        w.A.Units.CaptureSave(cap).WriteNow();
        Assert.True(sync.SequenceEqual(File.ReadAllBytes(Path.Combine(cap, UnitStore.FileName))), "units: sync = capture");
        var units = new UnitStore();
        units.Load(folder);
        Assert.Equal(IntelligenceRules.MindOf(0), units.Get(u.Id)?.Mind ?? 0, "Mind loaded");
        // Village: start and level saved.
        w.A.Village.Save(folder);
        byte[] vs = File.ReadAllBytes(Path.Combine(folder, VillageStore.FileName));
        w.A.Village.CaptureSave(cap).WriteNow();
        Assert.True(vs.SequenceEqual(File.ReadAllBytes(Path.Combine(cap, VillageStore.FileName))), "village: sync = capture");
        var back = new VillageStore();
        back.Load(folder);
        Assert.True(back.RulesOf(Team) is { Level: 1, Start: 1 }, "start and level loaded");
        // Snapshot, events and the command reach / pass the wire.
        var mirror = new ClientMirror(new WorldChanges(5), new PileStore(), new Inventory(8), Me + 1, _ => { });
        mirror.ApplySnapshot(w.A.Snapshot());
        Assert.True(mirror.Village.RulesOf(Team) is { Level: 1, Start: 1 }, "snapshot: level and start");
        Assert.Equal(IntelligenceRules.MindOf(0), mirror.Units.Get(u.Id)?.Mind ?? 0, "snapshot: held worker");
        var json = NetCodec.ToJson(new CommandMsg(new WorkerMindCommand(new List<long> { u.Id }, 1)));
        Assert.True(json.Contains("worker-mind"), "command serialises: " + json);
        var copy = new Unit();
        copy.CopyFrom(u);
        Assert.Equal(u.Mind, copy.Mind, "CopyFrom keeps Mind");
    }
}
