using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.15 toolmaking: workers make their own tools (wood on the spot, stone at the Werkzeugmacher), the rake slot of field workers.</summary>
public static class ToolMakingTests
{
    const int Me = NetConst.HostNetId;
    const int Team = 1;
    const string Axe = "item.stone_axe";
    const string WoodAxe = "item.wood_axe";
    const string FlintAxe = "item.flint_axe";
    const string Rake = "item.stone_rake";
    const string WoodRake = "item.wood_rake";

    public static void Register(Action<string, Action> add)
    {
        add("toolmaking: data (wooden tools, rakes, worker costs, the Werkzeugmacher in the first age)", Data);
        add("toolmaking: three tool slots (rake) survive JSON; 0.14 data gets the basic rake; trip state is synced", SlotData);
        add("toolmaking: no stone or no Werkzeugmacher: the worker carves a wooden axe at the stockpile", WoodenOnTheSpot);
        add("toolmaking: stone and a Werkzeugmacher: material from the stockpile, carried to the workshop, stone axe made there", StoneAtWorkshop);
        add("toolmaking: a ready tool in the stockpile comes first; nothing there: bare hands, no trip", ReadyFirstAndBareHands);
        add("toolmaking: a new order on the way gives the material back", ResetRefunds);
        add("toolmaking: field workers wear their rake, work slower without one and make a new one", FieldRake);
        add("toolmaking: panel texts and slot captions", Texts);
    }

    // ---------------------------------------------------------------- fixtures

