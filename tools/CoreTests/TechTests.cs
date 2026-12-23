using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>Research and ages (0.12, stage 37): data, validation, modifier pipeline, gating, research queue, save and sync.</summary>
public static class TechTests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood", Stone = "item.stone", Food = VillageRules.Food;

    public static void Register(Action<string, Action> add)
    {
        add("tech: real ages.json/techs.json load without warnings; building ages and research buildings are known", LoadsData);
        add("tech: validation drops unknown prerequisites, removes cycles, corrects unknown ages and buildings", Validation);
        add("tech: modifier pipeline sums techs and ages, caches per team, factors and carry capacity", Modifiers);
        add("tech: buildings are gated by age, \"requires\" and \"unlocks\"; the authority refuses locked placements", Gating);
        add("tech: research takes the cost, runs one job per building, finishes, cancel and lost buildings refund", ResearchQueue);
        add("tech: advancing needs the next age, its techs and buildings; the age then unlocks buildings", AgeAdvance);
        add("tech: build speed, research speed and worker carry modifiers apply in the rules", AppliedEffects);
        add("tech: recipe unlocks are enforced for hand crafting", RecipeUnlock);
        add("tech: save/load round trip, snapshot, TechEvent and the client mirror", SaveAndSync);
        add("tech: mods may change ages.json and techs.json", Mods);
    }

    // ---------------------------------------------------------------- fixtures

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public List<T> Of<T>() where T : GameEvent => Events.Select(x => x.Event).OfType<T>().ToList();
        public string LastNotice => Of<NoticeEvent>().LastOrDefault()?.Text;
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    sealed class World
    {
        public GameAuthority A;
        public Sink Sink;
        public Inventory Inv;
        public Building Tc;
    }

    static void LoadAll()
    {
        RecipeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "recipes.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
    }

    static World Setup(bool gating = true)
    {
        LoadAll();
        var w = new World { Sink = new Sink(), Inv = new Inventory(24) };
        w.A = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = w.Sink,
            GroundAt = (x, z) => 2f,
            TechGating = gating ? _ => true : null,
        };
        w.A.AddPlayer(Me, w.Inv, 10, 10);
        w.Tc = w.A.EnsureTownCenter(Team, 10, 10);
        Assert.True(w.Tc != null, "town centre placed");
        return w;
    }

    static void Stock(World w, int food = 1000, int wood = 1000, int stone = 1000)
    {
        w.A.Village.Add(Team, Food, food);
        w.A.Village.Add(Team, Wood, wood);
        w.A.Village.Add(Team, Stone, stone);
    }

    static TechTeamData T(World w) => w.A.Tech.Of(Team);

    static void Run(World w, double seconds)
    {
        for (double t = 0; t < seconds; t += 0.25) w.A.Tick(0.25);
    }

    // ---------------------------------------------------------------- tests

    static void LoadsData()
    {
        LoadAll();
        Assert.Equal(0, TechDatabase.Warnings.Count, "warnings: " + string.Join("; ", TechDatabase.Warnings));
        Assert.Equal("age.settlement,age.village,age.craft,age.iron,age.castle,age.guild,age.mechanics,age.steam,age.electric,age.gnometech", string.Join(",", TechDatabase.Ages.Select(a => a.Id)), "age order");
        Assert.Equal("Dorf", TechDatabase.GetAge("age.village").Name, "German age name");
        Assert.True(TechDatabase.All.Count >= 8, "techs loaded");
        foreach (var t in TechDatabase.All)
        {
            Assert.True(TechRules.Areas.ContainsKey(t.Area), $"{t.Id}: known area");
            Assert.True(BuildingDatabase.Get(TechRules.BuildingOf(t.Id)) != null, $"{t.Id}: research building exists");
            Assert.True(t.Effects.Count > 0 || t.Unlocks.Count > 0 || ResearchPerks.Lines(t.Id).Any(), $"{t.Id}: has an effect"); // 0.34: or a rule switch (ResearchPerks)
            Assert.True(TechRules.EffectLines(t).All(l => !l.Contains("worker.") && !l.Contains("build.")), $"{t.Id}: effects have German texts");
        }
        Assert.Equal(-1, TechDatabase.AgeIndex(BuildingDatabase.Get(VillageRules.TownCenter).Age), "town centre: first age (no age field)");
        Assert.Equal("age.village", BuildingDatabase.Get("building.workbench").Age, "workbench: Dorf");
        Assert.Equal("age.craft", BuildingDatabase.Get("building.furnace").Age, "furnace: Handwerk");
        Assert.Equal("age.guild", BuildingDatabase.Get("building.water_wheel").Age, "water wheel: Gildenzeit (0.45)");
        Assert.Equal("age.village", BuildingDatabase.Get("building.school").Age, "school: Dorf");
        Assert.True(ModRules.DataFiles.Contains("ages.json") && ModRules.DataFiles.Contains("techs.json"), "mod-loadable");
    }

    static void Validation()
    {
        LoadAll();
        TechDatabase.LoadTechsFromJson(@"{ ""techs"": [
            { ""id"": ""tech.a"", ""name"": ""A"", ""requires"": [""tech.c""], ""effects"": [{""modifier"": ""x"", ""value"": 1}] },
            { ""id"": ""tech.b"", ""name"": ""B"", ""requires"": [""tech.a""] },
            { ""id"": ""tech.c"", ""name"": ""C"", ""requires"": [""tech.b""] },
            { ""id"": ""tech.d"", ""name"": ""D"", ""requires"": [""tech.nothing"", ""tech.e""], ""age"": ""age.nowhere"", ""building"": ""building.nowhere"", ""seconds"": -2 },
            { ""id"": ""tech.e"", ""name"": ""E"", ""age"": ""age.craft"", ""cost"": [{""item"": ""item.unknown"", ""amount"": 3}, {""item"": ""village.food"", ""amount"": 5}] },
            { ""name"": ""no id"" },
        ] }");
        var warnings = string.Join("; ", TechDatabase.Warnings);
        Assert.True(TechDatabase.Get("tech.a") == null && TechDatabase.Get("tech.b") == null && TechDatabase.Get("tech.c") == null, "cycle a→c→b→a removed");
        Assert.True(warnings.Contains("cycle"), "cycle reported: " + warnings);
        var d = TechDatabase.Get("tech.d");
        Assert.True(d != null && d.Age == null && d.Building == null && d.Requires.SequenceEqual(new[] { "tech.e" }), "unknown age, building and prerequisite corrected");
        Assert.Near(30, d.Seconds, 1e-6, "invalid seconds → 30");
        Assert.True(warnings.Contains("later age"), "prerequisite of a later age reported: " + warnings);
        Assert.Equal(1, TechDatabase.Get("tech.e").Cost.Count, "unknown cost item skipped");
        Assert.True(warnings.Contains("without id"), "entry without id reported");
        // The real age file now names unknown techs: dropped with a warning.
        Assert.True(TechDatabase.GetAge("age.village").Requires.Count == 0 && warnings.Contains("age.village"), "age requirement on a missing tech dropped");
        bool threw = false;
        try { TechDatabase.LoadTechsFromJson("{ broken"); } catch (JsonException) { threw = true; }
        Assert.True(threw && TechDatabase.Get("tech.e") != null, "malformed JSON throws and keeps the old techs");
    }

    static void Modifiers()
    {
        var w = Setup();
        var t = w.A.Tech.Team(Team);
        Assert.Equal(0.0, w.A.Modifier(Team, TechRules.KeyCarry), "nothing researched");
        Assert.Equal(UnitRules.CarryCapacity, w.A.WorkerCarryCapacity(Team), "base carry");
        t.Researched.Add("tech.baskets");
        Assert.Equal(0.0, w.A.Modifier(Team, TechRules.KeyCarry), "cached until Raise");
        w.A.Tech.Raise(Team);
        Assert.Equal(5.0, w.A.Modifier(Team, TechRules.KeyCarry), "+5 carry");
        Assert.Equal(UnitRules.CarryCapacity + 5, w.A.WorkerCarryCapacity(Team), "carry capacity");
        t.Researched.Add("tech.wheelbarrow");
        t.Researched.Add("tech.stone_tools");
        t.Researched.Add("tech.quarrying");
        w.A.Tech.Raise(Team);
        Assert.Equal(10.0, w.A.Modifier(Team, TechRules.KeyCarry), "techs add up");
        Assert.Near(1.10, w.A.ModifierFactor(Team, TechRules.KeyMove), 1e-9, "+10 % move");
        Assert.Near(1.15, w.A.GatherFactor(Team, ResourceKind.Tree), 1e-9, "trees: +15 %");
        Assert.Near(1.40, w.A.GatherFactor(Team, ResourceKind.Rock), 1e-9, "rocks: +15 % +25 %");
        Assert.Equal(0.0, w.A.Modifier(2, TechRules.KeyCarry), "other team");
        Assert.Near(0.1, TechRules.Factor(-500), 1e-9, "factor floor");
        // Ages can carry effects too.
        TechDatabase.GetAge("age.village").Effects.Add(new TechEffect { Modifier = TechRules.KeyBuild, Value = 10 });
        t.Age = "age.craft";
        w.A.Tech.Raise(Team);
        Assert.Near(20, w.A.Modifier(Team, TechRules.KeyBuild), 1e-9, "effect of a reached earlier age (+10) and of the current one (0.15 milestone of Handwerk: +10)");
        Assert.Equal("+5 Tragekraft der Arbeiter", TechRules.EffectText(new TechEffect { Modifier = TechRules.KeyCarry, Value = 5 }), "effect text");
        Assert.Equal("+12,5 % Baugeschwindigkeit", TechRules.EffectText(new TechEffect { Modifier = TechRules.KeyBuild, Value = 12.5 }), "percent text");
    }

    static void Gating()
    {
        var w = Setup();
        Stock(w);
        var bench = BuildingDatabase.Get("building.workbench");
        var none = new TechTeamData();
        Assert.Equal("Benötigt: Zeitalter Dorf", TechRules.BuildingLock(bench, none), "workbench needs Dorf");
        Assert.Equal(null, TechRules.BuildingLock(BuildingDatabase.Get(VillageRules.House), none), "house: first age");
        Assert.Equal("Benötigt: Zeitalter Dampfzeit", TechRules.BuildingLock(BuildingDatabase.Get("building.lamp"), new TechTeamData { Age = "age.craft" }), "lamp needs Dampfzeit");
        w.Inv.Add("item.planks", 50);
        w.Inv.Add("item.sticks", 20);
        w.A.Handle(Me, new PlaceBuildingCommand("building.workbench", 16, 16, 0));
        Assert.Equal("Benötigt: Zeitalter Dorf", w.Sink.LastNotice, "authority refuses");
        Assert.False(w.A.Buildings.All.Any(b => b.Def == "building.workbench"), "nothing placed");
        Assert.Equal(1000, w.A.VillageCount(Team, Wood), "nothing paid");
        w.A.Tech.Team(Team).Age = "age.village";
        w.A.Tech.Raise(Team);
        w.A.Handle(Me, new PlaceBuildingCommand("building.workbench", 16, 16, 0));
        Assert.True(w.A.Buildings.All.Any(b => b.Def == "building.workbench"), "placed in Dorf: " + w.Sink.LastNotice);
        // "requires" on the building and "unlocks" on a tech.
        bench.Requires = new List<string> { "tech.carpentry" };
        Assert.Equal("Benötigt: Forschung Zimmerei", TechRules.BuildingLock(bench, T(w)), "requires a tech");
        bench.Requires = null;
        TechDatabase.Get("tech.granary").Unlocks.Add("building.chest");
        TechDatabase.Validate();
        Assert.Equal("Benötigt: Forschung Vorratskammern", TechRules.BuildingLock(BuildingDatabase.Get("building.chest"), T(w)), "unlocked by a tech");
        w.A.Tech.Team(Team).Researched.Add("tech.granary");
        Assert.Equal(null, TechRules.BuildingLock(BuildingDatabase.Get("building.chest"), T(w)), "unlocked");
        // Without gating (older rule tests) nothing is locked; with a filter only the filtered types are.
        var free = Setup(gating: false);
        Assert.Equal(null, free.A.BuildingLocked(Team, BuildingDatabase.Get("building.lamp")), "no gating");
        free.A.TechGating = def => def.Category == VillageRules.Category;
        Assert.Equal(null, free.A.BuildingLocked(Team, BuildingDatabase.Get("building.lamp")), "lamp not filtered");
        Assert.Equal("Benötigt: Zeitalter Dorf", free.A.BuildingLocked(Team, BuildingDatabase.Get("building.school")), "school filtered and locked");
    }

    static void ResearchQueue()
    {
        var w = Setup();
        w.A.Handle(Me, new ResearchCommand("tech.baskets"));
        Assert.True(w.Sink.LastNotice.StartsWith("Es fehlt: "), "no stock: " + w.Sink.LastNotice);
        Assert.Equal(0, T(w).Queue.Count, "nothing queued");
        Stock(w, 500, 500, 500);
        w.A.Handle(Me, new ResearchCommand("tech.carpentry"));
        Assert.Equal("Benötigt: Zeitalter Dorf", w.Sink.LastNotice, "age refused");
        w.A.Handle(Me, new ResearchCommand("tech.wheelbarrow"));
        Assert.Equal("Benötigt: Zeitalter Dorf", w.Sink.LastNotice, "age before prerequisites");
        w.A.Handle(Me, new ResearchCommand("tech.nothing"));
        Assert.Equal("Unbekannte Forschung", w.Sink.LastNotice, "unknown id");
        w.A.Handle(Me, new ResearchCommand("tech.baskets"));
        Assert.Equal(1, T(w).Queue.Count, "queued");
        Assert.Equal(450, w.A.VillageCount(Team, Food), "food paid");
        Assert.Equal(475, w.A.VillageCount(Team, Wood), "wood paid");
        Assert.True(w.Sink.Of<TechEvent>().Last().Team.Queue.Count == 1, "TechEvent broadcast");
        w.A.Handle(Me, new ResearchCommand("tech.baskets"));
        Assert.Equal(TechRules.TextAlreadyQueued, w.Sink.LastNotice, "not twice");
        w.A.Handle(Me, new ResearchCommand("tech.stone_tools"));
        Assert.Equal(2, T(w).Queue.Count, "second job waits at the same building");
        Assert.True(TechRules.IsRunning(T(w).Queue[0], T(w)) && !TechRules.IsRunning(T(w).Queue[1], T(w)), "one job runs");
        Run(w, 10);
        Assert.True(T(w).Queue[0].Progress > 9 && T(w).Queue[1].Progress == 0, "only the first progresses");
        Assert.Equal(TechStatus.Researching, TechRules.StatusOf(TechDatabase.Get("tech.baskets"), T(w), out _), "status researching");
        Assert.Equal(TechStatus.Queued, TechRules.StatusOf(TechDatabase.Get("tech.stone_tools"), T(w), out _), "status queued");
        Run(w, 6);
        Assert.True(T(w).Has("tech.baskets"), "finished after 15 s");
        Assert.Equal(TechStatus.Done, TechRules.StatusOf(TechDatabase.Get("tech.baskets"), T(w), out _), "status done");
        Assert.Equal(1, T(w).Queue.Count, "next job runs");
        w.A.Handle(Me, new ResearchCommand("tech.baskets"));
        Assert.Equal(TechRules.TextAlreadyDone, w.Sink.LastNotice, "done techs are refused");
        // Cancel refunds.
        int food = w.A.VillageCount(Team, Food), wood = w.A.VillageCount(Team, Wood);
        w.A.Handle(Me, new CancelResearchCommand("tech.stone_tools"));
        Assert.Equal(0, T(w).Queue.Count, "cancelled");
        Assert.Equal(food + 60, w.A.VillageCount(Team, Food), "food refunded");
        // 0.15: refunds never lift a stock above its capacity (the test stock of 500 wood is over the town centre's cap).
        int woodCap = w.A.StorageCapacity(Team, Wood);
        Assert.Equal(Math.Max(wood, Math.Min(wood + 40, woodCap)), w.A.VillageCount(Team, Wood), "wood refund clamped to the cap");
        w.A.Handle(Me, new ResearchCommand("tech.stone_tools"));
        Assert.Equal(1, T(w).Queue.Count, "queued again");
        // The building is torn down: the job is cancelled with a refund (no other town centre).
        food = w.A.VillageCount(Team, Food);
        w.A.UpdatePosition(Me, w.Tc.X + 2, w.Tc.Z + 2, false);
        w.A.Handle(Me, new RemoveBuildingCommand(w.Tc.Id));
        Assert.True(w.A.Buildings.Get(w.Tc.Id) == null, "town centre removed");
        w.A.Tick(0.1);
        Assert.Equal(0, T(w).Queue.Count, "job dropped");
        Assert.Equal(food + 60, w.A.VillageCount(Team, Food), "refund for the lost building");
        w.A.Handle(Me, new ResearchCommand("tech.stone_tools"));
        Assert.Equal("Benötigt: Dorfzentrum", w.Sink.LastNotice, "no research building");
    }

    static void AgeAdvance()
    {
        var w = Setup();
        Stock(w);
        w.A.Handle(Me, new ResearchCommand("age.craft"));
        Assert.Equal("Benötigt: Zeitalter Dorf", w.Sink.LastNotice, "only the next age");
        w.A.Handle(Me, new ResearchCommand("age.village"));
        Assert.Equal("Benötigt: Tragekörbe", w.Sink.LastNotice, "required tech");
        w.A.Tech.Team(Team).Researched.Add("tech.baskets");
        w.A.Handle(Me, new ResearchCommand("age.village"));
        Assert.Equal(1, T(w).Queue.Count, "advance queued");
        Assert.Equal(850, w.A.VillageCount(Team, Food), "age cost paid");
        w.A.Handle(Me, new ResearchCommand("age.village"));
        Assert.Equal("Der Aufstieg läuft bereits", w.Sink.LastNotice, "one advance at a time");
        string finished = null;
        w.A.ResearchFinished += (team, id) => finished = id;
        Assert.Near(150, TechDatabase.GetAge("age.village").Seconds, 1e-6, "0.49: the first age advance takes 2:30 (5 min before)");
        Run(w, 140);
        Assert.Equal(null, T(w).Age, "still advancing after 140 s");
        Run(w, 11);
        Assert.Equal("age.village", T(w).Age, "Dorf reached");
        Assert.Equal("age.village", finished, "event");
        Assert.Equal("Dorf", TechRules.CurrentAge(T(w)).Name, "current age");
        Assert.Equal("age.craft", TechRules.NextAge(T(w)).Id, "next age");
        Assert.Equal(null, w.A.BuildingLocked(Team, BuildingDatabase.Get("building.school")), "school unlocked");
        Assert.Equal("Benötigt: Zeitalter Handwerk", w.A.BuildingLocked(Team, BuildingDatabase.Get("building.saw")), "saw still locked");
        // Handwerk needs a finished workbench and school plus Zimmerei.
        w.A.Tech.Team(Team).Researched.Add("tech.carpentry");
        w.A.Handle(Me, new ResearchCommand("age.craft"));
        Assert.Equal("Benötigt: Werkbank, Schule", w.Sink.LastNotice, "required buildings");
        Assert.Equal("Dieses Zeitalter ist bereits erreicht", TechRules.AgeProblem(TechDatabase.GetAge("age.village"), T(w), w.A.Buildings.All, Team), "reached");
        // Techs at the school need a school.
        w.A.Handle(Me, new ResearchCommand("tech.granary"));
        Assert.Equal(1, T(w).Queue.Count, "granary at the town centre");
        w.A.Handle(Me, new ResearchCommand("tech.quarrying"));
        Assert.Equal("Benötigt: Scharfe Klingen", w.Sink.LastNotice, "prerequisite");
        w.A.Tech.Team(Team).Researched.Add("tech.stone_tools");
        w.A.Handle(Me, new ResearchCommand("tech.quarrying"));
        Assert.Equal("Benötigt: Schule", w.Sink.LastNotice, "research building missing");
    }

    static void AppliedEffects()
    {
        var w = Setup();
        w.A.ConstructionSites = _ => true;
        w.A.Village.Add(Team, Wood, 100);
        w.A.Handle(Me, new PlaceBuildingCommand(VillageRules.Storehouse, 12, 12, 0));
        var site = w.A.Buildings.All.SingleOrDefault(b => b.Def == VillageRules.Storehouse);
        Assert.True(site != null, "storehouse placed: " + w.Sink.LastNotice);
        w.A.AddBuildWork(site.Id, 4);
        Assert.Near(4, site.Construction.Value, 1e-4, "base build speed");
        w.A.Tech.Team(Team).Researched.Add("tech.carpentry"); // +25 %
        w.A.Tech.Raise(Team);
        w.A.AddBuildWork(site.Id, 4);
        Assert.Near(9, site.Construction.Value, 1e-4, "+25 % build speed");
        // Research speed.
        w.A.Village.Add(Team, Food, 500);
        w.A.Tech.Team(Team).Researched.Add("tech.scholarship"); // +25 %
        w.A.Tech.Raise(Team);
        w.A.Handle(Me, new ResearchCommand("tech.stone_tools")); // 20 s at speed 1
        Run(w, 16.5);
        Assert.True(T(w).Has("tech.stone_tools"), "20 s / 1.25 = 16 s");
        w.A.Tech.Team(Team).Researched.Add("tech.granary");
        w.A.Tech.Raise(Team);
        Assert.Near(1, w.A.Modifier(Team, StoreRules.KeyLevels), 1e-9, "0.36: storage research unlocks a store level");
    }

    static void RecipeUnlock()
    {
        var w = Setup();
        TechDatabase.Get("tech.carpentry").Unlocks.Add("recipe.planks");
        TechDatabase.Validate();
        w.Inv.Add(Wood, 10);
        w.A.Handle(Me, new CraftCommand("recipe.planks", 1));
        Assert.Equal("Benötigt: Forschung Zimmerei", w.Sink.LastNotice, "locked recipe refused");
        Assert.Equal(0, w.A.CraftingOf(Me).Jobs.Count, "nothing queued");
        w.A.Tech.Team(Team).Researched.Add("tech.carpentry");
        w.A.Handle(Me, new CraftCommand("recipe.planks", 1));
        Assert.Equal(1, w.A.CraftingOf(Me).Jobs.Count, "unlocked recipe queued");
        var open = Setup(gating: false);
        open.Inv.Add(Wood, 10);
        open.A.Handle(Me, new CraftCommand("recipe.planks", 1));
        Assert.Equal(1, open.A.CraftingOf(Me).Jobs.Count, "no gating: allowed");
    }

    static void SaveAndSync()
    {
        var w = Setup();
        Stock(w);
        w.A.Handle(Me, new ResearchCommand("tech.baskets"));
        Run(w, 3);
        var t = T(w);
        t.Age = "age.village";
        t.Researched.Add("tech.stone_tools");
        w.A.Tech.Raise(Team);
        string dir = Program.NewTempFolder("tech");
        w.A.Tech.Save(dir);
        Assert.True(w.A.Tech.LastError == null, "saved: " + w.A.Tech.LastError);
        var back = new TechStore();
        back.Load(dir);
        Assert.True(back.FromFile && back.LastError == null, "loaded");
        Assert.Equal("age.village", back.Of(Team).Age, "age after load");
        Assert.True(back.Of(Team).Has("tech.stone_tools"), "researched after load");
        Assert.Equal(1, back.Of(Team).Queue.Count, "queue after load");
        Assert.True(back.Of(Team).Queue[0].Progress > 2.5, "progress after load");
        Assert.Near(15, back.Modifier(Team, TechRules.KeyGather), 1e-9, "modifiers from the loaded state");
        File.WriteAllText(Path.Combine(dir, TechStore.FileName), "{ broken");
        back.Load(dir);
        Assert.True(back.LastError != null && back.Of(Team).Researched.Count == 0, "corrupt file skipped");

        // Snapshot through JSON, then a TechEvent: the mirror follows.
        var snap = w.A.Snapshot();
        var json = JsonSerializer.Serialize(snap);
        var snap2 = JsonSerializer.Deserialize<WorldSnapshot>(json);
        var mirror = new ClientMirror(new WorldChanges(5), new PileStore(), new Inventory(8), 2, _ => { });
        int changed = 0;
        mirror.Tech.Changed += _ => changed++;
        mirror.ApplySnapshot(snap2);
        Assert.Equal("age.village", mirror.Tech.Of(Team).Age, "age from the snapshot");
        Assert.True(changed > 0, "Changed raised");
        Run(w, 13);
        var ev = w.Sink.Of<TechEvent>().Last();
        GameEvent roundTrip = JsonSerializer.Deserialize<GameEvent>(JsonSerializer.Serialize<GameEvent>(ev));
        mirror.Deliver(roundTrip);
        Assert.True(mirror.Tech.Of(Team).Has("tech.baskets"), "TechEvent applied");
        Assert.Equal(5.0, mirror.Tech.Modifier(Team, TechRules.KeyCarry), "mirror modifiers");
        GameCommand cmd = JsonSerializer.Deserialize<GameCommand>(JsonSerializer.Serialize<GameCommand>(new ResearchCommand("age.craft", 7)));
        Assert.True(cmd is ResearchCommand { Id: "age.craft", BuildingId: 7 }, "command round trip");
        // Progress events are throttled.
        int before = w.Sink.Of<TechEvent>().Count;
        w.A.Handle(Me, new ResearchCommand("tech.granary"));
        for (int i = 0; i < 10; i++) w.A.Tick(0.05);
        int progress = w.Sink.Of<TechEvent>().Count - before;
        Assert.True(progress >= 1 && progress <= 3, $"throttled progress events ({progress})");
    }

    static void Mods()
    {
        LoadAll();
        var w = new List<string>();
        var src = new ModSource { Folder = "x", ManifestJson = "{\"id\": \"m\", \"name\": \"M\"}" };
        src.DataFiles["techs.json"] = "{\"techs\": [{\"id\": \"tech.mod\", \"name\": \"Modtech\", \"seconds\": 5, \"effects\": [{\"modifier\": \"worker.carry\", \"value\": 2}]}]}";
        var mods = ModRules.Resolve(new[] { src }, w);
        string merged = ModRules.Merge("techs.json", File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")), mods, w);
        TechDatabase.LoadTechsFromJson(merged);
        Assert.True(TechDatabase.Get("tech.mod") != null && TechDatabase.Get("tech.baskets") != null, "mod tech added to the base techs");
        Assert.Equal(0, w.Count, "no warnings: " + string.Join("; ", w));
    }
}
