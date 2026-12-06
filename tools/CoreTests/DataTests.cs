using System;
using System.Linq;
using System.Text.Json;
using ModularSandbox.Game;

namespace ModularSandbox.CoreTests;

/// <summary>The real data files and the JSON loaders.</summary>
public static class DataTests
{
    public static void Register(Action<string, Action> add)
    {
        add("data: items.json loads with the expected items", ItemsFile);
        add("data: resources.json loads with the expected resources", ResourcesFile);
        add("data: balancing.json loads with the expected values", BalancingFile);
        add("data: drops and start kit reference known items", References);
        add("data: item loader accepts arrays, skips bad entries, keeps old data on broken JSON", ItemLoaderRobustness);
        add("data: balancing defaults and sanitizing", BalancingSanitizing);
    }

    static void ItemsFile()
    {
        Assert.True(ItemDatabase.All.Count >= 17, "item count (stage 23+ adds items)");
        Assert.Equal(0, ItemDatabase.Warnings.Count, "item warnings: " + string.Join("; ", ItemDatabase.Warnings));

        Expect("item.wood", "Holz", "resource", 50, "wood.png");
        Expect("item.sticks", "Äste", "resource", 50, "sticks.png");
        Expect("item.resin", "Harz", "resource", 30, "resin.png");
        Expect("item.stone", "Stein", "resource", 50, "stone.png");
        Expect("item.flint", "Feuerstein", "resource", 30, "flint.png");
        Expect("item.sapling_broadleaf", "Laubbaum-Setzling", "seed", 20, "sapling_broadleaf.png");
        Expect("item.sapling_conifer", "Nadelbaum-Setzling", "seed", 20, "sapling_conifer.png");
        var axe = Expect("item.stone_axe", "Steinaxt", "tool", 1, "stone_axe.png");
        var pick = Expect("item.stone_pickaxe", "Steinspitzhacke", "tool", 1, "stone_pickaxe.png");
        Assert.Equal("axe", axe.ToolClass, "axe tool class");
        Assert.Equal(1f, axe.ToolPower, "axe power");
        Assert.Equal("pickaxe", pick.ToolClass, "pickaxe tool class");
        Assert.Equal(1f, pick.ToolPower, "pickaxe power");
        Assert.True(ItemDatabase.Get("item.wood").ToolClass == null, "wood is no tool");

        foreach (var def in ItemDatabase.All)
            Assert.True(def.Description.Length > 10 && def.Description.EndsWith("."), $"{def.Id}: German one-sentence description");

        Assert.True(ItemDatabase.Get("mod.unknown") == null, "unknown item → null");
        Assert.True(ItemDatabase.Get(null) == null, "null id → null");
        Assert.Equal(1, ItemDatabase.StackSizeOf("mod.unknown"), "unknown item stack size");
        Assert.Equal("mod.unknown", ItemDatabase.NameOf("mod.unknown"), "unknown item name is its id");
    }

    static ItemDef Expect(string id, string name, string category, int stack, string icon)
    {
        var def = ItemDatabase.Get(id);
        Assert.True(def != null, $"{id} exists");
        Assert.Equal(name, def.Name, $"{id} name");
        Assert.Equal(category, def.Category, $"{id} category");
        Assert.Equal(stack, def.StackSize, $"{id} stack size");
        Assert.Equal(icon, def.Icon, $"{id} icon");
        return def;
    }

