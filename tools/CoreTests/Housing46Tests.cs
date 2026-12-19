using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.46 package D: Mietshaus and Wohnblock, electricity as a need, how far a worker goes to sleep (Housing45.cs, Sleep.cs).</summary>
public static class Housing46Tests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("housing46: data – Mietshaus 30/40/50, Wohnblock 60/80/100, group, ages, costs, house window", Data_);
        add("housing46: the population limits 1500/1750/2000 need at most 40 houses of the age", Limits);
        add("housing46: electricity – only the bonus depends on it; pole, switched off generator, overloaded net", Power);
        add("housing46: a worker goes to sleep at most HomeReach away, near and far simulation; farther he rests where he is", Reach);
        add("housing46: the reach follows the length of the day; upgraded houses count at once", ReachRules);
        add("housing46: 2000 workers get their beds at dusk (time in the log)", Many);
    }

    sealed class Sink : IEventSink
    {
        public void Send(int netId, GameEvent e) { }
        public void Broadcast(GameEvent e) { }
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static string Data(string file) => File.ReadAllText(Path.Combine(Program.DataFolder, file));

    static void Load()
    {
        ItemDatabase.LoadFromJson(Data("items.json"));
        BuildingDatabase.LoadFromJson(Data("buildings.json"));
        EnemyDatabase.LoadFromJson(Data("enemies.json"));
        TechDatabase.LoadAgesFromJson(Data("ages.json"));
        TechDatabase.LoadTechsFromJson(Data("techs.json"));
        Balancing.Current = Balancing.FromJson(Data("balancing.json"));
    }

    static BuildingDef Def(string id) => BuildingDatabase.Get(id);

    /// <summary>Dry land with a river at x 60..66; the player far away = the far simulation.</summary>
    static GameAuthority Setup(double hour, bool far = false, double dayMinutes = 24)
    {
        Load();
        var a = new GameAuthority(new WorldChanges(9) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = new Sink(), GroundAt = (x, z) => x >= 60 && x < 66 ? -4f : 2f, Events = new EventBus(), AllowDebugCommands = true, ConstructionSites = null,
        };
        a.Clock = new WorldClock(1, 24 + hour, dayMinutes) { WeatherOverride = WeatherKind.Clear };
        a.NightRestEnabled = true;
        a.AddPlayer(Me, new Inventory(24), far ? 3000 : 0, far ? 3000 : 0);
        a.SetJobPriorities(Team, JobRules.OffPriorities);
        return a;
    }

    static Building Put(GameAuthority a, string def, int x, int z, int tier = 0) => a.Buildings.Add(new Building { Def = def, X = x, Z = z, Team = Team, Tier = tier });

    static bool Run(GameAuthority a, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            a.Changes.Now += 0.05;
            a.Tick(0.05);
            if (until != null && until()) return true;
        }
        return until == null;
    }

    static void Data_()
    {
        Load();
        foreach (var (id, places, ages, foods) in new[]
                 {
                     (HousingRules.Tenement, "30,40,50", "age.steam,age.steam,age.electric", 3),
                     (HousingRules.ApartmentBlock, "60,80,100", "age.electric,age.electric,age.gnometech", 4),
                 })
        {
            var d = Def(id);
            var levels = d.Housing.Levels;
            Assert.Equal(places, string.Join(",", levels.Select(l => l.Places)), $"{id}: places");
            Assert.Equal(ages, string.Join(",", levels.Select(l => l.Age ?? d.Age)), $"{id}: ages");
            Assert.Equal(levels[0].Places, d.Population, $"{id}: level 1 = population");
            Assert.Equal(3, HousingRules.MaxLevel(d), $"{id}: three levels");
            Assert.True(UpgradeRules.CanUpgrade(d) && SleepRules.IsHouse(d) && EntranceRules.HasEntrance(d), $"{id}: an upgradable house with a door");
            Assert.Equal("Wohnhaus", BuildMenuGroups.GroupOf(d), $"{id}: group");
            Assert.False(string.IsNullOrEmpty(BuildMenuTexts.Of(d)), $"{id}: short text");
            Assert.True(d.Cost.Concat(levels.SelectMany(l => l.Cost)).All(c => ItemDatabase.Get(c.Item) != null), $"{id}: known materials");
            Assert.True(levels.Skip(1).All(l => l.Cost.Count > 0), $"{id}: levels cost something");
            Assert.True(d.PowerUse > 0 && d.Housing is { Power: true, Well: true } && d.Housing.Foods == foods, $"{id}: needs");
            Assert.True(VillageRules.FoodItems().Count() >= foods, $"{id}: so many kinds of food exist");
            Assert.True(BuildingUseRules.UseOf(d) == BuildingUse.None && BuildingUseRules.InfoWindow(d), $"{id}: opens the house window, not the net's");
            Assert.False(PowerRules.IsIndustry(d), $"{id}: no industry");
            Assert.Equal(1f, ModelSizes.ModelScale(d, id), $"{id}: drawn for its footprint");
        }
    }

    static void Limits()
    {
        Load();
        foreach (var (age, id, tier) in new[]
                 {
                     ("age.steam", HousingRules.Tenement, 1), ("age.electric", HousingRules.ApartmentBlock, 1), ("age.gnometech", HousingRules.ApartmentBlock, 2),
                 })
        {
            int index = TechDatabase.AgeIndex(age), cap = AgeRules.PopulationCap(index), before = AgeRules.PopulationCap(index - 1);
            var d = Def(id);
            var b = new Building { Def = id, Tier = tier };
            Assert.True(HousingRules.AgeProblem(d, tier + 1, index) == null, $"{age}: level {tier + 1} allowed");
            int places = HousingRules.Places(b, d), all = (cap + places - 1) / places, more = (cap - before + places - 1) / places;
            Console.WriteLine($"housing46: {age} {cap}: {all} x {HousingRules.NameOf(b, d)} ({places}) = {all * d.SizeX * d.SizeZ} m², {more} more than at {before}; "
                + $"{all * d.PowerUse:0} kW; {(cap + 17) / 18} Steinhäuser = {(cap + 17) / 18 * 36} m²");
            Assert.True(all <= 40 && more <= 10, $"{age}: {all} houses in all, {more} for the step");
        }
    }

    static void Power()
    {
        var a = Setup(22);
        var house = Put(a, HousingRules.Tenement, 48, 0, 1);
        var def = Def(house.Def);
        Put(a, VillageRules.Well, 48, 10);
        foreach (var item in VillageRules.FoodItems().Take(3)) a.Village.Add(Team, item, 5);
        bool Ok() => HousingRules.GivesBonus(house, def, a.Buildings.All, a.Village);
        HouseNeed Need() => HousingRules.Needs(house, def, a.Buildings.All, a.Village).Last();
        a.RecomputePower();
        Assert.True(!Ok() && !Need().Met && Need().Missing == "Strom" && Need().Text.StartsWith("Strom (0 %"), $"no net: {Need().Text}");
        Assert.True(HousingRules.PowerText(house, def).Contains("ohne Hausbonus"), "window text without power");

        // Without power the house is lived in as before, only the bonus is missing.
        var u = a.Units.Get(a.SpawnWorker(Team, 50, -4));
        Assert.True(Run(a, 60, () => u.Activity == UnitActivity.Inside && u.Home == house.Id), "sleeps there without power");
        Assert.Equal(40, SleepRules.Places(house, def), "beds without power");
        Run(a, 5);
        a.Clock.TotalHours += 10;
        Assert.True(Run(a, 60, () => u.Home == 0), "awake");
        Assert.True(u.SleptAt == house.Id && !u.Rested, "no bonus without power");

        // A pole and a water wheel: power, so the next night brings the bonus.
        var wheel = Put(a, PowerRules.WaterWheel, 61, 2);
        Put(a, PowerRules.Pole, 57, 2);
        a.RecomputePower();
        Assert.Equal((20f, 3f), a.PowerNetwork(house), "the net: 20 kW, the house draws 3");
        Assert.True(Ok() && Need().Text.StartsWith("Strom (100 %"), $"power: {Need().Text}");
        a.Clock.TotalHours += 14;
        Assert.True(Run(a, 60, () => u.Activity == UnitActivity.Inside && u.Home == house.Id), "sleeps again");
        Run(a, 5);
        a.Clock.TotalHours += 10;
        Assert.True(Run(a, 60, () => u.Home == 0) && u.Rested, "rested with power");

        // Overloaded (20 kW for 27 = 74 %): still enough. 20 for 45 = 44 %: not.
        for (int i = 0; i < 12; i++) Put(a, PowerRules.Lamp, 56, -4 + i);
        a.RecomputePower();
        Assert.True(a.PowerNetwork(house).Demand == 27 && Ok(), $"74 % is enough ({house.Power})");
        for (int i = 0; i < 9; i++) Put(a, PowerRules.Lamp, 58, -2 + i);
        a.RecomputePower();
        Assert.True(a.PowerNetwork(house).Demand == 45 && !Ok(), $"44 % is not ({house.Power}, {a.PowerNetwork(house)})");
        wheel.Off = true;
        a.RecomputePower();
        Assert.True(house.Power == 0 && !Ok(), "switched off");
    }

    static void Reach()
    {
        foreach (bool far in new[] { false, true })
        {
            var a = Setup(22, far);
            double reach = a.HomeReach;
            Assert.Near(144, reach, 1e-9, "24 minutes a day: 144 m");
            var house = Put(a, VillageRules.House, 0, 0); // 4×4
            var near = a.Units.Get(a.SpawnWorker(Team, -(reach - 3), 2));
            var away = a.Units.Get(a.SpawnWorker(Team, -(reach + 3), 6));
            var lost = a.Units.Get(a.SpawnWorker(Team, -550, 2)); // the 550 m of the playtest
            double x0 = lost.X, ax = away.X;
            Run(a, 2.5);
            Assert.Equal(house.Id, near.Home, $"far={far}: {reach - 3:0} m: on his way");
            Assert.True(away.Home == 0 && a.NightResting(away.Id) && away.Activity == UnitActivity.Rest, $"far={far}: {reach + 3:0} m: rests");
            Assert.True(lost.Home == 0 && a.NightResting(lost.Id) && !a.GoHome(lost), $"far={far}: 550 m: rests");
            Assert.Equal(2, a.NightRestsInPlace, $"far={far}: in place");
            Assert.True(Run(a, 70, () => near.Activity == UnitActivity.Inside), $"far={far}: in bed within 70 s");
            Assert.True(Math.Abs(lost.X - x0) < 0.5 && Math.Abs(away.X - ax) < 0.5, $"far={far}: they stayed where they were");
            a.Clock.TotalHours += 10;
            Assert.True(Run(a, 30, () => !a.NightResting(lost.Id) && near.Home == 0), $"far={far}: all awake in the morning");

            // A house next to the distant place of work helps.
            a.Clock.TotalHours += 14;
            var outpost = Put(a, VillageRules.House, -550, 20);
            Run(a, 2.5);
            Assert.Equal(outpost.Id, lost.Home, $"far={far}: the house at his workplace");
        }
    }

    static void ReachRules()
    {
        Assert.Near(200, SleepRules.HomeReach(60), 1e-9, "long days: at most 200 m");
        Assert.Near(40, SleepRules.HomeReach(1), 1e-9, "short days: at least 40 m");
        // The way there and back (1.3 times the straight line) against a night and the gain of the bonus.
        double way = SleepRules.HomeReach(24) * 1.3 / UnitRules.Speed;
        Assert.True(way < 0.12 * (8.5 / 24 * 24 * 60), $"{way:0} s: about a tenth of a summer night");
        Load();
        Assert.True(way < HousingRules.WorkBonus * (12.5 / 24 * 24 * 60), $"{way:0} s: less than a day's bonus");

        var a = Setup(22, dayMinutes: 12);
        Assert.Near(72, a.HomeReach, 1e-9, "12 minutes a day: 72 m");
        // The nearest house is full: the next within reach; then nobody; a new level has beds at once.
        var house = Put(a, HousingRules.Tenement, 0, 0);
        var second = Put(a, VillageRules.House, 30, 0);
        var us = Enumerable.Range(0, 46).Select(i => a.Units.Get(a.SpawnWorker(Team, -2 - i % 10, -3 - i / 10))).ToList();
        Assert.Equal(35, us.Count(a.GoHome), "30 + 5 beds");
        Assert.Equal((30, 5), (us.Count(u => u.Home == house.Id), us.Count(u => u.Home == second.Id)), "the nearest first");
        house.Tier = 1;
        Assert.Equal(10, us.Count(a.GoHome), "ten more at level 2");
        Assert.False(a.GoHome(us.First(u => u.Home == 0)), "full");
    }

    /// <summary>2000 workers in a town of mixed late houses, and with 400 huts (the most houses): how long the bed search takes.</summary>
    static void Many()
    {
        foreach (bool huts in new[] { false, true })
        {
            var a = Setup(22);
            var plan = new List<(string Def, int Tier)>();
            if (huts) plan.AddRange(Enumerable.Repeat((VillageRules.House, 0), 400));
            else
            {
                plan.AddRange(Enumerable.Repeat((HousingRules.StoneHouse, 0), 12));
                plan.AddRange(Enumerable.Repeat((HousingRules.Tenement, 1), 20));
                plan.AddRange(Enumerable.Repeat((HousingRules.ApartmentBlock, 2), 10));
            }
            int side = (int)Math.Ceiling(Math.Sqrt(plan.Count)), step = huts ? 5 : 12;
            for (int i = 0; i < plan.Count; i++) Put(a, plan[i].Def, (i % side - side / 2) * step, (i / side - side / 2) * step, plan[i].Tier);
            var us = Enumerable.Range(0, 2000).Select(i => a.Units.Get(a.SpawnWorker(Team, (i % 50 - 25) * 2.5 + 0.5, (i / 50 - 20) * 2.5 + 0.5))).ToList();
            var watch = Stopwatch.StartNew();
            int sent = us.Count(a.GoHome);
            double ms = watch.Elapsed.TotalMilliseconds;
            Assert.Equal(2000, sent, "everybody has a bed");
            foreach (var g in us.GroupBy(u => u.Home))
                Assert.True(g.Count() <= SleepRules.Places(a.Buildings.Get(g.Key), Def(a.Buildings.Get(g.Key).Def)), "no bed twice");
            Console.WriteLine($"housing46: 2000 workers, {plan.Count} houses: {ms:0.0} ms for all beds");
        }
    }
}
