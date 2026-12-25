using System;
using System.Collections.Generic;
using System.Text.Json;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using static Gnomeworks.CoreTests.Speed44Tests;

namespace Gnomeworks.CoreTests;

/// <summary>0.51: "Bis zum Morgen vorspulen" (FastForward51.cs) and the evening rest switched in a running world.</summary>
public static class Night51Tests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("forward51: only at night, ends at 5 o'clock, stops on danger, hunger and a hurt hero", Rules);
        add("forward51: the speed follows the cost of a tick, a frame stays within its time but never below 1×", Budget);
        add("forward51: a hit on a unit or building is reported wherever it stands", HitsFarAway);
        add("night51: the evening rest is switched in the running world: off at night they work at once, on they rest", Switch);
        add("night51: the choice is saved and in the snapshot; a world without one uses its configuration", Saved);
    }

    static WorldClock Clock(double hour) => new(1, 48 + hour, 24);

    static void Rules()
    {
        Assert.True(FastForward.Offered(Clock(22)) && FastForward.Offered(Clock(4.9)), "at night");
        Assert.False(FastForward.Offered(Clock(5)) || FastForward.Offered(Clock(21.9)) || FastForward.Offered(null), "not by day");
        var frozen = Clock(23);
        frozen.Frozen = true;
        Assert.False(FastForward.Offered(frozen), "a stopped clock has no morning");
        Assert.Near(77, FastForward.Morning(48 + 22), 1e-9, "22:00: 5 o'clock of the next day");
        Assert.Near(53, FastForward.Morning(48 + 1), 1e-9, "1:00: 5 o'clock of the same day");

        var f = new FastForward();
        Assert.False(f.Start(Clock(12), 100), "refused at noon");
        var c = Clock(22);
        Assert.True(f.Start(c, 100) && f.Active && f.Speed > 1, "runs");
        Assert.False(f.Start(c, 100), "runs already");
        c.TotalHours = 48 + 28.9;
        Assert.False(f.Over(c), "4:54: still night");
        c.TotalHours = 48 + 29;
        Assert.True(f.Over(c), "5:00: over");
        c.TotalHours = 48 + 24 + 23;
        Assert.True(f.Over(c), "the clock was set past the morning");
        Assert.False(f.HeroHurt(100) || f.HeroHurt(99.5f), "a scratch");
        Assert.True(f.HeroHurt(98), "the hero loses health");
        f.Stop();
        Assert.True(!f.Active && f.Speed == 1, "stopped: normal speed");

        foreach (string kind in new[] { WarningRules.KindRaid, WarningRules.KindAttack, WarningRules.KindDestroyed, WarningRules.KindFallen, WarningRules.KindTownCentre })
            Assert.Equal(FastForward.TextDanger, FastForward.StopText(kind), kind);
        Assert.Equal(FastForward.TextHunger, FastForward.StopText(WarningRules.KindHunger), "hunger");
        Assert.True(FastForward.StopText(WarningRules.KindStoreFull) == null && FastForward.StopText(WarningRules.KindNoWay) == null, "a full store is no danger");
    }

    /// <summary>Frames of a world whose tick costs <paramref name="tickMs"/>, the rest of a frame 8 ms: speed and longest frame at the end.</summary>
    static (int Speed, double FrameMs, double Rate) Play(double tickMs)
    {
        const double step = GameAuthority.TickSeconds;
        var f = new FastForward();
        f.Start(Clock(22), 100);
        double delta = 1 / 60.0, acc = 0, worst = 0, real = 0;
        long all = 0;
        for (int i = 0; i < 600; i++)
        {
            acc += delta * f.Speed;
            int want = (int)(acc / step), ran = 0;
            acc -= want * step;
            while (ran < want)
            {
                ran++;
                if (FastForward.FrameFull(ran, ran * tickMs, delta, step, 8)) break;
            }
            f.Note(ran, ran * tickMs, delta, step);
            if (i >= 300) { worst = Math.Max(worst, 8 + ran * tickMs); all += ran; real += delta; }
            delta = Math.Max(1 / 60.0, (8 + ran * tickMs) / 1000);
        }
        return (f.Speed, worst, all * step / real);
    }

    static void Budget()
    {
        var small = Play(0.3);
        Assert.True(small.Speed == FastForward.MaxSpeed && small.Rate > FastForward.MaxSpeed - 1, $"a small village: full speed ({small})");
        var large = Play(5);
        Assert.True(large.Speed < FastForward.MaxSpeed && large.Rate > 1.5, $"a large town: slower, but faster than normal ({large})");
        Assert.True(large.FrameMs <= 8 + FastForward.BudgetMs + 5 + 0.01, $"its frames stay short ({large.FrameMs:0.0} ms)");
        var huge = Play(20);
        Assert.True(huge.Rate > 0.95, $"never slower than without it ({huge})");
    }

    static void HitsFarAway()
    {
        var (a, _) = Setup(22);
        var hits = new List<int>();
        a.TeamHit += hits.Add;
        var u = a.Units.Get(a.SpawnWorker(Team, 2500, 2500));
        a.HurtUnit(u, 1, 0, 0);
        Assert.Equal(1, hits.Count, "a worker far away");
        var hut = a.Buildings.Add(new Building { Def = VillageRules.House, X = 2600, Z = 2600, Team = Team });
        a.HurtBuilding(hut, 5, 0);
        Assert.True(hits.Count == 2 && hits.TrueForAll(t => t == Team), "a building far away");
    }

    static void Switch()
    {
        // On by the world: he sleeps in the house. Switched off at night he gets up and grinds.
        var (a, c) = Setup(22);
        a.Village ??= new VillageStore();
        var house = a.Buildings.Add(new Building { Def = VillageRules.House, X = 14, Z = 4, Team = Team });
        var mill = Mill(a);
        var u = Employ(a, mill);
        Assert.True(Run(a, c, 20, () => u.Home == house.Id && u.Activity == UnitActivity.Inside), "asleep");
        a.Handle(Me, new NightRestCommand(false));
        Assert.False(a.NightRestOf(Team), "off");
        Assert.True(a.NightRestEnabled, "the world's own setting stays");
        Assert.Equal(0L, u.Home, "he gets up at once");
        Assert.True(Run(a, c, 60, () => Bread(mill) > 0), $"bread at night ({u.Order}, {u.Activity}, '{u.WaitReason}')");

        // On again: he rests again.
        a.Handle(Me, new NightRestCommand(true));
        Assert.True(Run(a, c, 60, () => u.Home != 0 || a.NightResting(u.Id)), $"rests again ({u.Order}, {u.Activity})");

        // Who sleeps where he stands goes on, too; and a world without the rest gets it.
        var (b, cb) = Setup(22, night: false);
        b.Village ??= new VillageStore();
        var m2 = Mill(b);
        var w = Employ(b, m2);
        Assert.False(Run(b, cb, 5, () => b.NightResting(w.Id)), "off by the world: works");
        b.Handle(Me, new NightRestCommand(true));
        Assert.True(Run(b, cb, 60, () => b.NightResting(w.Id)), "on: rests");
        int bread = Bread(m2);
        b.Handle(Me, new NightRestCommand(false));
        Assert.True(Run(b, cb, 90, () => Bread(m2) > bread) && !b.NightResting(w.Id), "off: grinds");
    }

    static void Saved()
    {
        var (a, _) = Setup(22);
        a.Village ??= new VillageStore();
        a.Handle(Me, new NightRestCommand(true));
        Assert.True(a.Village.RulesOf(Team)?.NightRest == null && a.NightRestOf(Team), "nothing changed: nothing stored");
        var opts = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        WorldSnapshot Snap() => JsonSerializer.Deserialize<WorldSnapshot>(JsonSerializer.Serialize(a.Snapshot(), opts), opts);
        ClientMirror Mirror(WorldSnapshot s)
        {
            var m = new ClientMirror(new WorldChanges(5), new PileStore(), new Inventory(8), 2, _ => { });
            m.ApplySnapshot(s);
            return m;
        }
        Assert.True(Mirror(Snap()).NightRest, "the world's setting reaches who joins");
        a.NightRestEnabled = false;
        Assert.False(Mirror(Snap()).NightRest, "off, too");
        a.NightRestEnabled = true;

        a.Handle(Me, new NightRestCommand(false));
        Assert.True(Mirror(Snap()).Village.RulesOf(Team)?.NightRest == false, "the choice is in the snapshot");
        a.Handle(Me, new SetWorkerRulesCommand(new List<WorkerRule>()));
        Assert.False(a.NightRestOf(Team), "the worker rules leave it alone");
        string folder = Program.NewTempFolder("night51");
        a.Village.Save(folder);
        var (b, _) = Setup(22);
        b.Village = new VillageStore();
        b.Village.Load(folder);
        Assert.True(b.NightRestEnabled && !b.NightRestOf(Team), "loaded: off although the world was made with it");

        // An older world: rules without the value.
        var old = JsonSerializer.Deserialize<WorkerRulesData>("{\"Level\":2,\"Porters\":3}");
        b.Village.SetRules(Team, old);
        Assert.True(b.NightRestOf(Team), "older world, configuration on");
        b.NightRestEnabled = false;
        Assert.False(b.NightRestOf(Team), "older world, configuration off");
    }
}
