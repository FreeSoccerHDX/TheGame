using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.45 package B: the hero as leader – auras and orders (HeroLeader45.cs, GameAuthority.HeroLeader45.cs).</summary>
public static class HeroLeader45Tests
{
    const int Me = NetConst.HostNetId, Friend = 2, Foe = 3;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("leader45: data/skills.json leader section (three orders, sane numbers, bad entries reported), texts match", Data);
        add("leader45: aura: own soldiers and workers near the hero only, two heroes do not add up, not while down, not for another clan", Aura);
        add("leader45: Angriff!: damage and speed for its time, idle soldiers attack, cooldown, only the own clan hears it", Charge);
        add("leader45: Halten!: soldiers stop, hold and take less damage; a new command frees them; patrols and G stay", Hold);
        add("leader45: Sammeln!: soldiers come and follow, then guard; a down hero or a cave ends and refuses orders", Rally);
        add("leader45: a hero in a cave: no aura for soldiers and workers (outside or beside him), orders refused, a running Sammeln! ends; back outside all is as before", InCave);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public string LastNotice(int netId) => Events.Where(x => x.To == netId).Select(x => x.Event).OfType<NoticeEvent>().LastOrDefault()?.Text ?? "";
        public int Orders(int netId) => Events.Count(x => x.To == netId && x.Event is HeroOrderEvent);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static string Read(string file) => File.ReadAllText(Path.Combine(Program.DataFolder, file));