    static void ResourcesFile()
    {
        Assert.Equal(3, ResourceDatabase.All.Count, "resource count");
        Assert.Equal(0, ResourceDatabase.Warnings.Count, "resource warnings: " + string.Join("; ", ResourceDatabase.Warnings));

        var bl = ResourceDatabase.Get(ResourceDatabase.BroadleafTree);
        Assert.Equal("Laubbaum", bl.Name, "broadleaf name");
        Assert.Equal("fällen", bl.Verb, "broadleaf verb");
        Assert.Equal("axe", bl.ToolClass, "broadleaf tool");
        Assert.Equal(0.9f, bl.SecondsPerUnit, "broadleaf seconds");
        Assert.Equal(1f, bl.UnitsBase, "broadleaf units base");
        Assert.Equal(4f, bl.UnitsPerScale, "broadleaf units per scale");
        Drop(bl.PerUnit, 0, "item.wood", 1, 2, 1f);
        Assert.Equal(3, bl.OnDepleted.Count, "broadleaf onDepleted count");
        Drop(bl.OnDepleted, 0, "item.sticks", 2, 4, 1f);
        Drop(bl.OnDepleted, 1, "item.sapling_broadleaf", 1, 1, 1f); // 0.34: always (regrowth from the bag)
        Assert.Equal(0f, bl.RegenPerHourMax, "broadleaf never regrows (K18)");

        var co = ResourceDatabase.Get(ResourceDatabase.ConiferTree);
        Assert.Equal("Nadelbaum", co.Name, "conifer name");
        Assert.Equal("fällen", co.Verb, "conifer verb");
        Assert.Equal(0.9f, co.SecondsPerUnit, "conifer seconds");
        Assert.Equal(4f, co.UnitsPerScale, "conifer units per scale");
        Drop(co.PerUnit, 0, "item.wood", 1, 2, 1f);
        Assert.Equal(3, co.OnDepleted.Count, "conifer onDepleted count (0.12: no pine nuts)");
        Drop(co.OnDepleted, 0, "item.sticks", 1, 3, 1f);
        Drop(co.OnDepleted, 1, "item.resin", 1, 2, 0.5f);
        Drop(co.OnDepleted, 2, "item.sapling_conifer", 1, 1, 1f); // 0.34: always
        Assert.Equal(0f, co.RegenPerHourMax, "conifer never regrows (K18)");

        var rock = ResourceDatabase.Get(ResourceDatabase.Rock);
        Assert.Equal("Felsen", rock.Name, "rock name");
        Assert.Equal("abbauen", rock.Verb, "rock verb");
        Assert.Equal("pickaxe", rock.ToolClass, "rock tool");
        Assert.Equal(1f, rock.SecondsPerUnit, "rock seconds");
        Assert.Equal(6f, rock.UnitsPerScale, "rock units per scale");
        Assert.Equal(2, rock.PerUnit.Count, "rock perUnit count");
        Drop(rock.PerUnit, 0, "item.stone", 1, 2, 1f);
        Drop(rock.PerUnit, 1, "item.flint", 1, 1, 0.12f);
        Drop(rock.OnDepleted, 0, "item.stone", 1, 2, 1f);
        Assert.Equal(0.5f, rock.RegenPerHourMin, "rock regen min");
        Assert.Equal(2.0f, rock.RegenPerHourMax, "rock regen max");
    }

    static void Drop(System.Collections.Generic.List<DropDef> list, int i, string item, int min, int max, float chance)
    {
        Assert.True(list.Count > i, $"drop #{i} exists");
        var d = list[i];
        Assert.Equal(item, d.Item, $"drop #{i} item");
        Assert.Equal(min, d.Min, $"{item} min");
        Assert.Equal(max, d.Max, $"{item} max");
        Assert.Equal(chance, d.Chance, $"{item} chance");
    }

    static void BalancingFile()
    {
        var b = Balancing.Current;
        Assert.Equal(24, b.InventorySlots, "inventory slots");
        Assert.Equal(0.7f, b.GatherReach, "gather reach");
        Assert.Equal(1.3f, b.PickupRadius, "pickup radius");
        Assert.Equal(1f, b.RegenMultiplier, "regen multiplier");
        Assert.Equal("exhaustible", b.ResourceMode, "resource mode");
        Assert.False(b.UnlimitedResources, "not unlimited");
        Assert.Equal(3, b.StartKit.Count, "start kit entries");
        Assert.Equal("item.stone_axe", b.StartKit[0].Item, "start kit axe");
        Assert.Equal(1, b.StartKit[0].Count, "start kit axe count");
        Assert.Equal("item.stone_pickaxe", b.StartKit[1].Item, "start kit pickaxe");

        var inv = new Inventory(b.InventorySlots);
        inv.LoadData(b.StartKit);
        Assert.Equal(1, inv.Count("item.stone_axe"), "start kit via LoadData: axe");
        Assert.Equal(1, inv.Count("item.stone_pickaxe"), "start kit via LoadData: pickaxe");
    }

