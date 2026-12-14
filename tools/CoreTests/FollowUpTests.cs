using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>After an attack order workers and soldiers clear the enemies close by, then stop (GameAuthority.FollowUp.cs).</summary>
public static class FollowUpTests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("follow-up: workers attack the next enemy a few metres away, not one farther off, then stop", WorkersGoOn);
        add("follow-up: soldiers by stance: Verteidigen and Angreifen clear the place, Standhaft and Fliehen stop", SoldiersByStance);
        add("follow-up: the circle stays at the first target; a new order starts anew", CircleStays);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static GameAuthority Setup()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false, AllowDebugCommands = true,
        };
        a.AddPlayer(Me, new Inventory(24), -12, -12);
        a.SetPlayerId(Me, "p1");
        a.Village.Add(Team, VillageRules.Food, 300);
        return a;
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

    /// <summary>A bandit that stands still and is nearly dead.</summary>
    static long Dummy(GameAuthority a, double x, double z)
    {
        long id = a.SpawnEnemy(CombatRules.Bandit, x, z, x, z);
        var u = a.Units.Get(id);
        u.Damage = CombatRules.MaxHealth(u) - 2;
        return id;
    }

    static void Attack(GameAuthority a, IEnumerable<long> units, long target)
    {
        var t = a.Units.Get(target);
        a.Handle(Me, new UnitOrderCommand(units.ToList(), UnitOrder.Attack, t.X, t.Z, null, target));
    }

    static void WorkersGoOn()
    {
        var a = Setup();
        var men = Enumerable.Range(0, 4).Select(i => a.SpawnWorker(Team, i, 0)).ToList();
        long first = Dummy(a, 6, 0), second = Dummy(a, 12, 2), far = Dummy(a, 45, 0);
        Attack(a, men, first);
        Run(a, 40, () => a.Units.Get(second) == null);
        Assert.True(a.Units.Get(first) == null && a.Units.Get(second) == null, "the target and the one beside it are beaten");
        Run(a, 6);
        Assert.True(a.Units.Get(far) != null, "the one 39 m away is left alone");
        Assert.True(men.Where(id => a.Units.Get(id) != null).All(id => a.Units.Get(id).Order != UnitOrder.Attack), "then they stop");
    }

    static void SoldiersByStance()
    {
        foreach (var stance in MilitaryRules.Stances)
        {
            var a = Setup();
            a.Handle(Me, new DebugTroopsCommand("spawn", MilitaryRules.Warrior, 0, 0, 2));
            var men = a.Units.All.Where(u => u.Kind == MilitaryRules.Warrior).Select(u => u.Id).ToList();
            foreach (long id in men) a.Units.Get(id).Stance = (byte)stance;
            long first = Dummy(a, 6, 0), second = Dummy(a, 20, 0);
            Attack(a, men, first);
            Run(a, 20, () => a.Units.Get(first) == null);
            Assert.True(a.Units.Get(first) == null, $"{stance}: the ordered target is beaten");
            // The other one stands 14 m away and does not move (its home is there, nobody in its sight).
            bool goesOn = stance is TroopStance.Attack or TroopStance.Defend;
            Run(a, 0.3);
            Assert.Equal(goesOn, men.Any(id => a.Units.Get(id) is { Order: UnitOrder.Attack } u && u.Target == second), $"{stance}: goes on");
            if (goesOn)
            {
                Run(a, 30, () => a.Units.Get(second) == null);
                Assert.True(a.Units.Get(second) == null, $"{stance}: the near enemy is beaten too");
            }
            Run(a, 2);
            Assert.True(men.Where(id => a.Units.Get(id) != null).All(id => a.Units.Get(id).Order == UnitOrder.Idle), $"{stance}: then they guard");
        }
    }

    static void CircleStays()
    {
        var a = Setup();
        a.Handle(Me, new DebugTroopsCommand("spawn", MilitaryRules.Warrior, 0, 0, 3));
        var men = a.Units.All.Where(u => u.Kind == MilitaryRules.Warrior).Select(u => u.Id).ToList();
        // A chain of enemies 12 m apart: only those within the circle around the first one are followed.
        var chain = Enumerable.Range(0, 4).Select(i => Dummy(a, 6 + i * 12, 0)).ToList();
        Attack(a, men, chain[0]);
        Run(a, 60, () => a.Units.Get(chain[1]) == null && men.All(id => a.Units.Get(id).Order == UnitOrder.Idle));
        Assert.True(a.Units.Get(chain[0]) == null && a.Units.Get(chain[1]) == null, "two beaten");
        foreach (long id in men) a.Units.Get(id).Stance = (byte)TroopStance.Defend;
        Run(a, 10);
        Assert.True(a.Units.Get(chain[3]) != null, "not lured along the chain");
        if (a.Units.Get(chain[2]) == null) return; // it came by itself
        Attack(a, men, chain[2]);
        Run(a, 60, () => a.Units.Get(chain[3]) == null);
        Assert.True(a.Units.Get(chain[2]) == null && a.Units.Get(chain[3]) == null, "a new order: a new circle: " + string.Join(", ", men.Concat(chain).Select(id => a.Units.Get(id)).Where(u => u != null).Select(u => $"{u.Kind} {u.Order} {u.X:0},{u.Z:0}")));
    }
}
