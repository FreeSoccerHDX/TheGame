using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.CoreTests;

public static class ResourceTests
{
    public static void Register(Action<string, Action> add)
    {
        add("resources: ResourceId text round trip and regions", ResourceIds);
        add("resources: MaxUnits from decoration scale", MaxUnits);
        add("resources: drop rolls deterministic per (seed, id, step)", DeterministicDrops);
        add("resources: drop amounts and chances match the data", DropStatistics);
        add("resources: RollDrops merges same items", RollDropsMerges);
        add("resources: 0.52.1 workers find fewer apples than the hero", WorkerChance);
        add("resources: regen rate deterministic per seed, differs across seeds", RegenRates);
    }

    static void WorkerChance()
    {
        var tree = ResourceDatabase.All.First(d => d.OnDepleted.Any(o => o.Item == FoodRules.Apple));
        int Trees(bool worker) => Enumerable.Range(0, 5000).Count(i => GameAuthority.StrikeDrops(7, new ResourceId(ResourceKind.Tree, i, 3), tree, 10, 1, 1, true, worker)
            .Any(s => s.Item == FoodRules.Apple));
        int hero = Trees(false), workers = Trees(true);
        Assert.True(hero is > 1850 and < 2150, $"hero: 40 % of the trees ({hero} of 5000)");
        Assert.True(workers is > 1450 and < 1750, $"workers: a fifth less, 32 % ({workers} of 5000)");
    }

    static void ResourceIds()
    {
        var t = new ResourceId(ResourceKind.Tree, 12, -7);
        Assert.Equal("T:12,-7", t.ToString(), "tree text");
        Assert.True(ResourceId.TryParse("T:12,-7", out var t2) && t2 == t, "tree parse");
        var r = new ResourceId(ResourceKind.Rock, -3, 4);
        Assert.Equal("R:-3,4", r.ToString(), "rock text");
        Assert.True(ResourceId.TryParse(" R:-3, 4 ", out var r2) && r2 == r, "rock parse with spaces");
        var huge = new ResourceId(ResourceKind.Rock, long.MinValue / 16, long.MaxValue / 16);
        Assert.True(ResourceId.TryParse(huge.ToString(), out var h2) && h2 == huge, "large coordinates");
        foreach (var bad in new[] { null, "", "X:1,2", "T:1", "T:,2", "T:a,b", "T1,2", "T:1,2,3", "T:1.5,2" })
            Assert.False(ResourceId.TryParse(bad, out _), $"'{bad}' is invalid");

        // Regions are 512 m: trees on a 4 m grid, rocks on an 8 m grid.
        Assert.Equal(-1L, new ResourceId(ResourceKind.Tree, -1, 0).RegionX, "tree -1 → region -1");
        Assert.Equal(0L, new ResourceId(ResourceKind.Tree, 127, 0).RegionX, "tree 127 (508 m) → region 0");
        Assert.Equal(1L, new ResourceId(ResourceKind.Tree, 128, 0).RegionX, "tree 128 (512 m) → region 1");
        Assert.Equal(-1L, new ResourceId(ResourceKind.Tree, 0, -128).RegionZ, "tree z -128 → region -1");
        Assert.Equal(-2L, new ResourceId(ResourceKind.Tree, 0, -129).RegionZ, "tree z -129 → region -2");
        Assert.Equal(1L, new ResourceId(ResourceKind.Rock, 64, 0).RegionX, "rock 64 (512 m) → region 1");
        Assert.Equal(-1L, new ResourceId(ResourceKind.Rock, -64, 0).RegionX, "rock -64 → region -1");
    }

