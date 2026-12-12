using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>
/// 0.38 "Wege und Ebenen" fixes: path lines with a width and corner fill (rules and the authority, a 0.37 command without
/// the width), the soft look around paths (edges, chamfers, skipped next to buildings), cancelling levelling, ramp,
/// stairs and path sites (plan dropped, refund).
/// </summary>
public static class Ways38Tests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("ways 0.38: path lines – width 1–4, diagonal steps filled, the authority places the cells, old command = width 1", PathLinesTest);
        add("ways 0.38: path look – soft edges into free cells, none next to a building, chamfers at turns and diagonal touches", PathLookTest);
        add("ways 0.38: stairs and platform sites are not walked on (level rules, path search), WayIndex follows the store and the terrain revision, no clock", SitesAndIndex);
        add("ways 0.38: cancelling sites – levelling, ramp, stairs and path sites go at once, the plan is dropped, the cost comes back", CancelSites);
    }

    static void Load() => BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));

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

    static bool FourConnected(List<(int X, int Z)> cells)
    {
        var set = new HashSet<(int, int)>(cells);
        var seen = new HashSet<(int, int)> { cells[0] };
        var todo = new Queue<(int X, int Z)>();
        todo.Enqueue(cells[0]);
        while (todo.Count > 0)
        {
            var (x, z) = todo.Dequeue();
            foreach (var (dx, dz) in PathLook.Sides)
                if (set.Contains((x + dx, z + dz)) && seen.Add((x + dx, z + dz))) todo.Enqueue((x + dx, z + dz));
        }
        return seen.Count == set.Count;
    }

    static void PathLinesTest()
    {
        Load();
        var w1 = PathLines.Cells(0, 0, 5, 0, 1);
        Assert.Equal(6, w1.Count, "width 1: one cell per line cell");
        var w3 = PathLines.Cells(0, 0, 5, 0, 3);
        Assert.Equal(18, w3.Count, "width 3: three rows");
        Assert.True(w3.All(c => c.Z >= -1 && c.Z <= 1) && w3.Contains((0, -1)) && w3.Contains((5, 1)), "width 3 centred on the line");
        Assert.True(PathLines.Cells(0, 0, 0, 3, 2).All(c => c.X >= 0 && c.X <= 1), "width 2: the line and the next column");
        Assert.Equal(4, PathLines.ClampWidth(9), "at most 4");
        Assert.Equal(1, PathLines.ClampWidth(0), "at least 1");
        var diag = PathLines.Cells(0, 0, 4, 4, 1);
        var fill = PathLines.FillCells(0, 0, 4, 4);
        Assert.Equal(4, fill.Count, "four diagonal steps, four fill cells");
        Assert.True(fill.All(diag.Contains) && diag.Count == 9, $"the diagonal holds the line and its fill cells ({diag.Count})");
        Assert.True(FourConnected(diag), "a diagonal path is continuous along its edges");
        Assert.True(FourConnected(PathLines.Cells(0, 0, 7, 3, 1)) && FourConnected(PathLines.Cells(0, 0, 9, 4, 3)), "slanted lines too");
        Assert.True(PathLines.Cells(0, 0, 39, 39, 4).Count <= PathLines.MaxCells, "capped");

        // The authority: a width-3 line places 3 × 5 path sites; a 0.37 command (no width in the JSON) one row.
        var sink = new Sink();
        var a = new GameAuthority(new WorldChanges(9) { Now = 100 }, new PileStore(), new NoNodes()) { Sink = sink, GroundAt = (x, z) => 2f, Events = new EventBus() };
        a.AddPlayer(Me, new Inventory(24), 2, 4);
        a.VillageDeposit(Team, "item.stone", 200);
        a.Handle(Me, new PlaceWallCommand(WayRules.Path, 0, 0, 4, 0, 3));
        var placed = a.Buildings.All.Where(b => b.Def == WayRules.Path).Select(b => (b.X, b.Z)).ToHashSet();
        Assert.True(placed.Count == 15 && PathLines.Cells(0, 0, 4, 0, 3).All(placed.Contains), $"width 3: 15 cells placed ({placed.Count})");
        Assert.Equal(1, sink.Events.OfType<BuildingsPlacedEvent>().Count(), "one event for the line");
        var old = new PlaceWallCommand(WayRules.Path, 0, 6, 3, 6);
        Assert.Equal(1, old.Width, "a command without the width: 1");
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new CommandMsg(new PlaceWallCommand(WayRules.Path, 0, 6, 3, 6, 4))), out var cm, out string err)
                    && cm is CommandMsg { Command: PlaceWallCommand { Width: 4 } }, $"the width goes over the wire ({err})");
        a.Handle(Me, old);
        Assert.Equal(4, a.Buildings.All.Count(b => b.Def == WayRules.Path && b.Z == 6), "old command: one row");
        // Walls stay one cell wide whatever the width says.
        a.VillageDeposit(Team, "item.wood", 50);
        a.Handle(Me, new PlaceWallCommand(DefenseRules.Palisade, 0, 10, 3, 10, 3));
        Assert.Equal(4, a.Buildings.All.Count(b => b.Def == DefenseRules.Palisade), "walls ignore the width");
    }

    static void PathLookTest()
    {
        // An L: x 0..4 on z = 0, then z 1..3 on x = 4; a building on cell (2, 1) beside the path.
        var path = new HashSet<(int, int)>();
        for (int x = 0; x <= 4; x++) path.Add((x, 0));
        for (int z = 1; z <= 3; z++) path.Add((4, z));
        var taken = new HashSet<(int, int)> { (2, 1) };
        bool IsPath(int x, int z) => path.Contains((x, z));
        bool IsFree(int x, int z) => !taken.Contains((x, z));
        Assert.True(PathLook.Edge(IsPath, IsFree, 1, 0, 2), "soft edge into the free cell south of (1, 0)");
        Assert.False(PathLook.Edge(IsPath, IsFree, 2, 0, 2), "no soft edge into the building's cell");
        Assert.False(PathLook.Edge(IsPath, IsFree, 1, 0, 1), "none between two path cells");
        Assert.True(PathLook.Chamfer(IsPath, IsFree, 3, 1, 1), "the inner turn: a chamfer in (3, 1) at its corner towards (4, 0)");
        Assert.False(PathLook.Chamfer(IsPath, IsFree, 3, 1, 3), "not at the far corner");
        Assert.True(PathLook.OuterCorner(IsPath, IsFree, 0, 0, 0), "the start of the line rounds its outer corners");
        Assert.False(PathLook.OuterCorner(IsPath, IsFree, 1, 0, 0), "no outer corner along a straight side");
        // Two cells touching only diagonally: both cells beside the touch get a chamfer.
        var d = new HashSet<(int, int)> { (0, 0), (1, 1) };
        bool DP(int x, int z) => d.Contains((x, z));
        Assert.True(PathLook.Chamfer(DP, (_, _) => true, 1, 0, 3) && PathLook.Chamfer(DP, (_, _) => true, 0, 1, 1), "a diagonal touch is bridged on both sides");
        Assert.False(PathLook.Chamfer(DP, (x, z) => !(x == 1 && z == 0), 1, 0, 3), "not in an occupied cell");
    }

    static void CancelSites()
    {
        Load();
        var terrain = new TerrainEditStore();
        Func<double, double, float> ground = (x, z) => terrain.Apply(x, z, z < 20 ? 2f + (float)Math.Sin(x * 0.7) * 0.3f : 2f + (float)(z - 20) * 0.5f);
        var sink = new Sink();
        var a = new GameAuthority(new WorldChanges(9) { Now = 100 }, new PileStore(), new NoNodes())
            { Sink = sink, GroundAt = ground, Events = new EventBus(), Terrain = terrain, TimedDemolish = true, ConstructionSites = _ => true }; // as in the game
        a.AddPlayer(Me, new Inventory(24), 3, -4);
        a.VillageDeposit(Team, "item.wood", 40);
        a.VillageDeposit(Team, "item.stone", 100);
        a.VillageDeposit(Team, "item.planks", 20);
        int wood0 = a.VillageCount(Team, "item.wood");
        a.Handle(Me, new LevelGroundCommand(0.2, 0.3, 5.5, 3.9, (int)LevelToolRules.Mode.Flatten));
        var plan = terrain.All.Single();
        var site = a.Buildings.Get(plan.Site);
        Assert.True(site != null && wood0 - a.VillageCount(Team, "item.wood") == 4, "levelling ordered and paid");
        a.AddBuildWork(site.Id, 2.0); // some work done already
        sink.Events.Clear();
        a.Handle(Me, new RemoveBuildingCommand(site.Id));
        Assert.True(a.Buildings.Get(site.Id) == null, "the levelling site goes at once (no timed tear-down for a site)");
        a.Tick(0.3);
        Assert.True(terrain.Get(plan.Id) == null, "its planned pad is dropped");
        Assert.True(sink.Events.OfType<BuildingRemovedEvent>().Any(e => e.Id == site.Id) && sink.Events.OfType<TerrainEditEvent>().Any(e => e.Removed && e.Edit.Id == plan.Id),
            "clients are told: site removed, plan removed");
        Assert.Equal(wood0, a.VillageCount(Team, "item.wood"), "the wood comes back into the store");
        Assert.Equal(0, a.LevelsFinished, "nothing levelled");

        // A ramp site the same way.
        a.UpdatePosition(Me, 30, 18, false);
        int stone0 = a.VillageCount(Team, "item.stone");
        a.Handle(Me, new PlaceRampCommand(30, 17, 30, 26));
        var ramp = terrain.All.SingleOrDefault(e => !PadRules.IsPad(e));
        Assert.True(ramp != null, $"ramp planned ({string.Join(" | ", sink.Events.OfType<NoticeEvent>().Select(n => n.Text))})");
        long rampSite = ramp.Site;
        a.Handle(Me, new RemoveBuildingCommand(rampSite));
        a.Tick(0.3);
        Assert.True(a.Buildings.Get(rampSite) == null && terrain.Get(ramp.Id) == null, "the ramp site and its plan are gone");
        Assert.Equal(stone0, a.VillageCount(Team, "item.stone"), "the ramp's cost comes back");

        // Stairs and path sites: gone at once, paid back into the store.
        a.UpdatePosition(Me, 13, 3, false);
        a.Buildings.Add(new Building { Def = WayRules.WallWalk, X = 10, Z = 0, Team = Team });
        int planks0 = a.VillageCount(Team, "item.planks");
        a.Handle(Me, new PlaceBuildingCommand("building.stairs", 10, 1, 0));
        var stairs = a.Buildings.All.FirstOrDefault(b => b.Def == "building.stairs");
        Assert.True(stairs != null && stairs.Construction != null, $"stairs site ({string.Join(" | ", sink.Events.OfType<NoticeEvent>().Select(n => n.Text))})");
        a.Handle(Me, new RemoveBuildingCommand(stairs.Id));
        Assert.True(a.Buildings.Get(stairs.Id) == null && a.VillageCount(Team, "item.planks") == planks0, "the stairs site goes, the planks come back");
        int stone1 = a.VillageCount(Team, "item.stone");
        a.Handle(Me, new PlaceWallCommand(WayRules.Path, 12, 4, 14, 4, 1));
        var paths = a.Buildings.All.Where(b => b.Def == WayRules.Path && b.Construction != null).ToList();
        Assert.Equal(3, paths.Count, "three path sites");
        foreach (var b in paths) a.Handle(Me, new RemoveBuildingCommand(b.Id));
        Assert.True(paths.All(b => a.Buildings.Get(b.Id) == null) && a.VillageCount(Team, "item.stone") == stone1, "path sites go, the stone comes back");
    }

    static float Flat1(double x, double z) => 1f;

    static void SitesAndIndex()
    {
        Load();
        // A short wall walk with wooden stairs (as in WaysTests): finished, the search goes up the stairs.
        BuildingStore Scene(bool stairsSite)
        {
            var store = new BuildingStore();
            for (int x = 6; x <= 8; x++) store.Add(new Building { Def = WayRules.WallWalk, X = x, Z = 1, Team = Team });
            store.Add(new Building { Def = "building.stairs", X = 7, Z = 2, Rotation = 0, Team = Team, Construction = stairsSite ? 0f : null });
            return store;
        }
        var done = Scene(false);
        var site = Scene(true);
        var stairs = site.All.First(b => b.Def == "building.stairs");
        var f = stairs.GetFootprint();
        Assert.True(LevelRules.InWalkable(done, f.CenterX, f.CenterZ), "finished stairs are walked on");
        Assert.True(!LevelRules.InWalkable(site, f.CenterX, f.CenterZ), "a stairs site is not walked on");
        Assert.True(LevelRules.StepTo(site, Flat1, 1f, f.CenterX, f.CenterZ) is { OnStructure: false }, "on a stairs site: only the ground (no slope)");
        Assert.True(LevelRules.StepTo(done, Flat1, 1f, f.CenterX, f.CenterZ - 0.4 * f.D) is { OnStructure: true } || LevelRules.StepTo(done, Flat1, 1f, f.CenterX, f.CenterZ + 0.4 * f.D) is { OnStructure: true }, "finished stairs: their slope");
        Assert.True(!LevelRules.IsWalkable(stairs, BuildingDatabase.Get(stairs.Def)), "IsWalkable(site) = false");
        var up = NavSearch.Run(new NavWorld { Ground = Flat1, Buildings = done, MaxGrade = WalkRules.MaxGrade }, 3.5, 8.5, 1f, 0, false, 8.5, 1.5, 1);
        Assert.True(up.Status == NavStatus.Found && up.Path.LastOrDefault().Level == 1, $"finished: up the stairs ({up.Status})");
        var no = NavSearch.Run(new NavWorld { Ground = Flat1, Buildings = site, MaxGrade = WalkRules.MaxGrade }, 3.5, 8.5, 1f, 0, false, 8.5, 1.5, 1);
        Assert.True(no.Status != NavStatus.Found || no.Path.LastOrDefault().Level != 1, $"site: not up onto the deck ({no.Status})");
        // Through the site on the ground: the search goes around it (no point inside its footprint).
        var across = NavSearch.Run(new NavWorld { Ground = Flat1, Buildings = site, MaxGrade = WalkRules.MaxGrade }, f.CenterX, f.Z1 + 3, 1f, 0, false, f.CenterX, f.Z1 + 0.1, 0);
        Assert.True(across.Path.All(pt => f.DistanceTo(pt.X, pt.Z) > 0), "no path point inside the stairs site");

        // WayIndex: no rebuild without a change (however long), a rebuild for a new store version or terrain revision.
        var ways = new WayIndex();
        ways.Refresh(done, Flat1, 5);
        int r0 = ways.Rebuilds;
        for (int i = 0; i < 3; i++) ways.Refresh(done, Flat1, 5);
        Assert.Equal(r0, ways.Rebuilds, "same version and terrain revision: no rebuild");
        ways.Refresh(done, Flat1, 6);
        Assert.Equal(r0 + 1, ways.Rebuilds, "terrain revision changed: rebuilt");
        done.Add(new Building { Def = WayRules.Path, X = 0, Z = 8, Team = Team });
        ways.Refresh(done, Flat1, 6);
        Assert.Equal(r0 + 2, ways.Rebuilds, "store changed: rebuilt");
        Assert.Equal(1, ways.PathCells, "the new path cell is in");
        var s2 = Scene(true);
        ways.Refresh(s2, Flat1, 6);
        Assert.True(ways.DeckCells == 3, "deck cells");
        var st = s2.All.First(b => b.Def == "building.stairs");
        st.Construction = null;
        s2.Upsert(st); // a site finished in place (the authority upserts it)
        ways.Refresh(s2, Flat1, 6);
        Assert.True(ways.Elevated(f.CenterX, f.CenterZ) != null, "finished in place: the stairs count at once");
    }
}
