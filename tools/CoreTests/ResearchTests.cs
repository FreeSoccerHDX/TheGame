using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>Research 0.15 (stage 37): research buildings, payment from stockpile and hero inventory, storage bonus fix, new effect hooks.</summary>
public static class ResearchTests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood", Stone = "item.stone", Food = VillageRules.Food;

    public static void Register(Action<string, Action> add)
    {
        add("research 0.15/0.37: techs are split over town centre, school, Kriegsakademie and laboratory, raw wood only, long ages", Split);
        add("research 0.15: costs come from the stockpile first, then the researching player's inventory", HeroPays);
        add("research 0.15/0.36: storage research unlocks store levels; a store level raises the capacity, not the contents", StorageBonus);
        add("research 0.15: production, tools, towers, walls, hero damage and training follow their modifiers", EffectHooks);
        add("research 0.15: old saves keep their techs; a job at a building type that no longer researches it moves or refunds", OldSaves);
        add("research 0.31: a tech is researched only in its own building type; the command naming another building is refused", OwnBuildingOnly);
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

    static void LoadAll()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        RecipeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "recipes.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
    }

    static (GameAuthority A, Sink S, Inventory Inv, Building Tc) Setup()
    {
        LoadAll();
        var sink = new Sink();
        var inv = new Inventory(24);
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = sink,
            GroundAt = (x, z) => 2f,
            TechGating = _ => true,
        };
        a.AddPlayer(Me, inv, 10, 10);
        var tc = a.EnsureTownCenter(Team, 10, 10);
        return (a, sink, inv, tc);
    }

    static void Run(GameAuthority a, double seconds)
    {
        for (double t = 0; t < seconds; t += 0.25) a.Tick(0.25);
    }

    static void Research(GameAuthority a, params string[] ids)
    {
        foreach (var id in ids) a.Tech.Team(Team).Researched.Add(id);
        a.Tech.Raise(Team);
    }

    static void Split()
    {
        LoadAll();
        Assert.Equal(0, TechDatabase.Warnings.Count, "warnings: " + string.Join("; ", TechDatabase.Warnings));
        var buildings = TechRules.ResearchBuildings();
        Assert.Equal("building.town_center,building.school,building.war_academy,building.laboratory", string.Join(",", buildings), "research buildings in window order (0.37: all military research in the Kriegsakademie; 0.34: Wetterkunde in the Labor is age Handwerk like the Labor)");
        Assert.True(TechDatabase.All.Count >= 20, $"at least 20 techs ({TechDatabase.All.Count})");
        foreach (var b in buildings)
        {
            var techs = TechRules.TechsOf(b);
            int least = 3;
            Assert.True(techs.Count >= least, $"{b}: several techs ({techs.Count})");
            Assert.True(techs.Select(t => Math.Max(0, TechDatabase.AgeIndex(t.Age))).Distinct().Count() >= Math.Min(2, techs.Count), $"{b}: techs in several ages");
            Assert.True(TechRules.IsResearchBuilding(b), $"{b}: research building");
            Assert.True(BuildingDatabase.Get(b) != null, $"{b}: exists");
        }
        Assert.True(TechRules.TechsOf(VillageRules.TownCenter).Count < TechDatabase.All.Count / 2, "most techs are not in the town centre");
        Assert.Equal(BuildingUse.Research, BuildingUseRules.UseOf(BuildingDatabase.Get("building.war_academy")), "0.37: the Kriegsakademie opens research");
        Assert.Equal(BuildingUse.Troops, BuildingUseRules.UseOf(BuildingDatabase.Get("building.barracks")), "0.37: the barracks only trains");
        Assert.Equal(BuildingUse.Research, BuildingUseRules.UseOf(BuildingDatabase.Get("building.laboratory")), "laboratory opens research");
        Assert.Equal(BuildingUse.Village, BuildingUseRules.UseOf(BuildingDatabase.Get(VillageRules.TownCenter)), "town centre keeps its window (research button)");
        Assert.False(TechRules.IsResearchBuilding(VillageRules.House), "house researches nothing");
        Assert.Equal("age.village", BuildingDatabase.Get("building.barracks").Age, "barracks: Dorf");
        Assert.Equal("age.village", BuildingDatabase.Get("building.war_academy").Age, "0.37 Kriegsakademie: Dorf");
        Assert.Equal("age.craft", BuildingDatabase.Get("building.laboratory").Age, "laboratory: Handwerk");
        foreach (var t in TechDatabase.All) // 0.36 (playtest): planks from the 3rd age on, stone from the 2nd
        {
            int age = Math.Max(0, TechDatabase.AgeIndex(t.Age));
            if (age < 2) Assert.True(t.Cost.All(c => c.Item != "item.planks"), $"{t.Id}: costs raw wood, not planks (before Handwerk)");
            if (age >= 1) Assert.True(t.Cost.Any(c => c.Item == "item.stone" && c.Amount > 0), $"{t.Id}: costs stone from the 2nd age");
            if (age >= 2) Assert.True(t.Cost.Any(c => c.Item == "item.planks" && c.Amount > 0), $"{t.Id}: costs planks from the 3rd age");
            if (age >= 2) Assert.True(t.Cost.Where(c => c.Item == "item.stone").Sum(c => c.Amount) > t.Cost.Where(c => c.Item == "item.wood").Sum(c => c.Amount), $"{t.Id}: more stone than wood from the 3rd age");
        }
        foreach (var a in TechDatabase.Ages)
            Assert.True(a.Cost.All(c => c.Item != "item.planks"), $"{a.Id}: costs raw wood, not planks");
        Assert.Near(300, TechDatabase.GetAge("age.village").Seconds, 1e-6, "Dorf: 5 min");
        Assert.Near(300, TechDatabase.GetAge("age.craft").Seconds, 1e-6, "Handwerk: 5 min");
        Assert.Near(600, TechDatabase.GetAge("age.industry").Seconds, 1e-6, "Industrie: 10 min");
        Assert.True(TechDatabase.Ages.Skip(1).All(a => a.Effects.Count > 0), "every age advance has a milestone bonus");
        // Every new modifier key has a German text.
        foreach (var key in new[] { TechRules.KeyTrain, TechRules.KeyProduction, TechRules.KeyToolDurability, TechRules.KeyTowerRange,
                     TechRules.KeyTowerDamage, TechRules.KeyWallHealth, TechRules.KeyHeroDamage })
            Assert.False(TechRules.EffectText(new TechEffect { Modifier = key, Value = 10 }).Contains(key), $"{key}: German text");
        Assert.Equal("+25 % Lagerkapazität (Dorfzentrum und alle Lager)", TechRules.EffectText(new TechEffect { Modifier = TechRules.KeyStorage, Value = 25 }), "storage text says what it affects");
        // Age scale for the tests.
        var (auth, _, _, _) = Setup();
        auth.Village.Add(Team, Food, 1000);
        auth.Village.Add(Team, Wood, 1000);
        Research(auth, "tech.baskets");
        auth.AgeTimeScale = 12;
        auth.Handle(Me, new ResearchCommand("age.village"));
        Run(auth, 26);
        Assert.Equal("age.village", auth.Tech.Of(Team).Age, "AgeTimeScale 12: 300 s in 25 s");
    }

    static void HeroPays()
    {
        var (a, sink, inv, _) = Setup();
        // Plan: stockpile first, then the hero.
        var cost = new List<BuildCost> { new() { Item = Food, Amount = 50 }, new() { Item = Wood, Amount = 25 } };
        var plan = TechRules.PaymentPlan(cost, i => i == Food ? 60 : 10, i => 100);
        Assert.True(plan != null && plan[0] == (Food, 50, 0) && plan[1] == (Wood, 10, 15), "plan: food from the stockpile, wood 10 + 15");
        Assert.True(TechRules.PaymentPlan(cost, i => i == Food ? 40 : 10, i => 100)?[0] == (Food, 40, 10), "0.39: the rest of the food from the backpack too");
        Assert.True(TechRules.PaymentPlan(cost, i => i == Food ? 40 : 10, i => i == Food ? 9 : 100) == null, "short of food: nothing");
        Assert.Equal("25 Holz – Lager 10 + Held 15", TechRules.CostLine(cost[1], 10, 40), "cost line with both sources");
        Assert.Equal("25 Holz – Lager 5 + Held 3 (fehlen 17)", TechRules.CostLine(cost[1], 5, 3), "cost line with a shortfall");
        Assert.Equal("Es fehlt: 12 Holz (10 im Lager, 3 im Rucksack)", TechRules.MissingCost(cost, i => i == Food ? 50 : 10, i => 3), "missing counts both");

        a.Village.Add(Team, Food, 50);
        a.Village.Add(Team, Wood, 10);
        inv.Add(Wood, 10);
        a.Handle(Me, new ResearchCommand("tech.baskets")); // 50 food + 25 wood: 10 + 10 is not enough
        Assert.Equal("Es fehlt: 5 Holz (10 im Lager, 10 im Rucksack)", sink.LastNotice, "short by 5");
        Assert.Equal(0, a.Tech.Of(Team).Queue.Count, "nothing queued");
        Assert.Equal(10, inv.Count(Wood), "nothing taken from the hero");
        Assert.Equal(10, a.VillageCount(Team, Wood), "nothing taken from the stockpile");
        inv.Add(Wood, 20);
        sink.Events.Clear();
        a.Handle(Me, new ResearchCommand("tech.baskets"));
        Assert.Equal(1, a.Tech.Of(Team).Queue.Count, "queued: " + sink.LastNotice);
        Assert.Equal(0, a.VillageCount(Team, Wood), "stockpile wood used first");
        Assert.Equal(0, a.VillageCount(Team, Food), "food from the stockpile");
        Assert.Equal(15, inv.Count(Wood), "the rest (15) from the hero: 30 - 15");
        Assert.True(sink.Events.OfType<InventorySyncEvent>().Any(), "inventory synced to the player");
        // Cancel: everything back into the stockpile.
        a.Handle(Me, new CancelResearchCommand("tech.baskets"));
        Assert.Equal(25, a.VillageCount(Team, Wood), "refund into the stockpile");
        // Only from the stockpile when it has enough: the inventory stays.
        a.Village.Add(Team, Food, 50);
        a.Handle(Me, new ResearchCommand("tech.baskets"));
        Assert.Equal(15, inv.Count(Wood), "hero untouched when the stockpile pays");
        Assert.Equal(0, a.VillageCount(Team, Wood), "stockpile paid");
    }

    static void StorageBonus()
    {
        var (a, _, _, tc) = Setup();
        var store = a.Buildings;
        int baseCap = StorageRules.Capacity(store.All, Team, Wood);
        Assert.Equal(200, baseCap, "town centre: 200 per item");
        a.Buildings.Add(new Building { Def = VillageRules.Storehouse, X = 30, Z = 30, Team = Team });
        Assert.Equal(300, StorageRules.Capacity(store.All, Team, Wood), "plus a storehouse: 300");
        a.VillageDeposit(Team, Wood, 300);
        Assert.Equal(300, a.VillageCount(Team, Wood), "full at 300");
        Assert.Equal(300, TechRules.StorageCapacity(store.All, a.Tech, Team, Wood), "no research: 300");
        Research(a, "tech.storage_pits", "tech.granary"); // 0.36: unlock store levels 1 and 2
        Assert.Equal(300, a.VillageCount(Team, Wood), "research does not change the contents");
        Assert.Equal(300, TechRules.StorageCapacity(store.All, a.Tech, Team, Wood), "0.36: research alone adds no capacity");
        Assert.Equal(2, a.StoreMaxLevel(Team), "0.36: two store levels unlocked");
        tc.StoreLevel = 1; // the town centre built one level: 200 × 1.3 + 100
        Assert.Equal(360, TechRules.StorageCapacity(store.All, a.Tech, Team, Wood), "capacity with one town centre level (what the displays show)");
        int took = a.VillageDeposit(Team, Wood, 500);
        Assert.Equal(60, took, "the authority takes exactly up to the shown capacity");
        Assert.Equal(360, a.VillageCount(Team, Wood), "full at 360");
        int food = StorageRules.Capacity(store.All, Team, "item.bread"); // 0.32: per food item
        Assert.Equal(food, TechRules.StorageCapacity(store.All, a.Tech, Team, "item.bread"), "food items: the store levels are in the building capacity");
        Assert.Equal(int.MaxValue, TechRules.StorageCapacity(store.All, a.Tech, Team, Food), "0.32: Nahrung (the sum) has no cap");
        string tip = TechRules.StorageBeforeAfter(300, 90, 20, 25);
        Assert.True(tip.Contains("Dorfzentrum und jedes Lager") && tip.Contains("je Rohstoff: 360 → 435") && tip.Contains("je Lebensmittel: 108 → 130"), "before/after: " + tip);
    }

    static void EffectHooks()
    {
        var (a, _, _, tc) = Setup();
        var mill = a.Buildings.Add(new Building { Def = FoodRules.Mill, X = 40, Z = 40, Team = Team });
        Assert.Near(1.0, a.ProductionFactor(mill), 1e-9, "no research");
        Research(a, "tech.millwright");
        Assert.Near(1.25, a.ProductionFactor(mill), 1e-9, "Mühlenbau +25 %");
        // Tools: +50 % durability = 2 strikes of 3 wear.
        Assert.Equal(3, a.ToolStrikes(Team, 3), "no research: every strike wears");
        Research(a, "tech.tool_care");
        int worn = 0;
        for (int i = 0; i < 30; i++) worn += a.ToolStrikes(Team, 1);
        Assert.Equal(20, worn, "30 strikes wear 20 (1.5 × longer)");
        Assert.Equal(2, a.ToolStrikes(2, 2), "other team unchanged");
        // Towers, walls, hero.
        var tower = a.Buildings.Add(new Building { Def = DefenseRules.Watchtower, X = 50, Z = 50, Team = Team });
        Assert.Near(20, a.TowerRange(tower, 20), 1e-6, "base range");
        Research(a, "tech.longbows", "tech.crossbows");
        Assert.Near(24, a.TowerRange(tower, 20), 1e-6, "Langbögen +20 % range");
        Assert.Near(13, a.TowerDamage(tower, 10), 1e-4, "Armbrüste +30 % damage");
        var pal = a.Buildings.Add(new Building { Def = DefenseRules.Palisade, X = 60, Z = 60, Team = Team });
        a.HurtBuilding(pal, 65, 0);
        Assert.Near(65, pal.Damage, 1e-3, "no wall research: full damage");
        Research(a, "tech.sharpened_stakes");
        a.HurtBuilding(pal, 65, 0);
        Assert.Near(115, pal.Damage, 1e-3, "Verstärkte Palisaden: 65 / 1.3 = 50");
        var house = a.Buildings.Add(new Building { Def = VillageRules.House, X = 70, Z = 70, Team = Team });
        Assert.Near(40, a.WallDamage(house, BuildingDatabase.Get(VillageRules.House), 40), 1e-4, "other buildings: unchanged");
        Assert.Near(10, a.HeroDamage(Me, 10), 1e-4, "hero: base damage");
        Research(a, "tech.weapon_drill");
        Assert.Near(12, a.HeroDamage(Me, 10), 1e-4, "Waffenübung +20 %");
        // Training speed: Dorfverwaltung +30 % (and the Dorf milestone +10 %).
        Research(a, "tech.administration");
        Assert.Near(1.30, a.ModifierFactor(Team, TechRules.KeyTrain), 1e-9, "training +30 %");
        a.Tech.Team(Team).Age = "age.village";
        a.Tech.Raise(Team);
        Assert.Near(1.40, a.ModifierFactor(Team, TechRules.KeyTrain), 1e-9, "plus the Dorf milestone");
    }

    static void OwnBuildingOnly()
    {
        var (a, sink, _, tc) = Setup();
        a.Village.Add(Team, Food, 2000);
        a.Village.Add(Team, Wood, 2000);
        a.Village.Add(Team, Stone, 2000);
        a.Tech.Team(Team).Age = "age.village";
        Research(a, "tech.baskets", "tech.stone_tools");
        var school = a.Buildings.Add(new Building { Def = "building.school", X = 30, Z = 10, Team = Team });
        var barracks = a.Buildings.Add(new Building { Def = "building.war_academy", X = 40, Z = 10, Team = Team }); // 0.37: the Kriegsakademie
        // Every tech belongs to exactly one building; the town centre keeps only general techs (storage, administration, basics).
        foreach (var t in TechDatabase.All) Assert.True(TechRules.IsResearchBuilding(TechRules.BuildingOf(t.Id)), $"{t.Id}: one research building");
        Assert.True(TechRules.TechsOf(VillageRules.TownCenter).All(t => t.Area is "logistics" or "exploration" || t.WorkerLevel > 0), "town centre: general techs only (0.36: and the worker ladder)");
        Assert.True(TechRules.TechsOf(VillageRules.TownCenter).All(t => t.Effects.All(e => !e.Modifier.StartsWith("tower.") && !e.Modifier.StartsWith("hero.") && !e.Modifier.StartsWith("troop"))), "no war techs in the town centre");
        // A school tech sent to the town centre or the barracks: refused with a German notice, nothing taken.
        int wood0 = a.VillageCount(Team, Wood);
        a.Handle(Me, new ResearchCommand("tech.felling", tc.Id));
        Assert.True(a.Tech.Of(Team).Queue.Count == 0 && sink.LastNotice == "„Fälltechnik“ wird nur im Gebäude „Schule“ erforscht" && a.VillageCount(Team, Wood) == wood0, "school tech at the town centre refused");
        a.Handle(Me, new ResearchCommand("tech.felling", barracks.Id));
        Assert.True(a.Tech.Of(Team).Queue.Count == 0, "school tech at the barracks refused");
        a.Handle(Me, new ResearchCommand("tech.longbows", school.Id));
        Assert.True(a.Tech.Of(Team).Queue.Count == 0 && sink.LastNotice.Contains("Kriegsakademie"), "academy tech at the school refused");
        a.Handle(Me, new ResearchCommand("age.craft", school.Id));
        Assert.True(a.Tech.Of(Team).Queue.Count == 0 && sink.LastNotice.StartsWith("Den Aufstieg"), "age advance only in the town centre");
        a.Handle(Me, new ResearchCommand("tech.felling", 999999));
        Assert.Equal(0, a.Tech.Of(Team).Queue.Count, "unknown building refused");
        // The right building: queued there.
        a.Handle(Me, new ResearchCommand("tech.felling", school.Id));
        a.Handle(Me, new ResearchCommand("tech.longbows", barracks.Id));
        var q = a.Tech.Of(Team).Queue;
        Assert.True(q.Any(j => j.Id == "tech.felling" && j.BuildingId == school.Id) && q.Any(j => j.Id == "tech.longbows" && j.BuildingId == barracks.Id), "queued at their own buildings");
        // Without a building id the server picks one of the right type (scripts, older callers).
        a.Handle(Me, new ResearchCommand("tech.quarrying"));
        Assert.True(a.Tech.Of(Team).Queue.Any(j => j.Id == "tech.quarrying" && j.BuildingId == school.Id), "id 0: a building of the right type");
        Assert.Equal(null, TechRules.WrongBuildingProblem("tech.felling", "building.school"), "rule: right building");
        Assert.Equal(null, TechRules.WrongBuildingProblem("age.village", VillageRules.TownCenter), "rule: ages in the town centre");
    }

    static void OldSaves()
    {
        var (a, _, _, tc) = Setup();
        // A 0.14 save: Metallurgie was researched at the furnace, Mechanik at the school.
        var old = new TechTeamData { Team = Team, Age = "age.industry", Researched = { "tech.baskets", "tech.metallurgy", "tech.granary" } };
        a.Tech.ReplaceAll(new[] { old });
        Assert.True(a.Tech.Of(Team).Has("tech.metallurgy") && a.Tech.Of(Team).Has("tech.granary"), "researched techs kept");
        Assert.Near(1, a.Modifier(Team, StoreRules.KeyLevels), 1e-9, "their effects apply (0.36: a store level)");
        // A queued job at the furnace (0.14 metallurgy building): no laboratory → refunded on the next tick.
        var furnace = a.Buildings.Add(new Building { Def = "building.furnace", X = 30, Z = 10, Team = Team });
        var t = a.Tech.Team(Team);
        t.Researched.Remove("tech.metallurgy");
        t.Queue.Add(new ResearchJob { Id = "tech.metallurgy", BuildingId = furnace.Id, Progress = 5 });
        a.Tech.Raise(Team);
        int stone = a.VillageCount(Team, Stone), stoneFree = a.StorageFree(Team, Stone);
        a.Tick(0.1);
        Assert.Equal(0, a.Tech.Of(Team).Queue.Count, "job at the wrong building type dropped");
        Assert.Equal(stone + Math.Min(stoneFree, TechRules.CostOf("tech.metallurgy").Where(c => c.Item == Stone).Sum(c => c.Amount)), a.VillageCount(Team, Stone), "refunded (0.36: up to the storage room)");
        // With a laboratory it moves there.
        var lab = a.Buildings.Add(new Building { Def = "building.laboratory", X = 40, Z = 10, Team = Team });
        t.Queue.Add(new ResearchJob { Id = "tech.metallurgy", BuildingId = furnace.Id, Progress = 5 });
        a.Tech.Raise(Team);
        a.Tick(0.1);
        Assert.True(a.Tech.Of(Team).Queue.Count == 1 && a.Tech.Of(Team).Queue[0].BuildingId == lab.Id, "job moved to the laboratory");
    }
}
