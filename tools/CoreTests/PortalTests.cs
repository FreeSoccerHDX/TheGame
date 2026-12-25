using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.37 portals (src/Game/Portals.cs, src/Net/PortalNetwork.cs): data and research, the hero's trip (range, fee,
/// Heimportal at any distance, refusals), binding (synced and saved), no portal near camps/settlements/clans at war,
/// units sent through by a manual order, bandits destroy a portal near them.
/// </summary>
public static class PortalTests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("portals 0.37: Portal 6×3 (0.40) in „Dorf“ (age Dorf), destructible, opens its window; fee 100 Nahrung/10 Stein/50 Holz, 400 m; research cheaper and farther", Data);
        add("portals 0.37: the hero travels to an own portal in range (fee from the store), refused: too far, no fee, not at the portal; Heimportal at any distance", Travel);
        add("portals 0.37: „Als Heimportal binden“ is synced (coarse key) and saved (sync = capture); commands and events cross the net", BindAndSave);
        add("portals 0.37: no portal within 75 m of a bandit camp, an NPC settlement or a clan at war (authority and the shared rule)", Placement);
        add("portals 0.37: selected workers right-clicked onto a portal walk there and step through to its Heimportal (a quarter of the fee each)", Units);
        add("portals 0.37: a bandit near a portal attacks it and destroys it", BanditsDestroy);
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

    static void LoadData()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
    }

    static (GameAuthority A, Sink S) Setup()
    {
        LoadData();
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

    static void Stock(GameAuthority a, int bread = 40, int stone = 100, int wood = 200)
    {
        a.Village.Add(Team, "item.bread", bread);
        a.Village.Add(Team, "item.stone", stone);
        a.Village.Add(Team, "item.wood", wood);
    }

    static void Run(GameAuthority a, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.05)
        {
            a.Changes.Now += 0.05;
            a.Tick(0.05);
            if (until != null && until()) return;
        }
    }

    static void Data()
    {
        LoadData();
        var def = BuildingDatabase.Get(PortalRules.Portal);
        Assert.True(def != null && def.SizeX == 6 && def.SizeZ == 3 && def.Category == "Dorf" && def.Age == "age.craft" /* 0.49 */, "portal data");
        Assert.True(DefenseRules.Destructible(def) && DefenseRules.MinHealth(def) == 0f, "a portal can be destroyed");
        Assert.Equal(BuildingUse.Portal, BuildingUseRules.UseOf(def), "a click opens the portal window");
        var fee = PortalRules.Fee(0);
        Assert.Equal("100 Nahrung, 10 Stein, 50 Holz", PortalRules.FeeText(fee), "base fee");
        Assert.Equal("25 Nahrung, 3 Stein, 13 Holz", PortalRules.FeeText(PortalRules.Fee(0, unit: true)), "a unit pays a quarter (rounded up)");
        Assert.Equal("75 Nahrung, 8 Stein, 38 Holz", PortalRules.FeeText(PortalRules.Fee(-25)), "−25 %");
        Assert.Equal("20 Nahrung, 2 Stein, 10 Holz", PortalRules.FeeText(PortalRules.Fee(-500)), "never below 20 %");
        Assert.Equal(400.0, PortalRules.Range(0), "base range");
        Assert.Equal(800.0, PortalRules.Range(100), "+100 % range");
        var stones = TechDatabase.Get("tech.portal_stones");
        var range = TechDatabase.Get("tech.portal_range");
        var mastery = TechDatabase.Get("tech.portal_mastery");
        Assert.True(stones != null && TechRules.BuildingOf(stones.Id) == VillageRules.TownCenter && stones.Effects.Any(e => e.Modifier == PortalRules.KeyFee && e.Value < 0), "town centre: cheaper trips");
        Assert.True(range != null && TechRules.BuildingOf(range.Id) == "building.laboratory" && range.Effects.Any(e => e.Modifier == PortalRules.KeyRange), "laboratory: farther");
        Assert.True(mastery != null && mastery.Requires.Contains(stones.Id) && mastery.Requires.Contains(range.Id), "mastery needs both");
        Assert.Equal("-25 % Portal-Reisekosten", TechRules.EffectText(stones.Effects[0]), "effect text");
        var row = TableRules.TechChange(stones.Effects[0], 0, -25);
        Assert.True(row.Tone == RowTone.Good, "cheaper trips are shown green: " + row.Label + " " + row.Value);
    }

    static void Travel()
    {
        var (a, s) = Setup();
        Stock(a);
        var from = Portal(a, 0, 0);
        var near = Portal(a, 200, 0);
        var far = Portal(a, 600, 0);
        int used = 0;
        a.Portals.Used += (net, unit, f, t) => used++;
        int food0 = a.Village.Count(Team, VillageRules.Food), stone0 = a.Village.Count(Team, "item.stone"), wood0 = a.Village.Count(Team, "item.wood");
        a.UpdatePosition(Me, 1.5, 4.5, false);
        a.Handle(Me, new PortalCommand("travel", from.Id, far.Id));
        Assert.True(s.Notices.Any(n => n.StartsWith("Das Ziel liegt außerhalb der Reichweite")), "600 m is out of range: " + string.Join("; ", s.Notices));
        a.Handle(Me, new PortalCommand("travel", from.Id, near.Id));
        Run(a, 3); // 0.40: the warm-up (PortalTests40)
        Assert.True(a.TryGetPosition(Me, out double x, out double z) && Math.Abs(x - 203) < 0.1 && z < 0 && z > -4, /* 0.39: the front side (rotation 0: north) */ $"hero in front of the target ({x:0.0}, {z:0.0})");
        Assert.Equal(1, used, "one trip");
        Assert.True(s.Events.OfType<PortalTravelEvent>().Any(e => e.NetId == Me && e.From == from.Id && e.To == near.Id), "travel event");
        Assert.True(food0 - a.Village.Count(Team, VillageRules.Food) >= 100 && stone0 - a.Village.Count(Team, "item.stone") == 10 && wood0 - a.Village.Count(Team, "item.wood") == 50, "fee paid from the store");
        // From there back is too far from the hero? He stands at the target now: using "from" is refused.
        a.Handle(Me, new PortalCommand("travel", from.Id, near.Id));
        Assert.True(s.Notices.Last() == PortalRules.TextWalkCloser, "not at the portal: " + s.Notices.Last());
        // Bound as Heimportal the far portal is reachable at any distance.
        a.UpdatePosition(Me, 1.5, 4.5, false);
        a.Handle(Me, new PortalCommand("bind", from.Id, far.Id));
        Assert.Equal(far.Id, from.PortalHome, "bound");
        a.Handle(Me, new PortalCommand("travel", from.Id, far.Id));
        Run(a, 3);
        Assert.True(a.TryGetPosition(Me, out x, out _) && x > 590, "Heimportal reached at 600 m: " + x);
        // Research: farther range.
        a.Handle(Me, new DebugTechCommand("tech.portal_range"));
        Assert.Equal(600.0, a.Portals.Range(Team), "range +50 %");
        a.Handle(Me, new DebugTechCommand("tech.portal_stones"));
        Assert.Equal(75, a.Portals.Fee(Team)[0].Amount, "fee −25 %");
        // No fee: refused, nothing taken.
        var poor = Setup();
        var p1 = Portal(poor.A, 0, 0);
        var p2 = Portal(poor.A, 100, 0);
        poor.A.Village.Add(Team, "item.bread", 1);
        poor.A.UpdatePosition(Me, 1.5, 4.5, false);
        poor.A.Handle(Me, new PortalCommand("travel", p1.Id, p2.Id));
        Assert.True(poor.S.Notices.Last().StartsWith("Dem Dorf fehlt für die Reise"), "fee missing: " + poor.S.Notices.Last());
        Assert.True(poor.A.TryGetPosition(Me, out x, out _) && x < 5, "hero stays");
        Assert.True(poor.A.Village.Count(Team, "item.bread") == 1, "nothing taken");
        // A construction site cannot be used.
        var site = Portal(poor.A, 0, 40);
        site.Construction = 0f;
        poor.A.Village.Add(Team, "item.bread", 40);
        poor.A.Village.Add(Team, "item.stone", 40);
        poor.A.Village.Add(Team, "item.wood", 100);
        poor.A.Handle(Me, new PortalCommand("travel", p1.Id, site.Id));
        Assert.Equal(PortalRules.TextNotReady, poor.S.Notices.Last(), "a site is no target");
    }

    static void BindAndSave()
    {
        var (a, s) = Setup();
        var p1 = Portal(a, 0, 0);
        var p2 = Portal(a, 50, 0);
        string key0 = NetInterest.CoarseKey(p1);
        a.Handle(Me, new PortalCommand("bind", p1.Id, p2.Id));
        Assert.True(NetInterest.CoarseKey(p1) != key0, "the Heimportal changes the coarse key (sent to everybody)");
        Assert.True(s.Events.OfType<BuildingUpsertEvent>().Any(e => e.Building.Id == p1.Id && e.Building.PortalHome == p2.Id), "synced");
        a.Handle(Me, new PortalCommand("bind", p1.Id, p1.Id));
        Assert.Equal(p2.Id, p1.PortalHome, "itself is refused");
        var foreign = Portal(a, 80, 0, team: 7);
        a.Handle(Me, new PortalCommand("bind", p1.Id, foreign.Id));
        Assert.Equal(p2.Id, p1.PortalHome, "another team's portal is refused");
        string dir = Program.NewTempFolder("portal_save"), cap = Program.NewTempFolder("portal_cap");
        a.Buildings.Save(dir);
        Assert.True(a.Buildings.CaptureSave(cap).Bytes.SequenceEqual(File.ReadAllBytes(Path.Combine(dir, BuildingStore.FileName))), "sync save = capture");
        var store = new BuildingStore();
        store.Load(dir);
        Assert.Equal(p2.Id, store.Get(p1.Id)?.PortalHome ?? -1, "Heimportal saved");
        Assert.Equal(0L, store.Get(p2.Id)?.PortalHome ?? -1, "unbound stays 0");
        Assert.False(File.ReadAllText(Path.Combine(dir, BuildingStore.FileName)).Contains("\"portalHome\": 0"), "0 is not written (old files unchanged)");
        var bytes = NetCodec.Encode(new CommandMsg(new PortalCommand("travel", 3, 4)));
        Assert.True(NetCodec.TryDecode(bytes, out var msg, out _) && (msg as CommandMsg)?.Command is PortalCommand { Op: "travel", BuildingId: 3, Target: 4 }, "command crosses the net");
        bytes = NetCodec.Encode(new EventMsg(new PortalTravelEvent(2, 0, 3, 4, 1.5, 2.5)));
        Assert.True(NetCodec.TryDecode(bytes, out msg, out _) && (msg as EventMsg)?.Event is PortalTravelEvent { NetId: 2, To: 4 }, "event crosses the net");
        a.Handle(Me, new PortalCommand("bind", p1.Id, 0));
        Assert.Equal(0L, p1.PortalHome, "unbound");
    }

    static void Placement()
    {
        var (a, s) = Setup();
        a.Village.Add(Team, "item.wood", 500);
        a.Village.Add(Team, "item.stone", 500);
        a.FactionStates.ReplaceCamps(new[] { new BanditCamp { Id = 1, X = 100, Z = 0 } });
        string refused = null;
        a.Portals.Refused += (n, why) => refused = why;
        a.UpdatePosition(Me, 40, 0, false);
        a.Handle(Me, new PlaceBuildingCommand(PortalRules.Portal, 38, 3, 0));
        Assert.True(refused != null && refused.Contains("Banditenlager") && !a.Buildings.All.Any(b => b.Def == PortalRules.Portal), "near the camp refused: " + refused);
        a.UpdatePosition(Me, 0, 10, false);
        a.Handle(Me, new PlaceBuildingCommand(PortalRules.Portal, -2, 12, 0));
        Assert.True(a.Buildings.All.Any(b => b.Def == PortalRules.Portal), "far enough: placed " + string.Join("; ", s.Notices));
        // Destroyed camps do not count; a clan at war does.
        var f = Footprint.Of(BuildingDatabase.Get(PortalRules.Portal), 0, 0, 0);
        var camps = new[] { new BanditCamp { X = 20, Z = 0, Destroyed = true } };
        var enemy = new[] { new Building { Def = VillageRules.House, X = 40, Z = 0, Team = 5 } };
        Assert.True(PortalRules.NearProblem(f, Team, null, null, camps, enemy, (x, y) => false, null) == null, "ruin and neutral clan: fine");
        Assert.True(PortalRules.NearProblem(f, Team, null, null, camps, enemy, (x, y) => y == 5, t => "Wölfe")?.Contains("Wölfe") == true, "clan at war: refused");
        var site = new SettlementSite { Id = 0, X = 110, Z = 0, Radius = 40, Name = "Eichenhain" };
        Assert.True(PortalRules.NearProblem(f, Team, new[] { site }, null, null, null, null, null)?.Contains("Eichenhain") == true, "settlement within 75 m of its edge");
        Assert.True(PortalRules.NearProblem(f, Team, new[] { site }, id => true, null, null, null, null) == null, "abandoned settlement");
        var farSite = new SettlementSite { Id = 1, X = 160, Z = 0, Radius = 40, Name = "Fern" };
        Assert.True(PortalRules.NearProblem(f, Team, new[] { farSite }, null, null, null, null, null) == null, "settlement 80 m beyond its edge: fine");
    }

    static void Units()
    {
        var (a, s) = Setup();
        Stock(a, bread: 20, stone: 20, wood: 50);
        var from = Portal(a, 10, 10);
        var home = Portal(a, 300, 10);
        long w1 = a.SpawnWorker(Team, 5, 25), w2 = a.SpawnWorker(Team, 7, 25);
        Assert.True(w1 != 0 && w2 != 0, "workers");
        int n = a.OrderUnits(Me, new UnitOrderCommand(new List<long> { w1, w2 }, UnitOrder.Build, 11.5, 11.5, null, from.Id));
        Assert.Equal(0, n, "no Heimportal: refused");
        Assert.True(s.Notices.Last() == PortalRules.TextNoHome, "notice: " + s.Notices.Last());
        a.Handle(Me, new PortalCommand("bind", from.Id, home.Id));
        int stone0 = a.Village.Count(Team, "item.stone");
        n = a.OrderUnits(Me, new UnitOrderCommand(new List<long> { w1, w2 }, UnitOrder.Build, 11.5, 11.5, null, from.Id));
        Assert.Equal(2, n, "two units sent");
        Assert.Equal(2, a.Portals.Walkers, "walking to the portal");
        Run(a, 30, () => a.Units.Get(w1).X > 250 && a.Units.Get(w2).X > 250);
        var u1 = a.Units.Get(w1);
        var u2 = a.Units.Get(w2);
        Assert.True(u1.X > 290 && u2.X > 290, $"both at the Heimportal ({u1.X:0}, {u2.X:0})");
        Assert.Equal(6, stone0 - a.Village.Count(Team, "item.stone"), "3 stone each");
        Assert.Equal(0, a.Portals.Walkers, "done");
        Assert.True(s.Events.OfType<PortalTravelEvent>().Count(e => e.UnitId != 0) == 2, "two unit trips");
        // Another order on the way cancels the trip.
        long w3 = a.SpawnWorker(Team, 5, 30);
        a.OrderUnits(Me, new UnitOrderCommand(new List<long> { w3 }, UnitOrder.Build, 11.5, 11.5, null, from.Id));
        a.OrderUnits(Me, new UnitOrderCommand(new List<long> { w3 }, UnitOrder.Move, -10, 30));
        Run(a, 1.0);
        Assert.Equal(0, a.Portals.Walkers, "re-ordered: no trip");
    }

    static void BanditsDestroy()
    {
        var (a, s) = Setup();
        var portal = Portal(a, 60, 60);
        bool destroyed = false;
        a.BuildingHit += (b, dmg, gone) => { if (b.Id == portal.Id && gone) destroyed = true; };
        long bandit = a.SpawnEnemy(CombatRules.Bandit, 75, 61, 80, 61);
        Assert.True(bandit != 0, "bandit");
        a.UpdatePosition(Me, -200, -200, false); // far from the hero: it does not fight him (coarse steps, the siege goes on)
        Run(a, 240, () => destroyed);
        Assert.True(destroyed && a.Buildings.Get(portal.Id) == null, $"the bandit destroyed the portal (damage {portal.Damage:0}/{DefenseRules.MaxHealth(portal):0})");
    }
}
