using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.45 package A: the ages (contract, no dead ends, something new in every age) and the save format of 0.45.</summary>
public static class Ages45Tests
{
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("ages45: ten ages in order with their names and population caps; costs and times rise", Contract);
        add("ages45: no dead ends: every building, research, troop and the next advance come from content reached before", Reachable);
        add("ages45: every age brings several unlocks", Unlocks);
        add("ages45: a save of another format is refused with a clear reason", SaveFormat);
    }

    static string Data(string file) => File.ReadAllText(Path.Combine(Program.DataFolder, file));

    static void Load()
    {
        ItemDatabase.LoadFromJson(Data("items.json"));
        ResourceDatabase.LoadFromJson(Data("resources.json"));
        RecipeDatabase.LoadFromJson(Data("recipes.json"));
        BuildingDatabase.LoadFromJson(Data("buildings.json"));
        TroopDatabase.LoadFromJson(Data("troops.json"));
        TechDatabase.LoadAgesFromJson(Data("ages.json"));
        TechDatabase.LoadTechsFromJson(Data("techs.json"));
    }

    static void Contract()
    {
        Load();
        var want = new (string Id, string Name, int Cap)[]
        {
            ("age.settlement", "Siedlung", 40), ("age.village", "Dorf", 100), ("age.craft", "Handwerk", 200), ("age.iron", "Eisenzeit", 350),
            ("age.castle", "Ritterzeit", 600), ("age.guild", "Gildenzeit", 1000), ("age.mechanics", "Mechanik", 1250),
            ("age.steam", "Dampfzeit", 1500), ("age.electric", "Elektrozeit", 1750), ("age.gnometech", "Gnomen-Hochtechnik", 2000),
        };
        Assert.Equal(string.Join(",", want), string.Join(",", TechDatabase.Ages.Select(a => (a.Id, a.Name, AgeRules.PopulationCap(a.Index)))), "ages");
        Assert.Equal(0, TechDatabase.Warnings.Count, string.Join("; ", TechDatabase.Warnings));
        int Food(AgeDef a) => a.Cost.Where(c => c.Item == VillageRules.Food).Sum(c => c.Amount);
        for (int i = 2; i < TechDatabase.Ages.Count; i++)
        {
            AgeDef a = TechDatabase.Ages[i], b = TechDatabase.Ages[i - 1];
            Assert.True(a.Seconds >= b.Seconds && Food(a) > Food(b) && a.Cost.Sum(c => c.Amount) > b.Cost.Sum(c => c.Amount), $"{a.Id}: dearer than {b.Id}");
            Assert.True(a.Requires.Count + a.Buildings.Count > 0, $"{a.Id}: asks for something of the age before");
        }
    }

    /// <summary>Plays the whole tree: in each age takes everything that can be had, until nothing new comes up.</summary>
    static void Reachable()
    {
        Load();
        var team = new TechTeamData { Team = Team, Age = TechDatabase.Ages[0].Id };
        var built = new Dictionary<string, Building> { [VillageRules.TownCenter] = new() { Id = 1, Def = VillageRules.TownCenter, Team = Team } };
        var items = new HashSet<string> { VillageRules.Food, "item.hide", "item.gold_nugget", "item.cave_crystal" }; // gatherer, hunter; 0.49: caves (chests, from the first age on) and traders
        foreach (var r in ResourceDatabase.All) items.UnionWith(r.PerUnit.Concat(r.OnDepleted).Select(d => d.Item));
        bool Has(IEnumerable<BuildCost> cost) => cost.All(c => items.Contains(c.Item));
        bool Station(string s) => built.Keys.Select(BuildingDatabase.Get).Any(b => b.Station == s || b.Machine == s);

        // 0.46: required power: a pole and one generator type (with its fuel) that gives a whole building its need.
        bool Power(BuildingDef d) => !PowerNeedRules.Requires(d) || built.ContainsKey(PowerRules.Pole) && built.Keys.Select(BuildingDatabase.Get).Any(g => g.PowerOutput >= d.PowerUse && (!GeneratorRules.IsFuelGenerator(g) || items.Contains(SmeltRules.Coal)));

        void Saturate()
        {
            for (bool more = true; more;)
            {
                more = false;
                foreach (var p in built.Keys.SelectMany(SmeltRules.AllOf).Where(p => Power(BuildingDatabase.Get(p.Building)) && p.Inputs.All(i => items.Contains(i.Item)) && (!FactoryRules.Is(p.Building) || FactoryRules.Lock(p.Output, TechRules.AgeIndex(team)) == null)))
                    more |= items.Add(p.Output); // 0.46: workshops (gears, steel, coils)
                foreach (var p in built.Keys.SelectMany(WeaponRules.ProductsOf).Where(p => WeaponRules.Unlocked(p, team) && p.Inputs.All(i => items.Contains(i.Item))))
                    more |= items.Add(p.Item); // the Waffenschmiede and the Werkzeugmacher
                if (built.ContainsKey(HerdRules.Pasture)) more |= items.Add(HerdRules.Wool); // 0.49: cloth for big houses
                if (built.ContainsKey(MineRules.Mine)) more |= items.Add(IronRules.Ore) | items.Add(VeinRules.Coal);
                foreach (var r in RecipeDatabase.All.Where(r => (r.Handcraft || Station(r.Station)) && TechRules.RecipeLock(r.Id, team) == null && r.Inputs.All(i => items.Contains(i.Item))))
                    foreach (var o in r.Outputs) more |= items.Add(o.Item);
                foreach (var b in BuildingDatabase.All.Where(b => !built.ContainsKey(b.Id) && TechRules.BuildingLock(b, team) == null && Has(b.Cost)))
                {
                    built[b.Id] = new Building { Id = built.Count + 1, Def = b.Id, Team = Team };
                    more = true;
                }
                foreach (var t in TechDatabase.All.Where(t => !team.Has(t.Id) && TechRules.TechProblem(t, team) == null && built.ContainsKey(TechRules.BuildingOf(t.Id)) && Has(t.Cost)))
                {
                    team.Researched.Add(t.Id);
                    team.WorkerLevel = TechRules.ResearchedWorkerLevel(team); // as the authority does
                    more = true;
                }
            }
        }

        foreach (var age in TechDatabase.Ages)
        {
            if (age.Index > 0)
            {
                string problem = TechRules.AgeProblem(age, team, built.Values, Team);
                Assert.True(problem == null, $"advance to {age.Id}: {problem}");
                Assert.True(Has(age.Cost), $"advance to {age.Id}: cost items missing: {string.Join(", ", age.Cost.Where(c => !items.Contains(c.Item)).Select(c => c.Item))}");
                team.Age = age.Id;
            }
            Saturate();
            foreach (var b in BuildingDatabase.All.Where(b => AgeRules.BuildingAge(b) == age.Index))
                Assert.True(built.ContainsKey(b.Id), $"{b.Id} cannot be built in its age {age.Id}: {TechRules.BuildingLock(b, team) ?? "materials"}");
            foreach (var t in TechDatabase.All.Where(t => Math.Max(0, TechDatabase.AgeIndex(t.Age)) == age.Index))
                Assert.True(team.Has(t.Id), $"{t.Id} cannot be researched in its age {age.Id}: {TechRules.TechProblem(t, team) ?? "building or materials"}");
            // Upgrades: level 2 at once, level 3 once there is iron (the furnace of the age Handwerk).
            Assert.True(Has(AgeRules.UpgradeCost(age.Index, 2)), $"{age.Id}: level 2 materials");
            if (age.Index >= TechDatabase.AgeIndex("age.craft")) Assert.True(Has(AgeRules.UpgradeCost(age.Index, 3)), $"{age.Id}: level 3 materials");
            foreach (var b in BuildingDatabase.All.Where(b => b.Housing?.Levels != null))
                foreach (var l in b.Housing.Levels.Where(l => l.Cost != null && Math.Max(0, TechDatabase.AgeIndex(l.Age ?? b.Age)) == age.Index))
                    Assert.True(Has(l.Cost), $"{b.Id}: materials for {l.Name} in {age.Id}");
        }
        foreach (var k in TroopDatabase.All)
            Assert.True(MilitaryRules.TroopLock(k, team) == null && built.ContainsKey(k.Building) && Has(k.Cost), $"{k.Id} can be trained in the end");
    }

    static void Unlocks()
    {
        Load();
        foreach (var age in TechDatabase.Ages)
        {
            int buildings = BuildingDatabase.All.Count(b => AgeRules.BuildingAge(b) == age.Index);
            int techs = TechDatabase.All.Count(t => Math.Max(0, TechDatabase.AgeIndex(t.Age)) == age.Index);
            Assert.True(buildings >= (age.Id == "age.gnometech" ? 1 : 2) && techs >= 3, $"{age.Id}: {buildings} buildings, {techs} techs");
        }
    }

    static void SaveFormat()
    {
        Assert.Equal(null, WorldFormat.Problem(WorldFormat.Current, "Tal", "0.45.0"), "own format loads");
        foreach (int old in new[] { 0, 1, WorldFormat.Current - 1 })
        {
            string text = WorldFormat.Problem(old, "Tal", "0.44.0");
            Assert.True(text != null && text.Contains("„Tal“") && text.Contains("älteren Spielversion (0.44.0)") && text.Contains("neue Welt") && text.Contains("unverändert"), $"format {old}: {text}");
        }
        Assert.True(WorldFormat.Problem(0, "Tal", null).Contains("älteren Spielversion und"), "no version known");
        Assert.True(WorldFormat.Problem(WorldFormat.Current + 1, "Tal", "0.60.0").Contains("neueren Spielversion"), "a save of a later version");
    }
}
