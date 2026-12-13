using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox.CoreTests;

/// <summary>0.14 "Rampe graben": height override math, the edit store, persistence, navigation, the authority flow.</summary>
public static class RampTests
{
    const int Me = NetConst.HostNetId;
    const int Team = VillageRules.DefaultTeam;

    public static void Register(Action<string, Action> add)
    {
        add("ramp: height override follows the profile in the corridor and blends out at sides and ends", OverrideMath);
        add("ramp: store applies only finished edits, costs nothing without them, generator heights follow", StoreApply);
        add("ramp: terrain.json round-trip; a world without it has no edits", Persistence);
        add("ramp: shape rules (too short, too long, too steep, water, planned overlap)", ShapeRules);
        add("ramp: the path search climbs a cliff band only after the ramp is finished", NavigationUpTheCliff);
        add("ramp: authority places a site + plan, the finished site digs the ramp, gives stone, syncs to a mirror", AuthorityFlow);
    }

    /// <summary>A cliff band along X: lowland 0 m for z &lt; 0, a 10 m cliff over 5 m (grade 2), a plateau at 10 m.</summary>
    static float Cliff(double x, double z) => z < 0 ? 0f : z < 5 ? (float)(z * 2) : 10f;

    static TerrainEdit CliffRamp(bool done) => new()
    {
        Id = 7, X0 = 0, Z0 = -20, H0 = 0, X1 = 0, Z1 = 8, H1 = 10, Width = RampRules.Width, Done = done, Team = Team,
    };

    static void OverrideMath()
    {
        var e = CliffRamp(true);
        Assert.Near(28, e.Length, 1e-9, "length");
        Assert.Near(10 / 28.0, e.Grade, 1e-9, "grade");
        // On the axis and anywhere inside the corridor: exactly the profile.
        foreach (double s in new[] { 0.0, 1.0, -1.9 })
        {
            Assert.Near(5f, RampRules.Apply(e, s, -6, Cliff(s, -6)), 1e-4, $"middle of the ramp at s={s}");
            Assert.Near(0f, RampRules.Apply(e, s, -20, Cliff(s, -20)), 1e-4, $"bottom at s={s}");
            Assert.Near(10f, RampRules.Apply(e, s, 8, Cliff(s, 8)), 1e-4, $"top at s={s}");
        }
        // Cut into the cliff: at z = 3 the cliff is 6 m high, the ramp 23/28 * 10.
        Assert.Near(230 / 28.0, RampRules.Apply(e, 0, 3, Cliff(0, 3)), 1e-4, "cut into the cliff follows the profile");
        // Beyond the blend zone the terrain is untouched; in between it lies between the two.
        double outside = RampRules.Width / 2 + RampRules.SideBlend + 0.01;
        Assert.Near(Cliff(outside, 3), RampRules.Apply(e, outside, 3, Cliff(outside, 3)), 1e-6, "outside the side blend: unchanged");
        Assert.Near(0f, RampRules.Apply(e, 0, -20 - RampRules.EndBlend - 0.01, 0f), 1e-6, "beyond the bottom end: unchanged");
        float mid = RampRules.Apply(e, RampRules.Width / 2 + RampRules.SideBlend / 2, 3, Cliff(0, 3));
        Assert.True(mid > 230 / 28.0 - 1e-3 && mid < 6f + 1e-3 || mid < 230 / 28.0 + 1e-3 && mid > 6f - 1e-3, $"side blend lies between profile and terrain ({mid:0.00})");
        double w0 = RampRules.Weight(e, 2.0, 0, out _), w1 = RampRules.Weight(e, 3.0, 0, out _), w2 = RampRules.Weight(e, 4.0, 0, out _);
        Assert.True(w0 == 1 && w1 < w0 && w2 < w1 && w2 > 0, $"weight falls off monotonically across the side ({w0:0.00} {w1:0.00} {w2:0.00})");
        var (bx0, bz0, bx1, bz1) = RampRules.Bounds(e);
        Assert.True(bx0 <= -4.5 && bx1 >= 4.5 && bz0 <= -22 && bz1 >= 10, "bounds cover the corridor and the blend zones");
        // Walkable along the axis: the rise per metre equals the grade, well below the walking limit.
        float a = RampRules.Apply(e, 0, -10, Cliff(0, -10)), b = RampRules.Apply(e, 0, -9, Cliff(0, -9));
        Assert.Near(e.Grade, b - a, 1e-4, "rise per metre on the axis");
        Assert.True(RampRules.MaxGrade < 1.1 * 0.92, "max ramp grade below the path search's walking limit");
        // Volume: the cut into the cliff gives stone; the part over the lowland is filled.
        var (cut, fill, stone) = RampRules.Volume(e, Cliff);
        Assert.True(cut > 5 && fill > cut && stone == (int)Math.Round(cut * RampRules.StonePerCubicMetre), $"volume cut {cut:0} fill {fill:0} stone {stone}");
    }

