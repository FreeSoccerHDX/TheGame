using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.30 military: troop kinds and buildings, training (costs, housing, queue, cancel, rally), combat math
/// (ranks, armour, research, hunger), soldiers fighting bandits and wolves, archers' arrows, commands (team rule,
/// stance, hold, patrol), upkeep, saves and codecs.</summary>
public static class MilitaryTests
{
    const int Me = NetConst.HostNetId, Other = 7;
    const int Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood", Stone = "item.stone", Food = VillageRules.Food;

    public static void Register(Action<string, Action> add)
    {
        add("military: troop kinds, Kaserne and Schießstand train, troop research in the Kriegsakademie (0.37)", Data);
        add("military: training pays from the stockpile, needs housing, queue, cancel refunds, rally point", Training);
        add("military: only the own team trains; the hero must stand at the building", TrainingRules);
        add("military: combat math (ranks, armour, research, spears vs wolves, hunger)", CombatMath);
        add("military: soldiers fight bandits near them and gain experience", FightBandits);
        add("military: archers shoot wolves from afar (arrow events to players nearby)", Archers);
        add("military: commands: move, attack, stance, hold, patrol; same team yes, other faction refused", Commands);
        add("military: upkeep in Nahrung, hungry troops hit weaker", Upkeep);
        add("military: troops and queues saved (sync = capture), old saves load, codecs", Saves);
    }

