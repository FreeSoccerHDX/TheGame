using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>
/// 0.38 (agent F): the work area radius of forester, hunter, gatherer and Holzfällerhütte (6 m to the level's maximum,
/// +25 % per upgrade level, the centre at most the maximum away, saved and synced; workers stay inside); saplings only on
/// even ground (planting by hand, by the forester, a sprouting bag).
/// </summary>
public static class Area38Tests
{
    const int Team = VillageRules.DefaultTeam;
    const int Host = NetConst.HostNetId;

    public static void Register(Action<string, Action> add)
    {
        add("0.38: work area radius – max grows +25 % per level, set radius clamped (6 m..max, whole metres), the centre up to the MAX radius away", RadiusRules);
        add("0.38: SetWorkRadiusCommand – own team only, synced, saved (sync = capture), old saves = max; the forester plants only inside the small circle", RadiusCommand);
        add("0.38: the Holzfällerhütte can be upgraded (level 3 needs iron bars) and its area grows; automatic woodcutters keep to the set radius", HutRadius);
        add("0.38: saplings only on even ground – hand planting says why, the forester skips the slope, a bag on a slope does not sprout", EvenGround);
    }

    sealed class FakeNodes : INodeLookup
    {
        public readonly Dictionary<ResourceId, NodeFacts> Map = new();
        public bool TryGet(ResourceId id, out NodeFacts facts) => Map.TryGetValue(id, out facts);
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) =>
            Map.Where(kv => Math.Sqrt((kv.Value.X - x) * (kv.Value.X - x) + (kv.Value.Z - z) * (kv.Value.Z - z)) <= radius + kv.Value.ReachRadius)
               .Select(kv => (kv.Key, kv.Value)).ToList();
    }

    sealed class Sink : IEventSink
    {
        public readonly List<GameEvent> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add(e);
        public void Broadcast(GameEvent e) => Events.Add(e);
    }

    static (GameAuthority A, Sink S, Inventory Inv, FakeNodes Nodes) Setup(Func<double, double, float> ground = null, double px = 0)
    {
        Program.LoadRealData();
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var s = new Sink();
        var inv = new Inventory(24);
        var nodes = new FakeNodes();
        var a = new GameAuthority(new WorldChanges(7) { Now = 1000 }, new PileStore(), nodes) { Sink = s, GroundAt = ground ?? ((x, z) => 2f) };
        a.AddPlayer(Host, inv, px, 0);
        a.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = JobRules.MaxPriority, ["build"] = 0, ["transport"] = 0 });
        return (a, s, inv, nodes);
    }

    static void Run(GameAuthority a, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.1)
        {
            a.Changes.Now += 0.1;
            a.Tick(0.1);
            if (until != null && until()) return;
        }
    }

    static double Dist(double ax, double az, double bx, double bz) => Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

    static void RadiusRules()
    {
        Program.LoadRealData();
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var hut = new Building { Def = ForestryRules.WoodcutterHut, X = 0, Z = 0, Team = Team };
        double baseR = ForestryRules.WoodcutterRange;
        Assert.Near(baseR, ForestryRules.MaxAreaRadius(hut), 1e-9, "level 1: the base radius");
        hut.Tier = 1;
        Assert.Near(baseR * 1.25, ForestryRules.MaxAreaRadius(hut), 1e-9, "level 2: +25 %");
        hut.Tier = 2;
        Assert.Near(baseR * 1.5, ForestryRules.MaxAreaRadius(hut), 1e-9, "level 3: +50 %");
        Assert.Near(baseR * 1.5, ForestryRules.AreaRadius(hut), 1e-9, "nothing set: the maximum");
        hut.Food = new FoodState { AreaRadius = 8 };
        Assert.Near(8, ForestryRules.AreaRadius(hut), 1e-9, "set radius");
        Assert.Near(ForestryRules.MinAreaRadius, ForestryRules.ClampRadius(hut, 2), 1e-9, "at least 6 m");
        Assert.Near(baseR * 1.5, ForestryRules.ClampRadius(hut, 500), 1e-9, "at most the maximum");
        Assert.Near(9, ForestryRules.ClampRadius(hut, 8.6), 1e-9, "whole metres");
        // Centre: up to the MAXIMUM radius from the building's middle, whatever radius is set.
        var f = hut.GetFootprint();
        var (x, z) = ForestryRules.ClampCentre(hut, f.CenterX + baseR * 1.4, f.CenterZ);
        Assert.Near(f.CenterX + baseR * 1.4, x, 1e-9, "a small circle may lie far from the hut (inside the max)");
        (x, z) = ForestryRules.ClampCentre(hut, f.CenterX, f.CenterZ - 500);
        Assert.Near(baseR * 1.5, Dist(x, z, f.CenterX, f.CenterZ), 1e-6, "clamped to the maximum radius");
        hut.Tier = 0;
        hut.Food.AreaRadius = 25;
        Assert.Near(baseR, ForestryRules.AreaRadius(hut), 1e-9, "a set radius above the level's max counts as the max");
        // Only the four movable areas.
        Assert.Near(ForestryRules.WorkRadius(BuildingDatabase.Get(FoodRules.Fisher)), ForestryRules.AreaRadius(new Building { Def = FoodRules.Fisher, Tier = 2, Food = new FoodState { AreaRadius = 6 } }), 1e-9, "the fisher keeps its radius");
        var hunter = new Building { Def = FoodRules.Hunter, Tier = 1 };
        Assert.Near(FoodRules.HuntMax * 1.25, ForestryRules.MaxAreaRadius(hunter), 1e-9, "hunter grows too");
    }

    static void RadiusCommand()
    {
        var (a, s, _, _) = Setup();
        var forester = a.Buildings.Add(new Building { Def = FoodRules.Forester, X = 0, Z = 0, Team = Team });
        var other = a.Buildings.Add(new Building { Def = FoodRules.Gatherer, X = 30, Z = 0, Team = Team + 5 });
        var fisher = a.Buildings.Add(new Building { Def = FoodRules.Fisher, X = 60, Z = 0, Team = Team });
        a.Handle(Host, new SetWorkRadiusCommand(forester.Id, 8));
        Assert.Near(8, ForestryRules.AreaRadius(forester), 1e-9, "radius 8 set");
        Run(a, 0.5);
        Assert.True(s.Events.OfType<BuildingUpsertEvent>().Any(e => e.Building.Id == forester.Id && e.Building.Food?.AreaRadius == 8), "synced with the building");
        a.Handle(Host, new SetWorkRadiusCommand(other.Id, 8));
        Assert.True(other.Food == null || other.Food.AreaRadius == 0, "another team's building: refused");
        a.Handle(Host, new SetWorkRadiusCommand(fisher.Id, 8));
        Assert.True(fisher.Food == null || fisher.Food.AreaRadius == 0, "the fisher has no movable area");
        // The centre may go to the max radius although the circle is small: the house lies outside the circle.
        var f = forester.GetFootprint();
        a.Handle(Host, new SetWorkAreaCommand(forester.Id, f.CenterX + FoodRules.ForestRange - 1, f.CenterZ));
        var (cx, cz) = ForestryRules.AreaCentre(forester);
        Assert.True(Dist(cx, cz, f.CenterX, f.CenterZ) > ForestryRules.AreaRadius(forester) + 2, "the house lies outside the small circle");
        a.Handle(Host, new SetWorkAreaCommand(forester.Id, f.CenterX + 300, f.CenterZ));
        (cx, cz) = ForestryRules.AreaCentre(forester);
        Assert.Near(FoodRules.ForestRange, Dist(cx, cz, f.CenterX, f.CenterZ), 0.02, "clamped to the max radius");
        // Saved (sync = capture) and loaded; an old building without the field = max.
        string dir = Program.NewTempFolder("area38_save"), cap = Program.NewTempFolder("area38_cap");
        a.Buildings.Save(dir);
        Assert.True(a.Buildings.CaptureSave(cap).Content().SequenceEqual(File.ReadAllBytes(Path.Combine(dir, BuildingStore.FileName))), "sync save = capture");
        var back = new BuildingStore();
        back.Load(dir);
        Assert.Near(8, ForestryRules.AreaRadius(back.Get(forester.Id)), 1e-9, "radius loaded");
        Assert.Near(FoodRules.ForestRange, ForestryRules.AreaRadius(new Building { Def = FoodRules.Forester, Food = new FoodState() }), 1e-9, "old save: the maximum");
        // Max again: stored as 0 (grows with the level).
        a.Handle(Host, new SetWorkRadiusCommand(forester.Id, 99));
        Assert.True(forester.Food.AreaRadius == 0 && ForestryRules.AreaRadius(forester) == FoodRules.ForestRange, "the maximum is stored as 0");
        // The forester plants only inside the small circle.
        a.Handle(Host, new SetWorkRadiusCommand(forester.Id, 6));
        a.SpawnWorker(Team, f.CenterX, f.Z0 - 1.0);
        a.InsertInto(forester, ForestryRules.SaplingBroadleaf, 3);
        Run(a, 240, () => a.Changes.Find((id, st) => st.Plant != null).Count >= 3);
        var planted = a.Changes.Find((id, st) => st.Plant != null).Select(kv => kv.Value.Plant).ToList();
        Assert.True(planted.Count >= 2, $"planted ({planted.Count})");
        Assert.True(planted.All(p => Dist(p.X, p.Z, cx, cz) <= 6.01), "every sapling inside the 6 m circle");
        Assert.Equal(planted.Count, a.GrowingSaplings(forester), "counted in the small area");
    }

    static void HutRadius()
    {
        var (a, _, _, nodes) = Setup();
        var def = BuildingDatabase.Get(ForestryRules.WoodcutterHut);
        Assert.True(UpgradeRules.CanUpgrade(def), "the Holzfällerhütte can be upgraded");
        Assert.True(UpgradeRules.Cost(def, 3).Any(c => c.Item == GearRules.IronBar), "level 3 needs iron bars");
        var hut = a.Buildings.Add(new Building { Def = def.Id, X = 0, Z = 0, Team = Team });
        string text = UpgradeRules.EffectText(hut, def);
        Assert.True(text.Contains("Arbeitsbereich bis 20 m → 25 m"), $"upgrade preview shows the bigger area ({text})");
        Assert.True(UpgradeRules.WorkerSlots(hut, def) == 0 && UpgradeRules.StorageSlots(hut, def) == 0, "still nobody employed, no store");
        var f = hut.GetFootprint();
        Assert.True(a.TreeAllowed(Team, f.CenterX + 15, f.CenterZ, auto: true), "max radius: a tree 15 m away is in the area");
        a.Handle(Host, new SetWorkRadiusCommand(hut.Id, 8));
        Run(a, 1.5);
        Assert.False(a.TreeAllowed(Team, f.CenterX + 15, f.CenterZ, auto: true), "radius 8: the tree 15 m away is outside");
        Assert.True(a.TreeAllowed(Team, f.CenterX + 6, f.CenterZ, auto: true), "radius 8: 6 m away is inside");
        hut.Tier = 1;
        Assert.Near(25, ForestryRules.MaxAreaRadius(hut), 1e-9, "level 2: 25 m");
        _ = nodes;
    }

    static void EvenGround()
    {
        // A slope east of x = 10 (0.5 m per metre); flat west of it.
        float Ground(double x, double z) => x <= 10 ? 2f : 2f + (float)(x - 10) * 0.5f;
        Assert.True(ForestryRules.EvenGround(Ground, 0, 0), "flat ground is even");
        Assert.False(ForestryRules.EvenGround(Ground, 20, 0), "the slope is not");
        Assert.True(ForestryRules.EvenGround((x, z) => 2f + (float)x * 0.2f, 0, 0), "a gentle slope (0.2 m over 1 m) is fine");
        var (a, s, inv, _) = Setup(Ground, 30);
        // Hand planting on the slope: nothing within reach is even – the notice says why.
        inv.Add(ForestryRules.SaplingBroadleaf, 2);
        int slot = Enumerable.Range(0, inv.SlotCount).First(i => inv[i].Item == ForestryRules.SaplingBroadleaf);
        a.Handle(Host, new PlantSaplingCommand(slot, double.NaN, double.NaN));
        Assert.Equal(2, inv.Count(ForestryRules.SaplingBroadleaf), "not planted on the slope");
        Assert.True(s.Events.OfType<NoticeEvent>().Any(n => n.Text == ForestryRules.TextUneven), "notice „Boden zu uneben“");
        Assert.False(a.PlantSpotOk(ForestryRules.CellOf(20, 0), 20, 0, null), "the forester's spot test refuses the slope");
        Assert.True(a.PlantSpotOk(ForestryRules.CellOf(2, 2), 2, 2, null), "and takes flat ground");
        // A bag with a sapling on the slope does not take root.
        a.Piles.Drop(24, 0, new[] { new ItemStack(ForestryRules.SaplingConifer, 1) });
        int sprouted = a.DebugSprout(24, 0, 2);
        Assert.Equal(0, sprouted, "a bag on the slope stays an item");
    }
}
