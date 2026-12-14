using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.37: the Kriegsakademie researches all military techs; troop buildings only train.</summary>
public static class WarAcademyTests
{
    const int Me = NetConst.HostNetId, Team = VillageRules.DefaultTeam;
    const string Academy = WarAcademyRules.WarAcademy;

    public static void Register(Action<string, Action> add)
    {
        add("academy 0.37: Kriegsakademie data, every military tech's building is war_academy, troop buildings only train, tree branches", Data);
        add("academy 0.37: military research is refused in troop buildings and runs in the Kriegsakademie", Commands);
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
        foreach (var id in new[] { MilitaryRules.Barracks, MilitaryRules.ArcheryRange, MilitaryRules.Stable })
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
}
