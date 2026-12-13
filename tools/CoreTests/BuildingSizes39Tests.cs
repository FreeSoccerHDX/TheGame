using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>
/// 0.39: Kriegsakademie 6×6 and Holzfällerhütte 4×4 (data, balance, one-time conversion of 0.37/0.38 worlds and of older
/// ones), every building's wood price doubled, refunds give back what was paid.
/// </summary>
public static class BuildingSizes39Tests
{
    const int Me = 1, Team = 1;
    const string Wood = "item.wood", Hut = ForestryRules.WoodcutterHut, Academy = WarAcademyRules.WarAcademy;

    public static void Register(Action<string, Action> add)
    {
        add("sizes39: data – Kriegsakademie 6×6, Holzfällerhütte 4×4 (balance, model scale, entrance cells); forester and Werkzeugmacher in Produktion; wood doubled everywhere, build times kept", Data);
        add("sizes39: a 0.38 world – only the two types grow, around their centre; a blocked one moves, never into walls or a mine's rock; paths under a building go back to the store; other buildings keep their place", From38);
        add("sizes39: a 0.36 world – huts go from 2×2 to 4×4 in one step together with the 0.37 sizes", From36);
        add("sizes39: no room – the building stays at its old centre and is reported (the 0.37 fallback)", NoRoom);
        add("sizes39: refunds – new buildings give the doubled wood back, buildings and sites from before 0.39 the old amount (inventory, store, replaced walls); saved, cloned, sent", Refunds);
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
        public void Send(int netId, GameEvent e) { }
        public void Broadcast(GameEvent e) { }
    }

