using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>GameAuthority rules, the single-player path (LocalActions/LocalSink) and ClientMirror.</summary>
public static class AuthorityTests
{
    const int Seed = 4242;
    const int Me = NetConst.HostNetId, Other = 2;
    const string Axe = "item.stone_axe", Pickaxe = "item.stone_pickaxe", Wood = "item.wood", Sticks = "item.sticks", Stone = "item.stone";

    static readonly ResourceId Tree = new(ResourceKind.Tree, 3, 5);
    static readonly ResourceId Rock = new(ResourceKind.Rock, 7, 2);

    public static void Register(Action<string, Action> add)
    {
        add("authority: strikes harvest one unit each, drops identical to the old single-player formula", StrikeDropsMatchOldFormula);
        add("authority: strike refused out of reach, without tool, while swimming, on gone nodes", StrikeRejections);
        add("authority: strikes faster than 0.75 × cycle are ignored, per player", StrikeRateLimit);
        add("authority: overflow lands on a pile between node and player", OverflowPile);
        add("authority: take pile – all, partial when full, nothing fits, out of reach", TakePile);
        add("authority: drop slot – pile near the player, far target falls back, DroppedByNetId", DropSlot);
        add("authority: move, split and sort answer with InventorySync", InventoryCommands);
        add("authority: snapshot holds node states and pile copies", Snapshot);
        add("local: LocalActions → authority → LocalSink delivers synchronously, in order", LocalPath);
        add("mirror: client fed with snapshot and events (JSON round trip) equals the authority", MirrorMatchesAuthority);
    }

    // ---------------------------------------------------------------- fixtures

    sealed class FakeNodes : INodeLookup
    {
        public readonly Dictionary<ResourceId, NodeFacts> Map = new();
        public bool TryGet(ResourceId id, out NodeFacts facts) => Map.TryGetValue(id, out facts);
    }

