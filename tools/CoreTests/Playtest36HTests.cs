using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.36 playtest package H: research costs by age, the early scout raid, the rich harvest, event signals, store history.</summary>
public static class Playtest36HTests
{
    const int Team = VillageRules.DefaultTeam, Me = 1;

    public static void Register(Action<string, Action> add)
    {
        add("playtest 0.36: research costs – age 2 more stone, age 3 planks and more stone than wood, iron only for big ones", Costs);
        add("playtest 0.36: early faction raids are one scout (first age, before day 5); the bandit event comes later", Scout);
        add("playtest 0.36: Reiche Ernte adds a food the workers produce that is in stock, as whole items", Harvest);
        add("playtest 0.36: event signals – questions and enemies are important (louder)", Sounds);
        add("playtest 0.36: store history – ring buffer every 10 s, windows 5/10/60 min, needs Lagerbuch, answer only to the asker", History);
    }

    sealed class NetSink : IEventSink
    {
        public readonly List<(int To, GameEvent E)> Sent = new();
        public void Send(int netId, GameEvent e) => Sent.Add((netId, e));
        public void Broadcast(GameEvent e) => Sent.Add((0, e));
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static void Load()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        EventDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "events.json")));
        WorkerResearchTests.LoadTechs();
    }

    static void Costs()
    {
        Load();
        int Sum(TechDef t, string item) => t.Cost.Where(c => c.Item == item).Sum(c => c.Amount);
        foreach (var t in TechDatabase.All)
        {
            int age = Math.Max(0, TechDatabase.AgeIndex(t.Age));
            if (age == 1) Assert.True(Sum(t, "item.stone") > 0, $"{t.Id}: Dorf costs stone");
            if (age >= 2)
            {
                Assert.True(Sum(t, "item.planks") > 0, $"{t.Id}: planks from Handwerk");
                Assert.True(Sum(t, "item.stone") > Sum(t, "item.wood"), $"{t.Id}: more stone than wood");
            }
            if (age == 3) Assert.True(Sum(t, IronRules.Bar) > 0, $"{t.Id}: Industrie keeps its iron bars (0.34)");
        }
        Assert.Equal(100, Sum(TechDatabase.Get("tech.granary"), "item.wood") + 20, "Vorratskammern: 80 wood (was 100)");
        Assert.True(Sum(TechDatabase.Get("tech.chain_mail"), IronRules.Bar) > 0 && Sum(TechDatabase.Get("tech.masonry"), IronRules.Bar) == 0, "iron only for the big Handwerk techs");
    }

    static void Scout()
    {
        Load();
        Assert.True(WarbandRules.ScoutRaid(0, 1) && WarbandRules.ScoutRaid(0, 4), "first age, days 1-4: scout");
        Assert.False(WarbandRules.ScoutRaid(0, 5), "day 5: the real raid");
        Assert.False(WarbandRules.ScoutRaid(1, 2), "Dorf: the real raid");
        var k = EnemyDatabase.Get(WarbandRules.BanditScout);
        var w = EnemyDatabase.Get(WarbandRules.BanditWarrior);
        Assert.True(k != null && k.Health < w.Health && k.Damage < w.Damage, "the scout is weak");
        Assert.True(CombatRules.IsBanditKind(WarbandRules.BanditScout), "raids like a bandit");
        Assert.True(WarbandRules.TextScout("Grauwolf-Clans", "Wolfsklamm").Contains("Späher"), "notice text");
        var bandits = EventDatabase.Get("event.bandit_scouts");
        var lone = EventDatabase.Get("event.bandit_lone_scout");
        Assert.True(bandits.Conditions.MinDay >= 6, "three bandits only from day 6");
        Assert.True(lone != null && lone.Effects.Single().Count == 1 && lone.Effects.Single().Enemy == WarbandRules.BanditScout && lone.Conditions.MaxDay < bandits.Conditions.MinDay, "before: a lone scout");
        Assert.True(EventDatabase.Warnings.Count == 0, "events: " + string.Join("; ", EventDatabase.Warnings));
    }

    static void Harvest()
    {
        Load();
        var items = new List<string> { "item.bread", "item.apple", "item.fish" };
        Assert.Equal("item.apple", EventRules.HarvestItem(items, i => i == "item.apple" ? 5 : 0, 0.7), "the only food in stock");
        Assert.Equal("item.bread", EventRules.HarvestItem(items, _ => 0, 0.7), "nothing in stock: the first");
        Assert.Equal("item.fish", EventRules.HarvestItem(items, i => i == "item.bread" ? 0 : 3, 0.9), "picked among those in stock");
        Assert.Equal(8, EventRules.HarvestCount("item.bread", 240), "240 Nahrung = 8 Brot");
        Assert.Equal(20, EventRules.HarvestCount("item.apple", 240), "= 20 Äpfel");
        var w = new GameAuthority(new WorldChanges(5) { Now = 1000 }, new PileStore(), new NoNodes())
        {
            Sink = new NetSink(), Events = new EventBus(), EnemySpawning = false, RandomEvents = false, AllowDebugCommands = true,
            Clock = new WorldClock(5, 30) { Frozen = false },
        };
        w.Village = new VillageStore();
        w.AddPlayer(Me, new Inventory(8), 0, 0);
        w.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        foreach (var f in VillageRules.FoodItems()) w.Village.Take(Team, f, 100000);
        w.Village.Add(Team, "item.fish", 4);
        var e = w.FireEvent("event.good_harvest");
        Assert.True(e != null && e.Effects.Contains("+16 Fisch"), "+16 Fisch: " + string.Join(", ", e?.Effects ?? new List<string>()));
        Assert.Equal(20, w.Village.Count(Team, "item.fish"), "fish in the stockpile");
        Assert.True(e.Text.Contains("16 Fisch"), "text names the food: " + e.Text);
    }

    static void Sounds()
    {
        Load();
        Assert.True(EventRules.Important(new EventEntry { Event = "event.wolf_tracks", Choices = new List<string> { "a", "b" }, Chosen = -1 }), "a question: important");
        Assert.True(EventRules.Important(new EventEntry { Event = "event.bandit_lone_scout", Chosen = -1 }), "enemies: important");
        Assert.False(EventRules.Important(new EventEntry { Event = "event.good_harvest", Chosen = -1 }), "a harvest: the soft signal");
    }

    static void History()
    {
        Load();
        var b = new StockHistoryBuffer();
        Assert.Equal(0, b.Series("item.wood", 5).Count, "empty");
        for (int i = 0; i < 400; i++) b.Record(new Dictionary<string, int> { ["item.wood"] = i, ["item.stone"] = 2 * i });
        Assert.Equal(StockHistoryRules.MaxSamples, b.Count, "at most 60 minutes");
        var s5 = b.Series("item.wood", 5);
        Assert.True(s5.Count == 30 && s5[^1] == 399 && s5[0] == 370, "5 min = 30 samples, newest last");
        Assert.Equal(360, b.Series("item.stone", 60).Count, "60 min");
        Assert.Equal(60, b.Series("item.stone", 10).Count, "10 min");
        Assert.Equal(30, b.Series("item.stone", 7).Count, "unknown window = 5 min");
        b.Record(new Dictionary<string, int> { ["item.stone"] = 5 });
        Assert.Equal(0, b.Series("item.wood", 5)[^1], "a key gone from the stock counts as 0");
        Assert.True(StockHistoryRules.Summary("Holz", new List<int> { 10, 30, 20 }, 5).StartsWith("Holz: 20"), "summary");

        var sink = new NetSink();
        var a = new GameAuthority(new WorldChanges(5) { Now = 1000 }, new PileStore(), new NoNodes()) { Sink = sink, Events = new EventBus(), AllowDebugCommands = true };
        a.AddPlayer(Me, new Inventory(8), 0, 0);
        a.AddPlayer(2, new Inventory(8), 2, 0);
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        a.Village.Add(Team, "item.wood", 40);
        for (int i = 0; i < 25; i++) a.Tick(1.0);
        Assert.Equal(2, a.StockHistoryOf(Team)?.Count ?? 0, "a sample every 10 s");
        a.Handle(Me, new StockHistoryCommand("item.wood", 5));
        Assert.True(sink.Sent.Any(x => x.To == Me && x.E is NoticeEvent n && n.Text == StockHistoryRules.TextLocked), "locked without Lagerbuch");
        Assert.False(sink.Sent.Any(x => x.E is StockHistoryEvent), "no series");
        a.Handle(Me, new DebugTechCommand(StockHistoryRules.Tech));
        a.Village.Add(Team, "item.wood", 10);
        for (int i = 0; i < 10; i++) a.Tick(1.0);
        a.Handle(Me, new StockHistoryCommand("item.wood", 60));
        var ev = sink.Sent.Where(x => x.E is StockHistoryEvent).ToList();
        Assert.True(ev.Count == 1 && ev[0].To == Me, "only to the asking player");
        var h = (StockHistoryEvent)ev[0].E;
        Assert.True(h.Values.SequenceEqual(new[] { 40, 40, 50 }) && h.Minutes == 60 && h.Interval == 10, "series " + string.Join(",", h.Values));
        Assert.True(a.StockHistoryOf(Team).Series(VillageRules.Food, 5).Count == 3, "Nahrung recorded too");
    }
}
