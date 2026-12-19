using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.34 research perks: "Wetterkunde" (forecast) and "Gedankenlenkung" (no reach limit for building commands).</summary>
public static class ResearchPerkTests
{
    const int Me = NetConst.HostNetId, Other = 2;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("research perks: Wetterkunde in the Labor (age Handwerk), Gedankenlenkung in the Dorfzentrum (last age), card lines", Data);
        add("research perks: without Gedankenlenkung far placing, tearing down and walls are refused; with it they work anywhere", ReachLimit);
        add("research perks: per team (clan); DebugTechCommand only in debug runs, codec; old tech saves start without", PerTeamAndDebug);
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

    sealed class NetSink : IEventSink
    {
        public readonly List<(int To, GameEvent E)> Sent = new();
        public void Send(int netId, GameEvent e) => Sent.Add((netId, e));
        public void Broadcast(GameEvent e) => Sent.Add((0, e));
        public string LastNotice(int netId) => Sent.Where(s => s.To == netId && s.E is NoticeEvent).Select(s => ((NoticeEvent)s.E).Text).LastOrDefault();
    }

    static void LoadAll()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
    }

    static (GameAuthority A, NetSink Sink, Inventory Inv) Setup()
    {
        LoadAll();
        var sink = new NetSink();
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new FakeNodes()) { Sink = sink, GroundAt = (x, z) => 2f };
        a.Village = new VillageStore();
        a.Tech = new TechStore();
        var inv = new Inventory(24);
        inv.Add("item.planks", 60);
        inv.Add("item.wood", 60);
        inv.Add("item.stone", 30);
        a.AddPlayer(Me, inv, 10, 10);
        return (a, sink, inv);
    }

    static void Data()
    {
        LoadAll();
        Assert.True(TechDatabase.Warnings.Count == 0, "no tech warnings: " + string.Join("; ", TechDatabase.Warnings));
        var lore = TechDatabase.Get(ResearchPerks.WeatherLore);
        Assert.True(lore != null, "Wetterkunde exists");
        Assert.Equal("Wetterkunde", lore.Name, "name");
        Assert.Equal("building.laboratory", TechRules.BuildingOf(lore.Id), "researched in the Labor");
        Assert.Equal("age.guild", lore.Age, "age Gildenzeit, like the Labor (0.45)");
        Assert.True(TechRules.TechsOf("building.laboratory").Any(t => t.Id == lore.Id), "on the Labor's page");
        var mind = TechDatabase.Get(ResearchPerks.MindControl);
        Assert.True(mind != null, "Gedankenlenkung exists");
        Assert.Equal("Gedankenlenkung", mind.Name, "name");
        Assert.Equal(VillageRules.TownCenter, TechRules.BuildingOf(mind.Id), "researched in the Dorfzentrum");
        Assert.Equal(TechDatabase.Ages.Count - 1, TechDatabase.AgeIndex(mind.Age), "highest age");
        Assert.True(TechRules.EffectLines(lore).Any(l => l.Contains("vorhersage")), "card line of Wetterkunde");
        Assert.True(TechRules.EffectLines(mind).Any(l => l.Contains("ohne Reichweite")), "card line of Gedankenlenkung");
        Assert.False(TechRules.EffectLines(TechDatabase.Get("tech.baskets")).Any(l => l.Contains("Reichweite")), "other techs keep their lines");
        // Researching them follows the normal rules: Wetterkunde needs the Gildenzeit.
        var t = new TechTeamData { Team = Team, Age = "age.village" };
        Assert.True(TechRules.TechProblem(lore, t)?.Contains("Gildenzeit") == true, "Wetterkunde locked in Dorf");
        t.Age = "age.guild";
        Assert.Equal(null, TechRules.TechProblem(lore, t), "Wetterkunde open in the Gildenzeit");
        Assert.True(TechRules.TechProblem(mind, t) != null, "Gedankenlenkung locked before the last age");
        Assert.False(ResearchPerks.HasForecast(t) || ResearchPerks.NoReachLimit(t), "nothing yet");
        t.Researched.Add(ResearchPerks.WeatherLore);
        Assert.True(ResearchPerks.HasForecast(t) && !ResearchPerks.NoReachLimit(t), "forecast only");
        Assert.False(ResearchPerks.HasForecast(null), "no team: no forecast");
    }

    static void ReachLimit()
    {
        var (a, sink, inv) = Setup();
        const string Chest = "building.chest";
        // Far (60 m): refused without the research.
        a.Handle(Me, new PlaceBuildingCommand(Chest, 70, 10, 0));
        Assert.Equal(BuildRules.TextTooFar, sink.LastNotice(Me), "far placing refused");
        Assert.Equal(0, a.Buildings.All.Count, "nothing placed");
        a.Handle(Me, new PlaceBuildingCommand(Chest, 12, 10, 0));
        var near = a.Buildings.All.Single();
        a.UpdatePosition(Me, 70, 70, false);
        a.Handle(Me, new RemoveBuildingCommand(near.Id));
        Assert.Equal(BuildRules.TextTooFar, sink.LastNotice(Me), "far tearing down refused");
        Assert.Equal(1, a.Buildings.All.Count, "still standing");
        int placed = -1;
        a.WallPlaced += (_, n) => placed = n;
        a.Handle(Me, new PlaceWallCommand(DefenseRules.Palisade, 0, 30, 3, 30));
        Assert.Equal(0, placed, "far wall refused");

        // Gedankenlenkung: everything anywhere (also while swimming).
        a.Tech.Team(Team).Researched.Add(ResearchPerks.MindControl);
        Assert.True(a.NoReachLimit(Team), "authority sees the perk");
        a.Handle(Me, new RemoveBuildingCommand(near.Id));
        Assert.Equal(0, a.Buildings.All.Count, "torn down from 60 m away");
        a.Handle(Me, new PlaceBuildingCommand(Chest, 10, 10, 0));
        Assert.Equal(1, a.Buildings.All.Count(b => b.Def == Chest), "placed 60 m away: " + sink.LastNotice(Me));
        a.UpdatePosition(Me, 300, 300, true);
        a.Handle(Me, new PlaceBuildingCommand(Chest, 20, 10, 0));
        Assert.Equal(2, a.Buildings.All.Count(b => b.Def == Chest), "placed while swimming 300 m away: " + sink.LastNotice(Me));
        a.Handle(Me, new PlaceWallCommand(DefenseRules.Palisade, 0, 30, 3, 30));
        Assert.Equal(4, placed, "far wall line placed");
        // The other rules stay: overlaps are still refused.
        a.Handle(Me, new PlaceBuildingCommand(Chest, 20, 10, 0));
        Assert.Equal(BuildRules.TextNoRoom, sink.LastNotice(Me), "overlap still refused");
    }

    static void PerTeamAndDebug()
    {
        var (a, sink, _) = Setup();
        var inv2 = new Inventory(24);
        inv2.Add("item.planks", 20);
        a.AddPlayer(Other, inv2, 40, 40);
        a.SetPlayerId(Me, "p1");
        a.SetPlayerId(Other, "p2");
        a.Handle(Other, new DiplomacyCommand("found", Name: "Nordbund")); // another team (clan) without the research
        Assert.True(a.TeamOf(Other) != Team, "own team");
        a.Tech.Team(Team).Researched.Add(ResearchPerks.MindControl);
        Assert.True(a.NoReachLimit(a.TeamOf(Me)) && !a.NoReachLimit(a.TeamOf(Other)), "per team");
        a.Handle(Other, new PlaceBuildingCommand("building.chest", 100, 40, 0));
        Assert.Equal(BuildRules.TextTooFar, sink.LastNotice(Other), "the other team still has the reach limit");

        // DebugTechCommand: ignored without debug commands, grants and takes with them.
        a.Handle(Me, new DebugTechCommand(ResearchPerks.WeatherLore));
        Assert.False(a.KnowsForecast(Team), "no debug: ignored");
        a.AllowDebugCommands = true;
        a.Handle(Me, new DebugTechCommand(ResearchPerks.WeatherLore));
        Assert.True(a.KnowsForecast(Team), "granted");
        Assert.True(sink.Sent.Any(s => s.E is TechEvent te && te.Team.Team == Team && te.Team.Has(ResearchPerks.WeatherLore)), "tech event out");
        a.Handle(Me, new DebugTechCommand(ResearchPerks.WeatherLore, false));
        Assert.False(a.KnowsForecast(Team), "taken");
        a.Handle(Me, new DebugTechCommand("tech.nothing"));
        Assert.False(a.Tech.Of(Team).Has("tech.nothing"), "unknown tech ignored");
        // Codec.
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new CommandMsg(new DebugTechCommand(ResearchPerks.MindControl, false))), out var m, out string err), err);
        var back = (m as CommandMsg)?.Command as DebugTechCommand;
        Assert.True(back != null && back.Id == ResearchPerks.MindControl && !back.Researched, "command codec");

        // A tech save from 0.33 (no perk techs) loads without them: old worlds get nothing for free.
        string dir = Path.Combine(Program.TempRoot, "perks_old");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, TechStore.FileName),
            "{ \"version\": 1, \"teams\": [ { \"team\": 1, \"age\": \"age.gnometech\", \"researched\": [ \"tech.baskets\" ], \"queue\": [] } ] }");
        var store = new TechStore();
        store.Load(dir);
        Assert.True(store.Of(1).Has("tech.baskets"), "old research kept");
        Assert.False(ResearchPerks.HasForecast(store.Of(1)) || ResearchPerks.NoReachLimit(store.Of(1)), "no perk for free");
    }
}
