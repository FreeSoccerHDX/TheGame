using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;
using static System.FormattableString;

namespace Gnomeworks;

// 0.40 (agent H): how the hero moves. Tour steps "heropath40" (long ways, starts beside walls, gates, closed rings),
// "herostand40" (he walks out of what he builds), "chase40" (blows on a fleeing enemy), "walljump40" (jumping off walls).
// The cave mouths and the multiplayer step are in TourHeroMove40B.cs.
public partial class Main
{
    /// <summary>What a walk looked like: time, way, quarter seconds without progress, the longest step of one frame.</summary>
    sealed class Walk40
    {
        public double Seconds, Walked, MaxStep;
        public int Stuck;
        public override string ToString() => Invariant($"{Seconds:0.0} s, {Walked:0.0} m, {Stuck} quarter seconds without progress, longest step {MaxStep:0.00} m");
    }

    /// <summary>Watches the hero until <paramref name="done"/> or the time is over.</summary>
    async Task<Walk40> Watch40(Func<bool> done, double timeout)
    {
        var p = _world.Player;
        var w = new Walk40();
        double t0 = TestClock, x = p.WorldX, z = p.WorldZ, qx = x, qz = z, qt = t0;
        bool first = true;
        double frame0 = GetProcessDeltaTime();
        while (InGame && !done() && TestClock - t0 < timeout)
        {
            double before = TestClock;
            await Frames(1);
            // The hero moves by the frame's own delta (PlayerCharacter._Process), not by the test clock: on a client that
            // clock follows the server's reports in steps, so one long frame can pass while it stands still (0.44 full
            // run). The step may use the longer of both; process_frame comes before _Process, so the hero's last move
            // used the previous frame's delta.
            double frame = GetProcessDeltaTime();
            double step = Dist(p.WorldX, p.WorldZ, x, z), dt = Math.Max(1e-3, Math.Max(TestClock - before, Math.Max(frame, frame0)));
            frame0 = frame;
            // A long frame makes a long step: only what is more than running speed allows counts.
            w.MaxStep = Math.Max(w.MaxStep, step - Math.Max(0, dt - 1 / 30.0) * PlayerCharacter.RunSpeed);
            w.Walked += step;
            (x, z) = (p.WorldX, p.WorldZ);
            if (TestClock - qt < 0.25) continue;
            if (p.HasTarget && !first && Dist(x, z, qx, qz) < 0.25) w.Stuck++;
            first = false;
            (qx, qz, qt) = (x, z, TestClock);
        }
        w.Seconds = TestClock - t0;
        return w;
    }

    /// <summary>Adds a building (finished, or a site) straight to the store (tests).</summary>
    Building Put40(string def, int x, int z, int rotation, List<long> placed, float? construction = null)
    {
        var b = _session.Buildings.Add(new Building { Def = def, X = x, Z = z, Rotation = rotation, Team = VillageRules.DefaultTeam, Owner = "test", Construction = construction });
        placed.Add(b.Id);
        return b;
    }

    /// <summary>Clear, open ground for a step: the cell in its middle, where the hero stands now. Null = none.</summary>
    async Task<(int X, int Z)?> Field40(int half)
    {
        var p = _world.Player;
        var area = OpenGround(BuildingDatabase.Get(VillageRules.Storehouse), p.WorldX, p.WorldZ, half, 260, noUnits: true);
        if (area is not { } a) return null;
        int ox = (int)Math.Floor(a.X), oz = (int)Math.Floor(a.Z);
        var clear = new List<(int, int)>();
        for (int z = oz - half - 3; z <= oz + half + 3; z++)
        for (int x = ox - half - 3; x <= ox + half + 3; x++)
            clear.Add((x, z));
        _authority.DebugClearNodes(clear);
        _world.TeleportPlayer(ox + 0.5, oz + 0.5);
        _world.Rig.RotateTo(0f);
        _world.Rig.ZoomTo(22f, 55f);
        _world.Rig.SnapToTarget();
        await Wait(0.5);
        return (ox, oz);
    }

    void Clean40(List<long> placed, double x, double z)
    {
        Input.ActionRelease("move_right");
        Input.ActionRelease("move_forward");
        _hud.Build.PointerOverride = null;
        _hud.Build.SetMode(BuildMenu.Mode.None);
        _hud.Build.Close();
        _world.Player.AimOverride = null;
        _world.Player.StopAttack();
        _world.Player.StopUsing();
        _world.Player.ClearTarget();
        CancelAutoBuild();
        StopHeroBuild();
        foreach (long id in placed) _session.Buildings.Remove(id);
        _world.TeleportPlayer(x, z);
    }

