using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>
/// 0.38 portals (src/Net/GameAuthority.Portals.cs): a pending unit trip (Unit.PortalTrip) is saved (sync = capture) and
/// finished after loading; edge cases (destination destroyed on the way, no fee at the portal, sites, wrecked and foreign
/// portals, far simulation, big groups); hostile faction raiders and wolves attack portals, neutral factions don't.
/// Timing only by simulation ticks.
/// </summary>
public static class PortalTests38
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("portals 0.38: a unit trip to a portal is saved (sync = capture, old files unchanged) and finished after loading", SaveLoad);
        add("portals 0.38: Heimportal destroyed on the way stops the walkers at once (one notice); no fee at the portal stops them there", Broken);
        add("portals 0.38: orders on an own site / wrecked portal / foreign portal are no trips; far from the hero and big groups still step through", Orders);
        add("portals 0.38: raiders of a hostile faction and wolves attack a portal; a neutral faction's raider and Friedlich wolves don't", Attackers);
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

    static (GameAuthority A, Sink S) Setup(EnemyMode mode = EnemyMode.Normal)
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
        var sink = new Sink();
        var a = new GameAuthority(new WorldChanges(7) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = sink, GroundAt = (x, z) => 2f, EnemyMode = mode, EnemySpawning = false, AllowDebugCommands = true,
        };
        a.Village = new VillageStore();
        a.ConstructionSites = null;
        a.AddPlayer(Me, new Inventory(24), 0, 0);
        a.SetPlayerId(Me, "p1");
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -30, Z = -30, Team = Team });
        return (a, sink);
    }

    static Building Portal(GameAuthority a, int x, int z, int team = Team) =>
        a.Buildings.Add(new Building { Def = PortalRules.Portal, X = x, Z = z, Team = team });

    static void Stock(GameAuthority a, int bread, int stone, int wood)
    {
        a.Village.Add(Team, "item.bread", bread);
        a.Village.Add(Team, "item.stone", stone);
        a.Village.Add(Team, "item.wood", wood);
    }

    /// <summary>Simulation ticks of 0.05 s (the clock follows), never wall time.</summary>
    static void Run(GameAuthority a, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            a.Changes.Now += 0.05;
            a.Tick(0.05);
            if (until != null && until()) return;
        }
    }

    static List<long> Workers(GameAuthority a, int n, double x, double z)
    {
        var ids = new List<long>();
        for (int i = 0; i < n; i++)
        {
            var (ox, oz) = UnitRules.FormationOffset(i, n);
            ids.Add(a.SpawnWorker(Team, x + ox * 1.4, z + oz * 1.4));
        }
        return ids;
    }

    static int Send(GameAuthority a, List<long> ids, Building portal) =>
        a.OrderUnits(Me, new UnitOrderCommand(ids, UnitOrder.Build, portal.X + 1.5, portal.Z + 1.5, null, portal.Id));

    static void SaveLoad()
    {
        var (a, _) = Setup();
        Stock(a, 40, 40, 100);
        var from = Portal(a, 10, 10);
        var home = Portal(a, 300, 10);
        a.Handle(Me, new PortalCommand("bind", from.Id, home.Id));
        var ids = Workers(a, 2, 6, 45);
        Assert.Equal(2, Send(a, ids, from), "sent");
        Run(a, 1.0);
        var u1 = a.Units.Get(ids[0]);
        Assert.True(u1.PortalTrip == from.Id && u1.Order == UnitOrder.Move && u1.Z > 20, $"on the way ({u1.X:0}, {u1.Z:0}) trip {u1.PortalTrip}");
        string dir = Program.NewTempFolder("portal38_save"), cap = Program.NewTempFolder("portal38_cap");
        a.Units.Save(dir);
        var captured = a.Units.CaptureSave(cap); // 0.20 async save: copies now, encoded and written later
        a.Changes.Now += 0.05;
        a.Tick(0.05); // the game goes on (they walk) before the writer runs
        captured.WriteNow();
        Assert.True(File.ReadAllBytes(Path.Combine(cap, UnitStore.FileName)).SequenceEqual(File.ReadAllBytes(Path.Combine(dir, UnitStore.FileName))), "sync save = capture");
        Assert.True(File.ReadAllText(Path.Combine(dir, UnitStore.FileName)).Contains("\"portalTrip\": " + from.Id), "trip in units.json");
        int stone0 = a.Village.Count(Team, "item.stone");

        // A fresh authority (the loaded world): same buildings and store, units from the file.
        var loaded = new UnitStore();
        loaded.Load(dir);
        Assert.Equal(from.Id, loaded.Get(ids[0])?.PortalTrip ?? 0, "trip loaded");
        var (b, s2) = Setup();
        b.Buildings = a.Buildings;
        b.Village = a.Village;
        b.Units = loaded;
        int restored = 0;
        b.PortalTripsRestored += n => restored += n;
        Run(b, 40, () => ids.All(id => loaded.Get(id).X > 290));
        Assert.Equal(2, restored, "two trips taken over from the save");
        Assert.True(ids.All(id => loaded.Get(id).X > 290 && loaded.Get(id).PortalTrip == 0), "both stepped through after loading: " + string.Join(", ", ids.Select(id => $"({loaded.Get(id).X:0}, {loaded.Get(id).Z:0})")));
        Assert.Equal(6, stone0 - b.Village.Count(Team, "item.stone"), "paid at the step-in, not before");
        Assert.Equal(2, s2.Events.OfType<PortalTravelEvent>().Count(e => e.UnitId != 0), "two unit trips");

        // A file without the field (0.37 and older) loads without a trip; an idle unit writes none.
        var old = new UnitStore();
        old.Add(new Unit { X = 1, Z = 2 });
        string od = Program.NewTempFolder("portal38_old");
        old.Save(od);
        Assert.False(File.ReadAllText(Path.Combine(od, UnitStore.FileName)).Contains("portalTrip"), "0 is not written");
        var back = new UnitStore();
        back.Load(od);
        Assert.Equal(0L, back.All.Single().PortalTrip, "old file: no trip");
        // A loaded trip whose portal is gone is dropped (the unit just walks on).
        var orphan = new UnitStore();
        orphan.Add(new Unit { X = 1, Z = 2, Order = UnitOrder.Move, GoalX = 5, GoalZ = 5, PortalTrip = 999 });
        var (c, _) = Setup();
        c.Units = orphan;
        Run(c, 0.3);
        Assert.Equal(0L, orphan.All.Single().PortalTrip, "trip to a missing portal cleared");
    }

    static void Broken()
    {
        var (a, s) = Setup();
        Stock(a, 40, 40, 100);
        var from = Portal(a, 10, 10);
        var home = Portal(a, 300, 10);
        a.Handle(Me, new PortalCommand("bind", from.Id, home.Id));
        var ids = Workers(a, 2, 6, 70);
        Send(a, ids, from);
        Run(a, 1.0);
        a.Handle(Me, new DebugDamageBuildingCommand(home.Id, 1e6f));
        Assert.True(a.Buildings.Get(home.Id) == null, "Heimportal destroyed");
        Run(a, 0.5);
        var us = ids.Select(a.Units.Get).ToList();
        Assert.Equal(0, a.PortalWalkers, "no walkers left");
        Assert.True(us.All(u => u.PortalTrip == 0 && u.Order != UnitOrder.Move && u.Z > 30), "stopped on the way: " + string.Join(", ", us.Select(u => $"{u.Order} ({u.X:0}, {u.Z:0})")));
        var gone = s.Notices.Where(n => n.StartsWith(PortalRules.TextHomeGone)).ToList();
        Assert.True(gone.Count == 1 && gone[0].Contains("(2 Einheiten)"), "one notice: " + string.Join(" | ", gone));
        // Bound again, but the store has no stone when they get there: they stop at the portal, one notice.
        var home2 = Portal(a, 300, 60);
        a.Handle(Me, new PortalCommand("bind", from.Id, home2.Id));
        a.Village.Take(Team, "item.stone", a.Village.Count(Team, "item.stone"));
        Send(a, ids, from);
        Run(a, 40, () => a.PortalWalkers == 0);
        us = ids.Select(a.Units.Get).ToList();
        Assert.True(us.All(u => u.PortalTrip == 0 && from.GetFootprint().DistanceTo(u.X, u.Z) < 5), "they stay at the portal: " + string.Join(", ", us.Select(u => $"({u.X:0}, {u.Z:0})")));
        var poor = s.Notices.Where(n => n.StartsWith("Dem Dorf fehlt für die Reise")).ToList();
        Assert.True(poor.Count == 1 && poor[0].Contains("(2 Einheiten)"), "one fee notice: " + string.Join(" | ", poor));
        Assert.False(s.Events.OfType<PortalTravelEvent>().Any(), "nobody travelled");
        // The client's window line names the reason.
        a.Handle(Me, new PortalCommand("bind", from.Id, home2.Id));
        home2.Construction = 0f;
        Assert.Equal(PortalRules.TextHomeNotReady, PortalRules.HomeProblem(from, a.Buildings.Get, t => true), "a site as Heimportal");
        a.Buildings.Remove(home2.Id);
        Assert.Equal(PortalRules.TextHomeGone, PortalRules.HomeProblem(from, a.Buildings.Get, t => true), "gone");
    }

    static void Orders()
    {
        var (a, s) = Setup();
        Stock(a, 400, 200, 600);
        var from = Portal(a, 10, 10);
        var home = Portal(a, 300, 10);
        a.Handle(Me, new PortalCommand("bind", from.Id, home.Id));
        var site = Portal(a, 10, 90);
        site.Construction = 0f;
        site.PortalHome = home.Id;
        var wrecked = Portal(a, 60, 90);
        wrecked.PortalHome = home.Id;
        wrecked.Damage = DefenseRules.MaxHealth(wrecked) * 0.9f;
        var foreign = Portal(a, 120, 90, team: 7);
        foreign.PortalHome = home.Id;
        var ids = Workers(a, 2, 40, 110);
        foreach (var p in new[] { site, wrecked, foreign })
        {
            int notices = s.Notices.Count();
            Send(a, ids, p);
            Assert.True(a.PortalWalkers == 0 && ids.All(id => a.Units.Get(id).PortalTrip == 0), $"#{p.Id}: no trip");
            Assert.False(s.Notices.Skip(notices).Contains(PortalRules.TextNotOwn) || s.Notices.Skip(notices).Contains(PortalRules.TextNotReady), $"#{p.Id}: no portal refusal");
        }

        // Far from the hero (coarse steps of ~1 s) and a group of 16: all step through.
        a.UpdatePosition(Me, -600, -600, false);
        var many = Workers(a, 16, 10, 40);
        Assert.Equal(16, Send(a, many, from), "16 sent");
        Run(a, 90, () => many.All(id => a.Units.Get(id).X > 250));
        var left = many.Select(a.Units.Get).Where(u => u.X < 250).ToList();
        Assert.True(left.Count == 0, $"all 16 through ({left.Count} left: {string.Join(", ", left.Select(u => $"{u.Order} trip {u.PortalTrip} ({u.X:0.0}, {u.Z:0.0})"))})");
    }

    static void Attackers()
    {
        // A raider of a hostile faction attacks; one of a neutral faction does not.
        var (a, s) = Setup();
        var portal = Portal(a, 60, 60);
        a.FactionStates.Upsert(new FactionState { Id = 3, Relations = new Dictionary<int, double> { [Team] = 0 } });
        a.UpdatePosition(Me, -200, -200, false);
        a.Handle(Me, new PortalCommand("debug-raider", portal.Id, 3));
        long raider = a.FactionRaiders.Select(u => u.Id).SingleOrDefault();
        Assert.True(raider != 0, "raider spawned");
        Run(a, 20);
        Assert.Equal(0f, portal.Damage, "neutral faction: no attack");
        a.FactionStates.Get(3).Relations[Team] = -80;
        Run(a, 60, () => portal.Damage > 0);
        Assert.True(portal.Damage > 0, "hostile faction: the raider attacks the portal");
        a.ClearRaiders();
        // A portal of another team (not at war with the faction) is left alone.
        var other = Portal(a, 200, 60, team: 7);
        a.FactionStates.Get(3).Relations[7] = 50;
        a.Handle(Me, new PortalCommand("debug-raider", other.Id, 3));
        Run(a, 20);
        Assert.Equal(0f, other.Damage, "a friendly team's portal: no attack");
        a.ClearRaiders();

        // A wolf near a portal attacks it (Normal); far away it stays at home (no magnet).
        var (w, _) = Setup();
        var wp = Portal(w, 60, 60);
        w.UpdatePosition(Me, -200, -200, false);
        long wolf = w.SpawnEnemy(CombatRules.Wolf, 70, 61, 70, 61);
        Assert.True(wolf != 0, "wolf");
        Run(w, 60, () => wp.Damage > 0);
        Assert.True(wp.Damage > 0, "the wolf attacks the portal");
        var farPortal = Portal(w, 160, 160);
        long farWolf = w.SpawnEnemy(CombatRules.Wolf, 160 + 1.5 + PortalRules.AnimalAttackRadius + 25, 161, 160 + 1.5 + PortalRules.AnimalAttackRadius + 25, 161);
        Run(w, 30);
        Assert.Equal(0f, farPortal.Damage, "a wolf beyond its radius ignores the portal");
        Assert.True(farWolf != 0, "far wolf");
        // Friedlich: wolves never attack.
        var (q, _) = Setup(EnemyMode.Peaceful);
        var qp = Portal(q, 60, 60);
        q.UpdatePosition(Me, -200, -200, false);
        q.SpawnEnemy(CombatRules.Wolf, 66, 61, 66, 61);
        Run(q, 30);
        Assert.Equal(0f, qp.Damage, "Friedlich wolves leave it alone");
    }
}