    static void References()
    {
        foreach (var r in ResourceDatabase.All)
        {
            foreach (var d in r.PerUnit.Concat(r.OnDepleted))
                Assert.True(ItemDatabase.Get(d.Item) != null, $"{r.Id}: drop item {d.Item} is known");
            Assert.True(ItemDatabase.All.Any(i => i.ToolClass == r.ToolClass), $"{r.Id}: a tool of class {r.ToolClass} exists");
        }
        foreach (var s in Balancing.Current.StartKit)
            Assert.True(ItemDatabase.Get(s.Item) != null, $"start kit item {s.Item} is known");
    }

    static void ItemLoaderRobustness()
    {
        ItemDatabase.LoadFromJson("""
            // comment
            [ { "id": "a", "Name": "Alpha", "stackSize": 0 },
              { "name": "no id" },
              { "id": "b", "category": "Tool", "toolClass": " Axe ", "toolPower": -1 },
              { "id": "a", "name": "Alpha 2", "stackSize": 7 }, ]
            """);
        Assert.Equal(2, ItemDatabase.All.Count, "two valid ids");
        Assert.Equal("Alpha 2", ItemDatabase.Get("a").Name, "later duplicate wins");
        Assert.Equal(7, ItemDatabase.Get("a").StackSize, "later duplicate stack size");
        Assert.Equal("tool", ItemDatabase.Get("b").Category, "category normalised");
        Assert.Equal("axe", ItemDatabase.Get("b").ToolClass, "tool class normalised");
        Assert.Equal(1f, ItemDatabase.Get("b").ToolPower, "invalid tool power → 1");
        Assert.True(ItemDatabase.Warnings.Count >= 3, "warnings for missing id, duplicate, bad power");

        ItemDatabase.LoadFromJson("{ \"items\": [ { \"id\": \"x\", \"stackSize\": 0 } ] }");
        Assert.Equal(1, ItemDatabase.Get("x").StackSize, "stack size < 1 corrected to 1");

        Assert.Throws<JsonException>(() => ItemDatabase.LoadFromJson("{ broken"), "malformed JSON throws");
        Assert.True(ItemDatabase.Get("x") != null, "old definitions kept after broken JSON");
        Assert.Throws<JsonException>(() => ItemDatabase.LoadFromJson("{ \"other\": [] }"), "object without items throws");

        // An entry with a wrong type is skipped, the rest loads.
        ItemDatabase.LoadFromJson("[ { \"id\": \"ok\" }, { \"id\": \"bad\", \"stackSize\": \"many\" } ]");
        Assert.True(ItemDatabase.Get("ok") != null && ItemDatabase.Get("bad") == null, "bad entry skipped, good entry kept");
    }

    static void BalancingSanitizing()
    {
        var d = Balancing.FromJson("");
        Assert.Equal(24, d.InventorySlots, "empty text gives defaults");
        Assert.Equal("exhaustible", d.ResourceMode, "default mode");

        var b = Balancing.FromJson("{ \"InventorySlots\": -5, \"resourceMode\": \"Unbegrenzt\", \"pickupRadius\": -1, \"startKit\": [ {\"item\":\"\",\"count\":3}, {\"item\":\"item.wood\",\"count\":5} ], }");
        Assert.Equal(24, b.InventorySlots, "invalid slot count → default");
        Assert.Equal(1.3f, b.PickupRadius, "negative radius → default");
        Assert.True(b.UnlimitedResources, "German 'unbegrenzt' accepted");
        Assert.Equal(1, b.StartKit.Count, "empty start kit entries dropped");

        var u = Balancing.FromJson("{ \"resourceMode\": \"unlimited\", \"regenMultiplier\": 2.5 }");
        Assert.True(u.UnlimitedResources, "unlimited mode");
        Assert.Equal(2.5f, u.RegenMultiplier, "regen multiplier read");
        Assert.Throws<JsonException>(() => Balancing.FromJson("{ \"inventorySlots\": "), "malformed balancing throws");
    }
}
