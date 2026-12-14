using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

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
        add("sizes39: refunds – new buildings give the doubled wood back, buildings and sites with the old price (the free town centre) the old amount (inventory, store, replaced walls); saved, cloned, sent", Refunds);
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
        foreach (var def in new[] { academy, hut }) Assert.Near(1, ModelSizes.ModelScale(def, def.Id), 1e-6, $"{def.Id}: drawn for its size");
        Assert.Equal(9, ModelSizes.BalanceCells(academy), "site crew of the academy as before");
        Assert.Near(600, DefenseRules.MaxHealth(academy), 1e-3, "health of the academy as before");
        Assert.Equal(4, ModelSizes.BalanceCells(hut), "the hut as in 0.36");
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
        before.OldPrice = true;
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
