using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;
using static System.FormattableString;

namespace Gnomeworks;

// 0.38 (agent D): the mine from outside (MineExterior.cs) and its solid body (MineBodyRules, src/Game/MineBody.cs).
// Single-player tour step "mine38": three mines at three different rock walls (steep to less steep) with screenshots at
// 1600×900 and 1280×720 (front, both sides, above, the cliff connection close up), the gap check (rays down onto the strip
// between the back edge and the wall and sideways through it hit rock), the hero cannot walk into the body (WASD and click
// to move), workers still mine and deliver. MP step "mine38" (roles "a" and "walk"): a mine at a wall, a worker ordered into
// its rock fill is stopped by the authority's path search, the hero by the client's obstacles.
public partial class Main
{
    /// <summary>0.44: the ground of the rock fill, as the game asks it (MineModels.FillGround: the generator's heights).</summary>
    Func<double, double, float> Fill38 => MineModels.FillGround(_world.Generator);

    /// <summary>The steepest climb (m per m) of the ground behind the middle of a mine spot's back edge (within the face depth).</summary>
    float MineSpotSteepness(BuildingDef def, WallSpot s)
    {
        var gen = _world.Generator;
        var f = Footprint.Of(def, s.X, s.Z, s.Rotation);
        var (bx, bz) = MineBodyRules.Back(s.Rotation);
        double half = bx != 0 ? f.W * 0.5 : f.D * 0.5;
        float best = 0f, prev = gen.Height(f.CenterX + bx * half, f.CenterZ + bz * half);
        for (int d = 1; d <= MineRules.FaceDepth + 2; d++)
        {
            float h = gen.Height(f.CenterX + bx * (half + d), f.CenterZ + bz * (half + d));
            best = Math.Max(best, h - prev);
            prev = h;
        }
        return best;
    }

    /// <summary>World triangles of a mine's fitted exterior (the "Rock" mesh of its CliffSet), for the ray checks.</summary>
    static List<(Vector3 A, Vector3 B, Vector3 C)> MineRockTriangles(Node3D buildingNode)
    {
        var list = new List<(Vector3, Vector3, Vector3)>();
        if (buildingNode?.GetNodeOrNull<Node3D>("CliffSet")?.GetNodeOrNull<MeshInstance3D>("Rock") is not { } mi || mi.Mesh == null) return list;
        var xf = mi.GlobalTransform;
        var faces = mi.Mesh.GetFaces();
        for (int i = 0; i + 2 < faces.Length; i += 3) list.Add((xf * faces[i], xf * faces[i + 1], xf * faces[i + 2]));
        return list;
    }

    /// <summary>Distance along the ray to the first triangle (Möller–Trumbore), +∞ for none.</summary>
    static float RayTriangles(List<(Vector3 A, Vector3 B, Vector3 C)> tris, Vector3 o, Vector3 d)
    {
        float best = float.PositiveInfinity;
        foreach (var (a, b, c) in tris)
        {
            var e1 = b - a;
            var e2 = c - a;
            var p = d.Cross(e2);
            float det = e1.Dot(p);
            if (Mathf.Abs(det) < 1e-8f) continue;
            float inv = 1f / det;
            var tv = o - a;
            float u = tv.Dot(p) * inv;
            if (u < 0f || u > 1f) continue;
            var q = tv.Cross(e1);
            float v = d.Dot(q) * inv;
            if (v < 0f || u + v > 1f) continue;
            float t = e2.Dot(q) * inv;
            if (t > 1e-4f && t < best) best = t;
        }
        return best;
    }

    /// <summary>Distance along a (view-space) ray to the terrain (marched in 5 cm steps), +∞ within <paramref name="max"/>.</summary>
    float RayTerrain(Vector3 o, Vector3 d, float max)
    {
        var p = _world.Player;
        for (float t = 0f; t <= max; t += 0.05f)
        {
            var q = o + d * t;
            if (p.GroundAt(q.X + _world.OriginX, q.Z + _world.OriginZ) >= q.Y) return t;
        }
        return float.PositiveInfinity;
    }

