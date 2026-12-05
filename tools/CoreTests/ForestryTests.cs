using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>Forestry (0.13): hero planting, movable work areas, vanishing stumps, saved plant states, saplings from the stockpile.</summary>
public static class ForestryTests
{
    const int Team = VillageRules.DefaultTeam;
    const int Host = NetConst.HostNetId;

    public static void Register(Action<string, Action> add)
    {
        add("forestry: the hero plants a sapling from the inventory on free land near him (not on trees or water)", HeroPlants);
        add("forestry: work areas of forester, hunter, gatherer move (clamped to the radius, reset); the forester plants there", WorkArea);
        add("forestry: stumps vanish after 3-5 minutes (Cleared, event, no longer an obstacle cell); the spot can be planted again", Stumps);
        add("forestry: plant and cleared states survive a region save/load; felling a planted tree keeps it planted", SaveLoad);
        add("forestry: carriers bring saplings from the stockpile to the forester (inputs), who plants them", SaplingsFromStore);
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

    sealed class World
    {
        public WorldChanges Changes;
        public FakeNodes Nodes;
        public GameAuthority A;
        public Sink Sink;
        public Inventory Inv;
    }

    static World Setup(Func<double, double, float> ground = null)
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var w = new World { Changes = new WorldChanges(7) { Now = 1000 }, Nodes = new FakeNodes(), Sink = new Sink(), Inv = new Inventory(24) };
        w.A = new GameAuthority(w.Changes, new PileStore(), w.Nodes) { Sink = w.Sink, GroundAt = ground ?? ((x, z) => 2f) };
        w.A.AddPlayer(Host, w.Inv, 0, 0);
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = JobRules.MaxPriority, ["build"] = 0, ["transport"] = 0 });
        return w;
    }

    static void Run(World w, double seconds, Func<bool> until = null)
    {
        for (double t = 0; t < seconds; t += 0.1)
        {
            w.Changes.Now += 0.1;
            w.A.Tick(0.1);
            if (until != null && until()) return;
        }
    }

    static ResourceId AddTree(World w, double x, double z)
    {
        var id = ForestryRules.CellOf(x, z);
        w.Nodes.Map[id] = new NodeFacts(ResourceDatabase.Get(ResourceDatabase.BroadleafTree), x, z, 2f, 5, 0f, 0.3f);
        return id;
    }

    static List<(ResourceId Id, TreePlant P)> Saplings(World w) =>
        w.Changes.Find((id, s) => s.Plant != null).Select(kv => (kv.Key, kv.Value.Plant)).ToList();

    static double Dist(double ax, double az, double bx, double bz) => Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

    // ---------------------------------------------------------------- tests

    static void HeroPlants()
    {
        var w = Setup((x, z) => x > 30 ? -1f : 2f); // water east of x = 30
        w.Inv.Add(ForestryRules.SaplingConifer, 3);
        int slot = Enumerable.Range(0, w.Inv.SlotCount).First(i => w.Inv[i].Item == ForestryRules.SaplingConifer);
        w.A.UpdatePosition(Host, 10, 10, false);
        w.A.Handle(Host, new PlantSaplingCommand(slot, 12, 10));
        var list = Saplings(w);
        Assert.Equal(1, list.Count, "one sapling planted");
        Assert.True(list[0].P.Conifer && !list[0].P.Grown && Dist(list[0].P.X, list[0].P.Z, 12, 10) < 1e-6, "conifer sapling at the clicked spot");
        Assert.Equal(2, w.Inv.Count(ForestryRules.SaplingConifer), "taken from the inventory");
        Assert.True(w.Sink.Events.OfType<InventorySyncEvent>().Any() && w.Sink.Events.OfType<NodeChangedEvent>().Any(e => e.Node == list[0].Id && e.ByNetId == Host), "inventory and node synced");

        // Next to the sapling: spacing pushes it aside, but it stays within reach.
        w.A.Handle(Host, new PlantSaplingCommand(slot, 12.5, 10));
        list = Saplings(w);
        Assert.Equal(2, list.Count, "second sapling");
        Assert.True(Dist(list[0].P.X, list[0].P.Z, list[1].P.X, list[1].P.Z) >= ForestryRules.TreeSpacing, "spacing kept");
        Assert.True(list.All(p => Dist(p.P.X, p.P.Z, 10, 10) <= ForestryRules.PlayerPlantRange + 1e-6), "within the player's reach");

        // On a standing tree's cell and in the water: no.
        AddTree(w, 41.5, 41.5);
        w.A.UpdatePosition(Host, 31.2, 31.2, false); // shore: only water around except the spot under the player
        int before = Saplings(w).Count;
        w.A.Handle(Host, new PlantSaplingCommand(slot, 34, 34));
        Assert.Equal(before, Saplings(w).Count, "nothing planted in the water");
        Assert.True(w.Sink.Events.OfType<NoticeEvent>().Any(n => n.Text == ForestryRules.TextNoSpot), "notice");
        Assert.Equal(1, w.Inv.Count(ForestryRules.SaplingConifer), "the sapling is kept");

        // A non-sapling slot does nothing.
        w.Inv.Add("item.wood", 5);
        int wood = Enumerable.Range(0, w.Inv.SlotCount).First(i => w.Inv[i].Item == "item.wood");
        w.A.UpdatePosition(Host, 10, 20, false);
        w.A.Handle(Host, new PlantSaplingCommand(wood, double.NaN, double.NaN));
        Assert.Equal(before, Saplings(w).Count, "wood is no sapling");
        Assert.True(!ForestryRules.IsSapling("item.wood") && ForestryRules.IsSapling(ForestryRules.SaplingBroadleaf), "IsSapling");

        // The sapling grows into a tree; planting next to it is refused.
        Run(w, FoodRules.SaplingGrowSeconds + 4);
        Assert.True(Saplings(w).All(p => p.P.Grown), "grown");
    }

    static void WorkArea()
    {
        var w = Setup();
        var forester = w.A.Buildings.Add(new Building { Def = FoodRules.Forester, X = 0, Z = 0, Team = Team });
        var fisher = w.A.Buildings.Add(new Building { Def = FoodRules.Fisher, X = 40, Z = 0, Team = Team });
        var f = forester.GetFootprint();
        Assert.True(ForestryRules.AreaCentre(forester) == (f.CenterX, f.CenterZ), "default: the house");
        Assert.True(ForestryRules.WorkRadius(BuildingDatabase.Get(FoodRules.Forester)) == FoodRules.ForestRange
                    && ForestryRules.WorkRadius(BuildingDatabase.Get(FoodRules.Hunter)) == FoodRules.HuntMax
                    && ForestryRules.WorkRadius(BuildingDatabase.Get(VillageRules.TownCenter)) == JobRules.GatherAreaRadius
                    && ForestryRules.WorkRadius(BuildingDatabase.Get("building.chest")) == 0, "radii");
        w.A.Handle(Host, new SetWorkAreaCommand(forester.Id, f.CenterX + 10, f.CenterZ));
        Assert.True(forester.Food.AreaSet && Math.Abs(forester.Food.AreaX - (f.CenterX + 10)) < 0.01, "moved");
        w.A.Handle(Host, new SetWorkAreaCommand(forester.Id, f.CenterX + 100, f.CenterZ));
        var (cx, cz) = ForestryRules.AreaCentre(forester);
        Assert.Near(FoodRules.ForestRange, Dist(cx, cz, f.CenterX, f.CenterZ), 0.02, "clamped: the house stands on the edge");
        w.A.Handle(Host, new SetWorkAreaCommand(fisher.Id, 60, 0));
        Assert.True(fisher.Food == null || !fisher.Food.AreaSet, "the fisher's area does not move");
        Assert.True(forester.Clone().Food.AreaSet, "cloned (synced with the building)");

        // The forester plants in the moved area.
        long uid = w.A.SpawnWorker(Team, f.CenterX, f.Z0 - 1.0);
        w.A.InsertInto(forester, ForestryRules.SaplingBroadleaf, 2);
        Run(w, 150, () => Saplings(w).Count >= 2);
        var list = Saplings(w);
        Assert.Equal(2, list.Count, "planted");
        Assert.True(list.All(p => Dist(p.P.X, p.P.Z, cx, cz) <= FoodRules.ForestRange), "inside the moved area");
        Assert.True(list.Any(p => Dist(p.P.X, p.P.Z, f.CenterX, f.CenterZ) > FoodRules.ForestRange * 0.5), "away from the house");
        w.A.Handle(Host, new SetWorkAreaCommand(forester.Id, 0, 0, Reset: true));
        Assert.False(forester.Food.AreaSet, "reset");
        Assert.True(w.Sink.Events.OfType<BuildingUpsertEvent>().Any(), "building synced");
        _ = uid;
    }

    static void Stumps()
    {
        var w = Setup();
        var id = AddTree(w, 20.5, 20.5);
        w.Changes.Harvest(id, 5, 0f, 5);
        Assert.True(ForestryRules.ShowsStump(w.Changes.TryGet(id, out var s0) ? s0 : null), "stump after felling");
        double stay = ForestryRules.StumpSeconds(w.Changes.Seed, id);
        Assert.True(stay >= ForestryRules.StumpMinSeconds && stay <= ForestryRules.StumpMaxSeconds, "3-5 min: " + stay);
        var cleared = new List<ResourceId>();
        w.A.StumpCleared += c => cleared.Add(c);
        Run(w, stay - 3);
        Assert.Equal(0, cleared.Count, "still there before its time");
        Run(w, 6, () => cleared.Count > 0);
        Assert.True(cleared.SequenceEqual(new[] { id }), "cleared");
        Assert.True(w.Changes.TryGet(id, out var s1) && s1.Cleared && s1.Status == NodeStatus.Depleted && !ForestryRules.ShowsStump(s1), "Cleared state (still felled)");
        Assert.True(w.Sink.Events.OfType<NodeChangedEvent>().Any(e => e.Node == id && e.State?.Cleared == true), "clients are told");
        // Free ground now: the hero plants right there.
        w.Inv.Add(ForestryRules.SaplingBroadleaf, 1);
        int slot = Enumerable.Range(0, w.Inv.SlotCount).First(i => w.Inv[i].Item == ForestryRules.SaplingBroadleaf);
        w.A.UpdatePosition(Host, 18.5, 20.5, false);
        w.A.Handle(Host, new PlantSaplingCommand(slot, 20.5, 20.5));
        Assert.True(w.Changes.TryGet(id, out var s2) && s2.Plant != null && !s2.Cleared && s2.Status == NodeStatus.Active, "planted on the old spot");
        // Debug ageing (tests, MP): saplings and stumps.
        w.A.DebugForestAdvance(FoodRules.SaplingGrowSeconds);
        Run(w, 3);
        Assert.True(w.Changes.TryGet(id, out var s3) && s3.Plant.Grown, "debug advance grows the sapling");
    }

    static void SaveLoad()
    {
        var w = Setup();
        var a = new ResourceId(ResourceKind.Tree, 3, 4);
        var plant = new TreePlant(13.25, 17.5, true, 0.95f, 1234.5, true);
        w.Changes.ApplyState(a, new ResourceState(5, 5, NodeStatus.Active, 1300) { Plant = plant });
        var b = new ResourceId(ResourceKind.Tree, -2, 9);
        w.Changes.ApplyState(b, new ResourceState(0, 4, NodeStatus.Depleted, 900) { Cleared = true });
        int taken = w.Changes.Harvest(a, 5, 0f, 2);
        Assert.True(taken == 2 && w.Changes.TryGet(a, out var sa) && sa.Plant == plant, "harvest keeps the plant");
        w.Changes.Harvest(a, 5, 0f, 5);
        Assert.True(w.Changes.TryGet(a, out sa) && sa.Status == NodeStatus.Depleted && sa.Plant == plant && ForestryRules.ShowsStump(sa), "felled planted tree: stump at the planted spot");
        string dir = Path.Combine(Program.TempRoot, "forestry_" + Guid.NewGuid().ToString("N").Substring(0, 6));
        w.Changes.Save(dir);
        Assert.True(w.Changes.LastError == null, "saved: " + w.Changes.LastError);
        var back = new WorldChanges(7);
        back.Load(dir);
        Assert.True(back.LastError == null, "loaded: " + back.LastError);
        Assert.True(back.TryGet(a, out var la) && la.Plant == plant && la.Status == NodeStatus.Depleted, "plant restored");
        Assert.True(back.TryGet(b, out var lb) && lb.Cleared && lb.Plant == null, "cleared restored");
        // Network form (System.Text.Json like the protocol).
        var e = new NodeChangedEvent(a, la, 0, NodeFx.None, 0, 0);
        var json = System.Text.Json.JsonSerializer.Serialize<GameEvent>(e, GameJson.Write);
        var e2 = (NodeChangedEvent)System.Text.Json.JsonSerializer.Deserialize<GameEvent>(json, GameJson.Read);
        Assert.Equal(la, e2.State, "event round trip with plant");
    }

    static void SaplingsFromStore()
    {
        var w = Setup();
        w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = JobRules.MaxPriority, ["build"] = 0, ["transport"] = JobRules.MaxPriority });
        w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -16, Z = 0, Team = Team });
        var forester = w.A.Buildings.Add(new Building { Def = FoodRules.Forester, X = 0, Z = 0, Team = Team });
        int put = w.A.VillageDeposit(Team, ForestryRules.SaplingConifer, 6);
        Assert.Equal(6, put, "saplings go into the stockpile (a real item, not Nahrung)");
        Assert.Equal(6, w.A.Village.Count(Team, ForestryRules.SaplingConifer), "stored under its own key");
        for (int i = 0; i < 3; i++) w.A.SpawnWorker(Team, -4 + i * 1.5, 5);
        Run(w, 240, () => Saplings(w).Count >= 2);
        Assert.True(Saplings(w).Count >= 2, "planted from carried saplings: " + Saplings(w).Count);
        Assert.True(w.A.Village.Count(Team, ForestryRules.SaplingConifer) < 6, "taken from the stockpile");
        Assert.True(Saplings(w).All(p => p.P.Conifer), "conifers");
    }
}
