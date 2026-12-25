using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.51 (package C): what gold is for - coils, gears and steel from the traders, the sky rings of the Weltenuhr; no trade loop, always reachable.</summary>
public static class Gold51Tests
{
    const string Gold = OreMapRules.Gold, Coil = IndustryRules46.Coil, Gear = IndustryRules46.Gear, Steel = IndustryRules46.Steel;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("gold51: coils, gears and steel of the traders and the sky rings of the Weltenuhr cost gold; the texts say so", Uses);
        add("gold51: a trade takes gold from the stockpile and gives gears and steel", Trades);
        add("gold51: no way of trading and crafting turns gold into as much gold again", NoLoop);
        add("gold51: gold can be drilled before anything needs coils, and in reasonable time", Reachable);
    }

    static void Load()
    {
        Program.LoadRealData();
        string Read(string f) => File.ReadAllText(Path.Combine(Program.DataFolder, f));
        BuildingDatabase.LoadFromJson(Read("buildings.json"));
        TechDatabase.LoadAgesFromJson(Read("ages.json"));
        TechDatabase.LoadTechsFromJson(Read("techs.json"));
        RecipeDatabase.LoadFromJson(Read("recipes.json"));
        FactionDatabase.LoadFromJson(Read("factions.json"));
    }

    static SmeltProcess Coils => FactoryRules.Series.First(p => p.Output == Coil);
    static List<FactionOffer> Guild => FactionDatabase.Archetype("traders").Offers;

    static void Uses()
    {
        Load();
        Assert.Equal(1, Coils.Need(Gold), "one nugget for a batch of coils");
        Assert.Equal(3, Coils.Inputs.Count, "bars, bricks and gold");
        Assert.True(FactoryRules.Series.Where(p => p.Output != Coil).All(p => p.Need(Gold) == 0 && p.Inputs.Count == 2), "gears and steel need none");
        var def = BuildingDatabase.Get(IndustryRules46.Factory);
        Assert.True(def.Inputs.Any(i => i.Item == Gold), "carriers bring it");
        var b = new Building { Def = def.Id, Product = Coil };
        Assert.True(BuildingStock.Inputs(def, b).Contains(Gold), "the window shows it");
        var recipe = WorkRecipe.Of(b, def);
        Assert.True(recipe.Text.Contains(ItemDatabase.Amount(Gold, 1)), recipe.Text);
        Assert.Equal(0, recipe.Batches(i => i == Gold ? 0 : 100), "no batch without gold");
        Assert.Equal(2, recipe.Batches(i => i == Gold ? 2 : 100), "one batch per nugget");
        Assert.True(!FactoryRules.Leftover(b, Gold) && FactoryRules.Leftover(new Building { Def = def.Id, Product = Gear }, Gold), "it goes back when another series is chosen");
        Assert.True(Guild.Any(o => o.Give == Gold && o.Get == Gear) && Guild.Any(o => o.Give == Gold && o.Get == Steel), "the guild sells gears and steel for gold");
        var clock = BuildingDatabase.Get(WonderRules.Wonder);
        var golden = Enumerable.Range(1, WonderRules.Count(clock)).Where(i => WonderRules.Cost(clock, i).Any(c => c.Item == Gold)).Select(i => WonderRules.NameOf(clock, i)).ToList();
        Assert.Equal("Himmelsringe", string.Join(",", golden), "one section of the Weltenuhr");
        int amount = WonderRules.Cost(clock, 4).First(c => c.Item == Gold).Amount;
        string wiki = File.ReadAllText(Path.Combine(Program.DataFolder, "wiki.json"));
        Assert.True(wiki.Contains($"die Himmelsringe auch {amount} Gold:"), "the wiki has the number of the data");
    }

    static void Trades()
    {
        Load();
        var s = new FactionState { Id = 1, Archetype = "traders" };
        FactionRules.FillStock(s);
        foreach (string item in new[] { Gear, Steel })
        {
            int i = Guild.FindIndex(o => o.Get == item);
            Assert.True(i > 0 && s.Stock[i] == Guild[i].Stock && FactionRules.TradeRefusal(s, i, Team) == null, $"{item}: in stock for a neutral clan");
            Assert.True(Guild[i].GiveCount > Guild[i].GetCount, $"{item}: dearer than one nugget a piece");
        }
    }

    /// <summary>Every way to turn one item into another: (from, to, pieces of "to" for one "from"). The other materials count as free, so the real yield is lower.</summary>
    static List<(string From, string To, double Rate)> Ways()
    {
        var ways = new List<(string, string, double)>();
        foreach (var o in FactionDatabase.Data.Archetypes.SelectMany(a => a.Offers)) // the best price: a friendly settlement
            ways.Add((o.Give, o.Get, (double)FactionRules.GetCount(o, FactionStance.Friendly) / o.GiveCount));
        foreach (var r in RecipeDatabase.All)
            foreach (var i in r.Inputs)
                foreach (var o in r.Outputs) ways.Add((i.Item, o.Item, (double)o.Count / i.Count));
        foreach (var p in SmeltRules.Workshops.SelectMany(SmeltRules.AllOf))
            foreach (var i in p.Inputs) ways.Add((i.Item, p.Output, (double)p.OutputCount / i.Amount));
        foreach (var b in BuildingDatabase.All)
            foreach (var p in WeaponRules.ProductsOf(b.Id))
                foreach (var i in p.Inputs) ways.Add((i.Item, p.Item, 1.0 / i.Amount));
        ways.Add((SawmillRules.Wood, SawmillRules.Planks, (double)SawmillRules.PlanksPerUnit / SawmillRules.WoodPerUnit));
        foreach (string pay in AiRelationRules.Currency) // computer villages at their best price
            foreach (var (item, value) in AiRelationRules.Goods.Where(g => g.Item != pay))
                ways.Add((pay, item, AiRelationRules.ValueOf(pay) / value * 1.25));
        return ways;
    }

    /// <summary>The most gold one nugget can become again over at most eight steps (0 = never gold again).</summary>
    static double GoldBack(List<(string From, string To, double Rate)> ways)
    {
        double back = 0;
        var have = new Dictionary<string, double> { [Gold] = 1 };
        for (int step = 0; step < 8; step++)
        {
            var next = new Dictionary<string, double>();
            foreach (var w in ways)
                if (have.TryGetValue(w.From, out double n)) next[w.To] = Math.Max(next.GetValueOrDefault(w.To), n * w.Rate);
            back = Math.Max(back, next.GetValueOrDefault(Gold));
            have = next;
        }
        return back;
    }

    static void NoLoop()
    {
        Load();
        var ways = Ways();
        Assert.True(ways.Any(w => w.From == Gold && w.To == Gear) && ways.Any(w => w.To == Gold), "gold is bought and spent");
        double back = GoldBack(ways);
        Assert.True(back < 1, $"one nugget becomes {back:0.##} nuggets again");
        ways.Add((Gear, Gold, 1.6)); // the check finds a loop: 3 gold -> 3 gears (friendly) -> 4.8 gold
        Assert.True(GoldBack(ways) > 1, "a shop that buys the gears back would be a loop");
    }

    static void Reachable()
    {
        Load();
        // Everything on the way to gold from the drill: the ages up to the Tiefbohrung, all their conditions and buildings.
        var seen = new HashSet<string>();
        var bad = new List<string>();
        void Pay(string who, IEnumerable<BuildCost> cost)
        {
            foreach (var c in cost.Where(c => c.Item is Gold or Coil)) bad.Add($"{who}: {c.Amount} {c.Item}");
        }
        void Age(string id)
        {
            for (int i = TechDatabase.AgeIndex(id); i > 0; i--)
            {
                var a = TechDatabase.Ages[i];
                if (!seen.Add(a.Id)) continue;
                Pay(a.Id, a.Cost);
                foreach (string t in a.Requires) Tech(t);
                foreach (string b in a.Buildings.Concat(a.BuildingsAny)) House(b);
            }
        }
        void Tech(string id)
        {
            if (TechDatabase.Get(id) is not { } t) { Age(id); return; }
            if (!seen.Add(id)) return;
            Pay(id, t.Cost);
            Age(t.Age);
            if (t.Building != null) House(t.Building);
            foreach (string r in t.Requires) Tech(r);
        }
        void House(string id)
        {
            if (BuildingDatabase.Get(id) is not { } b || !seen.Add(id)) return;
            Pay(id, b.Cost);
            if (b.Age != null) Age(b.Age);
            foreach (string r in b.Requires ?? new List<string>()) Tech(r);
        }
        Tech("tech.deep_drilling");
        var drill = BuildingDatabase.All.First(DrillRules.IsDrill);
        House(drill.Id);
        Assert.True(seen.Contains("age.electric") && seen.Contains("building.laboratory") && !seen.Contains("age.gnometech"), "the way was followed");
        Assert.Equal("", string.Join("; ", bad), "gold from the drill needs neither gold nor coils");

        // All of it once: every research and age, the whole Weltenuhr and one of each building.
        var clock = BuildingDatabase.Get(WonderRules.Wonder);
        var costs = TechDatabase.All.SelectMany(t => t.Cost).Concat(TechDatabase.Ages.SelectMany(a => a.Cost)).Concat(BuildingDatabase.All.SelectMany(b => b.Cost))
            .Concat(Enumerable.Range(2, WonderRules.Count(clock) - 1).SelectMany(i => WonderRules.Cost(clock, i))).ToList();
        double Sum(string item) => costs.Where(c => c.Item == item).Sum(c => c.Amount);
        double need = Sum(Gold) + Math.Ceiling(Sum(Coil) / Coils.OutputCount) * Coils.Need(Gold);
        Assert.True(need is > 200 and < 500, $"gold for everything: {need}");
        Assert.True(need * 20 < DepositRules.Amount(Gold, 0), "even a small deposit holds far more");
        double perMinute = 4 * drill.WorkerSlots * DrillRules.PerMinute(drill.Mine, VeinKind.Gold, 1);
        Assert.True(need / perMinute < 240, $"four drills without research need {need / perMinute:0} minutes");
        double trade = FactionDatabase.Data.Archetypes.SelectMany(a => a.Offers).Where(o => o.Get == Gold).Sum(o => o.GetCount) * 60 / FactionDatabase.Data.TickSeconds;
        Assert.True(need / trade < 120, $"trading alone needs {need / trade:0} minutes at {trade} a minute");
    }
}