    /// <summary>1) Path finding.</summary>
    async Task TourHeroPath40(string dir)
    {
        var p = _world?.Player;
        var gen = _world?.Generator;
        if (p == null || _authority == null)
        {
            GD.Print("[auto] heropath40: setup ok=False");
            return;
        }
        double hx = p.WorldX, hz = p.WorldZ;
        var placed = new List<long>();
        try
        {
            if (await Field40(12) is not { } o)
            {
                GD.Print("[auto] heropath40: no open ground ok=False");
                return;
            }
            // 1) From right beside a palisade of 22 m to its other side: round the end.
            for (int x = o.X - 11; x <= o.X + 10; x++) Put40(DefenseRules.Palisade, x, o.Z, 0, placed);
            await Wait(0.3);
            double wallFace = _session.Buildings.Get(placed[0]).GetFootprint().Z1;
            _world.TeleportPlayer(o.X + 0.5, wallFace + PlayerCharacter.Radius + 0.02);
            await Frames(3);
            p.WalkTo(o.X + 0.5, o.Z - 3.5);
            var w = await Watch40(() => !p.HasTarget, 25);
            double miss = Dist(p.WorldX, p.WorldZ, o.X + 0.5, o.Z - 3.5);
            GD.Print(Invariant($"[auto] heropath40: start at the palisade, target behind it: {w}, {miss:0.0} m from the target ok={miss < 0.5 && w.Stuck <= 1}"));

            // 2) A gate in the middle: straight through.
            var gateFoot = Footprint.Of(BuildingDatabase.Get(DefenseRules.Gate), o.X - 1, o.Z, 0);
            foreach (long id in placed.Where(id => _session.Buildings.Get(id)?.GetFootprint().Overlaps(gateFoot) == true).ToList())
            {
                _session.Buildings.Remove(id);
                placed.Remove(id);
            }
            Put40(DefenseRules.Gate, o.X - 1, o.Z, 0, placed);
            await Wait(0.3);
            double gx = gateFoot.CenterX + 3;
            p.WalkTo(gx, o.Z + 4.5);
            w = await Watch40(() => !p.HasTarget, 25);
            miss = Dist(p.WorldX, p.WorldZ, gx, o.Z + 4.5);
            GD.Print(Invariant($"[auto] heropath40: through the gate: {w}, {miss:0.0} m from the target ok={miss < 0.5 && w.Stuck <= 1 && w.Walked < 14}"));
            foreach (long id in placed) _session.Buildings.Remove(id);
            placed.Clear();

            // 3) From a house wall to the other side of the house.
            var house = Put40(VillageRules.House, o.X - 2, o.Z - 2, 0, placed);
            var hf = house.GetFootprint();
            await Wait(0.3);
            _world.TeleportPlayer(hf.X0 - PlayerCharacter.Radius - 0.02, hf.CenterZ);
            await Frames(3);
            p.WalkTo(hf.X1 + 2, hf.CenterZ);
            w = await Watch40(() => !p.HasTarget, 20);
            miss = Dist(p.WorldX, p.WorldZ, hf.X1 + 2, hf.CenterZ);
            GD.Print(Invariant($"[auto] heropath40: from a house wall to its other side: {w}, {miss:0.0} m from the target ok={miss < 0.5 && w.Stuck <= 1}"));
            _session.Buildings.Remove(house.Id);

            // 3b) From right beside a mine at a real rock wall to its other side: round its front.
            var mineDef = BuildingDatabase.Get(MineRules.Mine);
            if (MineWallSpot(o.X, o.Z, 420, (x, z, r) => MineCheckNoReach(mineDef, x, z, r)) is { } ms)
            {
                var mf = Put40(MineRules.Mine, ms.X, ms.Z, ms.Rotation, placed).GetFootprint();
                var (fx, fz) = MineRules.Front(ms.Rotation);
                double halfSide = (fx != 0 ? mf.D : mf.W) * 0.5, halfFront = (fx != 0 ? mf.W : mf.D) * 0.5 - 0.6;
                (double X, double Z) Beside(double side) => (mf.CenterX + fx * halfFront - fz * side, mf.CenterZ + fz * halfFront + fx * side);
                var from = Beside(halfSide + PlayerCharacter.Radius + 0.02);
                var to = Beside(-halfSide - 1.2);
                _world.TeleportPlayer(from.X, from.Z);
                await Wait(1); // the ground there is loaded
                _world.TeleportPlayer(from.X, from.Z);
                await Frames(3);
                p.WalkTo(to.X, to.Z);
                w = await Watch40(() => !p.HasTarget, 20);
                miss = Dist(p.WorldX, p.WorldZ, to.X, to.Z);
                GD.Print(Invariant($"[auto] heropath40: from a mine's side to its other side: {p.LastPathStatus}, {w}, {miss:0.0} m from the target ok={miss < 0.5 && w.Stuck <= 1}"));
                foreach (long id in placed) _session.Buildings.Remove(id);
                placed.Clear();
            }
            else GD.Print("[auto] heropath40: no rock wall for a mine near by ok=False");

            // 4) A target in a closed ring: he stops at the nearest point outside.
            for (int k = -5; k <= 5; k++)
            {
                Put40(DefenseRules.Palisade, o.X + k, o.Z - 5, 0, placed);
                Put40(DefenseRules.Palisade, o.X + k, o.Z + 5, 0, placed);
                if (Math.Abs(k) == 5) continue;
                Put40(DefenseRules.Palisade, o.X - 5, o.Z + k, 1, placed);
                Put40(DefenseRules.Palisade, o.X + 5, o.Z + k, 1, placed);
            }
            await Wait(0.3);
            _world.TeleportPlayer(o.X + 11.5, o.Z + 0.5);
            await Frames(3);
            p.WalkTo(o.X + 0.5, o.Z + 0.5);
            w = await Watch40(() => !p.HasTarget, 25);
            double d = Dist(p.WorldX, p.WorldZ, o.X + 0.5, o.Z + 0.5);
            await Shot(dir, "heropath40_ring");
            GD.Print(Invariant($"[auto] heropath40: target in a closed ring: {p.LastPathStatus}, {w}, stops {d:0.0} m from it, still walking {p.HasTarget} ok={!p.HasTarget && d < 8 && d > 4.5 && w.Stuck <= 1}"));
            foreach (long id in placed) _session.Buildings.Remove(id);
            placed.Clear();

            // 5) Long ways over the real land: every reachable target gets a way round everything, in short slices.
            double sx = o.X + 0.5, sz = o.Z + 0.5, worst = 0, slowest = 0, farthest = 0;
            int found = 0, asked = 0, most = 0;
            double slice = 0;
            bool prompt = true;
            (double X, double Z) slow = default;
            (double X, double Z, double L) go = default;
            (double X, double Z, double T) longest = default;
            foreach (double r in new[] { 60.0, 130.0, 240.0 })
            for (int i = 0; i < 8; i++)
            {
                double a = i * Math.PI / 4 + 0.2, x = sx + Math.Cos(a) * r, z = sz + Math.Sin(a) * r;
                if (!gen.InBounds(x, z) || gen.Height(x, z) < 1) continue;
                _world.TeleportPlayer(sx, sz);
                await Frames(1);
                double t0 = TestClock;
                ulong frame0 = Engine.GetProcessFrames();
                p.ResetPathSlice();
                p.WalkTo(x, z);
                await WaitFor(() => p.PathPoints.Count > 0 || !p.HasTarget, 10);
                double wait = TestClock - t0;
                // The search gets a few ms per frame: with long frames 2 s are only a handful of slices, so 60 frames count too.
                prompt &= wait < 2 || Engine.GetProcessFrames() - frame0 <= 60;
                await WaitFor(() => !p.PathSearching, 20); // a long search goes on while he already walks
                double ended = TestClock - t0;
                if (ended > longest.T) longest = (x, z, ended);
                bool ok = p.LastPathStatus == NavStatus.Found;
                double len = 0, lx = sx, lz = sz;
                foreach (var q in p.PathPoints)
                {
                    len += Dist(lx, lz, q.X, q.Z);
                    (lx, lz) = (q.X, q.Z);
                }
                GD.Print(Invariant($"[auto] heropath40 way: {r:0} m direction {i}: {p.LastPathStatus}, {len:0} m, {p.PathPoints.Count} points, {p.LastPathExpanded} states, {p.LastPathMs:0.0} ms, slice at most {p.MaxPathSliceMs:0.0} ms, he sets off after {wait:0.00} s, search over after {ended:0.00} s"));
                asked++;
                if (ok) found++;
                worst = Math.Max(worst, p.LastPathMs);
                slowest = Math.Max(slowest, wait);
                if (p.MaxPathSliceMs > slice) (slice, slow) = (p.MaxPathSliceMs, (x, z));
                most = Math.Max(most, p.LastPathExpanded);
                if (ok) farthest = Math.Max(farthest, r);
                if (ok && r == 130 && len > go.L && len < 220) go = (x, z, len);
                p.ClearTarget();
            }
            // A slice can include time the process waited for a core: the dearest way again, its cheapest run counts.
            for (int again = 0; again < 4 && slice >= 60; again++)
            {
                _world.TeleportPlayer(sx, sz);
                await Frames(1);
                p.ResetPathSlice();
                p.WalkTo(slow.X, slow.Z);
                await WaitFor(() => p.PathPoints.Count > 0 || !p.HasTarget, 10);
                await WaitFor(() => !p.PathSearching, 20);
                slice = Math.Min(slice, p.MaxPathSliceMs);
                p.ClearTarget();
            }
            GD.Print(Invariant($"[auto] heropath40: long ways: {found} of {asked} found (the others: water or cliffs), up to {farthest:0} m, worst {worst:0} ms in all ({most} states), slice {slice:0.0} ms, he sets off after at most {slowest:0.00} s ok={found > 0 && farthest > 100 && prompt && slice < 60}"));
            if (go.L > 0)
            {
                _world.TeleportPlayer(sx, sz);
                await Frames(3);
                p.WalkTo(go.X, go.Z);
                w = await Watch40(() => !p.HasTarget, 90);
                miss = Dist(p.WorldX, p.WorldZ, go.X, go.Z);
                GD.Print(Invariant($"[auto] heropath40: walked the 130 m target ({go.L:0} m): {w}, {miss:0.0} m from the target ok={miss < 1 && w.Stuck <= 2}"));
            }
            // 6) The target with the longest search (often a hill without a way up): he sets off at once and ends near it.
            _world.TeleportPlayer(sx, sz);
            await Frames(3);
            int offs = p.SetOffs;
            p.WalkTo(longest.X, longest.Z);
            w = await Watch40(() => !p.HasTarget, 120);
            miss = Dist(p.WorldX, p.WorldZ, longest.X, longest.Z);
            GD.Print(Invariant($"[auto] heropath40: the target with the longest search ({longest.T:0.0} s): {p.LastPathStatus}, set off early {p.SetOffs - offs}, {w}, {miss:0.0} m from the target, still walking {p.HasTarget} ok={!p.HasTarget && w.Stuck <= 6 && (p.LastPathStatus == NavStatus.Partial || miss < 1)}"));
        }
        catch (Exception e)
        {
            GD.Print($"[auto] heropath40: failed {e} ok=False");
        }
        finally
        {
            Clean40(placed, hx, hz);
        }
    }

