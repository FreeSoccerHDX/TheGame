using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.CoreTests;

/// <summary>0.42: signals (wheel sectors, texts, spam limit, only the own clan) and going through a cave mouth or exit by standing in it.</summary>
public static class Ping42Tests
{
    const int P1 = NetConst.HostNetId, P2 = 2, P3 = 3;

    public static void Register(Action<string, Action> add)
    {
        add("pings 0.42: wheel sectors, directions, chat and distance texts, spam limit per player", Rules);
        add("pings 0.42: a signal reaches the whole clan (far members too) and nobody else; spam and bad places are refused; wire form", Sending);
        add("cavegate 0.42: standing 1.5 s in the mouth goes in, in the exit goes out; moving restarts, leaving cancels", CaveGate);
        add("cavegate 0.42: after a trip, a join or a jump into the zone the hero must leave it first; swimming heroes do not go", CaveGateArming);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent E)> Sent = new();
        public void Send(int netId, GameEvent e) => Sent.Add((netId, e));
        public void Broadcast(GameEvent e) => Sent.Add((0, e));
        public IEnumerable<T> To<T>(int netId) => Sent.Where(s => s.To == netId).Select(s => s.E).OfType<T>();
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static void Rules()
    {
        Assert.Equal(0, PingRules.SectorAt(0, -50, 20), "up = Hier hin");
        Assert.Equal(1, PingRules.SectorAt(45, -30, 20), "upper right = Gefahr");
        Assert.Equal(3, PingRules.SectorAt(0, 60, 20), "down = Verteidigen");
        Assert.Equal(5, PingRules.SectorAt(-45, -30, 20), "upper left = Hilfe");
        Assert.Equal(-1, PingRules.SectorAt(5, 5, 20), "dead zone");
        for (int k = 0; k < PingRules.Count; k++)
        {
            var (dx, dy) = PingRules.SectorDir(k);
            Assert.Equal(k, PingRules.SectorAt(dx * 80, dy * 80, 20), $"sector {k} round trip");
            Assert.True(PingRules.Label((PingKind)k).Length > 0 && PingRules.Sound((PingKind)k).StartsWith("ping_"), $"label and sound {k}");
        }
        Assert.Equal("N", PingRules.Direction(0, -10), "north is −Z");
        Assert.Equal("SO", PingRules.Direction(10, 10), "south-east");
        Assert.Equal("Achtung, Gefahr! · 35 m O", PingRules.ChatText(PingKind.Danger, 35, 0), "chat text");
        Assert.Equal("Hier hin · hier", PingRules.ChatText(PingKind.Here, 1, 1), "near: hier");
        Assert.Equal("1,2 km", PingRules.DistanceText(1234), "km");
        var lim = new PingLimiter();
        Assert.True(lim.Allow(1, 0) && lim.Allow(1, 0.5) && lim.Allow(1, 1.0), "three in a row");
        Assert.False(lim.Allow(1, 1.2), "the fourth is refused");
        Assert.True(lim.Allow(2, 1.2), "another player has his own limit");
        Assert.True(lim.Allow(1, 4.05), "after the window again");
        Assert.False(PingRules.Valid(6) || PingRules.Valid(-1), "kinds 0..5");
        Assert.False(PingRules.PlaceOk(double.NaN, 0) || PingRules.PlaceOk(2e7, 0), "bad places");
    }

