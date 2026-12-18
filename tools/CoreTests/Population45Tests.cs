using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.45 package P: population limit per age (src/Game/Population45.cs, GameAuthority.Population45.cs).</summary>
public static class Population45Tests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("popcap45: ages.json caps rise with the age, the last one reaches the world default; inherit, bad values reported", Parsing);
        add("popcap45: limit = min(housing, age cap, world option); reason and town centre text", Math_);
        add("popcap45: the authority sends the limit, training stops at it, a new age raises it; off = housing only", Authority);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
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

    static void Parsing()
    {
        Load();
        int n = TechDatabase.Ages.Count;
        Assert.True(n >= 2, "ages loaded");
        for (int i = 0; i < n; i++) Assert.True(TechDatabase.Ages[i].PopulationCap is > 0, $"age {i} has a populationCap");
        for (int i = 1; i < n; i++) Assert.True(AgeRules.PopulationCap(i) > AgeRules.PopulationCap(i - 1), $"age {i} allows more than age {i - 1}");
        Assert.Equal(PopulationRules.DefaultWorldLimit, AgeRules.PopulationCap(n - 1), "the last age reaches the world default");
        Assert.Equal(AgeRules.PopulationCap(n - 1), AgeRules.PopulationCap(n + 3), "past the last age: the last one");
        Assert.False(TechDatabase.Warnings.Any(w => w.Contains("populationCap")), "no warning for the shipped file");
        try
        {
            TechDatabase.LoadAgesFromJson("""
                {"ages": [
                  {"id": "age.a", "name": "A"},
                  {"id": "age.b", "name": "B", "populationCap": 30},
                  {"id": "age.c", "name": "C"},
                  {"id": "age.d", "name": "D", "populationCap": 0},
                ]}
                """);
            Assert.True(TechDatabase.Warnings.Any(w => w.Contains("age.d: populationCap")), $"bad value reported: {string.Join(" | ", TechDatabase.Warnings)}");
            Assert.Equal(PopulationRules.MaxWorldLimit, AgeRules.PopulationCap(0), "no cap before: no age limit");
            Assert.Equal(30, AgeRules.PopulationCap(1), "age B");
            Assert.Equal(30, AgeRules.PopulationCap(2), "inherited");
            Assert.Equal(30, AgeRules.PopulationCap(3), "a bad value falls back to the age before");
        }
        finally
        {
            TechDatabase.LoadAgesFromJson(Data("ages.json"));
        }
    }

    static void Math_()
    {
        Load();
        int cap0 = AgeRules.PopulationCap(0), last = TechDatabase.Ages.Count - 1;
        Assert.Equal(10, PopulationRules.Effective(10, 0, 2000), "housing holds");
        Assert.Equal(cap0, PopulationRules.Effective(cap0 + 50, 0, 2000), "the age holds");
        Assert.Equal(25, PopulationRules.Effective(cap0 + 50, 0, 25), "the world option holds");
        Assert.Equal(cap0 + 50, PopulationRules.Effective(cap0 + 50, last, 2000), "last age: housing again");
        Assert.Equal(PopulationRules.DefaultWorldLimit, PopulationRules.WorldLimit(0), "0 = default");
        Assert.Equal(PopulationRules.MinWorldLimit, PopulationRules.WorldLimit(3), "lower bound");
        Assert.Equal(PopulationRules.MaxWorldLimit, PopulationRules.WorldLimit(99999), "upper bound");
        Assert.Equal(0, PopulationRules.Effective(0, 0, 2000), "no housing");
        Assert.Equal("Häuser", PopulationRules.Reason(10, 0, 10), "reason housing");
        Assert.Equal("Zeitalter", PopulationRules.Reason(cap0 + 50, 0, cap0), "reason age");
        Assert.Equal("Welt", PopulationRules.Reason(cap0 + 50, 0, 25), "reason world");
        Assert.Equal($"Bevölkerung 19 / {cap0} (Zeitalter)", PopulationRules.Text(19, cap0 + 10, 0, cap0), "town centre text");
        Assert.True(VillageRules.MaxPopulation >= PopulationRules.DefaultWorldLimit, "housing may reach the world default");
    }

    static void Authority()
    {
        Load();
        var s = new Sink();
        var a = new GameAuthority(new WorldChanges(5) { Now = 5000 }, new PileStore(), new NoNodes())
        {
            Sink = s, GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Peaceful, EnemySpawning = false, AllowDebugCommands = true,
        };
        a.AddPlayer(Me, new Inventory(24), 9.5, -1);
        var tc = a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        int cap0 = AgeRules.PopulationCap(0);
        int houses = cap0 / 5 + 2; // housing above the age cap
        for (int i = 0; i < houses; i++) a.Buildings.Add(new Building { Def = "building.house", X = 40 + 8 * i, Z = 40, Team = Team });
        int housing = VillageRules.Capacity(a.Buildings.All, Team);
        Assert.True(housing > cap0, $"housing {housing} above the age cap {cap0}");
        for (int i = 0; i < cap0 - 2; i++) a.SpawnWorker(Team, 6 + i % 6, 6 + i / 6);
        void Run(double seconds)
        {
            for (double t = 0; t < seconds; t += 0.05)
            {
                a.Changes.Now += 0.05;
                a.Tick(0.05);
            }
        }

        // Off (the test modes): housing only.
        a.SetPopulationCap45(false, 2000);
        Assert.Equal(housing, a.Village.Population(Team).Capacity, "off: housing");

        // On: the age cap holds; training stops at it.
        a.SetPopulationCap45(true, 2000);
        Assert.Equal(cap0, a.Village.Population(Team).Capacity, "on: the age cap");
        Assert.True(s.Events.OfType<VillageEvent>().Any(e => e.Team == Team && e.Capacity == cap0), "limit sent to the clients");
        a.Village.Add(Team, VillageRules.Food, 5000);
        a.Handle(Me, new TrainUnitCommand(tc.Id, 10));
        Assert.Equal(2, tc.Training?.Queued ?? 0, "only two more fit under the age cap");
        a.Handle(Me, new TrainUnitCommand(tc.Id, -10));

        // The world option holds below the age cap.
        a.SetPopulationCap45(true, 20);
        Assert.Equal(20, a.Village.Population(Team).Capacity, "world option");
        a.Handle(Me, new TrainUnitCommand(tc.Id, 1));
        Assert.Equal(0, tc.Training?.Queued ?? 0, "full: nothing queued");

        // A new age raises the limit (sent at once).
        a.SetPopulationCap45(true, 2000);
        a.Handle(Me, new DebugTroopsCommand("age", TechDatabase.Ages[^1].Id));
        Run(0.2);
        Assert.Equal(housing, a.Village.Population(Team).Capacity, "last age: housing holds again");
    }
}
