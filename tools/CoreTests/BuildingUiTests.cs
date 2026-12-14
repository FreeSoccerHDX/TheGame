using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.15 (agent A): player and village buildings, saplings into the forester, the mill as a recipe building with the miller inside.</summary>
public static class BuildingUiTests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("buildingui: player buildings (chest = Spielerlager, workbench, saw) and village buildings (mill, mine, storehouse) are told apart", Roles);
        add("buildingui: the player puts saplings into a forester and takes them out; other items refuse; 0.34: grain into the mill", ForesterSaplings);
        add("buildingui: the mill needs 6 grain per bread (30 s); the miller grinds inside and stays; a carrier takes the bread to the stockpile", MillInside);
        add("buildingui: the amount selector's half is half of the maximum", HalfOfMax);
    }

    sealed class NoNodes : INodeLookup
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
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    static (GameAuthority A, WorldChanges C, Sink S, Inventory Inv) Setup()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        var changes = new WorldChanges(9) { Now = 100 };
        var sink = new Sink();
        var inv = new Inventory(24);
        var a = new GameAuthority(changes, new PileStore(), new NoNodes()) { Sink = sink, GroundAt = (x, z) => 2f, Events = new EventBus() };
        a.ConstructionSites = null;
        a.AddPlayer(Me, inv, 0, 0);
        a.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = 0 });
        return (a, changes, sink, inv);
    }

    static void Run(GameAuthority a, WorldChanges c, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            c.Now += 0.05;
            a.Tick(0.05);
            if (until != null && until()) return;
        }
    }

    static void Roles()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        BuildingRole R(string id) => BuildingRoleRules.RoleOf(BuildingDatabase.Get(id));
        Assert.Equal("Spielerlager", BuildingDatabase.Get("building.chest").Name, "the player-only storage is called Spielerlager");
        Assert.Equal("Lager", BuildingDatabase.Get(VillageRules.Storehouse).Name, "the village storehouse keeps its name");
        foreach (var id in new[] { "building.chest", "building.workbench", "building.campfire", "building.saw", "building.furnace" })
            Assert.Equal(BuildingRole.Player, R(id), id + " is a player building");
        foreach (var id in new[] { FoodRules.Mill, FoodRules.Field, FoodRules.Fisher, FoodRules.Forester, MineRules.Mine, VillageRules.Well, VillageRules.Storehouse, VillageRules.TownCenter, VillageRules.House })
            Assert.Equal(BuildingRole.Village, R(id), id + " is a village building");
        Assert.Equal(BuildingRole.Neutral, R("building.platform"), "platform: neither");
        Assert.True(BuildingRoleRules.IsWorkBuilding(BuildingDatabase.Get(FoodRules.Mill)) && BuildingRoleRules.IsWorkBuilding(BuildingDatabase.Get(MineRules.Mine))
            && !BuildingRoleRules.IsWorkBuilding(BuildingDatabase.Get(VillageRules.Storehouse)), "work buildings (window with workers and Mitarbeiten)");
        Assert.True(BuildingRoleRules.Order(BuildingDatabase.Get("building.chest")) < BuildingRoleRules.Order(BuildingDatabase.Get(FoodRules.Mill)), "player buildings come first in a tab");
        Assert.Equal("öffnen", BuildingUseRules.Verb(BuildingDatabase.Get(FoodRules.Mill)), "a click on the mill opens its window");
    }

    static void ForesterSaplings()
    {
        var (a, c, sink, inv) = Setup();
        var fo = a.Buildings.Add(new Building { Def = FoodRules.Forester, X = 2, Z = 2, Team = Team });
        var mill = a.Buildings.Add(new Building { Def = FoodRules.Mill, X = 2, Z = 10, Team = Team });
        var def = BuildingDatabase.Get(FoodRules.Forester);
        Assert.True(BuildingUseRules.AcceptsSomePlayerItems(def) && BuildingUseRules.AcceptsPlayerItem(def, ForestryRules.SaplingConifer)
            && !BuildingUseRules.AcceptsPlayerItem(def, "item.wood"), "rules: saplings only");
        inv.Add(ForestryRules.SaplingConifer, 3);
        inv.Add("item.wood", 2);
        inv.Add(FoodRules.Grain, 8);
        int Slot(string item) => Enumerable.Range(0, inv.SlotCount).First(i => inv[i].Item == item);
        var f = fo.GetFootprint();
        a.UpdatePosition(Me, f.CenterX, f.Z0 - 1.0, false);
        a.Handle(Me, new StorageTransferCommand(fo.Id, true, Slot(ForestryRules.SaplingConifer), -1, 0));
        Assert.Equal(3, GameAuthority.StoredCount(fo, ForestryRules.SaplingConifer), "3 saplings in the forester");
        Assert.Equal(0, inv.Count(ForestryRules.SaplingConifer), "out of the inventory");
        sink.Events.Clear();
        a.Handle(Me, new StorageTransferCommand(fo.Id, true, Slot("item.wood"), -1, 0));
        Assert.Equal(0, GameAuthority.StoredCount(fo, "item.wood"), "wood refused");
        Assert.True(sink.Events.OfType<NoticeEvent>().Any(n => n.Text == BuildingUseRules.TextOnlySaplings), "notice: saplings only");
        int slot = fo.Storage.First(s => s.Item == ForestryRules.SaplingConifer).Slot;
        a.Handle(Me, new StorageTransferCommand(fo.Id, false, slot, -1, 1));
        Assert.Equal(1, inv.Count(ForestryRules.SaplingConifer), "one sapling taken back");
        Assert.Equal(2, GameAuthority.StoredCount(fo, ForestryRules.SaplingConifer), "2 left in the forester");
        // 0.34: the mill takes its input (grain) by hand, nothing else.
        var mf = mill.GetFootprint();
        a.UpdatePosition(Me, mf.CenterX, mf.Z0 - 1.0, false);
        int grain = inv.Count(FoodRules.Grain);
        a.Handle(Me, new StorageTransferCommand(mill.Id, true, Slot(FoodRules.Grain), -1, 0));
        Assert.Equal(grain, GameAuthority.StoredCount(mill, FoodRules.Grain), "grain into the mill by hand");
        Assert.True(BuildingUseRules.AcceptsSomePlayerItems(BuildingDatabase.Get(FoodRules.Mill)) && !BuildingUseRules.AcceptsPlayerItem(BuildingDatabase.Get(FoodRules.Mill), "item.wood"), "rules: inputs only");
        if (inv.Count("item.wood") == 0) inv.Add("item.wood", 2);
        sink.Events.Clear();
        a.Handle(Me, new StorageTransferCommand(mill.Id, true, Slot("item.wood"), -1, 0));
        Assert.Equal(0, GameAuthority.StoredCount(mill, "item.wood"), "wood into the mill refused");
        Assert.True(sink.Events.OfType<NoticeEvent>().Any(n => n.Text == BuildingUseRules.TextOnlyInputs(BuildingDatabase.Get(FoodRules.Mill))), "notice: only its inputs");
    }

    static void MillInside()
    {
        var (a, c, _, _) = Setup();
        var r = WorkRecipe.Of(FoodRules.Mill);
        Assert.True(r != null && r.InputCount == 6 && r.OutputCount == 1 && r.Input == FoodRules.Grain && r.Output == FoodRules.Bread, "recipe 6 grain → 1 bread"); // 0.34
        Assert.Equal(6, FoodRules.GrainPerBread, "6 grain per bread");
        Assert.Equal(30.0, FoodRules.MillSeconds, "30 s per bread at level 1");
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -14, Z = 0, Team = Team });
        var mill = a.Buildings.Add(new Building { Def = FoodRules.Mill, X = 4, Z = 4, Team = Team });
        a.InsertInto(mill, FoodRules.Grain, 2 * FoodRules.GrainPerBread + 1);
        var mf = mill.GetFootprint();
        long id = a.SpawnWorker(Team, mf.CenterX + 3, mf.Z0 - 3);
        a.Handle(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Build, mf.CenterX, mf.CenterZ, null, mill.Id));
        var u = a.Units.Get(id);
        int food0 = a.VillageCount(Team, VillageRules.Food);
        bool inside = false, carried = false, wentOut = false; // the miller
        a.MillEntered += (w, b, @in) => wentOut |= !@in && w.Id == id;
        Run(a, c, 2 * FoodRules.MillSeconds + 40, () =>
        {
            inside |= u.Activity == UnitActivity.Inside;
            carried |= u.Carry == FoodRules.Bread && u.CarryCount > 0 && u.Activity != UnitActivity.Inside;
            return GameAuthority.StoredCount(mill, FoodRules.Bread) >= 2;
        });
        Assert.True(inside, "the miller went inside to grind");
        Run(a, c, 3, () => wentOut);
        Assert.True(wentOut, "he came out");
        Assert.Equal(2, a.MillBatches, "2 bread from 13 grain");
        Assert.Equal(1, GameAuthority.StoredCount(mill, FoodRules.Grain), "1 grain left (6 per bread)");
        Assert.True(!carried && a.VillageCount(Team, VillageRules.Food) == food0, "he does not carry the bread");
        long c2 = a.SpawnWorker(Team, mf.CenterX + 5, mf.Z0 - 3);
        a.Handle(Me, new TransportCommand(TransportCommand.Send, mill.Id, new List<long> { c2 }));
        Run(a, c, 60, () => a.VillageCount(Team, VillageRules.Food) > food0);
        Assert.True(a.VillageCount(Team, VillageRules.Food) > food0, "the bread arrived in the stockpile (Nahrung)");
        Assert.True(u.Activity != UnitActivity.Inside, "outside while there is nothing to grind");
    }

    static void HalfOfMax()
    {
        Assert.Equal(10, StationCraftRules.Half(20), "half of 20");
        Assert.Equal(1, StationCraftRules.Half(1), "at least 1");
        Assert.Equal(3, StationCraftRules.Half(7), "rounded down");
        // 0.32: the step buttons snap to multiples of their step.
        Assert.Equal(10, StationCraftRules.SnapStep(1, 10), "+10 from 1 -> 10");
        Assert.Equal(20, StationCraftRules.SnapStep(10, 10), "+10 from 10 -> 20");
        Assert.Equal(30, StationCraftRules.SnapStep(25, 10), "+10 from 25 -> 30");
        Assert.Equal(5, StationCraftRules.SnapStep(1, 5), "+5 from 1 -> 5");
        Assert.Equal(2, StationCraftRules.SnapStep(1, 1), "+1 from 1 -> 2");
        Assert.Equal(20, StationCraftRules.SnapStep(25, -10), "-10 from 25 -> 20");
        Assert.Equal(10, StationCraftRules.SnapStep(20, -10), "-10 from 20 -> 10");
        Assert.Equal(0, StationCraftRules.SnapStep(7, -10), "-10 from 7 -> 0 (the selector clamps to 1)");
        Assert.Equal(15, StationCraftRules.SnapStep(17, -5), "-5 from 17 -> 15");
        Assert.Equal(16, StationCraftRules.SnapStep(17, -1), "-1 from 17 -> 16");
    }
}
