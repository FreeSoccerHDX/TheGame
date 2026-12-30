using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.45 package E: house levels, Langhaus, Steinhaus, needs and the house bonus (src/Game/Housing45.cs, GameAuthority.Housing45.cs).</summary>
public static class Housing45Tests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("housing45: data – three house types in one group, levels 5/7/9, ages, costs of known items, texts", Data_);
        add("housing45: the house is upgraded to 7 and 9 places, gated by the age; capacity, beds and saves follow", Levels);
        add("housing45: needs – kinds of food, own finished well within reach; only the bonus depends on them", Needs);
        add("housing45: a night in a house gives +10 % work until midnight; without needs met, outside or by day no bonus", Bonus);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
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

    static (GameAuthority A, Sink S) Setup(double hour = 10, bool far = false)
    {
        Load();
        var s = new Sink();
        var a = new GameAuthority(new WorldChanges(9) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = s, GroundAt = (x, z) => 2f, Events = new EventBus(), AllowDebugCommands = true, ConstructionSites = null,
        };
        a.Clock = new WorldClock(1, 24 + hour, 24) { WeatherOverride = WeatherKind.Clear };
        a.NightRestEnabled = true;
        a.AddPlayer(Me, new Inventory(24), far ? 3000 : 0, far ? 3000 : 0);
        a.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = 0 });
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -20, Z = 0, Team = Team });
        return (a, s);
    }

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
        var house = Def(VillageRules.House);
        var types = new[] { house, Def(HousingRules.Longhouse), Def(HousingRules.StoneHouse) };
        foreach (var d in types)
        {
            Assert.Equal("Wohnhaus", BuildMenuGroups.GroupOf(d), $"{d.Id}: group");
            Assert.True(SleepRules.IsHouse(d) && EntranceRules.HasEntrance(d), $"{d.Id}: a house with a door");
            Assert.True(d.Cost.All(c => ItemDatabase.Get(c.Item) != null), $"{d.Id}: known materials");
            Assert.False(string.IsNullOrEmpty(BuildMenuTexts.Of(d)), $"{d.Id}: short text");
        }
        Assert.Equal("5,7,9", string.Join(",", house.Housing.Levels.Select(l => l.Places)), "places per level");
        Assert.Equal(house.Population, house.Housing.Levels[0].Places, "level 1 = population");
        Assert.Equal("Hütte,Haus,Großes Haus", string.Join(",", house.Housing.Levels.Select(l => l.Name)), "names");
        Assert.True(house.Housing.Levels.Skip(1).All(l => l.Cost.Count > 0 && l.Cost.All(c => ItemDatabase.Get(c.Item) != null)), "level costs");
        Assert.Equal((14, "age.craft"), (types[1].Population, types[1].Age), "Langhaus");
        Assert.Equal((18, "age.castle"), (types[2].Population, types[2].Age), "Steinhaus");
        Assert.True(types[2].Cost.Any(c => c.Item == "item.stone_brick"), "Steinhaus costs stone bricks");
        Assert.True(!HousingRules.HasNeeds(house) && types.Skip(1).All(HousingRules.HasNeeds), "only the larger types have needs");
        Assert.Near(0.1, HousingRules.WorkBonus, 1e-6, "bonus of balancing.json");
        // 0.52.1: three levels each; every level more places, from a later age, at a price of known items.
        Assert.Equal("14,17,20", string.Join(",", types[1].Housing.Levels.Select(l => l.Places)), "Langhaus: places");
        Assert.Equal("18,22,26", string.Join(",", types[2].Housing.Levels.Select(l => l.Places)), "Steinhaus: places");
        foreach (var d in types.Skip(1))
        {
            Assert.True(UpgradeRules.CanUpgrade(d), $"{d.Id}: can be upgraded");
            Assert.True(d.Housing.Levels.Skip(1).All(l => l.Seconds > 0 && l.Cost.Count > 0 && l.Cost.All(c => ItemDatabase.Get(c.Item) != null)), $"{d.Id}: level costs");
            var ages = d.Housing.Levels.Select(l => TechDatabase.Ages.ToList().FindIndex(a => a.Id == (l.Age ?? d.Age))).ToList();
            Assert.True(ages.Zip(ages.Skip(1), (a, b) => b > a).All(ok => ok), $"{d.Id}: a later age per level");
        }
    }

    static void Levels()
    {
        var (a, s) = Setup();
        var def = Def(VillageRules.House);
        var b = a.Buildings.Add(new Building { Def = def.Id, X = 8, Z = 8, Team = Team });
        int cap0 = VillageRules.Capacity(a.Buildings.All, Team);
        a.Village.Add(Team, "item.wood", 500);
        a.Village.Add(Team, "item.planks", 500);
        a.Village.Add(Team, "item.stone", 500);
        a.Village.Add(Team, "item.cloth", 10); // 0.49: curtains and beds of the Großes Haus
        bool Upgrade()
        {
            if (!a.StartUpgrade(Me, b.Id)) return false;
            a.Handle(Me, new DebugUpgradeCommand(b.Id, 1000));
            return true;
        }
        Assert.False(Upgrade(), "Siedlung: no level 2");
        Assert.True(s.Events.OfType<NoticeEvent>().Any(n => n.Text == "Benötigt: Zeitalter Dorf"), "the reason names the age");
        Assert.False(CollectiveRules.Groups(a.Buildings.All, Team, 0, 9, 0).Any(g => g.Def == def.Id), "not in the collective upgrades either");
        a.Handle(Me, new DebugTroopsCommand("age", "age.village"));
        int wood = a.Village.Count(Team, "item.wood");
        Assert.True(Upgrade(), "Dorf: level 2");
        Assert.Equal(wood - 25, a.Village.Count(Team, "item.wood"), "wood of the level's own list");
        Assert.Equal((2, 7, "Haus"), (UpgradeRules.Level(b), HousingRules.Places(b, def), HousingRules.NameOf(b, def)), "level 2");
        Assert.Equal(cap0 + 2, VillageRules.Capacity(a.Buildings.All, Team), "capacity +2");
        Assert.Equal(cap0 + 2, a.Village.Population(Team).Capacity, "sent at once");
        Assert.False(Upgrade(), "Dorf: no level 3");
        a.Handle(Me, new DebugTroopsCommand("age", "age.craft"));
        Assert.Equal("Wohnplätze 7 → 9", UpgradeRules.EffectText(b, def), "effect");
        Assert.True(Upgrade(), "Handwerk: level 3");
        Assert.Equal((9, 9), (HousingRules.Places(b, def), SleepRules.Places(b, def)), "nine places and beds");
        Assert.False(Upgrade(), "no level 4");
        var json = System.Text.Json.JsonSerializer.Serialize(b);
        Assert.Equal(9, HousingRules.Places(System.Text.Json.JsonSerializer.Deserialize<Building>(json), def), "saved with the building");

        // Nine beds: the tenth worker finds no place.
        for (int i = 0; i < 10; i++) a.SpawnWorker(Team, 5 + i * 0.6, 4);
        Assert.Equal(9, a.Units.All.ToList().Count(a.GoHome), "nine find a bed");
    }

    static void Needs()
    {
        var (a, _) = Setup();
        var def = Def(HousingRules.Longhouse);
        var b = a.Buildings.Add(new Building { Def = def.Id, X = 0, Z = 0, Team = Team });
        List<HouseNeed> N() => HousingRules.Needs(b, def, a.Buildings.All, a.Village);
        bool Ok() => HousingRules.GivesBonus(b, def, a.Buildings.All, a.Village);
        Assert.Equal("False,False", string.Join(",", N().Select(n => n.Met)), "nothing met");
        Assert.True(N()[0].Missing == "2 Sorten Nahrung", N()[0].Missing);
        var foods = VillageRules.FoodItems();
        a.Village.Add(Team, foods[0], 500);
        Assert.False(N()[0].Met, "much of one food is one kind");
        a.Village.Add(Team, foods[1], 1);
        Assert.True(N()[0].Met && !Ok(), "two kinds; the well is missing");
        int r = (int)HousingRules.WellRadius;
        var far = a.Buildings.Add(new Building { Def = VillageRules.Well, X = r + 20, Z = 0, Team = Team });
        Assert.False(Ok(), "a well too far away");
        var foreign = a.Buildings.Add(new Building { Def = VillageRules.Well, X = 12, Z = 0, Team = Team + 1 });
        Assert.False(Ok(), "another team's well");
        var well = a.Buildings.Add(new Building { Def = VillageRules.Well, X = 12, Z = 8, Team = Team, Construction = 0f });
        Assert.False(Ok(), "a construction site");
        well.Construction = null;
        Assert.True(Ok(), "all needs met");
        Assert.True(HousingRules.GivesBonus(b, Def(VillageRules.House), null, null), "the small house needs nothing");
        Assert.Equal(14, SleepRules.Places(b, def), "places do not depend on the needs");
    }

    static void Bonus()
    {
        foreach (bool far in new[] { false, true })
        {
            var (a, _) = Setup(22, far);
            var house = a.Buildings.Add(new Building { Def = VillageRules.House, X = 14, Z = 4, Team = Team });
            var mill = a.Buildings.Add(new Building { Def = FoodRules.Mill, X = 4, Z = 4, Team = Team });
            a.InsertInto(mill, FoodRules.Grain, 60);
            long id = a.SpawnWorker(Team, 9, 1);
            a.Handle(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Build, 6, 6, null, mill.Id));
            var u = a.Units.Get(id);
            u.Auto = true; // 0.49: whom the player placed works on at night
            Assert.Near(1, a.RestFactor(u), 1e-9, "no bonus before the night");
            Assert.True(Run(a, 60, () => u.Home == house.Id && u.Activity == UnitActivity.Inside), $"sleeps in the house (far {far})");
            Run(a, 8);
            Assert.True(HousingRules.LivesIn(u, house.Id, a.Clock.Day), "resident at night");
            a.Clock.TotalHours += 10; // about 08:00
            Assert.True(Run(a, 20, () => u.Home == 0), "awake");
            Assert.True(u.Rested && u.SleptAt == house.Id && u.SleptDay == a.Clock.Day, $"rested ({u.Rested}, {u.SleptAt}, {u.SleptDay})");
            Assert.Near(1.1, a.RestFactor(u), 1e-6, "+10 %");
            Assert.Near(1.1, a.WorkerSpeedFactor(u) / a.WorkAuraFactor(u), 1e-6, "on top of the auras");
            Assert.Equal("Ausgeruht: +10 % Arbeit heute", HousingRules.RestedText(u, a.Clock.Day), "text");
            Assert.Equal(1, HousingRules.Residents(a.Units.All, house.Id, a.Clock.Day), "still counted as resident by day");
            var copy = new Unit();
            copy.CopyFrom(u);
            var saved = System.Text.Json.JsonSerializer.Deserialize<Unit>(System.Text.Json.JsonSerializer.Serialize(u));
            Assert.True(copy.Rested && copy.SleptAt == house.Id && saved.Rested && saved.SleptDay == u.SleptDay, "mirrored and saved");

            // He grinds 10 % faster than without the bonus.
            Assert.True(Run(a, 60, () => u.Activity == UnitActivity.Inside), "grinds");
            double p0 = mill.Food?.Progress ?? 0;
            Run(a, 1);
            double gained = (mill.Food?.Progress ?? 0) - p0;
            if (!far) Assert.Near(1.1 * a.WorkAuraAt(Team, 6, 6), gained, 0.06, "mill progress per second");
            a.Clock.TotalHours += 24 - a.Clock.HourOfDay + 0.1; // past midnight
            Run(a, 0.1);
            Assert.Near(1, a.RestFactor(u), 1e-9, "over at midnight");
        }

        // A Langhaus without food and well: places, but no bonus.
        {
            var (a, _) = Setup(22);
            var house = a.Buildings.Add(new Building { Def = HousingRules.Longhouse, X = 14, Z = 4, Team = Team });
            long id = a.SpawnWorker(Team, 9, 1);
            var u = a.Units.Get(id);
            Assert.True(a.GoHome(u) && Run(a, 60, () => u.Activity == UnitActivity.Inside), "sleeps in the Langhaus");
            Run(a, 8);
            a.Clock.TotalHours += 10;
            Assert.True(Run(a, 120, () => u.Home == 0), "awake");
            Assert.True(!u.Rested && u.SleptAt == house.Id, "lives there, no bonus");
        }

        // A nap by day brings nothing.
        {
            var (a, _) = Setup(10);
            a.Buildings.Add(new Building { Def = VillageRules.House, X = 14, Z = 4, Team = Team });
            var u = a.Units.Get(a.SpawnWorker(Team, 9, 1));
            Assert.True(a.GoHome(u) && Run(a, 60, () => u.Activity == UnitActivity.Inside), "naps");
            Assert.True(Run(a, 120, () => u.Home == 0), "awake");
            Assert.False(u.Rested || u.SleptAt != 0, "a nap is no night");
        }
    }
}
