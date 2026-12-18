using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.43 combat fixes (src/Game/Combat43.cs, GameAuthority.Combat43.cs).</summary>
public static class Combat43Tests
{
    const int Me = NetConst.HostNetId, Other = 7, Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("combat43: defence attracts raids only a little (90-100 % of the economy); Bedrohung text", Threat);
        add("combat43: a ruin loses one upgrade step, not all", RuinStep);
        add("combat43: soldiers hit foreign heroes only at war with PvP on, for half the blow", HeroDamage);
        add("combat43: towers shoot at troops of a clan at war", TowerAtWar);
        add("combat43: combat notices go only to the clan", ClanNotices);
        add("combat43: no raid while nobody of the clan is online; raiders stop their siege", OfflineRaids);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public IEnumerable<string> NoticesTo(int netId) => Events.Where(x => x.To == netId || x.To == 0).Select(x => x.Event).OfType<NoticeEvent>().Select(n => n.Text);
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

    static (GameAuthority A, Sink S) Setup(double otherX = 120, double otherZ = 120)
    {
        Load();
        var s = new Sink();
        var a = new GameAuthority(new WorldChanges(5) { Now = 5000 }, new PileStore(), new NoNodes())
        {
            Sink = s, GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false, AllowDebugCommands = true,
        };
        a.AddPlayer(Me, new Inventory(24), 9.5, -1);
        a.AddPlayer(Other, new Inventory(24), otherX, otherZ);
        a.SetPlayerId(Me, "p1");
        a.SetPlayerId(Other, "p2");
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        a.Village.Add(Team, VillageRules.Food, 400);
        return (a, s);
    }

