using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.44 (agent G): game speed rules, paths ("Kiesweg") in the path search, the workers' Feierabend and the carrier fix
/// (FreeWorkerNear never takes a worker employed at the building itself).
/// </summary>
public static class Speed44Tests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("speed44: steps pause/1×/2×/3×, only alone (option on, own world, no guest), catch-up grows; world options default on", Rules);
        add("paths44: the path search prefers a path where it is quicker (workers and hero), keeps the straight line without one", Paths);
        add("night44: Feierabend – at night the miller sleeps in a house or where he stands, pauses inside; morning: work goes on", NightRest);
        add("night44: wells and towers work on, off = 0.43 behaviour, idle workers take no job at night, far workers rest too", NightRestExceptions);
        add("transport44: \"Träger schicken\" never takes the building's own worker", PorterNotOwnWorker);
    }

    // ---------------------------------------------------------------- rules

    static void Rules()
    {
        Assert.Equal("Pause", GameSpeedRules.Label(0), "label pause");
        Assert.Equal("3×", GameSpeedRules.Label(3), "label 3×");
        Assert.Equal(3, GameSpeedRules.Effective(3, true, true, 0), "alone: 3×");
        Assert.Equal(0, GameSpeedRules.Effective(0, true, true, 0), "alone: paused");
        Assert.Equal(1, GameSpeedRules.Effective(3, true, true, 1), "a guest: 1×");
        Assert.Equal(1, GameSpeedRules.Effective(0, true, true, 1), "a guest: no pause either");
        Assert.Equal(1, GameSpeedRules.Effective(2, false, true, 0), "option off: 1×");
        Assert.Equal(1, GameSpeedRules.Effective(2, true, false, 0), "a client: 1×");
        Assert.Equal(3, GameSpeedRules.Effective(7, true, true, 0), "clamped to 3×");
        Assert.Equal(1, GameSpeedRules.Next(0, 1), "pause → 1×");
        Assert.Equal(3, GameSpeedRules.Next(3, 1), "3× stays");
        Assert.Equal(0, GameSpeedRules.Next(1, -1), "1× → pause");
        Assert.Equal(24, GameSpeedRules.CatchUp(8, 3), "catch-up at 3×");
        Assert.Equal(8, GameSpeedRules.CatchUp(8, 0), "catch-up paused");
        Assert.False(NightRestRules.Applies(new Unit { Kind = MilitaryRules.Warrior, Order = UnitOrder.Idle }, null), "soldiers: guards");
        Assert.True(NightRestRules.Applies(new Unit { Kind = UnitRules.Worker, Order = UnitOrder.Work }, BuildingDatabase.Get(FoodRules.Mill) ?? new BuildingDef { Id = FoodRules.Mill }), "miller");
        Assert.False(NightRestRules.Applies(new Unit { Kind = UnitRules.Worker, Order = UnitOrder.Work }, new BuildingDef { Id = VillageRules.Well }), "well");
        Assert.False(NightRestRules.Applies(new Unit { Kind = UnitRules.Worker, Order = UnitOrder.Move }, null), "a walk the player ordered");
        Assert.False(NightRestRules.Applies(new Unit { Kind = UnitRules.Worker, Order = UnitOrder.Flee }, null), "fleeing");
    }

    // ---------------------------------------------------------------- paths

    static float Flat(double x, double z) => 2f;

    static BuildingStore PathLine(int z, int x0, int x1)
    {
        var store = new BuildingStore();
        for (int x = x0; x <= x1; x++) store.Add(new Building { Def = WayRules.Path, X = x, Z = z, Team = Team });
        return store;
    }

    static double OnPathShare(IReadOnlyList<NavPoint> path, double sx, double sz, int pz)
    {
        double on = 0, all = 0, px = sx, pzz = sz;
        foreach (var p in path)
        {
            int n = Math.Max(1, (int)Math.Ceiling(Math.Sqrt((p.X - px) * (p.X - px) + (p.Z - pzz) * (p.Z - pzz)) / 0.25));
            for (int i = 0; i < n; i++)
            {
                double t = (i + 0.5) / n, z = pzz + (p.Z - pzz) * t;
                all++;
                if (Math.Floor(z) == pz) on++;
            }
            (px, pzz) = (p.X, p.Z);
        }
        return all == 0 ? 0 : on / all;
    }

    static void Paths()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        // Without a path: the straight line (one point).
        var bare = NavSearch.Run(new NavWorld { Ground = Flat, Buildings = new BuildingStore() }, 0.5, 0.5, 2f, 0, false, 60.5, 0.5);
        Assert.True(bare.Status == NavStatus.Found && bare.Path.Count == 1, $"no path: straight ({bare.Status}, {bare.Path.Count} points)");
        // A path 3 m beside the straight line, 70 m long: over it the walk is quicker (3 + 60 / 1.25 + 3 < 60).
        var store = PathLine(3, 0, 62);
        var nav = new NavWorld { Ground = Flat, Buildings = store, Radius = UnitRules.Radius };
        var unit = new NavSearch(nav, 0.5, 0.5, 2f, 0, false, 60.5, 0.5) { HeuristicWeight = 1.3f };
        while (!unit.Step(4096)) { }
        double share = OnPathShare(unit.Path, 0.5, 0.5, 3);
        Assert.True(unit.Status == NavStatus.Found && share > 0.6, $"worker: walks on the path ({unit.Status}, {share:P0} on it, {unit.Path.Count} points)");
        var hero = NavSearch.RunHero(new NavWorld { Ground = Flat, Buildings = store, Radius = 0.3f }, 0.5, 0.5, 2f, 0, false, 60.5, 0.5);
        double hs = OnPathShare(hero.Path, 0.5, 0.5, 3);
        Assert.True(hero.Status == NavStatus.Found && hs > 0.6, $"hero: walks on the path ({hero.Status}, {hs:P0} on it)");
        // A short way beside a far path: still straight (a detour would take longer).
        var shortWay = NavSearch.Run(nav, 0.5, 0.5, 2f, 0, false, 8.5, 0.5);
        Assert.True(shortWay.Status == NavStatus.Found && OnPathShare(shortWay.Path, 0.5, 0.5, 3) < 0.05, $"short way: no detour ({shortWay.Path.Count} points)");
        // A path site (not built yet) does not count.
        var site = PathLine(3, 0, 62);
        foreach (var b in site.All) b.Construction = 0f;
        var s2 = NavSearch.Run(new NavWorld { Ground = Flat, Buildings = site }, 0.5, 0.5, 2f, 0, false, 60.5, 0.5);
        Assert.True(s2.Path.Count == 1, $"a path site does not count ({s2.Path.Count} points)");
        // Straight for CanWalkStraight even beside a path.
        Assert.True(NavSearch.CanWalkStraight(nav, 0.5, 0.5, 2f, 0, false, new NavPoint(60.5, 0.5, 0, 2f, false)), "CanWalkStraight unchanged");
    }

    // ---------------------------------------------------------------- Feierabend

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) => Array.Empty<(ResourceId, NodeFacts)>();
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    internal static (GameAuthority A, WorldChanges C) Setup(double hour, bool night = true, bool far = false)
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        var changes = new WorldChanges(9) { Now = 100 };
        var a = new GameAuthority(changes, new PileStore(), new NoNodes()) { Sink = new Sink(), GroundAt = (x, z) => 2f, Events = new EventBus() };
        a.ConstructionSites = null;
        a.Clock = new WorldClock(1, 24 + hour, 24) { WeatherOverride = WeatherKind.Clear }; // 1 game hour = 60 s
        a.NightRestEnabled = night;
        a.AddPlayer(Me, new Inventory(24), far ? 3000 : 0, far ? 3000 : 0);
        a.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = 0 });
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -20, Z = 0, Team = Team });
        return (a, changes);
    }

    internal static bool Run(GameAuthority a, WorldChanges c, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            c.Now += 0.05;
            a.Tick(0.05);
            if (until != null && until()) return true;
        }
        return until == null;
    }

    /// <summary>A worker at the building; 0.49: employed by the village (whom the player placed himself works at night too).</summary>
    internal static Unit Employ(GameAuthority a, Building b, double dx = 3, double dz = -3, bool auto = true)
    {
        var f = b.GetFootprint();
        long id = a.SpawnWorker(Team, f.CenterX + dx, f.Z0 + dz);
        a.Handle(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Build, f.CenterX, f.CenterZ, null, b.Id));
        a.Units.Get(id).Auto = auto;
        return a.Units.Get(id);
    }

    internal static Building Mill(GameAuthority a, int grain = 60)
    {
        var mill = a.Buildings.Add(new Building { Def = FoodRules.Mill, X = 4, Z = 4, Team = Team });
        a.InsertInto(mill, FoodRules.Grain, grain);
        return mill;
    }

    internal static int Bread(Building mill) => GameAuthority.StoredCount(mill, FoodRules.Bread);

    static void NightRest()
    {
        // 1. A house with room: the miller goes home at night although there is grain; no bread all night.
        var (a, c) = Setup(22);
        var house = a.Buildings.Add(new Building { Def = VillageRules.House, X = 14, Z = 4, Team = Team });
        var mill = Mill(a);
        var u = Employ(a, mill);
        Assert.True(a.NightRestNow, "22:00: Feierabend");
        bool asleep = Run(a, c, 20, () => u.Home == house.Id && u.Activity == UnitActivity.Inside);
        Assert.True(asleep, $"the miller sleeps in the house (home {u.Home}, activity {u.Activity}, order {u.Order})");
        Assert.True(a.NightRestsHome >= 1, "counted as home");
        Run(a, c, 12);
        Assert.Equal(0, Bread(mill), "no bread at night");
        Assert.True(u.Order == UnitOrder.Work && u.Target == mill.Id, "still employed");
        a.Clock.TotalHours += 10; // about 08:00
        Assert.False(a.NightRestNow, "morning");
        Assert.True(Run(a, c, 90, () => Bread(mill) > 0), $"morning: he grinds again (home {u.Home}, activity {u.Activity})");

        // 2. No house: he sleeps where he stands, with the reason; morning: back to work.
        var (b, cb) = Setup(22);
        var m2 = Mill(b);
        var w = Employ(b, m2);
        Assert.True(Run(b, cb, 5, () => b.NightResting(w.Id)), "no house: rests where he is");
        double x0 = w.X, z0 = w.Z;
        Run(b, cb, 10);
        Assert.True(b.NightResting(w.Id) && w.Activity == UnitActivity.Rest && w.WaitReason == NightRestRules.TextResting, $"sleeps there ({w.Activity}, '{w.WaitReason}')");
        Assert.True(Math.Abs(w.X - x0) + Math.Abs(w.Z - z0) < 0.01, "does not move");
        Assert.Equal(0, Bread(m2), "no bread");
        b.Clock.TotalHours += 10;
        Assert.True(Run(b, cb, 90, () => Bread(m2) > 0), $"morning: he grinds again ({w.Activity}, '{w.WaitReason}')");
        Assert.False(b.NightResting(w.Id), "rest over");

        // 3. Inside at dusk: he stays inside and pauses until the morning.
        var (d, cd) = Setup(12);
        var m3 = Mill(d);
        var x = Employ(d, m3);
        Assert.True(Run(d, cd, 60, () => x.Activity == UnitActivity.Inside), "by day he grinds inside");
        d.Clock.TotalHours += 10; // 22:00
        Run(d, cd, 2);
        int bread = Bread(m3);
        Run(d, cd, 40);
        Assert.True(d.NightResting(x.Id) && x.Activity == UnitActivity.Inside, $"at night he pauses inside ({x.Activity})");
        Assert.Equal(bread, Bread(m3), "no bread at night");
        d.Clock.TotalHours += 10;
        Assert.True(Run(d, cd, 60, () => Bread(m3) > bread), $"morning: grinding goes on ({x.Activity}, {x.Order}, home {x.Home}, rest {d.NightResting(x.Id)}, '{x.WaitReason}', grain {GameAuthority.StoredCount(m3, FoodRules.Grain)}, bread {Bread(m3)}/{bread}, {d.Clock.TotalHours % 24:0.0} h)");
    }

    static void NightRestExceptions()
    {
        // A well worker and a tower guard work on.
        var (a, c) = Setup(22);
        var well = a.Buildings.Add(new Building { Def = VillageRules.Well, X = 4, Z = 4, Team = Team });
        var u = Employ(a, well);
        Run(a, c, 15);
        Assert.True(!a.NightResting(u.Id) && u.Home == 0, $"the well worker works on ({u.Order}, {u.Activity}, '{u.WaitReason}')");
        Assert.True(NightRestRules.WorksAtNight(BuildingDatabase.Get(DefenseRules.Watchtower)) || BuildingDatabase.Get(DefenseRules.Watchtower) == null, "towers work at night");

        // Option off: the miller grinds all night (as in 0.43).
        var (b, cb) = Setup(22, night: false);
        var m = Mill(b);
        Employ(b, m);
        Assert.True(Run(b, cb, 90, () => Bread(m) > 0), "Feierabend off: bread at night");

        // 0.49: whom the player placed there grinds all night too.
        var (e, ce) = Setup(22);
        var m4 = Mill(e);
        var placed = Employ(e, m4, auto: false);
        Assert.True(Run(e, ce, 90, () => Bread(m4) > 0) && !e.NightResting(placed.Id), "placed by the player: bread at night");

        // Idle workers take no workplace from the board at night, but a building site (0.49) – and rest again when it stands.
        var (d, cd) = Setup(22);
        d.SetJobPriorities(Team, new Dictionary<string, int>(JobRules.DefaultPriorities));
        Mill(d);
        var idle = d.Units.Get(d.SpawnWorker(Team, 5, -5));
        Run(d, cd, 15);
        Assert.True(idle.Order == UnitOrder.Idle && d.NightResting(idle.Id), $"idle at night: no job, rests ({idle.Order}, {idle.Activity})");
        var site = d.Buildings.Add(new Building { Def = VillageRules.House, X = 10, Z = -14, Team = Team, Construction = 0f });
        Assert.True(Run(d, cd, 30, () => idle.Order == UnitOrder.Build && idle.Activity == UnitActivity.Work), $"at night he builds ({idle.Order}, {idle.Activity}, '{idle.WaitReason}')");
        d.AddBuildWork(site.Id, 10000);
        Assert.True(Run(d, cd, 20, () => idle.Order == UnitOrder.Idle && (d.NightResting(idle.Id) || idle.Home != 0)), $"then he rests again ({idle.Order}, {idle.Activity})");
        Assert.False(SleepRules.IsRestHour(5.0) || SleepRules.IsRestHour(21.9), "5 o'clock and the evening are working hours");
        Assert.True(SleepRules.IsRestHour(22.0) && SleepRules.IsRestHour(4.9), "22 to 5");
        d.Clock.TotalHours += 10;
        Assert.True(Run(d, cd, 30, () => idle.Order != UnitOrder.Idle), $"morning: he takes a job ({idle.Order}, site {site.Id})");

        // Far (coarse) simulation: the far miller rests too.
        var (f, cf) = Setup(22, far: true);
        var fm = Mill(f);
        var fw = Employ(f, fm);
        Assert.True(Run(f, cf, 20, () => f.NightResting(fw.Id)), "far: rests at night");
        Run(f, cf, 20);
        Assert.Equal(0, Bread(fm), "far: no bread at night");
    }

    // ---------------------------------------------------------------- carriers

    static void PorterNotOwnWorker()
    {
        var (a, c) = Setup(10, night: false);
        var mill = a.Buildings.Add(new Building { Def = SawmillRules.Sawmill, X = 4, Z = 4, Team = Team });
        var u = Employ(a, mill);
        Run(a, c, 4);
        u.Auto = true; // as if the board had given him the job
        a.InsertInto(mill, SawmillRules.Planks, 8);
        Assert.True(GameAuthority.StoredCount(mill, SawmillRules.Planks) > 0, "planks in the sawmill");
        Assert.True(u.Order == UnitOrder.Work && u.Target == mill.Id && u.Activity != UnitActivity.Inside, $"its sawyer waits outside ({u.Order}, {u.Activity})");
        int sent = a.SendPorter(Me, mill.Id, null);
        Assert.Equal(0, sent, "its own sawyer is not sent");
        Assert.True(u.Order == UnitOrder.Work && u.Target == mill.Id, "still the sawyer");
        var other = a.Units.Get(a.SpawnWorker(Team, -5, -5));
        Assert.Equal(1, a.SendPorter(Me, mill.Id, null), "another worker goes");
        Assert.Equal(UnitOrder.Carry, other.Order, "the other one carries");
    }
}
