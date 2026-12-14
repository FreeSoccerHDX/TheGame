using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.34 (agent E): iron veins (IronRules), the mine's ore loads, smelting iron bars, iron in research and level-3 upgrades.</summary>
public static class IronTests
{
    const int Team = VillageRules.DefaultTeam;
    const int Seed = 7;

    public static void Register(Action<string, Action> add)
    {
        add("iron: data – Eisenbarren and Kohle items (resource, icon, into the stockpile), furnace recipe 2 ore -> 1 bar, coal burns longer than charcoal, furnace in Lager", Data);
        add("iron: vein field – iron OR coal per place, deterministic, 0–35 % in whole percent, mostly none, by seed; texts", Field);
        add("iron: from any place (40 seeds × 25 random points, 1 m grid) iron and coal with at least 10 % lie within 50 m", Within50m);
        add("iron: vein loads are spread evenly (floor(n × share)), the first load of a mine is never ore", Spread);
        add("iron: a mine on an iron (coal) vein brings its share of loads as iron ore (coal) into the stockpile, never the other; off a vein only stone", MineOre);
        add("iron: the furnace smelts 2 iron ore into 1 iron bar with wood, charcoal or coal", Smelting);
        add("iron: every Industrie research costs iron bars (no other age's); level 3 upgrades need them, level 2 not", Costs);
        add("iron: the upgrade to level 3 is refused without iron bars and takes them from the stockpile", UpgradeNeedsBars);
        add("iron 0.36: the veins are noise patches (smooth, large, irregular), repairs for the 50 m promise are rare", Patches);
        add("iron 0.36: a placed mine keeps the vein it was placed on (saved, mirrored); older mines keep the 0.34 share", StoredVein);
    }

    // ---------------------------------------------------------------- fixtures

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
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    sealed class World
    {
        public WorldChanges Changes;
        public GameAuthority A;
        public Sink Sink;
        public readonly List<string> Loads = new();
    }

