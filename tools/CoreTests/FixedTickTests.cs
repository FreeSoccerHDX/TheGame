using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>
/// 0.37: fixed-step simulation. The authority counts its ticks (SimTick), every event carries the tick it was made in
/// (also over the network), and timings come out in whole ticks: a hero's arrow hurts the wolf exactly one flight of
/// ticks after the arrow event, whatever the machine's load.
/// </summary>
public static class FixedTickTests
{
    const int Me = NetConst.HostNetId;

    public static void Register(Action<string, Action> add)
    {
        add("fixed tick 0.37: ticks count, events carry the tick they were made in (also through the network codec)", TicksAndEvents);
        add("fixed tick 0.37: the hero's arrow hurts exactly one flight of ticks after the arrow event", ArrowInTicks);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Sent = new();
        public void Send(int netId, GameEvent e) => Sent.Add(e);
        public void Broadcast(GameEvent e) => Sent.Add(e);
    }

    static (GameAuthority A, WorldChanges C, Sink S, Inventory Inv) Setup()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        var c = new WorldChanges(37) { Now = 1000 };
        var s = new Sink();
        var inv = new Inventory(12);
        var a = new GameAuthority(c, new PileStore(), new NoNodes()) { Sink = s, Events = new EventBus(), EnemyMode = EnemyMode.Peaceful, EnemySpawning = false, TroopUpkeep = false };
        a.Village = new VillageStore();
        a.AddPlayer(Me, inv, 2, -6);
        return (a, c, s, inv);
    }

    static void Step(GameAuthority a, WorldChanges c, int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            c.Now += GameAuthority.TickSeconds;
            a.Tick(GameAuthority.TickSeconds);
        }
    }

    static void TicksAndEvents()
    {
        var (a, c, s, _) = Setup();
        Assert.Near(1.0 / 30, GameAuthority.TickSeconds, 1e-12, "30 ticks a second (the unit step)");
        Assert.Equal(0L, a.SimTick, "no tick yet");
        Step(a, c, 45);
        Assert.Equal(45L, a.SimTick, "one per Tick call");
        Assert.Near(1.5, a.SimSeconds, 1e-9, "simulated seconds");
        a.Tick(0);
        a.Tick(double.NaN);
        Assert.Equal(45L, a.SimTick, "an empty or broken step is no tick");
        s.Sent.Clear();
        a.BroadcastClock(); // between two ticks: the tick of the last one
        var te = s.Sent.OfType<TimeEvent>().Single();
        Assert.Equal(45L, te.Tick, "an event made between ticks carries the last tick");
        Assert.Equal(45L, a.Snapshot().Tick, "the snapshot too");
        var bytes = NetCodec.Encode(new EventMsg(te));
        Assert.True(NetCodec.TryDecode(bytes, out var msg, out string err), "decodes: " + err);
        Assert.Equal(45L, ((EventMsg)msg).Event.Tick, "the tick goes over the network");
        var moves = NetCodec.Encode(new MovesMsg(12.5, new List<NetMove>(), 99));
        Assert.True(NetCodec.TryDecode(moves, out var mm, out _) && ((MovesMsg)mm).ServerTick == 99, "MovesMsg carries the server tick");
    }

    static void ArrowInTicks()
    {
        var (a, c, s, inv) = Setup();
        inv.SetGear(GearRules.Weapon, new ItemStack(GearRules.Bow, 1));
        inv.Add(GearRules.Arrows, 5);
        long id = a.SpawnEnemy(CombatRules.Wolf, 12, -6, 12, -6);
        var wolf = a.Units.Get(id);
        Step(a, c, 3);
        a.Handle(Me, new HitEnemyCommand(id));
        var arrow = s.Sent.OfType<TroopArrowEvent>().LastOrDefault(e => e.Unit == 0);
        Assert.True(arrow != null && arrow.Tick == 3, $"the arrow event carries tick 3 ({arrow?.Tick})");
        double flight = ProjectileRules.FlightSeconds(Math.Sqrt((arrow.ToX - arrow.FromX) * (arrow.ToX - arrow.FromX) + (arrow.ToZ - arrow.FromZ) * (arrow.ToZ - arrow.FromZ)));
        CombatHitEvent hit = null;
        for (int i = 0; i < 90 && hit == null; i++)
        {
            Step(a, c, 1);
            hit = s.Sent.OfType<CombatHitEvent>().FirstOrDefault(h => h.Target == id);
        }
        Assert.True(hit != null && wolf.Damage > 0, "the arrow arrived");
        long want = (long)Math.Ceiling(flight / GameAuthority.TickSeconds - 1e-6);
        Assert.True(Math.Abs(hit.Tick - arrow.Tick - want) <= 1, $"damage {hit.Tick - arrow.Tick} ticks after the arrow, flight {want} ticks");
    }
}
