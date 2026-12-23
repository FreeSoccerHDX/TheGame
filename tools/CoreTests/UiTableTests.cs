using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.36 (agent D, playtest display feedback): cost/effect table rows (colour by meaning: less thirst is good), research
/// effects with real totals ("Tragekraft 10 → 15"), food per piece, inside texts by building type, health rate text,
/// population and idle wording, the lowered meat and egg values.
/// </summary>
public static class UiTableTests
{
    public static void Register(Action<string, Action> add)
    {
        add("ui 0.36: table rows – green/red by meaning (−5 Durst green), costs 'Bogen 0/1' red, text parsing", Rows);
        add("ui 0.36: research shows real totals (Tragekraft 10 → 15, Sammeln 100 % → 115 %)", ResearchTotals);
        add("ui 0.36: food per piece, meat/egg balance, inside texts, health rate, population and idle wording", Texts);
    }

    static void Rows()
    {
        Assert.Equal(RowTone.Good, TableRules.ToneOf("Durst", -5), "less thirst is good");
        Assert.Equal(RowTone.Bad, TableRules.ToneOf("Durst", 5), "more thirst is bad");
        Assert.Equal(RowTone.Good, TableRules.ToneOf("Rüstung", 3), "more armour is good");
        Assert.Equal(RowTone.Bad, TableRules.ToneOf("Unterhalt", 2), "more upkeep is bad");
        Assert.Equal(RowTone.Neutral, TableRules.ToneOf("Rüstung", 0), "no change is neutral");

        var cost = new List<BuildCost> { new() { Item = "item.wood", Amount = 3 }, new() { Item = "item.bow", Amount = 1 } };
        var rows = TableRules.CostRows(cost, item => item == "item.wood" ? 10 : 0);
        Assert.Equal(2, rows.Count, "two cost rows");
        Assert.Equal(new TableRow(ItemDatabase.NameOf("item.wood"), "3", RowTone.Good), rows[0], "enough wood: amount, green");
        Assert.Equal("0/1", rows[1].Value, "missing bow: have/need");
        Assert.Equal(RowTone.Bad, rows[1].Tone, "missing bow is red");
        Assert.False(TableRules.AllThere(rows), "not all there");
        Assert.Equal(RowTone.Neutral, TableRules.CostRows(cost, null)[1].Tone, "unknown stock: neutral");

        var food = TableRules.FoodRows(new ItemDef { Food = 12, Water = 4 });
        Assert.Equal("Durst", food[1].Label, "water row is Durst");
        Assert.Equal("−4", food[1].Value, "Durst −4");
        Assert.Equal(RowTone.Good, food[1].Tone, "−4 Durst is green");
        Assert.Equal(RowTone.Good, food[0].Tone, "+12 Sättigung is green");

        var arrow = TableRules.FromText("Arbeiter 1 → 2");
        Assert.Equal("Arbeiter", arrow.Label, "label before the numbers");
        Assert.Equal("1 → 2", arrow.Value, "value with the arrow");
        Assert.Equal(RowTone.Good, arrow.Tone, "more workers is good");
        var lead = TableRules.FromText("+15 % Sammelgeschwindigkeit");
        Assert.Equal("Sammelgeschwindigkeit", lead.Label, "leading value: label");
        Assert.Equal("+15 %", lead.Value, "leading value with %");
        var trail = TableRules.FromText("Laufgeschwindigkeit −0,3 m/s");
        Assert.Equal("Laufgeschwindigkeit", trail.Label, "trailing value: label");
        Assert.Equal(RowTone.Bad, trail.Tone, "slower is bad");
        var kw = TableRules.FromText("Leistung 50 → 70 kW");
        Assert.Equal("50 → 70 kW", kw.Value, "unit kept");
        Assert.True(TableRules.Plain(rows).Contains(": 0/1"), "plain text");
        foreach (var b in BuildingDatabase.All.Where(UpgradeRules.CanUpgrade))
        {
            var up = TableRules.UpgradeRows(new Building { Def = b.Id }, b);
            Assert.True(up.All(r => r.Value.Length > 0 && r.Label.Length > 0), $"{b.Id}: upgrade rows split into name and value ({TableRules.Plain(up)})");
        }
    }

