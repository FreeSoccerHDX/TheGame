using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.42 (agent D): map and display feedback of the playtest. Tour step "view42": (1) the map's terrain chunks come from
// the session cache and the disk cache instead of being rendered again; (2) a right click on the map and the minimap
// sends the hero, with a selection the units; (3) the shadow range glides while zooming; (4) the start signpost's label;
// (5) the watchtower's ladder; (6) the hero's own bow shot; (7) a worker on the way home walks instead of sitting.
// Screenshots view42_*. UI and view only, no new shared state (the map orders are the usual commands).
public partial class Main
{
    /// <summary>Tour step "view42". Prints "[auto] view42: … ok=…" lines.</summary>
    async Task TourView42(string dir)
    {
        var p = _world?.Player;
        var rig = _world?.Rig;
        var map = MapWindow.Find(_hud);
        if (p == null || rig == null || map == null || _authority == null || _session == null)
        {
            GD.Print("[auto] view42: setup ok=False");
            return;
        }
        const int me = NetConst.HostNetId;
        int team = VillageRules.LocalTeam;
        var inv = _session.Inventory;
        string weapon0 = inv.Gear(GearRules.Weapon).Item;
        var mode0 = _authority.EnemyMode;
        var placed = new List<Building>();
        var spawned = new List<long>();
        float edgePan = rig.EdgePanMargin;
        rig.EdgePanMargin = 0f;
        try
        {
            rig.SetFreeMode(false);
            _world.Units?.Select(null);
            var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team && b.Construction == null);
            var near = tc != null ? (tc.GetFootprint().CenterX + 30, tc.GetFootprint().CenterZ - 30) : (p.WorldX + 30, p.WorldZ);
            var spot = OpenGround(BuildingDatabase.Get("building.house"), near.Item1, near.Item2, 14, 200, noUnits: true) ?? near;
            double ox = spot.Item1, oz = spot.Item2;
            _world.TeleportPlayer(ox, oz);
            rig.RotateTo(0f);
            rig.ZoomTo(24f, 50f);
            rig.SnapToTarget();
            await Wait(0.5);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);

