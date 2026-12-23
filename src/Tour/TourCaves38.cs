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

// 0.38 real caves (CaveShape, CaveMesher, CaveDecor, CaveViewShell): tour step "caves38" and the MP mesh hash check.
public partial class Main
{
    /// <summary>
    /// Tour step "caves38": inside the nearest cave (monsters off for the walk) the rock shell is built; rays from the hero's
    /// eyes hit a ceiling above him at several points of the walking line and rock in every direction; the floor along the
    /// walking line is flat (gentle bumps under the climb limit); decoration exists and nothing low lies on the line; a
    /// right-click walk (WalkTo with notice, as the click) from the exit to the boss room arrives without sticking; first
    /// person screenshots (1600x900 and 1280x720); an fps sample is logged only. Restores the enemy mode and the cave.
    /// </summary>
    async Task TourCaves38(string dir)
    {
        var p = _world?.Player;
        var rig = _world?.Rig;
        var site = p != null ? NearestMouth(out _, out _) : null;
        var hud = _hud != null ? CaveHud.Ensure(_hud) : null;
        if (p == null || site == null || _caveView == null || _caveFirstPerson == null || hud == null || _authority == null)
        {
            GD.Print("[auto] caves38: setup ok=False");
            return;
        }
        int id = site.Id;
        var mode0 = _authority.EnemyMode;
        void Heal()
        {
            var v = _authority.VitalsOf(NetConst.HostNetId);
            v?.Set(Math.Max(v.Food, 80), Math.Max(v.Water, 80), 100);
        }
        var shape = site.Shape;
        var lay = site.Layout;
        Vector3 LocalOf(double x, double z, float y) => new((float)(x - site.OriginX), y, (float)(z - site.OriginZ));
        try
        {
            _session.Actions.Send(new DebugCaveCommand(id, "reset"));
            _session.Actions.Send(new DebugCaveCommand(id, "teleport"));
            await WaitFor(() => Dist(p.WorldX, p.WorldZ, site.OutsidePos.X, site.OutsidePos.Z) < 1.5, 5);
            await Frames(3); // the prompt of the mouth the hero stood at before (tour caves45) is gone
            await WaitFor(() => hud.PromptShown == CaveRules.TextEnter, 3);
            GD.Print($"[auto] caves38: at the mouth of #{id}: {Dist(p.WorldX, p.WorldZ, site.OutsidePos.X, site.OutsidePos.Z):0.0} m, prompt '{hud.PromptShown}', input {_world.InputEnabled}, first person {_caveFirstPerson.Active}, server {(_authority.TryGetPosition(NetConst.HostNetId, out double ux, out double uz) ? Dist(ux, uz, site.OutsidePos.X, site.OutsidePos.Z) : -1):0.0} m, down {_authority.HeroIsDown(NetConst.HostNetId)}, health {_authority.VitalsOf(NetConst.HostNetId)?.Health:0}, swimming {p.Swimming}");
            _authority.EnemyMode = EnemyMode.Off; // a walk without fights (the cave counts as cleared; reset at the end)
            Heal();
            hud.Press();
            bool inside = await WaitFor(() => site.Contains(p.WorldX, p.WorldZ) && _caveView.HeroCave == id, 6);
            if (!inside) GD.Print($"[auto] caves38: still outside: hero {Dist(p.WorldX, p.WorldZ, site.OutsidePos.X, site.OutsidePos.Z):0.0} m from the mouth, server {(_authority.TryGetPosition(NetConst.HostNetId, out double tx, out double tz) ? Dist(tx, tz, site.OutsidePos.X, site.OutsidePos.Z) : -1):0.0} m, HeroCave {_caveView.HeroCave}, commands {_caveView.CommandsSent}, paused {GetTree().Paused}, speed {Engine.TimeScale}");
            bool fp = await WaitFor(() => _caveFirstPerson.Active && rig.FirstPerson, 3);
            bool shell = await WaitFor(() => _caveView.ShellReady, 20);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            var mesh = _caveView.ShellMesh;
            int ceilParts = mesh?.Parts.Count(q => q.Ceiling) ?? 0;
            GD.Print(Inv($"[auto] caves38: inside #{id} {inside}, first person {fp}, shell {shell}: {_caveView.ShellTriangles} triangles in {mesh?.Parts.Count ?? 0} parts ({ceilParts} ceiling), hash {_caveView.ShellHash:x8}, ceiling shown {_caveView.Ceiling}, lantern {_caveView.LanternOn} ok={inside && fp && shell && _caveView.ShellTriangles > 5000 && ceilParts > 0 && _caveView.Ceiling && _caveView.LanternOn}"));
            if (mesh == null) return;

            // 1) Ceiling above the hero and rock in every direction at points of the walking line.
            var points = new List<(float X, float Z)>();
            for (int i = 0; i < shape.Path.Count; i += Math.Max(1, shape.Path.Count / 14))
            {
                var (x0, z0, x1, z1) = shape.Path[i];
                float px = (x0 + x1) * 0.5f, pz = (z0 + z1) * 0.5f;
                if ((px - shape.ExitX) * (px - shape.ExitX) + (pz - shape.ExitZ) * (pz - shape.ExitZ) < 3.5f * 3.5f) continue; // the daylight shaft
                points.Add((px, pz));
            }
            int ceilHits = 0, wallHits = 0, wallRays = 0, heroChecks = 0, heroCeil = 0;
            float minCeil = float.MaxValue, maxCeil = 0f, maxWall = 0f;
            foreach (var (px, pz) in points)
            {
                float eye = shape.Bump(px, pz) + CameraRig.EyeHeight;
                float up = RayHit(mesh, new Vector3(px, eye, pz), Vector3.Up, 15f);
                if (up > 0f)
                {
                    ceilHits++;
                    minCeil = Math.Min(minCeil, up + CameraRig.EyeHeight);
                    maxCeil = Math.Max(maxCeil, up + CameraRig.EyeHeight);
                }
                for (int k = 0; k < 8; k++)
                {
                    float a = k * Mathf.Tau / 8f;
                    float d = RayHit(mesh, new Vector3(px, eye, pz), new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)), 60f);
                    wallRays++;
                    if (d > 0f)
                    {
                        wallHits++;
                        maxWall = Math.Max(maxWall, d);
                    }
                }
            }
            // The hero himself at a few of them: the ray from his real eyes.
            foreach (var (px, pz) in points.Where((_, i) => i % 3 == 0).Take(5))
            {
                _world.TeleportPlayer(site.OriginX + px, site.OriginZ + pz);
                await Frames(2);
                var eye = LocalOf(p.WorldX, p.WorldZ, p.Elevation - site.Floor + CameraRig.EyeHeight);
                heroChecks++;
                float up = RayHit(mesh, eye, Vector3.Up, 15f);
                if (up > CaveShape.BodyTop - CameraRig.EyeHeight) heroCeil++;
            }
            bool rays = points.Count >= 5 && ceilHits == points.Count && wallHits == wallRays && heroCeil == heroChecks && heroChecks > 0 && minCeil >= CaveShape.BodyTop;
            GD.Print(Inv($"[auto] caves38: rays at {points.Count} points of the walking line: ceiling hit {ceilHits}/{points.Count} ({minCeil:0.0}..{maxCeil:0.0} m above the floor), walls hit {wallHits}/{wallRays} (farthest {maxWall:0.0} m), above the hero {heroCeil}/{heroChecks} ok={rays && maxCeil > minCeil + 1f}"));