    /// <summary>2) The hero stands beside what he builds.</summary>
    async Task TourHeroStand40(string dir)
    {
        var p = _world?.Player;
        var menu = _hud?.Build;
        if (p == null || _authority == null || menu == null)
        {
            GD.Print("[auto] herostand40: setup ok=False");
            return;
        }
        double hx = p.WorldX, hz = p.WorldZ;
        var placed = new List<long>();
        const int team = VillageRules.DefaultTeam;
        var jobs0 = _session.Village.JobsOf(team) is { } j0 ? new Dictionary<string, int>(j0) : null;
        // 0.49: as in the game every building is a site, placed at once around the hero; he steps out to build it. Finished at once
        // (the test modes) it is refused under him ("Im Weg: ein Held").
        var sites0 = _authority.ConstructionSites;
        _authority.ConstructionSites = _ => true;
        try
        {
            _authority.SetJobPriorities(team, new Dictionary<string, int>(jobs0 ?? new Dictionary<string, int>()) { ["build"] = 0 });
            if (await Field40(12) is not { } o)
            {
                GD.Print("[auto] herostand40: no open ground ok=False");
                return;
            }
            foreach (var item in new[] { "item.wood", "item.stone", "item.planks" })
            {
                _authority.VillageDeposit(team, item, 150);
                _session.Inventory.Add(item, 20);
            }
            // 1) Buildings placed right where he stands (the plot's middle, near its edge); he builds them himself.
            int nr = 0;
            foreach (var (id, off) in new[] { (VillageRules.House, 0.0), (VillageRules.Storehouse, 1.2), ("building.platform", 0.0), (FoodRules.Field, 0.0) })
            {
                var def = BuildingDatabase.Get(id);
                _world.TeleportPlayer(o.X + 0.5, o.Z + 0.5);
                await Frames(3);
                var (x, z) = Footprint.OriginFor(def, 0, o.X + 0.5 + off, o.Z + 0.5);
                var f = Footprint.Of(def, x, z, 0);
                foreach (var c in def.Cost)
                {
                    _session.Inventory.Add(c.Item, c.Amount);
                    _authority.VillageDeposit(team, c.Item, c.Amount);
                }
                menu.Open();
                menu.Select(id);
                menu.SetRotation(0);
                await Frames(2);
                string problem = menu.PlaceClick(x, z, false);
                Building B() => _session.Buildings.All.FirstOrDefault(b => b.Def == id && b.X == x && b.Z == z);
                double atPlacing = double.NaN, nearest = double.MaxValue;
                var w = await Watch40(() =>
                {
                    if (B() is not { } s) return false;
                    double d = f.DistanceTo(p.WorldX, p.WorldZ);
                    if (double.IsNaN(atPlacing)) atPlacing = d;
                    if (s.Construction is null or > 0) nearest = Math.Min(nearest, d);
                    return s.Construction is null or > 1.5f;
                }, 15);
                menu.SetMode(BuildMenu.Mode.None);
                menu.Close();
                var b = B();
                if (b != null) placed.Add(b.Id);
                if (nr++ == 0) await Shot(dir, "herostand40_house");
                double now = f.DistanceTo(p.WorldX, p.WorldZ);
                bool building = b != null && b.Construction is null or > 0;
                GD.Print(Invariant($"[auto] herostand40: {id} on the hero's spot: click '{problem ?? "ok"}', placed {b != null} with him {atPlacing:0.00} m outside, works {building} from {(nearest > 99 ? -1 : nearest):0.00} m, {w} ok={b != null && building && nearest > 0.25 && now <= GameAuthority.HeroBuildReach && w.MaxStep < 0.45}"));
                CancelAutoBuild();
                StopHeroBuild();
                p.StopUsing();
                if (b != null) _session.Buildings.Remove(b.Id);
                await Wait(0.2);
            }

            // 2) A palisade line drawn over him has no gap.
            _world.TeleportPlayer(o.X + 0.5, o.Z + 0.5);
            await Frames(3);
            menu.Open();
            menu.Select(DefenseRules.Palisade);
            await Frames(2);
            menu.BeginWallLine(o.X - 4, o.Z);
            menu.EndWallLine(o.X + 4, o.Z);
            List<Building> Line() => _session.Buildings.All.Where(b => b.Def == DefenseRules.Palisade && b.Z == o.Z && Math.Abs(b.X - o.X) <= 4).ToList();
            double Beside() => Line().Select(b => b.GetFootprint().DistanceTo(p.WorldX, p.WorldZ)).DefaultIfEmpty(0).Min();
            var lw = await Watch40(() => Beside() > 0.28, 6); // he steps out of the sites to build them
            double from = Beside();
            await Wait(0.3);
            placed.AddRange(Line().Select(b => b.Id));
            await Shot(dir, "herostand40_line");
            GD.Print(Invariant($"[auto] herostand40: palisade line over him: {Line().Count} of 9 segments, he was {from:0.00} m beside it, {lw} ok={Line().Count == 9 && from > 0.28 && lw.MaxStep < 0.45}"));
            menu.SetMode(BuildMenu.Mode.None);
            menu.Close();
            CancelAutoBuild();
            StopHeroBuild();
            p.StopUsing();
            foreach (long id in placed) _session.Buildings.Remove(id);
            placed.Clear();

            // 3) A house that appears around him (another player's placement): he walks out, he is not thrown out.
            _world.TeleportPlayer(o.X + 0.5, o.Z + 0.5);
            await Wait(0.2);
            var (bx, bz) = Footprint.OriginFor(BuildingDatabase.Get(VillageRules.House), 0, o.X + 0.5, o.Z + 0.5);
            var house = Put40(VillageRules.House, bx, bz, 0, placed);
            var hf = house.GetFootprint();
            var hw = await Watch40(() => hf.DistanceTo(p.WorldX, p.WorldZ) >= 0.29 && !p.HasTarget, 5);
            double outside = hf.DistanceTo(p.WorldX, p.WorldZ);
            // ... and its walls hold him out again
            p.SetMoveTarget(hf.CenterX, hf.CenterZ);
            await Watch40(() => !p.HasTarget, 3);
            p.ClearTarget();
            double blocked = hf.DistanceTo(p.WorldX, p.WorldZ);
            GD.Print(Invariant($"[auto] herostand40: a house appears around him: {outside:0.00} m outside, {hw}, then it blocks him at {blocked:0.00} m ok={outside >= 0.29 && hw.MaxStep < 0.45 && blocked >= 0.25}"));

            // 4) He stands in a field site and shall build it: from beside it.
            var field = Put40(FoodRules.Field, o.X + 5, o.Z + 4, 0, placed, construction: 0f);
            var ff = field.GetFootprint();
            _world.TeleportPlayer(ff.CenterX, ff.CenterZ);
            await Wait(0.2);
            bool use = p.StartUsing(field);
            double closest = double.MaxValue;
            float? Work() => _session.Buildings.Get(field.Id)?.Construction;
            var fw = await Watch40(() =>
            {
                if (Work() is null or > 0) closest = Math.Min(closest, ff.DistanceTo(p.WorldX, p.WorldZ));
                return Work() is null or > 1.5f;
            }, 12);
            GD.Print(Invariant($"[auto] herostand40: field site he stands in: started {use}, work {Work() ?? -1:0.0}, from {(closest > 99 ? -1 : closest):0.00} m outside, {fw} ok={use && closest > 0.25 && closest < 99 && fw.MaxStep < 0.45}"));
        }
        catch (Exception e)
        {
            GD.Print($"[auto] herostand40: failed {e} ok=False");
        }
        finally
        {
            _authority.ConstructionSites = sites0;
            _authority.SetJobPriorities(team, jobs0 ?? new Dictionary<string, int>());
            Clean40(placed, hx, hz);
        }
    }