    static void StoreApply()
    {
        var store = new TerrainEditStore();
        Assert.Near(3.25f, store.Apply(0, 0, 3.25f), 0, "no edits: unchanged");
        var changes = new List<(long, bool)>();
        store.Changed += (e, h) => changes.Add((e.Id, h));
        store.Upsert(CliffRamp(false));
        Assert.Near(0f, store.Apply(0, -6, 0f), 0, "planned edit does not change the ground");
        Assert.True(changes.Count == 1 && !changes[0].Item2, "planned: changed without heights");
        store.Upsert(CliffRamp(true));
        Assert.Near(5f, store.Apply(0, -6, 0f), 1e-4, "finished edit changes the ground");
        Assert.Near(1.5f, store.Apply(500, 500, 1.5f), 0, "far away: unchanged");
        Assert.True(changes.Count == 2 && changes[1].Item2, "finished: changed with heights");
        // The generator samples through the store.
        var gen = new WorldGenerator(5, 4096, 4096);
        double x = 100, z = 120;
        float before = gen.Height(x, z);
        gen.Edits = new TerrainEditStore();
        Assert.Near(before, gen.Height(x, z), 0, "empty store: generator unchanged");
        var e = RampRules.Make(x - 10, z, x + 10, z, gen.Height);
        e.Id = 1;
        e.Done = true;
        gen.Edits.Upsert(e);
        Assert.Near(RampRules.Profile(e, RampRules.DistanceToAxis(new TerrainEdit { X0 = e.X0, Z0 = e.Z0, X1 = e.X0, Z1 = e.Z0 }, x, z)), gen.Height(x, z), 1e-3, "generator height = ramp profile on the axis");
        Assert.Near(gen.BaseHeight(x, z + 50), gen.Height(x, z + 50), 0, "outside the ramp: base height");
        Assert.True(store.Remove(7) && store.Apply(0, -6, 0f) == 0f && changes.Last().Item2, "removing a finished edit restores the ground");
    }

    static void Persistence()
    {
        string folder = Program.NewTempFolder("terrain");
        var empty = new TerrainEditStore();
        empty.Load(folder);
        Assert.True(!empty.FromFile && empty.Count == 0 && empty.LastError == null, "no terrain.json: no edits (old save)");
        var store = new TerrainEditStore();
        var a = CliffRamp(true);
        a.Cut = 42.5f;
        a.Stone = 11;
        var b = CliffRamp(false);
        b.Id = 9;
        b.X0 = 30;
        b.X1 = 30;
        b.Site = 9;
        store.Upsert(a);
        store.Upsert(b);
        store.Save(folder);
        Assert.True(store.LastError == null && File.Exists(Path.Combine(folder, TerrainEditStore.FileName)), $"saved ({store.LastError})");
        var back = new TerrainEditStore();
        back.Load(folder);
        Assert.True(back.FromFile && back.LastError == null && back.Count == 2, $"loaded 2 ({back.LastError})");
        var la = back.Get(7);
        var lb = back.Get(9);
        Assert.True(la != null && la.Done && la.H1 == 10 && la.Z0 == -20 && la.Cut == 42.5f && la.Stone == 11 && la.Kind == RampRules.Kind, "finished edit round-trips");
        Assert.True(lb != null && !lb.Done && lb.Site == 9 && lb.X0 == 30, "planned edit round-trips");
        Assert.Near(5f, back.Apply(0, -6, 0f), 1e-4, "loaded finished edit applies");
        File.WriteAllText(Path.Combine(folder, TerrainEditStore.FileName), "{ broken");
        var broken = new TerrainEditStore();
        broken.Load(folder);
        Assert.True(broken.Count == 0 && broken.LastError != null, "unreadable file: skipped with an error");
    }

