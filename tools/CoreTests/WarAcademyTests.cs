using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.37: the Kriegsakademie researches all military techs; troop buildings only train; old saves keep their jobs.</summary>
public static class WarAcademyTests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;
    const string Academy = WarAcademyRules.WarAcademy;

    public static void Register(Action<string, Action> add)
    {
        add("academy 0.37: Kriegsakademie data, every military tech's building is war_academy, troop buildings only train, tree branches", Data);
        add("academy 0.37: military research is refused in troop buildings and runs in the Kriegsakademie", Commands);
        add("academy 0.37: old saves keep researched techs; a job in a Kaserne moves to an academy or keeps running there", OldSaves);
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

    static (GameAuthority A, Sink S) Setup()
    {
        LoadAll();
        var sink = new Sink();
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = sink,
            GroundAt = (x, z) => 2f,
            TechGating = _ => true,
        };
        a.AddPlayer(Me, new Inventory(24), 10, 10);
        a.EnsureTownCenter(Team, 10, 10);
        a.Village.Add(Team, VillageRules.Food, 2000);
        a.Village.Add(Team, "item.wood", 2000);
        a.Village.Add(Team, "item.stone", 2000);
        a.Tech.Team(Team).Age = "age.village";
        a.Tech.Raise(Team);
        return (a, sink);
    }

    /// <summary>A tech that is military by what it does (any troop/tower/wall/hero effect or a troop unlock) or by its area.</summary>
    static bool Military(TechDef t) =>
        t.Area == "combat"
        || t.Unlocks.Any(u => MilitaryRules.Get(u) != null)
        || t.Effects.Any(e => e.Modifier.StartsWith("troop.") || e.Modifier.StartsWith("tower.") || e.Modifier.StartsWith("wall.") || e.Modifier.StartsWith("hero."));

    static void Data()
    {
        LoadAll();
        Assert.Equal(0, TechDatabase.Warnings.Count, "tech warnings: " + string.Join("; ", TechDatabase.Warnings));
        var def = BuildingDatabase.Get(Academy);
        Assert.True(def != null && def.Name == "Kriegsakademie" && def.Category == "Verteidigung", "Kriegsakademie in Verteidigung");
        Assert.True(def.SizeX == 6 && def.SizeZ == 6 && def.Cost.Count > 0 && def.Health > 0, "6×6 (0.39), costs, health");
        Assert.Equal("age.village", def.Age, "age Dorf like the Kaserne");
        Assert.True(File.Exists(Path.Combine(Program.DataFolder, "..", "assets", "icons", def.Icon)), "icon " + def.Icon);
        Assert.True(TechRules.IsResearchBuilding(Academy) && BuildingUseRules.UseOf(def) == BuildingUse.Research, "the academy opens research");
        var war = TechDatabase.All.Where(Military).ToList();
        Assert.True(war.Count >= 17, $"military techs ({war.Count})");
        foreach (var t in war) Assert.Equal(Academy, TechRules.BuildingOf(t.Id), $"{t.Id}: researched in the Kriegsakademie");
        Assert.Equal(war.Count, WarAcademyRules.Techs().Count, "the academy researches only military techs");
        foreach (var id in WarAcademyRules.FormerHosts)
        {
            var b = BuildingDatabase.Get(id);
            Assert.True(b != null && MilitaryRules.TrainsTroops(b), $"{id} trains troops");
            Assert.False(TechRules.IsResearchBuilding(id), $"{id} researches nothing any more");
            Assert.Equal(BuildingUse.Troops, BuildingUseRules.UseOf(b), $"{id} opens the troop window");
            Assert.Equal(0, TechRules.TechsOf(id).Count, $"{id}: no techs");
        }
        foreach (var k in MilitaryRules.Kinds.Where(k => k.Tech != null))
            Assert.True(MilitaryRules.TroopLock(k, new TechTeamData())?.Contains("(Kriegsakademie)") == true, $"{k.Id}: lock names the Kriegsakademie");
        // Tree rows: every tech in a named branch, chains stay in one row.
        foreach (var t in WarAcademyRules.Techs()) Assert.True(WarAcademyRules.Branches.Contains(WarAcademyRules.BranchOf(t)), $"{t.Id}: branch {WarAcademyRules.BranchOf(t)}");
        Assert.Equal("Wachtürme", WarAcademyRules.BranchOf(TechDatabase.Get("tech.ballistics")), "Ballistik follows Armbrüste and Langbögen");
        Assert.Equal("Truppenarten", WarAcademyRules.BranchOf(TechDatabase.Get("tech.troop_cavalry")), "Reiterei is a troop kind");
        Assert.Equal("Held", WarAcademyRules.BranchOf(TechDatabase.Get("tech.weapon_craft")), "Waffenhandwerk: hero");
        Assert.Equal(string.Join(",", WarAcademyRules.Branches), string.Join(",", WarAcademyRules.UsedBranches()), "all seven rows used, in order");
        // A mod tech that still names the Kaserne is researched in the academy.
        TechDatabase.LoadTechsFromJson("{\"techs\": [{\"id\": \"tech.mod_drill\", \"name\": \"Mod\", \"building\": \"building.barracks\", \"seconds\": 5}]}");
        Assert.Equal(Academy, TechRules.BuildingOf("tech.mod_drill"), "old building ids are redirected");
        LoadAll();
    }

    static void Commands()
    {
        var (a, sink) = Setup();
        var barracks = a.Buildings.Add(new Building { Def = MilitaryRules.Barracks, X = 30, Z = 10, Team = Team });
        a.Handle(Me, new ResearchCommand(MilitaryRules.TechSpearman, barracks.Id));
        Assert.True(a.Tech.Of(Team).Queue.Count == 0 && sink.LastNotice == "„Speerträger“ wird nur im Gebäude „Kriegsakademie“ erforscht", "refused in the Kaserne: " + sink.LastNotice);
        a.Handle(Me, new ResearchCommand(MilitaryRules.TechSpearman));
        Assert.True(a.Tech.Of(Team).Queue.Count == 0 && sink.LastNotice == "Benötigt: Kriegsakademie", "without an academy: " + sink.LastNotice);
        var academy = a.Buildings.Add(new Building { Def = Academy, X = 40, Z = 10, Team = Team });
        int wood = a.VillageCount(Team, "item.wood");
        a.Handle(Me, new ResearchCommand(MilitaryRules.TechSpearman, academy.Id));
        var q = a.Tech.Of(Team).Queue;
        Assert.True(q.Count == 1 && q[0].BuildingId == academy.Id && a.VillageCount(Team, "item.wood") < wood, "queued and paid at the academy");
        for (int i = 0; i < 400 && !a.Tech.Of(Team).Has(MilitaryRules.TechSpearman); i++) a.Tick(0.25);
        Assert.True(a.Tech.Of(Team).Has(MilitaryRules.TechSpearman), "researched in the academy");
        Assert.Equal(null, MilitaryRules.TroopLock(MilitaryRules.Get(MilitaryRules.Spearman), a.Tech.Of(Team)), "the Kaserne may train Speerträger now");
    }

    static void OldSaves()
    {
        var (a, _) = Setup();
        // A 0.36 save: Langbögen researched in the Kaserne, Lederpanzer running there, Reiterei waiting in the Stall.
        var t = a.Tech.Team(Team);
        t.Age = "age.craft";
        t.Researched.Add("tech.longbows");
        var barracks = a.Buildings.Add(new Building { Def = MilitaryRules.Barracks, X = 30, Z = 10, Team = Team });
        var stable = a.Buildings.Add(new Building { Def = MilitaryRules.Stable, X = 50, Z = 10, Team = Team });
        t.Queue.Add(new ResearchJob { Id = "tech.leather_armour", BuildingId = barracks.Id, Progress = 5 });
        t.Queue.Add(new ResearchJob { Id = "tech.troop_cavalry", BuildingId = stable.Id, Progress = 2 });
        a.Tech.Raise(Team);
        Assert.True(a.Tech.Of(Team).Has("tech.longbows") && a.Modifier(Team, TechRules.KeyTowerRange) > 0, "researched techs and their effects stay");
        // No academy: both keep running where they are (each building one job).
        a.Tick(1);
        var q = a.Tech.Of(Team).Queue;
        Assert.True(q.Count == 2 && q[0].BuildingId == barracks.Id && q[1].BuildingId == stable.Id, "kept in Kaserne and Stall");
        Assert.True(q[0].Progress > 5.5 && q[1].Progress > 2.5, $"both progress ({q[0].Progress:0.0}, {q[1].Progress:0.0})");
        // An academy under construction does not take them yet.
        var academy = a.Buildings.Add(new Building { Def = Academy, X = 40, Z = 10, Team = Team, Construction = 0.5f });
        a.Tick(1);
        Assert.True(a.Tech.Of(Team).Queue.All(j => j.BuildingId != academy.Id), "a construction site does not take old jobs");
        // Finished: they move there with their progress (one runs, the other waits).
        a.Buildings.Remove(academy.Id);
        academy = a.Buildings.Add(new Building { Def = Academy, X = 40, Z = 20, Team = Team });
        double p0 = a.Tech.Of(Team).Queue[0].Progress;
        a.Tick(0.1);
        q = a.Tech.Of(Team).Queue;
        Assert.True(q.Count == 2 && q.All(j => j.BuildingId == academy.Id), "moved to the Kriegsakademie");
        Assert.True(q.First(j => j.Id == "tech.leather_armour").Progress >= p0, "progress kept");
        // Without academy a finished old job is researched in the Kaserne.
        var (b, _) = Setup();
        var bt = b.Tech.Team(Team);
        var bk = b.Buildings.Add(new Building { Def = MilitaryRules.Barracks, X = 30, Z = 10, Team = Team });
        bt.Queue.Add(new ResearchJob { Id = "tech.weapon_drill", BuildingId = bk.Id, Progress = TechRules.SecondsOf("tech.weapon_drill") - 0.5 });
        b.Tech.Raise(Team);
        b.Tick(1);
        Assert.True(b.Tech.Of(Team).Has("tech.weapon_drill") && b.Tech.Of(Team).Queue.Count == 0, "finished in the old Kaserne");
        // An old job in a Kaserne of another team is not kept (moved or refunded as before).
        var (c, _) = Setup();
        var other = c.Buildings.Add(new Building { Def = MilitaryRules.Barracks, X = 30, Z = 10, Team = Team + 1 });
        c.Tech.Team(Team).Queue.Add(new ResearchJob { Id = "tech.weapon_drill", BuildingId = other.Id, Progress = 1 });
        c.Tech.Raise(Team);
        c.Tick(0.1);
        Assert.Equal(0, c.Tech.Of(Team).Queue.Count, "a foreign building does not research for the team");
    }
}
