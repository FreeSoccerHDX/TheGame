using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.46 (package G): the wonder "Weltenuhr" - data, sections, record, bonus, loss of a section, counters, task.</summary>
public static class Wonder46Tests
{
    const int Me = 1, Other = 2, Team = VillageRules.DefaultTeam, Enemy = Team + 1;

    public static void Register(Action<string, Action> add)
    {
        add("wonder46: data - five sections, 8x8, one per clan, every material of a section fits a built-up stockpile", Data);
        add("wonder46: sections one after the other, notices to all clans, record and bonus at the end", Sections);
        add("wonder46: carriers and builders raise a section; the window's time agrees", Workers);
        add("wonder46: beaten down it loses one section, the running one first, never the first, again only after a repair", Beaten);
        add("wonder46: clone, json and village file keep sections, record and counters", Keeps);
        add("wonder46: the task appears in the last age and counts the sections", Task);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts) { facts = default; return false; }
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) => Array.Empty<(ResourceId, NodeFacts)>();
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, string Text)> Notices = new();
        public void Send(int netId, GameEvent e) { if (e is NoticeEvent n) Notices.Add((netId, n.Text)); }
        public void Broadcast(GameEvent e) { if (e is NoticeEvent n) Notices.Add((0, n.Text)); }
    }

    sealed class World
    {
        public GameAuthority A;
        public Sink S;
        public WorldChanges C;
    }

    static void Load()
    {
        string Text(string f) => File.ReadAllText(Path.Combine(Program.DataFolder, f));
        ItemDatabase.LoadFromJson(Text("items.json"));
        RecipeDatabase.LoadFromJson(Text("recipes.json"));
        BuildingDatabase.LoadFromJson(Text("buildings.json"));
        TechDatabase.LoadAgesFromJson(Text("ages.json"));
        TechDatabase.LoadTechsFromJson(Text("techs.json"));
    }

    static BuildingDef Def => BuildingDatabase.Get(WonderRules.Wonder);

    static World Setup()
    {
        Load();
        var w = new World { C = new WorldChanges(46) { Now = 1000 }, S = new Sink() };
        w.A = new GameAuthority(w.C, new PileStore(), new NoNodes()) { Sink = w.S, GroundAt = (x, z) => 2f, Village = new VillageStore() };
        w.A.AddPlayer(Me, new Inventory(24), 0, 0);
        w.A.AddPlayer(Other, new Inventory(24), 60, 0);
        w.A.SetPlayerId(Other, "other");
        w.A.Teams = new TeamStore();
        w.A.Teams.ReplaceAll(new TeamsData { Teams = { new PlayerTeam { Id = Enemy, Name = "Nachbarn", Founder = "other", Members = { "other" } } } });
        w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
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

    static Building Wonder(World w, int tier = 0) => w.A.Buildings.Add(new Building { Def = WonderRules.Wonder, X = 14, Z = 0, Team = Team, Tier = tier });

    static void Pay(World w, int section)
    {
        foreach (var c in WonderRules.Cost(Def, section)) w.A.Village.Add(Team, c.Item, c.Amount);
    }

    /// <summary>Starts the next section, brings everything and builds it.</summary>
    static void Raise(World w, Building b)
    {
        Pay(w, WonderRules.Done(b) + 1);
        Assert.True(w.A.StartUpgrade(Me, b.Id), "section started");
        b.UpgradeMissing = b.UpgradeWait = null; // all of it is at the site
        Assert.True(w.A.AddUpgradeWork(b, 1e6), "section built");
    }

    static void Data()
    {
        Load();
        Assert.Equal(0, BuildingDatabase.Warnings.Count, "warnings: " + string.Join("; ", BuildingDatabase.Warnings));
        Assert.True(WonderRules.Is(Def) && WonderRules.Count(Def) == 5 && Def.MaxPerClan == 1 && Def.SizeX == 8 && Def.SizeZ == 8, "five sections, 8x8, one per clan");
        Assert.Equal("age.gnometech", Def.Age, "age");
        Assert.Equal(5, UpgradeRules.MaxLevelOf(Def), "a section is a level");
        Assert.True(UpgradeRules.CanUpgrade(Def) && !RuinRules.Falls(Def), "built by upgrades, never falls");
        // A town centre and three stores, all at level 4, hold one section of everything.
        int cap = new[] { (VillageRules.TownCenter, 1), ("building.storehouse", 3) }.Sum(x =>
            x.Item2 * StorageRules.Capacity(new[] { new Building { Def = x.Item1, Team = Team, StoreLevel = StoreRules.MaxCapacityLevel } }, Team, "item.iron_bar"));
        double seconds = 0;
        for (int i = 1; i <= 5; i++)
        {
            var cost = WonderRules.Cost(Def, i);
            Assert.True(cost.Count >= 3 && WonderRules.NameOf(Def, i).Length > 0 && WonderRules.Seconds(Def, i) >= 600, $"section {i} has materials, a name and work");
            foreach (var c in cost) Assert.True(ItemDatabase.Get(c.Item) != null && c.Amount <= cap, $"section {i}: {c.Amount} {c.Item} fit into {cap}");
            if (i > 1) Assert.True(WonderRules.Seconds(Def, i) > WonderRules.Seconds(Def, i - 1), "every section is more work");
            seconds += WonderRules.Seconds(Def, i);
        }
        Assert.True(seconds > 9000, "hours of work for one");
        Assert.True(WonderRules.BonusText(Def).Contains("25"), WonderRules.BonusText(Def));
        Assert.True(TechDatabase.Get("tech.wonder").Unlocks.Contains(WonderRules.Wonder), "unlocked by its research");
    }

    static void Sections()
    {
        var w = Setup();
        w.A.Village.TallyOf(Team).Goods = 1234;
        var done = new List<(int, bool)>();
        w.A.WonderSectionDone += (b, n, first) => done.Add((n, first));
        var b = Wonder(w);
        b.Construction = 0;
        Assert.Equal(0, WonderRules.Done(b), "nothing finished");
        Assert.False(w.A.StartUpgrade(Me, b.Id), "no second section before the first");
        w.A.AddBuildWork(b.Id, 1e6);
        Assert.Equal(1, WonderRules.Done(b), "section 1");
        Assert.Equal(1, w.A.Village.TallyOf(Team).Buildings, "counted as a building");
        Assert.False(w.A.StartUpgrade(Me, b.Id), "no material: refused");
        for (int i = 2; i <= 5; i++)
        {
            Assert.Near(0, w.A.Modifier(Team, "production.speed"), 1e-9, "no bonus before the end");
            Raise(w, b);
            Assert.Equal(i, WonderRules.Done(b), "section " + i);
        }
        Assert.Equal("1,2,3,4,5", string.Join(",", done.Select(d => d.Item1)), "events");
        Assert.True(done[^1].Item2 && done.Count(d => d.Item2) == 1, "finished once");
        Assert.True(WonderRules.Complete(b) && WonderRules.Works(b), "complete");
        Assert.False(w.A.StartUpgrade(Me, b.Id), "nothing more to build");
        Assert.Near(25, w.A.Modifier(Team, "production.speed"), 1e-9, "bonus of the clan");
        Assert.Near(0, w.A.Modifier(Enemy, "production.speed"), 1e-9, "not of the others");
        var r = b.Wonder.Record;
        Assert.True(r.Goods == 1234 && r.Buildings == 1 && r.Day >= 1, "record");
        Assert.True(WonderRules.Rows(r).Count >= 5, "five numbers in the closing window");
        Assert.True(w.S.Notices.Any(n => n.To == Me && n.Text == WonderRules.TextComplete(Def)), "own clan: finished");
        Assert.Equal(1, w.S.Notices.Count(n => n.To == Other && n.Text.Contains("vollendet")), "the others hear it once");
        Assert.False(w.S.Notices.Any(n => n.To == Other && n.Text.Contains("Abschnitt")), "no section notices for the others");
    }

    static void Workers()
    {
        var w = Setup();
        var b = Wonder(w);
        Pay(w, 2);
        Assert.True(w.A.StartUpgrade(Me, b.Id), "started");
        Assert.Equal(0, w.A.VillageCount(Team, "item.iron_bar"), "reserved");
        foreach (string item in b.UpgradeMissing.Keys.ToList()) // all but a handful is there already
        {
            b.UpgradeMissing[item] = 12;
            b.UpgradeWait[item] = 12;
        }
        for (int i = 0; i < 14; i++) w.A.SpawnWorker(Team, 8, i - 7);
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = 4, ["transport"] = 4 });
        Run(w, 200, () => !UpgradeSupplyRules.AnyMissing(b));
        Assert.False(UpgradeSupplyRules.AnyMissing(b), "carried");
        Run(w, 20);
        int builders = w.A.Units.All.Count(u => u.Order == UnitOrder.Build && u.Target == b.Id);
        Assert.True(builders is >= WonderRules.Builders and <= 14, $"twelve build, idle ones help: {builders}");
        double left = WonderRules.SecondsLeft(b, Def, builders, w.A.Modifier(Team, TechRules.KeyBuild)).Value, t0 = w.C.Now;
        Run(w, left * 2, () => WonderRules.Done(b) == 2);
        Assert.Equal(2, WonderRules.Done(b), "section 2 built");
        Assert.True(Math.Abs(w.C.Now - t0 - left) < left * 0.1, $"window said {left:0} s, it took {w.C.Now - t0:0} s");
    }

    static void Beaten()
    {
        var w = Setup();
        var fell = new List<int>();
        w.A.WonderFell += (_, n) => fell.Add(n);
        var b = Wonder(w, tier: 3);
        Raise(w, b);
        Run(w, 1.5);
        Assert.Near(25, w.A.Modifier(Team, "research.speed"), 1e-9, "bonus");
        w.A.HurtBuilding(b, 1e6f, 0);
        Assert.True(w.A.Buildings.Get(b.Id) == b, "it stands");
        Assert.Equal(4, WonderRules.Done(b), "lost the last section");
        Assert.True(b.Wonder.Record != null, "the record stays");
        Assert.Near(0, w.A.Modifier(Team, "research.speed"), 1e-9, "no bonus");
        for (int i = 0; i < 5; i++) w.A.HurtBuilding(b, 1e6f, 0);
        Assert.Equal(4, WonderRules.Done(b), "only one");
        b.Damage = DefenseRules.MaxHealth(b) * 0.3f; // repaired
        Pay(w, 5);
        Assert.True(w.A.StartUpgrade(Me, b.Id), "built again");
        int half = b.UpgradeMissing["item.steel"] / 2;
        b.UpgradeMissing["item.steel"] -= half;
        b.UpgradeWait["item.steel"] -= half; // half of the steel is at the site, the rest in the stockpile
        int total = WonderRules.Cost(Def, 5).First(c => c.Item == "item.steel").Amount;
        w.A.HurtBuilding(b, 1e6f, 0);
        Assert.True(b.Upgrade == null && b.UpgradeMissing == null && WonderRules.Done(b) == 4, "only the running section is lost");
        Assert.Equal(total - half, w.A.VillageCount(Team, "item.steel"), "what was not at the site yet stays");
        b.Damage = 0;
        b.Tier = 0;
        w.A.HurtBuilding(b, 1e6f, 0);
        Assert.Equal(1, WonderRules.Done(b), "never the first section");
        Assert.Equal("5,5,0", string.Join(",", fell), "events");
    }

    static void Keeps()
    {
        Load();
        var b = new Building { Id = 7, Def = WonderRules.Wonder, Tier = 4, Wonder = new WonderState { Fallen = true, Record = new WonderRecord { Day = 41, Population = 90, Buildings = 70, Raids = 6, Goods = 123456 } } };
        var copy = JsonSerializer.Deserialize<Building>(JsonSerializer.Serialize(b.Clone()));
        Assert.True(copy.Tier == 4 && copy.Wonder.Fallen && copy.Wonder.Record.Goods == 123456 && copy.Wonder.Record.Day == 41, "clone and json");
        Assert.True(WonderRules.Rows(copy.Wonder.Record).Any(r => r.Value.Contains("123.456")), "German numbers");
        Assert.True(JsonSerializer.Serialize(new Building { Def = "building.house" }).Contains("\"Wonder\"") == false, "no state at other buildings");
        var v = new VillageStore();
        v.TallyOf(Team).Raids = 3;
        v.TallyOf(Team).WonderTold = true;
        var back = JsonSerializer.Deserialize<VillageTeamData>(JsonSerializer.Serialize(v.Teams.Single(t => t.Team == Team)));
        Assert.True(back.Tally.Raids == 3 && back.Tally.WonderTold, "village json");
        // The world's files.
        string dir = Program.NewTempFolder("wonder_save");
        var store = new BuildingStore();
        long id = store.Add(b).Id;
        store.Save(dir);
        v.Save(dir);
        var store2 = new BuildingStore();
        store2.Load(dir);
        var v2 = new VillageStore();
        v2.Load(dir);
        Assert.True(store2.Get(id) is { Tier: 4, Wonder: { Fallen: true, Record.Buildings: 70 } } && WonderRules.Complete(store2.Get(id)), "finished wonder in the world's file");
        Assert.True(v2.TallyOf(Team) is { Raids: 3, WonderTold: true }, "counters in the village file");
    }

    static void Task()
    {
        Load();
        OnboardDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "tasks.json")));
        var tech = new TechTeamData { Team = Team, Age = TechDatabase.Ages[0].Id };
        List<OnboardTaskDef> Goals() => OnboardRules.Chapter(OnboardDatabase.Tasks, TechRules.AgeIndex(tech)).Where(t => t.Kind == OnboardRules.Wonder).ToList();
        Assert.Equal(0, Goals().Count, "not at the start");
        tech.Age = "age.gnometech";
        var task = Goals().Last();
        Assert.Equal(5, task.Amount, "the last goal is the finished wonder");
        var all = new List<Building> { new() { Def = WonderRules.Wonder, Team = Enemy, Tier = 4 } };
        Assert.Equal(0, OnboardRules.Progress(task, new OnboardFacts { Team = Team, Buildings = all, Tech = tech }).Have, "another clan's");
        all.Add(new Building { Def = WonderRules.Wonder, Team = Team, Tier = 2 });
        Assert.Equal(3, OnboardRules.Progress(task, new OnboardFacts { Team = Team, Buildings = all, Tech = tech }).Have, "three sections");
    }
}
