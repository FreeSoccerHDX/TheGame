using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>
/// 0.36 (playtest): the worker intelligence ladder is village research (town centre, fixed order) instead of the hero skill
/// tree "Führung"; old saves keep their learned levels as research and get the skill points back. Also the helpers the
/// 0.17/0.30 intelligence tests use to give a team its levels.
/// </summary>
public static class WorkerResearchTests
{
    const int Team = VillageRules.DefaultTeam;

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    sealed class FakeNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) => Array.Empty<(ResourceId, NodeFacts)>();
    }

    public static void Register(Action<string, Action> add)
    {
        add("worker research 0.36: four worker techs in the town centre, fixed order, start level counts as done", Ladder);
        add("worker research 0.36: old saves – learned Führung skills become research, the skill points come back", Migration);
    }

    /// <summary>Loads ages and techs (the intelligence tests did not need them before 0.36).</summary>
    public static void LoadTechs()
    {
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
    }

    /// <summary>The worker tech of an old "leader.*" skill id (or a tech id as it is).</summary>
    public static string TechOf(string skillOrTech) => skillOrTech switch
    {
        "leader.repeat" => "tech.workers_repeat",
        "leader.choice" => "tech.workers_choice",
        "leader.planning" => "tech.workers_planning",
        "leader.coordination" => "tech.workers_coordination",
        _ => skillOrTech,
    };

    /// <summary>Gives the team a researched tech (as a finished research would; the level follows within 0.25 s).</summary>
    public static void Grant(GameAuthority a, string id, int team = Team)
    {
        LoadTechs();
        var t = a.Tech.Team(team);
        id = TechOf(id);
        if (!t.Researched.Contains(id)) t.Researched.Add(id);
        a.Tech.Raise(team);
    }

    /// <summary>Takes every worker tech away again (what a skill reset did before 0.36).</summary>
    public static void ResetWorkerTechs(GameAuthority a, int team = Team)
    {
        var t = a.Tech.Team(team);
        t.Researched.RemoveAll(id => TechDatabase.Get(id)?.WorkerLevel > 0);
        a.Tech.Raise(team);
    }

    static void Ladder()
    {
        LoadTechs();
        var techs = TechDatabase.All.Where(d => d.WorkerLevel > 0).OrderBy(d => d.WorkerLevel).ToList();
        Assert.Equal(4, techs.Count, "four worker techs");
        Assert.True(techs.Select(d => d.Name).SequenceEqual(new[] { "Gewohnheit", "Selbstständige Arbeiter", "Vorausschauende Arbeiter", "Koordination" }), "names as the old skills");
        Assert.True(techs.All(d => TechRules.BuildingOf(d.Id) == VillageRules.TownCenter), "researched in the town centre");
        Assert.Equal(techs[3], TechRules.WorkerTech(4), "WorkerTech(4)");
        // World start 2 (default): levels 1 and 2 are done, 3 is open, 4 needs 3.
        var t = new TechTeamData { Team = Team, WorkerLevel = 2, Age = "age.craft" };
        Assert.Equal(TechStatus.Done, TechRules.StatusOf(techs[0], t, out _), "start 2: Gewohnheit counts as done");
        Assert.Equal(TechStatus.Done, TechRules.StatusOf(techs[1], t, out _), "start 2: Selbstständige Arbeiter counts as done");
        Assert.True(TechRules.TechProblem(techs[0], t)?.StartsWith("Nicht nötig") == true, "and cannot be queued");
        Assert.True(TechRules.TechProblem(techs[2], t) == null, "Vorausschauende Arbeiter open");
        Assert.Equal("Benötigt: Vorausschauende Arbeiter", TechRules.TechProblem(techs[3], t), "Koordination needs level 3 first (fixed order)");
        // Start 0: only Gewohnheit.
        var t0 = new TechTeamData { Team = Team, WorkerLevel = 0, Age = "age.craft" };
        Assert.True(TechRules.TechProblem(techs[0], t0) == null, "start 0: Gewohnheit open");
        Assert.Equal("Benötigt: Gewohnheit", TechRules.TechProblem(techs[1], t0), "start 0: Selbstständige Arbeiter needs Gewohnheit");
        Assert.Equal("Benötigt: Selbstständige Arbeiter", TechRules.TechProblem(techs[2], t0), "start 0: level 3 needs level 2");
        t0.Researched.Add(techs[0].Id);
        Assert.Equal(1, TechRules.ResearchedWorkerLevel(t0), "researched level 1");
        Assert.Equal(1, IntelligenceRules.LevelOf(t0.Researched, 0), "LevelOf with tech ids");
        Assert.True(IntelligenceRules.NextText(2).Contains("Forschung im Dorfzentrum") && IntelligenceRules.NextText(2).Contains("Vorausschauende Arbeiter"), "next step text");
        Assert.True(ResearchPerks.Lines(techs[2].Id).Any(l => l.Contains("Stufe 3 – Regeln")), "effect line in the research window");
        Assert.True(TechDatabase.Get(techs[2].Id).Age == "age.village" && TechDatabase.Get(techs[3].Id).Age == "age.craft", "ages: planning Dorf, coordination Handwerk");
        // The authority: research gives the level; the research window learns the team's level.
        var a = new GameAuthority(new WorldChanges(3) { Now = 10 }, new PileStore(), new FakeNodes()) { Sink = new Sink(), Events = new EventBus() };
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        a.Village.Add(Team, VillageRules.Food, 1);
        for (int i = 0; i < 4; i++) a.Tick(0.1);
        Assert.Equal(2, a.IntelligenceOf(Team), "level 2 without research");
        Assert.Equal(2, a.Tech.Of(Team)?.WorkerLevel ?? -1, "tech data knows the level");
        Grant(a, "tech.workers_planning");
        for (int i = 0; i < 4; i++) a.Tick(0.1);
        Assert.Equal(3, a.IntelligenceOf(Team), "research: level 3");
        Assert.Equal(3, a.Tech.Of(Team).WorkerLevel ?? -1, "sent with the tech data");
        Assert.False(SkillDatabase.Trees.Any(tr => tr.Name == "Führung"), "no skill tree Führung any more");
    }

    static void Migration()
    {
        LoadTechs();
        SkillDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "skills.json")));
        var heroes = new HeroStore();
        heroes.LoadData(new[]
        {
            new HeroData { PlayerId = "p1", Xp = SkillRules.XpToReach(6), Skills = new List<string> { "builder.hands", "leader.planning", "leader.coordination" } },
            new HeroData { PlayerId = "p2", Xp = SkillRules.XpToReach(3), Skills = new List<string> { "leader.planning" } },
        });
        Assert.Equal(4, heroes.LegacyWorkerLevel, "highest old level remembered");
        var g = heroes.ProgressOf("p1");
        Assert.True(g.Skills.SequenceEqual(new[] { "builder.hands" }), "old skills gone, the others stay");
        Assert.Equal(SkillRules.PointsAt(g.Level) - SkillRules.Spent(g.Skills), g.Points, "points of the old skills free again");
        var a = new GameAuthority(new WorldChanges(3) { Now = 10 }, new PileStore(), new FakeNodes()) { Sink = new Sink(), Events = new EventBus(), Heroes = heroes };
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        a.Village.Add(Team, VillageRules.Food, 1);
        int migrated = -1;
        a.LegacyWorkerSkillsMigrated += l => migrated = l;
        for (int i = 0; i < 4; i++) a.Tick(0.1);
        var t = a.Tech.Of(Team);
        Assert.Equal(4, migrated, "migrated once");
        Assert.True(t.Has("tech.workers_planning") && t.Has("tech.workers_coordination"), "levels 3 and 4 researched");
        Assert.False(t.Has("tech.workers_repeat") || t.Has("tech.workers_choice"), "levels the world starts with stay unresearched");
        Assert.Equal(4, a.IntelligenceOf(Team), "level 4 as before");
        Assert.Equal(0, heroes.LegacyWorkerLevel, "cleared");
        Assert.True(((Sink)a.Sink).Events.OfType<NoticeEvent>().Any(n => n.Text == IntelligenceRules.TextLegacyMoved), "notice");
        var saved = heroes.ToData();
        Assert.False(saved.Any(h => h.Skills?.Any(s => s.StartsWith("leader.")) == true), "saved without the old skills");
    }
}
