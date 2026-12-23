using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.46 package C: the Bohrturm (sites, speed, electricity, distant simulation) and the finite deposits (option, refresh, save).</summary>
public static class Drill46Tests
{
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("drill46: near a wall at once; elsewhere only with Bodenkunde and on explored ground; gold with Tiefbohrung", Sites);
        add("drill46: placed by the authority with the same rule; keeps its kind; another clan's exploration does not count", Place);
        add("drill46: brings up only what lies under it, at the stated rate; research and (from the Dampfzeit on) power make it faster", Speed);
        add("drill46: near and far it brings up the same amount", FarSame);
        add("drill46: a used up deposit stops the drill and leaves the mine its stone; the refresh research fills it up again", Empty);
        add("drill46: what was dug survives saving; the world option scales the deposits", SaveAndOption);
        add("drill46: the clan's explored area goes to its members only, new parts only", Seen);
        add("drill46: a fully upgraded wall mine with all research needs hundreds of hours for one area", MineLasts);
    }

    sealed class Nodes : INodeLookup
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
        public readonly List<(int To, GameEvent E)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((-1, e));
    }

    static void Load()
    {
        AttributeDatabase.Reset();
        foreach (var (load, file) in new (Action<string>, string)[] { (s => ItemDatabase.LoadFromJson(s), "items.json"), (s => BuildingDatabase.LoadFromJson(s), "buildings.json"),
            (s => TechDatabase.LoadAgesFromJson(s), "ages.json"), (s => TechDatabase.LoadTechsFromJson(s), "techs.json") }) load(File.ReadAllText(Path.Combine(Program.DataFolder, file)));
        Assert.Equal(0, BuildingDatabase.Warnings.Count, string.Join("; ", BuildingDatabase.Warnings));
        Assert.Equal(0, TechDatabase.Warnings.Count, string.Join("; ", TechDatabase.Warnings));
    }

    static BuildingDef Def => BuildingDatabase.Get(DrillRules.Drill);

    /// <summary>Flat at 2 m, a wall of 8 m along x = <paramref name="at"/>.</summary>
    static Func<double, double, float> Wall(double at) => (x, _) => x >= at ? 10f : 2f;

    static (GameAuthority A, Sink S) Setup(Func<double, double, float> ground = null, double px = 0, double pz = 0)
    {
        Load();
        var sink = new Sink();
        var a = new GameAuthority(new WorldChanges(7) { Now = 1000 }, new PileStore(), new Nodes()) { Sink = sink, GroundAt = ground ?? ((_, _) => 2f), Tech = new TechStore() };
        a.AddPlayer(NetConst.HostNetId, new Inventory(24), px, pz);
        a.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = JobRules.MaxPriority, ["food"] = 0, ["build"] = 0, ["transport"] = 0 });
        return (a, sink);
    }

    static void Research(GameAuthority a, string age, params string[] techs)
    {
        var t = a.Tech.Team(Team);
        t.Age = age;
        foreach (string id in techs)
        {
            Assert.True(TechDatabase.Get(id) != null, id);
            t.Researched.Add(id);
        }
        a.Tech.Raise(Team);
    }

    static void Run(GameAuthority a, double seconds, double step = 0.1)
    {
        for (double t = 0; t < seconds; t += step)
        {
            a.Changes.Now += step;
            a.Tick(step);
        }
    }

    static (double X, double Z) Find(int seed, VeinKind kind, double min = 0.2)
    {
        for (int r = 0; r < 400; r++)
            if (VeinRules.At(seed, r * 3 + 2, 2) is var v && v.Kind == kind && (kind == VeinKind.None || v.Share >= min)) return (r * 3, 0);
        throw new Exception("no vein found");
    }

    static void Sites()
    {
        Load();
        var (x, z) = Find(7, VeinKind.Iron);
        var f = Footprint.Of(Def, (int)x, (int)z, 0);
        var none = Array.Empty<OreSpot>();
        DrillSite At(Func<double, double, float> g, bool seen, bool survey, bool goldTech = false, params OreSpot[] gold) => DrillRules.Site(7, f, g, seen, gold, survey, goldTech);
        var wall = At(Wall(f.X1 + 5), false, false);
        Assert.True(wall is { Problem: null, Wall: true, Kind: VeinKind.Iron, Richness: > 0.7 }, $"at a wall: {wall}");
        Assert.Equal(DrillRules.TextNeedsWall, At(Wall(f.X1 + 40), true, false).Problem, "far from the wall");
        Assert.Equal(DrillRules.TextNeedsWall, At((gx, _) => 2f + (float)gx * 0.3f, true, false).Problem, "a gentle hill is no wall");
        Assert.Equal(DrillRules.TextUnexplored, At((_, _) => 2f, false, true).Problem, "survey, not explored");
        Assert.Equal(null, At((_, _) => 2f, true, true).Problem, "survey, explored");
        var gold = new OreSpot(OreMapRules.Gold, f.CenterX + 3, f.CenterZ);
        Assert.Equal(VeinKind.Iron, At((_, _) => 2f, true, true, false, gold).Kind, "gold without the research");
        Assert.Equal(VeinKind.Gold, At((_, _) => 2f, true, true, true, gold).Kind, "gold");
        Assert.Equal(VeinKind.Iron, At((_, _) => 2f, true, true, true, gold with { X = gold.X + 10 }).Kind, "gold too far");
        var (nx, nz) = Enumerable.Range(0, 400).Select(i => (X: i * 3, Z: 0)).First(p => DrillRules.Site(7, Footprint.Of(Def, p.X, p.Z, 0), (_, _) => 2f, true, none, true, true).Kind == VeinKind.Stone);
        Assert.Equal(DrillRules.FlatStone, DrillRules.Site(7, Footprint.Of(Def, nx, nz, 0), (_, _) => 2f, true, none, true, true).Richness, "poor stone on flat ground");
        Assert.Equal("Eisenerz (reich) · etwa 2,4 je Minute", DrillRules.SiteText(VeinKind.Iron, 1, 2.4), "preview text");
    }

    static void Place()
    {
        var (x, z) = Find(7, VeinKind.Coal);
        var (a, s) = Setup(px: x - 4, pz: z - 4);
        a.Village.Add(Team, "item.planks", 500);
        a.Village.Add(Team, "item.stone", 500);
        a.Village.Add(Team, "item.iron_bar", 500);
        a.Village.Add(Team, "item.gear", 100);
        string Try()
        {
            s.Events.Clear();
            a.Handle(NetConst.HostNetId, new PlaceBuildingCommand(DrillRules.Drill, (int)x, (int)z, 0));
            return s.Events.Select(e => e.E).OfType<NoticeEvent>().FirstOrDefault(n => n.Warning)?.Text;
        }
        Research(a, "age.mechanics");
        Assert.Equal(DrillRules.TextNeedsWall, Try(), "no wall, no survey");
        Research(a, "age.steam", "tech.soil_survey");
        a.ExploreOre(Team + 1, x, z);
        Assert.Equal(DrillRules.TextUnexplored, Try(), "only another clan was here");
        a.ExploreOre(Team, x, z);
        Assert.Equal(null, Try(), "explored");
        var b = a.Buildings.All.Single(o => o.Def == DrillRules.Drill);
        Assert.True(b.Ore == VeinKind.Coal && b.OreShare > 0.5, $"coal fixed: {b.Ore} {b.OreShare}");
        Assert.True(b.Clone() is { Ore: VeinKind.Coal }, "clone");
    }

    static Building Drill(GameAuthority a, VeinKind kind, int workers = 1, int tier = 0)
    {
        var b = a.Buildings.Add(new Building { Def = DrillRules.Drill, X = 0, Z = 0, Team = Team, Ore = kind, OreShare = 1, Tier = tier });
        b.Storage = Enumerable.Range(0, 3 + 2 * tier).Select(i => new SlotData { Slot = i, Item = "" }).ToList();
        for (int i = 0; i < workers; i++) a.SpawnWorker(Team, 2 + i * 0.6, -3);
        return b;
    }

    static int CountOut(GameAuthority a, double seconds, double step = 0.1)
    {
        int n = 0;
        void Hook(Building b, string item, int c)
        {
            n += c;
            foreach (var s in b.Storage) (s.Item, s.Count) = ("", 0); // carriers fetched it
        }
        a.MineProduced += Hook;
        Run(a, seconds, step);
        a.MineProduced -= Hook;
        return n;
    }

    static void Speed()
    {
        var (a, _) = Setup((gx, _) => gx >= 9 ? -2f : 2f);
        Research(a, "age.mechanics");
        var b = Drill(a, VeinKind.Iron, 2);
        var items = new HashSet<string>();
        a.MineProduced += (_, item, _) => items.Add(item);
        Run(a, 30);
        Assert.True(b.Drilling && b.Food?.Working != true, "drills, draws no power before the Dampfzeit");
        double factor = a.GatherFactor(Team, ResourceKind.Rock);
        double got = CountOut(a, 1200) / 20.0, want = 2 * 2.4 * factor;
        Assert.True(Math.Abs(got - want) < want * 0.1, $"two workers {got:0.00} a minute, expected {want:0.00}");
        Assert.Equal(IronRules.Ore, string.Join(",", items), "only iron ore");
        Assert.Equal(1.0, Math.Round(a.DrillSpeed(b, Def), 6), "basic speed");
        Research(a, "age.steam", "tech.drill_rods", "tech.steam_drill");
        Assert.Equal(1.2, Math.Round(a.DrillSpeed(b, Def), 6), "+10 % +10 % (0.49: the base is doubled instead)");
        Run(a, 3);
        Assert.True(b.Food?.Working == true, "asks for power in the Dampfzeit");
        a.Buildings.Add(new Building { Def = "building.power_pole", X = 6, Z = 1, Team = Team });
        a.Buildings.Add(new Building { Def = "building.water_wheel", X = 8, Z = 0, Team = Team });
        Run(a, 5);
        Assert.Equal(2.4, Math.Round(a.DrillSpeed(b, Def), 6), "electricity doubles it");
        a.Tech.Team(Team).Age = "age.mechanics";
        a.Tech.Raise(Team);
        Run(a, 3);
        Assert.True(Math.Abs(a.DrillSpeed(b, Def) - 1.2) < 1e-6 && b.Food.Working == false, "before the Dampfzeit it neither helps nor is drawn");
        var mine = BuildingDatabase.Get(MineRules.Mine);
        Assert.Equal(1.0, a.DrillSpeed(new Building { Def = MineRules.Mine, Team = Team }, mine), "a mine is not touched");
        foreach (var u in a.Units.All.ToList()) a.Units.Remove(u.Id);
        Run(a, 3);
        Assert.True(!b.Drilling && b.Food?.Working != true, "nobody there: stands still");
    }

    static void FarSame()
    {
        var (near, _) = Setup();
        Research(near, "age.mechanics");
        Drill(near, VeinKind.Coal, 2);
        int n = CountOut(near, 1800);
        var (far, _) = Setup(px: 5000, pz: 5000);
        Research(far, "age.mechanics");
        Drill(far, VeinKind.Coal, 2);
        int f = CountOut(far, 1800);
        Assert.True(n > 60 && Math.Abs(n - f) <= Math.Max(6, n * 0.08), $"near {n}, far {f}");
    }

    static void Empty()
    {
        var (a, _) = Setup();
        Research(a, "age.mechanics");
        var b = Drill(a, VeinKind.Iron, 2);
        var f = b.GetFootprint();
        double all = DepositRules.Amount(IronRules.Ore, a.OreDeposits);
        Assert.Equal((int)all - 5, a.OreDug.Take(f.CenterX, f.CenterZ, IronRules.Ore, (int)all - 5, a.OreDeposits), "all but five");
        int got = CountOut(a, 900);
        Assert.Equal(5, got, "the last five");
        Assert.True(b.OreLeft == 0 && !b.Drilling, $"empty: left {b.OreLeft}, drilling {b.Drilling}");
        var mine = new Building { Def = MineRules.Mine, X = 0, Z = 20, Team = Team, Ore = VeinKind.Iron, OreShare = 0.35 };
        a.Buildings.Add(mine);
        Assert.Equal(VeinKind.None, a.MineVein(mine).Kind, "the mine of the same area finds only stone");
        // Refresh: 25 % an hour in explored areas.
        a.RefreshDeposits(3600);
        Assert.Equal(all, a.OreDug.Dug(f.CenterX, f.CenterZ, IronRules.Ore), "not without the research");
        Research(a, "age.gnometech", "tech.deposit_refresh");
        a.ExploreOre(Team, f.CenterX, f.CenterZ);
        a.RefreshDeposits(3600);
        Assert.True(Math.Abs(a.OreDug.Dug(f.CenterX, f.CenterZ, IronRules.Ore) - all * 0.75) < 1 && b.OreLeft == 25, $"a quarter back: {b.OreLeft}");
        Assert.Equal(VeinKind.Iron, a.MineVein(mine).Kind, "ore again");
        Assert.True(CountOut(a, 600) > 5, "drills again");
        for (int i = 0; i < 4; i++) a.RefreshDeposits(3600);
        Assert.True(a.OreDug.Count == 0 && b.OreLeft == null, "full again");
    }

    static void SaveAndOption()
    {
        Assert.True(DepositRules.Amount(IronRules.Ore, 0) < DepositRules.Amount(IronRules.Ore, 1) && DepositRules.Amount(IronRules.Ore, 1) < DepositRules.Amount(IronRules.Ore, 2), "Klein < Normal < Groß");
        Assert.True(double.IsInfinity(DepositRules.Amount(VeinRules.Coal, 3)) && double.IsInfinity(DepositRules.Amount("item.stone", 0)), "endless");
        Assert.Equal(DepositRules.DefaultOption, DepositRules.Option(99), "unknown option");
        string dir = Path.Combine(Path.GetTempPath(), "gw_drill46_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var dug = new OreDug();
            Assert.Equal(null, dug.CaptureSave(dir), "nothing to save");
            dug.Take(-100, 70, IronRules.Ore, 300_000, 1);
            dug.Take(10, 10, VeinRules.Coal, 7, 1);
            var file = dug.CaptureSave(dir);
            File.WriteAllBytes(file.Path, file.Bytes);
            file.Validate(file.Path);
            var back = new OreDug();
            back.Load(dir);
            Assert.Equal(null, back.LastError, "loads");
            Assert.Equal(70, back.Percent(-100, 70, IronRules.Ore, 1), "percent left");
            Assert.Equal(7.0, back.Dug(1, 1, VeinRules.Coal), "coal");
            Assert.Equal(0, dug.Take(10, 10, VeinRules.Coal, 0, 1), "nothing asked");
            Assert.Equal(500, dug.Take(10, 10, VeinRules.Coal, 500, 3), "endless world");
            Assert.Equal(7.0, dug.Dug(10, 10, VeinRules.Coal), "endless: not counted");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    static void Seen()
    {
        var (a, s) = Setup();
        List<OreSeenEvent> Sent() => s.Events.Where(e => e.To == NetConst.HostNetId).Select(e => e.E).OfType<OreSeenEvent>().ToList();
        Run(a, 1.5);
        Assert.True(Sent() is [{ Reset: true }], "first list");
        var known = OreExplored.Unpack(Sent()[0].Chunks);
        Assert.True(known.SetEquals(a.OreExplored.Chunks(Team)) && known.Count > 0, "all chunks");
        a.ExploreOre(Team + 5, 3000, 3000);
        Run(a, 1.5);
        Assert.Equal(1, Sent().Count, "another clan's finds are not sent");
        a.ExploreOre(Team, 1000, 1000);
        Run(a, 1.5);
        var more = Sent()[^1];
        Assert.True(Sent().Count == 2 && !more.Reset && !OreExplored.Unpack(more.Chunks).Overlaps(known), "only the new ones");
        a.OreExplored.Merge(Team + 5, Team);
        Run(a, 1.5);
        Assert.True(Sent().Count == 3 && Sent()[^1].Reset && OreExplored.Unpack(Sent()[^1].Chunks).SetEquals(a.OreExplored.Chunks(Team)), "after a merge all again");
    }

    static void MineLasts()
    {
        var (a, _) = Setup();
        Research(a, "age.gnometech", TechDatabase.All.Select(t => t.Id).ToArray());
        var b = a.Buildings.Add(new Building { Def = MineRules.Mine, X = 0, Z = 0, Team = Team, Ore = VeinKind.Iron, OreShare = VeinRules.MaxShare, Tier = 2, FocusLevel = FocusRules.MaxLevel });
        b.Storage = Enumerable.Range(0, 8).Select(i => new SlotData { Slot = i, Item = "" }).ToList();
        for (int i = 0; i < 5; i++) a.SpawnWorker(Team, i * 0.6, -3);
        int ore = 0, all = 0;
        a.MineProduced += (_, item, n) =>
        {
            all += n;
            if (item == IronRules.Ore) ore += n;
            foreach (var s in b.Storage) (s.Item, s.Count) = ("", 0);
        };
        Run(a, 60);
        (ore, all) = (0, 0);
        Run(a, 3600);
        double hours = DepositRules.BaseAmount / Math.Max(1, ore);
        Console.WriteLine($"       mine at full upgrade, all research: {all} an hour, {ore} iron ore; one area lasts {hours:0} game hours (Klein {hours / 4:0})");
        Assert.True(ore > 1500 && hours / 4 > 50, $"{ore} ore an hour, {hours:0} hours");
        // The drill beside it, level 3 with all research, stays an addition.
        b.Def = DrillRules.Drill;
        double drill = 4 * 2.4 * 60 * a.GatherFactor(Team, ResourceKind.Rock) * a.DrillSpeed(b, Def);
        Console.WriteLine($"       drill at full upgrade, all research: {drill:0} iron ore an hour, with electricity {drill * 2:0}");
        Assert.True(drill * 2 < ore, "never faster than the mine");
    }
}
