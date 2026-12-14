using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>The threat budget of a colony (src/Game/Threat.cs) and the raids it allows (GameAuthority.Raids.cs).</summary>
public static class RaidTests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("raids: table colony -> raid (budget, small colonies, ram only against real walls)", Table);
        add("raids: no raid before the colony is established (time and size), none in Friedlich, more in Stark", Established);
        add("raids: soldiers, towers and walls never make a raid worse than they are worth", DefencePays);
        add("raids: a camp announces its raid, attacks once, pauses; the total stays within the budget", Director);
        add("raids: the raid is called off when the camp is gone; a world event shares the budget", CalledOff);
        add("raids: warning, pause and attackers survive saving (sync = capture) and loading", Saved);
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

    static void Load()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        EventDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "events.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
    }

    static void Table()
    {
        Load();
        var rows = new (string Name, ColonyFacts C, int Min, int Max, bool Ram)[]
        {
            ("12 workers, Siedlung", new(12, 9, 0), 1, 3, false),
            ("19 workers, Dorf, wattle fence", new(19, 14, 1), 1, 3, false),
            ("19 workers, Dorf, palisade ring", new(19, 14, 1, WallTier: 0, WallPieces: 60), 1, 3, false),
            ("30 workers, Dorf, no defence", new(30, 22, 1), 2, 7, false),
            ("40 workers, Dorf, palisade, 5 soldiers", new(40, 28, 1, Soldiers: 5, Towers: 1, WallTier: 0, WallPieces: 60), 3, 10, true),
            ("80 workers, Handwerk, stone, 15 soldiers", new(80, 50, 2, Soldiers: 15, Towers: 4, WallTier: 1, WallPieces: 90), 6, 16, true),
            ("200 workers, Industrie, stone, 40 soldiers", new(200, 120, 3, Soldiers: 40, Towers: 8, WallTier: 1, WallPieces: 150), 12, 18, true),
        };
        int last = 0;
        foreach (var (name, c, min, max, ram) in rows)
        {
            var p = ThreatRules.Plan(c, EnemyMode.Normal);
            string got = $"{name}: {p.Text()} (budget {ThreatRules.Budget(c, EnemyMode.Normal):0.0})";
            Console.WriteLine("     " + got);
            Assert.True(p.Total >= min && p.Total <= max, $"{got}, expected {min}-{max}");
            Assert.Equal(ram, p.Rams > 0, $"{got}: ram");
            Assert.True(p.OnlyScouts || ThreatRules.CostOf(p) <= ThreatRules.Budget(c, EnemyMode.Normal) + 1e-6, $"{got}: within the budget");
            Assert.True(p.Total >= last, $"{got}: grows along the table");
            last = p.Total;
        }
        foreach (int workers in new[] { 5, 12, 19 })
        {
            var weak = ThreatRules.Plan(new(workers, 16, 1), EnemyMode.Normal);
            Assert.True(weak.Warriors + weak.Archers + weak.Rams == 0 && weak.Total <= 3, $"{workers} workers without soldiers: only weak ones");
        }
        // The first raids are smaller than later ones.
        var big = new ColonyFacts(60, 40, 2, Raids: 0);
        Assert.True(ThreatRules.Budget(big, EnemyMode.Normal) < ThreatRules.Budget(big with { Raids = 10 }, EnemyMode.Normal), "the first raid is smaller");
        // A faction cannot send more than its strength allows.
        Assert.True(ThreatRules.CostOf(ThreatRules.Plan(big with { Raids = 10 }, EnemyMode.Normal, 3)) <= 3, "limited by the faction's strength");
    }

    static void Established()
    {
        Load();
        var ready = new ColonyFacts(15, 12, 1, Seconds: 1e6);
        Assert.True(ThreatRules.Established(ready, EnemyMode.Normal), "old and big enough");
        Assert.False(ThreatRules.Established(ready with { Seconds = 1000 }, EnemyMode.Normal), "too young");
        Assert.False(ThreatRules.Established(ready with { Workers = 9 }, EnemyMode.Normal), "too few people");
        Assert.False(ThreatRules.Established(ready with { Buildings = 5 }, EnemyMode.Normal), "too few buildings");
        Assert.False(ThreatRules.Established(ready, EnemyMode.Peaceful), "Friedlich: none");
        Assert.True(ThreatRules.Plan(ready, EnemyMode.Peaceful) == null && ThreatRules.Budget(ready, EnemyMode.Peaceful) == 0, "Friedlich: no plan");
        var (n, s) = (EnemyDatabase.Mode(EnemyMode.Normal), EnemyDatabase.Mode(EnemyMode.Strong));
        Assert.True(s.RaidMinSeconds < n.RaidMinSeconds && s.RaidPauseSeconds < n.RaidPauseSeconds, "Stark: earlier and more often");
        var mid = new ColonyFacts(40, 28, 1, Soldiers: 5);
        Assert.True(ThreatRules.CostOf(ThreatRules.Plan(mid, EnemyMode.Strong)) >= 1.3 * ThreatRules.CostOf(ThreatRules.Plan(mid, EnemyMode.Normal)), "Stark: clearly stronger");
    }

    static void DefencePays()
    {
        Load();
        foreach (int workers in new[] { 15, 25, 45, 90 })
        foreach (int age in new[] { 1, 2 })
        {
            var bare = new ColonyFacts(workers, workers * 2 / 3, age);
            double b0 = ThreatRules.Budget(bare, EnemyMode.Normal);
            for (int soldiers = 1; soldiers <= 30; soldiers++)
            {
                var armed = bare with { Soldiers = soldiers };
                double more = ThreatRules.Budget(armed, EnemyMode.Normal) - b0;
                Assert.True(more <= ThreatRules.DefenceWorth(armed) * 0.5, $"{workers} workers, {soldiers} soldiers: the raid grows by {more:0.0}, they are worth {ThreatRules.DefenceWorth(armed):0.0}");
            }
        }
    }

    // ---------------------------------------------------------------- the authority

    sealed class World
    {
        public GameAuthority A;
        public Sink S = new();
        public Building Tc;
        public List<(RaidPlan Plan, string Source)> Announced = new(), Sent = new();
    }

    static World Village(int workers = 14, int houses = 9)
    {
        Load();
        var w = new World();
        w.A = new GameAuthority(new WorldChanges(5) { Now = 5000 }, new PileStore(), new NoNodes())
        {
            Sink = w.S, GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false,
        };
        w.A.AddPlayer(Me, new Inventory(24), 9.5, -1);
        w.A.SetPlayerId(Me, "p1");
        w.Tc = w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        w.A.AllowDebugCommands = true;
        w.A.Tech.Team(Team).Age = "age.village";
        w.A.Village.Add(Team, VillageRules.Food, 400);
        for (int i = 0; i < workers; i++) w.A.SpawnWorker(Team, -4 - i % 5, -4 - i / 5);
        for (int i = 0; i < houses; i++) w.A.Buildings.Add(new Building { Def = VillageRules.House, X = -20 + i * 5, Z = 20, Team = Team });
        w.A.RaidAnnounced += (_, p, s) => w.Announced.Add((p, s));
        w.A.WarbandSent += (_, p, s) => w.Sent.Add((p, s));
        return w;
    }

    static void Run(GameAuthority a, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.1)
        {
            a.Changes.Now += 0.1;
            a.Tick(0.1);
            if (until != null && until()) return;
        }
    }

    static void Director()
    {
        var w = Village();
        var a = w.A;
        // Two camps and a third: never more than one raid at a time.
        foreach (var (x, z) in new[] { (110, 0), (0, 120), (-120, 0) }) a.Handle(Me, new DebugConquestCommand("camp", X: x, Z: z, Value: 3));
        foreach (var c in a.FactionStates.Camps) c.RaidAt = 0;
        a.EnemySpawning = true;
        Run(a, 30);
        Assert.Equal(0, w.Announced.Count, "a young colony is left alone");
        a.RaidOf(Team).Since = a.Changes.Now - 1e5;
        Run(a, 15, () => w.Announced.Count > 0);
        Assert.Equal(1, w.Announced.Count, "one camp announces a raid");
        Assert.True(w.S.Notices.Any(n => n.StartsWith("Angriff in 75 s aus ")), "warning with direction: " + w.S.Notices.LastOrDefault());
        Assert.True(w.S.Events.OfType<RaidWarningEvent>().Any(e => e.Seconds > 60 && e.Wind != "" && e.Size != ""), "countdown for the clients");
        Assert.Equal(0, w.Sent.Count, "nobody is there yet");
        Run(a, 60);
        Assert.Equal(0, w.Sent.Count, "60 s later: still time to prepare");
        int most = 0;
        Run(a, 30, () => w.Sent.Count > 0);
        Assert.Equal(1, w.Sent.Count, "the raid arrives");
        Run(a, 120, () =>
        {
            most = Math.Max(most, a.Units.All.Count(u => WarbandRules.Raids(u, a.Changes.Now)));
            return false;
        });
        Assert.True(most >= 1 && most <= 3, $"14 workers without soldiers: {most} attackers in total");
        Assert.Equal(1, w.Announced.Count, "no second raid while the first one runs");
        Run(a, 600, () => !a.RaidOf(Team).Running);
        double ended = a.Changes.Now;
        Assert.False(a.RaidOf(Team).Running, "the raid ended");
        while (a.Units.All.Count(u => u.Kind == UnitRules.Worker) < 14) a.SpawnWorker(Team, -6, -6);
        Run(a, EnemyDatabase.Mode(EnemyMode.Normal).RaidPauseSeconds - 30);
        Assert.Equal(1, w.Announced.Count, "pause after the raid");
        Run(a, 120, () => w.Announced.Count > 1);
        Assert.Equal(2, w.Announced.Count, "then another camp may come");
    }

    static void CalledOff()
    {
        var w = Village();
        var a = w.A;
        a.Handle(Me, new DebugConquestCommand("camp", X: 110, Z: 0, Value: 3));
        a.Handle(Me, new DebugTroopsCommand("camp-raid", X: 110, Z: 0, Value: 75));
        Assert.True(a.RaidOf(Team).Announced && w.Sent.Count == 0, "announced");
        a.FactionStates.Camps[0].Destroyed = true;
        Run(a, 3);
        Assert.True(!a.RaidOf(Team).Announced && w.S.Notices.Contains(ThreatRules.TextCalledOff), "called off with a notice");
        Assert.True(w.S.Events.OfType<RaidWarningEvent>().Last().Seconds == 0, "the countdown ends");
        Run(a, 90);
        Assert.Equal(0, w.Sent.Count, "nobody comes");

        // The event "Banditen" while the pause runs: nobody appears; later: at most the budget, as the colony's raid.
        a.EnemySpawning = true;
        a.FactionStates.Camps[0].RaidAt = double.MaxValue;
        a.FireEvent("event.bandit_scouts");
        Run(a, 1);
        Assert.Equal(0, a.Units.All.Count(WarbandRules.IsMember), "not established: the event brings nobody");
        a.RaidOf(Team).Since = -1e9;
        a.RaidOf(Team).EndedAt = -1e9;
        a.FireEvent("event.bandit_scouts");
        Run(a, 1);
        int came = a.Units.All.Count(WarbandRules.IsMember);
        Assert.True(came >= 1 && came <= 3 && a.RaidOf(Team).Running && a.RaidOf(Team).Source == "event", $"the event is the raid now ({came})");
    }

    static void Saved()
    {
        var w = Village();
        var a = w.A;
        a.Handle(Me, new DebugTroopsCommand("warband", X: 60, Z: 0, Count: 2, Value: 1));
        var ids = a.RaidOf(Team).Units.ToList();
        Assert.Equal(3, ids.Count, "three attackers");
        a.RaidOf(3).ArrivesAt = a.Changes.Now + 40;
        a.RaidOf(3).Plan = new RaidPlan { Bandits = 2 };
        string sa = Program.NewTempFolder("raids_sync"), sb = Program.NewTempFolder("raids_capture");
        a.FactionStates.Save(sa);
        var batch = new SaveBatch(sb);
        batch.Add(a.FactionStates.CaptureSave(sb));
        Assert.True(SaveWriter.Run(batch).Ok, "capture written");
        Assert.True(File.ReadAllBytes(Path.Combine(sa, FactionStore.FileName)).SequenceEqual(File.ReadAllBytes(Path.Combine(sb, FactionStore.FileName))), "factions.json: same bytes");
        var back = new FactionStore();
        back.Load(sa);
        var r = back.Raids.Single(x => x.Team == Team);
        Assert.True(r.Running && r.Units.SequenceEqual(ids) && r.Count == 1 && r.Plan.Warriors == 2, "the raid under way");
        var t = back.Raids.Single(x => x.Team == 3);
        Assert.True(t.Announced && t.Plan.Bandits == 2, "the announced raid");
        a.FactionStates = back;
        Assert.Equal(3, a.RestoreRaids(), "attackers found again");
        a.ClearRaiders();
        Assert.True(!a.RaidOf(Team).Running && !a.Units.All.Any(WarbandRules.IsMember), "cleared");
    }
}
