using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.42 (agent C, playtest): the Sägewerk's "Mindestbestand Holz", little experience for fences and walls, the short build
/// menu texts, the right click on a store opens it.
/// </summary>
public static class Ui42CTests
{
    const int Team = VillageRules.DefaultTeam;
    const string Wood = SawmillRules.Wood, Planks = SawmillRules.Planks;

    public static void Register(Action<string, Action> add)
    {
        add("0.42: sawmill wood reserve – settings command, carriers keep the reserve, the sawyer says why", SawReserve);
        add("0.42: fences and walls give little experience", LineXp);
        add("0.42: build menu texts are one short sentence", MenuTexts);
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

    static void LoadData()
    {
        Program.LoadRealData();
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
    }

    static void SawReserve()
    {
        LoadData();
        var sink = new Sink();
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = sink, GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false,
        };
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        a.Village = new VillageStore();
        a.SetJobPriorities(Team, new Dictionary<string, int>
        {
            ["wood"] = JobRules.MaxPriority, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = JobRules.MaxPriority, ["craft"] = JobRules.MaxPriority,
        });
        var saw = a.Buildings.Add(new Building { Def = SawmillRules.Sawmill, X = 20, Z = 4, Team = Team, Storage = new List<SlotData>() });
        Assert.Equal(0, SmeltRules.ReserveOf(saw), "a new sawmill keeps nothing back");
        Assert.True(SmeltRules.KeepsWood(SawmillRules.Sawmill) && !SmeltRules.HasFuelOrder(SawmillRules.Sawmill), "reserve, no fuel order");

        // The settings command: only the reserve, limited, sent to everybody; another clan's sawmill is refused.
        a.AddPlayer(7, new Inventory(20), 0, 8);
        a.Handle(7, new BuildingSettingsCommand(saw.Id, WoodReserve: 20));
        Assert.Equal(20, SmeltRules.ReserveOf(saw), "reserve 20");
        Assert.True(sink.Events.OfType<BuildingUpsertEvent>().Any(e => e.Building.Id == saw.Id && e.Building.WoodReserve == 20), "sent to everybody");
        var other = a.Buildings.Add(new Building { Def = SawmillRules.Sawmill, X = 60, Z = 4, Team = 99, Storage = new List<SlotData>() });
        a.Handle(7, new BuildingSettingsCommand(other.Id, WoodReserve: 50));
        Assert.True(other.WoodReserve == null, "no rights: nothing changes");
        var mill = a.Buildings.Add(new Building { Def = FoodRules.Mill, X = 80, Z = 4, Team = Team, Storage = new List<SlotData>() });
        a.Handle(7, new BuildingSettingsCommand(mill.Id, WoodReserve: 5));
        Assert.True(mill.WoodReserve == null, "a mill has no wood reserve");

        // 30 logs, reserve 20: carriers bring at most 10, the stock never goes below 20, the sawyer then waits with the reason.
        a.Village.Add(Team, Wood, 30);
        var f = saw.GetFootprint();
        var sawyer = a.Units.Get(a.SpawnWorker(Team, f.CenterX, f.Z0 - 2.0));
        for (int i = 0; i < 3; i++) a.SpawnWorker(Team, -3 - i, -3);
        int lowest = int.MaxValue;
        bool told = false;
        for (double t = 0; t < 600; t += 0.1)
        {
            a.Changes.Now += 0.1;
            a.Tick(0.1);
            lowest = Math.Min(lowest, a.Village.Count(Team, Wood));
            told |= a.Units.All.Any(u => u.WaitReason == SmeltRules.TextReserve);
            if (told && GameAuthority.StoredCount(saw, Wood) == 0 && lowest == 20 && t > 60) break;
        }
        int planks = a.Village.Count(Team, Planks) + GameAuthority.StoredCount(saw, Planks) + a.Units.All.Where(u => u.Carry == Planks).Sum(u => u.CarryCount);
        Assert.Equal(20, lowest, $"never below the reserve (planks {planks})");
        Assert.True(planks > 0 && planks <= 10 * SawmillRules.PlanksPerUnit, $"planks only from the 10 logs above the reserve ({planks})");
        Assert.True(told, "a worker of the sawmill says \"Mindestbestand Holz erreicht\"");
        _ = sawyer;
    }

    static void LineXp()
    {
        LoadData();
        var fence = BuildingDatabase.Get("building.wattle_fence");
        var wall = BuildingDatabase.Get(DefenseRules.StoneWall);
        var house = BuildingDatabase.Get(VillageRules.House);
        Assert.Equal(SkillRules.LinePieceXp, SkillRules.BuildFinishedXp(fence), "a metre of fence");
        Assert.Equal(SkillRules.LinePieceXp, SkillRules.BuildFinishedXp(wall), "a metre of wall");
        Assert.Equal(SkillDatabase.Data.Xp.BuildFinished, SkillRules.BuildFinishedXp(house), "a house as before");
        Assert.Equal(0, SkillRules.BuildStrikeXp(fence, construction: true), "no experience per blow on a fence site");
        Assert.Equal(SkillDatabase.Data.Xp.BuildStrike, SkillRules.BuildStrikeXp(fence, construction: false), "repairing a fence as before");
        Assert.True(SkillRules.BuildFinishedXp(fence) * 4 < SkillDatabase.Data.Xp.BuildFinished, "much less than before");
    }

    static void MenuTexts()
    {
        LoadData();
        foreach (var def in BuildingDatabase.All)
        {
            if (!string.IsNullOrEmpty(def.ReplacedBy)) continue;
            string line = BuildMenuTexts.Of(def);
            Assert.True(line.Length is > 2 and <= 60, $"{def.Id}: short line '{line}' ({line.Length})");
            Assert.False(line.Contains('\n'), $"{def.Id}: one line");
        }
        Assert.Equal("Eins.", BuildMenuTexts.FirstSentence("Eins. Zwei."), "first sentence");
        Assert.Equal("Eins", BuildMenuTexts.FirstSentence("Eins\nZwei"), "first line");
    }
}
