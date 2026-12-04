using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using ModularSandbox.Game;

namespace ModularSandbox.CoreTests;

public static class InventoryTests
{
    const string Wood = "item.wood", Stone = "item.stone", Axe = "item.stone_axe", Pick = "item.stone_pickaxe";
    const string SapB = "item.sapling_broadleaf", SapC = "item.sapling_conifer", Unknown = "mod.unknown";

    public static void Register(Action<string, Action> add)
    {
        add("inventory: add tops up stacks, then fills empty slots in order", AddStacking);
        add("inventory: overflow returns the rest", Overflow);
        add("inventory: unknown items stack to 1", UnknownItems);
        add("inventory: remove takes from the last stacks first", RemoveFromEnd);
        add("inventory: move/merge/swap", MoveMergeSwap);
        add("inventory: split", Split);
        add("inventory: sort merges partial stacks, orders tools/resources/seeds/unknown", Sort);
        add("inventory: IsFull and SpaceFor", IsFullAndSpace);
        add("inventory: BestTool picks the highest tool power", BestTool);
        add("inventory: Changed raised once per changing call, never otherwise", ChangedEvents);
        add("inventory: ToData/LoadData round trip (via JSON)", RoundTrip);
        add("inventory: indexer and invalid arguments are safe", Robustness);
    }

    static Inventory With(int slots, params (int Slot, string Item, int Count)[] content)
    {
        var inv = new Inventory(slots);
        inv.LoadData(content.Select(c => new SlotData { Slot = c.Slot, Item = c.Item, Count = c.Count }));
        return inv;
    }

    static void Slot(Inventory inv, int slot, string item, int count)
    {
        var s = inv[slot];
        if (item == null)
        {
            Assert.True(s.IsEmpty, $"slot {slot} empty (is {s.Item} x{s.Count})");
            Assert.Equal(ItemStack.Empty, s, $"slot {slot} normalised to Empty");
            return;
        }
        Assert.Equal(item, s.Item, $"slot {slot} item");
        Assert.Equal(count, s.Count, $"slot {slot} count");
    }

    static void AddStacking()
    {
        var inv = new Inventory(5);
        Assert.Equal(0, inv.Add(Wood, 120), "120 wood fit");
        Slot(inv, 0, Wood, 50);
        Slot(inv, 1, Wood, 50);
        Slot(inv, 2, Wood, 20);
        Slot(inv, 3, null, 0);

        Assert.Equal(0, inv.Add(Stone, 5), "stone fits");
        Slot(inv, 3, Stone, 5);
        Assert.Equal(0, inv.Add(Wood, 40), "40 more wood fit");
        Slot(inv, 2, Wood, 50); // topped up first
        Slot(inv, 4, Wood, 10); // then first empty slot
        Assert.Equal(160, inv.Count(Wood), "wood total");

        var partial = With(3, (2, Wood, 45), (0, Wood, 48));
        partial.Add(Wood, 6);
        Slot(partial, 0, Wood, 50);
        Slot(partial, 2, Wood, 49);
        Slot(partial, 1, null, 0);
    }

    static void Overflow()
    {
        var inv = new Inventory(3);
        Assert.Equal(50, inv.Add(Wood, 200), "rest of 200 wood in 3 slots");
        Assert.Equal(150, inv.Count(Wood), "150 stored");
        Assert.Equal(7, inv.Add(Stone, 7), "nothing fits any more");
        Assert.Equal(0, inv.Count(Stone), "no stone stored");

        var tools = new Inventory(2);
        Assert.Equal(1, tools.Add(Axe, 3), "tools stack to 1: 3 axes in 2 slots");
    }

    static void UnknownItems()
    {
        var inv = new Inventory(3);
        Assert.Equal(1, inv.Add(Unknown, 4), "unknown item uses one slot per item");
        Slot(inv, 0, Unknown, 1);
        Slot(inv, 2, Unknown, 1);
        Assert.Equal(0, inv.SpaceFor(Unknown), "no space left for unknown");
    }

    static void RemoveFromEnd()
    {
        var inv = new Inventory(4);
        inv.Add(Wood, 120);
        Assert.Equal(30, inv.Remove(Wood, 30), "removed 30");
        Slot(inv, 0, Wood, 50);
        Slot(inv, 1, Wood, 40);
        Slot(inv, 2, null, 0);
        Assert.Equal(0, inv.Remove(Stone, 5), "nothing to remove");
        Assert.Equal(90, inv.Remove(Wood, 1000), "removes only what is there");
        Assert.Equal(0, inv.Count(Wood), "all gone");
        Assert.Equal(0, inv.Remove(Wood, -3), "negative count removes nothing");
    }