    /// <summary>4) Blows on an enemy that runs away: the hero and a soldier.</summary>
    async Task TourChase40(string dir)
    {
        var p = _world?.Player;
        if (p == null || _authority == null)
        {
            GD.Print("[auto] chase40: setup ok=False");
            return;
        }
        double hx = p.WorldX, hz = p.WorldZ;
        var mode0 = _authority.EnemyMode;
        var me = NetConst.HostNetId;
        var troops = new List<long>();
        try
        {
            _authority.ClearEnemies();
            _authority.EnemyMode = EnemyMode.Peaceful; // enemies run from everybody near them
            if (await Field40(12) is not { } o)
            {
                GD.Print("[auto] chase40: no open ground ok=False");
                return;
            }
            TourEquipClub();
            Unit Spawn(Action send)
            {
                var known = _session.Units.All.Select(u => u.Id).ToHashSet();
                send();
                return _session.Units.All.First(u => !known.Contains(u.Id));
            }
            foreach (string kind in new[] { CombatRules.Wolf, CombatRules.Bandit })
            {
                _world.TeleportPlayer(o.X + 0.5, o.Z + 0.5);
                var e = Spawn(() => _authority.Handle(me, new DebugSpawnEnemyCommand(kind, o.X + 5.5, o.Z + 0.5, 1)));
                float max = CombatRules.MaxHealth(e), last = e.Damage;
                int hits0 = p.HitsSent, hurts = 0, restarts = 0;
                await Wait(0.6); // it starts running
                double ran = 0, lx = e.X, lz = e.Z;
                bool started = p.StartAttack(e.Id);
                var w = await Watch40(() =>
                {
                    ran += Dist(e.X, e.Z, lx, lz);
                    (lx, lz) = (e.X, e.Z);
                    if (e.Damage > last) hurts++;
                    last = e.Damage;
                    bool gone = _session.Units.Get(e.Id) == null;
                    if (!gone && !p.IsAttacking)
                    {
                        restarts++;
                        p.StartAttack(e.Id);
                    }
                    return gone;
                }, 30);
                bool dead = _session.Units.Get(e.Id) == null;
                GD.Print(Invariant($"[auto] chase40: {kind} runs away (speed {EnemyDatabase.Get(kind).Speed * UnitRules.Speed:0.0} m/s, hero {PlayerCharacter.WalkSpeed:0.0}): started {started}, hits sent {p.HitsSent - hits0}, landed {hurts}, health {(dead ? 0 : CombatRules.Health(e)):0}/{max:0}, it ran {ran:0} m, dead {dead}, hero {w}, restarts {restarts} ok={started && dead && ran > 3 && p.HitsSent - hits0 <= hurts + 2 && restarts == 0}"));
                p.StopAttack();
                _authority.ClearEnemies();
            }

            // A soldier does it as well.
            _world.TeleportPlayer(o.X - 11.5, o.Z - 11.5);
            {
                const string prey = "skeleton"; // slower than the soldier
                var s = Spawn(() => _authority.Handle(me, new DebugTroopsCommand("spawn", MilitaryRules.Warrior, o.X + 0.5, o.Z + 0.5, 1)));
                troops.Add(s.Id);
                var e = Spawn(() => _authority.Handle(me, new DebugSpawnEnemyCommand(prey, o.X + 3.5, o.Z + 0.5, 1)));
                float max = CombatRules.MaxHealth(e), last = 0;
                int hurts = 0;
                int ordered = _authority.OrderUnits(me, new UnitOrderCommand(new List<long> { s.Id }, UnitOrder.Attack, e.X, e.Z, null, e.Id));
                double ran = 0, lx = e.X, lz = e.Z;
                var w = await Watch40(() =>
                {
                    // Enemies run from workers and heroes, not from soldiers: the test makes it run from the hero's side.
                    ran += Dist(e.X, e.Z, lx, lz);
                    (lx, lz) = (e.X, e.Z);
                    if (e.Damage > last) hurts++;
                    last = e.Damage;
                    var v = e.X - s.X;
                    var q = e.Z - s.Z;
                    double l = Math.Max(0.1, Math.Sqrt(v * v + q * q));
                    _world.TeleportPlayer(e.X - v / l * 4, e.Z - q / l * 4 + 1.5);
                    return _session.Units.Get(e.Id) == null;
                }, 20);
                GD.Print(Invariant($"[auto] chase40: Krieger after a fleeing {prey} (speed {MilitaryRules.Get(MilitaryRules.Warrior).Speed:0.00} against {EnemyDatabase.Get(prey).Speed:0.00}): ordered {ordered}, blows landed {hurts} of {max:0} health in {w.Seconds:0.0} s, it ran {ran:0} m ok={ordered == 1 && hurts > 0}"));
                _authority.ClearEnemies();
            }
        }
        catch (Exception e)
        {
            GD.Print($"[auto] chase40: failed {e} ok=False");
        }
        finally
        {
            _authority.ClearEnemies();
            _authority.EnemyMode = mode0;
            foreach (long id in troops) _session.Units.Remove(id);
            Clean40(new List<long>(), hx, hz);
        }
    }

