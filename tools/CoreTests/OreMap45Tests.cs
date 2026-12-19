using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.45 package Q: the ore map. Iron and coal always visible, gold only in explored chunks of the own clan (OreMap45.cs, GameAuthority.OreMap45.cs).</summary>
public static class OreMap45Tests
{
    const int P1 = NetConst.HostNetId, P2 = 2, Seed = 5;

    public static void Register(Action<string, Action> add)
    {
        add("oremap45: iron and coal always visible, gold needs exploring; gold deposits seeded, one per chunk at most, about 12 %", Rules);
        add("oremap45: explored chunks per clan; the clan sees only the deposits of its own explored chunks", Explored);
        add("oremap45: the authority sends each player only his clan's explored deposits; a second clan never gets them", AuthoritySends);
        add("oremap45: explored chunks saved and loaded per clan; no file for nothing, a broken file is skipped", SaveLoad);
        add("oremap45: soldiers explore; an abandoned clan hands its finds over and leaves nothing for a later clan with its id", SoldiersAndMerge);
        add("oremap45: gold only on dry ground one can walk to: not in water, on cliffs or cut-off ledges", Ground);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public List<OreMapEvent> Ore(int netId) => Events.Where(x => x.To == netId || x.To == 0).Select(x => x.Event).OfType<OreMapEvent>().ToList();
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
        Assert.True(OreMapRules.AlwaysVisible(IronRules.Ore) && OreMapRules.AlwaysVisible(VeinRules.Coal), "iron and coal always visible");
        Assert.False(OreMapRules.AlwaysVisible(OreMapRules.Gold), "gold needs exploring");
        int found = 0;
        for (long cx = -30; cx < 30; cx++)
            for (long cz = -30; cz < 30; cz++)
            {
                var s = OreMapRules.DepositIn(Seed, cx, cz);
                if (s == null) continue;
                found++;
                Assert.True(OreMapRules.ChunkOf(s.X, s.Z) == (cx, cz) && s.Item == OreMapRules.Gold, $"deposit {s} lies in its chunk {cx},{cz}");
                Assert.Equal(s, OreMapRules.DepositIn(Seed, cx, cz), "deterministic");
            }
        Assert.True(found > 3600 * 0.08 && found < 3600 * 0.16, $"about 12 % of the chunks hold gold ({found} of 3600)");
        int other = Enumerable.Range(-30, 60).Count(c => OreMapRules.DepositIn(Seed + 1, c, 7) != OreMapRules.DepositIn(Seed, c, 7));
        Assert.True(other > 3, "another seed, other deposits");
        foreach (var (cx, cz) in new[] { (0L, 0L), (-1L, 5L), (7L, -9L), (-100000L, 100000L) })
            Assert.Equal((cx, cz), OreMapRules.FromKey(OreMapRules.Key(cx, cz)), "chunk key round trip");
        var near = OreMapRules.NearestDeposit(Seed, 300, -200);
        Assert.True(near != null && OreMapRules.SeenFrom(near.X, near.Z).Count() >= 4, "a deposit near any place; seeing covers whole chunks");
    }

    static void Explored()
    {
        var e = new OreExplored();
        var spot = OreMapRules.NearestDeposit(Seed, 500, 500);
        Assert.True(e.Visible(Seed, 1).Count == 0 && e.Version(1) == 0, "nothing explored, nothing visible");
        int added = e.Reveal(1, spot.X, spot.Z);
        Assert.True(added >= 4 && e.IsExplored(1, spot.X, spot.Z) && e.Version(1) == 1, $"revealed {added} chunks around the deposit");
        Assert.True(e.Visible(Seed, 1).Contains(spot), "clan 1 sees the deposit");
        Assert.True(!e.IsExplored(2, spot.X, spot.Z) && !e.Visible(Seed, 2).Contains(spot), "clan 2 does not");
        Assert.Equal(0, e.Reveal(1, spot.X, spot.Z), "the same place again: nothing new");
        Assert.Equal(1, e.Version(1), "version unchanged");
        Assert.True(e.Visible(Seed, 1).All(s => e.IsExplored(1, s.X, s.Z)), "every visible deposit lies in an explored chunk");
    }