    /// <summary>
    /// 0.38 gap check of a placed mine: (a) rays straight down onto the fill strip (between the back edge and the wall, shrunk
    /// by 0.3 m) and onto a band along the back edge first hit the model's rock (above the ground) or the wall (ground at least
    /// MineBodyRules.FillClear above the base): never low bare ground through a seam; (b) rays sideways 0.2–1.0 m above the
    /// ground through the strip hit rock or the wall within 0.6 m after entering the body. Returns (rays, failures, worst value text).
    /// </summary>
    (int Rays, int Bad, string Worst) MineGapCheck(Building mine, BuildingDef def)
    {
        var node = _world.Buildings.NodeOf(mine.Id);
        var tris = MineRockTriangles(node);
        if (tris.Count == 0) return (0, 1, "no rock mesh");
        var p = _world.Player;
        Func<double, double, float> G = (x, z) => p.GroundAt(x, z);
        var f = mine.GetFootprint(def);
        float baseY = node.GlobalPosition.Y;
        var boxes = MineBodyRules.Boxes(f, mine.Rotation, Fill38);
        var (bx, bz) = MineBodyRules.Back(mine.Rotation);
        // The band along the back edge (0.5 m deep each side of it), the width of the footprint minus 0.3 m.
        var band = bz != 0
            ? (X0: f.X0 + 0.3, Z0: (bz > 0 ? f.Z1 : f.Z0) - 0.5, X1: f.X1 - 0.3, Z1: (bz > 0 ? f.Z1 : f.Z0) + 0.5)
            : (X0: (bx > 0 ? f.X1 : f.X0) - 0.5, Z0: f.Z0 + 0.3, X1: (bx > 0 ? f.X1 : f.X0) + 0.5, Z1: f.Z1 - 0.3);
        var areas = new List<(double X0, double Z0, double X1, double Z1)> { band };
        foreach (var b in boxes) areas.Add((b.X0 + 0.3, b.Z0 + 0.3, b.X1 - 0.3, b.Z1 - 0.3));
        var depths = MineBodyRules.Depths(f, mine.Rotation, Fill38);
        float top = MineBodyRules.BaseOf(f, Fill38) + MineBodyRules.FillClear;
        bool Open(double x, double z)
        {
            if (boxes.Any(b => b.Contains(x, z))) return false;
            for (int k = 0; k < depths.Length; k++)
            {
                var (cx, cz) = MineBodyRules.ColumnCell(f, mine.Rotation, k, 1);
                bool inColumn = bz != 0 ? x >= cx && x < cx + 1 : z >= cz && z < cz + 1;
                if (!inColumn || depths[k] > 0) continue;
                return G(cx + 0.5, cz + 0.5) < top; // depth 0 and no wall right behind the edge: open
            }
            return false;
        }
        int rays = 0, bad = 0;
        float worstDown = float.MaxValue, worstSide = 0f;
        var misses = new List<string>();
        var sideMisses = new List<string>();
        foreach (var (x0, z0, x1, z1) in areas)
            for (double x = x0; x <= x1 + 1e-6; x += 0.25)
            for (double z = z0; z <= z1 + 1e-6; z += 0.25)
            {
                // Open columns (no wall within MaxFill behind the edge) are walkable ground on purpose: nothing to close there.
                if (Open(x, z)) continue;
                var o = new Vector3((float)(x - _world.OriginX), baseY + 30f, (float)(z - _world.OriginZ));
                float tm = RayTriangles(tris, o, Vector3.Down), tt = RayTerrain(o, Vector3.Down, 60f);
                float surface = o.Y - Mathf.Min(tm, tt) - baseY;
                // Seen from above: rock of the model (above the ground), or the wall itself, never the low ground.
                bool rock = tm < tt - 0.02f || o.Y - tt - baseY >= MineBodyRules.FillClear;
                rays++;
                worstDown = Mathf.Min(worstDown, rock ? 9f : surface);
                if (!rock)
                {
                    bad++;
                    if (bad <= 4) // where (local to the mine: across, behind the centre)
                    {
                        var (fx0, fz0) = MineRules.Front(mine.Rotation);
                        double rx = x - f.CenterX, rz = z - f.CenterZ;
                        misses.Add(Invariant($"({-rx * fz0 + rz * fx0:0.00}, {-(rx * fx0 + rz * fz0):0.00}) model {(float.IsFinite(tm) ? o.Y - tm - baseY : float.NaN):0.00} ground {(float.IsFinite(tt) ? o.Y - tt - baseY : float.NaN):0.00}"));
                    }
                }
            }
        // Sideways through the strip: rows along the back edge (every 0.5 m behind it), from outside the whole body on both
        // sides; "late" = how far the ray runs inside the body (summed) before it meets rock or the wall.
        if (boxes.Count > 0)
        {
            bool In(double x, double z) => MineBodyRules.InBody(mine, def, Fill38, x, z);
            int a0 = boxes.Min(b => bz != 0 ? b.X0 : b.Z0) - 2, a1 = boxes.Max(b => bz != 0 ? b.X1 : b.Z1) + 2;
            double e0 = bz > 0 ? f.Z1 : bz < 0 ? f.Z0 : bx > 0 ? f.X1 : f.X0; // the back edge
            int depth = boxes.Max(b => bz != 0 ? b.D : b.W);
            for (double k = 0.5; k < depth; k += 0.5)
                foreach (float hy in new[] { 0.2f, 0.6f, 1.0f })
                    foreach (int dir in new[] { -1, 1 })
                    {
                        double back = e0 + (bz != 0 ? bz : bx) * k;
                        double s0 = dir > 0 ? a0 : a1;
                        (double X, double Z) At(double t) => bz != 0 ? (s0 + dir * t, back) : (back, s0 + dir * t);
                        double entry = -1;
                        for (double t = 0; t <= a1 - a0; t += 0.05)
                            if (In(At(t).X, At(t).Z))
                            {
                                entry = t;
                                break;
                            }
                        if (entry < 0) continue; // this row does not cross the body
                        var (ex, ez) = At(entry);
                        var (sx, sz) = At(0);
                        var o = new Vector3((float)(sx - _world.OriginX), p.GroundAt(ex, ez) + hy, (float)(sz - _world.OriginZ));
                        var d = (bz != 0 ? new Vector3(1, 0, 0) : new Vector3(0, 0, 1)) * dir;
                        float hit = Mathf.Min(RayTriangles(tris, o, d), RayTerrain(o, d, a1 - a0));
                        // Metres the ray runs through open air inside the body (footprint or fill) before it meets rock or the wall;
                        // open ground it crosses after leaving a narrow fill box does not count.
                        // Points under the model's surface count as rock too (the ray may start under the mass where it runs on
                        // over the steep wall beside the body: the top surface is not hit from below).
                        float late = 0f;
                        for (double t = entry; t < Math.Min(hit, a1 - a0); t += 0.1)
                        {
                            var (qx, qz) = At(t);
                            if (!In(qx, qz)) continue;
                            var above = new Vector3((float)(qx - _world.OriginX), o.Y + 30f, (float)(qz - _world.OriginZ));
                            float mt = RayTriangles(tris, above, Vector3.Down);
                            if (float.IsFinite(mt) && above.Y - mt >= o.Y) break; // under the rock
                            late += 0.1f;
                        }
                        rays++;
                        worstSide = Mathf.Max(worstSide, late);
                        if (!(late <= 0.6f))
                        {
                            bad++;
                            if (sideMisses.Count < 4) sideMisses.Add(Invariant($"row {k} behind, {hy} m up, dir {dir}: {late:0.00} m in"));
                        }
                    }
        }
        return (rays, bad, Invariant($"lowest bare ground seen over the strip {(worstDown > 8f ? "none" : worstDown.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " m")}, deepest side ray into the body {worstSide:0.00} m, {boxes.Count} fill boxes{(misses.Count > 0 ? "; misses at (across, behind) " + string.Join(" ", misses) : "")}{(sideMisses.Count > 0 ? "; side misses " + string.Join(" | ", sideMisses) : "")}"));
    }

