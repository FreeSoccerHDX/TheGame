using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.CoreTests;

/// <summary>0.17 NPC factions and settlements: data, where the settlements lie (deterministic, flat, apart, nothing grows
/// there), the S3 tick (income, growth, strength, drift, stock, goal), visits and trades through the authority (reach,
/// stance, stock, room, relation), raids of hostile factions with bandits, building refused in settlements, saves and the
/// snapshot, and old saves without factions.json.</summary>
public static class FactionTests
{
    const int Me = NetConst.HostNetId;
    const int Seed = 1234;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("factions: factions.json loads; offer items exist; partial files keep the defaults", Data);
        add("factions: settlements are deterministic, flat, apart, away from the spawn and caves; nothing grows inside", Placement);
        add("factions: S3 tick: income, growth to the next level, strength cap, relation drift, stock refill, goal", Tick);
        add("factions: visit and trade through the authority: reach, stock, room, hostile refusal, tribute, relation", VisitTrade);
        add("factions: a hostile faction raids with bandits near the town centre; they raid at once and go home later", Raid);
        add("factions: no buildings inside a settlement; factions.json round trip; snapshot; old saves get factions", SavesAndBuild);
        add("factions 0.18: units path around settlement buildings; the preview check finds the settlement", Obstacles);
        add("factions 0.18: raiders alive at saving are raiders again after loading", RaidersSaved);
        add("events 0.18: world option Ereignisse (keys, labels, factors; old worlds = normal)", EventOption);
    }

    static void Obstacles()
    {
        var w = Setup("farmers");
        var hall = w.Site.Hall.Footprint;
        Assert.True(w.Site.Contains(hall.CenterX, hall.CenterZ), "hall in the settlement");
        Assert.True(FactionWorld.BuildingAt(w.Site, w.A.FactionStates.Get(w.Site.Id), hall.CenterX, hall.CenterZ, 0.3), "the hall blocks");
        Assert.True(Gen().Factions.Touching(new Footprint((int)hall.CenterX, (int)hall.CenterZ, 1, 1)) == w.Site, "a wall cell in the settlement is refused (preview)");
        Assert.True(Gen().Factions.Touching(new Footprint((int)w.Site.X + 200, (int)w.Site.Z + 200, 2, 2)) == null, "far away it is free");
        Assert.True(Gen().Factions.Touching(new Footprint((int)hall.CenterX, (int)hall.CenterZ, 1, 1), id => id == w.Site.Id) == null, "a given-up settlement is skipped");
        // A worker ordered straight across the hall walks around it.
        double z = hall.CenterZ + 0.3;
        long id = w.A.SpawnWorker(Team, hall.X0 - 3, z);
        w.A.Handle(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Move, hall.X1 + 1, z));
        double closest = double.MaxValue;
        for (int i = 0; i < 120; i++)
        {
            Run(w, 0.5);
            var u = w.A.Units.Get(id);
            closest = Math.Min(closest, hall.DistanceTo(u.X, u.Z));
        }
        var end = w.A.Units.Get(id);
        Assert.True(closest > 0.1, $"never inside the hall (closest {closest:0.00} m)");
        Assert.True(Math.Abs(end.X - (hall.X1 + 1)) < 1.5 && Math.Abs(end.Z - z) < 1.5, $"arrived on the other side ({end.X:0.0}, {end.Z:0.0})");
    }

    static void RaidersSaved()
    {
        var w = Setup("raiders");
        w.A.Handle(Me, new DebugFactionCommand(w.Site.Id, "raid"));
        var ids = w.A.FactionRaiders.Select(u => u.Id).OrderBy(x => x).ToList();
        Assert.True(ids.Count >= 1, $"raiders came ({ids.Count})");
        Assert.Equal(ids.Count, w.A.RaidOf(Team).Units.Count, "the store knows the raiders");
        string dir = Path.Combine(Program.TempRoot, "factions_raiders");
        w.A.FactionStates.Save(dir);
        w.A.Units.Save(dir);
        // A loaded world: the bandits are raiders again, not a bandit camp.
        var store = new FactionStore();
        store.Load(dir);
        Assert.True(store.Raids.Single().Units.OrderBy(x => x).SequenceEqual(ids) && store.Raids[0].Running, "the raid is saved in factions.json");
        var gen = Gen();
        var a2 = new GameAuthority(new WorldChanges(Seed) { Now = w.Changes.Now + 5 }, new PileStore(), new NoNodes())
        {
            Sink = new Sink(), Events = new EventBus(), EnemyMode = EnemyMode.Normal, EnemySpawning = false, GroundAt = gen.Height,
            Settlements = gen.Factions, FactionStates = store, FactionRaids = false,
        };
        a2.Units.Load(dir);
        Assert.Equal(ids.Count, a2.RestoreRaids(), "raiders restored");
        Assert.True(a2.FactionRaiders.Select(u => u.Id).OrderBy(x => x).SequenceEqual(ids), "same units");
        // A killed raider leaves the saved list.
        w.A.ClearRaiders();
        Assert.True(!w.A.RaidOf(Team).Running && w.A.RaidOf(Team).Units.Count == 0, "gone raiders end the raid");
    }

    static void EventOption()
    {
        Assert.Equal("normal", EventIntensities.Key(null), "old worlds: normal");
        Assert.Equal(1.0, EventIntensities.Value(null), "normal factor");
        Assert.Equal(0.0, EventIntensities.Value("off"), "off");
        Assert.True(EventIntensities.Value("rare") < 1 && EventIntensities.Value("often") > 1, "rare < normal < often");
        Assert.Equal("Häufig", EventIntensities.Label("often"), "German label");
        Assert.True(EventIntensities.All.Select(EventIntensities.Label).SequenceEqual(new[] { "Aus", "Selten", "Normal", "Häufig" }), "dialog order");
        Assert.Equal("rare", EventIntensities.Key("Selten"), "German text parses");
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
        public readonly List<(int To, GameEvent E)> Sent = new();
        public void Send(int netId, GameEvent e) => Sent.Add((netId, e));
        public void Broadcast(GameEvent e) => Sent.Add((0, e));
        public IEnumerable<T> Of<T>() => Sent.Select(s => s.E).OfType<T>();
    }

    static WorldGenerator _gen;

    static void LoadData()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        CaveDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "caves.json")));
        FactionDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "factions.json")));
    }

    static WorldGenerator Gen()
    {
        LoadData();
        return _gen ??= new WorldGenerator(Seed, 4096, 4096);
    }

    sealed class W
    {
        public GameAuthority A;
        public WorldChanges Changes;
        public Sink Sink;
        public VillageStore Village;
        public SettlementSite Site;
        public Building Tc;
    }

    static W Setup(string archetype = "farmers")
    {
        var gen = Gen();
        var w = new W { Changes = new WorldChanges(Seed) { Now = 1000 }, Sink = new Sink(), Village = new VillageStore() };
        w.A = new GameAuthority(w.Changes, new PileStore(), new NoNodes())
        {
            Sink = w.Sink, Events = new EventBus(), EnemyMode = EnemyMode.Normal, EnemySpawning = false, GroundAt = gen.Height,
            Settlements = gen.Factions, FactionStates = new FactionStore(), AllowDebugCommands = true, FactionRaids = false,
        };
        w.A.Village = w.Village;
        var (sx, sz) = gen.FindSpawn();
        w.Tc = w.A.EnsureTownCenter(Team, sx, sz);
        w.A.EnsureFactionStates();
        w.Site = gen.Factions.Sites.First(s => s.Archetype == archetype);
        var hall = w.Site.Hall;
        w.A.AddPlayer(Me, new Inventory(16), hall.X, hall.Footprint.Z1 + 4);
        return w;
    }

    static void Run(W w, double seconds)
    {
        for (double t = 0; t < seconds; t += 0.5)
        {
            w.Changes.Now += 0.5;
            w.A.Tick(0.5);
        }
    }

    // ---------------------------------------------------------------- tests

    static void Data()
    {
        LoadData();
        var d = FactionDatabase.Data;
        Assert.True(d.Count >= 3 && d.Levels.Count >= 5 && d.Archetypes.Count >= 3, "levels, three archetypes");
        Assert.True(d.TickSeconds >= 30, "S3 tick in the minute range");
        foreach (var a in d.Archetypes)
        {
            Assert.True(!string.IsNullOrEmpty(a.Name) && a.Settlements.Count > 0 && a.Offers.Count > 0, $"{a.Id}: name, settlements, offers");
            foreach (var o in a.Offers)
            {
                Assert.True(ItemDatabase.Get(o.Give) != null, $"{a.Id}: give {o.Give} exists");
                Assert.True(ItemDatabase.Get(o.Get) != null, $"{a.Id}: get {o.Get} exists");
            }
        }
        Assert.True(d.Archetypes.Any(a => a.BaseRelation <= d.Hostile && a.Offers.Any(o => o.Hostile)), "a hostile archetype with a tribute");
        Assert.True(d.Archetypes.SelectMany(a => a.Offers).Any(o => o.Get == "item.gold_nugget"), "goods for gold");
        Assert.Equal("feindlich", FactionRules.StanceText(FactionRules.StanceOf(-50)), "German stance");
        Assert.Equal("freundlich", FactionRules.StanceText(FactionRules.StanceOf(40)), "friendly");
        Assert.Equal("neutral", FactionRules.StanceText(FactionRules.StanceOf(0)), "neutral");
        FactionDatabase.LoadFromJson("{ \"count\": 2 }");
        Assert.True(FactionDatabase.Data.Count == 2 && FactionDatabase.Data.Archetypes.Count >= 3, "partial file keeps the defaults");
        LoadData();
    }

    static void Placement()
    {
        var gen = Gen();
        var d = FactionDatabase.Data;
        var sites = gen.Factions.Sites;
        Assert.True(sites.Count == d.Count, $"{d.Count} settlements (got {sites.Count})");
        var again = new WorldGenerator(Seed, 4096, 4096).Factions.Sites;
        Assert.Equal(string.Join(";", sites.Select(s => $"{s.X},{s.Z},{s.Archetype},{s.Buildings.Count}")),
            string.Join(";", again.Select(s => $"{s.X},{s.Z},{s.Archetype},{s.Buildings.Count}")), "deterministic for a seed");
        var other = new WorldGenerator(Seed + 1, 4096, 4096).Factions.Sites;
        Assert.False(other.Count > 0 && other[0].X == sites[0].X && other[0].Z == sites[0].Z, "another seed, other places");
        var (sx, sz) = gen.FindSpawn();
        Assert.True(sites.Select(s => s.Archetype).Take(3).SequenceEqual(new[] { "farmers", "traders", "raiders" }), "archetypes in turn");
        for (int i = 0; i < sites.Count; i++)
        {
            var s = sites[i];
            double ds = Math.Sqrt((s.X - sx) * (s.X - sx) + (s.Z - sz) * (s.Z - sz));
            Assert.True(ds >= d.MinDistance - 1 && ds <= d.MaxDistance + 1, $"#{i} {ds:0} m from the spawn");
            float h = gen.BaseHeight(s.X, s.Z);
            Assert.True(h > 2f && h < 41f, $"#{i} dry lowland ({h:0.0} m)");
            for (int k = 0; k < 8; k++)
            {
                double a = k * Math.PI / 4;
                Assert.True(Math.Abs(gen.BaseHeight(s.X + Math.Cos(a) * d.Radius * 0.5, s.Z + Math.Sin(a) * d.Radius * 0.5) - h) <= 3.01f, $"#{i} flat");
            }
            for (int j = 0; j < i; j++)
                Assert.True(Math.Sqrt((s.X - sites[j].X) * (s.X - sites[j].X) + (s.Z - sites[j].Z) * (s.Z - sites[j].Z)) >= d.MinSpacing - 1, $"#{i} and #{j} apart");
            foreach (var c in gen.Caves.Open)
                Assert.True(Math.Sqrt((s.X - c.EntranceX) * (s.X - c.EntranceX) + (s.Z - c.EntranceZ) * (s.Z - c.EntranceZ)) >= d.CaveClear - 1, $"#{i} away from cave #{c.Id}");
            Assert.True(s.Hall != null && s.Buildings.Count >= 8, $"#{i} hall and houses");
            Assert.True(gen.InSettlement(s.X + 5, s.Z - 3) && !gen.InSettlement(s.X + s.Radius + 20, s.Z), $"#{i} InSettlement");
            Assert.True(gen.Factions.SiteAt(s.X, s.Z) == s, $"#{i} SiteAt");
            // Buildings of the layout do not overlap.
            var b = s.Buildings;
            for (int x = 0; x < b.Count; x++)
            for (int y = 0; y < x; y++)
                Assert.False(b[x].Replaces != y && b[x].Footprint.Overlaps(b[y].Footprint), $"#{i} buildings {x} and {y} apart");
            Assert.Equal(4, s.Standing(TownRules.BuiltAt(s, 0)).Count(), $"#{i} hall, two houses and a field at Weiler");
        }
        Assert.True(Math.Sqrt((sites[0].X - sx) * (sites[0].X - sx) + (sites[0].Z - sz) * (sites[0].Z - sz)) <= d.FirstWithin + 1, "the first settlement near the spawn");
        // Nothing grows inside: no tree or rock spot within the radius.
        var s0 = sites[0];
        Span<float> wts = stackalloc float[WorldGenerator.MaterialCount];
        int inside = 0;
        for (long gz = (long)Math.Floor((s0.Z - s0.Radius) / 4); gz <= (long)Math.Floor((s0.Z + s0.Radius) / 4); gz++)
        for (long gx = (long)Math.Floor((s0.X - s0.Radius) / 4); gx <= (long)Math.Floor((s0.X + s0.Radius) / 4); gx++)
        {
            double px = gx * 4 + 2, pz = gz * 4 + 2;
            if (s0.Contains(px, pz, -2) && gen.InSettlement(px, pz)) inside++;
        }
        Assert.True(inside > 50, "the settlement ground is reserved");
    }

    static void Tick()
    {
        LoadData();
        var sites = Gen().Factions.Sites;
        var site = sites.First(q => q.Archetype == "farmers");
        var s = FactionRules.Create(site, Seed);
        s.Level = 0;
        s.Built = TownRules.BuiltAt(site, 0);
        s.Resources = 0;
        s.Strength = 0;
        var d = FactionDatabase.Data;
        var a = FactionDatabase.Archetype("farmers");
        Assert.True(s.Stock.Count == a.Offers.Count && s.Stock[0] == FactionRules.MaxStock(a.Offers[0], 0), "full stock at the start");
        s.Stock[0] = 0;
        bool grew = FactionRules.Tick(s, site, new[] { Team });
        Assert.False(grew, "one tick is not enough to grow");
        Assert.Near(a.Income, s.Resources, 1e-6, "income per tick");
        Assert.Equal(1, s.Stock[0], "one more trade per tick");
        Assert.Near(d.StrengthGrowth, s.Strength, 1e-6, "strength grows");
        int ticks = 0;
        while (s.Level == 0 && ticks < 200)
        {
            FactionRules.Tick(s, site, new[] { Team });
            ticks++;
        }
        Assert.True(s.Level == 1 && ticks is > 20 and < 120, $"grew to Dorf after {ticks + 1} ticks");
        for (int i = 0; i < 2000; i++) FactionRules.Tick(s, site, new[] { Team });
        Assert.Equal(d.Levels.Count - 1, s.Level, "a town at last");
        Assert.True(s.Strength <= TownRules.StrengthCap(site, s) + 1e-6, "strength capped by the buildings");
        // Relations drift back towards the base.
        FactionRules.ChangeRelation(s, Team, 20);
        double r0 = FactionRules.Relation(s, Team);
        FactionRules.Tick(s, site, new[] { Team });
        Assert.Near(r0 - d.Drift, FactionRules.Relation(s, Team), 1e-6, "relation drifts towards the base");
        // Goal: a hostile raider clan with strength plans a raid.
        var clan = FactionRules.Create(sites.First(q => q.Archetype == "raiders"), Seed);
        clan.Strength = 100;
        FactionRules.Tick(clan, sites.First(q => q.Archetype == "raiders"), new[] { Team });
        Assert.Equal(FactionStance.Hostile, FactionRules.Stance(clan, Team), "clan hostile by default");
        Assert.Equal("raid", clan.Goal, "clan plans a raid");
        Assert.True(FactionRules.WantsRaid(clan, Team, 5000, 0.0), "raids on a low roll");
        Assert.False(FactionRules.WantsRaid(clan, Team, 5000, 0.99), "not on a high roll");
        clan.LastRaidAt = 4900;
        Assert.False(FactionRules.WantsRaid(clan, Team, 5000, 0.0), "not within the cooldown");
        Assert.False(FactionRules.WantsRaid(s, Team, 5000, 0.0), "farmers never raid");
        clan.Strength = 40;
        Assert.Near(40 / d.Raid.StrengthPerRaider, FactionRules.RaidPoints(clan), 1e-9, "raid points from the strength");
    }

    static void VisitTrade()
    {
        var w = Setup("farmers");
        var s = w.A.FactionStates.Get(w.Site.Id);
        var a = FactionDatabase.Archetype("farmers");
        double r0 = FactionRules.Relation(s, Team);
        w.A.Handle(Me, new FactionCommand(w.Site.Id, FactionAction.Visit));
        Assert.True(s.Contacted.Contains(Team), "visited");
        Assert.Near(r0 + FactionDatabase.Data.FirstVisit, FactionRules.Relation(s, Team), 1e-6, "first visit raises the relation");
        Assert.True(w.Sink.Of<FactionStateEvent>().Any(e => e.State.Id == w.Site.Id), "state broadcast");
        w.A.Handle(Me, new FactionCommand(w.Site.Id, FactionAction.Visit));
        Assert.Near(r0 + FactionDatabase.Data.FirstVisit, FactionRules.Relation(s, Team), 1e-6, "only the first visit counts");

        // Not enough wood: refused.
        var o = a.Offers[0];
        w.A.Handle(Me, new FactionCommand(w.Site.Id, FactionAction.Trade, 0));
        Assert.Equal(0, s.Trades, "no wood, no trade");
        Assert.True(w.Sink.Of<NoticeEvent>().Any(n => n.Warning && n.Text.Contains("Zu wenig")), "German refusal");
        w.Village.Add(Team, o.Give, 100);
        double r1 = FactionRules.Relation(s, Team);
        int stock = s.Stock[0];
        int bread0 = w.Village.Count(Team, o.Get);
        w.A.Handle(Me, new FactionCommand(w.Site.Id, FactionAction.Trade, 0));
        Assert.Equal(1, s.Trades, "traded");
        Assert.Equal(100 - o.GiveCount, w.Village.Count(Team, o.Give), "wood paid from the stockpile");
        Assert.Equal(bread0 + o.GetCount, w.Village.Count(Team, o.Get), "bread into the stockpile");
        Assert.Equal(stock - 1, s.Stock[0], "stock used");
        Assert.Near(r1 + o.Relation, FactionRules.Relation(s, Team), 1e-6, "trade raises the relation");
        Assert.True(w.Sink.Of<VillageEvent>().Any(), "stockpile synced");
        // 0.49: several at once, at most what offer and stockpile allow.
        w.Village.Add(Team, o.Give, o.GiveCount * 2);
        s.Stock[0] = 6; // the offer itself is not the limit here
        int stock2 = s.Stock[0], give2 = w.Village.Count(Team, o.Give), trades2 = s.Trades;
        w.A.Handle(Me, new FactionCommand(w.Site.Id, FactionAction.Trade, 0, 2));
        Assert.Equal(trades2 + 2, s.Trades, "two trades with one command");
        Assert.Equal(give2 - 2 * o.GiveCount, w.Village.Count(Team, o.Give), "paid twice");
        w.Village.Take(Team, o.Give, w.Village.Count(Team, o.Give));
        w.Village.Add(Team, o.Give, o.GiveCount * 2 - 1);
        w.A.Handle(Me, new FactionCommand(w.Site.Id, FactionAction.Trade, 0, 99));
        Assert.Equal(stock2 - 3, s.Stock[0], "stops where the stockpile ends");
        w.Village.Add(Team, o.Give, 100 + o.GiveCount * s.Stock[0]);
        // Sold out.
        while (s.Stock[0] > 0) w.A.Handle(Me, new FactionCommand(w.Site.Id, FactionAction.Trade, 0));
        int t = s.Trades;
        w.A.Handle(Me, new FactionCommand(w.Site.Id, FactionAction.Trade, 0));
        Assert.Equal(t, s.Trades, "sold out");
        // Friendly: more for the same.
        w.A.Handle(Me, new DebugFactionCommand(w.Site.Id, "relation", 60));
        int apples0 = w.Village.Count(Team, a.Offers[1].Get);
        w.Village.Add(Team, a.Offers[1].Give, 50);
        w.A.Handle(Me, new FactionCommand(w.Site.Id, FactionAction.Trade, 1));
        Assert.Equal(apples0 + (int)Math.Ceiling(a.Offers[1].GetCount * 1.25), w.Village.Count(Team, a.Offers[1].Get), "friendly bonus");
        // Too far: refused.
        w.A.UpdatePosition(Me, w.Site.X + 200, w.Site.Z, false);
        int t2 = s.Trades;
        w.A.Handle(Me, new FactionCommand(w.Site.Id, FactionAction.Trade, 1));
        Assert.Equal(t2, s.Trades, "too far");

        // A hostile clan refuses normal trades but takes a tribute.
        var clanSite = w.A.Settlements.Sites.First(x => x.Archetype == "raiders");
        var clan = w.A.FactionStates.Get(clanSite.Id);
        w.A.UpdatePosition(Me, clanSite.X, clanSite.Z + 8, false);
        var ca = FactionDatabase.Archetype("raiders");
        Assert.Equal(FactionStance.Hostile, FactionRules.Stance(clan, Team), "clan hostile");
        w.Village.Add(Team, "item.gold_nugget", 20);
        double c0 = FactionRules.Relation(clan, Team);
        int tribute = ca.Offers.FindIndex(x => x.Hostile);
        w.A.Handle(Me, new FactionCommand(clanSite.Id, FactionAction.Trade, tribute));
        Assert.Near(c0 + ca.Offers[tribute].Relation, FactionRules.Relation(clan, Team), 1e-6, "tribute raises the relation");
        ca.Offers.Add(new FactionOffer { Give = "item.wood", GiveCount = 1, Get = "item.stone", GetCount = 1, Stock = 1 });
        FactionRules.FillStock(clan);
        int ct = clan.Trades;
        w.A.Handle(Me, new FactionCommand(clanSite.Id, FactionAction.Trade, ca.Offers.Count - 1));
        Assert.Equal(ct, clan.Trades, "no normal trade while hostile");
        Assert.True(w.Sink.Of<NoticeEvent>().Any(n => n.Text == FactionRules.TextHostile), "hostile refusal text");
        LoadData();
    }

    static void Raid()
    {
        var w = Setup("raiders");
        var s = w.A.FactionStates.Get(w.Site.Id);
        var tf = w.Tc.GetFootprint();
        for (int i = 0; i < 12; i++) w.A.SpawnWorker(Team, tf.CenterX - 6 - i, tf.Z1 + 3);
        for (int i = 0; i < 9; i++) w.A.Buildings.Add(new Building { Def = VillageRules.House, X = (int)tf.X0 - 20 + i * 5, Z = (int)tf.Z1 + 12, Team = Team });
        int before = w.A.Units.All.Count(u => CombatRules.IsHostile(u));
        w.A.RaidOf(Team).Count = 9; // not the first raid
        w.A.Handle(Me, new DebugFactionCommand(w.Site.Id, "raid"));
        var raiders = w.A.FactionRaiders.ToList();
        Assert.True(raiders.Count >= 1, $"raiders came ({raiders.Count})");
        Assert.True(raiders.All(u => CombatRules.IsBanditKind(u.Kind)), "as bandits (0.33: an organised troop of the bandit kinds)");
        Assert.True(raiders.Count <= EnemyDatabase.Raids.SmallUnits, "a small village without soldiers: only a few weak ones");
        foreach (var u in raiders)
            Assert.True(Math.Sqrt((u.X - tf.CenterX) * (u.X - tf.CenterX) + (u.Z - tf.CenterZ) * (u.Z - tf.CenterZ)) <= EnemyDatabase.Raids.SpawnDistance + SpawnSafety.MaxPush + 6
                && w.A.SpawnClear(u.X, u.Z), $"near the town centre, out of sight (0.42; {u.X:0}, {u.Z:0})");
        Assert.Equal(1, s.Raids, "raid counted");
        Assert.True(w.Sink.Of<NoticeEvent>().Any(n => n.Warning && n.Text.StartsWith("Überfall aus")), "German warning: " + string.Join(" | ", w.Sink.Of<NoticeEvent>().Select(n => n.Warning + n.Text)));
        // They walk towards the town centre at once (bandit raid rules).
        double d0 = raiders.Average(u => Math.Sqrt((u.X - tf.CenterX) * (u.X - tf.CenterX) + (u.Z - tf.CenterZ) * (u.Z - tf.CenterZ)));
        Run(w, 10);
        var now = w.A.FactionRaiders.ToList();
        double d1 = now.Average(u => Math.Sqrt((u.X - tf.CenterX) * (u.X - tf.CenterX) + (u.Z - tf.CenterZ) * (u.Z - tf.CenterZ)));
        Assert.True(d1 < d0 - 5, $"raiders walk to the village ({d0:0} -> {d1:0} m)");
        // After the raid they go home and vanish.
        Run(w, WarbandRules.RaidSeconds + 200);
        Assert.Equal(0, w.A.FactionRaiders.Count(), "raiders gone after the raid");
        // Automatic raids: off by default in the tests; on, a hostile clan raids sooner or later.
        w.A.FactionRaids = true;
        s.LastRaidAt = -1e9;
        s.Strength = 100;
        var colony = w.A.RaidOf(Team); // established: size above, age here
        (colony.Since, colony.EndedAt) = (-1e9, -1e9);
        for (int i = 0; i < 40 && s.Raids < 2; i++) Run(w, FactionDatabase.Data.TickSeconds);
        Assert.Equal(2, s.Raids, "a hostile clan raids by itself");
        w.A.ClearRaiders();
        w.A.EnemyMode = EnemyMode.Peaceful;
        s.LastRaidAt = -1e9;
        s.Strength = 100;
        for (int i = 0; i < 20; i++) Run(w, FactionDatabase.Data.TickSeconds);
        Assert.Equal(2, s.Raids, "no raids in peaceful worlds");
        Assert.True(w.Sink.Of<FactionStateEvent>().Count() > 20, "S3 ticks publish the states");
    }

    static void SavesAndBuild()
    {
        var w = Setup("farmers");
        var site = w.Site;
        // Building inside a settlement is refused.
        int n0 = w.A.Buildings.All.Count;
        w.A.Handle(Me, new PlaceBuildingCommand(VillageRules.House, (int)site.X, (int)site.Z, 0));
        Assert.Equal(n0, w.A.Buildings.All.Count, "no building in the settlement");
        Assert.True(w.Sink.Of<NoticeEvent>().Any(e => e.Text.StartsWith(FactionRules.TextNoBuild)), "German refusal");
        // Round trip.
        var s = w.A.FactionStates.Get(site.Id);
        w.A.Handle(Me, new FactionCommand(site.Id, FactionAction.Visit));
        w.A.Handle(Me, new DebugFactionCommand(site.Id, "tick", 5));
        string dir = Path.Combine(Program.TempRoot, "factions_save");
        w.A.FactionStates.Save(dir);
        Assert.True(w.A.FactionStates.LastError == null, "saved");
        var back = new FactionStore();
        back.Load(dir);
        Assert.True(back.FromFile && back.Count == w.A.FactionStates.Count, "loaded");
        var b = back.Get(site.Id);
        Assert.True(b.Contacted.Contains(Team) && b.Ticks == s.Ticks && Math.Abs(FactionRules.Relation(b, Team) - FactionRules.Relation(s, Team)) < 1e-9, "same state");
        // Snapshot (JSON over the network).
        var snap = w.A.Snapshot();
        Assert.True(snap.Factions != null && snap.Factions.Count == w.A.FactionStates.Count, "snapshot has the factions");
        var mirror = new ClientMirror(new WorldChanges(Seed), new PileStore(), new Inventory(8), 2, _ => { });
        var welcome = new WelcomeMsg(2, "0.17.0", new WorldInfo("W", Seed, "1", 4096, 4096, 1), snap, new NetPlayerState(0, 0, 0, null), new List<PlayerInfo>(), snap.Now);
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(welcome), out var decoded, out string error) && decoded is WelcomeMsg, $"snapshot encodes ({error})");
        mirror.ApplySnapshot(((WelcomeMsg)decoded).Snapshot);
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new EventMsg(new FactionStateEvent(s.Clone()))), out var ev, out error), $"state event encodes ({error})");
        Assert.True(mirror.Factions.Get(site.Id)?.Contacted.Contains(Team) == true, "late joiner gets the factions");
        mirror.Deliver(new FactionStateEvent(new FactionState { Id = site.Id, Archetype = "farmers", Trades = 7 }));
        Assert.Equal(7, mirror.Factions.Get(site.Id).Trades, "state event mirrored");
        // A new world gets every settlement.
        var old = new FactionStore();
        old.Load(Path.Combine(Program.TempRoot, "no_such_folder"));
        Assert.False(old.FromFile, "no file");
        var gen = Gen();
        var a2 = new GameAuthority(new WorldChanges(Seed), new PileStore(), new NoNodes()) { Settlements = gen.Factions, FactionStates = old, Sink = new Sink() };
        Assert.Equal(gen.Factions.Sites.Count, a2.EnsureFactionStates(), "every settlement gets a faction");
        Assert.False(old.All.Any(x => x.Abandoned), "all stand");
    }
}
