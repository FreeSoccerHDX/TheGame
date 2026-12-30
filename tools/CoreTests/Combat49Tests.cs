using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.49 combat: raid cap and directions, raid banner states, targets of enemies, wolf pack, fair defeat, dodge roll.</summary>
public static class Combat49Tests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("combat49: raids on large colonies grow slowly, small ones stay as they were; big late raids split up", Cap);
        add("combat49: the banner's texts for every state", BannerTexts);
        add("combat49: a raid is announced, counted down, counted off and ended for its clan", RaidStates);
        add("combat49: a raider lets go of a hero it cannot catch and turns on somebody close by", Targets);
        add("combat49: 0.52.1 an enemy turns on whoever hits it, at once, also from outside its leash", FightsBack);
        add("combat49: the wolf event brings what the colony can take and says so", Wolves);
        add("combat49: a defeated hero keeps his arrows, his goods stay marked (also after loading), the killer is named", Death);
        add("combat49: the dodge roll: pause, protection, refused when down; hits are avoided", Dodge);
        add("combat49: a blow pushes light enemies back, never into a wall", PushBack);
        add("combat49: near the town centre a hero recovers faster while nobody hits him", HomeHealing);
        add("combat51: machines and animals have hit and death sounds of their own, whoever owns them", Sounds);
        add("combat49: one troll is one troll, several wolves are wolves", AttackTexts);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent E)> Sent = new();
        public void Send(int netId, GameEvent e) => Sent.Add((netId, e));
        public void Broadcast(GameEvent e) => Sent.Add((0, e));
        public List<T> Of<T>() => Sent.Select(s => s.E).OfType<T>().ToList();
        public List<string> Notices => Of<NoticeEvent>().Select(n => n.Text).ToList();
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
        public Sink S = new();
        public Inventory Inv = new(24);
        public Building Tc;
    }

    static string Data(string file) => File.ReadAllText(Path.Combine(Program.DataFolder, file));

    static void Load()
    {
        ItemDatabase.LoadFromJson(Data("items.json"));
        BuildingDatabase.LoadFromJson(Data("buildings.json"));
        EnemyDatabase.LoadFromJson(Data("enemies.json"));
        EventDatabase.LoadFromJson(Data("events.json"));
        TechDatabase.LoadAgesFromJson(Data("ages.json"));
        TechDatabase.LoadTechsFromJson(Data("techs.json"));
    }

    static World Setup(double x = 40, double z = 0, int workers = 0)
    {
        Load();
        var w = new World();
        w.A = new GameAuthority(new WorldChanges(49) { Now = 5000 }, new PileStore(), new NoNodes())
        {
            Sink = w.S, GroundAt = (_, _) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false, AllowDebugCommands = true, Events = new EventBus(),
        };
        w.A.AddPlayer(Me, w.Inv, x, z);
        w.A.SetPlayerId(Me, "p1");
        w.Tc = w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        w.A.Village.Add(Team, VillageRules.Food, 400);
        for (int i = 0; i < workers; i++) w.A.SpawnWorker(Team, -4 - i % 5, -4 - i / 5);
        return w;
    }

    static void Run(World w, double seconds, Func<bool> until = null, Action each = null)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            w.A.Changes.Now += 0.05;
            w.A.Tick(0.05);
            each?.Invoke();
            if (until != null && until()) return;
        }
    }

    static double Dist(double ax, double az, double bx, double bz) => Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

    // ---------------------------------------------------------------- rules

    static void Cap()
    {
        Load();
        var small = new ColonyFacts(100, 70, 4, Soldiers: 25, Towers: 5, WallTier: 1, WallPieces: 80, Raids: 20);
        Assert.Near(1, ThreatRules.SizeFactor(small), 1e-9, "100 residents: the cap as before");
        Assert.Near(1, ThreatRules.SizeFactor(small with { Workers = 150 }), 1e-9, "150 residents: the cap as before");
        Assert.Near(1.5, ThreatRules.SizeFactor(small with { Workers = 5000 }), 1e-9, "never more than half as much again");
        int last = 0;
        foreach (int workers in new[] { 150, 200, 300, 450, 600, 900 })
        {
            var c = new ColonyFacts(workers, workers / 2, 9, Soldiers: workers / 5, Towers: 12, WallTier: 1, WallPieces: 200, Raids: 30);
            var p = ThreatRules.Plan(c, EnemyMode.Normal);
            Console.WriteLine($"     {workers} workers, last age: {p.Text()}, {ThreatRules.Sides(p, c.Age)} directions; Stark {ThreatRules.Plan(c, EnemyMode.Strong).Total}");
            Assert.True(p.Total >= last && p.Total <= ThreatRules.MaxUnits(c, EnemyMode.Normal), "grows with the colony, within the cap");
            Assert.True(ThreatRules.Plan(c, EnemyMode.Strong).Total <= EnemyDatabase.Mode(EnemyMode.Strong).MaxEnemies / 2, "never more than half of the world's enemies");
            last = p.Total;
        }
        Assert.Equal(1, ThreatRules.Sides(new RaidPlan { Bandits = 30 }, 1), "early ages: one direction");
        Assert.Equal(1, ThreatRules.Sides(new RaidPlan { Bandits = 5 }, 9), "a small raid: one direction");
        Assert.Equal(3, ThreatRules.Sides(new RaidPlan { Bandits = 30 }, 9), "a big raid in the last age: three");
        Assert.Equal("Osten, Süden und Westen", ThreatRules.Winds(new[] { "Osten", "Süden", "Osten", "", "Westen" }), "directions in words");
    }

    static void BannerTexts()
    {
        Load();
        var ahead = new RaidBanner(47.2, 0, 0, false, "Osten", "ein Trupp (4–6)");
        Assert.True(ahead.Announced && ahead.Title() == "Überfall aus Osten in 0:48" && ahead.Info() == "Ein Trupp (4–6)", ahead.Title());
        Assert.Equal("Überfall: noch 3 von 5 Angreifern", new RaidBanner(0, 3, 5, false, "Osten", "").Title(), "under way");
        Assert.Equal("Überfall: 1 Angreifer", new RaidBanner(0, 1, 1, false, "Osten", "").Title(), "one attacker");
        Assert.Equal("Die Angreifer ziehen ab: noch 2", new RaidBanner(0, 2, 5, true, "Osten", "").Title(), "going home");
        Assert.Equal("Der letzte Angreifer zieht ab", new RaidBanner(0, 1, 5, true, "Osten", "").Title(), "the last one");
        Assert.Equal("„Moosheim“ greift an in 1:05", new RaidBanner(65, 0, 0, false, "Osten", "", "Moosheim").Title(), "a village, announced");
        Assert.Equal("„Moosheim“ greift an: noch 2 von 4 Kriegern", new RaidBanner(0, 2, 4, false, "Osten", "", "Moosheim").Title(), "a village, under way");
        Assert.False(new RaidBanner(0, 0, 0, false, "", "").Active, "over");
    }

    static void Sounds()
    {
        Load();
        TroopDatabase.LoadFromJson(Data("troops.json"));
        string sfx = Path.Combine(Program.DataFolder, "..", "assets", "audio", "sfx");
        foreach (var (kind, hit, death) in new[]
                 {
                     (MilitaryRules.Ram, "hit_wood", "ram_death"), (MilitaryRules.Catapult, "hit_wood", "ram_death"), (FlightRules.Drone, "hit_metal", "drone_death"),
                     ("bandit_ram", "hit_wood", "ram_death"), ("wolf", "hit_fur", "wolf_death"), ("bat", "hit_wing", "bat_death"),
                     ("spider", "hit_chitin", "spider_death"), ("spider_queen", "hit_chitin", "spider_death"), (MilitaryRules.Warrior, "", ""), ("", "", ""),
                 })
        {
            var u = new Unit { Kind = kind };
            Assert.Equal(hit, CombatSounds.Hit(u), kind + ": hit");
            Assert.Equal(death, CombatSounds.Death(u), kind + ": death");
            foreach (string id in new[] { hit, death })
                Assert.True(id == "" || File.Exists(Path.Combine(sfx, id + ".wav")) || File.Exists(Path.Combine(sfx, id + "_1.wav")), $"{kind}: sound {id} exists");
        }
        string view = File.ReadAllText(Path.Combine(Program.DataFolder, "..", "src", "World", "UnitViewCombat.cs"));
        Assert.True(view.Contains("CombatSounds.Hit(") && view.Contains("CombatSounds.Death("), "the unit view asks for them");
    }

    static void AttackTexts()
    {
        Load();
        foreach (var k in EnemyDatabase.Data.Kinds) Assert.True(k.One.Length > 0 && k.Plural.Length > 0, $"{k.Id}: singular with article and plural");
        string sfx = Path.Combine(Program.DataFolder, "..", "assets", "audio", "sfx");
        foreach (var k in EnemyDatabase.Data.Kinds)
            foreach (string id in new[] { k.DeathSound, k.HitSound })
                Assert.True(string.IsNullOrEmpty(id) || File.Exists(Path.Combine(sfx, id + ".wav")) || File.Exists(Path.Combine(sfx, id + "_1.wav")), $"{k.Id}: sound {id} exists");
        Assert.Equal("Ein Höhlentroll greift an!", ThreatRules.AttackText(EnemyDatabase.Get("cave_troll"), 1), "one troll");
        Assert.Equal("Wölfe greifen an!", ThreatRules.AttackText(EnemyDatabase.Get("wolf"), 3), "wolves");
        Assert.Equal("ein Wolf", ThreatRules.CountText("wolf", 1), "one wolf");
        Assert.Equal("3 Wölfe", ThreatRules.CountText("wolf", 3), "three wolves");
        var w = Setup();
        w.A.SpawnEnemy("wolf", 44, 0, 44, 0);
        Run(w, 6, () => w.S.Notices.Any(n => n.EndsWith("greift an!") || n.EndsWith("greifen an!")));
        Assert.True(w.S.Notices.Contains("Ein Wolf greift an!"), "a single wolf: " + string.Join(" | ", w.S.Notices));
    }

    // ---------------------------------------------------------------- the authority

    static void RaidStates()
    {
        var w = Setup(9.5, -1);
        var a = w.A;
        a.Handle(Me, new DebugTroopsCommand("warband", X: 60, Z: 0, Count: 2, Value: 1));
        var first = w.S.Of<RaidWarningEvent>().Last();
        Assert.True(first.Seconds == 0 && first.Total == 3 && first.Left == 3 && !first.Leaving && first.Wind == "Osten", $"under way: {first}");
        var ids = a.RaidOf(Team).Units.ToList();
        a.Handle(Me, new HitEnemyCommand(-1));
        foreach (long id in ids.Take(1)) Kill(w, id);
        var second = w.S.Of<RaidWarningEvent>().Last();
        Assert.True(second.Left == 2 && second.Total == 3, $"one fell: {second}");
        foreach (long id in ids) if (a.Units.Get(id) is { } u) u.Source = (long)(a.Changes.Now - WarbandRules.RaidSeconds - 2);
        Run(w, 1.2, each: () => { foreach (long id in ids) if (a.Units.Get(id) is { } u) (u.X, u.Z) = (30, 0); }); // far from their home: still on the way
        Assert.True(w.S.Of<RaidWarningEvent>().Last() is { Leaving: true, Left: 2 }, $"they go home: {w.S.Of<RaidWarningEvent>().Last()}");
        a.ClearRaiders();
        Run(w, 1.2);
        var over = w.S.Of<RaidWarningEvent>().Last();
        Assert.True(over.Seconds == 0 && over.Total == 0, $"over: {over}");
        int sent = w.S.Of<RaidWarningEvent>().Count;
        Run(w, 10);
        Assert.Equal(sent, w.S.Of<RaidWarningEvent>().Count, "nothing more after the end");
        // From several directions: a big raid of a late age.
        a.Tech.Team(Team).Age = TechDatabase.Ages.Last().Id;
        a.Handle(Me, new DebugConquestCommand("camp", X: 110, Z: 0, Value: 3));
        a.Handle(Me, new DebugTroopsCommand("camp-raid", X: 110, Z: 0, Value: 75));
        var ahead = w.S.Of<RaidWarningEvent>().Last();
        Assert.True(ahead.Seconds > 60 && ahead.Size.Length > 0, $"announced: {ahead}");
        a.RaidOf(Team).Plan = new RaidPlan { Bandits = 18 };
        a.RaidOf(Team).Sides = new List<RaidSide> { new() { X = -50, Z = 40 }, new() { X = -50, Z = -40 } };
        Run(w, 76, () => a.RaidOf(Team).Running);
        var came = a.RaidOf(Team).Units.Select(a.Units.Get).ToList();
        Assert.True(came.Count == 18 && came.Count(u => u.X < 0 && u.Z > 0) == 6 && came.Count(u => u.X < 0 && u.Z < 0) == 6, "a third from every side");
        Assert.True(w.S.Of<RaidWarningEvent>().Last().Wind.Contains(" und "), "the banner names all sides: " + w.S.Of<RaidWarningEvent>().Last().Wind);
        a.ClearRaiders();
    }

    static void Kill(World w, long id)
    {
        var u = w.A.Units.Get(id);
        u.Damage = CombatRules.MaxHealth(u) - 0.5f;
        w.A.UpdatePosition(Me, u.X - 1.2, u.Z, false);
        w.A.Changes.Now += 2;
        w.A.Handle(Me, new HitEnemyCommand(id));
        Assert.True(w.A.Units.Get(id) == null, "killed");
    }

    static void Targets()
    {
        var w = Setup(60, 0);
        var a = w.A;
        a.Handle(Me, new DebugTroopsCommand("warband", X: 64, Z: 0, Count: 1, Value: 0));
        var u = a.Units.Get(a.RaidOf(Team).Units.Single());
        a.VitalsOf(Me).Set(100, 100, 100);
        Run(w, 5, () => a.EnemyTargetOf(u.Id).Net == Me);
        Assert.Equal(Me, a.EnemyTargetOf(u.Id).Net, "the raider goes for the hero");
        // He runs in front of it, always just out of reach: it lets go of him and walks on to the village.
        double angle = 0;
        int kept = 0;
        Run(w, 25, () => a.ChasesGivenUp > 0, () =>
        {
            angle += 0.05; // in a small circle: it stays within its leash
            a.UpdatePosition(Me, u.X + 6 * Math.Cos(angle), u.Z + 6 * Math.Sin(angle), false);
            kept++;
        });
        Assert.True(a.ChasesGivenUp > 0, $"it gives up the chase: raider at ({u.X:0.0}, {u.Z:0.0}), hero at {a.HeroPosition49(Me)}, target {a.EnemyTargetOf(u.Id)}");
        double before = Dist(u.X, u.Z, 0, 0);
        Run(w, 6, each: () => a.UpdatePosition(Me, u.X + 8, u.Z, false));
        Assert.True(a.EnemyTargetOf(u.Id).Net != Me && Dist(u.X, u.Z, 0, 0) < before - 2, $"and goes on with the raid ({before:0} m, {Dist(u.X, u.Z, 0, 0):0} m; target {a.EnemyTargetOf(u.Id)})");
        a.ClearRaiders();

        // An enemy that does not reach its target turns on somebody who hits it from close by.
        var b = Setup(100, 0);
        long worker = b.A.SpawnWorker(Team, 109, 0);
        long id = b.A.SpawnEnemy("bandit", 103, 0, 103, 0);
        var e = b.A.Units.Get(id);
        b.A.VitalsOf(Me).Set(100, 100, 100);
        Run(b, 4, () => b.A.EnemyTargetOf(id) != (0, 0));
        Assert.True(b.A.EnemyTargetOf(id).Net == Me, $"the hero is nearer: {b.A.EnemyTargetOf(id)}");
        Assert.True(b.A.Units.Get(worker) != null && e != null, "both live");
    }

    static void FightsBack()
    {
        // It goes for a worker; the hero hits it: it turns on him at once.
        var b = Setup(130, 0);
        long worker = b.A.SpawnWorker(Team, 107, 0);
        long id = b.A.SpawnEnemy("bandit", 103, 0, 103, 0);
        var e = b.A.Units.Get(id);
        b.A.VitalsOf(Me).Set(100, 100, 100);
        Run(b, 4, () => b.A.EnemyTargetOf(id).Unit == worker);
        Assert.Equal(worker, b.A.EnemyTargetOf(id).Unit, "after the worker");
        b.A.UpdatePosition(Me, e.X - 1.2, e.Z, false);
        b.A.Handle(Me, new HitEnemyCommand(id));
        Assert.True(e.Damage > 0, "the blow hit");
        Assert.Equal(Me, b.A.EnemyTargetOf(id).Net, "it turns on the hero at once");

        // Far from home: it does not walk back while he keeps hitting it.
        double leash = EnemyDatabase.Get("bandit").Leash;
        b = Setup(103 + leash + 6, 0);
        id = b.A.SpawnEnemy("bandit", 103 + leash + 4.8, 0, 103, 0);
        e = b.A.Units.Get(id);
        b.A.VitalsOf(Me).Set(100, 100, 100);
        b.A.Handle(Me, new HitEnemyCommand(id));
        Assert.True(e.Damage > 0, "hit outside the leash");
        Run(b, 2);
        Assert.Equal(Me, b.A.EnemyTargetOf(id).Net, "fights back outside its leash");
    }

    static void Wolves()
    {
        Load();
        var tiny = new ColonyFacts(5, 3, 0);
        Assert.Equal(2, ThreatRules.Pack(tiny, 0), "a small unarmed colony: two");
        Assert.Equal(1, ThreatRules.Pack(tiny, 0, 0.5), "behind fences: one");
        Assert.Equal(4, ThreatRules.Pack(new ColonyFacts(60, 40, 2, Soldiers: 10), 1), "a strong one: four");
        var w = Setup(5, 5, workers: 6);
        w.A.EnemySpawning = true;
        w.A.FireEvent("event.wolf_tracks");
        var entry = w.S.Of<WorldEventEvent>().Last(e => e.Entry != null).Entry;
        Assert.True(entry.Choices.Count == 2 && entry.Choices[0].Contains("ein Wolf") && entry.Choices[1].Contains("2 Wölfe"), "the answers say what comes: " + string.Join(" | ", entry.Choices));
        foreach (var d in EventDatabase.All)
            foreach (var c in d.Choices)
                Assert.False(c.Text.Contains("{count}"), $"{d.Id}: a choice cannot know the count");
        w.A.FireEvent("event.wolf_attack");
        Assert.Equal(2, w.A.Units.All.Count(u => u.Kind == "wolf"), "and that is what comes");
        w.A.FireEvent("event.wolf_attack_small");
        Assert.Equal(3, w.A.Units.All.Count(u => u.Kind == "wolf"), "one more through the fences");
        string text = w.S.Of<WorldEventEvent>().Last(e => e.Entry != null).Entry.Text;
        Assert.True(text.Contains("ein Wolf") && !text.Contains('{'), text);
    }

    static void Death()
    {
        var w = Setup(40, 0);
        w.Inv.Add("item.wood", 5);
        w.Inv.Add(GearRules.Arrows, 12);
        int arrows = Arrows(w.Inv);
        w.A.VitalsOf(Me).Set(100, 100, 3);
        w.A.SpawnEnemy("wolf", 42, 0, 42, 0);
        Run(w, 15, () => w.A.HeroIsDown(Me));
        var down = w.S.Of<HeroDownEvent>().First(e => e.Down);
        Assert.True(down.By == "Wolf" && down.Lost, $"killer and loss: {down}");
        Assert.Equal(arrows, Arrows(w.Inv), "his arrows stay with him");
        Run(w, 1);
        var pile = w.A.HeroPileOf(Me);
        var mark = w.S.Of<HeroPileEvent>().LastOrDefault();
        Assert.True(pile != null && mark is { Lies: true } && Dist(mark.X, mark.Z, pile.X, pile.Z) < 0.1, "his goods are marked for him");
        Assert.True(w.S.Sent.Where(s => s.E is HeroPileEvent).All(s => s.To == Me), "only for him");
        string dir = Program.NewTempFolder("hero_pile");
        w.A.Piles.Save(dir);
        var back = new PileStore();
        back.Load(dir);
        Assert.True(back.All.Any(p => p.Id == pile.Id && p.OwnedBy("p1") && !p.OwnedBy("p2")), "the owner is saved");
        w.A.Handle(Me, new DebugSpawnEnemyCommand(null, 40, 0, -80)); // the wolf goes
        Run(w, 20, () => !w.A.HeroIsDown(Me));
        w.A.UpdatePosition(Me, pile.X, pile.Z, false);
        w.A.Handle(Me, new TakePileCommand(pile.Id));
        Run(w, 1);
        Assert.False(w.S.Of<HeroPileEvent>().Last().Lies, "picked up: the marker goes");
        // Nothing with him: no talk of lost goods.
        var e2 = Setup(40, 0);
        e2.A.VitalsOf(Me).Set(100, 100, 3);
        e2.A.SpawnEnemy("wolf", 42, 0, 42, 0);
        Run(e2, 15, () => e2.A.HeroIsDown(Me));
        Assert.True(!e2.S.Of<HeroDownEvent>().First(e => e.Down).Lost && e2.S.Notices.Contains(CombatRules.TextDefeatedKept) && !e2.S.Notices.Contains(CombatRules.TextDefeated), "nothing lost, nothing claimed");
    }

    static void PushBack()
    {
        // The hero stands west of the enemy: a blow moves a bandit a little to the east, a troll not at all.
        foreach (var (kind, push) in new[] { ("bandit", TargetRules49.PushBack), ("cave_troll", 0.0) })
        {
            var w = Setup(40, 0);
            var u = w.A.Units.Get(w.A.SpawnEnemy(kind, 41.2, 0, 41.2, 0));
            w.A.Handle(Me, new HitEnemyCommand(u.Id));
            Assert.True(u.Damage > 0, kind + " was hit");
            Assert.Near(41.2 + push, u.X, 1e-6, kind + " pushed back");
        }
        // Next to the wall of the town centre it stays outside.
        var c = Setup(0, 0);
        var f = c.Tc.GetFootprint();
        double x = f.X0 - UnitRules.Radius - 0.1;
        c.A.UpdatePosition(Me, x - 1.2, 0, false);
        var b = c.A.Units.Get(c.A.SpawnEnemy("bandit", x, 0, x, 0));
        c.A.Handle(Me, new HitEnemyCommand(b.Id));
        Assert.True(b.Damage > 0 && Math.Abs(b.X - x) < 1e-6, $"not into a wall ({b.X:0.00}, wall at {f.X0:0.00})");
    }

    static int Arrows(Inventory inv) => inv.Count(GearRules.Arrows) + Enumerable.Range(0, GearRules.SlotCount).Sum(i => inv.Gear(i).Item == GearRules.Arrows ? inv.Gear(i).Count : 0);

    static void Dodge()
    {
        float way = 0;
        for (float t = 0; t < DodgeRules.Seconds; t += 0.001f) way += DodgeRules.SpeedAt(t) * 0.001f;
        Assert.Near(DodgeRules.Distance, way, 0.05, "length of the roll");
        Assert.True(NetRules.MovePlausible(0, 0, DodgeRules.Distance, 0, DodgeRules.Seconds, 7.6), "the server's speed check allows it");
        var w = Setup(40, 0);
        w.A.VitalsOf(Me).Set(100, 100, 100);
        w.A.Handle(Me, new HeroDodgeCommand(0, 0));
        Assert.Equal(0, w.S.Of<HeroDodgeEvent>().Count, "no direction, no roll");
        w.A.Handle(Me, new HeroDodgeCommand(3, 4));
        var e = w.S.Of<HeroDodgeEvent>().Single();
        Assert.True(e.NetId == Me && Math.Abs(e.Dx - 0.6) < 1e-9 && Math.Abs(e.Dz - 0.8) < 1e-9 && w.A.HeroDodging(Me), "told to everybody");
        w.A.Handle(Me, new HeroDodgeCommand(1, 0));
        Assert.Equal(1, w.S.Of<HeroDodgeEvent>().Count, "the pause holds");
        Run(w, DodgeRules.SafeSeconds + 0.1);
        Assert.False(w.A.HeroDodging(Me), "the protection is short");
        Run(w, DodgeRules.Cooldown);
        w.A.Handle(Me, new HeroDodgeCommand(1, 0));
        Assert.Equal(2, w.S.Of<HeroDodgeEvent>().Count, "ready again");
        Run(w, 3);
        // A wolf bites while he rolls: no harm. He rolls whenever he may, so some bites hit and some miss.
        w.A.SpawnEnemy("wolf", 41.5, 0, 41.5, 0);
        Run(w, 40, () => w.A.HitsDodged > 0, () =>
        {
            w.A.VitalsOf(Me).Set(100, 100, 100);
            w.A.Handle(Me, new HeroDodgeCommand(1, 0));
        });
        Assert.True(w.A.HitsDodged > 0 && w.S.Of<HeroDodgeEvent>().Any(d => d.Avoided), "a bite avoided");
        w.A.VitalsOf(Me).Set(100, 100, 1);
        Run(w, 20, () => w.A.HeroIsDown(Me));
        int n = w.S.Of<HeroDodgeEvent>().Count;
        w.A.Handle(Me, new HeroDodgeCommand(1, 0));
        Assert.True(w.A.HeroIsDown(Me) && w.S.Of<HeroDodgeEvent>().Count == n, "lying down: no roll");
    }

    static void HomeHealing()
    {
        double Gain(double x)
        {
            var w = Setup(x, 0);
            w.A.VitalsOf(Me).Set(100, 100, 40);
            Run(w, 10);
            return w.A.VitalsOf(Me).Health - 40;
        }
        double home = Gain(8), away = Gain(80);
        Console.WriteLine($"     10 s: +{home:0.0} at the town centre, +{away:0.0} far away");
        Assert.True(home > away + 8, "faster at home");
    }
}
