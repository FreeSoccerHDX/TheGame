using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.46 late military (src/Game/LateMilitary46.cs, GameAuthority.LateMilitary46.cs): Kanonenturm, Teslaturm, Kampfdrohne, raids
/// of the ages 7 to 10, the Dampfmaschine at night. CORETESTS_RAIDS=1 prints the table of the simulated raids.
/// </summary>
public static class LateMilitary46Tests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam, Foe = 5;
    const string Coal = "item.coal";

    public static void Register(Action<string, Action> add)
    {
        add("late46: data: towers, techs, troop, enemies and raid numbers of the ages", Data);
        add("late46: cannon: blast, minimum range, aims at the thickest crowd; the flash jumps on (rules)", Rules);
        add("late46: the Kanonenturm needs a gunner; the ball hurts when it lands, splashes enemies, never own units", Cannon);
        add("late46: the Teslaturm shoots only with power, wakes by itself, jumps, ignores armour", Tesla);
        add("late46: clans at war: both towers shoot foreign troops, not at peace; a powered Teslaturm counts as a tower", War);
        add("late46: a drone flies over walls; blades cannot hit it, shooters and towers can; heroes need a bow", Flying);
        add("late46: melee enemies leave drones alone; a drone beats swords and loses against bows of the same price", DroneDuels);
        add("late46: units, towers and the flash event survive saving and the codec", Saved);
        add("late46: raid plans grow with the late ages; defence attracts only little", Plans);
        add("late46: simulated raids of the ages 7 to 10 against the means of their time", Raids);
        add("late46: the Dampfmaschine runs through the night on its store", SteamNight);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public IEnumerable<T> Of<T>() => Events.Select(x => x.Event).OfType<T>();
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    sealed class World
    {
        public GameAuthority A;
        public Sink S;
        public Building Tc;
        public Inventory Inv;
    }

    static void LoadData()
    {
        string Read(string f) => File.ReadAllText(Path.Combine(Program.DataFolder, f));
        AttributeDatabase.Reset();
        ItemDatabase.LoadFromJson(Read("items.json"));
        BuildingDatabase.LoadFromJson(Read("buildings.json"));
        EnemyDatabase.LoadFromJson(Read("enemies.json"));
        TechDatabase.LoadAgesFromJson(Read("ages.json"));
        TechDatabase.LoadTechsFromJson(Read("techs.json"));
        TroopDatabase.LoadFromJson(Read("troops.json"));
    }

    static World Setup(double hx = 12, double hz = 25, string age = "age.gnometech")
    {
        LoadData();
        var w = new World { S = new Sink(), Inv = new Inventory(24) };
        w.A = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = w.S, GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false,
        };
        w.A.AddPlayer(Me, w.Inv, hx, hz);
        w.A.SetPlayerId(Me, "p1");
        w.Tc = w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        w.A.AllowDebugCommands = true;
        w.A.Tech.Team(Team).Age = age;
        w.A.PvpEnabled = true;
        return w;
    }

    static void Run(World w, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            w.A.Changes.Now += 0.05;
            w.A.Tick(0.05);
            if (until != null && until()) return;
        }
    }

    static Unit Spawn(World w, string kind, double x, double z, int team = Team)
    {
        var before = w.A.Units.All.Select(u => u.Id).ToHashSet();
        w.A.Handle(Me, new DebugTroopsCommand("spawn", kind, x, z, 1));
        var u = w.A.Units.All.Single(q => !before.Contains(q.Id));
        u.Team = team;
        return u;
    }

    static Unit Enemy(World w, string kind, double x, double z) => w.A.Units.Get(w.A.SpawnEnemy(kind, x, z, x, z));
    static Building Build(World w, string def, int x, int z, int team = Team) => w.A.Buildings.Add(new Building { Def = def, X = x, Z = z, Team = team });

    static Building Manned(World w, string def, int x, int z, int crew = 2, string kind = MilitaryRules.Archer)
    {
        var t = Build(w, def, x, z);
        for (int i = 0; i < crew; i++)
        {
            var u = Spawn(w, kind, x + 0.5 + i, z - 1.5);
            w.A.Handle(Me, new TroopCommand(new List<long> { u.Id }, "garrison", Target: t.Id));
        }
        Run(w, 20, () => t.Garrison >= crew);
        Assert.Equal(crew, t.Garrison, $"{def}: the crew is up");
        return t;
    }

    /// <summary>A generator strong enough for the towers and a pole at (x, z).</summary>
    static Building Power(World w, int x, int z, int logs = 200)
    {
        BuildingDatabase.Get(PowerRules.BurnerGenerator).PowerOutput = 200;
        Build(w, PowerRules.Pole, x, z);
        var gen = new Building { Def = PowerRules.BurnerGenerator, X = x + 2, Z = z, Team = Team, Storage = new List<SlotData>() };
        if (logs > 0) gen.Storage.Add(new SlotData { Slot = 0, Item = "item.wood", Count = logs });
        return w.A.Buildings.Add(gen);
    }

    /// <summary>The late enemies and bandits stand still and do no harm (a mark for the towers) until the data is loaded again.</summary>
    static void StandStill()
    {
        foreach (string id in new[] { CombatRules.Bandit, WarbandRules.BanditIronclad, WarbandRules.BanditDrone }) (EnemyDatabase.Get(id).Speed, EnemyDatabase.Get(id).Damage) = (0f, 0f);
    }

    static DefenseDef Tower(string id) => BuildingDatabase.Get(id).Defense;

    // ---------------------------------------------------------------- rules

    static void Data()
    {
        LoadData();
        foreach (var (id, age, tech, shot) in new[]
                 {
                     (LateTowerRules.CannonTower, "age.steam", LateTowerRules.TechCannon, LateTowerRules.ShotCannon),
                     (LateTowerRules.TeslaTower, "age.electric", LateTowerRules.TechTesla, LateTowerRules.ShotTesla),
                 })
        {
            var d = BuildingDatabase.Get(id);
            Assert.True(d != null && d.Age == age && TechDatabase.Get(tech)?.Age == age && TechDatabase.Get(tech).Unlocks.Contains(id), $"{id}: age and research");
            Assert.True(DefenseRules.IsTower(d) && d.Defense.Shot == shot && LateTowerRules.IsLate(d) && !UpgradeRules.CanUpgrade(d), $"{id}: kind of tower, no levels");
            Assert.True(d.Cost.All(c => ItemDatabase.Get(c.Item) != null), $"{id}: costs known items");
            Assert.True(LateTowerRules.ShotText(d.Defense, d.Defense.Range, d.Defense.Damage).Length > 20, $"{id}: text");
        }
        Assert.True(!LateTowerRules.Crewless(BuildingDatabase.Get(LateTowerRules.CannonTower)) && !PowerNeedRules.Requires(BuildingDatabase.Get(LateTowerRules.CannonTower)), "cannon: crew, no power");
        Assert.True(LateTowerRules.Crewless(BuildingDatabase.Get(LateTowerRules.TeslaTower)) && PowerNeedRules.Requires(BuildingDatabase.Get(LateTowerRules.TeslaTower)), "tesla: power, no crew");
        Assert.False(LateTowerRules.IsLate(BuildingDatabase.Get(DefenseRules.StoneTower)), "a stone tower shoots arrows");
        var drone = MilitaryRules.Get(FlightRules.Drone);
        Assert.True(drone is { Flying: true, Range: > 0 } && TechDatabase.Get(drone.Tech)?.Age == "age.gnometech" && drone.Building == MilitaryRules.ArcheryRange, "the Kampfdrohne");
        Assert.True(MilitaryRules.StatsText(drone).Contains("fliegt"), MilitaryRules.StatsText(drone));
        Assert.True(!MilitaryRules.CanGarrison(new Unit { Kind = drone.Id, Team = Team }) && !UnitRules.CanSail(new Unit { Kind = drone.Id }), "it neither mans towers nor boards ships");
        Assert.True(EnemyDatabase.Get(WarbandRules.BanditIronclad) is { Armour: > 3 } && EnemyDatabase.Get(WarbandRules.BanditDrone) is { Flying: true, Range: > 0 }, "late enemies");
        int mech = TechDatabase.AgeIndex("age.mechanics"), last = TechDatabase.AgeIndex("age.gnometech");
        var r = EnemyDatabase.Raids;
        Assert.True(AgeRules.RaidIronclads(mech - 1) == 0 && AgeRules.RaidMaxPoints(mech - 1, r) == r.MaxPoints && AgeRules.RaidMaxUnits(mech - 1, r) == r.MaxUnits, "nothing new before the Mechanik");
        for (int a = mech; a <= last; a++)
        {
            Assert.True(AgeRules.RaidIronclads(a) > AgeRules.RaidIronclads(a - 1) && AgeRules.RaidMaxPoints(a, r) > AgeRules.RaidMaxPoints(a - 1, r), $"age {a}: bigger raids");
            Assert.True(a == last == AgeRules.RaidDrones(a) > 0, $"age {a}: drones only in the last age");
        }
        Assert.True(AgeRules.RaidMaxUnits(last, r) <= EnemyDatabase.Mode(EnemyMode.Normal).MaxEnemies / 2, "room for other enemies");
    }

    static void Rules()
    {
        LoadData();
        var c = Tower(LateTowerRules.CannonTower);
        Assert.Near(c.Damage, LateTowerRules.BallDamage(c, c.Damage, 0.6, 0.3), 1e-4, "direct hit");
        Assert.Near(c.Damage * c.Splash, LateTowerRules.BallDamage(c, c.Damage, c.SplashRadius, 0.3), 1e-4, "in the blast");
        Assert.Near(0, LateTowerRules.BallDamage(c, c.Damage, c.SplashRadius + 0.4, 0.3), 1e-6, "out of it");
        Unit At(long id, double x, double z = 0) => new() { Id = id, Kind = CombatRules.Bandit, X = x, Z = z };
        var lone = At(1, 8);
        var crowd = new[] { At(2, 20), At(3, 21), At(4, 20, 1) };
        Assert.Equal(1L, LateTowerRules.CannonTarget(c, 0, 0, c.Range, new[] { lone, At(5, 25) })?.Id ?? 0, "the nearest of single ones");
        Assert.True(LateTowerRules.CannonTarget(c, 0, 0, c.Range, crowd.Prepend(lone).ToList())?.Id is 2 or 3 or 4, "the thickest crowd");
        Assert.True(LateTowerRules.CannonTarget(c, 0, 0, c.Range, new[] { At(6, c.MinRange - 0.5) }) == null && LateTowerRules.CannonTarget(c, 0, 0, c.Range, new[] { At(7, c.Range + 0.5) }) == null, "too near, too far");
        var t = Tower(LateTowerRules.TeslaTower);
        var chain = LateTowerRules.Chain(t, 0, 0, t.Range, new[] { At(1, 10), At(2, 15), At(3, 20), At(4, 25), At(5, 30), At(6, 40) });
        Assert.Equal("1,2,3,4", string.Join(",", chain.Select(u => u.Id)), "from one to the next, also out of the tower's range, at most 1 + jumps");
        Assert.Equal("1", string.Join(",", LateTowerRules.Chain(t, 0, 0, t.Range, new[] { At(1, 10), At(2, 10 + t.JumpRange + 1) }).Select(u => u.Id)), "too far to jump");
        Assert.True(LateTowerRules.Chain(t, 0, 0, t.Range, new[] { At(1, t.Range + 1) }).Count == 0, "nobody in range");
        Assert.Near(t.Damage * t.JumpShare * t.JumpShare, LateTowerRules.FlashDamage(t, t.Damage, 2), 1e-3, "weaker with every jump");
        Assert.True(LateTowerRules.FlightSeconds(28) > LateTowerRules.FlightSeconds(12) && LateTowerRules.FlightSeconds(0) > 0.3, "flight");
        var drone = new Unit { Kind = FlightRules.Drone };
        Assert.True(!FlightRules.CanHit(new Unit { Kind = MilitaryRules.Knight }, drone) && FlightRules.CanHit(new Unit { Kind = MilitaryRules.Archer }, drone) && FlightRules.CanHit(drone, new Unit { Kind = MilitaryRules.Knight }), "who reaches a drone");
        Assert.True(!FlightRules.CanHit(new Unit { Kind = MilitaryRules.Catapult }, drone) && !FlightRules.CanHit(new Unit { Kind = CombatRules.Bandit }, drone) && FlightRules.CanHit(new Unit { Kind = WarbandRules.BanditArcher }, drone), "nor a catapult or a club");
    }

    // ---------------------------------------------------------------- towers

    static void Cannon()
    {
        var w = Setup();
        StandStill();
        var empty = Build(w, LateTowerRules.CannonTower, 20, 20);
        var foe = Enemy(w, WarbandRules.BanditIronclad, 21, 38);
        Run(w, 6);
        Assert.True(w.A.ProjectilesLaunched == 0 && foe.Damage == 0, "nobody at the cannon");
        w.A.RemoveUnit(foe.Id);
        w.A.Buildings.Remove(empty.Id);
        var tower = Manned(w, LateTowerRules.CannonTower, 20, 20);
        var own = Spawn(w, MilitaryRules.Warrior, 21.8, 40);
        own.Stance = (int)TroopStance.StandFast;
        var a = Enemy(w, WarbandRules.BanditIronclad, 21, 40);
        var b = Enemy(w, CombatRules.Bandit, 22.2, 41);
        var far = Enemy(w, CombatRules.Bandit, 21, 47);
        float before = own.Damage;
        Run(w, 4, () => w.A.BallsLanded > 0 || w.A.ProjectilesLaunched > 0);
        Assert.True(w.A.ProjectilesLaunched == 1 && w.A.BallsLanded == 0 && a.Damage == 0, "on its way: nothing yet");
        Assert.True(w.S.Of<ArrowEvent>().Any(e => e.Tower == tower.Id), "the players hear of the shot");
        Run(w, 3, () => w.A.BallsLanded > 0);
        var d = tower.GetDefense();
        Assert.Near(d.Damage, a.Damage, 0.5, "the full damage in spite of the armour");
        Assert.Near(d.Damage * d.Splash, b.Damage, 0.5, "the neighbour gets a share");
        Assert.True(far.Damage == 0 && own.Damage == before, "nobody else, above all no own soldier");
        double at = w.A.Changes.Now;
        int shots = w.A.ProjectilesLaunched;
        Run(w, 20, () => w.A.ProjectilesLaunched > shots);
        Assert.True(w.A.Changes.Now - at > d.Seconds / 2 - 2 && w.A.Changes.Now - at < d.Seconds / 2 + 0.5, $"two gunners: a ball every {d.Seconds / 2:0.#} s");
        foreach (var u in new[] { a, b, far }) if (w.A.Units.Get(u.Id) != null) w.A.RemoveUnit(u.Id);
        var near = Enemy(w, CombatRules.Bandit, 22, 24);
        Run(w, 3);
        shots = w.A.ProjectilesLaunched;
        own.X = 60;
        Run(w, 8);
        Assert.Equal(shots, w.A.ProjectilesLaunched, "too near for the cannon");
    }

    static DefenseDef GetDefense(this Building b) => BuildingDatabase.Get(b.Def).Defense;

    static void Tesla()
    {
        var w = Setup();
        StandStill();
        var tower = Build(w, LateTowerRules.TeslaTower, 20, 20);
        var line = new[] { Enemy(w, WarbandRules.BanditIronclad, 21, 34), Enemy(w, CombatRules.Bandit, 21, 38), Enemy(w, CombatRules.Bandit, 21, 42) };
        Run(w, 5);
        Assert.True(w.A.TeslaFlashes == 0 && line.All(u => u.Damage == 0), "no power, no flash");
        var gen = Power(w, 24, 20);
        Run(w, 6, () => w.A.TeslaFlashes > 0);
        Assert.True(w.A.HasRequiredPower(tower) && w.A.TeslaFlashes == 1, "with power at once");
        var d = tower.GetDefense();
        Assert.Near(d.Damage, line[0].Damage, 0.1, "armour does not help");
        Assert.Near(d.Damage * d.JumpShare, line[1].Damage, 0.1, "first jump");
        Assert.Near(d.Damage * d.JumpShare * d.JumpShare, line[2].Damage, 0.1, "second jump, out of the tower's range");
        Assert.True(w.S.Of<TeslaFlashEvent>().Single().Units.SequenceEqual(line.Select(u => u.Id)), "the players see where it jumps");
        Run(w, 60, () => w.A.Units.Get(line[0].Id) == null);
        foreach (var u in line) if (w.A.Units.Get(u.Id) != null) w.A.RemoveUnit(u.Id);
        // Nobody near: no power used; the first enemy wakes it before it is in range.
        Run(w, 20);
        Assert.Near(0, w.A.PowerNetwork(tower).Demand, 0.01, "asleep: it uses nothing");
        Assert.True(w.A.HasRequiredPower(tower), "but stands ready");
        var last = Enemy(w, CombatRules.Bandit, 21, 60);
        Run(w, 3);
        Assert.Near(30, w.A.PowerNetwork(tower).Demand, 0.01, "awake");
        // The fuel is gone in the middle of the fight.
        last.Z = 36;
        Run(w, 3);
        int flashes = w.A.TeslaFlashes;
        gen.Storage.Clear();
        gen.BurnLeft = 0;
        Run(w, 5);
        flashes = w.A.TeslaFlashes;
        Run(w, 6);
        Assert.True(flashes == w.A.TeslaFlashes && !w.A.HasRequiredPower(tower), "the fire is out: silent");
        Assert.True(tower.Garrison == 0 && BuildingDatabase.Get(tower.Def).WorkerSlots == 0, "no crew ever");
        // Towers come before factories when the power is short.
        foreach (var fac in BuildingDatabase.All.Where(x => x.RequiresPower && x.Defense == null).Take(1))
        {
            BuildingDatabase.Get(PowerRules.BurnerGenerator).PowerOutput = Math.Max(30, fac.PowerUse);
            var f = Build(w, fac.Id, 26, 24);
            f.Priority = 2;
            gen.Storage.Add(new SlotData { Slot = 0, Item = "item.wood", Count = 50 });
            Run(w, 10);
            Assert.True(w.A.HasRequiredPower(tower), $"the tower goes before {fac.Name}");
        }
        LoadData();
    }

    static void War()
    {
        var w = Setup();
        var cannon = Manned(w, LateTowerRules.CannonTower, 20, 20);
        var tesla = Build(w, LateTowerRules.TeslaTower, 26, 20);
        Run(w, 2);
        int unpowered = w.A.FactsOf(Team, fresh: true).Towers;
        Power(w, 30, 20);
        Run(w, 12, () => w.A.HasRequiredPower(tesla));
        Run(w, 1);
        Assert.Equal(unpowered + 1, w.A.FactsOf(Team, fresh: true).Towers, "threat: the powered Teslaturm counts");
        var foe = Spawn(w, MilitaryRules.Knight, 24, 36, Foe);
        foe.Stance = (int)TroopStance.StandFast;
        Run(w, 10);
        Assert.True(foe.Damage == 0 && w.A.TeslaFlashes == 0 && w.A.ProjectilesLaunched == 0, "peace");
        w.A.Teams.Relation(Team, Foe).Stance = DiplomacyStance.War;
        Run(w, 5, () => w.A.TeslaFlashes > 0 && w.A.BallsLanded > 0);
        Assert.True(w.A.TeslaFlashes > 0 && w.A.BallsLanded > 0 && foe.Damage > 0, "war: both shoot");
        var drone = Spawn(w, FlightRules.Drone, 24, 37, Foe);
        drone.Stance = (int)TroopStance.StandFast;
        Run(w, 12, () => w.A.Units.Get(drone.Id) == null || drone.Damage > 0);
        Assert.True(w.A.Units.Get(drone.Id) == null || drone.Damage > 0, "also foreign drones");
        // Foreign besiegers can tear them down like any tower.
        Assert.True(DefenseRules.Destructible(BuildingDatabase.Get(cannon.Def)) && DefenseRules.Destructible(BuildingDatabase.Get(tesla.Def)), "destructible");
        LoadData();
    }

    // ---------------------------------------------------------------- drones

    static void Flying()
    {
        var w = Setup(0, -60);
        // A closed ring of stone wall round (40, 0), the drone flies straight through it.
        for (int i = -6; i <= 6; i++)
            foreach (var (x, z) in new[] { (40 + i, -6), (40 + i, 6), (34, i), (46, i) })
                if (w.A.Buildings.All.All(b => b.X != x || b.Z != z)) Build(w, DefenseRules.StoneWall, x, z);
        var drone = Spawn(w, FlightRules.Drone, 20, 0);
        var order = new UnitOrderCommand(new List<long> { drone.Id }, UnitOrder.Move, 40, 0);
        w.A.Handle(Me, order);
        double off = 0, t0 = w.A.Changes.Now;
        Run(w, 30, () =>
        {
            off = Math.Max(off, Math.Abs(drone.Z));
            return Math.Abs(drone.X - 40) < 0.8;
        });
        Assert.True(Math.Abs(drone.X - 40) < 0.8 && off < 0.8, $"straight over the wall (x={drone.X:0.0}, off={off:0.0})");
        Assert.True(w.A.Changes.Now - t0 < 20 / (UnitRules.Speed * 1.5) + 2, "at its speed");

        // A bandit drone attacks inside the wall; the warrior there is helpless, the archer is not.
        var warrior = Spawn(w, MilitaryRules.Warrior, 41, 2);
        w.A.RemoveUnit(drone.Id);
        var foe = Enemy(w, WarbandRules.BanditDrone, 43, 0);
        w.A.Handle(Me, new UnitOrderCommand(new List<long> { warrior.Id }, UnitOrder.Attack, 43, 0, null, foe.Id));
        Run(w, 12, () => warrior.Damage > 0);
        Assert.True(foe.Damage == 0 && warrior.Damage > 0, $"the sword does not reach it ({foe.Damage:0.#}), its darts hit ({warrior.Damage:0.#})");
        var archer = Spawn(w, MilitaryRules.Archer, 38, -2);
        Run(w, 20, () => w.A.Units.Get(foe.Id) == null || foe.Damage > 0);
        Assert.True(w.A.Units.Get(foe.Id) == null || foe.Damage > 0, "the archer hits it");
        foreach (var u in w.A.Units.All.ToList()) w.A.RemoveUnit(u.Id);

        // The hero: a blade does not reach, a bow does.
        StandStill();
        var above = Enemy(w, WarbandRules.BanditDrone, 1.5, -60);
        w.Inv.Add("item.wood_club", 1);
        w.Inv.AutoEquip();
        w.A.Handle(Me, new HitEnemyCommand(above.Id));
        Run(w, 1);
        Assert.True(above.Damage == 0 && w.S.Of<NoticeEvent>().Any(n => n.Text == FlightRules.TextOutOfReach), "the club: a notice");
    }

    static void DroneDuels()
    {
        // Winner of n against m (remaining health share of the winner), both sides attack.
        (bool Drones, float Left) Duel(string kind, int drones, int others)
        {
            var w = Setup(0, -60);
            w.A.Teams.Relation(Team, Foe).Stance = DiplomacyStance.War;
            var mine = Enumerable.Range(0, drones).Select(i => Spawn(w, FlightRules.Drone, 40, 30 + i * 2)).ToList();
            var foes = Enumerable.Range(0, others).Select(i => Spawn(w, kind, 54, 30 + i * 2, Foe)).ToList();
            bool Alive(Unit u) => w.A.Units.Get(u.Id) != null;
            Run(w, 180, () => !mine.Any(Alive) || !foes.Any(Alive));
            float Share(List<Unit> list) => list.Where(Alive).Sum(CombatRules.Fraction) / list.Count;
            return (Share(mine) >= Share(foes), Math.Abs(Share(mine) - Share(foes)));
        }
        var rows = new List<string>();
        foreach (var (kind, n, m) in new[] { (MilitaryRules.Warrior, 1, 2), (MilitaryRules.Knight, 1, 1), (MilitaryRules.Archer, 2, 2), (MilitaryRules.Crossbow, 2, 2), (MilitaryRules.Archer, 2, 4) })
        {
            var (won, left) = Duel(kind, n, m);
            rows.Add(string.Create(CultureInfo.InvariantCulture, $"{n} drones vs {m} {kind[6..]}: {(won ? "drones" : kind[6..])} win, {left:P0} left"));
            if (kind is MilitaryRules.Warrior or MilitaryRules.Knight) Assert.True(won && left > 0.99f, rows[^1]);
            if (kind == MilitaryRules.Archer && m == 4) Assert.False(won, rows[^1]);
        }
        if (Environment.GetEnvironmentVariable("CORETESTS_RAIDS") == "1") foreach (string r in rows) Console.WriteLine("     " + r);

        // A bandit with a club attacks the warrior beside the drone, never the drone.
        var v = Setup(0, -60);
        var drone = Spawn(v, FlightRules.Drone, 40, 30);
        var hit = Enemy(v, CombatRules.Bandit, 43, 30);
        Run(v, 60, () => v.A.Units.Get(hit.Id) == null);
        Assert.True(v.A.Units.Get(hit.Id) == null && drone.Damage == 0, "the drone kills a lone bandit untouched");
    }

    static void Saved()
    {
        var w = Setup();
        var drone = Spawn(w, FlightRules.Drone, 20, 20);
        var foe = Enemy(w, WarbandRules.BanditDrone, 90, 90);
        var tesla = Build(w, LateTowerRules.TeslaTower, 20, 30);
        Build(w, LateTowerRules.CannonTower, 26, 30);
        tesla.Damage = 120;
        string dir = Program.NewTempFolder("late46");
        w.A.Units.Save(dir);
        w.A.Buildings.Save(dir);
        var units = new UnitStore();
        units.Load(dir);
        var buildings = new BuildingStore();
        buildings.Load(dir);
        Assert.True(units.Get(drone.Id)?.Kind == FlightRules.Drone && units.Get(foe.Id)?.Kind == WarbandRules.BanditDrone, "drones");
        Assert.True(buildings.Get(tesla.Id) is { Damage: 120 } && buildings.All.Any(b => b.Def == LateTowerRules.CannonTower), "towers");
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new EventMsg(new TeslaFlashEvent(7, new List<long> { 3, 5 }))), out var m, out _)
                    && ((EventMsg)m).Event is TeslaFlashEvent { Tower: 7 } e && e.Units.SequenceEqual(new long[] { 3, 5 }), "codec");
    }

    // ---------------------------------------------------------------- raids

    /// <summary>A grown colony of the age (200, 300, 450, 675 workers from the Mechanik on).</summary>
    static ColonyFacts Colony(int age, bool defended = true)
    {
        int late = age - TechDatabase.AgeIndex("age.mechanics");
        return new ColonyFacts(Math.Max(120, (int)(200 * Math.Pow(1.5, late))), 120 + Math.Max(0, late) * 80, age, defended ? 20 : 0, defended ? 5 : 0, defended ? 1 : -1, defended ? 60 : 0);
    }

    static void Plans()
    {
        LoadData();
        int mech = TechDatabase.AgeIndex("age.mechanics"), last = TechDatabase.AgeIndex("age.gnometech");
        bool print = Environment.GetEnvironmentVariable("CORETESTS_RAIDS") == "1";
        double before = 0;
        for (int age = mech - 1; age <= last; age++)
        {
            var with = Colony(age);
            var without = Colony(age, false);
            var plan = ThreatRules.Plan(with, EnemyMode.Normal);
            var bare = ThreatRules.Plan(without, EnemyMode.Normal);
            double cost = ThreatRules.CostOf(plan), plain = ThreatRules.CostOf(bare);
            if (print) Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"     age {age + 1}: {with.Workers} workers: {cost:0.#} points, {plan.Total} raiders ({string.Join(" ", plan.Kinds().GroupBy(k => k).Select(g => $"{g.Count()}×{g.Key}"))}); undefended {plain:0.#} points, {bare.Total}"));
            Assert.True(cost > before, $"age {age + 1}: stronger than the age before ({cost:0.#} > {before:0.#})");
            Assert.True(cost <= AgeRules.RaidMaxPoints(age, EnemyDatabase.Raids) + 1 && plan.Total <= AgeRules.RaidMaxUnits(age, EnemyDatabase.Raids), "within its limits");
            Assert.True(plain >= cost * 0.6, $"age {age + 1}: 20 soldiers, 5 towers and walls attract only little more ({plain:0.#} of {cost:0.#})");
            Assert.True(plan.Ironclads + plan.Drones <= plan.Total / 2, "still mostly ordinary bandits");
            before = cost;
        }
        Assert.Equal(0, ThreatRules.Plan(Colony(mech - 1), EnemyMode.Normal).Ironclads, "none before the Mechanik");
        Assert.True(ThreatRules.Plan(Colony(last), EnemyMode.Normal) is { Drones: > 0, Ironclads: > 0 }, "both in the last age");
    }

    sealed record Fight(string Name, int Soldiers, int Lost, int Raiders, int RaidersLeft, int BuildingsLost, double TcHealth, double Seconds);

    /// <summary>
    /// The raid of the age comes from the east; the colony has 4 Krieger, 4 Speerträger, 4 Ritter and 4 Armbrustschützen at home,
    /// two manned Steintürme and the late means the age offers (if <paramref name="late"/>).
    /// </summary>
    static Fight Raid(int age, bool late, bool troops = true)
    {
        var w = Setup(0, 14, TechDatabase.Ages[age].Id);
        int steam = TechDatabase.AgeIndex("age.steam");
        Manned(w, DefenseRules.StoneTower, 16, -10);
        Manned(w, DefenseRules.StoneTower, 16, 14);
        if (late && age >= steam) Manned(w, LateTowerRules.CannonTower, 12, 2);
        if (late && age > steam)
        {
            Power(w, 10, 8);
            Build(w, LateTowerRules.TeslaTower, 16, 6);
            Build(w, LateTowerRules.TeslaTower, 16, -2);
        }
        foreach (var (x, z) in new[] { (8, -14), (8, 20), (-12, 0), (-12, 12), (0, -14) }) Build(w, VillageRules.House, x, z);
        var mine = new List<Unit>();
        if (troops)
        {
            var kinds = new[] { MilitaryRules.Warrior, MilitaryRules.Spearman, MilitaryRules.Knight, MilitaryRules.Crossbow };
            for (int i = 0; i < 16; i++) mine.Add(Spawn(w, kinds[i % 4], 12 + i % 4 * 1.5, -5 + i / 4 * 4));
            if (late && age > steam + 1)
                for (int i = 0; i < 3; i++) mine.Add(Spawn(w, FlightRules.Drone, 9, -4 + i * 4));
        }
        int buildings = w.A.Buildings.All.Count(b => b.Level == 0);
        var plan = ThreatRules.Plan(Colony(age), EnemyMode.Normal);
        w.A.Handle(Me, new DebugTroopsCommand("raid-plan", JsonSerializer.Serialize(plan), 85, 2));
        List<Unit> Raiders() => w.A.Units.All.Where(CombatRules.IsHostile).ToList();
        int came = Raiders().Count;
        Assert.Equal(plan.Total, came, "the raid came");
        double start = w.A.Changes.Now;
        Run(w, 240, () => Raiders().Count == 0);
        int lost = mine.Count(u => w.A.Units.Get(u.Id) == null);
        int standing = w.A.Buildings.All.Count(b => b.Level == 0);
        return new Fight($"age {age + 1} {(late ? "late means" : "old means")}{(troops ? "" : ", no troops")}", mine.Count, lost, came, Raiders().Count, buildings - standing,
            DefenseRules.Health(w.Tc) / DefenseRules.MaxHealth(w.Tc), w.A.Changes.Now - start);
    }

    static void Raids()
    {
        LoadData();
        bool print = Environment.GetEnvironmentVariable("CORETESTS_RAIDS") == "1";
        int mech = TechDatabase.AgeIndex("age.mechanics"), last = TechDatabase.AgeIndex("age.gnometech");
        for (int age = mech; age <= last; age++)
        {
            var fights = new List<Fight> { Raid(age, false) };
            if (age > mech) fights.Add(Raid(age, true));
            if (print) fights.Insert(0, Raid(age, true, troops: false));
            if (print) foreach (var f in fights) Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"     {f.Name}: {f.Raiders} raiders, {f.RaidersLeft} left after {f.Seconds:0} s; {f.Lost} of {f.Soldiers} soldiers lost; {f.BuildingsLost} buildings lost"));
            var best = fights[^1];
            Assert.True(best.RaidersLeft == 0, $"{best.Name}: beaten off");
            Assert.True(best.Lost <= best.Soldiers * 2 / 3 && best.BuildingsLost <= 1, $"{best.Name}: manageable ({best.Lost} soldiers, {best.BuildingsLost} buildings lost)");
            if (age > mech) Assert.True(best.Seconds <= fights[^2].Seconds + 5 && best.Lost <= fights[^2].Lost, $"{best.Name}: the new means help");
        }
    }

    // ---------------------------------------------------------------- steam at night

    static void SteamNight()
    {
        var w = Setup(0, 14);
        var a = w.A;
        a.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = 3, ["craft"] = 4 });
        a.Clock = new WorldClock(1, 24 + 12, 24) { WeatherOverride = WeatherKind.Clear };
        a.NightRestEnabled = true;
        var engine = a.Buildings.Add(new Building { Def = PowerRules.SteamEngine, X = 30, Z = 30, Team = Team, Storage = new List<SlotData>() });
        Build(w, PowerRules.Pole, 37, 31);
        var tesla = Build(w, LateTowerRules.TeslaTower, 40, 30);
        Build(w, VillageRules.House, 30, 20);
        a.Village.Add(Team, Coal, 60);
        var f = engine.GetFootprint();
        a.SpawnWorker(Team, f.CenterX, f.Z0 - 1.5);
        for (int i = 0; i < 2; i++) a.SpawnWorker(Team, 20 + i, 25); // carriers
        // They fill the bunker from the stockpile during the day.
        Run(w, 240, () => PowerRules.StoredFuelSeconds(engine, BuildingDatabase.Get(engine.Def)) >= SmeltRules.BoilerFuelAhead - 120 && engine.Power > 0.99f);
        double store = PowerRules.StoredFuelSeconds(engine, BuildingDatabase.Get(engine.Def));
        Assert.True(store >= SmeltRules.BoilerFuelAhead - 120, $"the bunker is filled by day ({store:0} s)");
        double day = 24 * 60, night = day * 8 / 24;
        Assert.True(SmeltRules.BoilerFuelAhead >= night, "enough for the hours everybody sleeps");
        a.Clock.TotalHours += 12; // midnight
        Run(w, 90, () => a.Units.All.Where(x => x.Team == Team).All(x => x.Activity == UnitActivity.Inside));
        Assert.True(a.WorkersAt(engine.Id) == 0, "the stoker sleeps");
        var foe = Enemy(w, WarbandRules.BanditIronclad, 41, 46);
        a.Units.Get(foe.Id).X = 41;
        StandStill();
        bool gap = false;
        int flashes = a.TeslaFlashes;
        for (int i = 0; i < 12; i++)
        {
            Run(w, 30);
            gap |= engine.Power < 0.99f;
            if (a.Units.Get(foe.Id) == null)
            {
                foe = Enemy(w, WarbandRules.BanditIronclad, 41, 46);
            }
        }
        Assert.True(!gap && a.TeslaFlashes >= flashes + 50 && a.HasRequiredPower(tesla), $"six minutes of fight in the night, always power ({a.TeslaFlashes - flashes} flashes)");
        Assert.True(PowerRules.StoredFuelSeconds(engine, BuildingDatabase.Get(engine.Def)) > 100, "and more in store");
    }
}
