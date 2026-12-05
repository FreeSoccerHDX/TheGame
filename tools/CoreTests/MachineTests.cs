using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>Machines: furnace and saw (roadmap stage 23). Owner: machines agent.</summary>
public static class MachineTests
{
    const int Me = NetConst.HostNetId;
    const string Wood = "item.wood", Planks = "item.planks", Stone = "item.stone", Brick = "item.stone_brick", Charcoal = "item.charcoal";

    public static void Register(Action<string, Action> add)
    {
        add("machine: data (furnace + saw defs, machine recipes, new items, fuel values)", DataLoads);
        add("machine: furnace smelts stone with fuel, stops without fuel", FurnaceSmelts);
        add("machine: output full stops the machine, extract frees it", OutputFull);
        add("machine: saw makes planks without fuel", SawWorks);
        add("machine: insert/extract rules (fuel vs input, refusals, transfer command)", InsertExtract);
        add("machine: state survives save/load, snapshot and net round trip", SaveAndSnapshot);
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
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    sealed class World
    {
        public WorldChanges Changes;
        public GameAuthority Authority;
        public Sink Sink;
        public Inventory Inv;
    }

    static World Setup()
    {
        RecipeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "recipes.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var w = new World { Changes = new WorldChanges(4242) { Now = 500 }, Sink = new Sink(), Inv = new Inventory(24) };
        w.Authority = new GameAuthority(w.Changes, new PileStore(), new NoNodes()) { Sink = w.Sink };
        w.Authority.AddPlayer(Me, w.Inv, 10, 20, null, new CraftQueue());
        return w;
    }

    static Building Place(World w, string def) =>
        w.Authority.Buildings.Add(new Building { Def = def, X = 11, Z = 20, Owner = "p1" });

    static void Run(World w, double seconds, double step = 0.1)
    {
        for (double t = 0; t < seconds - 1e-9; t += step)
        {
            w.Changes.Now += step;
            w.Authority.Tick(step);
        }
    }

    static int Count(List<SlotData> l, string item) => l?.Where(s => s.Item == item).Sum(s => s.Count) ?? 0;

    static void DataLoads()
    {
        Setup();
        var furnace = BuildingDatabase.Get("building.furnace");
        var saw = BuildingDatabase.Get("building.saw");
        Assert.True(furnace?.Machine == "furnace" && saw?.Machine == "saw", "machine kinds");
        Assert.True(MachineRules.NeedsFuel(furnace) && !MachineRules.NeedsFuel(saw), "furnace needs fuel, saw not");
        Assert.Equal(0f, saw.PowerUse, "saw works without power by default");
        Assert.True(MachineRules.BurnSeconds(furnace, Charcoal) > MachineRules.BurnSeconds(furnace, Wood), "charcoal burns longer");
        Assert.True(MachineRules.RecipesFor(furnace).Any(r => r.Id == "recipe.stone_brick") && MachineRules.RecipesFor(saw).Any(r => r.Id == "recipe.saw_planks"), "machine recipes");
        Assert.True(ItemDatabase.Get(Charcoal) != null && ItemDatabase.Get(Brick) != null, "new items");
        Assert.True(MachineRules.RecipesFor(furnace).All(r => !r.Handcraft), "machine recipes are not handcrafted");
        Assert.True(MachineRules.IsMachineStation("saw") && !MachineRules.IsMachineStation("workbench"), "machine stations");
    }

    static void FurnaceSmelts()
    {
        var w = Setup();
        var f = Place(w, "building.furnace");
        Assert.Equal(6, w.Authority.InsertInto(f, Stone, 6), "stone accepted into input");
        Run(w, 5);
        Assert.Equal(MachineRules.StatusNoFuel, f.Machine.Status, "no fuel status");
        Assert.Equal(0, Count(f.Machine.Output, Brick), "nothing without fuel");
        Assert.Equal(1, w.Authority.InsertInto(f, "item.sticks", 1), "sticks as fuel (3 s)");
        Run(w, 3.05);
        Assert.Equal(0, Count(f.Machine.Output, Brick), "3 s of fuel is not a whole unit (4 s)");
        Run(w, 2);
        Assert.Equal(MachineRules.StatusNoFuel, f.Machine.Status, "fuel burnt out");
        Assert.True(f.Machine.Progress > 0, "progress kept while waiting for fuel");
        Assert.Equal(1, w.Authority.InsertInto(f, Charcoal, 1), "charcoal as fuel");
        Run(w, 1.2);
        Assert.Equal(1, Count(f.Machine.Output, Brick), "first brick");
        Assert.Equal(4, Count(f.Machine.Input, Stone), "two stone used");
        Run(w, 8.2);
        Assert.Equal(3, Count(f.Machine.Output, Brick), "three bricks");
        Assert.Equal(MachineRules.StatusIdle, f.Machine.Status, "idle when the input is used up");
        Assert.True(w.Sink.Events.OfType<BuildingUpsertEvent>().Any(e => e.Building.Id == f.Id && e.Building.Machine != null), "changes broadcast");
    }

    static void OutputFull()
    {
        var w = Setup();
        var f = Place(w, "building.furnace");
        f.Machine = new MachineState
        {
            Input = new() { new SlotData { Slot = 0, Item = Stone, Count = 10 } },
            Output = new() { new SlotData { Slot = 0, Item = Brick, Count = 50 }, new SlotData { Slot = 1, Item = Wood, Count = 50 } },
            Fuel = new() { new SlotData { Slot = 0, Item = Charcoal, Count = 5 } },
        };
        Run(w, 6);
        Assert.Equal(MachineRules.StatusOutputFull, f.Machine.Status, "output full status");
        Assert.Equal(10, Count(f.Machine.Input, Stone), "no input used");
        Assert.Equal(5, Count(f.Machine.Fuel, Charcoal), "no fuel used while blocked");
        var got = w.Authority.ExtractFrom(f, s => s == Brick, 5);
        Assert.True(got.Item == Brick && got.Count == 5, "extract from output");
        Run(w, 4.1);
        Assert.Equal(46, Count(f.Machine.Output, Brick), "works again");
    }

    static void SawWorks()
    {
        var w = Setup();
        var s = Place(w, "building.saw");
        Assert.Equal(3, w.Authority.InsertInto(s, Wood, 3), "wood into the saw");
        Run(w, 30.5); // 0.15: 10 s per log
        Assert.Equal(18, Count(s.Machine.Output, Planks), "6 planks per wood");
        Assert.Equal(0, Count(s.Machine.Input, Wood), "wood used");
        Assert.True(s.Machine.Produced == 3, "three units");
    }

    static void InsertExtract()
    {
        var w = Setup();
        var f = Place(w, "building.furnace");
        var saw = Place(w, "building.saw");
        Assert.Equal(0, w.Authority.InsertInto(f, "item.apple", 3), "apple refused by the furnace");
        Assert.Equal(0, w.Authority.InsertInto(saw, Stone, 3), "stone refused by the saw");
        Assert.Equal(5, w.Authority.InsertInto(f, Wood, 5), "wood into the empty fuel slot");
        Assert.Equal(5, Count(f.Machine.Fuel, Wood), "wood went to fuel");
        Assert.Equal(5, w.Authority.InsertInto(f, Wood, 5), "more wood");
        Assert.Equal(5, Count(f.Machine.Input, Wood), "then into the input (charcoal)");
        var none = w.Authority.ExtractFrom(f, null, 5);
        Assert.Equal(0, none.Count, "empty output gives nothing");
        var chest = Place(w, "building.chest");
        Assert.Equal(0, w.Authority.ExtractFrom(chest, null, 1).Count, "chest is no machine");

        // Transfer command: inventory -> input, refused item, output -> inventory.
        w.Inv.Add(Stone, 10);
        w.Inv.Add("item.apple", 2);
        int stoneSlot = Enumerable.Range(0, w.Inv.SlotCount).First(i => w.Inv[i].Item == Stone);
        int appleSlot = Enumerable.Range(0, w.Inv.SlotCount).First(i => w.Inv[i].Item == "item.apple");
        w.Authority.Handle(Me, new MachineTransferCommand(f.Id, (int)MachineSlots.Input, true, stoneSlot, -1, 4));
        Assert.Equal(4, Count(f.Machine.Input, Stone), "4 stone via command");
        Assert.Equal(6, w.Inv.Count(Stone), "6 left in the inventory");
        w.Authority.Handle(Me, new MachineTransferCommand(f.Id, (int)MachineSlots.Fuel, true, appleSlot, -1, 0));
        Assert.Equal(2, w.Inv.Count("item.apple"), "apple refused as fuel");
        w.Authority.Handle(Me, new MachineTransferCommand(f.Id, (int)MachineSlots.Output, true, stoneSlot, -1, 0));
        Assert.Equal(6, w.Inv.Count(Stone), "nothing into the output");
        f.Machine.Output = new() { new SlotData { Slot = 1, Item = Brick, Count = 3 } };
        w.Authority.Handle(Me, new MachineTransferCommand(f.Id, (int)MachineSlots.Output, false, 1, -1, 0));
        Assert.Equal(3, w.Inv.Count(Brick), "bricks taken");
        w.Authority.Handle(Me, new MachineRecipeCommand(f.Id, "recipe.stone_brick"));
        Assert.Equal("recipe.stone_brick", f.Machine.RecipeId, "recipe chosen");
        w.Authority.Handle(Me, new MachineRecipeCommand(f.Id, "recipe.saw_planks"));
        Assert.Equal("recipe.stone_brick", f.Machine.RecipeId, "foreign recipe refused");
    }

    static void SaveAndSnapshot()
    {
        var w = Setup();
        var f = Place(w, "building.furnace");
        w.Authority.InsertInto(f, Stone, 4);
        w.Authority.InsertInto(f, Charcoal, 2);
        Run(w, 1);
        string dir = Path.Combine(Path.GetTempPath(), "ms_machine_" + Guid.NewGuid().ToString("N"));
        try
        {
            w.Authority.Buildings.Save(dir);
            var store = new BuildingStore();
            store.Load(dir);
            var m = store.Get(f.Id)?.Machine;
            Assert.True(m != null && Count(m.Input, Stone) == 4 && Count(m.Fuel, Charcoal) == 1 && m.FuelLeft > 18 && m.Progress > 0.8, "machine state saved and loaded");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
        var snap = w.Authority.Snapshot();
        var sm = snap.Buildings.Single(b => b.Id == f.Id).Machine;
        Assert.True(sm != null && !ReferenceEquals(sm, f.Machine) && Count(sm.Input, Stone) == 4, "snapshot carries a copy");
        byte[] bytes = NetCodec.Encode(new EventMsg(new BuildingUpsertEvent(f.Clone(), Me)));
        Assert.True(NetCodec.TryDecode(bytes, out var msg, out _), "decodes");
        var ev = (msg as EventMsg)?.Event as BuildingUpsertEvent;
        Assert.True(ev?.Building?.Machine?.Status == f.Machine.Status && ev.Building.Machine.Progress > 0, "event round trip keeps the machine");
        var cmd = NetCodec.Encode(new CommandMsg(new MachineTransferCommand(f.Id, 1, true, 3, -1, 2)));
        Assert.True(NetCodec.TryDecode(cmd, out var cm, out _) && (cm as CommandMsg)?.Command is MachineTransferCommand { Group: 1, FromSlot: 3 }, "command round trip");
    }
}
