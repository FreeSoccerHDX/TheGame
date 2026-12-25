using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.50: a fixed course over everything the portals do (commands and refusals, journeys, units, attackers, places of arrival), written down
/// by the code of 0.49: every message in its order and the state twice a second. A change of the rules changes the sums on purpose.
/// </summary>
public static class Portals50Tests
{
    const int Me = NetConst.HostNetId, Two = 2, Team = VillageRules.DefaultTeam;
    const string Stone = "item.stone", Wood = "item.wood", Wall = "building.stone_wall";

    public static void Register(Action<string, Action> add)
    {
        add("portals50: the same course to the last message as before the portals got a class of their own", Course);
        add("portals51: a notice of stopped trips comes once, not again with the next unit that finds no ship", NoticeOnce);
        add("portals51: a portal wrecked while it warms up says so, not that it is unfinished", WreckedWhileWarming);
    }

    sealed class Sink : IEventSink
    {
        public Action<int, GameEvent> On;
        public void Send(int netId, GameEvent e) => On?.Invoke(netId, e);
        public void Broadcast(GameEvent e) => On?.Invoke(0, e);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts) { facts = default; return false; }
    }

    /// <summary>One world and what happened in it.</summary>
    sealed class World
    {
        public readonly GameAuthority A;
        public readonly System.Text.StringBuilder Text = new();
        public readonly Dictionary<string, int> Seen = new();
        static readonly JsonSerializerOptions Opt = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        int _tick;

        public World(Func<double, double, float> ground = null)
        {
            ItemDatabase.LoadFromJson(Data("items.json"));
            BuildingDatabase.LoadFromJson(Data("buildings.json"));
            EnemyDatabase.LoadFromJson(Data("enemies.json"));
            TechDatabase.LoadAgesFromJson(Data("ages.json"));
            TechDatabase.LoadTechsFromJson(Data("techs.json"));
            var sink = new Sink();
            A = new GameAuthority(new WorldChanges(7) { Now = 100 }, new PileStore(), new NoNodes())
            {
                Sink = sink, GroundAt = ground ?? ((x, z) => 2f), EnemyMode = EnemyMode.Normal, EnemySpawning = false, AllowDebugCommands = true,
            };
            A.Village = new VillageStore();
            A.ConstructionSites = null;
            A.AddPlayer(Me, new Inventory(24), 0, 30);
            A.SetPlayerId(Me, "p1");
            A.AddPlayer(Two, new Inventory(24), 5, 30);
            A.SetPlayerId(Two, "p2");
            A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -30, Z = -30, Team = Team });
            Stock(200, 400, 800);
            sink.On = (to, e) =>
            {
                Count(e is PortalGateEvent g ? "gate " + g.Op : e.GetType().Name);
                Text.Append(to).Append(' ').Append(JsonSerializer.Serialize(e, Opt)).Append('\n');
            };
            Watch(A);
        }

        void Watch(GameAuthority a)
        {
            a.Portals.Used += (net, unit, from, to) => Note($"used {(net != 0 ? "hero" : "unit")}", $"{net} {unit} {from} {to}");
            a.Portals.Refused += (net, why) => Note("refused", $"{net} {why}");
            a.Portals.JourneyChanged += (net, op, from, to) => Note("journey " + op, $"{net} {from} {to}");
            a.Portals.Renamed += (b, name) => Note("renamed", $"{b.Id} {name}");
            a.Portals.TripsRestored += n => Note("restored", $"{n}");
            a.PlayerRespawned += (net, x, z) => Note("jump", FormattableString.Invariant($"{net} {x:R} {z:R}"));
        }

        static string Data(string file) => File.ReadAllText(Path.Combine(Program.DataFolder, file));
        void Count(string what) => Seen[what] = Seen.GetValueOrDefault(what) + 1;

        public void Note(string what, string text)
        {
            Count(what);
            Text.Append("* ").Append(what).Append(' ').Append(text).Append('\n');
        }

        public void Stock(int bread, int stone, int wood)
        {
            A.Village.Add(Team, "item.bread", bread);
            A.Village.Add(Team, Stone, stone);
            A.Village.Add(Team, Wood, wood);
        }

        public Building Portal(int x, int z, int rot = 0, int team = Team) =>
            A.Buildings.Add(new Building { Def = PortalRules.Portal, X = x, Z = z, Rotation = rot, Team = team });

        public void Do(PortalCommand c, int who = Me) => A.Handle(who, c);
        public void Travel(Building from, Building to, int who = Me) => Do(new PortalCommand("travel", from?.Id ?? 999, to?.Id ?? 999), who);
        public void Bind(Building from, Building to) => Do(new PortalCommand("bind", from.Id, to?.Id ?? 0));

        public void At(Building b, double aside, double before, int who = Me, bool swims = false)
        {
            var (x, z) = PortalGateRules.At(b, BuildingDatabase.Get(b.Def), aside, before);
            A.UpdatePosition(who, x, z, swims);
        }

        public void StepIn(Building b, int who = Me)
        {
            At(b, 0, 5, who);
            Run(0.1);
            At(b, 0, 0, who);
        }

        public int Send(List<long> ids, Building portal)
        {
            int n = A.OrderUnits(Me, new UnitOrderCommand(ids, UnitOrder.Build, portal.X + 1.5, portal.Z + 1.5, null, portal.Id));
            Note("sent", $"{n} walkers {A.Portals.Walkers}");
            return n;
        }

        public List<long> Workers(int n, double x, double z) => Enumerable.Range(0, n).Select(i => A.SpawnWorker(Team, x + i % 4 * 1.4, z + i / 4 * 1.4)).ToList();

        public void Run(double seconds)
        {
            for (int i = (int)Math.Round(seconds / 0.05); i > 0; i--)
            {
                A.Changes.Now += 0.05;
                A.Tick(0.05);
                if (++_tick % 10 == 0) State();
            }
        }

        void State()
        {
            Text.Append(FormattableString.Invariant($"t {_tick} walkers {A.Portals.Walkers} journeys {A.Portals.Journeys} {A.Village.Count(Team, VillageRules.Food)} {A.Village.Count(Team, Stone)} {A.Village.Count(Team, Wood)}\n"));
            foreach (int id in new[] { Me, Two })
                if (A.TryGetPosition(id, out double x, out double z)) Text.Append(FormattableString.Invariant($"hero {id} {x:R} {z:R}\n"));
            foreach (var b in A.Buildings.All.Where(b => b.Def == PortalRules.Portal).OrderBy(b => b.Id)) Text.Append(JsonSerializer.Serialize(b, Opt)).Append('\n');
            foreach (var u in A.Units.All.OrderBy(u => u.Id))
                Text.Append(FormattableString.Invariant($"unit {u.Id} {u.Kind} {u.X:0.000} {u.Z:0.000} {u.Order} {u.Activity} {u.PortalTrip} {u.GoalX:0.000} {u.GoalZ:0.000}\n"));
        }

        public string Sum => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Text.ToString())))[..16];
    }

    static void NoticeOnce()
    {
        var w = new World();
        var a = w.A;
        var from = w.Portal(0, 0);
        w.Bind(from, w.Portal(300, 60));
        a.Village.Take(Team, Stone, 100000);
        a.Village.Take(Team, "item.bread", 100000);
        var walkers = w.Workers(5, 5, 60);
        w.Send(walkers, from);
        w.Run(25);
        int Missing() => w.Text.ToString().Split("Dem Dorf fehlt").Length - 1;
        int before = Missing();
        Assert.True(before > 0, "the store is empty: the clan is told");
        var sailor = a.Units.Get(walkers[0]);
        a.OrderUnits(Me, new UnitOrderCommand(new List<long> { sailor.Id }, UnitOrder.Move, sailor.X + 2, sailor.Z + 4));
        sailor.BoatTrip = 999;
        w.Run(4);
        Assert.True(sailor.BoatTrip == 0, "his ship is gone, he stopped");
        Assert.Equal(before, Missing(), "not told again");
    }

    static void WreckedWhileWarming()
    {
        var w = new World();
        var from = w.Portal(0, 0);
        var home = w.Portal(300, 0);
        w.Bind(from, home);
        w.At(from, 0, 3);
        w.Travel(from, home);
        w.Run(0.5);
        from.Damage = DefenseRules.MaxHealth(from) * 0.9f;
        w.Run(0.5);
        string text = w.Text.ToString();
        Assert.True(text.Contains("Reise abgebrochen"), "the journey ends");
        Assert.False(text.Contains("noch nicht fertig"), "it is finished, only wrecked");
    }

    static void Course()
    {
        GameEvent.CurrentTick = 0; // static: messages before the first tick would carry the stamp of the test before
        var parts = new (string Name, string Sum, Func<World> Run)[]
        {
            ("commands", SumCommands, Commands), ("journeys", SumJourneys, Journeys), ("units", SumUnits, Units), ("attackers", SumAttackers, Attackers), ("arrivals", SumArrivals, Arrivals),
        };
        var done = parts.Select(p => (p.Name, p.Sum, World: p.Run())).ToList();
        Console.WriteLine("       portals50: " + string.Join(" / ", done.Select(p => p.World.Sum)));
        if (Environment.GetEnvironmentVariable("PORTALS50_DUMP") is { Length: > 0 } dump) // to compare two courses line by line
            foreach (var p in done) File.WriteAllText(Path.Combine(dump, p.Name + ".txt"), p.World.Text.ToString());
        foreach (var p in done) Assert.Equal(p.Sum, p.World.Sum, p.Name);
    }

    // 0.51: SumJourneys and SumUnits changed on purpose, compared line by line: a wrecked portal says so, and one notice is no longer repeated.
    const string SumCommands = "356BCB485A9EBA2F", SumJourneys = "064049445F00115B", SumUnits = "B1D58A8994FB06C0",
        SumAttackers = "D73538D66B602651", SumArrivals = "EBE71F66538F8AD7";

    static void Has(World w, params (string What, int Least)[] all)
    {
        foreach (var (what, least) in all)
            Assert.True(w.Seen.GetValueOrDefault(what) >= least, $"the course has '{what}' {least}×: {string.Join(", ", w.Seen.OrderBy(s => s.Key).Select(s => $"{s.Key} {s.Value}"))}");
    }

    /// <summary>Every command with every reason to refuse it.</summary>
    static World Commands()
    {
        var w = new World();
        var a = w.A;
        var from = w.Portal(0, 0);
        var near = w.Portal(200, 0, 1);
        var far = w.Portal(600, 0);
        var foreign = w.Portal(60, 40, team: 7);
        var site = w.Portal(0, 80);
        site.Construction = 0f;
        var wrecked = w.Portal(40, 80);
        wrecked.Damage = DefenseRules.MaxHealth(wrecked) * 0.9f;
        w.Travel(null, near);
        w.Travel(from, near); // too far away from it
        w.At(from, 0, 3);
        foreach (var to in new[] { null, from, far, foreign, site, wrecked }) w.Travel(from, to);
        w.At(from, 0, 3, swims: true);
        w.Travel(from, near);
        foreach (var at in new[] { foreign, site, wrecked })
        {
            w.At(at, 0, 3);
            w.Travel(at, near);
        }
        foreach (var to in new[] { from, foreign, site, wrecked, far, far, null, near }) w.Bind(from, to);
        w.Bind(foreign, near);
        w.Do(new PortalCommand("bind", 999, near.Id));
        w.Do(new PortalCommand("bind", from.Id, 999));
        foreach (string name in new[] { "  Nord\ttor  ", "Nordtor", new string('x', 90), "", null }) w.Do(new PortalCommand("name", near.Id, Name: name));
        w.Do(new PortalCommand("name", site.Id, Name: "Baustelle"), Two);
        w.Do(new PortalCommand("name", foreign.Id, Name: "Fremd"));
        w.Do(new PortalCommand("name", 999, Name: "Weg"));
        w.Do(new PortalCommand("nonsense", from.Id));
        a.FactionStates.ReplaceCamps(new[] { new BanditCamp { Id = 1, X = 100, Z = -200 } });
        a.UpdatePosition(Me, 60, -195, false);
        a.Handle(Me, new PlaceBuildingCommand(PortalRules.Portal, 62, -198, 0));
        w.Do(new PortalCommand("debug-place", 0, X: 90, Z: -190));
        w.Do(new PortalCommand("debug-place", 0, X: 1, Z: 1));
        w.Do(new PortalCommand("debug-place", 0, X: -100, Z: 100));
        a.UpdatePosition(Me, -60, 60, false);
        a.Handle(Me, new PlaceBuildingCommand(PortalRules.Portal, -64, 62, 0));
        w.Do(new PortalCommand("debug-finish", site.Id));
        w.Run(1);
        Assert.True(site.Construction == null, "finished");
        // Research and levels: fee and range.
        void Ranges() => w.Note("range", FormattableString.Invariant($"{a.Portals.Range(Team)} {a.Portals.Range(from)} {PortalRules.FeeText(a.Portals.Fee(Team))} {PortalRules.FeeText(a.Portals.Fee(Team, unit: true))}"));
        Ranges();
        a.Handle(Me, new DebugTechCommand("tech.portal_range"));
        a.Handle(Me, new DebugTechCommand("tech.portal_stones"));
        from.Tier = 1;
        Ranges();
        w.At(from, 0, 3);
        w.Travel(from, far);
        w.Run(4);
        Has(w, ("refused", 22), ("used hero", 1), ("renamed", 4), ("range", 2), ("NoticeEvent", 20), ("BuildingUpsertEvent", 8));
        return w;
    }

    /// <summary>Heroes: walked in and asked for, every end of a warm-up, two at once.</summary>
    static World Journeys()
    {
        var w = new World();
        var a = w.A;
        var from = w.Portal(0, 0);
        var home = w.Portal(300, 0, 2);
        var other = w.Portal(100, 60, 1);
        w.Run(0.5);
        w.StepIn(from); // no Heimportal yet
        w.Run(1);
        from.PortalHome = home.Id;
        home.PortalHome = from.Id;
        w.StepIn(from);
        w.Run(4);
        w.StepIn(home);
        w.StepIn(from, Two);
        w.Run(1);
        a.DebugHurtHero(Two, 3);
        w.Run(4);
        // Asked for in the window: a second click, another target, away, swimming hero, back.
        w.At(from, 0, 3);
        w.Travel(from, other);
        w.Run(1);
        w.Travel(from, other);
        w.Travel(from, home);
        w.Run(1);
        w.At(from, 0, 9);
        w.Run(1);
        w.At(from, 0, 3);
        w.Travel(from, other);
        w.Run(0.5);
        w.At(from, 0.8, 0.9);
        w.Run(4);
        // Empty store at the start and at the departure.
        w.StepIn(from);
        w.Run(1);
        int stone = a.Village.Take(Team, Stone, 100000);
        w.Run(3);
        w.StepIn(from);
        w.Run(1);
        w.Stock(0, stone, 0);
        // A trip to a target that breaks, to a source that breaks, and a hero who leaves the game.
        w.At(from, 0, 3);
        w.Travel(from, other);
        w.Run(1);
        a.Handle(Me, new DebugDamageBuildingCommand(other.Id, 1e6f));
        w.Run(1);
        home.Construction = 0f;
        w.StepIn(from);
        w.Run(1);
        home.Construction = null;
        w.StepIn(from);
        w.Run(1);
        from.Damage = DefenseRules.MaxHealth(from) * 0.9f;
        w.Run(1);
        from.Damage = 0;
        w.StepIn(from, Two);
        w.Run(1);
        a.RemovePlayer(Two);
        w.Run(3);
        var (mx, mz) = PortalGateRules.Middle(from, BuildingDatabase.Get(from.Def));
        a.AddPlayer(Two, new Inventory(4), mx, mz); // back in the gate: it has seen him
        w.Run(4);
        var foreign = w.Portal(0, 60, team: 7);
        foreign.PortalHome = home.Id;
        w.Run(1.1);
        w.StepIn(foreign);
        w.Run(1);
        // Two at once side by side; one is knocked out before he leaves.
        w.StepIn(from);
        w.StepIn(from, Two);
        w.Run(4);
        w.StepIn(home);
        w.StepIn(home, Two);
        w.Run(1);
        a.DebugHurtHero(Me, 1e6f);
        w.Run(4);
        Has(w, ("journey start", 14), ("journey cancel", 8), ("journey closed", 3), ("used hero", 6), ("jump", 6), ("gate closed", 3));
        return w;
    }

    /// <summary>Units: ordered through, re-ordered, stopped for every reason, near and far, loaded again.</summary>
    static World Units()
    {
        var w = new World();
        var a = w.A;
        a.UpdatePosition(Me, 10, 50, false);
        var from = w.Portal(10, 10);
        var home = w.Portal(300, 10, 1);
        var foreign = w.Portal(120, 90, team: 7);
        var site = w.Portal(10, 90);
        site.Construction = 0f;
        var ids = w.Workers(3, 5, 30);
        w.Send(ids, from); // no Heimportal
        w.Bind(from, home);
        w.Send(ids, from);
        w.Send(ids, foreign);
        w.Send(ids, site);
        w.Send(ids, from);
        w.Run(25);
        Assert.True(ids.All(id => a.Units.Get(id).X > 280), "through");
        // Soldiers with workers, a new order on the way.
        var mixed = w.Workers(2, 5, 40);
        for (int i = 0; i < 3; i++) mixed.Add(a.SpawnSoldier(Team, i == 0 ? MilitaryRules.Archer : MilitaryRules.Warrior, 12 + i * 1.5, 45).Id);
        w.Send(mixed, from);
        w.Run(2);
        a.OrderUnits(Me, new UnitOrderCommand(new List<long> { mixed[1], mixed[4] }, UnitOrder.Move, -20, 60));
        w.Run(25);
        // The Heimportal breaks on the way; an empty store; a walk to a ship that is gone, in the same tick as the portal's notices.
        var walkers = w.Workers(5, 5, 60);
        w.Send(walkers, from);
        w.Run(1);
        a.Handle(Me, new DebugDamageBuildingCommand(home.Id, 1e6f));
        w.Run(1);
        home = w.Portal(300, 60);
        w.Bind(from, home);
        int stone = a.Village.Take(Team, Stone, 100000);
        w.Send(walkers, from);
        w.Run(25);
        var sailor = a.Units.Get(walkers[0]);
        a.OrderUnits(Me, new UnitOrderCommand(new List<long> { sailor.Id }, UnitOrder.Move, sailor.X + 2, sailor.Z + 4));
        sailor.BoatTrip = 999;
        w.Run(4);
        w.Stock(0, stone, 0);
        // The source is wrecked on the way, a save and a load on the way, a unit that dies on the way.
        w.Send(walkers, from);
        from.Damage = DefenseRules.MaxHealth(from) * 0.9f;
        w.Run(1);
        from.Damage = 0;
        a.OrderUnits(Me, new UnitOrderCommand(walkers, UnitOrder.Move, 5, 60));
        w.Run(12);
        w.Send(walkers, from);
        w.Run(1);
        w.Do(new PortalCommand("debug-reload", 0));
        a.RemoveUnit(walkers[4]);
        w.Run(25);
        // Far from the heroes, a big group.
        a.UpdatePosition(Me, -600, -600, false);
        a.UpdatePosition(Two, -600, -610, false);
        var many = w.Workers(16, 10, 40);
        w.Stock(200, 200, 400);
        w.Send(many, from);
        w.Run(70);
        Assert.True(many.Count(id => a.Units.Get(id)?.X > 250) >= 14, "the big group is through");
        Has(w, ("used unit", 22), ("restored", 1), ("refused", 1), ("sent", 11), ("NoticeEvent", 8));
        return w;
    }

    /// <summary>Bandits, raiders of hostile and neutral factions, wolves.</summary>
    static World Attackers()
    {
        var w = new World();
        var a = w.A;
        a.UpdatePosition(Me, -200, -200, false);
        a.UpdatePosition(Two, 60, 150, false); // near enough for full steps, too far for a fight
        var portal = w.Portal(60, 60);
        var second = w.Portal(60, 90, 1);
        a.SpawnEnemy(CombatRules.Bandit, 75, 61, 80, 61);
        w.Run(40);
        Assert.True(portal.Damage > 0 || second.Damage > 0, "the bandit attacks");
        a.ClearRaiders();
        foreach (var u in a.Units.All.Where(u => u.Kind == CombatRules.Bandit).ToList()) a.RemoveUnit(u.Id);
        a.FactionStates.Upsert(new FactionState { Id = 3, Relations = new Dictionary<int, double> { [Team] = 0, [7] = 50 } });
        w.Do(new PortalCommand("debug-raider", portal.Id, 3));
        w.Run(8);
        a.FactionStates.Get(3).Relations[Team] = -80;
        float before = portal.Damage;
        w.Run(40);
        Assert.True(portal.Damage > before, "the raider attacks");
        a.ClearRaiders();
        var other = w.Portal(200, 60, team: 7);
        w.Do(new PortalCommand("debug-raider", other.Id, 3));
        w.Run(10);
        Assert.Equal(0f, other.Damage, "a friendly portal");
        a.ClearRaiders();
        a.UpdatePosition(Two, 0, 300, false);
        var wolves = w.Portal(-100, 200);
        a.SpawnEnemy(CombatRules.Wolf, -90, 201, -90, 201);
        a.SpawnEnemy(CombatRules.Wolf, -60, 201, -60, 201);
        w.Run(30);
        Assert.True(wolves.Damage > 0, "the wolf attacks");
        a.EnemyMode = EnemyMode.Peaceful;
        w.Run(5);
        a.EnemyMode = EnemyMode.Normal;
        a.Buildings.Remove(wolves.Id);
        w.Run(5);
        return w;
    }

    /// <summary>Places of arrival: free, beside a wall, another side, water, steep ground, covered all round, other heroes.</summary>
    static World Arrivals()
    {
        var w = new World((x, z) => x > 480 ? z < 0 ? -3f : x > 506 ? 9f : 2f : 2f + (float)Math.Sin(x * 0.05) * 0.4f);
        var a = w.A;
        void Spot(Building b)
        {
            for (int slot = 0; slot < 9; slot += 4)
                foreach (bool hero in new[] { false, true })
                {
                    var (x, z, rot) = a.Portals.ArrivalSpot(b, slot, hero ? Me : 0, hero);
                    w.Note("spot", FormattableString.Invariant($"{b.Id} {slot} {hero} {x:R} {z:R} {rot}"));
                }
        }
        for (int r = 0; r < 4; r++) Spot(w.Portal(100, 100 + r * 30, r));
        Spot(w.Portal(500, 0));
        Spot(w.Portal(500, 40, 2));
        var to = w.Portal(100, 0);
        void Block(int x, int z)
        {
            if (!a.Buildings.All.Any(b => b.GetFootprint().Contains(x + 0.5, z + 0.5))) a.Buildings.Add(new Building { Def = Wall, X = x, Z = z, Team = Team });
        }
        Block(102, -3);
        Spot(to);
        a.UpdatePosition(Two, 103, -2, false);
        Spot(to);
        var from = w.Portal(0, 0);
        from.PortalHome = to.Id;
        w.StepIn(from);
        w.Run(4);
        for (int x = 98; x < 108; x++) Block(x, -1);
        Spot(to);
        w.StepIn(from);
        w.Run(4);
        for (int x = 94; x < 112; x++)
            for (int z = -6; z < 10; z++) Block(x, z);
        Spot(to);
        w.StepIn(from);
        w.Run(4);
        w.Send(w.Workers(3, 0, 12), from);
        w.Run(15);
        Has(w, ("spot", 60), ("used hero", 3), ("used unit", 3));
        return w;
    }
}