    static void MaxUnits()
    {
        var bl = ResourceDatabase.Get(ResourceDatabase.BroadleafTree);
        var rock = ResourceDatabase.Get(ResourceDatabase.Rock);
        Assert.Equal(4, ResourceRules.MaxUnits(bl, 0.7f), "tree scale 0.7 → round(3.8)");
        Assert.Equal(5, ResourceRules.MaxUnits(bl, 1.0f), "tree scale 1.0 → 5");
        Assert.Equal(6, ResourceRules.MaxUnits(bl, 1.3f), "tree scale 1.3 → round(6.2)");
        Assert.Equal(3, ResourceRules.MaxUnits(rock, 0.35f), "rock scale 0.35 → round(3.1)");
        Assert.Equal(17, ResourceRules.MaxUnits(rock, 2.65f), "rock scale 2.65 → round(16.9)");
        Assert.Equal(1, ResourceRules.MaxUnits(rock, 0f), "scale 0 → base 1");
        Assert.Equal(1, ResourceRules.MaxUnits(rock, -3f), "never below 1");
        Assert.Equal(1, ResourceRules.MaxUnits(null, 1f), "null def → 1");
        Assert.Equal(3, ResourceRules.MaxUnits(new ResourceDef { UnitsBase = 2.5f, UnitsPerScale = 0f }, 1f), "midpoint rounds away from zero");
        Assert.Equal(1, ResourceRules.MaxUnits(new ResourceDef { UnitsBase = 0f, UnitsPerScale = 0f }, 1f), "zero units → 1");
    }

    static void DeterministicDrops()
    {
        var rock = ResourceDatabase.Get(ResourceDatabase.Rock);
        var id = new ResourceId(ResourceKind.Rock, 17, -4);

        var a = ResourceRules.RngFor(1234, id, 5);
        var b = ResourceRules.RngFor(1234, id, 5);
        for (int i = 0; i < 20; i++) Assert.Equal(a.Next(), b.Next(), $"same sequence #{i}");

        int differentStep = 0, differentSeed = 0, differentNode = 0;
        for (int step = 0; step < 200; step++)
        {
            var d1 = ResourceRules.DropsFor(1234, id, rock, step, step % 7 == 0);
            var d2 = ResourceRules.DropsFor(1234, id, rock, step, step % 7 == 0);
            Assert.True(d1.SequenceEqual(d2), $"step {step}: identical drops for identical inputs");
            if (First(1234, id, step) != First(1234, id, step + 1)) differentStep++;
            if (First(1234, id, step) != First(1235, id, step)) differentSeed++;
            if (First(1234, id, step) != First(1234, new ResourceId(ResourceKind.Rock, 18, -4), step)) differentNode++;
        }
        Assert.True(differentStep > 150, $"steps give different sequences ({differentStep}/200)");
        Assert.True(differentSeed > 150, $"seeds give different sequences ({differentSeed}/200)");
        Assert.True(differentNode > 150, $"nodes give different sequences ({differentNode}/200)");

        var tree = new ResourceId(ResourceKind.Tree, 17, -4);
        Assert.True(Enumerable.Range(0, 50).Count(s => First(9, tree, s) != First(9, new ResourceId(ResourceKind.Rock, 17, -4), s)) > 40,
            "tree and rock of the same cell use different sequences");
    }

    static int First(int seed, ResourceId id, int step) => ResourceRules.RngFor(seed, id, step).Next();

    static void DropStatistics()
    {
        var bl = ResourceDatabase.Get(ResourceDatabase.BroadleafTree);
        var co = ResourceDatabase.Get(ResourceDatabase.ConiferTree);
        var rock = ResourceDatabase.Get(ResourceDatabase.Rock);
        const int n = 4000;
        int flint = 0, saplingB = 0, saplingC = 0, resin = 0;
        long wood = 0;
        for (int step = 0; step < n; step++)
        {
            var id = new ResourceId(ResourceKind.Rock, step, 3);
            var unit = ResourceRules.DropsFor(77, id, rock, step, false);
            int stone = Count(unit, "item.stone");
            Assert.True(stone is >= 1 and <= 2, $"rock unit gives 1–2 stone (got {stone})");
            int f = Count(unit, "item.flint");
            Assert.True(f is 0 or 1, "flint 0 or 1");
            flint += f;

            var treeId = new ResourceId(ResourceKind.Tree, step, 3);
            var felled = ResourceRules.DropsFor(77, treeId, bl, step, true);
            int w = Count(felled, "item.wood");
            Assert.True(w is >= 1 and <= 2, "tree unit gives 1–2 wood");
            wood += w;
            int sticks = Count(felled, "item.sticks");
            Assert.True(sticks is >= 2 and <= 4, $"broadleaf gives 2–4 sticks when felled (got {sticks})");
            saplingB += Count(felled, "item.sapling_broadleaf");

            var coFelled = ResourceRules.DropsFor(77, treeId, co, step, true);
            int cs = Count(coFelled, "item.sticks");
            Assert.True(cs is >= 1 and <= 3, "conifer gives 1–3 sticks");
            int r = Count(coFelled, "item.resin");
            Assert.True(r is 0 or 1 or 2, "resin 0–2");
            if (r > 0) resin++;
            saplingC += Count(coFelled, "item.sapling_conifer");

            var notFelled = ResourceRules.DropsFor(77, treeId, bl, step, false);
            Assert.Equal(0, Count(notFelled, "item.sticks"), "no sticks before the tree falls");
        }
        Assert.Near(0.12, flint / (double)n, 0.02, "flint chance");
        Assert.Near(1.0, saplingB / (double)n, 0.03, "broadleaf sapling chance (0.34: always one)");
        Assert.Near(1.0, saplingC / (double)n, 0.03, "conifer sapling chance (0.34: always one)");
        Assert.Near(0.5, resin / (double)n, 0.03, "resin chance");
        Assert.Near(1.5, wood / (double)n, 0.05, "average wood per unit");
    }