    static void MoveMergeSwap()
    {
        var inv = With(4, (0, Wood, 30), (1, Wood, 40), (2, Stone, 5));
        inv.MoveOrMerge(0, 1);
        Slot(inv, 1, Wood, 50);
        Slot(inv, 0, Wood, 20); // rest stays in 'from'

        inv.MoveOrMerge(2, 3);
        Slot(inv, 3, Stone, 5);
        Slot(inv, 2, null, 0);

        inv.MoveOrMerge(0, 3); // different items swap
        Slot(inv, 0, Stone, 5);
        Slot(inv, 3, Wood, 20);

        inv.MoveOrMerge(3, 0); // swap back
        Slot(inv, 0, Wood, 20);
        Slot(inv, 3, Stone, 5);

        int events = 0;
        inv.Changed += () => events++;
        inv.MoveOrMerge(0, 1); // same item onto a full stack: nothing
        Slot(inv, 0, Wood, 20);
        Slot(inv, 1, Wood, 50);
        inv.MoveOrMerge(2, 0); // empty source: nothing
        inv.MoveOrMerge(0, 0);
        inv.MoveOrMerge(-1, 2);
        inv.MoveOrMerge(0, 99);
        Assert.Equal(0, events, "no-op moves raise no event");

        var full = With(2, (0, Wood, 10), (1, Wood, 45));
        full.MoveOrMerge(0, 1);
        Slot(full, 1, Wood, 50);
        Slot(full, 0, Wood, 5);
        full.MoveOrMerge(0, 1); // full target, nothing
        full.MoveOrMerge(1, 0); // 50 onto 5 → 50 (fills to 50) and 5 back
        Slot(full, 0, Wood, 50);
        Slot(full, 1, Wood, 5);
    }

    static void Split()
    {
        var inv = With(3, (1, Wood, 7), (2, Stone, 1));
        Assert.True(inv.Split(1), "split 7");
        Slot(inv, 1, Wood, 4);
        Slot(inv, 0, Wood, 3); // half rounded down into the first empty slot
        Assert.False(inv.Split(2), "count 1 cannot split");
        Assert.False(inv.Split(1), "no empty slot left");
        Assert.False(inv.Split(9), "out of range");
        Slot(inv, 1, Wood, 4);
    }

    static void Sort()
    {
        var inv = With(9,
            (0, SapC, 3), (1, Wood, 20), (2, Unknown, 1), (3, Stone, 10), (4, Wood, 45),
            (5, Pick, 1), (6, SapB, 2), (7, Axe, 1));
        int events = 0;
        inv.Changed += () => events++;
        inv.Sort();
        Assert.Equal(1, events, "one Changed for the sort");
        Slot(inv, 0, Axe, 1);   // tools: Steinaxt < Steinspitzhacke
        Slot(inv, 1, Pick, 1);
        Slot(inv, 2, Wood, 50); // resources: Holz < Stein; partial stacks merged, full first
        Slot(inv, 3, Wood, 15);
        Slot(inv, 4, Stone, 10);
        Slot(inv, 5, SapB, 2);  // seeds: Laubbaum- < Nadelbaum-
        Slot(inv, 6, SapC, 3);
        Slot(inv, 7, Unknown, 1); // unknown last
        Slot(inv, 8, null, 0);
        inv.Sort();
        Assert.Equal(1, events, "sorting a sorted inventory raises nothing");

        // Many partial stacks collapse.
        var many = With(6, (0, Stone, 10), (2, Stone, 10), (3, Stone, 10), (5, Stone, 25));
        many.Sort();
        Slot(many, 0, Stone, 50);
        Slot(many, 1, Stone, 5);
        Slot(many, 2, null, 0);

        // Oversized stacks (e.g. an older stack size) never need more slots than before.
        var big = With(2, (0, Wood, 120), (1, Stone, 1));
        big.Sort();
        Assert.Equal(120, big.Count(Wood), "oversized stack kept");
        Assert.Equal(1, big.Count(Stone), "other item kept");
    }

    static void IsFullAndSpace()
    {
        var inv = new Inventory(2);
        Assert.False(inv.IsFull, "empty is not full");
        Assert.Equal(100, inv.SpaceFor(Wood), "space for 100 wood");
        inv.Add(Wood, 50);
        Assert.False(inv.IsFull, "one empty slot left");
        inv.Add(Stone, 49);
        Assert.False(inv.IsFull, "stone stack not full yet");
        Assert.Equal(1, inv.SpaceFor(Stone), "space for one stone");
        Assert.Equal(0, inv.SpaceFor(Wood), "no space for wood");
        inv.Add(Stone, 1);
        Assert.True(inv.IsFull, "all stacks full");
        inv.Remove(Stone, 1);
        Assert.False(inv.IsFull, "not full after removing");
        Assert.True(new Inventory(0).IsFull, "zero slots is full");
        Assert.Equal(0, inv.SpaceFor(null), "space for null item");
    }

