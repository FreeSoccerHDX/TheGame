using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

// Automated checks of the 0.13 orders: placement beyond the reach (the hero walks there first), workers sent to
// a workplace start at once, target lines of selected workers, the hero working at a field. Tour step "orders"
// and multiplayer step "orders" (tools/mp_test.ps1).
public partial class Main
{
    /// <summary>A free origin cell around (x, z) (rings up to 4 m) where the building may go once the hero walked there.</summary>
    (int X, int Z)? FarFreeCell(BuildingDef def, int x, int z, int rotation = 0)
    {
        for (int r = 0; r <= 4; r++)
        for (int dz = -r; dz <= r; dz++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != r) continue;
            if (_hud.Build.CheckPlacement(def, x + dx, z + dz, rotation, true, 0) == null) return (x + dx, z + dz);
        }
        return null;
    }

    Building FoundAt(BuildingDef d, (int X, int Z)? at) =>
        at is { } a ? _session.Buildings.All.FirstOrDefault(b => b.Def == d.Id && b.X == a.X && b.Z == a.Z) : null;

    /// <summary>
    /// Tour step "orders": a storehouse clicked 20 m away is not refused – a ghost shows, the hero walks there and
    /// places it only on arrival (no site and no worker before), then builds it; Esc / walking cancels a far
    /// placement; workers sent to a field start at once; selected workers show target lines and activity labels
    /// (screenshot "orders_targets"); the hero works at a field himself (screenshot "orders_hero_field").
    /// Prints "[auto] orders: …".
    /// </summary>
    async Task TourOrders(string dir)
    {
        var p = _world?.Player;
        var units = _world?.Units;
        var lagerDef = BuildingDatabase.Get(VillageRules.Storehouse);
        var fieldDef = BuildingDatabase.Get(FoodRules.Field);
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null);
        if (p == null || units == null || lagerDef == null || fieldDef == null || _authority == null || tc == null)
        {
            GD.Print("[auto] orders: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var menu = _hud.Build;
        var rig = _world.Rig;
        var store = _session.Village;
        var prios0 = JobRules.Keys.ToDictionary(k => k, k => JobRules.Priority(store.JobsOf(team), JobRules.Parse(k).Value));
        _authority.SetJobPriorities(team, JobRules.OffPriorities);
        _authority.DropOffOverride = null;
        _authority.DepositOverride = null;
        var spawned = new List<long>();
        var cleanup = new List<long>();
        try
        {
            _authority.VillageDeposit(team, "item.wood", 200);
            _authority.VillageDeposit(team, "item.stone", 80);
            _authority.VillageDeposit(team, "item.planks", 40);
            var tf = tc.GetFootprint();
            // Earlier steps leave buildings and idle workers around the town centre: an open patch without workers.
            var open = OpenGround(lagerDef, tf.CenterX - 10, tf.Z0 + tf.D + 10, noUnits: true);
            _world.TeleportPlayer(open?.X ?? tf.CenterX - 10, open?.Z ?? tf.Z0 + tf.D + 10);
            rig.RotateTo(0f); // earlier steps may leave the camera turned (the hover checks aim at spots north of the hero)
            rig.ZoomTo(22f, 55f);
            rig.SnapToTarget();
            await Wait(0.6);

            // 1) Far placement: the hero walks there, the site appears only on arrival.
            menu.Open();
            menu.Select(lagerDef.Id);
            await Frames(2);
            (int X, int Z)? far = null;
            foreach (var (dx, dz) in new[] { (-20, 0), (0, 20), (20, 4), (-16, -16), (16, 14) })
            {
                far = FarFreeCell(lagerDef, (int)Math.Floor(p.WorldX) + dx, (int)Math.Floor(p.WorldZ) + dz);
                if (far != null && menu.CheckPlacement(lagerDef, far.Value.X, far.Value.Z, 0) == BuildRules.TextTooFar) break;
                far = null;
            }
            _authority.SetJobPriorities(team, new Dictionary<string, int>(JobRules.OffPriorities) { ["build"] = 2 });
            long watcher = 0;
            if (far is { } fw)
            {
                var ff = Footprint.Of(lagerDef, fw.X, fw.Z, 0);
                watcher = _authority.SpawnWorker(team, ff.CenterX + 4, ff.CenterZ + 3); // idle, right next to the far spot
                spawned.Add(watcher);
            }
            await Wait(0.3);
            int deferred0 = menu.DeferredCount;
            string problem = far is { } f1 ? menu.PlaceClick(f1.X, f1.Z, false) : "no far spot";
            await Frames(2);
            bool queued = problem == null && menu.DeferredCount == deferred0 + 1 && PendingPlacements.Count == 1;
            bool ghost = _world.Buildings.PendingGhosts == 1;
            bool noSiteYet = FoundAt(lagerDef, far) == null;
            await Wait(0.6);
            await Shot(dir, "orders_far_ghost");
            bool workerWaited = true;
            double placeDist = -1;
            Building site = null;
            for (int i = 0; i < 300 && site == null; i++)
            {
                await Wait(0.05);
                site = FoundAt(lagerDef, far);
                if (site == null && _session.Units.Get(watcher)?.Order == UnitOrder.Build) workerWaited = false;
                if (site != null && far is { } f2) placeDist = Footprint.Of(lagerDef, f2.X, f2.Z, 0).DistanceTo(p.WorldX, p.WorldZ);
            }
            bool heroBuilds = site != null && await WaitFor(() => p.IsBuilding && p.BuildSiteId == site.Id, 8);
            bool workerJoins = site != null && await WaitFor(() => _session.Units.Get(watcher) is { Order: UnitOrder.Build } u && u.Target == site.Id, 3);
            bool ghostGone = _world.Buildings.PendingGhosts == 0;
            GD.Print(Inv($"[auto] orders: far click '{problem ?? "ok"}' queued {queued}, ghost {ghost}, no site before {noSiteYet}, site #{site?.Id} placed at {placeDist:0.0} m (reach {BuildRules.Reach}), worker waited {workerWaited} then joins {workerJoins}, hero builds {heroBuilds}, ghost gone {ghostGone} ok={queued && ghost && noSiteYet && site != null && placeDist <= BuildRules.Reach && workerWaited && workerJoins && heroBuilds && ghostGone}"));
            if (site != null)
            {
                _authority.AddBuildWork(site.Id, 10000);
                cleanup.Add(site.Id);
            }
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            await Wait(0.5);

            // 2) Cancel: a far placement is dropped by Esc (no site, no ghost).
            menu.Open();
            menu.Select(lagerDef.Id);
            await Frames(2);
            (int X, int Z)? far2 = null;
            foreach (var (dx, dz) in new[] { (18, -6), (-18, 8), (6, -20), (-6, 20) })
            {
                far2 = FarFreeCell(lagerDef, (int)Math.Floor(p.WorldX) + dx, (int)Math.Floor(p.WorldZ) + dz);
                if (far2 != null && menu.CheckPlacement(lagerDef, far2.Value.X, far2.Value.Z, 0) == BuildRules.TextTooFar) break;
                far2 = null;
            }
            if (far2 is { } c2) menu.PlaceClick(c2.X, c2.Z, false);
            await Wait(0.4);
            bool walking = p.HasTarget && PendingPlacements.Count == 1;
            bool cancelled = CancelHeroOrders();
            await Wait(1.5);
            bool cancelOk = walking && cancelled && PendingPlacements.Count == 0 && FoundAt(lagerDef, far2) == null && _world.Buildings.PendingGhosts == 0 && !p.HasTarget;
            GD.Print($"[auto] orders: Esc cancels a far placement: walking {walking}, cancelled {cancelled}, nothing placed {FoundAt(lagerDef, far2) == null} ok={cancelOk}");

            // 3) Workers sent to a field start at once.
            menu.Open();
            menu.Select(fieldDef.Id);
            await Frames(2);
            var fs = FreeCell(fieldDef, (int)Math.Floor(p.WorldX) + 3, (int)Math.Floor(p.WorldZ) - 6);
            if (fs is { } af) menu.PlaceAt(af.X, af.Z);
            await WaitFor(() => FoundAt(fieldDef, fs) != null, 3);
            menu.Close();
            var field = FoundAt(fieldDef, fs);
            if (field == null)
            {
                GD.Print("[auto] orders: no field placed ok=False");
                return;
            }
            if (field.Construction != null) _authority.AddBuildWork(field.Id, 1000);
            cleanup.Add(field.Id);
            var ffp = field.GetFootprint();
            long farmer = _authority.SpawnWorker(team, ffp.CenterX + 9, ffp.CenterZ + 5);
            spawned.Add(farmer);
            await Wait(0.4);
            units.Select(new[] { farmer });
            var cmd = units.Order(CellScreen(fieldDef, field.X, field.Z, field.Rotation, 0.2f));
            await Frames(2);
            var fu = _session.Units.Get(farmer);
            bool employed = fu is { Order: UnitOrder.Work } && fu.Target == field.Id;
            bool works = await WaitFor(() => _session.Units.Get(farmer)?.Activity == UnitActivity.Work, 12);
            bool sown = await WaitFor(() => _session.Buildings.Get(field.Id)?.Food?.Sown > 0, 15);
            GD.Print($"[auto] orders: worker sent to field #{field.Id} by {cmd?.Order} employed at once {employed}, works {works}, sowed {sown} ok={employed && works && sown}");

            // 4) Target lines and activity labels of several selected workers.
            var tree = FindNode(p.WorldX, p.WorldZ, n => n.IsTree && !_session.Changes.IsDepleted(n.Id), 200);
            var rock = FindNode(p.WorldX, p.WorldZ, n => !n.IsTree && !_session.Changes.IsDepleted(n.Id), 200);
            var group = new List<long>();
            for (int i = 0; i < 5; i++)
            {
                long id = _authority.SpawnWorker(team, p.WorldX + 2 + i * 0.9, p.WorldZ + 2.5);
                spawned.Add(id);
                group.Add(id);
            }
            await Wait(0.3);
            void Send(UnitOrderCommand c) => _session.Actions.Send(c);
            // A tree the two can reach and chop (another one if they give it up at once).
            var tried = new HashSet<ResourceId>();
            for (int k = 0; k < 4 && tree != null; k++)
            {
                tried.Add(tree.Id);
                Send(new UnitOrderCommand(new List<long> { group[0], group[1] }, UnitOrder.Gather, tree.X, tree.Z, tree.Id));
                await Wait(0.8);
                var g0 = _session.Units.Get(group[0]);
                GD.Print($"[auto] orders: tree {tree.Id} at {Dist(tree.X, tree.Z, p.WorldX, p.WorldZ):0} m -> {g0?.Order} {g0?.Activity} carry {g0?.Carry}");
                if (g0?.Order == UnitOrder.Gather) break;
                tree = FindNode(p.WorldX, p.WorldZ, n => n.IsTree && !tried.Contains(n.Id) && !_session.Changes.IsDepleted(n.Id), 120);
            }
            if (rock != null) Send(new UnitOrderCommand(new List<long> { group[2] }, UnitOrder.Gather, rock.X, rock.Z, rock.Id));
            Send(new UnitOrderCommand(new List<long> { group[3] }, UnitOrder.Move, p.WorldX - 6, p.WorldZ + 6));
            var all = group.Concat(new[] { farmer }).ToList();
            units.Select(all);
            rig.ZoomTo(30f, 60f);
            await Wait(1.2);
            int lines = units.TargetLinesShown;
            var labels = units.TargetLabelTexts.ToList();
            bool hasTree = tree == null || labels.Any(l => l.Contains("Baum fällen"));
            bool hasRock = rock == null || labels.Any(l => l.Contains("Stein abbauen"));
            bool hasField = labels.Any(l => l.Contains("Feld bestellen"));
            bool hasIdle = labels.Any(l => l.Contains("untätig"));
            await Shot(dir, "orders_targets");
            GD.Print($"[auto] orders: {all.Count} selected, lines {lines}, labels [{string.Join(" | ", labels)}] ok={lines >= 3 + (tree != null ? 1 : 0) && hasTree && hasRock && hasField && hasIdle}");
            units.Select(Array.Empty<long>());
            await Frames(2);
            GD.Print($"[auto] orders: deselected: lines {units.TargetLinesShown} ok={units.TargetLinesShown == 0}");

            // 5) The hero works at a field himself.
            menu.Open();
            menu.Select(fieldDef.Id);
            await Frames(2);
            // A spot with no other building close by: a building in front of the field (seen from the low camera)
            // would take the hover.
            (int X, int Z)? fs2 = null;
            // 0.37: the bigger buildings (4×4 Lager, 3.4 m high) leave less open ground: if no spot near the hero is clear
            // of other buildings, the hero moves to open ground first and the search runs again.
            for (int attempt = 0; attempt < 2; attempt++)
            {
                bool clear = false;
                foreach (var (dx, dz) in new[] { (-5, -3), (-7, -9), (4, -9), (-10, 2), (7, 3), (-12, -12), (12, -12) })
                {
                    var c = FreeCell(fieldDef, (int)Math.Floor(p.WorldX) + dx, (int)Math.Floor(p.WorldZ) + dz);
                    if (c is not { } cc) continue;
                    fs2 ??= c;
                    var cf = Footprint.Of(fieldDef, cc.X, cc.Z, 0);
                    if (_session.Buildings.All.All(o => o.GetFootprint().DistanceTo(cf.CenterX, cf.CenterZ) > 7.0))
                    {
                        fs2 = c;
                        clear = true;
                        break;
                    }
                }
                if (clear || attempt > 0) break;
                if (OpenGround(fieldDef, p.WorldX, p.WorldZ, 10, 120, noUnits: true) is not { } og) break;
                fs2 = null;
                _world.TeleportPlayer(og.X, og.Z);
                rig.SnapToTarget();
                await Wait(0.5);
                await WaitUntil(() => _world.Terrain.IsSettled, 10);
            }
            if (fs2 is { } af2) menu.PlaceAt(af2.X, af2.Z);
            await WaitFor(() => FoundAt(fieldDef, fs2) != null, 3);
            menu.Close();
            var field2 = FoundAt(fieldDef, fs2);
            if (field2 == null)
            {
                GD.Print("[auto] orders: no second field ok=False");
                return;
            }
            if (field2.Construction != null) _authority.AddBuildWork(field2.Id, 1000);
            cleanup.Add(field2.Id);
            rig.ZoomTo(9f, 40f);
            await Wait(0.4);
            p.AimOverride = CellScreen(fieldDef, field2.X, field2.Z, field2.Rotation, 0.2f);
            await Wait(0.35);
            string hover = $"{p.HoverTitle} | {p.HoverDetail}";
            bool hoverOk = p.HoverDetail.Contains("mitarbeiten");
            if (!hoverOk)
            {
                // A taller building of the long tour (a Lager) can stand between the low camera and the field: look from above.
                // 0.37: the camera centred on the field (behind the hero it stood right above the 4×4 Lager, whose box the ray crossed).
                var f2 = field2.GetFootprint();
                var follow0 = rig.FollowTarget;
                var fieldMid = new Vector3((float)(f2.CenterX - _world.OriginX), Mathf.Max(_world.Generator.Height(f2.CenterX, f2.CenterZ), 0f), (float)(f2.CenterZ - _world.OriginZ));
                rig.FollowTarget = () => fieldMid;
                rig.ZoomTo(9f, 75f);
                rig.SnapToTarget();
                await Wait(0.6);
                p.AimOverride = CellScreen(fieldDef, field2.X, field2.Z, field2.Rotation, 0.2f);
                await Wait(0.35);
                hover += $" / from above: {p.HoverTitle} | {p.HoverDetail}";
                hoverOk = p.HoverDetail.Contains("mitarbeiten");
                rig.FollowTarget = follow0;
                rig.ZoomTo(9f, 40f);
                rig.SnapToTarget();
            }
            p.AimOverride = null;
            StartUsingToWork(field2); // 0.15: the window opens, "Mitarbeiten" there
            bool started = await WaitFor(() => p.IsHeroWorking && p.HeroWorkId == field2.Id, 10);
            bool busy = await WaitFor(() => p.HeroWorkBusy && p.HeroWorkSwings > 0, 5);
            bool authoritySees = _authority.HeroWorkOf(NetConst.HostNetId) == field2.Id;
            await Wait(1.0);
            // 0.13: the work bar stands above the field (BuildingViewHeroBars.cs), not at the bottom of the HUD.
            float? barValue = _world.Buildings.HeroBarValue(field2.Id);
            string barText = _world.Buildings.HeroBarText(field2.Id) ?? "";
            bool hudBar = _hud.Interaction.WorkVisible;
            await Shot(dir, "orders_hero_field");
            bool barOk = barValue != null && barText.StartsWith(HeroWorkRules.ActivityText(FoodRules.Field)) && !hudBar;
            GD.Print(Inv($"[auto] orders: hero-work bar above field #{field2.Id}: value {barValue ?? -1:0.00}, text '{barText}', bottom HUD bar {hudBar} ok={barOk}"));
            bool heroSowed = await WaitFor(() => _session.Buildings.Get(field2.Id)?.Food?.Sown > 0, FoodRules.SowSeconds + 4);
            bool waits = await WaitFor(() => !p.HeroWorkBusy && p.IsHeroWorking, 3);
            await Wait(0.3);
            string waitText = _world.Buildings.HeroBarText(field2.Id) ?? "";
            GD.Print($"[auto] orders: hero-work bar while waiting '{waitText}' ok={waitText.Contains(" – ")}");
            GD.Print($"[auto] orders: hero at field #{field2.Id}: hover '{hover}', works {started}, busy {busy}, swings {p.HeroWorkSwings}, authority {authoritySees}, sowed {heroSowed}, waits while it grows {waits} ok={hoverOk && started && busy && authoritySees && heroSowed && waits}");
            p.WalkTo(p.WorldX + 6, p.WorldZ + 4);
            bool stopped = await WaitFor(() => !p.IsHeroWorking && _authority.HeroWorkOf(NetConst.HostNetId) == 0, 4);
            bool barGone = await WaitFor(() => _world.Buildings.HeroBarValue(field2.Id) == null, 2);
            GD.Print($"[auto] orders: walking away ends the hero's work {stopped}, bar gone {barGone} ok={stopped && barGone}");
        }
        finally
        {
            _authority.SetJobPriorities(team, prios0);
            units.Select(Array.Empty<long>());
            p.AimOverride = null;
            foreach (long id in spawned)
                if (_session.Units.Get(id) != null) _session.Actions.Send(new UnitOrderCommand(new List<long> { id }, UnitOrder.Idle, 0, 0));
            foreach (var id in cleanup)
                if (_session.Buildings.Get(id) is { } b)
                {
                    menu.Open();
                    menu.SetMode(BuildMenu.Mode.Remove);
                    menu.RemoveBuilding(b);
                }
            menu.Close();
        }
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>
    /// Multiplayer step "orders" (roles "a" and "walk"): a storehouse clicked beyond the reach is placed only after
    /// the hero walked there (others see the site appear then: "[mp] building+"), the hero works at a field (others
    /// get HeroWorkEvents: "[mp] herowork …") and a worker sent to the field is employed at once.
    /// Prints "[mp] orders-place: …", "[mp] orders-hero: …", "[mp] orders-worker: …".
    /// </summary>
    async Task MpOrders()
    {
        var p = _world.Player;
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        var lagerDef = BuildingDatabase.Get(VillageRules.Storehouse);
        var fieldDef = BuildingDatabase.Get(FoodRules.Field);
        var menu = _hud.Build;
        string place = "not run", hero = "not run", worker = "not run";
        bool okPlace = false, okHero = false, okWorker = false;
        int net = _session.Actions.LocalNetId;
        try
        {
            _session.Actions.Send(new JobPriorityCommand("build", 0));
            foreach (var (item, need) in new[] { ("item.wood", 100), ("item.stone", 20) })
                if (store.Count(team, item) < need) _session.Actions.Send(new DebugGrantCommand(item, need - store.Count(team, item)));
            await WaitFor(() => !InGame || store.Count(team, "item.wood") >= 100, 5);
            if (!InGame) return;

            // 1) Far placement: placed only after the walk.
            menu.Open();
            menu.Select(lagerDef.Id);
            await Frames(2);
            (int X, int Z)? far = null;
            foreach (var (dx, dz) in new[] { (16, -6), (-16, 6), (6, 16), (-6, -16), (14, 12) })
            {
                far = FarFreeCell(lagerDef, (int)Math.Floor(p.WorldX) + dx, (int)Math.Floor(p.WorldZ) + dz);
                if (far != null && menu.CheckPlacement(lagerDef, far.Value.X, far.Value.Z, 0) == BuildRules.TextTooFar) break;
                far = null;
            }
            if (far == null)
            {
                place = "no far spot";
                menu.Close();
                return;
            }
            string problem = menu.PlaceClick(far.Value.X, far.Value.Z, false);
            await Frames(2);
            bool queued = problem == null && PendingPlacements.Count == 1;
            bool noSite = FoundAt(lagerDef, far) == null;
            Building site = null;
            double dist = -1;
            for (int i = 0; i < 500 && site == null && InGame; i++)
            {
                await Wait(0.05);
                site = FoundAt(lagerDef, far);
                if (site != null) dist = site.GetFootprint().DistanceTo(p.WorldX, p.WorldZ);
            }
            if (!InGame) return;
            bool builds = site != null && await WaitFor(() => !InGame || (p.IsBuilding && p.BuildSiteId == site.Id), 10);
            menu.Close();
            okPlace = queued && noSite && site != null && dist <= BuildRules.Reach + 0.5 && builds;
            place = Inv($"site #{site?.Id} queued {queued} no site before {noSite} placed at {dist:0.0} m hero builds {builds}");

            // 2) The hero works at a field.
            menu.Open();
            menu.Select(fieldDef.Id);
            await Frames(2);
            (int X, int Z)? fs = null;
            foreach (var (dx, dz) in new[] { (4, -6), (-7, 3), (3, 5), (-6, -7) })
            {
                fs = FreeCell(fieldDef, (int)Math.Floor(p.WorldX) + dx, (int)Math.Floor(p.WorldZ) + dz);
                if (fs != null) break;
            }
            if (fs is { } f0) menu.PlaceAt(f0.X, f0.Z);
            await WaitFor(() => !InGame || FoundAt(fieldDef, fs) != null, 5);
            menu.Close();
            var field = FoundAt(fieldDef, fs);
            if (field == null)
            {
                hero = $"no field at {fs}";
                return;
            }
            StartUsingToWork(field); // 0.15: the window opens, "Mitarbeiten" there
            bool works = await WaitFor(() => !InGame || (p.IsHeroWorking && p.HeroWorkId == field.Id), 15);
            bool busy = await WaitFor(() => !InGame || (p.HeroWorkBusy && p.HeroWorkSwings > 0), 6);
            bool sowed = await WaitFor(() => !InGame || _session.Buildings.Get(field.Id)?.Food?.Sown > 0, FoodRules.SowSeconds + 6);
            if (!InGame) return;
            okHero = works && busy && sowed;
            hero = $"field #{field.Id} net={net} works {works} busy {busy} swings {p.HeroWorkSwings} sowed {sowed}";

            // 3) A worker sent to the field is employed at once.
            int units0 = _session.Units.All.Count();
            var ff = field.GetFootprint();
            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnWorkersCommand(1, ff.CenterX + 6, ff.CenterZ + 4));
            await WaitFor(() => !InGame || _session.Units.All.Any(u => !known.Contains(u.Id)), 5);
            var w = _session.Units.All.FirstOrDefault(u => !known.Contains(u.Id));
            if (w != null)
            {
                await Wait(0.3);
                ulong t0 = SimMsec();
                _session.Actions.Send(new UnitOrderCommand(new List<long> { w.Id }, UnitOrder.Build, ff.CenterX, ff.CenterZ, null, field.Id));
                bool employed = await WaitFor(() => !InGame || (_session.Units.Get(w.Id) is { Order: UnitOrder.Work } u && u.Target == field.Id), 3);
                double secs = (SimMsec() - t0) / 1000.0;
                okWorker = employed;
                worker = Inv($"worker #{w.Id} employed at field #{field.Id} after {secs:0.0} s {employed}");
            }
            else worker = "no worker spawned";
            // Walking away ends the hero's work.
            p.WalkTo(p.WorldX + 5, p.WorldZ + 5);
            bool stopped = await WaitFor(() => !InGame || (!p.IsHeroWorking && !HeroWorkers.ContainsKey(net)), 5);
            hero += $" stopped by walking away {stopped}";
            okHero &= stopped;
        }
        finally
        {
            if (InGame)
            {
                GD.Print($"[mp] orders-place: {place} ok={okPlace}");
                GD.Print($"[mp] orders-hero: {hero} ok={okHero}");
                GD.Print($"[mp] orders-worker: {worker} ok={okWorker}");
            }
        }
    }
}