    static int Count(List<ItemStack> list, string item) => list.Where(s => s.Item == item).Sum(s => s.Count);

    static void RollDropsMerges()
    {
        var drops = new List<DropDef>
        {
            new() { Item = "item.stone", Min = 1, Max = 1 },
            new() { Item = "item.flint", Min = 2, Max = 2, Chance = 0f },
            new() { Item = "item.stone", Min = 2, Max = 2 },
            new() { Item = "item.wood", Min = 0, Max = 0 },
        };
        var into = new List<ItemStack> { new("item.stone", 10) };
        ResourceRules.RollDrops(drops, new Random(1), into);
        Assert.Equal(1, into.Count, "one merged entry, chance 0 and count 0 dropped");
        Assert.Equal(new ItemStack("item.stone", 13), into[0], "merged into the existing entry");
        ResourceRules.RollDrops(null, new Random(1), into);
        Assert.Equal(1, into.Count, "null drops ignored");
    }

    static void RegenRates()
    {
        var rock = ResourceDatabase.Get(ResourceDatabase.Rock);
        var tree = ResourceDatabase.Get(ResourceDatabase.BroadleafTree);
        var values = new HashSet<float>();
        int differentAcrossSeeds = 0;
        for (int i = 0; i < 200; i++)
        {
            var id = new ResourceId(ResourceKind.Rock, i * 3 - 100, 50 - i);
            float r = ResourceRules.RegenPerHour(42, id, rock, 1f);
            Assert.Equal(r, ResourceRules.RegenPerHour(42, id, rock, 1f), "same seed → same rate");
            Assert.True(r >= 0.5f && r <= 2.0f, $"rate {r} within 0.5–2.0");
            double t = SplitMix64.Unit(SplitMix64.Hash(42, id.GX, id.GZ, 31 + (int)id.Kind), 0);
            Assert.Near(0.5 + 1.5 * t, r, 1e-5, "rate follows the documented hash");
            Assert.Near(2 * r, ResourceRules.RegenPerHour(42, id, rock, 2f), 1e-5, "multiplier scales the rate");
            values.Add(r);
            if (ResourceRules.RegenPerHour(43, id, rock, 1f) != r) differentAcrossSeeds++;
            Assert.Equal(0f, ResourceRules.RegenPerHour(42, new ResourceId(ResourceKind.Tree, id.GX, id.GZ), tree, 1f), "trees never regrow");
        }
        Assert.True(values.Count > 150, $"rates vary between nodes ({values.Count} distinct)");
        Assert.True(differentAcrossSeeds > 190, $"rates differ across seeds ({differentAcrossSeeds}/200)");
        Assert.Equal(0f, ResourceRules.RegenPerHour(42, default, null, 1f), "null def → 0");
        Assert.Equal(0f, ResourceRules.RegenPerHour(42, default, rock, 0f), "multiplier 0 → 0");

        var wc = new WorldChanges(42) { RegenMultiplier = 2f };
        var some = new ResourceId(ResourceKind.Rock, 5, 5);
        Assert.Equal(ResourceRules.RegenPerHour(42, some, rock, 2f), wc.RegenPerHour(some, rock), "WorldChanges.RegenPerHour uses seed and multiplier");
    }
}