    static void BestTool()
    {
        var inv = With(4, (0, Wood, 5), (2, Axe, 1));
        Assert.Equal(Axe, inv.BestTool("axe")?.Id, "stone axe found");
        Assert.True(inv.BestTool("pickaxe") == null, "no pickaxe");
        Assert.True(inv.BestTool(null) == null, "null class");

        // A stronger axe from a test data set wins regardless of its slot.
        ItemDatabase.LoadFromJson("""
            [ { "id": "item.stone_axe", "category": "tool", "stackSize": 1, "toolClass": "axe", "toolPower": 1 },
              { "id": "item.iron_axe", "category": "tool", "stackSize": 1, "toolClass": "axe", "toolPower": 2.5 },
              { "id": "item.wood", "category": "resource", "stackSize": 50 } ]
            """);
        var two = With(4, (0, Axe, 1), (3, "item.iron_axe", 1), (1, Wood, 3));
        Assert.Equal("item.iron_axe", two.BestTool("axe")?.Id, "highest power wins");
        Assert.Equal("item.iron_axe", two.BestTool("AXE")?.Id, "tool class compared ignoring case");
    }

    static void ChangedEvents()
    {
        var inv = new Inventory(4);
        int events = 0;
        inv.Changed += () => events++;

        inv.Add(Wood, 120);            // spans three slots
        Assert.Equal(1, events, "one event for a multi-slot add");
        inv.Add(Wood, 0);
        inv.Add(null, 5);
        Assert.Equal(1, events, "no event for empty adds");
        inv.Add(Wood, 100);            // partly fits
        Assert.Equal(2, events, "event when part of the amount was added");
        inv.Add(Wood, 1);              // full
        Assert.Equal(2, events, "no event when nothing fits");
        inv.Remove(Wood, 60);          // spans two slots
        Assert.Equal(3, events, "one event for a multi-slot remove");
        inv.Remove(Stone, 1);
        Assert.Equal(3, events, "no event when nothing removed");
        Assert.Equal(new ItemStack(Wood, 40), inv.TakeSlot(2), "TakeSlot returns the stack");
        Assert.Equal(4, events, "event for taking a filled slot");
        inv.TakeSlot(2);
        Assert.Equal(4, events, "no event for taking an empty slot");
        var data = inv.ToData();
        inv.LoadData(data);
        Assert.Equal(4, events, "no event when loading identical content");
        inv.LoadData(Array.Empty<SlotData>());
        Assert.Equal(5, events, "one event when loading replaces content");
        inv.Split(0);
        Assert.Equal(5, events, "no event for a failed split");
    }

    static void RoundTrip()
    {
        var inv = With(6, (0, Axe, 1), (2, Wood, 37), (3, Unknown, 9), (5, SapB, 4));
        var data = inv.ToData();
        Assert.Equal(4, data.Count, "only filled slots serialised");
        Assert.Equal(2, data[1].Slot, "slot index kept");

        var opts = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        string json = JsonSerializer.Serialize(data, opts);
        Assert.True(json.Contains("\"slot\":2") && json.Contains("\"item\":\"item.wood\""), "camelCase slot data");
        var back = JsonSerializer.Deserialize<List<SlotData>>(json, opts);

        var copy = new Inventory(6);
        copy.LoadData(back);
        for (int i = 0; i < 6; i++) Assert.Equal(inv[i], copy[i], $"slot {i} equal after round trip");
        Assert.Equal(9, copy.Count(Unknown), "unknown item kept with its count");

        var small = new Inventory(3);
        small.LoadData(new[]
        {
            new SlotData { Slot = -1, Item = Wood, Count = 5 },
            new SlotData { Slot = 3, Item = Wood, Count = 5 },
            new SlotData { Slot = 1, Item = Stone, Count = 0 },
            new SlotData { Slot = 2, Item = "", Count = 5 },
            null,
            new SlotData { Slot = 0, Item = Stone, Count = 7 },
        });
        Assert.Equal(1, small.ToData().Count, "out-of-range, empty and null entries ignored");
        Slot(small, 0, Stone, 7);
        small.LoadData(null);
        Assert.Equal(0, small.ToData().Count, "null data clears");
    }

    static void Robustness()
    {
        var inv = new Inventory(2);
        Assert.Equal(ItemStack.Empty, inv[-1], "negative index is Empty");
        Assert.Equal(ItemStack.Empty, inv[2], "index past the end is Empty");
        Assert.Equal(ItemStack.Empty, inv.TakeSlot(5), "TakeSlot out of range");
        Assert.Equal(0, inv.Count(null), "count of null");
        Assert.Throws<ArgumentOutOfRangeException>(() => new Inventory(-1), "negative slot count");
        Assert.Equal(-1, With(1, (0, Wood, 1)).FirstEmptySlot(), "no empty slot");
    }
}
