using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.30 worker intelligence levels 0-2 (roadmap stage 31): world start level, ladder in "Führung", held workers.</summary>
public static class WorkerLevelTests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood";

    public static void Register(Action<string, Action> add)
    {
        add("worker levels 0.30: rules – start level, effective level of held workers, ladder of the Führung skills, texts", Rules);
        add("worker levels 0.30: a world at level 0 – no job board; Gewohnheit (1) and Selbstständige Arbeiter (2) climb the ladder", Ladder);
        add("worker levels 0.30: level 0 ends a gather order after one load and a build order after its site; level 1 repeats", OrdersOnce);
        add("worker levels 0.30: held workers (Nur Befehle / Wiederholen) are not taken by the board, keep their job; own team only", HeldWorkers);
        add("worker levels 0.30: start and held workers are saved (sync = capture), old saves are level 2, snapshot and events reach a client", SaveAndSync);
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

    static World Setup(int start = IntelligenceRules.BaseLevel, int wood = 0)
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
        Assert.Equal(2, IntelligenceRules.ClampStart(null), "older worlds: level 2");
        Assert.Equal(0, IntelligenceRules.ClampStart(0), "start 0");
        Assert.Equal(2, IntelligenceRules.ClampStart(3), "a start above 2 is not allowed (3-4 only by skills)");
        Assert.Equal(2, IntelligenceRules.ClampStart(-1), "nonsense: 2");
        Assert.Equal(2, IntelligenceRules.StartOf(null), "no rules data: 2");
        Assert.True(IntelligenceRules.MindOf(-1) == 0 && IntelligenceRules.MindOf(0) == 1 && IntelligenceRules.MindOf(2) == 3 && IntelligenceRules.MindOf(3) == 0, "Mind values");
        Assert.True(IntelligenceRules.CapOf(0) == -1 && IntelligenceRules.CapOf(1) == 0 && IntelligenceRules.CapOf(3) == 2 && IntelligenceRules.CapOf(9) == -1, "caps");
        Assert.Equal(4, IntelligenceRules.Effective(4, 0), "not held: the team's level");
        Assert.Equal(0, IntelligenceRules.Effective(4, IntelligenceRules.MindOf(0)), "held at 0");
        Assert.Equal(1, IntelligenceRules.Effective(1, IntelligenceRules.MindOf(2)), "held at 2 in a level-1 team: 1");
        Assert.True(!IntelligenceRules.UsesBoard(1) && IntelligenceRules.UsesBoard(2) && !IntelligenceRules.Repeats(0) && IntelligenceRules.Repeats(1), "board from 2, repeat from 1");
        Assert.Equal(0, IntelligenceRules.LevelOf(Array.Empty<string>(), 0), "no skills, start 0");
        Assert.Equal(1, IntelligenceRules.LevelOf(new[] { "leader.repeat" }, 0), "Gewohnheit: 1");
        Assert.Equal(2, IntelligenceRules.LevelOf(new[] { "leader.repeat", "leader.choice" }, 0), "Selbstständige Arbeiter: 2");
        Assert.Equal(2, IntelligenceRules.LevelOf(new[] { "leader.repeat" }, 2), "start 2 stays 2");
        Assert.Equal(3, IntelligenceRules.LevelOf(new[] { "leader.planning" }), "0.17 call: unchanged");
        Assert.Equal(4, SkillDatabase.Nodes.Count(n => n.Intelligence > 0), "four Führung levels");
        foreach (int l in new[] { 1, 2, 3, 4 }) Assert.Equal(1, SkillDatabase.Nodes.Count(n => n.Intelligence == l), $"one node for level {l}");
        int xp = SkillRules.XpToReach(6);
        var none = new List<string>();
        Assert.True(SkillRules.CannotLearn(xp, none, "leader.repeat", 2, 2)?.StartsWith("Nicht nötig") == true, "start 2: Gewohnheit not needed");
        Assert.True(SkillRules.CannotLearn(xp, none, "leader.choice", 2, 2)?.StartsWith("Nicht nötig") == true, "start 2: Selbstständige Arbeiter not needed");
        Assert.True(SkillRules.CannotLearn(xp, none, "leader.planning", 2, 2) == null, "start 2: planning at once (as in 0.17)");
        Assert.True(SkillRules.CannotLearn(xp, none, "leader.repeat", 0, 0) == null, "start 0: Gewohnheit");
        Assert.Equal("Benötigt Arbeiter-Intelligenz Stufe 1 – Wiederholung", SkillRules.CannotLearn(xp, none, "leader.choice", 0, 0), "start 0: level 2 needs level 1");
        Assert.Equal("Benötigt Arbeiter-Intelligenz Stufe 2 – Aufgabenwahl", SkillRules.CannotLearn(xp, none, "leader.planning", 0, 1), "start 0: level 3 needs level 2");
        Assert.True(SkillRules.CannotLearn(xp, none, "leader.planning", 0, 2) == null, "level 2 reached: planning");
        Assert.True(SkillRules.CannotLearn(xp, none, "leader.planning") == null, "0.17 overload: no ladder check");
        Assert.True(IntelligenceRules.Summary(new WorkerRulesData { Level = 0 }).Contains("nur direkte Befehle"), "summary 0");
        Assert.True(IntelligenceRules.Summary(new WorkerRulesData { Level = 1 }).Contains("keine Auftragsbörse"), "summary 1");
        Assert.Equal("Arbeiter-Intelligenz Stufe 2 – Aufgabenwahl", IntelligenceRules.Summary(new WorkerRulesData { Level = 2 }), "summary 2 as in 0.17");
        string tip = IntelligenceRules.Tooltip(new WorkerRulesData { Level = 0, Start = 0 });
        Assert.True(tip.Contains("Nächste Stufe: Stufe 1 – Wiederholung") && tip.Contains("Gewohnheit") && tip.Contains("Start der Welt: Stufe 0"), "tooltip: " + tip);
        Assert.Equal("Intelligenz Stufe 0 – Befehlsempfänger (gehalten: Nur Befehle)", IntelligenceRules.UnitText(3, IntelligenceRules.MindOf(0)), "unit text");
        Assert.Equal("Intelligenz Stufe 3 – Regeln", IntelligenceRules.UnitText(3, 0), "unit text, not held");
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
        w.A.Handle(Me, new LearnSkillCommand("leader.choice"));
        Assert.False(w.A.ProgressOf(Me).Skills.Contains("leader.choice"), "level 2 refused before level 1");
        w.A.Handle(Me, new LearnSkillCommand("leader.planning"));
        Assert.False(w.A.ProgressOf(Me).Skills.Contains("leader.planning"), "level 3 refused before level 2");
        w.A.Handle(Me, new LearnSkillCommand("leader.repeat"));
        Run(w, 0.5);
        Assert.Equal(1, w.A.IntelligenceOf(Team), "Gewohnheit: level 1");
        Run(w, 10);
        Assert.Equal(UnitOrder.Idle, u.Order, "level 1: still no board");
        w.A.Handle(Me, new LearnSkillCommand("leader.choice"));
        Run(w, 0.5);
        Assert.Equal(2, w.A.IntelligenceOf(Team), "Selbstständige Arbeiter: level 2");
        Run(w, 5, () => u.Order == UnitOrder.Gather);
        Assert.True(u.Order == UnitOrder.Gather && u.Auto, "level 2: the board sends it chopping at once");
        w.A.Handle(Me, new LearnSkillCommand("leader.planning"));
        Run(w, 0.5);
        Assert.Equal(3, w.A.IntelligenceOf(Team), "then level 3");
        // A reset goes back to the world's start; the chopper keeps its job as its own (not stopped).
        w.A.Village.Add(Team, VillageRules.Food, 100);
        w.A.Handle(Me, new ResetSkillsCommand());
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
            Assert.Equal(1, deposits, $"level {level}: one load delivered");
            Run(w, 1);
            if (level == 0)
            {
                Assert.Equal(UnitOrder.Idle, u.Order, "level 0: waits after one load");
                Assert.True(w.A.OrdersEndedAtLevel0 >= 1, "counted");
                Run(w, 10);
                Assert.Equal(UnitOrder.Idle, u.Order, "and stays (no board)");
            }
            else Assert.Equal(UnitOrder.Gather, u.Order, "level 1: gathers on");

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
        Assert.Equal(UnitOrder.Idle, held.Order, "the held one waits (Nur Befehle)");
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
        w4.A.Handle(Me, new LearnSkillCommand("leader.planning"));
        w4.A.Handle(Me, new LearnSkillCommand("leader.coordination"));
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
        // A 0.20 unit without "mind" and a WorldConfig without "workerStart".
        string old = Program.NewTempFolder("workerlevelsold");
        File.WriteAllText(Path.Combine(old, UnitStore.FileName), "{\"version\":1,\"nextId\":5,\"units\":[{\"id\":4,\"team\":1,\"kind\":\"worker\",\"x\":3,\"z\":4}]}");
        var ou = new UnitStore();
        ou.Load(old);
        Assert.True(ou.LastError == null && ou.Get(4)?.Mind == 0, "old unit: team level");
        Assert.Equal(2, IntelligenceRules.ClampStart(null), "old world (WorldConfig.WorkerStart missing): level 2");
        var old2 = Setup();
        Assert.True(old2.A.IntelligenceOf(Team) == 2 && old2.A.WorkerRulesOf(Team) == null, "a level-2 world sends nothing new");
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