    static void ResearchTotals()
    {
        var carry = new TechEffect { Modifier = TechRules.KeyCarry, Value = 5 };
        var row = TableRules.TechChange(carry, 0, 5);
        Assert.Equal("Tragekraft der Arbeiter", row.Label, "carry label without the value");
        Assert.Equal($"{UnitRules.CarryCapacity} → {UnitRules.CarryCapacity + 5}", row.Value, "real carry totals incl. base");
        Assert.Equal(RowTone.Good, row.Tone, "carry up is good");
        var gather = TableRules.TechChange(new TechEffect { Modifier = TechRules.KeyGather, Value = 15 }, 0, 15);
        Assert.Equal("100 % → 115 %", gather.Value, "percent totals from 100 %");
        foreach (var t in TechDatabase.All)
        {
            var rows = TableRules.TechRows(t);
            Assert.True(rows.Count >= TechRules.EffectLines(t).Count, $"{t.Id}: a row per card line");
            foreach (var e in t.Effects) Assert.True(TableRules.TechLabel(e).Length > 0 && !TableRules.TechLabel(e).StartsWith("+"), $"{t.Id}: label of {e.Modifier}");
        }
    }

    static void Texts()
    {
        Assert.Equal("Nahrung pro Stück: 10", DisplayTexts.FoodPerPiece(HerdRules.Meat), "meat per piece (0.36: 10)");
        Assert.Equal(4, VillageRules.FoodValue(HerdRules.Egg), "egg per piece (0.36: 4)");
        Assert.Equal(HerdRules.Sheep.BuyCost, HerdRules.Sheep.MeatPerAnimal * VillageRules.FoodValue(HerdRules.Meat), "a slaughtered sheep is worth its price, no food loop");
        Assert.True(HerdRules.Chickens.MeatPerAnimal * VillageRules.FoodValue(HerdRules.Meat) <= HerdRules.Chickens.BuyCost, "a hen neither");
        Assert.Equal("", DisplayTexts.FoodPerPiece("item.wood"), "wood is no food");
        Assert.True(DisplayTexts.WithFoodPerPiece("Brot ×3", "item.bread").EndsWith("\nNahrung pro Stück: 30"), "appended line");
        Assert.True(BuildingStock.Tooltip(new StockEntry("item.apple", 2, 1, 30, false), true).Contains("Nahrung pro Stück"), "flow tooltip has it");
        Assert.False(BuildingStock.Tooltip(new StockEntry("item.apple", 2, 1, 30, false), true).Contains("Klick"), "no click hint in village buildings");

        Assert.Equal("Im Turm", DisplayTexts.InsideText(BuildingDatabase.Get(DefenseRules.Watchtower)), "archer in a tower");
        Assert.Equal("In der Mine", DisplayTexts.InsideText(BuildingDatabase.Get("building.mine")), "mine");
        Assert.Equal("In der Mühle", DisplayTexts.InsideText(BuildingDatabase.Get(FoodRules.Mill)), "mill");
        Assert.Equal("Im Haus", DisplayTexts.InsideText(BuildingDatabase.Get("building.house")), "house");
        foreach (var b in BuildingDatabase.All) Assert.True(DisplayTexts.InsideText(b).Length > 2, $"{b.Id}: inside text");

        var bal = new Balancing();
        Assert.Equal(bal.HealthRegenPerSecond, DisplayTexts.HealthPerSecond(new PlayerVitals { Food = 80, Water = 80, Health = 50 }, bal), "regenerating");
        Assert.Equal(0f, DisplayTexts.HealthPerSecond(new PlayerVitals { Food = 80, Water = 80, Health = PlayerVitals.Max }, bal), "full: no rate");
        Assert.True(DisplayTexts.HealthPerSecond(new PlayerVitals { Food = 0, Water = 80, Health = 50 }, bal) < 0, "starving: loss");
        Assert.Equal("+0,1/s", DisplayTexts.RateText(0.1f), "regen text");
        Assert.Equal("+0,2/s", DisplayTexts.RateText(0.1f, 2f), "scaled to the shown maximum");
        Assert.Equal("−0,5/s", DisplayTexts.RateText(-0.5f), "loss text");
        Assert.Equal("", DisplayTexts.RateText(0f), "hidden at 0");

        Assert.Equal("Arbeiter 14 · Soldaten 1 · Plätze 15/20", DisplayTexts.Population(15, 1, 20), "population with soldiers");
        Assert.Equal("Arbeiter 15 · Plätze 15/20", DisplayTexts.Population(15, 0, 20), "population without soldiers");
        Assert.Equal("Untätige Arbeiter: 0", DisplayTexts.IdleText(0), "idle zero stays");
        Assert.True(DisplayTexts.WaitingText(1).Contains("1 Arbeiter wartet") && DisplayTexts.WaitingText(2).Contains("2 Arbeiter warten"), "waiting ones");
    }
}
