using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ModularSandbox.Game;

namespace ModularSandbox.CoreTests;

public static class PileTests
{
    const string Wood = "item.wood", Stone = "item.stone", Flint = "item.flint";

    public static void Register(Action<string, Action> add)
    {
        add("piles: drop creates piles, joins piles within 1 m, merges by item", DropAndMerge);
        add("piles: TakeInto moves what fits, removes empty piles", TakeInto);
        add("piles: Near sorted by distance", Near);
        add("piles: save/load round trip, ids never reused", SaveLoad);
        add("piles: corrupt or newer file is skipped and kept as a copy", CorruptFile);
        add("piles: Upsert with the server id, Remove, ReplaceAll keep objects and NextId (multiplayer)", Mirror);
    }

    static void DropAndMerge()
    {
        var store = new PileStore();
        int added = 0, changed = 0;
        store.Added += _ => added++;
        store.Changed += _ => changed++;

        var p1 = store.Drop(10, 10, new[] { new ItemStack(Wood, 5), new ItemStack(Stone, 2), new ItemStack(Wood, 1), ItemStack.Empty });
        Assert.Equal(1L, p1.Id, "first id");
        Assert.Equal(1, added, "Added raised");
        Assert.Equal(2, p1.Items.Count, "wood merged inside the drop");
        Assert.Equal(6, p1.Items.Single(e => e.Item == Wood).Count, "6 wood");

        var joined = store.Drop(10.6, 10.7, new[] { new ItemStack(Wood, 3), new ItemStack(Flint, 1) });
        Assert.True(ReferenceEquals(p1, joined), "drop within 1 m joins the pile");
        Assert.Equal(1, changed, "Changed raised for the join");
        Assert.Equal(9, p1.Items.Single(e => e.Item == Wood).Count, "wood merged into the pile");
        Assert.Equal(3, p1.Items.Count, "flint appended");
        Assert.True(p1.Items.Select(e => e.Slot).SequenceEqual(new[] { 0, 1, 2 }), "slot indices are positions");
        Assert.Equal(10.0, p1.X, "pile keeps its position");

        var p2 = store.Drop(11.2, 10, new[] { new ItemStack(Stone, 1) }); // 1.2 m away
        Assert.Equal(2L, p2.Id, "second pile");
        Assert.Equal(2, store.All.Count, "two piles");

        var big = store.Drop(11.2, 10.1, new[] { new ItemStack(Wood, 500) });
        Assert.True(ReferenceEquals(big, p2), "joins the nearest pile");
        Assert.Equal(500, p2.Items.Single(e => e.Item == Wood).Count, "no stack limit in piles");

        Assert.True(store.Drop(0, 0, new[] { ItemStack.Empty, new ItemStack(Wood, 0) }) == null, "nothing to drop → null");
        Assert.True(store.Drop(0, 0, null) == null, "null → null");
        Assert.Equal(2, added, "no pile for empty drops");
    }

    static void TakeInto()
    {
        var store = new PileStore();
        int removed = 0, changed = 0;
        store.Removed += _ => removed++;
        store.Changed += _ => changed++;
        var pile = store.Drop(0, 0, new[] { new ItemStack(Wood, 8), new ItemStack(Stone, 2) });

        var inv = new Inventory(1);
        inv.Add(Wood, 45);
        var moved = store.TakeInto(pile, inv);
        Assert.Equal(1, moved.Count, "only wood moved");
        Assert.Equal(new ItemStack(Wood, 5), moved[0], "5 wood fit");
        Assert.Equal(50, inv.Count(Wood), "inventory full");
        Assert.Equal(1, changed, "pile Changed");
        Assert.Equal(0, removed, "pile not removed");
        Assert.Equal(3, pile.Items.Single(e => e.Item == Wood).Count, "3 wood left on the ground");

        Assert.Equal(0, store.TakeInto(pile, inv).Count, "nothing fits");
        Assert.Equal(1, changed, "no Changed when nothing moved");

        var bag = new Inventory(4);
        moved = store.TakeInto(pile, bag);
        Assert.Equal(2, moved.Count, "rest moved");
        Assert.Equal(3, bag.Count(Wood), "wood picked up");
        Assert.Equal(2, bag.Count(Stone), "stone picked up");
        Assert.Equal(1, removed, "empty pile removed");
        Assert.Equal(0, store.All.Count, "store empty");
        Assert.Equal(0, store.TakeInto(pile, bag).Count, "removed pile gives nothing");
        Assert.Equal(0, store.TakeInto(null, bag).Count, "null pile gives nothing");

        // All is a snapshot: picking everything up while iterating it is safe.
        for (int i = 0; i < 5; i++) store.Drop(i * 3, 0, new[] { new ItemStack(Stone, 1) });
        var big = new Inventory(10);
        foreach (var p in store.All) store.TakeInto(p, big);
        Assert.Equal(0, store.All.Count, "all piles picked up");
        Assert.Equal(5, big.Count(Stone), "stones collected");
    }

