using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.CoreTests;

/// <summary>0.49 "Einstieg": the task list leads through all ages without a dead end; difficulty of a new world; the wiki names the real ages.</summary>
public static class Onboard49Tests
{
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("onboard49: every age has at least three tasks, and doing them in order never meets a locked goal and reaches the next age", NoDeadEnds);
        add("onboard49: hints fill in costs, name researches as the data does and stay short", Texts);
        add("onboard49: the list shows ticks of a moment ago and the next three open tasks", Rows);
        add("onboard49: difficulty presets of a new world: found again from their values, anything else is \"Eigene\"", Difficulty);
        add("onboard49: the wiki counts and names the ages of ages.json", WikiAges);
    }

    static void Load()
    {
        Program.LoadRealData();
        string Text(string file) => File.ReadAllText(Path.Combine(Program.DataFolder, file));
        RecipeDatabase.LoadFromJson(Text("recipes.json"));
        BuildingDatabase.LoadFromJson(Text("buildings.json"));
        TechDatabase.LoadAgesFromJson(Text("ages.json"));
        TechDatabase.LoadTechsFromJson(Text("techs.json"));
        OnboardDatabase.LoadFromJson(Text(OnboardDatabase.FileName));
    }

    /// <summary>Plays the list: every task is done as its text says; what a hint asks to research first is researched first.</summary>
    static void NoDeadEnds()
    {
        Load();
        var tech = new TechTeamData { Team = Team, Age = TechDatabase.Ages[0].Id };
        var buildings = new List<Building> { new() { Id = 1, Def = VillageRules.TownCenter, Team = Team } };
        void Research(TechDef t, string where)
        {
            Assert.True(t != null, $"{where}: research exists");
            string problem = t.WorkerLevel > 0 ? TechRules.WorkerTechProblem(t, tech) : TechRules.TechProblem(t, tech);
            Assert.True(problem == null, $"{where}: {t.Id} can be researched ({problem})");
            string at = TechRules.BuildingOf(t.Id);
            Assert.True(buildings.Any(b => b.Def == at), $"{where}: {t.Id} needs {at}, which no task asked for yet");
            tech.Researched.Add(t.Id);
            if (t.WorkerLevel > 0) tech.WorkerLevel = t.WorkerLevel;
        }
        for (int age = 0; age < TechDatabase.Ages.Count; age++)
        {
            var chapter = OnboardRules.Chapter(OnboardDatabase.Tasks, age);
            Assert.True(chapter.Count >= 3, $"age {age}: {chapter.Count} tasks");
            Assert.Equal(age, TechRules.AgeIndex(tech), "the chapter's age is reached");
            foreach (var t in chapter)
            {
                // Researches named in the hint of another task come first ("Erforsche im Labor …").
                foreach (var d in TechDatabase.All.Where(d => t.Kind != OnboardRules.Tech && t.Hint.Contains("{cost:" + d.Id + "}") && d.WorkerLevel == 0 && !tech.Has(d.Id))) Research(d, t.Id);
                switch (t.Kind)
                {
                    case OnboardRules.Build:
                    case OnboardRules.Wonder:
                    case OnboardRules.Soldiers:
                        string def = t.Kind == OnboardRules.Build ? t.Keys[0] : t.Kind == OnboardRules.Wonder ? WonderRules.Wonder : "building.barracks";
                        string locked = TechRules.BuildingLock(BuildingDatabase.Get(def), tech);
                        Assert.True(locked == null, $"{t.Id}: {def} can be built ({locked})");
                        buildings.Add(new Building { Id = 100 + buildings.Count, Def = def, Team = Team });
                        break;
                    case OnboardRules.Tech:
                        foreach (var k in t.Keys) Research(TechDatabase.Get(k), t.Id);
                        break;
                    case OnboardRules.Level:
                        Assert.True(t.Hint.Contains("{cost:" + TechRules.WorkerTech(t.Amount).Id + "}"), $"{t.Id}: the hint has the cost of worker level {t.Amount}");
                        Research(TechRules.WorkerTech(t.Amount), t.Id);
                        break;
                    case OnboardRules.Work:
                        Assert.True(buildings.Any(b => t.Keys.Contains(b.Def)), $"{t.Id}: the workplace stands");
                        break;
                    case OnboardRules.Age:
                        var next = TechDatabase.Ages[t.Amount];
                        string problem = TechRules.AgeProblem(next, tech, buildings, Team);
                        Assert.True(problem == null, $"{t.Id}: {next.Id} can be started ({problem})");
                        Assert.Equal(chapter[^1].Id, t.Id, "the next age ends the chapter");
                        tech.Age = next.Id;
                        break;
                }
            }
        }
    }

    static void Texts()
    {
        Load();
        foreach (var t in OnboardDatabase.Tasks)
        {
            string hint = OnboardRules.WithCosts(t.Hint);
            Assert.True(hint.Length is > 20 and <= 230, $"{t.Id}: hint length {hint.Length}");
            Assert.False(KeyText.Resolve(hint, a => a).Contains('{'), $"{t.Id}: placeholder left in '{hint}'");
            Assert.True(t.Text.Length <= 48, $"{t.Id}: short line");
            string name = t.Kind switch
            {
                OnboardRules.Tech => TechDatabase.Get(t.Keys[0])?.Name,
                OnboardRules.Level => TechRules.WorkerTech(t.Amount)?.Name,
                OnboardRules.Age => TechDatabase.Ages[t.Amount].Name,
                OnboardRules.Build when t.Keys.Count == 1 => BuildingDatabase.Get(t.Keys[0])?.Name,
                _ => null,
            };
            if (name != null) Assert.True(t.Text.Contains(name), $"{t.Id}: '{t.Text}' names '{name}'");
            if (t.Kind == OnboardRules.Age) Assert.True(t.Hint.Contains("{cost:" + TechDatabase.Ages[t.Amount].Id + "}"), $"{t.Id}: the hint names the price");
        }
        Assert.Equal("a {cost:nothing.here} b", OnboardRules.WithCosts("a {cost:nothing.here} b"), "unknown id stays visible");
        OnboardDatabase.LoadFromJson("""{"tasks": [{"id": "a", "kind": "jobs", "after": "zzz"}], "tips": []}""");
        Assert.True(OnboardDatabase.Warnings.Count == 1 && OnboardDatabase.Tasks[0].After == null, "a wrong \"after\" is reported and dropped");
    }

    static void Rows()
    {
        Load();
        var chapter = OnboardRules.Chapter(OnboardDatabase.Tasks, 0);
        var state = new OnboardTaskState();
        string Shown(Func<string, bool> just = null) => string.Join(",", OnboardRules.Rows(chapter, state, just).Select(t => t.Id));
        Assert.Equal("workers,send,wood", Shown(), "a new world");
        state.Done.Add("workers");
        Assert.Equal("send,wood,deposit", Shown(), "ticked tasks make room");
        Assert.Equal("workers,send,wood,deposit", Shown(id => id == "workers"), "just ticked: still there");
        state.Done.AddRange(chapter.Select(t => t.Id));
        Assert.Equal("", Shown(), "chapter done");
        Assert.True(state.AllDone(chapter), "all done");
        Assert.False(state.AllDone(OnboardRules.Chapter(OnboardDatabase.Tasks, 1)), "the next chapter is open");
    }

    static void Difficulty()
    {
        Assert.Equal(3, WorldDifficulty.All.Count, "three presets");
        for (int i = 0; i < WorldDifficulty.All.Count; i++)
        {
            var d = WorldDifficulty.All[i];
            Assert.Equal(i, WorldDifficulty.Of(d.Enemies, d.AiVillages, d.WorkerStart, d.Needs), $"preset {i} is found again");
            Assert.Equal(WorldDifficulty.Own, WorldDifficulty.Of(d.Enemies, d.AiVillages, d.WorkerStart, !d.Needs), $"preset {i} with another hunger rule is \"Eigene\"");
            Assert.True(WorldDifficulty.LabelOf(i).Length > 2 && WorldDifficulty.TextOf(i).Length > 20, $"preset {i} has a name and a text");
        }
        Assert.Equal(WorldDifficulty.All.Count, WorldDifficulty.All.Select((_, i) => WorldDifficulty.LabelOf(i)).Distinct().Count(), "different names");
    }

    static void WikiAges()
    {
        Load();
        WikiDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "wiki.json")));
        string text = WikiDatabase.Get("wiki.ages").Text;
        Assert.True(text.Contains($"{TechDatabase.Ages.Count} Zeitalter"), text);
        foreach (var a in TechDatabase.Ages) Assert.True(text.Contains(a.Name), $"names {a.Name}");
        Assert.False(text.Contains('{'), "no placeholder left");
        WikiDatabase.Rebuild();
        Assert.Equal(text, WikiDatabase.Get("wiki.ages").Text, "the same after a rebuild");
    }
}
