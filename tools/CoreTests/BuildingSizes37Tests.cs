using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>
/// 0.37 (agent K) bigger buildings: the new sizes in data/buildings.json follow the rule (houses and stores 2×, former
/// 2×2 village buildings 3×3, bigger ones ~1.5×, fields/walls/gates/fences/towers/ramps unchanged), balance stays, the
/// models scale uniformly, and the one-time conversion of older worlds (GameAuthority.BuildingSizes.cs) leaves no overlap,
/// never moves walls, gates or fields, keeps rotation and level, moves units and piles out, and saves (sync = capture).
/// </summary>
public static class BuildingSizes37Tests
{
    public static void Register(Action<string, Action> add)
    {
        add("sizes37: data – houses and Lager 4×4, former 2×2 village buildings 3×3, big ones ~1.5×; fields, walls, gates, fences, towers, ramps unchanged; health and site crews from the 0.36 footprint; models scale uniformly", Data);
        add("sizes37: conversion of a packed 0.36 village – no overlaps, walls/gates/fields/fences stay, rotation kept, moved buildings near their old place, units and piles out of the new footprints", PackedVillage);
        add("sizes37: conversion at a cliff and the sea – a building that would reach onto the cliff or into the water moves on its own level; a mine keeps its back against the rock; trees in the new footprint are cleared", CliffAndWater);
        add("sizes37: after the conversion buildings, pads, units and piles save and load (sync = capture), and the result is the same in a second authority", SaveRoundTrip);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    sealed class FakeNodes : INodeLookup
    {
        public readonly Dictionary<ResourceId, NodeFacts> Map = new();
        public bool TryGet(ResourceId id, out NodeFacts facts) => Map.TryGetValue(id, out facts);
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) =>
            Map.Where(kv => Math.Sqrt((kv.Value.X - x) * (kv.Value.X - x) + (kv.Value.Z - z) * (kv.Value.Z - z)) <= radius + kv.Value.ReachRadius)
               .Select(kv => (kv.Key, kv.Value)).ToList();
    }

    sealed class Sink : IEventSink
    {
        public void Send(int netId, GameEvent e) { }
        public void Broadcast(GameEvent e) { }
    }