    static void Load()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
    }

    static GameAuthority NewAuthority(Func<double, double, float> ground = null)
    {
        Load();
        var terrain = new TerrainEditStore();
        ground ??= (_, _) => 3f;
        return new GameAuthority(new WorldChanges(9) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = new Sink(), GroundAt = (x, z) => terrain.Apply(x, z, ground(x, z)), FarSimEnabled = false, Terrain = terrain, Village = new VillageStore(),
        };
    }

    static Building Put(GameAuthority a, string def, int x, int z, int rot = 0) => a.Buildings.Add(new Building { Def = def, X = x, Z = z, Rotation = rot, Team = Team });

    static void Data()
    {
        Load();
        var academy = BuildingDatabase.Get(Academy);
        var hut = BuildingDatabase.Get(Hut);
        Assert.Equal((6, 6), (academy.SizeX, academy.SizeZ), "Kriegsakademie 6×6");
        Assert.Equal((4, 4), (hut.SizeX, hut.SizeZ), "Holzfällerhütte 4×4");
        foreach (var def in new[] { academy, hut }) Assert.Near(1, BuildingSizeRules.ModelScale(def, def.Id), 1e-6, $"{def.Id}: drawn for its size");
        Assert.Equal(9, BuildingSizeRules.BalanceCells(academy), "site crew of the academy as before");
        Assert.Near(600, DefenseRules.MaxHealth(academy), 1e-3, "health of the academy as before");
        Assert.Equal(4, BuildingSizeRules.BalanceCells(hut), "the hut as in 0.36");
        Assert.True(EntranceRules.Cells(Footprint.Of(hut, 0, 0, 1), 1).SequenceEqual(new[] { (4, 1), (4, 2) }), "door cells of a turned hut");
        foreach (var id in new[] { FoodRules.Forester, ToolMakingRules.Toolmaker })
        {
            Assert.Equal("Produktion", BuildingDatabase.Get(id).Category, $"{id}: tab");
            Assert.True(VillageRules.TestVillageBuilding(BuildingDatabase.Get(id)), $"{id}: still a village building for the scripted runs");
        }
        // The prices: twice the wood, nothing else; the old amounts are known for the refunds.
        foreach (var (id, old) in BuildPriceRules.OldWood)
            Assert.Equal(2 * old, BuildingDatabase.Get(id)?.Cost.Where(c => c.Item == Wood).Sum(c => c.Amount) ?? -1, $"{id}: wood doubled");
        var house = BuildingDatabase.Get(VillageRules.House);
        Assert.Equal(30, house.Cost.Single().Amount, "a house costs 30 wood");
        Assert.Equal(20, BuildingDatabase.Get("building.school").Cost.Single(c => c.Item == "item.planks").Amount, "planks stay");
        Assert.Equal(70, academy.Cost.Single(c => c.Item == "item.stone").Amount, "stone stays");
        Assert.Near(6, VillageRules.BuildSeconds(BuildingDatabase.Get("building.campfire")), 1e-3, "campfire: build time as before");
        Assert.Equal(20, UpgradeRules.Cost(BuildingDatabase.Get(FoodRules.Forester), 2).Single(c => c.Item == Wood).Amount, "upgrades keep their price");
        foreach (var id in new[] { Academy, VillageRules.Well, "building.portal" })
            Assert.Equal(Foundations.Style.Stone, Foundations.StyleOf(BuildingDatabase.Get(id)), $"{id} keeps its stone plinth");
    }

    static void NoOverlap(GameAuthority a)
    {
        var list = a.Buildings.All.ToList();
        for (int i = 0; i < list.Count; i++)
            for (int j = i + 1; j < list.Count; j++)
                Assert.False(list[i].GetFootprint().Overlaps(list[j].GetFootprint()), $"{list[i].Def} {list[i].GetFootprint()} overlaps {list[j].Def} {list[j].GetFootprint()}");
    }

    static void From38()
    {
        var a = NewAuthority();
        var house = Put(a, VillageRules.House, -10, 0);
        var academy = Put(a, Academy, 0, 0); // free: grows in place, 3×3 -> 6×6
        var hut = Put(a, Hut, 20, 0, 2); // walls on both sides: must move
        var walls = new[] { Put(a, "building.stone_wall", 19, 1), Put(a, "building.stone_wall", 23, 1) };
        var free = Put(a, Hut, 40, 0);
        foreach (int x in new[] { -1, 0, 1 }) Put(a, WayRules.Path, x, -1); // a path at the academy's door, inside the new footprint
        var far = Put(a, WayRules.Path, 1, -8);
        int stone = a.VillageCount(Team, "item.stone");
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -30, Z = -30, Team = Team }); // gives the store its capacity
        var unit = a.Units.Add(new Unit { Team = Team, X = 3.5, Z = 1.5 });
        var r = a.ConvertBuildingSizes(BuildingSizeRules.Version037);
        Assert.Equal(3, r.Grown, $"only the academy and the huts ({r})");
        Assert.True(r.Moved == 1 && r.Unplaced == 0, $"the hut between the walls moved ({r})");
        NoOverlap(a);
        Assert.Equal((-10, 0), (house.X, house.Z), "the house stays");
        Assert.True(walls[0].X == 19 && walls[1].X == 23, "walls stay");
        Assert.Equal(new Footprint(-2, -2, 6, 6), academy.GetFootprint(), "the academy grows around its old centre");
        Assert.Equal(new Footprint(39, -1, 4, 4), free.GetFootprint(), "the free hut too (odd growth towards −X/−Z)");
        Assert.True(hut.Rotation == 2 && hut.GetFootprint().DistanceTo(21.5, 1.5) < 12, $"the moved hut stays near ({hut.GetFootprint()})");
        Assert.Equal(1, a.Buildings.All.Count(b => b.Def == WayRules.Path), "the three path cells under the academy are gone");
        Assert.True(a.Buildings.Get(far.Id) != null && a.VillageCount(Team, "item.stone") == stone + 3, "their stone is back in the store");
        Assert.True(r.UnitsMoved == 1 && academy.GetFootprint().DistanceTo(unit.X, unit.Z) > 0.1, "the worker steps out");

        // Next to a mine: the rock behind it is solid.
        Func<double, double, float> cliff = (_, z) => z < 12 ? 5f : z > 14 ? 12f : 5f + (float)(z - 12) * 3.5f;
        var m = NewAuthority(cliff);
        var mine = Put(m, MineRules.Mine, 10, 8);
        var beside = Put(m, Hut, 15, 9);
        m.ConvertBuildingSizes(BuildingSizeRules.Version037);
        NoOverlap(m);
        Assert.False(MineBodyRules.BlocksPlacement(mine, BuildingDatabase.Get(mine.Def), BuildingDatabase.Get(Hut), beside.GetFootprint(), beside.Rotation, m.GroundAt), "not in the mine's rock");
    }

    static void From36()
    {
        var a = NewAuthority();
        var hut = Put(a, Hut, 0, 0); // 2×2 in 0.36
        var house = Put(a, VillageRules.House, 10, 0);
        var r = a.ConvertBuildingSizes(0);
        Assert.Equal(2, r.Grown, "both");
        Assert.Equal(new Footprint(-1, -1, 4, 4), hut.GetFootprint(), "hut 2×2 -> 4×4 around its centre");
        Assert.Equal(new Footprint(9, -1, 4, 4), house.GetFootprint(), "house 2×2 -> 4×4");
        // The rule knows what is left to do by the world's version.
        var def = BuildingDatabase.Get(Hut);
        Assert.True(BuildingSizeRules.Grew(hut, def, out var old) && old == (2, 2), "before 0.37: 2×2");
        Assert.True(BuildingSizeRules.Grew(hut, def, out old, BuildingSizeRules.Version037) && old == (3, 3), "0.37/0.38: 3×3");
        Assert.False(BuildingSizeRules.Grew(hut, def, out _, BuildingSizeRules.Version), "0.39: nothing to do");
        Assert.False(BuildingSizeRules.Grew(house, BuildingDatabase.Get(house.Def), out _, BuildingSizeRules.Version037), "a 0.37 house is done");
        Assert.Equal(0, a.ConvertBuildingSizes(BuildingSizeRules.Version).Grown, "a second conversion changes nothing");
        string text = BuildingSizeRules.Section(new BuildingSizeReport(2, 1, 0, 0, 0, 0, 0), "x.zip", BuildingSizeRules.Version037) is var s ? s.Title + s.Summary + string.Join(" ", s.Details) : "";
        Assert.True(text.Contains("0.39") && text.Contains("6×6") && text.Contains("4×4") && !text.Contains("Häuser"), "notice of a 0.38 world: " + text);
    }

    static void NoRoom()
    {
        var a = NewAuthority((x, z) => Math.Abs(x - 1.5) < 2.2 && Math.Abs(z - 1.5) < 2.2 ? 3f : -2f); // a tiny island
        var academy = Put(a, Academy, 0, 0);
        var r = a.ConvertBuildingSizes(BuildingSizeRules.Version037);
        Assert.True(r.Unplaced == 1 && r.Grown == 1, $"reported ({r})");
        Assert.Equal(new Footprint(-2, -2, 6, 6), academy.GetFootprint(), "around its old centre");
    }

    static void Refunds()
    {
        var a = NewAuthority();
        var inv = new Inventory(24);
        a.AddPlayer(Me, inv, 0, 0);
        Put(a, VillageRules.TownCenter, -20, -20);
        int WoodIn() => a.VillageCount(Team, Wood);
        // Finished buildings: into the inventory.
        var now = Put(a, VillageRules.House, 2, 2);
        a.Handle(Me, new RemoveBuildingCommand(now.Id));
        Assert.Equal(30, inv.Count(Wood), "built in 0.39: 30 wood back");
        var before = Put(a, VillageRules.House, 2, 2);
        Assert.Equal(2, BuildPriceRules.MarkOldPrices(a.Buildings.All), "old world: town centre and house marked");
        Assert.Equal(0, BuildPriceRules.MarkOldPrices(a.Buildings.All), "once");
        Assert.True(before.Clone().OldPrice, "clone (snapshot, events)");
        string dir = Program.NewTempFolder("oldprice");
        a.Buildings.Save(dir);
        var back = new BuildingStore();
        back.Load(dir);
        Assert.True(back.Get(before.Id).OldPrice, "saved");
        Assert.False(System.Text.Json.JsonSerializer.Serialize(new Building()).Contains("OldPrice"), "not written for new buildings");
        a.Handle(Me, new RemoveBuildingCommand(before.Id));
        Assert.Equal(30 + 15, inv.Count(Wood), "built before 0.39: the 15 wood that were paid");
        // Sites: into the store.
        var site = a.Buildings.Add(new Building { Def = VillageRules.House, X = 2, Z = 2, Team = Team, Construction = 0f, OldPrice = true });
        int w0 = WoodIn();
        a.Handle(Me, new RemoveBuildingCommand(site.Id));
        Assert.Equal(w0 + 15, WoodIn(), "an old site gives 15 back");
        // Old palisades replaced by a new stone wall.
        for (int x = 0; x < 3; x++) a.Buildings.Add(new Building { Def = DefenseRules.Palisade, X = x, Z = 6, Team = Team, OldPrice = true });
        a.VillageDeposit(Team, "item.stone", 60);
        a.VillageDeposit(Team, "item.planks", 20);
        w0 = WoodIn();
        a.Handle(Me, new PlaceWallCommand(DefenseRules.StoneWall, 0, 6, 2, 6));
        Assert.Equal(w0 + 3 * 2, WoodIn(), "old palisades give 2 wood each");
        // A mod's building has no old price: nothing is cut.
        var mod = new BuildingDef { Id = "mod.hut", Cost = { new BuildCost { Item = Wood, Amount = 9 } } };
        Assert.Equal(9, BuildPriceRules.Refund(new Building { Def = mod.Id, OldPrice = true }, mod).Single().Amount, "mod building");
        // The free town centre of a new world gives no more than before.
        var b = NewAuthority();
        Assert.True(b.EnsureTownCenter(Team, 0, 0)?.OldPrice == true, "the given town centre has the old price");
    }
}
