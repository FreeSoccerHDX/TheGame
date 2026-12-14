using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.14 "Rampe graben": single-player tour step "ramp" and the multiplayer steps.
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots): finds a cliff band next to a plateau without a passage (the path search
    /// fails), draws a ramp up to it with the build menu's ramp tool (preview), the hero and two workers build the
    /// site, the ground follows the ramp, the dug rock arrives as stone, then the hero and a worker walk up and the
    /// save holds the ramp. Screenshots ramp_vorher, ramp_vorschau, ramp_baustelle, ramp_fertig, ramp_oben.
    /// Prints "[auto] ramp: … ok=…".
    /// </summary>
    async Task TourRamp(string dir)
    {
        var p = _world?.Player;
        var gen = _world?.Generator;
        var store = gen?.Edits;
        var menu = _hud.Build;
        if (p == null || gen == null || store == null || _authority == null)
        {
            GD.Print("[auto] ramp: setup ok=False (no player, generator, edits or authority)");
            return;
        }
        try
        {
            int team = _authority.TeamOf(NetConst.HostNetId);
            var spot = FindRampSpot(gen, p.WorldX, p.WorldZ);
            if (spot is not { } s)
            {
                GD.Print("[auto] ramp: no cliff without a passage next to a plateau found ok=False");
                return;
            }
            var plan = s.Edit;
            double ux = (plan.X1 - plan.X0) / plan.Length, uz = (plan.Z1 - plan.Z0) / plan.Length;
            double sx = plan.X0 - ux * 4, sz = plan.Z0 - uz * 4, gx = plan.X1 + ux * 4, gz = plan.Z1 + uz * 4;
            GD.Print(Inv($"[auto] ramp: cliff at ({s.CX:0}, {s.CZ:0}): ramp {plan.Length:0.0} m from h={plan.H0:0.0} to h={plan.H1:0.0} (grade {plan.Grade:P0}); path up before: {s.Before.Status}, {s.Before.Length:0} m ok={s.Before.Status == NavStatus.Partial}"));

            // Before: the cliff from the side.
            float side = Mathf.Atan2((float)(-(-uz * 0.85 + ux * 0.5)), (float)(-(ux * 0.85 + uz * 0.5)));
            await RampShot(dir, "ramp_vorher", sx, sz, side);

            // The build menu's ramp tool: start at the bottom, the cursor on the top end.
            _authority.VillageDeposit(team, "item.wood", 80);
            menu.Open();
            menu.Select(RampRules.SiteDef);
            await Frames(2);
            menu.SetRampStart(plan.X0, plan.Z0);
            float topY = gen.Height(plan.X1, plan.Z1);
            var cam = _world.Rig.Camera;
            var topLocal = new Vector3((float)(plan.X1 - _world.OriginX), topY, (float)(plan.Z1 - _world.OriginZ));
            menu.PointerOverride = cam.UnprojectPosition(topLocal);
            await Frames(4);
            var preview = menu.RampPreview;
            string status = menu.StatusText;
            bool previewOk = preview != null && menu.RampProblem == null && Dist(preview.X1, preview.Z1, plan.X1, plan.Z1) < 3 && status.Contains("Steigung");
            await Shot(dir, "ramp_vorschau");
            GD.Print(Inv($"[auto] ramp: build menu preview '{status}' (end {(preview == null ? "none" : $"({preview.X1:0.0}, {preview.Z1:0.0})")}) ok={previewOk}"));
            // A too steep one is refused with the reason in the status line.
            var steep = menu.RampCheck(plan.X1 - ux * 6, plan.Z1 - uz * 6, plan.X1, plan.Z1);
            GD.Print($"[auto] ramp: too short/steep ramp refused '{steep}' ok={steep is RampRules.TextTooSteep or RampRules.TextTooShort}");
            menu.PointerOverride = null;

            // Two idle workers next to the bottom help (the "Bauen" job is on).
            _session.Actions.Send(new JobPriorityCommand("build", 2));
            long w1 = _authority.SpawnWorker(team, sx + uz * 3, sz - ux * 3), w2 = _authority.SpawnWorker(team, sx - uz * 3, sz + ux * 3);
            await Wait(0.3);
            int stone0 = _session.Village.Count(team, "item.stone");
            ulong t0 = SimMsec();
            string problem = menu.PlaceRamp(plan.X0, plan.Z0, plan.X1, plan.Z1);
            menu.SetMode(Gnomeworks.UI.BuildMenu.Mode.None);
            menu.Close();
            TerrainEdit planned = null;
            await WaitFor(() => (planned = store.All.FirstOrDefault(e => !e.Done && Dist(e.X0, e.Z0, plan.X0, plan.Z0) < 0.5)) != null, 5);
            if (planned == null)
            {
                GD.Print($"[auto] ramp: not placed '{problem}' ok=False");
                return;
            }
            var site = _session.Buildings.Get(planned.Site);
            bool heroWorks = await WaitFor(() => p.IsBuilding && p.BuildSiteId == planned.Site, 15);
            bool workersCame = await WaitFor(() => _session.Units.All.Count(u => u.Order == UnitOrder.Build && u.Target == planned.Site) >= 1, 5);
            await Wait(2.0);
            _world.Rig.ZoomTo(24f, 38f);
            await Wait(1.0);
            await Shot(dir, "ramp_baustelle");
            // 0.31: the site stands on the corridor's foot, pegs mark the corridor, the dug strip grows with the work.
            var sfp = site?.GetFootprint();
            bool onFoot = sfp != null && RampRules.DistanceToAxis(planned, sfp.Value.CenterX, sfp.Value.CenterZ) < 1.0;
            bool pegs = _rampView?.PegsShown > 0;
            float dug = _rampView?.DugShown(planned.Id) ?? -1f;
            GD.Print(Inv($"[auto] ramp: site #{site?.Id} at ({site?.X}, {site?.Z}) on the ramp's foot {onFoot}, pegs {pegs}, dug {dug:0.00}; ribbon shown {_rampView?.ShownCount > 0}; hero builds {heroWorks}, workers build {workersCame} ok={site != null && onFoot && pegs && dug > 0 && heroWorks && workersCame && _rampView?.ShownCount > 0}"));
            int shadowRebuilds0 = _world.Buildings?.GroundShadowTerrainRebuilds ?? 0; // 0.18
            bool finished = await WaitFor(() => store.Get(planned.Id)?.Done == true, 90);
            double secs = (SimMsec() - t0) / 1000.0;
            var done = store.Get(planned.Id);
            await WaitUntil(() => _world.Terrain.RebuildsPending == 0 && _world.Terrain.IsSettled, 20);
            await Wait(0.5);
            int stone1 = _session.Village.Count(team, "item.stone");
            var (px, pz, prof, bas) = RampProbe(gen, done ?? planned);
            float h = gen.Height(px, pz);
            bool ground = done != null && Math.Abs(h - prof) < 0.02f;
            GD.Print(Inv($"[auto] ramp: finished {finished} after {secs:0} s, site gone {_session.Buildings.Get(planned.Site) == null}; ground at ({px:0.0}, {pz:0.0}) {h:0.00} = ramp {prof:0.00} (was {bas:0.00}); {_world.Terrain.Rebuilt} tiles rebuilt; dug {done?.Cut:0} m³, filled {done?.Fill:0} m³, stone {stone0} -> {stone1} (+{done?.Stone}) ok={finished && ground && _world.Terrain.Rebuilt > 0 && stone1 - stone0 == done.Stone}"));
            if (done != null && _world.Buildings is { } bview) // 0.18: contact shadows next to the ramp follow the new ground
            {
                var (bx0, bz0, bx1, bz1) = RampRules.Bounds(done);
                int near = _session.Buildings.All.Count(b => bview.HasGroundShadow(b.Id) && b.GetFootprint() is var bf
                    && bf.X0 - 2 <= bx1 && bf.X1 + 2 >= bx0 && bf.Z0 - 2 <= bz1 && bf.Z1 + 2 >= bz0);
                int rebuilt = bview.GroundShadowTerrainRebuilds - shadowRebuilds0;
                GD.Print($"[auto] ramp: contact shadows next to the ramp rebuilt {rebuilt} (buildings with a shadow there {near}) ok={rebuilt >= near}");
            }
            await RampShot(dir, "ramp_fertig", sx, sz, side);

            // Up the ramp: the path search finds it now, the hero and a worker walk up.
            var navAfter = NavSearch.Run(new NavWorld { Ground = p.GroundAt, MaxGrade = PlayerCharacter.MaxGrade }, sx, sz, p.GroundAt(sx, sz), 0, false, gx, gz, budget: 60000);
            float h0 = p.Elevation, top = p.GroundAt(gx, gz);
            p.WalkTo(gx, gz);
            await WaitUntil(() => !p.HasTarget, 60);
            double left = Dist(p.WorldX, p.WorldZ, gx, gz);
            bool up = left < 1.0 && p.Elevation > top - 0.5f;
            GD.Print(Inv($"[auto] ramp: path up after: {navAfter.Status} ({navAfter.Length:0} m); hero rose {p.Elevation - h0:0.0} of {top - h0:0.0} m, {left:0.0} m from the plateau target (search {p.LastPathStatus}) ok={navAfter.Status == NavStatus.Found && up}"));
            _world.Rig.RotateTo(Mathf.Atan2((float)ux, (float)uz));
            _world.Rig.ZoomTo(30f, 32f);
            await Wait(1.2);
            await Shot(dir, "ramp_oben");
            var wu = _session.Units.Get(w1);
            bool ordered = wu != null && _authority.OrderUnits(NetConst.HostNetId, new UnitOrderCommand(new List<long> { w1 }, UnitOrder.Move, gx + uz, gz - ux)) > 0;
            await WaitFor(() => wu != null && wu.Order == UnitOrder.Idle, 60);
            double uLeft = wu == null ? 999 : Dist(wu.X, wu.Z, gx + uz, gz - ux);
            GD.Print(Inv($"[auto] ramp: worker #{w1} walked up the ramp: ordered {ordered}, {uLeft:0.0} m from the target ok={ordered && uLeft < 3.0}"));
            _session.Actions.Send(new JobPriorityCommand("build", 0));

            // The save keeps the ramp (entities/terrain.json).
            SaveNow(quiet: true);
            await WaitSaved(); // 0.20: written in the background
            string file = Path.Combine(SaveSystem.EntitiesFolder(_save), TerrainEditStore.FileName);
            var back = new TerrainEditStore();
            back.Load(SaveSystem.EntitiesFolder(_save));
            GD.Print(Inv($"[auto] ramp: saved {File.Exists(file)}, reloaded {back.Count} edit(s), finished {back.Get(planned.Id)?.Done} ok={back.Get(planned.Id)?.Done == true}"));
            _ = w2;
        }
        catch (Exception e)
        {
            GD.Print($"[auto] ramp: exception {e} ok=False");
        }
    }

    async Task RampShot(string dir, string name, double x, double z, float yaw)
    {
        _world.TeleportPlayer(x, z);
        _world.Rig.RotateTo(yaw);
        _world.Rig.ZoomTo(62f, 30f);
        _world.Rig.SnapToTarget();
        await Frames(2);
        await Wait(1.0);
        await WaitUntil(() => _world.Terrain.IsSettled && _world.Terrain.RebuildsPending == 0, 30);
        await Wait(0.6);
        await Shot(dir, name);
    }

    /// <summary>
    /// A spot for the tour: a cliff (steeper than walkable, 6+ m high) whose plateau above cannot be reached
    /// around it, and the shortest allowed ramp from below up to the plateau's edge.
    /// </summary>
    (double CX, double CZ, TerrainEdit Edit, NavSearch Before)? FindRampSpot(WorldGenerator gen, double x, double z)
    {
        var p = _world.Player;
        var nav = new NavWorld { Ground = p.GroundAt, MaxGrade = PlayerCharacter.MaxGrade };
        var rnd = new Random(29);
        for (int i = 0; i < 40000; i++)
        {
            double r = 20 + rnd.NextDouble() * (i < 10000 ? 500 : 1500), a = rnd.NextDouble() * Math.PI * 2;
            double cx = Math.Floor(x + Math.Cos(a) * r), cz = Math.Floor(z + Math.Sin(a) * r);
            if (!gen.InBounds(cx, cz) || gen.Height(cx, cz) < 15f) continue;
            float ggx = (gen.Height(cx + 1.5, cz) - gen.Height(cx - 1.5, cz)) / 3f, ggz = (gen.Height(cx, cz + 1.5) - gen.Height(cx, cz - 1.5)) / 3f;
            float grade = Mathf.Sqrt(ggx * ggx + ggz * ggz);
            if (grade < 1.6f) continue;
            double ux = ggx / grade, uz = ggz / grade;
            // The plateau edge above: the first flat stretch uphill.
            double? tx = null, tz = null;
            for (double d = 1; d <= 30; d += 1)
            {
                double qx = cx + ux * d, qz = cz + uz * d;
                if (Grade(gen, qx, qz) < 0.3f && Grade(gen, qx + ux * 2, qz + uz * 2) < 0.3f && Grade(gen, qx + ux * 5, qz + uz * 5) < 0.4f)
                {
                    tx = qx + ux;
                    tz = qz + uz;
                    break;
                }
            }
            if (tx == null) continue;
            TerrainEdit best = null;
            for (double len = 10; len <= RampRules.MaxLength - 2; len += 2)
            {
                var e = RampRules.Make(tx.Value - ux * len, tz.Value - uz * len, tx.Value, tz.Value, gen.Height);
                if (e.H1 - e.H0 < 6f) break;
                if (e.Grade > RampRules.MaxGrade * 0.95) continue;
                if (GameAuthority.RampProblem(e, gen.Height, _authority.Nodes, _session.Changes, _session.Buildings, gen.Edits) != null) continue;
                if (Grade(gen, e.X0 - ux * 4, e.Z0 - uz * 4) > 0.5f) continue; // walkable ground before the bottom
                best = e;
                break;
            }
            if (best == null) continue;
            double sx = best.X0 - ux * 4, sz = best.Z0 - uz * 4, gx = best.X1 + ux * 4, gz = best.Z1 + uz * 4;
            if (Grade(gen, gx, gz) > 0.4f || _world.Resources.Near(gx, gz, 2).Count > 0 || _world.Resources.Near(sx, sz, 2).Count > 0) continue;
            var before = NavSearch.Run(nav, sx, sz, p.GroundAt(sx, sz), 0, false, gx, gz, budget: 60000);
            if (before.Status != NavStatus.Partial) continue;
            // Nothing but this cliff in between: free ground up to the foot and from the top on (a second cliff may lie there).
            double fx = best.X0 - ux, fz = best.Z0 - uz, hx = best.X1 + ux, hz = best.Z1 + uz;
            if (NavSearch.Run(nav, sx, sz, p.GroundAt(sx, sz), 0, false, fx, fz, budget: 5000) is not { Status: NavStatus.Found, Length: < 6 }
                || NavSearch.Run(nav, hx, hz, p.GroundAt(hx, hz), 0, false, gx, gz, budget: 5000) is not { Status: NavStatus.Found, Length: < 6 }) continue;
            return (cx, cz, best, before);
        }
        return null;
    }

    /// <summary>The point on a ramp's axis where it changes the generated ground most: (x, z, ramp height, generated height).</summary>
    static (double X, double Z, float Profile, float Base) RampProbe(WorldGenerator gen, TerrainEdit e)
    {
        double len = e.Length, ux = len < 1e-6 ? 0 : (e.X1 - e.X0) / len, uz = len < 1e-6 ? 0 : (e.Z1 - e.Z0) / len;
        (double X, double Z, float Profile, float Base) best = (e.X0, e.Z0, e.H0, gen.BaseHeight(e.X0, e.Z0));
        float dev = -1;
        for (double t = 1; t < len - 1; t += 1)
        {
            double x = e.X0 + ux * t, z = e.Z0 + uz * t;
            float prof = RampRules.Profile(e, t), bas = gen.BaseHeight(x, z);
            if (Math.Abs(prof - bas) <= dev) continue;
            dev = Math.Abs(prof - bas);
            best = (x, z, prof, bas);
        }
        return best;
    }

    static string RampText(WorldGenerator gen, TerrainEdit e)
    {
        var (x, z, prof, bas) = RampProbe(gen, e);
        float h = gen.Height(x, z);
        bool match = e.Done ? Math.Abs(h - prof) < 0.02f : Math.Abs(h - bas) < 0.02f;
        return Inv($"#{e.Id} done={e.Done} at=({x:0.0}, {z:0.0}) h={h:0.00} profile={prof:0.00} base={bas:0.00} dev={Math.Abs(prof - bas):0.00} match={match}");
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>Every role (also late joiners): logs the ramps at join ("[mp] ramp= …") and every change ("[mp] ramp~ …") with the local ground height.</summary>
    void MpWatchRamp()
    {
        if (!MpRuns("ramp")) return;
        var gen = _world?.Generator;
        var store = gen?.Edits;
        if (store == null) return;
        foreach (var e in store.All) GD.Print($"[mp] ramp= {RampText(gen, e)}");
        store.Changed += (e, heights) =>
        {
            var now = store.Get(e.Id);
            GD.Print(now == null ? $"[mp] ramp- #{e.Id}" : $"[mp] ramp~ {RampText(gen, now)}");
        };
    }

    /// <summary>
    /// Multiplayer step "ramp" (roles "a" and "walk"): finds two points near the figure, draws a ramp between them with
    /// the build menu's ramp tool, the hero builds the site, the local ground follows the ramp, the hero walks it.
    /// Prints "[mp] ramp: … ok=…".
    /// </summary>
    async Task MpRamp()
    {
        var p = _world.Player;
        var gen = _world.Generator;
        var store = gen.Edits;
        var menu = _hud.Build;
        const int team = VillageRules.DefaultTeam;
        string result = "not run";
        bool ok = false;
        try
        {
            _session.Actions.Send(new JobPriorityCommand("build", 0)); // the hero alone
            if (_session.Village.Count(team, "item.wood") < 20) _session.Actions.Send(new DebugGrantCommand("item.wood", 22));
            await WaitFor(() => !InGame || _session.Village.Count(team, "item.wood") >= 20, 5);
            if (!InGame) return;
            // The allowed ramp near the figure that changes the ground most.
            // (Searched up to 40 m away: the spawn of the test world is nearly flat; refusals are counted for the log.)
            TerrainEdit best = null;
            float bestDev = -1;
            var refused = new System.Collections.Generic.Dictionary<string, int>();
            for (int ai = 0; ai < 12; ai++)
            for (double r = 4; r <= 64; r += 6) // 0.35: the levels are flat; the nearest cliff may be further away
            for (int bi = 0; bi < 8; bi++)
            for (double len = 12; len <= 24; len += 6)
            {
                double a = ai * Math.PI / 6, b = bi * Math.PI / 4;
                double ax = p.WorldX + Math.Cos(a) * r, az = p.WorldZ + Math.Sin(a) * r;
                double bx = ax + Math.Cos(b) * len, bz = az + Math.Sin(b) * len;
                if (menu.RampCheck(ax, az, bx, bz) is { } why)
                {
                    refused[why] = refused.GetValueOrDefault(why) + 1;
                    continue;
                }
                var e = RampRules.Make(ax, az, bx, bz, gen.Height);
                // 0.37 fix: the foot must be on the hero's level, or he may not reach the site at all (r37d: after the
                // terrain35 step left him 10 m from a cliff foot, the best ramp lay on the plateau 6.6 m above him; he
                // stood below it for three minutes).
                if (Math.Abs(e.H0 - p.Elevation) > 1.5f)
                {
                    refused["foot off the hero's level"] = refused.GetValueOrDefault("foot off the hero's level") + 1;
                    continue;
                }
                float dev = 0;
                for (double t = 1; t < e.Length - 1; t += 1)
                {
                    double x = e.X0 + (e.X1 - e.X0) * t / e.Length, z = e.Z0 + (e.Z1 - e.Z0) * t / e.Length;
                    dev = Math.Max(dev, Math.Abs(RampRules.Profile(e, t) - gen.Height(x, z)));
                }
                if (dev > bestDev)
                {
                    bestDev = dev;
                    best = e;
                }
            }
            if (best == null)
            {
                result = $"no allowed ramp near the figure (refused: {string.Join("; ", refused.Select(kv => $"{kv.Key} ×{kv.Value}"))})";
                return;
            }
            menu.Open();
            menu.Select(RampRules.SiteDef);
            await Frames(2);
            string problem = menu.PlaceRamp(best.X0, best.Z0, best.X1, best.Z1);
            menu.SetMode(Gnomeworks.UI.BuildMenu.Mode.None);
            menu.Close();
            TerrainEdit planned = null;
            await WaitFor(() => !InGame || (planned = store.All.FirstOrDefault(e => Dist(e.X0, e.Z0, best.X0, best.Z0) < 0.5 && Dist(e.X1, e.Z1, best.X1, best.Z1) < 0.5)) != null, 6);
            if (planned == null)
            {
                result = $"not placed: {problem}";
                return;
            }
            // 0.35: on flat ground a ramp needs almost no work and may be done with the hero's first blows (only he builds:
            // the build priority is off), so a finished ramp counts as built by him.
            bool heroWorks = await WaitFor(() => !InGame || p.IsBuilding || store.Get(planned.Id)?.Done == true, 60); // 0.35: the hero first walks to the site (up to ~70 m)
            bool finished = await WaitFor(() => !InGame || store.Get(planned.Id)?.Done == true, 120);
            if (!InGame) return;
            var done = store.Get(planned.Id);
            var (px, pz, prof, bas) = RampProbe(gen, done ?? planned);
            float h = gen.Height(px, pz);
            // The ground follows the ramp; where the search found real relief it must also differ from before.
            bool ground = done?.Done == true && Math.Abs(h - prof) < 0.02f && (bestDev < 0.3f || Math.Abs(prof - bas) >= 0.1f);
            // The hero walks it from the bottom to the top.
            double ux = (planned.X1 - planned.X0) / planned.Length, uz = (planned.Z1 - planned.Z0) / planned.Length;
            p.WalkTo(planned.X0 - ux * 1.5, planned.Z0 - uz * 1.5);
            await WaitFor(() => !InGame || !p.HasTarget, 30);
            p.WalkTo(planned.X1, planned.Z1);
            await WaitFor(() => !InGame || !p.HasTarget, 30);
            if (!InGame) return;
            float topH = TileBuilder.SurfaceHeight(gen, planned.X1, planned.Z1);
            double left = Dist(p.WorldX, p.WorldZ, planned.X1, planned.Z1);
            bool walked = left < 1.0 && Math.Abs(p.Elevation - topH) < 0.3f;
            ok = heroWorks && finished && ground && walked;
            result = Inv($"#{planned.Id} ({planned.X0:0.0}, {planned.Z0:0.0}) -> ({planned.X1:0.0}, {planned.Z1:0.0}) {planned.Length:0.0} m rise {planned.H1 - planned.H0:0.00}; hero built {heroWorks}, finished {finished}; ground at ({px:0.0}, {pz:0.0}) h={h:0.00} profile={prof:0.00} base={bas:0.00}; walked up {walked} ({left:0.0} m left, y={p.Elevation:0.00} top={topH:0.00}) stone+{done?.Stone} (relief {bestDev:0.00} m)");
        }
        finally
        {
            if (InGame) GD.Print($"[mp] ramp: {result} ok={ok}");
        }
    }

    /// <summary>
    /// Multiplayer step "ramp" of the host (role "host"): waits for a finished ramp of the guest, walks to its bottom
    /// and up to its top (the host's own path search and figure on the changed ground). Prints "[mp] ramp-host: … ok=…".
    /// </summary>
    async Task MpRampHost(double timeout)
    {
        var p = _world.Player;
        var gen = _world.Generator;
        var store = gen.Edits;
        TerrainEdit done = null;
        await WaitFor(() => !InGame || (done = store?.All.FirstOrDefault(e => e.Done)) != null, Math.Max(1, timeout));
        if (!InGame) return;
        if (done == null)
        {
            GD.Print("[mp] ramp-host: no finished ramp seen ok=False");
            return;
        }
        await Wait(1.0);
        double ux = (done.X1 - done.X0) / done.Length, uz = (done.Z1 - done.Z0) / done.Length;
        p.WalkTo(done.X0 - ux * 1.5, done.Z0 - uz * 1.5);
        await WaitFor(() => !InGame || !p.HasTarget, 40);
        p.WalkTo(done.X1, done.Z1);
        await WaitFor(() => !InGame || !p.HasTarget, 30);
        if (!InGame) return;
        float topH = TileBuilder.SurfaceHeight(gen, done.X1, done.Z1);
        double left = Dist(p.WorldX, p.WorldZ, done.X1, done.Z1);
        bool ok = left < 1.0 && Math.Abs(p.Elevation - topH) < 0.3f;
        GD.Print(Inv($"[mp] ramp-host: walked up #{done.Id}: {left:0.0} m from the top, y={p.Elevation:0.00} top={topH:0.00} ok={ok}"));
    }
}