    /// <summary>
    /// 0.38: drives the hero with WASD from (sx, sz) towards (tx, tz) for <paramref name="seconds"/> and returns the deepest he got
    /// into the mine body (distance inside, 0 = never) and where he stopped.
    /// </summary>
    async Task<(double Inside, double X, double Z)> MineWalkInto(Building mine, BuildingDef def, double sx, double sz, double tx, double tz, double seconds, bool teleport = true)
    {
        var p = _world.Player;
        var rig = _world.Rig;
        Func<double, double, float> G = (x, z) => p.GroundAt(x, z);
        if (teleport) _world.TeleportPlayer(sx, sz);
        else
        {
            p.WalkTo(sx, sz); // multiplayer: walk there
            await WaitFor(() => !InGame || Dist(p.WorldX, p.WorldZ, sx, sz) < 0.8, 40);
        }
        rig.RotateTo(Mathf.Atan2((float)-(tx - sx), (float)-(tz - sz)));
        rig.SnapToTarget();
        await Frames(3);
        double deepest = 0;
        void Sample()
        {
            foreach (var box in MineBodyRules.BoxesOf(mine, def, Fill38).Append(mine.GetFootprint(def)))
                if (box.Contains(p.WorldX, p.WorldZ))
                {
                    double d = Math.Min(Math.Min(p.WorldX - box.X0, box.X1 - p.WorldX), Math.Min(p.WorldZ - box.Z0, box.Z1 - p.WorldZ));
                    deepest = Math.Max(deepest, d);
                }
        }
        Input.ActionPress("move_forward");
        try
        {
            ulong until = SimMsec() + (ulong)(seconds * 1000);
            while (InGame && SimMsec() < until)
            {
                await Frames(1);
                Sample();
            }
        }
        finally
        {
            Input.ActionRelease("move_forward");
        }
        // Click to move into it too (path search: the nearest free point).
        p.WalkTo(tx, tz);
        ulong until2 = SimMsec() + (ulong)(seconds * 1000);
        while (InGame && p.HasTarget && SimMsec() < until2)
        {
            await Frames(1);
            Sample();
        }
        Sample();
        return (deepest, p.WorldX, p.WorldZ);
    }