    static void SaveLoad()
    {
        string dir = Path.Combine(Program.TempRoot, "oremap45");
        Directory.CreateDirectory(dir);
        var e = new OreExplored();
        Assert.True(e.CaptureSave(dir) == null, "nothing explored: no file");
        for (int i = 0; i < 60; i++) e.Reveal(1, i * 50 - 900, i * 31 - 1200);
        e.Reveal(3, -5000, 7000);
        var f = e.CaptureSave(dir);
        f.WriteNow();
        f.Written?.Invoke();
        var back = new OreExplored();
        back.Load(dir);
        Assert.True(back.LastError == null, back.LastError);
        foreach (int team in new[] { 1, 2, 3 })
            Assert.True(e.Chunks(team).OrderBy(k => k).SequenceEqual(back.Chunks(team).OrderBy(k => k)), $"clan {team}: the same chunks ({e.Count(team)}, {back.Count(team)})");
        Assert.True(back.Version(1) > 0 && back.Version(2) == 0, "versions: loaded areas are sent");
        Assert.Equal(string.Join(";", e.Visible(Seed, 1)), string.Join(";", back.Visible(Seed, 1)), "the same deposits");
        File.WriteAllText(Path.Combine(dir, OreExplored.FileName), "{ \"version\": 1, \"teams\": { \"1\": [ \"3:x\" ] } }");
        back.Load(dir);
        Assert.True(back.LastError != null && back.Count(1) == 0, "broken file: skipped with a message");
    }

    static void SoldiersAndMerge()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var s = new Sink();
        var a = new GameAuthority(new WorldChanges(Seed) { Now = 100 }, new PileStore(), new NoNodes()) { Sink = s, GroundAt = (x, z) => 2f };
        a.AddPlayer(P1, new Inventory(24), 10, 10);
        int team = a.TeamOf(P1);
        a.Units.Add(new Unit { Team = team, Kind = "troop.spearman", X = 2000, Z = 2000, GoalX = 2000, GoalZ = 2000 });
        a.Units.Add(new Unit { Team = CombatRules.HostileTeam, Kind = CombatRules.Wolf, X = -2000, Z = 2000, GoalX = -2000, GoalZ = 2000 });
        a.Tick(0.25);
        Assert.True(a.OreExplored.IsExplored(team, 2000, 2000), "the soldier explored the place");
        Assert.False(a.OreExplored.IsExplored(team, -2000, 2000), "a wolf does not");

