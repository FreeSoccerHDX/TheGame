using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>Conveyor belts and inserters (roadmap stage 25). Owner: conveyors agent.</summary>
public static class ConveyorTests
{
    const int Me = NetConst.HostNetId;
    const string Belt = ConveyorRules.Belt, Ins = ConveyorRules.Inserter, Chest = "building.chest";
    const string Wood = "item.wood", Stone = "item.stone";

    public static void Register(Action<string, Action> add)
    {
        add("conveyor: buildings.json has belt and inserter (1×1, cheap cost)", DataFile);
        add("conveyor: a belt moves an item onto the next belt in front (rotation = direction)", BeltToBelt);
        add("conveyor: belt end puts items into a chest, waits when blocked, keeps spacing", BeltIntoChestAndBlocked);
        add("conveyor: inserter chest → belts → chest, about one item per second, filter", InserterChain);
        add("conveyor: sorter sends filter items to the left, others straight on", SorterSplits);
        add("conveyor: belt items survive save/load, snapshot and net round trip; removal drops them", SaveSnapshotNet);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    sealed class NullSink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    static (GameAuthority A, WorldChanges C, NullSink S, Inventory Inv) Setup()
    {
        RecipeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "recipes.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var changes = new WorldChanges(4242) { Now = 100 };
        var sink = new NullSink();
        var a = new GameAuthority(changes, new PileStore(), new NoNodes()) { Sink = sink };
        var inv = new Inventory(24);
        a.AddPlayer(Me, inv, 0.5, 0.5, null, new CraftQueue());
        return (a, changes, sink, inv);
    }

    static Building Place(GameAuthority a, string def, int x, int z, int rot = 0)
    {
        var b = new Building { Def = def, X = x, Z = z, Rotation = rot, Owner = "p1" };
        int slots = BuildingDatabase.Get(def)?.StorageSlots ?? 0;
        if (slots > 0) b.Storage = Enumerable.Range(0, slots).Select(i => new SlotData { Slot = i, Item = "", Count = 0 }).ToList();
        return a.Buildings.Add(b);
    }

    static void Run(GameAuthority a, WorldChanges c, double seconds, double step = 0.05)
    {
        for (double t = 0; t < seconds - 1e-9; t += step)
        {
            c.Now += step;
            a.Tick(step);
        }
    }

    static int Count(Building b, string item) => (b.Storage ?? new()).Where(s => s.Item == item).Sum(s => s.Count);

    static void DataFile()
    {
        Setup();
        var belt = BuildingDatabase.Get(Belt);
        var ins = BuildingDatabase.Get(Ins);
        Assert.True(belt != null && ins != null, "both defined");
        Assert.True(belt.SizeX == 1 && belt.SizeZ == 1 && ins.SizeX == 1 && ins.SizeZ == 1, "1×1");
        Assert.True(belt.Cost.Sum(c => c.Amount) <= 2 && ins.Cost.Sum(c => c.Amount) <= 4, "cheap");
        Assert.Equal(0, BuildingDatabase.Warnings.Count, "warnings: " + string.Join("; ", BuildingDatabase.Warnings));
    }

    static void BeltToBelt()
    {
        foreach (int rot in new[] { 0, 1, 2, 3 })
        {
            var (a, c, _, _) = Setup();
            var (fx, fz) = LevelRules.Front(rot);
            var first = Place(a, Belt, 5, 5, rot);
            var second = Place(a, Belt, 5 + fx, 5 + fz, rot);
            var side = Place(a, Belt, 5 + fz, 5 - fx, rot); // beside, must not receive
            first.Belt = new List<BeltItem> { new() { Item = Wood, Progress = 0f } };
            Run(a, c, 0.3);
            Assert.True(first.Belt.Count == 1 && first.Belt[0].Progress > 0.5f && first.Belt[0].Progress < 0.7f, $"r{rot}: moves 2 cells/s");
            Run(a, c, 0.4);
            Assert.True(first.Belt.Count == 0 && second.Belt?.Count == 1, $"r{rot}: handed to the belt in front");
            Assert.True(side.Belt == null || side.Belt.Count == 0, $"r{rot}: side belt untouched");
            Run(a, c, 1.0);
            Assert.True(second.Belt.Count == 1 && second.Belt[0].Progress == 1f, $"r{rot}: waits at the end of the line");
        }
    }

    static void BeltIntoChestAndBlocked()
    {
        var (a, c, _, _) = Setup();
        var belt = Place(a, Belt, 0, 0, 1); // east
        var chest = Place(a, Chest, 1, 0);
        belt.Belt = new List<BeltItem> { new() { Item = Wood, Progress = 0.6f }, new() { Item = Stone, Progress = 0.5f } };
        ConveyorRules.Advance(belt.Belt, 0f);
        Assert.True(belt.Belt[1].Progress <= 0.1f + 1e-5f, "spacing enforced");
        Run(a, c, 1.5);
        Assert.True(Count(chest, Wood) == 1 && Count(chest, Stone) == 1 && belt.Belt.Count == 0, "both items in the chest");
        // Full chest: the item waits on the belt.
        for (int i = 0; i < chest.Storage.Count; i++) chest.Storage[i] = new SlotData { Slot = i, Item = "item.apple", Count = 999 };
        a.InsertInto(chest, "item.apple", 9999);
        int stoneBefore = Count(chest, Stone);
        belt.Belt.Add(new BeltItem { Item = Stone, Progress = 0f });
        Run(a, c, 1.5);
        Assert.True(belt.Belt.Count == 1 && belt.Belt[0].Progress == 1f && Count(chest, Stone) == stoneBefore, "waits when blocked");
        Assert.False(ConveyorRules.HasRoomAtEntry(new Building { Belt = new() { new() { Progress = 0.2f } } }), "no room near the entry");
    }

    static void InserterChain()
    {
        var (a, c, sink, _) = Setup();
        // Chest A (0,0) → inserter (1,0) east → belts (2..5,0) east → chest B (6,0).
        var ca = Place(a, Chest, 0, 0);
        var ins = Place(a, Ins, 1, 0, 1);
        var belts = Enumerable.Range(2, 4).Select(x => Place(a, Belt, x, 0, 1)).ToList();
        var cb = Place(a, Chest, 6, 0);
        a.InsertInto(ca, Wood, 5);
        a.InsertInto(ca, Stone, 2);
        Run(a, c, 3.05);
        int moved = 7 - Count(ca, Wood) - Count(ca, Stone);
        Assert.True(moved >= 2 && moved <= 4, $"about one per second ({moved} in 3 s)");
        Run(a, c, 10);
        Assert.Equal(5, Count(cb, Wood), "all wood arrived");
        Assert.Equal(2, Count(cb, Stone), "all stone arrived");
        Assert.True(belts.All(b => b.Belt == null || b.Belt.Count == 0), "belts empty");
        Assert.True(sink.Events.OfType<BuildingUpsertEvent>().Any(e => e.Building.Id == belts[0].Id), "belt changes broadcast");
        int upserts = sink.Events.OfType<BuildingUpsertEvent>().Count();
        Assert.True(upserts < 13.05 * 4 * 7, $"batched broadcasts ({upserts})");

        // Filter: only stone; set by command.
        a.InsertInto(cb, Wood, 0);
        var back = Place(a, Ins, 7, 0, 1); // takes from chest B (east side) into chest C
        var cc = Place(a, Chest, 8, 0);
        a.Handle(Me, new ConveyorFilterCommand(back.Id, Stone));
        Assert.Equal(Stone, back.Filter, "filter set (player in reach)");
        Run(a, c, 5);
        Assert.True(Count(cc, Stone) == 2 && Count(cc, Wood) == 0, "filter moves only stone");
    }

    static void SorterSplits()
    {
        var (a, c, _, _) = Setup();
        // Sorter at (0,0) facing east; straight on → chest (1,0); left of east = north → chest (0,-1).
        var sorter = Place(a, ConveyorRules.Sorter, 0, 0, 1);
        var straight = Place(a, Chest, 1, 0);
        var left = Place(a, Chest, 0, -1);
        a.Handle(Me, new ConveyorFilterCommand(sorter.Id, Stone));
        Assert.Equal(Stone, sorter.Filter, "sorter filter set");
        sorter.Belt = new List<BeltItem> { new() { Item = Stone, Progress = 0.6f }, new() { Item = Wood, Progress = 0f } };
        Run(a, c, 2);
        Assert.True(Count(left, Stone) == 1 && Count(left, Wood) == 0, "stone went left");
        Assert.True(Count(straight, Wood) == 1 && Count(straight, Stone) == 0, "wood went straight on");
    }

    static void SaveSnapshotNet()
    {
        var (a, c, _, inv) = Setup();
        var belt = Place(a, Belt, 0, 1, 2);
        belt.Belt = new List<BeltItem> { new() { Item = Wood, Progress = 0.75f } };
        var ins = Place(a, Ins, 1, 1, 3);
        ins.Filter = Stone;
        string folder = Program.NewTempFolder("conveyors");
        a.Buildings.Save(folder);
        var back = new BuildingStore();
        back.Load(folder);
        var lb = back.Get(belt.Id);
        Assert.True(lb?.Belt?.Single().Item == Wood && Math.Abs(lb.Belt[0].Progress - 0.75f) < 1e-5, "belt saved");
        Assert.Equal(Stone, back.Get(ins.Id)?.Filter, "filter saved");
        var snap = a.Snapshot();
        var sb = snap.Buildings.Single(b => b.Id == belt.Id);
        Assert.True(sb.Belt.Single().Item == Wood && !ReferenceEquals(sb.Belt, belt.Belt), "snapshot copies belt");
        var ev = NetCodec.TryDecode(NetCodec.Encode(new EventMsg(new BuildingUpsertEvent(belt.Clone(), 0))), out var msg, out _) ? (msg as EventMsg)?.Event as BuildingUpsertEvent : null;
        Assert.True(ev?.Building?.Belt?.Single().Item == Wood, "net round trip keeps belt items");
        var cmd = NetCodec.TryDecode(NetCodec.Encode(new CommandMsg(new ConveyorFilterCommand(4, Stone))), out var cm, out _) ? (cm as CommandMsg)?.Command as ConveyorFilterCommand : null;
        Assert.True(cmd?.BuildingId == 4 && cmd.Item == Stone, "filter command round trip");
        inv.Add("item.planks", 0);
        a.Handle(Me, new RemoveBuildingCommand(belt.Id));
        Assert.True(a.Buildings.Get(belt.Id) == null && a.Piles.All.Any(p => p.Items.Any(i => i.Item == Wood)), "removed belt drops its items");
    }
}
