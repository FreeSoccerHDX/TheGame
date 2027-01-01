using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.42 portals (src/Game/Portals.cs, src/Net/PortalNetwork.cs): names (command, cleaning, sync, save, lists),
/// levels raise the range ("Ausbau", own costs), the placement preview's distances and range states.
/// </summary>
public static class PortalTests42
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("portals 0.42: names – cleaned, set by „name“ for own portals only, synced (coarse key), saved, shown in the lists; empty = „Portal bei x / z“", Names);
        add("portals 0.42: Ausbau raises the range by 250 m per level (planks, stone, iron at level 3); a target beyond 400 m is reachable from level 2", Levels);
        add("portals 0.42: placing a portal – distance to the nearest own portals, in range / only from there / too far; text at the cursor", Placement);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
        public IEnumerable<string> Notices => Events.OfType<NoticeEvent>().Select(n => n.Text);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static (GameAuthority A, Sink S) Setup()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
        var sink = new Sink();
        var a = new GameAuthority(new WorldChanges(7) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = sink, GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false, AllowDebugCommands = true,
        };
        a.Village = new VillageStore();
        a.ConstructionSites = null;
        a.AddPlayer(Me, new Inventory(24), 0, 0);
        a.SetPlayerId(Me, "p1");
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -30, Z = -30, Team = Team });
        return (a, sink);
    }

    static Building Portal(GameAuthority a, int x, int z, int team = Team) =>
        a.Buildings.Add(new Building { Def = PortalRules.Portal, X = x, Z = z, Team = team });

    static void Names()
    {
        Assert.Equal("Waldsee", PortalRules.CleanName("  Waldsee \n"), "trimmed, no control characters");
        Assert.Equal("Waldsee", PortalRules.CleanName("Wald\u202E\u200Bsee"), "no invisible characters");
        Assert.Equal("Nordbund", DiplomacyRules.CleanName("\u2066Nord\u200Bbund\u202E"), "clan name: no invisible characters");
        Assert.Equal("Am Fluss", PortalRules.CleanName("Am    Fluss"), "one space");
        Assert.Equal(PortalRules.MaxNameLength, PortalRules.CleanName(new string('x', 60)).Length, "cut to the maximum");
        Assert.Equal("", PortalRules.CleanName("   "), "blank = no name");

        var (a, s) = Setup();
        var p1 = Portal(a, 0, 0);
        var p2 = Portal(a, 50, 0);
        string label0 = PortalRules.Label(p1);
        Assert.True(label0.StartsWith("Portal bei "), "default label: " + label0);
        string key0 = NetInterest.CoarseKey(p1);
        string renamed = null;
        a.Portals.Renamed += (b, n) => renamed = n;
        a.Handle(Me, new PortalCommand("name", p1.Id, Name: "  Waldsee  "));
        Assert.Equal("Waldsee", p1.PortalName, "named");
        Assert.Equal("Waldsee", renamed, "event");
        Assert.Equal("Waldsee", PortalRules.Label(p1), "the lists show the name");
        Assert.Equal(label0, PortalRules.PlaceLabel(p1), "the place stays known");
        Assert.True(NetInterest.CoarseKey(p1) != key0, "the name changes the coarse key (to everybody: map, lists)");
        Assert.True(s.Events.OfType<BuildingUpsertEvent>().Any(e => e.Building.Id == p1.Id && e.Building.PortalName == "Waldsee"), "synced");
        // Another team's portal cannot be renamed.
        var foreign = Portal(a, 90, 0, team: 7);
        a.Handle(Me, new PortalCommand("name", foreign.Id, Name: "Meins"));
        Assert.True(foreign.PortalName == null && s.Notices.Last() == PortalRules.TextNotOwn, "foreign portal refused");
        // Saved and loaded; no name is not written.
        string dir = Program.NewTempFolder("portal42_save");
        a.Buildings.Save(dir);
        var store = new BuildingStore();
        store.Load(dir);
        Assert.Equal("Waldsee", store.Get(p1.Id)?.PortalName, "name saved");
        Assert.True(store.Get(p2.Id)?.PortalName == null, "no name stays null");
        Assert.False(File.ReadAllText(Path.Combine(dir, BuildingStore.FileName)).Contains("\"portalName\": null"), "null is not written");
        // The command crosses the net with its name; empty clears it.
        var bytes = NetCodec.Encode(new CommandMsg(new PortalCommand("name", 3, Name: "Nordtor")));
        Assert.True(NetCodec.TryDecode(bytes, out var msg, out _) && (msg as CommandMsg)?.Command is PortalCommand { Op: "name", BuildingId: 3, Name: "Nordtor" }, "command crosses the net");
        a.Handle(Me, new PortalCommand("name", p1.Id, Name: ""));
        Assert.True(p1.PortalName == null && PortalRules.Label(p1) == label0, "empty name: back to the place");
        Assert.True(p1.Clone().PortalName == null, "clone");
        p1.PortalName = "X";
        Assert.Equal("X", p1.Clone().PortalName, "clone keeps the name");
    }

    static void Levels()
    {
        var (a, s) = Setup();
        var def = BuildingDatabase.Get(PortalRules.Portal);
        Assert.True(UpgradeRules.CanUpgrade(def), "a portal can be upgraded");
        Assert.Equal(0, UpgradeRules.WorkerSlots(new Building { Def = def.Id, Tier = 2 }, def), "no workers");
        Assert.Equal("40 Bretter, 60 Stein", UpgradeRules.CostText(UpgradeRules.Cost(def, 2)), "level 2 cost");
        Assert.Equal($"60 Bretter, 90 Stein, {PortalRules.UpgradeBars} {VillageRules.NameOf(IronRules.Bar)}", UpgradeRules.CostText(UpgradeRules.Cost(def, 3)), "level 3 cost");
        Assert.Equal(PortalRules.UpgradeBars, UpgradeRules.IronBars(def, 3), "iron bars shown in the tooltip");
        Assert.Equal(400.0, PortalRules.Range(0, new Building { Def = def.Id }), "level 1");
        Assert.Equal(650.0, PortalRules.Range(0, new Building { Def = def.Id, Tier = 1 }), "level 2");
        Assert.Equal(900.0, PortalRules.Range(0, new Building { Def = def.Id, Tier = 2 }), "level 3");
        Assert.Equal(1100.0, PortalRules.Range(50, new Building { Def = def.Id, Tier = 2 }), "research adds to the base range");

        var from = Portal(a, 0, 0);
        var far = Portal(a, 600, 0);
        Assert.Equal("Reichweite +250 m", UpgradeRules.EffectText(from, def), "effect of the next level");
        Assert.True(PortalRules.TargetProblem(from, far, a.Portals.Range(from), _ => true) != null, "600 m: too far on level 1");
        a.Village.Add(Team, "item.planks", 200);
        a.Village.Add(Team, "item.stone", 200);
        a.Handle(Me, new UpgradeBuildingCommand(from.Id));
        Assert.True(from.Upgrade != null, "upgrade started: " + string.Join("; ", s.Notices));
        Assert.Equal(160, a.Village.Count(Team, "item.planks"), "planks taken");
        a.Handle(Me, new DebugUpgradeCommand(from.Id, 1e6));
        Assert.True(from.Upgrade == null && UpgradeRules.Level(from) == 2, "level 2");
        Assert.Equal(650.0, a.Portals.Range(from), "range of the portal");
        Assert.Equal(400.0, a.Portals.Range(Team), "the team's base range stays");
        Assert.True(PortalRules.TargetProblem(from, far, a.Portals.Range(from), _ => true) == null, "600 m in range on level 2");
        Assert.True(PortalRules.TargetProblem(far, from, a.Portals.Range(far), _ => true) != null, "the other way still too far");
        // The hero's trip uses the source portal's range.
        a.Village.Add(Team, "item.bread", 40);
        a.Village.Add(Team, "item.wood", 100);
        a.UpdatePosition(Me, 1.5, 4.5, false);
        a.Handle(Me, new PortalCommand("travel", from.Id, far.Id));
        for (int i = 0; i < 80; i++)
        {
            a.Changes.Now += 0.05;
            a.Tick(0.05);
        }
        Assert.True(a.TryGetPosition(Me, out double x, out _) && x > 590, "trip over 600 m from level 2: " + x + " " + string.Join("; ", s.Notices));
    }

    static void Placement()
    {
        var (a, _) = Setup();
        var near = Portal(a, 300, 0);
        var mid = Portal(a, 600, 0);
        mid.Tier = 1; // 650 m
        var far = Portal(a, 1200, 0);
        var foreign = Portal(a, 100, 0, team: 7);
        var f = new Footprint(0, 0, 6, 3);
        var links = PortalRules.PlacementLinks(f, a.Buildings.All, 400, b => PortalRules.Range(0, b), t => t == Team);
        Assert.Equal(3, links.Count, "own portals only");
        Assert.True(links[0].Portal == near && links[0].State == PortalRules.LinkState.Both, "near: both ways");
        Assert.True(links[1].Portal == mid && links[1].State == PortalRules.LinkState.OnlyThere, "upgraded one reaches here");
        Assert.True(links[2].Portal == far && links[2].State == PortalRules.LinkState.TooFar, "too far");
        Assert.Near(300, links[0].Distance, 1.0, "distance centre to centre");
        Assert.Equal(1, PortalRules.PlacementLinks(f, a.Buildings.All, 400, b => 400, t => t == Team, max: 1).Count, "at most max");
        near.PortalName = "Waldsee";
        string text = PortalRules.PlacementText(PortalRules.PlacementLinks(f, a.Buildings.All, 400, b => PortalRules.Range(0, b), t => t == Team), 400);
        Assert.True(text.Contains("Waldsee: 300 m – in Reichweite") && text.Contains("– nur von dort erreichbar") && text.Contains("– zu weit") && text.StartsWith("Portal-Reichweite 400 m"), "cursor text: " + text);
        Assert.Equal("Erstes Portal – Reichweite 400 m", PortalRules.PlacementText(new List<PortalRules.PlacementLink>(), 400), "no other portal");
        _ = foreign;
    }
}
