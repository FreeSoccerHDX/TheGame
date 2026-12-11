using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>Levels 0 / +1 (stage 11): data, placement per level, stairs, walking surfaces, save and sync.</summary>
public static class LevelTests
{
    const int Me = NetConst.HostNetId;
    const string Chest = "building.chest", Platform = "building.platform", Stairs = "building.stairs";

    public static void Register(Action<string, Action> add)
    {
        add("levels: data loads platform, stairs and the level range", LoadsData);
        add("levels: buildings on +1 need platforms, range and allowed levels are checked", PlacementNeedsPlatform);
        add("levels: overlap counts per level (chest above chest)", OverlapPerLevel);
        add("levels: stairs need a landing; walking up the stairs reaches the platform, edges block", StairsConnectivity);
        add("levels: save/load keeps Level, old files without it load as 0, net messages carry it", SaveAndSync);
        add("levels: old saves with a cellar load (entrance dropped, level −1 comes up to 0)", OldCellarSave);
        add("build menu: every building has a category tab", Categories);
    }

    static float Ground(double x, double z) => x >= 100 ? -2f : 2f;

    static (GameAuthority Authority, List<string> Notices, Inventory Inv) Setup()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var notices = new List<string>();
        var sink = new NoticeSink(notices);
        var authority = new GameAuthority(new WorldChanges(7) { Now = 100 }, new PileStore(), null) { Sink = sink, GroundAt = Ground };
        var inv = new Inventory(24);
        inv.Add("item.planks", 60);
        inv.Add("item.wood", 20);
        authority.AddPlayer(Me, inv, 10, 10);
        return (authority, notices, inv);
    }

    sealed class NoticeSink : IEventSink
    {
        readonly List<string> _notices;
        public NoticeSink(List<string> notices) => _notices = notices;
        public void Send(int netId, GameEvent e)
        {
            if (e is NoticeEvent n) _notices.Add(n.Text);
        }
        public void Broadcast(GameEvent e) => Send(0, e);
    }

    static Building Place(GameAuthority a, string def, int x, int z, int level, int rot = 0)
    {
        int before = a.Buildings.All.Count;
        a.Handle(Me, new PlaceBuildingCommand(def, x, z, rot, level));
        return a.Buildings.All.Count > before ? a.Buildings.All.OrderBy(b => b.Id).Last() : null;
    }

    static void LoadsData()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        Assert.Equal(0, BuildingDatabase.Warnings.Count, "warnings: " + string.Join("; ", BuildingDatabase.Warnings));
        var platform = BuildingDatabase.Get(Platform);
        var stairs = BuildingDatabase.Get(Stairs);
        Assert.True(platform != null && stairs != null, "platform and stairs defined");
        Assert.Equal(LevelRules.RolePlatform, platform.Role, "platform role");
        Assert.True(platform.Levels.SequenceEqual(new[] { 1 }), "platform on level +1");
        Assert.Equal(LevelRules.RoleConnector, stairs.Role, "stairs role");
        Assert.Equal(1, stairs.ConnectsTo, "stairs lead to +1");
        Assert.True(BuildingDatabase.Get(Chest).Levels == null, "chest on every level");
        Assert.Equal((0, 1), (LevelRules.Min, LevelRules.Max), "range from data (no cellar level)");
        Assert.True(BuildingDatabase.Get("building.cellar") == null, "cellar removed");
        Assert.Near(2.6, LevelRules.Height, 1e-6, "level height from data");
        Assert.True(LevelRules.AllowedLevels(BuildingDatabase.Get(Chest)).SequenceEqual(new[] { 0, 1 }), "chest levels");
        Assert.Equal(1, LevelRules.DefaultLevel(platform, 0), "platform default level");
        Assert.Equal(1, LevelRules.DefaultLevel(BuildingDatabase.Get(Chest), 1), "chest follows the player's level");
        try
        {
            BuildingDatabase.LoadFromJson("""{"buildings": [{"id": "building.x", "name": "X", "role": "tower"}], "levels": {"min": -2, "max": 3, "height": 3}}""");
            Assert.Equal((-2, 3), (LevelRules.Min, LevelRules.Max), "custom range");
            Assert.Near(3, LevelRules.Height, 1e-6, "custom height");
            Assert.True(BuildingDatabase.Get("building.x").Role == null && BuildingDatabase.Warnings.Any(w => w.Contains("tower")), "unknown role warned and dropped");
            BuildingDatabase.LoadFromJson("""{"buildings": []}""");
            Assert.Equal((0, 1), (LevelRules.Min, LevelRules.Max), "defaults without levels");
        }
        finally
        {
            BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        }
    }

    static void PlacementNeedsPlatform()
    {
        var (a, notices, inv) = Setup();
        Assert.True(Place(a, Chest, 12, 10, 1) == null && notices.Last() == LevelRules.TextNoSupport, "chest on +1 without platform refused: " + notices.LastOrDefault());
        Assert.True(Place(a, Platform, 12, 10, 0) == null && notices.Last() == LevelRules.TextWrongLevel, "platform on level 0 refused");
        int planks = inv.Count("item.planks");
        var platform = Place(a, Platform, 12, 10, 1);
        Assert.True(platform != null && platform.Level == 1, "platform on +1 placed");
        Assert.Equal(planks - 4, inv.Count("item.planks"), "platform cost");
        var chest = Place(a, Chest, 13, 11, 1);
        Assert.True(chest != null && chest.Level == 1, "chest on the platform");
        Assert.True(Place(a, "building.workbench", 13, 10, 1, 1) == null && notices.Last() == BuildRules.TextNoRoom, "bench overlapping the chest refused");
        Assert.True(Place(a, "building.workbench", 13, 10, 1) == null && notices.Last() == LevelRules.TextNoSupport, "bench half off the platform refused");
        Assert.True(Place(a, Chest, 12, 10, 2) == null && notices.Last() == LevelRules.TextNoLevel, "level +2 outside the range");
        Assert.True(Place(a, Chest, 12, 10, -1) == null && notices.Last() == LevelRules.TextNoLevel, "level −1 does not exist");
        // Over water: a chest on a platform needs no ground check, but the platform itself does.
        Assert.Equal(BuildRules.TextWater, GameAuthority.PlacementProblem(BuildingDatabase.Get(Platform), 110, 10, 0, Ground, null, null, a.Buildings, null, 1), "platform over water");
    }

    static void OverlapPerLevel()
    {
        var (a, notices, _) = Setup();
        Assert.True(Place(a, Platform, 12, 10, 1) != null, "platform");
        var below = Place(a, Chest, 12, 10, 0);
        Assert.True(below != null, "chest on the ground under the platform: " + notices.LastOrDefault());
        var above = Place(a, Chest, 12, 10, 1);
        Assert.True(above != null, "chest on +1 right above it: " + notices.LastOrDefault());
        Assert.True(Place(a, Chest, 12, 10, 1) == null && notices.Last() == BuildRules.TextNoRoom, "second chest on +1 at the same cell refused");
        Assert.True(Place(a, Chest, 12, 10, 0) == null && notices.Last() == BuildRules.TextNoRoom, "second chest on 0 refused");
        Assert.True(Place(a, Platform, 13, 11, 1) == null && notices.Last() == BuildRules.TextNoRoom, "overlapping platform refused");
        Assert.True(Place(a, Platform, 14, 10, 1) != null, "neighbouring platform fine");
    }

    static void StairsConnectivity()
    {
        var (a, notices, _) = Setup();
        Assert.True(Place(a, Platform, 12, 10, 1) != null, "platform [12,14)×[10,12)");
        Assert.True(Place(a, Stairs, 16, 12, 0) == null && notices.Last() == LevelRules.TextNoLanding, "stairs without a landing refused");
        Assert.True(Place(a, Stairs, 12, 12, 1) == null && notices.Last() == LevelRules.TextWrongLevel, "stairs only on level 0");
        var stairs = Place(a, Stairs, 12, 12, 0);
        Assert.True(stairs != null, "stairs south of the platform, rising north: " + notices.LastOrDefault());
        Assert.True(Place(a, Chest, 12, 13, 0) == null && notices.Last() == BuildRules.TextNoRoom, "chest on the stairs refused");
        Assert.True(Place(a, Platform, 12, 13, 1) == null && notices.Last() == BuildRules.TextNoRoom, "platform over the stairs refused");
        // Rotation 3 (front towards −X): stairs east of the platform.
        Assert.True(Place(a, Stairs, 14, 10, 0, 3) != null, "stairs east, rotation 3: " + notices.LastOrDefault());

        var store = a.Buildings;
        float floor = 2f + LevelRules.Height;
        // Walk from the ground south of the stairs north onto the platform in 5 cm steps.
        double x = 12.5, z = 16.6;
        float h = Ground(x, z);
        int level = 0;
        bool sawMiddle = false;
        for (int i = 0; i < 200 && z > 10.6; i++)
        {
            z -= 0.05;
            var s = LevelRules.StepTo(store, Ground, h, x, z);
            Assert.True(s != null, $"step at z={z:0.00} h={h:0.00}");
            h = s.Value.Height;
            level = s.Value.Level;
            if (z < 14.2 && z > 13.8) sawMiddle = h > 2.8f && h < 4.0f;
        }
        Assert.True(sawMiddle, "half way up the stairs the height is in between");
        Assert.Equal(1, level, "on the platform: level +1");
        Assert.Near(floor, h, 1e-4, "on the platform floor");
        // Edges: west, north and east (east has the second stairs, at x 14..18 its low end is far below).
        Assert.True(LevelRules.StepTo(store, Ground, h, 11.8, 10.8) == null, "west edge blocks");
        Assert.True(LevelRules.StepTo(store, Ground, h, 12.5, 9.8) == null, "north edge blocks");
        Assert.True(LevelRules.StepTo(store, Ground, h, 13.5, 11.9) is { Level: 1 }, "inside stays on +1");
        // Down the east stairs: the top end matches the floor.
        var east = LevelRules.StepTo(store, Ground, h, 14.1, 10.5);
        Assert.True(east is { OnStructure: true, Level: 1 } && Math.Abs(east.Value.Height - floor) < 0.1f, "onto the east stairs at the top");
        // From the side of the stairs half way up there is no surface within a step.
        Assert.True(LevelRules.StepTo(store, Ground, 2f, 12.5, 14.0) == null, "side of high stairs blocks from the ground");
        // Under the platform on the ground: level 0, ground height.
        var under = LevelRules.StepTo(store, Ground, 2f, 13.0, 10.9);
        Assert.True(under is { Level: 0, OnStructure: false } && Math.Abs(under.Value.Height - 2f) < 1e-4, "under the platform on the ground");
        Assert.True(LevelRules.InWalkable(store, 13, 11) && !LevelRules.InWalkable(store, 20, 20), "walkable zone");
    }

    static void SaveAndSync()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        string folder = Program.NewTempFolder("levels");
        var store = new BuildingStore();
        store.Add(new Building { Def = Platform, X = 1, Z = 1, Level = 1 });
        store.Add(new Building { Def = Chest, X = 1, Z = 1, Level = 1, Storage = new List<SlotData>() });
        store.Add(new Building { Def = Chest, X = 1, Z = 1 });
        store.Save(folder);
        Assert.True(store.LastError == null, "saved: " + store.LastError);
        var back = new BuildingStore();
        back.Load(folder);
        Assert.True(back.All.OrderBy(b => b.Id).Select(b => b.Level).SequenceEqual(new[] { 1, 1, 0 }), "levels kept");
        Assert.Equal(1, back.Get(1).Clone().Level, "clone keeps the level");

        string old = Program.NewTempFolder("levels_old");
        File.WriteAllText(Path.Combine(old, BuildingStore.FileName), """{"version": 1, "nextId": 2, "buildings": [{"id": 1, "def": "building.chest", "x": 3, "z": 4, "rotation": 0}]}""");
        var oldStore = new BuildingStore();
        oldStore.Load(old);
        Assert.True(oldStore.LastError == null && oldStore.Get(1)?.Level == 0, "old file without level = 0");

        var cmd = new CommandMsg(new PlaceBuildingCommand(Chest, 3, 4, 1, 1));
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(cmd), out var decoded, out string err), "command decodes " + err);
        Assert.Equal(1, ((PlaceBuildingCommand)((CommandMsg)decoded).Command).Level, "command level");
        var move = new MoveMsg(new MoveState(1, 2, 4.6f, 0, 0, false, null, -1, 5, 1));
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(move), out var dm, out err), "move decodes " + err);
        Assert.Equal(1, ((MoveMsg)dm).State.Level, "move level");
        Assert.True(NetCodec.TryDecode(System.Text.Encoding.UTF8.GetBytes(
            "{\"$m\":\"cmd\",\"command\":{\"$c\":\"build\",\"def\":\"building.chest\",\"x\":1,\"z\":2,\"rotation\":0}}"), out var oldCmd, out err), "old build command decodes " + err);
        Assert.Equal(0, ((PlaceBuildingCommand)((CommandMsg)oldCmd).Command).Level, "old build command = level 0");
        var ev = new BuildingUpsertEvent(back.Get(2).Clone(), 1);
        string json = System.Text.Json.JsonSerializer.Serialize<GameEvent>(ev, GameJson.Read);
        Assert.True(json.Contains("\"level\":1", StringComparison.OrdinalIgnoreCase), "upsert event carries the level: " + json);
    }

    static void OldCellarSave()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        string folder = Program.NewTempFolder("levels_cellar");
        File.WriteAllText(Path.Combine(folder, BuildingStore.FileName), """
            {"version": 1, "nextId": 4, "buildings": [
              {"id": 1, "def": "building.cellar", "x": 12, "z": 10, "rotation": 0, "level": 0},
              {"id": 2, "def": "building.chest", "x": 11, "z": 8, "rotation": 0, "level": -1, "storage": [{"slot": 0, "item": "item.stone", "count": 5}]},
              {"id": 3, "def": "building.workbench", "x": 20, "z": 20, "rotation": 0, "level": 0}]}
            """);
        var store = new BuildingStore();
        store.Load(folder);
        Assert.True(store.LastError == null, "loads: " + store.LastError);
        Assert.True(store.Get(1) == null, "cellar entrance dropped");
        var chest = store.Get(2);
        Assert.True(chest != null && chest.Level == 0 && chest.Storage?.Sum(s => s.Count) == 5, "cellar chest on level 0 with its contents");
        Assert.True(store.Get(3) is { Level: 0 }, "other buildings unchanged");
    }

    static void Categories()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var missing = BuildingDatabase.All.Where(d => string.IsNullOrWhiteSpace(d.Category)).Select(d => d.Id).ToList();
        Assert.True(missing.Count == 0, "buildings without category: " + string.Join(", ", missing));
        var tabs = BuildingDatabase.All.GroupBy(d => d.Category).ToDictionary(g => g.Key, g => g.Count());
        Assert.True(tabs.Count >= 5 && tabs.All(t => t.Value <= (t.Key is "Deko" or "Verteidigung" or "Wege" ? 16 : 8)), "5+ tabs with at most 8 cards each (one row; 0.34: the \"Deko\" tab, 0.36: \"Verteidigung\" with the military buildings and 0.37 \"Wege und Ebenen\" may fill two rows): " + string.Join(", ", tabs.Select(t => $"{t.Key} {t.Value}")));
    }
}
