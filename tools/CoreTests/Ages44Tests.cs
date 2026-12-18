using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.44 package A: values per age from data/ages.json (src/Game/Ages44.cs) and the threat line (GameAuthority.Threat44.cs).</summary>
public static class Ages44Tests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("ages44: ages.json gives the same numbers as the old code (upgrade costs, iron bars, threat, archers, town centre speed)", SameAsBefore);
        add("ages44: an age without a value keeps the one before; bad values are reported; ten ages by data only", Inherit);
        add("ages44: threat line: peaceful, none, too small, else the raid warning's level and reason", StatusText);
        add("ages44: the authority sends the threat line to the clan when it changes", AuthoritySends);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public List<string> Threats(int netId) => Events.Where(x => x.To == netId).Select(x => x.Event).OfType<ThreatEvent>().Select(t => t.Text).ToList();
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static string Data(string file) => File.ReadAllText(Path.Combine(Program.DataFolder, file));

    static void Load()
    {
        ItemDatabase.LoadFromJson(Data("items.json"));
        BuildingDatabase.LoadFromJson(Data("buildings.json"));
        EnemyDatabase.LoadFromJson(Data("enemies.json"));
        TechDatabase.LoadAgesFromJson(Data("ages.json"));
        TechDatabase.LoadTechsFromJson(Data("techs.json"));
    }

    // ---------------------------------------------------------------- the numbers of 0.43 (as they stood in the code)

    static int OldAgeOf(BuildingDef def) => def?.Age switch
    {
        null or "" or "age.settlement" => 0,
        "age.village" => 1,
        "age.craft" => 2,
        "age.industry" => 3,
        _ => Math.Max(0, TechDatabase.AgeIndex(def.Age)),
    };

    static int OldBars(BuildingDef def, int toLevel)
    {
        if (toLevel < UpgradeRules.MaxLevel) return 0;
        int age = OldAgeOf(def);
        return age <= 0 ? 4 : age == 1 ? 6 : 8;
    }

    static List<BuildCost> OldCost(BuildingDef def, int toLevel)
    {
        int step = Math.Clamp(toLevel - 1, 1, UpgradeRules.MaxLevel - 1);
        int age = OldAgeOf(def);
        var list = new List<BuildCost>();
        void Add(string item, int amount)
        {
            if (amount > 0) list.Add(new BuildCost { Item = item, Amount = amount });
        }
        if (age <= 0)
        {
            Add("item.wood", step == 1 ? 20 : 15);
            Add("item.planks", step == 1 ? 0 : 20);
            Add("item.stone", step == 1 ? 10 : 25);
        }
        else if (age == 1)
        {
            Add("item.wood", step == 1 ? 10 : 0);
            Add("item.planks", step == 1 ? 10 : 35);
            Add("item.stone", step == 1 ? 10 : 30);
        }
        else
        {
            Add("item.planks", step == 1 ? 20 : 35);
            Add("item.stone", step == 1 ? 15 : 40);
        }
        Add(IronRules.Bar, OldBars(def, step + 1));
        return list;
    }

    static string Text(IEnumerable<BuildCost> list) => string.Join(", ", list.Select(c => $"{c.Amount} {c.Item}"));

    static void SameAsBefore()
    {
        Load();
        Assert.True(TechDatabase.Ages.Count == 4 && TechDatabase.Warnings.Count(w => w.StartsWith("age.")) == 0, $"four ages, no warnings: {string.Join(" | ", TechDatabase.Warnings)}");
        double[] store = { 0.5, 0.35, 0.25, 0.15 };
        for (int age = 0; age < 4; age++)
        {
            Assert.Near(age * 0.8, AgeRules.Threat(age), 1e-9, $"threat of age {age}");
            Assert.Equal(age >= 1, AgeRules.RaidArchers(age), $"archers in age {age}");
            Assert.Near(store[age], AgeRules.StoreSeconds(age), 1e-9, $"town centre seconds per item in age {age}");
            var tc = BuildingDatabase.Get(VillageRules.TownCenter);
            Assert.Near(store[age], StoreRules.SecondsPerItem(new Building { Def = tc.Id }, tc, age), 1e-9, $"StoreRules in age {age}");
            foreach (int w in new[] { 0, 7, 40 })
            {
                var c = new ColonyFacts(w, 12, age);
                Assert.Near(w * 0.1 + 12 * 0.05 + age * 0.8, ThreatRules.EconomyWorth(c), 1e-9, $"economic worth of {w} workers in age {age}");
            }
        }
        Assert.Near(0.15, AgeRules.StoreSeconds(9), 1e-9, "past the last age: the last age's value");
        int checkedDefs = 0;
        foreach (var def in BuildingDatabase.All.Where(d => UpgradeRules.CanUpgrade(d) && !PortalRules.IsPortal(d)))
        {
            Assert.Equal(OldAgeOf(def), UpgradeRules.AgeOf(def), $"{def.Id}: age index");
            for (int to = 1; to <= 3; to++)
            {
                Assert.Equal(Text(OldCost(def, to)), Text(UpgradeRules.Cost(def, to)), $"{def.Id}: cost of level {to}");
                Assert.Equal(OldBars(def, to), UpgradeRules.IronBars(def, to), $"{def.Id}: iron bars of level {to}");
            }
            checkedDefs++;
        }
        Assert.True(checkedDefs >= 15, $"upgradeable building types checked: {checkedDefs}");
        foreach (int age in new[] { 0, 1, 2, 3 })
        {
            var raid = ThreatRules.Plan(new ColonyFacts(100, 60, age, Soldiers: 2), EnemyMode.Normal);
            Assert.Equal(age >= 1, raid.Archers > 0, $"raid archers in age {age}: {raid.Text()}");
        }
        var cost = UpgradeRules.Cost(BuildingDatabase.Get(FoodRules.Hunter), 3);
        cost[0].Amount = 999;
        Assert.Equal(15, UpgradeRules.Cost(BuildingDatabase.Get(FoodRules.Hunter), 3)[0].Amount, "a fresh list each time (the data stays)");
    }

    static void Inherit()
    {
        Load();
        try
        {
            TechDatabase.LoadAgesFromJson("""
                {"ages": [
                  {"id": "age.a", "name": "A", "threat": 0.5, "upgradeLevel2": [{"item": "item.wood", "amount": 3}]},
                  {"id": "age.b", "name": "B", "storeSeconds": 0.2, "raidArchers": true},
                  {"id": "age.c", "name": "C", "threat": -1, "storeSeconds": 0, "upgradeLevel3": [{"item": "", "amount": 2}, {"item": "item.stone", "amount": 4}]},
                ]}
                """);
            var w = TechDatabase.Warnings;
            Assert.True(w.Any(x => x.Contains("age.c: threat")) && w.Any(x => x.Contains("age.c: storeSeconds")) && w.Any(x => x.Contains("upgradeLevel3")), $"warnings: {string.Join(" | ", w)}");
            Assert.Near(0.5, AgeRules.Threat(2), 1e-9, "a bad threat falls back to the age before");
            Assert.Near(0.5, AgeRules.StoreSeconds(0), 1e-9, "first age without storeSeconds: default");
            Assert.Near(0.2, AgeRules.StoreSeconds(2), 1e-9, "inherited store seconds");
            Assert.True(!AgeRules.RaidArchers(0) && AgeRules.RaidArchers(1) && AgeRules.RaidArchers(2), "archers from age B on");
            Assert.Equal("3 item.wood", Text(AgeRules.UpgradeCost(2, 2)), "level 2 inherited from age A");
            Assert.Equal("4 item.stone", Text(AgeRules.UpgradeCost(2, 3)), "level 3 of age C without the bad entry");
            Assert.Equal("", Text(AgeRules.UpgradeCost(1, 3)), "no level 3 list before age C");

            // Ten ages by data alone: values grow, a building of the tenth age takes its upgrade cost.
            var ages = Enumerable.Range(0, 10).Select(i =>
                FormattableString.Invariant($"{{\"id\": \"age.n{i}\", \"name\": \"N{i}\", \"threat\": {i * 0.8:0.0###}, \"storeSeconds\": {0.5 - i * 0.04:0.0###}")
                + (i % 3 == 0 ? $", \"upgradeLevel2\": [{{\"item\": \"item.planks\", \"amount\": {10 + i}}}]" : "") + "}");
            TechDatabase.LoadAgesFromJson("{\"ages\": [" + string.Join(",", ages) + "]}");
            Assert.Equal(10, TechDatabase.Ages.Count, "ten ages");
            Assert.Near(7.2, AgeRules.Threat(9), 1e-9, "threat of the tenth age");
            Assert.Near(0.14, AgeRules.StoreSeconds(9), 1e-9, "store seconds of the tenth age");
            Assert.Near(7.2 + 0.1 * 5, ThreatRules.EconomyWorth(new ColonyFacts(5, 0, 9)), 1e-9, "the tenth age in the threat budget");
            var def = new BuildingDef { Id = "building.test44", Name = "Test", Age = "age.n8", WorkerSlots = 1 };
            Assert.Equal("16 item.planks", Text(UpgradeRules.Cost(def, 2)), "age 8 takes the list of age 6");
        }
        finally
        {
            TechDatabase.LoadAgesFromJson(Data("ages.json"));
        }
    }

    static void StatusText()
    {
        Load();
        var big = new ColonyFacts(40, 28, 1);
        Assert.Equal(ThreatStatusRules.TextPeaceful, ThreatStatusRules.Text(big, EnemyMode.Peaceful), "Friedlich");
        Assert.Equal(ThreatStatusRules.TextNone, ThreatStatusRules.Text(new ColonyFacts(0, 0, 0), EnemyMode.Normal), "nothing to raid");
        Assert.Equal(Combat43Rules.Text(big, EnemyMode.Normal), ThreatStatusRules.Text(big, EnemyMode.Normal), "an established colony: the raid warning's line");
        string young = ThreatStatusRules.Text(big with { Seconds = 1 }, EnemyMode.Normal);
        Assert.True(young.StartsWith("Bedrohung: ") && young.EndsWith(ThreatStatusRules.TextSmall), young);
        string text = ThreatStatusRules.Text(new ColonyFacts(4, 3, 3), EnemyMode.Normal);
        Assert.True(text.Contains("(Zeitalter)"), $"a late age with few gnomes: the age is the reason ({text})");
    }

    static void AuthoritySends()
    {
        Load();
        var s = new Sink();
        var a = new GameAuthority(new WorldChanges(5) { Now = 5000 }, new PileStore(), new NoNodes())
        {
            Sink = s, GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false, AllowDebugCommands = true,
        };
        a.AddPlayer(Me, new Inventory(24), 9.5, -1);
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        void Run(double seconds)
        {
            for (double t = 0; t < seconds; t += 0.05)
            {
                a.Changes.Now += 0.05;
                a.Tick(0.05);
            }
        }
        Run(3);
        var sent = s.Threats(Me);
        Assert.True(sent.Count == 1 && sent[0].StartsWith("Bedrohung: ") && sent[0] == a.ThreatStatusText(Team), $"first line: {string.Join(" | ", sent)}");
        Run(8);
        Assert.Equal(1, s.Threats(Me).Count, "unchanged: not sent again");
        a.Handle(Me, new DebugTroopsCommand("age", "age.industry"));
        Run(3);
        sent = s.Threats(Me);
        Assert.True(sent.Count == 2 && sent[1] != sent[0] && sent[1].Contains("Zeitalter"), $"the age changes the line: {string.Join(" | ", sent)}");
        a.EnemyMode = EnemyMode.Peaceful;
        Run(3);
        Assert.Equal(ThreatStatusRules.TextPeaceful, s.Threats(Me).Last(), "Friedlich");
        Run(20);
        Assert.True(s.Threats(Me).Count >= 4, "sent again now and then (players who joined)");
    }
}
