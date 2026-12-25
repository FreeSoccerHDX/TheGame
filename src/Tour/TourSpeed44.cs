using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using static System.FormattableString;

namespace Gnomeworks;

// 0.44 (agent G) tour steps "speed44" (game speed), "paths44" (paths in the path search), "night44" (Feierabend) and
// the multiplayer group "speed44" (host "sp4a", guest "sp4b": 1× as soon as a guest is connected).
public partial class Main
{
    bool _speed44Done;

    static void PressKey44(Key key)
    {
        Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = true });
        Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = false });
    }

    /// <summary>
    /// Tour step "speed44": the bar left of the clock shows 1×; F7 twice gives 3× (the simulation runs three times the
    /// ticks of the frame time, the day clock with it; 0.45: the hero walks three times as fast), F5 pauses (no tick,
    /// the hero stands) and goes on, a click on "1×" goes back; with
    /// the world option off the bar is hidden and 1× stays. Prints "[auto] speed44: … ok=…".
    /// </summary>
    async Task TourSpeed44(string dir)
    {
        var bar = _hud?.GetNodeOrNull<GameSpeedBar>("GameSpeedBar");
        if (_authority == null || _save == null || bar == null)
        {
            GD.Print($"[auto] speed44: setup (bar {bar != null}) ok=False");
            return;
        }
        bool option0 = _save.Config.GameSpeed;
        try
        {
            _save.Config.GameSpeed = true;
            SetGameSpeed(1);
            await Frames(3);
            bool start = bar.Visible && bar.Shown == 1 && GameSpeedNow == 1 && GameSpeedMayChange;
            GD.Print($"[auto] speed44: bar shown {bar.Visible} at {bar.Shown}, may change {GameSpeedMayChange} ok={start}");

            // F7 twice: 3×. The ticks of 6 s of game time take a third of the frame time.
            PressKey44(Key.F7);
            await Frames(2);
            PressKey44(Key.F7);
            await Frames(3);
            bool three = GameSpeedNow == 3 && bar.Shown == 3;
            await Shot(dir, "speed44_3x");
            bool frozen0 = _authority.Clock?.Frozen ?? false;
            if (_authority.Clock != null) _authority.Clock.Frozen = false;
            // 0.45: the hero walks meanwhile (away from the town centre, out of the village) and follows the speed.
            var hero = _world?.Player;
            double hx0 = hero?.WorldX ?? 0, hz0 = hero?.WorldZ ?? 0, heroT0 = hero?.HeroTime ?? 0;
            var town = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == VillageRules.DefaultTeam);
            if (hero != null)
            {
                double ax = hx0 - (town?.GetFootprint().CenterX ?? hx0 - 1), az = hz0 - (town?.GetFootprint().CenterZ ?? hz0);
                double al = Math.Max(1e-3, Math.Sqrt(ax * ax + az * az));
                hero.WalkTo(hx0 + ax / al * 40, hz0 + az / al * 40);
            }
            long t0 = _authority.SimTick;
            double hours0 = _authority.Clock?.TotalHours ?? 0;
            double real = 0, simulated = 0; // simulated: a frame runs at most MaxSimCatchUp ticks per speed step, the rest of a long frame is dropped
            int frames = 0;
            while (_authority.SimTick - t0 < TicksOf(6.0) && frames < 2000)
            {
                await Frames(1);
                real += GetProcessDeltaTime();
                simulated += Math.Min(GetProcessDeltaTime(), MaxSimCatchUp * SimStep);
                frames++;
            }
            if (hero != null)
            {
                double heroRate = real > 0 ? (hero.HeroTime - heroT0) / real : 0;
                double walked = Dist(hero.WorldX, hero.WorldZ, hx0, hz0), walkRate = real > 0 ? walked / real : 0;
                bool heroFast = hero.SimRate == 3 && heroRate > 2.4 && heroRate < 3.4 && walkRate > 1.6 * Gnomeworks.World.PlayerCharacter.WalkSpeed;
                GD.Print(Invariant($"[auto] speed44: hero at 3×: his time ×{heroRate:0.00}, walked {walked:0.0} m in {real:0.00} s = {walkRate:0.0} m/s (walk speed {Gnomeworks.World.PlayerCharacter.WalkSpeed}) ok={heroFast}"));
            }
            long ticks = _authority.SimTick - t0;
            double rate = simulated > 0 ? ticks * SimStep / simulated : 0;
            double hours = (_authority.Clock?.TotalHours ?? 0) - hours0;
            double wantHours = (_authority.Clock?.DayMinutes ?? 0) > 0 ? ticks * SimStep * 24.0 / (_authority.Clock.DayMinutes * 60.0) : 0;
            if (_authority.Clock != null) _authority.Clock.Frozen = frozen0;
            bool fast = three && rate > 2.4 && rate < 3.4 && wantHours > 0 && Math.Abs(hours - wantHours) < 0.15 * wantHours + 1e-4;
            GD.Print(Invariant($"[auto] speed44: F7 F7 → {GameSpeedNow}× (bar {bar.Shown}); {ticks} ticks in {simulated:0.00} s of frame time = ×{rate:0.00}; clock +{hours:0.000} h of {wantHours:0.000} ok={fast}"));

            // F5: paused (no tick, the units stand), F5 again: 3× once more.
            PressKey44(Key.F5);
            await Frames(2);
            long p0 = _authority.SimTick;
            double px0 = hero?.WorldX ?? 0, pz0 = hero?.WorldZ ?? 0, pt0 = hero?.HeroTime ?? 0;
            if (hero != null && hero.HasTarget == false) hero.WalkTo(px0 + 20, pz0);
            await Frames(20);
            bool heroStands = hero == null || (hero.SimRate == 0 && hero.HeroTime == pt0 && Dist(hero.WorldX, hero.WorldZ, px0, pz0) < 1e-3);
            bool paused = GameSpeedNow == 0 && bar.Shown == 0 && _authority.SimTick == p0 && heroStands;
            hero?.ClearTarget();
            if (hero != null) _world.TeleportPlayer(hx0, hz0);
            PressKey44(Key.F5);
            await Frames(3);
            bool resumed = GameSpeedNow == 3;
            // A click on "1×". 0.44 fix (T4): windows cover the bar (HudOrder.BelowWindows); an earlier step may have left the
            // town centre window with the inventory beside it open over the bar, so close them like a player would.
            VillageWindow.Find(_hud)?.Close();
            CloseWindows49();
            await Frames(2);
            var one = bar.FindChild("Speed1", true, false) as Button;
            if (one != null) Click(one.GetGlobalRect().GetCenter());
            await Frames(3);
            bool clicked = GameSpeedNow == 1 && bar.Shown == 1;
            GD.Print($"[auto] speed44: F5 paused {paused} (tick and hero {heroStands} stood), F5 again {resumed}, click on 1× {clicked} ok={paused && resumed && clicked}");

            await TourForward51(dir, bar);

            // The world option off: no bar, always 1×.
            _save.Config.GameSpeed = false;
            await Frames(2);
            bool refused = !SetGameSpeed(2);
            await Frames(2);
            bool off = refused && !bar.Visible && GameSpeedNow == 1;
            GD.Print($"[auto] speed44: option off: refused {refused}, bar hidden {!bar.Visible}, speed {GameSpeedNow} ok={off}");
        }
        finally
        {
            _save.Config.GameSpeed = option0;
            SetGameSpeed(1);
            await Frames(2);
        }
    }

    /// <summary>
    /// Tour step "paths44": a 40 m gravel path 3 m beside a straight way; a worker sent along the way and the hero walking
    /// it both take the path (most of their way on it). Prints "[auto] paths44: … ok=…".
    /// </summary>
    async Task TourPaths44(string dir)
    {
        var p = _world?.Player;
        const int team = VillageRules.DefaultTeam;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
        var pathDef = BuildingDatabase.Get(WayRules.Path);
        if (p == null || _authority == null || tc == null || pathDef == null)
        {
            GD.Print("[auto] paths44: setup ok=False");
            return;
        }
        const int Len = 40, Off = 3;
        var made = new List<Building>();
        var units = new List<long>();
        double hx0 = p.WorldX, hz0 = p.WorldZ;
        var jobs0 = _session.Village.JobsOf(team) is { } j0 ? new Dictionary<string, int>(j0) : null;
        try
        {
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            _authority.ClearEnemies();
            // A strip of 41 × 4 m where paths fit (no trees, buildings or steep ground), searched in rings around the town centre.
            var tf = tc.GetFootprint();
            (int X, int Z)? origin = null;
            for (double r = 20; r <= 220 && origin == null; r += 8)
            {
                int n = Math.Max(8, (int)(2 * Math.PI * r / 8));
                for (int i = 0; i < n && origin == null; i++)
                {
                    double a = 2 * Math.PI * i / n;
                    int ox = (int)Math.Floor(tf.CenterX + r * Math.Cos(a)) - Len / 2, oz = (int)Math.Floor(tf.CenterZ + r * Math.Sin(a));
                    bool ok = true;
                    for (int x = ox - 1; x <= ox + Len + 1 && ok; x++)
                    for (int z = oz - 1; z <= oz + Off + 1 && ok; z++)
                        ok = _hud.Build.CheckPlacement(pathDef, x, z, 0, true, 0) == null;
                    if (ok)
                    {
                        float lo = float.MaxValue, hi = float.MinValue;
                        for (int x = ox; x <= ox + Len; x += 2)
                        for (int z = oz; z <= oz + Off; z++)
                        {
                            float h = _world.Generator.Height(x + 0.5, z + 0.5);
                            lo = Math.Min(lo, h);
                            hi = Math.Max(hi, h);
                        }
                        if (hi - lo < 2.5f) origin = (ox, oz);
                    }
                }
            }
            if (origin is not { } o)
            {
                GD.Print("[auto] paths44: no open strip for the path ok=False");
                return;
            }
            for (int x = o.X; x <= o.X + Len; x++)
            {
                var b = _authority.Buildings.Add(new Building { Def = WayRules.Path, X = x, Z = o.Z + Off, Team = team });
                _authority.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
                made.Add(b);
            }
            await Frames(3);
            double sx = o.X + 0.5, sz = o.Z + 0.5, gx = o.X + Len + 0.5, gz = o.Z + 0.5;
            bool OnPath(double x, double z) => Math.Floor(z) == o.Z + Off && x >= o.X && x < o.X + Len + 1;

            // A worker sent from one end to the other (the hero beside the strip: the worker runs exactly, not coarse).
            _world.TeleportPlayer(o.X + Len / 2 + 0.5, o.Z - 3.5);
            await Wait(0.5);
            long w = _authority.SpawnWorker(team, sx, sz);
            units.Add(w);
            await Wait(0.5);
            _authority.OrderUnits(NetConst.HostNetId, new UnitOrderCommand(new List<long> { w }, UnitOrder.Move, gx, gz));

            int on = 0, all = 0;
            await WaitFor(() =>
            {
                var u = _authority.Units.Get(w);
                if (u == null) return true;
                all++;
                if (OnPath(u.X, u.Z)) on++;
                return u.Order == UnitOrder.Idle && Dist(u.X, u.Z, gx, gz) < 2;
            }, 60);
            var au = _authority.Units.Get(w);
            bool arrived = au != null && Dist(au.X, au.Z, gx, gz) < 2;
            double share = all > 0 ? (double)on / all : 0;
            _world.TeleportPlayer(sx, sz - 2);
            _world.Rig.ZoomTo(40f, 55f);
            await Frames(4);
            await Shot(dir, "paths44_weg");
            GD.Print(Invariant($"[auto] paths44: worker arrived {arrived}, {share:P0} of his way on the path ok={arrived && share > 0.5}"));

            // The hero walks the same way.
            _world.TeleportPlayer(sx, sz);
            await Frames(3);
            p.WalkTo(gx, gz);
            int hon = 0, hall = 0;
            await WaitFor(() =>
            {
                hall++;
                if (OnPath(p.WorldX, p.WorldZ)) hon++;
                return !p.HasTarget;
            }, 40);
            bool heroThere = Dist(p.WorldX, p.WorldZ, gx, gz) < 1.5;
            double hshare = hall > 0 ? (double)hon / hall : 0;
            GD.Print(Invariant($"[auto] paths44: hero arrived {heroThere}, {hshare:P0} of his way on the path ok={heroThere && hshare > 0.5}"));
        }
        finally
        {
            foreach (long id in units) _authority.RemoveUnit(id);
            foreach (var b in made)
            {
                _authority.Buildings.Remove(b.Id);
                _authority.Sink?.Broadcast(new BuildingRemovedEvent(b.Id, 0));
            }
            if (jobs0 != null) _authority.SetJobPriorities(team, jobs0);
            _world.TeleportPlayer(hx0, hz0);
            await Frames(2);
        }
    }

    /// <summary>
    /// Tour step "night44": with Feierabend on at 22:00 a miller with grain goes to sleep in a house; when the house is gone
    /// he sleeps where he stands (wait reason); in the morning he grinds again. Prints "[auto] night44: … ok=…".
    /// </summary>
    async Task TourNight44(string dir)
    {
        const int team = VillageRules.DefaultTeam;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
        var clock = _authority?.Clock;
        if (_authority == null || tc == null || clock == null)
        {
            GD.Print("[auto] night44: setup ok=False");
            return;
        }
        var made = new List<Building>();
        var units = new List<long>();
        var p = _world.Player;
        double hx0 = p.WorldX, hz0 = p.WorldZ, h0 = clock.TotalHours;
        bool frozen0 = clock.Frozen, rest0 = _authority.NightRestEnabled;
        var jobs0 = _session.Village.JobsOf(team) is { } j0 ? new Dictionary<string, int>(j0) : null;
        var tf = tc.GetFootprint();
        Building Spawn(string defId, double dx, double dz)
        {
            var def = BuildingDatabase.Get(defId);
            var spot = OpenGround(def, tf.CenterX + dx, tf.CenterZ + dz, 4, 120, noUnits: true) ?? (tf.CenterX + dx, tf.CenterZ + dz);
            var b = _authority.Buildings.Add(new Building { Def = defId, X = (int)Math.Floor(spot.X), Z = (int)Math.Floor(spot.Z), Team = team });
            _authority.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
            made.Add(b);
            return b;
        }
        try
        {
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            _authority.ClearEnemies();
            clock.Frozen = false;
            var mill = Spawn(FoodRules.Mill, 18, -16);
            _authority.InsertInto(mill, FoodRules.Grain, 60);
            var mf = mill.GetFootprint();
            var house = Spawn(VillageRules.House, 28, -16);
            // 0.44 fix (T4): at 22:00 every worker of the tour village goes home too; with this the only house they filled it
            // before the miller came. Houses on the far side of the town centre give them all a place (the miller still
            // takes the nearest free one).
            int others = _authority.Units.All.Count(x => x.Team == team);
            int places = Math.Max(1, SleepRules.Places(null, BuildingDatabase.Get(VillageRules.House)));
            for (int i = 0; i * places < others; i++) Spawn(VillageRules.House, -18 - 8 * (i % 4), 16 + 8 * (i / 4));
            long id = _authority.SpawnWorker(team, mf.CenterX, mf.Z0 - 2.5);
            units.Add(id);
            _authority.OrderUnits(NetConst.HostNetId, new UnitOrderCommand(new List<long> { id }, UnitOrder.Build, mf.CenterX, mf.CenterZ, null, mill.Id));
            var u = _authority.Units.Get(id);
            u.Auto = true; // 0.49: whom the player placed himself works at night too
            _world.TeleportPlayer(mf.CenterX, mf.Z0 - 6);
            clock.TotalHours = Math.Floor(clock.TotalHours / 24) * 24 + 24 + 22; // 22:00 the next day
            _authority.NightRestEnabled = true;
            bool home = await WaitFor(() => u.Home != 0 && u.Activity == UnitActivity.Inside, 40);
            int bread = GameAuthority.StoredCount(mill, FoodRules.Bread);
            await Wait(8);
            bool idleMill = GameAuthority.StoredCount(mill, FoodRules.Bread) == bread;
            GD.Print($"[auto] night44: 22:00 the miller sleeps in a house {home} (home #{u.Home}, the nearest free one), no bread at night {idleMill} ok={home && idleMill}");

            // Every house full: a second miller sleeps where he stands.
            var fillers = new List<long>();
            for (int i = 0; i < 200; i++)
            {
                long f = _authority.SpawnWorker(team, mf.CenterX + 2, mf.Z0 - 4);
                if (!_authority.GoHome(_authority.Units.Get(f)))
                {
                    _authority.RemoveUnit(f);
                    break;
                }
                fillers.Add(f);
            }
            units.AddRange(fillers);
            long id2 = _authority.SpawnWorker(team, mf.CenterX - 1, mf.Z0 - 2.5);
            units.Add(id2);
            _authority.OrderUnits(NetConst.HostNetId, new UnitOrderCommand(new List<long> { id2 }, UnitOrder.Build, mf.CenterX, mf.CenterZ, null, mill.Id));
            var u2 = _authority.Units.Get(id2);
            u2.Auto = true;
            bool inPlace = await WaitFor(() => _authority.NightResting(id2) && u2.Activity == UnitActivity.Rest, 20);
            await Wait(1);
            _world.Rig.ZoomTo(18f, 45f);
            await Frames(4);
            await Shot(dir, "night44_feierabend");
            GD.Print($"[auto] night44: houses full ({fillers.Count} more sleepers): a second miller sleeps where he stands {inPlace} ('{u2.WaitReason}') ok={inPlace && u2.WaitReason == NightRestRules.TextResting}");

            await TourNightSwitch51(dir, tc, id2);

            // Morning: back to work.
            clock.TotalHours += 10;
            bool works = await WaitFor(() => GameAuthority.StoredCount(mill, FoodRules.Bread) > bread, 90);
            GD.Print($"[auto] night44: morning ({clock.TotalHours % 24:0.0} h): rest over {!_authority.NightResting(id2)}, bread again {works} ok={works && !_authority.NightResting(id2)}");
        }
        finally
        {
            _authority.NightRestEnabled = rest0;
            foreach (long id in units) _authority.RemoveUnit(id);
            foreach (var b in made)
            {
                _authority.Buildings.Remove(b.Id);
                _authority.Sink?.Broadcast(new BuildingRemovedEvent(b.Id, 0));
            }
            clock.TotalHours = h0;
            clock.Frozen = frozen0;
            if (jobs0 != null) _authority.SetJobPriorities(team, jobs0);
            _world.TeleportPlayer(hx0, hz0);
            await Frames(2);
        }
    }

    // ---------------------------------------------------------------- multiplayer ("speed44")

    /// <summary>
    /// MP group "speed44": the host alone sets 3×; when the guest is connected the world runs at 1× and 2× is refused;
    /// the guest has no speed bar. Prints "[mp] speed44: … ok=…".
    /// </summary>
    async Task MpSpeed44(string role, IPlayerDirectory dir)
    {
        try
        {
            if (role == "sp4a")
            {
                bool alone = dir.Players.Count < 2 && SetGameSpeed(3);
                await Frames(3);
                alone &= GameSpeedNow == 3;
                alone &= await MpForwardStart51();
                GD.Print($"[mp] speed44: host alone at {GameSpeedNow}x, fast-forward {FastForwarding} ok={alone}");
                bool joined = await WaitFor(() => !InGame || dir.Players.Count >= 2, 120);
                bool one = await WaitFor(() => !InGame || GameSpeedNow == 1, 3);
                bool refused = !SetGameSpeed(2) & !FastForwarding & !ToggleFastForward(); // 0.51: no fast-forward with a guest
                await Frames(3);
                one &= GameSpeedNow == 1;
                GD.Print($"[mp] speed44: host with a guest ({dir.Players.Count} players, joined {joined}): speed {GameSpeedNow}x, 2x refused {refused} ok={joined && one && refused}");
                if (!await MpMeet49("speed44", dir)) return; // 0.49: he may still load; the host stays until he has looked
                await MpNightSwitch51(true);
                await WaitFor(() => !InGame || dir.Players.Count < 2, 60);
            }
            else
            {
                if (!await MpMeet49("speed44", dir)) return;
                await Wait(3);
                var bar = _hud?.GetNodeOrNull<GameSpeedBar>("GameSpeedBar");
                bool hidden = bar == null || !bar.Visible;
                GD.Print($"[mp] speed44: guest speed bar hidden {hidden}, speed {GameSpeedNow}x ok={hidden && GameSpeedNow == 1}");
                await MpNightSwitch51(false);
                await Wait(3);
            }
        }
        catch (Exception e)
        {
            GD.Print($"[mp] speed44: failed {MpWhy(e)} ok=False");
        }
        finally
        {
            _speed44Done = true;
        }
    }
}
