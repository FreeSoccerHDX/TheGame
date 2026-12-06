using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.20 network interest management (NetInterest.cs, GameAuthority.Interest.cs, ClientMirror.ApplyInterest).</summary>
public static class InterestTests
{
    const int Seed = 4242;
    const int Host = NetConst.HostNetId, Guest = 2;
    const string Axe = "item.stone_axe", Stone = "item.stone";
    // The guest stands at home (region 0,0); the host works far away (region 9,0 and around).
    const double HomeX = 100, HomeZ = 100, FarX = 5000, FarZ = 100;

    public static void Register(Action<string, Action> add)
    {
        add("interest: regions around a hero, enter radius and leave hysteresis", RegionMath);
        add("interest: join snapshot holds the area's nodes, piles and units, every building and global data", JoinSnapshotArea);
        add("interest: far node, pile and spawn events are not sent, near and global ones are", FilteredBroadcast);
        add("interest: walking there brings the area (InterestEvent), the mirror equals the authority", WalkInBringsArea);
        add("interest: leaving forgets piles and units, coming back refreshes removals and changes", LeaveAndReturnRefreshes);
        add("interest: far building details are held back, coarse changes go to everybody", BuildingCoarseChanges);
        add("interest: units re-appear with their state after the client forgot them", UnitsAfterForget);
        add("interest: movement of far players once a second, near players every sync", MoveRates);
    }

    // ---------------------------------------------------------------- fixtures

    sealed class FakeNodes : INodeLookup
    {
        public readonly Dictionary<ResourceId, NodeFacts> Map = new();
        public bool TryGet(ResourceId id, out NodeFacts facts) => Map.TryGetValue(id, out facts);
    }

    /// <summary>A network server in a box: broadcasts go through ScopeOf/Wants like NetServer.Broadcast; JSON round trip.</summary>
    sealed class Net : IEventSink
    {
        public GameAuthority A;
        public readonly Dictionary<int, ClientMirror> Clients = new();
        public readonly List<(int To, GameEvent E)> Got = new();

        public void Send(int netId, GameEvent e)
        {
            if (!Clients.TryGetValue(netId, out var c)) return;
            Got.Add((netId, e));
            c.Deliver(RoundTrip(e));
        }

        public void Broadcast(GameEvent e)
        {
            var scope = A.ScopeOf(e);
            foreach (var (id, c) in Clients)
            {
                if (!A.Wants(id, scope)) continue;
                Got.Add((id, e));
                c.Deliver(RoundTrip(e));
            }
        }

        public List<T> Of<T>(int netId) where T : GameEvent => Got.Where(g => g.To == netId).Select(g => g.E).OfType<T>().ToList();
    }

    sealed class World
    {
        public WorldChanges Changes;
        public FakeNodes Nodes;
        public GameAuthority A;
        public Net Net;
        public ClientMirror C;
        public Inventory HostInv;
        public ResourceId FarTree, HomeTree;
    }