        var e = new OreExplored();
        e.Reveal(1, 0, 0);
        e.Reveal(2, 900, 900);
        int v = e.Version(1);
        e.Merge(2, 1);
        Assert.True(e.IsExplored(1, 900, 900) && e.Version(1) > v, "the finds went over");
        Assert.True(e.Count(2) == 0 && e.Version(2) == 0, "nothing left under the old id");
    }

    static void Ground()
    {
        bool Good(Func<double, double, float> h, double x = 0, double z = 0) => OreMapRules.GoodGround(h, x, z);
        Assert.True(Good((_, _) => 5f), "open ground");
        Assert.False(Good((_, _) => -2f), "water");
        Assert.False(Good((x, _) => (float)(5 + x * 1.2)), "a slope too steep to climb");
        Assert.False(Good((x, z) => Math.Max(Math.Abs(x), Math.Abs(z)) < 20 ? 20f : 5f), "a cut-off rock");
        Assert.False(Good((x, z) => Math.Max(Math.Abs(x), Math.Abs(z)) < 30 ? 3f : -6f), "a rock in the sea");
        Assert.True(Good((x, z) => Math.Max(Math.Abs(x), Math.Abs(z)) < 20 ? 20f : x > 0 && Math.Abs(z) < 8 ? (float)Math.Max(5, 20 - (x - 20) * 0.5) : 5f), "a hill with a ramp");
        var gen = new Gnomeworks.World.WorldGenerator(Seed, 10000, 10000);
        int all = 0, moved = 0, none = 0, sea = 0, steep = 0;
        long samples = 0;
        float Height(double x, double z) { samples++; return gen.BaseHeight(x, z); }
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (long cx = -40; cx < 40; cx++)
            for (long cz = -40; cz < 40; cz++)
            {
                var plain = OreMapRules.DepositIn(Seed, cx, cz);
                var s = OreMapRules.DepositIn(Seed, cx, cz, (x, z) => OreMapRules.GoodGround(Height, x, z));
                if (plain == null) { Assert.True(s == null, "no additional deposits"); continue; }
                all++;
                if (s == null)
                {
                    none++;
                    if (gen.BaseHeight(plain.X, plain.Z) < OreMapRules.DryHeight) sea++;
                    else steep++;
                    continue;
                }
                if (s != plain) moved++;
                Assert.True(gen.BaseHeight(s.X, s.Z) >= OreMapRules.DryHeight && OreMapRules.ChunkOf(s.X, s.Z) == (cx, cz), $"{s} dry and in its chunk");
            }
        Console.WriteLine($"oremap45: {all} deposits, {moved} moved, {none} dropped ({sea} in the sea, {steep} on rock), {samples / all} samples and {watch.Elapsed.TotalMilliseconds / all:0.00} ms each");
        Assert.True(all - none > all * 0.3, $"deposits remain ({all - none} of {all})");
    }

    static void AuthoritySends()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var s = new Sink();
        var a = new GameAuthority(new WorldChanges(Seed) { Now = 100 }, new PileStore(), new NoNodes()) { Sink = s, GroundAt = (x, z) => 2f };
        a.AddPlayer(P1, new Inventory(24), 10, 10);
        a.AddPlayer(P2, new Inventory(24), 3000, 3000);
        a.SetPlayerId(P1, "p1");
        a.SetPlayerId(P2, "p2");
        a.Handle(P2, new DiplomacyCommand("found", Name: "Erzsucher"));
        int t1 = a.TeamOf(P1), t2 = a.TeamOf(P2);
        Assert.True(t1 != t2, $"two clans ({t1}, {t2})");
        void Run(double seconds)
        {
            for (double t = 0; t < seconds; t += 0.25)
            {
                a.Changes.Now += 0.25;
                a.Tick(0.25);
            }
        }
        Run(1.5);
        Assert.True(s.Ore(P1).Count >= 1 && s.Ore(P2).Count >= 1, "each player gets his clan's ore map");
        int sent1 = s.Ore(P1).Count;
        Run(3);
        Assert.Equal(sent1, s.Ore(P1).Count, "standing still: nothing new is sent");

        var spot = OreMapRules.NearestDeposit(Seed, 700, 700);
        Assert.False(a.OreExplored.IsExplored(t1, spot.X, spot.Z) || s.Ore(P1).Last().Spots.Contains(spot), "the far deposit is unknown first");
        a.UpdatePosition(P1, spot.X + 1, spot.Z, false);
        Run(1.5);
        Assert.True(a.OreExplored.IsExplored(t1, spot.X, spot.Z), "the hero explored the place");
        var last1 = s.Ore(P1).Last().Spots;
        Assert.True(last1.Contains(spot) && last1.All(o => o.Item == OreMapRules.Gold), $"P1 gets the gold deposit ({last1.Count} spots, no iron or coal)");
        Assert.False(s.Ore(P2).Any(m => m.Spots.Contains(spot)) || a.OreSpotsOf(t2).Contains(spot), "the second clan never gets it");
        Assert.True(s.Ore(P2).SelectMany(m => m.Spots).All(o => a.OreExplored.IsExplored(t2, o.X, o.Z)), "P2 gets only deposits of chunks his clan explored");
        Assert.False(s.Events.Any(x => x.To == 0 && x.Event is OreMapEvent), "never broadcast");

        a.Handle(P2, new DiplomacyCommand("leave"));
        Run(1.5);
        Assert.True(a.TeamOf(P2) == t1 && s.Ore(P2).Last().Spots.Contains(spot), "after leaving into the first clan P2 gets that clan's map");
    }
}