            await View42Map(dir, map, p);
            await View42Shadows(rig);
            await View42Signpost(dir, p, rig);
            await View42Ladder(dir, placed, ox, oz, p, rig);
            await View42Bow(dir, me, p, rig, spawned);
            await View42Sleep(dir, placed, spawned, ox, oz, p, rig, team);
        }
        finally
        {
            foreach (long id in spawned) if (_authority.Units.Get(id) != null) _authority.RemoveUnit(id);
            RemovePictures(placed);
            p.StopAttack();
            _authority.EnemyMode = mode0;
            _authority.Handle(me, new DebugGearCommand(GearRules.Weapon, weapon0));
            _world.Units?.Select(null);
            map.Close();
            rig.EdgePanMargin = edgePan;
        }
        GD.Print("[auto] view42: done");
    }

    /// <summary>(1) Session and disk cache of the map, (2) right click on the map and the minimap.</summary>
    async Task View42Map(string dir, MapWindow map, PlayerCharacter p)
    {
        // A fresh session (as after a restart of the game): the chunks of this view are rendered once or read from disk.
        MapTerrain.ForgetSession();
        map.Bind(null, _session);
        map.Bind(_world, _session);
        map.Open();
        map.View.ZoomTo(6f);
        map.View.CenterOn(p.WorldX, p.WorldZ);
        var t1 = map.Terrain;
        ulong w0 = Time.GetTicksMsec();
        await WaitUntil(() => t1.ReadyCount >= 6 && !t1.Busy, 60);
        double first = (Time.GetTicksMsec() - w0) / 1000.0;
        int rendered1 = t1.Rendered, loaded1 = t1.Loaded;
        double avgRender = t1.AverageMs;
        // Closing and opening again: nothing new.
        map.Close();
        map.Open();
        map.View.ZoomTo(6f);
        map.View.CenterOn(p.WorldX, p.WorldZ);
        await Frames(10);
        bool kept = ReferenceEquals(map.Terrain, t1) && t1.Rendered == rendered1 && t1.Loaded == loaded1;
        // The world loaded again (new generator object, same world): the session's chunks stay.
        map.Bind(null, _session);
        map.Bind(_world, _session);
        bool sessionKept = ReferenceEquals(map.Terrain, t1);
        // Next session: the same view comes from the disk cache, not rendered.
        MapTerrain.ForgetSession();
        map.Bind(null, _session);
        map.Bind(_world, _session);
        map.View.ZoomTo(6f);
        map.View.CenterOn(p.WorldX, p.WorldZ);
        var t2 = map.Terrain;
        w0 = Time.GetTicksMsec();
        await WaitUntil(() => t2.ReadyCount >= 6 && !t2.Busy, 60);
        double second = (Time.GetTicksMsec() - w0) / 1000.0;
        await Shot(dir, "view42_map_cached");
        int writes = t1.Disk?.Writes ?? 0;
        bool diskOk = t2.Loaded >= 6 && t2.Rendered <= Math.Max(0, t2.ReadyCount - t2.Loaded) && t2.Disk?.Failures == 0;
        GD.Print(Inv($"[auto] view42: map cache first open {rendered1} rendered ({avgRender:0.0} ms each) + {loaded1} from disk in {first:0.00} s, {writes} stored; reopen kept {kept}, world again kept {sessionKept}; next session {t2.Loaded} from disk ({t2.AverageLoadMs:0.0} ms each), {t2.Rendered} rendered in {second:0.00} s ok={kept && sessionKept && diskOk}"));
        // Draw cost of the open map (the whole window, every frame).
        double drawMs = 0;
        for (int i = 0; i < 30; i++)
        {
            await Frames(1);
            drawMs = Math.Max(drawMs, map.View.LastDrawMs);
        }

        // (2) Right click on the big map: no selection = the hero walks there.
        double gx = p.WorldX + 14, gz = p.WorldZ + 6;
        var local = map.View.Context.ToScreen(gx, gz);
        var r1 = map.View.OrderThere(local);
        await Frames(3);
        bool heroGoes = r1 == MapOrderResult.Hero && p.HasTarget && Dist(p.TargetX, p.TargetZ, gx, gz) < 1.5;
        await Wait(0.4);
        await Shot(dir, "view42_map_order");
        p.ClearTarget();
        // With a selected worker: the worker gets a move order there.
        long wid = _authority.SpawnWorker(VillageRules.LocalTeam, p.WorldX + 3, p.WorldZ + 3);
        await Frames(3);
        _world.Units.Select(new[] { wid });
        var r2 = map.View.OrderThere(map.View.Context.ToScreen(gx - 4, gz));
        await Frames(3);
        var order = _world.Units.LastOrder;
        bool unitsGo = r2 == MapOrderResult.Units && order != null && order.Order == UnitOrder.Move && order.Units.Contains(wid) && Dist(order.X, order.Z, gx - 4, gz) < 1.5;
        map.Close();
        await Frames(3);
        // The minimap: a right click sends the selection too, without one the hero.
        var mm = Minimap.Find(_hud);
        bool miniOk = false;
        if (mm != null && mm.MapShown)
        {
            var c = mm.MapRect.Size * 0.5f + new Vector2(25f, 10f);
            var r3 = mm.RightClickAt(c);
            var o3 = _world.Units.LastOrder;
            _world.Units.Select(null);
            var r4 = mm.RightClickAt(c);
            var (mx, mz) = mm.WorldAt(c);
            miniOk = r3 == MapOrderResult.Units && o3?.Order == UnitOrder.Move && r4 == MapOrderResult.Hero && p.HasTarget && Dist(p.TargetX, p.TargetZ, mx, mz) < 3;
            await Wait(0.2);
            p.ClearTarget();
        }
        else _world.Units.Select(null);
        if (_authority.Units.Get(wid) != null) _authority.RemoveUnit(wid);
        GD.Print(Inv($"[auto] view42: map right click hero {heroGoes} ({r1}), selection {unitsGo} ({r2}), minimap {miniOk}; map draw {drawMs:0.00} ms ok={heroGoes && unitsGo && miniOk}"));
    }

    /// <summary>(3) Zooming: the shadow range glides (no jumps of a fifth any more), at rest it stands still.</summary>
    async Task View42Shadows(CameraRig rig)
    {
        if (_dayNight == null)
        {
            GD.Print("[auto] view42: shadows not checked, no day/night in this world ok=False");
            return;
        }
        rig.ZoomTo(14f, 50f);
        rig.SnapToTarget();
        await Frames(5);
        // A jump: the range changes more than the camera distance did in that frame (the old steps of a fifth did).
        float maxStep = 0f, maxJump = 0f, r0 = _dayNight.ShadowRangeNow;
        foreach (float to in new[] { 140f, 14f })
        {
            rig.ZoomTo(to, 50f);
            float d0 = rig.Distance, camBefore = 0f;
            for (int i = 0; i < 120; i++)
            {
                await Frames(1);
                float d1 = rig.Distance, cam = Math.Abs(d1 - d0) / Math.Max(d0, 0.01f);
                d0 = d1;
                maxStep = Math.Max(maxStep, _dayNight.LastRangeStep);
                float jump = _dayNight.LastRangeStep - Math.Max(cam, camBefore); // the light may follow a frame late
                maxJump = Math.Max(maxJump, jump);
                camBefore = cam;
            }
        }
        float rest0 = _dayNight.ShadowRangeNow;
        await Frames(20);
        bool still = Math.Abs(_dayNight.ShadowRangeNow - rest0) < 1e-3f;
        bool blend = _dayNight.Sun?.Lights.A.DirectionalShadowBlendSplits == true;
        GD.Print(Inv($"[auto] view42: shadows while zooming 14->140->14 m: range {r0:0}..{DayNightCycle.ShadowRange(140f):0} m, largest change per frame {maxStep * 100:0.0} %, beyond the camera's {maxJump * 100:0.0} % (was jumps of 20 %), still at rest {still}, blended splits {blend} ok={maxJump < 0.03f && still && blend}"));
    }

    /// <summary>(4) The start signpost: its label sorts with the scene (depth prepass), from the side and close by.</summary>
    async Task View42Signpost(string dir, PlayerCharacter p, CameraRig rig)
    {
        var sign = _session.Entities?.All.FirstOrDefault(e => e.Type == "entity.signpost");
        var ev = _world.GetNodeOrNull<EntityView>("Entities");
        if (sign == null || ev == null)
        {
            GD.Print("[auto] view42: signpost missing ok=False");
            return;
        }
        var label = ev.Shown.Select(s => s.Node.GetNodeOrNull<Label3D>("Label")).FirstOrDefault(l => l != null);
        _world.TeleportPlayer(sign.X + 1.2, sign.Z + 1.6);
        rig.RotateTo(0.6f);
        rig.ZoomTo(9f, 30f);
        rig.SnapToTarget();
        await Wait(0.6);
        await WaitUntil(() => _world.Terrain.IsSettled, 20);
        await Shot(dir, "view42_signpost");
        rig.RotateTo(2.6f);
        rig.ZoomTo(14f, 18f);
        rig.SnapToTarget();
        await Wait(0.4);
        await Shot(dir, "view42_signpost_side");
        bool ok = label != null && label.AlphaCut == Label3D.AlphaCutMode.OpaquePrepass && !label.NoDepthTest;
        GD.Print(Inv($"[auto] view42: signpost label '{label?.Text}' alpha cut {label?.AlphaCut}, priority {label?.RenderPriority} ok={ok}"));
    }

    /// <summary>(5) The watchtower's ladder leans against the platform (screenshots from the front and the side).</summary>
    async Task View42Ladder(string dir, List<Building> placed, double ox, double oz, PlayerCharacter p, CameraRig rig)
    {
        var at = OpenGround(BuildingDatabase.Get(DefenseRules.Watchtower), ox + 8, oz, 10, 80, noUnits: true) ?? (ox + 8, oz);
        var tower = PutForPicture(DefenseRules.Watchtower, (int)at.X, (int)at.Z);
        placed.Add(tower);
        var f = tower.GetFootprint();
        _world.TeleportPlayer(f.CenterX - 4, f.CenterZ - 6);
        await Wait(0.5);
        // The free camera on the tower (the hero stands aside).
        rig.SetFreeMode(true);
        var focus = new Vector3((float)(f.CenterX - _world.OriginX), 2f, (float)(f.CenterZ - _world.OriginZ));
        foreach (var (yaw, name) in new[] { (0.3f, "view42_ladder"), (1.45f, "view42_ladder_side"), (3.4f, "view42_ladder_back") })
        {
            rig.SetView(focus, yaw, CameraRig.MinPitch, 13f);
            await Frames(4);
            await Shot(dir, name);
        }
        rig.SnapToTarget();
        GD.Print(Inv($"[auto] view42: watchtower ladder shown at ({f.CenterX:0.0}, {f.CenterZ:0.0}) ok=True"));
    }

    /// <summary>(6) The hero's bow: the figure draws the string with an arrow on it, releases at the strike.</summary>
    async Task View42Bow(string dir, int me, PlayerCharacter p, CameraRig rig, List<long> spawned)
    {
        var inv = _session.Inventory;
        _authority.EnemyMode = EnemyMode.Peaceful;
        _authority.ClearEnemies();
        _authority.Handle(me, new DebugGearCommand(GearRules.Weapon, GearRules.Bow));
        _authority.Handle(me, new DebugHeroItemsCommand(GearRules.Arrows, 20));
        await WaitFor(() => inv.Gear(GearRules.Weapon).Item == GearRules.Bow && inv.Count(GearRules.Arrows) > 0, 3);
        long wolf = _authority.SpawnEnemy(CombatRules.Wolf, p.WorldX + 9, p.WorldZ, p.WorldX + 9, p.WorldZ);
        spawned.Add(wolf);
        rig.RotateTo(-1.2f);
        rig.ZoomTo(6.5f, 14f);
        rig.SnapToTarget();
        p.StartAttack(wolf);
        var m = p.HeroModel;
        bool drew = await WaitFor(() => m.ShootsBow && m.WorkWeight > 0.9f && m.WorkPhase > 0.4f && m.WorkPhase < 0.5f, 10);
        float pull = m.BowPull;
        bool nocked = m.ArrowNocked;
        await Shot(dir, "view42_bow_draw");
        // The same pose from the side and the front (the time stands still meanwhile).
        float speed0 = (float)Engine.TimeScale;
        Engine.TimeScale = 0.0001;
        foreach (var (yaw, name) in new[] { (0.25f, "view42_bow_side"), (1.7f, "view42_bow_front") })
        {
            rig.RotateTo(yaw);
            rig.SnapToTarget();
            await Frames(3);
            await Shot(dir, name);
        }
        Engine.TimeScale = speed0;
        rig.RotateTo(-1.2f);
        rig.SnapToTarget();
        bool loosed = await WaitFor(() => m.WorkPhase > 0.57f && m.WorkPhase < 0.75f, 5);
        float after = m.BowPull;
        bool gone = !m.ArrowNocked;
        await Shot(dir, "view42_bow_release");
        p.StopAttack();
        bool sent = p.HitsSent > 0;
        GD.Print(Inv($"[auto] view42: bow shot drew {drew} (pull {pull:0.00}, arrow {nocked}), released {loosed} (pull {after:0.00}, arrow gone {gone}), own bow pose {m.ShootsBow}, hits sent {sent} ok={drew && pull > 0.8f && nocked && loosed && after < 0.05f && gone}"));
    }

    /// <summary>(7) A worker who waited (resting) walks home to sleep: on the way he walks and shows no "Zz".</summary>
    async Task View42Sleep(string dir, List<Building> placed, List<long> spawned, double ox, double oz, PlayerCharacter p, CameraRig rig, int team)
    {
        var at = OpenGround(BuildingDatabase.Get("building.house"), ox - 14, oz + 4, 12, 100, noUnits: true) ?? (ox - 14, oz + 4);
        var house = PutForPicture("building.house", (int)at.X, (int)at.Z);
        placed.Add(house);
        var hf = house.GetFootprint();
        long wid = _authority.SpawnWorker(team, hf.CenterX + 16, hf.CenterZ + 2);
        spawned.Add(wid);
        var u = _authority.Units.Get(wid);
        _world.TeleportPlayer(hf.CenterX + 10, hf.CenterZ + 6);
        rig.RotateTo(0f);
        rig.ZoomTo(14f, 40f);
        rig.SnapToTarget();
        await Wait(0.5);
        // As the authority leaves him on the way home after a wait (store full: Resting, Activity Rest), forced every frame.
        var shown = _session.Units.Get(wid) ?? u;
        void Waits()
        {
            u.Resting = shown.Resting = true;
            if (u.Activity != UnitActivity.Inside) u.Activity = shown.Activity = UnitActivity.Rest;
        }
        float sat = 0f;
        for (int i = 0; i < 40; i++)
        {
            Waits();
            await Frames(1);
            sat = Math.Max(sat, _world.Units.ModelOf(wid)?.RestAmount ?? 0f);
        }
        bool home = _authority.GoHome(u);
        float maxRest = 0f;
        bool walked = false;
        for (int i = 0; i < 90; i++)
        {
            Waits();
            await Frames(1);
            var mdl = _world.Units.ModelOf(wid);
            if (mdl == null || u.Activity == UnitActivity.Inside) break;
            if (i > 40) maxRest = Math.Max(maxRest, mdl.RestAmount);
            if (Dist(u.X, u.Z, hf.CenterX + 16, hf.CenterZ + 2) > 0.5) walked = true;
            if (i == 45) await Shot(dir, "view42_walk_home");
        }
        bool sitsRule = UnitView.SitsDown(new Unit { Resting = true }, 0f) && !UnitView.SitsDown(new Unit { Resting = true, Home = 5 }, 0f) && !UnitView.SitsDown(new Unit { Resting = true }, 1.2f);
        GD.Print(Inv($"[auto] view42: resting worker sat {sat:0.00}, sent home {home}, walked {walked}, sitting on the way at most {maxRest:0.00}, rule {sitsRule} ok={home && walked && maxRest < 0.15f && sitsRule}"));
    }
}
