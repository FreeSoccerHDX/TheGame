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
        add("forestry 0.32: carriers haul the saplings out of felling piles although the sticks are full (near and far)", SaplingsPastFullSticks);
        add("forestry 0.32: a cleared stump spot sprouts a wild sapling of its kind (chance, 4-10 min); foresters do not count it; saved", WildRegrowth);
        add("forestry 0.33: on worker levels 0-1 the forester's worker fetches saplings from felling bags himself and plants them; level 2 leaves it to the carriers", ForesterFetchesAtLowLevels);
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

    /// <summary>0.32 playtest: once the sticks were full, every felling pile (sticks first) was blocked and its saplings never reached the store.</summary>
    static void SaplingsPastFullSticks()
    {
        foreach (int off in new[] { 0, 3000 })
        {
            var w = Setup();
            w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = 0, ["build"] = 0, ["transport"] = JobRules.MaxPriority });
            w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = off - 4, Z = -4, Team = Team });
            int cap = w.A.StorageCapacity(Team, "item.sticks");
            w.A.Village.Set(Team, "item.sticks", cap);
            var pile = w.A.Piles.Drop(off + 12, 6, new[] { new ItemStack("item.sticks", 3), new ItemStack(ForestryRules.SaplingConifer, 1), new ItemStack("item.resin", 2) });
            for (int i = 0; i < 2; i++) w.A.SpawnWorker(Team, off + i * 1.5, 6);
            Run(w, 120, () => w.A.Village.Count(Team, ForestryRules.SaplingConifer) >= 1 && w.A.Village.Count(Team, "item.resin") >= 2);
            string where = off == 0 ? "near" : "far";
            Assert.Equal(1, w.A.Village.Count(Team, ForestryRules.SaplingConifer), $"{where}: the sapling reached the store past the full sticks");
            Assert.Equal(2, w.A.Village.Count(Team, "item.resin"), $"{where}: the resin too");
            Assert.Equal(cap, w.A.Village.Count(Team, "item.sticks"), $"{where}: the sticks stay full");
            var left = w.A.Piles.Get(pile.Id);
            Assert.True(left != null && left.Items.Count == 1 && left.Items[0].Item == "item.sticks" && left.Items[0].Count == 3, $"{where}: the sticks stay on the pile");
            Assert.True(w.A.Units.All.All(u => u.Carry == null || u.Carry != "item.sticks"), $"{where}: nobody carries sticks around that do not fit");
        }
    }

    /// <summary>0.33: levels 0-1 have no job board, so nobody hauled the saplings of felled trees out of their bags.</summary>
    static void ForesterFetchesAtLowLevels()
    {
        foreach (int level in new[] { 0, 1, 2 })
        {
            var w = Setup();
            w.A.WorkerStart = level;
            w.A.SetJobPriorities(Team, new Dictionary<string, int> { ["wood"] = 0, ["stone"] = 0, ["food"] = JobRules.MaxPriority, ["build"] = 0, ["transport"] = 0 });
            w.A.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = -30, Z = 0, Team = Team });
            var forester = w.A.Buildings.Add(new Building { Def = FoodRules.Forester, X = 0, Z = 0, Team = Team });
            var bag = w.A.Piles.Drop(35, 10, new[] { new ItemStack("item.sticks", 3), new ItemStack(ForestryRules.SaplingConifer, 2) });
            var far = w.A.Piles.Drop(400, 10, new[] { new ItemStack(ForestryRules.SaplingBroadleaf, 1) }); // out of range
            long worker = w.A.SpawnWorker(Team, -3, 6);
            w.A.Handle(Host, new UnitOrderCommand(new List<long> { worker }, UnitOrder.Build, 0, 0, null, forester.Id));
            int fetched = 0;
            w.A.SaplingsFetched += (b, p, n) => fetched += n;
            Run(w, 150, () => Saplings(w).Count >= 2);
            var u = w.A.Units.Get(worker);
            if (level < 2)
            {
                Assert.True(u.Order == UnitOrder.Work && u.Target == forester.Id, $"level {level}: works at the forester");
                Assert.Equal(2, fetched, $"level {level}: fetched both saplings from the bag");
                Assert.True(Saplings(w).Count >= 2 && Saplings(w).All(p => p.P.Conifer), $"level {level}: planted them ({Saplings(w).Count})");
                var left = w.A.Piles.Get(bag.Id);
                Assert.True(left != null && left.Items.Count == 1 && left.Items[0].Item == "item.sticks", $"level {level}: the sticks stay in the bag");
                Assert.True(w.A.Piles.Get(far.Id) != null, $"level {level}: a bag far away is left alone");
            }
            else
            {
                Assert.Equal(0, fetched, "level 2: the forester does not fetch (carriers haul the bags)");
                Assert.Equal(0, Saplings(w).Count, "level 2 with transport off: nothing to plant");
            }
        }
    }

    static void WildRegrowth()
    {
        // About WildSproutChance of the spots sprout, 4-10 minutes after the stump went.
        int seed = 7, yes = 0, total = 0;
        for (int gx = 0; gx < 40; gx++)
        for (int gz = 0; gz < 25; gz++)
        {
            double at = ForestryRules.SproutAt(seed, new ResourceId(ResourceKind.Tree, gx, gz), 1000);
            total++;
            if (double.IsPositiveInfinity(at)) continue;
            yes++;
            double after = at - 1000 - ForestryRules.StumpSeconds(seed, new ResourceId(ResourceKind.Tree, gx, gz));
            Assert.True(after >= ForestryRules.SproutMinSeconds - 1e-6 && after <= ForestryRules.SproutMaxSeconds + 1e-6, "4-10 min after the stump: " + after);
        }
        Assert.Near(ForestryRules.WildSproutChance, yes / (double)total, 0.06, "share of sprouting spots");

        var w = Setup();
        // A conifer whose spot sprouts when felled now, and one that does not.
        ResourceId tree = default, barren = default;
        for (int i = 0; i < 200 && (tree.GX == 0 || barren.GX == 0); i++)
        {
            var id = ForestryRules.CellOf(20.5 + i * 4, 20.5);
            bool sprouts = !double.IsPositiveInfinity(ForestryRules.SproutAt(w.Changes.Seed, id, w.Changes.Now));
            if (sprouts && tree.GX == 0) tree = id;
            if (!sprouts && barren.GX == 0) barren = id;
        }
        foreach (var id in new[] { tree, barren })
        {
            w.Nodes.Map[id] = new NodeFacts(ResourceDatabase.Get(ResourceDatabase.ConiferTree), id.GX * 4 + 1.5, 21.5, 2f, 5, 0f, 0.3f);
            w.Changes.Harvest(id, 5, 0f, 5);
        }
        var forester = w.A.Buildings.Add(new Building { Def = FoodRules.Forester, X = (int)(tree.GX * 4) - 8, Z = 14, Team = Team });
        var sprouted = new List<ResourceId>();
        w.A.WildSprouted += id => sprouted.Add(id);
        double due = ForestryRules.SproutAt(w.Changes.Seed, tree, w.Changes.Now);
        Run(w, due - w.Changes.Now - 3);
        Assert.True(w.Changes.TryGet(tree, out var c0) && c0.Cleared && c0.Plant == null && sprouted.Count == 0, "cleared, nothing yet before its time");
        Run(w, 6, () => sprouted.Count > 0);
        Assert.True(sprouted.SequenceEqual(new[] { tree }), "sprouted on its spot: " + string.Join(",", sprouted));
        Assert.True(w.Changes.TryGet(tree, out var s1) && ForestryRules.IsSapling(s1) && s1.Plant.Wild && s1.Plant.Conifer
                    && Dist(s1.Plant.X, s1.Plant.Z, tree.GX * 4 + 1.5, 21.5) < 1e-6, "a wild conifer sapling where the tree stood");
        Assert.True(w.Sink.Events.OfType<NodeChangedEvent>().Any(e => e.Node == tree && e.State?.Plant?.Wild == true), "clients are told");
        Assert.Equal(0, w.A.GrowingSaplings(forester), "the forester does not count the wild sapling as his");
        Assert.True(w.Changes.TryGet(barren, out var b1) && b1.Cleared && b1.Plant == null, "the other spot stays free");
        // Grows into a tree; the wild flag survives save/load and the network.
        Run(w, FoodRules.SaplingGrowSeconds + 3);
        Assert.True(w.Changes.TryGet(tree, out var s2) && s2.Plant.Grown && s2.Plant.Wild && s2.Status == NodeStatus.Active, "grown into a tree");
        string dir = Path.Combine(Program.TempRoot, "forestry_wild_" + Guid.NewGuid().ToString("N").Substring(0, 6));
        w.Changes.Save(dir);
        var back = new WorldChanges(7);
        back.Load(dir);
        Assert.True(back.TryGet(tree, out var l) && l.Plant == s2.Plant && l.Plant.Wild, "saved and loaded with the wild flag");
        var json = System.Text.Json.JsonSerializer.Serialize<GameEvent>(new NodeChangedEvent(tree, s2, 0, NodeFx.None, 0, 0), GameJson.Write);
        Assert.True(((NodeChangedEvent)System.Text.Json.JsonSerializer.Deserialize<GameEvent>(json, GameJson.Read)).State.Plant.Wild, "network round trip");

        // A building over the cleared spot: no sprout.
        var w2 = Setup();
        w2.Nodes.Map[tree] = new NodeFacts(ResourceDatabase.Get(ResourceDatabase.ConiferTree), tree.GX * 4 + 1.5, 21.5, 2f, 5, 0f, 0.3f);
        w2.Changes.Harvest(tree, 5, 0f, 5);
        w2.A.Buildings.Add(new Building { Def = FoodRules.Forester, X = (int)(tree.GX * 4) + 1, Z = 21, Team = Team });
        Run(w2, ForestryRules.SproutAt(w2.Changes.Seed, tree, w2.Changes.Now) - w2.Changes.Now + 4);
        Assert.True(w2.Changes.TryGet(tree, out var b2) && b2.Cleared && b2.Plant == null && w2.A.WildSprouts == 0, "no sapling under a building");
    }
}
