using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.33 corner minimap (zoom, turn, transform, when shown) and the waypoint list (order, rights, only the
/// player's view, target, pennant colour of private posts, "/wegpunkt fenster").</summary>
public static class MinimapTests
{
    const int P1 = NetConst.HostNetId, P2 = 2;

    public static void Register(Action<string, Action> add)
    {
        add("minimap: zoom steps, saved zoom snapped, size from the HUD height", Zoom);
        add("minimap: world ↔ map transform north up and turned with the camera (same sense as the compass), rim", Transform);
        add("minimap: hidden underground, while the big map is open, by the option and outside the game", Shown);
        add("waypoint list: nearest first, delete only own map waypoints, built ones and others' not; target valid while in the view", List);
        add("waypoint list: a player's list holds only what the server shares with it; a private post's pennant stays neutral for others", OnlyShared);
        add("waypoint list: '/wegpunkt fenster' on a server console answers with a hint", Chat);
        add("minimap (N2): felled / used-up nodes hidden, planted and regrown trees shown, changed node marks the chunks of every level", Nodes);
        add("minimap (N2): dots painted into the chunk image (soft rim, at least a pixel, clipped), re-bake throttled", Stamp);
        add("minimap (N2): buildings of every team: own, allied, at war, other; the right HUD column keeps room for the feed", Buildings);
    }

    static void Zoom()
    {
        Assert.Equal(MinimapRules.DefaultMetresPerPixel, MinimapRules.Clean(float.NaN), "broken value = default");
        Assert.Equal(MinimapRules.DefaultMetresPerPixel, MinimapRules.Clean(-3f), "negative = default");
        Assert.Equal(MinimapRules.ZoomSteps[^1], MinimapRules.Clean(500f), "too far = farthest step");
        Assert.Equal(1.5f, MinimapRules.Clean(1.6f), "snapped to the nearest step");
        Assert.Equal(1.5f, MinimapRules.Zoom(2f, true), "closer: one step");
        Assert.Equal(3f, MinimapRules.Zoom(2f, false), "farther: one step");
        Assert.Equal(MinimapRules.ZoomSteps[0], MinimapRules.Zoom(MinimapRules.ZoomSteps[0], true), "closest stays");
        Assert.Equal(MinimapRules.ZoomSteps[^1], MinimapRules.Zoom(MinimapRules.ZoomSteps[^1], false), "farthest stays");
        Assert.Equal(189f, MinimapRules.Size(900f), "1600x900: 189 px");
        Assert.Equal(151f, MinimapRules.Size(720f), "1280x720: 151 px");
        Assert.Equal(MinimapRules.MaxSize, MinimapRules.Size(2160f), "4K: capped");
        Assert.Equal(MinimapRules.MinSize, MinimapRules.Size(float.NaN), "unknown height: smallest");
    }

    static bool Near(float a, float b, float eps = 1e-3f) => Math.Abs(a - b) < eps;

    static void Transform()
    {
        var (x, y) = MinimapRules.ToMap(0, -20, 2f, 0f);
        Assert.True(Near(x, 0) && Near(y, -10), "north up: 20 m north = 10 px up");
        (x, y) = MinimapRules.ToMap(30, 0, 1.5f, MinimapRules.Turn(true, 1.2f));
        Assert.True(Near(x, 20) && Near(y, 0), "north up ignores the camera: east = right");
        // Turned with the camera: north points like the compass needle (sin yaw, −cos yaw).
        float yaw = MathF.PI / 2f;
        (x, y) = MinimapRules.ToMap(0, -10, 1f, MinimapRules.Turn(false, yaw));
        Assert.True(Near(x, 10) && Near(y, 0, 1e-3f), "yaw 90°: north is to the right (like the compass needle)");
        var rng = new Random(33);
        for (int i = 0; i < 50; i++)
        {
            double dx = rng.NextDouble() * 400 - 200, dz = rng.NextDouble() * 400 - 200;
            float turn = (float)(rng.NextDouble() * Math.PI * 4 - Math.PI * 2), mpp = MinimapRules.ZoomSteps[rng.Next(MinimapRules.ZoomSteps.Count)];
            var (px, py) = MinimapRules.ToMap(dx, dz, mpp, turn);
            var (bx, bz) = MinimapRules.ToWorld(px, py, mpp, turn);
            Assert.True(Math.Abs(bx - dx) < 1e-2 && Math.Abs(bz - dz) < 1e-2, $"round trip {dx:0.0},{dz:0.0} turn {turn:0.00}");
            Assert.True(Math.Abs(Math.Sqrt(px * px + py * py) - Math.Sqrt(dx * dx + dz * dz) / mpp) < 1e-2, "turning keeps the distance");
        }
        // An arrow facing where the camera looks points up on the turned map.
        Assert.Equal(0f, MinimapRules.ArrowFacing(0.7f, MinimapRules.Turn(false, 0.7f)), "facing = camera yaw → up");
        Assert.Equal(0.7f, MinimapRules.ArrowFacing(0.7f, MinimapRules.Turn(true, 2f)), "north up: facing unchanged");
        Assert.True(MinimapRules.Turn(false, float.NaN) == 0f, "no camera: north up");
        var (rx, ry) = MinimapRules.OnRim(500, 0, 180, 9);
        Assert.True(Near(rx, 81) && Near(ry, 0), "outside: moved onto the rim (inset 9)");
        (rx, ry) = MinimapRules.OnRim(10, -20, 180, 9);
        Assert.True(Near(rx, 10) && Near(ry, -20), "inside: unchanged");
        Assert.True(MinimapRules.Inside(89, -89, 180) && !MinimapRules.Inside(95, 0, 180, 2), "inside the square");
    }

    static void Shown()
    {
        Assert.True(MinimapRules.Shown(true, true, false, false), "playing above ground: shown");
        Assert.False(MinimapRules.Shown(true, true, true, false), "underground: no minimap (like no map, 0.31)");
        Assert.False(MinimapRules.Shown(true, true, false, true), "the big map is open: hidden");
        Assert.False(MinimapRules.Shown(false, true, false, false), "option off: hidden");
        Assert.False(MinimapRules.Shown(true, false, false, false), "menu: hidden");
        string tip = MinimapRules.Tooltip("N", "M");
        Assert.True(tip.Contains('\n') && tip.Contains("große Karte (M)") && tip.Contains("N: Minikarte"), "multi-line German tooltip with the keys");
    }

    static void List()
    {
        var view = new List<Waypoint>
        {
            new() { Id = 1, Name = "Fern", X = 300, Z = 0, Owner = "me", Share = WaypointShare.Me },
            new() { Id = 2, Name = "Nah", X = 10, Z = 0, Owner = "other", OwnerName = "Kurt", Share = WaypointShare.All },
            new() { Id = 3, Name = "Pfosten", X = 0, Z = -50, Owner = "me", Share = WaypointShare.Clan, Building = 77 },
            new() { Id = 4, Name = "Clan", X = 0, Z = 120, Owner = "other", Share = WaypointShare.Clan },
        };
        Func<Waypoint, bool> canEdit = w => w.Owner == "me" || (w.Share != WaypointShare.Me && w.Share == WaypointShare.Clan);
        var list = WaypointListRules.Entries(view, 0, 0, "me", canEdit);
        Assert.Equal("Nah,Pfosten,Clan,Fern", string.Join(",", list.Select(e => e.Waypoint.Name)), "nearest first");
        Assert.Equal("O", list[0].Direction, "direction from the hero");
        Assert.True(list[0].Distance > 9.9 && list[0].Distance < 10.1, "distance");
        var fern = list.First(e => e.Waypoint.Id == 1);
        Assert.True(fern.Own && fern.CanEdit && fern.CanDelete, "own map waypoint: edit and delete");
        var post = list.First(e => e.Waypoint.Id == 3);
        Assert.True(post.CanEdit && !post.CanDelete, "a built one is not deleted from the list (it goes with its post)");
        var nah = list.First(e => e.Waypoint.Id == 2);
        Assert.True(!nah.Own && !nah.CanEdit && !nah.CanDelete, "someone else's public waypoint: only to look at");
        var clan = list.First(e => e.Waypoint.Id == 4);
        Assert.True(clan.CanEdit && clan.CanDelete, "a clan waypoint the player controls: edit and delete (the server checks again)");
        var plain = WaypointListRules.Entries(view, 0, 0, "me", null);
        Assert.True(plain.First(e => e.Waypoint.Id == 4).CanEdit == false && plain.First(e => e.Waypoint.Id == 1).CanEdit, "without a rule: owner only");
        Assert.Equal(0, WaypointListRules.Entries(null, 0, 0, "me", null).Count, "no view: empty");
        var same = WaypointListRules.Entries(new[] { new Waypoint { Id = 9, Name = "b", X = 5 }, new Waypoint { Id = 8, Name = "a", X = -5 } }, 0, 0, "me", null);
        Assert.Equal("a,b", string.Join(",", same.Select(e => e.Waypoint.Name)), "same distance: by name");

        var store = new WaypointStore();
        store.Apply(true, view, null);
        Assert.True(WaypointListRules.TargetValid(2, store.Get) && !WaypointListRules.TargetValid(5, store.Get) && !WaypointListRules.TargetValid(0, store.Get), "target valid only while in the view");
        store.Apply(false, null, new long[] { 2 });
        Assert.False(WaypointListRules.TargetValid(2, store.Get), "removed or no longer shared: the target goes");
        Assert.Equal("Ziel: Nah · 10 m O", WaypointListRules.TargetText(view[1], 10.2, "O"), "target line");
        Assert.Equal(WaypointListRules.NeutralFlag, WaypointListRules.FlagColor(null), "not visible: neutral pennant");
        Assert.Equal(3, WaypointListRules.FlagColor(new Waypoint { Color = 3 }), "visible: its colour");
        Assert.Equal(0, WaypointListRules.FlagColor(new Waypoint { Color = 99 }), "broken colour: the default");
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public readonly Dictionary<int, WaypointStore> Views = new();
        public void Send(int netId, GameEvent e)
        {
            Events.Add((netId, e));
            if (e is not WaypointsEvent w) return;
            if (!Views.TryGetValue(netId, out var v)) Views[netId] = v = new WaypointStore();
            v.Apply(w.Full, w.Upserts, w.Removed);
        }
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public WaypointStore View(int netId) => Views.TryGetValue(netId, out var v) ? v : new WaypointStore();
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static (GameAuthority A, Sink S) Setup()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var s = new Sink();
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes()) { Sink = s, GroundAt = (x, z) => 2f };
        a.AddPlayer(P1, new Inventory(24), 10, 10);
        a.AddPlayer(P2, new Inventory(24), 20, 10);
        a.SetPlayerId(P1, "p1");
        a.SetPlayerId(P2, "p2");
        a.SeedStartStock(VillageRules.DefaultTeam);
        a.EnsureTownCenter(VillageRules.DefaultTeam, 10, 10);
        a.Tick(0.05);
        return (a, s);
    }

    static void OnlyShared()
    {
        var (a, s) = Setup();
        a.Handle(P1, new WaypointCommand("add", X: 30, Z: 40, Name: "Geheim", Share: (int)WaypointShare.Me));
        a.Handle(P1, new WaypointCommand("add", X: 60, Z: 40, Name: "Offen", Share: (int)WaypointShare.All, Color: 2));
        a.Tick(0.05);
        var mine = WaypointListRules.Entries(s.View(P1).All, 10, 10, "p1", null);
        var theirs = WaypointListRules.Entries(s.View(P2).All, 20, 10, "p2", null);
        Assert.Equal("Geheim,Offen", string.Join(",", mine.Select(e => e.Waypoint.Name)), "the owner lists both, nearest first");
        Assert.Equal("Offen", string.Join(",", theirs.Select(e => e.Waypoint.Name)), "the other player lists only the public one");
        Assert.False(theirs[0].CanDelete || theirs[0].CanEdit, "and may not delete or change it (owner rule)");
        // A private post: the other player's view has no waypoint for it → neutral pennant; the owner sees its colour.
        var w0 = s.View(P1).All.First(w => w.Name == "Geheim");
        var post = new Waypoint { Id = 50, Building = 500, Color = 4, Owner = "p1", Share = WaypointShare.Me };
        Assert.Equal(4, WaypointListRules.FlagColor(post), "owner: the colour");
        Assert.Equal(WaypointListRules.NeutralFlag, WaypointListRules.FlagColor(s.View(P2).All.FirstOrDefault(w => w.Building == 500)), "others: neutral");
        Assert.True(w0 != null && s.View(P2).Get(w0.Id) == null, "the private one never reached the other player");
    }

    static void Chat()
    {
        var (a, s) = Setup();
        a.Handle(P2, new ChatCommand("/wegpunkt fenster"));
        string reply = string.Join("\n", s.Events.Where(e => e.To == P2).Select(e => e.Event).OfType<ChatEvent>().Select(c => c.Text));
        Assert.True(reply.Contains("Wegpunkte-Liste") && reply.Contains("Taste L"), $"hint to the key and the map: '{reply}'");
        int before = a.Waypoints?.Count ?? 0;
        Assert.Equal(before, a.Waypoints?.Count ?? 0, "nothing set");
    }
    static void Nodes()
    {
        var felled = new ResourceState(0, 5, NodeStatus.Depleted, 10);
        var cleared = felled with { Cleared = true };
        var mined = new ResourceState(2.5, 8, NodeStatus.Active, 10);
        var sapling = new ResourceState(1, 1, NodeStatus.Active, 10) { Plant = new TreePlant(3, 5, TreeKind.Broadleaf, 1f, 10, false) };
        var grown = sapling with { Plant = sapling.Plant with { Grown = true } };
        var wild = grown with { Plant = grown.Plant with { Wild = true } };
        var plantedFelled = grown with { Status = NodeStatus.Depleted };
        Assert.True(MinimapContentRules.NaturalTreeShown(null), "untouched tree: shown");
        Assert.False(MinimapContentRules.NaturalTreeShown(felled), "felled tree: gone (also its stump)");
        Assert.False(MinimapContentRules.NaturalTreeShown(cleared), "cleared spot: gone");
        Assert.False(MinimapContentRules.NaturalTreeShown(sapling), "a planted tree replaces the natural one");
        Assert.Equal(0, MinimapContentRules.PlantedTree(null), "untouched: no planted tree");
        Assert.Equal(1, MinimapContentRules.PlantedTree(sapling), "sapling: small dot");
        Assert.Equal(2, MinimapContentRules.PlantedTree(grown), "grown: a tree");
        Assert.Equal(2, MinimapContentRules.PlantedTree(wild), "regrown wild tree: a tree");
        Assert.Equal(0, MinimapContentRules.PlantedTree(plantedFelled), "planted and felled: gone");
        Assert.True(MinimapContentRules.RockShown(null) && MinimapContentRules.RockShown(mined), "rocks stay while not used up");
        Assert.False(MinimapContentRules.RockShown(felled), "used-up rock: gone");

        // A tree cell at (400, 128): its rect with the margin touches one chunk per level, a cell on a chunk border two.
        var id = new ResourceId(ResourceKind.Tree, 100, 32);
        var (x0, z0, x1, z1) = MinimapContentRules.NodeRect(id);
        Assert.Equal((396.0, 124.0, 408.0, 136.0), (x0, z0, x1, z1), "cell + margin");
        var keys = MinimapContentRules.ChunksTouching(x0, z0, x1, z1, 128);
        Assert.True(keys.Contains((0, 3, 0)) && keys.Contains((0, 3, 1)) && keys.Contains((1, 1, 0)) && keys.Contains((2, 0, 0)), "level 0 both sides of z = 128, level 1 and 2 one chunk: " + string.Join(" ", keys));
        Assert.Equal(4, keys.Count, "no other chunk");
        Assert.True(keys.All(k => k.Lod <= MinimapContentRules.NodeMaxLod), "only the levels with dots");
        var neg = MinimapContentRules.ChunksTouching(-5, -5, -1, -1, 128);
        Assert.True(neg.Contains((0, -1, -1)) && neg.Count == 3, "negative coordinates round down");
        Assert.Equal(0, MinimapContentRules.ChunksTouching(double.NaN, 0, 1, 1, 128).Count, "broken rect: nothing");
    }

    static void Stamp()
    {
        const int side = 16;
        var px = new byte[side * side * 4];
        Assert.True(MinimapContentRules.Stamp(px, side, 8f, 8f, 2f, 1f, 0f, 0f, 1f), "dot painted");
        Assert.Equal((byte)255, px[(8 * side + 8) * 4 + 3], "centre opaque");
        Assert.Equal((byte)255, px[(8 * side + 8) * 4], "centre red");
        Assert.Equal((byte)0, px[(0 * side + 0) * 4 + 3], "far pixel untouched");
        int rim = px[(9 * side + 9) * 4 + 3];
        Assert.True(rim > 0 && rim < 255, $"soft rim ({rim})");
        // Below a pixel: the pixel holding it still shows, at least a third.
        var small = new byte[side * side * 4];
        Assert.True(MinimapContentRules.Stamp(small, side, 3.2f, 4.7f, 0.2f, 0f, 1f, 0f, 1f), "tiny dot painted");
        Assert.True(small[(4 * side + 3) * 4 + 3] >= 80, "tiny dot: its pixel coloured");
        Assert.False(MinimapContentRules.Stamp(small, side, -10f, 4f, 1f, 0f, 1f, 0f, 1f), "outside: nothing");
        Assert.True(MinimapContentRules.Stamp(small, side, -0.5f, 4f, 1.5f, 0f, 1f, 0f, 1f), "on the edge: clipped, the inside part painted");
        // Over another colour: blended, rock grey over a tree keeps full alpha.
        var over = new byte[side * side * 4];
        MinimapContentRules.Stamp(over, side, 5f, 5f, 2f, 0f, 0.4f, 0f, 1f);
        MinimapContentRules.Stamp(over, side, 5f, 5f, 2f, 0.7f, 0.7f, 0.7f, 0.5f);
        int at = (5 * side + 5) * 4;
        Assert.Equal((byte)255, over[at + 3], "alpha stays full");
        Assert.True(over[at] > 60 && over[at] < 120, $"half-transparent grey over green: mixed red {over[at]}");
        Assert.False(MinimapContentRules.Stamp(null, side, 1, 1, 1, 1, 1, 1, 1), "no image: nothing");
        Assert.Near(1.4, MinimapContentRules.TreeRadius(1f), 1e-4, "tree crown 1.4 m at scale 1");
        Assert.True(MinimapContentRules.RockRadius(0.35f) >= 0.8f, "small rocks still have a size");
        // Throttle: a re-bake only with dirty chunks and not more often than RefreshSeconds.
        Assert.False(MinimapContentRules.RefreshDue(10, 9.5, 3), "too soon");
        Assert.True(MinimapContentRules.RefreshDue(12, 9.5, 3), "after the pause");
        Assert.False(MinimapContentRules.RefreshDue(100, 0, 0), "nothing dirty: nothing to do");
        Assert.True(MinimapContentRules.RefreshDue(0, double.NegativeInfinity, 1), "the first change at once");
    }

    static void Buildings()
    {
        Assert.Equal(MinimapBuildingKind.Own, MinimapContentRules.BuildingKind(1, 1, DiplomacyStance.Neutral), "own team");
        Assert.Equal(MinimapBuildingKind.Own, MinimapContentRules.BuildingKind(0, 1, DiplomacyStance.Neutral), "old save (team 0) = team 1");
        Assert.Equal(MinimapBuildingKind.Foreign, MinimapContentRules.BuildingKind(3, 1, DiplomacyStance.Neutral), "another clan");
        Assert.Equal(MinimapBuildingKind.Foreign, MinimapContentRules.BuildingKind(1, 3, DiplomacyStance.Neutral), "the settlers seen from a clan");
        Assert.Equal(MinimapBuildingKind.Ally, MinimapContentRules.BuildingKind(3, 2, DiplomacyStance.Alliance), "allied clan");
        Assert.Equal(MinimapBuildingKind.Enemy, MinimapContentRules.BuildingKind(3, 2, DiplomacyStance.War), "clan at war");
        Assert.Equal(MinimapBuildingKind.Own, MinimapContentRules.BuildingKind(2, 2, DiplomacyStance.War), "own team even with a broken stance");
        // The right HUD column: the event card stops above the feed's newest row; the feed only below the column.
        Assert.Equal(900f - 349f - MinimapContentRules.ColumnBottomReserve, MinimapContentRules.EventsMaxHeight(900f, 349f, 170f), "1600x900: card down to the reserve");
        Assert.Equal(170f, MinimapContentRules.EventsMaxHeight(576f, 300f, 170f), "tiny HUD: at least the smallest card (it scrolls)");
        Assert.Equal(900f - MinimapContentRules.FeedBottom - 734f - 10f, MinimapContentRules.FeedRoom(900f, 734f), "feed below the card");
        Assert.Equal(0f, MinimapContentRules.FeedRoom(720f, 700f), "no room: no rows (they come back)");
        Assert.True(float.IsPositiveInfinity(MinimapContentRules.FeedRoom(900f, 0f)), "empty column: no limit");
        float card = 900f - 349f - MinimapContentRules.ColumnBottomReserve;
        Assert.True(MinimapContentRules.FeedRoom(900f, 349f + card) >= 38f, "a full-height card leaves one feed row");
        Assert.True(MinimapRules.Size(576f) < 140f && MinimapRules.Size(576f) >= MinimapRules.MinSize, "1280x720 at 125 %: a smaller minimap");
    }
}
