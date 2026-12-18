using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.38 (agent F): the Holzfällerhütte (and every building with something to show) opens its window on a click; the
/// hut has a door; the smith works inside the Waffenschmiede and carries nothing himself: carriers bring material and fetch
/// each weapon.
/// </summary>
public static class Smith38Tests
{
    const int Team = VillageRules.DefaultTeam;
    const string Wood = "item.wood", Stone = "item.stone";

    public static void Register(Action<string, Action> add)
    {
        add("0.38: click – Holzfällerhütte and houses open a window (hover verb), a damaged one too; every building with something to show is clickable; the hut has a door", Clicks);
        add("0.38: the smith goes inside to forge (hidden) at the door of a turned smithy and stays there; a carrier brings each weapon to the store", InsideAndCarry);
        add("0.38: the smith carries nothing: without carriers he forges until nothing is left and waits with a reason", NoCarrying);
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
        a.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = JobRules.MaxPriority, ["transport"] = transport ? JobRules.MaxPriority : 0, ["craft"] = JobRules.MaxPriority });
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

    static void InsideAndCarry()
    {
        var (a, smith) = Setup(rotation: 1, transport: true); // front towards +X
        var f = smith.GetFootprint();
        a.InsertInto(smith, Wood, 10);
        a.InsertInto(smith, Stone, 4);
        a.InsertInto(smith, GearRules.IronBar, 4);
        long id = a.SpawnWorker(Team, f.X1 + 2.0, f.CenterZ);
        var u = a.Units.Get(id);
        var entered = new List<(double X, double Z)>();
        var carried = new List<(string Item, int N, bool Out)>();
        a.WorkplaceEntered += (w, b, inside) => { if (inside && w.Id == id) entered.Add((w.X, w.Z)); };
        a.GoodsCarried += (w, b, item, n, o) => { if (w.Id != id) carried.Add((item, n, o)); };
        int forged = 0;
        a.WeaponForged += (b, item) => forged++;
        Run(a, 60, () => u.Activity == UnitActivity.Inside);
        Assert.True(u.Activity == UnitActivity.Inside && entered.Count == 1, "the smith went inside");
        Assert.True(entered[0].X > f.X1 && Math.Abs(entered[0].Z - f.CenterZ) < 1.0, $"through the door of the turned smithy (+X side): at {entered[0].X:0.0},{entered[0].Z:0.0}, footprint X {f.X0}..{f.X1}");
        Assert.True(OccupantRules.IsInside(u, smith.Id), "listed inside (Rausholen)");
        Run(a, 40, () => smith.Food?.Working == true);
        Assert.True(smith.Food?.Working == true && u.Activity == UnitActivity.Inside, "forges inside, the fire glows");
        a.SpawnWorker(Team, -4, -6);
        bool smithCarried = false;
        Run(a, 200, () => WeaponRules.Products.Sum(p => a.Village.Count(Team, p.Item)) >= 2, () => smithCarried |= u.CarryCount > 0);
        Assert.True(carried.Count(c => c.Out && GearRules.IsVillageWeapon(c.Item) && c.N == 1) >= 2, $"a carrier fetches each weapon at once ({string.Join(",", carried)}, {forged} forged)");
        Assert.True(!smithCarried && entered.Count == 1, "the smith stays inside and carries nothing");
    }

    static void NoCarrying()
    {
        var (a, smith) = Setup();
        var f = smith.GetFootprint();
        a.Village.Add(Team, Wood, 30);
        a.InsertInto(smith, Wood, 3);
        var u = a.Units.Get(a.SpawnWorker(Team, f.CenterX, f.Z0 - 2.0));
        int forged = 0;
        bool carried = false;
        a.WeaponForged += (b, item) => forged++;
        Run(a, 120, null, () => carried |= u.CarryCount > 0);
        Assert.True(forged == 1 && Weapons(smith) == 1, $"one bow from 3 wood, it stays in the smithy ({forged})");
        Assert.True(!carried && a.Village.Count(Team, Wood) == 30 && u.Order == UnitOrder.Work, "he stays and fetches nothing");
        Assert.Equal(TransportRules.TextInputEmpty, u.WaitReason, "and says that a carrier is missing");
    }
}
