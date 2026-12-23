using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.14 defence: palisade lines, gates (own side through, enemies stopped), the "walled in" check, watchtowers
/// (garrison, targeting, damage, alarm, coarse far away), building hit points (destroyed walls, the town centre floor),
/// repair (workers via the job board, the hero, material share), bandits breaking the gate, saves and codecs.</summary>
public static class DefenseTests
{
    const int Seed = 4343;
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("defense: data (palisade, gate, tower, town centre health), line cells, tower range ring", Data);
        add("defense: a dragged palisade line places one segment per free cell, paid one by one; a gate replaces segments", WallLine);
        add("defense: every fence segment is paid, also many lines in one go; the player hears what came from where", WallCost);
        add("defense: walls block the path search; a gate lets the own side through and stops enemies", NavBlocking);
        add("defense: walled-in check (flood fill), BehindWalls, workers walk out through the gate", Enclosure);
        add("defense: a manned watchtower shoots the nearest enemy in range (arrows near players, lump damage far away)", Tower);
        add("defense: the alarm sends sheltering workers into the towers, all-clear sends them back", AlarmTowers);
        add("defense: building hit points: walls fall and are removed, the town centre never drops below 1", HitPoints);
        add("defense: repair by workers (job board, material share) and by the hero; no material = no repair", Repair);
        add("defense: raiding bandits at a walled village attack the gate or a wall, never get inside", Siege);
        add("defense: heroes' health goes to everybody on change only (bars over the heads)", PlayerHealth);
        add("defense: damage and garrison saved and sent; old buildings load unhurt; command and event codecs", Saves);
    }

    // ---------------------------------------------------------------- fixtures

    sealed class FakeNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) => Array.Empty<(ResourceId, NodeFacts)>();
    }

    sealed class NetSink : IEventSink
    {
        public readonly List<(int To, GameEvent E)> Sent = new();
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e)
        {
            Sent.Add((netId, e));
            Events.Add(e);
        }
        public void Broadcast(GameEvent e)
        {
            Sent.Add((0, e));
            Events.Add(e);
        }
    }

    sealed class World
    {
        public WorldChanges Changes;
        public GameAuthority A;
        public NetSink Sink;
        public Inventory Inv;
        public Building Tc;
    }

    static void LoadData()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
    }

    static World Setup(double px = 2, double pz = 2)
    {
        LoadData();
        var w = new World { Changes = new WorldChanges(Seed) { Now = 5000 }, Sink = new NetSink(), Inv = new Inventory(8) };
        w.A = new GameAuthority(w.Changes, new PileStore(), new FakeNodes()) { Sink = w.Sink, Events = new EventBus(), EnemyMode = EnemyMode.Normal, EnemySpawning = false };
        w.A.Village = new VillageStore();
        w.A.AddPlayer(Me, w.Inv, px, pz);
        // Town centre 4×4 at (0, 0): centre (2, 2).
        w.Tc = w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        return w;
    }

    static void Run(World w, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            w.Changes.Now += 0.05;
            w.A.Tick(0.05);
            if (until != null && until()) return;
        }
    }

    static Building Add(World w, string def, int x, int z, int rotation = 0) =>
        w.A.Buildings.Add(new Building { Def = def, X = x, Z = z, Rotation = rotation, Team = Team });

    /// <summary>A palisade ring 13 m around the town centre (x, z ∈ [-11, 15]) with a gate in the south side (x 1..3).</summary>
    static Building Ring(World w, bool gate = true, bool gap = false)
    {
        for (int x = -11; x <= 15; x++)
        {
            Add(w, DefenseRules.Palisade, x, 15);
            if (gate && x >= 1 && x <= 3) continue;
            if (gap && x == 8) continue;
            Add(w, DefenseRules.Palisade, x, -11);
        }
        for (int z = -10; z <= 14; z++)
        {
            Add(w, DefenseRules.Palisade, -11, z, 1);
            Add(w, DefenseRules.Palisade, 15, z, 1);
        }
        return gate ? Add(w, DefenseRules.Gate, 1, -11) : null;
    }

    static NavWorld Nav(BuildingStore store, bool friendly) => new()
    {
        Ground = (_, _) => 1f,
        Buildings = store,
        Radius = UnitRules.Radius,
        Passable = friendly ? b => DefenseRules.IsGate(BuildingDatabase.Get(b.Def)) : null,
    };

    // ---------------------------------------------------------------- tests

    static void Data()
    {
        LoadData();
        var pal = BuildingDatabase.Get(DefenseRules.Palisade);
        var gate = BuildingDatabase.Get(DefenseRules.Gate);
        var tower = BuildingDatabase.Get(DefenseRules.Watchtower);
        Assert.True(pal != null && gate != null && tower != null, "three defence buildings");
        Assert.True(DefenseRules.IsWall(pal) && DefenseRules.IsGate(gate) && DefenseRules.IsTower(tower), "kinds");
        Assert.True(pal.Category == "Verteidigung" && gate.Category == pal.Category && tower.Category == pal.Category, "own category");
        Assert.True(pal.SizeX == 1 && pal.SizeZ == 1 && gate.SizeX == 3 && gate.SizeZ == 1 && tower.SizeX == 2, "sizes");
        Assert.True(DefenseRules.MaxHealth(pal) == 200 && DefenseRules.MaxHealth(gate) == 400 && DefenseRules.MaxHealth(tower) == 350, "health");
        Assert.Equal(1500f, DefenseRules.MaxHealth(BuildingDatabase.Get(VillageRules.TownCenter)), "town centre health");
        Assert.True(DefenseRules.MaxHealth(BuildingDatabase.Get("building.house")) > DefenseRules.BaseHealth, "default health from the footprint");
        Assert.True(tower.Defense.Range == 20 && tower.Defense.Damage > 0 && tower.WorkerSlots == 1, "tower numbers");
        Assert.Equal(20.0, (double)ForestryRules.WorkRadius(tower), "tower range ring (AreaOverlay)");
        Assert.True(TechRules.BuildingLock(tower, new TechTeamData()) != null, "the tower needs the village age");
        Assert.True(TechRules.BuildingLock(pal, new TechTeamData()) == null, "the palisade does not");
        Assert.True(DefenseRules.Replaces(gate, pal) && !DefenseRules.Replaces(pal, gate), "a gate replaces walls");
        Assert.True(DefenseRules.Blocks(gate, false) && !DefenseRules.Blocks(gate, true) && DefenseRules.Blocks(pal, true), "who passes");
        var straight = DefenseRules.LineCells(0, 0, 5, 0);
        Assert.Equal(6, straight.Count, "straight line");
        var diag = DefenseRules.LineCells(0, 0, 6, 3);
        Assert.True(diag.First() == (0, 0) && diag.Last() == (6, 3), "ends");
        for (int i = 1; i < diag.Count; i++)
            Assert.True(Math.Abs(diag[i].X - diag[i - 1].X) <= 1 && Math.Abs(diag[i].Z - diag[i - 1].Z) <= 1, "8-connected");
        Assert.Equal(DefenseRules.MaxWallSegments, DefenseRules.LineCells(0, 0, 100, 0).Count, "at most 40 segments");
        Assert.True(BuildingDatabase.Warnings.Count == 0, "no data warnings: " + string.Join("; ", BuildingDatabase.Warnings));
    }

    static void WallLine()
    {
        var w = Setup();
        w.Inv.Add("item.wood", 25);
        int placed = -1;
        w.A.WallPlaced += (_, n) => placed = n;
        // Line of 10 cells at z = 20, wood for 6 segments (4 each, 0.39).
        w.A.Handle(Me, new PlaceWallCommand(DefenseRules.Palisade, 0, 20, 9, 20));
        Assert.Equal(6, placed, "six segments paid");
        var walls = w.A.Buildings.All.Where(b => b.Def == DefenseRules.Palisade).ToList();
        Assert.Equal(6, walls.Count, "six segments");
        Assert.True(walls.All(b => b.Z == 20 && b.Rotation == 0 && b.Construction == null), "along x");
        Assert.Equal(1, w.Inv.Count("item.wood"), "wood paid");
        Assert.True(w.Sink.Events.OfType<NoticeEvent>().Any(n => n.Text.Contains("reicht nur für 6 Felder") && n.Text.Contains("15 ")), "notice: material for 6, 15 wood missing for the other 4");
        // 0.36: the whole line in ONE event (one packet, one sound), no upsert per segment.
        Assert.Equal(0, w.Sink.Events.OfType<BuildingUpsertEvent>().Count(), "no upsert per segment");
        var lineEv = w.Sink.Events.OfType<BuildingsPlacedEvent>().ToList();
        Assert.True(lineEv.Count == 1 && lineEv[0].Buildings.Count == 6 && lineEv[0].ByNetId == Me, "one line event with the six segments");
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new EventMsg(lineEv[0])), out var lineMsg, out string lineErr) && ((EventMsg)lineMsg).Event is BuildingsPlacedEvent { Buildings.Count: 6 }, $"line event decodes: {lineErr}");
        var lineMirror = new ClientMirror(new WorldChanges(1), new PileStore(), new Inventory(8), 2, _ => { });
        lineMirror.Deliver(((EventMsg)lineMsg).Event);
        Assert.Equal(6, lineMirror.Buildings.All.Count(b => b.Def == DefenseRules.Palisade), "a mirror gets the six segments");
        // From the stockpile, over existing segments (skipped), vertical.
        w.A.Village.Add(Team, "item.wood", 80);
        w.A.Handle(Me, new PlaceWallCommand(DefenseRules.Palisade, 0, 20, 9, 20));
        Assert.Equal(4, placed, "only the free cells");
        w.A.Handle(Me, new PlaceWallCommand(DefenseRules.Palisade, -3, 10, -3, 19));
        Assert.True(w.A.Buildings.All.Count(b => b.Def == DefenseRules.Palisade && b.X == -3 && b.Rotation == 1) == 10, "vertical line");
        // Too far: nothing.
        w.A.Handle(Me, new PlaceWallCommand(DefenseRules.Palisade, 200, 0, 205, 0));
        Assert.Equal(0, placed, "too far");
        // A gate over three segments replaces them; the segments are refunded.
        int wood = w.A.Village.Count(Team, "item.wood") + w.Inv.Count("item.wood");
        w.A.UpdatePosition(Me, 4.5, 18, false);
        w.A.Handle(Me, new PlaceBuildingCommand(DefenseRules.Gate, 3, 20, 0));
        var gate = w.A.Buildings.All.SingleOrDefault(b => b.Def == DefenseRules.Gate);
        Assert.True(gate != null, "gate placed over the wall");
        Assert.False(w.A.Buildings.All.Any(b => b.Def == DefenseRules.Palisade && b.Z == 20 && b.X >= 3 && b.X <= 5), "segments under the gate gone");
        Assert.Equal(10, w.A.Buildings.All.Count(b => b.Def == DefenseRules.Palisade && b.Z == 20) + 3, "the rest of the wall stays");
        int wood2 = w.A.Village.Count(Team, "item.wood") + w.Inv.Count("item.wood");
        Assert.Equal(wood - 20 + 3 * 4, wood2, "gate paid, segments refunded");
        // A palisade cannot go over a gate.
        w.A.Handle(Me, new PlaceWallCommand(DefenseRules.Palisade, 3, 20, 5, 20));
        Assert.Equal(0, placed, "no palisade over the gate");
    }

    static void WallCost()
    {
        const string fence = "building.wattle_fence", sticks = "item.sticks";
        int per = BuildingDatabase.Get(fence).Cost.Single(c => c.Item == sticks).Amount;
        Assert.Equal(3, per, "3 per metre");
        // Nothing anywhere: no segment.
        var w = Setup();
        int placed = -1;
        w.A.WallPlaced += (_, n) => placed = n;
        w.A.Handle(Me, new PlaceWallCommand(fence, 0, 20, 9, 20));
        Assert.Equal(0, placed, "nothing without sticks");
        Assert.Equal(0, w.Sink.Events.OfType<CostPaidEvent>().Count(), "nothing paid");
        // The store pays first, the backpack the rest; one event for the whole line.
        w.A.Village.Add(Team, sticks, 7);
        w.Inv.Add(sticks, 5);
        w.A.Handle(Me, new PlaceWallCommand(fence, 0, 20, 2, 20));
        Assert.Equal(3, placed, "three segments");
        var paid = w.Sink.Events.OfType<CostPaidEvent>().Single().Parts.Single();
        Assert.True(paid is { Item: sticks, Amount: 9, FromStock: 7, FromPack: 2 }, $"7 from the store, 2 from the backpack: {paid}");
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new EventMsg(new CostPaidEvent(new List<PayPart> { paid }))), out var msg, out string err)
                    && ((EventMsg)msg).Event is CostPaidEvent { Parts.Count: 1 } back && back.Parts[0] == paid, $"the event decodes: {err}");
        // Many lines in one tick, also over each other: exactly the built segments are paid, never more than there is.
        var q = Setup();
        q.A.Village.Add(Team, sticks, 50);
        q.Inv.Add(sticks, 13);
        for (int i = 0; i < 12; i++) q.A.Handle(Me, new PlaceWallCommand(fence, -4, 8 + i / 2, 5, 8 + i / 2));
        int built = q.A.Buildings.All.Count(b => b.Def == fence);
        int left = q.A.Village.Count(Team, sticks) + q.Inv.Count(sticks);
        Assert.Equal(21, built, "63 sticks: 21 segments");
        Assert.Equal(63, built * per + left, "every segment paid");
        Assert.Equal(63, q.Sink.Events.OfType<CostPaidEvent>().Sum(e => e.Parts.Sum(p => p.FromStock + p.FromPack)), "the events add up");
        // Texts of the build menu.
        var from = BuildRules.Purse(q.Inv, new Dictionary<string, int> { [sticks] = 75 });
        string name = ItemDatabase.NameOf(sticks);
        Assert.Equal($"3 {name} je Meter · aus Lager: 75 · Rucksack: 0", PayRules.SourceText(BuildingDatabase.Get(fence).Cost, from, "Meter"), "source line");
        Assert.Equal($"75 {name} aus dem Lager, 15 {name} aus dem Rucksack", PayRules.PaidText(BuildingDatabase.Get(fence).Cost, from, 30), "line text");
    }

    static void NavBlocking()
    {
        LoadData();
        var store = new BuildingStore();
        // A wall x = 10, z ∈ [-20, 21) with a gate (rotated, 1×3) at z ∈ [-1, 2).
        for (int z = -20; z <= 20; z++)
            if (z < -1 || z > 1) store.Add(new Building { Def = DefenseRules.Palisade, X = 10, Z = z, Rotation = 1 });
        store.Add(new Building { Def = DefenseRules.Gate, X = 10, Z = -1, Rotation = 1 });
        var gate = store.All.Single(b => b.Def == DefenseRules.Gate).GetFootprint();
        Assert.True(gate.X0 == 10 && gate.X1 == 11 && gate.Z0 == -1 && gate.Z1 == 2, $"gate footprint {gate.X0},{gate.Z0}..{gate.X1},{gate.Z1}");
        var friend = NavSearch.Run(Nav(store, true), 6, 0.5, 1f, 0, false, 16, 0.5);
        Assert.Equal(NavStatus.Found, friend.Status, "own side: found");
        Assert.True(friend.Length < 10.5, $"own side: straight through the gate ({friend.Length:0.0} m)");
        var foe = NavSearch.Run(Nav(store, false), 6, 0.5, 1f, 0, false, 16, 0.5);
        Assert.True(foe.Status != NavStatus.Found || foe.Length > 40, $"enemy: no way through ({foe.Status}, {foe.Length:0.0} m)");
        var wall = NavSearch.Run(Nav(store, true), 6, 10.5, 1f, 0, false, 16, 10.5);
        Assert.True(wall.Status != NavStatus.Found || wall.Length > 15, "own side: not through the palisade");
    }

    static void Enclosure()
    {
        var w = Setup();
        var gate = Ring(w);
        var e = w.A.EnclosureOf(w.Tc);
        Assert.True(e.Enclosed, "ring with a gate: enclosed");
        Assert.True(e.Contains(2, 2) && e.Contains(-9, 13) && !e.Contains(30, 2) && !e.Contains(2, -12), "inside and outside");
        var bandit = w.A.Units.Get(w.A.SpawnEnemy(CombatRules.Bandit, 2, -30, 2, -30));
        Assert.True(w.A.BehindWalls(bandit, 2, 6), "a worker inside is behind walls");
        Assert.False(w.A.BehindWalls(bandit, 20, -30), "a worker outside is not");
        // A gap makes it open.
        var w2 = Setup();
        Ring(w2, gate: true, gap: true);
        Assert.False(w2.A.EnclosureOf(w2.Tc).Enclosed, "a gap: open");
        // Without the gate: open too (the gate counts as wall for enemies only while it stands).
        w.A.Buildings.Remove(gate.Id);
        Assert.False(w.A.EnclosureOf(w.Tc).Enclosed, "the gate gone: open");
        w.A.Buildings.Add(gate);
        // A worker inside walks out through the gate.
        long id = w.A.SpawnWorker(Team, 2, 8);
        var u = w.A.Units.Get(id);
        w.A.Handle(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Move, 2.5, -20));
        bool crossedAtGate = true;
        double lastZ = u.Z;
        Run(w, 40, () =>
        {
            if (lastZ > -10.5 && u.Z <= -10.5 && (u.X < 1 || u.X > 4)) crossedAtGate = false;
            lastZ = u.Z;
            return u.Z < -18;
        });
        Assert.True(u.Z < -18, $"the worker got out ({u.X:0.0}, {u.Z:0.0})");
        Assert.True(crossedAtGate, "through the gate");
    }

    static void Tower()
    {
        var w = Setup(px: -150, pz: 0);
        var tower = Add(w, DefenseRules.Watchtower, 6, 6); // centre (7, 7)
        long worker = w.A.SpawnSoldier(Team, MilitaryRules.Archer, 3, 6).Id; // 0.34: only Bogenschützen garrison towers
        w.A.CommandTroops(Me, new TroopCommand(new List<long> { worker }, "garrison", Target: tower.Id));
        Run(w, 30, () => w.A.GarrisonOf(tower.Id) == 1);
        Assert.Equal(1, w.A.GarrisonOf(tower.Id), "an archer mans the tower");
        Assert.Equal(UnitActivity.Inside, w.A.Units.Get(worker).Activity, "the archer is inside");
        Run(w, 0.5);
        Assert.Equal(1, w.A.Buildings.Get(tower.Id).Garrison, "garrison synced on the building");
        Assert.True(w.Sink.Events.OfType<BuildingUpsertEvent>().Any(e => e.Building.Id == tower.Id && e.Building.Garrison == 1), "garrison sent");
        // An enemy 30 m away: no shot; 15 m away: shot until dead.
        long far = w.A.SpawnEnemy(CombatRules.Wolf, 37, 7, 37, 7);
        Run(w, 3);
        Assert.False(w.Sink.Events.OfType<ArrowEvent>().Any(), "out of range: no arrow");
        w.A.Units.Get(far).X = 200; // gone from the test
        long near = w.A.SpawnEnemy(CombatRules.Wolf, 22, 7, 22, 7);
        var wolf = w.A.Units.Get(near);
        Run(w, 2, () => w.Sink.Events.OfType<ArrowEvent>().Any());
        var arrow = w.Sink.Events.OfType<ArrowEvent>().FirstOrDefault();
        Assert.True(arrow != null && arrow.Tower == tower.Id && arrow.Target == near, "arrow at the near wolf");
        Run(w, ProjectileRules.MaxFlight + 0.1); // 0.36: the damage comes when the arrow arrives
        Assert.True(wolf.Damage >= BuildingDatabase.Get(DefenseRules.Watchtower).Defense.Damage - 1e-3 || w.A.Units.Get(near) == null, "arrow damage");
        Assert.True(w.Sink.Events.OfType<CombatHitEvent>().Any(h => h.Target == near && h.By == worker), "hit by the archer");
        // Shoots on while the wolf is in range (a hurt wolf may run off beyond it).
        Run(w, 30, () => w.A.Units.Get(near) == null || w.Sink.Events.OfType<ArrowEvent>().Count() >= 3);
        Run(w, ProjectileRules.MaxFlight + 0.1); // 0.36: the last arrow arrives
        Assert.True(w.A.Units.Get(near) == null || w.Sink.Events.OfType<ArrowEvent>().Count() >= 3, $"the tower shoots on ({w.Sink.Events.OfType<ArrowEvent>().Count()} arrows)");
        Assert.True(w.A.Units.Get(near) == null || wolf.Damage >= 2.5f * BuildingDatabase.Get(DefenseRules.Watchtower).Defense.Damage, "every arrow hurts");
        // Far from every player: no arrow events, the damage still comes.
        var w2 = Setup(px: -900, pz: 0);
        var t2 = Add(w2, DefenseRules.Watchtower, 6, 6);
        long a2 = w2.A.SpawnSoldier(Team, MilitaryRules.Archer, 3, 6).Id; // 0.34
        w2.A.CommandTroops(Me, new TroopCommand(new List<long> { a2 }, "garrison", Target: t2.Id));
        Run(w2, 30, () => w2.A.GarrisonOf(t2.Id) == 1);
        long id2 = w2.A.SpawnEnemy(CombatRules.Wolf, 20, 7, 20, 7);
        Run(w2, 4);
        var wolf2 = w2.A.Units.Get(id2);
        Assert.True(wolf2 == null || wolf2.Damage > 0, "far: damage dealt");
        Assert.False(w2.Sink.Events.OfType<ArrowEvent>().Any(), "far: no arrow events");
        // An unmanned tower does nothing.
        var w3 = Setup(px: -150, pz: 0);
        Add(w3, DefenseRules.Watchtower, 6, 6);
        long id3 = w3.A.SpawnEnemy(CombatRules.Wolf, 15, 7, 15, 7);
        Run(w3, 3);
        Assert.False(w3.Sink.Events.OfType<ArrowEvent>().Any(), "empty tower: no arrows");
        Assert.True(w3.A.Units.Get(id3) == null || w3.A.Units.Get(id3).Damage == 0 || w3.Sink.Events.OfType<CombatHitEvent>().All(h => h.Target != id3 || h.ByNet != 0 || h.By != 0), "empty tower: no damage");
    }

    static void AlarmTowers()
    {
        var w = Setup(px: -150, pz: 0);
        var tower = Add(w, DefenseRules.Watchtower, 6, 6);
        var ids = Enumerable.Range(0, 3).Select(i => w.A.SpawnWorker(Team, 10 + i, -5)).ToList();
        var archers = Enumerable.Range(0, 2).Select(i => w.A.SpawnSoldier(Team, MilitaryRules.Archer, 12 + i, 0).Id).ToList(); // 0.34: only Bogenschützen garrison towers
        Run(w, 1);
        Assert.Equal(0, w.A.GarrisonOf(tower.Id), "jobs off: nobody in the tower");
        w.A.Handle(Me, new AlarmCommand(true));
        var guards = archers.Where(i => w.A.Units.Get(i).Order == UnitOrder.Work && w.A.Units.Get(i).Target == tower.Id).ToList();
        Assert.Equal(1, guards.Count, "one archer to the tower (one slot)");
        Assert.Equal(3, ids.Count(i => w.A.Units.Get(i).Order == UnitOrder.Flee), "the workers shelter (0.34: none climbs a tower)");
        Run(w, 30, () => w.A.GarrisonOf(tower.Id) == 1);
        Assert.Equal(1, w.A.GarrisonOf(tower.Id), "the guard climbed in");
        w.A.Handle(Me, new AlarmCommand(false));
        Assert.True(w.A.Units.Get(guards[0]).Order != UnitOrder.Work, "all-clear: the guard leaves the tower");
        Run(w, 1);
        Assert.Equal(0, w.A.GarrisonOf(tower.Id), "tower empty");
    }

    static void HitPoints()
    {
        var w = Setup();
        var pal = Add(w, DefenseRules.Palisade, 10, 20);
        Assert.True(w.A.HurtBuilding(pal, 50, 0) == false && Math.Abs(pal.Damage - 50) < 1e-3, "50 damage");
        Assert.True(DefenseRules.NeedsRepair(pal) && Math.Abs(DefenseRules.Fraction(pal) - 0.75f) < 1e-3, "needs repair, 75 %");
        Assert.True(w.Sink.Events.OfType<BuildingHitEvent>().Any(e => e.Building == pal.Id && !e.Destroyed), "hit sent");
        Run(w, 0.5);
        Assert.True(w.Sink.Events.OfType<BuildingUpsertEvent>().Any(e => e.Building.Id == pal.Id && Math.Abs(e.Building.Damage - 50) < 1e-3), "damage synced");
        Assert.True(w.A.HurtBuilding(pal, 500, 0), "destroyed");
        Assert.True(w.A.Buildings.Get(pal.Id) == null, "removed");
        Assert.True(w.Sink.Events.OfType<BuildingRemovedEvent>().Any(e => e.Id == pal.Id), "removal sent");
        Assert.True(w.Sink.Events.OfType<BuildingHitEvent>().Any(e => e.Building == pal.Id && e.Destroyed), "destroyed hit sent");
        Assert.True(w.Sink.Events.OfType<NoticeEvent>().Any(n => n.Text == string.Format(DefenseRules.TextDestroyed, BuildingDatabase.Get(DefenseRules.Palisade).Name)), "notice");
        // Only the town centre is never destroyed (other buildings: RuinTests).
        Assert.False(w.A.HurtBuilding(w.Tc, 1e6f, 0), "town centre not destroyed");
        Assert.True(w.A.Buildings.Get(w.Tc.Id) != null && Math.Abs(DefenseRules.Health(w.Tc) - 1f) < 1e-3, "town centre at 1 hit point");
        var house = Add(w, "building.house", 20, 0);
        w.A.HurtBuilding(house, 1e6f, 0);
        Assert.True(w.A.Buildings.Get(house.Id) == null && w.A.Buildings.Ruins.All.Count == 1, "a house falls and leaves a ruin");
        // Debug damage needs debug commands; a negative amount heals.
        var gate = Add(w, DefenseRules.Gate, 10, 25);
        w.A.Handle(Me, new DebugDamageBuildingCommand(gate.Id, 100));
        Assert.Equal(0f, gate.Damage, "debug damage needs debug commands");
        w.A.AllowDebugCommands = true;
        w.A.Handle(Me, new DebugDamageBuildingCommand(gate.Id, 100));
        Assert.Equal(100f, gate.Damage, "debug damage");
        w.A.Handle(Me, new DebugDamageBuildingCommand(gate.Id, -40));
        Assert.Equal(60f, gate.Damage, "debug heal");
    }

    static void Repair()
    {
        var w = Setup(px: -150, pz: 0);
        var gate = Add(w, DefenseRules.Gate, 6, 10);
        w.A.HurtBuilding(gate, 300, 0);
        w.A.Village.Add(Team, "item.wood", 20);
        long worker = w.A.SpawnWorker(Team, 4, 7);
        // Builder priority off: nobody repairs.
        Run(w, 3);
        Assert.Equal(300f, gate.Damage, "jobs off: no repair");
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["build"] = 3 });
        Run(w, 60, () => gate.Damage == 0);
        Assert.Equal(0f, gate.Damage, "the worker repaired the gate");
        // 300 of 400 hit points: half of 75 % of 20 wood (0.39) = 7.5: 7 whole items (the rest is owed).
        int used = 20 - w.A.Village.Count(Team, "item.wood");
        Assert.True(used == 7 || used == 8, $"material share paid ({used} wood)");
        // No material: nothing happens.
        w.A.Village.Take(Team, "item.wood", w.A.Village.Count(Team, "item.wood"));
        w.A.HurtBuilding(gate, 200, 0);
        Assert.Equal(-1, w.A.RepairWork(gate, 10), "no wood: no repair");
        Assert.Equal(200f, gate.Damage, "still damaged");
        Assert.True(w.Sink.Events.OfType<NoticeEvent>().Any(n => n.Text.StartsWith(string.Format(DefenseRules.TextRepairMissing, ItemDatabase.NameOf("item.wood")))), "notice");
        // The hero repairs next to it.
        var w2 = Setup(px: 7.5, pz: 9);
        var g2 = Add(w2, DefenseRules.Gate, 6, 10);
        w2.A.HurtBuilding(g2, 100, 0);
        w2.A.Village.Add(Team, "item.wood", 10);
        for (int i = 0; i < 6; i++)
        {
            w2.Changes.Now += VillageRules.HeroCycle;
            w2.A.Handle(Me, new HeroBuildCommand(g2.Id));
        }
        Assert.True(g2.Damage < 100f, $"the hero repaired ({g2.Damage:0})");
    }

    static void Siege()
    {
        var w = Setup(px: 2, pz: 6);
        var gate = Ring(w);
        w.A.AllowDebugCommands = true;
        w.A.Handle(Me, new DebugRaidCommand(2.5, -32, 3));
        var bandits = w.A.Units.All.Where(u => u.Kind == CombatRules.Bandit).Select(u => u.Id).ToList();
        Assert.Equal(3, bandits.Count, "three bandits");
        var e = w.A.EnclosureOf(w.Tc);
        bool inside = false;
        Run(w, 90, () =>
        {
            foreach (long id in bandits)
                if (w.A.Units.Get(id) is { } u && e.Contains(u.X, u.Z)) inside = true;
            return w.Sink.Events.OfType<BuildingHitEvent>().Count() >= 3;
        });
        var hits = w.Sink.Events.OfType<BuildingHitEvent>().ToList();
        Assert.True(hits.Count > 0, "the bandits attack the defence");
        Assert.True(hits.All(h => h.Building != w.Tc.Id), "not the town centre");
        Assert.True(hits.All(h => DefenseRules.Destructible(BuildingDatabase.Get((w.A.Buildings.Get(h.Building) ?? gate).Def))), "walls or the gate");
        Assert.True(hits.Any(h => h.Building == gate.Id), "the gate (nearest)");
        Assert.False(inside, "no bandit got inside");
        Assert.False(w.Sink.Events.OfType<CombatHitEvent>().Any(h => h.TargetNet == Me), "the hero behind walls is not attacked");
        Assert.True(w.Sink.Events.OfType<NoticeEvent>().Any(n => n.Text == DefenseRules.TextWallHit), "notice");
        // The gate falls: the bandits get in (the ring is open).
        w.A.HurtBuilding(gate, 1e6f, 0);
        Assert.False(w.A.EnclosureOf(w.Tc).Enclosed, "open after the gate fell");
    }

    static void PlayerHealth()
    {
        var w = Setup(px: 50, pz: 0);
        w.A.AddPlayer(7, new Inventory(8), 60, 0);
        Run(w, 1);
        Assert.False(w.Sink.Events.OfType<PlayerHealthEvent>().Any(), "full health: nothing sent");
        var v = w.A.VitalsOf(Me);
        v.Set(v.Food, v.Water, 80);
        Run(w, 0.3);
        var e = w.Sink.Sent.Where(s => s.E is PlayerHealthEvent).ToList();
        Assert.True(e.Count == 1 && e[0].To == 0 && ((PlayerHealthEvent)e[0].E).NetId == Me && Math.Abs(((PlayerHealthEvent)e[0].E).Health - 80) < 1.5, "one broadcast with the new health");
        v.Set(v.Food, v.Water, v.Health + 0.4f);
        Run(w, 1);
        Assert.Equal(1, w.Sink.Events.OfType<PlayerHealthEvent>().Count(), "less than a point: nothing");
        // A wolf bite: sent within a quarter second.
        long wolf = w.A.SpawnEnemy(CombatRules.Wolf, 51, 0, 51, 0);
        Run(w, 10, () => w.Sink.Events.OfType<CombatHitEvent>().Any(h => h.TargetNet == Me));
        Run(w, 0.3);
        float now = w.A.VitalsOf(Me).Health;
        var last = w.Sink.Events.OfType<PlayerHealthEvent>().Last(h => h.NetId == Me);
        Assert.True(Math.Abs(last.Health - now) < 1.01f && now < 80, $"bite sent ({last.Health:0.0} vs {now:0.0})");
        Assert.False(w.Sink.Events.OfType<PlayerHealthEvent>().Any(h => h.NetId == 7), "the other hero is unhurt");
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new EventMsg(new PlayerHealthEvent(3, 42.5f))), out var m, out string err), err);
        Assert.True(((PlayerHealthEvent)((EventMsg)m).Event).Health == 42.5f, "codec");
        w.A.Units.Remove(wolf);
    }

    static void Saves()
    {
        LoadData();
        var store = new BuildingStore();
        var b = store.Add(new Building { Def = DefenseRules.Watchtower, X = 3, Z = 4, Team = Team, Damage = 42.5f, Garrison = 1 });
        var p = store.Add(new Building { Def = DefenseRules.Palisade, X = 9, Z = 4, Team = Team });
        string folder = Program.NewTempFolder("defense_buildings");
        store.Save(folder);
        var back = new BuildingStore();
        back.Load(folder);
        Assert.True(Math.Abs(back.Get(b.Id).Damage - 42.5f) < 1e-4 && back.Get(b.Id).Garrison == 1, "damage and garrison saved");
        Assert.Equal(0f, back.Get(p.Id).Damage, "unhurt");
        string json = JsonSerializer.Serialize(p, GameJson.Write);
        Assert.False(json.Contains("damage") || json.Contains("garrison"), "unhurt buildings cost nothing: " + json);
        var old = JsonSerializer.Deserialize<Building>("{\"id\":5,\"def\":\"building.house\",\"x\":1,\"z\":2}", GameJson.Read);
        Assert.True(old.Damage == 0 && old.Garrison == 0 && DefenseRules.Fraction(old) == 1f, "old buildings are unhurt");
        var clone = b.Clone();
        Assert.True(clone.Damage == b.Damage && clone.Garrison == b.Garrison, "clone");
        // Snapshot and codecs.
        var w = Setup();
        var gate = Add(w, DefenseRules.Gate, 10, 20);
        w.A.HurtBuilding(gate, 77, 0);
        var mirror = new ClientMirror(new WorldChanges(Seed), new PileStore(), new Inventory(8), 2, _ => { });
        mirror.ApplySnapshot(w.A.Snapshot());
        Assert.True(Math.Abs(mirror.Buildings.Get(gate.Id).Damage - 77) < 1e-3, "snapshot carries damage");
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new CommandMsg(new PlaceWallCommand(DefenseRules.Palisade, 1, 2, 3, 4))), out var cm, out string err), err);
        var wc = (PlaceWallCommand)((CommandMsg)cm).Command;
        Assert.True(wc.Def == DefenseRules.Palisade && wc.X0 == 1 && wc.Z1 == 4, "wall command codec");
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new EventMsg(new ArrowEvent(5, 6, 7.5, 8.5))), out var am, out err), err);
        Assert.True(((ArrowEvent)((EventMsg)am).Event).ToX == 7.5, "arrow codec");
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new EventMsg(new BuildingHitEvent(5, 6, 7f, true, 1, 2))), out var hm, out err), err);
        Assert.True(((BuildingHitEvent)((EventMsg)hm).Event).Destroyed, "hit codec");
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new CommandMsg(new DebugRaidCommand(1, 2, 3))), out _, out err), err);
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new CommandMsg(new DebugDamageBuildingCommand(1, 2))), out _, out err), err);
    }
}
