using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.CoreTests;

/// <summary>Faction towns: the plan, growth from building to building, repair before growth, strength and guards from what
/// stands, loot of the stores, guards and towers in a siege, the takeover, saving; growing bandit camps.</summary>
public static class TownTests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;
    const int Seed = 1234;

    public static void Register(Action<string, Action> add)
    {
        add("towns: the plan is fixed, fits its ground, nothing overlaps, the ring is closed but for the gate, every kind is known", Plan);
        add("towns: a hamlet grows building by building to a walled town in hours, not minutes; strength and guards follow", Growth);
        add("towns: a siege stops the work, broken buildings are repaired first and slowly, then it grows on", Repair);
        add("towns: stores fill up, a broken store spills its share, a surrender hands over half the rest", Goods);
        add("towns: guards step out only against a team at war, towers shoot, the fall of the last guard ends it", Guards);
        add("towns: taking a beaten town over: buildings, ruins, people and goods become the team's, the ground is free", Takeover);
        add("towns: save and mirror keep buildings, goods and progress", Saves);
        add("towns: bandit camps grow slowly: health, bandits, loot", Camps);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
        public IEnumerable<string> Notices => Events.OfType<NoticeEvent>().Select(n => n.Text);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static WorldGenerator _gen;

    static void LoadData()
    {
        string Read(string f) => File.ReadAllText(Path.Combine(Program.DataFolder, f));
        ItemDatabase.LoadFromJson(Read("items.json"));
        BuildingDatabase.LoadFromJson(Read("buildings.json"));
        EnemyDatabase.LoadFromJson(Read("enemies.json"));
        CaveDatabase.LoadFromJson(Read("caves.json"));
        FactionDatabase.LoadFromJson(Read("factions.json"));
        TechDatabase.LoadAgesFromJson(Read("ages.json"));
        TechDatabase.LoadTechsFromJson(Read("techs.json"));
    }

    static (GameAuthority A, Sink S, SettlementSite Site, FactionState State) Setup(string archetype, int level)
    {
        LoadData();
        var gen = _gen ??= new WorldGenerator(Seed, 4096, 4096);
        var sink = new Sink();
        var a = new GameAuthority(new WorldChanges(Seed) { Now = 1000 }, new PileStore(), new NoNodes())
        {
            Sink = sink, Events = new EventBus(), EnemyMode = EnemyMode.Normal, EnemySpawning = false, GroundAt = gen.Height,
            Settlements = gen.Factions, FactionStates = new FactionStore(), AllowDebugCommands = true, FactionRaids = false,
        };
        a.Village = new VillageStore();
        var site = gen.Factions.Sites.First(s => s.Archetype == archetype);
        a.EnsureTownCenter(Team, site.X + 70, site.Z);
        a.EnsureFactionStates();
        a.AddPlayer(Me, new Inventory(16), site.X, site.Hall.Footprint.Z1 + 4);
        a.Handle(Me, new DebugFactionCommand(site.Id, "level", level));
        return (a, sink, site, a.FactionStates.Get(site.Id));
    }

    static void Run(GameAuthority a, double seconds, Func<bool> until = null, double step = 0.05)
    {
        for (double t = 0; t < seconds; t += step)
        {
            a.Changes.Now += step;
            a.Tick(step);
            if (until != null && until()) return;
        }
    }

    static List<long> Spawn(GameAuthority a, string kind, double x, double z, int n)
    {
        var before = a.Units.All.Select(u => u.Id).ToHashSet();
        a.Handle(Me, new DebugTroopsCommand("spawn", kind, x, z, n));
        return a.Units.All.Where(u => !before.Contains(u.Id) && u.Kind == kind).Select(u => u.Id).ToList();
    }

    static void Plan()
    {
        LoadData();
        var d = FactionDatabase.Data;
        Assert.True(d.Levels.Count >= 5, "at least five levels");
        foreach (var k in d.Kinds) Assert.True(BuildingDatabase.Get(k.Def) != null && k.Health > 0 && k.Cost > 0, $"kind {k.Id}");
        foreach (var arch in d.Archetypes)
        {
            foreach (var g in arch.Goods) Assert.True(ItemDatabase.Get(g.Item) != null, $"{arch.Id}: goods {g.Item} exist");
            for (int seed = 1; seed <= 12; seed++)
            {
                var b = TownPlan.Make(d, seed, 1, 500, -300, arch.Id);
                Assert.Equal(string.Join(";", b.Select(q => $"{q.Kind}{q.Footprint}")), string.Join(";", TownPlan.Make(d, seed, 1, 500, -300, arch.Id).Select(q => $"{q.Kind}{q.Footprint}")), "fixed plan");
                Assert.True(b[0].Kind == "hall" && b.Count < 1000, "the hall first");
                Assert.Equal(d.Levels.Count - 1, b[^1].Level, "the last level has buildings");
                for (int i = 0; i < b.Count; i++)
                {
                    Assert.True(d.Kind(b[i].Kind) != null, $"known kind {b[i].Kind}");
                    var f = b[i].Footprint;
                    foreach (var (x, z) in new[] { (f.X0, f.Z0), (f.X1, f.Z0), (f.X0, f.Z1), (f.X1, f.Z1) })
                        Assert.True(Math.Sqrt((x - 500) * (x - 500) + (z + 300) * (z + 300)) <= d.TownRadius, $"{arch.Id} {b[i].Kind} inside the town's ground");
                    for (int j = 0; j < i; j++)
                        Assert.True(b[i].Replaces == j || b[j].ReplacedBy >= 0 && b[i].Replaces >= 0 || !f.Overlaps(b[j].Footprint), $"{arch.Id} seed {seed}: {b[i].Kind} {i} and {b[j].Kind} {j} apart");
                }
                // Walk around the ring: every cell is wall except the gate's four.
                var site = new SettlementSite { X = 500, Z = -300, Radius = d.TownRadius, Buildings = b };
                var full = new FactionState { Built = b.Count };
                int open = 0;
                for (int c = TownPlan.Low; c < TownPlan.High; c++)
                foreach (var (x, z) in new[] { (c, TownPlan.Low), (c, TownPlan.High - 1), (TownPlan.Low, c), (TownPlan.High - 1, c) })
                    if (!FactionWorld.BuildingAt(site, full, 500 + x + 0.5, -300 + z + 0.5, 0.1)) open++;
                Assert.Equal(TownPlan.GateHalf * 2, open, $"{arch.Id} seed {seed}: one gate");
                Assert.True(site.Standing(b.Count).All(q => q.Kind is not ("wall" or "gate")), "stone took the place of the palisade");
            }
        }
    }

    static void Growth()
    {
        var (_, _, site, s) = Setup("farmers", 0);
        var d = FactionDatabase.Data;
        s.Resources = 0;
        Assert.True(site.Standing(s.Built).Count() == 4 && s.Level == 0, "Weiler: hall, two houses, a field");
        double cap = TownRules.StrengthCap(site, s);
        var reached = new Dictionary<int, int> { [0] = 0 };
        int last = s.Built;
        for (int minute = 1; minute <= 3000 && s.Built < site.Buildings.Count; minute++)
        {
            FactionRules.Tick(s, site, new[] { Team });
            Assert.True(s.Built - last is 0 or 1, "one building at a time");
            last = s.Built;
            reached.TryAdd(s.Level, minute);
        }
        Assert.Equal(d.Levels.Count - 1, s.Level, "a whole town at last");
        string line = string.Join(", ", reached.Select(r => $"{d.Levels[r.Key].Name} {r.Value} min"));
        Assert.True(reached[1] >= 30, $"slow at first ({line})");
        Assert.True(reached[d.Levels.Count - 1] is >= 180 and <= 900, $"hours, not minutes, not for ever ({line})");
        for (int i = 0; i < 100; i++) FactionRules.Tick(s, site, new[] { Team });
        Assert.True(Math.Abs(s.Strength - TownRules.StrengthCap(site, s)) < 1e-6 && TownRules.StrengthCap(site, s) > cap * 3, "strength follows the buildings");
        Assert.True(TownRules.Guards(site, s) >= 10, "a real guard");
        Assert.Equal("trade", s.Goal, "nothing left to build");
    }

    static void Repair()
    {
        var (_, _, site, s) = Setup("farmers", 1);
        int house = ConquestRules.StandingIndexes(site, s).First(i => site.Buildings[i].Kind == "house"), built = s.Built;
        s.Damage = new Dictionary<int, float> { [house] = ConquestRules.BuildingHealth("house") };
        s.LastHitAt = 1000;
        s.Resources = 0;
        FactionRules.Tick(s, site, new[] { Team }, now: 1060);
        Assert.Near(0, s.Resources, 1e-9, "no work right after a siege");
        double weak = TownRules.StrengthCap(site, s);
        Assert.Equal(house, TownRules.Next(site, s), "the broken house first");
        int ticks = 0;
        while (s.Damage != null && ticks++ < 100) FactionRules.Tick(s, site, new[] { Team }, now: 2000);
        Assert.True(ticks is >= 3 and < 20 && s.Built == built, $"repaired after {ticks} ticks, nothing new meanwhile");
        Assert.True(TownRules.StrengthCap(site, s) > weak, "its strength is back");
        while (s.Built == built && ticks++ < 100) FactionRules.Tick(s, site, new[] { Team }, now: 2000);
        Assert.Equal(built + 1, s.Built, "then it grows on");
    }

    static void Goods()
    {
        var (a, sink, site, s) = Setup("traders", 2);
        var stores = ConquestRules.StandingIndexes(site, s).Where(i => site.Buildings[i].Kind == "store").ToList();
        Assert.True(stores.Count >= 2, "stores");
        int gold = s.Goods["item.gold_nugget"];
        Assert.True(gold >= 12 * stores.Count, $"full of gold ({gold})");
        s.Strength = 0;
        s.Relations[Team] = -80;
        a.HurtTown(site.Id, stores[0], 1e6f, Team);
        Assert.True(s.Goods["item.gold_nugget"] < gold && sink.Notices.Any(n => n.StartsWith($"Lager von {site.Name} aufgebrochen")), "the broken store spills gold");
        Assert.True(a.Piles.All.Any(p => p.Items.Any(i => i?.Item == "item.gold_nugget")), "it lies there");
        int rest = s.Goods["item.gold_nugget"], mine = a.Village.Count(Team, "item.gold_nugget");
        a.HurtTown(site.Id, site.Buildings.IndexOf(site.Hall), 1e6f, Team);
        Assert.True(ConquestRules.IsSubjugated(s, Team), "the hall fell, no guard: surrender");
        Assert.True(a.Village.Count(Team, "item.gold_nugget") >= mine + rest / 3, "part of the rest at once");
        Assert.True(s.Goods["item.gold_nugget"] > 0, "not all of it");
    }

    static void Guards()
    {
        var (a, sink, site, s) = Setup("farmers", 3);
        int want = TownRules.Guards(site, s);
        Assert.True(want >= 4, $"{want} guards");
        var men = Spawn(a, MilitaryRules.Warrior, site.X + 4, site.Hall.Footprint.Z1 + 4, 2);
        Run(a, 2);
        Assert.Equal(0, a.GuardsOf(site.Id), "at peace nobody steps out");
        s.Relations[Team] = -80;
        Run(a, 2);
        Assert.Equal(want, a.GuardsOf(site.Id), "war: the guards step out");
        Assert.True(s.GuardsOut == want && sink.Notices.Contains(TownRules.TextGuards(site.Name)), "announced");
        Assert.True(a.TownArrows > 0 || a.Units.All.Count(u => men.Contains(u.Id)) < 2, "the towers shoot");
        // Gone again when it is quiet.
        foreach (long id in men) a.Handle(Me, new DebugTroopsCommand("kill", null, 0, 0, (int)id));
        foreach (long id in men) if (a.Units.Get(id) is { } u) (u.X, u.Z) = (site.X + 200, site.Z);
        Run(a, TownRules.QuietSeconds + 3);
        Assert.Equal(0, a.GuardsOf(site.Id), "quiet: back in");
        Assert.False(a.Units.All.Any(u => TownRules.IsGuardKind(u.Kind)), "no guard left in the field");
        // The hall falls while guards stand: no surrender before the last one is down.
        men = Spawn(a, MilitaryRules.Warrior, site.X + 4, site.Hall.Footprint.Z1 + 4, 1);
        Run(a, 2);
        a.HurtTown(site.Id, site.Buildings.IndexOf(site.Hall), 1e6f, Team);
        Assert.False(ConquestRules.IsSubjugated(s, Team), "the guards fight on");
        double strength = s.Strength;
        foreach (var g in a.Units.All.Where(u => TownRules.IsGuardKind(u.Kind)).ToList()) a.HurtForTest(g.Id, 1e6f);
        Assert.True(ConquestRules.IsSubjugated(s, Team) && strength > 0 && s.Strength == 0, "the last guard fell: surrender");
    }

    static void Takeover()
    {
        var (a, sink, site, s) = Setup("farmers", 3);
        a.Handle(Me, new FactionCommand(site.Id, FactionAction.Annex));
        Assert.True(!s.Abandoned && sink.Notices.Contains(TownRules.TextAnnexNotBeaten), "only a beaten one");
        s.Relations[Team] = -80;
        s.Strength = 0;
        int house = ConquestRules.StandingIndexes(site, s).First(i => site.Buildings[i].Kind == "house");
        a.HurtTown(site.Id, house, 1e6f, Team);
        a.HurtTown(site.Id, site.Buildings.IndexOf(site.Hall), 1e6f, Team);
        int people = TownRules.Villagers(site, s), workers = a.WorkerCount(Team), buildings = a.Buildings.All.Count, bread = a.Village.Count(Team, "item.bread");
        int standing = ConquestRules.StandingIndexes(site, s).Count();
        a.Handle(Me, new FactionCommand(site.Id, FactionAction.Annex));
        Assert.True(s.Abandoned, "the faction is gone");
        Assert.Equal(workers + people, a.WorkerCount(Team), "its people work for the team");
        var mine = a.Buildings.All.Skip(0).Where(b => b.Team == Team && site.Contains(b.GetFootprint().CenterX, b.GetFootprint().CenterZ)).ToList();
        Assert.True(mine.Count(b => b.Def == VillageRules.House) >= 4 && mine.Any(b => b.Def == "building.barracks") && mine.Count(b => b.Def == "building.palisade") > 150 && mine.Any(b => b.Def == "building.gate"),
            $"houses, barracks, ring and gate ({string.Join(" ", mine.GroupBy(b => b.Def).Select(g => $"{g.Key}x{g.Count()}"))}; {standing} plots)");
        Assert.True(mine.Any(b => b.Def == VillageRules.TownCenter && DefenseRules.Wrecked(b)), "the broken hall: a town centre out of order");
        Assert.Equal(1, a.Buildings.Ruins.All.Count, "the broken house: a ruin");
        Assert.True(a.Village.Count(Team, "item.bread") > bread, "its stores");
        Assert.True(a.SettlementTouching(site.Hall.Footprint) == null, "the ground is free");
        Assert.True(sink.Notices.Any(n => n.StartsWith($"{site.Name} gehört jetzt deinem Clan")), "announced");
        Run(a, 5, step: 0.1);
        a.Handle(Me, new DebugFactionCommand(site.Id, "tick", 3));
        Assert.True(s.Abandoned && a.Buildings.All.Count > buildings, "stays that way");
    }

    static void Saves()
    {
        var (a, _, site, s) = Setup("raiders", 2);
        s.Resources = 33;
        string dir = Path.Combine(Program.TempRoot, "towns_save");
        a.FactionStates.Save(dir);
        var back = new FactionStore();
        back.Load(dir);
        var b = back.Get(site.Id);
        Assert.True(b.Built == s.Built && b.Level == 2 && b.Resources == 33 && b.Goods["item.hide"] == s.Goods["item.hide"], "same town");
        var mirror = new ClientMirror(new WorldChanges(Seed), new PileStore(), new Inventory(8), 2, _ => { });
        mirror.ApplySnapshot(a.Snapshot());
        Assert.Equal(s.Built, mirror.Factions.Get(site.Id).Built, "mirrored");
    }

    static void Camps()
    {
        var (a, _, site, _) = Setup("farmers", 0);
        a.Handle(Me, new DebugConquestCommand("camp", site.X + 90, site.Z + 90, Value: 0));
        var c = a.FactionStates.Camps.Single();
        Run(a, ConquestRules.CampGrowSeconds - 200, step: 1);
        Assert.Equal(0, c.Level, "not yet");
        Run(a, 400, step: 1);
        Assert.Equal(1, c.Level, "grown");
        Assert.True(ConquestRules.CampLeft(c) > ConquestRules.CampHealth && ConquestRules.CampBandits(c, 3) == 4, "more health and bandits");
        Assert.True(ConquestRules.CampLoot(1, 5, 2).Sum(l => l.Count) > ConquestRules.CampLoot(1, 5).Sum(l => l.Count) * 2, "more loot");
        Run(a, ConquestRules.CampGrowSeconds * 8, step: 2);
        Assert.Equal(ConquestRules.MaxCampLevel, c.Level, "up to the last level");
    }
}