    /// <summary>A walkable start beside the mine body for the walk-into test and the target inside the body (null = none).</summary>
    ((double X, double Z) Start, (double X, double Z) Target)? MineWalkSetup(Building mine, BuildingDef def)
    {
        var p = _world.Player;
        Func<double, double, float> G = (x, z) => p.GroundAt(x, z);
        var f = mine.GetFootprint(def);
        float baseY = MineBodyRules.BaseOf(f, G);
        var boxes = MineBodyRules.BoxesOf(mine, def, Fill38).ToList();
        var (bx, bz) = MineBodyRules.Back(mine.Rotation);
        bool Walkable(double x, double z)
        {
            if (MineBodyRules.InBody(mine, def, Fill38, x, z, 0.8)) return false;
            float h = G(x, z);
            if (Math.Abs(h - baseY) > 1.2f) return false;
            float gx = G(x + 0.5, z) - G(x - 0.5, z), gz = G(x, z + 0.5) - G(x, z - 0.5);
            return Math.Sqrt(gx * gx + gz * gz) < WalkRules.MaxGrade * 0.8;
        }
        // Into the biggest fill box from the side (along the back edge), else into the footprint from the side, else from the front.
        foreach (var box in boxes.OrderByDescending(b => b.W * b.D).Append(f))
        {
            var target = (box.CenterX, box.CenterZ);
            foreach (int dir in new[] { -1, 1 })
                for (double off = 1.5; off <= 4.0; off += 0.5)
                {
                    double sx = bz != 0 ? (dir < 0 ? box.X0 - off : box.X1 + off) : box.CenterX;
                    double sz = bz != 0 ? box.CenterZ : (dir < 0 ? box.Z0 - off : box.Z1 + off);
                    if (Walkable(sx, sz)) return ((sx, sz), target);
                }
        }
        var front = MineFront(mine, def, 2.5);
        return Walkable(front.X, front.Z) ? (front, (f.CenterX, f.CenterZ)) : null;
    }