    static void LoadData() => BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));

    static GameAuthority NewAuthority(Func<double, double, float> ground, TerrainEditStore terrain, INodeLookup nodes = null) =>
        new(new WorldChanges(9), new PileStore(), nodes ?? new NoNodes())
        {
            Sink = new Sink(), GroundAt = ground, FarSimEnabled = false, Terrain = terrain, Village = new VillageStore(),
        };

    static void Data()
    {
        LoadData();
        (int, int) Size(string id) => (BuildingDatabase.Get(id).SizeX, BuildingDatabase.Get(id).SizeZ);
        Assert.Equal(0, BuildingDatabase.Warnings.Count, "warnings: " + string.Join("; ", BuildingDatabase.Warnings));
        Assert.Equal((4, 4), Size(VillageRules.House), "house 2× (4×4)");
        Assert.Equal((4, 4), Size(VillageRules.Storehouse), "Lager 2× (4×4)");
        Assert.Equal((6, 6), Size(VillageRules.TownCenter), "town centre 1.5× (6×6)");
        foreach (var (id, old) in BuildingSizeRules.OldSizes)
        {
            var def = BuildingDatabase.Get(id);
            Assert.True(def != null, $"{id} exists");
            double fx = def.SizeX / (double)old.X, fz = def.SizeZ / (double)old.Z;
            if (id == MineRules.Mine) Assert.Equal((5, 4), (def.SizeX, def.SizeZ), "mine 5×4: wider along the rock wall only (a 6×6 mine rarely fit a wall, MineRules.CliffFit)");
            else Assert.True(fx >= 1.3 && fx <= 2.0 && fz >= 1.3 && fz <= 2.0, $"{id}: {old.X}×{old.Z} -> {def.SizeX}×{def.SizeZ} grows 1.3..2×");
            if (old == (2, 2) && !BuildingSizeRules.OldSizes39.ContainsKey(id) && id != VillageRules.House && id != VillageRules.Storehouse) Assert.Equal((3, 3), (def.SizeX, def.SizeZ), $"{id}: former 2×2 -> 3×3");
            Assert.True(def.SizeX <= BuildRules.MaxSize && def.SizeZ <= BuildRules.MaxSize, $"{id} within MaxSize");
            // Balance: hit points and the construction crew from the 0.36 footprint.
            if (!(def.Health > 0)) Assert.Near(DefenseRules.BaseHealth + DefenseRules.HealthPerCell * old.X * old.Z, DefenseRules.MaxHealth(def), 1e-3, $"{id}: health as in 0.36");
            Assert.Equal(Math.Clamp((old.X * old.Z + 2) / 3, 2, 6), JobRules.SiteWorkers(def), $"{id}: site crew as in 0.36");
            // The model scales uniformly to the new footprint (house and Lager are drawn for 4×4).
            float s = BuildingSizeRules.ModelScale(def, def.Model ?? def.Id);
            bool redrawn = id == VillageRules.House || id == VillageRules.Storehouse || id == ForestryRules.WoodcutterHut; // 0.39: the hut too
            Assert.Near(redrawn ? 1.0 : Math.Min(fx, fz), s, 1e-4, $"{id}: model scale");
            Assert.True(def.Height >= 2f, $"{id}: height grew with it ({def.Height})");
        }
        // Unchanged: fields, pastures, walls, gates, fences, towers, ramps, platforms, stairs, player stations, decoration.
        var same = new Dictionary<string, (int, int)>
        {
            [FoodRules.Field] = (4, 4), ["building.pasture"] = (8, 8), ["building.palisade"] = (1, 1), ["building.wattle_fence"] = (1, 1),
            ["building.stone_wall"] = (1, 1), ["building.gate"] = (3, 1), ["building.stone_gate"] = (3, 1), ["building.watchtower"] = (2, 2),
            ["building.stone_tower"] = (2, 2), ["building.ramp"] = (2, 2), ["building.platform"] = (2, 2), ["building.stairs"] = (1, 4),
            ["building.workbench"] = (2, 1), ["building.chest"] = (1, 1), ["building.furnace"] = (2, 2), ["building.water_wheel"] = (2, 2),
            ["building.deco_fountain"] = (2, 2),
        };
        foreach (var (id, size) in same) Assert.Equal(size, Size(id), $"{id} unchanged");
        foreach (var id in same.Keys) Assert.Near(1.0, BuildingSizeRules.ModelScale(BuildingDatabase.Get(id), id), 1e-6, $"{id}: model not scaled");
        // A mod building using the house model at 2×2 gets the model at half size.
        Assert.Near(0.5, BuildingSizeRules.ModelScale(new BuildingDef { Id = "mod.hut", SizeX = 2, SizeZ = 2 }, "house"), 1e-6, "mod 2×2 with the house model");
        // Spiral: the spot itself first, then nearest first.
        var sp = BuildingSizeRules.Spiral(5, 7, 3);
        Assert.Equal((5, 7), sp[0], "spiral starts at the spot");
        Assert.True(sp.Zip(sp.Skip(1)).All(p => (p.First.X - 5) * (p.First.X - 5) + (p.First.Z - 7) * (p.First.Z - 7) <= (p.Second.X - 5) * (p.Second.X - 5) + (p.Second.Z - 7) * (p.Second.Z - 7)), "spiral nearest first");
        // Grown in place: around the old centre; the mine keeps its back edge.
        var house = new Building { Def = VillageRules.House, X = 10, Z = 10, Rotation = 0 };
        var g = BuildingSizeRules.GrownInPlace(house, BuildingDatabase.Get(VillageRules.House), (2, 2));
        Assert.Equal(new Footprint(9, 9, 4, 4), g, "house grows around its centre");
        var mine = new Building { Def = MineRules.Mine, X = 0, Z = 0, Rotation = 0 }; // portal to −Z, back at z = 4
        var gm = BuildingSizeRules.GrownInPlace(mine, BuildingDatabase.Get(MineRules.Mine), (4, 4));
        Assert.True(gm.Z1 == 4 && gm.X0 == -1 && gm.W == 5 && gm.D == 4, $"mine keeps its back edge ({gm})");
        string text = BuildingSizeRules.NoticeText(new BuildingSizeReport(12, 3, 0, 2, 1, 4, 5), "x_vor-groesse-037.zip");
        Assert.True(text.Contains("12 Gebäude") && text.Contains("3 Gebäude hatten") && text.Contains("x_vor-groesse-037.zip"), "notice text");
    }

    /// <summary>Every pair of buildings on the same level that conflict must not overlap.</summary>
    static void NoOverlap(GameAuthority a, string what)
    {
        var list = a.Buildings.All.ToList();
        for (int i = 0; i < list.Count; i++)
        for (int j = i + 1; j < list.Count; j++)
        {
            var di = BuildingDatabase.Get(list[i].Def);
            var dj = BuildingDatabase.Get(list[j].Def);
            if (!LevelRules.Conflicts(di, list[i].Level, dj, list[j].Level)) continue;
            Assert.False(list[i].GetFootprint(di).Overlaps(list[j].GetFootprint(dj)), $"{what}: {list[i].Def}#{list[i].Id} {list[i].GetFootprint(di)} overlaps {list[j].Def}#{list[j].Id} {list[j].GetFootprint(dj)}");
        }
    }

    /// <summary>A 0.36 village packed tight: town centre, two rows of houses 1 cell apart, a Lager, workshops, a field, a wall with a gate.</summary>
    static (GameAuthority A, List<Building> Fixed, List<Building> Grown, Unit U, ItemPile P) Packed()
    {
        LoadData();
        var terrain = new TerrainEditStore();
        var a = NewAuthority((x, z) => terrain.Apply(x, z, 3f), terrain);
        var grown = new List<Building>();
        var fix = new List<Building>();
        grown.Add(a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = 1 }));
        for (int i = 0; i < 6; i++)
        {
            grown.Add(a.Buildings.Add(new Building { Def = VillageRules.House, X = -8 + i * 3, Z = 7, Rotation = 2, Team = 1 }));
            grown.Add(a.Buildings.Add(new Building { Def = VillageRules.House, X = -8 + i * 3, Z = -5, Rotation = 0, Team = 1 }));
        }
        grown.Add(a.Buildings.Add(new Building { Def = VillageRules.Storehouse, X = 6, Z = 0, Rotation = 1, Team = 1 }));
        grown.Add(a.Buildings.Add(new Building { Def = "building.woodcutter_hut", X = 6, Z = 3, Team = 1 }));
        grown.Add(a.Buildings.Add(new Building { Def = "building.toolmaker", X = -4, Z = 0, Rotation = 3, Team = 1 }));
        grown.Add(a.Buildings.Add(new Building { Def = "building.barracks", X = 9, Z = 6, Team = 1, Construction = 3f })); // a site grows too
        fix.Add(a.Buildings.Add(new Building { Def = FoodRules.Field, X = -14, Z = 0, Team = 1 }));
        fix.Add(a.Buildings.Add(new Building { Def = "building.wattle_fence", X = -15, Z = -1, Team = 1 }));
        // A palisade line right behind the upper house row (z = 10) with a gate in it, and one along x = 12.
        for (int x = -10; x <= 12; x++)
        {
            if (x >= 0 && x <= 2) continue;
            fix.Add(a.Buildings.Add(new Building { Def = "building.palisade", X = x, Z = 10, Team = 1 }));
        }
        fix.Add(a.Buildings.Add(new Building { Def = "building.gate", X = 0, Z = 10, Team = 1 }));
        for (int z = -8; z < 10; z++) fix.Add(a.Buildings.Add(new Building { Def = "building.stone_wall", X = 12, Z = z, Team = 1 }));
        fix.Add(a.Buildings.Add(new Building { Def = "building.watchtower", X = 13, Z = 0, Team = 1 }));
        // A worker standing beside the Lager door (inside the new footprint) and a pile next to a house.
        var u = a.Units.Add(new Unit { Team = 1, X = 7.5, Z = 2.6 });
        var inside = a.Units.Add(new Unit { Team = 1, X = 1, Z = 1, Activity = UnitActivity.Inside });
        var p = a.Piles.Drop(-7.5, 9.5, new[] { new ItemStack("item.wood", 5) });
        return (a, fix, grown, u, p);
    }

    static void PackedVillage()
    {
        var (a, fix, grown, u, p) = Packed();
        var before = fix.ToDictionary(b => b.Id, b => (b.X, b.Z, b.Rotation));
        var rot = grown.ToDictionary(b => b.Id, b => b.Rotation);
        var oldCentre = grown.ToDictionary(b => b.Id, b =>
        {
            var f = BuildingSizeRules.OldFootprint(b, BuildingSizeRules.OldSizes[b.Def]);
            return (f.CenterX, f.CenterZ);
        });
        var r = a.ConvertBuildingSizes037();
        Console.WriteLine($"  packed: {r}");
        Assert.Equal(grown.Count, r.Grown, "every grown building converted");
        Assert.Equal(0, r.Unplaced, "every building found a free spot");
        Assert.True(r.Moved > 0 && r.Moved < grown.Count, $"some moved, others grew in place ({r.Moved})");
        NoOverlap(a, "packed");
        foreach (var b in fix) Assert.Equal(before[b.Id], (b.X, b.Z, b.Rotation), $"{b.Def}#{b.Id} unchanged");
        foreach (var b in grown)
        {
            Assert.Equal(rot[b.Id], b.Rotation, $"{b.Def}#{b.Id} keeps its rotation");
            var f = b.GetFootprint();
            double d = Math.Sqrt(Math.Pow(f.CenterX - oldCentre[b.Id].CenterX, 2) + Math.Pow(f.CenterZ - oldCentre[b.Id].CenterZ, 2));
            Assert.True(d <= BuildingSizeRules.MaxShift + 2, $"{b.Def}#{b.Id} stays near its old place ({d:0.0} m)");
        }
        var tc = grown[0];
        Assert.Equal((-1, -1), (tc.X, tc.Z), "the town centre grows in place around its centre");
        Assert.True(a.Buildings.Get(grown.Last().Id).Construction == 3f, "the site keeps its progress");
        Assert.False(a.Buildings.All.Any(b => b.Level == 0 && b.GetFootprint().DistanceTo(u.X, u.Z) < 0.01), $"the worker stands outside ({u.X:0.0}, {u.Z:0.0})");
        Assert.True(r.UnitsMoved >= 1, "the worker was moved");
        Assert.True(a.Units.All.Any(x => x.Activity == UnitActivity.Inside && x.X == 1 && x.Z == 1), "a worker inside a building stays inside");
        Assert.True(a.Piles.All.All(pl => !a.Buildings.All.Any(b => b.Level == 0 && b.GetFootprint().Contains(pl.X, pl.Z) && BuildingSizeRules.OldSizes.ContainsKey(b.Def))), "no pile inside a grown building");
        Assert.Equal(5, a.Piles.All.Sum(pl => pl.Items.Where(i => i.Item == "item.wood").Sum(i => i.Count)), "the wood is still there");
        // Entrances of the grown buildings are not covered (the strict pass found room for all of them here).
        foreach (var b in grown)
        {
            var def = BuildingDatabase.Get(b.Def);
            if (!EntranceRules.HasEntrance(def)) continue;
            foreach (var c in EntranceRules.CellsOf(b, def))
                Assert.False(a.Buildings.All.Any(o => o.Id != b.Id && o.Level == b.Level && o.GetFootprint().Contains(c.X + 0.5, c.Z + 0.5)), $"{b.Def}#{b.Id}: entrance {c} free");
        }
    }

    /// <summary>Flat 5 m between the sea (x &lt; −12) and a cliff rising to 12 m (z ≥ 12..14).</summary>
    static float Ground(double x, double z) => x < -12 ? -2f : z < 12 ? 5f : z > 14 ? 12f : 5f + (float)(z - 12) * 3.5f;

    static void CliffAndWater()
    {
        LoadData();
        var terrain = new TerrainEditStore();
        var nodes = new FakeNodes();
        var a = NewAuthority((x, z) => terrain.Apply(x, z, Ground(x, z)), terrain, nodes);
        // A house with its back 0 m from the cliff foot (0.36: 2×2 at z 10..12), one at the shore (x −12..−10).
        var cliffHouse = a.Buildings.Add(new Building { Def = VillageRules.House, X = 0, Z = 10, Team = 1 });
        var shoreHouse = a.Buildings.Add(new Building { Def = VillageRules.House, X = -12, Z = 0, Team = 1 });
        // A mine at the cliff, portal to −Z (back edge at z = 12) and a well beside it.
        var mine = a.Buildings.Add(new Building { Def = MineRules.Mine, X = 10, Z = 8, Rotation = 0, Team = 1 });
        // A tree right beside the shore house (in its new footprint, not in the old one).
        var tree = new ResourceId(ResourceKind.Tree, 77, 1);
        nodes.Map[tree] = new NodeFacts(ResourceDatabase.Get(ResourceDatabase.BroadleafTree), -9.4, 2.5, 5f, 3, 0f, 0.5f);
        float h0 = a.GroundAt(cliffHouse.X + 1, cliffHouse.Z + 1);
        var r = a.ConvertBuildingSizes037();
        Console.WriteLine($"  cliff/sea: {r}");
        NoOverlap(a, "cliff");
        Assert.Equal(0, r.Unplaced, "all placed");
        var cf = cliffHouse.GetFootprint();
        Assert.True(cf.Z1 <= 12, $"the cliff house moved off the cliff ({cf})");
        Assert.True(Math.Abs(a.GroundAt(cf.CenterX, cf.CenterZ) - h0) < 0.5, "… on its own level");
        var sf = shoreHouse.GetFootprint();
        Assert.True(sf.X0 >= -12 && sf.Cells().All(c => a.GroundAt(c.X + 0.5, c.Z + 0.5) > 0.1f), $"the shore house stays on land ({sf})");
        var mf = mine.GetFootprint();
        Assert.Equal(12, mf.Z1, "the mine keeps its back edge at the rock");
        Assert.Equal((5, 4), (mf.W, mf.D), "mine 5×4 (0.37)");
        Assert.True(MineRules.CliffFit(BuildingDatabase.Get(MineRules.Mine), mf, mine.Rotation, (x, z) => a.GroundAt(x, z), out _, out _), "the grown mine still fits the cliff");
        Assert.True(r.NodesCleared >= 1 && a.Changes.IsDepleted(tree), "the tree in the new footprint was cleared");
    }

    static void SaveRoundTrip()
    {
        var (a, _, _, _, _) = Packed();
        var r = a.ConvertBuildingSizes037();
        Assert.True(r.Grown > 0, "converted");
        string dir = Program.NewTempFolder("sizes_save"), cap = Program.NewTempFolder("sizes_cap");
        a.Buildings.Save(dir);
        Assert.True(a.Buildings.CaptureSave(cap).Content().SequenceEqual(File.ReadAllBytes(Path.Combine(dir, BuildingStore.FileName))), "buildings: sync save = capture");
        a.Units.Save(dir);
        Assert.True(a.Units.CaptureSave(cap).Content().SequenceEqual(File.ReadAllBytes(Path.Combine(dir, UnitStore.FileName))), "units: sync save = capture");
        a.Piles.Save(dir);
        Assert.True(a.Piles.CaptureSave(cap).Content().SequenceEqual(File.ReadAllBytes(Path.Combine(dir, PileStore.FileName))), "piles: sync save = capture");
        a.Terrain.Save(dir);
        Assert.True(a.Terrain.CaptureSave(cap).Content().SequenceEqual(File.ReadAllBytes(Path.Combine(dir, TerrainEditStore.FileName))), "terrain: sync save = capture");
        var back = new BuildingStore();
        back.Load(dir);
        Assert.Equal(null, back.LastError, "loads");
        foreach (var b in a.Buildings.All)
        {
            var c = back.Get(b.Id);
            Assert.True(c != null && c.X == b.X && c.Z == b.Z && c.Rotation == b.Rotation && c.Def == b.Def, $"{b.Def}#{b.Id} loaded at its new spot");
        }
        // The rule is deterministic: the same old village converts to the same result.
        var (a2, _, _, _, _) = Packed();
        a2.ConvertBuildingSizes037();
        foreach (var b in a.Buildings.All)
            Assert.True(a2.Buildings.All.Any(o => o.Def == b.Def && o.X == b.X && o.Z == b.Z && o.Rotation == b.Rotation), $"{b.Def}#{b.Id} same in a second run");
    }
}
