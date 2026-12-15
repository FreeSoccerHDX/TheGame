using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.42 (agent A, world and nature): no Reisigbündel, bushes give 0–2 wood; rain at 30 %; trees and rocks do not appear
/// or vanish when the ground is levelled; no tree hides a cave mouth; the spawn keep-away numbers.
/// </summary>
public static class World42Tests
{
    public static void Register(Action<string, Action> add)
    {
        add("world42: Reisigbündel gone (item, recipe, fuel); every bush gives 0–2 wood, deterministic", Bushes);
        add("world42: rain and thunderstorms come at 30 % of the old schedule", Rain);
        add("world42: levelling the ground neither plants nor removes trees and rocks (nature ignores player edits)", NatureIgnoresEdits);
        add("world42: no tree stands so close to a cave mouth that its crown hides it", MouthsInView);
        add("world42: spawn keep-away: clearance below 1 near buildings or heroes, 1 and more out of sight", Clearance);
    }

    static void Load()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        RecipeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "recipes.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        ResourceDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "resources.json")));
        CaveDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "caves.json")));
    }

    static void Bushes()
    {
        Load();
        Assert.True(ItemDatabase.Get("item.brushwood") == null && RecipeDatabase.Get("recipe.brushwood") == null, "no Reisigbündel item or recipe");
        Assert.False(PowerRules.IsFuel("item.brushwood"), "no generator fuel");
        Assert.False(BuildingDatabase.All.Any(b => b.Fuel?.Any(f => f.Item == "item.brushwood") == true), "no furnace fuel");
        Assert.False(ResourceDatabase.All.Any(r => r.PerUnit.Concat(r.OnDepleted).Any(d => d.Item == "item.brushwood")), "no drop");
        var bushes = ResourceDatabase.All.Where(TreeKinds.IsBush).ToList();
        Assert.True(bushes.Count >= 4, "four bushes");
        foreach (var def in bushes)
        {
            var seen = new HashSet<int>();
            int units = ResourceRules.MaxUnits(def, 1f);
            for (int n = 0; n < 300; n++)
            {
                var id = new ResourceId(ResourceKind.Tree, n, -n);
                int wood = 0;
                for (int step = 0; step < units; step++)
                    wood += ResourceRules.DropsFor(7, id, def, step, step == units - 1).Where(s => s.Item == "item.wood").Sum(s => s.Count);
                seen.Add(wood);
                var again = ResourceRules.DropsFor(7, id, def, units - 1, true);
                Assert.True(again.Sum(s => s.Item == "item.wood" ? s.Count : 0) == ResourceRules.DropsFor(7, id, def, units - 1, true).Sum(s => s.Item == "item.wood" ? s.Count : 0), "deterministic");
            }
            Assert.True(seen.SetEquals(new[] { 0, 1, 2 }), $"{def.Id}: 0, 1 or 2 wood ({string.Join(",", seen.OrderBy(v => v))})");
        }
    }

    static void Rain()
    {
        int wet = 0, n = 6000;
        for (int i = 0; i < n; i++)
            if (WeatherSchedule.StateOf(42, i) is WeatherKind.Rain or WeatherKind.Storm) wet++;
        double share = wet / (double)n;
        // The old spring plan: rain 16 % + storm 6 % = 22 %; now 30 % of it (6.6 %).
        Assert.True(share > 0.045 && share < 0.09, $"rain or storm in {share:P1} of the slots (want about 6.6 %)");
        Assert.Equal(30, WeatherSchedule.RainKeepPercent, "30 %");
    }

    static void NatureIgnoresEdits()
    {
        Load();
        var gen = new WorldGenerator(1234, 4096, 4096);
        // A wooded, uneven spot: the first forest tree cell with a slope around it.
        (double X, double Z)? at = null;
        for (long gz = -60; gz < 60 && at == null; gz += 3)
        for (long gx = -60; gx < 60 && at == null; gx += 3)
            if (Vegetation.TryPlant(gen, gx, gz, out var p) && gen.SlopeAt(p.X, p.Z, 6) > 0.03f) at = (p.X, p.Z);
        Assert.True(at != null, "a wooded slope");
        var (cx, cz) = at.Value;
        List<(long, long, bool, bool)> Snapshot()
        {
            var list = new List<(long, long, bool, bool)>();
            for (long gz = (long)Math.Floor((cz - 30) / Vegetation.TreeGrid); gz <= (long)Math.Floor((cz + 30) / Vegetation.TreeGrid); gz++)
            for (long gx = (long)Math.Floor((cx - 30) / Vegetation.TreeGrid); gx <= (long)Math.Floor((cx + 30) / Vegetation.TreeGrid); gx++)
                list.Add((gx, gz, Vegetation.TryPlant(gen, gx, gz, out _), Vegetation.TryRock(gen, gx, gz, out _)));
            return list;
        }
        var before = Snapshot();
        var store = new TerrainEditStore();
        float h = gen.Height(cx, cz) - 1.5f;
        store.Upsert(new TerrainEdit { Id = 1, Kind = PadRules.Kind, X0 = Math.Floor(cx) - 14, Z0 = Math.Floor(cz) - 14, X1 = Math.Floor(cx) + 14, Z1 = Math.Floor(cz) + 14, H0 = h, H1 = h, Width = LevelToolRules.Blend, Done = true });
        gen.Edits = store;
        Assert.True(Math.Abs(gen.Height(cx, cz) - h) < 0.05f, "the pad applies");
        var after = Snapshot();
        gen.Edits = null;
        int differ = before.Zip(after).Count(t => t.First != t.Second);
        Assert.Equal(0, differ, $"same trees and rocks after levelling ({before.Count} cells)");
    }

    static void MouthsInView()
    {
        Load();
        foreach (int seed in new[] { 4242, 77 })
        {
            var gen = new WorldGenerator(seed, 4096, 4096);
            foreach (var s in gen.Caves.Open)
            {
                double reach = CaveWorld.TreeClear + CaveWorld.BehindExtra + 6;
                for (long gz = (long)Math.Floor((s.EntranceZ - reach) / Vegetation.TreeGrid); gz <= (long)Math.Floor((s.EntranceZ + reach) / Vegetation.TreeGrid); gz++)
                for (long gx = (long)Math.Floor((s.EntranceX - reach) / Vegetation.TreeGrid); gx <= (long)Math.Floor((s.EntranceX + reach) / Vegetation.TreeGrid); gx++)
                {
                    if (!Vegetation.TryPlant(gen, gx, gz, out var p)) continue;
                    var info = TreeKinds.Of(p.Kind);
                    double d = Math.Sqrt((p.X - s.EntranceX) * (p.X - s.EntranceX) + (p.Z - s.EntranceZ) * (p.Z - s.EntranceZ));
                    if (info.Bush) Assert.True(d > 6.4, $"seed {seed} cave {s.Id}: no bush on the pad ({d:0.0} m)");
                    else Assert.True(d >= CaveWorld.TreeClear + 2 * info.CrownRadius - 0.01, $"seed {seed} cave {s.Id}: {p.Kind} {d:0.0} m from the mouth");
                }
                Assert.True(Math.Abs(gen.Height(s.EntranceX, s.EntranceZ) - s.EntranceHeight) < 0.3f, $"seed {seed} cave {s.Id}: the mouth lies on its ground level");
            }
        }
    }

    static void Clearance()
    {
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        Assert.True(SpawnSafety.Clearance(SpawnSafety.BuildingKeep - 1, 1000) < 1, "too close to a building");
        Assert.True(SpawnSafety.Clearance(1000, SpawnSafety.PlayerKeep - 1) < 1, "too close to a hero");
        Assert.True(SpawnSafety.Clearance(SpawnSafety.BuildingKeep, SpawnSafety.PlayerKeep) >= 1, "far enough");
        Assert.True(SpawnSafety.PlayerKeep >= 100 && SpawnSafety.BuildingKeep >= 80, "out of sight");
        Assert.True(EnemyDatabase.Spawn.MinDistance >= SpawnSafety.PlayerKeep, "wolves appear beyond the keep-away of heroes");
    }
}