    /// <summary>Records every event; To = 0 for broadcasts.</summary>
    sealed class CaptureSink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public List<GameEvent> For(int netId) => Events.Where(x => x.To == 0 || x.To == netId).Select(x => x.Event).ToList();
        public List<T> Of<T>(int netId) where T : GameEvent => For(netId).OfType<T>().ToList();
        public void Clear() => Events.Clear();
    }

    sealed class World
    {
        public WorldChanges Changes;
        public PileStore Piles;
        public FakeNodes Nodes;
        public GameAuthority Authority;
        public CaptureSink Sink;
        public Inventory Inv;
        public NodeFacts TreeFacts, RockFacts;
    }

    static World Setup()
    {
        var w = new World
        {
            Changes = new WorldChanges(Seed) { Now = 1000 },
            Piles = new PileStore(),
            Nodes = new FakeNodes(),
            Sink = new CaptureSink(),
        };
        var tree = ResourceDatabase.Get(ResourceDatabase.BroadleafTree);
        var rock = ResourceDatabase.Get(ResourceDatabase.Rock);
        w.TreeFacts = new NodeFacts(tree, 10, 20, 4f, 5, 0f, 0.3f);
        w.RockFacts = new NodeFacts(rock, 40, 20, 2f, 7, ResourceRules.RegenPerHour(Seed, Rock, rock, 1f), 1.2f);
        w.Nodes.Map[Tree] = w.TreeFacts;
        w.Nodes.Map[Rock] = w.RockFacts;
        w.Authority = new GameAuthority(w.Changes, w.Piles, w.Nodes) { Sink = w.Sink };
        w.Inv = Kit();
        w.Authority.AddPlayer(Me, w.Inv, 8.8, 20); // 1.2 m west of the tree
        return w;
    }

    static Inventory Kit()
    {
        var inv = new Inventory(24);
        inv.Add(Axe, 1);
        inv.Add(Pickaxe, 1);
        inv.SetGear(GearRules.Axe, new ItemStack(Axe, 1)); // 0.34: the hero works with his gear slots; the bag tools are spares
        inv.SetGear(GearRules.Pickaxe, new ItemStack(Pickaxe, 1));
        return inv;
    }

    /// <summary>Fills every free slot with full stone stacks and tops up wood/sticks stacks: nothing fits any more.</summary>
    static void FillUp(Inventory inv)
    {
        foreach (var id in new[] { Wood, Sticks, Stone, "item.sapling_broadleaf", "item.flint" }) inv.Add(id, inv.SpaceFor(id));
        Assert.True(inv.IsFull, "inventory full");
    }

    static void Strike(World w, int netId, ResourceId id, double dt = 1.0)
    {
        w.Changes.Now += dt;
        w.Authority.Handle(netId, new StrikeNodeCommand(id));
    }

    // ---------------------------------------------------------------- tests

    static void StrikeDropsMatchOldFormula()
    {
        foreach (var (id, standX) in new[] { (Tree, 8.8), (Rock, 37.6) })
        {
            var w = Setup();
            w.Authority.UpdatePosition(Me, standX, 20, false);
            var facts = w.Nodes.Map[id];
            // Shadow world with the code PlayerGathering.Strike had before the authority.
            var shadow = new WorldChanges(Seed) { Now = w.Changes.Now };
            var expected = new Dictionary<string, int>();
            var fxSeen = new List<NodeFx>();
            int strikes = 0;
            while (!w.Changes.IsDepleted(id) && strikes < 50)
            {
                w.Sink.Clear();
                Strike(w, Me, id, 1.37);
                shadow.Now = w.Changes.Now;
                strikes++;

                double before = shadow.UnitsLeft(id, facts.MaxUnits, facts.RegenPerHour);
                int taken = shadow.Harvest(id, facts.MaxUnits, facts.RegenPerHour, 1);
                bool depleted = shadow.IsDepleted(id);
                var drops = new List<ItemStack>();
                if (taken > 0)
                {
                    int step = unchecked((int)Math.Floor(shadow.Now * 8.0) * 64 + (int)before);
                    var rng = ResourceRules.RngFor(shadow.Seed, id, step);
                    for (int i = 0; i < taken; i++) ResourceRules.RollDrops(facts.Def.PerUnit, rng, drops);
                    if (depleted) ResourceRules.RollDrops(facts.Def.OnDepleted, rng, drops);
                }
                foreach (var d in drops) expected[d.Item] = expected.GetValueOrDefault(d.Item) + d.Count;

                var node = w.Sink.Of<NodeChangedEvent>(Me).Single();
                fxSeen.Add(node.Fx);
                Assert.Equal(id, node.Node, "event node");
                Assert.Equal(Me, node.ByNetId, "event player");
                Assert.True(node.FromX == standX && node.FromZ == 20, "From = player position");
                Assert.True(w.Changes.TryGet(id, out var st) && st == node.State, "event carries the stored state");
                Assert.True(shadow.TryGet(id, out var sst) && sst == st, "same state as the old code");
                var gained = w.Sink.Of<ItemsGainedEvent>(Me);
                Assert.True(gained.All(g => g.From == id), "gains name the node");
                Assert.Equal(drops.Count, gained.Count, "one gain event per dropped item");
                Assert.True(w.Sink.Events.Any(e => e.To == Me && e.Event is InventorySyncEvent), "inventory synced");
            }
            Assert.True(w.Changes.IsDepleted(id), "node used up");
            Assert.Equal(facts.MaxUnits, strikes, "one unit per strike");
            var last = id.Kind == ResourceKind.Tree ? NodeFx.Felled : NodeFx.Depleted;
            Assert.True(fxSeen.Take(strikes - 1).All(f => f == NodeFx.Strike) && fxSeen.Last() == last, $"fx sequence {string.Join(",", fxSeen)}");
            foreach (var (item, count) in expected)
                Assert.Equal(count, w.Inv.Count(item), $"{id}: {item} like the old formula");
            Assert.True(expected.Count > 0, "something dropped");

            w.Sink.Clear();
            Strike(w, Me, id);
            var stop = w.Sink.Of<WorkStoppedEvent>(Me).Single();
            Assert.True(stop.Node == id && stop.Reason == "", "strike on a used-up node: quiet stop");
        }
    }

    static void StrikeRejections()
    {
        var w = Setup();
        double reach = GameAuthority.PlayerRadius + w.TreeFacts.ReachRadius + Balancing.Current.GatherReach + GameAuthority.ReachSlack;

        w.Authority.UpdatePosition(Me, 10 - reach - 0.05, 20, false);
        Strike(w, Me, Tree);
        Assert.Equal(GameAuthority.TextTooFar, w.Sink.Of<WorkStoppedEvent>(Me).Single().Reason, "too far");
        Assert.Equal(0, w.Changes.Count, "nothing harvested");

        w.Sink.Clear();
        w.Authority.UpdatePosition(Me, 10 - reach + 0.05, 20, false);
        Strike(w, Me, Tree);
        Assert.Equal(1, w.Sink.Of<NodeChangedEvent>(Me).Count, "within reach + latency slack");

        w.Sink.Clear();
        w.Authority.UpdatePosition(Me, 9, 20, true);
        Strike(w, Me, Tree);
        Assert.Equal(GameAuthority.TextInWater, w.Sink.Of<WorkStoppedEvent>(Me).Single().Reason, "swimming");

        w.Sink.Clear();
        w.Authority.AddPlayer(Other, new Inventory(24), 9, 20);
        Strike(w, Other, Tree);
        var stop = w.Sink.Events.Single();
        Assert.True(stop.To == Other && stop.Event is WorkStoppedEvent { Reason: "Benötigt eine Axt" }, "no axe: only the player hears it");
        w.Authority.InventoryOf(Other).Add(Pickaxe, 1);
        w.Sink.Clear();
        Strike(w, Other, Tree);
        Assert.Equal("Benötigt eine Axt", w.Sink.Of<WorkStoppedEvent>(Other).Single().Reason, "a pickaxe is no axe");
        w.Authority.UpdatePosition(Other, 39, 20, false);
        w.Authority.InventoryOf(Other).Remove(Pickaxe, 1);
        Assert.Equal(Pickaxe, w.Authority.InventoryOf(Other).Gear(GearRules.Pickaxe).Item, "0.34: the pickaxe went into its gear slot");
        w.Authority.InventoryOf(Other).SetGear(GearRules.Pickaxe, ItemStack.Empty);
        w.Sink.Clear();
        Strike(w, Other, Rock);
        Assert.Equal("Benötigt eine Spitzhacke", w.Sink.Of<WorkStoppedEvent>(Other).Single().Reason, "no pickaxe");

        w.Sink.Clear();
        w.Authority.UpdatePosition(Me, 9, 20, false);
        Strike(w, Me, new ResourceId(ResourceKind.Tree, 99, 99));
        Assert.Equal("", w.Sink.Of<WorkStoppedEvent>(Me).Single().Reason, "unknown node: quiet stop");

        w.Sink.Clear();
        Strike(w, 77, Tree);
        Assert.Equal(0, w.Sink.Events.Count, "unknown player: ignored");
        w.Authority.Handle(Me, null);
        Assert.Equal(0, w.Sink.Events.Count, "null command: ignored");
        Assert.Equal(1, w.Changes.Count, "only the one accepted strike changed the world");
    }

    static void StrikeRateLimit()
    {
        var w = Setup();
        float cycle = GameAuthority.StrikeCycle(w.TreeFacts.Def, ItemDatabase.Get(Axe));
        Assert.Near(0.9, cycle, 1e-6, "tree cycle with a stone axe");
        Strike(w, Me, Tree);
        Assert.Equal(4.0, w.Changes.UnitsLeft(Tree, 5, 0f), "first strike");

        w.Sink.Clear();
        Strike(w, Me, Tree, 0.6); // < 0.675
        Assert.Equal(0, w.Sink.Events.Count, "too fast: ignored without an event (work goes on)");
        Assert.Equal(4.0, w.Changes.UnitsLeft(Tree, 5, 0f), "nothing taken");

        Strike(w, Me, Tree, 0.1); // 0.7 s after the accepted strike
        Assert.Equal(3.0, w.Changes.UnitsLeft(Tree, 5, 0f), "after 0.75 × cycle it counts");

        var other = Kit();
        w.Authority.AddPlayer(Other, other, 11.2, 20);
        Strike(w, Other, Tree, 0.01);
        Assert.Equal(2.0, w.Changes.UnitsLeft(Tree, 5, 0f), "the limit is per player: two players chop together");
        Assert.True(other.Count(Wood) > 0 && w.Sink.Of<ItemsGainedEvent>(Other).Count > 0, "the other player gets its own drops");
    }

    static void OverflowPile()
    {
        var w = Setup();
        FillUp(w.Inv);
        int woodBefore = w.Inv.Count(Wood);
        Strike(w, Me, Tree);
        var upsert = w.Sink.Events.Single(e => e.Event is PileUpsertEvent);
        Assert.Equal(0, upsert.To, "pile broadcast");
        var pe = (PileUpsertEvent)upsert.Event;
        Assert.Equal(0, pe.DroppedByNetId, "overflow is nobody's drop");
        var pile = w.Piles.Get(pe.Pile.Id);
        Assert.True(pile != null && !ReferenceEquals(pile, pe.Pile), "event carries a copy of the stored pile");
        Assert.Near(10 - (0.3 + 0.35), pile.X, 1e-6, "pile between node and player");
        Assert.Near(20, pile.Z, 1e-9, "pile on the line node → player");
        Assert.True(pile.Items.Any(i => i.Item == Wood && i.Count >= 1), "wood on the pile");
        Assert.Equal(woodBefore, w.Inv.Count(Wood), "nothing went into the inventory");
        Assert.Equal(GameAuthority.TextInventoryFullDropped, w.Sink.Of<NoticeEvent>(Me).Single().Text, "notice to the player");
        Assert.False(w.Sink.Events.Any(e => e.Event is ItemsGainedEvent), "no gain when nothing fit");
        // 0.13: the one sync left only reports the axe's wear (tool durability).
        Assert.True(w.Sink.Events.Where(e => e.Event is InventorySyncEvent).All(e => ((InventorySyncEvent)e.Event).Slots.Sum(s => s.Item == Wood ? s.Count : 0) == woodBefore), "no items gained in the sync");

        w.Sink.Clear();
        Strike(w, Me, Tree);
        var second = w.Sink.Of<PileUpsertEvent>(Me).Single();
        Assert.Equal(pile.Id, second.Pile.Id, "the next overflow joins the pile");
        Assert.Equal(1, w.Piles.All.Count, "still one pile");
    }

    static void TakePile()
    {
        var w = Setup();
        var pile = w.Piles.Drop(9.5, 20, new[] { new ItemStack(Wood, 60), new ItemStack(Stone, 5) });
        w.Inv.Add(Stone, 50 * 20); // 2 tools + 20 stone stacks = 22 slots used, 2 free
        Assert.Equal(2, w.Inv.SlotCount - w.Inv.ToData().Count, "two free slots");

        w.Authority.Handle(Me, new TakePileCommand(pile.Id));
        Assert.True(w.Piles.Get(pile.Id) == pile, "pile still there (partly taken)");
        var upsert = w.Sink.Of<PileUpsertEvent>(Me).Single();
        Assert.Equal(0, w.Sink.Events.First(e => e.Event is PileUpsertEvent).To, "pile change broadcast");
        Assert.Equal(pile.Items.Sum(i => i.Count), upsert.Pile.Items.Sum(i => i.Count), "event shows what is left");
        int stackSize = ItemDatabase.StackSizeOf(Wood);
        Assert.Equal(Math.Min(60, 2 * stackSize), w.Inv.Count(Wood), "wood fills the free slots");
        var gains = w.Sink.Of<ItemsGainedEvent>(Me);
        Assert.True(gains.Count >= 1 && gains.All(g => g.From == null), "gains from a pile have no node");
        Assert.True(w.Sink.Events.Any(e => e.To == Me && e.Event is InventorySyncEvent), "inventory synced");

        w.Sink.Clear();
        if (w.Inv.SpaceFor(Wood) > 0) w.Inv.Add(Wood, w.Inv.SpaceFor(Wood));
        if (w.Inv.SpaceFor(Stone) > 0) w.Inv.Add(Stone, w.Inv.SpaceFor(Stone));
        w.Authority.Handle(Me, new TakePileCommand(pile.Id));
        Assert.Equal(GameAuthority.TextInventoryFull, w.Sink.Of<NoticeEvent>(Me).Single().Text, "nothing fits: notice");
        Assert.Equal(1, w.Sink.Events.Count, "nothing else");

        w.Sink.Clear();
        w.Inv.LoadData(Kit().ToData());
        w.Authority.UpdatePosition(Me, 9.5 - Balancing.Current.PickupRadius - GameAuthority.PickupSlack - 0.1, 20, false);
        w.Authority.Handle(Me, new TakePileCommand(pile.Id));
        Assert.Equal(0, w.Sink.Events.Count, "out of reach: ignored quietly");
        w.Authority.UpdatePosition(Me, 9.5, 20, true);
        w.Authority.Handle(Me, new TakePileCommand(pile.Id));
        Assert.Equal(0, w.Sink.Events.Count, "swimming: ignored quietly");

        w.Authority.UpdatePosition(Me, 9.5 - Balancing.Current.PickupRadius - 0.9, 20, false);
        w.Authority.Handle(Me, new TakePileCommand(pile.Id));
        Assert.True(w.Piles.Get(pile.Id) == null, "everything taken (latency slack)");
        Assert.Equal(pile.Id, w.Sink.Events.Single(e => e.To == 0 && e.Event is PileRemovedEvent).Event is PileRemovedEvent r ? r.PileId : -1, "removal broadcast");

        w.Sink.Clear();
        w.Authority.Handle(Me, new TakePileCommand(pile.Id));
        var stale = w.Sink.Events.Single();
        Assert.True(stale.To == Me && stale.Event is PileRemovedEvent, "gone pile: the sender's mirror is corrected");
    }

    static void DropSlot()
    {
        var w = Setup();
        w.Inv.Add(Wood, 19);
        int slot = Enumerable.Range(0, w.Inv.SlotCount).First(i => w.Inv[i].Item == Wood);

        w.Authority.Handle(Me, new DropSlotCommand(slot, 8.8, 21.6));
        var pe = w.Sink.Of<PileUpsertEvent>(Me).Single();
        Assert.Equal(Me, pe.DroppedByNetId, "dropper named");
        Assert.Equal(0, w.Sink.Events.First(e => e.Event is PileUpsertEvent).To, "broadcast");
        Assert.True(pe.Pile.X == 8.8 && pe.Pile.Z == 21.6, "at the requested spot");
        Assert.Equal(0, w.Inv.Count(Wood), "slot emptied");
        var sync = w.Sink.Of<InventorySyncEvent>(Me).Single();
        Assert.False(sync.Slots.Any(s => s.Item == Wood), "sync without the wood");

        w.Sink.Clear();
        w.Inv.Add(Stone, 3);
        slot = Enumerable.Range(0, w.Inv.SlotCount).First(i => w.Inv[i].Item == Stone);
        w.Authority.Handle(Me, new DropSlotCommand(slot, 30, 20));
        var far = w.Sink.Of<PileUpsertEvent>(Me).Single();
        Assert.True(far.Pile.X == 8.8 && far.Pile.Z == 20, "too far: dropped at the player");
        w.Authority.Handle(Me, new DropSlotCommand(slot, double.NaN, 0));
        w.Authority.Handle(Me, new DropSlotCommand(-1, 8.8, 20));
        w.Authority.Handle(Me, new DropSlotCommand(99, 8.8, 20));
        Assert.Equal(2, w.Sink.Events.Count, "empty or invalid slots: nothing");
        Assert.Equal(2, w.Piles.All.Count, "two piles");
    }

    static void InventoryCommands()
    {
        var w = Setup();
        w.Inv.Add(Wood, 10);
        w.Inv.Add(Stone, 4);

        w.Authority.Handle(Me, new MoveSlotCommand(2, 10));
        Assert.Equal(Wood, w.Inv[10].Item, "moved");
        Assert.True(w.Sink.Events.Single() is { To: Me, Event: InventorySyncEvent }, "sync to the owner");

        w.Sink.Clear();
        w.Authority.Handle(Me, new SplitSlotCommand(10));
        Assert.Equal(5, w.Inv[10].Count, "split keeps half");
        Assert.Equal(5, w.Inv[2].Count, "other half in the first empty slot");
        Assert.True(w.Sink.Events.Single() is { To: Me, Event: InventorySyncEvent }, "sync after split");

        w.Sink.Clear();
        w.Authority.Handle(Me, new SortInventoryCommand());
        Assert.Equal(Axe, w.Inv[0].Item, "tools first");
        Assert.Equal(10, w.Inv.Count(Wood), "nothing lost");
        Assert.True(w.Inv[3].IsEmpty || w.Inv.ToData().Count == 4, "stacks merged");
        var sync = (InventorySyncEvent)w.Sink.Events.Single().Event;
        Assert.Equal(InventoryText(w.Inv.ToData()), InventoryText(sync.Slots), "sync equals the inventory");

        w.Sink.Clear();
        w.Authority.Handle(Me, new MoveSlotCommand(-3, 500));
        Assert.True(w.Sink.Events.Single() is { To: Me, Event: InventorySyncEvent }, "invalid move: still a sync (heals the client)");
    }

    static void Snapshot()
    {
        var w = Setup();
        Strike(w, Me, Tree);
        w.Piles.Drop(1, 1, new[] { new ItemStack(Stone, 2) });
        var snap = w.Authority.Snapshot();
        Assert.Equal(w.Changes.Now, snap.Now, "game time");
        Assert.Equal(1, snap.Nodes.Count, "one node state");
        Assert.True(snap.Nodes[0].Node == Tree && w.Changes.TryGet(Tree, out var st) && st == snap.Nodes[0].State, "node state");
        Assert.Equal(1, snap.Piles.Count, "one pile");
        Assert.False(ReferenceEquals(snap.Piles[0], w.Piles.All.First()), "piles are copies");
        snap.Piles[0].Items[0].Count = 99;
        Assert.Equal(2, w.Piles.All.First().Items[0].Count, "the live pile is untouched");
    }

    static void LocalPath()
    {
        var w = Setup();
        var local = new LocalActions(w.Authority, Me);
        w.Authority.Sink = new LocalSink(local);
        var got = new List<GameEvent>();
        local.EventReceived += got.Add;
        Assert.True(local.IsAuthority && local.LocalNetId == Me, "local actions");

        local.Send(new StrikeNodeCommand(Tree));
        Assert.True(got.Count >= 3, "events arrive during Send");
        Assert.True(got[0] is NodeChangedEvent { Fx: NodeFx.Strike }, "node change first");
        Assert.True(got[1] is InventorySyncEvent, "then the inventory");
        Assert.True(got.Skip(2).All(e => e is ItemsGainedEvent), "then the gains");

        w.Authority.AddPlayer(Other, Kit(), 11, 20);
        got.Clear();
        w.Changes.Now += 1;
        w.Authority.Handle(Other, new StrikeNodeCommand(Tree));
        Assert.True(got.Count == 1 && got[0] is NodeChangedEvent { ByNetId: Other }, "a remote player's hit is seen, its gains are not");
    }

    static void MirrorMatchesAuthority()
    {
        var w = Setup();
        w.Authority.AddPlayer(Other, Kit(), 11.2, 20);
        // Before the client joins: some history.
        Strike(w, Me, Tree);
        w.Inv.Add(Stone, 7);
        w.Authority.Handle(Me, new DropSlotCommand(2, 8, 18));
        Assert.Equal(1, w.Piles.All.Count, "a pile before the join");

        // The client of player 2 joins: snapshot, own inventory from the welcome.
        var mirrorChanges = new WorldChanges(Seed);
        var mirrorPiles = new PileStore();
        var mirrorInv = new Inventory(24);
        var sent = new List<GameCommand>();
        var mirror = new ClientMirror(mirrorChanges, mirrorPiles, mirrorInv, Other, sent.Add);
        Assert.False(mirror.IsAuthority, "client");
        mirror.ApplySnapshot(RoundTrip(w.Authority.Snapshot()));
        mirrorInv.LoadData(w.Authority.InventoryOf(Other).ToData());
        int delivered = 0, raised = 0;
        var kinds = new HashSet<Type>();
        mirror.EventReceived += e => { raised++; kinds.Add(e.GetType()); };
        w.Sink.Clear();

        void Pump()
        {
            foreach (var (to, e) in w.Sink.Events)
            {
                if (to != 0 && to != Other) continue;
                mirror.Deliver(RoundTrip(e));
                delivered++;
            }
            w.Sink.Clear();
        }

        // Commands of the client go through its send delegate to the authority.
        mirror.Send(new StrikeNodeCommand(Tree));
        Assert.Equal(1, sent.Count, "command handed to the network");
        foreach (var c in sent) { w.Changes.Now += 1; w.Authority.Handle(Other, RoundTrip(c)); }
        sent.Clear();
        Pump();

        // Both players finish the tree; player 2's inventory is full, so its drops overflow.
        FillUp(w.Authority.InventoryOf(Other));
        w.Authority.Handle(Other, new SortInventoryCommand());
        Pump();
        for (int i = 0; i < 10 && !w.Changes.IsDepleted(Tree); i++)
        {
            Strike(w, i % 2 == 0 ? Me : Other, Tree);
            Pump();
        }
        Assert.True(w.Changes.IsDepleted(Tree), "tree felled");
        Assert.True(mirrorChanges.IsDepleted(Tree), "mirror knows the tree is gone");

        // Player 2 frees space and takes the overflow pile; player 1 takes its own dropped pile.
        var inv2 = w.Authority.InventoryOf(Other);
        w.Authority.Handle(Other, new DropSlotCommand(5, 11, 21));
        Pump();
        var overflow = w.Piles.Near(11.2, 20, 3).First(p => p.Items.Any(i => i.Item == Wood));
        w.Authority.UpdatePosition(Other, overflow.X, overflow.Z, false);
        w.Authority.Handle(Other, new TakePileCommand(overflow.Id));
        Pump();
        w.Authority.UpdatePosition(Me, 8, 18, false);
        w.Authority.Handle(Me, new TakePileCommand(w.Piles.Near(8, 18, 0.5).First().Id));
        Pump();
        w.Authority.Handle(Other, new MoveSlotCommand(0, 23));
        w.Authority.Handle(Other, new SplitSlotCommand(1));
        Pump();

        // Regenerating rock: player 1 mines a little.
        w.Authority.UpdatePosition(Me, 37.6, 20, false);
        Strike(w, Me, Rock);
        Strike(w, Me, Rock);
        Pump();
        mirrorChanges.Now = w.Changes.Now;

        Assert.True(delivered > 10 && raised == delivered, $"every delivered event raised ({delivered}/{raised})");
        foreach (var t in new[] { typeof(NodeChangedEvent), typeof(PileUpsertEvent), typeof(PileRemovedEvent), typeof(InventorySyncEvent), typeof(ItemsGainedEvent), typeof(NoticeEvent) })
            Assert.True(kinds.Contains(t), $"mirror test covers {t.Name}");
        Assert.Equal(Describe(w.Changes), Describe(mirrorChanges), "same node states");
        Assert.Equal(w.Changes.UnitsLeft(Rock, w.RockFacts.MaxUnits, w.RockFacts.RegenPerHour),
            mirrorChanges.UnitsLeft(Rock, w.RockFacts.MaxUnits, w.RockFacts.RegenPerHour), "same units left");
        Assert.Equal(Describe(w.Piles), Describe(mirrorPiles), "same piles");
        Assert.Equal(InventoryText(inv2.ToData()), InventoryText(mirrorInv.ToData()), "same inventory");
        Assert.True(mirrorPiles.NextId >= mirrorPiles.All.Select(p => p.Id).DefaultIfEmpty(0).Max() + 1, "mirror NextId consistent");

        // A fresh client joining now gets the same state from the snapshot alone.
        var late = new ClientMirror(new WorldChanges(Seed), new PileStore(), new Inventory(24), 3, null);
        late.ApplySnapshot(RoundTrip(w.Authority.Snapshot()));
        Assert.Equal(Describe(w.Changes), Describe(late.Changes), "late join: same node states");
        Assert.Equal(Describe(w.Piles), Describe(late.Piles), "late join: same piles");
        Assert.Equal(w.Changes.Now, late.Changes.Now, "late join: same game time");
        late.Send(new SortInventoryCommand()); // no send delegate: nothing happens
    }

    // ---------------------------------------------------------------- helpers

    static readonly JsonSerializerOptions Json = new() { IncludeFields = false };

    static T RoundTrip<T>(T value) where T : class =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Json), Json);

    static GameEvent RoundTrip(GameEvent e) => JsonSerializer.Deserialize<GameEvent>(JsonSerializer.Serialize(e, Json), Json);

    static GameCommand RoundTrip(GameCommand c) => JsonSerializer.Deserialize<GameCommand>(JsonSerializer.Serialize(c, Json), Json);

    static string Describe(WorldChanges changes) =>
        string.Join(" ", changes.All().Select(kv => $"{kv.Key}={kv.Value.Units:0.###}/{kv.Value.MaxUnits}/{kv.Value.Status}/{kv.Value.LastTime:0.###}"));

    static string Describe(PileStore piles) =>
        string.Join(" ", piles.All.OrderBy(p => p.Id).Select(p =>
            $"#{p.Id}@{p.X:0.###},{p.Z:0.###}:" + string.Join(",", p.Items.Select(i => $"{i.Item}×{i.Count}"))));

    static string InventoryText(List<SlotData> data) =>
        string.Join(" ", data.Where(s => s.Count > 0).OrderBy(s => s.Slot).Select(s => $"{s.Slot}:{s.Item}×{s.Count}"));
}
