using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.45 military of the iron and knight ages (src/Game/Siege45.cs, GameAuthority.Siege45.cs): Armbrustschützen, Ritter,
/// Katapult, Burg, their gear, crossbowmen in raids. CORETESTS_DUELS=1 prints the table of duels.
/// </summary>
public static class Castle45Tests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam, Foe = 5;

    public static void Register(Action<string, Action> add)
    {
        add("castle45: data: kinds, ages, research, gear and costs; the stats name what is special", Data);
        add("castle45: the smith forges crossbows and plate armour only after their research", Smith);
        add("castle45: a crossbow bolt ignores armour, plate armour takes the sting out of arrows and blades", Armour);
        add("castle45: duels: Armbrustschütze > Ritter > Krieger/Speerträger/Bogenschütze; Reiter catch the shooters", Duels);
        add("castle45: the Katapult throws from afar at war only; the stone hurts when it lands, peace in between saves the wall", Catapult);
        add("castle45: the Katapult keeps its minimum range: it backs off, and is helpless against units beside it", MinRange);
        add("castle45: an enemy wall in front takes the stone, over an own wall it does not throw", Walls);
        add("castle45: a stone splashes enemies at the spot, never own troops", Splash);
        add("castle45: one Burg per clan; its garrison shoots; it trains Ritter; it counts for the threat; a ruin remains", Castle);
        add("castle45: raids bring a few crossbowmen from the Ritterzeit on, within the same budget", Raids);
        add("castle45: spots and flight of the stone (rules); the event survives the codec; troops survive saving", Rules);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public IEnumerable<T> Of<T>() => Events.Select(x => x.Event).OfType<T>();
        public string LastNotice => Of<NoticeEvent>().LastOrDefault()?.Text;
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
    }

    static void LoadData()
    {
        string Read(string f) => File.ReadAllText(Path.Combine(Program.DataFolder, f));
        ItemDatabase.LoadFromJson(Read("items.json"));
        BuildingDatabase.LoadFromJson(Read("buildings.json"));
        EnemyDatabase.LoadFromJson(Read("enemies.json"));
        TechDatabase.LoadAgesFromJson(Read("ages.json"));
        TechDatabase.LoadTechsFromJson(Read("techs.json"));
        TroopDatabase.LoadFromJson(Read("troops.json"));
    }

    static World Setup(double hx, double hz, bool war = true)
    {
        LoadData();
        var w = new World { S = new Sink() };
        w.A = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = w.S, GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false,
        };
        w.A.AddPlayer(Me, new Inventory(24), hx, hz);
        w.A.SetPlayerId(Me, "p1");
        w.Tc = w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        w.A.AllowDebugCommands = true;
        w.A.Tech.Team(Team).Age = "age.castle";
        w.A.PvpEnabled = true;
        if (war) w.A.Teams.Relation(Team, Foe).Stance = DiplomacyStance.War;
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

    static void Besiege(World w, Unit u, Building b)
    {
        var f = b.GetFootprint();
        w.A.Handle(Me, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Build, f.CenterX, f.CenterZ, null, b.Id));
    }

    static double Far(Unit u, Building b) => b.GetFootprint().DistanceTo(u.X, u.Z);
    static TroopDef Def(string kind) => MilitaryRules.Get(kind);

    // ---------------------------------------------------------------- tests

    static void Data()
    {
        LoadData();
        foreach (var (kind, tech, age, building) in new[]
                 {
                     (MilitaryRules.Crossbow, MilitaryRules.TechCrossbow, "age.iron", MilitaryRules.ArcheryRange),
                     (MilitaryRules.Knight, MilitaryRules.TechKnight, "age.castle", CastleRules.Castle),
                     (MilitaryRules.Catapult, MilitaryRules.TechCatapult, "age.castle", MilitaryRules.Barracks),
                 })
        {
            var d = Def(kind);
            Assert.True(d != null && d.Tech == tech && TechDatabase.Get(tech).Age == age && d.Building == building, $"{kind}: research, age, building");
            Assert.True(TechDatabase.Get(tech).Unlocks.Contains(kind) && TechRules.BuildingOf(tech) == WarAcademyRules.WarAcademy, $"{tech} unlocks {kind} in the academy");
            Assert.True(MilitaryRules.TroopLock(d, new TechTeamData { Age = age }) != null, $"{kind}: locked without the research");
            Assert.True(MilitaryRules.TroopLock(d, new TechTeamData { Age = age, Researched = { tech } }) == null, $"{kind}: free with it");
            Assert.True(d.Cost.All(c => c.Item == VillageRules.Food || ItemDatabase.Get(c.Item) != null), $"{kind}: costs known items");
        }
        Assert.Equal(30.0, TechRules.ModifierSum(new TechTeamData { Researched = { MilitaryRules.TechCrossbow } }, "tower.damage"), "tech.crossbows still sharpens the towers");
        Assert.True(MilitaryRules.CanGarrison(new Unit { Kind = MilitaryRules.Crossbow, Team = Team }) && !MilitaryRules.CanGarrison(new Unit { Kind = MilitaryRules.Catapult, Team = Team }), "crossbowmen man towers, catapults do not");
        string stats = MilitaryRules.StatsText(Def(MilitaryRules.Catapult));
        Assert.True(stats.Contains("Reichweite 9 bis 36 m") && stats.Contains("Einschlag"), stats);
        Assert.True(MilitaryRules.StatsText(Def(MilitaryRules.Crossbow)).Contains("durchschlägt 4 Rüstung"), MilitaryRules.StatsText(Def(MilitaryRules.Crossbow)));
        Assert.True(Def(MilitaryRules.Catapult).Range > BuildingDatabase.Get(CastleRules.Castle).Defense.Range + 2, "the catapult outranges every tower");
    }

    static void Smith()
    {
        LoadData();
        var none = new TechTeamData { Age = "age.craft" }; // 0.49: swords from the Handwerk on
        Assert.Equal("item.sword,item.spear,item.bow", string.Join(",", WeaponRules.Products.Where(p => WeaponRules.Unlocked(p, none)).Select(p => p.Item)), "without research: as before");
        var both = new TechTeamData { Age = "age.craft", Researched = { MilitaryRules.TechCrossbow, MilitaryRules.TechKnight } };
        Assert.Equal(5, WeaponRules.Products.Count(p => WeaponRules.Unlocked(p, both)), "with both: five products");
        foreach (var d in new[] { none, both })
        {
            d.Age = "age.castle";
            foreach (string t in TechRules.RequiredTechs(WeaponRules.Smith)) d.Researched.Add(t);
        }
        foreach (string item in new[] { GearRules.Crossbow, GearRules.PlateArmour })
        {
            Assert.True(VillageRules.CanDeposit(item), $"{item}: goes into the village store");
            Assert.True(CraftSources.Of(item, none).Any(s => s.Building == WeaponRules.Smith && s.Lock?.Contains("Forschung") == true), $"{item}: its source names the research");
            Assert.True(CraftSources.Of(item, both).Any(s => s.Building == WeaponRules.Smith && s.Lock?.Contains("Armbr") != true), $"{item}: free after it");
        }
    }

    static void Armour()
    {
        var w = Setup(40, 45);
        var knight = Spawn(w, MilitaryRules.Knight, 40, 40, Foe);
        var bow = Def(MilitaryRules.Archer);
        var xbow = Def(MilitaryRules.Crossbow);
        float hitBow = MilitaryRules.DamageTaken(bow.Damage, knightArmour());
        float hitX = MilitaryRules.DamageTaken(xbow.Damage, knightArmour() - xbow.ArmourPierce);
        Assert.True(hitBow <= bow.Damage * 0.5f && hitX >= xbow.Damage * 0.85f, $"bow {hitBow}, crossbow {hitX}");
        Assert.True(hitX / xbow.AttackSeconds > 2 * hitBow / bow.AttackSeconds, "per second more than twice the bow against plate");
        Assert.True(xbow.Damage / xbow.AttackSeconds < 1.5f * bow.Damage / bow.AttackSeconds + 0.01f, "against bare skin not much better than the bow");
        Assert.Equal(4f, MilitaryRules.PierceOf(new Unit { Kind = MilitaryRules.Crossbow }), "pierce of the troop");
        Assert.Equal(3f, MilitaryRules.PierceOf(new Unit { Kind = WarbandRules.BanditCrossbow }), "pierce of the bandit");
        Assert.Equal(0f, MilitaryRules.PierceOf(null), "no attacker");

        float knightArmour() => MilitaryRules.ArmourOf(knight, 0);
    }

    /// <summary>Two sides of given sizes fight on open ground, <paramref name="apart"/> m apart (both attack); returns (survivors a, survivors b, seconds).</summary>
    static (int A, int B, double Seconds) Duel(string a, int na, string b, int nb, double apart)
    {
        var w = Setup(60, 60);
        var left = new List<Unit>();
        var right = new List<Unit>();
        for (int i = 0; i < na; i++) left.Add(Spawn(w, a, 60 - apart / 2, 40 + i * 1.4));
        for (int i = 0; i < nb; i++) right.Add(Spawn(w, b, 60 + apart / 2, 40 + i * 1.4, Foe));
        int Alive(List<Unit> l) => l.Count(u => w.A.Units.Get(u.Id) != null);
        double t = 0;
        while (t < 180 && Alive(left) > 0 && Alive(right) > 0)
        {
            foreach (var (mine, theirs) in new[] { (left, right), (right, left) })
                foreach (var u in mine.Where(u => w.A.Units.Get(u.Id) != null && u.Order != UnitOrder.Attack))
                {
                    var foe = theirs.Where(q => w.A.Units.Get(q.Id) != null).OrderBy(q => (q.X - u.X) * (q.X - u.X) + (q.Z - u.Z) * (q.Z - u.Z)).FirstOrDefault();
                    if (foe == null) continue;
                    (u.Order, u.Target) = (UnitOrder.Attack, foe.Id);
                }
            Run(w, 0.5);
            t += 0.5;
        }
        return (Alive(left), Alive(right), t);
    }

    static void Duels()
    {
        const string X = MilitaryRules.Crossbow, K = MilitaryRules.Knight, W = MilitaryRules.Warrior, S = MilitaryRules.Spearman, B = MilitaryRules.Archer, C = MilitaryRules.Cavalry;
        bool print = Environment.GetEnvironmentVariable("CORETESTS_DUELS") is { Length: > 0 };
        (int A, int B, double Seconds) Fight(string a, int na, string b, int nb, double apart)
        {
            var r = Duel(a, na, b, nb, apart);
            if (print) Console.WriteLine(FormattableString.Invariant($"DUEL {na} {Def(a).Name} : {nb} {Def(b).Name} ({apart:0} m) = {r.A} : {r.B} in {r.Seconds:0.0} s"));
            return r;
        }
        bool Wins((int A, int B, double Seconds) r) => r.A > 0 && r.B == 0;
        Assert.True(Wins(Fight(K, 4, W, 4, 8)), "knights beat as many warriors");
        Assert.True(Wins(Fight(K, 4, S, 4, 8)), "knights beat as many spearmen");
        Assert.True(Wins(Fight(K, 4, B, 4, 15)), "knights beat as many archers");
        var stop = Fight(X, 8, K, 4, 17);
        Assert.True(!Wins(Fight(X, 4, K, 4, 8)), "caught close by, as many crossbowmen do not");
        Assert.True(Wins(Fight(C, 4, X, 4, 17)), "Reiter ride crossbowmen down");
        var bows = Fight(B, 6, W, 4, 15);
        var bolts = Fight(X, 6, W, 4, 17);
        Assert.True(Wins(bolts) && bolts.A >= bows.A, "crossbowmen against warriors at least as good as archers");
        Assert.True(Wins(Fight(W, 8, K, 4, 8)), "twice as many warriors beat the knights (no unbeatable unit)");
        if (print)
        {
            Fight(K, 4, C, 4, 12);
            Fight(X, 4, B, 4, 16);
            Fight(X, 4, S, 4, 17);
            Fight(W, 1, MilitaryRules.Catapult, 1, 30);
            Fight(C, 1, MilitaryRules.Catapult, 1, 30);
            Fight(X, 6, K, 4, 17);
        }
        Assert.True(Wins(stop), "eight crossbowmen (half the iron) stop four knights");
    }

    static void Catapult()
    {
        var w = Setup(40, 70, war: false);
        var a = w.A;
        var cat = Spawn(w, MilitaryRules.Catapult, 10, 60);
        var house = a.Buildings.Add(new Building { Def = DefenseRules.StoneTower, X = 70, Z = 60, Team = Foe });
        Besiege(w, cat, house);
        Assert.True(cat.Order != UnitOrder.Build && w.S.LastNotice == DiplomacyRules.TextNotAtWar, $"no war: refused ('{w.S.LastNotice}')");
        a.Teams.Relation(Team, Foe).Stance = DiplomacyStance.War;
        Besiege(w, cat, house);
        Assert.True(cat.Order == UnitOrder.Build && cat.Target == house.Id, "war: it takes the order");
        Run(w, 90, () => a.StonesThrown > 0);
        double d = Far(cat, house);
        Assert.True(a.StonesThrown == 1 && d > 25 && d <= 36, $"throws from afar ({d:0.0} m, {a.StonesThrown})");
        Assert.True(house.Damage == 0, "nothing yet: the stone is in the air");
        var e = w.S.Of<StoneThrowEvent>().Single();
        Assert.True(e.Unit == cat.Id && e.Flight > 1 && house.GetFootprint().Contains((int)Math.Floor(e.ToX), (int)Math.Floor(e.ToZ)), "the event says where and when");
        Run(w, e.Flight + 0.1);
        Assert.True(a.StoneHits == 1 && house.Damage >= 70, $"it lands and hurts the tower ({house.Damage})");
        Run(w, 10, () => a.StonesThrown > 1);
        Assert.True(a.StonesThrown == 2, "the next one after the reload");
        float before = house.Damage;
        a.Teams.Relation(Team, Foe).Stance = DiplomacyStance.Neutral; // peace while the stone flies
        Run(w, 5);
        Assert.True(house.Damage <= before && a.StoneHits == 1 && cat.Order == UnitOrder.Idle, "peace: the stone does nothing and it stops");
    }

    static void MinRange()
    {
        var w = Setup(40, 70);
        var a = w.A;
        var cat = Spawn(w, MilitaryRules.Catapult, 40, 60);
        var house = a.Buildings.Add(new Building { Def = DefenseRules.StoneTower, X = 43, Z = 60, Team = Foe });
        Besiege(w, cat, house);
        Run(w, 60, () => a.StonesThrown > 0);
        Assert.True(a.StonesThrown > 0 && Far(cat, house) >= 8, $"backed off first ({Far(cat, house):0.0} m)");
        // A warrior at its side: it cannot hit it and falls.
        var w2 = Setup(40, 70);
        var cat2 = Spawn(w2, MilitaryRules.Catapult, 40, 60);
        var foe = Spawn(w2, MilitaryRules.Warrior, 42, 60, Foe);
        Run(w2, 60, () => w2.A.Units.Get(cat2.Id) == null);
        Assert.True(w2.A.Units.Get(cat2.Id) == null && w2.A.StonesThrown == 0 && w2.A.Units.Get(foe.Id) != null, "helpless beside it");
    }

    static void Walls()
    {
        var w = Setup(40, 72);
        var a = w.A;
        var cat = Spawn(w, MilitaryRules.Catapult, 40, 60);
        var tower = a.Buildings.Add(new Building { Def = DefenseRules.StoneTower, X = 64, Z = 59, Team = Foe });
        var walls = new List<Building>();
        for (int z = 50; z < 72; z++) walls.Add(a.Buildings.Add(new Building { Def = DefenseRules.Palisade, X = 60, Z = z, Rotation = 1, Team = Foe }));
        Besiege(w, cat, tower);
        Run(w, 20, () => a.StoneHits > 0);
        Assert.True(a.StoneHits > 0 && tower.Damage == 0 && walls.Any(b => b.Damage > 0 || a.Buildings.Get(b.Id) == null), $"the wall in front takes it ({a.StonesThrown} thrown, {a.StoneHits} hits, tower {tower.Damage}, {cat.Order} at {cat.X:0.0}/{cat.Z:0.0}, {w.S.LastNotice})");
        // The same wall, but our own: no throw over it.
        var w2 = Setup(40, 72);
        var cat2 = Spawn(w2, MilitaryRules.Catapult, 40, 60);
        var t2 = w2.A.Buildings.Add(new Building { Def = DefenseRules.StoneTower, X = 64, Z = 59, Team = Foe });
        for (int z = 40; z < 82; z++) w2.A.Buildings.Add(new Building { Def = DefenseRules.Palisade, X = 46, Z = z, Rotation = 1, Team = Team });
        Run(w2, 5);
        Assert.Equal(0, w2.A.StonesThrown, "no throw over the own wall");
        Besiege(w2, cat2, t2);
        Run(w2, 120, () => w2.A.StonesThrown > 0 || cat2.Order == UnitOrder.Idle);
        Assert.True(w2.A.StonesThrown == 0 || cat2.X > 47 || cat2.Z < 40 || cat2.Z > 82, $"it drives round the wall or gives up ({cat2.X:0.0}/{cat2.Z:0.0}, {cat2.Order})");
        Assert.True(w2.A.Buildings.All.All(b => b.Team != Team || b.Damage == 0), "own wall untouched");
    }

    static void Splash()
    {
        var w = Setup(45, 72);
        var a = w.A;
        var cat = Spawn(w, MilitaryRules.Catapult, 40, 60);
        var foes = Enumerable.Range(0, 3).Select(i => Spawn(w, MilitaryRules.Knight, 62, 60 + i * 0.8, Foe)).ToList();
        var own = Spawn(w, MilitaryRules.Archer, 62.6, 60.8);
        foreach (var u in foes.Append(own)) u.Stance = (int)TroopStance.StandFast;
        Run(w, 12, () => a.StonesThrown > 0);
        Assert.True(a.StonesThrown > 0, "idle, it throws at enemies in range");
        Run(w, 3);
        Assert.True(foes.Count(f => CombatRules.Fraction(f) < 0.999f) >= 2, "several enemies at the spot are hurt");
        Assert.True(foes.All(f => CombatRules.Fraction(f) > 0.8f), "but only a little: weak against units");
        Assert.True(CombatRules.Fraction(own) >= 0.999f, "never the own archer between them");
    }

    static void Castle()
    {
        var w = Setup(30, 25);
        var a = w.A;
        var def = BuildingDatabase.Get(CastleRules.Castle);
        Assert.True(def is { MaxPerClan: 1, WorkerSlots: 6 } && def.Age == "age.castle" && DefenseRules.IsTower(def) && MilitaryRules.TrainsTroops(def) && !UpgradeRules.CanUpgrade(def), "data of the Burg");
        Assert.True(def.Health >= 2 * BuildingDatabase.Get(DefenseRules.StoneTower).Health, "much sturdier than a tower");
        Assert.True(EntranceRules.HasEntrance(def), "a gate for the knights");
        foreach (var c in def.Cost) a.Village.Add(Team, c.Item, c.Amount * 2);
        a.Handle(Me, new PlaceBuildingCommand(def.Id, 26, 30, 0));
        var burg = a.Buildings.All.SingleOrDefault(b => b.Def == def.Id);
        Assert.True(burg != null, $"placed ('{w.S.LastNotice}')");
        a.Handle(Me, new PlaceBuildingCommand(def.Id, 26, 10, 0));
        Assert.True(a.Buildings.All.Count(b => b.Def == def.Id) == 1, "a second one is refused");
        Assert.True(CastleRules.LimitProblem(def, Team, a.Buildings.All)?.Contains("nur eine") == true && CastleRules.LimitProblem(def, Foe, a.Buildings.All) == null, "the limit counts per clan");
        Assert.True(CastleRules.LimitProblem(BuildingDatabase.Get(DefenseRules.StoneTower), Team, a.Buildings.All) == null, "no limit for towers");

        // Threat: the empty Burg counts like a manned tower, manned twice.
        burg.Construction = null;
        Run(w, 1);
        int empty = a.FactsOf(Team, fresh: true).Towers;
        var archers = new List<Unit> { Spawn(w, MilitaryRules.Archer, 30, 27), Spawn(w, MilitaryRules.Crossbow, 31, 27) };
        a.Handle(Me, new UnitOrderCommand(archers.Select(u => u.Id).ToList(), UnitOrder.Build, 30, 34, null, burg.Id));
        Run(w, 30, () => burg.Garrison >= 2);
        Assert.True(burg.Garrison == 2, $"an archer and a crossbowman go in ({burg.Garrison})");
        Assert.True(empty == 1 && a.FactsOf(Team, fresh: true).Towers == 2, "threat");
        var foe = Spawn(w, MilitaryRules.Warrior, 30, 14, Foe);
        foe.Stance = (int)TroopStance.StandFast;
        Run(w, 15, () => a.Units.Get(foe.Id) == null || CombatRules.Fraction(foe) < 0.9f);
        Assert.True(a.Units.Get(foe.Id) == null || CombatRules.Fraction(foe) < 0.9f, "the garrison shoots");

        // Training.
        var k = Def(MilitaryRules.Knight);
        a.Village.Add(Team, GearRules.Sword, 2);
        a.Village.Add(Team, GearRules.PlateArmour, 1);
        a.Village.Add(Team, "item.bread", 80);
        a.Buildings.Add(new Building { Def = "building.house", X = -14, Z = 0, Team = Team });
        a.Buildings.Add(new Building { Def = "building.house", X = -14, Z = 8, Team = Team });
        a.Handle(Me, new TrainTroopsCommand(burg.Id, k.Id, 1));
        Assert.True((burg.Troops?.Queue.Count ?? 0) == 0, "not before the research");
        a.Tech.Team(Team).Researched.Add(MilitaryRules.TechKnight);
        a.Handle(Me, new TrainTroopsCommand(burg.Id, k.Id, 1));
        Assert.True(burg.Troops?.Queue.Count == 1, $"queued ('{w.S.LastNotice}')");
        Assert.True(a.Village.Count(Team, GearRules.PlateArmour) == 0 && a.Village.Count(Team, GearRules.Sword) == 1, "sword and plate armour are used up");
        Run(w, k.TrainSeconds + 3, () => a.Units.All.Any(u => u.Kind == k.Id));
        Assert.True(a.Units.All.Any(u => u.Kind == k.Id && u.Team == Team), "a Ritter leaves the Burg");

        // It leaves a ruin that can be rebuilt (and counts for the limit then).
        Assert.True(RuinRules.LeavesRuin(burg, def), "a ruin remains");
    }

    static void Raids()
    {
        LoadData();
        RaidPlan Plan(int age, int workers) => ThreatRules.Plan(new ColonyFacts(workers, 100, age, 30, 6), EnemyMode.Normal);
        int castle = TechDatabase.AgeIndex("age.castle");
        Assert.True(!AgeRules.RaidCrossbows(castle - 1) && AgeRules.RaidCrossbows(castle) && AgeRules.RaidCrossbows(castle + 1), "from the Ritterzeit on");
        var early = Plan(castle - 1, 160);
        var late = Plan(castle, 160);
        Assert.True(early != null && early.Crossbows == 0, "none before");
        Assert.True(late is { Crossbows: > 0 } && late.Crossbows <= EnemyDatabase.Raids.MaxCrossbows, $"a few ({late?.Crossbows})");
        Assert.True(late.Archers + late.Crossbows < late.Total / 2 + 1, "still mostly blades");
        Assert.True(late.Kinds().Contains(WarbandRules.BanditCrossbow), "they march along");
        var kind = EnemyDatabase.Get(WarbandRules.BanditCrossbow);
        Assert.True(kind is { Range: > 0, ArmourPierce: > 0 } && CombatRules.IsHostile(new Unit { Kind = kind.Id }), "kind in enemies.json");
    }

    static void Rules()
    {
        LoadData();
        var d = Def(MilitaryRules.Catapult);
        Assert.True(!CatapultRules.InRange(d, 8.9) && CatapultRules.InRange(d, 9) && CatapultRules.InRange(d, 36) && !CatapultRules.InRange(d, 36.1), "range");
        Assert.True(CatapultRules.IsCatapult(d) && !CatapultRules.IsCatapult(Def(MilitaryRules.Ram)) && !CatapultRules.IsCatapult(Def(MilitaryRules.Archer)), "which kinds throw");
        Assert.True(CatapultRules.FlightSeconds(34) > CatapultRules.FlightSeconds(17) && CatapultRules.FlightSeconds(1) == CatapultRules.MinFlight, "flight");
        var (ax, az) = CatapultRules.AimAt(new Footprint(0, 0, 8, 8), -20, 4);
        Assert.True(ax > 0 && ax < 1.5 && az == 4, "the stone lands just inside the near edge");
        var seen = new HashSet<(double, double)>();
        for (int i = 0; i < CatapultRules.SpotTries; i++)
        {
            var (x, z) = CatapultRules.SpotAround(100, 50, 60, 50, 30, i);
            Assert.Near(30, Math.Sqrt((x - 100) * (x - 100) + (z - 50) * (z - 50)), 0.001, "every spot at the same distance");
            Assert.True(seen.Add((Math.Round(x, 2), Math.Round(z, 2))), "another spot each time");
        }
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new EventMsg(new StoneThrowEvent(1, 2, 3, 4, 5, 1.5))), out var m, out _) && ((EventMsg)m).Event is StoneThrowEvent { ToZ: 5, Flight: 1.5 }, "codec");
        var w = Setup(20, 25);
        foreach (string kind in new[] { MilitaryRules.Crossbow, MilitaryRules.Knight, MilitaryRules.Catapult }) Spawn(w, kind, 20, 20);
        string dir = Program.NewTempFolder("castle45");
        w.A.Units.Save(dir);
        var back = new UnitStore();
        back.Load(dir);
        foreach (var u in w.A.Units.All) Assert.True(back.Get(u.Id)?.Kind == u.Kind, $"{u.Kind} survives saving");
        Assert.True(!UnitRules.CanSail(new Unit { Kind = MilitaryRules.Catapult }) && UnitRules.CanSail(new Unit { Kind = MilitaryRules.Knight }), "ships take knights, not catapults");
    }
}