    /// <summary>
    /// Single-player tour step (key "mine38"; after workers, village): three mines at three different walls (sorted by the
    /// steepness behind them), screenshots "mine38_&lt;n&gt;_vorne/links/rechts/oben/anschluss" at 1600×900 and
    /// "…_720p" at 1280×720, the gap check, the hero cannot walk into the body, workers still mine and deliver.
    /// Prints "[auto] mine38: … ok=…" lines.
    /// </summary>
    async Task TourMine38(string dir)
    {
        var p = _world?.Player;
        var gen = _world?.Generator;
        var menu = _hud?.Build;
        var rig = _world?.Rig;
        if (p == null || gen == null || _authority == null || menu == null)
        {
            GD.Print("[auto] mine38: setup ok=False (no player, generator, authority or build menu)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var def = BuildingDatabase.Get(MineRules.Mine);
        var window = GetWindow();
        var size0 = window.Size;
        double hx0 = p.WorldX, hz0 = p.WorldZ;
        var store = _session.Village;
        var placed = new List<Building>();
        int produced = 0;
        void OnProduced(Building b, string item, int n)
        {
            if (placed.Count > 0 && b.Id == placed[0].Id) produced += n;
        }
        _authority.MineProduced += OnProduced;
        try
        {
            _overlay.Close();
            if (_hud.Storage.IsOpen) _hud.Storage.Close();
            foreach (var c in def.Cost) _authority.VillageDeposit(team, c.Item, c.Amount * 4);

            // 1) Three wall spots, different in steepness.
            var skip = new HashSet<(int, int)>();
            var spots = new List<(WallSpot S, float Steep)>();
            for (int t = 0; t < 10 && spots.Count < 6; t++)
            {
                if (MineWallSpot(hx0, hz0, 420, (x, z, r) => MineCheckNoReach(def, x, z, r), skip: skip) is not { } s) break;
                for (int dx = -12; dx <= 12; dx += 4)
                for (int dz = -12; dz <= 12; dz += 4)
                    skip.Add((s.X + dx, s.Z + dz)); // the next spot at another wall (MineWallSpot skips spots within 10 cells)
                // Prefer spots without a tree right before the portal (it would hide the mine in the pictures).
                var (fx1, fz1) = MineFront(def, s.X, s.Z, s.Rotation, 2.5);
                bool tree = _authority.Nodes.Near(fx1, fz1, 4).Any(n => n.Id.Kind == ResourceKind.Tree && !_session.Changes.IsDepleted(n.Id));
                if (!tree || t >= 5) spots.Add((s, MineSpotSteepness(def, s)));
            }
            var ordered = spots.OrderByDescending(q => q.Steep).ToList();
            var pick = ordered.Count <= 3 ? ordered : new List<(WallSpot S, float Steep)> { ordered[0], ordered[ordered.Count / 2], ordered[^1] };
            GD.Print(Invariant($"[auto] mine38: {spots.Count} wall spots, picked {string.Join(", ", pick.Select(q => $"({q.S.X}, {q.S.Z}) turn {q.S.Rotation} steepness " + q.Steep.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)))} ok={pick.Count == 3}"));

            // 2) Place them (build menu, finished at once).
            foreach (var (s, _) in pick)
            {
                var (sx, sz) = MineFront(def, s.X, s.Z, s.Rotation, 3.0, 2.0);
                _world.TeleportPlayer(sx, sz);
                await Frames(2);
                await WaitUntil(() => _world.Terrain.IsSettled, 30);
                menu.Open();
                menu.Select(def.Id);
                await Frames(2);
                MenuRotation(s.Rotation);
                string problem = menu.PlaceAt(s.X, s.Z);
                await Frames(3);
                menu.SetMode(Gnomeworks.UI.BuildMenu.Mode.None);
                menu.Close();
                var mine = _session.Buildings.All.FirstOrDefault(o => o.Def == def.Id && o.X == s.X && o.Z == s.Z);
                if (mine?.Construction != null) _authority.AddBuildWork(mine.Id, 1000);
                if (mine != null) placed.Add(mine);
                else GD.Print($"[auto] mine38: placing at ({s.X}, {s.Z}) failed: {problem}");
            }
            await Frames(4);

            // 3) Screenshots and the gap check per mine.
            bool allSet = true, gapsOk = placed.Count == 3;
            var tris = new List<int>();
            for (int i = 0; i < placed.Count; i++)
            {
                var mine = _session.Buildings.Get(placed[i].Id) ?? placed[i];
                var node = _world.Buildings.NodeOf(mine.Id);
                var set = node?.GetNodeOrNull<Node3D>("CliffSet");
                allSet &= set != null;
                if (set != null && set.HasMeta("triangles")) tris.Add((int)set.GetMeta("triangles"));
                var (fx, fz) = MineRules.Front(mine.Rotation);
                float yaw = MineYaw(mine.Rotation);
                // The camera follows the hero: beside the portal for the overviews, beside the back corner for the close-up.
                var (hx, hz) = MineFront(mine, def, 2.5, 3.5);
                // Close-up of the connection: the hero beside the front corner on the lower (walkable) side, looking along the side.
                float baseH = gen.Height(mine.GetFootprint(def).CenterX, mine.GetFootprint(def).CenterZ);
                var (lx1, lz1) = MineFront(mine, def, 0.8, -(def.SizeX * 0.5 + 1.8));
                var (rx1, rz1) = MineFront(mine, def, 0.8, def.SizeX * 0.5 + 1.8);
                bool leftSide = Math.Abs(gen.Height(lx1, lz1) - baseH) < Math.Abs(gen.Height(rx1, rz1) - baseH);
                var (cx, cz) = leftSide ? (lx1, lz1) : (rx1, rz1);
                var (jx, jz) = MineFront(mine, def, -def.SizeZ - 0.5, (leftSide ? -1 : 1) * (def.SizeX * 0.5 + 0.3)); // the back corner at the wall
                float cyaw = Mathf.Atan2((float)-(jx - cx), (float)-(jz - cz)); // looking from the hero at it
                var views = new (string Name, double X, double Z, float Yaw, float Dist, float Pitch)[]
                {
                    ("vorne", hx, hz, yaw, 16f, 22f),
                    ("links", hx, hz, yaw - 0.7f, 14f, 28f),
                    ("rechts", hx, hz, yaw + 0.7f, 14f, 28f),
                    ("oben", hx, hz, yaw + 0.35f, 22f, 62f),
                    ("anschluss", cx, cz, cyaw, 7.5f, 30f),
                };
                p.AimOverride = new Vector2(4, 4); // no hover tooltip in the pictures
                window.Size = new Vector2I(1600, 900);
                foreach (var (name, vx, vz, vyaw, dist, pitch) in views)
                {
                    _world.TeleportPlayer(vx, vz);
                    rig.RotateTo(vyaw);
                    rig.ZoomTo(dist, pitch);
                    rig.SnapToTarget();
                    await Frames(3);
                    await WaitUntil(() => _world.Terrain.IsSettled, 20);
                    await Wait(0.3);
                    await Shot(dir, $"mine38_{i + 1}_{name}");
                }
                window.Size = new Vector2I(1280, 720);
                await Wait(0.4);
                foreach (var (name, vx, vz, vyaw, dist, pitch) in views.Where(v => v.Name is "vorne" or "anschluss"))
                {
                    _world.TeleportPlayer(vx, vz);
                    rig.RotateTo(vyaw);
                    rig.ZoomTo(dist, pitch);
                    rig.SnapToTarget();
                    await Frames(3);
                    await Wait(0.3);
                    await Shot(dir, $"mine38_{i + 1}_{name}_720p");
                }
                window.Size = size0;
                await Wait(0.3);
                var (rays, bad, worst) = MineGapCheck(mine, def);
                gapsOk &= rays > 0 && bad == 0;
                GD.Print(Invariant($"[auto] mine38: mine {i + 1} #{mine.Id} at ({mine.X}, {mine.Z}) turn {mine.Rotation}, steepness {pick[i].Steep:0.0}, face {MineRules.FaceRise(mine, def, (x, z) => gen.Height(x, z)):0.0} m: gap rays {rays}, misses {bad}; {worst} ok={set != null && rays > 0 && bad == 0}"));
            }
            int maxTris = tris.Count > 0 ? tris.Max() : 0;
            GD.Print($"[auto] mine38: exteriors built {allSet}, triangles per mine {string.Join("/", tris)} (≤ 6000) ok={allSet && tris.Count == placed.Count && maxTris > 0 && maxTris <= 6000}");

            // 4) The hero cannot walk into the body (WASD and click to move), on every mine.
            bool blockedAll = placed.Count > 0;
            var walkNotes = new List<string>();
            foreach (var m in placed)
            {
                var mine = _session.Buildings.Get(m.Id) ?? m;
                if (MineWalkSetup(mine, def) is not { } w)
                {
                    walkNotes.Add($"#{mine.Id}: no walkable start");
                    continue;
                }
                var (inside, ex, ez) = await MineWalkInto(mine, def, w.Start.X, w.Start.Z, w.Target.X, w.Target.Z, 2.5);
                bool fill = MineBodyRules.BoxesOf(mine, def, Fill38).Any(b => b.Contains(w.Target.X, w.Target.Z));
                blockedAll &= inside < 0.15;
                walkNotes.Add(Invariant($"#{mine.Id} into the {(fill ? "rock fill" : "footprint")} from ({w.Start.X:0.0}, {w.Start.Z:0.0}): deepest {inside:0.00} m, stopped at ({ex:0.0}, {ez:0.0})"));
            }
            await Shot(dir, "mine38_blockiert");
            GD.Print($"[auto] mine38: hero walks into the mine body: {string.Join("; ", walkNotes)} ok={blockedAll && walkNotes.Count(n => n.Contains("deepest")) >= 2}");

            // 5) Workers still mine and deliver (a storehouse in front of the first mine).
            if (placed.Count > 0)
            {
                var mine = _session.Buildings.Get(placed[0].Id) ?? placed[0];
                var lagerDef = BuildingDatabase.Get(VillageRules.Storehouse);
                var (lx0, lz0) = MineFront(mine, def, 7.0, 3.0);
                Building lager = null;
                if (FoodCell(lagerDef, lx0, lz0, 16) is { } l)
                {
                    var lf0 = Footprint.Of(lagerDef, l.X, l.Z, 0);
                    _world.TeleportPlayer(lf0.CenterX, lf0.Z0 - 2.0);
                    await Frames(2);
                    foreach (var c in lagerDef.Cost) _authority.VillageDeposit(team, c.Item, c.Amount);
                    menu.Open();
                    menu.Select(lagerDef.Id);
                    await Frames(2);
                    MenuRotation(0);
                    menu.PlaceAt(l.X, l.Z);
                    await Frames(3);
                    menu.Close();
                    lager = _session.Buildings.All.FirstOrDefault(o => o.Def == lagerDef.Id && o.X == l.X && o.Z == l.Z);
                    if (lager?.Construction != null) _authority.AddBuildWork(lager.Id, 1000);
                }
                if (_authority.StorageCapacity(team, "item.stone") - store.Count(team, "item.stone") < 40) store.Take(team, "item.stone", Math.Min(60, store.Count(team, "item.stone")));
                var fresh = new List<long>();
                // 0.44 (G, carrier fix): the miners no longer carry their own mine's goods – one more worker carries.
                for (int i = 0; i <= def.WorkerSlots; i++)
                {
                    var (wx, wz) = MineFront(mine, def, 2.0, -1.6 + i * 1.6);
                    fresh.Add(_authority.SpawnWorker(team, wx, wz));
                }
                _authority.SetJobPriorities(team, new Dictionary<string, int>
                {
                    ["wood"] = 0, ["stone"] = JobRules.MaxPriority, ["food"] = 0, ["build"] = 0, ["transport"] = JobRules.MaxPriority,
                });
                var (px, pz) = MineRules.Portal(mine, def);
                _world.TeleportPlayer(px + 3, pz + 3);
                bool went = await WaitFor(() => _authority.InsideCount(mine.Id) >= 1, 60);
                int stone0 = store.Count(team, "item.stone");
                int produced0 = produced;
                _authority.DebugMineAdvance(mine.Id, 1000);
                // 0.45: the spare worker is sent as the mine's carrier. Left to the board he may take a free slot in one of
                // the other two mines of this step instead (seen after the step "mine": the load stayed in the mine).
                await WaitFor(() => produced > produced0, 10);
                var spare = fresh.Where(id => _authority.Units.Get(id) is { } su && !(su.Order == UnitOrder.Work && su.Target == mine.Id)).Take(1).ToList();
                int sent = spare.Count > 0 ? _authority.SendPorter(NetConst.HostNetId, mine.Id, spare) : 0;
                bool delivered = await WaitFor(() => produced > produced0 && store.Count(team, "item.stone") > stone0, 60);
                // Nobody of them ever stood inside the rock fill.
                bool noneInFill = _authority.Units.All.Where(u => fresh.Contains(u.Id) && u.Activity != UnitActivity.Inside)
                    .All(u => !MineBodyRules.BoxesOf(mine, def, Fill38).Any(b => b.Contains(u.X, u.Z)));
                if (!delivered)
                    GD.Print("[auto] mine38 carriers: " + string.Join("; ", _authority.Units.All.Where(u => u.Team == team && (u.Porter != 0 || u.PorterAt != 0 || fresh.Contains(u.Id)))
                        .Select(u => Invariant($"#{u.Id}{(fresh.Contains(u.Id) ? "*" : "")} porter {u.Porter} at {u.PorterAt} {u.Order}->{u.Target} {u.Activity} carry {u.CarryCount} d {mine.GetFootprint().DistanceTo(u.X, u.Z):0}"))));
                GD.Print($"[auto] mine38: workers go in {went} ({_authority.InsideCount(mine.Id)} inside), produced {produced - produced0}, carrier sent {sent}, stone {stone0} -> {store.Count(team, "item.stone")} (storehouse #{lager?.Id.ToString() ?? "-"}), none stands in the rock fill {noneInFill} ok={went && sent == 1 && delivered && noneInFill}");
            }
        }
        catch (Exception e)
        {
            GD.Print($"[auto] mine38: exception {e.GetType().Name}: {e.Message} ok=False");
        }
        finally
        {
            _authority.MineProduced -= OnProduced;
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            menu.PointerOverride = null;
            p.AimOverride = null;
            if (menu.IsOpen) menu.Close();
            window.Size = size0;
            _world.TeleportPlayer(hx0, hz0);
            rig.SnapToTarget();
        }
    }
    /// <summary>
    /// 0.38 multiplayer step (role "a", key "mine38"): Anna walks to a rock wall and places a mine; a worker spawned beside its
    /// body is ordered into it (the authority's path search must keep it out: never inside the footprint or the rock fill),
    /// and her hero walks into it with WASD and by click (the client's obstacles). Prints "[mp] mine38: … ok=…".
    /// </summary>
    async Task MpMine38()
    {
        var p = _world.Player;
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        var def = BuildingDatabase.Get(MineRules.Mine);
        var menu = _hud.Build;
        string result = "no mine";
        bool ok = false;
        try
        {
            foreach (var cost in def.Cost)
                if (store.Count(team, cost.Item) < cost.Amount)
                {
                    _session.Actions.Send(new DebugGrantCommand(cost.Item, cost.Amount - store.Count(team, cost.Item)));
                    await WaitFor(() => !InGame || store.Count(team, cost.Item) >= cost.Amount, 5);
                }
            if (!InGame) return;
            var wall = await MpWalkToWallSpot((x, z, r) => menu.CheckPlacement(def, x, z, r, true, null));
            if (!InGame) return;
            if (wall is not { } sp)
            {
                result = "no reachable mine spot at a rock wall";
                return;
            }
            menu.Open();
            menu.Select(def.Id);
            await Frames(2);
            MenuRotation(sp.Rotation);
            string problem = menu.PlaceAt(sp.X, sp.Z);
            Building Found() => _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == sp.X && b.Z == sp.Z);
            await WaitFor(() => !InGame || Found() != null, 5);
            menu.SetMode(Gnomeworks.UI.BuildMenu.Mode.None);
            menu.Close();
            var mine = Found();
            if (mine == null)
            {
                result = $"mine not placed: {problem}";
                return;
            }
            bool set = await WaitFor(() => !InGame || MineModels.Fitted(_world.Buildings.NodeOf(mine.Id)), 5);
            if (MineWalkSetup(mine, def) is not { } w)
            {
                result = $"mine #{mine.Id}: no walkable start beside its body";
                return;
            }
            Func<double, double, float> G = (x, z) => p.GroundAt(x, z);
            int fills = MineBodyRules.BoxesOf(mine, def, Fill38).Count;
            // A worker beside the body, ordered into it: the authority's path keeps it out.
            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnWorkersCommand(1, w.Start.X, w.Start.Z));
            await WaitFor(() => !InGame || _session.Units.All.Any(u => !known.Contains(u.Id) && u.Team == team), 10);
            var worker = _session.Units.All.FirstOrDefault(u => !known.Contains(u.Id) && u.Team == team);
            double workerDeep = 0;
            (double X, double Z) deepAt = default;
            double Deep(double x, double z)
            {
                double best = 0;
                foreach (var box in MineBodyRules.BoxesOf(mine, def, Fill38).Append(mine.GetFootprint(def)))
                    if (box.Contains(x, z)) best = Math.Max(best, Math.Min(Math.Min(x - box.X0, box.X1 - x), Math.Min(z - box.Z0, box.Z1 - z)));
                return best;
            }
            if (worker != null)
            {
                _session.Actions.Send(new UnitOrderCommand(new List<long> { worker.Id }, UnitOrder.Move, w.Target.X, w.Target.Z));
                ulong until = SimMsec() + 12000;
                while (InGame && SimMsec() < until)
                {
                    await Frames(1);
                    if (_session.Units.Get(worker.Id) is { } u && Deep(u.X, u.Z) > workerDeep)
                    {
                        workerDeep = Deep(u.X, u.Z);
                        deepAt = (u.X, u.Z);
                    }
                }
            }
            var wu = worker == null ? null : _session.Units.Get(worker.Id);
            // The hero walks into it (WASD, then a click into it).
            var (heroDeep, hx, hz) = await MineWalkInto(mine, def, w.Start.X, w.Start.Z, w.Target.X, w.Target.Z, 2.5, teleport: false);
            ok = set && worker != null && workerDeep < 0.2 && heroDeep < 0.15;
            if (!ok)
            {
                var mf = mine.GetFootprint(def);
                GD.Print(Invariant($"[mp] mine38 detail: footprint {mf.X0},{mf.Z0}..{mf.X1},{mf.Z1}, fill {string.Join(" ", MineBodyRules.BoxesOf(mine, def, Fill38).Select(b => $"{b.X0:0.0},{b.Z0:0.0}..{b.X1:0.0},{b.Z1:0.0}"))}, start {w.Start.X:0.0},{w.Start.Z:0.0} target {w.Target.X:0.0},{w.Target.Z:0.0}, worker deepest at {deepAt.X:0.00},{deepAt.Z:0.00}"));
            }
            result = Invariant($"mine #{mine.Id} at {mine.X},{mine.Z} turn {mine.Rotation} ({fills} fill boxes, exterior {set}): worker #{worker?.Id.ToString() ?? "-"} ordered into the {(fills > 0 ? "rock fill" : "footprint")} got {workerDeep:0.00} m in (stopped at {wu?.X:0.0},{wu?.Z:0.0}); hero {heroDeep:0.00} m in (stopped at {hx:0.0},{hz:0.0})");
        }
        finally
        {
            if (_hud?.Build != null) _hud.Build.PointerOverride = null;
            if (InGame) GD.Print($"[mp] mine38: {result} ok={ok}");
        }
    }
}
