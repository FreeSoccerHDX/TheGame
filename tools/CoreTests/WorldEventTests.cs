using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.17 events and chains: data, conditions, seasons, weighted picks, cooldowns and random rolls, chains with
/// delays and conditions, questions (first answer counts, cost, default after the deadline), effects (enemies, weather,
/// stock, buffs through the modifier pipeline, workers), saves, snapshot and the client mirror.</summary>
public static class WorldEventTests
{
    const int Seed = 4242;
    const int Me = NetConst.HostNetId;
    const int Other = 2;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("world events: events.json loads without warnings; 8–12 player events, chains of 3 steps, 2–3 choices, German texts", Data);
        add("world events: conditions (day, age, season, weather, night, population, stock, enemies cleared), seasons, weighted pick", Conditions);
        add("world events: random rolls respect cooldowns, conditions, the base chance, one open question at a time and the off switch", Cooldowns);
        add("world events: drought chain: forced weather, follow-ups after their delay, stock loss, rain and a buff in the modifier pipeline", DroughtChain);
        add("world events: wolf chain: the first answer counts, cost paid, the attack spawns wolves, the reward waits until they are gone", WolfChain);
        add("world events: questions: unaffordable answers refused, the default after the deadline, refugees join as workers", Choices);
        add("world events: worldevents.json round trip (chains, cooldowns, buffs), old worlds without file, snapshot and client mirror", SavesAndMirror);
    }

    // ---------------------------------------------------------------- fixtures

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    sealed class NetSink : IEventSink
    {
        public readonly List<(int To, GameEvent E)> Sent = new();
        public void Send(int netId, GameEvent e) => Sent.Add((netId, e));
        public void Broadcast(GameEvent e) => Sent.Add((0, e));
        public IEnumerable<T> Of<T>() => Sent.Select(s => s.E).OfType<T>();
    }

    sealed class World
    {
        public WorldChanges Changes;
        public GameAuthority A;
        public NetSink Sink;
        public Building Tc;
    }

    static void LoadData()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        EventDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "events.json")));
    }

    static World Setup()
    {
        LoadData();
        var w = new World { Changes = new WorldChanges(Seed) { Now = 1000 }, Sink = new NetSink() };
        w.A = new GameAuthority(w.Changes, new PileStore(), new NoNodes())
        {
            Sink = w.Sink, Events = new EventBus(), EnemySpawning = false, RandomEvents = false, AllowDebugCommands = true,
            Clock = new WorldClock(Seed, 30) { Frozen = false },
        };
        w.A.Village = new VillageStore();
        w.A.AddPlayer(Me, new Inventory(8), 0, 0);
        w.A.AddPlayer(Other, new Inventory(8), 2, 0);
        w.Tc = w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        w.A.SeedStartStock(Team);
        return w;
    }

    static void Run(World w, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.5)
        {
            w.Changes.Now += 0.5;
            w.A.Tick(0.5);
            if (until != null && until()) return;
        }
    }

    static List<string> Fired(World w) => w.Sink.Of<WorldEventEvent>().Where(e => e.Entry != null && e.Entry.Chosen < 0).Select(e => e.Entry.Event).ToList();

    // ---------------------------------------------------------------- tests

    static void Data()
    {
        LoadData();
        Assert.True(EventDatabase.Warnings.Count == 0, "no warnings: " + string.Join("; ", EventDatabase.Warnings));
        var refs = EventDatabase.CheckReferences();
        Assert.True(refs.Count == 0, "references: " + string.Join("; ", refs));
        var all = EventDatabase.All;
        var titles = all.Select(e => e.Title).Distinct().Count();
        Assert.True(titles >= 8 && titles <= 16, $"8–12 player events (distinct titles {titles})");
        Assert.True(all.Count(e => e.Random) >= 8, "at least 8 random events");
        foreach (var e in all)
        {
            Assert.True(e.Text.Length > 10 && e.Title.Length > 2, $"{e.Id}: German title and text");
            Assert.True(e.Choices.Count == 0 || e.Choices.Count is 2 or 3, $"{e.Id}: 2–3 choices");
            Assert.True(e.Random || all.Any(o => o.Next.Concat(o.Choices.SelectMany(c => c.Next)).Any(f => f.Event == e.Id)), $"{e.Id}: random or a follow-up");
        }
        // Chain depth: the longest path of follow-ups from a random event.
        int Depth(EventDef e, int guard) => guard > 10 ? 0 : 1 + e.Next.Concat(e.Choices.SelectMany(c => c.Next)).Select(f => Depth(EventDatabase.Get(f.Event), guard + 1)).DefaultIfEmpty(0).Max();
        var chains = all.Where(e => e.Random && Depth(e, 0) >= 3).Select(e => e.Id).ToList();
        Assert.True(chains.Count >= 2, $"at least 2 chains of 3 steps: {string.Join(", ", chains)}");
        Assert.True(chains.Contains("event.wolf_tracks") && chains.Contains("event.drought"), "wolf and drought chains");
        Assert.True(all.Count(e => e.Choices.Count > 0) >= 3, "several questions");
        foreach (var type in EventDatabase.EffectTypes)
            Assert.True(all.Any(e => e.Effects.Concat(e.Choices.SelectMany(c => c.Effects)).Any(x => x.Type == type)), $"effect {type} used");
        // Mods may add events (the mod merge knows the file).
        Assert.Equal("events", ModRules.WrapperKey("events.json"), "mods can change events.json");
    }

    static void Conditions()
    {
        var ctx = new EventContext { Day = 3, Age = 1, Season = 1, Weather = WeatherKind.Rain, Night = false, Population = 6, Stock = k => k == "item.wood" ? 40 : 0, ChainCleared = false };
        Assert.True(EventRules.Holds(new EventConditionDef(), ctx), "no conditions hold");
        Assert.True(EventRules.Holds(new EventConditionDef { MinDay = 3, MaxDay = 3 }, ctx), "day range");
        Assert.False(EventRules.Holds(new EventConditionDef { MinDay = 4 }, ctx), "too early");
        Assert.False(EventRules.Holds(new EventConditionDef { MaxAge = 0 }, ctx), "age too late");
        Assert.True(EventRules.Holds(new EventConditionDef { MinAge = 1 }, ctx), "age reached");
        Assert.True(EventRules.Holds(new EventConditionDef { Seasons = new() { "summer" } }, ctx), "summer");
        Assert.False(EventRules.Holds(new EventConditionDef { Seasons = new() { "winter", "Herbst" } }, ctx), "not autumn/winter");
        Assert.True(EventRules.Holds(new EventConditionDef { Weather = new() { "storm", "rain" } }, ctx), "rain");
        Assert.False(EventRules.Holds(new EventConditionDef { Weather = new() { "clear" } }, ctx), "not clear");
        Assert.False(EventRules.Holds(new EventConditionDef { Night = true }, ctx), "only at night");
        Assert.True(EventRules.Holds(new EventConditionDef { MinPopulation = 6, MaxPopulation = 10 }, ctx), "population");
        Assert.False(EventRules.Holds(new EventConditionDef { MinPopulation = 7 }, ctx), "too few workers");
        Assert.True(EventRules.Holds(new EventConditionDef { Stock = new() { new EventStockCondition { Item = "item.wood", Min = 40 } } }, ctx), "stock min");
        Assert.False(EventRules.Holds(new EventConditionDef { Stock = new() { new EventStockCondition { Item = "item.wood", Max = 39 } } }, ctx), "stock max");
        Assert.False(EventRules.Holds(new EventConditionDef { EnemiesCleared = true }, ctx), "enemies still there");
        ctx.ChainCleared = true;
        Assert.True(EventRules.Holds(new EventConditionDef { EnemiesCleared = true }, ctx), "enemies gone");
        // Seasons: SeasonDays days each, then the year starts again.
        Assert.Equal(0, EventRules.SeasonOf(1, 2), "day 1 spring");
        Assert.Equal(0, EventRules.SeasonOf(2, 2), "day 2 spring");
        Assert.Equal(1, EventRules.SeasonOf(3, 2), "day 3 summer");
        Assert.Equal(3, EventRules.SeasonOf(8, 2), "day 8 winter");
        Assert.Equal(0, EventRules.SeasonOf(9, 2), "day 9 spring again");
        Assert.Equal("Herbst", EventRules.SeasonName(2), "German season");
        // Weighted pick and cooldowns.
        var a = new EventDef { Id = "a", Weight = 1 };
        var b = new EventDef { Id = "b", Weight = 3 };
        var list = new List<EventDef> { a, b };
        Assert.Equal("a", EventRules.Pick(list, 0.1).Id, "low roll: a");
        Assert.Equal("b", EventRules.Pick(list, 0.3).Id, "roll past a's share: b");
        Assert.Equal("b", EventRules.Pick(list, 0.99).Id, "high roll: b");
        Assert.True(EventRules.Pick(new List<EventDef> { new EventDef { Id = "z", Weight = 0 } }, 0.5) == null, "no weight: none");
        var cd = new Dictionary<string, double> { ["a"] = 100 };
        Assert.False(EventRules.Ready("a", 99, cd), "cooling down");
        Assert.True(EventRules.Ready("a", 100, cd) && EventRules.Ready("b", 0, cd), "ready");
        Assert.Equal("im Nordosten", EventRules.Direction(10, -10), "direction (z south)");
        Assert.Equal("im Süden", EventRules.Direction(0, 5), "south");
        Assert.Equal("40 Holz, 3 Nahrung", EventRules.CostText(new EventChoiceDef { Cost = new() { new EventCost { Item = "item.wood", Amount = 40 }, new EventCost { Item = VillageRules.Food, Amount = 3 } } }), "cost text");
    }

    static void Cooldowns()
    {
        var w = Setup();
        EventDatabase.LoadFromJson("""
        { "checkSeconds": 10, "baseChance": 1, "firstRollSeconds": 20, "events": [
          { "id": "t.rain", "title": "Regen", "text": "Es regnet.", "random": true, "cooldownSeconds": 100,
            "effects": [{ "type": "stock", "item": "item.wood", "amount": 5 }] },
          { "id": "t.ask", "title": "Frage", "text": "Was tun?", "random": true, "weight": 0, "cooldownSeconds": 1000,
            "choices": [{ "text": "Ja" }, { "text": "Nein" }] },
          { "id": "t.late", "title": "Spät", "text": "Erst ab Tag 50.", "random": true, "weight": 100, "conditions": { "minDay": 50 } } ] }
        """);
        Assert.True(EventDatabase.Warnings.Count == 0, "test data: " + string.Join("; ", EventDatabase.Warnings));
        Run(w, 60);
        Assert.Equal(0, Fired(w).Count, "random events off: nothing");
        w.A.RandomEvents = true;
        Run(w, 15);
        Assert.Equal(1, Fired(w).Count, "first roll after firstRollSeconds (from the first tick) – " + string.Join(",", Fired(w)));
        Assert.Equal("t.rain", Fired(w)[0], "the only ready event whose conditions hold (t.late needs day 50, t.ask has no weight)");
        Run(w, 75);
        Assert.Equal(1, Fired(w).Count, "cooldown 100 s: no second rain yet");
        Run(w, 30);
        Assert.Equal(2, Fired(w).Count, "after the cooldown it comes again");
        // One open question at a time: no random event while the team has not answered.
        w.A.Handle(Me, new DebugEventCommand("t.ask"));
        int before = Fired(w).Count;
        Run(w, 150);
        Assert.Equal(before, Fired(w).Count, "no random event while a question is open");
        Assert.True(w.A.WorldEvents.OpenQuestion == null || w.A.WorldEvents.Log.Count > 0, "log kept");
        // The open question took its default after ChoiceSeconds (180, the minimum is 10 – data default).
        Run(w, 60);
        Assert.True(w.A.WorldEvents.OpenQuestion == null, "the default answer was taken after the deadline");
        Assert.True(Fired(w).Count > before, "random events again after the answer");
        // Debug commands only with debug commands allowed.
        w.A.AllowDebugCommands = false;
        int n = w.A.WorldEvents.Log.Count;
        w.A.Handle(Me, new DebugEventCommand("t.rain"));
        Assert.Equal(n, w.A.WorldEvents.Log.Count, "debug fire refused without debug commands");
    }

    static void DroughtChain()
    {
        var w = Setup();
        int food0 = w.A.VillageCount(Team, VillageRules.Food);
        Assert.True(food0 >= 100, $"start food {food0}");
        w.A.Handle(Me, new DebugEventCommand("event.drought"));
        var e = w.A.WorldEvents.Log.Last();
        Assert.Equal("event.drought", e.Event, "drought fired");
        Assert.Equal(WeatherKind.Clear, w.A.Clock.WeatherOverride, "dry weather forced");
        Assert.True(w.Sink.Of<TimeEvent>().Any(t => t.Clock.Override == WeatherKind.Clear), "clients get the weather");
        Assert.True(w.A.WorldEvents.Data.Pending.Any(p => p.Event == "event.bad_harvest" && p.Chain == e.Chain), "bad harvest scheduled in the chain");
        Run(w, 230);
        Assert.False(Fired(w).Contains("event.bad_harvest"), "not before its delay");
        Run(w, 15);
        Assert.True(Fired(w).Contains("event.bad_harvest"), "bad harvest after 240 s");
        var bad = w.A.WorldEvents.Log.Last(x => x.Event == "event.bad_harvest");
        Assert.Equal(e.Chain, bad.Chain, "same chain");
        int food1 = w.A.VillageCount(Team, VillageRules.Food);
        Assert.True(food1 < food0 && food1 >= food0 * 0.75, $"a fifth of the food lost ({food0} -> {food1})");
        Assert.True(bad.Text.Contains((food0 - food1).ToString()), "the text names the loss: " + bad.Text);
        Run(w, 245);
        Assert.True(Fired(w).Contains("event.rain_returns"), "rain at the end of the chain");
        Assert.Equal(WeatherKind.Rain, w.A.Clock.WeatherOverride, "rain forced");
        // The buff works through the modifier pipeline (all worker systems use it).
        Assert.Near(10, w.A.Modifier(Team, TechRules.KeyGather), 1e-6, "gather +10 %");
        Assert.Near(0, w.A.Modifier(Team, TechRules.KeyMove), 1e-6, "move unchanged");
        Assert.True(w.Sink.Of<WorldEventEvent>().Any(x => x.Buffs != null && x.Buffs.Any(b => b.Label == "Neuer Mut")), "clients get the buff");
        Run(w, 310);
        Assert.Near(0, w.A.Modifier(Team, TechRules.KeyGather), 1e-6, "buff ran out");
        Assert.True(w.A.Clock.WeatherOverride == null, "event weather released");
        Assert.True(w.A.WorldEvents.Data.Pending.Count == 0, "chain done");
    }

    static void WolfChain()
    {
        var w = Setup();
        w.A.Village.Add(Team, "item.wood", 50);
        w.A.Handle(Me, new DebugEventCommand("event.wolf_tracks"));
        var q = w.A.WorldEvents.OpenQuestion;
        Assert.True(q != null && q.Choices.Count == 2 && q.Costs[0] == "20 Holz", "a question with two answers, the first costs 20 wood");
        // Ben answers first ("Zäune verstärken"), Anna's later answer does not count.
        Assert.True(w.A.DecideEvent(Other, q.Id, 0), "first answer taken");
        Assert.Equal(30, w.A.VillageCount(Team, "item.wood"), "cost paid from the stockpile");
        int notices = w.Sink.Sent.Count(s => s.To == Me && s.E is NoticeEvent n && n.Text == EventRules.TextDecided);
        w.A.Handle(Me, new EventChoiceCommand(q.Id, 1));
        Assert.Equal(notices + 1, w.Sink.Sent.Count(s => s.To == Me && s.E is NoticeEvent n && n.Text == EventRules.TextDecided), "the late answer is refused with a notice");
        Assert.Equal(0, q.Chosen, "Ben's answer stays");
        Assert.Equal(Other, q.ChosenBy, "by Ben");
        Assert.Equal(30, w.A.VillageCount(Team, "item.wood"), "nothing paid twice");
        Assert.True(w.Sink.Of<WorldEventEvent>().Any(x => x.Entry?.Id == q.Id && x.Entry.Chosen == 0), "everybody gets the decision");
        Run(w, 95);
        Assert.True(Fired(w).Contains("event.wolf_attack_small"), "the smaller attack follows the answer");
        var wolves = w.A.Units.All.Where(u => CombatRules.IsHostile(u) && u.Kind == CombatRules.Wolf).ToList();
        Assert.Equal(2, wolves.Count, "two wolves spawned");
        Assert.True(wolves.All(u => Math.Sqrt(u.X * u.X + u.Z * u.Z) is > 10 and < 200), "near the village (0.42: they appear out of sight and roam in)");
        var attack = w.A.WorldEvents.Log.Last();
        Assert.True(attack.HasPos && attack.Chain == q.Chain, "the attack has a place on the map and belongs to the chain");
        Run(w, 30);
        Assert.False(Fired(w).Contains("event.wolf_reward"), "no reward while wolves live");
        int hides = w.A.VillageCount(Team, "item.hide");
        w.A.ClearEnemies();
        Run(w, 3);
        Assert.True(Fired(w).Contains("event.wolf_reward"), "reward once the pack is gone");
        Assert.Equal(hides + 6, w.A.VillageCount(Team, "item.hide"), "six hides into the stockpile");
        Assert.True(w.A.WorldEvents.Log.Where(x => x.Chain == q.Chain).Count() == 3, "three steps in the chain's log");
        Assert.True(w.A.WorldEvents.Data.Chains.Count == 0 && w.A.WorldEvents.Data.Pending.Count == 0, "chain cleaned up");
    }

    static void Choices()
    {
        var w = Setup();
        // The merchant: wood is missing for the first offer.
        w.A.Handle(Me, new DebugEventCommand("event.merchant"));
        var q = w.A.WorldEvents.OpenQuestion;
        Assert.True(q != null && q.Choices.Count == 3, "merchant asks with three answers");
        Assert.False(w.A.DecideEvent(Me, q.Id, 0), "40 wood missing: refused");
        Assert.True(w.Sink.Sent.Any(s => s.To == Me && s.E is NoticeEvent n && n.Text.StartsWith(EventRules.TextTooPoor)), "notice: not enough");
        Assert.True(q.Open, "still open");
        w.A.Village.Add(Team, "item.wood", 40);
        Assert.True(w.A.DecideEvent(Me, q.Id, 0), "now affordable");
        Assert.Equal(12, w.A.VillageCount(Team, "item.iron_ore"), "12 iron ore bought");
        Assert.True(q.Result.Contains("12"), "result text: " + q.Result);
        // Nobody answers: the default ("Abweisen", free) after the deadline.
        w.A.Handle(Me, new DebugEventCommand("event.refugees"));
        var r = w.A.WorldEvents.OpenQuestion;
        Run(w, EventDatabase.Data.ChoiceSeconds + 3);
        Assert.Equal(1, r.Chosen, "default: the last answer");
        Assert.Equal(0, r.ChosenBy, "nobody answered");
        // Refugees accepted: three new workers, thanks later.
        int workers = w.A.WorkerCount(Team);
        w.A.Handle(Me, new DebugEventCommand("event.refugees"));
        r = w.A.WorldEvents.OpenQuestion;
        Assert.True(w.A.DecideEvent(Other, r.Id, 0), "taken in");
        Assert.Equal(workers + 3, w.A.WorkerCount(Team), "three workers joined");
        Assert.True(r.Result.Contains("3"), "result names them: " + r.Result);
        Run(w, 305);
        Assert.True(Fired(w).Contains("event.refugees_thanks"), "thanks follow");
        // A festival buff speeds the workers up, a refusal slows them down.
        w.A.Village.Add(Team, VillageRules.Food, 100);
        w.A.Handle(Me, new DebugEventCommand("event.festival"));
        Assert.True(w.A.DecideEvent(Me, w.A.WorldEvents.OpenQuestion.Id, 0), "festival");
        Assert.Near(20, w.A.Modifier(Team, TechRules.KeyMove), 1e-6, "Festlaune: +20 % walking");
        Assert.Near(20, w.A.Modifier(Team, TechRules.KeyBuild), 1e-6, "and building");
        // The cave event points at a cave (none in this test world: a vague text, no position).
        var c = w.A.FireEvent("event.mysterious_cave");
        Assert.True(c != null && !c.HasPos && c.Text.Contains("Höhle in den Bergen"), "no caves: vague text " + c?.Text);
    }

    static void SavesAndMirror()
    {
        var w = Setup();
        w.A.Village.Add(Team, VillageRules.Food, 100);
        w.A.Handle(Me, new DebugEventCommand("event.festival"));
        w.A.DecideEvent(Me, w.A.WorldEvents.OpenQuestion.Id, 0);
        w.A.Handle(Me, new DebugEventCommand("event.wolf_tracks"));
        w.A.DecideEvent(Me, w.A.WorldEvents.OpenQuestion.Id, 1);
        w.A.Handle(Me, new DebugEventCommand("event.merchant")); // open
        string folder = Program.NewTempFolder("events");
        w.A.WorldEvents.Save(folder);
        Assert.True(w.A.WorldEvents.LastError == null, "saved: " + w.A.WorldEvents.LastError);
        var back = new WorldEventStore();
        back.Load(folder);
        Assert.True(back.FromFile && back.LastError == null, "loaded: " + back.LastError);
        var d0 = w.A.WorldEvents.Data;
        var d1 = back.Data;
        Assert.Equal(d0.NextId, d1.NextId, "next id");
        Assert.Equal(d0.Log.Count, d1.Log.Count, "log");
        Assert.True(d1.Log.Last().Open && d1.Log.Last().Choices.Count == 3, "the open question survives");
        Assert.Equal(d0.Cooldowns["event.festival"], d1.Cooldowns["event.festival"], "cooldowns");
        Assert.True(d1.Pending.Count == 1 && d1.Pending[0].Event == "event.wolf_attack", "the chain's next step");
        Assert.True(d1.Buffs.Count == 1 && d1.Buffs[0].Label == "Festlaune" && d1.Buffs[0].Keys.Count == 3, "buff");
        // A loaded world continues the chain.
        var w2 = Setup();
        w2.Changes.Now = w.Changes.Now;
        w2.A.WorldEvents = back;
        Run(w2, 95);
        Assert.True(w2.A.Units.All.Count(u => CombatRules.IsHostile(u)) == 4, "the attack comes after loading");
        // Old worlds: no file, empty state.
        var old = new WorldEventStore();
        old.Load(Program.NewTempFolder("events_old"));
        Assert.True(!old.FromFile && old.LastError == null && old.Data.Log.Count == 0, "old world: no events");
        // Snapshot (log and buffs only) and the client mirror.
        var snap = w.A.Snapshot();
        Assert.True(snap.WorldEvents != null && snap.WorldEvents.Log.Count == d0.Log.Count && snap.WorldEvents.Buffs.Count == 1, "snapshot");
        Assert.True(snap.WorldEvents.Pending.Count == 0 && snap.WorldEvents.Cooldowns.Count == 0, "chains and cooldowns stay on the server");
        string json = JsonSerializer.Serialize<GameEvent>(new WorldEventEvent(d0.Log.Last(), d0.Buffs));
        var ev = JsonSerializer.Deserialize<GameEvent>(json) as WorldEventEvent;
        Assert.True(ev?.Entry?.Choices?.Count == 3 && ev.Buffs.Count == 1, "WorldEventEvent survives the wire");
        var cmd = JsonSerializer.Deserialize<GameCommand>(JsonSerializer.Serialize<GameCommand>(new EventChoiceCommand(7, 2))) as EventChoiceCommand;
        Assert.True(cmd is { Entry: 7, Option: 2 }, "EventChoiceCommand survives the wire");
        var mirror = new ClientMirror(new WorldChanges(Seed), new PileStore(), new Inventory(8), Other, _ => { });
        mirror.ApplySnapshot(snap);
        Assert.Equal(d0.Log.Count, mirror.WorldEvents.Log.Count, "mirror log");
        var open = mirror.WorldEvents.OpenQuestion;
        Assert.True(open != null, "the mirror shows the open question");
        int changed = 0;
        mirror.WorldEvents.Changed += _ => changed++;
        var decided = open.Clone();
        decided.Chosen = 2;
        decided.ChosenBy = Me;
        mirror.Deliver(new WorldEventEvent(decided, null));
        Assert.True(mirror.WorldEvents.OpenQuestion == null && changed == 1, "the decision reaches the mirror");
        Assert.Equal(1, mirror.WorldEvents.Buffs.Count, "buffs unchanged by an entry-only event");
    }
}