    static (GameAuthority A, Sink S) World()
    {
        ItemDatabase.LoadFromJson(Read("items.json"));
        BuildingDatabase.LoadFromJson(Read("buildings.json"));
        EnemyDatabase.LoadFromJson(Read("enemies.json"));
        AttributeDatabase.LoadFromJson(Read("attributes.json"));
        SkillDatabase.LoadFromJson(Read("skills.json"));
        var s = new Sink();
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = s, GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false, TroopUpkeep = false, AllowDebugCommands = true,
        };
        a.AddPlayer(Me, new Inventory(24), 0, 0);
        a.AddPlayer(Friend, new Inventory(24), 200, 0);
        a.AddPlayer(Foe, new Inventory(24), 400, 0);
        a.SetPlayerId(Me, "p1");
        a.SetPlayerId(Friend, "p2");
        a.SetPlayerId(Foe, "p3");
        a.Handle(Foe, new DiplomacyCommand("found", Name: "Andere"));
        Assert.True(a.TeamOf(Foe) != Team && a.TeamOf(Friend) == Team, "two of the clan, one in another");
        return (a, s);
    }

    static void Run(GameAuthority a, double seconds)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            a.Changes.Now += 0.05;
            a.Tick(0.05);
        }
    }

    static void Data()
    {
        World();
        Assert.True(SkillDatabase.Warnings.Count == 0, "no warnings: " + string.Join("; ", SkillDatabase.Warnings));
        var d = LeaderRules.Data;
        Assert.Equal("rally,charge,hold", string.Join(",", d.Orders.Select(o => o.Id)), "orders");
        Assert.True(d.Radius is >= 10 and <= 20 && d.TroopDamage is > 0 and <= 20 && d.TroopArmour is > 0 and <= 2, "small aura");
        Assert.True(d.Orders.All(o => o.Cooldown >= o.Duration && o.Duration > 0 && o.Radius > 0 && o.Name.Length > 0 && File.Exists(Path.Combine(Program.DataFolder, "..", "assets", "icons", o.Icon))), "orders complete");
        string wiki = Read("wiki.json");
        Assert.True(wiki.Contains($"Umkreis von {d.Radius:0} m um den Helden machen {d.TroopDamage:0} % mehr Schaden und haben {d.TroopArmour:0} Rüstung mehr, Arbeiter dort arbeiten {AttributeDatabase.Get(HeroStats.WorkAura).Base:0} % schneller"), "wiki numbers = data");
        foreach (var o in d.Orders)
            Assert.True(o.Description.Contains($"{o.Radius:0} m") && o.Description.Contains($"{o.Duration:0} s") && (o.Damage <= 0 || o.Description.Contains($"{o.Damage:0} %")) && (o.Defence <= 0 || o.Description.Contains($"{o.Defence:0} %")), $"{o.Id}: description numbers");
        SkillDatabase.LoadFromJson("{ \"leader\": { \"radius\": -3, \"orders\": [ { \"id\": \"dance\" }, { \"id\": \"hold\", \"defence\": 400 }, { \"id\": \"hold\" } ] } }");
        Assert.True(SkillDatabase.Warnings.Count == 2 && LeaderRules.Data.Radius == 0 && LeaderRules.Data.Orders.Single().Defence == 90, "bad values bounded and reported");
        SkillDatabase.LoadFromJson("{}");
        Assert.True(LeaderRules.Data.TroopDamage == 0 && LeaderRules.Data.Orders.Count == 0, "no section: no bonus, no orders");
        SkillDatabase.LoadFromJson(Read("skills.json"));
    }

    static void Aura()
    {
        var (a, _) = World();
        var near = a.SpawnSoldier(Team, MilitaryRules.Warrior, 8, 0);
        var far = a.SpawnSoldier(Team, MilitaryRules.Warrior, 40, 0);
        var foreign = a.SpawnSoldier(a.TeamOf(Foe), MilitaryRules.Warrior, 5, 3);
        var worker = a.Units.Get(a.SpawnWorker(Team, 5, 5));
        var foreignWorker = a.Units.Get(a.SpawnWorker(a.TeamOf(Foe), 5, 6));
        Run(a, 0.6);
        double full = 1 + LeaderRules.Data.TroopDamage / 100, work = 1 + AttributeDatabase.Get(HeroStats.WorkAura).Base / 100;
        Assert.Near(full, a.LeaderDamage(near), 1e-9, "near soldier stronger");
        Assert.Near(1, a.LeaderDamage(far), 1e-9, "far soldier not");
        Assert.Near(1, a.LeaderDamage(foreign), 1e-9, "another clan's soldier not");
        Assert.Near(work, a.WorkAuraFactor(worker), 1e-9, "worker faster");
        Assert.Near(1, a.WorkAuraFactor(foreignWorker), 1e-9, "another clan's worker not");
        a.UpdatePosition(Friend, 8, 1, false);
        Run(a, 0.6);
        Assert.Near(full, a.LeaderDamage(near), 1e-9, "two heroes: no more than one");
        Assert.Near(work, a.WorkAuraFactor(worker), 1e-9, "two heroes: no more work either");
        a.UpdatePosition(Friend, 200, 1, false);
        a.DebugHurtHero(Me, 1000);
        Run(a, 0.6);
        Assert.Near(1, a.LeaderDamage(near), 1e-9, "not while he is down");
        Assert.Near(1, a.WorkAuraFactor(worker), 1e-9, "no work aura while he is down");
    }

    static void Charge()
    {
        var (a, s) = World();
        var w = a.SpawnSoldier(Team, MilitaryRules.Warrior, 6, 0);
        var foreign = a.SpawnSoldier(a.TeamOf(Foe), MilitaryRules.Warrior, 6, 3);
        a.Handle(Me, new HeroOrderCommand("dance"));
        Assert.Equal(0, s.Orders(Me), "unknown order ignored");
        a.Handle(Foe, new HeroOrderCommand(LeaderOrder.Charge));
        Assert.True(s.LastNotice(Foe).Contains(LeaderRules.TextNoSoldiers) && a.AbilityCooldown(Foe, LeaderRules.ProgressKey(LeaderOrder.Charge)) == 0, "nobody near: told, no cooldown");
        long bandit = a.SpawnEnemy(CombatRules.Bandit, 26, 0, 26, 0);
        a.Handle(Me, new HeroOrderCommand(LeaderOrder.Charge));
        Run(a, 0.1);
        var o = LeaderRules.Order(LeaderOrder.Charge);
        Assert.True(w.Order == UnitOrder.Attack && w.Target == bandit, $"attacks the bandit ({w.Order} {w.Target})");
        Run(a, 0.6);
        Assert.Near(1 + (LeaderRules.Data.TroopDamage + o.Damage) / 100, a.LeaderDamage(w), 1e-9, "aura and order");
        Assert.Near(1 + o.Speed / 100, a.LeaderSpeed(w), 1e-9, "faster");
        Assert.True(a.LeaderOrderOf(foreign) == null && a.LeaderSpeed(foreign) == 1, "another clan's soldier hears nothing");
        Assert.True(s.Orders(Me) == 1 && s.Orders(Friend) == 1 && s.Orders(Foe) == 0, "event to the own clan only");
        var p = s.Events.Where(x => x.To == Me).Select(x => x.Event).OfType<HeroProgressEvent>().Last().Progress;
        string key = LeaderRules.ProgressKey(LeaderOrder.Charge);
        Assert.True(p.Cooldowns[key] > o.Duration && p.Active[key] > 0, "cooldown and time left for the display");
        a.Handle(Me, new HeroOrderCommand(LeaderOrder.Charge));
        Assert.True(s.Orders(Me) == 1 && s.LastNotice(Me).Contains(SkillRules.TextAbilityCooldown), "cooldown refuses");
        Run(a, o.Duration);
        Assert.True(a.LeaderSpeed(w) == 1 && a.LeaderOrderOf(w) == null, "over after its time");
        Run(a, o.Cooldown - o.Duration);
        a.UpdatePosition(Me, w.X, w.Z, false);
        a.Handle(Me, new HeroOrderCommand(LeaderOrder.Charge));
        Assert.Equal(2, s.Orders(Me), "ready again");
    }

    static void Hold()
    {
        var (a, _) = World();
        var w = a.SpawnSoldier(Team, MilitaryRules.Warrior, 6, 0);
        var patrol = a.SpawnSoldier(Team, MilitaryRules.Warrior, 6, 4);
        a.Handle(Me, new TroopCommand(new List<long> { patrol.Id }, "patrol", 6, 12));
        a.Handle(Me, new UnitOrderCommand(new List<long> { w.Id }, UnitOrder.Move, 60, 0));
        Run(a, 0.5);
        a.Handle(Me, new HeroOrderCommand(LeaderOrder.Hold));
        double x = w.X;
        var o = LeaderRules.Order(LeaderOrder.Hold);
        Run(a, 0.6);
        Assert.True(w.Order == UnitOrder.Idle && !w.Holding && a.LeaderOrderOf(w) == LeaderOrder.Hold, "stops; the player's hold flag stays untouched");
        Assert.True(patrol.Order == UnitOrder.Patrol && a.LeaderOrderOf(patrol) == LeaderOrder.Hold, "the patrol walks on with the bonus");
        Assert.Near(1 - o.Defence / 100, a.LeaderTaken(w), 1e-9, "less damage");
        a.SpawnEnemy(CombatRules.Bandit, w.X + 9, 0, w.X + 9, 0);
        Run(a, 1);
        Assert.Near(x, w.X, 0.2, "does not run at an enemy");
        a.Handle(Me, new UnitOrderCommand(new List<long> { w.Id }, UnitOrder.Move, 30, 0));
        Assert.True(w.Order == UnitOrder.Move && a.LeaderOrderOf(w) == null && a.LeaderTaken(w) == 1, "a new command frees him");
        Run(a, o.Duration);
        Assert.True(a.LeaderOrderOf(patrol) == null, "over after its time");
    }

    static void Rally()
    {
        var (a, s) = World();
        var troops = Enumerable.Range(0, 4).Select(i => a.SpawnSoldier(Team, MilitaryRules.Warrior, 25, i * 1.5)).ToList();
        var guard = a.SpawnSoldier(Team, MilitaryRules.Warrior, 25, -3);
        guard.Holding = true;
        a.Handle(Me, new HeroOrderCommand(LeaderOrder.Rally));
        Run(a, 8);
        double Far(Unit u, double hx) => Math.Sqrt((u.X - hx) * (u.X - hx) + u.Z * u.Z);
        Assert.True(troops.All(u => Far(u, 0) < 8), "gathered: " + string.Join(", ", troops.Select(u => $"{Far(u, 0):0.0}")));
        Assert.True(Math.Abs(guard.X - 25) < 1, "a soldier told to hold stays");
        a.UpdatePosition(Me, -14, 0, false);
        Run(a, 8);
        Assert.True(troops.All(u => Far(u, -14) < 8), "followed: " + string.Join(", ", troops.Select(u => $"{Far(u, -14):0.0}")));
        Run(a, LeaderRules.Order(LeaderOrder.Rally).Duration);
        a.UpdatePosition(Me, -60, 0, false);
        Run(a, 3);
        Assert.True(troops.All(u => u.Order == UnitOrder.Idle && Far(u, -14) < 8), "afterwards they guard there");
        a.UpdatePosition(Me, -14, 0, false);
        a.Handle(Me, new HeroOrderCommand(LeaderOrder.Rally));
        Assert.Equal(2, s.Orders(Me), "called again");
        a.DebugHurtHero(Me, 1000);
        Run(a, 1);
        Assert.True(troops.All(u => a.LeaderOrderOf(u) == null), "a fallen hero leads nobody");
        a.Handle(Me, new HeroOrderCommand(LeaderOrder.Hold));
        Assert.True(s.Orders(Me) == 2 && s.LastNotice(Me).Contains(SkillRules.TextAbilityDown), "no orders while down");
    }

    static void InCave()
    {
        var (a, s) = World();
        CaveDatabase.LoadFromJson(Read("caves.json"));
        a.Caves = new Gnomeworks.World.WorldGenerator(1234, 4096, 4096).Caves;
        var site = a.Caves.Open.First();
        var (ox, oz) = site.OutsidePos;
        var (ix, iz) = site.InsidePos(0);
        Assert.True(a.InCaveSpace(ix, iz) && !a.InCaveSpace(ox, oz), "inside and outside");
        a.UpdatePosition(Me, ox, oz, false);
        var outside = a.SpawnSoldier(Team, MilitaryRules.Warrior, ox + 1, oz);
        var worker = a.Units.Get(a.SpawnWorker(Team, ox - 1, oz));
        double full = 1 + LeaderRules.Data.TroopDamage / 100;
        Run(a, 0.6);
        Assert.True(a.InLeaderAura(outside) && a.WorkAuraFactor(worker) > 1, "before: aura at the entrance");
        Assert.Near(full, a.LeaderDamage(outside), 1e-9, "before: stronger");
        a.Handle(Me, new HeroOrderCommand(LeaderOrder.Rally));
        Assert.True(s.Orders(Me) == 1 && a.LeaderOrderOf(outside) == LeaderOrder.Rally, "before: the order counts");

        a.UpdatePosition(Me, ix, iz, false);
        var inside = a.SpawnSoldier(Team, MilitaryRules.Warrior, ix + 1, iz);
        var miner = a.Units.Get(a.SpawnWorker(Team, ix - 1, iz));
        Run(a, 0.6);
        foreach (var u in new[] { outside, inside })
            Assert.True(!a.InLeaderAura(u) && a.LeaderDamage(u) == 1 && a.LeaderSpeed(u) == 1 && a.LeaderTaken(u) == 1, $"no bonus ({(u == inside ? "beside him" : "outside")})");
        Assert.True(a.WorkAuraFactor(worker) == 1 && a.WorkAuraFactor(miner) == 1, "no work aura");
        Assert.True(a.LeaderOrderOf(outside) == null, "Sammeln! is over");
        double cooldown = a.AbilityCooldown(Me, LeaderRules.ProgressKey(LeaderOrder.Rally));
        var (x, z) = (outside.X, outside.Z);
        foreach (var o in LeaderRules.Data.Orders)
        {
            a.Handle(Me, new HeroOrderCommand(o.Id));
            Assert.True(s.LastNotice(Me).Contains(LeaderRules.TextCave), $"{o.Id}: told why ({s.LastNotice(Me)})");
            Assert.True(a.LeaderOrderOf(inside) == null && a.LeaderOrderOf(outside) == null, $"{o.Id}: nobody is under it");
            if (o.Id != LeaderOrder.Rally) Assert.Near(0, a.AbilityCooldown(Me, LeaderRules.ProgressKey(o.Id)), 1e-9, $"{o.Id}: no cooldown used up");
        }
        Assert.True(s.Orders(Me) == 1 && a.AbilityCooldown(Me, LeaderRules.ProgressKey(LeaderOrder.Rally)) <= cooldown, "no order went out");
        Run(a, 5);
        Assert.True(Math.Abs(outside.X - x) < 1 && Math.Abs(outside.Z - z) < 1, "nobody runs after him");

        a.RemoveUnit(inside.Id);
        a.UpdatePosition(Me, ox, oz, false);
        Run(a, 0.6);
        Assert.Near(full, a.LeaderDamage(outside), 1e-9, "outside again: aura back");
        a.Handle(Me, new HeroOrderCommand(LeaderOrder.Hold));
        Assert.True(s.Orders(Me) == 2 && a.LeaderOrderOf(outside) == LeaderOrder.Hold, "outside again: orders count");
    }
}
