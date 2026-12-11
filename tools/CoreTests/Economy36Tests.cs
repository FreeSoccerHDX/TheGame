using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.36 economy (agent G): building priority, switched-off products, store handling time, store levels, reserved upgrade materials, save.</summary>
public static class Economy36Tests
{
    const int Team = VillageRules.DefaultTeam;
    const int Me = NetConst.HostNetId;
    const string Wood = "item.wood", Stone = "item.stone", Planks = "item.planks";

    public static void Register(Action<string, Action> add)
    {
        add("economy36: BuildingSettingsCommand sets priority and switched-off products (own team only); the job board serves 'hoch' first", Priority);
        add("economy36: a switched-off sapling kind is not delivered to the forester; a locked recipe is not forged", Toggles);
        add("economy36: workers need 0.5 s per item at a store; a Lager's 'Lade-/Entladezeit' level and the village age make it faster", Handling);
        add("economy36: upgrade materials are reserved (not usable elsewhere), carried to the building, then built; cancel refunds", Reservation);
        add("economy36: store levels: research unlocks them, +30 % per level per store; old worlds keep their research capacity", StoreLevels);
        add("economy36: the new building state survives clone, network and save (sync = capture); old files load", SaveAndSync);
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

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    sealed class World
    {
        public WorldChanges C;
        public GameAuthority A;
        public Sink S;
        public Inventory Inv;
        public Building Tc;
    }

    static World Setup()
    {
        ItemDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "items.json")));
        RecipeDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "recipes.json")));
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
        var w = new World { C = new WorldChanges(11) { Now = 1000 }, S = new Sink(), Inv = new Inventory(24) };
        w.A = new GameAuthority(w.C, new PileStore(), new NoNodes()) { Sink = w.S, GroundAt = (x, z) => 2f };
        w.A.Village = new VillageStore();
        w.A.AddPlayer(Me, w.Inv, 0, 0);
        w.Tc = w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        Priorities(w);
        return w;
    }

    static void Priorities(World w, int build = 0, int transport = 0, int food = 0) =>
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = food, ["build"] = build, ["transport"] = transport });

    static void Run(World w, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.1)
        {
            w.C.Now += 0.1;
            w.A.Tick(0.1);
            if (until != null && until()) return;
        }
    }

    static void Priority()
    {
        var w = Setup();
        var f1 = w.A.Buildings.Add(new Building { Def = FoodRules.Forester, X = 12, Z = 0, Team = Team });
        var f2 = w.A.Buildings.Add(new Building { Def = FoodRules.Forester, X = -14, Z = 0, Team = Team });
        Assert.Equal(BuildingPriorityRules.Normal, f1.Priority, "normal by default");
        w.A.Handle(Me, new BuildingSettingsCommand(f2.Id, Priority: 2));
        Assert.Equal(BuildingPriorityRules.High, f2.Priority, "hoch set");
        Assert.True(w.S.Events.OfType<BuildingUpsertEvent>().Any(e => e.Building.Id == f2.Id && e.Building.Priority == 2), "broadcast with the building");
        w.A.Handle(Me, new BuildingSettingsCommand(f1.Id, Priority: 9));
        Assert.Equal(BuildingPriorityRules.High, f1.Priority, "clamped");
        w.A.Handle(Me, new BuildingSettingsCommand(f1.Id, Priority: 0));
        Assert.Equal(BuildingPriorityRules.Low, f1.Priority, "niedrig");
        var foreign = w.A.Buildings.Add(new Building { Def = FoodRules.Forester, X = 40, Z = 40, Team = 7 });
        w.A.Handle(Me, new BuildingSettingsCommand(foreign.Id, Priority: 2));
        Assert.Equal(BuildingPriorityRules.Normal, foreign.Priority, "not on a foreign building");
        Assert.True(BuildingPriorityRules.Factor(2) > BuildingPriorityRules.Factor(1) && BuildingPriorityRules.Factor(1) > BuildingPriorityRules.Factor(0), "factors ordered");
        // One carrier, saplings for one forester: the 'hoch' one (farther away) gets them.
        w.A.Village.Add(Team, ForestryRules.SaplingBroadleaf, 4);
        w.A.StoreHandlingScale = 0;
        long id = w.A.SpawnWorker(Team, 6, 2);
        var u = w.A.Units.Get(id);
        Priorities(w, transport: JobRules.MaxPriority);
        Run(w, 10, () => u.Order == UnitOrder.Carry);
        Assert.Equal(f2.Id, u.Target, "the carrier serves the 'hoch' forester first (the nearer one is 'niedrig')");
    }

    static void Toggles()
    {
        var w = Setup();
        var f = w.A.Buildings.Add(new Building { Def = FoodRules.Forester, X = 12, Z = 0, Team = Team });
        var def = BuildingDatabase.Get(f.Def);
        Assert.True(BuildingToggleRules.Toggles(def).Contains(ForestryRules.SaplingConifer), "forester: sapling kinds");
        w.A.Handle(Me, new BuildingSettingsCommand(f.Id, Toggle: ForestryRules.SaplingConifer, Off: true));
        Assert.False(BuildingToggleRules.Enabled(f, ForestryRules.SaplingConifer), "conifer off");
        w.A.Handle(Me, new BuildingSettingsCommand(f.Id, Toggle: "item.unknown", Off: true));
        Assert.Equal(1, f.Disabled.Count, "only known toggles");
        w.A.Village.Add(Team, ForestryRules.SaplingConifer, 8);
        w.A.StoreHandlingScale = 0;
        long id = w.A.SpawnWorker(Team, 6, 2);
        Priorities(w, transport: JobRules.MaxPriority);
        Run(w, 20);
        Assert.Equal(0, f.Storage?.Where(s => s.Item == ForestryRules.SaplingConifer).Sum(s => s.Count) ?? 0, "no conifer saplings delivered");
        w.A.Handle(Me, new BuildingSettingsCommand(f.Id, Toggle: ForestryRules.SaplingConifer, Off: false));
        Assert.True(f.Disabled == null, "on again");
        Run(w, 40, () => (f.Storage?.Where(s => s.Item == ForestryRules.SaplingConifer).Sum(s => s.Count) ?? 0) > 0);
        Assert.True((f.Storage?.Where(s => s.Item == ForestryRules.SaplingConifer).Sum(s => s.Count) ?? 0) > 0, "delivered once on");
        // Smith: a locked weapon is not chosen.
        int all = WeaponRules.Choose(item => WeaponRules.Product(item) != null ? 0 : 99, _ => 0);
        Assert.Equal(0, all, "sword first");
        int locked = WeaponRules.Choose(item => WeaponRules.Product(item) != null ? 0 : 99, _ => 0, item => item != GearRules.Sword);
        Assert.Equal(1, locked, "sword locked: the spear");
        Assert.Equal(-1, WeaponRules.Choose(item => WeaponRules.Product(item) != null ? 0 : 99, _ => 0, _ => false), "all locked: nothing");
    }

    static void Handling()
    {
        var w = Setup();
        var def = BuildingDatabase.Get(VillageRules.Storehouse);
        var store = w.A.Buildings.Add(new Building { Def = VillageRules.Storehouse, X = 30, Z = 0, Team = Team });
        Assert.Equal(0, store.StoreLevel ?? -1, "a new store starts at level 0");
        Assert.Near(0.5, StoreRules.SecondsPerItem(store, def, 0), 1e-9, "Lager 0.5 s");
        store.SpeedLevel = 1;
        Assert.Near(0.3, StoreRules.SecondsPerItem(store, def, 0), 1e-9, "level 1");
        store.SpeedLevel = 2;
        Assert.Near(0.15, StoreRules.SecondsPerItem(store, def, 0), 1e-9, "level 2");
        var tcDef = BuildingDatabase.Get(VillageRules.TownCenter);
        Assert.True(StoreRules.SecondsPerItem(w.Tc, tcDef, 0) > StoreRules.SecondsPerItem(w.Tc, tcDef, 2), "town centre faster with the age");
        Assert.Near(5.0, w.A.HandlingSeconds(w.Tc, 10), 1e-9, "10 items at the town centre in the first age: 5 s");
        // A worker carrying wood hands it in: it takes the time.
        w.A.Buildings.Remove(store.Id);
        long id = w.A.SpawnWorker(Team, 6, 2);
        var u = w.A.Units.Get(id);
        u.Carry = Wood;
        u.CarryCount = 10;
        double seconds = 0;
        w.A.StoreHandling += (unit, s, n, t, handIn) => { if (handIn && unit.Id == id) seconds = t; };
        Priorities(w, transport: JobRules.MaxPriority);
        int before = w.A.VillageCount(Team, Wood);
        double t0 = w.C.Now;
        Run(w, 30, () => seconds > 0);
        Assert.Near(5.0, seconds, 1e-6, "10 items × 0.5 s");
        Run(w, 4);
        Assert.Equal(before, w.A.VillageCount(Team, Wood), "still handing in after 4 s");
        Run(w, 3, () => w.A.VillageCount(Team, Wood) > before);
        Assert.Equal(before + 10, w.A.VillageCount(Team, Wood), "in the store after the time");
    }

    static void Reservation()
    {
        var w = Setup();
        var mine = w.A.Buildings.Add(new Building { Def = "building.mine", X = 20, Z = 0, Team = Team, Tier = 1 });
        var mdef = BuildingDatabase.Get(mine.Def);
        var cost = UpgradeRules.Cost(mdef, 3);
        int bars = cost.First(c => c.Item == IronRules.Bar).Amount;
        foreach (var c in cost) w.A.Village.Add(Team, c.Item, c.Amount);
        w.A.Village.Add(Team, IronRules.Bar, 3);
        Assert.True(w.A.StartUpgrade(Me, mine.Id), "started");
        Assert.Equal(3, w.A.VillageCount(Team, IronRules.Bar), "reserved bars are out of the free stock");
        Assert.Equal(bars, UpgradeSupplyRules.Missing(mine, IronRules.Bar), "missing on site");
        Assert.Equal(bars, UpgradeSupplyRules.Waiting(mine, IronRules.Bar), "waiting in the store");
        Assert.True(UpgradeSupplyRules.MissingText(mine).Contains("Eisenbarren"), "Fehlt text: " + UpgradeSupplyRules.MissingText(mine));
        Assert.False(w.A.AddUpgradeWork(mine, 100), "no work before the materials are there");
        Assert.True(mine.Upgrade == 0f, "nothing done");
        // A second upgrade needing more bars than the free 3 is refused.
        var mine2 = w.A.Buildings.Add(new Building { Def = "building.mine", X = 40, Z = 0, Team = Team, Tier = 1 });
        foreach (var c in cost.Where(c => c.Item != IronRules.Bar)) w.A.Village.Add(Team, c.Item, c.Amount);
        Assert.False(w.A.StartUpgrade(Me, mine2.Id), "only 3 free bars: refused");
        // Cancel gives everything back.
        w.A.Handle(Me, new UpgradeBuildingCommand(mine.Id, Cancel: true));
        Assert.Equal(3 + bars, w.A.VillageCount(Team, IronRules.Bar), "cancel refunds the reserved bars");
        Assert.True(mine.UpgradeMissing == null && mine.UpgradeWait == null, "cleared");
        // Carriers bring them, then builders build.
        Assert.True(w.A.StartUpgrade(Me, mine.Id), "started again");
        for (int i = 0; i < 3; i++) w.A.SpawnWorker(Team, 6 + i, 2);
        int took = 0;
        w.A.StoreHandling += (u, s, n, t, handIn) => { if (!handIn) took++; };
        Priorities(w, build: JobRules.MaxPriority, transport: JobRules.MaxPriority);
        Run(w, 120, () => !UpgradeSupplyRules.AnyMissing(mine));
        Assert.False(UpgradeSupplyRules.AnyMissing(mine), "carriers brought everything");
        Assert.True(took > 0, "taking out at the store takes time");
        Run(w, 120, () => mine.Upgrade == null);
        Assert.Equal(3, UpgradeRules.Level(mine), "built to level 3");
        Assert.Equal(3, w.A.VillageCount(Team, IronRules.Bar), "the free bars stayed");
        // The hero's own items count: the reserved ones go back.
        var mine3 = w.A.Buildings.Add(new Building { Def = "building.mine", X = -30, Z = 20, Team = Team });
        var cost2 = UpgradeRules.Cost(mdef, 2);
        foreach (var c in cost2) w.A.Village.Add(Team, c.Item, c.Amount);
        Priorities(w);
        int stone0 = w.A.VillageCount(Team, Stone);
        Assert.True(w.A.StartUpgrade(Me, mine3.Id), "level 2 started");
        int stoneCost = cost2.First(c => c.Item == Stone).Amount;
        w.Inv.Add(Stone, stoneCost);
        var f = mine3.GetFootprint();
        w.A.UpdatePosition(Me, f.CenterX, f.Z0 - 1.0, false);
        w.A.Handle(Me, new HeroBuildCommand(mine3.Id));
        Assert.Equal(0, UpgradeSupplyRules.Missing(mine3, Stone), "the hero brought the stone");
        Assert.Equal(0, w.Inv.Count(Stone), "from his inventory");
        Assert.Equal(stone0, w.A.VillageCount(Team, Stone), "the reserved stone went back to the stock");
    }

    static void StoreLevels()
    {
        var w = Setup();
        var store = w.A.Buildings.Add(new Building { Def = VillageRules.Storehouse, X = 30, Z = 0, Team = Team });
        Assert.Equal(300, w.A.StorageCapacity(Team, Wood), "200 + 100");
        Assert.Equal(0, w.A.StoreMaxLevel(Team), "nothing unlocked");
        foreach (var c in StoreRules.Cost(StoreRules.KindCapacity, 1, BuildingDatabase.Get(store.Def))) w.A.Village.Add(Team, c.Item, c.Amount * 3);
        Assert.False(w.A.StartUpgrade(Me, store.Id, StoreRules.KindCapacity), "needs research");
        w.A.Tech.Team(Team).Researched.Add("tech.storage_pits");
        w.A.Tech.Raise(Team);
        Assert.Equal(1, w.A.StoreMaxLevel(Team), "one level unlocked");
        Assert.True(w.A.StartUpgrade(Me, store.Id, StoreRules.KindCapacity), "capacity upgrade started");
        Assert.Equal(StoreRules.KindCapacity, store.UpgradeKind, "kind");
        w.A.SupplyUpgradeNow(store);
        Assert.True(w.A.AddUpgradeWork(store, 100), "built");
        Assert.Equal(1, store.StoreLevel ?? 0, "Lagerplatz level 1");
        Assert.Equal(330, w.A.StorageCapacity(Team, Wood), "only this store: 200 + 130");
        Assert.False(w.A.StartUpgrade(Me, store.Id, StoreRules.KindCapacity), "level 2 not unlocked");
        Assert.True(w.A.StartUpgrade(Me, store.Id, StoreRules.KindSpeed), "speed upgrade needs no research");
        w.A.SupplyUpgradeNow(store);
        w.A.AddUpgradeWork(store, 100);
        Assert.Equal(1, store.SpeedLevel, "Lade-/Entladezeit level 1");
        Assert.False(w.A.StartUpgrade(Me, w.Tc.Id, StoreRules.KindSpeed), "the town centre speeds up with the age only");
        // Old world: stores without a level get the level of their old research bonus (pits + granary = 45 % → 2 levels = 60 %).
        var o = Setup();
        o.A.Buildings.Upsert(new Building { Id = 50, Def = VillageRules.Storehouse, X = 30, Z = 0, Team = Team });
        o.Tc.StoreLevel = null;
        o.A.Tech.Team(Team).Researched.Add("tech.storage_pits");
        o.A.Tech.Team(Team).Researched.Add("tech.granary");
        o.A.Tech.Raise(Team);
        Assert.Equal(300, o.A.StorageCapacity(Team, Wood), "before the conversion: no bonus");
        o.A.ConvertStoreLevels();
        Assert.Equal(2, o.Tc.StoreLevel ?? -1, "town centre level 2");
        Assert.Equal(2, o.A.Buildings.Get(50).StoreLevel ?? -1, "storehouse level 2");
        Assert.True(o.A.StorageCapacity(Team, Wood) >= 435, $"at least the old 300 × 1.45 ({o.A.StorageCapacity(Team, Wood)})");
        Assert.Equal(0, o.A.ConvertStoreLevels(), "once");
        Assert.Equal(4, StoreRules.LevelForPercent(120), "all four researches: level 4");
        Assert.Equal(1, StoreRules.LevelForPercent(20), "pits only: level 1");
        Assert.Equal(0, StoreRules.LevelForPercent(0), "none");
    }

    static void SaveAndSync()
    {
        var w = Setup();
        var f = w.A.Buildings.Add(new Building { Def = FoodRules.Forester, X = 12, Z = 0, Team = Team, Priority = 0, Upgrade = 0f, UpgradeKind = null });
        f.Disabled = new HashSet<string> { ForestryRules.SaplingConifer };
        f.UpgradeMissing = new Dictionary<string, int> { [Stone] = 7 };
        f.UpgradeWait = new Dictionary<string, int> { [Stone] = 4 };
        w.Tc.StoreLevel = 2;
        w.Tc.SpeedLevel = 1;
        var c = f.Clone();
        Assert.True(c.Priority == 0 && c.Disabled.Contains(ForestryRules.SaplingConifer) && c.UpgradeMissing[Stone] == 7 && c.UpgradeWait[Stone] == 4, "clone keeps it");
        c.Disabled.Add("x");
        Assert.False(f.Disabled.Contains("x"), "clone is a copy");
        var bytes = NetCodec.Encode(new EventMsg(new BuildingUpsertEvent(f.Clone(), 1)));
        Assert.True(NetCodec.TryDecode(bytes, out var msg, out _) && ((msg as EventMsg)?.Event as BuildingUpsertEvent)?.Building is { Priority: 0 } nb
            && nb.Disabled.Contains(ForestryRules.SaplingConifer) && nb.UpgradeMissing[Stone] == 7, "net keeps it");
        var cmd = NetCodec.Encode(new CommandMsg(new BuildingSettingsCommand(5, 2, "item.x", true)));
        Assert.True(NetCodec.TryDecode(cmd, out var cm, out _) && (cm as CommandMsg)?.Command is BuildingSettingsCommand { Priority: 2, Toggle: "item.x", Off: true }, "command round trip");
        var up = NetCodec.Encode(new CommandMsg(new UpgradeBuildingCommand(5, false, StoreRules.KindSpeed)));
        Assert.True(NetCodec.TryDecode(up, out var um, out _) && (um as CommandMsg)?.Command is UpgradeBuildingCommand { Kind: StoreRules.KindSpeed }, "upgrade kind round trip");
        string dir = Program.NewTempFolder("econ36_save"), cap = Program.NewTempFolder("econ36_cap");
        w.A.Buildings.Save(dir);
        Assert.True(w.A.Buildings.CaptureSave(cap).Bytes.SequenceEqual(File.ReadAllBytes(Path.Combine(dir, BuildingStore.FileName))), "sync save = capture");
        var store = new BuildingStore();
        store.Load(dir);
        var lf = store.Get(f.Id);
        var lt = store.Get(w.Tc.Id);
        Assert.True(lf.Priority == 0 && lf.Disabled.Contains(ForestryRules.SaplingConifer) && lf.UpgradeMissing[Stone] == 7 && lf.UpgradeWait[Stone] == 4, "forester state saved");
        Assert.True(lt.StoreLevel == 2 && lt.SpeedLevel == 1 && lt.Priority == 1, "store levels saved");
        // An old file (no new fields): defaults; the store level is unset until the authority converts it.
        var old = JsonSerializer.Deserialize<Building>("{\"Id\":3,\"Def\":\"building.storehouse\",\"X\":1,\"Z\":1}", GameJson.Read);
        Assert.True(old.Priority == 1 && old.Disabled == null && old.StoreLevel == null && old.UpgradeMissing == null, "old building: defaults");
        string json = JsonSerializer.Serialize(new Building { Def = VillageRules.House });
        Assert.False(json.Contains("Disabled") || json.Contains("UpgradeMissing") || json.Contains("StoreLevel"), "nothing extra written for plain buildings");
    }
}