    static void ShapeRules()
    {
        Func<double, double, float> flat = (x, z) => 3f;
        Assert.Equal(RampRules.TextTooShort, RampRules.ShapeProblem(RampRules.Make(0, 0, 2, 0, flat), flat, null), "too short");
        Assert.Equal(RampRules.TextTooLong, RampRules.ShapeProblem(RampRules.Make(0, 0, 61, 0, flat), flat, null), "too long");
        Assert.Equal(null, RampRules.ShapeProblem(RampRules.Make(0, 0, 60, 0, flat), flat, null), "60 m is fine");
        Assert.Equal(RampRules.TextTooSteep, RampRules.ShapeProblem(RampRules.Make(0, -5, 0, 8, Cliff), Cliff, null), "13 m for 10 m rise is too steep");
        var ok = RampRules.Make(0, -20, 0, 8, Cliff);
        Assert.True(ok.H0 == 0 && ok.H1 == 10, "oriented bottom to top");
        var reversed = RampRules.Make(0, 8, 0, -20, Cliff);
        Assert.True(reversed.Z0 == -20 && reversed.Z1 == 8, "clicking the top first still makes the low end the bottom");
        Assert.Equal(null, RampRules.ShapeProblem(ok, (x, z) => Cliff(x, z) + 1f, null), "28 m for 10 m is fine");
        Func<double, double, float> pond = (x, z) => Math.Abs(z + 10) < 1.5 ? -1f : Cliff(x, z) + 1f;
        Assert.Equal(RampRules.TextWater, RampRules.ShapeProblem(ok, pond, null), "water in the corridor");
        var store = new TerrainEditStore();
        var planned = CliffRamp(false);
        planned.X0 = planned.X1 = 3;
        store.Upsert(planned);
        Assert.Equal(RampRules.TextPlanned, RampRules.ShapeProblem(ok, (x, z) => Cliff(x, z) + 1f, store), "overlaps a planned ramp");
        var away = RampRules.Make(40, -20, 40, 8, Cliff);
        Assert.Equal(null, RampRules.ShapeProblem(away, (x, z) => Cliff(x, z) + 1f, store), "40 m beside it is fine");
    }

