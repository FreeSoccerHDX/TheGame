using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.50: fixed courses of the boats and of the fishers, written down by the code of 0.49 before both got classes of their own: every message about
/// boats, every notice and the state once a second. A change of the rules changes the sums on purpose.
/// </summary>
public static class Boats50Tests
{
    const int P1 = NetConst.HostNetId, P2 = 2, P3 = 3;
    const int Team = VillageRules.DefaultTeam;
    const string BoatSum = "DB1BF2B8A9C7F2B4", FishSum = "79A74704F3F4C317";

    static readonly JsonSerializerOptions Opt = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static void Register(Action<string, Action> add)
    {
        add("boats50: boats, harbour and passengers - the same course to the last message as in 0.49", Boats);
        add("fishing50: the fishers - the same course to the last message as in 0.49", Fishing);
    }

    /// <summary>Land for x &lt; 0, sea deepening to 8 m; an island at (600, 0).</summary>
    static float Ground(double x, double z)
    {
        double h = x < 0 ? Math.Min(3, 0.1 - x * 0.1) : Math.Max(-8, -x * 0.2);
        return (float)Math.Max(h, Math.Min(3, (40 - Math.Sqrt((x - 600) * (x - 600) + z * z)) * 0.2));
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts) { facts = default; return false; }
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) => Array.Empty<(ResourceId, NodeFacts)>();
    }

    sealed class Course : IEventSink
    {
        public readonly StringBuilder Text = new();
        public GameAuthority A;
        public int Messages;

        public void Send(int netId, GameEvent e) => Note(netId, e);
        public void Broadcast(GameEvent e) => Note(0, e);

        void Note(int to, GameEvent e)
        {
            if (e is not (BoatUpsertEvent or BoatPosesEvent or BoatRemovedEvent or BoatHeroEvent or NoticeEvent)) return;
            Messages++;
            Text.Append(to).Append(' ').Append(JsonSerializer.Serialize<GameEvent>(e, Opt)).Append('\n');
        }

        public void Say(FormattableString s) => Text.Append(FormattableString.Invariant(s)).Append('\n');

        public void State()
        {
            foreach (var b in A.Boats.All) Text.Append(JsonSerializer.Serialize(b, Opt)).Append('\n');
            foreach (var u in A.Units.All.OrderBy(x => x.Id))
                Say($"unit {u.Id} {u.X:0.000} {u.Z:0.000} {u.Facing:0.000} {u.Order} {u.Activity} {u.Carry} {u.CarryCount} {u.Hunger:0.0000} {u.FoodCount} {u.WaitReason} {u.BoatTrip}");
            foreach (var b in A.Buildings.All.OrderBy(x => x.Id).Where(b => b.Food != null || b.Ships != null || b.Storage != null))
                Say($"building {b.Id} {JsonSerializer.Serialize(b.Food, Opt)} {JsonSerializer.Serialize(b.Ships, Opt)} {JsonSerializer.Serialize(b.Storage, Opt)}");
            foreach (string item in new[] { "item.planks", "item.wood", FoodRules.Fish }) Say($"{item} {A.Village?.Count(Team, item) ?? 0}");
        }

        public bool Go(double seconds, Func<bool> until = null, double dt = 0.05)
        {
            double said = 0;
            for (double t = 0; t < seconds; t += dt)
            {
                A.Changes.Now += dt;
                A.Tick(dt);
                if ((said += dt) >= 1)
                {
                    said = 0;
                    State();
                }
                if (until != null && until()) return true;
            }
            return until == null;
        }

        public string Sum() => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(Text.ToString())))[..16];
    }

    static Course Open(BoatStore boats = null, BuildingStore buildings = null, UnitStore units = null, double now = 100)
    {
        LoadBench.LoadData(Program.DataFolder); // everything: whatever ran before in this process must not matter
        var c = new Course();
        var a = c.A = new GameAuthority(new WorldChanges(9) { Now = now }, new PileStore(), new NoNodes())
        { Sink = c, GroundAt = Ground, Events = new EventBus(), AllowDebugCommands = true, HostSharesUnits = true, EnemySpawning = false, ConstructionSites = _ => true };
        if (buildings != null) a.Buildings = buildings;
        if (units != null) a.Units = units;
        if (boats != null) a.Boats = boats;
        a.WaterBounds = (-2000, -2000, 2000, 2000);
        a.AddPlayer(P1, new Inventory(24), -8, 0);
        a.SetPlayerId(P1, "p1");
        a.AddPlayer(P2, new Inventory(24), -8, 6);
        a.SetPlayerId(P2, "p2");
        a.Village = new VillageStore();
        a.BoatArrived += b => c.Say($"arrived {b.Id} {b.X:0.000} {b.Z:0.000}");
        a.BoatRouteFailed += b => c.Say($"failed {b.Id} {b.X:0.000} {b.Z:0.000}");
        a.ShipBoarded += (b, unit, hero, on) => c.Say($"boarded {b.Id} {unit} {hero} {on}");
        a.ShipRefused += (netId, why) => c.Say($"refused {netId} {why}");
        a.ShipLaunched += (h, b) => c.Say($"launched {h.Id} {b.Id}");
        a.FishingChanged += b => c.Say($"task {b.Id} {b.Task} {b.X:0.000} {b.Z:0.000}");
        a.FishCaught += (b, n, depth) => c.Say($"caught {b.Id} {n} {depth:0.000}");
        a.FoodProduced += (b, item, n) => c.Say($"food {b.Id} {item} {n}");
        return c;
    }

    static void Jobs(GameAuthority a, int food, int build) => a.SetJobPriorities(Team, new Dictionary<string, int>
    { ["wood"] = 0, ["stone"] = 0, ["food"] = food, ["build"] = build, ["transport"] = 0, ["craft"] = build });

    static Unit Man(GameAuthority a, double x, double z) => a.Units.Get(a.SpawnWorker(Team, x, z));

    static void Check(string want, Course c, string what)
    {
        Console.WriteLine($"       {what}: course {c.Sum()}, {c.Messages} messages");
        if (Environment.GetEnvironmentVariable("COURSE_FILE") is { Length: > 0 } file) File.WriteAllText(file + what + ".txt", c.Text.ToString());
        Assert.Equal(want, c.Sum(), what);
    }

    static void Boats()
    {
        var c = Open();
        var a = c.A;
        a.AddPlayer(P3, new Inventory(24), 590, 0);
        a.SetPlayerId(P3, "p3");
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -44, Z = -4, Team = Team });
        foreach (string item in new[] { "item.wood", "item.planks", "item.stone", "item.cloth" }) a.Village.Add(Team, item, 190);
        Jobs(a, 0, 3);
        // The harbour builds, launches and repairs.
        int east = Enumerable.Range(0, 4).First(r => LevelRules.Front(r) == (1, 0));
        var yard = a.Buildings.Add(new Building { Def = HarbourRules.Harbour, X = -7, Z = 30, Rotation = east, Team = Team });
        var smith = Man(a, -12, 32);
        Boat ship = null;
        a.ShipLaunched += (_, b) => ship = b;
        a.UpdatePosition(P1, -9, 32, false);
        a.Handle(P1, new BoatCommand("build", Building: yard.Id, Kind: BoatRules.Small));
        Assert.True(c.Go(200, () => ship != null), "launched");
        a.HurtBoat(ship.Id, 30);
        Assert.True(c.Go(60, () => ship.Damage == 0), "repaired");
        Jobs(a, 0, 0);
        // Orders: a group, onto land, no way, stop, a new pier in the way, far from everybody, long steps.
        var big = a.SpawnBoat(BoatRules.Large, Team, 60, 0);
        var other = a.SpawnBoat(BoatRules.Large, Team, 60, 0); // inside the first one
        var strange = a.SpawnBoat(BoatRules.Small, 88, 580, 60);
        c.Go(8);
        a.Handle(P1, new BoatCommand("sail", X: 250, Z: 40) { Boats = new List<long> { ship.Id, big.Id, other.Id } });
        a.Handle(P1, new BoatCommand("sail", strange.Id, 300, 0));
        a.SailTo(strange.Id, 700, 300);
        c.Go(12);
        for (int z = -3; z < 60; z += 1) a.Buildings.Add(new Building { Def = PierRules.Pier, X = 160, Z = z, Team = Team });
        c.Go(60);
        a.Handle(P1, new BoatCommand("sail", big.Id, 600, 0)); // onto the island
        a.Handle(P1, new BoatCommand("sail", other.Id, -500, -500)); // far inland
        c.Go(20);
        a.Handle(P1, new BoatCommand("stop", big.Id));
        a.UpdatePosition(P2, -1500, 0, false);
        c.Go(6);
        a.SailTo(big.Id, 1200, 900, P1);
        c.Go(200, () => big.Order == BoatOrder.Idle);
        a.SailTo(big.Id, 900, 500);
        c.Go(100, dt: 1.0);
        a.UpdatePosition(P2, -8, 6, false);
        // People: on foot, fetched, a hero at the helm, ashore on the island and at home, away while his ship sinks.
        var men = Enumerable.Range(0, 3).Select(i => Man(a, -12, i * 2)).ToList();
        a.SailTo(ship.Id, 8, 0);
        c.Go(120, () => ship.Order == BoatOrder.Idle);
        a.Handle(P1, new BoatCommand("board", ship.Id) { Units = men.Take(2).Select(m => m.Id).ToList() });
        Assert.True(c.Go(60, () => ship.Aboard == 2), "aboard");
        a.Handle(P1, new BoatCommand("board", big.Id) { Units = new List<long> { men[2].Id } });
        Assert.True(c.Go(400, () => big.Aboard == 1), "fetched");
        a.UpdatePosition(P2, ship.X - 4, ship.Z, false);
        a.Handle(P2, new BoatCommand("board", ship.Id) { Hero = true });
        for (int i = 0; i < 16; i++)
        {
            a.Handle(P2, new BoatCommand("steer", X: 1, Z: i % 5 * 0.2));
            c.Go(0.5);
        }
        a.Handle(P2, new BoatCommand("steer"));
        c.Go(8);
        bool helm = a.HeroAboard(P2);
        a.SailTo(ship.Id, 590, 20);
        c.Go(150, () => ship.Order == BoatOrder.Idle);
        a.Handle(P1, new BoatCommand("off", ship.Id) { Units = new List<long> { men[0].Id } });
        c.Go(5);
        a.RemovePlayer(P2);
        a.SailTo(ship.Id, 400, 100);
        c.Go(15);
        a.SinkBoat(ship.Id);
        c.Go(5);
        a.AddPlayer(5, new Inventory(24), 0, 0);
        a.SetPlayerId(5, "p2");
        c.Go(2);
        // The harbour goes with a ship in its queue; a boat is scrapped; a world loaded in the middle of a way.
        a.UpdatePosition(P1, -9, 32, false);
        a.Handle(P1, new BoatCommand("build", Building: yard.Id, Kind: BoatRules.Large));
        c.Go(2);
        Assert.Equal(1, yard.Ships.Queue.Count, "ordered");
        a.Buildings.Remove(yard.Id);
        a.Handle(P1, new BoatCommand("scrap", other.Id));
        a.SailTo(big.Id, 300, 200);
        c.Go(6);
        string dir = Path.Combine(Program.TempRoot, "boats50");
        a.Boats.Save(dir);
        var kept = new BoatStore();
        kept.Load(dir);
        a.Boats = kept;
        c.Go(60);
        Assert.True(helm && smith != null && a.Boats.Count >= 2 && c.Messages > 500, $"the course has everything ({c.Messages} messages, {a.Boats.Count} boats)");
        Check(BoatSum, c, "boats50");
    }

    static void Fishing()
    {
        var c = Open();
        var a = c.A;
        a.NeedsEnabled = false;
        Jobs(a, JobRules.MaxPriority, 0);
        Building Hut(int z, int tier)
        {
            var b = a.Buildings.Add(new Building { Def = FoodRules.Fisher, X = -5, Z = z, Team = Team, Tier = tier });
            UpgradeRules.GrowStorage(b, BuildingDatabase.Get(b.Def));
            return b;
        }
        void Empty(Building b)
        {
            foreach (var s in b.Storage ?? new List<SlotData>()) (s.Item, s.Count) = ("", 0);
        }
        var tasks = new Dictionary<FishingTask, int>();
        int caught = 0;
        void Listen()
        {
            c.A.FishingChanged += b => tasks[b.Task] = tasks.GetValueOrDefault(b.Task) + 1;
            c.A.FishCaught += (_, n, _) => caught += n;
        }
        Listen();
        var hut = Hut(0, 2);
        for (int i = 0; i < 6; i++) Man(a, -9, i);
        c.Go(150);
        Boat At(FishingTask task)
        {
            Boat b = null;
            Assert.True(c.Go(300, () => (b = c.A.Boats.All.FirstOrDefault(o => o.Task == task && o.Worker != 0)) != null), $"a boat in {task}");
            return b;
        }
        // Every part of a trip is broken off: another order, dismissal, the boat lost.
        foreach (var task in new[] { FishingTask.Boarding, FishingTask.Out, FishingTask.Fishing, FishingTask.Back, FishingTask.Docking, FishingTask.Landing })
        {
            Empty(hut);
            long unit = At(task).Worker;
            a.Handle(P1, new UnitOrderCommand(new List<long> { unit }, UnitOrder.Move, -20, 10));
            c.Go(60);
            a.Handle(P1, new UnitOrderCommand(new List<long> { unit }, UnitOrder.Idle, 0, 0));
        }
        Empty(hut);
        a.RemoveUnit(At(FishingTask.Fishing).Worker);
        c.Go(10);
        a.RemoveBoat(At(FishingTask.Out).Id, sunk: true);
        c.Go(30);
        // Hunger at sea, with and without food in the hand; full store; far from every player; a pier beside the jetty.
        a.NeedsEnabled = true;
        a.WorkerHungerScale = 8;
        foreach (var u in a.Units.All.Take(3)) (u.FoodItem, u.FoodCount) = (FoodRules.Fish, 2);
        Empty(hut);
        c.Go(150);
        a.NeedsEnabled = false;
        c.Go(200); // nobody empties the store
        Empty(hut);
        a.UpdatePosition(P1, -1500, 0, false);
        a.UpdatePosition(P2, -1500, 0, false);
        c.Go(150);
        Empty(hut);
        c.Go(100, dt: 0.5);
        a.UpdatePosition(P1, -8, 0, false);
        for (int x = 1; x < 30; x++) a.Buildings.Add(new Building { Def = PierRules.Pier, X = x, Z = 9, Team = Team });
        Empty(hut);
        c.Go(120);
        // A second hut goes while its boats are out; then a world loaded in the middle of the trips.
        var second = Hut(40, 0);
        for (int i = 0; i < 2; i++) Man(a, -9, 40 + i);
        Assert.True(c.Go(200, () => a.Boats.OfHome(second.Id).Any(b => b.Task == FishingTask.Fishing)), "the second hut works");
        a.Buildings.Remove(second.Id);
        c.Go(60);
        Empty(hut);
        At(FishingTask.Back);
        string dir = Path.Combine(Program.TempRoot, "fishing50");
        a.Boats.Save(dir);
        a.Units.Save(dir);
        a.Buildings.Save(dir);
        var (boats, units, buildings) = (new BoatStore(), new UnitStore(), new BuildingStore());
        boats.Load(dir);
        units.Load(dir);
        buildings.Load(dir);
        var n = Open(boats, buildings, units, a.Changes.Now);
        n.Text.Append(c.Text);
        n.Messages = c.Messages;
        c = n;
        a = c.A;
        a.NeedsEnabled = false;
        Listen();
        Jobs(a, JobRules.MaxPriority, 0);
        c.Go(120);
        Assert.True(tasks.Count == Enum.GetValues<FishingTask>().Length && caught > 60 && a.Boats.Count > 0, $"every part of a trip ({string.Join(", ", tasks)}), {caught} fish");
        Check(FishSum, c, "fishing50");
    }
}