    static void Run(GameAuthority a, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            a.Changes.Now += 0.05;
            a.Tick(0.05);
            if (until != null && until()) return;
        }
    }

    /// <summary>The other player founds a clan; returns its team.</summary>
    static int OwnClan(GameAuthority a)
    {
        a.Handle(Other, new DiplomacyCommand("found", Name: "Kampfbund"));
        return a.TeamOf(Other);
    }

    static void Threat()
    {
        Load();
        var bare = new ColonyFacts(40, 28, 1);
        var armed = bare with { Soldiers = 30, Towers = 4 };
        double eco = ThreatRules.EconomyWorth(bare), b0 = ThreatRules.Budget(bare, EnemyMode.Normal), b1 = ThreatRules.Budget(armed, EnemyMode.Normal);
        Assert.True(Math.Abs(b0 / b1 - 0.9) < 1e-6, $"without defence 90 % of the full budget ({b0:0.00} of {b1:0.00}, economy {eco:0.00})");
        Assert.True(b1 <= b0 / 0.9 + 1e-6, "defence never adds more than the economy is worth");
        string t0 = Combat43Rules.Text(bare, EnemyMode.Normal), t1 = Combat43Rules.Text(armed, EnemyMode.Normal);
        Assert.True(t0.StartsWith("Bedrohung: ") && t0.Contains("Bewohner") && !t0.Contains("Verteidigung"), t0);
        Assert.True(t1.Contains("Verteidigung"), t1);
        Assert.Equal("keine", Combat43Rules.Level(0), "no budget");
        Assert.True(Combat43Rules.Level(1) == "gering" && Combat43Rules.Level(20) == "sehr hoch", "levels");
        Assert.True(ThreatRules.Budget(bare, EnemyMode.Peaceful) == 0 && Combat43Rules.Text(bare, EnemyMode.Peaceful).StartsWith("Bedrohung: keine"), "Friedlich: none");
    }

    static void RuinStep()
    {
        Load();
        var b = new Building { Def = VillageRules.House, X = 4, Z = 4, Team = Team, Tier = 2, StoreLevel = 1, SpeedLevel = 0, FocusLevel = 3 };
        var r = RuinRules.Of(b, 10);
        Assert.True(r.Of.Tier == 1 && r.Of.StoreLevel == 0 && r.Of.SpeedLevel == 0 && r.Of.FocusLevel == 2, $"one step less: tier {r.Of.Tier}, store {r.Of.StoreLevel}, focus {r.Of.FocusLevel}");
        Assert.True(r.Clone().Of.Tier == 1, "kept by the copy");
        Assert.Equal(0, RuinRules.Of(new Building { Def = VillageRules.House }, 0).Of.Tier, "never below level 1");
    }

    static void HeroDamage()
    {
        var (a, s) = Setup();
        int t2 = OwnClan(a);
        var hero = a.VitalsOf(Other);
        var soldier = a.SpawnSoldier(Team, MilitaryRules.Spearman, 121.5, 120);
        float full = hero.Health;
        Run(a, 5);
        Assert.Equal(full, hero.Health, "neutral: no blow");
        a.Handle(Other, new DiplomacyCommand("war", Team));
        Run(a, 5);
        Assert.Equal(full, hero.Health, "war, but PvP off: no blow");
        a.PvpEnabled = true;
        int struck = a.HeroesStruck;
        Run(a, 10, () => hero.Health < full);
        Assert.True(a.HeroesStruck > struck && hero.Health < full, $"war + PvP: the soldier strikes the hero ({hero.Health:0.0} of {full:0.0})");
        float blow = MilitaryRules.Blow(soldier, null, 1.0, false);
        float lost = full - hero.Health;
        Assert.True(lost <= Combat43Rules.HeroBlow(blow) + 1e-3 && Combat43Rules.HeroBlow(blow) < blow, $"half the blow: lost {lost:0.00}, blow {blow:0.00}");
        Assert.True(Math.Abs(Combat43Rules.HeroBlow(10f) - 10f * Combat43Rules.HeroDamageFactor) < 1e-6 && Combat43Rules.HeroDamageFactor < 1f, "factor");
    }

    static void TowerAtWar()
    {
        var (a, s) = Setup(-150, 0);
        var tower = a.Buildings.Add(new Building { Def = DefenseRules.Watchtower, X = 6, Z = 6, Team = Team }); // centre (7, 7)
        long archer = a.SpawnSoldier(Team, MilitaryRules.Archer, 3, 6).Id;
        a.CommandTroops(Me, new TroopCommand(new List<long> { archer }, "garrison", Target: tower.Id));
        Run(a, 30, () => a.GarrisonOf(tower.Id) == 1);
        Assert.Equal(1, a.GarrisonOf(tower.Id), "an archer mans the tower");
        int t2 = OwnClan(a);
        var shots = new List<Unit>();
        a.ArrowShot += (_, u) => shots.Add(u);
        var foe = a.SpawnSoldier(t2, MilitaryRules.Spearman, 19, 7);
        foe.Stance = (byte)TroopStance.StandFast; // stays where it is
        a.PvpEnabled = true;
        Run(a, 4);
        Assert.False(shots.Any(u => u.Team == t2), "neutral clan: no arrow");
        a.Handle(Other, new DiplomacyCommand("war", Team));
        Run(a, 6, () => shots.Any(u => u.Team == t2));
        Assert.True(shots.Any(u => u.Id == foe.Id), "at war: the tower shoots at its soldier");
        shots.Clear();
        a.PvpEnabled = false;
        Run(a, 4);
        Assert.False(shots.Any(u => u.Team == t2), "PvP off: no arrow");
    }

    static void ClanNotices()
    {
        var (a, s) = Setup();
        int t2 = OwnClan(a);
        a.SpawnWorker(Team, 2, 6);
        s.Events.Clear();
        a.Alarm(Team, true);
        Assert.True(s.NoticesTo(Me).Contains(CombatRules.TextAlarmOn), "the clan gets the alarm");
        Assert.False(s.NoticesTo(Other).Contains(CombatRules.TextAlarmOn), "another clan does not");
        a.Alarm(Team, false);
        // A wolf attacks a worker of the village: only its clan hears of it.
        s.Events.Clear();
        a.SpawnEnemy(CombatRules.Wolf, 4, 8, 4, 8);
        a.EnemyMode = EnemyMode.Strong;
        Run(a, 6, () => s.NoticesTo(Me).Any(n => n.EndsWith("greifen an!")));
        Assert.True(s.NoticesTo(Me).Any(n => n.EndsWith("greifen an!")), "attack notice to the clan");
        Assert.False(s.NoticesTo(Other).Any(n => n.EndsWith("greifen an!")), "not to another clan");
        Assert.False(s.Events.Any(e => e.To == 0 && e.Event is NoticeEvent), "no combat notice to everybody");
    }

    static void OfflineRaids()
    {
        Load();
        var s = new Sink();
        var a = new GameAuthority(new WorldChanges(5) { Now = 5000 }, new PileStore(), new NoNodes())
        {
            Sink = s, GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false, AllowDebugCommands = true,
        };
        a.AddPlayer(Me, new Inventory(24), 9.5, -1);
        a.SetPlayerId(Me, "p1");
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        a.Tech.Team(Team).Age = "age.village";
        a.Village.Add(Team, VillageRules.Food, 400);
        for (int i = 0; i < 14; i++) a.SpawnWorker(Team, -4 - i % 5, -4 - i / 5);
        for (int i = 0; i < 9; i++) a.Buildings.Add(new Building { Def = VillageRules.House, X = -20 + i * 5, Z = 20, Team = Team });
        int announced = 0, sent = 0;
        a.RaidAnnounced += (_, _, _) => announced++;
        a.WarbandSent += (_, _, _) => sent++;
        a.Handle(Me, new DebugConquestCommand("camp", X: 110, Z: 0, Value: 3));
        foreach (var c in a.FactionStates.Camps) c.RaidAt = 0;
        a.RaidOf(Team).Since = a.Changes.Now - 1e5;
        a.EnemySpawning = true;
        Assert.True(a.ClanOnline(Team), "the clan is online");
        // Offline: no raid is announced.
        a.RemovePlayer(Me);
        Assert.False(a.ClanOnline(Team), "the clan is offline");
        Run(a, 30);
        Assert.Equal(0, announced, "nobody online: no raid");
        // Back: the raid is announced (with the threat), then the clan leaves before it arrives: it is called off.
        a.AddPlayer(Me, new Inventory(24), 9.5, -1);
        a.SetPlayerId(Me, "p1");
        Run(a, 15, () => announced > 0);
        Assert.Equal(1, announced, "online: the camp announces its raid");
        Assert.True(s.NoticesTo(Me).Any(n => n.StartsWith("Angriff in ") && n.Contains("Bedrohung: ")), "warning with the threat: " + s.NoticesTo(Me).LastOrDefault());
        Assert.True(s.Events.Select(e => e.Event).OfType<RaidWarningEvent>().Any(e => e.Seconds > 0 && e.Size.Contains("Bedrohung")), "countdown shows the threat");
        a.RemovePlayer(Me);
        Run(a, EnemyDatabase.Raids.WarnSeconds + 5);
        Assert.True(sent == 0 && !a.RaidOf(Team).Announced && !a.RaidOf(Team).Running, "the clan went offline: the raid did not come");
        // A raid under way while the clan is online, then offline: the raiders stop their siege.
        a.AddPlayer(Me, new Inventory(24), 9.5, -1);
        a.SetPlayerId(Me, "p1");
        a.RaidOf(Team).EndedAt = -1e9;
        Run(a, 30, () => announced > 1);
        Run(a, EnemyDatabase.Raids.WarnSeconds + 5, () => sent > 0);
        Assert.Equal(1, sent, "online: the raid comes");
        a.RemovePlayer(Me);
        Run(a, 150);
        Assert.True(a.Buildings.All.Where(b => VillageRules.TeamOf(b) == Team).All(b => b.Damage == 0), "offline: no building was hit");
    }
}