    sealed class FakeNodes : INodeLookup
    {
        public readonly Dictionary<ResourceId, NodeFacts> Map = new();
        public bool TryGet(ResourceId id, out NodeFacts facts) => Map.TryGetValue(id, out facts);
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) =>
            Map.Where(kv => Math.Sqrt((kv.Value.X - x) * (kv.Value.X - x) + (kv.Value.Z - z) * (kv.Value.Z - z)) <= radius + kv.Value.ReachRadius)
               .Select(kv => (kv.Key, kv.Value)).ToList();
    }

    sealed class CaptureSink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    sealed class World
    {
        public WorldChanges Changes;
        public FakeNodes Nodes;
        public GameAuthority A;
        public CaptureSink Sink;
        public Building Chest;
        public ResourceId Tree;
    }

    /// <summary>A tree at x = 8, a chest as the drop-off at x = -3 (deposits vanish, the stockpile only changes by hand).</summary>
    static World Setup()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var w = new World { Changes = new WorldChanges(4243) { Now = 1000 }, Nodes = new FakeNodes(), Sink = new CaptureSink() };
        w.A = new GameAuthority(w.Changes, new PileStore(), w.Nodes) { Sink = w.Sink, Events = new EventBus() };
        w.A.AddPlayer(Me, new Inventory(8), 0, 0);
        w.Tree = new ResourceId(ResourceKind.Tree, 2, 0);
        w.Nodes.Map[w.Tree] = new NodeFacts(ResourceDatabase.Get(ResourceDatabase.BroadleafTree), 8, 0, 1f, 400, 0f, 0.3f);
        w.Chest = w.A.Buildings.Add(new Building { Def = "building.chest", X = -3, Z = 0 });
        var chest = w.Chest;
        w.A.DropOffOverride = b => b.Id == chest.Id;
        w.A.DepositOverride = (team, item, count) => count;
        return w;
    }

    static Building AddWorkshop(World w, int x, int z) => w.A.Buildings.Add(new Building { Def = ToolMakingRules.Toolmaker, X = x, Z = z, Team = Team });

    /// <summary>A worker at the tree whose stone axe has <paramref name="left"/> strikes left, ordered to chop.</summary>
    static Unit Chopper(World w, int left = 2)
    {
        long id = w.A.SpawnWorker(Team, 6, 1);
        var u = w.A.Units.Get(id);
        u.SetTool(0, Axe, ToolWear.Max(Axe) - left);
        w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { id }, UnitOrder.Gather, 8, 0, w.Tree));
        return u;
    }

    static void Run(World w, double seconds, Func<bool> until = null, double dt = 0.05)
    {
        for (double t = 0; t < seconds; t += dt)
        {
            w.Changes.Now += dt;
            w.A.Tick(dt);
            if (until != null && until()) return;
        }
    }

    // ---------------------------------------------------------------- tests

    static void Data()
    {
        foreach (var id in new[] { WoodAxe, "item.wood_pickaxe", WoodRake, Rake })
        {
            var d = ItemDatabase.Get(id);
            Assert.True(d != null && d.IsTool && d.Wears && d.StackSize == 1 && ToolMakingRules.Makeable(d), $"{id}: a makeable tool that wears");
        }
        Assert.True(ItemDatabase.Get(WoodAxe).ToolPower < ItemDatabase.Get(Axe).ToolPower && ItemDatabase.Get(WoodAxe).Durability < ItemDatabase.Get(Axe).Durability, "wood is weaker than stone");
        Assert.True(ItemDatabase.Get(WoodAxe).WorkerStation == null && ItemDatabase.Get(WoodRake).WorkerStation == null, "wooden tools are made on the spot");
        Assert.True(new[] { Axe, "item.stone_pickaxe", Rake }.All(i => ItemDatabase.Get(i).WorkerStation == ToolMakingRules.Toolmaker), "stone tools at the Werkzeugmacher");
        Assert.True(ItemDatabase.Get(Rake).ToolClass == ToolMakingRules.Rake && ItemDatabase.Get(WoodRake).ToolClass == ToolMakingRules.Rake, "rakes have the rake class");
        Assert.False(ToolMakingRules.Makeable(ItemDatabase.Get(FlintAxe)), "flint tools are not made by workers");
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var ws = BuildingDatabase.Get(ToolMakingRules.Toolmaker);
        Assert.True(ws != null && ws.Category == "Produktion" /* 0.39 */ && string.IsNullOrEmpty(ws.Age) && ws.Cost.Sum(c => c.Amount) <= 30 && VillageRules.BuildSeconds(ws) > 0, "Werkzeugmacher: a cheap village building of the first age");
        Assert.True(File.Exists(Path.Combine(Program.DataFolder, "..", "assets", "icons", ws.Icon)), "its icon exists");
        Assert.Equal("Arbeiter fertigen: 2 Holz, 3 Stein (beim Werkzeugmacher)", ToolMakingRules.TooltipText(ItemDatabase.Get(Axe)), "tooltip line");
        Assert.True(ToolMakingRules.TooltipText(ItemDatabase.Get(WoodAxe)).Contains("am Lager geschnitzt"), "tooltip: carved");
    }

    static void SlotData()
    {
        var u = new Unit();
        Assert.True(u.Tool2 == Rake && UnitRules.ToolSlots == 3 && UnitRules.ToolSlotClass(2) == ToolMakingRules.Rake, "a new worker has the stone rake in slot 2");
        Assert.True(u.ToolsData == null, "the basic kit is left out");
        u.SetTool(2, WoodRake, 7);
        u.Fetching = true;
        u.Making = Axe;
        u.MakeStage = ToolMakingRules.StageStation;
        string json = JsonSerializer.Serialize(u, GameJson.Write);
        var back = JsonSerializer.Deserialize<Unit>(json, GameJson.Read);
        Assert.True(back.Tool2 == WoodRake && back.Wear2 == 7 && back.Tool0 == UnitRules.DefaultAxe, $"rake slot round trip ({json})");
        Assert.True(back.Fetching && back.Making == Axe && back.MakeStage == ToolMakingRules.StageStation, "trip state round trip");
        var copy = new Unit();
        copy.CopyFrom(back);
        Assert.True(copy.Tool2 == WoodRake && copy.Making == Axe && copy.MakeStage == ToolMakingRules.StageStation, "CopyFrom takes rake and trip");
        var old = JsonSerializer.Deserialize<Unit>("{\"id\":3,\"tools\":\"item.flint_axe:5,:0\"}", GameJson.Read);
        Assert.True(old.Tool0 == FlintAxe && old.Wear0 == 5 && old.Tool1 == null && old.Tool2 == Rake && old.Wear2 == 0, "0.14 two-slot data: the basic rake");
        var none = JsonSerializer.Deserialize<Unit>("{\"id\":4}", GameJson.Read);
        Assert.True(none.Tool2 == Rake && none.Making == null && none.MakeStage == 0, "older units: rake, no trip");
        Assert.False(JsonSerializer.Serialize(new Unit(), GameJson.Write).Contains("making"), "no trip: not written");
    }

    static void WoodenOnTheSpot()
    {
        foreach (bool withStoneNoWorkshop in new[] { false, true })
        {
            var w = Setup();
            w.A.Village.Add(Team, "item.wood", 10);
            if (withStoneNoWorkshop) w.A.Village.Add(Team, "item.stone", 10);
            var u = Chopper(w);
            string made = null, material = null;
            bool sawCraft = false, sawStation = false;
            double craftX = double.NaN;
            w.A.UnitToolMade += (_, item) => made = item;
            w.A.UnitToolMaterialTaken += (_, item) => material = item;
            Run(w, 90, () =>
            {
                if (u.Making != null && u.MakeStage == ToolMakingRules.StageCraft && !sawCraft)
                {
                    sawCraft = true;
                    craftX = u.X;
                }
                sawStation |= u.MakeStage == ToolMakingRules.StageStation;
                return made != null;
            });
            string tag = withStoneNoWorkshop ? " (stone, no workshop)" : "";
            Assert.Equal(WoodAxe, made, "carved a wooden axe" + tag);
            Assert.Equal(WoodAxe, material, "took the material for it" + tag);
            Assert.True(sawCraft && !sawStation, "carved without a workshop" + tag);
            Assert.True(w.Chest.GetFootprint().DistanceTo(craftX, 0) < 2.5, $"at the stockpile (x={craftX:0.0})" + tag);
            Assert.Equal(7, w.A.Village.Count(Team, "item.wood"), "3 wood used" + tag);
            Assert.Equal(withStoneNoWorkshop ? 10 : 0, w.A.Village.Count(Team, "item.stone"), "no stone used" + tag);
            Assert.True(u.Tool0 == WoodAxe && u.Wear0 == 0 && !u.Fetching && u.Making == null, "the wooden axe is in its slot" + tag);
            Run(w, 20);
            Assert.True(u.Wear0 > 0 && u.Order == UnitOrder.Gather, "chops on with it" + tag);
        }
    }

    static void StoneAtWorkshop()
    {
        var w = Setup();
        w.A.Village.Add(Team, "item.wood", 10);
        w.A.Village.Add(Team, "item.stone", 10);
        var ws = AddWorkshop(w, 2, 6);
        var u = Chopper(w);
        string made = null;
        bool sawStock = false, sawStation = false, hammer = false;
        double craftDist = double.NaN;
        w.A.UnitToolMade += (_, item) => made = item;
        Run(w, 120, () =>
        {
            sawStock |= u.Making == Axe && u.MakeStage == ToolMakingRules.StageStock;
            sawStation |= u.Making == Axe && u.MakeStage == ToolMakingRules.StageStation;
            if (u.MakeStage == ToolMakingRules.StageCraft && double.IsNaN(craftDist))
            {
                craftDist = ws.GetFootprint().DistanceTo(u.X, u.Z);
                hammer = u.Tool == "hammer" && UnitRules.JobText(u) == "Fertigt Steinaxt";
            }
            return made != null;
        });
        Assert.Equal(Axe, made, "made a stone axe");
        Assert.True(sawStock && sawStation, "fetched the material, then carried it to the workshop");
        Assert.True(craftDist <= UnitRules.BuildingReach + 0.1, $"made it at the workshop ({craftDist:0.00} m)");
        Assert.True(hammer, "hammering, panel 'Fertigt Steinaxt'");
        Assert.True(w.A.Village.Count(Team, "item.wood") == 8 && w.A.Village.Count(Team, "item.stone") == 7, "2 wood and 3 stone used");
        Assert.True(u.Tool0 == Axe && u.Wear0 == 0 && !u.Fetching, "the new stone axe is in its slot");
        Assert.True(w.Sink.Events.OfType<UnitUpsertEvent>().Any(e => e.Unit.Id == u.Id && e.Unit.Making == Axe && e.Unit.MakeStage == ToolMakingRules.StageCraft), "clients see the making");
        Assert.True(w.Sink.Events.OfType<VillageEvent>().Any(e => e.Items != null && e.Items.TryGetValue("item.stone", out int n) && n == 7), "stockpile change sent");

        // A workshop still under construction does not count: wooden axe instead.
        var w2 = Setup();
        w2.A.Village.Add(Team, "item.wood", 10);
        w2.A.Village.Add(Team, "item.stone", 10);
        var site = AddWorkshop(w2, 2, 6);
        site.Construction = 0f;
        var u2 = Chopper(w2);
        string made2 = null;
        w2.A.UnitToolMade += (_, item) => made2 = item;
        Run(w2, 90, () => made2 != null);
        Assert.Equal(WoodAxe, made2, "unfinished workshop: wooden axe");
    }

    static void ReadyFirstAndBareHands()
    {
        var w = Setup();
        w.A.Village.Add(Team, "item.wood", 10);
        w.A.Village.Add(Team, "item.stone", 10);
        w.A.Village.Add(Team, FlintAxe, 1);
        AddWorkshop(w, 2, 6);
        var u = Chopper(w);
        string made = null;
        w.A.UnitToolMade += (_, item) => made = item;
        Run(w, 60, () => u.Tool0 == FlintAxe);
        Assert.True(u.Tool0 == FlintAxe && made == null, "took the ready flint axe");
        Assert.True(w.A.Village.Count(Team, "item.wood") == 10 && w.A.Village.Count(Team, "item.stone") == 10, "no material used");

        var w2 = Setup();
        var u2 = Chopper(w2);
        bool fetching = false;
        Run(w2, 40, () =>
        {
            fetching |= u2.Fetching;
            return false;
        });
        Assert.True(u2.Tool0 == null && !fetching && u2.Order == UnitOrder.Gather, "nothing in the stockpile: chops on with bare hands");
        Assert.True(UnitRules.JobText(u2).Contains("ohne Axt") || u2.Delivering, $"panel: {UnitRules.JobText(u2)}");
        // Wood arrives: the next check (every ToolCheckSeconds) makes a wooden axe.
        w2.A.Village.Add(Team, "item.wood", 5);
        Run(w2, 60, () => u2.Tool0 != null);
        Assert.Equal(WoodAxe, u2.Tool0, "wood arrived: a wooden axe");
    }

    static void ResetRefunds()
    {
        var w = Setup();
        w.A.Village.Add(Team, "item.wood", 10);
        w.A.Village.Add(Team, "item.stone", 10);
        AddWorkshop(w, 2, 30); // far: the worker is on the way for a while
        var u = Chopper(w);
        Run(w, 90, () => u.MakeStage == ToolMakingRules.StageStation);
        Assert.True(u.MakeStage == ToolMakingRules.StageStation && w.A.Village.Count(Team, "item.stone") == 7, "on the way with the material");
        w.A.OrderUnits(Me, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Move, 0, 3));
        Assert.True(!u.Fetching && u.Making == null && u.MakeStage == 0, "trip ended");
        Assert.True(w.A.Village.Count(Team, "item.stone") == 10 && w.A.Village.Count(Team, "item.wood") == 10, "material back in the stockpile");
    }

    static void FieldRake()
    {
        // Sowing time with a stone rake vs. bare hands (nothing in the stockpile, no drop-off).
        double SowTime(bool rake)
        {
            var w = FieldSetup(dropOff: false);
            if (!rake) w.Farmer.SetTool(2, null, 0);
            double t0 = w.Changes.Now;
            Run(w.W, 120, () => w.Field.Food?.Sown > 0, 0.1);
            Assert.True(w.Field.Food?.Sown > 0, "sown " + (rake ? "with" : "without") + " rake");
            if (rake) Assert.True(w.Farmer.Wear2 >= FoodRules.FieldSpots.Length, $"the rake wore per spot ({w.Farmer.Wear2})");
            return w.Changes.Now - t0;
        }
        double with = SowTime(true), without = SowTime(false);
        Assert.True(without > with + 6, $"bare hands sow slower ({with:0.0} s vs {without:0.0} s)");

        // A farmer whose rake is gone makes a wooden one at the stockpile and goes back to the field.
        var f = FieldSetup(dropOff: true);
        f.A.Village.Add(Team, "item.wood", 5);
        f.Farmer.SetTool(2, Rake, ToolWear.Max(Rake) - 1); // one action left
        string broke = null, made = null;
        bool trip = false;
        f.A.UnitToolBroke += (_, item) => broke ??= item;
        f.A.UnitToolMade += (_, item) => made ??= item;
        Run(f.W, 200, () =>
        {
            trip |= f.Farmer.Fetching && f.Farmer.Order == UnitOrder.Work;
            return made != null;
        }, 0.1);
        Assert.Equal(Rake, broke, "the stone rake broke");
        Assert.True(trip, "went on a tool trip while employed at the field");
        Assert.Equal(WoodRake, made, "carved a wooden rake");
        Assert.True(f.Farmer.Tool2 == WoodRake && f.Farmer.Order == UnitOrder.Work && f.Farmer.Target == f.Field.Id, "back at the field with it");
        Assert.Equal(3, f.A.Village.Count(Team, "item.wood"), "2 wood used");
        int wear = f.Farmer.Wear2;
        Run(f.W, 60, null, 0.1);
        Assert.True(f.Farmer.Wear2 > wear, "works with the new rake");
    }

    sealed class FieldWorld
    {
        public World W;
        public GameAuthority A => W.A;
        public WorldChanges Changes => W.Changes;
        public Building Field;
        public Unit Farmer;
    }

    static FieldWorld FieldSetup(bool dropOff)
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var w = new World { Changes = new WorldChanges(7) { Now = 1000 }, Nodes = new FakeNodes(), Sink = new CaptureSink() };
        w.A = new GameAuthority(w.Changes, new PileStore(), w.Nodes) { Sink = w.Sink, GroundAt = (x, z) => 2f };
        w.A.AddPlayer(Me, new Inventory(24), 0, 0);
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = JobRules.MaxPriority, ["build"] = 0, ["transport"] = 0 });
        var field = w.A.Buildings.Add(new Building { Def = FoodRules.Field, X = 0, Z = 0, Team = Team });
        if (dropOff)
        {
            var chest = w.A.Buildings.Add(new Building { Def = "building.chest", X = -4, Z = -4 });
            w.A.DropOffOverride = b => b.Id == chest.Id;
        }
        else w.A.DropOffOverride = b => false;
        var f = field.GetFootprint();
        var farmer = w.A.Units.Get(w.A.SpawnWorker(Team, f.CenterX, f.Z0 - 1.0));
        return new FieldWorld { W = w, Field = field, Farmer = farmer };
    }

    static void Texts()
    {
        var u = new Unit { Order = UnitOrder.Gather, Fetching = true };
        Assert.Equal(UnitRules.TextFetching, UnitRules.JobText(u), "ready tool: 'Holt Werkzeug'");
        u.Making = Axe;
        Assert.Equal("Holt Material für Steinaxt", UnitRules.JobText(u), "stage stock");
        u.MakeStage = ToolMakingRules.StageStation;
        Assert.Equal("Bringt Material zum Werkzeugmacher", UnitRules.JobText(u), "stage station");
        u.MakeStage = ToolMakingRules.StageCraft;
        Assert.Equal("Fertigt Steinaxt", UnitRules.JobText(u), "stage craft");
        u.Making = WoodAxe;
        Assert.Equal("Schnitzt Holzaxt", UnitRules.JobText(u), "carving");
        u.SetTool(0, null, 0);
        Assert.Equal("Axt: in Arbeit", $"{UnitRules.GameToolName("axe")}: {ToolMakingRules.SlotTripCaption(u, 0)}", "slot caption while making");
        Assert.True(ToolMakingRules.SlotTripCaption(u, 1) == null, "other slots: no trip caption");
        var farmer = new Unit { Order = UnitOrder.Work, Want = FieldCareRules.Water };
        farmer.SetTool(2, null, 0);
        Assert.True(UnitRules.JobText(farmer).EndsWith("ohne Harke (langsam)"), $"field care without rake: {UnitRules.JobText(farmer)}");
    }
}
