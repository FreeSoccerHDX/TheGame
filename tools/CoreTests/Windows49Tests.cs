using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.CoreTests;

/// <summary>0.49 windows: effect texts stay whole, what the hero keeps, names on the map, amount of troops, ore colours.</summary>
public static class Windows49Tests
{
    public static void Register(Action<string, Action> add)
    {
        add("windows49: no effect text is torn inside a bracket or a sentence", WholeTexts);
        add("windows49: \"Alles einlagern\" keeps provisions, one weapon of a kind, arrows, runes and the best tool", Keep);
        add("windows49: names on the map never cover another; the higher priority stays, the hovered one shows", MapLabels);
        add("windows49: troops: most that can be queued (queue, homes, material)", TrainMax);
        add("windows49: the ore layer colours places worth a mine only", OreColours);
    }

    static bool Balanced(string s)
    {
        int depth = 0;
        foreach (char c in s ?? "")
        {
            if (c == '(') depth++;
            if (c == ')' && --depth < 0) return false;
        }
        return depth == 0;
    }

    static void WholeTexts()
    {
        void Check(string where, TableRow r) => Assert.True(Balanced(r.Label) && Balanced(r.Value), $"{where}: '{r.Label}' | '{r.Value}' torn");
        foreach (var t in TechDatabase.All)
        {
            foreach (var r in TableRules.TechRows(t)) Check(t.Id, r);
            foreach (string line in TechRules.EffectLines(t)) Check(t.Id, TableRules.FromText(line));
        }
        foreach (string text in new[] { "Lager fasst mehr (Stufe 2: 100 → 150)", "Neue Truppe (ab Stufe 3)" })
            Assert.True(Balanced(TableRules.FromText(text).Label), text);
    }

    static void Keep()
    {
        var inv = new Inventory(24);
        inv.Add("item.wood", 30);
        inv.Add("item.apple", 60);
        inv.Add(GearRules.Arrows, 120);
        int stack = ItemDatabase.StackSizeOf("item.apple");
        Assert.Equal(Math.Min(60, stack), HeroKeepRules.Keep(inv, "item.apple", true), "one stack of apples stays");
        Assert.Equal(0, HeroKeepRules.Keep(inv, "item.apple", false), "nothing with the setting off");
        Assert.Equal(0, HeroKeepRules.Keep(inv, "item.wood", true), "wood goes");
        Assert.Equal(Math.Min(120, ItemDatabase.StackSizeOf(GearRules.Arrows)), HeroKeepRules.Keep(inv, GearRules.Arrows, true), "one stack of arrows");
        var plan = HeroKeepRules.ChestPlan(inv, true, null);
        int Put(string item) => plan.Where(p => inv[p.Slot].Item == item).Sum(p => p.Count);
        Assert.Equal(30, Put("item.wood"), "all wood into the chest");
        Assert.Equal(60 - Math.Min(60, stack), Put("item.apple"), "apples beyond one stack");
        Assert.Equal(60, HeroKeepRules.ChestPlan(inv, false, null).Where(p => inv[p.Slot].Item == "item.apple").Sum(p => p.Count), "all apples with the setting off");
        Assert.Equal(0, HeroKeepRules.ChestPlan(inv, true, i => i != "item.wood").Count(p => inv[p.Slot].Item == "item.wood"), "what the building refuses stays");
        var weapon = ItemDatabase.All.First(d => GearRules.IsVillageWeapon(d.Id)).Id;
        inv.Add(weapon, 1);
        inv.Add(weapon, 1);
        Assert.Equal(1, HeroKeepRules.Keep(inv, weapon, true), "one weapon of a kind");
    }

    static void MapLabels()
    {
        var rnd = new Random(7);
        for (int round = 0; round < 40; round++)
        {
            var spots = Enumerable.Range(0, 40).Select(_ => new MapLabelRules.Spot(rnd.Next(0, 900), rnd.Next(0, 500), 7, rnd.Next(40, 180), 18, rnd.Next(0, 5))).ToList();
            var boxes = MapLabelRules.Place(spots, -1, 900, 500).Where(b => b != null).Select(b => b.Value).ToList();
            for (int i = 0; i < boxes.Count; i++)
            for (int j = i + 1; j < boxes.Count; j++) Assert.True(!boxes[i].Hits(boxes[j]), $"round {round}: names {i} and {j} overlap");
            Assert.True(boxes.Count > 5, "most of the free ones are shown");
        }
        // Five markers on one point: the most important keeps its name; with the mouse on a point the hovered one has it.
        var heap = Enumerable.Range(0, 5).Select(i => new MapLabelRules.Spot(200 + i * 3, 100, 7, 120, 18, i)).ToList();
        Assert.True(MapLabelRules.Place(heap, -1, 400, 200)[4] != null, "highest priority shown");
        Assert.True(MapLabelRules.Place(heap, 0, 400, 200)[0] != null, "hovered shown");
        Assert.Equal(0, MapLabelRules.At(heap, 197, 100), "nearest marker under the mouse");
        Assert.Equal(-1, MapLabelRules.At(heap, 300, 20), "no marker there");
    }

    static void TrainMax()
    {
        var def = MilitaryRules.TrainedAt(MilitaryRules.Barracks).First();
        int Max(int queued, int people, int cap, int each) => MilitaryRules.TrainMax(def, queued, people, queued, cap, new PaySource(_ => each, null));
        Assert.Equal(MilitaryRules.MaxQueue, Max(0, 0, 100, 100000), "a whole queue");
        Assert.Equal(MilitaryRules.MaxQueue - 7, Max(7, 0, 100, 100000), "free places in the queue");
        Assert.Equal(3, Max(0, 7, 10, 100000), "free homes");
        Assert.Equal(0, Max(0, 0, 100, 0), "no material");
        int most = def.Cost.Max(c => c.Amount);
        Assert.Equal(2, Max(0, 0, 100, most * 2 + (most > 1 ? 1 : 0)), "material for two");
    }

    static void OreColours()
    {
        Assert.Equal(0f, VeinRules.MapStrength(0.19), "poor ground stays plain");
        Assert.True(VeinRules.MapStrength(VeinRules.MapMinShare) > 0f, "worth a mine: coloured");
        Assert.Near(1, VeinRules.MapStrength(VeinRules.MaxShare), 1e-6, "richest = strongest");
        int all = 0, coloured = 0;
        for (int x = 0; x < 1200; x += 6)
        for (int z = 0; z < 1200; z += 6)
        {
            all++;
            if (VeinRules.MapStrength(VeinRules.At(4242, x, z).Share) > 0) coloured++;
        }
        Assert.True(coloured > all / 50 && coloured < all * 0.45, $"part of the map is coloured ({coloured} of {all})");
    }
}
