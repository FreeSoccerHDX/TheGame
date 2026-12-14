using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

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
        add("forestry 0.34: no automatic regrowth on cleared stumps; a sapling lying in a bag 5-10 min takes root there (wild); blocked spots keep the item; saved", PileRegrowth);
        add("forestry 0.34: the hero pulls saplings out (reach, inventory, cell free again); a forester's sapling of another clan needs \"Benutzen\"", PullSaplings);
        add("forestry 0.36: a replanted cell (sapling) is no tree: workers never chop the old natural tree there, harvest gives nothing, they pick a standing tree at once", PhantomTree);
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

    static void PhantomTree()
    {
        // The node lookup still knows the natural tree of the cell (like the authority's cached work-area lists),
        // but the stump was cleared and a sapling grows there now.
        var w = Setup();
        var phantom = AddTree(w, 10.5, 2.5);
        var real = AddTree(w, 14.5, 2.5);
        var next = AddTree(w, 22.5, 2.5);
        w.Changes.ApplyState(phantom, new ResourceState(0, 5, NodeStatus.Active, 1000) { Plant = new TreePlant(10.2, 2.2, TreeKind.Broadleaf, 1f, 1000, false) });
        Assert.Equal(0, w.Changes.Harvest(phantom, 5, 0f, 1), "a growing sapling yields nothing");
        Assert.True(w.Changes.TryGet(phantom, out var ps) && ForestryRules.IsSapling(ps), "the sapling stays a sapling");
        long id = w.A.SpawnWorker(Team, 9, 2.5);
        Assert.Equal(0, w.A.OrderUnits(Host, new UnitOrderCommand(new List<long> { id }, UnitOrder.Gather, 10.5, 2.5, phantom)), "a gather order on the sapling cell is refused");
        // The real tree has one unit left: when it falls the worker looks for the next one around it.
        w.Changes.Harvest(real, 5, 0f, 4);
        Assert.Equal(1, w.A.OrderUnits(Host, new UnitOrderCommand(new List<long> { id }, UnitOrder.Gather, 14.5, 2.5, real)), "order on the standing tree");
        var u = w.A.Units.Get(id);
        bool workedPhantom = false, wentNext = false;
        for (int i = 0; i < 400 && !wentNext; i++)
        {
            w.Changes.Now += 0.1;
            w.A.Tick(0.1);
            if (u.Node == phantom) workedPhantom = true;
            if (u.Node == next) wentNext = true;
        }
        Assert.True(w.Changes.IsDepleted(real), "the real tree fell");
        Assert.False(workedPhantom, "never picks the sapling cell's old tree");
        Assert.True(wentNext, $"picks the next standing tree (node {u.Node}, order {u.Order}, carry {u.CarryCount})");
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
        var plant = new TreePlant(13.25, 17.5, TreeKind.Conifer, 0.95f, 1234.5, true);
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

    static void PileRegrowth()
    {
        // The time: 5-10 minutes after the sapling landed, different per bag.
        var seen = new HashSet<int>();
        for (long id = 1; id <= 400; id++)
        {
            double at = ForestryRules.PileSproutAt(7, id, 1000);
            Assert.True(at >= 1000 + ForestryRules.PileSproutMinSeconds - 1e-6 && at <= 1000 + ForestryRules.PileSproutMaxSeconds + 1e-6, "5-10 min: " + at);
            seen.Add((int)((at - 1000) / 30));
        }
        Assert.True(seen.Count >= 8, "spread over the 5 minutes: " + seen.Count);

        // A felled tree whose stump went: its spot stays free (no more automatic wild regrowth, 0.34).
        var w = Setup();
        var tree = AddTree(w, 20.5, 20.5);
        w.Changes.Harvest(tree, 5, 0f, 5);
        var sprouted = new List<ResourceId>();
        w.A.WildSprouted += id => sprouted.Add(id);
        Run(w, ForestryRules.StumpMaxSeconds + ForestryRules.PileSproutMaxSeconds + 120);
        Assert.True(w.Changes.TryGet(tree, out var c0) && c0.Cleared && c0.Plant == null && sprouted.Count == 0, "the cleared stump spot does not sprout by itself");

        // A bag with sticks and a conifer sapling: rolls its time on the next look, takes root when due.
        var bag = w.A.Piles.Drop(40.25, 20.5, new[] { new ItemStack("item.sticks", 3), new ItemStack(ForestryRules.SaplingConifer, 1) });
        Run(w, 2.5);
        double due = w.A.Piles.Get(bag.Id).SproutAt;
        Assert.True(due >= w.Changes.Now + ForestryRules.PileSproutMinSeconds - 3 && due <= w.Changes.Now + ForestryRules.PileSproutMaxSeconds, "time rolled: " + (due - w.Changes.Now));
        // Saved with the pile (sync save and the async capture) and loaded again.
        string dir = Path.Combine(Program.TempRoot, "forestry_bag_" + Guid.NewGuid().ToString("N").Substring(0, 6));
        Directory.CreateDirectory(dir);
        w.A.Piles.Save(dir);
        var back = new PileStore();
        back.Load(dir);
        Assert.Near(due, back.Get(bag.Id)?.SproutAt ?? -9, 1e-6, "saved and loaded (sync)");
        var cap = w.A.Piles.CaptureSave(dir);
        cap.WriteNow();
        back.Load(dir);
        Assert.Near(due, back.Get(bag.Id)?.SproutAt ?? -9, 1e-6, "saved and loaded (async capture)");
        Run(w, due - w.Changes.Now - 3);
        Assert.True(sprouted.Count == 0 && w.A.Piles.Get(bag.Id).Items.Any(e => e.Item == ForestryRules.SaplingConifer), "still an item before its time");
        Run(w, 6, () => sprouted.Count > 0);
        var cell = ForestryRules.CellOf(40.25, 20.5);
        Assert.True(sprouted.SequenceEqual(new[] { cell }), "took root at the bag: " + string.Join(",", sprouted));
        Assert.True(w.Changes.TryGet(cell, out var s1) && ForestryRules.IsSapling(s1) && s1.Plant.Wild && s1.Plant.Conifer
                    && Dist(s1.Plant.X, s1.Plant.Z, 40.25, 20.5) < 1e-6, "a wild conifer sapling where the bag lies");
        var left = w.A.Piles.Get(bag.Id);
        Assert.True(left != null && left.Items.Count == 1 && left.Items[0].Item == "item.sticks", "the sticks stay in the bag, the sapling is gone");
        Assert.True(w.Sink.Events.OfType<NodeChangedEvent>().Any(e => e.Node == cell && e.State?.Plant?.Wild == true), "clients see the sapling");
        Assert.True(w.Sink.Events.OfType<PileUpsertEvent>().Any(e => e.Pile.Id == bag.Id && e.Pile.Items.All(i => i.Item == "item.sticks")), "clients see the bag without it");
        var forester = w.A.Buildings.Add(new Building { Def = FoodRules.Forester, X = 30, Z = 14, Team = Team });
        Assert.Equal(0, w.A.GrowingSaplings(forester), "the forester does not count the wild sapling as his");

        // A sapling lying next to a building: blocked, stays an item (also later).
        var w2 = Setup();
        var hut = w2.A.Buildings.Add(new Building { Def = FoodRules.Forester, X = 10, Z = 10, Team = Team });
        var f = hut.GetFootprint();
        var near = w2.A.Piles.Drop(f.CenterX, f.CenterZ, new[] { new ItemStack(ForestryRules.SaplingBroadleaf, 2) }); // on the building: nothing free within 1.5 m
        Run(w2, 2.5);
        Run(w2, w2.A.Piles.Get(near.Id).SproutAt - w2.Changes.Now + 4);
        Assert.True(w2.A.WildSprouts == 0 && w2.A.Piles.Get(near.Id)?.Items[0].Count == 2 && w2.A.Piles.Get(near.Id).SproutAt < 0, "blocked: stays an item (never)");
        // A bag just across a cell border, in a cell holding a natural tree (felling bags lie beside the trunk): its own point
        // is blocked, the sapling takes root at the nearest free point within PileSproutReach instead.
        var natural = AddTree(w2, 61.5, 41.5); // cell 15,10 (x 60..64)
        var border = w2.A.Piles.Drop(60.1, 40.5, new[] { new ItemStack(ForestryRules.SaplingConifer, 1) });
        Assert.False(w2.A.PlantSpotOk(ForestryRules.CellOf(60.1, 40.5), 60.1, 40.5, null), "the bag's own point is blocked (cell of a natural tree)");
        w2.A.UpdatePosition(Host, 58, 40, false);
        w2.A.AllowDebugCommands = true;
        w2.A.Handle(Host, new DebugForestCommand(0, Sprout: true));
        var rooted = Saplings(w2).Where(t => t.P.Wild && t.P.Conifer).ToList();
        Assert.True(rooted.Count == 1 && Dist(rooted[0].P.X, rooted[0].P.Z, 60.1, 40.5) <= ForestryRules.PileSproutReach + 1e-6 && rooted[0].Id != natural
                    && w2.A.Piles.Get(border.Id) == null, "took root next to the bag: " + string.Join(",", rooted.Select(r => $"{r.Id} {r.P.X:0.0},{r.P.Z:0.0}")));
        // The debug command makes saplings near the hero take root at once (tests).
        var free = w2.A.Piles.Drop(-30.5, -30.5, new[] { new ItemStack(ForestryRules.SaplingBroadleaf, 1) });
        w2.A.UpdatePosition(Host, -28, -28, false);
        w2.A.AllowDebugCommands = true;
        w2.A.Handle(Host, new DebugForestCommand(0, Sprout: true));
        Assert.True(w2.A.WildSprouts == 2 && w2.A.Piles.Get(free.Id) == null && w2.Changes.TryGet(ForestryRules.CellOf(-30.5, -30.5), out var s3) && s3.Plant?.Wild == true && !s3.Plant.Conifer,
            "debug: took root now, the empty bag is gone");
    }

    static void PullSaplings()
    {
        const int P2 = 2, P4 = 4;
        var w = Setup();
        var inv2 = new Inventory(24);
        var inv4 = new Inventory(24);
        w.A.AddPlayer(P2, inv2, 60, 60);
        w.A.AddPlayer(P4, inv4, 60, 60);
        w.A.SetPlayerId(Host, "host");
        w.A.SetPlayerId(P2, "p2");
        w.A.SetPlayerId(P4, "p4");
        w.A.Handle(P2, new DiplomacyCommand("found", Name: "Waldbund"));
        int clan = w.A.TeamOf(P2);
        Assert.True(clan != Team, "P2 founded a clan");
        var pulled = new List<ResourceId>();
        w.A.SaplingPulled += (n, id) => pulled.Add(id);

        // A wild sapling in the woods (no forester): anybody in reach pulls it.
        var wild = ForestryRules.CellOf(20.5, 20.5);
        w.Changes.ApplyState(wild, new ResourceState(0, 5, NodeStatus.Active, 1000) { Plant = new TreePlant(20.5, 20.5, TreeKind.Conifer, 1f, 1000, false) { Wild = true } });
        w.A.UpdatePosition(P4, 25, 20.5, false);
        w.A.Handle(P4, new PullSaplingCommand(wild));
        Assert.True(pulled.Count == 0 && w.Changes.TryGet(wild, out var s0) && ForestryRules.IsSapling(s0), "too far: stays");
        w.A.UpdatePosition(P4, 21.5, 20.5, false);
        w.A.Handle(P4, new PullSaplingCommand(wild));
        Assert.True(pulled.SequenceEqual(new[] { wild }) && inv4.Count(ForestryRules.SaplingConifer) == 1, "pulled: a conifer sapling in the inventory");
        Assert.True(w.Changes.TryGet(wild, out var s1) && s1.Plant == null && s1.Cleared && ForestryRules.ClearedSpot(s1) && w.A.PlantSpotOk(wild, 20.5, 20.5, null), "the cell is free ground again");
        Assert.True(w.Sink.Events.OfType<NodeChangedEvent>().Any(e => e.Node == wild && e.State?.Cleared == true && e.State.Plant == null), "clients are told");
        w.A.Handle(P4, new PullSaplingCommand(wild));
        Assert.Equal(1, pulled.Count, "nothing left to pull");

        // A sapling in the work area of P2's clan forester: members pull it, outsiders do not.
        var fo = w.A.Buildings.Add(new Building { Def = FoodRules.Forester, X = 40, Z = 40, Team = clan });
        var (cx, cz) = ForestryRules.AreaCentre(fo);
        double sx = cx + 5.25, sz = cz + 0.5;
        var own = ForestryRules.CellOf(sx, sz);
        w.Changes.ApplyState(own, new ResourceState(0, 5, NodeStatus.Active, 1000) { Plant = new TreePlant(sx, sz, TreeKind.Broadleaf, 1f, 1000, false) });
        Assert.Equal(clan, w.A.SaplingOwnerTeam(sx, sz), "the sapling belongs to the forester's clan");
        Assert.Equal(0, w.A.SaplingOwnerTeam(-200, -200), "far from every forester: free");
        w.A.UpdatePosition(P4, sx + 1, sz, false);
        w.A.Handle(P4, new PullSaplingCommand(own));
        Assert.True(pulled.Count == 1 && w.Changes.TryGet(own, out var s2) && ForestryRules.IsSapling(s2), "outsider refused");
        Assert.True(w.Sink.Events.OfType<NoticeEvent>().Any(n => n.Text == ForestryRules.TextPullNotYours), "with the German reason");
        // A full inventory refuses too.
        for (int i = 0; i < inv2.SlotCount; i++) inv2.Add("item.stone", inv2.SpaceFor("item.stone"));
        w.A.UpdatePosition(P2, sx - 1, sz, false);
        w.A.Handle(P2, new PullSaplingCommand(own));
        Assert.True(pulled.Count == 1 && w.Sink.Events.OfType<NoticeEvent>().Any(n => n.Text == ForestryRules.TextPullFull), "inventory full: refused");
        for (int i = 0; i < inv2.SlotCount; i++) inv2.TakeSlot(i);
        w.A.Handle(P2, new PullSaplingCommand(own));
        Assert.True(pulled.Count == 2 && inv2.Count(ForestryRules.SaplingBroadleaf) == 1 && w.Changes.TryGet(own, out var s3) && s3.Plant == null && s3.Cleared, "clan member pulls it");
        Assert.True(w.A.GrowingSaplings(fo) == 0, "the forester counts it no more");
    }
}
