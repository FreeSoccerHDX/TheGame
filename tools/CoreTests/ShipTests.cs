using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.40 piers, harbour and ships: building from the shore outward, orders and repairs, boarding, landing, heroes aboard, sinking, rejoin, save.</summary>
public static class ShipTests
{
    const int P1 = NetConst.HostNetId, P2 = 2;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("piers: data, lines grow from the shore only, the deck is ground, boats see an obstacle", Piers);
        add("piers: workers build from the shore outward and walk over the finished pier", PierWork);
        add("harbour: shore rule when placing, orders are paid and refunded, rights, queue limit", HarbourOrders);
        add("harbour: workers build and launch the ship, nobody waits without orders, damaged ships are repaired", HarbourWorks);
        add("ships: units board on a walk, count as population, land dry at home and abroad", Boarding);
        add("ships: no way on foot – the ship fetches them; a full ship and a pier as landing place", Fetching);
        add("ships: hero aboard – moved by the ship, protected, not hungry, no land actions, helm, gets off at the shore only", HeroAboard);
        add("ships: sinking puts everybody on the nearest shore, also a player who is away", Sinking);
        add("ships: a seat survives disconnect and rejoin, allies ride along, strangers do not", Seats);
        add("ships: passengers, queue and boarding orders survive saving; capture = sync bytes", SaveLoad);
        add("ships: a taken-over clan hands over ships and crews", Merge);
    }

    /// <summary>Land for x &lt; 0 (3 m at -29), sea deepening by 0.2 m per metre to 8 m; an island of 40 m radius at (600, 0).</summary>
    static float Ground(double x, double z)
    {
        double h = x < 0 ? Math.Min(3, 0.1 - x * 0.1) : Math.Max(-8, -x * 0.2);
        double d = Math.Sqrt((x - 600) * (x - 600) + z * z);
        return (float)Math.Max(h, Math.Min(3, (40 - d) * 0.2));
    }

    static (GameAuthority A, WaterTests.Sink S) Open(double px = -8, double pz = 0)
    {
        Program.LoadRealData();
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
        var (a, s) = WaterTests.Open(Ground, px, pz);
        a.EnemySpawning = false;
        a.ConstructionSites = _ => true;
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -44, Z = -4, Team = Team });
        a.Village = new VillageStore();
        foreach (string item in new[] { "item.wood", "item.planks", "item.stone", "item.wool" }) a.Village.Add(Team, item, 190);
        return (a, s);
    }

    static void Jobs(GameAuthority a, int build) => a.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = build, ["transport"] = 0, ["craft"] = build });

    static Unit Man(GameAuthority a, double x, double z) => a.Units.Get(a.SpawnWorker(Team, x, z));

    static int People(GameAuthority a) => (int)typeof(GameAuthority).GetMethod("CountWorkers", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(a, new object[] { Team });

    static int East => Enumerable.Range(0, 4).First(r => LevelRules.Front(r) == (1, 0));

    static Building AddHarbour(GameAuthority a) => a.Buildings.Add(new Building { Def = HarbourRules.Harbour, X = -7, Z = 10, Rotation = East, Team = Team });

    static Building AddPier(GameAuthority a, int x, int z) => a.Buildings.Add(new Building { Def = PierRules.Pier, X = x, Z = z, Team = Team });

    static void Piers()
    {
        var (a, s) = Open(-2, 0);
        var def = BuildingDatabase.Get(PierRules.Pier);
        Assert.True(PierRules.IsPier(def) && def.Category == "Wasser" && def.Age == "age.village" && WayRules.IsLine(def) && WayRules.IsStrip(def), "data");
        a.Handle(P1, new PlaceWallCommand(PierRules.Pier, 12, 0, 18, 0, 2)); // out at sea
        Assert.True(a.Buildings.All.Count() == 1, "not connected to the shore");
        a.Handle(P1, new PlaceWallCommand(PierRules.Pier, 14, 0, -4, 0, 2)); // drawn from the sea towards the land
        var sites = a.Buildings.All.Where(b => PierRules.IsPier(b.Def)).ToList();
        Assert.True(sites.Count is >= 30 and <= 36 && sites.All(b => b.X >= -3 && b.X <= 14), $"cells over the water only: {sites.Count}");
        Assert.True(sites[0].X < sites[^1].X && sites.All(b => b.Construction != null), "from the shore outward");
        Assert.Equal(-2f, a.GroundAt(10, 0.5), "a site is no ground yet");
        foreach (var b in sites)
        {
            b.Construction = null;
            a.Buildings.Upsert(b);
        }
        Assert.Equal(PierRules.Deck, a.GroundAt(10, 0.5), "a finished pier is");
        Assert.Equal(-2f, a.BottomAt(10, 0.5), "the sea floor below stays");
        Assert.False(a.Water.OpenAt(10, 1, 0.4f), "boats cannot pass it");
        a.Buildings.Remove(sites[^1].Id);
        var f = sites[^1].GetFootprint();
        Assert.True(a.GroundAt(f.CenterX, f.CenterZ) < -1, "torn down: water again");
    }

    static void PierWork()
    {
        foreach (int width in new[] { 1, 2 })
        {
            var (a, _) = Open(-4, 0);
            Jobs(a, 3);
            var men = new[] { Man(a, -6, 2), Man(a, -6, -2) };
            a.Handle(P1, new PlaceWallCommand(PierRules.Pier, 0, 0, 14, 0, width));
            var sites = a.Buildings.All.Where(b => PierRules.IsPier(b.Def)).ToList();
            Assert.True(sites.Count >= 14 * width, $"width {width}: {sites.Count} sites");
            WaterTests.Run(a, 400, () =>
            {
                foreach (var m in men) Assert.True(a.GroundAt(m.X, m.Z) > -1.4f, $"nobody swims ({m.X:0.0},{m.Z:0.0})");
                return sites.All(b => a.Buildings.Get(b.Id).Construction == null);
            });
            Assert.True(sites.All(b => a.Buildings.Get(b.Id).Construction == null), $"width {width}: finished ({sites.Count(b => a.Buildings.Get(b.Id).Construction != null)} left)");
            Jobs(a, 0);
            a.Handle(P1, new UnitOrderCommand(new List<long> { men[0].Id }, UnitOrder.Move, 13.5, 0.5));
            WaterTests.Run(a, 60, () => Math.Abs(men[0].X - 13.5) < 1);
            Assert.True(Math.Abs(men[0].X - 13.5) < 1.2 && a.GroundAt(men[0].X, men[0].Z) == PierRules.Deck, $"width {width}: walks to the end ({men[0].X:0.0},{men[0].Z:0.0})");
        }
    }

    static void HarbourOrders()
    {
        var (a, s) = Open(-8, 12);
        var f = new Footprint(-7, 10, 5, 6);
        a.Handle(P1, new PlaceBuildingCommand(HarbourRules.Harbour, -7, 18, (East + 2) % 4));
        Assert.True(!a.Buildings.All.Any(b => b.Def == HarbourRules.Harbour), "the front must look at the water");
        a.UpdatePosition(P1, -9, 12, false);
        a.Handle(P1, new PlaceBuildingCommand(HarbourRules.Harbour, -7, 10, East));
        var h = a.Buildings.All.FirstOrDefault(b => b.Def == HarbourRules.Harbour);
        Assert.True(h != null && h.Construction != null, "placed at the shore: " + string.Join(" | ", s.Events.TakeLast(3).Select(e => e.Event.ToString())));
        h.Construction = null;
        var small = BoatRules.Get(BoatRules.Small);
        int planks = a.Village.Count(Team, "item.planks"), wood = a.Village.Count(Team, "item.wood");
        a.Handle(P1, new BoatCommand("build", Building: h.Id, Kind: BoatRules.Small));
        a.Handle(P1, new BoatCommand("build", Building: h.Id, Kind: BoatRules.Fishing));
        Assert.True(h.Ships.Queue.SequenceEqual(new[] { BoatRules.Small }), "one order; fishing boats are not for sale");
        Assert.Equal(planks - small.Cost[0].Amount, a.Village.Count(Team, "item.planks"), "paid when ordered");
        a.Handle(P1, new BoatCommand("cancel", Building: h.Id, Kind: BoatRules.Small, Index: 0));
        Assert.True(h.Ships.Queue.Count == 0 && a.Village.Count(Team, "item.planks") == planks && a.Village.Count(Team, "item.wood") == wood, $"refunded: {h.Ships.Queue.Count} left, planks {planks} -> {a.Village.Count(Team, "item.planks")}, wood {wood} -> {a.Village.Count(Team, "item.wood")}");
        for (int i = 0; i < 7; i++) a.Handle(P1, new BoatCommand("build", Building: h.Id, Kind: BoatRules.Small));
        Assert.True(h.Ships.Queue.Count == HarbourRules.MaxQueue && s.Notice(P1) == HarbourRules.TextQueueFull, "limit");
        a.AddPlayer(P2, new Inventory(24), -8, 12);
        a.SetPlayerId(P2, "p2");
        if (a.TeamOf(P2) != Team)
        {
            a.Handle(P2, new BoatCommand("cancel", Building: h.Id, Index: 0));
            Assert.Equal(HarbourRules.MaxQueue, h.Ships.Queue.Count, "another clan cannot cancel");
        }
        _ = a.Water;
        a.Buildings.Remove(h.Id);
        Assert.Equal(planks, a.Village.Count(Team, "item.planks"), "torn down: orders refunded");
    }

    static void HarbourWorks()
    {
        var (a, s) = Open(-8, 12);
        Jobs(a, 3);
        var h = AddHarbour(a);
        var m = Man(a, -12, 12);
        WaterTests.Run(a, 8);
        Assert.True(m.Target != h.Id, "no orders: nobody is hired");
        a.Handle(P1, new BoatCommand("build", Building: h.Id, Kind: BoatRules.Small));
        Boat ship = null;
        a.ShipLaunched += (_, b) => ship = b;
        bool inside = false;
        WaterTests.Run(a, 150, () => { inside |= OccupantRules.IsInside(m, h.Id); return ship != null; });
        Assert.True(ship != null && inside, $"built (work {h.Ships.Work:0}, inside {inside}, order {m.Order})");
        Assert.True(ship.Team == Team && a.Water.OpenAt(ship.X, ship.Z, ship.Spec.MinDepth) && ship.X < 30 && h.Ships.Built == 1, $"launched in front ({ship.X:0},{ship.Z:0})");
        WaterTests.Run(a, 10);
        Assert.True(m.Target != h.Id, "done: he is free again");
        a.HurtBoat(ship.Id, 60);
        int planks = a.Village.Count(Team, "item.planks");
        WaterTests.Run(a, 60, () => ship.Damage == 0);
        Assert.True(ship.Damage == 0 && planks - a.Village.Count(Team, "item.planks") == 6, $"repaired with planks ({ship.Damage:0} left, {planks - a.Village.Count(Team, "item.planks")} planks)");
        // The same far away from every player, in steps of a second.
        a.UpdatePosition(P1, -3000, 0, false);
        h.Ships.Queue.Add(BoatRules.Large);
        ship = null;
        WaterTests.Run(a, 400, () => ship != null, 1.0);
        Assert.True(ship?.Kind == BoatRules.Large, "also built while nobody looks");
    }

    static void Boarding()
    {
        var (a, _) = Open(-8, 0);
        Jobs(a, 0);
        var ship = a.SpawnBoat(BoatRules.Small, Team, 8, 0);
        var men = Enumerable.Range(0, 3).Select(i => Man(a, -20, i * 2)).ToList();
        var ids = men.Select(m => m.Id).ToList();
        int people = People(a);
        a.Handle(P1, new BoatCommand("board", ship.Id, Units: ids));
        Assert.True(men.All(m => m.BoatTrip == ship.Id && m.Order == UnitOrder.Move), "on their way");
        WaterTests.Run(a, 60, () => ship.Aboard == 3);
        Assert.True(ship.Aboard == 3 && ids.All(i => a.Units.Get(i) == null) && ship.X < 12, "aboard, gone from the world, the ship waited");
        Assert.Equal(people, People(a), "still part of the village");
        // Deep water: nobody gets off.
        a.SailTo(ship.Id, 300, 0);
        WaterTests.Run(a, 90, () => ship.Order == BoatOrder.Idle);
        string why = null;
        a.ShipRefused += (_, t) => why = t;
        a.Handle(P1, new BoatCommand("off", ship.Id));
        Assert.True(ship.Aboard == 3 && why == ShipTexts.FarShore, "not in the open sea");
        a.SailTo(ship.Id, 590, 0);
        WaterTests.Run(a, 90, () => ship.Order == BoatOrder.Idle);
        a.Handle(P1, new BoatCommand("off", ship.Id, Units: new List<long> { ids[0] }));
        var first = a.Units.Get(ids[0]);
        Assert.True(ship.Aboard == 2 && first != null && Ground(first.X, first.Z) > 0, "one gets off on dry land");
        a.Handle(P1, new BoatCommand("off", ship.Id));
        Jobs(a, 3);
        WaterTests.Run(a, 20);
        var back = ids.Select(a.Units.Get).ToList();
        Assert.True(ship.Aboard == 0 && back.All(u => u != null && Math.Abs(u.X - 600) < 45 && Ground(u.X, u.Z) > 0), "all ashore, they stay on the island");
        Assert.True(back.All(u => u.BoatTrip == GameAuthority.Ashore && UnitRules.StatusText(u) == ShipTexts.Ashore), "they wait for orders: " + string.Join(" | ", back.Select(u => $"{u.BoatTrip} {u.Order} {UnitRules.StatusText(u)}")));
        Assert.True(back.Select(u => (Math.Round(u.X, 1), Math.Round(u.Z, 1))).Distinct().Count() == 3, "each on his own place");
        a.Handle(P1, new UnitOrderCommand(ids, UnitOrder.Move, 600, 0));
        Assert.True(a.Units.Get(ids[0]).BoatTrip == 0, "an order ends it");
    }

    static void Fetching()
    {
        var (a, s) = Open(-8, 0);
        Jobs(a, 0);
        var ship = a.SpawnBoat(BoatRules.Small, Team, 300, 60);
        var men = Enumerable.Range(0, 5).Select(i => Man(a, -4, i * 2)).ToList();
        a.Handle(P1, new BoatCommand("board", ship.Id, Units: men.Select(m => m.Id).ToList()));
        Assert.True(men.Count(m => m.BoatTrip == ship.Id) == 4, "four seats");
        WaterTests.Run(a, 200, () => ship.Aboard == 4);
        Assert.True(ship.Aboard == 4 && ship.X < 25, $"the ship came for them ({ship.X:0},{ship.Z:0}; {ship.Aboard} aboard)");
        // A pier on a flat coast is a landing place.
        var (b, _) = Open(-8, 0);
        Jobs(b, 0);
        for (int x = -1; x < 22; x++) AddPier(b, x, 0);
        var big = b.SpawnBoat(BoatRules.Large, Team, 30, 4);
        Assert.True(b.LandingOf(big) is { Wading: false } l && l.X > 10 && l.Z is > 0 and < 1, "the pier is the landing place");
        var m1 = Man(b, -6, 0);
        b.Handle(P1, new BoatCommand("board", big.Id, Units: new List<long> { m1.Id }));
        WaterTests.Run(b, 60, () => big.Aboard == 1);
        Assert.True(big.Aboard == 1 && big.X > 25, "boarded over the pier");
        b.Handle(P1, new BoatCommand("off", big.Id));
        var u = b.Units.Get(m1.Id);
        Assert.True(u != null && b.GroundAt(u.X, u.Z) == PierRules.Deck, "and back onto it");
        // The ship is gone while they walk.
        b.Handle(P1, new BoatCommand("board", big.Id, Units: new List<long> { m1.Id }));
        b.RemoveBoat(big.Id);
        WaterTests.Run(b, 2);
        Assert.True(b.Units.Get(m1.Id).BoatTrip <= 0 && b.Units.Get(m1.Id).Order == UnitOrder.Idle, "no ship: he stops");
    }

    static void HeroAboard()
    {
        var (a, s) = Open(-60, 0);
        string why = null;
        a.ShipRefused += (_, t) => why = t;
        var ship = a.SpawnBoat(BoatRules.Small, Team, 8, 0);
        a.Handle(P1, new BoatCommand("board", ship.Id, Hero: true));
        Assert.True(ship.Aboard == 0 && why == ShipTexts.TooFar, "too far away");
        a.UpdatePosition(P1, -2, 0, false);
        a.Handle(P1, new BoatCommand("board", ship.Id, Hero: true));
        Assert.True(a.HeroAboard(P1) && s.Events.Any(e => e.Event is BoatHeroEvent { Boat: > 0 }), "aboard");
        a.UpdatePosition(P1, -50, 0, false);
        a.TryGetPosition(P1, out double x, out double z);
        Assert.True(Math.Abs(x - 8) < 0.1, "his own moves do not count");
        why = null;
        a.Handle(P1, new PlaceBuildingCommand(VillageRules.Storehouse, -6, 0, 0));
        Assert.True(why == ShipTexts.Aboard && a.Buildings.All.Count() == 1, $"no building from aboard: {why}, {string.Join(",", a.Buildings.All.Select(b => b.Def))}, aboard {a.HeroAboard(P1)}, noreach {a.NoReachLimit(Team)}, {string.Join("/", s.Events.Select(e => e.Event).OfType<NoticeEvent>().Select(n => n.Text))}");
        // The helm: held, then released.
        for (int i = 0; i < 20; i++)
        {
            a.Handle(P1, new BoatCommand("steer", X: 1));
            WaterTests.Run(a, 0.5);
        }
        a.TryGetPosition(P1, out x, out z);
        Assert.True(ship.X > 45 && Math.Abs(x - ship.X) < 0.5 && ship.Order == BoatOrder.Steer, $"steered to {ship.X:0}, the hero with it");
        WaterTests.Run(a, 12);
        Assert.True(ship.Order == BoatOrder.Idle && ship.Speed == 0, "released: it stops");
        a.Handle(P1, new BoatCommand("off", ship.Id, Hero: true));
        Assert.True(a.HeroAboard(P1) && why == ShipTexts.FarShore, "no swimming");
        a.Handle(P1, new BoatCommand("sail", ship.Id, 600, 0));
        WaterTests.Run(a, 150, () => ship.Order == BoatOrder.Idle);
        a.Handle(P1, new BoatCommand("off", ship.Id, Hero: true));
        a.TryGetPosition(P1, out x, out z);
        Assert.True(!a.HeroAboard(P1) && Ground(x, z) > 0 && Math.Abs(x - 600) < 45, $"on the island ({x:0},{z:0})");
        a.UpdatePosition(P1, 600, 0, false);
        a.TryGetPosition(P1, out x, out _);
        Assert.Equal(600.0, x, "walks by himself again");
    }

    static void Sinking()
    {
        var (a, s) = Open(0, 0);
        Jobs(a, 0);
        var ship = a.SpawnBoat(BoatRules.Large, Team, 300, 0);
        ship.Crew = new List<Unit> { new() { Id = 900, Team = Team }, new() { Id = 901, Team = Team, Damage = 5 } };
        ship.Heroes = new List<BoatHero> { new() { Player = "p1", Net = P1 }, new() { Player = "p7", Name = "Weg" } };
        WaterTests.Run(a, 0.2);
        Assert.False(a.HurtBoat(ship.Id, 100), "damaged");
        Assert.Equal(300f, ship.HealthLeft, "health");
        Assert.True(a.HurtBoat(ship.Id, 400), "sunk");
        Assert.True(a.Boats.Count == 0 && new[] { 900L, 901 }.All(i => a.Units.Get(i) is { } u && Ground(u.X, u.Z) > 0), "units on land");
        Assert.Equal(5f, a.Units.Get(901).Damage, "nobody is hurt");
        a.TryGetPosition(P1, out double x, out double z);
        Assert.True(Ground(x, z) > 0 && !a.HeroAboard(P1), "the hero too");
        a.AddPlayer(P2, new Inventory(24), 300, 0);
        a.SetPlayerId(P2, "p7");
        a.SeatReturning(P2);
        a.TryGetPosition(P2, out x, out z);
        Assert.True(Ground(x, z) > 0, "a player who was away wakes up on the shore");
        a.SpawnWorker(Team, -5, 0);
        Assert.True(a.Units.All.Select(u => u.Id).Distinct().Count() == a.Units.Count, "unit ids stay unique");
    }

    static void Seats()
    {
        var (a, s) = Open(-2, 0);
        a.AddPlayer(P2, new Inventory(24), -2, 2);
        a.SetPlayerId(P2, "p2");
        string why = null;
        a.ShipRefused += (_, t) => why = t;
        var ship = a.SpawnBoat(BoatRules.Small, a.TeamOf(P2), 8, 0);
        a.Handle(P2, new BoatCommand("board", ship.Id, Hero: true));
        Assert.True(a.ShipOf(P2) == ship, "aboard");
        bool same = a.TeamOf(P1) == a.TeamOf(P2);
        a.Handle(P1, new BoatCommand("board", ship.Id, Hero: true));
        Assert.True(same == a.HeroAboard(P1), same ? "the clan mate too" : "a stranger may not");
        a.RemovePlayer(P2);
        Assert.True(ship.Heroes.First(h => h.Player == "p2").Net == 0, "the seat stays");
        a.SailTo(ship.Id, 200, 0);
        WaterTests.Run(a, 60, () => ship.Order == BoatOrder.Idle);
        a.AddPlayer(5, new Inventory(24), -2, 2);
        a.SetPlayerId(5, "p2");
        a.SeatReturning(5);
        a.TryGetPosition(5, out double x, out _);
        Assert.True(a.ShipOf(5) == ship && Math.Abs(x - ship.X) < 0.1, "back in the seat, out at sea");
        a.SpawnBoat(BoatRules.Small, 66, 8, 30);
        var other = a.Boats.All.Last();
        why = null;
        a.UpdatePosition(P1, -2, 30, false);
        if (a.ShipOf(P1) == null) a.Handle(P1, new BoatCommand("board", other.Id, Hero: true));
        a.Handle(P1, new BoatCommand("sail", other.Id, 300, 0));
        Assert.True(other.Order == BoatOrder.Idle && why == ShipTexts.NotYours, "another clan's ship obeys nobody else");
    }

    static void SaveLoad()
    {
        string dir = Path.Combine(Program.TempRoot, "ships_" + Guid.NewGuid().ToString("N")[..6]);
        var (a, _) = Open(-8, 0);
        Jobs(a, 0);
        var h = AddHarbour(a);
        h.Ships = new ShipyardState { Queue = { BoatRules.Small, BoatRules.Large }, Work = 12.5, Built = 2, Status = "x" };
        string json = JsonSerializer.Serialize(h);
        var hb = JsonSerializer.Deserialize<Building>(json);
        Assert.True(hb.Ships.Queue.SequenceEqual(h.Ships.Queue) && hb.Ships.Work == 12.5 && hb.Ships.Built == 2, "harbour queue");
        Assert.False(JsonSerializer.Serialize(new Building { Def = "building.house" }).Contains("Ships"), "nothing for other buildings");
        var c = h.Clone();
        c.Ships.Queue.Clear();
        Assert.Equal(2, h.Ships.Queue.Count, "copies have their own queue");
        Assert.False(JsonSerializer.Serialize(new Unit()).Contains("BoatTrip"), "nothing for other units");

        var ship = a.SpawnBoat(BoatRules.Large, Team, 10, 0);
        var m = Man(a, -25, 0);
        var sailor = Man(a, -4, 0);
        a.Handle(P1, new BoatCommand("board", ship.Id, Units: new List<long> { sailor.Id }));
        WaterTests.Run(a, 20, () => ship.Aboard == 1);
        a.Handle(P1, new BoatCommand("board", ship.Id, Units: new List<long> { m.Id }));
        Assert.True(ship.Aboard == 1 && m.BoatTrip == ship.Id, "one aboard, one walking");
        string a1 = Path.Combine(dir, "a"), b1 = Path.Combine(dir, "b");
        a.Units.Save(a1);
        a.Boats.Save(a1);
        var batch = new SaveBatch(b1);
        batch.Add(a.Units.CaptureSave(b1));
        batch.Add(a.Boats.CaptureSave(b1));
        Assert.True(SaveWriter.Run(batch).Ok, "async write");
        foreach (string file in Directory.GetFiles(a1))
            Assert.True(File.ReadAllBytes(file).SequenceEqual(File.ReadAllBytes(Path.Combine(b1, Path.GetFileName(file)))), Path.GetFileName(file) + ": capture = sync bytes");
        var (n, _) = Open(-8, 0);
        Jobs(n, 0);
        var units = new UnitStore();
        units.Load(a1);
        var boats = new BoatStore();
        boats.Load(a1);
        n.Units = units;
        n.Boats = boats;
        WaterTests.Run(n, 60, () => boats.Get(ship.Id).Aboard == 2);
        Assert.True(boats.Get(ship.Id).Aboard == 2 && units.Count == 0, "he walks on after loading and boards");
        long id = n.SpawnWorker(Team, -5, 0);
        Assert.True(boats.WithUnit(id) == null, "new units get other ids than the passengers");
    }

    static void Merge()
    {
        var (a, _) = Open(0, 0);
        var ship = a.SpawnBoat(BoatRules.Small, 8, 100, 0);
        ship.Crew = new List<Unit> { new() { Id = 50, Team = 8 } };
        typeof(GameAuthority).GetMethod("MergeShips", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(a, new object[] { 8, Team });
        Assert.True(ship.Team == Team && ship.Crew[0].Team == Team, "ship and crew");
    }
}