    /// <summary>5) Off a wall walk and a platform: with the movement keys alone blocked at the edge, with a jump over it.</summary>
    async Task TourWallJump40(string dir)
    {
        var p = _world?.Player;
        var gen = _world?.Generator;
        if (p == null || _authority == null)
        {
            GD.Print("[auto] walljump40: setup ok=False");
            return;
        }
        double hx = p.WorldX, hz = p.WorldZ;
        var placed = new List<long>();
        try
        {
            if (await Field40(12) is not { } o)
            {
                GD.Print("[auto] walljump40: no open ground ok=False");
                return;
            }
            // A wall walk along x with stairs; "move_right" goes to +x (the camera looks north).
            for (int x = o.X - 5; x <= o.X; x++) Put40(DefenseRules.StoneWall, x, o.Z, 0, placed);
            Put40("building.stairs", o.X - 3, o.Z + 1, 0, placed);
            await Wait(0.5);
            async Task Up()
            {
                _world.TeleportPlayer(o.X - 2.5, o.Z + 5.5);
                await Wait(0.2);
                p.WalkTo(o.X - 0.5, o.Z + 0.5, 1);
                await WaitFor(() => !p.HasTarget, 15);
            }
            await Up();
            float ground = gen.Height(o.X + 1.5, o.Z + 0.5);
            float deck = p.Elevation;
            bool up = deck > ground + 2f && p.OnStructure;
            float health = _session.Vitals?.Health ?? 0;
            double edge = o.X + 1;

            // Without a jump: the edge holds him.
            Input.ActionPress("move_right");
            await Wait(1.2);
            bool held = p.OnStructure && p.WorldX < edge + 0.25; // (the deck reaches 0.2 m beyond the wall)
            double heldX = p.WorldX;
            // With a jump: over it, down to the ground, steadily.
            float top = 0f, lastY = p.Elevation, jerk = 0f;
            p.Jump();
            bool shot = false;
            var w = await Watch40(() =>
            {
                top = Math.Max(top, p.Elevation - deck);
                if (p.Elevation < lastY) jerk = Math.Max(jerk, lastY - p.Elevation);
                lastY = p.Elevation;
                return !p.Airborne && !p.OnStructure;
            }, 4);
            Input.ActionRelease("move_right");
            await Wait(0.3);
            bool down = !p.OnStructure && p.Level == 0 && p.WorldX > edge && Math.Abs(p.Elevation - p.GroundAt(p.WorldX, p.WorldZ)) < 0.1;
            float after = _session.Vitals?.Health ?? 0;
            GD.Print(Invariant($"[auto] walljump40: wall walk {deck - ground:0.0} m high: up {up}, edge holds him without a jump {held} (x {heldX - edge:0.00}), with a jump {top:0.00} m up and over: down {down} {p.WorldX - edge:0.0} m beside it, biggest drop in a frame {jerk:0.00} m, health {health:0.0} -> {after:0.0}, {w} ok={up && held && down && top > 0.5f && jerk < 0.8f && after >= health - 0.2f}"));

            // A right click still takes the stairs.
            await Up();
            p.WalkTo(o.X + 4.5, o.Z + 0.5);
            bool airborne = false;
            double side = p.WorldZ;
            w = await Watch40(() =>
            {
                airborne |= p.Airborne;
                side = Math.Max(side, p.WorldZ);
                return !p.HasTarget;
            }, 20);
            double miss = Dist(p.WorldX, p.WorldZ, o.X + 4.5, o.Z + 0.5);
            if (miss > 0.5) GD.Print(Invariant($"[auto] walljump40 stuck at ({p.WorldX - o.X:0.00}, {p.WorldZ - o.Z:0.00}) height {p.Elevation - ground:0.00} on {p.OnStructure} level {p.Level}"));
            GD.Print(Invariant($"[auto] walljump40: a click beside the wall: down the stairs ({side - o.Z:0.0} m to the side), jumped {airborne}, {miss:0.0} m from the target, {p.LastPathStatus}, {w} ok={miss < 0.5 && side > o.Z + 2 && !airborne}"));

            // From the wall onto a platform 1 m away, and down from it.
            await Up();
            var pb = _session.Buildings.Add(new Building { Def = "building.platform", X = o.X + 2, Z = o.Z - 1, Level = 1, Team = VillageRules.DefaultTeam, Owner = "test" });
            placed.Add(pb.Id);
            var pf = pb.GetFootprint();
            await Wait(0.3);
            Input.ActionPress("move_right");
            await Wait(0.8);
            p.Jump();
            await WaitFor(() =>
            {
                if (!shot && p.Airborne && p.WorldX > edge + 0.2)
                {
                    shot = true;
                    _ = Shot(dir, "walljump40_jump");
                }
                return !p.Airborne;
            }, 4);
            bool across = p.OnStructure && pf.DistanceTo(p.WorldX, p.WorldZ) < 0.1;
            string where = Invariant($"x {p.WorldX - edge:0.0} from the edge, height {p.Elevation - ground:0.0}");
            await Wait(1.2);
            bool held2 = p.OnStructure;
            p.Jump();
            await WaitFor(() => !p.Airborne && !p.OnStructure, 4);
            Input.ActionRelease("move_right");
            await Wait(0.3);
            bool down2 = !p.OnStructure && p.WorldX > pf.X1 - 0.1 && Math.Abs(p.Elevation - p.GroundAt(p.WorldX, p.WorldZ)) < 0.1;
            GD.Print(Invariant($"[auto] walljump40: from the wall to a platform 1 m away: lands on it {across} ({where}), its edge holds {held2}, jumps down from it {down2} ok={across && held2 && down2}"));
        }
        catch (Exception e)
        {
            GD.Print($"[auto] walljump40: failed {e} ok=False");
        }
        finally
        {
            Clean40(placed, hx, hz);
        }
    }
}