    static GameEvent RoundTrip(GameEvent e)
    {
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new EventMsg(e)), out var m, out string err), "event decodes: " + err);
        return ((EventMsg)m).Event;
    }

    static WorldSnapshot RoundTrip(WorldSnapshot s)
    {
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new WelcomeMsg(Guest, "t", null, s, null, null, 0)), out var m, out string err), "welcome decodes: " + err);
        return ((WelcomeMsg)m).Snapshot;
    }

    static ResourceId AddTree(World w, double x, double z)
    {
        var id = new ResourceId(ResourceKind.Tree, (long)Math.Floor(x / ResourceId.TreeGrid), (long)Math.Floor(z / ResourceId.TreeGrid));
        w.Nodes.Map[id] = new NodeFacts(ResourceDatabase.Get(ResourceDatabase.BroadleafTree), x, z, 1f, 5, 0f, 0.3f);
        return id;
    }

    /// <summary>The host (a player without an area) works far away; the guest joins at home.</summary>
    static World Setup(bool join = true)
    {
        var w = new World { Changes = new WorldChanges(Seed) { Now = 1000 }, Nodes = new FakeNodes(), Net = new Net() };
        w.A = new GameAuthority(w.Changes, new PileStore(), w.Nodes) { Sink = w.Net, Events = new EventBus() };
        w.Net.A = w.A;
        w.FarTree = AddTree(w, FarX + 2, FarZ);
        w.HomeTree = AddTree(w, HomeX + 2, HomeZ);
        w.HostInv = new Inventory(24);
        w.HostInv.Add(Axe, 1);
        w.A.AddPlayer(Host, w.HostInv, FarX + 0.8, FarZ);
        w.A.AddPlayer(Guest, null, HomeX, HomeZ);
        if (join) Join(w);
        return w;
    }

    static void Join(World w)
    {
        w.C = new ClientMirror(new WorldChanges(Seed), new PileStore(), new Inventory(24), Guest, _ => { });
        w.C.ApplySnapshot(RoundTrip(w.A.JoinSnapshot(Guest)));
        w.Net.Clients[Guest] = w.C;
    }

    static void HostAt(World w, double x, double z) => w.A.UpdatePosition(Host, x, z, false);

    static void Strike(World w, ResourceId id)
    {
        w.Changes.Now += 2;
        w.A.Handle(Host, new StrikeNodeCommand(id));
    }

    /// <summary>The host drops stone at its feet; returns the new pile's id.</summary>
    static long DropStone(World w)
    {
        w.HostInv.Add(Stone, 3);
        int slot = Enumerable.Range(0, w.HostInv.SlotCount).First(i => w.HostInv[i].Item == Stone);
        w.A.TryGetPosition(Host, out double x, out double z);
        w.A.Handle(Host, new DropSlotCommand(slot, x, z));
        return w.A.Piles.All.OrderBy(p => p.Id).Last().Id;
    }

    /// <summary>The guest walks to (x, z) (the server's accepted position) and the area follows.</summary>
    static void GuestTo(World w, double x, double z)
    {
        w.A.UpdatePosition(Guest, x, z, false);
        w.A.RefreshInterest(Guest);
    }

    static string Region(World w, IEnumerable<RegionKey> regions, bool fromClient)
    {
        var set = new HashSet<RegionKey>(regions);
        var changes = fromClient ? w.C.Changes : w.A.Changes;
        var piles = fromClient ? w.C.Piles : w.A.Piles;
        var units = fromClient ? w.C.Units : w.A.Units;
        var buildings = fromClient ? w.C.Buildings : w.A.Buildings;
        string nodes = string.Join(" ", changes.All().Where(kv => set.Contains(NetInterest.RegionOf(kv.Key)))
            .Select(kv => $"{kv.Key}={kv.Value.Units:0.###}/{kv.Value.Status}"));
        string ps = string.Join(" ", piles.All.Where(p => set.Contains(NetInterest.RegionOf(p.X, p.Z))).OrderBy(p => p.Id)
            .Select(p => $"#{p.Id}:" + string.Join(",", p.Items.Select(i => $"{i.Item}x{i.Count}"))));
        string us = string.Join(" ", units.All.Where(u => set.Contains(NetInterest.RegionOf(u.X, u.Z))).OrderBy(u => u.Id)
            .Select(u => $"u{u.Id}:{u.Order}:{u.X:0.0},{u.Z:0.0}"));
        string bs = string.Join(" ", buildings.All.Where(b => set.Contains(NetInterest.RegionOf(b.X, b.Z))).OrderBy(b => b.Id)
            .Select(b => $"b{b.Id}:{b.Construction?.ToString() ?? "done"}:" + string.Join(",", (b.Storage ?? new List<SlotData>()).Select(s => $"{s.Item}x{s.Count}"))));
        return $"nodes[{nodes}] piles[{ps}] units[{us}] buildings[{bs}]";
    }

    static void AreaMatches(World w, string what)
    {
        var area = w.A.InterestOf(Guest);
        Assert.True(area != null && area.Count > 0, "guest has an area");
        Assert.True(w.C.InterestArea != null && w.C.InterestArea.SetEquals(area), $"{what}: client knows its area");
        Assert.Equal(Region(w, area, false), Region(w, area, true), $"{what}: the area on the client equals the authority");
    }

    static RegionKey FarRegion => NetInterest.RegionOf(FarX, FarZ);

    // ---------------------------------------------------------------- tests

    static void RegionMath()
    {
        var around = NetInterest.Around(HomeX, HomeZ, NetInterest.EnterRadius);
        Assert.True(around.Contains(new RegionKey(0, 0)) && around.Contains(new RegionKey(2, 0)) && around.Contains(new RegionKey(-2, 0)), "the hero's region and two to each side");
        Assert.False(around.Contains(new RegionKey(3, 0)), "three regions away is out");
        Assert.True(around.All(r => NetInterest.Distance(r, HomeX, HomeZ) <= NetInterest.EnterRadius), "only regions within the radius");
        Assert.True(around.Count is > 9 and < 30, $"a few dozen regions ({around.Count})");
        Assert.Equal(new RegionKey(-1, 0), NetInterest.RegionOf(-0.5, 3), "negative coordinates floor");
        Assert.Equal(new RegionKey(9, 0), NetInterest.RegionOf(new ResourceId(ResourceKind.Tree, 1250, 25)), "node region = its region file");

        var area = new HashSet<RegionKey>(around);
        var enter = new List<RegionKey>();
        var leave = new List<RegionKey>();
        Assert.False(NetInterest.Update(area, HomeX, HomeZ, enter, leave), "standing still changes nothing");
        // 600 m east: region 3 (from 1536 m) is 836 m away and enters; region -2 (to -512 m) is 1212 m away and stays.
        Assert.True(NetInterest.Update(area, HomeX + 600, HomeZ, enter, leave), "walking east changes the area");
        Assert.True(enter.Contains(new RegionKey(3, 0)), "region 3 entered");
        Assert.True(leave.All(r => NetInterest.Distance(r, HomeX + 600, HomeZ) > NetInterest.LeaveRadius), "only regions beyond the leave radius left");
        Assert.True(area.Contains(new RegionKey(-2, 0)), "region -2 stays");
        // 800 m east: region -2 is 1412 m away and leaves.
        NetInterest.Update(area, HomeX + 800, HomeZ, enter, leave);
        Assert.True(leave.Contains(new RegionKey(-2, 0)) && !area.Contains(new RegionKey(-2, 0)), "region -2 left beyond the leave radius");
        // A step back west does not bring it back at once (hysteresis: 1212 m > 1024 m).
        NetInterest.Update(area, HomeX + 600, HomeZ, enter, leave);
        Assert.False(enter.Contains(new RegionKey(-2, 0)), "no flicker on a step back");
    }

    static void JoinSnapshotArea()
    {
        var w = Setup(join: false);
        Strike(w, w.FarTree);
        long farPile = DropStone(w);
        HostAt(w, HomeX + 2.8, HomeZ);
        Strike(w, w.HomeTree);
        long homePile = DropStone(w);
        w.A.Buildings.Add(new Building { Def = "building.chest", X = (int)FarX + 10, Z = (int)FarZ, Storage = new List<SlotData>() });
        w.A.Buildings.Add(new Building { Def = "building.chest", X = (int)HomeX + 10, Z = (int)HomeZ, Storage = new List<SlotData>() });
        long farUnit = w.A.SpawnWorker(VillageRules.DefaultTeam, FarX + 5, FarZ + 5);
        for (int i = 0; i < 30; i++) w.A.SpawnWorker(VillageRules.DefaultTeam, FarX + 20 + i, FarZ + 20); // a far camp
        long homeUnit = w.A.SpawnWorker(VillageRules.DefaultTeam, HomeX + 5, HomeZ + 5);

        var full = w.A.Snapshot();
        Assert.Equal(2, full.Nodes.Count, "the full snapshot (host-local, bench) has both nodes");
        Assert.True(full.Interest == null, "full snapshot: no area");

        var s = RoundTrip(w.A.JoinSnapshot(Guest));
        Assert.True(w.A.HasInterest(Guest) && !w.A.HasInterest(Host), "only the guest has an area");
        Assert.True(s.Interest != null && s.Interest.Contains(new RegionKey(0, 0)) && !s.Interest.Contains(FarRegion), "area listed in the snapshot");
        Assert.True(s.Nodes.Select(n => n.Node).SequenceEqual(new[] { w.HomeTree }), "only the home node state");
        Assert.True(s.Piles.Select(p => p.Id).SequenceEqual(new[] { homePile }) && farPile != homePile, "only the home pile");
        Assert.True(s.Units.Select(u => u.Id).SequenceEqual(new[] { homeUnit }) && farUnit > 0, "only the home unit");
        Assert.Equal(2, s.Buildings.Count, "every building (map, research, navigation)");
        Assert.True(s.Clock != null && s.Village != null, "global data whole");
        int fullBytes = NetCodec.Encode(new WelcomeMsg(Guest, "t", null, full, null, null, 0)).Length;
        int areaBytes = NetCodec.Encode(new WelcomeMsg(Guest, "t", null, s, null, null, 0)).Length;
        Assert.True(areaBytes < fullBytes, $"smaller welcome ({areaBytes} < {fullBytes} bytes)");
    }

    static void FilteredBroadcast()
    {
        var w = Setup();
        w.Net.Got.Clear();
        Strike(w, w.FarTree);
        long farPile = DropStone(w);
        long farUnit = w.A.SpawnWorker(VillageRules.DefaultTeam, FarX + 5, FarZ + 5);
        Assert.True(w.A.Changes.TryGet(w.FarTree, out _) && w.A.Piles.Get(farPile) != null, "the far changes happened");
        Assert.Equal(0, w.Net.Of<NodeChangedEvent>(Guest).Count, "far node change not sent");
        Assert.Equal(0, w.Net.Of<PileUpsertEvent>(Guest).Count, "far pile not sent");
        Assert.Equal(0, w.Net.Of<UnitUpsertEvent>(Guest).Count, "far spawn not sent");
        Assert.False(w.C.Changes.TryGet(w.FarTree, out _) || w.C.Piles.Get(farPile) != null || w.C.Units.Get(farUnit) != null, "the client knows nothing far");
        w.A.Handle(Host, new TakePileCommand(farPile));
        Assert.True(w.A.Piles.Get(farPile) == null, "far pile taken");
        Assert.Equal(0, w.Net.Of<PileRemovedEvent>(Guest).Count, "far pile removal not sent");

        // Global data still arrives.
        w.Net.Broadcast(new VillageEvent(VillageRules.DefaultTeam, new Dictionary<string, int> { [Stone] = 5 }, 1, 5));
        w.Net.Broadcast(new ChatEvent(0, "Server", "Hallo"));
        Assert.Equal(1, w.Net.Of<VillageEvent>(Guest).Count, "village stock goes to everybody");
        Assert.Equal(1, w.Net.Of<ChatEvent>(Guest).Count, "chat goes to everybody");
        w.Net.Broadcast(new UnitRemovedEvent(12345));
        Assert.Equal(1, w.Net.Of<UnitRemovedEvent>(Guest).Count, "removals of units go to everybody");

        // Near: the host works at home.
        HostAt(w, HomeX + 2.8, HomeZ);
        Strike(w, w.HomeTree);
        long homePile = DropStone(w);
        Assert.Equal(1, w.Net.Of<NodeChangedEvent>(Guest).Count, "near node change sent");
        Assert.True(w.C.Changes.TryGet(w.HomeTree, out _) && w.C.Piles.Get(homePile) != null, "the client mirrors the near changes");
        w.A.Handle(Host, new TakePileCommand(homePile));
        Assert.True(w.C.Piles.Get(homePile) == null, "near pile removal sent");
        AreaMatches(w, "after near changes");
    }

    static void WalkInBringsArea()
    {
        var w = Setup();
        Strike(w, w.FarTree);
        long farPile = DropStone(w);
        long farUnit = w.A.SpawnWorker(VillageRules.DefaultTeam, FarX + 5, FarZ + 5);
        Assert.Equal(0, w.Net.Of<InterestEvent>(Guest).Count, "no area change while standing");

        // Walking east 4.5 km in steps (the area follows; every step only the new regions).
        for (double x = HomeX; x <= FarX - 400; x += 250)
        {
            GuestTo(w, x, HomeZ);
            AreaMatches(w, $"walking at x={x:0}");
        }
        Assert.True(w.Net.Of<InterestEvent>(Guest).Count >= 5, "several area changes on the way");
        Assert.True(w.C.Changes.TryGet(w.FarTree, out var st) && w.A.Changes.TryGet(w.FarTree, out var auth) && Equals(st, auth), "far node state arrived");
        Assert.True(w.C.Piles.Get(farPile) != null, "far pile arrived");
        Assert.True(w.C.Units.Get(farUnit) != null, "far unit arrived");
        Assert.False(w.C.InterestArea.Contains(new RegionKey(0, 0)), "home went out of the area");

        // Now inside: live events again.
        w.Net.Got.Clear();
        Strike(w, w.FarTree);
        Assert.Equal(1, w.Net.Of<NodeChangedEvent>(Guest).Count, "node change in the area sent");
        AreaMatches(w, "after a live change");
        // Also through the periodic check (TickInterest).
        w.A.UpdatePosition(Guest, FarX + 1500, FarZ, false);
        int before = w.Net.Of<InterestEvent>(Guest).Count;
        w.A.Tick(NetInterest.CheckInterval + 0.01);
        Assert.Equal(before + 1, w.Net.Of<InterestEvent>(Guest).Count, "the tick moves the area");
        AreaMatches(w, "after the tick");
    }

    static void LeaveAndReturnRefreshes()
    {
        var w = Setup();
        long pileA = DropStone(w);
        long pileB = DropStone(w);
        GuestTo(w, FarX - 300, FarZ); // near the host: sees both piles
        Assert.True(w.C.Piles.Get(pileA) != null && w.C.Piles.Get(pileB) != null, "both piles seen");
        Strike(w, w.FarTree);
        Assert.True(w.C.Changes.TryGet(w.FarTree, out var seen), "node change seen");

        GuestTo(w, HomeX, HomeZ); // walk home: the far area goes out
        Assert.True(w.C.Piles.Get(pileA) == null && w.C.Piles.Get(pileB) == null, "piles of the left area forgotten");
        Assert.True(w.C.Changes.TryGet(w.FarTree, out _), "node states stay (felled trees stay felled)");

        // While away: pile A is picked up, pile B grows, the tree is hit again, a new pile appears.
        w.Net.Got.Clear();
        w.A.Handle(Host, new TakePileCommand(pileA));
        w.Changes.Now += 30;
        Strike(w, w.FarTree);
        Strike(w, w.FarTree);
        long pileC = DropStone(w);
        Assert.Equal(0, w.Net.Got.Count(g => g.To == Guest), "nothing of it sent while away");
        Assert.True(w.A.Piles.Get(pileA) == null, "pile A gone on the server");

        GuestTo(w, FarX - 300, FarZ); // back
        Assert.True(w.C.Piles.Get(pileA) == null, "the picked-up pile is not there");
        Assert.True(w.C.Piles.Get(pileC) != null, "the new pile is there");
        Assert.True(w.C.Changes.TryGet(w.FarTree, out var now) && w.A.Changes.TryGet(w.FarTree, out var auth) && Equals(now, auth) && !Equals(now, seen), "node state refreshed");
        AreaMatches(w, "after coming back");
    }

    static void BuildingCoarseChanges()
    {
        var w = Setup();
        var far = w.A.Buildings.Add(new Building { Def = "building.chest", X = (int)FarX + 10, Z = (int)FarZ, Storage = new List<SlotData>(), Construction = 0f });
        w.Net.Broadcast(new BuildingUpsertEvent(far.Clone(), Host));
        Assert.True(w.C.Buildings.Get(far.Id) != null, "a new building goes to everybody (map)");
        w.Net.Got.Clear();

        far.Construction = 3f; // progress: detail
        w.Net.Broadcast(new BuildingUpsertEvent(far.Clone(), 0));
        far.Storage.Add(new SlotData { Slot = 0, Item = Stone, Count = 4 }); // content: detail
        w.Net.Broadcast(new BuildingUpsertEvent(far.Clone(), 0));
        Assert.Equal(0, w.Net.Of<BuildingUpsertEvent>(Guest).Count, "detail changes of a far building are held back");
        Assert.Equal(0f, w.C.Buildings.Get(far.Id).Construction ?? -1f, "the client still has the old progress");

        far.Construction = null; // finished: coarse
        w.Net.Broadcast(new BuildingUpsertEvent(far.Clone(), 0));
        Assert.Equal(1, w.Net.Of<BuildingUpsertEvent>(Guest).Count, "finishing a far building goes to everybody");
        Assert.True(w.C.Buildings.Get(far.Id).Construction == null, "the client knows it is finished (research, map)");

        far.Storage[0].Count = 9;
        w.Net.Broadcast(new BuildingUpsertEvent(far.Clone(), 0));
        Assert.Equal(1, w.Net.Of<BuildingUpsertEvent>(Guest).Count, "storage change held back");
        GuestTo(w, FarX - 300, FarZ);
        Assert.Equal(9, w.C.Buildings.Get(far.Id).Storage?.FirstOrDefault()?.Count ?? 0, "coming near refreshes the details");
        far.Storage[0].Count = 11;
        w.Net.Broadcast(new BuildingUpsertEvent(far.Clone(), 0));
        Assert.Equal(11, w.C.Buildings.Get(far.Id).Storage?.FirstOrDefault()?.Count ?? 0, "inside the area details arrive live");
        w.Net.Broadcast(new BuildingRemovedEvent(far.Id, 0));
        GuestTo(w, HomeX, HomeZ);
        var home = w.A.Buildings.Add(new Building { Def = "building.chest", X = (int)HomeX, Z = (int)HomeZ + 20, Storage = new List<SlotData>() });
        w.Net.Broadcast(new BuildingUpsertEvent(home.Clone(), 0));
        Assert.True(w.C.Buildings.Get(far.Id) == null && w.C.Buildings.Get(home.Id) != null, "removals and new buildings everywhere");
        AreaMatches(w, "buildings");
    }

    static void UnitsAfterForget()
    {
        var w = Setup();
        long u1 = w.A.SpawnWorker(VillageRules.DefaultTeam, FarX + 5, FarZ + 5);
        GuestTo(w, FarX - 50, FarZ); // within the unit interest radius
        w.A.Tick(0.5);
        Assert.True(w.C.Units.Get(u1) != null, "unit known near");
        GuestTo(w, HomeX, HomeZ);
        Assert.True(w.C.Units.Get(u1) == null, "unit forgotten with its region");
        w.A.Tick(0.5);
        // Change its state while the client is away (a move order), then come back by a region border only.
        w.A.Handle(Host, new UnitOrderCommand(new List<long> { u1 }, UnitOrder.Move, FarX + 20, FarZ + 20));
        w.A.Tick(0.5);
        GuestTo(w, FarX - 50, FarZ);
        w.A.Tick(0.5);
        var cu = w.C.Units.Get(u1);
        var au = w.A.Units.Get(u1);
        Assert.True(cu != null && cu.Order == au.Order, $"unit back with its current order ({cu?.Order} / {au?.Order})");
        // Units seen with the area are not sent again right away (the watcher knows them).
        long knownUpserts = w.Net.Of<UnitUpsertEvent>(Guest).Count;
        w.A.Tick(0.5);
        Assert.Equal(knownUpserts, (long)w.Net.Of<UnitUpsertEvent>(Guest).Count, "no repeated upserts of an unchanged unit");
        AreaMatches(w, "units");
    }

    static void MoveRates()
    {
        var w = Setup();
        Assert.True(w.A.InInterest(Guest, HomeX + 300, HomeZ), "a player 300 m away is in the area");
        Assert.False(w.A.InInterest(Guest, FarX, FarZ), "a player 5 km away is not");
        Assert.True(w.A.InInterest(Host, FarX + 50000, FarZ), "players without an area (host, single player) see everything");
        Assert.Equal(20, NetConst.StateRate / NetInterest.FarMoveRate, "far players once in 20 syncs (once a second)");
    }
}