    static void LoadData()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        RecipeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "recipes.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
    }

    static World Setup(double px = 0, double pz = 0)
    {
        LoadData();
        var w = new World { Changes = new WorldChanges(Seed) { Now = 1000 }, Sink = new Sink() };
        w.A = new GameAuthority(w.Changes, new PileStore(), new NoNodes()) { Sink = w.Sink, GroundAt = (x, z) => 2f };
        w.A.AddPlayer(NetConst.HostNetId, new Inventory(24), px, pz);
        w.A.MineProduced += (b, item, n) => w.Loads.Add(item);
        return w;
    }

    static void Run(World w, double seconds, Func<bool> until = null, double step = 0.1)
    {
        for (double t = 0; t < seconds; t += step)
        {
            w.Changes.Now += step;
            w.A.Tick(step);
            if (until != null && until()) return;
        }
    }

    /// <summary>A mine cell (origin) near the start whose share is at least / exactly <paramref name="min"/>..<paramref name="max"/>.</summary>
    static (int X, int Z, double Share) FindSpot(double min, double max, VeinKind kind = VeinKind.Iron)
    {
        var def = BuildingDatabase.Get(MineRules.Mine);
        for (int r = 0; r < 400; r += 2)
        for (int x = -r; x <= r; x += 2)
        for (int z = -r; z <= r; z += 2)
        {
            if (Math.Max(Math.Abs(x), Math.Abs(z)) != r) continue; // ring by ring, nearest first
            var v = MineRules.Vein(def.Mine, Seed, Footprint.Of(def, x, z, 0));
            double s = v.Kind == kind || v.Kind == VeinKind.None && min <= 0 ? v.Share : -1;
            if (min <= 0 && v.Kind != VeinKind.None) continue;
            if (s >= min && s <= max) return (x, z, s);
        }
        throw new Exception($"no mine spot with a {kind} share of {min}..{max}");
    }

    // ---------------------------------------------------------------- tests

    static void Data()
    {
        LoadData();
        var bar = ItemDatabase.Get(IronRules.Bar);
        Assert.True(bar != null && bar.Name == "Eisenbarren" && bar.Category == "resource" && bar.Icon == "iron_bar.png", "Eisenbarren defined");
        Assert.True(File.Exists(Path.Combine(Program.DataFolder, "..", "assets", "icons", "iron_bar.png")), "icon exists");
        Assert.True(VillageRules.CanDeposit(IronRules.Bar) && VillageRules.CanDeposit(IronRules.Ore), "bars and ore go into the stockpile");
        var coal = ItemDatabase.Get(VeinRules.Coal);
        var ore = ItemDatabase.Get(IronRules.Ore);
        Assert.True(coal != null && coal.Name == "Kohle" && coal.Category == "resource" && coal.Icon == "coal.png", "Kohle defined");
        Assert.True(coal.StackSize == ore.StackSize, $"coal stacks like iron ore ({coal.StackSize})");
        Assert.True(File.Exists(Path.Combine(Program.DataFolder, "..", "assets", "icons", "coal.png")), "coal icon exists");
        Assert.True(VillageRules.CanDeposit(VeinRules.Coal), "coal goes into the stockpile");
        Assert.True(ItemDatabase.Get("item.charcoal") != null, "charcoal stays");
        var r = RecipeDatabase.Get("recipe.iron_bar");
        Assert.True(r != null && r.Station == "furnace" && r.Inputs.Single().Item == IronRules.Ore && r.Inputs.Single().Count == 2
                    && r.Outputs.Single().Item == IronRules.Bar && r.Outputs.Single().Count == 1, "furnace recipe 2 ore -> 1 bar");
        var furnace = BuildingDatabase.Get("building.furnace");
        Assert.True(MachineRules.BurnSeconds(furnace, "item.wood") > 0 && MachineRules.BurnSeconds(furnace, "item.charcoal") > 0, "wood and charcoal burn in the furnace");
        Assert.True(MachineRules.BurnSeconds(furnace, VeinRules.Coal) > MachineRules.BurnSeconds(furnace, "item.charcoal"), "coal burns longer than charcoal");
        foreach (var def in BuildingDatabase.All.Where(d => MachineRules.BurnSeconds(d, "item.charcoal") > 0))
            Assert.True(MachineRules.BurnSeconds(def, VeinRules.Coal) > MachineRules.BurnSeconds(def, "item.charcoal"), $"{def.Id}: coal wherever charcoal burns");
        Assert.Equal("Lager", furnace.Category, "the furnace is in the category Lager");
        Assert.True(BuildingDatabase.Get(MineRules.Mine).Mine.Veins, "the mine digs veins");
        Assert.Equal(IronRules.Ore, VeinRules.ItemOf(VeinKind.Iron), "iron vein item");
        Assert.Equal(VeinRules.Coal, VeinRules.ItemOf(VeinKind.Coal), "coal vein item");
        Assert.Equal(null, VeinRules.ItemOf(VeinKind.None), "no vein item");
    }

    static void Field()
    {
        int n = 0, none = 0, iron = 0, coal = 0;
        double max = 0;
        bool seedDiffers = false;
        for (int i = -60; i <= 60; i++)
        for (int j = -60; j <= 60; j++)
        {
            double x = i * 37.3, z = j * 41.9;
            var v = VeinRules.At(Seed, x, z);
            Assert.True(v.Share >= 0 && v.Share <= VeinRules.MaxShare + 1e-12, $"share {v.Share} in range");
            Assert.True(Math.Abs(v.Share * 100 - Math.Round(v.Share * 100)) < 1e-9, "whole percent");
            Assert.True(v == VeinRules.At(Seed, x, z), "deterministic");
            Assert.True((v.Kind == VeinKind.None) == (v.Share == 0), "a share means a kind, no share means none");
            Assert.Equal(v.Kind == VeinKind.Iron ? v.Share : 0, IronRules.Share(Seed, x, z), "IronRules.Share is the iron part");
            n++;
            if (v.Kind == VeinKind.None) none++;
            else if (v.Kind == VeinKind.Iron) iron++;
            else coal++;
            max = Math.Max(max, v.Share);
            seedDiffers |= VeinRules.At(Seed + 1, x, z) != v;
        }
        Console.WriteLine($"  vein field (seed {Seed}): {none * 100 / n} % none, {iron * 100 / n} % iron, {coal * 100 / n} % coal, max {max:P0}");
        Assert.True(none > n / 2, "most places hold nothing");
        Assert.True(iron > n / 50 && coal > n / 50, "both kinds exist");
        Assert.True(Math.Abs(iron - coal) < (iron + coal) / 3, "iron and coal about as common");
        Assert.True(max >= 0.33, $"the richest veins reach about 35 % ({max:P0})");
        Assert.True(seedDiffers, "another world seed has other veins");
        Assert.Equal("Eisen: 18 %", IronRules.ShareText(0.18), "text");
        Assert.Equal("Eisen: 31 %", VeinRules.Text(VeinKind.Iron, 0.31), "iron text");
        Assert.Equal("Kohle: 24 %", VeinRules.Text(VeinKind.Coal, 0.24), "coal text");
        Assert.Equal("Kein Erz", VeinRules.Text(VeinKind.None, 0), "no ore text");
        Assert.True(VeinRules.MineText(VeinKind.Coal, 0.24).Contains("Kohle: 24 %"), "mine text");
        Assert.True(VeinRules.At(Seed, double.NaN, 0) == (VeinKind.None, 0), "no NaN");
    }

    // The user's wish: from ANY place both iron and coal (at least 10 %) lie within 50 m.
    static void Within50m()
    {
        var rnd = new Random(1234);
        int points = 0;
        for (int s = 0; s < 40; s++)
        {
            int seed = s == 0 ? Seed : rnd.Next();
            for (int p = 0; p < 25; p++)
            {
                double px = (rnd.NextDouble() * 2 - 1) * 20000, pz = (rnd.NextDouble() * 2 - 1) * 20000;
                double bestIron = 0, bestCoal = 0;
                for (int dx = -50; dx <= 50 && (bestIron < 0.1 || bestCoal < 0.1); dx++)
                for (int dz = -50; dz <= 50; dz++)
                {
                    if (dx * dx + dz * dz > 2500) continue;
                    var v = VeinRules.At(seed, px + dx, pz + dz);
                    if (v.Kind == VeinKind.Iron) bestIron = Math.Max(bestIron, v.Share);
                    else if (v.Kind == VeinKind.Coal) bestCoal = Math.Max(bestCoal, v.Share);
                }
                Assert.True(bestIron >= 0.1, $"seed {seed} at ({px:0},{pz:0}): iron >= 10 % within 50 m (best {bestIron:P0})");
                Assert.True(bestCoal >= 0.1, $"seed {seed} at ({px:0},{pz:0}): coal >= 10 % within 50 m (best {bestCoal:P0})");
                points++;
            }
        }
        Console.WriteLine($"  {points} random places on 40 seeds: iron and coal (>= 10 %) within 50 m everywhere");
    }

    static void Spread()
    {
        foreach (double s in new[] { 0.0, 0.05, 0.18, 0.2, 0.35 })
        {
            Assert.False(IronRules.IsVeinLoad(s, 0), $"{s}: first load is stone");
            int ore = 0;
            for (int k = 0; k < 200; k++)
            {
                if (IronRules.IsVeinLoad(s, k)) ore++;
                Assert.Equal((int)Math.Floor((k + 1) * s + 1e-9), ore, $"{s}: after {k + 1} loads");
            }
        }
        var mine = BuildingDatabase.Get(MineRules.Mine)?.Mine ?? new MineDef { Veins = true };
        Assert.Equal(IronRules.Ore, MineRules.WithVein(mine, (VeinKind.Iron, 0.2), 4, "item.stone"), "load 5 of 20 % iron is iron ore");
        Assert.Equal(VeinRules.Coal, MineRules.WithVein(mine, (VeinKind.Coal, 0.2), 4, "item.stone"), "load 5 of 20 % coal is coal");
        Assert.Equal("item.stone", MineRules.WithVein(mine, (VeinKind.Iron, 0.2), 3, "item.stone"), "load 4 of 20 % is stone");
        Assert.Equal("item.stone", MineRules.WithVein(mine, (VeinKind.None, 0), 4, "item.stone"), "no vein: stone");
        Assert.Equal("item.stone", MineRules.WithVein(new MineDef(), (VeinKind.Coal, 0.35), 2, "item.stone"), "a mine without veins: stone");
    }

    static (World W, Building Mine) MineWorld(int x, int z)
    {
        var w = Setup(x, z);
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = JobRules.MaxPriority, ["food"] = 0, ["build"] = 0, ["transport"] = 0 });
        var mine = w.A.Buildings.Add(new Building { Def = MineRules.Mine, X = x, Z = z, Team = Team });
        w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = x - 16, Z = z - 4, Team = Team });
        return (w, mine);
    }

    /// <summary>What a carrier does: everything out of the mine into the stockpile.</summary>
    static void EmptyMine(World w, Building mine)
    {
        while (w.A.ExtractFrom(mine, _ => true, 9999) is { Count: > 0 } s) w.A.VillageDeposit(Team, s.Item, s.Count);
    }

    static void MineOre()
    {
        foreach (var kind in new[] { VeinKind.Iron, VeinKind.Coal })
        {
            string item = VeinRules.ItemOf(kind), other = VeinRules.ItemOf(kind == VeinKind.Iron ? VeinKind.Coal : VeinKind.Iron);
            var (x, z, share) = FindSpot(0.2, 0.3, kind);
            var (w, mine) = MineWorld(x, z);
            Assert.True(w.A.MineVein(mine) == (kind, share), "the authority sees the same vein as the build menu");
            var f = mine.GetFootprint();
            for (int i = 0; i < 3; i++) w.A.SpawnWorker(Team, f.CenterX + i * 0.4, f.Z0 - 3.0);
            int cap = w.A.WorkerCarryCapacity(Team);
            const int loads = 15;
            Run(w, 900, () =>
            {
                w.A.DebugMineAdvance(mine.Id, 1000);
                if (w.Loads.Count < loads) EmptyMine(w, mine);
                return w.Loads.Count >= loads;
            });
            int n = w.Loads.Count;
            int ore = w.Loads.Count(i => i == item);
            Assert.True(n >= loads, $"{n} loads mined");
            int expect = (int)Math.Floor(n * share);
            Assert.True(Math.Abs(ore - expect) <= 1 && ore >= 1, $"{ore} of {n} loads are {item} at {share:P0} (about {expect})");
            Assert.True(w.Loads.All(i => i == item || i == MineRules.Stone), $"only stone and {item}");
            EmptyMine(w, mine);
            Assert.True(w.A.VillageCount(Team, item) >= ore * cap, $"{item} lies in the mine for the carriers ({w.A.VillageCount(Team, item)})");
            Assert.Equal(0, w.A.VillageCount(Team, other), $"a {kind} mine brings no {other}");
        }

        var (x0, z0, none) = FindSpot(0, 0);
        var (w0, mine0) = MineWorld(x0, z0);
        Assert.Equal(0.0, none, "spot without iron");
        var f0 = mine0.GetFootprint();
        for (int i = 0; i < 3; i++) w0.A.SpawnWorker(Team, f0.CenterX + i * 0.4, f0.Z0 - 3.0);
        Run(w0, 900, () =>
        {
            w0.A.DebugMineAdvance(mine0.Id, 1000);
            EmptyMine(w0, mine0);
            return w0.Loads.Count >= 9;
        });
        Assert.True(w0.Loads.Count >= 9 && w0.Loads.All(i => i == MineRules.Stone), $"off a vein only stone ({string.Join(",", w0.Loads.Distinct())})");
    }

    static void Smelting()
    {
        foreach (string fuel in new[] { "item.wood", "item.charcoal", VeinRules.Coal })
        {
            var w = Setup(10, 20);
            var b = w.A.Buildings.Add(new Building { Def = "building.furnace", X = 11, Z = 20, Owner = "p1" });
            Assert.Equal(4, w.A.InsertInto(b, IronRules.Ore, 4), "ore in");
            Assert.True(w.A.InsertInto(b, fuel, 2) == 2, $"{fuel} in");
            Assert.True(b.Machine.Fuel.Any(s => s.Item == fuel && s.Count > 0), $"{fuel} is the fuel");
            Run(w, 20);
            int bars = b.Machine.Output.Where(s => s.Item == IronRules.Bar).Sum(s => s.Count);
            Assert.Equal(2, bars, $"2 bars from 4 ore with {fuel}");
            Assert.Equal(0, b.Machine.Input.Where(s => s.Item == IronRules.Ore).Sum(s => s.Count), "ore used up");
            var got = w.A.ExtractFrom(b, s => s == IronRules.Bar, 10);
            Assert.True(got.Item == IronRules.Bar && got.Count == 2, "bars taken out");
        }
    }

    static void Costs()
    {
        LoadData();
        int industry = 0;
        foreach (var t in TechDatabase.All)
        {
            bool iron = t.Cost?.Any(c => c.Item == IronRules.Bar && c.Amount > 0) == true;
            if (t.Age == "age.industry")
            {
                industry++;
                Assert.True(iron, $"{t.Id} (Industrie) costs iron bars");
            }
            else if (t.Age != "age.craft") Assert.False(iron, $"{t.Id} ({t.Age}) costs no iron bars"); // 0.36: a few big Handwerk techs too
        }
        Assert.True(industry >= 6, $"{industry} Industrie research");
        foreach (var def in BuildingDatabase.All.Where(UpgradeRules.CanUpgrade))
        {
            Assert.False(UpgradeRules.Cost(def, 2).Any(c => c.Item == IronRules.Bar), $"{def.Id}: level 2 without iron");
            Assert.True(UpgradeRules.Cost(def, 3).Any(c => c.Item == IronRules.Bar && c.Amount >= 4), $"{def.Id}: level 3 with iron bars");
        }
        // Done research stays: an old save's research list is kept as it is, nothing is checked against the new costs.
        var state = new TechTeamData { Researched = new List<string> { "tech.warehouses", "tech.steam_power" } };
        Assert.True(state.Clone().Has("tech.warehouses") && state.Clone().Has("tech.steam_power"), "done Industrie research stays");
    }

    static void UpgradeNeedsBars()
    {
        var (w, mine) = MineWorld(0, 0);
        var def = BuildingDatabase.Get(MineRules.Mine);
        mine.Tier = 1; // level 2 done (as in an older save)
        foreach (var c in UpgradeRules.Cost(def, 3).Where(c => c.Item != IronRules.Bar)) w.A.Village.Add(Team, c.Item, c.Amount);
        Assert.False(w.A.StartUpgrade(NetConst.HostNetId, mine.Id), "refused without iron bars");
        Assert.True(w.Sink.Events.OfType<NoticeEvent>().Any(n => n.Text.Contains("Eisenbarren")), "the notice names the iron bars");
        int bars = UpgradeRules.IronBars(def, 3);
        w.A.Village.Add(Team, IronRules.Bar, bars + 2);
        Assert.True(w.A.StartUpgrade(NetConst.HostNetId, mine.Id), "started with iron bars");
        Assert.Equal(2, w.A.VillageCount(Team, IronRules.Bar), "bars taken from the stockpile");
        w.A.SupplyUpgradeNow(mine); // 0.36: reserved materials carried to the mine
        w.A.AddUpgradeWork(mine, 1000);
        Assert.Equal(3, UpgradeRules.Level(mine), "level 3");
    }

    // ---------------------------------------------------------------- 0.36

    static void Patches()
    {
        const int n = 400;
        var kinds = new VeinKind[n * n];
        int deposits = 0, sameRight = 0, pairs = 0, touch = 0;
        for (int j = 0; j < n; j++)
        for (int i = 0; i < n; i++)
        {
            var v = VeinRules.At(Seed, 3000 + i, -7000 + j);
            kinds[j * n + i] = v.Kind;
        }
        for (int j = 0; j < n; j++)
        for (int i = 0; i < n - 1; i++)
        {
            var k = kinds[j * n + i];
            if (k == VeinKind.None) continue;
            deposits++;
            pairs++;
            if (kinds[j * n + i + 1] == k) sameRight++;
            if (kinds[j * n + i + 1] != k && kinds[j * n + i + 1] != VeinKind.None) touch++;
        }
        // Connected patches (4-neighbours): their mean size; the 0.34 dots were at most ~110 m².
        var seen = new bool[n * n];
        int patches = 0, cells = 0, big = 0;
        var stack = new Stack<int>();
        for (int c = 0; c < n * n; c++)
        {
            if (seen[c] || kinds[c] == VeinKind.None) continue;
            patches++;
            int size = 0;
            stack.Push(c);
            seen[c] = true;
            while (stack.Count > 0)
            {
                int q = stack.Pop();
                size++;
                int qi = q % n, qj = q / n;
                foreach (var (di, dj) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    int ni = qi + di, nj = qj + dj;
                    if (ni < 0 || nj < 0 || ni >= n || nj >= n) continue;
                    int m = nj * n + ni;
                    if (seen[m] || kinds[m] != kinds[c]) continue;
                    seen[m] = true;
                    stack.Push(m);
                }
            }
            cells += size;
            if (size >= 400) big++;
        }
        double mean = (double)cells / Math.Max(1, patches);
        Console.WriteLine($"  {patches} patches on 400 × 400 m, mean {mean:0} m², {big} of 400 m² or more, smooth {sameRight * 100 / Math.Max(1, pairs)} %");
        Assert.True(sameRight > pairs * 0.85, "smooth: neighbouring metres mostly the same kind");
        Assert.True(touch * 200 < pairs, $"iron and coal patches hardly ever touch (a seam of bare rock between; {touch} of {pairs})");
        Assert.True(big >= 20, $"large patches ({big})");
        Assert.True(deposits > n * n / 4 && deposits < n * n * 6 / 10, $"a third to a half of the ground holds ore ({deposits * 100 / (n * n)} %)");
        // Repairs: rare (the noise itself keeps the promise almost everywhere).
        var rnd = new Random(7);
        int repaired = 0, groups = 0;
        for (int i = 0; i < 4000; i++)
        {
            groups++;
            if (VeinRules.RepairCount(rnd.Next(), rnd.Next(-30000, 30000), rnd.Next(-30000, 30000)) > 0) repaired++;
        }
        Console.WriteLine($"  repaired groups: {repaired} of {groups}");
        Assert.True(repaired < groups / 15, $"repairs rare ({repaired} of {groups})");
        // The old rule (kept for old mines) is still the 0.34 dots: deterministic, different from the patches.
        int differ = 0;
        for (int i = 0; i < 200; i++)
        {
            var o = VeinRules.Legacy034(Seed, i * 3.7, i * 1.3);
            Assert.True(o == VeinRules.Legacy034(Seed, i * 3.7, i * 1.3) && o.Share <= VeinRules.MaxShare, "legacy deterministic");
            if (o != VeinRules.At(Seed, i * 3.7, i * 1.3)) differ++;
        }
        Assert.True(differ > 20, "legacy differs from the patches");
    }

    static void StoredVein()
    {
        var w = Setup(10, -6);
        // A rock wall to the north (+Z beyond z = 4): a mine at (8, 0) with its back to it (rotation 0, portal to −Z).
        var def = BuildingDatabase.Get(MineRules.Mine);
        w.A.GroundAt = (x, z) => z <= def.SizeZ ? 2f : 2f + (float)Math.Min(6, (z - def.SizeZ) * 3); // 0.37: the wall right behind the 5×4 mine
        var inv = new Inventory(24);
        foreach (var c in def.Cost) inv.Add(c.Item, c.Amount * 3);
        w.A.AddPlayer(7, inv, 10, -4);
        w.A.Handle(7, new PlaceBuildingCommand(def.Id, 8, 0, 0));
        var mine = w.A.Buildings.All.FirstOrDefault(b => b.Def == def.Id);
        Assert.True(mine != null, "placed at the wall");
        var want = VeinRules.At(Seed, mine.GetFootprint().CenterX, mine.GetFootprint().CenterZ);
        Assert.True(mine.Ore == want.Kind && mine.OreShare == want.Share, $"vein fixed at placement ({mine.Ore} {mine.OreShare})");
        Assert.True(w.Sink.Events.OfType<BuildingUpsertEvent>().Any(e => e.Building.Id == mine.Id && e.Building.Ore == want.Kind && e.Building.OreShare == want.Share), "mirrored to clients");
        // A changed rule would not change it: the stored value counts.
        mine.Ore = VeinKind.Coal;
        mine.OreShare = 0.27;
        Assert.True(w.A.MineVein(mine) == (VeinKind.Coal, 0.27), "the stored vein counts");
        Assert.True(MineRules.Vein(def.Mine, Seed, mine, def) == (VeinKind.Coal, 0.27), "client side too");
        // On flat ground the placement is refused.
        w.A.Handle(7, new PlaceBuildingCommand(def.Id, 20, -20, 0));
        Assert.Equal(1, w.A.Buildings.All.Count(b => b.Def == def.Id), "flat ground: refused");
        // An older mine (no stored vein) keeps the 0.34 share once the world is loaded.
        var old = w.A.Buildings.Add(new Building { Def = def.Id, X = 40, Z = 0, Team = Team });
        var house = w.A.Buildings.Add(new Building { Def = VillageRules.House, X = 60, Z = 0, Team = Team });
        Assert.Equal(1, w.A.KeepOldMineVeins(), "one older mine");
        var of = old.GetFootprint();
        Assert.True((old.Ore.Value, old.OreShare) == VeinRules.Legacy034(Seed, of.CenterX, of.CenterZ), "the 0.34 share kept");
        Assert.True(house.Ore == null && mine.Ore == VeinKind.Coal, "others untouched");
        Assert.Equal(0, w.A.KeepOldMineVeins(), "only once");
        // Saved (sync = capture), loaded back, not written for other buildings.
        string dir = Program.NewTempFolder("vein_save"), cap = Program.NewTempFolder("vein_cap");
        w.A.Buildings.Save(dir);
        Assert.True(w.A.Buildings.CaptureSave(cap).Bytes.SequenceEqual(File.ReadAllBytes(Path.Combine(dir, BuildingStore.FileName))), "sync save = capture");
        var store = new BuildingStore();
        store.Load(dir);
        Assert.True(store.Get(mine.Id)?.Ore == VeinKind.Coal && store.Get(mine.Id)?.OreShare == 0.27, "saved and loaded");
        Assert.True(store.Get(old.Id)?.Ore == old.Ore && store.Get(old.Id)?.OreShare == old.OreShare, "old mine saved");
        Assert.False(System.Text.Json.JsonSerializer.Serialize(new Building { Def = VillageRules.House }).Contains("ore", StringComparison.OrdinalIgnoreCase), "not written for other buildings");
        Assert.True(mine.Clone().Ore == VeinKind.Coal && mine.Clone().OreShare == 0.27, "cloned");
    }
}