            // 2) The floor along the walking line: gentle bumps only.
            double dev = 0, grade = 0;
            foreach (var (x0, z0, x1, z1) in shape.Path)
            {
                float prev = float.NaN;
                double seg = Math.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0)) / 8.0;
                for (int k = 0; k <= 8; k++)
                {
                    double x = site.OriginX + x0 + (x1 - x0) * k / 8.0, z = site.OriginZ + z0 + (z1 - z0) * k / 8.0;
                    float h = TileBuilder.SurfaceHeight(_world.Generator, x, z);
                    dev = Math.Max(dev, Math.Abs(h - site.Floor));
                    if (!float.IsNaN(prev) && seg > 1e-6) grade = Math.Max(grade, Math.Abs(h - prev) / seg);
                    prev = h;
                }
            }
            GD.Print(Inv($"[auto] caves38: floor along the walking line ({shape.Path.Count} segments): within {dev:0.00} m of the floor level, steepest {grade:0.00} per m (limit {WalkRules.MaxGrade:0.00}) ok={dev <= CaveShape.BumpHeight + 0.02 && grade < 0.3}"));

            // 3) Decoration: many kinds, nothing low on the walking line.
            var decor = shape.Decor;
            int onPath = decor.Items.Count(d => d.OnFloor && shape.PathDistance(d.X, d.Z) < 0.85f);
            var counts = Enum.GetValues<CaveDecoKind>().Select(k => (K: k, N: decor.Count(k))).Where(c => c.N > 0).ToList();
            GD.Print($"[auto] caves38: decoration {decor.Items.Count} (shown {_caveView.DecoShown}): {string.Join(", ", counts.Select(c => $"{c.K} {c.N}"))}; on the walking line {onPath}, pillars {shape.Pillars.Count} ok={decor.Items.Count > 0 && _caveView.DecoShown == decor.Items.Count && counts.Count >= 9 && onPath == 0}");

            // 4) Screenshots in first person: the start room, the way, the boss room.
            var (ex, ez) = site.ExitPos;
            _world.TeleportPlayer(site.InsidePos(0).X, site.InsidePos(0).Z);
            rig.Look(-rig.Yaw, 0f); // north (yaw 0), into the cave
            rig.Look(0f, -rig.LookPitch + 4f);
            await Wait(0.6);
            await Shot(dir, "caves38_start");
            var window = GetWindow();
            var oldSize = window.Size;
            window.Size = new Vector2I(1280, 720);
            await Wait(0.4);
            await Shot(dir, "caves38_start_720p");
            window.Size = oldSize;
            await Wait(0.3);
            (float X, float Z) mid = points.Count > 2 ? points[points.Count / 2] : (shape.ExitX, shape.ExitZ);
            _world.TeleportPlayer(site.OriginX + mid.X, site.OriginZ + mid.Z);
            rig.Look(0.9f, 10f);
            await Wait(0.5);
            await Shot(dir, "caves38_way");

            // 5) The walk: from the exit to the boss room by a right-click walk (WalkTo with the "no way" notice, as a click).
            Heal();
            var boss = lay.Rooms[lay.BossRoom];
            var (bx, bz) = site.World(boss.CenterX, boss.CenterZ);
            var (sx, sz) = site.InsidePos(0);
            _world.TeleportPlayer(sx, sz);
            await Frames(3);
            int side0 = p.Sidesteps, repath0 = p.Repaths;
            ulong t0 = SimMsec();
            p.WalkTo(bx, bz, notify: true);
            double stall = 0, maxStall = 0, lastX = p.WorldX, lastZ = p.WorldZ;
            double walked = 0;
            ulong lastT = SimMsec();
            bool arrived = await WaitFor(() =>
            {
                double step = Dist(p.WorldX, p.WorldZ, lastX, lastZ);
                walked += step;
                ulong now = SimMsec();
                stall = step < 0.01 ? stall + (now - lastT) / 1000.0 : 0; // sim time without progress
                lastT = now;
                maxStall = Math.Max(maxStall, stall);
                (lastX, lastZ) = (p.WorldX, p.WorldZ);
                return Dist(p.WorldX, p.WorldZ, bx, bz) < 1.5 || !p.HasTarget;
            }, 90);
            arrived = Dist(p.WorldX, p.WorldZ, bx, bz) < 1.5;
            double secs = (SimMsec() - t0) / 1000.0;
            double straight = Dist(sx, sz, bx, bz);
            GD.Print(Inv($"[auto] caves38: walk exit -> boss room {straight:0} m straight: arrived {arrived} after {walked:0} m in {secs:0.0} s (path {p.LastPathStatus}, {p.LastPathExpanded} states), side steps {p.Sidesteps - side0}, repaths {p.Repaths - repath0}, longest stall {maxStall:0.0} s ok={arrived && p.LastPathStatus == NavStatus.Found && p.Repaths - repath0 == 0 && maxStall < 1.0}"));

            // 6) The boss room in first person and an fps sample (logged only).
            rig.Look(0f, 12f - rig.LookPitch);
            await Wait(1.0);
            await Shot(dir, "caves38_boss_room");
            rig.Look(Mathf.Pi * 0.75f, 0f);
            await Wait(0.5);
            await Shot(dir, "caves38_boss_room_back");
            ulong draws = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame);
            ulong prims = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame);
            GD.Print(Inv($"[auto] caves38: fps sample in the boss room {Engine.GetFramesPerSecond():0} FPS, {draws} draw calls, {prims} primitives, shell {_caveView.ShellTriangles} triangles (logged only)"));
        }
        finally
        {
            _authority.EnemyMode = mode0;
            p.ClearTarget();
            if (site.Contains(p.WorldX, p.WorldZ))
            {
                _session.Actions.Send(new DebugCaveCommand(id, "teleport"));
                await WaitFor(() => !site.Contains(p.WorldX, p.WorldZ), 5);
            }
            _session.Actions.Send(new DebugCaveCommand(id, "reset"));
            await Frames(3);
        }
    }

    /// <summary>Distance along a ray (cave-local metres, y above the floor level) to the first triangle of the rock mesh; -1 = none.</summary>
    static float RayHit(CaveMeshData mesh, Vector3 o, Vector3 d, float max)
    {
        float best = max;
        bool hit = false;
        foreach (var part in mesh.Parts)
        {
            var pos = part.Positions;
            var idx = part.Indices;
            for (int t = 0; t < idx.Count; t += 3)
            {
                int a = idx[t] * 3, b = idx[t + 1] * 3, c = idx[t + 2] * 3;
                var v0 = new Vector3(pos[a], pos[a + 1], pos[a + 2]);
                var e1 = new Vector3(pos[b], pos[b + 1], pos[b + 2]) - v0;
                var e2 = new Vector3(pos[c], pos[c + 1], pos[c + 2]) - v0;
                var pv = d.Cross(e2);
                float det = e1.Dot(pv);
                if (Math.Abs(det) < 1e-8f) continue;
                float inv = 1f / det;
                var tv = o - v0;
                float u = tv.Dot(pv) * inv;
                if (u < 0f || u > 1f) continue;
                var qv = tv.Cross(e1);
                float v = d.Dot(qv) * inv;
                if (v < 0f || u + v > 1f) continue;
                float dist = e2.Dot(qv) * inv;
                if (dist > 0.01f && dist < best)
                {
                    best = dist;
                    hit = true;
                }
            }
        }
        return hit ? best : -1f;
    }

    /// <summary>
    /// MP check "caves38": every process builds the rock mesh and the decoration of the first cave from its own world seed;
    /// the hashes must match between host and clients (mp_test.ps1 compares the lines). Synchronous (~0.2 s).
    /// </summary>
    void MpCaveHash38()
    {
        var site = _world?.Generator?.Caves?.Sites.FirstOrDefault();
        if (site == null)
        {
            GD.Print("[mp] cave38: no cave ok=False");
            return;
        }
        var mesh = CaveMesher.Build(site.Shape);
        var decor = site.Shape.Decor;
        GD.Print(Inv($"[mp] cave38: hash #{site.Id} mesh={mesh.Hash:x8} tris={mesh.Triangles} deco={decor.Hash:x8} items={decor.Items.Count} pillars={site.Shape.Pillars.Count} ok={mesh.Triangles > 5000 && decor.Items.Count > 0}"));
    }
}