    static void NavigationUpTheCliff()
    {
        var store = new TerrainEditStore();
        var nav = new NavWorld { Ground = (x, z) => store.Apply(x, z, Cliff(x, z)), MaxGrade = 1.1f };
        var before = NavSearch.Run(nav, 0, -25, 0f, 0, false, 0, 15, budget: 60000);
        Assert.True(before.Status == NavStatus.Partial, $"no way up the cliff before ({before.Status})");
        store.Upsert(CliffRamp(false));
        var planned = NavSearch.Run(nav, 0, -25, 0f, 0, false, 0, 15, budget: 60000);
        Assert.True(planned.Status == NavStatus.Partial, $"a planned ramp does not help ({planned.Status})");
        store.Upsert(CliffRamp(true));
        var after = NavSearch.Run(nav, 0, -25, 0f, 0, false, 0, 15, budget: 60000);
        Assert.True(after.Status == NavStatus.Found && after.Path.Count > 0 && Math.Abs(after.Path[^1].Height - 10f) < 0.01f,
            $"up the finished ramp onto the plateau ({after.Status}, {after.Path.Count} points)");
        // A diagonal ramp works too.
        var diag = RampRules.Make(-18, -16, 2, 7, (x, z) => Cliff(x, z));
        diag.Id = 8;
        diag.Done = true;
        store.Remove(7);
        store.Upsert(diag);
        Assert.True(diag.Grade <= RampRules.MaxGrade, $"diagonal grade {diag.Grade:0.00}");
        var d = NavSearch.Run(nav, -20, -22, 0f, 0, false, 5, 14, budget: 80000);
        Assert.True(d.Status == NavStatus.Found, $"up a diagonal ramp ({d.Status})");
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

    static void AuthorityFlow()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var def = BuildingDatabase.Get(RampRules.SiteDef);
        Assert.True(def != null && def.Category == "Wege" && string.IsNullOrEmpty(def.Age), "ramp site in the data, first age, tab Wege");
        var terrain = new TerrainEditStore();
        Func<double, double, float> ground = (x, z) => terrain.Apply(x, z, Cliff(x, z) + 1f);
        var changes = new WorldChanges(9) { Now = 100 };
        var sink = new Sink();
        var inv = new Inventory(24);
        var a = new GameAuthority(changes, new PileStore(), new NoNodes()) { Sink = sink, GroundAt = ground, Events = new EventBus(), Terrain = terrain };
        a.ConstructionSites = _ => false; // test mode: other buildings finished at once – the ramp is a site anyway
        a.AddPlayer(Me, inv, 0, -22);
        a.VillageDeposit(Team, "item.wood", 50);
        int stone0 = a.VillageCount(Team, "item.stone");

        a.Handle(Me, new PlaceRampCommand(0, -5, 0, 8)); // too steep
        Assert.True(terrain.Count == 0 && sink.Events.OfType<NoticeEvent>().Any(n => n.Text == RampRules.TextTooSteep), "too steep refused with the reason");
        a.Handle(Me, new PlaceBuildingCommand(RampRules.SiteDef, 0, 0, 0));
        Assert.True(a.Buildings.All.Count() == 0, "the ramp site cannot be placed like a building");
        a.Handle(Me, new PlaceRampCommand(0, 8, 0, -20)); // top clicked first
        var plan = terrain.All.SingleOrDefault();
        var site = a.Buildings.All.SingleOrDefault();
        Assert.True(plan != null && !plan.Done && site != null && site.Def == RampRules.SiteDef && site.Construction == 0f && plan.Site == site.Id && plan.Z0 == -20,
            "a planned ramp and its construction site");
        var sf = site.GetFootprint(); // 0.31: the site stands on the ramp's own footprint, at its foot
        Assert.True(RampRules.DistanceToAxis(plan, sf.CenterX, sf.CenterZ) < 0.6 && sf.Z0 >= -20 - 0.01 && sf.Z1 <= -20 + 3, $"site stands on the corridor at the bottom end ({site.X}, {site.Z})");
        Assert.Equal(30, a.VillageCount(Team, "item.wood"), "20 wood paid from the stockpile");
        Assert.True(sink.Events.OfType<TerrainEditEvent>().Any(t => !t.Removed && t.ByNetId == Me && !t.Edit.Done), "plan broadcast");
        Assert.Near(1f, ground(0, -6), 1e-4, "ground unchanged while planned");
        a.Handle(Me, new PlaceRampCommand(1, 8, 1, -20));
        Assert.True(terrain.Count == 1 && sink.Events.OfType<NoticeEvent>().Any(n => n.Text == RampRules.TextPlanned), "a second ramp over a planned one is refused");

        // A client mirror joining now gets the plan with the snapshot.
        var mirror = new ClientMirror(new WorldChanges(9), new PileStore(), new Inventory(24), 5, _ => { });
        mirror.ApplySnapshot(a.Snapshot());
        Assert.True(mirror.Terrain.Count == 1 && !mirror.Terrain.All[0].Done, "snapshot carries the plan");

        // Hero work finishes the site; the next tick digs the ramp.
        for (int i = 0; i < 100 && !a.AddBuildWork(site.Id, 1.0); i++) { }
        sink.Events.Clear();
        a.Tick(0.3);
        var done = terrain.Get(plan.Id);
        Assert.True(done != null && done.Done && a.Buildings.Get(site.Id) == null, "finished: edit done, site gone");
        Assert.Near(1f + 5f, ground(0, -6), 1e-4, "ground follows the ramp");
        Assert.True(a.RampsFinished == 1 && a.VillageCount(Team, "item.stone") == stone0 + done.Stone && done.Stone > 0, $"stone +{done.Stone} into the stockpile");
        Assert.True(sink.Events.OfType<BuildingRemovedEvent>().Any(r => r.Id == site.Id), "site removal broadcast");
        foreach (var ev in sink.Events) mirror.Deliver(ev);
        Assert.True(mirror.Terrain.Get(plan.Id)?.Done == true && Math.Abs(mirror.Terrain.Apply(0, -6, 1f) - 6f) < 1e-4, "mirror follows the finished ramp");
        var late = new ClientMirror(new WorldChanges(9), new PileStore(), new Inventory(24), 6, _ => { });
        late.ApplySnapshot(a.Snapshot());
        Assert.True(late.Terrain.Get(plan.Id)?.Done == true, "late joiner gets the finished ramp");

        // Tearing down a planned ramp's site drops the plan.
        a.Handle(Me, new PlaceRampCommand(30, 8, 30, -20));
        var plan2 = terrain.All.FirstOrDefault(e => !e.Done);
        Assert.True(plan2 != null, "second ramp planned");
        a.UpdatePosition(Me, 30, -24, false);
        a.Handle(Me, new RemoveBuildingCommand(plan2.Site));
        a.Tick(0.3);
        Assert.True(terrain.Get(plan2.Id) == null, "torn-down site drops its plan");
    }
}
