using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.47 (package A) "Vogelschau" (src/Game/WideCamera47.cs): the free camera over the clan's land.</summary>
public static class WideCamera47Tests
{
    const int Me = NetConst.HostNetId;
    const int Other = 2;

    public static void Register(Action<string, Action> add)
    {
        add("widecam 0.47: the area is the hero circle plus 150 m around own buildings; outside goes to the nearest border", ClampRule);
        add("widecam 0.47: anchors are the own team's buildings only, the client's border lies inside the server's", Anchors);
        add("widecam 0.47: research Vogelschau in the Gildenzeit (Dorfzentrum) with its effect line", TechData);
        add("widecam 0.47: a far own building takes the camera point; a foreign clan's camera there is pulled back and gets nothing", ForeignClan);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) => Array.Empty<(ResourceId, NodeFacts)>();
    }

    sealed class CaptureSink : IEventSink
    {
        public readonly List<(int To, GameEvent E)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((-1, e));
    }

    static void ClampRule()
    {
        var land = new List<WideCameraRules.Anchor> { new(1000, -5, 1010, 5) };
        // Near the hero and near the building: as it is.
        Assert.True(WideCameraRules.Clamp(100, 50, 0, 0, 190, land) is { Inside: true, X: 100, Z: 50 }, "hero circle");
        Assert.True(WideCameraRules.Clamp(1150, 0, 0, 0, 190, land) is { Inside: true, X: 1150 }, "150 m beside the building");
        Assert.True(WideCameraRules.Clamp(1005, 140, 0, 0, 190, land).Inside, "150 m above the footprint's edge");
        // Between both: to the nearer border.
        var mid = WideCameraRules.Clamp(400, 0, 0, 0, 190, land);
        Assert.True(!mid.Inside && Math.Abs(mid.X - 190) < 1e-9 && Math.Abs(mid.Z) < 1e-9, $"400 m: on the hero circle ({mid.X:0.0}, {mid.Z:0.0})");
        var near = WideCameraRules.Clamp(800, 0, 0, 0, 190, land);
        Assert.True(!near.Inside && Math.Abs(near.X - 850) < 1e-9, $"800 m: on the building's border ({near.X:0.0})");
        var corner = WideCameraRules.Clamp(1200, 200, 0, 0, 190, land);
        double cd = Math.Sqrt((corner.X - 1010) * (corner.X - 1010) + (corner.Z - 5) * (corner.Z - 5));
        Assert.True(!corner.Inside && Math.Abs(cd - 150) < 1e-6, $"beyond a corner: 150 m from the corner ({cd:0.00})");
        // Without anchors it is the old hero circle.
        var old = WideCameraRules.Clamp(1000, 0, 0, 0, 190, null);
        Assert.True(!old.Inside && Math.Abs(old.X - 190) < 1e-9, "no research: hero circle");
        Assert.True(WideCameraRules.Clamp(double.NaN, 0, 7, 8, 190, land) is { Inside: false, X: 7, Z: 8 }, "NaN: the hero");
        // Holding a direction along the border slides: every clamped point is inside (on the border).
        double x = 0, z = 0;
        for (int i = 0; i < 400; i++)
        {
            (x, z, _) = WideCameraRules.Clamp(x + 4, z + 1.5, 0, 0, 190, land);
            Assert.True(WideCameraRules.Inside(x, z, 0, 0, 190.001, land, 150.001), $"step {i}: inside ({x:0.0}, {z:0.0})");
        }
        // 600 buildings: one clamp stays cheap (no allocation, a few microseconds).
        var many = new List<WideCameraRules.Anchor>();
        for (int i = 0; i < 600; i++) many.Add(new(3000 + i % 30 * 20, i / 30 * 20, 3008 + i % 30 * 20, i / 30 * 20 + 8));
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) WideCameraRules.Clamp(1500 + i, 300, 0, 0, 190, many);
        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before, "no allocation per clamp");
    }

    static void Anchors()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var list = new List<WideCameraRules.Anchor>();
        var own = new Building { Def = "building.chest", X = 500, Z = 40, Team = 3 };
        var foreign = new Building { Def = "building.chest", X = 900, Z = 40, Team = 4 };
        WideCameraRules.CollectAnchors(new[] { own, foreign, null }, 3, list);
        Assert.Equal(1, list.Count, "only the own team's building");
        var f = own.GetFootprint();
        Assert.True(list[0].X0 == f.X0 && list[0].X1 == f.X1 && list[0].Z1 == f.Z1, "the footprint");
        Assert.True(WideCameraRules.TerritoryRadius < CameraFocusRules.OwnBuildingRadius - 5, "the server accepts every point the client allows");
        WideCameraRules.CollectAnchors(null, 3, list);
        Assert.Equal(0, list.Count, "cleared");
    }

    static void TechData()
    {
        static string Data(string file) => File.ReadAllText(Path.Combine(Program.DataFolder, file));
        ItemDatabase.LoadFromJson(Data("items.json"));
        BuildingDatabase.LoadFromJson(Data("buildings.json"));
        EnemyDatabase.LoadFromJson(Data("enemies.json"));
        TechDatabase.LoadAgesFromJson(Data("ages.json"));
        TechDatabase.LoadTechsFromJson(Data("techs.json"));
        var t = TechDatabase.Get(WideCameraRules.Tech);
        Assert.True(t != null && t.Age == "age.guild", $"in the Gildenzeit ({t?.Age})");
        Assert.True(string.IsNullOrEmpty(t.Building) || t.Building == "building.town_center", $"Dorfzentrum ({t.Building})");
        Assert.True(TechRules.EffectLines(t).Contains(WideCameraRules.TextPerk), "effect line on the card");
        var team = new TechTeamData();
        Assert.False(WideCameraRules.Has(team), "not researched");
        team.Researched.Add(WideCameraRules.Tech);
        Assert.True(WideCameraRules.Has(team) && !WideCameraRules.Has(null), "researched");
    }

    static void ForeignClan()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var c = new WorldChanges(4747) { Now = 100 };
        var s = new CaptureSink();
        var a = new GameAuthority(c, new PileStore(), new NoNodes()) { Sink = s, Events = new EventBus(), GroundAt = (x, z) => 2f };
        a.AddPlayer(Me, new Inventory(24), 0, 0);
        a.AddPlayer(Other, new Inventory(24), 60, 0);
        a.SetPlayerId(Me, "me");
        a.SetPlayerId(Other, "other");
        a.Handle(Other, new DiplomacyCommand("found", Name: "Fremdbund"));
        int mine = a.TeamOf(Me), theirs = a.TeamOf(Other);
        Assert.True(mine != theirs, $"two clans ({mine}, {theirs})");
        // The own clan's far quarter: a building 900 m away with workers walking there.
        a.Buildings.Add(new Building { Def = "building.chest", X = 900, Z = 0, Team = mine });
        long w = a.SpawnWorker(mine, 960, 10);
        a.OrderUnits(Me, new UnitOrderCommand(new List<long> { w }, UnitOrder.Move, 940, 30));

        static List<long> PoseIds(CaptureSink s, int to) =>
            s.Events.Where(e => e.To == to && e.E is UnitPosesEvent).SelectMany(e => UnitPoseCodec.Decode(((UnitPosesEvent)e.E).Data)).Select(p => p.Id).ToList();
        static void Run(GameAuthority a, WorldChanges c, double seconds)
        {
            for (double t = 0; t < seconds; t += 0.05)
            {
                c.Now += 0.05;
                a.Tick(0.05);
            }
        }

        // The own camera 140 m beyond the building (inside the land): accepted, the worker runs exactly.
        a.Handle(Me, new CameraFocusCommand(1040, 0));
        Run(a, c, 1.0);
        Assert.True(a.CameraAnchorOf(Me) == CameraFocusRules.Anchor.Building, $"own land: accepted ({a.CameraAnchorOf(Me)})");
        Assert.False(a.IsUnitCoarse(w), "the worker there runs the exact simulation");

        // The foreign clan's camera at the same place: pulled back, none of its units or poses arrive.
        a.Handle(Other, new CameraFocusCommand(1040, 0));
        s.Events.Clear();
        Run(a, c, 2.0);
        Assert.True(a.CameraAnchorOf(Other) == CameraFocusRules.Anchor.Clamped, $"foreign land: clamped ({a.CameraAnchorOf(Other)})");
        Assert.True(a.TryGetCameraPoint(Other, out double ox, out _) && ox < 60 + CameraFocusRules.MaxFromHero + 0.01, $"on its hero circle ({ox:0.0})");
        Assert.False(PoseIds(s, Other).Contains(w) || s.Events.Any(e => e.To == Other && e.E is UnitUpsertEvent uu && uu.Unit.Id == w),
            "the foreign clan gets nothing of the place");
    }
}