    static void Sending()
    {
        var sink = new Sink();
        var a = new GameAuthority(new WorldChanges(5), new PileStore(), new NoNodes()) { Sink = sink, Events = new EventBus() };
        a.AddPlayer(P1, new Inventory(16), 0, 0);
        a.SetPlayerId(P1, "p1");
        a.AddPlayer(P2, new Inventory(16), 6000, 6000); // same clan, far away
        a.SetPlayerId(P2, "p2");
        a.AddPlayer(P3, new Inventory(16), 5, 0);
        a.SetPlayerId(P3, "p3");
        a.Handle(P3, new DiplomacyCommand("found", Name: "Andere"));
        Assert.True(a.TeamOf(P3) != a.TeamOf(P1) && a.TeamOf(P2) == a.TeamOf(P1), "teams set up");
        a.Handle(P2, new PingCommand((int)PingKind.Danger, 40.123, -12.5));
        var e1 = sink.To<PingEvent>(P1).SingleOrDefault();
        Assert.True(e1 != null && e1.NetId == P2 && e1.Kind == (int)PingKind.Danger && Math.Abs(e1.X - 40.12) < 1e-9, "the clan member gets it");
        Assert.Equal(1, sink.To<PingEvent>(P2).Count(), "the sender gets it too");
        Assert.Equal(0, sink.To<PingEvent>(P3).Count(), "the other clan does not");
        Assert.True(a.LastPingTo.SequenceEqual(new[] { P1, P2 }), "recipients");
        a.Handle(P3, new PingCommand((int)PingKind.Help, 1, 1));
        Assert.True(sink.To<PingEvent>(P3).Count() == 1 && sink.To<PingEvent>(P1).Count() == 1, "the other clan's signal stays there");
        // Spam: three within the window, the fourth refused with a notice; later again.
        a.Handle(P1, new PingCommand(0, 1, 1));
        a.Handle(P1, new PingCommand(0, 2, 1));
        a.Handle(P1, new PingCommand(0, 3, 1));
        int before = a.PingsSent;
        a.Handle(P1, new PingCommand(0, 4, 1));
        Assert.Equal(before, a.PingsSent, "fourth refused");
        Assert.True(sink.To<NoticeEvent>(P1).Any(n => n.Text == PingRules.TextTooMany && n.Warning), "notice");
        for (int i = 0; i < (int)(PingRules.BurstSeconds * GameAuthority.TickRate) + 2; i++) a.Tick(GameAuthority.TickSeconds);
        a.Handle(P1, new PingCommand(0, 4, 1));
        Assert.Equal(before + 1, a.PingsSent, "after the window again (simulated time)");
        a.Handle(P1, new PingCommand(9, 4, 1));
        a.Handle(P1, new PingCommand(0, double.PositiveInfinity, 1));
        Assert.Equal(before + 1, a.PingsSent, "bad kind and place refused");
        // Wire form.
        string json = System.Text.Json.JsonSerializer.Serialize<GameCommand>(new PingCommand(2, 1.5, -3), NetCodec.Options);
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<GameCommand>(json, NetCodec.Options) is PingCommand { Kind: 2, X: 1.5, Z: -3 }, "command round trip " + json);
        json = System.Text.Json.JsonSerializer.Serialize<GameEvent>(new PingEvent(2, "Anna", 1, 3, 4), NetCodec.Options);
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<GameEvent>(json, NetCodec.Options) is PingEvent { Name: "Anna", Kind: 1 }, "event round trip " + json);
        json = System.Text.Json.JsonSerializer.Serialize<GameEvent>(new CaveGateEvent("start", 3, CaveAction.Leave, 1.5, 0.15), NetCodec.Options);
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<GameEvent>(json, NetCodec.Options) is CaveGateEvent { Op: "start", Cave: 3, Action: CaveAction.Leave }, "gate event round trip " + json);
    }

    // ---------------------------------------------------------------- cave gate

    static WorldGenerator _gen;

    sealed class W
    {
        public GameAuthority A;
        public Sink Sink;
        public CaveSite Site;
    }

    static W Setup()
    {
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        CaveDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "caves.json")));
        var gen = _gen ??= new WorldGenerator(1234, 4096, 4096);
        var w = new W { Sink = new Sink() };
        w.A = new GameAuthority(new WorldChanges(1234) { Now = 1000 }, new PileStore(), new NoNodes())
        {
            Sink = w.Sink, Events = new EventBus(), EnemyMode = EnemyMode.Off, EnemySpawning = false, GroundAt = gen.Height, Caves = gen.Caves,
        };
        w.A.Village = new VillageStore();
        w.Site = gen.Caves.Open.First();
        var (ox, oz) = w.Site.OutsidePos;
        w.A.AddPlayer(P1, new Inventory(16), ox + w.Site.FrontDir.X * 4, oz + w.Site.FrontDir.Z * 4);
        Ticks(w, 3);
        return w;
    }

    static long Ticks(W w, int n, Func<bool> until = null)
    {
        for (int i = 1; i <= n; i++)
        {
            w.A.Tick(GameAuthority.TickSeconds);
            if (until != null && until()) return i;
        }
        return -1;
    }

    /// <summary>Walks the hero in steps of 0.12 m (one 30-Hz tick at 3.6 m/s) to (x, z).</summary>
    static void WalkTo(W w, double x, double z, bool swim = false)
    {
        w.A.TryGetPosition(P1, out double px, out double pz);
        double d = Math.Sqrt((x - px) * (x - px) + (z - pz) * (z - pz));
        int steps = Math.Max(1, (int)Math.Ceiling(d / 0.12));
        for (int i = 1; i <= steps; i++)
        {
            w.A.UpdatePosition(P1, px + (x - px) * i / steps, pz + (z - pz) * i / steps, swim);
            w.A.Tick(GameAuthority.TickSeconds);
        }
    }

    static bool Inside(W w)
    {
        w.A.TryGetPosition(P1, out double x, out double z);
        return w.Site.Contains(x, z);
    }

    static void CaveGate()
    {
        var w = Setup();
        var s = w.Site;
        var (fx, fz) = s.FrontDir;
        Assert.True(CaveGateRules.ZoneAt(w.A.Caves, s.EntranceX + fx * 0.5, s.EntranceZ + fz * 0.5) is { Action: CaveAction.Enter } z0 && z0.Cave == s.Id, "the mouth is a zone");
        Assert.True(CaveGateRules.ZoneAt(w.A.Caves, s.OutsidePos.X, s.OutsidePos.Z) == null, "where a hero stands after leaving is none");
        Assert.True(CaveGateRules.ZoneAt(w.A.Caves, s.InsidePos(0).X, s.InsidePos(0).Z) == null, "where he appears inside is none");
        // Walk in and stop: the bar starts after the settle time, he goes in at 1.5 s (ticks).
        WalkTo(w, s.EntranceX + fx * 0.5, s.EntranceZ + fz * 0.5);
        long start = Ticks(w, 30, () => w.Sink.To<CaveGateEvent>(P1).Any(e => e.Op == "start"));
        Assert.True(start > 0, "bar started");
        var st = w.Sink.To<CaveGateEvent>(P1).First(e => e.Op == "start");
        Assert.True(st.Action == CaveAction.Enter && st.Cave == s.Id && Math.Abs(st.Seconds - CaveGateRules.DwellSeconds) < 1e-9, "start event");
        Assert.False(Inside(w), "not yet inside");
        long through = Ticks(w, 90, () => Inside(w));
        long total = start + through;
        long want = (long)Math.Ceiling(CaveGateRules.DwellSeconds * GameAuthority.TickRate);
        Assert.True(through > 0 && Math.Abs(total - want) <= 2, $"inside after {total} ticks (want {want})");
        Assert.True(w.Sink.To<CaveTravelEvent>(P1).Any(t => t.Inside && t.Cave == s.Id) && w.A.CaveGateTrips == 1, "travel event");
        // Inside: standing still where he appears does nothing.
        Ticks(w, 90);
        Assert.True(Inside(w), "stays inside where he appears");
        // Walking into the exit, moving on in it restarts, walking out cancels.
        var (ex, ez) = s.ExitPos;
        WalkTo(w, ex, ez);
        Ticks(w, 20);
        Assert.True(w.A.CaveGateCharging(P1), "charging at the exit");
        WalkTo(w, ex + 0.6, ez); // still in the zone, but he moved
        Assert.False(w.A.CaveGateCharging(P1), "moving cancels");
        Assert.True(w.Sink.To<CaveGateEvent>(P1).Any(e => e.Op == "cancel" && e.Action == CaveAction.Leave), "cancel event");
        var (ix, iz) = s.InsidePos(0);
        WalkTo(w, ix, iz);
        Ticks(w, 60);
        Assert.True(Inside(w) && !w.A.CaveGateCharging(P1), "out of the zone: nothing");
        WalkTo(w, ex, ez);
        long leave = Ticks(w, 90, () => !Inside(w));
        Assert.True(leave > 0 && Math.Abs(leave - want) <= 2, $"left after {leave} ticks");
        Assert.True(w.Sink.To<CaveTravelEvent>(P1).Any(t => !t.Inside) && w.A.CaveGateTrips == 2, "left through the exit");
    }

    static void CaveGateArming()
    {
        var w = Setup();
        var s = w.Site;
        var (fx, fz) = s.FrontDir;
        // A jump into the mouth: nothing until he left the zone.
        w.A.UpdatePosition(P1, s.EntranceX + fx * 0.4, s.EntranceZ + fz * 0.4, false);
        Ticks(w, 90);
        Assert.False(Inside(w), "a jump into the zone does not go in");
        WalkTo(w, s.EntranceX + fx * 3, s.EntranceZ + fz * 3);
        WalkTo(w, s.EntranceX + fx * 0.4, s.EntranceZ + fz * 0.4);
        Assert.True(Ticks(w, 90, () => Inside(w)) > 0, "out and in again: goes in");
        // A hero that joins inside a zone must leave it first.
        var w2 = Setup();
        w2.A.AddPlayer(P2, new Inventory(16), s.EntranceX + fx * 0.4, s.EntranceZ + fz * 0.4);
        Ticks(w2, 90);
        w2.A.TryGetPosition(P2, out double x2, out double z2);
        Assert.False(s.Contains(x2, z2), "joined in the mouth: stays outside");
        // A swimming hero does not go through.
        var w3 = Setup();
        WalkTo(w3, s.EntranceX + fx * 0.4, s.EntranceZ + fz * 0.4, swim: true);
        for (int i = 0; i < 90; i++)
        {
            w3.A.UpdatePosition(P1, s.EntranceX + fx * 0.4, s.EntranceZ + fz * 0.4, true);
            w3.A.Tick(GameAuthority.TickSeconds);
        }
        Assert.False(Inside(w3), "swimming: stays outside");
    }
}