    // ---------------------------------------------------------------- fixtures

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public string LastNoticeTo(int netId) => Events.Where(x => x.To == netId).Select(x => x.Event).OfType<NoticeEvent>().LastOrDefault()?.Text;
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static void LoadData()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
    }

    sealed class World
    {
        public GameAuthority A;
        public Sink S;
        public Building Tc, Barracks, Range;
    }

    /// <summary>Town centre (4×4) at (0, 0), Kaserne (3×3) at (8, 0), Schießstand (4×3) at (0, 8); the hero at the Kaserne.</summary>
    static World Setup()
    {
        LoadData();
        var w = new World { S = new Sink() };
        w.A = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = w.S, GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false,
        };
        w.A.AddPlayer(Me, new Inventory(24), 9.5, -1);
        w.A.AddPlayer(Other, new Inventory(24), 9.5, -1.5);
        w.A.SetPlayerId(Me, "p1");
        w.A.SetPlayerId(Other, "p2");
        w.Tc = w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        w.Barracks = w.A.Buildings.Add(new Building { Def = MilitaryRules.Barracks, X = 8, Z = 0, Team = Team });
        w.Range = w.A.Buildings.Add(new Building { Def = MilitaryRules.ArcheryRange, X = 0, Z = 8, Team = Team });
        w.A.AllowDebugCommands = true;
        foreach (var tech in new[] { MilitaryRules.TechSpearman, MilitaryRules.TechArcher }) w.A.Tech.Team(Team).Researched.Add(tech);
        w.A.Village.Add(Team, Food, 400); // below the storage capacity (refunds are clamped to it)
        w.A.Village.Add(Team, Wood, 200);
        w.A.Village.Add(Team, Stone, 150);
        foreach (var weapon in new[] { GearRules.Sword, GearRules.Spear, GearRules.Bow }) w.A.Village.Add(Team, weapon, 10); // 0.34: training costs a weapon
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

    static List<Unit> SoldiersOf(World w, string kind = null) =>
        w.A.Units.All.Where(u => MilitaryRules.IsSoldier(u) && (kind == null || u.Kind == kind)).ToList();

    // ---------------------------------------------------------------- tests

    static void Data()
    {
        LoadData();
        Assert.Equal(9, MilitaryRules.Kinds.Count, "nine troop kinds (0.45: Armbrustschütze, Ritter, Katapult; 0.46: Kampfdrohne)");
        var barracks = BuildingDatabase.Get(MilitaryRules.Barracks);
        var range = BuildingDatabase.Get(MilitaryRules.ArcheryRange);
        Assert.True(barracks != null && range != null, "Kaserne and Schießstand exist");
        Assert.True(range.Name == "Schießstand" && range.Cost.Count > 0 && range.Health > 0, "Schießstand data");
        Assert.True(MilitaryRules.TrainsTroops(barracks) && MilitaryRules.TrainsTroops(range), "both train troops");
        Assert.False(MilitaryRules.TrainsTroops(BuildingDatabase.Get(VillageRules.TownCenter)), "town centre trains workers, not troops");
        Assert.Equal("troop.warrior,troop.spearman,troop.ram,troop.catapult", string.Join(",", MilitaryRules.TrainedAt(MilitaryRules.Barracks).Select(k => k.Id)), "Kaserne: Krieger, Speerträger, Rammbock, Katapult (0.45)");
        Assert.Equal("troop.archer,troop.crossbow,troop.combat_drone", string.Join(",", MilitaryRules.TrainedAt(MilitaryRules.ArcheryRange).Select(k => k.Id)), "Schießstand: Bogenschützen");
        foreach (var k in MilitaryRules.Kinds)
        {
            Assert.True(k.Health > 0 && (k.Damage > 0 || k.BuildingDamage > 0) && k.AttackSeconds > 0 && k.TrainSeconds > 0 && k.Upkeep > 0, $"{k.Id}: stats");
            Assert.True(k.Cost.Any(c => c.Item == Food) && k.Cost.All(c => c.Amount > 0), $"{k.Id}: costs Nahrung");
            Assert.True(!string.IsNullOrEmpty(k.Name) && !string.IsNullOrEmpty(k.Description) && MilitaryRules.StatsText(k).Length > 0, $"{k.Id}: texts");
            Assert.True(MilitaryRules.IsTroopKind(k.Id) && !CombatRules.IsHostile(new Unit { Kind = k.Id, Team = Team }), $"{k.Id}: not hostile");
        }
        Assert.True(MilitaryRules.Get(MilitaryRules.Archer).Ranged && !MilitaryRules.Get(MilitaryRules.Warrior).Ranged, "archers shoot");
        var keys = new[] { MilitaryRules.KeyDamage, MilitaryRules.KeyArmour, MilitaryRules.KeyHealth, MilitaryRules.KeyRange };
        var troopTechs = TechDatabase.All.Where(t => t.Effects.Any(e => keys.Contains(e.Modifier))).ToList();
        Assert.True(troopTechs.Count >= 5, $"troop research ({troopTechs.Count})");
        Assert.True(troopTechs.All(t => t.Building == WarAcademyRules.WarAcademy), "troop research in the Kriegsakademie (0.37)");
        foreach (var k in keys)
        {
            Assert.True(troopTechs.Any(t => t.Effects.Any(e => e.Modifier == k)), $"a tech for {k}");
            Assert.False(TechRules.EffectText(new TechEffect { Modifier = k, Value = 10 }).Contains(k), $"{k}: German effect text");
        }
        Assert.False(TechRules.IsResearchBuilding(MilitaryRules.ArcheryRange), "0.37: the Schießstand only trains (its Bogenschützen are researched in the Kriegsakademie)");
    }

    static void Training()
    {
        var w = Setup();
        var a = w.A;
        int food0 = a.Village.Count(Team, Food), wood0 = a.Village.Count(Team, Wood), stone0 = a.Village.Count(Team, Stone);
        a.Handle(Me, new TrainTroopsCommand(w.Barracks.Id, MilitaryRules.Warrior, 2));
        var q = w.Barracks.Troops;
        Assert.True(q != null && q.Queue.Count == 2, "two warriors queued");
        var def = MilitaryRules.Get(MilitaryRules.Warrior);
        int Cost(string item) => def.Cost.Where(c => c.Item == item).Sum(c => c.Amount);
        Assert.Equal(food0 - 2 * Cost(Food), a.Village.Count(Team, Food), "Nahrung paid");
        Assert.Equal(wood0 - 2 * Cost(Wood), a.Village.Count(Team, Wood), "wood paid");
        Assert.Equal(stone0 - 2 * Cost(Stone), a.Village.Count(Team, Stone), "stone paid");
        Assert.True(w.S.Events.Any(e => e.Event is BuildingUpsertEvent bu && bu.Building.Id == w.Barracks.Id && bu.Building.Troops?.Queue.Count == 2), "queue sent");
        // Housing: the town centre houses 5; 2 queued + 3 more fit, the 6th is refused.
        a.Handle(Me, new TrainTroopsCommand(w.Barracks.Id, MilitaryRules.Spearman, 5));
        Assert.Equal(5, q.Queue.Count, "only as many as there is room for");
        Assert.Equal(MilitaryRules.TextNoRoom, w.S.LastNoticeTo(Me), "no room");
        Assert.Equal(MilitaryRules.TextNoRoom, MilitaryRules.TrainProblem(def, 0, 4, 1, 5, _ => 999), "rule: population + queue");
        Assert.Equal(MilitaryRules.TextQueueFull, MilitaryRules.TrainProblem(def, MilitaryRules.MaxQueue, 0, 0, 200, _ => 999), "rule: queue full");
        Assert.True(MilitaryRules.TrainProblem(def, 0, 0, 0, 200, i => i == Stone ? 3 : 999).StartsWith("Es fehlt: "), "rule: stock short");
        // Cancel the last spearman: refund.
        int foodBefore = a.Village.Count(Team, Food);
        a.Handle(Me, new TrainTroopsCommand(w.Barracks.Id, MilitaryRules.Spearman, -1));
        Assert.Equal(4, q.Queue.Count, "one cancelled");
        int spearFood = MilitaryRules.Get(MilitaryRules.Spearman).Cost.Where(c => c.Item == Food).Sum(c => c.Amount);
        Assert.True(a.Village.Count(Team, Food) >= foodBefore + spearFood - 1, $"refunded ({foodBefore} -> {a.Village.Count(Team, Food)})");
        // Rally point and training time.
        Assert.Equal(1, a.CommandTroops(Me, new TroopCommand(null, "rally", 20, -10, w.Barracks.Id)), "rally set");
        Assert.True(q.Rally && q.RallyX == 20 && q.RallyZ == -10, "rally stored");
        Unit trained = null;
        a.TroopTrained += (b, u) => trained ??= u;
        Run(w, def.TrainSeconds - 1);
        Assert.True(trained == null && q.Queue.Count == 4 && q.Progress > 0, "still training");
        Run(w, 2);
        Assert.True(trained != null && trained.Kind == MilitaryRules.Warrior && trained.Team == Team, "warrior trained");
        Assert.Equal(3, q.Queue.Count, "queue shrinks");
        Assert.True(trained.Order == UnitOrder.Move && Math.Abs(trained.GoalX - 20) < 3 && Math.Abs(trained.GoalZ + 10) < 3, "walks to the rally point");
        Assert.Equal(1, a.WorkerCount(Team), "soldiers count as population");
        Run(w, 15);
        Assert.True(Math.Abs(trained.X - 20) < 3 && Math.Abs(trained.Z + 10) < 3, $"arrived ({trained.X:0.0}, {trained.Z:0.0})");
        Assert.True(!UnitRules.CountsAsIdle(trained), "a soldier is not an idle worker");
        // Full house: training waits.
        for (int i = 0; i < 4; i++) a.SpawnWorker(Team, -5, -5 - i);
        Run(w, MilitaryRules.Get(MilitaryRules.Warrior).TrainSeconds + 2);
        Assert.Equal(MilitaryRules.TextWaitingRoom, q.Status, "waits for housing");
        // Tearing the building down refunds the queue.
        int stoneBefore = a.Village.Count(Team, Stone);
        a.Handle(Me, new RemoveBuildingCommand(w.Barracks.Id));
        Assert.True(q.Queue.Count == 0 && a.Village.Count(Team, Stone) > stoneBefore, "queue refunded on tear-down");
    }

    static void TrainingRules()
    {
        var w = Setup();
        var a = w.A;
        a.Handle(Me, new TrainTroopsCommand(w.Range.Id, MilitaryRules.Warrior, 1));
        Assert.True(w.Range.Troops?.Queue == null || w.Range.Troops.Queue.Count == 0, "no warriors at the Schießstand");
        a.Handle(Me, new TrainTroopsCommand(w.Tc.Id, MilitaryRules.Warrior, 1));
        Assert.True(w.Tc.Troops == null, "no troops at the town centre");
        a.UpdatePosition(Me, 60, 60, false);
        a.Handle(Me, new TrainTroopsCommand(w.Barracks.Id, MilitaryRules.Warrior, 1));
        Assert.True(w.Barracks.Troops == null, "too far away");
        // The second player of team 1 trains at the same Kaserne (team rule, not "who built it").
        a.Handle(Other, new TrainTroopsCommand(w.Barracks.Id, MilitaryRules.Spearman, 1));
        Assert.True(w.Barracks.Troops?.Queue.Count == 1, "same team trains");
        // After founding an own faction the Kaserne is foreign.
        a.Handle(Other, new DiplomacyCommand("found", Name: "Nordbund"));
        int t2 = a.TeamOf(Other);
        Assert.True(t2 != Team, "own faction");
        a.UpdatePosition(Other, 9.5, -1, false);
        a.Handle(Other, new TrainTroopsCommand(w.Barracks.Id, MilitaryRules.Spearman, 1));
        Assert.True(w.Barracks.Troops.Queue.Count == 1 && w.S.LastNoticeTo(Other) == DiplomacyRules.TextNotYours, "other faction refused");
        Assert.Equal(0, a.CommandTroops(Other, new TroopCommand(null, "rally", 1, 1, w.Barracks.Id)), "foreign rally refused");
    }

    static void CombatMath()
    {
        LoadData();
        var warrior = new Unit { Kind = MilitaryRules.Warrior, Team = Team };
        var spear = new Unit { Kind = MilitaryRules.Spearman, Team = Team };
        var wolf = new Unit { Kind = CombatRules.Wolf, Team = CombatRules.HostileTeam };
        var bandit = new Unit { Kind = CombatRules.Bandit, Team = CombatRules.HostileTeam };
        Assert.Equal(0, MilitaryRules.RankOf(0), "Rekrut");
        Assert.Equal(1, MilitaryRules.RankOf(3), "Soldat");
        Assert.Equal(3, MilitaryRules.RankOf(99), "Elite");
        Assert.Equal(8f, MilitaryRules.Blow(warrior, bandit, 1, false), "warrior blow");
        warrior.Xp = MilitaryRules.RankXp[2];
        Assert.Near(8 * 1.2, MilitaryRules.Blow(warrior, bandit, 1, false), 1e-4, "veteran +20 %");
        Assert.Near(8 * 1.2 * 1.15, MilitaryRules.Blow(warrior, bandit, 1.15, false), 1e-4, "research");
        Assert.Near(8 * 1.2 * MilitaryRules.HungryDamage, MilitaryRules.Blow(warrior, bandit, 1, true), 1e-4, "hungry");
        Assert.True(MilitaryRules.Blow(spear, wolf, 1, false) > MilitaryRules.Blow(spear, bandit, 1, false) * 1.5f, "spears against wolves");
        Assert.Equal(2f, MilitaryRules.ArmourOf(new Unit { Kind = MilitaryRules.Warrior }, 0), "warrior armour");
        Assert.Equal(4f, MilitaryRules.ArmourOf(new Unit { Kind = MilitaryRules.Warrior }, 2), "research armour");
        Assert.Equal(3f, MilitaryRules.ArmourOf(new Unit { Kind = MilitaryRules.Warrior, Xp = 99 }, 0), "Elite +1");
        Assert.Equal(6f, MilitaryRules.DamageTaken(8, 2), "armour absorbs");
        Assert.Equal(MilitaryRules.MinDamage, MilitaryRules.DamageTaken(3, 10), "a hit always hurts a little");
        Assert.Equal(0.5f, MilitaryRules.DamageTaken(0.5f, 10), "never more than the hit");
        Assert.Equal(0f, MilitaryRules.HealthScale(0, 1), "recruit: no scale stored");
        Assert.Near(80 * 1.3 * 1.15, MilitaryRules.MaxHealth(new Unit { Kind = MilitaryRules.Warrior, HealthScale = MilitaryRules.HealthScale(99, 1.15) }), 1e-3, "rank and research health");
        Assert.Equal(MilitaryRules.MaxHealth(warrior), CombatRules.MaxHealth(warrior), "CombatRules uses the troop health");
        Assert.True(MilitaryRules.AttackReach(MilitaryRules.Get(MilitaryRules.Archer), 0.4, 1.15) > 18, "archer range with research");
        var archer = MilitaryRules.Get(MilitaryRules.Archer);
        Assert.True(MilitaryRules.NoticeRadius(archer, TroopStance.Attack, holding: true) >= archer.Range, "hold: notices what it can shoot");
        Assert.True(MilitaryRules.NoticeRadius(MilitaryRules.Get(MilitaryRules.Warrior), TroopStance.Attack, holding: true) < MilitaryRules.NoticeRadius(MilitaryRules.Get(MilitaryRules.Warrior), TroopStance.Attack), "holding < free"); // 0.34
        Assert.Equal(0.0, MilitaryRules.NoticeRadius(MilitaryRules.Get(MilitaryRules.Warrior), TroopStance.Defend), "0.34: Verteidigen looks for nobody");
        Assert.Equal(2, MilitaryRules.KillXp(bandit), "bandit xp");
        Assert.Equal(1, MilitaryRules.KillXp(wolf), "wolf xp");
    }

    static void FightBandits()
    {
        var w = Setup();
        var a = w.A;
        var troops = Enumerable.Range(0, 3).Select(i => a.SpawnSoldier(Team, MilitaryRules.Warrior, 30 + i * 1.5, 20)).ToList();
        Assert.True(troops.All(u => u != null), "spawned");
        long bandit = a.SpawnEnemy(CombatRules.Bandit, 38, 20, 60, 60);
        Assert.True(bandit != 0, "bandit");
        Run(w, 40, () => a.Units.Get(bandit) == null);
        Assert.True(a.Units.Get(bandit) == null, "the soldiers killed the bandit");
        Assert.True(troops.Sum(u => u.Xp) >= MilitaryRules.KillXp(new Unit { Kind = CombatRules.Bandit }), "experience for the kill");
        Assert.True(troops.All(u => a.Units.Get(u.Id) != null), "all three alive");
        // Hold position: a bandit out of reach is ignored, defensive watches 8 m.
        var holder = troops[0];
        a.CommandTroops(Me, new TroopCommand(new List<long> { holder.Id }, "hold"));
        long far = a.SpawnEnemy(CombatRules.Bandit, holder.X + 6, holder.Z + 6, holder.X + 6, holder.Z + 6);
        a.Units.Get(far).Order = UnitOrder.Idle;
        double hx = holder.X, hz = holder.Z;
        a.CommandTroops(Me, new TroopCommand(troops.Skip(1).Select(u => u.Id).ToList(), "stance", Value: (int)TroopStance.Defend));
        Run(w, 1);
        Assert.True(Math.Abs(holder.X - hx) < 0.3 && Math.Abs(holder.Z - hz) < 0.3, "hold: stays");
    }

    static void Archers()
    {
        var w = Setup();
        var a = w.A;
        var archer = a.SpawnSoldier(Team, MilitaryRules.Archer, 20, 0);
        long wolf = a.SpawnEnemy(CombatRules.Wolf, 33, 0, 33, 0);
        double ax = archer.X;
        Run(w, 3, () => w.S.Events.Any(e => e.Event is TroopArrowEvent));
        var arrow = w.S.Events.Select(e => e.Event).OfType<TroopArrowEvent>().FirstOrDefault();
        Assert.True(arrow != null && arrow.Unit == archer.Id && arrow.Target == wolf, "arrow shot");
        Assert.True(w.S.Events.Any(e => e.To == Me && e.Event is TroopArrowEvent), "the player nearby sees it");
        Run(w, ProjectileRules.MaxFlight + 0.1); // 0.36: the damage comes when the arrow arrives
        Assert.True(a.Units.Get(wolf) == null || a.Units.Get(wolf).Damage > 0, "the wolf is hurt");
        Assert.True(Math.Abs(archer.X - ax) < 1.5, "shoots from where it stands");
    }

    static void Commands()
    {
        var w = Setup();
        var a = w.A;
        var s1 = a.SpawnSoldier(Team, MilitaryRules.Warrior, 20, 20);
        var s2 = a.SpawnSoldier(Team, MilitaryRules.Spearman, 22, 20);
        var ids = new List<long> { s1.Id, s2.Id };
        // Move via the normal unit order.
        Assert.Equal(2, a.OrderUnits(Me, new UnitOrderCommand(ids, UnitOrder.Move, 30, 30)), "move");
        Run(w, 12);
        Assert.True(Math.Abs(s1.X - 30) < 3 && Math.Abs(s1.Z - 30) < 3, "moved");
        Assert.Equal(UnitOrder.Idle, s1.Order, "guards there");
        // Gather orders make soldiers walk, not work.
        a.OrderUnits(Me, new UnitOrderCommand(ids, UnitOrder.Gather, 25, 25));
        Assert.Equal(UnitOrder.Move, s1.Order, "soldiers do not gather");
        // Stance.
        Assert.Equal(2, a.CommandTroops(Me, new TroopCommand(ids, "stance", Value: (int)TroopStance.Defend)), "stance");
        Assert.True(s1.Stance == (byte)TroopStance.Defend && s2.Stance == (byte)TroopStance.Defend, "defensive");
        // The other player of the same team commands the same troops.
        Assert.Equal(2, a.CommandTroops(Other, new TroopCommand(ids, "stop")), "same team: stop");
        Assert.Equal(2, a.OrderUnits(Other, new UnitOrderCommand(ids, UnitOrder.Move, 26, 30)), "same team: move");
        // Patrol between here and a point.
        Run(w, 6);
        a.CommandTroops(Me, new TroopCommand(new List<long> { s1.Id }, "patrol", 40, 30));
        Assert.Equal(UnitOrder.Patrol, s1.Order, "patrols");
        Assert.True(s1.Patrol?.Length == 4 && s1.PatrolIndex == 1, "0.34: one point = a route from here to there");
        Run(w, 30, () => s1.PatrolIndex == 0);
        Assert.Equal(0, s1.PatrolIndex, "turned at the far end");
        Run(w, 30, () => s1.PatrolIndex == 1);
        Assert.Equal(1, s1.PatrolIndex, "turned at the start");
        // Attack order on a bandit.
        long bandit = a.SpawnEnemy(CombatRules.Bandit, s2.X + 15, s2.Z, s2.X + 15, s2.Z);
        a.Units.Get(bandit).Order = UnitOrder.Idle;
        Assert.Equal(1, a.OrderUnits(Me, new UnitOrderCommand(new List<long> { s2.Id }, UnitOrder.Attack, 0, 0, null, bandit)), "attack");
        Run(w, 40, () => a.Units.Get(bandit) == null);
        Assert.True(a.Units.Get(bandit) == null, "attacked and killed");
        // Other faction: refused with a notice, units unchanged.
        a.Handle(Other, new DiplomacyCommand("found", Name: "Südmark"));
        var before = (s1.Order, s1.Stance);
        Assert.Equal(0, a.CommandTroops(Other, new TroopCommand(ids, "stance", Value: (int)TroopStance.Defend)), "foreign stance refused");
        Assert.Equal(MilitaryRules.TextNotYourTroops, w.S.LastNoticeTo(Other), "notice");
        Assert.Equal(0, a.OrderUnits(Other, new UnitOrderCommand(ids, UnitOrder.Move, 0, 0)), "foreign move refused");
        Assert.True((s1.Order, s1.Stance) == before, "unchanged");
    }

    static void Upkeep()
    {
        var w = Setup();
        var a = w.A;
        for (int i = 0; i < 4; i++) a.SpawnSoldier(Team, MilitaryRules.Warrior, 20 + i * 1.5, 20);
        int food = a.Village.Count(Team, Food);
        a.Handle(Me, new DebugTroopsCommand("upkeep"));
        Assert.True(a.Village.Count(Team, Food) <= food - 4 && a.Village.Count(Team, Food) >= food - 6, $"4 Nahrung upkeep ({food} -> {a.Village.Count(Team, Food)})");
        Assert.False(a.TroopsHungry(Team), "fed");
        a.Village.Take(Team, Food, a.Village.Count(Team, Food));
        a.Village.Add(Team, Food, 2);
        a.Handle(Me, new DebugTroopsCommand("upkeep"));
        Assert.True(a.TroopsHungry(Team) && w.S.Events.Any(e => e.Event is NoticeEvent n && n.Text == MilitaryRules.TextHungry), "hungry");
        a.Village.Add(Team, Food, 100);
        a.Handle(Me, new DebugTroopsCommand("upkeep"));
        Assert.False(a.TroopsHungry(Team), "fed again");
        Assert.Equal(4, MilitaryRules.Upkeep(SoldiersOf(w)), "rule");
    }

    static void Saves()
    {
        LoadData();
        string sa = Program.NewTempFolder("military_sync"), sb = Program.NewTempFolder("military_capture");
        var units = new UnitStore();
        var u = units.Add(new Unit { Team = Team, Kind = MilitaryRules.Archer, X = 3, Z = 4, Xp = 9, Stance = (byte)TroopStance.Defend, Order = UnitOrder.Patrol, Patrol = new double[] { 3, 4, 9, 4 }, PatrolIndex = 1 });
        var buildings = new BuildingStore();
        var b = buildings.Add(new Building
        {
            Def = MilitaryRules.Barracks, X = 4, Z = 5, Team = Team,
            Troops = new TroopQueue { Queue = new List<string> { MilitaryRules.Warrior, MilitaryRules.Spearman }, Progress = 3.5, Trained = 2, Rally = true, RallyX = 7, RallyZ = 8 },
        });
        var plain = buildings.Add(new Building { Def = "building.house", X = 20, Z = 5, Team = Team });
        units.Save(sa);
        buildings.Save(sa);
        var batch = new SaveBatch(sb);
        batch.Add(units.CaptureSave(sb));
        batch.Add(buildings.CaptureSave(sb));
        var r = SaveWriter.Run(batch);
        Assert.True(r.Ok, "capture: " + r.Error);
        foreach (var name in new[] { UnitStore.FileName, BuildingStore.FileName })
            Assert.True(File.ReadAllBytes(Path.Combine(sa, name)).SequenceEqual(File.ReadAllBytes(Path.Combine(sb, name))), $"{name}: same bytes");
        // Capture clones: changing the live state after the capture changes nothing in the written file.
        var units2 = new UnitStore();
        units2.Load(sa);
        var back = units2.Get(u.Id);
        Assert.True(back.Kind == MilitaryRules.Archer && back.Xp == 9 && back.Stance == (byte)TroopStance.Defend && back.Order == UnitOrder.Patrol && back.Patrol?.Length == 4 && back.PatrolIndex == 1, "soldier back");
        var buildings2 = new BuildingStore();
        buildings2.Load(sa);
        var q = buildings2.Get(b.Id).Troops;
        Assert.True(q != null && q.Queue.Count == 2 && q.Queue[1] == MilitaryRules.Spearman && q.Progress == 3.5 && q.Rally && q.RallyX == 7 && q.Trained == 2, "queue back");
        Assert.True(buildings2.Get(plain.Id).Troops == null, "no queue elsewhere");
        var clone = b.Clone();
        clone.Troops.Queue.Add(MilitaryRules.Archer);
        Assert.Equal(2, b.Troops.Queue.Count, "clone is deep");
        string json = JsonSerializer.Serialize(new Unit { Kind = UnitRules.Worker }, GameJson.Write) + JsonSerializer.Serialize(plain, GameJson.Write);
        Assert.False(json.Contains("stance") || json.Contains("xp") || json.Contains("troops") || json.Contains("holding") || json.Contains("patrol"), "workers and other buildings cost nothing: " + json);
        var old = JsonSerializer.Deserialize<Unit>("{\"id\":5,\"team\":1,\"kind\":\"unit.worker\",\"x\":1,\"z\":2}", GameJson.Read);
        Assert.True(old.Stance == 0 && old.Xp == 0 && !MilitaryRules.IsSoldier(old), "old units load");
        // Snapshot carries the queue to clients.
        var w = Setup();
        w.A.Handle(Me, new TrainTroopsCommand(w.Barracks.Id, MilitaryRules.Warrior, 1));
        var mirror = new ClientMirror(new WorldChanges(5), new PileStore(), new Inventory(8), 2, _ => { });
        mirror.ApplySnapshot(w.A.Snapshot());
        Assert.Equal(1, mirror.Buildings.Get(w.Barracks.Id).Troops?.Queue.Count ?? 0, "snapshot carries the queue");
        // Codecs.
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new CommandMsg(new TrainTroopsCommand(5, MilitaryRules.Archer, 3))), out var m1, out string err), err);
        Assert.True(((CommandMsg)m1).Command is TrainTroopsCommand t && t.Kind == MilitaryRules.Archer && t.Count == 3, "train codec");
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new CommandMsg(new TroopCommand(new List<long> { 1, 2 }, "patrol", 3.5, 4.5, 0, 1))), out var m2, out err), err);
        Assert.True(((CommandMsg)m2).Command is TroopCommand tc && tc.Units.Count == 2 && tc.Op == "patrol" && tc.Z == 4.5, "troop codec");
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new CommandMsg(new DebugTroopsCommand("spawn", MilitaryRules.Warrior, 1, 2, 3))), out _, out err), err);
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new EventMsg(new TroopArrowEvent(1, 2, 3, 4, 5, 6))), out var m3, out err), err);
        Assert.True(((EventMsg)m3).Event is TroopArrowEvent ae && ae.ToZ == 6, "arrow codec");
    }
}
