using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.33 combat timing of the own units: workers' and soldiers' blows land after their wind-up (GameAuthority.Blows.cs).</summary>
public static class UnitStrikeTests
{
    const int Seed = 4343;
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("strikes 0.33: wind-ups of workers and soldiers stay inside their cycle; damage per second unchanged", Rules);
        add("strikes 0.33: a soldier's blow starts with a UnitStrikeEvent and its damage lands one wind-up later; the cycle stays AttackSeconds", SoldierBlow);
        add("strikes 0.33: a worker's blow lands after its wind-up; a target that left the reach is missed", WorkerBlow);
        add("strikes 0.33: an archer's arrow leaves (and hits) at the end of its draw", ArcherBlow);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) => Array.Empty<(ResourceId, NodeFacts)>();
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent E, double At)> Sent = new();
        public Func<double> Now;
        public void Send(int netId, GameEvent e) => Sent.Add((netId, e, Now()));
        public void Broadcast(GameEvent e) => Sent.Add((0, e, Now()));
    }

    sealed class World
    {
        public WorldChanges Changes;
        public GameAuthority A;
        public Sink Sink;
    }

    static World Setup()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        var w = new World { Changes = new WorldChanges(Seed) { Now = 5000 }, Sink = new Sink() };
        w.Sink.Now = () => w.Changes.Now;
        w.A = new GameAuthority(w.Changes, new PileStore(), new NoNodes()) { Sink = w.Sink, Events = new EventBus(), EnemyMode = EnemyMode.Normal, EnemySpawning = false, TroopUpkeep = false };
        w.A.Village = new VillageStore();
        w.A.AddPlayer(Me, new Inventory(8), 0, 0);
        w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -40, Z = -40, Team = Team });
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

    /// <summary>Strike starts and hits by unit <paramref name="by"/>: (time of the strike, wind-up) and hit times.</summary>
    static (List<(double At, float Windup)> Strikes, List<double> Hits) Of(World w, long by) =>
        (w.Sink.Sent.Where(s => s.E is UnitStrikeEvent e && e.Unit == by).Select(s => (s.At, ((UnitStrikeEvent)s.E).Windup)).ToList(),
         w.Sink.Sent.Where(s => s.E is CombatHitEvent h && h.By == by).Select(s => s.At).Distinct().ToList());

    static void Rules()
    {
        foreach (var k in MilitaryRules.Kinds)
        {
            float wu = UnitStrikeRules.TroopWindup(k);
            Assert.True(wu >= CombatRules.MinWindup - 1e-4 && wu < k.AttackSeconds, $"{k.Name}: wind-up {wu:0.00} s inside the cycle {k.AttackSeconds} s");
            Assert.Near(k.Damage / k.AttackSeconds, UnitStrikeRules.Dps(k.Damage, k.AttackSeconds), 1e-4, $"{k.Name}: damage per second = damage / cycle");
        }
        float ww = UnitStrikeRules.WorkerWindup;
        Assert.True(ww >= CombatRules.MinWindup - 1e-4 && ww < CombatRules.WorkerAttackSeconds, $"worker wind-up {ww:0.00}");
        Assert.Near(CombatRules.WorkerAttackSeconds * CombatRules.WindupShare, ww, 1e-4, "the enemies' share of the cycle");
    }

    static void SoldierBlow()
    {
        var w = Setup();
        var k = w.A.SpawnSoldier(Team, MilitaryRules.Warrior, 20, 0);
        long wolf = w.A.SpawnEnemy(CombatRules.Wolf, 21.3, 0, 21.3, 0);
        var def = MilitaryRules.Get(MilitaryRules.Warrior);
        float wu = UnitStrikeRules.TroopWindup(def);
        Run(w, 15, () => Of(w, k.Id).Hits.Count >= 3 || w.A.Units.Get(wolf) == null);
        var (strikes, hits) = Of(w, k.Id);
        Assert.True(strikes.Count >= 2 && hits.Count >= 2, $"strikes {strikes.Count}, hits {hits.Count}");
        Assert.True(strikes.All(s => Math.Abs(s.Windup - wu) < 1e-4), "the event carries the soldier's wind-up");
        Assert.True(w.Sink.Sent.Any(s => s.E is UnitStrikeEvent e && e.Unit == k.Id && s.To == Me), "the player near sees the swing start");
        for (int i = 0; i < Math.Min(strikes.Count, hits.Count); i++)
            Assert.Near(wu, hits[i] - strikes[i].At, 0.08, $"blow {i + 1} lands after the wind-up");
        Assert.Near(def.AttackSeconds, strikes[1].At - strikes[0].At, 0.08, "one blow per AttackSeconds (damage per second unchanged)");
        Assert.True(w.A.BlowsLanded >= 2, "blows counted");
        // The soldier is ordered away during the wind-up: the blow does not land.
        if (w.A.Units.Get(wolf) is { } wu2)
        {
            int n0 = Of(w, k.Id).Strikes.Count;
            Run(w, 3, () => Of(w, k.Id).Strikes.Count > n0);
            int h0 = Of(w, k.Id).Hits.Count, missed = w.A.BlowsMissed;
            w.A.Handle(Me, new UnitOrderCommand(new List<long> { k.Id }, UnitOrder.Move, k.X - 15, k.Z));
            Run(w, wu + 0.1);
            Assert.Equal(h0, Of(w, k.Id).Hits.Count, "no damage from a blow given up");
            Assert.Equal(missed + 1, w.A.BlowsMissed, "counted as a miss");
        }
    }

    static void WorkerBlow()
    {
        var w = Setup();
        long worker = w.A.SpawnWorker(Team, 30, 0);
        long bandit = w.A.SpawnEnemy(CombatRules.Bandit, 31.0, 0, 31.0, 0);
        w.A.Handle(Me, new UnitOrderCommand(new List<long> { worker }, UnitOrder.Attack, 31, 0, null, bandit));
        float wu = UnitStrikeRules.WorkerWindup;
        Run(w, 10, () => Of(w, worker).Hits.Count >= 2);
        var (strikes, hits) = Of(w, worker);
        Assert.True(strikes.Count >= 2 && hits.Count >= 2, $"worker strikes {strikes.Count}, hits {hits.Count}");
        Assert.Near(wu, hits[0] - strikes[0].At, 0.08, "the worker's blow lands after its wind-up");
        Assert.Near(CombatRules.WorkerAttackSeconds, strikes[1].At - strikes[0].At, 0.08, "one blow per cycle");
        // The bandit is moved out of reach during the wind-up: missed.
        int n0 = strikes.Count;
        Run(w, 3, () => Of(w, worker).Strikes.Count > n0);
        int h0 = Of(w, worker).Hits.Count;
        var b = w.A.Units.Get(bandit);
        if (b != null)
        {
            b.X += 5;
            Run(w, wu + 0.06);
            Assert.Equal(h0, Of(w, worker).Hits.Count, "out of reach + slack: no damage");
        }
    }

    static void ArcherBlow()
    {
        var w = Setup();
        var a = w.A.SpawnSoldier(Team, MilitaryRules.Archer, -20, 0);
        long wolf = w.A.SpawnEnemy(CombatRules.Wolf, -12, 0, -12, 0);
        float wu = UnitStrikeRules.TroopWindup(MilitaryRules.Get(MilitaryRules.Archer));
        Run(w, 10, () => Of(w, a.Id).Hits.Count >= 1);
        var (strikes, hits) = Of(w, a.Id);
        var arrow = w.Sink.Sent.FirstOrDefault(s => s.E is TroopArrowEvent e && e.Unit == a.Id);
        Assert.True(strikes.Count >= 1 && hits.Count >= 1 && arrow.E != null, $"draw {strikes.Count}, hits {hits.Count}, arrow {arrow.E != null}");
        Assert.Near(wu, arrow.At - strikes[0].At, 0.08, "the arrow leaves at the end of the draw");
        var ta = (TroopArrowEvent)arrow.E;
        double flight = ProjectileRules.FlightSeconds(Math.Sqrt((ta.ToX - ta.FromX) * (ta.ToX - ta.FromX) + (ta.ToZ - ta.FromZ) * (ta.ToZ - ta.FromZ)));
        Assert.Near(wu + flight, hits[0] - strikes[0].At, 0.1, "0.36: and hits when the arrow arrives (draw + flight)");
    }
}
