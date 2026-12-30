using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.15: building upgrades, the sawmill, building entrances, the slower saw station.</summary>
public static class UpgradeTests
{
    const int Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood", Stone = "item.stone", Planks = "item.planks";

    public static void Register(Action<string, Action> add)
    {
        add("upgrades: which buildings can be upgraded; workers and storage slots per level; costs are raw wood and stone", Rules);
        add("upgrades: the command pays from the stockpile, refuses without materials, cancel refunds; work raises the level and the storage", CommandAndWork);
        add("upgrades: idle workers build a running upgrade (job board, Bauen) and the upgraded mill employs two workers", WorkersBuild);
        add("upgrades: level and running upgrade survive save/load, clone and the network; old saves load as level 1", SaveAndSync);
        add("sawmill: data; carriers bring logs, the sawyers turn 1 log into 4 planks; the blade state follows", Sawmill);
        add("entrances: the cell in front of a door stays free of buildings and walls; doors may not face a building", Entrances);
        add("saw station: 6 planks per log in 10 s (0.15: ten times slower)", SawSpeed);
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

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    sealed class World
    {
        public WorldChanges Changes;
        public GameAuthority A;
        public Sink Sink;
    }

    static World Setup()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        RecipeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "recipes.json")));
        var w = new World { Changes = new WorldChanges(7) { Now = 1000 }, Sink = new Sink() };
        w.A = new GameAuthority(w.Changes, new PileStore(), new FakeNodes()) { Sink = w.Sink, GroundAt = (x, z) => 2f };
        w.A.Village = new VillageStore();
        w.A.AddPlayer(NetConst.HostNetId, new Inventory(24), 0, 0);
        Priorities(w);
        return w;
    }

    static void Priorities(World w, int build = 0, int wood = 0, int transport = 0, int food = 0) =>
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = wood, ["stone"] = 0, ["food"] = food, ["build"] = build, ["transport"] = transport, ["craft"] = wood });

    static void Run(World w, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.1)
        {
            w.Changes.Now += 0.1;
            w.A.Tick(0.1);
            if (until != null && until()) return;
        }
    }

    static Building Mill(World w, int x = 0, int z = 0)
    {
        var def = BuildingDatabase.Get(FoodRules.Mill);
        var b = new Building { Def = def.Id, X = x, Z = z, Team = Team, Storage = new List<SlotData>() };
        for (int i = 0; i < def.StorageSlots; i++) b.Storage.Add(new SlotData { Slot = i, Item = "", Count = 0 });
        return w.A.Buildings.Add(b);
    }

    static void Grant(World w, int wood, int stone)
    {
        w.A.Village.Add(Team, Wood, wood);
        w.A.Village.Add(Team, Stone, stone);
        w.A.Village.Add(Team, Planks, Math.Max(wood, stone)); // 0.31: upgrades of later buildings take planks
    }

    // ---------------------------------------------------------------- tests

    static void Rules()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        foreach (var id in new[] { HousingRules.Longhouse, HousingRules.StoneHouse, FoodRules.Mill, FoodRules.Fisher, FoodRules.Hunter, FoodRules.Gatherer, FoodRules.Forester, MineRules.Mine, SawmillRules.Sawmill, VillageRules.Well, "building.watchtower", VillageRules.House }) // 0.31: watchtowers too; 0.45: the house
            Assert.True(UpgradeRules.CanUpgrade(BuildingDatabase.Get(id)), $"{id} can be upgraded");
        foreach (var id in new[] { FoodRules.Field, "building.palisade", "building.gate", "building.storehouse", "building.chest" })
            Assert.False(UpgradeRules.CanUpgrade(BuildingDatabase.Get(id)), $"{id} cannot be upgraded");
        var mill = BuildingDatabase.Get(FoodRules.Mill);
        var b = new Building { Def = mill.Id };
        Assert.Equal(1, UpgradeRules.Level(b), "level 1 by default");
        Assert.Equal(mill.WorkerSlots, UpgradeRules.WorkerSlots(b, mill), "level 1 workers");
        Assert.Equal(mill.StorageSlots, UpgradeRules.StorageSlots(b, mill), "level 1 storage");
        b.Tier = 2;
        Assert.Equal(3, UpgradeRules.Level(b), "level 3");
        Assert.Equal(mill.WorkerSlots + 2 * UpgradeRules.WorkersPerLevel, UpgradeRules.WorkerSlots(b, mill), "level 3 workers");
        Assert.Equal(mill.StorageSlots + 2 * UpgradeRules.SlotsPerLevel, UpgradeRules.StorageSlots(b, mill), "level 3 storage");
        Assert.Equal(UpgradeRules.TextMaxLevel, UpgradeRules.Problem(b, mill), "no level 4");
        b.Tier = 9;
        Assert.Equal(UpgradeRules.MaxLevel, UpgradeRules.Level(b), "level clamped");
        var mine = BuildingDatabase.Get(MineRules.Mine);
        Assert.True(UpgradeRules.StorageSlots(new Building { Def = mine.Id, Tier = 1 }, mine) > mine.StorageSlots && mine.StorageSlots >= 4, "the mine keeps stone and ore until a carrier comes");
        Assert.Equal(mine.WorkerSlots + 1, UpgradeRules.WorkerSlots(new Building { Def = mine.Id, Tier = 1 }, mine), "the mine takes one more miner");
        Assert.True(mine.SizeX == 5 && mine.SizeZ == 4, "0.37: the mine is 5×4 (5 along the wall)");
        for (int to = 2; to <= UpgradeRules.MaxLevel; to++)
        {
            var cost = UpgradeRules.Cost(mill, to);
            Assert.True(cost.All(c => c.Item == Wood || c.Item == Stone || c.Item == Planks || c.Item == IronRules.Bar) && cost.Sum(c => c.Amount) > 0, $"level {to}: stockpile materials only"); // 0.34: iron bars at level 3
            Assert.True(UpgradeRules.Seconds(mill, to) > 0, "work time");
        }
        Assert.True(UpgradeRules.Cost(mill, 3).Sum(c => c.Amount) > UpgradeRules.Cost(mill, 2).Sum(c => c.Amount), "level 3 costs more");
        Assert.Equal(UpgradeRules.TextNotFinished, UpgradeRules.Problem(new Building { Def = mill.Id, Construction = 0f }, mill), "a site cannot be upgraded");
    }

    static void CommandAndWork()
    {
        var w = Setup();
        var mill = Mill(w);
        var def = BuildingDatabase.Get(mill.Def);
        w.A.Handle(NetConst.HostNetId, new UpgradeBuildingCommand(mill.Id));
        Assert.True(mill.Upgrade == null, "no upgrade without materials");
        Assert.True(w.Sink.Events.OfType<NoticeEvent>().Any(n => n.Text.StartsWith("Es fehlt: ")), "notice about the missing materials");
        var cost = UpgradeRules.Cost(def, 2);
        Grant(w, 100, 100);
        w.A.Handle(NetConst.HostNetId, new UpgradeBuildingCommand(mill.Id));
        Assert.True(mill.Upgrade == 0f, "upgrade running");
        Assert.Equal(100 - cost.Where(c => c.Item == Wood).Sum(c => c.Amount), w.A.VillageCount(Team, Wood), "wood paid from the stockpile");
        Assert.Equal(100 - cost.Where(c => c.Item == Planks).Sum(c => c.Amount), w.A.VillageCount(Team, Planks), "0.31: planks paid from the stockpile");
        Assert.Equal(100 - cost.First(c => c.Item == Stone).Amount, w.A.VillageCount(Team, Stone), "stone paid from the stockpile");
        Assert.True(w.Sink.Events.OfType<BuildingUpsertEvent>().Any(e => e.Building.Id == mill.Id && e.Building.Upgrade != null), "upgrade broadcast");
        w.A.Handle(NetConst.HostNetId, new UpgradeBuildingCommand(mill.Id));
        Assert.Equal(100 - cost.Where(c => c.Item == Wood).Sum(c => c.Amount), w.A.VillageCount(Team, Wood), "a second start pays nothing");
        w.A.Handle(NetConst.HostNetId, new UpgradeBuildingCommand(mill.Id, Cancel: true));
        Assert.True(mill.Upgrade == null && w.A.VillageCount(Team, Wood) == 100 && w.A.VillageCount(Team, Stone) == 100 && w.A.VillageCount(Team, Planks) == 100, "cancel refunds");
        Assert.True(w.A.StartUpgrade(NetConst.HostNetId, mill.Id), "start again");
        Assert.False(w.A.AddUpgradeWork(mill, 5), "0.36: no work while the reserved materials are not on site");
        w.A.SupplyUpgradeNow(mill);
        Assert.False(w.A.AddUpgradeWork(mill, UpgradeRules.Seconds(def, 2) * 0.5), "half way");
        Assert.Near(0.5, UpgradeRules.Progress(mill, def), 0.01, "progress");
        Assert.Equal(1, UpgradeRules.Level(mill), "still level 1");
        Assert.True(w.A.AddUpgradeWork(mill, UpgradeRules.Seconds(def, 2)), "finished");
        Assert.True(mill.Upgrade == null && UpgradeRules.Level(mill) == 2, "level 2");
        Assert.Equal(def.StorageSlots + UpgradeRules.SlotsPerLevel, mill.Storage.Count, "storage grew");
        // Things fit into the new slots: fill the old slots, the new ones take more.
        int stack = ItemDatabase.StackSizeOf(FoodRules.Bread);
        int put = w.A.InsertInto(mill, FoodRules.Bread, stack * (def.StorageSlots + UpgradeRules.SlotsPerLevel));
        Assert.Equal(stack * (def.StorageSlots + UpgradeRules.SlotsPerLevel), put, "all slots hold items");
        // Debug command (tests) and the last level.
        w.A.AllowDebugCommands = true;
        w.A.Village.Add(Team, IronRules.Bar, UpgradeRules.IronBars(def, 3)); // 0.34: level 3 takes iron bars
        Assert.True(w.A.StartUpgrade(NetConst.HostNetId, mill.Id), "upgrade to level 3");
        w.A.Handle(NetConst.HostNetId, new DebugUpgradeCommand(mill.Id, 999));
        Assert.Equal(3, UpgradeRules.Level(mill), "level 3");
        Assert.False(w.A.StartUpgrade(NetConst.HostNetId, mill.Id), "no level 4");
        // Not for sites or foreign teams.
        var site = w.A.Buildings.Add(new Building { Def = FoodRules.Fisher, X = 20, Z = 0, Team = Team, Construction = 0f });
        Assert.False(w.A.StartUpgrade(NetConst.HostNetId, site.Id), "not on a site");
        var foreign = w.A.Buildings.Add(new Building { Def = FoodRules.Fisher, X = 30, Z = 0, Team = Team + 1 });
        Assert.False(w.A.StartUpgrade(NetConst.HostNetId, foreign.Id), "not a foreign building");
        // The command is part of the protocol.
        string json = JsonSerializer.Serialize<GameCommand>(new UpgradeBuildingCommand(5, true), NetCodec.Options);
        var back = JsonSerializer.Deserialize<GameCommand>(json, NetCodec.Options) as UpgradeBuildingCommand;
        Assert.True(back != null && back.BuildingId == 5 && back.Cancel, "command round trip: " + json);
    }

    static void WorkersBuild()
    {
        var w = Setup();
        w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -20, Z = 0, Team = Team });
        var mill = Mill(w);
        var def = BuildingDatabase.Get(mill.Def);
        Grant(w, 100, 100);
        var ids = new List<long>();
        for (int i = 0; i < 3; i++) ids.Add(w.A.SpawnWorker(Team, -2 + i, -3));
        Assert.True(w.A.StartUpgrade(NetConst.HostNetId, mill.Id), "upgrade started");
        Priorities(w, build: JobRules.MaxPriority, transport: JobRules.MaxPriority); // 0.36: carriers bring the reserved materials first
        bool building = false;
        Run(w, 120, () =>
        {
            building |= w.A.Units.All.Any(u => u.Order == UnitOrder.Build && u.Target == mill.Id);
            return UpgradeRules.Level(mill) == 2;
        });
        Assert.True(building, "workers took the upgrade as a build job");
        Assert.Equal(2, UpgradeRules.Level(mill), "the workers finished the upgrade");
        // Level 2 employs two millers.
        Priorities(w, food: JobRules.MaxPriority);
        Run(w, 60, () => w.A.Units.All.Count(u => u.Order == UnitOrder.Work && u.Target == mill.Id) >= 2);
        Assert.Equal(def.WorkerSlots + 1, w.A.Units.All.Count(u => u.Order == UnitOrder.Work && u.Target == mill.Id), "two workers employed at the level 2 mill");
    }

    static void SaveAndSync()
    {
        var store = new BuildingStore();
        var a = store.Add(new Building { Def = FoodRules.Mill, X = 1, Z = 2, Tier = 1, Upgrade = 3.5f });
        var b = store.Add(new Building { Def = FoodRules.Fisher, X = 9, Z = 2 });
        string folder = Program.NewTempFolder("upgrade_save");
        store.Save(folder);
        Assert.True(store.LastError == null, $"save: {store.LastError}");
        string text = File.ReadAllText(Path.Combine(folder, BuildingStore.FileName));
        Assert.Equal(1, text.Split("\"tier\"").Length - 1, "only the upgraded building writes its tier");
        var back = new BuildingStore();
        back.Load(folder);
        Assert.True(back.Get(a.Id).Tier == 1 && back.Get(a.Id).Upgrade == 3.5f, "tier and upgrade loaded");
        Assert.True(back.Get(b.Id).Tier == 0 && back.Get(b.Id).Upgrade == null, "untouched building: level 1, no upgrade");
        var clone = a.Clone();
        Assert.True(clone.Tier == 1 && clone.Upgrade == 3.5f, "clone keeps the upgrade state");
        // Old 0.14 save without the fields.
        string old = Path.Combine(Program.NewTempFolder("upgrade_old"), BuildingStore.FileName);
        File.WriteAllText(old, "{\"version\":1,\"nextId\":3,\"buildings\":[{\"id\":1,\"def\":\"building.mill\",\"x\":0,\"z\":0}]}");
        var oldStore = new BuildingStore();
        oldStore.Load(Path.GetDirectoryName(old));
        Assert.True(oldStore.Get(1)?.Tier == 0 && oldStore.Get(1).Upgrade == null, "old save = level 1");
        // Network: the upsert event carries the level.
        string json = JsonSerializer.Serialize<GameEvent>(new BuildingUpsertEvent(a.Clone(), 0), NetCodec.Options);
        var ev = JsonSerializer.Deserialize<GameEvent>(json, NetCodec.Options) as BuildingUpsertEvent;
        Assert.True(ev?.Building.Tier == 1 && ev.Building.Upgrade == 3.5f, "event round trip");
    }

    static void Sawmill()
    {
        var w = Setup();
        var def = BuildingDatabase.Get(SawmillRules.Sawmill);
        Assert.True(def != null && def.Age == "age.village" && def.WorkerSlots >= 1 && def.StorageSlots > 0, "sawmill data");
        Assert.True(def.Inputs?.Any(i => i.Item == Wood) == true, "logs are its input");
        Assert.True(def.Cost.All(c => c.Item == Wood || c.Item == Stone), "built from raw materials");
        Assert.True(File.Exists(Path.Combine(Program.DataFolder, "..", "assets", "icons", def.Icon)), "icon");
        Assert.Equal(JobCategory.Craft, JobRules.CategoryOf(def), "job category Handwerk (0.43)");
        var mill = w.A.Buildings.Add(new Building { Def = def.Id, X = 0, Z = 0, Team = Team });
        int sawn = 0;
        w.A.PlanksSawn += (b, n) => sawn += n;
        var f = mill.GetFootprint();
        long id = w.A.SpawnWorker(Team, f.CenterX, f.Z0 - 1.0);
        Assert.Equal(3, w.A.InsertInto(mill, Wood, 3), "carriers bring logs");
        Run(w, 10);
        Assert.Equal(0, sawn, "nobody employed (priority off)");
        Priorities(w, wood: JobRules.MaxPriority);
        Run(w, 20, () => mill.Food?.Working == true);
        Assert.True(w.A.Units.Get(id).Order == UnitOrder.Work && w.A.Units.Get(id).Target == mill.Id, "the board employed the sawyer");
        Assert.True(mill.Food?.Working == true, "the blade turns");
        Run(w, SawmillRules.SawSeconds * 3 + 6, () => GameAuthority.StoredCount(mill, Planks) >= 3 * SawmillRules.PlanksPerUnit);
        Assert.Equal(3 * SawmillRules.PlanksPerUnit, GameAuthority.StoredCount(mill, Planks), "3 logs -> 12 planks");
        Assert.Equal(0, GameAuthority.StoredCount(mill, Wood), "logs used");
        Run(w, 4);
        Assert.False(mill.Food.Working, "the blade stops without logs");
    }

    static void Entrances()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var house = BuildingDatabase.Get("building.house");
        var palisade = BuildingDatabase.Get("building.palisade");
        Assert.True(EntranceRules.HasEntrance(house) && EntranceRules.HasEntrance(BuildingDatabase.Get(FoodRules.Mill)) && EntranceRules.HasEntrance(BuildingDatabase.Get(MineRules.Mine)), "houses, mills and mines have a door");
        Assert.False(EntranceRules.HasEntrance(palisade) || EntranceRules.HasEntrance(BuildingDatabase.Get(FoodRules.Field)) || EntranceRules.HasEntrance(BuildingDatabase.Get("building.chest")), "walls, fields and chests have none");
        // 0.37: a 4×4 house at (0, 0), rotation 0: door cells (1, −1) and (2, −1); turned: the side.
        var hf = Footprint.Of(house, 0, 0, 0);
        Assert.True(EntranceRules.Cells(hf, 0).SequenceEqual(new[] { (1, -1), (2, -1) }), "front cells at rotation 0");
        Assert.True(EntranceRules.Cells(hf, 1).SequenceEqual(new[] { (4, 1), (4, 2) }), "rotation 1: east side");
        Assert.True(EntranceRules.Cells(Footprint.Of(BuildingDatabase.Get(FoodRules.Mill), 0, 0, 2), 2).SequenceEqual(new[] { (1, 4), (2, 4) }), "4×4 mill at rotation 2: two cells south");
        Assert.True(EntranceRules.Cells(Footprint.Of(BuildingDatabase.Get(FoodRules.Hunter), 0, 0, 2), 2).SequenceEqual(new[] { (1, 3) }), "3×3 at rotation 2: one cell south");
        var store = new BuildingStore();
        store.Add(new Building { Def = house.Id, X = 0, Z = 0, Rotation = 0 });
        Func<double, double, float> flat = (x, z) => 2f;
        string Problem(BuildingDef d, int x, int z, int rot = 0) => GameAuthority.PlacementProblem(d, x, z, rot, flat, null, null, store);
        Assert.True(Problem(palisade, 1, -1)?.StartsWith("Versperrt den Eingang") == true, "a wall on the door cell");
        Assert.True(Problem(palisade, 2, -1) != null, "the other door cell");
        Assert.Equal(null, Problem(palisade, 3, -1), "next to the door is fine");
        Assert.Equal(null, Problem(palisade, -1, 0), "beside the house is fine");
        Assert.True(Problem(house, 0, -4) != null, "a house covering the door cells");
        Assert.Equal(null, Problem(house, 0, -5, 2), "a house just before the door cells, door to door");
        Assert.Equal(EntranceRules.TextEntranceBlocked, Problem(house, 0, 4, 0), "a new house whose door faces the old house");
        Assert.Equal(null, Problem(house, 0, 5, 0), "one cell farther its door is free");
        // Walls drawn across a door skip the door cells (the line places only the free segments).
        var w = Setup();
        w.A.Buildings = store;
        Assert.True(Problem(palisade, 1, -1) != null, "same rule for the authority's wall line");
    }

    static void SawSpeed()
    {
        var w = Setup();
        var saw = BuildingDatabase.Get("building.saw");
        var recipe = MachineRules.RecipesFor(saw).First(r => r.Id == "recipe.saw_planks");
        Assert.Near(10.0, recipe.Duration / Math.Max(0.01, saw.MachineSpeed), 1e-6, "10 s per log");
        Assert.Equal(6, recipe.Outputs.First(o => o.Item == Planks).Count, "6 planks per log");
    }
}
