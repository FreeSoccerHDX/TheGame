using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>Cellars (level −1): the cellar entrance digs a room; buildings on −1 only inside it, walking down, save.</summary>
public static class CellarTests
{
    const int Me = NetConst.HostNetId;
    const string Chest = "building.chest", Cellar = "building.cellar";

    public static void Register(Action<string, Action> add)
    {
        add("cellar: data, room cells, placement on −1 only inside a cellar room, overlap", Placement);
        add("cellar: walking down the cellar stairs reaches the room floor on −1, walls block", Walking);
        add("cellar: save/load keeps the cellar and buildings on −1", SaveRoundtrip);
    }

    static float Ground(double x, double z) => 2f;

    sealed class Sink : IEventSink
    {
        public readonly List<string> Notices = new();
        public void Send(int netId, GameEvent e)
        {
            if (e is NoticeEvent n) Notices.Add(n.Text);
        }
        public void Broadcast(GameEvent e) => Send(0, e);
    }

    static (GameAuthority A, Sink S, Inventory Inv) Setup()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var sink = new Sink();
        var a = new GameAuthority(new WorldChanges(7) { Now = 100 }, new PileStore(), null) { Sink = sink, GroundAt = Ground };
        var inv = new Inventory(24);
        inv.Add("item.planks", 60);
        inv.Add("item.stone", 20);
        inv.Add("item.sticks", 10);
        a.AddPlayer(Me, inv, 10, 10);
        return (a, sink, inv);
    }

    static Building Place(GameAuthority a, string def, int x, int z, int level, int rot = 0)
    {
        int before = a.Buildings.All.Count;
        a.Handle(Me, new PlaceBuildingCommand(def, x, z, rot, level));
        return a.Buildings.All.Count > before ? a.Buildings.All.OrderBy(b => b.Id).Last() : null;
    }

    static void Placement()
    {
        var (a, s, inv) = Setup();
        var def = BuildingDatabase.Get(Cellar);
        Assert.True(def != null && CellarRules.IsCellar(def) && def.ConnectsTo == -1, "cellar defined as connector to −1");
        Assert.True(def.Levels.SequenceEqual(new[] { 0 }), "cellar entrance on level 0");
        Assert.Equal(new Footprint(11, 7, 4, 7), CellarRules.Room(Footprint.Of(def, 12, 10, 0), 0), "room rotation 0 (front −Z)");
        Assert.Equal(new Footprint(11, 9, 7, 4), CellarRules.Room(Footprint.Of(def, 12, 10, 1), 1), "room rotation 1 (front +X)");

        Assert.True(Place(a, Chest, 11, 8, -1) == null && s.Notices.Last() == LevelRules.TextNoCellar, "chest on −1 without cellar refused");
        Assert.True(Place(a, Cellar, 12, 10, -1) == null && s.Notices.Last() == LevelRules.TextWrongLevel, "cellar entrance not on −1");
        var cellar = Place(a, Cellar, 12, 10, 0);
        Assert.True(cellar != null, "cellar placed: " + s.Notices.LastOrDefault());
        Assert.Equal(14, inv.Count("item.stone"), "stone cost");
        var chest = Place(a, Chest, 11, 8, -1);
        Assert.True(chest != null && chest.Level == -1, "chest on −1 inside the room: " + s.Notices.LastOrDefault());
        Assert.True(Place(a, Chest, 16, 8, -1) == null && s.Notices.Last() == LevelRules.TextNoCellar, "chest on −1 outside the room refused");
        Assert.True(Place(a, "building.workbench", 14, 8, -1) == null && s.Notices.Last() == LevelRules.TextNoCellar, "bench half outside the room refused");
        Assert.True(Place(a, Chest, 11, 8, -1) == null && s.Notices.Last() == BuildRules.TextNoRoom, "second chest at the same cell refused");
        Assert.True(Place(a, Chest, 12, 11, -1) == null && s.Notices.Last() == BuildRules.TextNoRoom, "chest on the cellar stairs refused");
        Assert.True(Place(a, Chest, 11, 8, 0) != null, "chest on the ground above the cellar room is fine");
        Assert.True(Place(a, Cellar, 15, 9, 0) == null && s.Notices.Last() == CellarRules.TextRoomOverlap, "overlapping cellar room refused: " + s.Notices.LastOrDefault());
        Assert.True(Place(a, "building.workbench", 13, 7, -1) != null, "workbench in the front part of the room: " + s.Notices.LastOrDefault());
        a.Handle(Me, new RemoveBuildingCommand(cellar.Id));
        Assert.True(a.Buildings.Get(cellar.Id) != null && s.Notices.Last() == CellarRules.TextNotEmpty, "cellar with buildings inside is not removed");
        a.Handle(Me, new RemoveBuildingCommand(chest.Id));
        a.Handle(Me, new RemoveBuildingCommand(a.Buildings.All.Single(b => b.Def == "building.workbench").Id));
        a.Handle(Me, new RemoveBuildingCommand(cellar.Id));
        Assert.True(a.Buildings.Get(cellar.Id) == null, "empty cellar removed: " + s.Notices.LastOrDefault());
    }

    static void Walking()
    {
        var (a, s, _) = Setup();
        Assert.True(Place(a, Cellar, 12, 10, 0) != null, "cellar " + s.Notices.LastOrDefault());
        var store = a.Buildings;
        float floor = 2f - LevelRules.Height;
        double x = 12.5, z = 13.6;
        float h = Ground(x, z);
        int level = 0;
        while (z > 7.3)
        {
            var st = LevelRules.StepTo(store, Ground, h, x, z - 0.05);
            Assert.True(st != null, $"step at z {z:0.00} (h {h:0.00})");
            z -= 0.05;
            h = st.Value.Height;
            level = st.Value.Level;
        }
        Assert.Equal(-1, level, "level −1 at the bottom");
        Assert.Near(floor, h, 1e-3, "on the room floor");
        Assert.True(LevelRules.StepTo(store, Ground, h, 10.8, 8) == null, "west wall blocks");
        Assert.True(LevelRules.StepTo(store, Ground, h, 12.5, 6.8) == null, "north wall blocks");
        Assert.True(LevelRules.StepTo(store, Ground, h, 14.5, 8)?.Level == -1, "room floor east");
        // And back up.
        while (z < 13.6)
        {
            var st = LevelRules.StepTo(store, Ground, h, x, z + 0.05);
            Assert.True(st != null, $"up at z {z:0.00}");
            z += 0.05;
            h = st.Value.Height;
            level = st.Value.Level;
        }
        Assert.True(level == 0 && Math.Abs(h - 2f) < 1e-3, $"back on the ground (level {level}, h {h:0.00}, z {z:0.00})");
    }

    static void SaveRoundtrip()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        string folder = Program.NewTempFolder("cellar");
        var store = new BuildingStore();
        store.Add(new Building { Def = Cellar, X = 12, Z = 10 });
        store.Add(new Building { Def = Chest, X = 11, Z = 8, Level = -1, Storage = new List<SlotData>() });
        store.Save(folder);
        Assert.True(store.LastError == null, "saved: " + store.LastError);
        var back = new BuildingStore();
        back.Load(folder);
        Assert.True(back.All.OrderBy(b => b.Id).Select(b => (b.Def, b.Level)).SequenceEqual(new[] { (Cellar, 0), (Chest, -1) }), "cellar and chest on −1 kept");
        Assert.True(CellarRules.Covers(back, new Footprint(11, 8, 1, 1)), "room restored");
        Assert.Equal(null, LevelRules.Problem(BuildingDatabase.Get(Chest), 14, 12, 0, -1, back), "placement on −1 in the loaded room");
    }
}
