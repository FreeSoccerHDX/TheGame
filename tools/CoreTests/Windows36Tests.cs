using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.36 (agent E): items from the inventory into a worker (WorkerGiveCommand) and "Rausholen" (KickOutCommand).</summary>
public static class Windows36Tests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;
    const string Bread = "item.bread", Apple = "item.apple", Wood = "item.wood", FlintAxe = "item.flint_axe";

    public static void Register(Action<string, Action> add)
    {
        add("windows36: items into a worker – only food and his tools, only what fits, reach, old tool comes back", GiveItems);
        add("windows36: inventory swap of one tool keeps the old tool's wear and the stack's rest", SwapOutOne);
        add("windows36: Rausholen wakes a sleeper / brings a miner out, ends the job, the board waits", KickOut);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
        public string LastNotice => Events.OfType<NoticeEvent>().LastOrDefault()?.Text;
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static (GameAuthority A, Sink S, Inventory Inv, WorldChanges C) Setup()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var sink = new Sink();
        var inv = new Inventory(24);
        var changes = new WorldChanges(5) { Now = 100 };
        var a = new GameAuthority(changes, new PileStore(), new NoNodes()) { Sink = sink, GroundAt = (x, z) => 2f, AllowDebugCommands = true };
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        a.AddPlayer(Me, inv, 10, 10);
        return (a, sink, inv, changes);
    }

    static int SlotOf(Inventory inv, string item)
    {
        for (int i = 0; i < inv.SlotCount; i++)
            if (inv[i].Item == item) return i;
        return -1;
    }

    static void GiveItems()
    {
        var (a, s, inv, _) = Setup();
        var u = a.Units.Get(a.SpawnWorker(Team, 11, 10));
        inv.Add(Wood, 5);
        inv.Add(Bread, 5);
        inv.Add(Apple, 2);
        inv.Add(FlintAxe, 2); // the hero may put one into his own gear slot
        Assert.Equal(WorkerGiveTarget.None, WorkerGiveRules.TargetOf(Wood, out _), "wood: no slot");
        Assert.Equal(WorkerGiveTarget.Food, WorkerGiveRules.TargetOf(Bread, out _), "bread: food slot");
        Assert.True(WorkerGiveRules.TargetOf(FlintAxe, out int axeSlot) == WorkerGiveTarget.Tool && axeSlot == 0, "axe: tool slot 0");
        a.Handle(Me, new WorkerGiveCommand(u.Id, SlotOf(inv, Wood)));
        Assert.True(inv.Count(Wood) == 5 && u.CarryCount == 0 && s.LastNotice == WorkerGiveRules.TextCannotTake, "wood refused");
        a.Handle(Me, new WorkerGiveCommand(u.Id, SlotOf(inv, Bread)));
        int cap = WorkerFoodRules.SlotCapacity(Bread);
        Assert.True(u.FoodItem == Bread && u.FoodCount == Math.Min(5, cap), "bread up to the slot's room");
        Assert.Equal(5 - u.FoodCount, inv.Count(Bread), "only what fits left the inventory");
        a.Handle(Me, new WorkerGiveCommand(u.Id, SlotOf(inv, Apple)));
        Assert.True(inv.Count(Apple) == 2 && s.LastNotice == WorkerGiveRules.TextFoodOther, "other food refused");
        string oldAxe = u.ToolIn(0);
        int axes = inv.Count(FlintAxe);
        a.Handle(Me, new WorkerGiveCommand(u.Id, SlotOf(inv, FlintAxe)));
        Assert.True(axes > 0 && u.ToolIn(0) == FlintAxe && inv.Count(FlintAxe) == axes - 1, $"axe put in (tool {u.ToolIn(0)}, bag {inv.Count(FlintAxe)}, slot {SlotOf(inv, FlintAxe)}, notice {s.LastNotice})");
        Assert.True(oldAxe == null || inv.Count(oldAxe) == 1, "old axe back in the inventory");
        // Too far: nothing moves.
        a.UpdatePosition(Me, 60, 60, false);
        int apples = inv.Count(Apple);
        u.FoodCount = 0;
        u.FoodItem = null;
        a.Handle(Me, new WorkerGiveCommand(u.Id, SlotOf(inv, Apple)));
        Assert.True(inv.Count(Apple) == apples && u.FoodCount == 0 && s.LastNotice == WorkerGiveRules.TextTooFar, "too far");
    }

    static void SwapOutOne()
    {
        var inv = new Inventory(2);
        inv.Add(FlintAxe, 1);
        inv.Add(Wood, 50);
        Assert.True(inv.SwapOutOne(0, new ItemStack("item.stone_axe", 1) { Wear = 7 }, out var taken), "swap");
        Assert.True(taken.Item == FlintAxe && inv[0].Item == "item.stone_axe" && inv[0].Wear == 7, "old axe with its wear in the freed slot");
        var full = new Inventory(1);
        full.Add(Bread, 3);
        Assert.False(full.SwapOutOne(0, new ItemStack("item.stone_axe", 1) { Wear = 2 }, out _), "no room for a worn old tool: nothing");
        Assert.Equal(3, full.Count(Bread), "unchanged");
    }

    static void KickOut()
    {
        var (a, s, _, _) = Setup();
        var house = a.Buildings.Add(new Building { Def = VillageRules.House, X = 20, Z = 0, Team = Team });
        var u = a.Units.Get(a.SpawnWorker(Team, 19, 1));
        u.Home = house.Id;
        u.Activity = UnitActivity.Inside;
        Assert.True(OccupantRules.IsInside(u, house.Id), "asleep inside");
        Assert.Equal(1, OccupantRules.Inside(a.Units.All, house.Id).Count, "listed");
        a.Handle(Me, new KickOutCommand(house.Id, u.Id));
        Assert.True(u.Home == 0 && u.Activity != UnitActivity.Inside && u.Order == UnitOrder.Idle, "out and idle");
        Assert.Equal(OccupantRules.TextOut, s.LastNotice, "notice");
        a.Handle(Me, new KickOutCommand(house.Id, u.Id));
        Assert.Equal(OccupantRules.TextNotInside, s.LastNotice, "not inside any more");
        // An employed worker inside his workplace leaves the job; the board does not take him back at once.
        var mine = a.Buildings.Add(new Building { Def = "building.mine", X = 30, Z = 0, Team = Team });
        var m = a.Units.Get(a.SpawnWorker(Team, 29, 1));
        m.Order = UnitOrder.Work;
        m.Target = mine.Id;
        m.Activity = UnitActivity.Inside;
        a.Handle(Me, new KickOutCommand(mine.Id, m.Id));
        Assert.True(m.Order == UnitOrder.Idle && m.Target == 0 && m.Activity == UnitActivity.Idle, "miner out, job ended");
        for (int i = 0; i < 100; i++) a.Tick(0.1);
        Assert.True(m.Order == UnitOrder.Idle || m.Order == UnitOrder.Move, "still waiting for the player after 10 s");
        // Not own: refused.
        var other = a.Units.Get(a.SpawnWorker(Team + 5, 21, 1));
        other.Home = house.Id;
        other.Activity = UnitActivity.Inside;
        a.Handle(Me, new KickOutCommand(house.Id, other.Id));
        Assert.True(other.Activity == UnitActivity.Inside, "another team's worker stays");
    }
}
