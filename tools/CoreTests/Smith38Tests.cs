using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>
/// 0.38 (agent F): the Holzfällerhütte (and every building with something to show) opens its window on a click; the
/// hut has a door; the smith works inside the Waffenschmiede, comes out to carry weapons when it is (nearly) full –
/// not when a carrier is already on the way or emptied it – and fetches missing material himself after a while.
/// </summary>
public static class Smith38Tests
{
    const int Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood", Stone = "item.stone";

    public static void Register(Action<string, Action> add)
    {
        add("0.38: click – Holzfällerhütte and houses open a window (hover verb), a damaged one too; every building with something to show is clickable; the hut has a door", Clicks);
        add("0.38: smithy rules – carry out at 3 weapons or a nearly full store, what to fetch from the stockpile", Rules);
        add("0.38: the smith goes inside to forge (hidden), comes out at the turned door and carries a load of weapons to the store", InsideAndCarry);
        add("0.38: the smith leaves the weapons to a carrier on the way and does not carry when a carrier emptied the smithy", CarrierFirst);
        add("0.38: without carriers the smith fetches missing material from the stockpile himself and forges with it", Fetch);
    }

    sealed class Sink : IEventSink
    {
        public void Send(int netId, GameEvent e) { }
        public void Broadcast(GameEvent e) { }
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
        Program.LoadRealData();
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        TechDatabase.LoadAgesFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "ages.json")));
        TechDatabase.LoadTechsFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "techs.json")));
    }

    /// <summary>Town centre (drop-off) at (0, 0), a Waffenschmiede at (20, 4) turned by <paramref name="rotation"/>, carriers off, nothing in the stockpile.</summary>
    static (GameAuthority A, Building Smith) Setup(int rotation = 0, bool transport = false)
    {
        LoadData();
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = new Sink(), GroundAt = (x, z) => 2f, EnemyMode = EnemyMode.Normal, EnemySpawning = false,
        };
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        a.Village = new VillageStore();
        a.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = JobRules.MaxPriority, ["transport"] = transport ? JobRules.MaxPriority : 0 });
        var smith = a.Buildings.Add(new Building { Def = WeaponRules.Smith, X = 20, Z = 4, Rotation = rotation, Team = Team, Storage = new List<SlotData>() });
        return (a, smith);
    }

    static double Run(GameAuthority a, double seconds, Func<bool> until = null, Action each = null, double step = 0.1)
    {
        double t = 0;
        for (; t < seconds; t += step)
        {
            each?.Invoke();
            a.Changes.Now += step;
            a.Tick(step);
            if (until != null && until()) return t;
        }
        return t;
    }

    static int Weapons(Building b) => WeaponRules.Products.Sum(p => GameAuthority.StoredCount(b, p.Item));

    static void Clicks()
    {
        LoadData();
        var hut = BuildingDatabase.Get(ForestryRules.WoodcutterHut);
        var house = BuildingDatabase.Get(VillageRules.House);
        Assert.True(BuildingUseRules.InfoWindow(hut) && BuildingUseRules.OpensWindow(hut), "the Holzfällerhütte opens its window (work area)");
        Assert.Equal("ansehen", BuildingUseRules.Verb(hut), "hover: „Holzfällerhütte – ansehen“");
        Assert.Equal("Ansehen", BuildingUseRules.Noun(hut), "hover detail noun");
        Assert.True(BuildingUseRules.OpensWindow(house) && BuildingUseRules.Verb(house) == "ansehen", "a house opens its window (who sleeps inside)");
        Assert.Equal(BuildingUse.None, BuildingUseRules.UseOf(hut), "no storage use (nothing to put in)");
        Assert.False(BuildingUseRules.InfoWindow(BuildingDatabase.Get(FoodRules.Forester)), "the forester keeps its work window");
        // Damaged: the click still opens the window (Shift + click repairs); below 20 % it repairs.
        var b = new Building { Def = hut.Id, Damage = DefenseRules.MaxHealth(hut) * 0.5f };
        Assert.True(DefenseRules.NeedsRepair(b) && !DefenseRules.HeroRepairs(b), "50 %: the window, not the repair");
        b.Damage = DefenseRules.MaxHealth(hut) * 0.9f;
        Assert.True(DefenseRules.HeroRepairs(b), "10 %: a click repairs");
        // Every building type whose window has something to show (store, workers, beds, a work area) is clickable.
        foreach (var def in BuildingDatabase.All)
        {
            bool shows = def.StorageSlots > 0 || def.WorkerSlots > 0 || def.Population > 0 || ForestryRules.AreaMovable(def.Id);
            if (shows) Assert.True(BuildingUseRules.OpensWindow(def), $"{def.Id} ({def.Name}) opens its window on a click");
        }
        // The hut's door: the cell in front of the model front stays free like every entrance.
        Assert.True(EntranceRules.HasEntrance(hut), "the Holzfällerhütte has an entrance");
        var f = Footprint.Of(hut, 10, 10, 0);
        Assert.True(EntranceRules.Cells(f, 0).SequenceEqual(new[] { (11, 9), (12, 9) }), "door cells in front of the middle of the −Z side (4×4, 0.39)");
    }

    static void Rules()
    {
        Assert.False(WeaponRules.CarriesOut(0, 0), "nothing to carry");
        Assert.False(WeaponRules.CarriesOut(2, 3), "two weapons and room: forges on");
        Assert.True(WeaponRules.CarriesOut(WeaponRules.CarryAt, 4), "three weapons: out with them");
        Assert.True(WeaponRules.CarriesOut(1, WeaponRules.CarryFreeSlots), "store nearly full: out");
        LoadData();
        var stored = new Dictionary<string, int>();
        var village = new Dictionary<string, int> { [Wood] = 50, [Stone] = 10 };
        string need = WeaponRules.FetchNeed(i => stored.GetValueOrDefault(i), i => village.GetValueOrDefault(i), null, 10, out int n);
        Assert.True(need == Wood && n >= 2 && n <= 10, $"no iron: wood for a spear first (fewest, list order) – {need} {n}");
        stored[Wood] = 4;
        need = WeaponRules.FetchNeed(i => stored.GetValueOrDefault(i), i => village.GetValueOrDefault(i), null, 10, out n);
        Assert.True(need == Stone && n >= 1, $"wood is there: stone for the spear ({need} {n})");
        village[Stone] = 0;
        village[GearRules.Spear] = 0;
        stored[Wood] = 0;
        need = WeaponRules.FetchNeed(i => stored.GetValueOrDefault(i), i => village.GetValueOrDefault(i), i => i != GearRules.Spear, 10, out n);
        Assert.True(need == Wood && n >= 3, $"spears switched off, no stone: wood for a bow ({need} {n})");
        village[Wood] = 0;
        Assert.Equal(null, WeaponRules.FetchNeed(i => stored.GetValueOrDefault(i), i => village.GetValueOrDefault(i), null, 10, out _), "the stockpile has nothing: nothing to fetch");
        village[Wood] = 50;
        village[GearRules.Spear] = WeaponRules.StockCap;
        village[GearRules.Bow] = WeaponRules.StockCap;
        Assert.Equal(null, WeaponRules.FetchNeed(i => stored.GetValueOrDefault(i), i => village.GetValueOrDefault(i), null, 10, out _), "no iron, spears and bows at the cap: nothing");
    }

    static void InsideAndCarry()
    {
        var (a, smith) = Setup(rotation: 1); // front towards +X
        var f = smith.GetFootprint();
        a.InsertInto(smith, Wood, 10);
        a.InsertInto(smith, Stone, 4);
        a.InsertInto(smith, GearRules.IronBar, 4);
        long id = a.SpawnWorker(Team, f.X1 + 2.0, f.CenterZ);
        var u = a.Units.Get(id);
        var entered = new List<(double X, double Z)>();
        var carried = new List<(string Item, int N, bool Out)>();
        a.WorkplaceEntered += (w, b, inside) => { if (inside && w.Id == id) entered.Add((w.X, w.Z)); };
        a.SmithCarried += (w, b, item, n, o) => carried.Add((item, n, o));
        int forged = 0;
        a.WeaponForged += (b, item) => forged++;
        Run(a, 60, () => u.Activity == UnitActivity.Inside);
        Assert.True(u.Activity == UnitActivity.Inside && entered.Count == 1, "the smith went inside");
        Assert.True(entered[0].X > f.X1 && Math.Abs(entered[0].Z - f.CenterZ) < 1.0, $"through the door of the turned smithy (+X side): at {entered[0].X:0.0},{entered[0].Z:0.0}, footprint X {f.X0}..{f.X1}");
        Assert.True(OccupantRules.IsInside(u, smith.Id), "listed inside (Rausholen)");
        Run(a, 40, () => smith.Food?.Working == true);
        Assert.True(smith.Food?.Working == true && u.Activity == UnitActivity.Inside, "forges inside, the fire glows");
        double t = Run(a, 200, () => carried.Any(c => c.Out));
        Assert.True(forged >= WeaponRules.CarryAt || carried.Any(c => c.Out), $"weapons forged ({forged})");
        Assert.True(carried.Any(c => c.Out && GearRules.IsVillageWeapon(c.Item)), $"came out with weapons after {t:0} s ({string.Join(",", carried)})");
        Assert.True(u.Activity != UnitActivity.Inside && u.Carry != null, "outside with the load");
        string item = u.Carry;
        int before = a.Village.Count(Team, item);
        Run(a, 60, () => u.Carry == null);
        Assert.True(u.Carry == null && a.Village.Count(Team, item) > before, $"the load is in the store ({item}: {before} → {a.Village.Count(Team, item)})");
        Run(a, 60, () => u.Activity == UnitActivity.Inside);
        Assert.True(u.Activity == UnitActivity.Inside && entered.Count >= 2, $"back to the forge (material left: {GameAuthority.StoredCount(smith, Wood)} wood, weapons {Weapons(smith)})");
    }

    static void CarrierFirst()
    {
        // a) A carrier on the way to fetch the weapons (Order Carry, Source = smithy): the smith goes in and forges on.
        var (a, smith) = Setup();
        var f = smith.GetFootprint();
        a.InsertInto(smith, Wood, 10);
        a.InsertInto(smith, Stone, 4);
        a.InsertInto(smith, GearRules.Sword, 1);
        a.InsertInto(smith, GearRules.Spear, 1);
        a.InsertInto(smith, GearRules.Bow, 1);
        long carrier = a.SpawnWorker(Team, -6, -6);
        var c = a.Units.Get(carrier);
        void OnTheWay()
        {
            c.Order = UnitOrder.Carry;
            c.Source = smith.Id;
            c.Target = 0;
        }
        long id = a.SpawnWorker(Team, f.CenterX, f.Z0 - 2.0);
        var u = a.Units.Get(id);
        var carried = new List<(string, int, bool)>();
        a.SmithCarried += (w, b, item, n, o) => { if (w.Id == id) carried.Add((item, n, o)); };
        Run(a, 60, () => u.Activity == UnitActivity.Inside, OnTheWay);
        Assert.True(u.Activity == UnitActivity.Inside && carried.Count == 0, $"carrier on the way: the smith works inside and leaves the weapons ({string.Join(",", carried)})");

        // b) The carriers emptied the smithy before he came to the door: nothing to carry, he goes in.
        (a, smith) = Setup();
        f = smith.GetFootprint();
        a.InsertInto(smith, Wood, 10);
        a.InsertInto(smith, Stone, 4);
        foreach (var w in new[] { GearRules.Sword, GearRules.Spear, GearRules.Bow }) a.InsertInto(smith, w, 1);
        id = a.SpawnWorker(Team, f.CenterX, f.Z0 - 12.0);
        u = a.Units.Get(id);
        carried.Clear();
        a.SmithCarried += (w, b, item, n, o) => { if (w.Id == id) carried.Add((item, n, o)); };
        foreach (var w in new[] { GearRules.Sword, GearRules.Spear, GearRules.Bow }) a.ExtractFrom(smith, it => it == w, 1); // a carrier took them
        Run(a, 60, () => u.Activity == UnitActivity.Inside);
        Assert.True(u.Activity == UnitActivity.Inside && carried.Count == 0, "emptied by a carrier: the smith goes straight in");

        // c) Control: the same three weapons and nobody to fetch them: he carries a load out first.
        (a, smith) = Setup();
        f = smith.GetFootprint();
        a.InsertInto(smith, Wood, 10);
        a.InsertInto(smith, Stone, 4);
        foreach (var w in new[] { GearRules.Sword, GearRules.Spear, GearRules.Bow }) a.InsertInto(smith, w, 1);
        id = a.SpawnWorker(Team, f.CenterX, f.Z0 - 2.0);
        u = a.Units.Get(id);
        carried.Clear();
        a.SmithCarried += (w, b, item, n, o) => { if (w.Id == id) carried.Add((item, n, o)); };
        Run(a, 60, () => carried.Count > 0);
        Assert.True(carried.Count == 1 && carried[0].Item3 && u.Carry != null, "nobody on the way: he carries the weapons out");
    }

    static void Fetch()
    {
        var (a, smith) = Setup();
        var f = smith.GetFootprint();
        a.Village.Add(Team, Wood, 30);
        long id = a.SpawnWorker(Team, f.CenterX, f.Z0 - 2.0);
        var u = a.Units.Get(id);
        var carried = new List<(string Item, int N, bool Out)>();
        a.SmithCarried += (w, b, item, n, o) => carried.Add((item, n, o));
        var forged = new List<string>();
        a.WeaponForged += (b, item) => forged.Add(item);
        double waited = Run(a, WeaponRules.FetchWait - 2, () => carried.Count > 0);
        Assert.True(carried.Count == 0, $"waits for the carriers first ({waited:0} s)");
        Run(a, 60, () => carried.Count > 0);
        Assert.True(carried.Count == 1 && carried[0].Item == Wood && !carried[0].Out && carried[0].N >= 3, $"fetched wood from the stockpile ({string.Join(",", carried)})");
        Assert.True(a.Village.Count(Team, Wood) == 30 - carried[0].N, "taken from the stockpile");
        Run(a, 60, () => GameAuthority.StoredCount(smith, Wood) > 0);
        Assert.True(GameAuthority.StoredCount(smith, Wood) == carried[0].N && u.Carry == null, "brought into the smithy");
        Run(a, 80, () => forged.Count > 0);
        Assert.True(forged.Contains(GearRules.Bow), $"forged a bow from it ({string.Join(",", forged)})");
    }
}