    static void Near()
    {
        var store = new PileStore();
        var far = store.Drop(5, 0, new[] { new ItemStack(Wood, 1) });
        var close = store.Drop(2, 0, new[] { new ItemStack(Wood, 1) });
        var mid = store.Drop(-3.5, 0, new[] { new ItemStack(Wood, 1) });
        store.Drop(50, 50, new[] { new ItemStack(Wood, 1) });
        var near = store.Near(0, 0, 5).ToList();
        Assert.True(near.SequenceEqual(new[] { close, mid, far }), "closest first, radius inclusive");
        Assert.Equal(0, store.Near(0, 0, 1).Count(), "none within 1 m");
    }

    static void SaveLoad()
    {
        string folder = Program.NewTempFolder("entities");
        var store = new PileStore();
        var keep = store.Drop(1.25, -7.5, new[] { new ItemStack(Wood, 12), new ItemStack(Flint, 1) });
        var gone = store.Drop(40, 40, new[] { new ItemStack(Stone, 3) });
        store.TakeInto(gone, new Inventory(5));
        Assert.Equal(1, store.All.Count, "one pile left");
        store.Save(folder);
        Assert.True(store.LastError == null, "save ok: " + store.LastError);

        string path = Path.Combine(folder, "item_piles.json");
        using (var doc = JsonDocument.Parse(File.ReadAllText(path)))
        {
            var root = doc.RootElement;
            Assert.Equal(1, root.GetProperty("version").GetInt32(), "version");
            Assert.Equal(3L, root.GetProperty("nextId").GetInt64(), "nextId persisted");
            var p = root.GetProperty("piles")[0];
            Assert.Equal(1L, p.GetProperty("id").GetInt64(), "pile id");
            Assert.Equal(1.25, p.GetProperty("x").GetDouble(), "x");
            Assert.Equal(-7.5, p.GetProperty("z").GetDouble(), "z");
            Assert.Equal("item.wood", p.GetProperty("items")[0].GetProperty("item").GetString(), "items");
        }
        Assert.Equal(0, Directory.GetFiles(folder, "*.tmp").Length, "no temp file left");

        var loaded = new PileStore();
        int events = 0;
        loaded.Added += _ => events++;
        loaded.Load(folder);
        Assert.True(loaded.LastError == null, "load ok: " + loaded.LastError);
        Assert.Equal(0, events, "load raises no events");
        Assert.Equal(1, loaded.All.Count, "one pile loaded");
        var p1 = loaded.All.Single();
        Assert.Equal(keep.Id, p1.Id, "id kept");
        Assert.Equal(12, p1.Items.Single(e => e.Item == Wood).Count, "wood kept");
        Assert.Equal(1, p1.Items.Single(e => e.Item == Flint).Count, "flint kept");
        Assert.Equal(3L, loaded.NextId, "next id kept");
        Assert.True(loaded.Get(1) == p1, "Get by id");

        var fresh = loaded.Drop(100, 100, new[] { new ItemStack(Wood, 1) });
        Assert.Equal(3L, fresh.Id, "id 2 (removed pile) is never reused");
        loaded.TakeInto(fresh, new Inventory(1));
        loaded.Save(folder);
        var again = new PileStore();
        again.Load(folder);
        Assert.Equal(4L, again.Drop(-100, -100, new[] { new ItemStack(Wood, 1) }).Id, "ids keep growing across saves");

        // Duplicate or missing ids and a too small nextId in a hand-edited file are repaired.
        File.WriteAllText(path, """
            { "version": 1, "nextId": 1, "piles": [
              { "id": 5, "x": 0, "z": 0, "items": [ { "item": "item.wood", "count": 2 }, { "item": "item.wood", "count": 3 } ] },
              { "id": 5, "x": 9, "z": 9, "items": [ { "item": "item.stone", "count": 1 } ] },
              { "id": 7, "x": 3, "z": 3, "items": [ { "item": "item.stone", "count": 0 } ] },
            ] }
            """);
        var repaired = new PileStore();
        repaired.Load(folder);
        Assert.Equal(2, repaired.All.Count, "empty pile dropped");
        Assert.Equal(5, repaired.Get(5).Items.Single().Count, "duplicate entries merged");
        Assert.Equal(2, repaired.All.Select(p => p.Id).Distinct().Count(), "ids unique");
        Assert.True(repaired.NextId > repaired.All.Max(p => p.Id), "next id above all ids");
    }

