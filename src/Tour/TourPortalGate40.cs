using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using ModularSandbox.World;
using static System.FormattableString;

namespace ModularSandbox;

// 0.40 portals 6×3 with a gate to walk through: single-player tour step "portalgate" and the 0.40 part of the multiplayer
// step "portals". Rules src/Game/PortalGate.cs, authority src/Net/GameAuthority.PortalGate.cs, client src/MainPortalGate.cs,
// light and sound src/World/PortalFx.cs, model src/World/PortalModels.cs.
public partial class Main
{
    /// <summary>The hero's place seen from a portal: metres beside the middle of the gate and in front of it, and how far off his look is from straight out (degrees).</summary>
    (double Side, double Out, double Turn) BeforeGate(Building b)
    {
        var p = _world.Player;
        var f = b.GetFootprint();
        var (dx, dz) = MineRules.Front(b.Rotation);
        double x = p.WorldX - f.CenterX, z = p.WorldZ - f.CenterZ;
        double turn = Math.Abs(Mathf.RadToDeg(Mathf.AngleDifference(p.Facing, (float)PortalGateRules.FacingOut(b.Rotation))));
        return (Math.Abs(x * dz - z * dx), x * dx + z * dz, turn);
    }

    /// <summary>
    /// Tour step "portalgate" (list workers,village before it). Two 3×3 portals stand as in a 0.39 world, one with a wall
    /// beside it; saved with the 0.39 size version and loaded: both are 6×3, once, with a backup and without old prices.
    /// The model has no coplanar faces. A right click on the bound portal walks the hero round its front into the gate
    /// (several UI scales for the click); the warm-up ("portalgate_warm1", "_warm2"), the arrival ("_veil", "_arrived"), the
    /// same at night ("_night", "_night_arrived") and from afar ("_far", "_far_night"); walking away cancels
    /// without a fee; an unbound portal opens the window ("_closed"); without weather effects no sparks.
    /// Prints "[auto] portalgate: … ok=…".
    /// </summary>
    async Task TourPortalGate40(string dir)
    {
        const int team = VillageRules.DefaultTeam;
        const int me = NetConst.HostNetId;
        var placed = new List<long>();
        bool debug0 = _authority.AllowDebugCommands, weatherFx0 = GameSettings.Current.WeatherEffects;
        var clock = _authority.Clock;
        double h0 = clock.TotalHours;
        bool frozen0 = clock.Frozen;
        var weather0 = clock.WeatherOverride;
        double startX = _world.Player.WorldX, startZ = _world.Player.WorldZ;
        try
        {
            _authority.AllowDebugCommands = true;
            await CloseEventCard();
            await WaitFor(() => !_authority.HeroIsDown(me), GameAuthority.HeroDownSeconds + 20);
            var def = BuildingDatabase.Get(PortalRules.Portal);
            _authority.ClearEnemies(startX, startZ, 400);
            var spotA = OpenGround(def, startX + 12, startZ + 6, 8, 160, noUnits: true);
            (double X, double Z)? spotB = null;
            for (int k = 0; k < 12 && spotA != null && spotB == null; k++)
            {
                double ang = k * Math.PI / 6;
                spotB = OpenGround(def, spotA.Value.X + Math.Cos(ang) * 330, spotA.Value.Z + Math.Sin(ang) * 330, 8, 60, noUnits: true);
            }
            string folder = _save?.FolderPath;
            if (spotA == null || spotB == null || folder == null)
            {
                GD.Print($"[auto] portalgate: setup A {spotA != null} B {spotB != null} folder {folder != null} ok=False");
                return;
            }
            var (ax, az) = ((int)Math.Floor(spotA.Value.X) - 1, (int)Math.Floor(spotA.Value.Z) - 1);
            var (bx, bz) = ((int)Math.Floor(spotB.Value.X) - 1, (int)Math.Floor(spotB.Value.Z) - 1);
            foreach (var (cx, cz) in new[] { (ax, az), (bx, bz) })
                _authority.DebugClearNodes(Enumerable.Range(-9, 21).SelectMany(dz => Enumerable.Range(-9, 21).Select(dx => (cx + dx, cz + dz))));
            SetTourTime(11, WeatherKind.Clear);

            // 1) A 0.39 world with two portals of 3×3; a piece of wall beside A (no room towards +X).
            long Put(string id, int x, int z)
            {
                var b = _session.Buildings.Add(new Building { Def = id, X = x, Z = z, Team = team, Owner = GameSettings.Current.PlayerId });
                placed.Add(b.Id);
                return b.Id;
            }
            long aId = Put(def.Id, ax, az), bId = Put(def.Id, bx, bz), wall = Put(DefenseRules.StoneWall, ax + 3, az + 1);
            _session.Buildings.Get(aId).PortalHome = bId;
            int backups0 = WorldBackups.List(folder).Count(b => b.Reason == BuildingSizeRules.BackupReason040);
            _save.Meta.BuildingSizes = BuildingSizeRules.Version039;
            async Task Reload()
            {
                SaveNow(quiet: true);
                SaveSystem.WaitForWrites("tour");
                EnterMenu();
                await Wait(0.3);
                LoadWorld(SaveSystem.ListWorlds().First(s => s.FolderPath == folder));
                await WaitUntil(() => _state == State.Playing, 60);
                await Wait(1.0);
                _authority.AllowDebugCommands = true;
                clock = _authority.Clock;
            }
            await Reload();
            var report = SizeConversion;
            Building A() => _session.Buildings.Get(aId);
            Building B() => _session.Buildings.Get(bId);
            var af = A()?.GetFootprint() ?? default;
            var bf = B()?.GetFootprint() ?? default;
            bool wide = af is { W: 6, D: 3 } && bf is { W: 6, D: 3 } && _session.Buildings.Get(wall) is { } w && !af.Overlaps(w.GetFootprint()) && af.DistanceTo(ax + 1.5, az + 1.5) < 24;
            bool backup = WorldBackups.List(folder).Count(b => b.Reason == BuildingSizeRules.BackupReason040) == Math.Min(backups0 + 1, WorldBackups.SpecialKept);
            GD.Print($"[auto] portalgate: 0.39 world loaded: {report}; A {af}, B {bf}, Heimportal kept {A()?.PortalHome == bId}, backup {backup}, new prices kept {A()?.OldPrice == false}, version {_save.Meta.BuildingSizes} ok={wide && report is { Grown: 2, Unplaced: 0 } && A()?.PortalHome == bId && backup && A()?.OldPrice == false && _save.Meta.BuildingSizes == BuildingSizeRules.Version}");
            await Reload();
            bool same = SizeConversion == null && A()?.GetFootprint() == af && B()?.GetFootprint() == bf;
            GD.Print($"[auto] portalgate: loaded again, nothing to convert ok={same}");
            _session.Buildings.Remove(wall);
            if (!wide) return;

            // 2) The model: no coplanar faces, drawn for its size.
            var holder = new Node3D();
            holder.AddChild(PortalModels.Create(def.Id, def));
            var hits = ZFightScan.Find(holder);
            foreach (var h in hits.Take(6)) GD.Print($"[auto] portalgate: z-fight {h.A} / {h.B} on {h.Plane}");
            holder.Free();
            await WaitFor(() => _world.Buildings.NodeOf(aId)?.GetNodeOrNull<Node3D>("Model") != null, 5);
            float scale = _world.Buildings.NodeOf(aId)?.GetNodeOrNull<Node3D>("Model")?.Scale.X ?? -1f;
            GD.Print(Invariant($"[auto] portalgate: model scale {scale:0.00}, coplanar faces {hits.Count} ok={Math.Abs(scale - 1f) < 0.01f && hits.Count == 0}"));

            var p = _world.Player;
            var rig = _world.Rig;
            var window = PortalWindow.Find(_hud);
            void Purse()
            {
                _session.Actions.Send(new DebugGrantCommand(VillageRules.Food, 400));
                _authority.VillageDeposit(team, "item.wood", 200);
                _authority.VillageDeposit(team, "item.stone", 60);
                if (_authority.VitalsOf(me) is { } hv) hv.Set(90, 90, 100);
            }
            int Stone() => _session.Village.Count(team, "item.stone");
            async Task View(Building b, float yaw, float zoom, float pitch)
            {
                rig.RotateTo(yaw);
                rig.ZoomTo(zoom, pitch);
                rig.SnapToTarget();
                await WaitUntil(() => _world.Terrain.IsSettled, 15);
                await Wait(0.3);
            }
            Vector2 OnPortal(Building b)
            {
                var f = b.GetFootprint();
                return rig.Camera.UnprojectPosition(new Vector3((float)(f.X0 + 0.5 - _world.OriginX), PortalFx.FloorOf(_world, b) + 1.5f, (float)(f.CenterZ - _world.OriginZ)));
            }

            // 3) From behind: a right click on the portal leads round to the front and into the gate; the click is tried at
            //    three UI scales, the last one walks all the way.
            Purse();
            string clicks = "";
            bool clicksOk = true;
            foreach (float ui in new[] { 0.8f, 1.5f, 1f })
            {
                p.ClearTarget();
                _world.TeleportPlayer(af.CenterX + 0.4, af.Z1 + 5);
                await View(A(), 0f, 16f, 40f);
                UiScale.TestFactor = ui;
                UiScale.Refresh();
                await Frames(3);
                var at = OnPortal(A());
                p.AimOverride = at;
                foreach (bool down in new[] { true, false })
                    p._UnhandledInput(new InputEventAction { Action = "move_to", Pressed = down });
                p.AimOverride = null;
                await Frames(3);
                bool aims = p.HasTarget && Math.Abs(p.TargetX - af.CenterX) < 0.01 && Math.Abs(p.TargetZ - af.CenterZ) < 0.01;
                clicksOk &= aims;
                clicks += Invariant($" x{ui:0.0} {aims}");
            }
            UiScale.TestFactor = null;
            UiScale.Refresh();
            int stone0 = Stone();
            double minOut = double.MaxValue, frontOut = double.MinValue;
            bool warm = await WaitFor(() =>
            {
                var g = BeforeGate(A());
                if (g.Side < 1.9) frontOut = Math.Max(frontOut, g.Out);
                minOut = Math.Min(minOut, g.Out);
                return FxOf(me) is { Warming: true };
            }, 20);
            bool ahead = _world.Terrain.Ahead != null;
            await View(A(), Mathf.Pi - 0.45f, 13f, 22f);
            await WaitFor(() => FxOf(me) is not { Warming: true } fx || fx.Progress > 0.45f, 4);
            await Shot(dir, "portalgate_warm1");
            await WaitFor(() => FxOf(me) is not { Warming: true } fx || fx.Progress > 0.85f, 4);
            var now = FxOf(me);
            int near = now?.NearEnds ?? 0, drones = now?.Drones ?? 0;
            float beam = now?.BeamPower ?? 0;
            bool unpaid = Stone() == stone0;
            await Shot(dir, "portalgate_warm2");
            int trips0 = _portalOwnTrips;
            GD.Print(Invariant($"[auto] portalgate: right click at UI{clicks}; walks round ({minOut:0.0} behind, {frontOut:0.0} in front) into the gate, warm-up {warm}, beam {beam:0.00}, drones {drones}, target loading ahead {ahead}, nothing paid yet {unpaid} ok={clicksOk && warm && minOut < -4 && frontOut > 1.5 && beam > 0.5 && drones >= 1 && near >= 1 && ahead && unpaid}"));
            bool there = await WaitFor(() => _portalOwnTrips > trips0 || bf.DistanceTo(p.WorldX, p.WorldZ) < 6, 6);
            await Frames(1);
            var arrived = BeforeGate(B());
            var veil = _portalVeil?.GetGlobalRect() ?? new Rect2();
            bool covers = _portalVeil is { Visible: true } && veil.Size.X >= GetViewport().GetVisibleRect().Size.X && veil.Size.Y >= GetViewport().GetVisibleRect().Size.Y;
            await Shot(dir, "portalgate_veil");
            await WaitFor(() => _portalVeil is not { Visible: true }, 6);
            await Shot(dir, "portalgate_arrived");
            GD.Print(Invariant($"[auto] portalgate: arrived {there}, {arrived.Side:0.00} m beside the middle, {arrived.Out:0.00} m in front, look {arrived.Turn:0}° off, paid {stone0 - Stone()} Stein, veil covers the screen {covers}, {_portalVeilSeconds:0.00} s, ground there {_portalVeilReady} ok={there && arrived.Side < 0.15 && arrived.Out is > 1.9 and < 3.2 && arrived.Turn < 8 && stone0 - Stone() == 10 && covers && _portalVeilReady && _portalVeilSeconds < VeilMaxSeconds}"));
            await View(B(), Mathf.Pi, 12f, 18f);
            await Wait(2); // the beams are gone
            await Shot(dir, "portalgate_model");
            await Wait(3);
            GD.Print($"[auto] portalgate: stays there, no trip back by itself ok={_portalOwnTrips == trips0 + 1 && FxOf(me) == null}");

            // 4) B has no Heimportal: going in opens the window with a hint; bound to A there: by foot again, at night.
            p.WalkIntoPortal(B());
            bool asked = await WaitFor(() => window.IsOpen && window.PortalId == bId, 8);
            await Frames(4);
            await Shot(dir, "portalgate_closed");
            bool onFloor = Math.Abs(p.Elevation - PortalFx.FloorOf(_world, B()) - PortalGateRules.SlabHeight) < 0.03f;
            bool inGate = PortalGateRules.Inside(B(), def, p.WorldX, p.WorldZ);
            GD.Print($"[auto] portalgate: walked into an unbound portal: window {asked}, stands in the gate {inGate} on its floor {onFloor}, no trip {FxOf(me) == null} ok={asked && inGate && onFloor && FxOf(me) == null}");
            window.Bind(aId);
            await WaitFor(() => B().PortalHome == aId, 3);
            window.Close();
            Purse();
            SetTourTime(23.5, WeatherKind.Clear);
            var (ox, oz) = PortalGateRules.At(B(), def, 0.5, 6);
            _world.TeleportPlayer(ox, oz);
            await View(B(), Mathf.Pi + 0.5f, 15f, 20f);
            await Wait(0.5);
            stone0 = Stone();
            // First he changes his mind: out of the gate during the warm-up.
            p.WalkIntoPortal(B());
            bool warmB = await WaitFor(() => FxOf(me) is { Warming: true }, 8);
            await Wait(0.8);
            p.SetMoveTarget(ox, oz);
            bool off = await WaitFor(() => _authority.PortalJourneys == 0, 4);
            await Wait(3);
            GD.Print($"[auto] portalgate: walked away during the warm-up {warmB}: cancelled {off}, nothing paid {Stone() == stone0}, still at B {bf.DistanceTo(p.WorldX, p.WorldZ) < 8} ok={warmB && off && Stone() == stone0 && bf.DistanceTo(p.WorldX, p.WorldZ) < 8}");
            p.WalkIntoPortal(B());
            await WaitFor(() => FxOf(me) is { Warming: true }, 8);
            await WaitFor(() => FxOf(me) is not { Warming: true } fx || fx.Progress > 0.85f, 4);
            await Shot(dir, "portalgate_night");
            bool home = await WaitFor(() => af.DistanceTo(p.WorldX, p.WorldZ) < 6, 6);
            await WaitFor(() => _portalVeil is not { Visible: true } || _portalVeil.Color.A < 0.35f, 6);
            await Shot(dir, "portalgate_night_arrived");
            arrived = BeforeGate(A());
            GD.Print(Invariant($"[auto] portalgate: by foot at night back to A {home}, {arrived.Side:0.00} m beside, {arrived.Out:0.00} m in front ok={home && arrived.Side < 0.15 && arrived.Out is > 1.9 and < 3.2}"));

            // 5) From afar: another hero's journey, 180 m and more away, by day and by night; without weather effects no sparks.
            GameSettings.Current.WeatherEffects = false;
            double lx = af.CenterX - bf.CenterX, lz = af.CenterZ - bf.CenterZ, len = Math.Sqrt(lx * lx + lz * lz);
            _world.TeleportPlayer(af.CenterX + lx / len * 180, af.CenterZ + lz / len * 180); // both portals in one line ahead, 180 and about 510 m
            float toward = (float)Math.Atan2(lx, lz) + 0.12f;
            bool seen = true;
            string farText = "";
            foreach (var (hour, name) in new[] { (12.0, "portalgate_far"), (0.5, "portalgate_far_night") })
            {
                SetTourTime(hour, WeatherKind.Clear);
                rig.RotateTo(toward);
                rig.ZoomTo(200f, 35f);
                rig.SnapToTarget();
                await Wait(0.5); // terrain plan and listener follow
                await WaitUntil(() => _world.Terrain.IsSettled, 15);
                OnPortalEvent(new PortalGateEvent("start", 77, aId, bId, PortalGateRules.WarmupSeconds)); // only shown, nobody travels
                var fx = FxOf(77);
                await WaitFor(() => fx is not { Warming: true } || fx.Progress > 0.95f, 5);
                seen &= fx is { Warming: true, BeamPower: > 0.8f, NearEnds: 0, Drones: 0 } && fx.FindChildren("*", "CpuParticles3D", true, false).Count == 0;
                farText += Invariant($"{hour:0.0} h: beam {fx?.BeamPower ?? 0:0.00}, near ends {fx?.NearEnds}, drones {fx?.Drones}; ");
                await Shot(dir, name);
                OnPortalEvent(new PortalGateEvent("cancel", 77, aId, bId));
                await Wait(0.8);
                seen &= FxOf(77) == null && !_world.GetChildren().OfType<PortalFx>().Any();
            }
            GD.Print($"[auto] portalgate: from afar only the two beams, no sparks, no sound; all gone after a cancel ({farText}) ok={seen}");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] portalgate failed: {e}");
            GD.Print("[auto] portalgate: exception ok=False");
        }
        finally
        {
            UiScale.TestFactor = null;
            UiScale.Refresh();
            GameSettings.Current.WeatherEffects = weatherFx0;
            PortalWindow.Find(_hud)?.Close();
            foreach (var id in placed) _session?.Buildings.Remove(id);
            _world.TeleportPlayer(startX, startZ);
            _world.Rig.SnapToTarget();
            _authority.Clock.TotalHours = h0;
            _authority.Clock.Frozen = frozen0;
            _authority.Clock.WeatherOverride = weather0;
            _authority.AllowDebugCommands = debug0;
            await Frames(4);
        }
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>
    /// 0.40 part of the multiplayer step "portals" (the guest stands at A): A bound to B, she walks into A and stands in
    /// front of B's gate after the warm-up, then back through B (Heimportal A). Then into A again and out during the
    /// warm-up: no trip, no fee. Prints "[mp] portals: walked into …" and "… walked away …"; every process prints
    /// "[mp] portal watch: …" for other heroes' trips.
    /// </summary>
    async Task MpPortalGate40(long aId, long bId)
    {
        int myTeam = VillageRules.LocalTeam;
        int me = _session.Actions.LocalNetId;
        var p = _world.Player;
        foreach (var (item, n) in new[] { (VillageRules.Food, 300), ("item.stone", 60), ("item.wood", 160) })
            _session.Actions.Send(new DebugGrantCommand(item, n));
        _session.Actions.Send(new PortalCommand("bind", aId, bId));
        _session.Actions.Send(new PortalCommand("bind", bId, aId));
        await WaitFor(() => !InGame || _session.Buildings.Get(aId)?.PortalHome == bId && _session.Buildings.Get(bId)?.PortalHome == aId, 5);
        await Wait(1.0);
        int Stone() => _session.Village.Count(myTeam, "item.stone");
        bool ok = true;
        string text = "";
        foreach (var (from, to) in new[] { (aId, bId), (bId, aId) })
        {
            if (!InGame || _session.Buildings.Get(from) is not { } f || _session.Buildings.Get(to) is not { } t) return;
            int stone0 = Stone();
            p.WalkIntoPortal(f);
            bool warm = await WaitFor(() => !InGame || FxOf(me) is { Warming: true }, 12);
            bool there = await WaitFor(() => !InGame || t.GetFootprint().DistanceTo(p.WorldX, p.WorldZ) < 6, 10);
            if (!InGame) return;
            var g = BeforeGate(t);
            bool paid = await WaitFor(() => !InGame || stone0 - Stone() == 10, 4);
            await Wait(1.5);
            bool stays = InGame && t.GetFootprint().DistanceTo(p.WorldX, p.WorldZ) < 6 && FxOf(me) == null;
            text += Invariant($" warm-up {warm}, there {there} ({g.Side:0.00} m beside, {g.Out:0.00} m in front, {g.Turn:0}° off), paid {paid}, stays {stays};");
            // A building, tree or slope right in front: he comes out at the side (the tour step "portalgate" checks the front on free ground).
            ok &= warm && there && (g.Side < 1.95 && g.Out is > 1.5 and < 5 || g.Side is > 3.5 and < 6) && paid && stays;
        }
        GD.Print($"[mp] portals: walked into the gate:{text} ok={ok}");
        if (!InGame || _session.Buildings.Get(aId) is not { } a) return;
        int s0 = Stone(), trips = _portalOwnTrips;
        double hx = p.WorldX, hz = p.WorldZ;
        p.WalkIntoPortal(a);
        bool started = await WaitFor(() => !InGame || FxOf(me) is { Warming: true }, 12);
        await Wait(0.6);
        p.SetMoveTarget(hx, hz);
        bool off = await WaitFor(() => !InGame || FxOf(me) == null, 5);
        await Wait(3);
        if (!InGame) return;
        GD.Print($"[mp] portals: walked away during the warm-up {started}: ended {off}, no trip {_portalOwnTrips == trips}, no fee {Stone() == s0} ok={started && off && _portalOwnTrips == trips && Stone() == s0}");
    }

    /// <summary>Every multiplayer process: logs the portal trips of other heroes as it shows them (both beams, warm-up length, arrival).</summary>
    void MpWatchPortalGate()
    {
        if (_session?.Actions == null) return;
        _session.Actions.EventReceived += e =>
        {
            if (e is not PortalGateEvent { Op: "start" } g || g.NetId == _session?.Actions?.LocalNetId) return;
            _ = Watch(g);
        };
        async Task Watch(PortalGateEvent g)
        {
            await Frames(2);
            var fx = FxOf(g.NetId);
            float best = 0;
            while (InGame && fx != null && IsInstanceValid(fx) && fx.Warming)
            {
                best = Math.Max(best, fx.BeamPower);
                await Frames(1);
            }
            if (!InGame || _session.Buildings.Get(g.To) is not { } to) return;
            bool flares = fx != null && IsInstanceValid(fx) && best > 0.7f && !_portalFx.ContainsKey(g.NetId);
            if (best < 0.7f) return; // cancelled on the way
            GD.Print(Invariant($"[mp] portal watch: hero {g.NetId} from #{g.From} to #{g.To} ({PortalRules.Label(to)}): beams up to {best:0.00}, then the arrival {flares} ok={flares}"));
        }
    }
}
