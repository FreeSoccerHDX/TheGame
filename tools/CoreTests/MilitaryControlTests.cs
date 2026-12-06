using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.34 military control: four stances (Angreifen, Verteidigen, Fliehen, Standhaft), "Stellung halten" as a flag,
/// old saves' stance 2, patrols through several points, towers garrisoned only by Bogenschützen (workers released), saves.</summary>
public static class MilitaryControlTests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("military 0.34: stance rules, V order, old stance 2 = Angreifen + Stellung halten", Rules);
        add("military 0.34: Angreifen attacks, Verteidigen waits, Standhaft does nothing, Fliehen runs", Stances);
        add("military 0.34: Stellung halten is a flag apart from the stance (G on / off, old clients)", Hold);
        add("military 0.34: patrol loops through several points", Patrol);
        add("military 0.34: only Bogenschützen garrison towers; workers of old saves climb down", Towers);
        add("military 0.34: alarm, crew + and Hinauswerfen use archers", TowerCrew);
        add("military 0.34: hold and patrol saved (sync = capture), codec", Saves);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public bool Noticed(int netId, string text) => Events.Any(x => (x.To == netId || x.To == 0) && x.Event is NoticeEvent n && n.Text == text);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static (GameAuthority A, Sink S) Setup()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
        var s = new Sink();
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = s, GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false,
        };
        a.AddPlayer(Me, new Inventory(24), 0, -8);
        a.SetPlayerId(Me, "p1");
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -4, Z = -4, Team = Team });
        a.Buildings.Add(new Building { Def = "building.house", X = -12, Z = -4, Team = Team });
        a.Buildings.Add(new Building { Def = "building.house", X = -16, Z = -4, Team = Team });
        a.AllowDebugCommands = true;
        a.TroopUpkeep = false;
        return (a, s);
    }

    static void Run(GameAuthority a, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            a.Changes.Now += 0.05;
            a.Tick(0.05);
            if (until != null && until()) return;
        }
    }

    static List<long> Ids(params Unit[] units) => units.Select(u => u.Id).ToList();

    static double Dist(Unit u, double x, double z) => Math.Sqrt((u.X - x) * (u.X - x) + (u.Z - z) * (u.Z - z));

    static void Rules()
    {
        Assert.Equal("Angreifen,Verteidigen,Fliehen,Standhaft", string.Join(",", MilitaryRules.Stances.Select(MilitaryRules.StanceName)), "four stances in V order");
        Assert.Equal(TroopStance.Defend, MilitaryRules.NextStance(TroopStance.Attack), "V: Angreifen -> Verteidigen");
        Assert.Equal(TroopStance.Flee, MilitaryRules.NextStance(TroopStance.Defend), "V: -> Fliehen");
        Assert.Equal(TroopStance.StandFast, MilitaryRules.NextStance(TroopStance.Flee), "V: -> Standhaft");
        Assert.Equal(TroopStance.Attack, MilitaryRules.NextStance(TroopStance.StandFast), "V: -> Angreifen");
        Assert.Equal(TroopStance.Defend, MilitaryRules.NextStance(TroopStance.Hold), "V from an old hold: Angreifen -> Verteidigen");
        foreach (var s in MilitaryRules.Stances) Assert.True(MilitaryRules.StanceTip(s).Contains('\n') && MilitaryRules.StanceTip(s).StartsWith(MilitaryRules.StanceName(s)), $"{s}: tooltip");
        // Old saves: stance 2 = the old "Stellung halten".
        var old = new Unit { Kind = MilitaryRules.Warrior, Stance = 2 };
        Assert.True(MilitaryRules.Holds(old) && MilitaryRules.StanceOf(old) == TroopStance.Attack, "old stance 2 reads as Angreifen + holding");
        Assert.True(MilitaryRules.Normalize(old) && old.Stance == 0 && old.Holding, "normalized");
        Assert.False(MilitaryRules.Normalize(old), "once");
        var odd = new Unit { Kind = MilitaryRules.Warrior, Stance = 9 };
        Assert.True(MilitaryRules.Normalize(odd) && odd.Stance == 0 && !odd.Holding, "unknown values become Angreifen");
        Assert.True(MilitaryRules.IsStanceValue(3) && !MilitaryRules.IsStanceValue(2) && !MilitaryRules.IsStanceValue(5), "stance values");
        Assert.Equal("Angreifen, hält Stellung", MilitaryRules.StanceText(new Unit { Kind = MilitaryRules.Warrior, Holding = true }), "text");
        // Notice radius: Verteidigen, Fliehen, Standhaft look for nobody; holding = only the reach.
        var warrior = MilitaryRules.Get(MilitaryRules.Warrior);
        var archer = MilitaryRules.Get(MilitaryRules.Archer);
        Assert.True(MilitaryRules.NoticeRadius(warrior, TroopStance.Attack) >= warrior.Aggro, "Angreifen notices");
        foreach (var s in new[] { TroopStance.Defend, TroopStance.Flee, TroopStance.StandFast })
            Assert.Equal(0.0, MilitaryRules.NoticeRadius(warrior, s), $"{s} notices nobody");
        Assert.True(MilitaryRules.NoticeRadius(archer, TroopStance.Attack, 1, holding: true) >= archer.Range, "holding archers still shoot as far");
        // Towers: only archers.
        Assert.True(MilitaryRules.CanGarrison(new Unit { Kind = MilitaryRules.Archer }), "archer");
        Assert.False(MilitaryRules.CanGarrison(new Unit { Kind = MilitaryRules.Warrior }) || MilitaryRules.CanGarrison(new Unit { Kind = UnitRules.Worker }) || MilitaryRules.CanGarrison(new Unit { Kind = MilitaryRules.Cavalry }), "nobody else");
        // Patrol points.
        Assert.True(MilitaryRules.CleanPatrol(new List<double> { 1, 2, 1.5, 2.5, 10, 2, double.NaN, 3 }) is { Length: 4 } p && p[2] == 10, "too close and broken points dropped");
        Assert.Equal(MilitaryRules.MaxPatrolPoints * 2, MilitaryRules.CleanPatrol(Enumerable.Range(0, 40).SelectMany(i => new double[] { i * 3, 0 }).ToList()).Length, "at most 12 points");
        Assert.True(MilitaryRules.CleanPatrol(new List<double> { 1 }) == null, "no point");
        var legacy = new Unit { Kind = MilitaryRules.Warrior, Order = UnitOrder.Patrol, AnchorX = 1, AnchorZ = 2, GoalX = 5, GoalZ = 6 };
        Assert.True(MilitaryRules.PatrolRoute(legacy) is { Count: 2 } r && r[1] == (5, 6), "a 0.33 patrol: start and goal");
    }

    static void Stances()
    {
        var (a, s) = Setup();
        // Angreifen vs Verteidigen: each 9 m from a bandit that stands still.
        var attacker = a.SpawnSoldier(Team, MilitaryRules.Warrior, 40, 0);
        var defender = a.SpawnSoldier(Team, MilitaryRules.Warrior, 40, 60);
        a.CommandTroops(Me, new TroopCommand(Ids(defender), "stance", Value: (int)TroopStance.Defend));
        Assert.Equal((byte)TroopStance.Defend, defender.Stance, "Verteidigen set");
        long b1 = a.SpawnEnemy(CombatRules.Bandit, 49, 0, 49, 0), b2 = a.SpawnEnemy(CombatRules.Bandit, 49, 60, 49, 60);
        a.Units.Get(b1).Order = UnitOrder.Idle;
        a.Units.Get(b2).Order = UnitOrder.Idle;
        Run(a, 1.0);
        Assert.True(attacker.X > 40.8, $"Angreifen goes for the bandit ({attacker.X:0.00})");
        Assert.True(Math.Abs(defender.X - 40) < 0.3, $"Verteidigen waits ({defender.X:0.00})");
        a.ClearEnemies();
        // Standhaft: hurt, it does nothing.
        var stand = a.SpawnSoldier(Team, MilitaryRules.Warrior, 80, 0);
        a.CommandTroops(Me, new TroopCommand(Ids(stand), "stance", Value: (int)TroopStance.StandFast));
        long b3 = a.SpawnEnemy(CombatRules.Bandit, 81.2, 0, 81.2, 0);
        Run(a, 4, () => stand.Damage > 0);
        Assert.True(stand.Damage > 0, "the bandit hits it");
        Run(a, 2);
        Assert.True(a.Units.Get(b3) is { Damage: 0 }, "Standhaft never hits back");
        Assert.True(Dist(stand, 80, 0) < 1.5 && stand.Order == UnitOrder.Idle, "and stays");
        a.ClearEnemies();
        // Fliehen: hurt, it runs away and guards there.
        var flee = a.SpawnSoldier(Team, MilitaryRules.Spearman, 120, 0);
        a.CommandTroops(Me, new TroopCommand(Ids(flee), "stance", Value: (int)TroopStance.Flee));
        long b4 = a.SpawnEnemy(CombatRules.Bandit, 121.2, 0, 121.2, 0);
        Run(a, 4, () => flee.Order == UnitOrder.Flee);
        Assert.True(flee.Order == UnitOrder.Flee && a.TroopFlights > 0, "Fliehen runs when attacked");
        Assert.Equal("Speerträger – flieht", MilitaryRules.StatusText(flee), "panel text");
        Run(a, 8, () => flee.Order == UnitOrder.Idle);
        Assert.True(Dist(flee, 120, 0) > 6, $"ran away ({Dist(flee, 120, 0):0.0} m)");
        Assert.True(a.Units.Get(b4) is { Damage: 0 }, "Fliehen never fights");
        a.ClearEnemies();
        // Old clients' stance 2 = Angreifen + Stellung halten.
        a.CommandTroops(Me, new TroopCommand(Ids(attacker), "stance", Value: 2));
        Assert.True(attacker.Stance == 0 && attacker.Holding, "old client's hold stance");
        Assert.Equal(0, a.CommandTroops(Me, new TroopCommand(Ids(attacker), "stance", Value: 7)), "unknown stance refused");
    }

    static void Hold()
    {
        var (a, _) = Setup();
        var u = a.SpawnSoldier(Team, MilitaryRules.Warrior, 30, 0);
        a.CommandTroops(Me, new TroopCommand(Ids(u), "stance", Value: (int)TroopStance.Defend));
        a.CommandTroops(Me, new TroopCommand(Ids(u), "hold"));
        Assert.True(u.Holding && u.Stance == (byte)TroopStance.Defend, "G holds and keeps the stance");
        Assert.Equal("Krieger – hält Stellung", MilitaryRules.StatusText(u), "panel");
        a.OrderUnits(Me, new UnitOrderCommand(Ids(u), UnitOrder.Move, 36, 0));
        Run(a, 6, () => u.Order == UnitOrder.Idle);
        Assert.True(u.Holding && Dist(u, 36, 0) < 1.5, "moved and holds there");
        a.CommandTroops(Me, new TroopCommand(Ids(u), "hold", Value: 1));
        Assert.False(u.Holding, "G again lets go");
        Assert.Equal((byte)TroopStance.Defend, u.Stance, "stance unchanged");
        // A world from 0.33: stance 2 on a unit becomes Angreifen + holding at its first step.
        var old = a.SpawnSoldier(Team, MilitaryRules.Archer, 50, 0);
        old.Stance = 2;
        Run(a, 0.2);
        Assert.True(old.Stance == 0 && old.Holding, "old save normalized by the authority");
        // A ram holds too (Warbands: no own targets while holding).
        Assert.True(MilitaryRules.Holds(old), "Holds");
    }

    static void Patrol()
    {
        var (a, _) = Setup();
        var u = a.SpawnSoldier(Team, MilitaryRules.Warrior, 20, 20);
        var pts = new List<double> { 30, 20, 30, 30, 20, 30 };
        Assert.Equal(1, a.CommandTroops(Me, new TroopCommand(Ids(u), "patrol", 30, 20, Points: pts)), "patrol with 3 points");
        Assert.True(u.Order == UnitOrder.Patrol && u.Patrol?.Length == 6 && u.PatrolIndex == 0, "a loop through the three points");
        var seen = new List<int> { u.PatrolIndex };
        for (int i = 0; i < 4; i++)
        {
            int was = u.PatrolIndex;
            Run(a, 20, () => u.PatrolIndex != was);
            seen.Add(u.PatrolIndex);
        }
        Assert.Equal("0,1,2,0,1", string.Join(",", seen), "walks 1 → 2 → 3 → 1 → …");
        Assert.True(MilitaryRules.PatrolRoute(u).Count == 3, "route for the view");
        // Two soldiers: the formation offset keeps them apart; each starts at the first point.
        var v = a.SpawnSoldier(Team, MilitaryRules.Spearman, 21, 20);
        a.CommandTroops(Me, new TroopCommand(Ids(u, v), "patrol", Points: pts));
        Assert.True(u.Patrol[0] != v.Patrol[0] || u.Patrol[1] != v.Patrol[1], "offsets");
        // Holding soldiers walk when sent on patrol; stop ends it.
        a.CommandTroops(Me, new TroopCommand(Ids(u), "hold"));
        a.CommandTroops(Me, new TroopCommand(Ids(u), "patrol", Points: pts));
        Assert.True(!u.Holding && u.Order == UnitOrder.Patrol, "a patrol walks");
        a.CommandTroops(Me, new TroopCommand(Ids(u), "stop"));
        Assert.True(u.Order == UnitOrder.Idle && u.Patrol == null, "stop clears the route");
        // Points out of reach: refused.
        Assert.Equal(0, a.CommandTroops(Me, new TroopCommand(Ids(u), "patrol", Points: new List<double> { 2000, 0, 2000, 10 })), "too far");
        // The view of a 0.33 patrol (no points) still loops start ↔ goal.
        var legacy = a.SpawnSoldier(Team, MilitaryRules.Warrior, 0, 30);
        legacy.Order = UnitOrder.Patrol;
        (legacy.AnchorX, legacy.AnchorZ, legacy.GoalX, legacy.GoalZ) = (0, 30, 8, 30);
        Run(a, 15, () => legacy.PatrolBack);
        Assert.True(legacy.PatrolBack, "old patrol still turns");
    }

    static Building Tower(GameAuthority a, double x, double z) =>
        a.Buildings.Add(new Building { Def = DefenseRules.Watchtower, X = (int)x, Z = (int)z, Team = Team });

    static void Towers()
    {
        var (a, s) = Setup();
        var tower = Tower(a, 30, 0);
        var archer = a.SpawnSoldier(Team, MilitaryRules.Archer, 26, 5);
        var warrior = a.SpawnSoldier(Team, MilitaryRules.Warrior, 27, 5);
        long workerId = a.SpawnWorker(Team, 25, 5);
        var worker = a.Units.Get(workerId);
        // Only warriors and workers: refused with a notice.
        Assert.Equal(0, a.CommandTroops(Me, new TroopCommand(Ids(warrior, worker), "garrison", Target: tower.Id)), "no archer");
        Assert.True(s.Noticed(Me, MilitaryRules.TextArchersOnly), "notice: only archers");
        // Right click with all three on the tower: the archer climbs in, the warrior walks there, the worker is told.
        int n = a.OrderUnits(Me, new UnitOrderCommand(Ids(archer, warrior, worker), UnitOrder.Build, 31, 1, null, tower.Id));
        Assert.True(n > 0 && archer.Order == UnitOrder.Work && archer.Target == tower.Id, "archer goes to the tower");
        Assert.True(warrior.Order == UnitOrder.Move, "warrior walks there");
        Assert.False(worker.Order == UnitOrder.Work && worker.Target == tower.Id, "the worker is not employed");
        Run(a, 10, () => archer.Activity == UnitActivity.Inside);
        Assert.Equal(UnitActivity.Inside, archer.Activity, "archer inside");
        Assert.Equal(1, a.GarrisonOf(tower.Id), "garrison 1");
        Assert.Equal("Bogenschütze – besetzt einen Turm", MilitaryRules.StatusText(archer), "panel");
        // The tower shoots.
        int shots = 0;
        a.ArrowShot += (b, t) => { if (b.Id == tower.Id) shots++; };
        a.SpawnEnemy(CombatRules.Wolf, 42, 1, 42, 1);
        Run(a, 6, () => shots > 0);
        Assert.True(shots > 0, "manned by an archer, the tower shoots");
        a.ClearEnemies();
        // The job board sends no worker to a tower; a worker of an old save inside climbs down.
        var tower2 = Tower(a, 30, 20);
        Run(a, 20);
        Assert.False(a.Units.All.Any(u => !MilitaryRules.IsSoldier(u) && u.Order == UnitOrder.Work && u.Target == tower2.Id), "no worker employed by the job board");
        worker.Order = UnitOrder.Work;
        worker.Target = tower2.Id;
        worker.Activity = UnitActivity.Inside;
        Run(a, 1);
        Assert.False(worker.Order == UnitOrder.Work && worker.Target == tower2.Id, "old save: the worker climbs down");
        Assert.Equal(0, a.GarrisonOf(tower2.Id), "nobody up");
        // "Bogenschützen holen": the nearest idle archer within 80 m.
        var archer2 = a.SpawnSoldier(Team, MilitaryRules.Archer, 40, 25);
        Assert.Equal(1, a.CommandTroops(Me, new TroopCommand(null, "garrison", Target: tower2.Id)), "call archers");
        Run(a, 10, () => archer2.Activity == UnitActivity.Inside);
        Assert.Equal(1, a.GarrisonOf(tower2.Id), "called archer up");
        // A full tower: refused.
        a.SpawnSoldier(Team, MilitaryRules.Archer, 38, 25);
        Assert.Equal(0, a.CommandTroops(Me, new TroopCommand(null, "garrison", Target: tower2.Id)), "full");
        Assert.True(s.Noticed(Me, MilitaryRules.TextTowerFull), "notice: full");
        // "stop" brings an archer down.
        a.CommandTroops(Me, new TroopCommand(Ids(archer2), "stop"));
        Assert.True(archer2.Order == UnitOrder.Idle && archer2.Activity == UnitActivity.Idle && a.GarrisonOf(tower2.Id) == 0, "down again");
    }

    static void TowerCrew()
    {
        var (a, _) = Setup();
        var tower = Tower(a, 30, 0);
        var x1 = a.SpawnSoldier(Team, MilitaryRules.Archer, 26, 6);
        var x2 = a.SpawnSoldier(Team, MilitaryRules.Archer, 24, 6);
        // Alarm: the nearest idle archer climbs up; Entwarnung: down again.
        a.Alarm(Team, true);
        Assert.True(x1.Order == UnitOrder.Work && x1.Target == tower.Id, "alarm sends the nearest archer");
        Run(a, 8, () => x1.Activity == UnitActivity.Inside);
        Assert.Equal(1, a.GarrisonOf(tower.Id), "alarm: manned");
        a.Alarm(Team, false);
        Assert.Equal(UnitOrder.Idle, x1.Order, "Entwarnung: down");
        // Crew 0, then + : an idle archer comes.
        a.SetCrew(Me, tower.Id, 0);
        a.SetCrew(Me, tower.Id, 1);
        Assert.True(new[] { x1, x2 }.Count(u => u.Order == UnitOrder.Work && u.Target == tower.Id) == 1, "crew +: one archer comes");
        var up = new[] { x1, x2 }.First(u => u.Order == UnitOrder.Work);
        var other = up == x1 ? x2 : x1;
        Run(a, 8, () => up.Activity == UnitActivity.Inside);
        // Hinauswerfen: he comes down, the other archer takes the place.
        a.SetCrew(Me, tower.Id, 1, up.Id);
        Assert.True(up.Order == UnitOrder.Idle && other.Order == UnitOrder.Work && other.Target == tower.Id, "swap with the other archer");
    }

    static void Saves()
    {
        LoadDataOnly();
        string sa = Program.NewTempFolder("troopcontrol_sync"), sb = Program.NewTempFolder("troopcontrol_capture");
        var units = new UnitStore();
        var u = units.Add(new Unit { Team = Team, Kind = MilitaryRules.Warrior, X = 3, Z = 4, Stance = (byte)TroopStance.Flee, Holding = true, Order = UnitOrder.Patrol, Patrol = new double[] { 1, 2, 3, 4, 5, 6 }, PatrolIndex = 2 });
        units.Save(sa);
        var batch = new SaveBatch(sb);
        batch.Add(units.CaptureSave(sb));
        var r = SaveWriter.Run(batch);
        Assert.True(r.Ok, "capture: " + r.Error);
        Assert.True(File.ReadAllBytes(Path.Combine(sa, UnitStore.FileName)).SequenceEqual(File.ReadAllBytes(Path.Combine(sb, UnitStore.FileName))), "same bytes");
        var back = new UnitStore();
        back.Load(sa);
        var b = back.Get(u.Id);
        Assert.True(b.Holding && b.Stance == (byte)TroopStance.Flee && b.Patrol?.Length == 6 && b.Patrol[5] == 6 && b.PatrolIndex == 2, "hold, stance and route back");
        var mirror = new Unit();
        mirror.CopyFrom(b);
        Assert.True(mirror.Holding && mirror.Patrol?.Length == 6 && mirror.PatrolIndex == 2, "CopyFrom (clients)");
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new CommandMsg(new TroopCommand(new List<long> { 1 }, "patrol", Points: new List<double> { 1, 2, 3, 4 }))), out var m, out string err), err);
        Assert.True(((CommandMsg)m).Command is TroopCommand tc && tc.Points?.Count == 4 && tc.Points[3] == 4, "points in the codec");
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new CommandMsg(new TroopCommand(null, "garrison", Target: 9))), out var m2, out err), err);
        Assert.True(((CommandMsg)m2).Command is TroopCommand g && g.Op == "garrison" && g.Target == 9 && g.Points == null, "garrison codec");
    }

    static void LoadDataOnly()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
    }
}