    static void CorruptFile()
    {
        string folder = Program.NewTempFolder("entities_bad");
        string path = Path.Combine(folder, "item_piles.json");
        File.WriteAllText(path, "{ \"version\": 1, \"nextId\": 4, \"piles\": [ { \"id\": ");
        var store = new PileStore();
        store.Load(folder);
        Assert.True(store.LastError != null, "corrupt file reported");
        Assert.Equal(0, store.All.Count, "no piles");
        store.Drop(0, 0, new[] { new ItemStack(Wood, 1) });
        store.Save(folder);
        Assert.True(store.LastError == null, "save ok: " + store.LastError);
        Assert.True(File.Exists(path + ".unreadable"), "copy of the unreadable file kept");

        File.WriteAllText(path, "{ \"version\": 2, \"nextId\": 4, \"piles\": [] }");
        var newer = new PileStore();
        newer.Load(folder);
        Assert.True(newer.LastError != null && newer.LastError.Contains("newer"), "newer version reported");

        var none = new PileStore();
        none.Load(Path.Combine(folder, "missing"));
        Assert.True(none.LastError == null && none.All.Count == 0 && none.NextId == 1, "missing file = empty store");
    }

    static void Mirror()
    {
        var store = new PileStore();
        var events = new List<string>();
        store.Added += p => events.Add($"+{p.Id}");
        store.Changed += p => events.Add($"~{p.Id}");
        store.Removed += p => events.Add($"-{p.Id}");

        var sent = new ItemPile { Id = 7, X = 3, Z = 4, Items = { new SlotData { Item = Wood, Count = 5 }, new SlotData { Item = Wood, Count = 2 }, new SlotData { Item = Stone, Count = 0 } } };
        var stored = store.Upsert(sent);
        Assert.True(stored != null && !ReferenceEquals(stored, sent), "a copy is stored");
        Assert.Equal(7L, stored.Id, "server id kept");
        Assert.Equal(1, stored.Items.Count, "entries merged, empty ones dropped");
        Assert.Equal(7, stored.Items[0].Count, "7 wood");
        Assert.Equal(8L, store.NextId, "NextId above the server id");
        sent.Items[0].Count = 99;
        Assert.Equal(7, store.Get(7).Items[0].Count, "the argument is not shared");

        var update = new ItemPile { Id = 7, X = 3, Z = 4, Items = { new SlotData { Item = Stone, Count = 2 } } };
        var again = store.Upsert(update);
        Assert.True(ReferenceEquals(again, stored), "same object for a known id");
        Assert.Equal(Stone, stored.Items.Single().Item, "content replaced");
        Assert.Equal("+7 ~7", string.Join(" ", events), "Added, then Changed");

        Assert.True(store.Upsert(new ItemPile { Id = 0, Items = { new SlotData { Item = Wood, Count = 1 } } }) == null, "id 0 refused");
        Assert.True(store.Upsert(new ItemPile { Id = 7 }) == null, "empty upsert removes");
        Assert.True(store.Get(7) == null && events.Last() == "-7", "removed with event");
        Assert.False(store.Remove(7), "unknown id: false");

        var a = store.Upsert(new ItemPile { Id = 2, X = 0, Z = 0, Items = { new SlotData { Item = Wood, Count = 1 } } });
        store.Upsert(new ItemPile { Id = 3, X = 5, Z = 0, Items = { new SlotData { Item = Wood, Count = 1 } } });
        Assert.True(store.Remove(3) && store.Get(3) == null, "Remove by id");
        var fresh = store.Drop(50, 50, new[] { new ItemStack(Flint, 1) });
        Assert.Equal(8L, fresh.Id, "a local drop never reuses a server id");

        events.Clear();
        store.ReplaceAll(new[]
        {
            new ItemPile { Id = 2, X = 0, Z = 0, Items = { new SlotData { Item = Wood, Count = 4 } } },
            new ItemPile { Id = 20, X = 9, Z = 9, Items = { new SlotData { Item = Stone, Count = 1 } } },
        });
        Assert.Equal("-8 ~2 +20", string.Join(" ", events), "missing removed, known changed, new added");
        Assert.True(ReferenceEquals(store.Get(2), a) && a.Items[0].Count == 4, "known pile keeps its object");
        Assert.Equal(2, store.All.Count, "two piles");
        Assert.Equal(21L, store.NextId, "NextId follows the highest id");
        store.ReplaceAll(null);
        Assert.Equal(0, store.All.Count, "null clears");
    }
}
