using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.47 AI villages (package D): abandoned clans are taken over after their rest, the AI plays with the real commands and
/// follows the leading player clan by difficulty, the state is saved and loads from 0.46 files without it.</summary>
public static class AiVillage47Tests
{
    const int P1 = NetConst.HostNetId, P2 = 2;

    public static void Register(Action<string, Action> add)
    {
        add("ai47: an expired clan becomes an AI village (notice, mirrored state, actor with the rights of a leader, nobody joins)", Takeover);
        add("ai47: growth over 60 simulated minutes per difficulty (Leicht < Mittel < Schwer; a follower never passes the players)", Growth);
        add("ai47: the AI state and the world option are saved; 0.46 files without them load with the defaults", SaveLoad);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) => Array.Empty<(ResourceId, NodeFacts)>();
    }

    static string Data(string file) => File.ReadAllText(Path.Combine(Program.DataFolder, file));

    static (GameAuthority A, Sink S, WorldChanges W, int Team) Setup(int difficulty, int leaderAge)
    {
        ItemDatabase.LoadFromJson(Data("items.json"));
        BuildingDatabase.LoadFromJson(Data("buildings.json"));
        TechDatabase.LoadAgesFromJson(Data("ages.json"));
        TechDatabase.LoadTechsFromJson(Data("techs.json"));
        TroopDatabase.LoadFromJson(Data("troops.json"));
        var s = new Sink();
        var w = new WorldChanges(47) { Now = 100 };
        var a = new GameAuthority(w, new PileStore(), new NoNodes())
        {
            Sink = s, GroundAt = (x, z) => 2f, Events = new EventBus(), VillageAi = { Difficulty = difficulty },
            TechGating = _ => true, ConstructionSites = _ => true, AllowDebugCommands = true,
        };
        a.AddPlayer(P1, new Inventory(24), 0, 0);
        a.AddPlayer(P2, new Inventory(24), 400, 0);
        a.SetPlayerId(P1, "p1");
        a.SetPlayerId(P2, "p2");
        a.SeedStartStock(VillageRules.DefaultTeam);
        a.EnsureTownCenter(VillageRules.DefaultTeam, 0, 0);
        // the leading player clan (team 1, P1) is at this age
        var t1 = a.Tech.Team(VillageRules.DefaultTeam);
        t1.Age = TechDatabase.Ages[leaderAge].Id;
        // P2 founds a clan far away and leaves it
        a.Handle(P2, new DiplomacyCommand("found", Name: "Erlenbund"));
        int team = a.TeamOf(P2);
        a.EnsureTownCenter(team, 400, 0);
        a.VillageDeposit(team, "item.wood", 200);
        a.VillageDeposit(team, "item.stone", 100);
        for (int i = 0; i < 3; i++) a.SpawnWorker(team, 400 + i, 20);
        a.Handle(P2, new DiplomacyCommand("leave"));
        a.RemovePlayer(P2); // the former member is gone: the village is far from every player
        return (a, s, w, team);
    }

    static void Run(GameAuthority a, WorldChanges w, double seconds, double dt = 0.25)
    {
        for (double t = 0; t < seconds; t += dt)
        {
            w.Now += dt;
            a.Tick(dt);
        }
    }

    static void Takeover()
    {
        var (a, s, w, team) = Setup(AiVillageRules.Hard, 2);
        var clan = a.Teams.Get(team);
        Run(a, w, 30);
        Assert.True(clan.Ai == null && a.ClanRestOf(clan) == ClanRest.Resting, "still resting: no AI yet");
        w.Now += ClanRules.RestSeconds;
        Run(a, w, AiVillageRules.TakeoverInterval + 1);
        Assert.True(clan.Ai != null && clan.Ai.Difficulty == AiVillageRules.Hard, "taken over with the world's difficulty");
        Assert.True(s.Events.Any(e => e.To == 0 && e.Event is NoticeEvent n && n.Text.Contains("Erlenbund") && n.Text.Contains("KI")), "notice to everybody");
        Assert.True(s.Events.Any(e => e.Event is TeamsEvent te && te.Data.Teams.Any(t => t.Id == team && t.Ai != null)), "the AI state goes out with the teams");
        int actor = AiVillageRules.ActorNet(team);
        Assert.Equal(team, a.TeamOf(actor), "the actor belongs to the village");
        Assert.True(TeamRules.CanControl(a.Teams, AiVillageRules.ActorKey(team), team, team, ClanRight.Manage), "the actor has the rights of a leader");
        Assert.True(!TeamRules.CanControl(a.Teams, AiVillageRules.ActorKey(team), team, VillageRules.DefaultTeam, ClanRight.Use), "but nothing of other teams");
        a.AddPlayer(P2, new Inventory(24), 400, 0);
        a.SetPlayerId(P2, "p2");
        a.Handle(P2, new DiplomacyCommand("join", team));
        Assert.Equal(VillageRules.DefaultTeam, a.TeamOf(P2), "nobody joins an AI village");
        // it plays: one decision places a building through the authority (owner = the actor)
        a.VillageAi.ThinkNow(team);
        Assert.True(a.Buildings.All.Any(b => b.Team == team && b.Owner == AiVillageRules.ActorKey(team)), $"the AI placed a building ({clan.Ai.Goal})");
        Assert.True(clan.Ai.Actions > 0, "actions counted");
        Assert.True(AiVillageRules.Summary(clan.Ai).StartsWith("KI-Dorf (Schwer) · Zeitalter"), AiVillageRules.Summary(clan.Ai));
    }

    sealed record Sample(int Minute, int Age, int Buildings, int Workers, int Troops, int Towers, int Strength, int Supplied, string Goal);

    static List<Sample> Grow(int difficulty, int leaderAge, int minutes)
    {
        var (a, _, w, team) = Setup(difficulty, leaderAge);
        var clan = a.Teams.Get(team);
        w.Now += ClanRules.RestSeconds;
        var list = new List<Sample>();
        for (int m = 1; m <= minutes; m++)
        {
            Run(a, w, 60, 0.5);
            if (m % 15 == 0)
            {
                var v = clan.Ai;
                Assert.True(v != null, "taken over");
                list.Add(new Sample(m, v.Age, v.Buildings, v.Workers, v.Troops, v.Towers, v.Strength, (int)v.Supplied, v.Goal));
            }
        }
        return list;
    }

    static void Growth()
    {
        const int leader = 3, minutes = 60;
        var results = new Dictionary<int, List<Sample>>();
        foreach (int d in new[] { AiVillageRules.Easy, AiVillageRules.Normal, AiVillageRules.Hard }) results[d] = Grow(d, leader, minutes);
        foreach (var (d, list) in results)
            Console.WriteLine($"  ai47 {AiVillageRules.Name(d)}: " + string.Join(" | ", list.Select(x =>
                $"{x.Minute} min: Zeitalter {x.Age}, {x.Buildings} Geb., {x.Workers} Arb., {x.Troops} Sold., {x.Towers} Türme, Stärke {x.Strength}, Nachschub {x.Supplied} ({x.Goal})")));
        var easy = results[AiVillageRules.Easy].Last();
        var normal = results[AiVillageRules.Normal].Last();
        var hard = results[AiVillageRules.Hard].Last();
        Assert.True(results.Values.SelectMany(l => l).All(x => x.Age <= leader), "a follower never passes the leading player clan");
        Assert.True(results[AiVillageRules.Easy].All(x => x.Age <= leader - 1), "Leicht stays an age behind");
        Assert.True(hard.Age >= normal.Age && normal.Age >= easy.Age && hard.Age > easy.Age, $"ages by difficulty {easy.Age}/{normal.Age}/{hard.Age}");
        Assert.True(hard.Strength > normal.Strength && normal.Strength > easy.Strength, $"strength by difficulty {easy.Strength}/{normal.Strength}/{hard.Strength}");
        Assert.True(easy.Buildings > 3 && hard.Buildings > easy.Buildings, $"the villages grow ({easy.Buildings}/{normal.Buildings}/{hard.Buildings} buildings)");
        Assert.True(results[AiVillageRules.Hard].First().Age >= 1, "Schwer follows fast: an age up within 15 minutes");
    }

    static void SaveLoad()
    {
        var (a, _, w, team) = Setup(AiVillageRules.Easy, 1);
        w.Now += ClanRules.RestSeconds;
        Run(a, w, AiVillageRules.TakeoverInterval + 1);
        var v = a.AiVillageOf(team);
        Assert.True(v != null, "taken over");
        a.VillageAi.SetRelation(team, VillageRules.DefaultTeam, -30);
        string folder = Path.Combine(Program.TempRoot, "ai47_" + Guid.NewGuid().ToString("N")[..6]);
        a.Teams.Save(folder);
        var back = new TeamStore();
        back.Load(folder);
        var lv = back.Get(team)?.Ai;
        Assert.True(lv != null && lv.Difficulty == AiVillageRules.Easy && lv.Since == v.Since && lv.RelationTo(VillageRules.DefaultTeam) == -30,
            "AI state, difficulty and relation survive saving");
        // a 0.46 teams.json (no "ai") loads as a clan of players
        string json = File.ReadAllText(Path.Combine(folder, TeamStore.FileName));
        using (var doc = JsonDocument.Parse(json))
            Assert.True(json.Contains("\"ai\"", StringComparison.OrdinalIgnoreCase), "the file holds the AI state");
        string old = System.Text.RegularExpressions.Regex.Replace(json, "\"[Aa]i\"\\s*:\\s*\\{[^{}]*(\\{[^{}]*\\}[^{}]*)*\\}\\s*,?", "");
        File.WriteAllText(Path.Combine(folder, TeamStore.FileName), old);
        var old46 = new TeamStore();
        old46.Load(folder);
        Assert.True(old46.Get(team) != null && old46.Get(team).Ai == null && old46.LastError == null, $"0.46 file loads without AI ({old46.LastError})");
        // the world option (WorldConfig.AiVillages, not part of the CoreTests build) is checked by the tour step "ai47"
        Assert.Equal(AiVillageRules.Normal, AiVillageRules.Clamp(AiVillageRules.DefaultDifficulty), "default Mittel");
        Assert.Equal(AiVillageRules.Hard, AiVillageRules.Clamp(9), "out of range = Schwer");

        // 0.47.1: "aiVillages" of server.json
        string path = Path.Combine(Program.NewTempFolder("aiserver"), ServerConfig.FileName);
        new ServerConfig().Save(path);
        Assert.True(File.ReadAllText(path).Contains("\"aiVillages\": \"world\""), "a new server.json names the option");
        foreach (var (value, key, level) in new (string, string, int?)[] { ("hard", "hard", 2), ("Leicht", "easy", 0), (" NORMAL ", "normal", 1), ("egal", "world", null), ("", "world", null) })
        {
            File.WriteAllText(path, $"{{ \"aiVillages\": \"{value}\" }}");
            string read = ServerConfig.Load(path, out _).AiVillages;
            Assert.True(read == key && AiVillageRules.FromKey(read) == level, $"'{value}' reads as {key} ({read})");
        }
        File.WriteAllText(path, "{ }");
        Assert.Equal("world", ServerConfig.Load(path, out _).AiVillages, "missing: the world's own option");
        var (live, _, _, aiTeam) = Setup(AiVillageRules.Normal, 1);
        live.Handle(P1, new DiplomacyCommand("debug-ai-expire", Team: aiTeam));
        Assert.True(live.AiVillageOf(aiTeam)?.Difficulty == AiVillageRules.Normal, "AI village with the world's option");
        live.VillageAi.SetDifficulty(AiVillageRules.Hard);
        Assert.True(live.AiVillageOf(aiTeam).Difficulty == AiVillageRules.Hard && live.VillageAi.Difficulty == AiVillageRules.Hard, "existing and new AI villages changed");
    }
}
