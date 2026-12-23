using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.49 (package K): economy and balance - advance beside research, weapons by age, fields, hunting areas, drill, fuel, greenhouse, cloth, the wonder's raids and rewards, old saves.</summary>
public static class Balance49Tests
{
    const int Me = 1, Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("balance49: the advance runs beside the research of the town centre; the way to the ages", Ages);
        add("balance49: one of several buildings opens an age (buildingsAny), missing ones are named", AnyBuilding);
        add("balance49: spears and bows in the Dorf, swords from the Handwerk on; the task list leads there", Weapons);
        add("balance49: a harvest is 20 grain, 30 with the three-field rotation; a field feeds more than before", Fields);
        add("balance49: hunting lodges in one area share its game, idle ones take nothing", Hunting);
        add("balance49: drill, wood generator and planks as fuel by the numbers", Machines);
        add("balance49: the greenhouse turns grain into apples in winter, only with power", Greenhouse);
        add("balance49: cloth is asked for by big houses and the trading ship", Cloth);
        add("balance49: every section of the wonder draws one bigger raid, announced ahead, none in peace", WonderRaids);
        add("balance49: the finished wonder is worth it: 25 percent, costume, start stock", WonderReward);
        add("balance49: worlds and buildings of 0.47/0.48 load with defaults", OldSaves);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts) { facts = default; return false; }
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) => Array.Empty<(ResourceId, NodeFacts)>();
    }

    sealed class Sink : IEventSink
    {
        public readonly List<string> Notices = new();
        public void Send(int netId, GameEvent e) { if (e is NoticeEvent n) Notices.Add(n.Text); }
        public void Broadcast(GameEvent e) { if (e is NoticeEvent n) Notices.Add(n.Text); }
    }

    sealed class World
    {
        public GameAuthority A;
        public Sink S;
        public WorldChanges C;
        public Building Centre;
        public TechTeamData T => A.Tech.Team(Team);
    }

    static string Data(string f) => File.ReadAllText(Path.Combine(Program.DataFolder, f));

    static void Load()
    {
        ItemDatabase.LoadFromJson(Data("items.json"));
        RecipeDatabase.LoadFromJson(Data("recipes.json"));
        BuildingDatabase.LoadFromJson(Data("buildings.json"));
        EnemyDatabase.LoadFromJson(Data("enemies.json"));
        TechDatabase.LoadAgesFromJson(Data("ages.json"));
        TechDatabase.LoadTechsFromJson(Data("techs.json"));
        OnboardDatabase.LoadFromJson(Data("tasks.json"));
    }

    static World Setup(EnemyMode mode = EnemyMode.Normal)
    {
        Load();
        var w = new World { C = new WorldChanges(49) { Now = 1000 }, S = new Sink() };
        w.A = new GameAuthority(w.C, new PileStore(), new NoNodes())
        {
            Sink = w.S, GroundAt = (_, _) => 2f, Village = new VillageStore(), Tech = new TechStore(), EnemyMode = mode, EnemySpawning = false,
            AllowDebugCommands = true, Events = new EventBus(), FactionStates = new FactionStore(),
        };
        w.A.AddPlayer(Me, new Inventory(24), 0, 0);
        w.Centre = w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = 0 });
        return w;
    }

    static void Run(World w, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds && until?.Invoke() != true; t += 0.1)
        {
            w.C.Now += 0.1;
            w.A.Tick(0.1);
        }
    }

    static void Stock(World w, int n)
    {
        w.A.Village.Add(Team, VillageRules.Food, n);
        foreach (string item in new[] { "item.wood", "item.stone", "item.planks", "item.iron_bar" }) w.A.Village.Add(Team, item, n);
    }

    /// <summary>Only the food priority on: idle workers take places at food buildings.</summary>
    static void Food(World w) => w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 4, ["build"] = 0, ["transport"] = 0 });

    static BuildingDef Def(string id) => BuildingDatabase.Get(id) ?? throw new Exception("no " + id);

    // ---------------------------------------------------------------- balance 9: ages

    static void Ages()
    {
        var w = Setup();
        Stock(w, 900);
        w.T.Researched.Add("tech.baskets");
        w.A.Handle(Me, new ResearchCommand("tech.stone_tools"));
        w.A.Handle(Me, new ResearchCommand("age.village"));
        Assert.Equal(2, w.T.Queue.Count, "both paid and queued: " + w.S.Notices.LastOrDefault());
        Assert.True(w.T.Queue.All(j => TechRules.IsRunning(j, w.T)), "both run at once");
        Run(w, 5);
        Assert.True(w.T.Queue.All(j => j.Progress > 4), "both go on");
        w.A.Handle(Me, new ResearchCommand("tech.wheelbarrow"));
        Assert.Equal(2, w.T.Queue.Count, "a research of the next age still waits for it");
        double t0 = w.C.Now - 5, techAt = 0;
        Run(w, 400, () =>
        {
            if (techAt == 0 && w.T.Has("tech.stone_tools")) techAt = w.C.Now - t0;
            return w.T.Age == "age.village";
        });
        double ageAt = w.C.Now - t0;
        Assert.True(techAt > 0 && techAt < ageAt, $"the short research is done first ({techAt:0} s)");
        Assert.True(Math.Abs(ageAt - 150) < 1.5, $"Dorf after 2:30 ({ageAt:0.0} s)");
        // The bare advances of all ages, without a research in between.
        double all = TechDatabase.Ages.Sum(a => a.Seconds);
        Assert.Near(4590, all, 1e-6, "all advances: 76.5 min (79 before)");
        // An older save may hold both jobs in one line: they simply run side by side now.
        var old = JsonSerializer.Deserialize<TechTeamData>(JsonSerializer.Serialize(new TechTeamData
        {
            Team = Team, Queue = { new ResearchJob { Id = "tech.baskets", BuildingId = 5 }, new ResearchJob { Id = "tech.stone_tools", BuildingId = 5 }, new ResearchJob { Id = "age.village", BuildingId = 5 } },
        }));
        Assert.Equal("True,False,True", string.Join(",", old.Queue.Select(j => TechRules.IsRunning(j, old))), "an old queue");
        Assert.Equal(2, TechRules.LaneLength(old, 5, false), "two researches in line");
        Assert.Equal(1, TechRules.LaneLength(old, 5, true), "one advance");
    }

    static void AnyBuilding()
    {
        var w = Setup();
        Assert.Equal(0, TechDatabase.Warnings.Count, string.Join("; ", TechDatabase.Warnings));
        var steam = TechDatabase.GetAge("age.steam");
        w.T.Age = TechDatabase.Ages[steam.Index - 1].Id;
        foreach (string t in steam.Requires) w.T.Researched.Add(t);
        Assert.Equal("Benötigt: Mechanikwerkstatt, Holzgenerator oder Wasserrad", TechRules.AgeProblem(steam, w.T, w.A.Buildings.All, Team), "names both ways");
        w.A.Buildings.Add(new Building { Def = "building.mechanics_workshop", X = 20, Z = 0, Team = Team });
        var wheel = w.A.Buildings.Add(new Building { Def = "building.water_wheel", X = 40, Z = 0, Team = Team, Construction = 0 });
        Assert.Equal("Benötigt: Holzgenerator oder Wasserrad", TechRules.AgeProblem(steam, w.T, w.A.Buildings.All, Team), "a site is not enough");
        wheel.Construction = null;
        Assert.Equal(null, TechRules.AgeProblem(steam, w.T, w.A.Buildings.All, Team), "the water wheel opens the steam age");
        wheel.Def = "building.burner_generator";
        Assert.Equal(null, TechRules.AgeProblem(steam, w.T, w.A.Buildings.All, Team), "so does the wood generator");
        // Everything an age asks for can be built in the age before it.
        foreach (var a in TechDatabase.Ages)
            foreach (string id in a.Buildings.Concat(a.BuildingsAny))
                Assert.True(TechRules.AgeIndex(new TechTeamData { Age = Def(id).Age }) < a.Index, $"{a.Id} asks for {id} of {Def(id).Age}");
    }

    // ---------------------------------------------------------------- balance 2: soldiers of the Dorf

    static void Weapons()
    {
        var w = Setup();
        string Lock(string item) => WeaponRules.Lock(WeaponRules.Products.First(p => p.Item == item), w.T);
        w.T.Age = "age.village";
        Assert.Equal("age.village", Def("building.weapon_smith").Age, "the smith is a building of the Dorf");
        Assert.Equal(null, Lock("item.spear"), "spears at once");
        Assert.Equal(null, Lock("item.bow"), "bows at once");
        Assert.Equal("Zeitalter Handwerk", Lock("item.sword"), "swords later");
        w.T.Age = "age.craft";
        Assert.Equal(null, Lock("item.sword"), "swords in the Handwerk");
        // The chapter of the Dorf says what soldiers need, in this order, and nothing of a later age.
        var tasks = OnboardDatabase.Tasks.ToList();
        int smith = tasks.FindIndex(t => t.Id == "weapon_smith"), soldiers = tasks.FindIndex(t => t.Id == "defence");
        Assert.True(smith >= 0 && smith < soldiers && tasks[smith].FromAge == 1 && tasks[soldiers].FromAge == 1, "smith before soldiers, both in the Dorf");
        Assert.True(tasks[soldiers].Hint.Contains("Speerträger") && !tasks[soldiers].Hint.Contains("Krieger aus"), tasks[soldiers].Hint);
        foreach (var t in tasks.Where(t => t.Kind == "build"))
            Assert.True(t.Keys.Any(k => TechRules.AgeIndex(new TechTeamData { Age = Def(k).Age }) <= t.FromAge), $"task {t.Id} can be done in its chapter");
    }

    // ---------------------------------------------------------------- balance 8: food

    static void Fields()
    {
        Load();
        Assert.Equal(20, FoodRules.HarvestYield(1), "a harvest");
        Assert.Equal(30, FoodRules.HarvestYield(1.5), "with the rotation");
        Assert.Equal(30, FoodRules.HarvestRoom, "both fit into the field");
        var rotation = TechDatabase.Get("tech.crop_rotation");
        Assert.True(rotation.Age == "age.village" && rotation.Building == "building.school", "in the school of the Dorf");
        var w = Setup();
        w.T.Researched.Add(rotation.Id);
        Assert.Near(50, w.A.Modifier(Team, TechRules.KeyFieldYield), 1e-9, "+50 percent");
        Assert.True(TechRules.EffectText(rotation.Effects[0]).Contains("Getreide je Ernte"), TechRules.EffectText(rotation.Effects[0]));
        foreach (bool research in new[] { false, true })
        {
            w = Setup();
            if (research) w.T.Researched.Add(rotation.Id);
            Food(w);
            var f = w.A.Buildings.Add(new Building { Def = FoodRules.Field, X = 14, Z = 0, Team = Team });
            w.A.SpawnWorker(Team, 16, -1);
            Run(w, FoodRules.GrowSeconds + 100, () => GameAuthority.StoredCount(f, FoodRules.Grain) > 0);
            Assert.Equal(research ? 30 : 20, GameAuthority.StoredCount(f, FoodRules.Grain), $"harvested (research {research})");
        }
    }

    static void Hunting()
    {
        Load();
        Assert.Near(0, HuntingRules.Overlap(30, 30, 60), 1e-9, "apart");
        Assert.Near(1, HuntingRules.Overlap(30, 30, 0), 1e-9, "the same area");
        Assert.Near(0.391, HuntingRules.Overlap(30, 30, 30), 0.001, "one radius apart: 39 percent");
        double now = 5000;
        Building Lodge(long id, int x, bool hunts = true) => new()
        {
            Id = id, Def = FoodRules.Hunter, X = x, Z = 0, Team = Team, Food = new FoodState { Stock = 5, StockTime = hunts ? now - 30 : now - HuntingRules.ActiveSeconds - 1 },
        };
        var a = Lodge(1, 0);
        double Per(params Building[] all) => HuntingRules.StockOf(HuntingRules.Crowd(a, all, now)).Regen;
        Assert.Near(FoodRules.GameRegenPerMinute, Per(a), 1e-9, "alone: all of it");
        Assert.Near(FoodRules.GameRegenPerMinute / 2, Per(a, Lodge(2, 0)), 1e-6, "two at one place: half each");
        Assert.Near(FoodRules.GameRegenPerMinute / 3, Per(a, Lodge(2, 0), Lodge(3, 0)), 1e-6, "three: a third, so more lodges bring no more game");
        Assert.Near(FoodRules.GameRegenPerMinute, Per(a, Lodge(2, 0, hunts: false)), 1e-9, "an empty lodge takes nothing");
        Assert.Near(FoodRules.GameRegenPerMinute, Per(a, Lodge(2, 400)), 1e-9, "a lodge far away takes nothing");
        Assert.True(HuntingRules.StatusText(a, new[] { a, Lodge(2, 0) }, now).Contains("Andere Jagdhütten") && !HuntingRules.StatusText(a, new[] { a }, now).Contains("Andere"), "the window says why");
        // An old world of 0.48 has the state of every lodge; nothing new is stored.
        Assert.True(JsonSerializer.Deserialize<Building>(JsonSerializer.Serialize(a)).Food.Stock == 5, "stock kept");
    }

    // ---------------------------------------------------------------- balance 7, 10, 11

    static void Machines()
    {
        Load();
        var drill = Def(DrillRules.Drill);
        var speeds = TechDatabase.All.SelectMany(t => t.Effects).Where(e => e.Modifier == "drill.speed").Sum(e => e.Value);
        Assert.Near(35, speeds, 1e-9, "all drill researches: +35 percent (120 before), the drill itself is twice as fast");
        double iron = drill.Mine.Produces.Find(y => y.Item == "item.iron_ore").PerMinute;
        Assert.Near(2.4, iron, 1e-6, "iron at the start: twice as much");
        double full = iron * (1 + speeds / 100) * 2, before = 1.2 * 2.2 * 2;
        Assert.True(full > before && full < before * 1.3, $"fully researched and built up {full:0.00} instead of {before:0.00} ore per minute");
        // Wood generator: from the guild age on, 16 kW feed a saw or a mill with room to spare.
        var gen = Def("building.burner_generator");
        Assert.True(gen.Age == "age.guild" && gen.PowerOutput == 16, "16 kW in the guild age");
        Assert.True(gen.PowerOutput < Def("building.water_wheel").PowerOutput, "the water wheel by a river stays the stronger one");
        // One log and the planks sawn from it are worth about the same in fire and generator.
        const double planksPerLog = 6; // the saw
        Assert.Near(10, PowerRules.FuelSecondsOf(gen, FoodRulesPlanks), 1e-9, "a plank in the generator");
        Assert.True(PowerRules.FuelSecondsOf(gen, FoodRulesPlanks) * planksPerLog <= PowerRules.FuelSecondsOf(gen, "item.wood"), "sawing does not multiply the energy");
    }

    const string FoodRulesPlanks = "item.planks";

    static void Greenhouse()
    {
        Load();
        var def = Def(GreenhouseRules.Id);
        Assert.Equal(0, BuildingDatabase.Warnings.Count, string.Join("; ", BuildingDatabase.Warnings));
        Assert.True(def.RequiresPower && def.Age == "age.gnometech" && def.WorkerSlots == 3, "a powered house of the last age");
        Assert.True(TechDatabase.Get(GreenhouseRules.Tech).Unlocks.Contains(def.Id) && def.Requires.Contains(GreenhouseRules.Tech), "opened by its research");
        Assert.True(SmeltRules.Workshops.Contains(def.Id) && def.JobCategory == "food", "a workshop, its places are filled by the food priority");
        // Food per gardener against a hunter with an area of his own.
        double perMinute = GreenhouseRules.ApplesPerBatch * 60 / GreenhouseRules.BatchSeconds * ItemDatabase.Get(FoodRules.Apple).Food;
        Assert.True(perMinute >= 60, $"{perMinute:0} food a minute");
        var w = Setup();
        var house = w.A.Buildings.Add(new Building { Def = def.Id, X = 20, Z = 0, Team = Team, Storage = new List<SlotData> { new() { Item = FoodRules.Grain, Count = 20 } } });
        Food(w);
        w.A.SpawnWorker(Team, 23, 8);
        Run(w, 90);
        Assert.Equal(0, GameAuthority.StoredCount(house, FoodRules.Apple), "no power, no apples");
        Assert.True(w.A.Buildings.Get(house.Id) != null && PowerNeedRules.Requires(def), "the window names the power");
        // Three Holzgeneratoren need no stoker: 48 kW for 40 kW.
        for (int i = 0; i < 3; i++)
            w.A.Buildings.Add(new Building { Def = PowerRules.BurnerGenerator, X = 32, Z = i * 3, Team = Team, Storage = new List<SlotData> { new() { Item = "item.wood", Count = 50 } } });
        w.A.Buildings.Add(new Building { Def = PowerRules.Pole, X = 29, Z = 3, Team = Team });
        Run(w, 130, () => GameAuthority.StoredCount(house, FoodRules.Apple) >= GreenhouseRules.ApplesPerBatch);
        Assert.True(GameAuthority.StoredCount(house, FoodRules.Apple) >= GreenhouseRules.ApplesPerBatch, $"apples with power: '{SmeltRules.StatusText(house)}'");
        Assert.True(GameAuthority.StoredCount(house, FoodRules.Grain) <= 20 - GreenhouseRules.GrainPerBatch, "grain used");
    }

    // ---------------------------------------------------------------- balance 12

    static void Cloth()
    {
        Load();
        int Need(string id) => Enumerable.Range(2, UpgradeRules.MaxLevelOf(Def(id)) - 1).Sum(l => UpgradeRules.Cost(Def(id), l).Where(c => c.Item == "item.cloth").Sum(c => c.Amount));
        Assert.True(BoatRules.Get(BoatRules.Large).Cost.Any(c => c.Item == "item.cloth" && c.Amount == 10), "sails of the trading ship");
        Assert.False(BoatRules.Get(BoatRules.Small).Cost.Any(c => c.Item == "item.cloth"), "the first boat needs no weaving mill");
        Assert.True(Need("building.house") >= 3 && Need("building.tenement") >= 20 && Need("building.apartment_block") >= 40, "bigger houses take cloth");
    }

    // ---------------------------------------------------------------- balance 6: the wonder

    static Building Wonder(World w, int tier) => w.A.Buildings.Add(new Building { Def = WonderRules.Wonder, X = 14, Z = 0, Team = Team, Tier = tier });

    static void Begin(World w, Building b)
    {
        foreach (var c in WonderRules.Cost(Def(WonderRules.Wonder), WonderRules.Done(b) + 1)) w.A.Village.Add(Team, c.Item, c.Amount);
        Assert.True(w.A.StartUpgrade(Me, b.Id), "section begun");
        b.UpgradeMissing = b.UpgradeWait = null;
    }

    static void WonderRaids()
    {
        var def = new Func<BuildingDef>(() => Def(WonderRules.Wonder));
        var w = Setup();
        w.T.Age = "age.gnometech";
        for (int i = 0; i < 40; i++) w.A.SpawnWorker(Team, 5, -5 - i % 6);
        var raids = new List<(int Size, string Source)>();
        w.A.RaidAnnounced += (_, plan, source) => raids.Add((plan.Total, source));
        int ordinary = ThreatRules.Plan(w.A.FactsOf(Team, fresh: true), EnemyMode.Normal).Total;
        var b = Wonder(w, 0);
        for (int section = 2; section <= 5; section++)
        {
            Begin(w, b);
            w.A.AddUpgradeWork(b, WonderRules.Seconds(def(), section) * 0.45);
            Run(w, 3);
            Assert.Equal(section - 2, raids.Count, $"section {section}: nothing before half");
            w.A.AddUpgradeWork(b, WonderRules.Seconds(def(), section) * 0.1);
            Run(w, 3);
            Assert.Equal(section - 1, raids.Count, $"section {section}: announced at half");
            Assert.Equal("wonder", raids[^1].Source, "source");
            var r = w.A.RaidOf(Team);
            Assert.True(Math.Abs(r.ArrivesAt - w.C.Now - WonderRules.RaidWarnSeconds) < 4, "three minutes ahead");
            if (section == 2) // cancelled and begun again: no second raid; saved in between
            {
                Assert.True(w.S.Notices.Any(n => n.Contains(WonderRules.TextRaidName)), "the warning says why");
                w.A.Handle(Me, new UpgradeBuildingCommand(b.Id, Cancel: true));
                var copy = JsonSerializer.Deserialize<WonderState>(JsonSerializer.Serialize(b.Wonder.Clone()));
                Assert.True(copy.RaidCalled == 2 && copy.RaidCame == 0, "announced, not here yet: kept in the save");
            }
            Run(w, WonderRules.RaidWarnSeconds + 5, () => r.Running);
            Assert.True(r.Running && b.Wonder.RaidCame == section, "it came");
            w.A.ClearRaiders();
            if (section == 2)
            {
                Begin(w, b);
                w.A.AddUpgradeWork(b, WonderRules.Seconds(def(), section) * 0.6);
                Run(w, 5);
                Assert.Equal(1, raids.Count, "one raid for a section");
            }
            w.A.AddUpgradeWork(b, 1e6);
            Assert.Equal(section, WonderRules.Done(b), "section done");
        }
        for (int i = 1; i < raids.Count; i++) Assert.True(raids[i].Size >= raids[i - 1].Size, "every one at least as big: " + string.Join(",", raids.Select(x => x.Size)));
        Assert.True(raids[^1].Size > ordinary * 1.4, $"the last is far bigger than an ordinary one ({raids[^1].Size} against {ordinary})");
        Assert.True(Enumerable.Range(2, 4).Select(WonderRules.RaidFactor).SequenceEqual(new[] { 1.25, 1.5, 1.75, 2 }), "factors");
        // Nothing in a peaceful world.
        var p = Setup(EnemyMode.Peaceful);
        int none = 0;
        p.A.RaidAnnounced += (_, _, _) => none++;
        var q = Wonder(p, 0);
        Begin(p, q);
        p.A.AddUpgradeWork(q, WonderRules.Seconds(def(), 2) * 0.7);
        Run(p, 5);
        Assert.Equal(0, none, "peaceful: no raid");
    }

    static void WonderReward()
    {
        var w = Setup(EnemyMode.Off);
        Wonder(w, 4);
        Run(w, 1.5);
        foreach (string key in new[] { TechRules.KeyProduction, TechRules.KeyResearch, TechRules.KeyGather, TechRules.KeyBuild, TechRules.KeyTrain, MilitaryRules.KeyDamage })
            Assert.Near(25, w.A.Modifier(Team, key), 1e-9, key);
        Assert.False(WonderRules.BonusText(Def(WonderRules.Wonder)).Contains('.'), "every bonus has a German text: " + WonderRules.BonusText(Def(WonderRules.Wonder)));
        // The costume is the last one, never comes from the dice and travels like every other look.
        var (name, skin) = HeroSkin.Costumes[^1];
        Assert.True(name == HeroSkin.WonderCostume && skin.HasReward && HeroSkin.Parse(skin.Code).Equals(skin), "costume");
        Assert.Equal(1, HeroSkin.Costumes.Count(c => c.Skin.HasReward), "only this one");
        var rng = new Random(49);
        for (int i = 0; i < 2000; i++) Assert.False(HeroSkin.Random(rng).HasReward, "not from the dice");
        // "Erbe der Weltenuhr": more to begin with, for players' clans only.
        int Food(bool legacy, bool player)
        {
            var s = Setup();
            s.A.WonderLegacy = legacy;
            if (player) s.A.SeedPlayerStock(Team); else s.A.SeedStartStock(Team);
            return s.A.VillageCount(Team, VillageRules.Food);
        }
        Assert.Equal(100, Food(false, true), "an ordinary world");
        Assert.Equal(400, Food(true, true), "with the legacy");
        Assert.Equal(100, Food(true, false), "an AI village gets the ordinary stock");
        int cap = w.A.StorageCapacity(Team, "item.stone");
        Assert.True(WonderRules.LegacyStock.Where(kv => kv.Key.StartsWith("item.")).All(kv => kv.Value <= cap), "fits into the town centre");
    }

    // ---------------------------------------------------------------- old worlds

    static void OldSaves()
    {
        Load();
        var b = JsonSerializer.Deserialize<Building>("{\"Id\":7,\"Def\":\"building.wonder\",\"X\":1,\"Z\":2,\"Team\":1,\"Tier\":3,\"Wonder\":{\"Fallen\":false}}");
        Assert.True(b.Wonder.RaidCame == 0 && WonderRules.RaidDue(b, Def(WonderRules.Wonder)) == 0, "a wonder of 0.48 between two sections draws nothing");
        b.Upgrade = WonderRules.Seconds(Def(WonderRules.Wonder), 5) * 0.8f;
        Assert.Equal(5, WonderRules.RaidDue(b, Def(WonderRules.Wonder)), "one that is being built draws its raid");
        // Drones, portals and harbours placed before their new age stay as they are: only the build menu asks for the age.
        var t = new TechTeamData { Age = "age.village" };
        Assert.True(TechRules.BuildingLock(Def("building.portal"), t) != null, "a new portal waits for the Handwerk");
        // Researches moved to another age stay researched.
        t.Researched.Add("tech.workers_network");
        Assert.Equal(TechStatus.Done, TechRules.StatusOf(TechDatabase.Get("tech.workers_network"), t, out _), "kept");
    }
}
