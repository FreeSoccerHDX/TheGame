using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.14 enemies and combat: data, hero hits (reach, rate, loot), enemy AI (aggro, leash, peaceful), workers
/// (defend, flee, alarm, death), the hero's defeat, spawn rules and caps, saves and the event range.</summary>
public static class CombatTests
{
    const int Seed = 4242;
    const int Me = NetConst.HostNetId;
    const int Far = 7;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("combat: enemies.json loads (kinds, spawn, modes); the world option parses (old worlds = peaceful)", Data);
        add("combat: the hero's weapon (club > axe > fists), reach and rate checked by the authority, loot pile at death", HeroHits);
        add("combat: wolves notice by the aggro radius, chase, bite, and give up at the leash (home, healed)", AggroLeash);
        add("combat: 0.52.1 an enemy that cannot move on keeps its wounds; no healing while it is shot at", StuckKeepsWounds);
        add("combat: peaceful wolves run away and never bite", Peaceful);
        add("combat: an attacked worker runs away (0.36: no longer fights back); right-click orders attack", WorkerDefends);
        add("combat: a hurt worker flees to the town centre, heals there faster and goes back to work", WorkerFlees);
        add("combat: alarm gathers all workers at the town centre, all-clear sends them back", Alarm);
        add("combat: a dead worker drops its load and lowers the population", WorkerDies);
        add("combat: a defeated hero drops his goods, keeps tools and stands again at the town centre", HeroDefeated);
        add("combat: spawn rules (water, buildings, grace), caps per region and mode, wolf packs in forests, camps, despawn", Spawning);
        add("combat: units.json and the snapshot keep kind, damage and home; old units load unhurt", Saves);
        add("combat: hit events reach only players near the fight; debug spawn needs debug commands", EventRange);
        add("combat 0.32: an enemy's blow lands when its swing hits (wind-up), not when it starts; it misses a target that stepped away or a dead attacker", StrikeTiming);
    }

    // ---------------------------------------------------------------- fixtures

    sealed class FakeNodes : INodeLookup
    {
        public readonly Dictionary<ResourceId, NodeFacts> Map = new();
        public bool TryGet(ResourceId id, out NodeFacts facts) => Map.TryGetValue(id, out facts);
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) =>
            Map.Where(kv => Math.Abs(kv.Value.X - x) <= radius + 1 && Math.Abs(kv.Value.Z - z) <= radius + 1
                            && Math.Sqrt((kv.Value.X - x) * (kv.Value.X - x) + (kv.Value.Z - z) * (kv.Value.Z - z)) <= radius + kv.Value.ReachRadius)
               .Select(kv => (kv.Key, kv.Value)).ToList();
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
        public PileStore Piles;
        public FakeNodes Nodes;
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

    static World Setup(double px = 0, double pz = 0, bool townCentre = true, EnemyMode mode = EnemyMode.Normal)
    {
        LoadData();
        var w = new World { Changes = new WorldChanges(Seed) { Now = 5000 }, Piles = new PileStore(), Nodes = new FakeNodes(), Sink = new NetSink(), Inv = new Inventory(8) };
        w.A = new GameAuthority(w.Changes, w.Piles, w.Nodes) { Sink = w.Sink, Events = new EventBus(), EnemyMode = mode, EnemySpawning = false };
        w.A.Village = new VillageStore();
        w.A.AddPlayer(Me, w.Inv, px, pz);
        if (townCentre) w.Tc = w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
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

    static double Dist(double ax, double az, double bx, double bz) => Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

    static List<CombatHitEvent> Hits(World w) => w.Sink.Events.OfType<CombatHitEvent>().ToList();

    // ---------------------------------------------------------------- tests

    static void Data()
    {
        LoadData();
        Assert.True(EnemyDatabase.Warnings.Count == 0, "no warnings: " + string.Join("; ", EnemyDatabase.Warnings));
        var wolf = EnemyDatabase.Get(CombatRules.Wolf);
        var bandit = EnemyDatabase.Get(CombatRules.Bandit);
        Assert.True(wolf != null && bandit != null, "wolf and bandit");
        Assert.True(wolf.Health > 0 && wolf.Damage > 0 && wolf.Leash > wolf.AggroNight && wolf.AggroNight >= wolf.AggroDay, "wolf numbers");
        Assert.Equal("Wölfe", wolf.Plural, "German plural");
        Assert.True(wolf.Loot.Any(l => l.Item == "item.hide") && wolf.Loot.Any(l => l.Item == "item.venison"), "wolf loot: meat and hide");
        foreach (var k in new[] { wolf, bandit })
        foreach (var l in k.Loot)
            Assert.True(ItemDatabase.Get(l.Item) != null, $"loot item {l.Item} exists");
        Assert.True(EnemyDatabase.Mode(EnemyMode.Strong).Damage > 1 && EnemyDatabase.Mode(EnemyMode.Peaceful).BanditCamps == 0, "modes");
        Assert.Equal(EnemyMode.Peaceful, EnemyModes.Parse(null), "old world: peaceful");
        Assert.Equal(EnemyMode.Peaceful, EnemyModes.Parse(""), "empty: peaceful");
        Assert.Equal(EnemyMode.Off, EnemyModes.Parse("off"), "off");
        Assert.Equal(EnemyMode.Strong, EnemyModes.Parse("Strong"), "strong");
        Assert.Equal(EnemyMode.Normal, EnemyModes.Parse("???"), "unknown text: normal");
        foreach (var m in EnemyModes.All) Assert.Equal(m, EnemyModes.Parse(EnemyModes.Key(m)), $"key round trip {m}");
        Assert.Equal("Friedlich", EnemyModes.Label(EnemyMode.Peaceful), "label");
        foreach (string id in new[] { "item.wood_club", "item.stone_spear", "item.spear", "item.hide" })
            Assert.True(ItemDatabase.Get(id) != null, $"{id} exists");
        Assert.True(ItemDatabase.Get("item.spear").Damage > ItemDatabase.Get("item.stone_spear").Damage
                    && ItemDatabase.Get("item.stone_spear").Damage > ItemDatabase.Get("item.wood_club").Damage, "weapons get better");
        EnemyDatabase.LoadFromJson("{ \"kinds\": [ { \"id\": \"wolf\", \"health\": 99 } ] }");
        Assert.True(EnemyDatabase.Get("wolf").Health == 99 && EnemyDatabase.Get("bandit") != null, "partial data keeps the defaults");
        EnemyDatabase.Reset();
        Assert.True(EnemyDatabase.Get("wolf").Health > 0 && EnemyDatabase.Spawn.IntervalSeconds > 0, "built-in defaults");
    }

    static void HeroHits()
    {
        var w = Setup(px: 50, pz: 0);
        Assert.Equal(CombatRules.FistDamage, CombatRules.HeroWeapon(w.Inv).Damage, "fists");
        w.Inv.Add("item.stone_axe", 1);
        Assert.Equal(CombatRules.FistDamage, CombatRules.HeroWeapon(w.Inv).Damage, "0.34: a tool in the bag does not count");
        w.Inv.AutoEquip();
        var axe = CombatRules.HeroWeapon(w.Inv);
        Assert.True(axe.Tool == "axe" && axe.Slot == GearRules.Axe, "axe slot beats fists");
        Assert.Near(CombatRules.AxeDamage * GearRules.ToolAsWeaponFactor, axe.Damage, 1e-3, "a tool hits weaker");
        w.Inv.Add("item.wood_club", 1);
        w.Inv.AutoEquip();
        var club = CombatRules.HeroWeapon(w.Inv);
        Assert.True(club.Item == "item.wood_club" && club.Tool == "club" && club.Damage == ItemDatabase.Get("item.wood_club").Damage, "club beats the axe");
        long id = w.A.SpawnEnemy(CombatRules.Wolf, 52, 0, 52, 0);
        var wolf = w.A.Units.Get(id);
        Assert.True(wolf != null && CombatRules.IsHostile(wolf) && wolf.Order == UnitOrder.Roam && wolf.Team == CombatRules.HostileTeam, "wolf spawned");
        Assert.True(w.Sink.Events.OfType<UnitUpsertEvent>().Any(e => e.Unit.Id == id), "spawn sent");
        // Out of reach: nothing.
        wolf.X = 56;
        w.A.Handle(Me, new HitEnemyCommand(id));
        Assert.Equal(0, Hits(w).Count, "out of reach: no hit");
        wolf.X = 52;
        w.A.Handle(Me, new HitEnemyCommand(id));
        Assert.Equal(1, Hits(w).Count, "in reach: hit");
        Assert.Near(club.Damage, wolf.Damage, 1e-4, "club damage taken");
        // Rate: a second hit at once is ignored.
        w.A.Handle(Me, new HitEnemyCommand(id));
        Assert.Equal(1, Hits(w).Count, "too fast: ignored");
        int wear0 = w.Inv.Gear(GearRules.Weapon).Wear;
        int killed = 0;
        w.A.UnitKilled += (u, byU, byN) => killed += u.Id == id && byN == Me ? 1 : 0;
        for (int i = 0; i < 10 && w.A.Units.Get(id) != null; i++)
        {
            w.Changes.Now += 1.0;
            wolf.X = 52; // 0.49: each blow pushes it back a little; without ticks it does not close in again by itself
            w.A.Handle(Me, new HitEnemyCommand(id));
        }
        Assert.True(w.A.Units.Get(id) == null && killed == 1, "the wolf died");
        int needed = (int)Math.Ceiling(CombatRules.MaxHealth(wolf) / club.Damage);
        Assert.Equal(needed, Hits(w).Count, "hits until death");
        Assert.True(Hits(w).Last().Killed && Hits(w).Last().ByNet == Me, "last hit kills");
        Assert.True(w.Inv.Gear(GearRules.Weapon).Wear > wear0 || w.Inv.Gear(GearRules.Weapon).IsEmpty, "the club wears");
        Assert.True(w.Sink.Events.OfType<UnitRemovedEvent>().Any(e => e.Id == id), "removal sent");
        var pile = w.Piles.All.FirstOrDefault(p => Dist(p.X, p.Z, 52, 0) < 2);
        Assert.True(pile != null && pile.Items.Any(s => s.Item == "item.hide") && pile.Items.Any(s => s.Item == "item.venison"), "loot pile with hide and meat");
        Assert.True(w.Sink.Events.OfType<PileUpsertEvent>().Any(), "pile sent");
        // Hitting something that is no enemy does nothing.
        long worker = w.A.SpawnWorker(Team, 51, 0);
        w.Changes.Now += 1;
        w.A.Handle(Me, new HitEnemyCommand(worker));
        Assert.Equal(0f, w.A.Units.Get(worker).Damage, "workers cannot be hit by the hero");
    }

    static void StuckKeepsWounds()
    {
        // No way home (water all round): the wounds stay.
        var w = Setup(px: 120, pz: 0, townCentre: false);
        long id = w.A.SpawnEnemy(CombatRules.Wolf, 100, 0, 100, 0);
        var wolf = w.A.Units.Get(id);
        (wolf.X, wolf.Z) = (126, 0);
        w.A.GroundAt = (x, z) => Dist(x, z, 126, 0) < 4 ? 2f : -6f;
        Run(w, 3, () => Hits(w).Count > 0);
        wolf.Damage = 10;
        w.A.UpdatePosition(Me, 100 + EnemyDatabase.Get(CombatRules.Wolf).Leash + 15, 0, false);
        Run(w, 4);
        Assert.True(Dist(wolf.X, wolf.Z, 100, 0) > 10, $"not home ({wolf.X:0.0}, {wolf.Z:0.0})");
        Assert.True(wolf.Damage >= 9, $"cannot move on: no healing (damage {wolf.Damage:0.0})");

        // At home, shot at by a hero it cannot reach: it gives up the chase, but stays wounded.
        w = Setup(px: 106, pz: 0, townCentre: false);
        id = w.A.SpawnEnemy(CombatRules.Wolf, 100, 0, 100, 0);
        wolf = w.A.Units.Get(id);
        w.A.GroundAt = (x, z) => x is > 102.5 and < 104.5 ? -6f : 2f;
        float least = float.MaxValue;
        w.A.HurtForTest(id, 10);
        Run(w, 4, () => { least = Math.Min(least, wolf.Damage); return false; });
        Assert.True(least >= 9, $"hit a moment ago: no healing at home (damage {least:0.0})");
        w.A.UpdatePosition(Me, 300, 0, false);
        Run(w, 40, () => wolf.Damage == 0);
        Assert.Equal(0f, wolf.Damage, "left alone at home: healed later");
    }

    static void AggroLeash()
    {
        var w = Setup(px: 120, pz: 0, townCentre: false);
        long id = w.A.SpawnEnemy(CombatRules.Wolf, 100, 0, 100, 0);
        var wolf = w.A.Units.Get(id);
        var kind = EnemyDatabase.Get(CombatRules.Wolf);
        // 20 m away by day (aggro 9): ignores the hero.
        Run(w, 4);
        Assert.Equal(0, Hits(w).Count, "far: no attack");
        Assert.True(Dist(wolf.X, wolf.Z, 120, 0) > kind.AggroDay - 1, "far: no chase");
        // Close: notices, chases, bites.
        w.A.UpdatePosition(Me, wolf.X + 6, wolf.Z, false);
        Run(w, 6, () => Hits(w).Count > 0);
        Assert.True(Hits(w).Any(h => h.TargetNet == Me), "the wolf bites the hero");
        Assert.True(w.Sink.Events.OfType<NoticeEvent>().Any(n => n.Text == "Ein Wolf greift an!"), "notice");
        Assert.True(w.A.VitalsOf(Me).Health < 100, "hero hurt");
        // The hero runs away beyond the leash: the wolf goes home and heals there.
        wolf.Damage = 10;
        w.A.UpdatePosition(Me, 100 + kind.Leash + 15, 0, false);
        int hits = Hits(w).Count;
        Run(w, 30, () => Dist(wolf.X, wolf.Z, 100, 0) < 2.5 && wolf.Damage == 0);
        Assert.True(Dist(wolf.X, wolf.Z, 100, 0) < 2.5, $"back home ({wolf.X:0.0}, {wolf.Z:0.0})");
        Assert.Equal(0f, wolf.Damage, "healed at home");
        Assert.Equal(hits, Hits(w).Count, "no more bites");
    }

    static void Peaceful()
    {
        var w = Setup(px: 100, pz: 0, townCentre: false, mode: EnemyMode.Peaceful);
        long id = w.A.SpawnEnemy(CombatRules.Wolf, 103, 0, 103, 0);
        var wolf = w.A.Units.Get(id);
        Run(w, 4);
        Assert.Equal(0, Hits(w).Count, "never bites");
        Assert.True(Dist(wolf.X, wolf.Z, 100, 0) > EnemyDatabase.Get(CombatRules.Wolf).FleeDistance, $"ran away ({Dist(wolf.X, wolf.Z, 100, 0):0.0} m)");
        // Hit: runs again, does not fight back.
        w.Inv.Add("item.wood_club", 1);
        w.A.UpdatePosition(Me, wolf.X - 1.5, wolf.Z, false);
        w.A.Handle(Me, new HitEnemyCommand(id));
        Run(w, 3);
        Assert.True(Hits(w).Count == 1 && Hits(w)[0].Target == id, "only the hero's hit");
    }

    static void WorkerDefends()
    {
        var w = Setup(px: -60, pz: 0);
        long worker = w.A.SpawnWorker(Team, 30, 0);
        var u = w.A.Units.Get(worker);
        long id = w.A.SpawnEnemy(CombatRules.Wolf, 34, 0, 34, 0);
        var wolf = w.A.Units.Get(id);
        bool defended = false;
        Run(w, 40, () =>
        {
            defended |= u.Order == UnitOrder.Attack && u.Target == id;
            return w.A.Units.Get(id) == null || u.Order == UnitOrder.Flee || w.A.Units.Get(worker) == null;
        });
        Assert.True(Hits(w).Any(h => h.Target == worker && h.By == id), "the wolf bites the worker");
        Assert.False(defended, "0.36: the worker does not fight back");
        Assert.True(u.Order == UnitOrder.Flee, "0.36: it runs away after the first bite");
        // Right-click: attack order for the selection.
        var w2 = Setup(px: -60, pz: 0);
        long a = w2.A.SpawnWorker(Team, 10, 10), b = w2.A.SpawnWorker(Team, 11, 10);
        long e = w2.A.SpawnEnemy(CombatRules.Wolf, 30, 10, 30, 10);
        w2.A.Handle(Me, new UnitOrderCommand(new List<long> { a, b }, UnitOrder.Attack, 30, 10, null, e));
        Assert.True(w2.A.Units.Get(a).Order == UnitOrder.Attack && w2.A.Units.Get(b).Target == e, "attack order");
        Assert.Equal("Kämpft", UnitRules.JobText(w2.A.Units.Get(a)), "panel text");
        Run(w2, 20, () => Hits(w2).Any(h => h.Target == e));
        Assert.True(Hits(w2).Any(h => h.Target == e && (h.By == a || h.By == b)), "the workers reach and hit the wolf");
        w2.A.Handle(Me, new UnitOrderCommand(new List<long> { a }, UnitOrder.Attack, 0, 0, null, b));
        Assert.True(w2.A.Units.Get(b).Order != UnitOrder.Attack || w2.A.Units.Get(b).Target != a, "no attack on own workers");
    }

    static void WorkerFlees()
    {
        var w = Setup(px: -60, pz: 0);
        long worker = w.A.SpawnWorker(Team, 30, 0);
        var u = w.A.Units.Get(worker);
        u.Damage = CombatRules.WorkerHealth * 0.6f; // 40 % left: one bite sends it home
        long id = w.A.SpawnEnemy(CombatRules.Wolf, 32, 0, 32, 0);
        Run(w, 10, () => u.Order == UnitOrder.Flee);
        Assert.Equal(UnitOrder.Flee, u.Order, "below 35 %: flees");
        Assert.Equal("Flieht in Sicherheit", UnitRules.JobText(u), "panel text");
        // The wolf turns shy (as if driven off) so the worker gets home.
        w.A.EnemyMode = EnemyMode.Peaceful;
        var f = w.Tc.GetFootprint();
        Run(w, 30, () => f.DistanceTo(u.X, u.Z) <= CombatRules.ShelterRadius);
        Assert.True(f.DistanceTo(u.X, u.Z) <= CombatRules.ShelterRadius, "reached the town centre");
        float hurt = u.Damage;
        Run(w, 120, () => u.Order != UnitOrder.Flee);
        Assert.True(u.Damage < hurt, "healed in the shelter");
        Assert.True(CombatRules.Fraction(u) >= CombatRules.WorkerHealed && u.Order != UnitOrder.Flee, $"back to work at {CombatRules.Fraction(u):0.00}");
        GC.KeepAlive(id);
    }

    static void Alarm()
    {
        var w = Setup(px: -60, pz: 0);
        var ids = Enumerable.Range(0, 3).Select(i => w.A.SpawnWorker(Team, 30 + i, 5)).ToList();
        w.A.Handle(Me, new AlarmCommand(true));
        Assert.True(w.A.AlarmActive(Team), "alarm on");
        Assert.True(ids.All(i => w.A.Units.Get(i).Order == UnitOrder.Flee && w.A.Units.Get(i).Want == "alarm"), "all run");
        Assert.True(w.Sink.Events.OfType<NoticeEvent>().Any(n => n.Text == CombatRules.TextAlarmOn), "notice");
        var f = w.Tc.GetFootprint();
        Run(w, 30, () => ids.All(i => f.DistanceTo(w.A.Units.Get(i).X, w.A.Units.Get(i).Z) <= CombatRules.ShelterRadius));
        Assert.True(ids.All(i => f.DistanceTo(w.A.Units.Get(i).X, w.A.Units.Get(i).Z) <= CombatRules.ShelterRadius), "all at the town centre");
        Run(w, 5);
        Assert.True(ids.All(i => w.A.Units.Get(i).Order == UnitOrder.Flee), "they stay during the alarm");
        Assert.Equal("Alarm: im Dorfzentrum", UnitRules.JobText(w.A.Units.Get(ids[0])), "panel text");
        w.A.Handle(Me, new AlarmCommand(false));
        Assert.False(w.A.AlarmActive(Team), "all-clear");
        Assert.True(ids.All(i => w.A.Units.Get(i).Order != UnitOrder.Flee), "back to work");
    }

    static void WorkerDies()
    {
        var w = Setup(px: -60, pz: 0);
        long a = w.A.SpawnWorker(Team, 30, 0);
        w.A.SpawnWorker(Team, -30, 0);
        Run(w, 1);
        Assert.Equal(2, w.A.Village.Population(Team).Workers, "two workers");
        var u = w.A.Units.Get(a);
        u.Carry = "item.wood";
        u.CarryCount = 3;
        u.Damage = CombatRules.WorkerHealth - 1;
        w.A.SpawnEnemy(CombatRules.Wolf, 31.5, 0, 31.5, 0);
        Run(w, 10, () => w.A.Units.Get(a) == null);
        Assert.True(w.A.Units.Get(a) == null, "the worker died");
        Assert.True(w.Sink.Events.OfType<NoticeEvent>().Any(n => n.Text == CombatRules.TextWorkerKilled), "notice");
        Assert.True(w.Piles.All.Any(p => p.Items.Any(s => s.Item == "item.wood" && s.Count == 3)), "its load lies on a pile");
        Run(w, 1);
        Assert.Equal(1, w.A.Village.Population(Team).Workers, "population lowered");
        Assert.True(w.A.Units.All.Count(x => x.Kind == UnitRules.Worker) == 1, "one worker left");
    }

    static void HeroDefeated()
    {
        var w = Setup(px: 40, pz: 0);
        w.Inv.Add("item.stone_axe", 1);
        w.Inv.Add("item.wood", 5);
        var v = w.A.VitalsOf(Me);
        v.Set(v.Food, v.Water, 5);
        (double X, double Z)? stood = null;
        w.A.PlayerRespawned += (n, x, z) => stood = n == Me ? (x, z) : stood;
        long id = w.A.SpawnEnemy(CombatRules.Wolf, 42, 0, 42, 0);
        Run(w, 15, () => w.A.HeroIsDown(Me));
        // 0.14: he lies down first (everybody sees it), then stands again at the town centre.
        var down = w.Sink.Events.OfType<HeroDownEvent>().ToList();
        Assert.True(down.Count == 1 && down[0].Down && down[0].NetId == Me && Dist(down[0].X, down[0].Z, 40, 0) < 3, "down event to everybody");
        Assert.True(stood == null && w.A.VitalsOf(Me).Health == 0, "lies down, no respawn yet");
        Assert.True(w.Sink.Events.OfType<NoticeEvent>().Any(n => n.Text == CombatRules.TextDefeated)
                    && !w.Sink.Events.OfType<NoticeEvent>().Any(n => n.Text == VitalsRules.TextWeakened), "notice: defeated, not weakened");
        int hitsDown = Hits(w).Count;
        var dropped = w.Piles.All.FirstOrDefault(p => Dist(p.X, p.Z, 40, 0) < 3);
        if (dropped != null) w.A.Handle(Me, new TakePileCommand(dropped.Id));
        Assert.Equal(0, w.Inv.Count("item.wood"), "lying down: cannot pick his goods up again");
        Run(w, GameAuthority.HeroDownSeconds - 0.5);
        Assert.True(stood == null && Hits(w).Count == hitsDown, "still down, nobody bites him");
        Run(w, 15, () => stood != null);
        Assert.True(stood != null, $"defeated (down {w.A.HeroIsDown(Me)}, health {w.A.VitalsOf(Me).Health}, hits {Hits(w).Count}, downs {w.Sink.Events.OfType<HeroDownEvent>().Count()})");
        var ev = w.Sink.Events.OfType<HeroRespawnEvent>().Single();
        Assert.True(Math.Abs(ev.X - stood.Value.X) < 1e-9 && Math.Abs(ev.Z - stood.Value.Z) < 1e-9, "respawn event");
        var up = w.Sink.Events.OfType<HeroDownEvent>().Last();
        Assert.True(!up.Down && Math.Abs(up.X - ev.X) < 1e-9, "stand-up event to everybody");
        Assert.True(w.Tc.GetFootprint().DistanceTo(ev.X, ev.Z) < 4, $"next to the town centre ({ev.X:0.0}, {ev.Z:0.0})");
        Assert.Equal(CombatRules.RespawnHealth, (double)w.A.VitalsOf(Me).Health, "health after respawn");
        Assert.Equal(1, w.Inv.Count("item.stone_axe") + (w.Inv.Gear(GearRules.Axe).Item == "item.stone_axe" ? 1 : 0), "keeps the axe");
        Assert.Equal(0, w.Inv.Count("item.wood"), "the wood is gone");
        Assert.True(w.Piles.All.Any(p => Dist(p.X, p.Z, 40, 0) < 3 && p.Items.Any(s => s.Item == "item.wood" && s.Count == 5)), "the wood lies where he fell");
        Assert.True(w.Sink.Events.OfType<NoticeEvent>().Any(n => n.Text == CombatRules.TextDefeated), "notice");
        int hits = Hits(w).Count;
        Run(w, 3);
        Assert.True(Hits(w).Skip(hits).All(h => h.TargetNet != Me), "the wolf does not follow to the town centre");
        GC.KeepAlive(id);
    }

    static void Spawning()
    {
        LoadData();
        var rules = EnemyDatabase.Spawn;
        var none = new List<(double, double, bool)>();
        Assert.True(CombatRules.SpawnAllowed(100, 0, 5000, none, 2f, 0f, rules), "open land");
        Assert.False(CombatRules.SpawnAllowed(100, 0, 5000, none, -1f, 0f, rules), "not in water");
        Assert.False(CombatRules.SpawnAllowed(100, 0, 5000, new List<(double, double, bool)> { (100 + rules.SafeRadius - 5, 0, false) }, 2f, 0f, rules), "not near a building");
        var tc = new List<(double, double, bool)> { (0, 0, true) };
        Assert.False(CombatRules.SpawnAllowed(150, 0, 100, tc, 2f, 0f, rules), "fresh world: not near the town centre");
        Assert.True(CombatRules.SpawnAllowed(150, 0, rules.GraceSeconds + 1, tc, 2f, 0f, rules), "later: allowed");
        Assert.True(CombatRules.SpawnAllowed(rules.GraceRadius + 10, 0, 100, tc, 2f, 0f, rules), "fresh world, far away: allowed");
        Assert.Equal(0, CombatRules.WolfCap(EnemyMode.Off, true), "off: no wolves");
        Assert.True(CombatRules.WolfCap(EnemyMode.Normal, true) > CombatRules.WolfCap(EnemyMode.Normal, false), "more at night");
        Assert.True(CombatRules.WolfCap(EnemyMode.Strong, false) > CombatRules.WolfCap(EnemyMode.Normal, false), "strong: more");
        Assert.True(CombatRules.CampCap(EnemyMode.Peaceful) == 0 && CombatRules.CampCap(EnemyMode.Normal) >= 1, "camps only when aggressive");
        Assert.True(CombatRules.RegionOf(10, 10, 256) == CombatRules.RegionOf(200, 250, 256) && CombatRules.RegionOf(-1, 0, 256) != CombatRules.RegionOf(1, 0, 256), "regions");

        // A forest all around: wolf packs appear near the hero, capped per region.
        var w = Setup(px: 0, pz: 0, townCentre: false);
        rules = EnemyDatabase.Spawn; // Setup reloads the data
        for (int gx = -40; gx <= 40; gx++)
        for (int gz = -40; gz <= 40; gz++)
        {
            var rid = new ResourceId(ResourceKind.Tree, gx, gz);
            w.Nodes.Map[rid] = new NodeFacts(ResourceDatabase.Get(ResourceDatabase.BroadleafTree), gx * 4.0 + 1, gz * 4.0 + 1, 1f, 5, 0f, 0.3f);
        }
        var spawned = new List<(double X, double Z, double D)>();
        w.A.EnemySpawned += u => spawned.Add((u.X, u.Z, Dist(u.X, u.Z, 0, 0)));
        w.A.EnemySpawning = true;
        double dayChance = rules.WolfChanceDay;
        rules.WolfChanceDay = 1; // every round tries (the real chance is per round and hero)
        try
        {
            Run(w, 200);
        }
        finally
        {
            rules.WolfChanceDay = dayChance;
        }
        int wolves = w.A.Units.All.Count(u => u.Kind == CombatRules.Wolf);
        Assert.True(spawned.Count > 0 && wolves > 0, $"wolves appeared ({spawned.Count})");
        Assert.True(spawned.All(s => s.D > rules.MinDistance - 5 && s.D < rules.MaxDistance + 5), "between min and max distance: " + string.Join(", ", spawned.Select(s => s.D.ToString("0"))));
        int cap = CombatRules.WolfCap(EnemyMode.Normal, false);
        foreach (var g in w.A.Units.All.Where(u => u.Kind == CombatRules.Wolf).GroupBy(u => CombatRules.RegionOf(u.AnchorX, u.AnchorZ, rules.RegionSize)))
            Assert.True(g.Count() <= cap, $"region cap {g.Count()} <= {cap}");
        Assert.True(wolves <= EnemyDatabase.Mode(EnemyMode.Normal).MaxEnemies, "total cap");
        // The hero walks far away: the wolves vanish.
        w.A.UpdatePosition(Me, 3000, 0, false);
        Run(w, rules.IntervalSeconds + 1);
        Assert.Equal(0, w.A.Units.All.Count(u => u.Kind == CombatRules.Wolf), "far wolves vanish");

        // No forest: no wolves. Off: nothing.
        var bare = Setup(px: 0, pz: 0, townCentre: false);
        bare.A.EnemySpawning = true;
        Run(bare, 200);
        Assert.Equal(0, bare.A.Units.All.Count(), "no forest, no wolves");

        // A fresh world: nothing near the town centre.
        var fresh = Setup(px: 0, pz: 0);
        fresh.Changes.Now = 10;
        foreach (var kv in w.Nodes.Map) fresh.Nodes.Map[kv.Key] = kv.Value;
        fresh.A.EnemySpawning = true;
        Run(fresh, 200);
        Assert.Equal(0, fresh.A.Units.All.Count(u => CombatRules.IsHostile(u) && Dist(u.AnchorX, u.AnchorZ, 0, 0) < rules.GraceRadius), "grace: no enemies near a fresh town centre");

        // Bandit camps: far from the town centre, at most the mode's count.
        var camp = Setup(px: 0, pz: 0);
        rules = EnemyDatabase.Spawn;
        double chance = rules.CampChance;
        rules.CampChance = 1;
        try
        {
            camp.A.EnemySpawning = true;
            Run(camp, rules.IntervalSeconds * 4 + 1);
        }
        finally
        {
            rules.CampChance = chance;
        }
        var bandits = camp.A.Units.All.Where(u => u.Kind == CombatRules.Bandit).ToList();
        Assert.True(bandits.Count >= rules.CampMin && bandits.Count <= rules.CampMax * CombatRules.CampCap(EnemyMode.Normal), $"one camp ({bandits.Count} bandits)");
        Assert.True(bandits.All(b => Dist(b.AnchorX, b.AnchorZ, 0, 0) >= rules.CampDistanceMin - 5), "far from the village");
        var off = Setup(px: 0, pz: 0, mode: EnemyMode.Off);
        off.A.EnemySpawning = true;
        foreach (var kv in w.Nodes.Map) off.Nodes.Map[kv.Key] = kv.Value;
        Run(off, 200);
        Assert.Equal(0, off.A.Units.All.Count(), "off: nothing");
        LoadData();
    }

    static void Saves()
    {
        var w = Setup(px: 0, pz: 0, mode: EnemyMode.Strong);
        long id = w.A.SpawnEnemy(CombatRules.Bandit, 200, 10, 205, 12);
        var u = w.A.Units.Get(id);
        u.Damage = 7.5f;
        Assert.True(u.HealthScale > 1 && CombatRules.MaxHealth(u) > EnemyDatabase.Get(CombatRules.Bandit).Health, "strong: more health");
        string folder = Program.NewTempFolder("combat_units");
        w.A.Units.Save(folder);
        var store = new UnitStore();
        store.Load(folder);
        var back = store.Get(id);
        Assert.True(back.Kind == CombatRules.Bandit && back.Team == CombatRules.HostileTeam && back.Order == UnitOrder.Roam, "kind, team and order");
        Assert.True(Math.Abs(back.Damage - 7.5f) < 1e-4 && Math.Abs(back.HealthScale - u.HealthScale) < 1e-4, "damage and scale");
        Assert.True(back.AnchorX == 205 && back.AnchorZ == 12, "home");
        var old = JsonSerializer.Deserialize<Unit>("{\"id\":5,\"team\":1,\"x\":1,\"z\":2}", GameJson.Read);
        Assert.True(old.Damage == 0 && CombatRules.Fraction(old) == 1f, "old units are unhurt");
        string json = JsonSerializer.Serialize(new Unit { Id = 9, Team = 1 }, GameJson.Write);
        Assert.False(json.Contains("damage") || json.Contains("healthScale"), "unhurt units cost nothing: " + json);
        var mirror = new ClientMirror(new WorldChanges(Seed), new PileStore(), new Inventory(8), 2, _ => { });
        mirror.ApplySnapshot(w.A.Snapshot());
        Assert.True(Math.Abs(mirror.Units.Get(id).Damage - 7.5f) < 1e-4 && mirror.Units.Get(id).Kind == CombatRules.Bandit, "snapshot carries the enemy");
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new EventMsg(new CombatHitEvent(id, 0, 3, 1, 4.5f, true, 1, 2))), out var msg, out string err), err);
        var hit = (CombatHitEvent)((EventMsg)msg).Event;
        Assert.True(hit.Target == id && hit.Killed && Math.Abs(hit.Amount - 4.5f) < 1e-4, "hit event codec");
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new CommandMsg(new HitEnemyCommand(id))), out var cm, out err), err);
        Assert.Equal(id, ((HitEnemyCommand)((CommandMsg)cm).Command).UnitId, "hit command codec");
    }

    static void EventRange()
    {
        var w = Setup(px: 50, pz: 0);
        var inv2 = new Inventory(8);
        w.A.AddPlayer(Far, inv2, 900, 0);
        w.Inv.Add("item.wood_club", 1);
        long id = w.A.SpawnEnemy(CombatRules.Wolf, 51.5, 0, 51.5, 0);
        w.A.Handle(Me, new HitEnemyCommand(id));
        Assert.True(w.Sink.Sent.Any(s => s.To == Me && s.E is CombatHitEvent), "the hitter gets the hit");
        Assert.False(w.Sink.Sent.Any(s => s.To == Far && s.E is CombatHitEvent), "a far player does not");
        int before = w.A.Units.All.Count();
        w.A.Handle(Me, new DebugSpawnEnemyCommand(CombatRules.Wolf, 60, 0, 2));
        Assert.Equal(before, w.A.Units.All.Count(), "debug spawn needs debug commands");
        w.A.AllowDebugCommands = true;
        w.A.Handle(Me, new DebugSpawnEnemyCommand(CombatRules.Wolf, 60, 0, 2));
        Assert.Equal(before + 2, w.A.Units.All.Count(), "debug spawn");
        long bandit = w.A.SpawnEnemy(CombatRules.Bandit, 70, 0, 70, 0);
        w.A.Handle(Me, new DebugSpawnEnemyCommand(CombatRules.Wolf, 60, 0, 0));
        Assert.True(w.A.Units.All.Count(u => u.Kind == CombatRules.Wolf) == 0 && w.A.Units.Get(bandit) != null, "count 0 removes the wolves around, not the bandit");
    }

    /// <summary>0.32 playtest: "the troll hurt me at the start of its swing". The damage follows UnitStrikeEvent after the wind-up.</summary>
    static void StrikeTiming()
    {
        foreach (string kind in new[] { CombatRules.Wolf, CombatRules.Bandit, "cave_troll" })
        {
            var def = EnemyDatabase.Get(kind);
            float windup = CombatRules.WindupSeconds(def);
            Assert.True(windup >= CombatRules.MinWindup - 1e-4 && windup < def.AttackSeconds, $"{kind}: wind-up {windup:0.00} s within the attack cycle {def.AttackSeconds}");
        }
        Assert.Near(0.95, CombatRules.WindupSeconds(EnemyDatabase.Get("cave_troll")), 1e-4, "the troll's slow swing from the data");

        var w = Setup(px: 60, pz: 0);
        long id = w.A.SpawnEnemy(CombatRules.Wolf, 61.2, 0, 61.2, 0);
        var wolfDef = EnemyDatabase.Get(CombatRules.Wolf);
        float wu = CombatRules.WindupSeconds(wolfDef);
        double started = double.NaN, hit = double.NaN;
        float health0 = w.A.VitalsOf(Me).Health;
        Run(w, 10, () =>
        {
            if (double.IsNaN(started) && w.Sink.Events.OfType<UnitStrikeEvent>().Any(e => e.Unit == id)) started = w.Changes.Now;
            if (double.IsNaN(hit) && Hits(w).Any(h => h.TargetNet == Me)) hit = w.Changes.Now;
            return !double.IsNaN(hit);
        });
        var strike = w.Sink.Sent.FirstOrDefault(s => s.E is UnitStrikeEvent e && e.Unit == id);
        Assert.True(strike.E is UnitStrikeEvent se && Math.Abs(se.Windup - wu) < 1e-4 && strike.To == Me, "the strike start goes to the player with the wind-up");
        Assert.True(!double.IsNaN(started) && !double.IsNaN(hit), $"strike {started} and hit {hit}");
        Assert.Near(wu, hit - started, 0.08, "the bite lands after the wind-up");
        Assert.True(w.A.VitalsOf(Me).Health < health0, "the hero is hurt");

        // The hero steps out of reach during the wind-up: the bite misses.
        int hits = Hits(w).Count(h => h.TargetNet == Me), strikes = w.A.StrikesStarted, missed = w.A.StrikesMissed;
        Run(w, 5, () => w.A.StrikesStarted > strikes);
        Assert.True(w.A.StrikesStarted > strikes, "the next attack starts");
        var wolf = w.A.Units.Get(id);
        w.A.UpdatePosition(Me, wolf.X + 6, wolf.Z, false); // jumps away (more than reach + slack)
        Run(w, wu + 0.05);
        Assert.Equal(hits, Hits(w).Count(h => h.TargetNet == Me), "no damage after stepping away");
        Assert.Equal(missed + 1, w.A.StrikesMissed, "counted as a miss");

        // The attacker dies during the wind-up: no damage.
        w.A.UpdatePosition(Me, wolf.X + 1.0, wolf.Z, false);
        strikes = w.A.StrikesStarted;
        Run(w, 5, () => w.A.StrikesStarted > strikes);
        Assert.True(w.A.StrikesStarted > strikes, "attacks again");
        hits = Hits(w).Count(h => h.TargetNet == Me);
        w.A.ClearEnemies();
        Run(w, wu + 0.2);
        Assert.Equal(hits, Hits(w).Count(h => h.TargetNet == Me), "a dead wolf bites nobody");

        // Workers: same wind-up.
        var w2 = Setup(px: 120, pz: 0);
        long worker = w2.A.SpawnWorker(Team, 20, 0);
        long id2 = w2.A.SpawnEnemy(CombatRules.Bandit, 21.0, 0, 21.0, 0);
        double s2 = double.NaN, h2 = double.NaN;
        Run(w2, 10, () =>
        {
            if (double.IsNaN(s2) && w2.A.StrikesStarted > 0) s2 = w2.Changes.Now;
            if (double.IsNaN(h2) && Hits(w2).Any(h => h.Target == worker && h.By == id2)) h2 = w2.Changes.Now;
            return !double.IsNaN(h2);
        });
        Assert.Near(CombatRules.WindupSeconds(EnemyDatabase.Get(CombatRules.Bandit)), h2 - s2, 0.08, "a bandit's blow on a worker after the wind-up");
    }
}
