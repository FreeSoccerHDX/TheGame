using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.CoreTests;

/// <summary>0.44 (agent C) "Einstieg": task list data and ticks, tips once per profile, key bar time and keys.</summary>
public static class Onboard44Tests
{
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("onboard44: tasks.json loads clean, ids unique, buildings/items/keys exist", Data);
        add("onboard44: tasks tick from stock and backpack, finished buildings, workplaces, worker level, job board, research and age; ticks stay", Ticks);
        add("onboard44: task state of a world round-trips through its file (broken file = new list)", StateFile);
        add("onboard44: each tip once per profile, \"Tipps aus\" shows none", Tips);
        add("onboard44: key bar \"Automatisch\" hides after 30 simulated minutes; An/Aus; keys per situation", KeyBar);
    }

    static void LoadData()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
        OnboardDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, OnboardDatabase.FileName)));
    }

    static string Describe(string action) => action == "troop_patrol" ? "" : action.ToUpperInvariant();

    static void Data()
    {
        LoadData();
        Assert.Equal(0, OnboardDatabase.Warnings.Count, "warnings: " + string.Join("; ", OnboardDatabase.Warnings));
        Assert.True(OnboardDatabase.Tasks.Count >= 6, "at least six tasks");
        Assert.Equal("workers", OnboardDatabase.Tasks[0].Id, "first task");
        foreach (var t in OnboardDatabase.Tasks)
        {
            if (t.Kind == OnboardRules.Build)
                foreach (var k in t.Keys) Assert.True(BuildingDatabase.Get(k) != null, $"{t.Id}: building {k}");
            if (t.Kind == OnboardRules.Stock)
                foreach (var k in t.Keys) Assert.True(k == VillageRules.Food || ItemDatabase.Get(k) != null, $"{t.Id}: item {k}");
            Assert.False(KeyText.Resolve(t.Hint, Describe).Contains("{key:"), $"{t.Id}: placeholder left");
        }
        foreach (var id in new[] { "build_menu", "village", "research", "cave", "night", "raid", "map", "inventory", "units" })
        {
            var tip = OnboardDatabase.Tip(id);
            Assert.True(tip != null && tip.Title.Length > 0 && tip.Text.Length > 0, $"tip {id}");
            Assert.True(tip.Text.Length <= 160, $"tip {id} short ({tip.Text.Length})");
            Assert.False(KeyText.Resolve(tip.Text, Describe).Contains("{key:"), $"tip {id}: placeholder left");
            Assert.False(tip.Text.Contains("Shift") || tip.Text.Contains("Strg") || tip.Text.Contains("Entf"), $"tip {id}: fixed key name");
        }
        OnboardDatabase.LoadFromJson("""{"tasks": [{"id": "a", "kind": "nope"}, {"id": "b", "kind": "age"}, {"id": "b", "kind": "age"}], "tips": []}""");
        Assert.Equal(1, OnboardDatabase.Tasks.Count, "unknown kind and the double id skipped");
        Assert.Equal(1, OnboardDatabase.Tasks[0].Amount, "missing amount = 1");
        Assert.Equal(2, OnboardDatabase.Warnings.Count, "two warnings");
    }

    static OnboardTaskDef Task(string id) => OnboardDatabase.Tasks.First(t => t.Id == id);

    static void Ticks()
    {
        LoadData();
        var tasks = OnboardDatabase.Tasks;
        var village = new VillageStore();
        var buildings = new List<Building>();
        var units = new List<Unit>();
        var tech = new TechTeamData { Team = Team, Age = TechDatabase.Ages[0].Id };
        var state = new OnboardTaskState();
        int carried = 0;
        OnboardFacts Facts() => new() { Team = Team, Village = village, Buildings = buildings, Units = units, Tech = tech, Backpack = item => item == "item.wood" ? carried : 0 };
        string Run() => string.Join(",", OnboardRules.Update(state, tasks, Facts()));

        Assert.Equal("", Run(), "nothing at the start");
        village.SetJobs(Team, JobRules.DefaultPriorities);
        village.Set(Team, "item.wood", 7);
        carried = 5;
        Assert.Equal("", Run(), "start priorities and 12 wood: nothing");
        var wood = Task("wood");
        var (have, need) = OnboardRules.Progress(wood, Facts());
        Assert.Equal("Holz sammeln 12/20", OnboardRules.Line(wood, have, need, false), "the backpack counts");
        carried = 13;
        Assert.Equal("wood", Run(), "20 wood in the backpack and the stock");
        Assert.Equal(7, OnboardRules.Progress(Task("deposit"), Facts()).Have, "only the village stock counts for depositing");
        village.Set(Team, "item.wood", 25);
        carried = 0;
        Assert.Equal("deposit", Run(), "20 wood in the stock");
        village.Set(Team, "item.wood", 0);
        Assert.Equal("", Run(), "no new tick");
        Assert.True(state.IsDone("wood"), "the tick stays when the wood is used");
        Assert.Equal("Holz sammeln", OnboardRules.Line(wood, 0, 20, true), "done line without count");
        Assert.Equal("Holz sammeln", OnboardRules.Line(wood, 20, 20, false), "a full count that waits for an earlier task is not shown");

        units.Add(new Unit { Id = 1, Team = Team, Order = UnitOrder.Gather });
        units.Add(new Unit { Id = 2, Team = Team + 1, Order = UnitOrder.Gather });
        Assert.Equal("send", Run(), "an own worker gathers");

        // Food only counts once somebody works in the gatherer hut (the start stock holds food already).
        village.Set(Team, "item.apple", 60);
        Assert.Equal("", Run(), "food waits for the gatherer");
        var hut = new Building { Id = 5, Def = FoodRules.Gatherer, Team = Team };
        buildings.Add(hut);
        Assert.Equal("gatherer", Run(), "gatherer hut");
        units[0].Order = UnitOrder.Work;
        units[0].Target = hut.Id;
        Assert.Equal("gatherer_work,food", Run(), "a worker in the hut, then the food in the stock");

        var site = new Building { Id = 1, Def = "building.storehouse", Team = Team, Construction = 3f };
        buildings.Add(site);
        buildings.Add(new Building { Id = 2, Def = "building.house", Team = Team + 1 });
        Assert.Equal("", Run(), "a construction site and a house of another team do not count");
        site.Construction = null;
        Assert.Equal("storehouse", Run(), "finished storehouse");
        buildings.Add(new Building { Id = 3, Def = "building.house", Team = Team });
        Assert.Equal("house", Run(), "own house");

        var jobs = new Dictionary<string, int>(JobRules.DefaultPriorities) { ["wood"] = JobRules.VeryHigh };
        village.SetJobs(Team, jobs);
        Assert.Equal("", Run(), "a changed priority does nothing below worker level 2");
        village.SetRules(Team, new WorkerRulesData { Level = 1 });
        Assert.Equal("repeat", Run(), "worker level 1");
        village.SetRules(Team, new WorkerRulesData { Level = 2 });
        Assert.Equal("choice,jobs", Run(), "worker level 2, and the priorities count now");

        tech.Researched.Add("tech.baskets");
        Assert.Equal("baskets", Run(), "the research of the first age");
        buildings.Add(new Building { Id = 7, Def = "building.sawmill", Team = Team });
        Assert.Equal("", Run(), "a task of the next age waits for that age");
        tech.Age = TechDatabase.Ages[1].Id;
        Assert.Equal("age,sawmill", Run(), "second age, and its tasks start");
    }

    static void StateFile()
    {
        LoadData();
        string path = Path.Combine(Program.TempRoot, "onboard44", "world_state", OnboardTaskState.FileName);
        var s = new OnboardTaskState { Collapsed = true };
        s.Done.Add("wood");
        s.Done.Add("house");
        Assert.True(s.Save(path), "saved");
        var back = OnboardTaskState.Load(path);
        Assert.True(back.Collapsed, "collapsed back");
        Assert.Equal("wood,house", string.Join(",", back.Done), "ticks back");
        File.WriteAllText(path, "{ not json");
        var broken = OnboardTaskState.Load(path);
        Assert.True(broken.Done.Count == 0 && !broken.Collapsed, "broken file = new list");
        Assert.Equal(0, OnboardTaskState.Load(Path.Combine(Program.TempRoot, "missing.json")).Done.Count, "missing file = new list");
    }

    static void Tips()
    {
        LoadData();
        var s = new OnboardSettings();
        Assert.True(OnboardRules.TipDue(s, "build_menu"), "first time due");
        Assert.True(OnboardRules.MarkSeen(s, "build_menu"), "marked");
        Assert.False(OnboardRules.TipDue(s, "build_menu"), "second time not");
        Assert.False(OnboardRules.MarkSeen(s, "build_menu"), "marked once");
        Assert.False(OnboardRules.TipDue(s, "no_such_tip"), "unknown tip never");
        s.Tips = false;
        Assert.False(OnboardRules.TipDue(s, "cave"), "tips off");
        s.TipsSeen.Add(" ");
        s.TipsSeen.Add("cave");
        s.TipsSeen.Add("cave");
        s.KeyBar = 7;
        s.KeyBarSeconds = double.NaN;
        s.Sanitize();
        Assert.Equal("build_menu,cave", string.Join(",", s.TipsSeen), "seen list cleaned");
        Assert.Equal(OnboardRules.KeyBarAuto, s.KeyBar, "bad mode = automatic");
        Assert.Equal(0.0, s.KeyBarSeconds, "bad time = 0");
    }

    static void KeyBar()
    {
        var s = new OnboardSettings();
        Assert.True(OnboardRules.KeyBarVisible(s), "new profile: on");
        Assert.False(OnboardRules.AddPlay(s, OnboardRules.KeyBarAutoSeconds - 1), "29:59 not crossed");
        Assert.True(OnboardRules.KeyBarVisible(s), "29:59 still on");
        Assert.True(OnboardRules.AddPlay(s, 1), "30:00 crossed");
        Assert.False(OnboardRules.KeyBarVisible(s), "30:00 off");
        Assert.False(OnboardRules.AddPlay(s, 5), "no second crossing");
        s.KeyBar = OnboardRules.KeyBarOn;
        Assert.True(OnboardRules.KeyBarVisible(s), "\"An\" shows it again");
        s.KeyBar = OnboardRules.KeyBarOff;
        Assert.False(OnboardRules.KeyBarVisible(s), "\"Aus\"");
        s.KeyBarSeconds = 10;
        Assert.False(OnboardRules.AddPlay(s, 100), "\"Aus\" counts nothing");
        Assert.Equal(10.0, s.KeyBarSeconds, "time unchanged");

        string Text(OnboardKeyContext c) => string.Join(" · ", OnboardRules.KeyBarItems(c, Describe).Select(i => $"{i.Key} {i.Action}"));
        string world = Text(OnboardKeyContext.World);
        Assert.True(world.StartsWith("MOVE_FORWARD") || world.Contains(" laufen"), "walk keys: " + world);
        Assert.True(world.Contains("TOGGLE_BUILD Bauen"), "build key: " + world);
        Assert.True(Text(OnboardKeyContext.Build).Contains("BUILD_ROTATE drehen"), "rotate in the build menu");
        Assert.True(Text(OnboardKeyContext.Demolish).Contains("TOGGLE_DEMOLISH beenden"), "demolish");
        Assert.True(Text(OnboardKeyContext.Cave).Contains("ATTACK_NEAREST"), "cave");
        string units = Text(OnboardKeyContext.Units);
        Assert.True(units.Contains("TROOP_STANCE") && !units.Contains("Patrouille"), "units without the unbound key: " + units);
    }
}
