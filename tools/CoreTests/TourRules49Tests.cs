using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.49 (test rebuild, package J): rules and numbers that only slow tour steps proved, run against GameAuthority on
/// simulated time. The expected numbers are the ones the game tells the player (descriptions in data/buildings.json and
/// data/skills.json, help in data/wiki.json), written out here and not taken from the constants of the code, so a changed
/// constant fails. Which tour check each test stands for: plan43/TESTUMBAU49-J.md.
/// </summary>
public static class TourRules49Tests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam, Foe = 5;
    const double Step = GameAuthority.TickSeconds; // as in the game: one unit step per tick

    public static void Register(Action<string, Action> add)
    {
        add("tour49: towers shoot as far as their texts say (20, 28, 30, 30, 20 m), the cannon not below 4 m", TowerRanges);
        add("tour49: the Katapult throws from 36 m without a step, from farther it drives up, below 9 m it backs off", CatapultRange);
        add("tour49: every kind of melee enemy: the blow lands exactly when the swing sent to the players ends", EnemyStrikes);
        add("tour49: hero as leader: 15 m, 10 % damage, 5 % work; the three orders reach 40/20/20 m for 20/12/15 s", LeaderNumbers);
        add("tour49: Wirbelschlag reaches 3.5 m, Kampfschrei makes the hero hit 25 % harder for 30 s", HeroAbilities);
        add("tour49: three Krieger and two archers beat three bandits, at least three survive and learn", SoldiersBeatBandits);
        add("tour49: two Reiter charge and beat two bandits", RidersBeatBandits);
        add("tour49: a Krieger catches and hits a skeleton that keeps running away", SoldierAfterFleeing);
        add("tour49: cannon and Teslaturm beat three Panzerbanditen before they reach the towers", LateTowersHold);
        add("tour49: a building stops working below 20 % of its health, not at 21 %", WreckedLimit);
        add("tour49: sites up to 100 m from the hero, not at 110 m", SiteReach);
        add("tour49: drones serve up to 60 m around the port and have 4, 6 and 8 machines", DroneRange);
        add("tour49: Feierabend from 22 to 5 o'clock", NightHours);
    }

    // ---------------------------------------------------------------- world

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
        public int Count<T>() where T : GameEvent => Events.OfType<T>().Count();
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts) { facts = default; return false; }
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) => Array.Empty<(ResourceId, NodeFacts)>();
    }

    static string Read(string f) => File.ReadAllText(Path.Combine(Program.DataFolder, f));

    static void LoadData()
    {
        Program.LoadRealData();
        AttributeDatabase.LoadFromJson(Read("attributes.json"));
        SkillDatabase.LoadFromJson(Read("skills.json"));
        BuildingDatabase.LoadFromJson(Read("buildings.json"));
        EnemyDatabase.LoadFromJson(Read("enemies.json"));
        TechDatabase.LoadTechsFromJson(Read("techs.json"));
    }

    static (GameAuthority A, Sink S) World(double heroX = 0, double heroZ = 0)
    {
        LoadData();
        var s = new Sink();
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = s, GroundAt = (_, _) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false, TroopUpkeep = false, AllowDebugCommands = true,
        };
        a.AddPlayer(Me, new Inventory(24), heroX, heroZ);
        a.SetPlayerId(Me, "p1");
        a.Tech.Team(Team).Age = "age.gnometech";
        a.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = 0, ["craft"] = 0 });
        return (a, s);
    }

    /// <summary>Simulated time; returns the seconds until the condition held, or -1.</summary>
    static double Run(GameAuthority a, double seconds, Func<bool> until = null)
    {
        int ticks = (int)Math.Round(seconds / Step);
        for (int i = 1; i <= ticks; i++)
        {
            a.Changes.Now += Step;
            a.Tick(Step);
            if (until?.Invoke() == true) return i * Step;
        }
        return -1;
    }

    static Building Put(GameAuthority a, string def, int x, int z, int team = Team) =>
        a.Buildings.Add(new Building { Def = def, X = x, Z = z, Team = team, Storage = BuildingDatabase.Get(def).StorageSlots > 0 ? new List<SlotData>() : null });

    static Unit Enemy(GameAuthority a, string kind, double x, double z) => a.Units.Get(a.SpawnEnemy(kind, x, z, x, z));
    static bool Alive(GameAuthority a, Unit u) => a.Units.Get(u.Id) != null;
    static double Dist(Unit a, Unit b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    static void Garrison(GameAuthority a, Building tower, int crew)
    {
        var f = tower.GetFootprint();
        var ids = Enumerable.Range(0, crew).Select(i => a.SpawnSoldier(Team, MilitaryRules.Archer, f.CenterX - 1 + i, f.Z0 - 2).Id).ToList();
        a.Handle(Me, new TroopCommand(ids, "garrison", Target: tower.Id));
        Run(a, 30, () => tower.Garrison >= crew);
        Assert.Equal(crew, tower.Garrison, tower.Def + ": crew");
    }

    /// <summary>The text the player reads names this number (so text, test and game stay together).</summary>
    static void Says(string def, params string[] parts)
    {
        string text = BuildingDatabase.Get(def).Description;
        foreach (string p in parts) Assert.True(text.Contains(p), $"{def} says '{p}': {text}");
    }

    // ---------------------------------------------------------------- towers and catapult

    static void TowerRanges()
    {
        foreach (var (def, metres, least, crew, text) in new[]
        {
            (DefenseRules.Watchtower, 20.0, 0.0, 1, "20 m"), (DefenseRules.StoneTower, 28.0, 0.0, 2, "28 m"), ("building.castle", 30.0, 0.0, 2, "30 m"),
            (LateTowerRules.CannonTower, 30.0, 4.0, 2, "30 m"), (LateTowerRules.TeslaTower, 20.0, 0.0, 0, "20 m"),
        })
        {
            var (a, _) = World(0, -40);
            try
            {
                Says(def, text);
                var k = EnemyDatabase.Get(CombatRules.Bandit);
                (k.Speed, k.Damage, k.Health) = (0f, 0f, 100_000f); // a target that stands still and stays
                var tower = Put(a, def, 0, 0);
                if (crew > 0) Garrison(a, tower, crew);
                else
                {
                    Put(a, PowerRules.Pole, -4, 0);
                    foreach (int z in new[] { -4, 0, 4 }) a.InsertInto(Put(a, PowerRules.BurnerGenerator, -8, z), "item.wood", 50); // 3 × 16 kW for 30 kW
                }
                var f = tower.GetFootprint();
                float HitAt(double d)
                {
                    var e = Enemy(a, CombatRules.Bandit, f.CenterX, f.CenterZ + d);
                    Run(a, 15);
                    float damage = e.Damage;
                    a.RemoveUnit(e.Id);
                    Run(a, 3); // what is still in the air lands
                    return damage;
                }
                Assert.True(HitAt(metres - 1) > 0, $"{def}: hits at {metres - 1} m");
                Assert.Equal(0f, HitAt(metres + 1.5), $"{def}: nothing at {metres + 1.5} m");
                if (least > 0)
                {
                    Says(def, "4 m");
                    Assert.Equal(0f, HitAt(least - 0.8), $"{def}: nothing at {least - 0.8} m");
                    Assert.True(HitAt(least + 1.5) > 0, $"{def}: hits at {least + 1.5} m");
                }
            }
            finally { LoadData(); }
        }
    }

    static void CatapultRange()
    {
        // wiki "Katapult": "wirft Steine bis 36 m, unter 9 m nicht".
        foreach (var (start, drives) in new[] { (35.0, false), (42.0, true), (10.0, false), (5.0, true) })
        {
            var (a, _) = World(40, 90);
            a.PvpEnabled = true;
            a.Teams.Relation(Team, Foe).Stance = DiplomacyStance.War;
            var tower = Put(a, DefenseRules.StoneTower, 60, 60, Foe);
            var f = tower.GetFootprint();
            var cat = a.SpawnSoldier(Team, MilitaryRules.Catapult, f.X0 - start, f.CenterZ);
            double x0 = cat.X;
            a.Handle(Me, new UnitOrderCommand(new List<long> { cat.Id }, UnitOrder.Build, f.CenterX, f.CenterZ, null, tower.Id));
            Assert.True(Run(a, 120, () => a.StonesThrown > 0) > 0, $"from {start} m: throws");
            // The range counts to the spot where the stone lands, a little inside the edge of the building.
            var (ax, az) = CatapultRules.AimAt(f, cat.X, cat.Z);
            double d = Math.Sqrt((ax - cat.X) * (ax - cat.X) + (az - cat.Z) * (az - cat.Z));
            Assert.True(d is >= 9 - 0.05 and <= 36 + 0.05, $"from {start} m: thrown at {d:0.0} m, allowed are 9 to 36");
            Assert.True(Math.Abs(cat.X - x0) > 1 == drives, $"from {start} m: moved {Math.Abs(cat.X - x0):0.0} m, expected to drive: {drives}");
        }
    }

    // ---------------------------------------------------------------- blows

    static void EnemyStrikes()
    {
        LoadData();
        var kinds = EnemyDatabase.Data.Kinds.Where(k => k.Damage > 0 && k.Range <= 0 && k.Id != WarbandRules.BanditRam).Select(k => k.Id).ToList();
        Assert.True(kinds.Contains(CombatRules.Wolf) && kinds.Contains("cave_troll") && kinds.Count >= 6, "kinds: " + string.Join(", ", kinds));
        foreach (string kind in kinds)
        {
            var (a, s) = World();
            var e = Enemy(a, kind, 1.6, 0);
            int hits = 0, open = 0;
            double due = 0;
            Run(a, 30, () =>
            {
                if (a.VitalsOf(Me).Health < 60) a.VitalsOf(Me).Set(100, 100, 100); // stays standing
                foreach (var ev in s.Events)
                {
                    if (ev is CombatHitEvent h && h.By == e.Id && h.TargetNet == Me)
                    {
                        Assert.Equal(1, open, $"{kind}: a blow without a swing before it");
                        double late = a.Changes.Now - due;
                        Assert.True(late > -1e-6 && late <= Step + 1e-6, $"{kind}: the blow lands {late:0.000} s after the end of its wind-up");
                        (hits, open) = (hits + 1, 0);
                    }
                    if (ev is UnitStrikeEvent st && st.Unit == e.Id) (open, due) = (1, a.Changes.Now + st.Windup);
                }
                s.Events.Clear();
                return hits >= 2;
            });
            Assert.True(hits >= 2, $"{kind}: {hits} blows in 30 s");
        }
    }

    // ---------------------------------------------------------------- the hero

    static void LeaderNumbers()
    {
        // wiki "leader": "im Umkreis von 15 m ... 10 % mehr Schaden ... Arbeiter dort arbeiten 5 % schneller".
        var (a, _) = World();
        var near = a.SpawnSoldier(Team, MilitaryRules.Warrior, 14, 0);
        var far = a.SpawnSoldier(Team, MilitaryRules.Warrior, 0, 16.5);
        var worker = a.Units.Get(a.SpawnWorker(Team, -14, 0));
        var idle = a.Units.Get(a.SpawnWorker(Team, 0, -16.5));
        Run(a, 0.6);
        Assert.Near(1.10, a.LeaderDamage(near), 1e-9, "14 m: soldier + 10 %");
        Assert.Near(1, a.LeaderDamage(far), 1e-9, "16.5 m: nothing");
        Assert.Near(1.05, a.WorkAuraFactor(worker), 1e-9, "14 m: worker + 5 %");
        Assert.Near(1, a.WorkAuraFactor(idle), 1e-9, "16.5 m: nothing");

        // skills.json, "leader"/"orders": the descriptions of the three orders.
        foreach (var (order, radius, seconds, text) in new[]
        {
            (LeaderOrder.Rally, 40.0, 20.0, "40 m"), (LeaderOrder.Charge, 20.0, 12.0, "20 m"), (LeaderOrder.Hold, 20.0, 15.0, "20 m"),
        })
        {
            var o = LeaderRules.Order(order);
            Assert.True(o.Description.Contains(text) && o.Description.Contains($"{seconds:0} s"), order + " says: " + o.Description);
            (a, _) = World();
            var hears = a.SpawnSoldier(Team, MilitaryRules.Warrior, radius - 1, 0);
            var deaf = a.SpawnSoldier(Team, MilitaryRules.Warrior, 0, radius + 1.5);
            if (order == LeaderOrder.Charge)
            {
                var k = EnemyDatabase.Get(CombatRules.Bandit);
                (k.Speed, k.Damage, k.Health) = (0f, 0f, 100_000f);
                Enemy(a, CombatRules.Bandit, radius + 4, 0);
            }
            a.Handle(Me, new HeroOrderCommand(order));
            Run(a, 0.6);
            Assert.True(a.LeaderOrderOf(hears) == order && a.LeaderOrderOf(deaf) == null, $"{order}: {radius - 1} m hears it, {radius + 1.5} m not");
            if (order == LeaderOrder.Charge) Assert.Near(1.20, a.LeaderSpeed(hears), 1e-9, "Angriff: 20 % faster");
            if (order == LeaderOrder.Hold) Assert.Near(0.70, a.LeaderTaken(hears), 1e-9, "Halten: 30 % less damage");
            a.UpdatePosition(Me, hears.X, hears.Z, false);
            Run(a, 0.6);
            if (order == LeaderOrder.Charge) Assert.Near(1.35, a.LeaderDamage(hears), 1e-9, "Angriff: 10 % aura + 25 %");
            Run(a, seconds - 2.2);
            Assert.Equal(order, a.LeaderOrderOf(hears), $"{order}: still on after {seconds - 1:0} s");
            Run(a, 2);
            Assert.Equal(null, a.LeaderOrderOf(hears), $"{order}: over after {seconds + 1:0} s");
        }
        LoadData();
    }

    static void HeroAbilities()
    {
        var (a, _) = World();
        var k = EnemyDatabase.Get(CombatRules.Bandit);
        (k.Speed, k.Damage, k.Health) = (0f, 0f, 100_000f);
        try
        {
            a.Handle(Me, new DebugHeroXpCommand(SkillRules.XpToReach(12)));
            foreach (string n in new[] { "fighter.strength", "fighter.whirl", "builder.hands", "builder.foreman", "builder.warcry" }) a.Handle(Me, new LearnSkillCommand(n));
            double body = k.Radius;
            var near = Enemy(a, CombatRules.Bandit, 3.4 + body, 0);
            var far = Enemy(a, CombatRules.Bandit, -(3.7 + body), 0);
            a.Handle(Me, new UseAbilityCommand(AbilityDef.Whirl));
            float plain = near.Damage;
            Assert.True(plain > 0, "3.4 m: hit");
            Assert.Equal(0f, far.Damage, "3.7 m: not");
            // Kampfschrei: the next whirl hits 25 % harder, after 30 s the plain way again.
            Run(a, 15.2);
            a.Handle(Me, new UseAbilityCommand(AbilityDef.WarCry));
            float before = near.Damage;
            a.Handle(Me, new UseAbilityCommand(AbilityDef.Whirl));
            Assert.Near(plain * 1.25, near.Damage - before, plain * 0.01, "25 % harder with the Kampfschrei");
            Run(a, 29);
            Assert.True(a.WarCryActive(Me), "29 s: still on");
            Run(a, 1.2);
            Assert.False(a.WarCryActive(Me), "30 s: over");
            before = near.Damage;
            a.Handle(Me, new UseAbilityCommand(AbilityDef.Whirl));
            Assert.Near(plain, near.Damage - before, 0.01, "plain again");
        }
        finally { LoadData(); }
    }

    // ---------------------------------------------------------------- fights

    /// <summary>Lets the soldiers fight; whoever stands idle is sent at the next enemy, as the player would do.</summary>
    static double Fight(GameAuthority a, List<Unit> troops, List<Unit> foes, double seconds) => Run(a, seconds, () =>
    {
        var left = foes.Where(f => Alive(a, f)).ToList();
        if (left.Count == 0) return true;
        foreach (var u in troops.Where(u => Alive(a, u) && u.Order == UnitOrder.Idle))
        {
            var t = left.OrderBy(f => Dist(u, f)).First();
            a.Handle(Me, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Attack, t.X, t.Z, null, t.Id));
        }
        return false;
    });

    static void SoldiersBeatBandits()
    {
        var (a, s) = World(0, -12);
        var troops = new List<Unit>();
        for (int i = 0; i < 3; i++) troops.Add(a.SpawnSoldier(Team, MilitaryRules.Warrior, i * 1.5, 0));
        for (int i = 0; i < 2; i++) troops.Add(a.SpawnSoldier(Team, MilitaryRules.Archer, i * 1.5, -2));
        var foes = Enumerable.Range(0, 3).Select(i => Enemy(a, CombatRules.Bandit, i * 1.5, 13)).ToList();
        double t = Fight(a, troops, foes, 60);
        int alive = troops.Count(u => Alive(a, u));
        Assert.True(t > 0, $"all bandits fall within a minute ({foes.Count(f => Alive(a, f))} left)");
        Assert.True(alive >= 3, $"{alive} of 5 soldiers live");
        Assert.True(troops.Where(u => Alive(a, u)).Sum(u => u.Xp) > 0, "experience");
        Assert.True(s.Count<TroopArrowEvent>() > 0, "the archers shot");
    }

    static void RidersBeatBandits()
    {
        var (a, _) = World(4, -10);
        var troops = Enumerable.Range(0, 2).Select(i => a.SpawnSoldier(Team, "troop.cavalry", i * 2, 0)).ToList();
        var foes = Enumerable.Range(0, 2).Select(i => Enemy(a, CombatRules.Bandit, i * 1.5, 14)).ToList();
        double t = Fight(a, troops, foes, 60);
        Assert.True(a.TroopCharges > 0, "a charge");
        Assert.True(t > 0 && troops.Any(u => Alive(a, u)), $"the bandits fall ({t:0.0} s), Reiter alive {troops.Count(u => Alive(a, u))}");
    }

    static void SoldierAfterFleeing()
    {
        // The skeleton (slower than a Krieger) always runs straight away from him, as in the tour step chase40.
        var (a, _) = World(-60, -60);
        var u = a.SpawnSoldier(Team, MilitaryRules.Warrior, 0, 0);
        var k = EnemyDatabase.Get("skeleton");
        Assert.True(k.Speed < MilitaryRules.Get(MilitaryRules.Warrior).Speed, "the prey is slower");
        double speed = k.Speed * UnitRules.Speed;
        (k.Speed, k.Damage) = (0f, 0f); // moved by the test
        try
        {
            var e = Enemy(a, "skeleton", 3.5, 0);
            a.Handle(Me, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Attack, e.X, e.Z, null, e.Id));
            double ran = 0;
            int blows = 0;
            float last = 0;
            Run(a, 20, () =>
            {
                double d = Math.Max(0.1, Dist(u, e));
                e.X += (e.X - u.X) / d * speed * Step;
                e.Z += (e.Z - u.Z) / d * speed * Step;
                ran += speed * Step;
                if (e.Damage > last) blows++;
                last = e.Damage;
                return !Alive(a, e);
            });
            Assert.True(blows >= 2 || !Alive(a, e), $"{blows} blows while it ran {ran:0} m");
            Assert.True(ran > 3, $"it did run ({ran:0.0} m)");
        }
        finally { LoadData(); }
    }

    static void LateTowersHold()
    {
        var (a, s) = World(0, -30);
        var cannon = Put(a, LateTowerRules.CannonTower, -5, 0);
        var tesla = Put(a, LateTowerRules.TeslaTower, 3, 0);
        Put(a, PowerRules.Pole, 1, -3);
        foreach (int x in new[] { -2, 2, 6 }) a.InsertInto(Put(a, PowerRules.BurnerGenerator, x, -7), "item.wood", 30);
        Garrison(a, cannon, 2);
        var foes = new[] { (-1.0, 20.0), (1.0, 20.6), (2.4, 21.6) }.Select(p => Enemy(a, WarbandRules.BanditIronclad, p.Item1, p.Item2)).ToList();
        double t = Run(a, 60, () => foes.All(f => !Alive(a, f)));
        Assert.True(t > 0, $"three Panzerbanditen fall within a minute ({foes.Count(f => Alive(a, f))} left)");
        Assert.True(a.BallsLanded > 0 && a.TeslaFlashes > 0, $"by balls ({a.BallsLanded}) and flashes ({a.TeslaFlashes})");
        Assert.True(s.Events.OfType<TeslaFlashEvent>().Any(e => e.Units.Count > 1), "a flash jumps");
        Assert.True(cannon.Damage == 0 && tesla.Damage == 0, $"the towers are unhurt ({cannon.Damage:0}, {tesla.Damage:0})");
    }

    // ---------------------------------------------------------------- buildings

    static void WreckedLimit()
    {
        var (a, _) = World();
        var tc = Put(a, VillageRules.TownCenter, 10, 0);
        float max = DefenseRules.MaxHealth(tc);
        foreach (var (left, works) in new[] { (0.21f, true), (0.19f, false) })
        {
            tc.Damage = max * (1 - left);
            Assert.Equal(works, a.IsDropOff(tc), $"{left:P0} health: takes goods");
            int refused = a.WreckedRefusals;
            a.Handle(Me, new TrainUnitCommand(tc.Id, 1));
            Assert.Equal(works ? refused : refused + 1, a.WreckedRefusals, $"{left:P0} health: refuses to train");
        }
    }

    static void SiteReach()
    {
        // wiki: "Baustellen setzt du bis 100 m um den Helden und überall am Dorf".
        foreach (var (metres, ok) in new[] { (98, true), (110, false) })
        {
            var (a, _) = World();
            a.ConstructionSites = _ => true;
            foreach (string item in new[] { "item.wood", "item.stone", "item.planks" }) a.VillageDeposit(Team, item, 150);
            a.Handle(Me, new PlaceBuildingCommand(VillageRules.Storehouse, metres, 0, 0));
            Assert.Equal(ok ? 1 : 0, a.Buildings.All.Count(b => b.Def == VillageRules.Storehouse), $"a site {metres} m from the hero");
        }
    }

    static void DroneRange()
    {
        LoadData();
        Says(DroneRules.Port, "60 m", "Vier Drohnen", "6 / 8");
        PowerNeedRules.SetForTest(DroneRules.Port, 0); // power is not the question here
        try
        {
            foreach (var (gap, served) in new[] { (57, true), (64, false) })
            {
                var (a, _) = World();
                a.Tech.Team(Team).Researched.Add("tech.drone_port");
                a.Tech.Raise(Team);
                PowerNeedRules.SetForTest(DroneRules.Port, 0);
                a.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["craft"] = 0, ["transport"] = JobRules.MaxPriority });
                Put(a, VillageRules.TownCenter, 0, 0);
                var port = Put(a, DroneRules.Port, 14, 0);
                var f = port.GetFootprint();
                // The near edge of the sawmill lies this far from the middle of the port.
                var mill = Put(a, SawmillRules.Sawmill, (int)Math.Ceiling(f.CenterX) + gap, 0);
                a.Village.Add(Team, SawmillRules.Wood, 100);
                Run(a, 90, () => GameAuthority.StoredCount(mill, SawmillRules.Wood) > 0);
                Assert.Equal(served, GameAuthority.StoredCount(mill, SawmillRules.Wood) > 0, $"a mill {mill.GetFootprint().DistanceTo(f.CenterX, f.CenterZ):0.0} m away gets wood");
                foreach (var (tier, count) in new[] { (0, 4), (1, 6), (2, 8) })
                {
                    port.Tier = tier;
                    Run(a, 1.5);
                    Assert.Equal(count, port.Drones.Count, $"drones at level {tier + 1}");
                }
            }
        }
        finally { LoadData(); }
    }

    static void NightHours()
    {
        // wiki: "Von 22 bis 5 Uhr schlafen die Arbeiter".
        var (a, _) = World();
        a.NightRestEnabled = true;
        foreach (var (hour, rests) in new[] { (21.9, false), (22.05, true), (2.0, true), (4.9, true), (5.05, false), (12.0, false) })
        {
            a.Clock = new WorldClock(1, 24 + hour, 24) { WeatherOverride = WeatherKind.Clear };
            Assert.Equal(rests, a.NightRestNow, $"Feierabend at {hour:0.00}");
        }
    }
}
