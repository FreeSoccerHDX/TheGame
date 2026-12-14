using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>Buildings destroyed by enemies leave ruins (src/Game/Ruins.cs, GameAuthority.Ruins.cs).</summary>
public static class RuinTests
{
    const int Me = NetConst.HostNetId, Other = 2, Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("ruins: a house falls at 0 and leaves a ruin that blocks nothing; walls just vanish, the town centre never falls", Falling);
        add("ruins: whoever was inside comes out alive, queued training is refunded", Occupants);
        add("ruins: a fallen store leaves part of its stock as a pile, the rest stays", Store);
        add("ruins: rebuild for half the price at the same place, refund no more than that, clear away, build over", Rebuild);
        add("ruins: only the own team, missing material is told, all at once", TeamAndAll);
        add("ruins: save (sync = capture), load, snapshot and events for the clients", SaveAndMirror);
        add("ruins: raiding bandits burn down an open village's house and go on with the next", Raiders);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
        public string Last => Events.OfType<NoticeEvent>().LastOrDefault()?.Text;
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static (GameAuthority A, Sink S, Building Tc) Village()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        var s = new Sink();
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = s, GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false, AllowDebugCommands = true,
        };
        a.AddPlayer(Me, new Inventory(24), -6, -6);
        a.SetPlayerId(Me, "p1");
        var tc = a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        a.Tick(0.05);
        return (a, s, tc);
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

    static Building House(GameAuthority a, int x, int z) => a.Buildings.Add(new Building { Def = VillageRules.House, X = x, Z = z, Team = Team });

    static void Falling()
    {
        var (a, s, tc) = Village();
        var house = House(a, 12, 0);
        Assert.False(a.HurtBuilding(house, DefenseRules.MaxHealth(house) - 1, 0), "damaged, not destroyed");
        Assert.True(a.HurtBuilding(house, 5, 0), "destroyed at 0");
        Assert.True(a.Buildings.Get(house.Id) == null, "the house is gone");
        var ruin = a.Buildings.Ruins.All.Single();
        Assert.True(ruin.Of.Def == VillageRules.House && ruin.Of.X == 12 && ruin.Of.Z == 0 && ruin.Of.Team == Team, "the ruin remembers it");
        Assert.True(s.Events.OfType<RuinEvent>().Any(e => e.Ruin != null && e.Fresh) && s.Events.OfType<BuildingRemovedEvent>().Any(e => e.Id == house.Id), "events");
        Assert.True(s.Last.Contains("niedergebrannt"), "notice");
        Assert.True(a.Buildings.Ruins.At(13, 1) == ruin && a.Buildings.Ruins.At(30, 1) == null, "found by place");
        // Walls and decoration leave nothing.
        var wall = a.Buildings.Add(new Building { Def = DefenseRules.Palisade, X = 30, Z = 0, Team = Team });
        Assert.True(a.HurtBuilding(wall, 1e6f, 0) && a.Buildings.Ruins.All.Count == 1, "a palisade just vanishes");
        // The town centre stays, out of order.
        Assert.False(a.HurtBuilding(tc, 1e6f, 0), "never destroyed");
        Assert.True(a.Buildings.Get(tc.Id) != null && DefenseRules.Wrecked(tc) && !a.IsDropOff(tc), "but out of order");
        Assert.Equal(RuinRules.TextTownCentre, s.Last, "and says so");
        // A site falls too.
        var site = a.Buildings.Add(new Building { Def = VillageRules.House, X = 20, Z = 12, Team = Team, Construction = 3f });
        Assert.True(a.HurtBuilding(site, 1e6f, 0) && a.Buildings.Ruins.All.Count == 2, "a construction site leaves a ruin as well");
    }

    static void Occupants()
    {
        var (a, _, _) = Village();
        var house = House(a, 12, 0);
        var barracks = a.Buildings.Add(new Building { Def = MilitaryRules.Barracks, X = 20, Z = 0, Team = Team, Troops = new TroopQueue { Queue = new List<string> { MilitaryRules.Warrior } } });
        long id = a.SpawnWorker(Team, 11, 2);
        a.Handle(Me, new DebugOccupantCommand(id, house.Id));
        Assert.Equal(UnitActivity.Inside, a.Units.Get(id).Activity, "asleep inside");
        a.HurtBuilding(house, 1e6f, 0);
        Run(a, 0.5);
        var u = a.Units.Get(id);
        Assert.True(u != null && u.Activity != UnitActivity.Inside && u.Damage == 0, "outside and unhurt");
        int food = a.Village.Count(Team, VillageRules.Food);
        a.HurtBuilding(barracks, 1e6f, 0);
        Assert.True(a.Village.Count(Team, VillageRules.Food) > food, "the queued soldier's price is back");
    }

    static void Store()
    {
        var (a, s, _) = Village();
        var store = a.Buildings.Add(new Building { Def = VillageRules.Storehouse, X = 12, Z = 0, Team = Team });
        a.Village.Add(Team, "item.wood", 100);
        a.HurtBuilding(store, 1e6f, 0);
        int left = a.Village.Count(Team, "item.wood");
        int lying = a.Piles.All.SelectMany(p => p.Items).Where(i => i.Item == "item.wood").Sum(i => i.Count);
        Assert.True(left > 40 && left < 100, $"part of the wood stays ({left})");
        Assert.Equal(100, left + lying, "the rest lies there: nothing vanishes");
        Assert.True(s.Events.OfType<PileUpsertEvent>().Any(), "pile sent");
    }

    static void Rebuild()
    {
        var (a, s, _) = Village();
        a.ConstructionSites = _ => true;
        var def = BuildingDatabase.Get(VillageRules.House);
        var house = House(a, 12, 0);
        a.HurtBuilding(house, 1e6f, 0);
        var ruin = a.Buildings.Ruins.All.Single();
        var cost = RuinRules.Cost(def);
        foreach (var c in cost) Assert.Equal((int)Math.Ceiling(def.Cost.First(x => x.Item == c.Item).Amount / 2.0), c.Amount, $"half of {c.Item}");
        a.Handle(Me, new RuinCommand(ruin.Id, true));
        Assert.True(a.Buildings.Ruins.All.Count == 1 && s.Last.StartsWith(BuildRules.TextMissing), "no material: refused with the reason");
        foreach (var c in cost) a.Village.Add(Team, c.Item, c.Amount);
        a.Handle(Me, new RuinCommand(ruin.Id, true));
        var site = a.Buildings.All.Single(b => b.Def == VillageRules.House);
        Assert.True(site.X == 12 && site.Z == 0 && site.Construction == 0f && site.Rebuilt, "a site at the same place");
        Assert.True(cost.All(c => a.Village.Count(Team, c.Item) == 0) && a.Buildings.Ruins.All.Count == 0, "paid, the ruin is gone");
        Assert.True(s.Events.OfType<RuinEvent>().Last().Ruin == null, "clients drop the ruin");
        Assert.Equal(VillageRules.CostText(cost), VillageRules.CostText(BuildPriceRules.Refund(site, def)), "a tear-down gives back only what was paid");
        // Cleared, and built over.
        a.HurtBuilding(site, 1e6f, 0);
        a.Handle(Me, new RuinCommand(a.Buildings.Ruins.All.Single().Id, false));
        Assert.Equal(0, a.Buildings.Ruins.All.Count, "cleared away");
        a.HurtBuilding(House(a, 12, 0), 1e6f, 0);
        Assert.True(GameAuthority.PlacementProblem(def, 13, 1, 0, (x, z) => 2f, new NoNodes(), a.Changes, a.Buildings) == null, "a ruin blocks no building");
        House(a, 14, 2);
        Assert.Equal(0, a.Buildings.Ruins.All.Count, "built over");
    }

    static void TeamAndAll()
    {
        var (a, s, _) = Village();
        a.AddPlayer(Other, new Inventory(24), 0, 20);
        a.SetPlayerId(Other, "p2");
        a.Buildings.Ruins.Add(RuinRules.Of(new Building { Def = VillageRules.House, X = 40, Z = 0, Team = 7 }, 0));
        a.Handle(Me, new RuinCommand(a.Buildings.Ruins.All.Single().Id, true));
        Assert.Equal(RuinRules.TextNotOwn, s.Last, "another faction's ruin");
        for (int i = 0; i < 3; i++) a.HurtBuilding(House(a, 12 + i * 6, 0), 1e6f, 0);
        var cost = RuinRules.Cost(BuildingDatabase.Get(VillageRules.House));
        foreach (var c in cost) a.Village.Add(Team, c.Item, c.Amount * 2);
        a.Handle(Me, new RuinCommand(0, true));
        Assert.Equal(2, a.Buildings.All.Count(b => b.Def == VillageRules.House), "two of three: the material ends");
        Assert.Equal(2, a.Buildings.Ruins.All.Count, "one own ruin and the foreign one are left");
    }

    static void SaveAndMirror()
    {
        var (a, s, _) = Village();
        a.HurtBuilding(a.Buildings.Add(new Building { Def = "building.mine", X = 12, Z = 0, Rotation = 1, Team = Team, Ore = VeinKind.Iron, OreShare = 0.4 }), 1e6f, 0);
        string dir = Program.NewTempFolder("ruins");
        var batch = new SaveBatch(dir);
        batch.Add(a.Buildings.Ruins.CaptureSave(dir));
        Assert.True(SaveWriter.Run(batch).Ok, "written");
        var back = new RuinStore();
        back.Load(dir);
        var r = back.All.Single();
        Assert.True(r.Of.Ore == VeinKind.Iron && r.Of.OreShare == 0.4 && r.Of.Rotation == 1 && r.Of.X == 12, "round trip with the mine's vein");
        Assert.True(new RuinStore().CaptureSave(dir) == null, "a world without ruins writes no file");
        Assert.True(back.Add(new Ruin { Of = r.Of.Clone() }).Id > r.Id, "ids go on");
        // A client: snapshot, then events.
        var mirror = new ClientMirror(new WorldChanges(5), new PileStore(), new Inventory(24), Me, _ => { });
        mirror.ApplySnapshot(a.JoinSnapshot(Me));
        Assert.Equal(1, mirror.Buildings.Ruins.All.Count, "snapshot");
        long id = mirror.Buildings.Ruins.All.Single().Id;
        mirror.Deliver(new RuinEvent(id, null));
        Assert.Equal(0, mirror.Buildings.Ruins.All.Count, "gone event");
        mirror.Deliver(s.Events.OfType<RuinEvent>().First(e => e.Ruin != null));
        Assert.Equal(1, mirror.Buildings.Ruins.All.Count, "ruin event");
    }

    static void Raiders()
    {
        var (a, _, _) = Village();
        var first = House(a, 16, 0);
        House(a, 24, 0);
        a.Handle(Me, new DebugRaidCommand(34, 2, 5));
        foreach (var u in a.Units.All.Where(CombatRules.IsHostile)) u.Source += 10000; // a long raid
        Run(a, 400, () => a.Buildings.Ruins.All.Count >= 2);
        Assert.True(a.Buildings.Ruins.All.Count >= 2, $"both houses burnt down ({a.Buildings.Ruins.All.Count}, first {DefenseRules.Health(first):0})");
        Run(a, 120);
        Assert.True(a.Buildings.All.Any(b => b.Def == VillageRules.TownCenter), "the town centre stands");
    }
}
