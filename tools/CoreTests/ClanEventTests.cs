using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.33: world events per team (clan): every clan gets its own questions, answers, follow-ups and rewards at its own
/// village; only its members answer; cooldowns, random rolls and the save are per team; team 1 keeps the old keys.
/// </summary>
public static class ClanEventTests
{
    const int P1 = NetConst.HostNetId, P2 = 2, P3 = 3;
    const int Home = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("events 0.33: a clan's wolf chain: own question, only members answer, cost, wolves and reward at the clan's village", WolfChainPerClan);
        add("events 0.33: one open question per team, cooldowns per team, random rolls per team with players online", RollsPerTeam);
        add("events 0.33: leader-only clans: a member's paid answer is refused, a free one counts; save keeps the teams; old entries are team 1", RightsAndSave);
    }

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
        public string LastNoticeTo(int netId) => Sent.Where(x => x.To == netId).Select(x => x.E).OfType<NoticeEvent>().LastOrDefault()?.Text;
    }

    sealed class World
    {
        public WorldChanges Changes;
        public GameAuthority A;
        public NetSink Sink;
        public int Clan;
        public Building HomeTc, ClanTc;
    }

    static World Setup()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        EventDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "events.json")));
        var w = new World { Changes = new WorldChanges(77) { Now = 1000 }, Sink = new NetSink() };
        w.A = new GameAuthority(w.Changes, new PileStore(), new NoNodes())
        {
            Sink = w.Sink, Events = new EventBus(), EnemySpawning = false, RandomEvents = false, AllowDebugCommands = true,
            Clock = new WorldClock(77, 30), GroundAt = (x, z) => 2f,
        };
        w.A.Village = new VillageStore();
        w.A.AddPlayer(P1, new Inventory(8), 0, 0);
        w.A.AddPlayer(P2, new Inventory(8), 300, 300);
        w.A.AddPlayer(P3, new Inventory(8), 302, 300);
        w.A.SetPlayerId(P1, "p1");
        w.A.SetPlayerId(P2, "p2");
        w.A.SetPlayerId(P3, "p3");
        w.A.SeedStartStock(Home);
        w.HomeTc = w.A.EnsureTownCenter(Home, 0, 0);
        w.A.Handle(P2, new DiplomacyCommand("found", Name: "Waldbund"));
        w.Clan = w.A.TeamOf(P2);
        w.A.Handle(P2, new DiplomacyCommand("invite", Player: P3));
        w.A.Handle(P3, new DiplomacyCommand("join", w.Clan));
        w.ClanTc = w.A.Buildings.All.First(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == w.Clan);
        return w;
    }

    static void Run(World w, double seconds)
    {
        for (double t = 0; t < seconds; t += 0.5)
        {
            w.Changes.Now += 0.5;
            w.A.Tick(0.5);
        }
    }

    static double DistTo(Building b, double x, double z)
    {
        var f = b.GetFootprint();
        return Math.Sqrt((x - f.CenterX) * (x - f.CenterX) + (z - f.CenterZ) * (z - f.CenterZ));
    }

    static void WolfChainPerClan()
    {
        var w = Setup();
        Assert.True(w.Clan >= 2 && w.A.TeamOf(P3) == w.Clan && w.A.TeamOf(P1) == Home, $"clan {w.Clan} with two members, P1 at home");
        w.A.Village.Add(w.Clan, "item.wood", 50);
        int homeWood = w.A.VillageCount(Home, "item.wood"), homeHides = w.A.VillageCount(Home, "item.hide");
        w.A.Handle(P2, new DebugEventCommand("event.wolf_tracks"));
        var store = w.A.WorldEvents;
        var q = store.OpenQuestionOf(w.Clan);
        Assert.True(q != null && q.Team == w.Clan, "the clan gets the question");
        Assert.True(store.OpenQuestionOf(Home) == null, "team 1 has no question");
        Assert.True(w.Sink.Sent.Any(s => s.E is WorldEventEvent { Entry: { } en } && en.Id == q.Id && en.Team == w.Clan), "the entry goes out with its team");

        // Somebody of another team cannot answer it.
        string refused = null;
        w.A.WorldEventRefused += (e, n, why) => refused = why;
        Assert.False(w.A.DecideEvent(P1, q.Id, 1), "team 1 player refused");
        Assert.True(q.Open && refused == EventRules.TextOtherClan && w.Sink.LastNoticeTo(P1) == EventRules.TextOtherClan, $"stays open, notice ({refused})");

        // A member answers (P3, not the founder): the cost comes from the clan's stockpile.
        Assert.True(w.A.DecideEvent(P3, q.Id, 0), "member answers");
        Assert.Equal(30, w.A.VillageCount(w.Clan, "item.wood"), "clan paid 20 wood");
        Assert.Equal(homeWood, w.A.VillageCount(Home, "item.wood"), "team 1 paid nothing");
        Assert.True(store.Data.Pending.Count == 1 && store.Data.Pending[0].Team == w.Clan, "the follow-up belongs to the clan");

        Run(w, 95);
        var attack = store.LogOf(w.Clan).LastOrDefault(e => e.Event == "event.wolf_attack_small");
        Assert.True(attack != null && attack.Chain == q.Chain, "the attack follows for the clan");
        Assert.True(!store.LogOf(Home).Any(), "team 1 has no events");
        var wolves = w.A.Units.All.Where(u => CombatRules.IsHostile(u) && u.Kind == CombatRules.Wolf).ToList();
        Assert.Equal(2, wolves.Count, "two wolves");
        Assert.True(wolves.All(u => DistTo(w.ClanTc, u.X, u.Z) < 200 && DistTo(w.HomeTc, u.X, u.Z) > 200), "at the clan's village (0.42: out of sight), not at team 1's");
        Assert.True(attack.HasPos && DistTo(w.ClanTc, attack.X, attack.Z) < 200, "the map marker at the clan's village");

        int clanHides = w.A.VillageCount(w.Clan, "item.hide");
        w.A.ClearEnemies();
        Run(w, 3);
        var reward = store.LogOf(w.Clan).LastOrDefault(e => e.Event == "event.wolf_reward");
        Assert.True(reward != null && reward.Chain == q.Chain, "reward for the clan");
        Assert.Equal(clanHides + 6, w.A.VillageCount(w.Clan, "item.hide"), "hides into the clan's stockpile");
        Assert.Equal(homeHides, w.A.VillageCount(Home, "item.hide"), "team 1 gets nothing");
    }

    static void RollsPerTeam()
    {
        var w = Setup();
        var store = w.A.WorldEvents;
        // One open question per team: both teams can have one at the same time.
        w.A.Handle(P1, new DebugEventCommand("event.wolf_tracks"));
        w.A.Handle(P2, new DebugEventCommand("event.wolf_tracks"));
        var home = store.OpenQuestionOf(Home);
        var clan = store.OpenQuestionOf(w.Clan);
        Assert.True(home != null && clan != null && home.Id != clan.Id, "a question for each team");
        Assert.True(store.Data.Cooldowns.ContainsKey("event.wolf_tracks") && store.Data.Cooldowns.ContainsKey($"event.wolf_tracks@{w.Clan}"), "cooldown per team (team 1 keeps the old key)");
        // The clan's answer does not decide team 1's question.
        Assert.True(w.A.DecideEvent(P2, clan.Id, 1), "clan answers its own");
        Assert.True(home.Open, "team 1's question stays open");
        Assert.True(w.A.DecideEvent(P1, home.Id, 1), "team 1 answers its own");

        // Random rolls: team 1 as before, the clan on its own clock (first roll no sooner than in a new world).
        w.A.WorldEvents.ReplaceAll(new WorldEventsData { Clock = 5000, NextRoll = 5000 });
        w.A.RandomEvents = true;
        Run(w, 1.5);
        var d = w.A.WorldEvents.Data;
        Assert.True(d.TeamRolls.TryGetValue(w.Clan, out double first) && first >= d.Clock + EventDatabase.Data.FirstRollSeconds - 3, $"the clan's first roll is scheduled ({first:0} at {d.Clock:0})");
        Assert.True(d.NextRoll > 5000, "team 1 rolled");
        // Only teams with a player online roll.
        w.A.RemovePlayer(P2);
        w.A.RemovePlayer(P3);
        d.TeamRolls[w.Clan] = d.Clock; // due
        Run(w, 1.5);
        Assert.True(d.TeamRolls[w.Clan] <= d.Clock, "no roll for a clan without players online");
    }

    static void RightsAndSave()
    {
        var w = Setup();
        w.A.Village.Add(w.Clan, "item.wood", 50);
        w.A.Handle(P2, new DiplomacyCommand("setting", Name: "all-off"));
        w.A.Handle(P2, new DebugEventCommand("event.wolf_tracks"));
        var q = w.A.WorldEvents.OpenQuestionOf(w.Clan);
        Assert.False(w.A.DecideEvent(P3, q.Id, 0), "a member may not pay from the stockpile (leader only)");
        Assert.Equal(TeamRules.TextLeaderOnly, w.Sink.LastNoticeTo(P3), "leader-only notice");
        Assert.True(w.A.DecideEvent(P3, q.Id, 1), "a free answer counts");

        // Save: entries, follow-ups, rolls and cooldowns keep their team.
        w.A.WorldEvents.Data.TeamRolls[w.Clan] = 1234;
        string folder = Program.NewTempFolder("clanevents");
        w.A.WorldEvents.Save(folder);
        var back = new WorldEventStore();
        back.Load(folder);
        Assert.True(back.LastError == null, "loaded: " + back.LastError);
        Assert.Equal(w.Clan, back.Data.Log.Last().Team, "entry team");
        Assert.True(back.Data.Pending.Count == 1 && back.Data.Pending[0].Team == w.Clan, "follow-up team");
        Assert.Equal(1234.0, back.Data.TeamRolls[w.Clan], "clan roll");
        Assert.True(back.Data.Cooldowns.ContainsKey($"event.wolf_tracks@{w.Clan}"), "clan cooldown");

        // Before 0.33 every entry was team 1 (Team 0 in the file).
        Assert.Equal(Home, EventRules.TeamOf(0), "old entries are team 1");
        Assert.Equal("event.x", EventRules.CooldownKey("event.x", Home), "team 1 cooldown key unchanged");
        Assert.True(EventRules.Of(new EventEntry { Team = 0 }, Home) && !EventRules.Of(new EventEntry { Team = 0 }, w.Clan), "old entry belongs to team 1");
    }
}
