using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>Carriers: when goods are fetched on each level, who carries, the number of carriers, ordered carriers, warnings.</summary>
public static class TransportTests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;
    const string Grain = FoodRules.Grain, Bread = FoodRules.Bread;

    public static void Register(Action<string, Action> add)
    {
        add("transport: rules – output cap, full and early pick-up by level, inputs when used up or from 25 %, quota by priority", Rules);
        add("transport: level 2 – the carrier comes only when the mill's output is full and its grain used up; the miller never carries", LevelTwo);
        add("transport: level 3 – the carrier comes from 75 % full and 25 % left", LevelThree);
        add("transport: carriers are appointed up to the quota, carry nothing but goods and go back to other work", Role);
        add("transport: a fixed number of carriers; all workers busy: a building that stands still gets one", FixedAndAppointed);
        add("transport: a standing building nobody carries for warns the players (and not again at once)", Warnings);
        add("transport: an ordered carrier – surplus workers on a staffed mill, stays on level 1, once from the button on level 2", Ordered);
        add("transport: role, order and number of carriers are saved and synced; foreign and low-level workers are refused", SaveAndSync);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
        public IEnumerable<string> Notices => Events.OfType<NoticeEvent>().Select(n => n.Text);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static BuildingDef MillDef => BuildingDatabase.Get(FoodRules.Mill);
    static int Cap => TransportRules.OutputCap(new Building { Def = FoodRules.Mill }, MillDef);

    /// <summary>Town centre at (0, 0), a mill at (16, 0), the priorities food and transport as given.</summary>
    static (GameAuthority A, Building Mill, Sink Sink) Setup(int level, int food = JobRules.MaxPriority, int transport = JobRules.Normal)
    {
        Program.LoadRealData();
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        WorkerResearchTests.LoadTechs();
        var sink = new Sink();
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes()) { Sink = sink, GroundAt = (x, z) => 2f, EnemySpawning = false, WorkerStart = level };
        a.AddPlayer(Me, new Inventory(24), 0, 0);
        a.SetPlayerId(Me, "player-me");
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        a.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = food, ["build"] = 0, ["transport"] = transport });
        if (level > 2) WorkerResearchTests.Grant(a, TechRules.WorkerTech(level).Id);
        var mill = a.Buildings.Add(new Building { Def = FoodRules.Mill, X = 16, Z = 0, Team = Team });
        a.Village.Add(Team, VillageRules.Food, 1);
        Run(a, 0.5);
        return (a, mill, sink);
    }

    static double Run(GameAuthority a, double seconds, Func<bool> until = null, Action each = null)
    {
        double t = 0;
        for (; t < seconds; t += 0.1)
        {
            a.Changes.Now += 0.1;
            a.Tick(0.1);
            each?.Invoke();
            if (until != null && until()) return t;
        }
        return t;
    }

    static int Stored(Building b, string item) => GameAuthority.StoredCount(b, item);

    static Unit Employ(GameAuthority a, Building b)
    {
        var f = b.GetFootprint();
        var u = a.Units.Get(a.SpawnWorker(Team, f.CenterX, f.Z0 - 3));
        a.Handle(Me, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Build, f.CenterX, f.CenterZ, null, b.Id));
        return u;
    }

    static void Rules()
    {
        var (a, mill, _) = Setup(2);
        a.InsertInto(mill, Bread, Cap - 1);
        Assert.False(TransportRules.OutputFull(mill, MillDef, Bread), "one below the cap: not full");
        Assert.False(TransportRules.OutputReady(mill, MillDef, Bread, Cap - 1, 2), "level 2 waits for a full output");
        Assert.True(TransportRules.OutputReady(mill, MillDef, Bread, Cap - 1, 3), "level 3 comes from 75 %");
        Assert.Equal(1, BuildingStock.Room(mill, MillDef, Bread), "room up to the cap");
        a.InsertInto(mill, Bread, 1);
        Assert.True(TransportRules.OutputFull(mill, MillDef, Bread) && TransportRules.OutputReady(mill, MillDef, Bread, Cap, 2), "full: everybody comes");
        Assert.Equal(TransportNeed.OutputFull, TransportRules.StateOf(mill, MillDef, _ => 0, out string item), "state");
        Assert.Equal(Bread, item, "the product");
        int want = MillDef.Inputs[0].Amount, batch = TransportRules.InputBatch(FoodRules.Mill, Grain);
        Assert.False(TransportRules.InputWanted(mill, Grain, batch, want, 2), "level 2: a batch is left");
        Assert.True(TransportRules.InputWanted(mill, Grain, batch - 1, want, 2), "level 2: used up");
        Assert.True(TransportRules.InputWanted(mill, Grain, want / 4, want, 3) && !TransportRules.InputWanted(mill, Grain, want / 2, want, 3), "level 3: from 25 %");
        Assert.Equal(0, TransportRules.Quota(20, 0, null), "Transport „Aus“: no carriers");
        Assert.True(TransportRules.Quota(1, 1, null) == 1 && TransportRules.Quota(20, 1, null) < TransportRules.Quota(20, 3, null) && TransportRules.Quota(20, 3, null) < TransportRules.Quota(20, 5, null), "a share by priority, at least one");
        Assert.Equal(4, TransportRules.Quota(20, 3, 4), "the player's number");
        foreach (var def in BuildingDatabase.All.Where(TransportRules.Applies))
            Assert.True(TransportRules.OutputCap(new Building { Def = def.Id }, def) >= 5, $"{def.Id}: output cap");
        Assert.True(WaitReasons.Hint(TransportRules.TextOutputFull) != null && WaitReasons.Hint(TransportRules.TextInputEmpty) != null, "tooltips say what to do");
    }

    static void LevelTwo()
    {
        var (a, mill, _) = Setup(2);
        a.Village.Add(Team, Grain, 60);
        a.InsertInto(mill, Grain, TransportRules.InputBatch(FoodRules.Mill, Grain));
        var miller = Employ(a, mill);
        var other = a.Units.Get(a.SpawnWorker(Team, 4, -6));
        int grainAtFetch = -1, breadAtFetch = -1;
        bool millerCarried = false;
        a.GoodsCarried += (u, b, item, n, output) =>
        {
            if (output && breadAtFetch < 0) breadAtFetch = Stored(b, Bread) + n;
        };
        Run(a, 600, () => a.Village.Count(Team, Bread) > 0, () =>
        {
            millerCarried |= miller.CarryCount > 0;
            if (other.Order == UnitOrder.Carry && grainAtFetch < 0) grainAtFetch = Stored(mill, Grain);
        });
        Assert.Equal(0, grainAtFetch, "grain comes when it is used up, not before");
        Assert.Equal(Cap, breadAtFetch, "the bread is fetched when the output is full");
        Assert.True(!millerCarried && miller.Order == UnitOrder.Work && miller.Porter == 0, "the miller mills and nothing else");
        Assert.Equal(TransportRules.VillagePorter, other.Porter, "the other one is the village's carrier");
    }

    static void LevelThree()
    {
        var (a, mill, _) = Setup(3);
        Assert.Equal(3, a.IntelligenceOf(Team), "level 3");
        a.Village.Add(Team, Grain, 200);
        a.InsertInto(mill, Grain, MillDef.Inputs[0].Amount);
        Employ(a, mill);
        a.SpawnWorker(Team, 4, -6);
        int bread = -1;
        bool empty = false;
        a.GoodsCarried += (u, b, item, n, output) =>
        {
            if (output && bread < 0) bread = Stored(b, Bread) + n;
        };
        int batches = 0;
        Run(a, 400, () => bread >= 0 && a.Village.Count(Team, Grain) < 200 && batches > 100, () =>
        {
            empty |= Stored(mill, Grain) < TransportRules.InputBatch(FoodRules.Mill, Grain);
            batches++;
        });
        Assert.True(bread >= Math.Ceiling(Cap * TransportRules.EarlyOutputShare) && bread <= Cap, $"fetched from 75 % on ({bread}/{Cap})");
        Assert.True(a.Village.Count(Team, Grain) < 200 && !empty, "grain arrives before it is used up");
    }

    static void Role()
    {
        var (a, mill, _) = Setup(2, food: 0);
        a.InsertInto(mill, Bread, Cap);
        var ids = Enumerable.Range(0, 5).Select(i => a.SpawnWorker(Team, 2 + i, -6)).ToList();
        Run(a, 15, () => a.PortersOf(Team) > 0);
        Assert.Equal(1, a.PortersOf(Team), "one job: one carrier");
        var c = a.Units.Get(ids.First(i => a.Units.Get(i).Porter != 0));
        Assert.True(c.Order == UnitOrder.Carry && c.Auto, "on his way");
        Run(a, 60, () => a.Village.Count(Team, Bread) == Cap);
        Assert.Equal(Cap, a.Village.Count(Team, Bread), "the bread is in the store");
        Assert.Equal(TransportRules.VillagePorter, c.Porter, "still a carrier right after the trip");
        Run(a, TransportRules.PorterIdleSeconds + 10, () => c.Porter == 0);
        Assert.Equal(0, c.Porter, "nothing to carry: an ordinary worker again");
        // The player's carrier stays one and does nothing else.
        a.Handle(Me, new TransportCommand(TransportCommand.Role, Units: new List<long> { c.Id }, Value: 1));
        Assert.Equal(TransportRules.PlayerPorter, c.Porter, "made a carrier by the player");
        a.SetJobPriorities(Team, new Dictionary<string, int> { ["food"] = JobRules.MaxPriority, ["transport"] = JobRules.Normal });
        foreach (long id in ids.Where(i => i != c.Id)) a.RemoveUnit(id);
        a.InsertInto(mill, Grain, 20);
        Run(a, 40);
        Assert.True(c.Order == UnitOrder.Idle && c.WaitReason == TransportRules.TextPorterFree, $"the mill is open, but he carries ({c.Order}, {c.WaitReason})");
        a.Handle(Me, new TransportCommand(TransportCommand.Role, Units: new List<long> { c.Id }, Value: 0));
        Run(a, 20, () => c.Order == UnitOrder.Work);
        Assert.Equal(UnitOrder.Work, c.Order, "let go: takes the mill");
        // Transport off: nobody carries.
        (a, mill, _) = Setup(2, food: 0, transport: 0);
        a.InsertInto(mill, Bread, Cap);
        a.SpawnWorker(Team, 4, -6);
        Run(a, 30);
        Assert.True(a.PortersOf(Team) == 0 && Stored(mill, Bread) == Cap, "Transport „Aus“: the goods stay");
    }

    static void FixedAndAppointed()
    {
        var (a, mill, _) = Setup(2, food: 0);
        var ids = Enumerable.Range(0, 6).Select(i => a.SpawnWorker(Team, 2 + i, -6)).ToList();
        a.Handle(Me, new TransportCommand(TransportCommand.Count, Value: 3));
        Run(a, 8);
        Assert.Equal(3, a.PortersOf(Team), "three carriers wanted: three there, also without work");
        Run(a, TransportRules.PorterIdleSeconds + 10);
        Assert.Equal(3, a.PortersOf(Team), "they stay carriers");
        a.Handle(Me, new TransportCommand(TransportCommand.Count, Value: 1));
        Run(a, 6);
        Assert.Equal(1, a.PortersOf(Team), "one is enough now");
        a.Handle(Me, new TransportCommand(TransportCommand.Count, Value: -1));
        Run(a, TransportRules.PorterIdleSeconds + 10);
        Assert.True(a.PortersOf(Team) == 0 && a.Village.RulesOf(Team).Porters == null, "automatic: none without goods");
        // Everybody has a job (two mills with two millers each, one output full): one of them carries.
        (a, mill, _) = Setup(2);
        var second = a.Buildings.Add(new Building { Def = FoodRules.Mill, X = 30, Z = 0, Team = Team });
        a.InsertInto(mill, Grain, 20);
        a.InsertInto(second, Grain, 20);
        int slots = MillDef.WorkerSlots * 2;
        for (int i = 0; i < slots; i++) a.SpawnWorker(Team, 20 + i, -4);
        Run(a, 60, () => a.Units.All.All(u => u.Order == UnitOrder.Work));
        Assert.True(a.Units.All.All(u => u.Order == UnitOrder.Work), "all employed");
        a.InsertInto(mill, Bread, Cap);
        Run(a, 120, () => a.Village.Count(Team, Bread) > 0);
        Assert.True(a.Village.Count(Team, Bread) > 0, "a worker is taken from his job and carries");
    }

    static void Warnings()
    {
        var (a, mill, sink) = Setup(0);
        int warned = 0;
        a.TransportWarned += (b, need, item) => warned++;
        a.InsertInto(mill, Bread, Cap);
        a.SpawnWorker(Team, 4, -6);
        Run(a, TransportRules.WarnAfterSeconds - 6);
        Assert.Equal(0, warned, "not at once");
        Run(a, 12);
        Assert.Equal(1, warned, "then the players are told");
        Assert.True(sink.Notices.Any(n => n.Contains("Mühle") && n.Contains("Ausgang voll") && n.Contains("Träger schicken")), "what stands still and what to do: " + sink.Notices.LastOrDefault());
        Run(a, 60);
        Assert.Equal(1, warned, "not again at once");
        // Material: only for a building somebody works at.
        (a, mill, sink) = Setup(0);
        warned = 0;
        a.TransportWarned += (b, need, item) => warned += need == TransportNeed.InputEmpty ? 1 : 0;
        a.Village.Add(Team, Grain, 40);
        a.SpawnWorker(Team, 4, -6);
        Run(a, TransportRules.WarnAfterSeconds + 10);
        Assert.Equal(0, warned, "an empty mill without a miller is no problem");
        var miller = Employ(a, mill);
        Run(a, TransportRules.WarnAfterSeconds + 15);
        Assert.True(warned == 1 && miller.WaitReason == TransportRules.TextInputEmpty, $"the miller waits for grain ({warned}, {miller.WaitReason})");
        // Level 2 with no carriers wanted: the notice names the village window.
        (a, mill, sink) = Setup(2, transport: 0);
        a.InsertInto(mill, Bread, Cap);
        a.SpawnWorker(Team, 4, -6);
        Run(a, TransportRules.WarnAfterSeconds + 6);
        Assert.True(sink.Notices.Any(n => n.Contains("keine Träger")), "level 2: no carriers in the village");
        // The store is full: that is another problem, no carrier would help.
        (a, mill, _) = Setup(0);
        warned = 0;
        a.TransportWarned += (b, need, item) => warned++;
        a.InsertInto(mill, Bread, Cap);
        a.VillageDeposit(Team, Bread, 100_000);
        a.SpawnWorker(Team, 4, -6);
        Run(a, TransportRules.WarnAfterSeconds + 10);
        Assert.Equal(0, warned, "no carrier warning when the store is full");
        // Too far from every store: says so, and nobody is made a carrier again and again for nothing.
        (a, _, sink) = Setup(2);
        var far = a.Buildings.Add(new Building { Def = FoodRules.Mill, X = 190, Z = 0, Team = Team });
        a.InsertInto(far, Bread, Cap);
        for (int i = 0; i < 3; i++) a.SpawnWorker(Team, 180 + i, -6);
        int changes = 0;
        a.PorterChanged += (u, on) => changes++;
        Run(a, TransportRules.WarnAfterSeconds + 40);
        Assert.True(changes == 0 && sink.Notices.Any(n => n.Contains("Das Lager ist zu weit weg")), $"far mill ({changes} role changes): {sink.Notices.LastOrDefault()}");
        // The start hint: once, only while the workers do not look for work themselves.
        foreach (int level in new[] { 0, 1, 2 })
        {
            (a, _, sink) = Setup(level);
            Run(a, 90);
            int hints = sink.Notices.Count(n => n.StartsWith("Deine Arbeiter stehen auf " + IntelligenceRules.LevelText(level)) && n.Contains("Danach: "));
            Assert.Equal(level < 2 ? 1 : 0, hints, $"start hint on level {level}");
        }
    }

    static void Ordered()
    {
        // Level 1: two workers sent to a mill with one free place: one mills, the other carries and stays.
        var (a, mill, _) = Setup(1);
        a.Village.Add(Team, Grain, 60);
        int slots = MillDef.WorkerSlots;
        var ids = Enumerable.Range(0, slots + 1).Select(i => a.SpawnWorker(Team, 10 + i, -4)).ToList();
        var f = mill.GetFootprint();
        a.Handle(Me, new UnitOrderCommand(ids, UnitOrder.Build, f.CenterX, f.CenterZ, null, mill.Id));
        var c = a.Units.All.FirstOrDefault(u => u.PorterAt == mill.Id);
        Assert.True(c != null && a.Units.All.Count(u => u.Order == UnitOrder.Work) == slots, "the surplus worker carries for the mill");
        Run(a, 60, () => Stored(mill, Grain) > 0);
        Assert.True(Stored(mill, Grain) > 0, "he brings grain");
        Run(a, 40, () => c.CarryCount == 0 && c.WaitReason == TransportRules.TextPorterFree);
        Assert.True(c.Order == UnitOrder.Carry && c.PorterAt == mill.Id && c.Porter == 0, "level 1: he stays the mill's carrier");
        int bread0 = a.Village.Count(Team, Bread);
        a.InsertInto(mill, Bread, Cap);
        Run(a, 60, () => a.Village.Count(Team, Bread) > bread0);
        Assert.True(a.Village.Count(Team, Bread) > bread0, "and fetches the bread when it is full");
        // Level 2, button "Träger schicken": the nearest free worker, one clearing.
        (a, mill, var sink) = Setup(2, food: 0, transport: 0);
        a.InsertInto(mill, Bread, 3);
        var far = a.Units.Get(a.SpawnWorker(Team, -14, -10));
        var near = a.Units.Get(a.SpawnWorker(Team, 12, -4));
        a.Handle(Me, new TransportCommand(TransportCommand.Send, mill.Id));
        Assert.True(near.PorterAt == mill.Id && near.PorterOnce && far.PorterAt == 0, "the nearest free worker goes");
        Run(a, 60, () => near.Order == UnitOrder.Idle);
        Assert.True(near.Order == UnitOrder.Idle && a.Village.Count(Team, Bread) == 3, "also a small amount, then he is free");
        a.Handle(Me, new TransportCommand(TransportCommand.Send, mill.Id));
        Assert.True(sink.Notices.Any(n => n.Contains(TransportRules.TextNothing)), "nothing to carry: says so");
        // A carrier with something in his hands brings that to the store first, not into the mill.
        near.Carry = "item.wood";
        near.CarryCount = 4;
        a.InsertInto(mill, Bread, 2);
        a.Handle(Me, new TransportCommand(TransportCommand.Send, mill.Id, new List<long> { near.Id }));
        Run(a, 60, () => a.Village.Count(Team, Bread) == 5);
        Assert.True(a.Village.Count(Team, "item.wood") == 4 && a.Village.Count(Team, Bread) == 5 && Stored(mill, "item.wood") == 0, "wood to the store, then the bread");
    }

    static void SaveAndSync()
    {
        var (a, mill, sink) = Setup(2, food: 0);
        var u = a.Units.Get(a.SpawnWorker(Team, 4, -4));
        var foreign = a.Units.Get(a.SpawnWorker(Team + 3, 30, 30));
        a.Handle(Me, new TransportCommand(TransportCommand.Role, Units: new List<long> { u.Id, foreign.Id }, Value: 1));
        Assert.True(u.Porter == TransportRules.PlayerPorter && foreign.Porter == 0, "only own workers");
        Assert.True(sink.Events.OfType<UnitUpsertEvent>().Any(e => e.Unit.Id == u.Id && e.Unit.Porter == u.Porter), "synced");
        a.Handle(Me, new TransportCommand(TransportCommand.Count, Value: 2));
        Assert.True(sink.Events.OfType<WorkerRulesEvent>().Any(e => e.Rules.Porters == 2), "number synced");
        a.Handle(Me, new WorkerMindCommand(new List<long> { u.Id }, 0));
        Assert.Equal(0, u.Porter, "held below level 2: no carrier of the village");
        a.Handle(Me, new TransportCommand(TransportCommand.Role, Units: new List<long> { u.Id }, Value: 1));
        Assert.True(u.Porter == 0 && sink.Notices.Contains(TransportRules.TextNeedsVillage), "refused with the reason");
        (u.Porter, u.PorterAt, u.PorterOnce, u.Order) = (TransportRules.PlayerPorter, mill.Id, true, UnitOrder.Carry);
        string folder = Program.NewTempFolder("transport");
        a.Units.Save(folder);
        a.Village.Save(folder);
        var units = new UnitStore();
        units.Load(folder);
        Assert.True(units.Get(u.Id) is { Porter: TransportRules.PlayerPorter, PorterOnce: true } b && b.PorterAt == mill.Id, "the unit keeps its role and building");
        var village = new VillageStore();
        village.Load(folder);
        Assert.Equal(2, village.RulesOf(Team)?.Porters ?? -1, "the number is saved");
        var copy = new Unit();
        copy.CopyFrom(u);
        Assert.True(copy.Porter == u.Porter && copy.PorterAt == u.PorterAt && copy.PorterOnce, "CopyFrom");
        Assert.True(NetCodec.ToJson(new CommandMsg(new TransportCommand(TransportCommand.Send, 4))).Contains("\"transport\""), "command serialises");
    }
}
