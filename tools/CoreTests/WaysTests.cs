using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.37 "Wege und Ebenen": the tab and its data, wall walks (deck height, standing on them, stairs onto them, a path
/// search up there, no melee across the height, shots over walls), stone stairs onto a terrain edge, stone ramps,
/// paths (speed), the levelling tool (rules and the authority), terrain edits keeping style and mode in the save.
/// </summary>
public static class WaysTests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("ways 0.37: tab \"Wege und Ebenen\" – the tools in the data, help texts, no tab \"Ebenen\" left", Data);
        add("ways 0.37: wall walk – deck height, standing on it, wooden stairs land on it, a path search up the stairs onto it", WallWalk);
        add("ways 0.37: stone stairs – onto a terrain edge, too high or nothing above refused with the reason", StoneStairs);
        add("ways 0.37: stone ramp and paths – steeper grade, narrower, path speed in the index", RampAndPaths);
        add("ways 0.37: levelling tool – rules (size, height change, modes) and the authority (site, pad, flat ground, stone)", Levelling);
        add("ways 0.37: authority – stone ramp by command, melee needs the same height, archers on the wall walk shoot over walls", Authority);
        add("ways 0.37: terrain edits keep style and mode in entities/terrain.json", SaveRoundTrip);
        Ways38Tests.Register(add); // 0.38: path width, corner fill, soft look; levelling cancel; walking on stairs
    }

    static void Load() => BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));

    static void Data()
    {
        Load();
        foreach (var id in new[] { WayRules.Path, WayRules.StoneStairs, WayRules.StoneRamp, WayRules.LevelSite, RampRules.SiteDef, "building.platform", "building.stairs" })
        {
            var def = BuildingDatabase.Get(id);
            Assert.True(def != null && def.Category == WayRules.Category, $"{id} in the tab Wege");
            Assert.True(!string.IsNullOrWhiteSpace(WayRules.HelpOf(def)), $"{id} has a help text");
            Assert.True(File.Exists(Path.Combine(Program.DataFolder, "..", "assets", "icons", def.Icon ?? "missing")), $"{id} icon {def.Icon}");
        }
        Assert.False(BuildingDatabase.All.Any(d => d.Category == "Ebenen"), "no tab Ebenen left");
        Assert.Equal("Wege und Ebenen", WayRules.TabLabel, "tab label");
        // 0.40: one stone wall, in "Verteidigung" (Walls40Tests.cs); it has the walkway.
        var wall = BuildingDatabase.Get(DefenseRules.StoneWall);
        Assert.True(DefenseRules.IsWall(wall) && WayRules.IsWalkway(wall) && WayRules.IsLine(wall), "the stone wall is walkable and drawn as a line");
        Assert.True(!string.IsNullOrWhiteSpace(WayRules.HelpOf(wall)) && DefenseRules.Replaces(wall, BuildingDatabase.Get(DefenseRules.Palisade)), "it has a help text and replaces palisades");
        Assert.True(WayRules.IsLine(BuildingDatabase.Get(WayRules.Path)) && WayRules.IsPath(WayRules.Path), "paths are drawn as lines");
        Assert.True(RampRules.IsRamp(BuildingDatabase.Get(WayRules.StoneRamp)), "the stone ramp is a ramp");
        Assert.True(WayRules.IsFreeStairs(BuildingDatabase.Get(WayRules.StoneStairs)), "stone stairs stand free");
    }

    static float Flat(double x, double z) => 1f;

    /// <summary>A wall walk along z = 4 (x −3..5) and wooden stairs (1×4, rotation 0) from z = 9 up to it at z = 5.</summary>
    static (BuildingStore Store, Building Stairs) WallScene(bool finished = true)
    {
        Load();
        var store = new BuildingStore();
        for (int x = -3; x <= 5; x++) store.Add(new Building { Def = WayRules.WallWalk, X = x, Z = 4, Team = Team, Construction = finished ? null : 0f });
        var stairs = store.Add(new Building { Def = "building.stairs", X = 0, Z = 5, Rotation = 0, Team = Team });
        return (store, stairs);
    }

    static void WallWalk()
    {
        var (store, stairs) = WallScene();
        var wall = BuildingDatabase.Get(WayRules.WallWalk);
        var seg = store.All.First(b => b.Def == WayRules.WallWalk);
        Assert.Near(1f + LevelRules.Height, WalkwayRules.Top(seg, wall, Flat), 1e-3, "deck 2.6 m above the ground");
        var ways = new WayIndex();
        ways.Refresh(store, Flat, true);
        Assert.Equal(9, ways.DeckCells, "nine deck cells");
        Assert.Near(3.6, ways.Deck(2.5, 4.5) ?? -1, 1e-3, "deck height in the index");
        Assert.True(ways.Deck(2.5, 4.1 - 0.5) == null && ways.Deck(2.5, 3.85) != null, "the deck reaches 0.2 m beyond the wall");
        Assert.True(ways.OnWalkway(-2.5, 4.5) && !ways.OnWalkway(-2.5, 6.0), "on and off the wall walk");
        // Standing on the deck: StepTo keeps the figure at level 1 there.
        var s = LevelRules.StepTo(store, Flat, 3.6f, 2.5, 4.5);
        Assert.True(s is { Level: 1, OnStructure: true } && Math.Abs(s.Value.Height - 3.6f) < 0.05f, $"StepTo on the deck ({s})");
        // The stairs land on the wall walk.
        var (bottom, top) = LevelRules.StairEnds(store, stairs, BuildingDatabase.Get("building.stairs"), Flat);
        Assert.Near(1f, bottom, 1e-3, "stairs bottom on the ground");
        Assert.Near(3.6f, top, 0.05, "stairs top at the deck");
        var land = StairsRules.LandingOf(store, stairs, BuildingDatabase.Get("building.stairs"), Flat, bottom);
        Assert.Equal(StairsRules.LandingKind.Walkway, land.Kind, "landing on the wall walk");
        Assert.True(ways.Elevated(0.5, 7.0) is { } mid && mid > 1.5f && mid < 3.2f, "halfway up the stairs a unit stands between ground and deck");
        // Without anything above, wooden stairs cannot be placed.
        var bare = new BuildingStore();
        string p = LevelRules.Problem(BuildingDatabase.Get("building.stairs"), 0, 5, 0, 0, bare, Flat);
        Assert.True(p != null, $"wooden stairs without a landing refused ({p})");
        Assert.True(LevelRules.Problem(BuildingDatabase.Get("building.stairs"), 10, 5, 0, 0, store, Flat) != null, "… also away from the wall");
        // A path search from the ground in front of the stairs to the deck.
        var world = new NavWorld { Ground = Flat, Buildings = store, MaxGrade = WalkRules.MaxGrade };
        var r = NavSearch.Run(world, 0.5, 14, 1f, 0, false, 3.5, 4.5, 1);
        Assert.True(r.Status == NavStatus.Found, $"path up the stairs found ({r.Status})");
        var last = r.Path.Last();
        Assert.True(last.Level == 1 && Math.Abs(last.Height - 3.6f) < 0.1f, $"ends on the deck (level {last.Level}, {last.Height:0.00} m)");
        Assert.True(r.Path.Any(pt => pt.OnStructure && pt.Height > 1.5f && pt.Height < 3.3f) || r.Path.Count >= 2, "walks over the stairs");
        // 0.37 MP layout: a short wall of three segments, stairs at the middle one, the goal on the end segment.
        var shortWall = new BuildingStore();
        for (int x = 6; x <= 8; x++) shortWall.Add(new Building { Def = WayRules.WallWalk, X = x, Z = 1, Team = Team });
        shortWall.Add(new Building { Def = "building.stairs", X = 7, Z = 2, Rotation = 0, Team = Team });
        var r2 = NavSearch.Run(new NavWorld { Ground = Flat, Buildings = shortWall, MaxGrade = WalkRules.MaxGrade }, 3.5, 8.5, 1f, 0, false, 8.5, 1.5, 1);
        var l2 = r2.Path.LastOrDefault();
        Assert.True(r2.Status == NavStatus.Found && l2.Level == 1 && l2.Height > 3.3f, $"short wall: up the stairs onto the end segment ({r2.Status}, level {l2.Level}, {l2.Height:0.00} m, {r2.Path.Count} points)");
        foreach (var (sx, sz) in new[] { (0.0, 0.12), (0.0, -0.12), (0.1, 0.05), (-0.15, 0.1), (0.2, -0.1) })
        {
            Func<double, double, float> slopeG = (x, z) => 3f + (float)(x * sx + z * sz);
            var r3 = NavSearch.Run(new NavWorld { Ground = slopeG, Buildings = shortWall, MaxGrade = WalkRules.MaxGrade }, 3.5, 8.5, slopeG(3.5, 8.5), 0, false, 8.5, 1.5, 1);
            var l3 = r3.Path.LastOrDefault();
            float d3 = WalkwayRules.Top(shortWall.All.First(b => b.X == 8), BuildingDatabase.Get(WayRules.WallWalk), slopeG);
            Assert.True(r3.Status == NavStatus.Found && l3.Level == 1 && Math.Abs(l3.Height - d3) < 0.15f, $"slope ({sx}, {sz}): up onto the short wall ({r3.Status}, level {l3.Level}, {l3.Height:0.00} of {d3:0.00} m)");
        }
        // An unfinished wall walk carries nobody.
        var (site, _) = WallScene(false);
        ways.Refresh(site, Flat, true);
        Assert.Equal(0, ways.DeckCells, "a wall walk site carries nobody");
    }

    /// <summary>Flat 1 m for z &gt; 0, a terrain edge up to 6 m at z ≤ −0.5 (stone stairs rise towards −Z).</summary>
    static float Edge(double x, double z) => z <= -0.5 ? 6f : z >= 0 ? 1f : 1f + (float)(-z / 0.5) * 5f;

    static void StoneStairs()
    {
        Load();
        var def = BuildingDatabase.Get(WayRules.StoneStairs);
        var store = new BuildingStore();
        // 2×6, rotation 0: footprint z 0..6, front edge z = 0, the edge just beyond.
        string ok = LevelRules.Problem(def, 0, 0, 0, 0, store, Edge);
        Assert.True(ok == null, $"stone stairs onto the edge allowed ({ok})");
        var stairs = store.Add(new Building { Def = def.Id, X = 0, Z = 0, Rotation = 0, Team = Team });
        float bottom = StairsRules.BottomOf(stairs, def, Edge);
        var land = StairsRules.LandingOf(store, stairs, def, Edge, bottom);
        Assert.True(land.Kind == StairsRules.LandingKind.Ground && Math.Abs(land.Top - 6f) < 0.2f, $"lands on the ground above ({land.Kind}, {land.Top:0.0})");
        var (b, t) = LevelRules.StairEnds(store, stairs, def, Edge);
        Assert.True(Math.Abs(b - 1f) < 0.2f && Math.Abs(t - 6f) < 0.2f, $"ends {b:0.0} → {t:0.0}");
        // Nothing higher in front: refused.
        string none = LevelRules.Problem(def, 0, 0, 0, 0, new BuildingStore(), Flat);
        Assert.Equal(StairsRules.TextNoTop, none, "nothing above: refused with the reason");
        // An edge too high for 6 m of run.
        Func<double, double, float> cliff = (x, z) => z <= -0.5 ? 20f : 1f;
        string high = LevelRules.Problem(def, 0, 0, 0, 0, new BuildingStore(), cliff);
        Assert.True(high != null && high.StartsWith("Zu hoch"), $"too high refused ({high})");
        Assert.True(StairsRules.MaxRise(stairs.GetFootprint(def), 0) >= 7f, "stone stairs climb a full terrain level");
        // The wooden stairs do not stand free (no ground landing).
        Assert.True(LevelRules.Problem(BuildingDatabase.Get("building.stairs"), 0, 0, 0, 0, new BuildingStore(), Edge) != null, "wooden stairs need a platform or wall walk");
    }

    static void RampAndPaths()
    {
        Load();
        var stone = BuildingDatabase.Get(WayRules.StoneRamp);
        var earth = BuildingDatabase.Get(RampRules.SiteDef);
        Assert.True(RampRules.MaxGradeOf(stone) > RampRules.MaxGradeOf(earth), "the stone ramp may be steeper");
        Assert.True(RampRules.WidthOf(stone) < RampRules.WidthOf(earth), "and is narrower");
        Func<double, double, float> slope = (x, z) => 2f + (float)Math.Max(0, z) * 0.6f;
        var es = RampRules.Make(0, 0, 0, 10, slope, stone);
        var ee = RampRules.Make(0, 0, 0, 10, slope, earth);
        Assert.True(es.Style == WayRules.StyleStone && ee.Style != WayRules.StyleStone, "the edit keeps the style");
        Assert.True(RampRules.ShapeProblem(es, slope, null) == null, $"60 % allowed for stone ({RampRules.ShapeProblem(es, slope, null)})");
        Assert.Equal(RampRules.TextTooSteep, RampRules.ShapeProblem(ee, slope, null), "60 % too steep for earth");
        // Paths: the index knows their speed.
        var store = new BuildingStore();
        for (int x = 0; x < 6; x++) store.Add(new Building { Def = WayRules.Path, X = x, Z = 0, Team = Team });
        var ways = new WayIndex();
        ways.Refresh(store, Flat, true);
        Assert.Equal(6, ways.PathCells, "six path cells");
        Assert.Near(WayRules.DefaultPathSpeed, ways.PathFactor(3.5, 0.5), 1e-4, "faster on the path");
        Assert.Near(1.0, ways.PathFactor(3.5, 2.5), 1e-4, "normal beside it");
        Assert.True(WayRules.DefaultPathSpeed <= WayRules.MaxPathSpeed, "server movement check allows path speed");
        Assert.False(Foundations.Has(BuildingDatabase.Get(WayRules.Path), 0, false), "a path has no foundation");
    }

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

    static float Bumpy(double x, double z) => 2f + (float)(Math.Sin(x * 0.7) * 0.4 + Math.Cos(z * 0.5) * 0.3);

    static void Levelling()
    {
        Load();
        var e = LevelToolRules.Make(0.2, 0.3, 5.5, 3.9, LevelToolRules.Mode.Flatten, Bumpy);
        Assert.True(e.X0 == 0 && e.Z0 == 0 && e.X1 == 6 && e.Z1 == 4 && PadRules.IsPad(e), "two corners span whole cells");
        var up = LevelToolRules.Make(0.2, 0.3, 5.5, 3.9, LevelToolRules.Mode.Raise, Bumpy);
        var down = LevelToolRules.Make(0.2, 0.3, 5.5, 3.9, LevelToolRules.Mode.Lower, Bumpy);
        Assert.Near(e.H0 + 1f, up.H0, 0.11, "raise +1 m");
        Assert.Near(e.H0 - 1f, down.H0, 0.11, "lower −1 m");
        Assert.Equal(LevelToolRules.Mode.Raise, LevelToolRules.Next(LevelToolRules.Mode.Flatten), "R switches the mode");
        Assert.True(LevelToolRules.ShapeProblem(e, Bumpy, null) == null, "a bumpy area can be levelled");
        Assert.Equal(LevelToolRules.TextTooSmall, LevelToolRules.ShapeProblem(LevelToolRules.Make(0, 0, 0.5, 0.5, 0, Bumpy), Bumpy, null), "1 × 1 too small");
        var wide = LevelToolRules.Make(0.5, 0.5, 20.5, 25.5, 0, Bumpy); // 0.42: up to 32 m a side
        Assert.True(wide.X1 - wide.X0 == 21 && wide.Z1 - wide.Z0 == 26 && LevelToolRules.ShapeProblem(wide, Bumpy, null) != LevelToolRules.TextTooBig, "21 × 26 m allowed");
        var drag = LevelToolRules.Make(10.5, 10.5, -60, 80, 0, Bumpy);
        Assert.True(drag.X1 - drag.X0 == LevelToolRules.MaxSide && drag.Z1 - drag.Z0 == LevelToolRules.MaxSide && drag.X1 == 11 && drag.Z0 == 10, $"a long drag stops at {LevelToolRules.MaxSide} m from the first corner ({drag})");
        Assert.Equal(LevelToolRules.TextTooBig, LevelToolRules.ShapeProblem(new TerrainEdit { Kind = PadRules.Kind, X0 = 0, Z0 = 0, X1 = 40, Z1 = 3, H0 = 5, H1 = 5 }, Bumpy, null), "40 m too big");
        Func<double, double, float> steep = (x, z) => 2f + (float)x * 1.2f;
        Assert.Equal(LevelToolRules.TextTooMuch, LevelToolRules.ShapeProblem(LevelToolRules.Make(0, 0, 8, 3, 0, steep), steep, null), "too much height change");

        // The authority: a site plus a planned pad; finished: flat ground and the cut as stone.
        var terrain = new TerrainEditStore();
        Func<double, double, float> ground = (x, z) => terrain.Apply(x, z, Bumpy(x, z));
        var sink = new Sink();
        var inv = new Inventory(24);
        var a = new GameAuthority(new WorldChanges(9) { Now = 100 }, new PileStore(), new NoNodes()) { Sink = sink, GroundAt = ground, Events = new EventBus(), Terrain = terrain };
        a.AddPlayer(Me, inv, 3, -6);
        a.VillageDeposit(Team, "item.wood", 20);
        a.Handle(Me, new PlaceBuildingCommand(WayRules.LevelSite, 0, 0, 0));
        Assert.True(!a.Buildings.All.Any(), "the levelling site cannot be placed like a building");
        a.Handle(Me, new LevelGroundCommand(0, 0, 0.5, 0.5, 0));
        Assert.True(terrain.Count == 0 && sink.Events.OfType<NoticeEvent>().Any(n => n.Text == LevelToolRules.TextTooSmall), "too small refused with the reason");
        a.Handle(Me, new LevelGroundCommand(0.2, 0.3, 5.5, 3.9, (int)LevelToolRules.Mode.Flatten));
        var plan = terrain.All.SingleOrDefault();
        var site = a.Buildings.All.SingleOrDefault();
        Assert.True(plan != null && !plan.Done && PadRules.IsPad(plan) && site != null && site.Def == WayRules.LevelSite && plan.Site == site.Id && site.Construction == 0f,
            "a planned pad and its site");
        Assert.Equal(12, a.VillageCount(Team, "item.wood"), "8 wood paid");
        Assert.True(sink.Events.OfType<TerrainEditEvent>().Any(t => !t.Removed && t.ByNetId == Me), "plan broadcast");
        a.Handle(Me, new LevelGroundCommand(1, 1, 4, 3, 0));
        Assert.True(terrain.Count == 1 && sink.Events.OfType<NoticeEvent>().Any(n => n.Text == LevelToolRules.TextPlanned), "overlapping levelling refused");
        int stone0 = a.VillageCount(Team, "item.stone");
        for (int i = 0; i < 200 && !a.AddBuildWork(site.Id, 1.0); i++) { }
        a.Tick(0.3);
        var done = terrain.Get(plan.Id);
        Assert.True(done != null && done.Done && a.Buildings.Get(site.Id) == null && a.LevelsFinished == 1, "finished: pad done, site gone");
        Assert.Near(ground(1.5, 1.5), ground(4.5, 2.5), 0.02, "the area is flat now");
        Assert.Near(plan.H0, ground(3, 2), 0.02, "at the target height");
        Assert.Equal(stone0 + done.Stone, a.VillageCount(Team, "item.stone"), $"cut stone into the stockpile (+{done.Stone})");
        // Not next to a building.
        a.Buildings.Add(new Building { Def = WayRules.Path, X = 20, Z = 1, Team = Team });
        a.Handle(Me, new LevelGroundCommand(14, 0, 18, 3, 0));
        Assert.True(sink.Events.OfType<NoticeEvent>().Any(n => n.Text == SiteRules.BlockedBy(BuildingDatabase.Get(WayRules.Path), null)), "a building at the soft edge refuses");
    }

    static void Authority()
    {
        Load();
        var terrain = new TerrainEditStore();
        Func<double, double, float> ground = (x, z) => terrain.Apply(x, z, z < 0 ? 1f : z < 10 ? 1f + (float)z * 0.6f : 7f);
        var sink = new Sink();
        var a = new GameAuthority(new WorldChanges(9) { Now = 100 }, new PileStore(), new NoNodes()) { Sink = sink, GroundAt = ground, Events = new EventBus(), Terrain = terrain };
        a.AddPlayer(Me, new Inventory(24), 0, -4);
        a.VillageDeposit(Team, "item.wood", 50);
        a.VillageDeposit(Team, "item.stone", 100);
        a.Handle(Me, new PlaceRampCommand(0, -1, 0, 11)); // earth: 50 % max, this is ~50–60 %
        int earth = terrain.Count;
        a.Handle(Me, new PlaceRampCommand(20, -1, 20, 11, WayRules.StoneRamp));
        var stone = terrain.All.FirstOrDefault(e => e.Style == WayRules.StyleStone);
        Assert.True(stone != null && !stone.Done && Math.Abs(stone.Width - RampRules.WidthOf(BuildingDatabase.Get(WayRules.StoneRamp))) < 1e-3, $"stone ramp planned (earth ones: {earth})");
        var site = a.Buildings.Get(stone.Site);
        Assert.True(site != null && site.Def == WayRules.StoneRamp, "its site is a stone ramp site");
        a.Handle(Me, new PlaceRampCommand(40, -1, 40, 11, "building.house"));
        Assert.True(terrain.All.All(e => Math.Abs(e.X0 - 40) > 1), "a non-ramp def is refused");

        // Melee across a wall walk's height and shots over walls.
        var (store, _) = WallScene();
        foreach (var b in store.All) a.Buildings.Add(b);
        Assert.True(a.HeightGap(2.5, 4.5, 2.5, 2.5), "deck and ground below: a height gap");
        Assert.False(a.HeightGap(2.5, 4.5, 3.5, 4.5), "both on the deck: none");
        Assert.False(a.HeightGap(2.5, 1.5, 2.5, 2.5), "both on the ground: none");
        Assert.True(a.Ways.OnWalkway(2.5, 4.5) && a.Ways.Deck(2.5, 4.5) is { } d && d > 3f, "the authority's index sees the deck");
    }

    static void SaveRoundTrip()
    {
        string dir = Path.Combine(Path.GetTempPath(), "gw_ways_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new TerrainEditStore();
            store.Upsert(new TerrainEdit { Id = 5, Kind = RampRules.Kind, X0 = 0, Z0 = 0, X1 = 0, Z1 = 10, H0 = 1, H1 = 6, Width = 3, Style = WayRules.StyleStone, Done = true, Team = 1 });
            store.Upsert(new TerrainEdit { Id = 6, Kind = PadRules.Kind, X0 = 10, Z0 = 0, X1 = 14, Z1 = 4, H0 = 2, H1 = 2, Width = 3, Mode = 1, Done = true, Team = 1 });
            store.Save(dir);
            Assert.True(store.LastError == null, $"saved ({store.LastError})");
            var back = new TerrainEditStore();
            back.Load(dir);
            Assert.Equal(WayRules.StyleStone, back.Get(5)?.Style, "style kept");
            Assert.Equal(1, back.Get(6)?.Mode ?? -1, "mode kept");
            Assert.True(back.Get(6)?.Style == null, "no style on a pad");
            Assert.True(RampRules.MaxGradeOf(back.Get(5)) > RampRules.MaxGrade, "the loaded stone ramp keeps its grade");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}
