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

// 0.40 (agent H): tour step "caveclick40" (cave mouths are hovered and clicked like buildings) and the multiplayer step
// "heromove40" (ways, standing beside the plot, blows on a fleeing wolf, jumping off a wall; server authoritative).
public partial class Main
{
    /// <summary>
    /// Tour step: hover (highlight, text, cursor) at three UI scales, a click on the edge of the mouth: the hero walks there and
    /// goes in; a movement key or a right click on the way cancels it, walking past does not go in.
    /// </summary>
    async Task TourCaveClick40(string dir)
    {
        var p = _world?.Player;
        var caves = _world?.Generator?.Caves;
        if (p == null || caves == null || _authority == null || _caveView == null)
        {
            GD.Print("[auto] caveclick40: setup ok=False");
            return;
        }
        double hx = p.WorldX, hz = p.WorldZ;
        var rig = _world.Rig;
        var mode0 = _authority.EnemyMode;
        try
        {
            _authority.EnemyMode = EnemyMode.Off;
            _authority.ClearEnemies();
            var site = caves.Open.OrderBy(s => Dist(s.EntranceX, s.EntranceZ, hx, hz)).FirstOrDefault();
            if (site == null)
            {
                GD.Print("[auto] caveclick40: no open cave ok=False");
                return;
            }
            var (fx, fz) = site.FrontDir;
            double sx = site.EntranceX + fx * 11, sz = site.EntranceZ + fz * 11;
            async Task Back()
            {
                p.AimOverride = null;
                if (site.Contains(p.WorldX, p.WorldZ))
                {
                    _session.Actions.Send(new DebugCaveCommand(site.Id, "reset"));
                    _session.Actions.Send(new DebugCaveCommand(site.Id, "teleport"));
                    await WaitFor(() => !site.Contains(p.WorldX, p.WorldZ), 5);
                }
                p.ClearTarget();
                _world.TeleportPlayer(sx, sz);
                rig.RotateTo(site.EntranceFacing + Mathf.Pi);
                rig.ZoomTo(17f, 38f);
                rig.SnapToTarget();
                await Wait(0.4);
            }
            await Back();
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            await WaitFor(() => _caveView.MouthPoint(site.Id) != null, 10);
            // A point at the edge of the arch (the old circle around the middle missed it when zoomed in).
            Vector2 Aim(float side, float up)
            {
                var right = new Vector3(Mathf.Cos(site.EntranceFacing), 0f, -Mathf.Sin(site.EntranceFacing));
                return rig.Camera.UnprojectPosition(_caveView.MouthPoint(site.Id).Value + right * side + new Vector3(0f, up, 0f));
            }

            // 1) Hover at several UI scales.
            bool hover = true;
            var notes = new List<string>();
            var window = GetWindow();
            var size0 = window.Size;
            foreach (var (scale, size) in new[] { (1f, size0), (0.8f, size0), (1.25f, size0), (1f, new Vector2I(1280, 720)) })
            {
                window.Size = size;
                await Frames(3);
                UiScale.TestFactor = scale;
                UiScale.Refresh();
                await Frames(3);
                p.AimOverride = Aim(1.6f, 0.4f);
                await Wait(0.4);
                bool lit = _caveView.LitMouth == site.Id && p.HoverPlace == $"cave:{site.Id}";
                string title = p.HoverTitle;
                bool text = lit && title.Contains(site.Name) && p.HoverDetail.Contains("betreten");
                if (scale == 1.25f) await Shot(dir, "caveclick40_hover");
                p.AimOverride = Aim(-9f, 0f);
                await Wait(0.3);
                bool off = p.HoverPlace == null && _caveView.LitMouth < 0;
                hover &= lit && text && off;
                notes.Add($"x{scale:0.00} {size.X}×{size.Y}: lit {lit}, text '{title}', beside it off {off}");
            }
            window.Size = size0;
            UiScale.TestFactor = null;
            UiScale.Refresh();
            await Frames(3);
            GD.Print($"[auto] caveclick40: hover: {string.Join("; ", notes)} ok={hover}");

            // 2) A right click: he walks there and goes in by himself.
            var at = Aim(1.6f, 0.4f);
            Click(at, MouseButton.Right);
            await Frames(2);
            bool walking = p.HasTarget && _caveView.WalkingTo == site.Id;
            var w = await Watch40(() => site.Contains(p.WorldX, p.WorldZ), 15);
            bool inside = site.Contains(p.WorldX, p.WorldZ);
            GD.Print(Invariant($"[auto] caveclick40: click at ({at.X:0}, {at.Y:0}): walks {walking}, inside {inside} after {w.Seconds:0.0} s ok={walking && inside && w.Seconds > 1}"));

            // 3) A movement key cancels, 4) a right click beside the mouth as well - even when he passes close by.
            await Back();
            Click(Aim(1.6f, 0.4f), MouseButton.Right);
            await Wait(0.6);
            Input.ActionPress("move_right");
            await Wait(0.3);
            Input.ActionRelease("move_right");
            bool cancelled = _caveView.WalkingTo < 0;
            await Wait(3);
            bool stayed = !site.Contains(p.WorldX, p.WorldZ) && !p.HasTarget;
            await Back();
            Click(Aim(1.6f, 0.4f), MouseButton.Right);
            await Wait(0.6);
            var past = _caveView.MouthPoint(site.Id).Value;
            double px = site.EntranceX + fx * 1.6, pz = site.EntranceZ + fz * 1.6; // right in front of the mouth
            p.WalkTo(px, pz);
            await Frames(2);
            bool cancelled2 = _caveView.WalkingTo < 0;
            await WaitFor(() => !p.HasTarget, 10);
            await Wait(0.5);
            bool stayed2 = !site.Contains(p.WorldX, p.WorldZ);
            GD.Print($"[auto] caveclick40: cancelled by a movement key {cancelled} (stays outside {stayed}), by another walk target {cancelled2} (stays outside {stayed2}) ok={cancelled && stayed && cancelled2 && stayed2}");

            // 5) The free camera: a right click commands the hero there too, so the mouth lights up.
            await Back();
            rig.SetFreeMode(true);
            p.AimOverride = Aim(0f, 0f);
            await Wait(0.3);
            bool free = p.HoverPlace == $"cave:{site.Id}";
            rig.SetFreeMode(false);
            await Wait(0.3);
            GD.Print($"[auto] caveclick40: free camera: highlighted as well {free} ok={free}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] caveclick40: failed {e} ok=False");
        }
        finally
        {
            UiScale.TestFactor = null;
            UiScale.Refresh();
            rig.SetFreeMode(false);
            _authority.EnemyMode = mode0;
            Clean40(new List<long>(), hx, hz);
            rig.SnapToTarget();
        }
    }

    /// <summary>
    /// Multiplayer step "heromove40" (role a): walks round a building from right beside it, places a building and a palisade
    /// line on the spot it stands on, kills a wolf that runs away and jumps off a wall walk. The server must never set the
    /// hero back. Prints "[mp] heromove40 path|stand|chase|jump: … ok=…".
    /// </summary>
    async Task MpHeroMove40()
    {
        var p = _world.Player;
        var gen = _world.Generator;
        int Fixes() => _client?.Corrections ?? 0;
        async Task<Building> Put(string id, int x, int z)
        {
            _session.Actions.Send(new DebugTroopsCommand("building", id, x, z, 0));
            Building Here() => _session.Buildings.All.FirstOrDefault(b => b.Def == id && b.X == x && b.Z == z);
            await WaitFor(() => !InGame || Here() != null, 10);
            return Here();
        }
        try
        {
            var store = BuildingDatabase.Get(VillageRules.Storehouse);
            // Room for everything: a 9 m margin around a storehouse spot.
            if (Spot38(store, (int)Math.Floor(p.WorldX) + 3, (int)Math.Floor(p.WorldZ) + 3, 2) is not { } s)
            {
                GD.Print("[mp] heromove40 path: no free spot ok=False");
                return;
            }
            // 1) Round a storehouse, starting right beside its wall.
            int c0 = Fixes();
            var b = await Put(store.Id, s.X, s.Z);
            if (!InGame || b == null) return;
            var f = b.GetFootprint();
            p.WalkTo(f.X0 - 0.4, f.CenterZ);
            await WaitFor(() => !InGame || !p.HasTarget, 20);
            double sx = p.WorldX, sz = p.WorldZ;
            p.WalkTo(f.X1 + 1, f.CenterZ);
            var w = await Watch40(() => !p.HasTarget, 20);
            double miss = Dist(p.WorldX, p.WorldZ, f.X1 + 1, f.CenterZ);
            await Wait(1);
            GD.Print(Invariant($"[mp] heromove40 path: from {f.DistanceTo(sx, sz):0.00} m beside the wall to the other side: {w}, {miss:0.0} m from the target, corrections {Fixes() - c0} ok={miss < 0.6 && w.Stuck <= 1 && Fixes() == c0}"));
            if (!InGame) return;

            // 2) A wall line on the spot he stands on. 0.49: of stone, whose segments are sites on the test server as every
            // building is in the game: a site is placed at once around the hero who draws it, he steps out to build it. A palisade
            // stands finished there at once and is refused under him ("Im Weg: ein Held"), which the game never does.
            c0 = Fixes();
            var wallDef = BuildingDatabase.Get(DefenseRules.StoneWall);
            foreach (var c in wallDef.Cost) _session.Actions.Send(new DebugGrantCommand(c.Item, c.Amount * 6));
            var menu = _hud.Build;
            var line = BuildingDatabase.Get(DefenseRules.Palisade);
            // A free strip around him.
            (int X, int Z)? strip = null;
            for (int i = 0; i < 400 && strip == null; i++)
            {
                double a = i * 2.4, r = 2 + i * 0.06;
                int x = (int)Math.Floor(p.WorldX + Math.Cos(a) * r), z = (int)Math.Floor(p.WorldZ + Math.Sin(a) * r);
                bool ok = true;
                for (int k = -3; k <= 3 && ok; k++)
                for (int m = -1; m <= 1 && ok; m++)
                    ok = menu.CheckPlacement(wallDef, x + k, z + m, 0, true, 0) is var why && (why == null || why.StartsWith(BuildRules.TextMissing) || why == SiteRules.TextBlockedFigure);
                if (ok) strip = (x, z);
            }
            if (strip is not { } o)
            {
                GD.Print("[mp] heromove40 stand: no free strip ok=False");
                return;
            }
            p.WalkTo(o.X + 0.5, o.Z + 0.5);
            await WaitFor(() => !InGame || !p.HasTarget, 20);
            await Wait(0.5);
            if (!InGame) return;
            menu.Open();
            menu.Select(DefenseRules.StoneWall);
            await Frames(2);
            List<Building> Line() => _session.Buildings.All.Where(q => q.Def == DefenseRules.StoneWall && q.Z == o.Z && Math.Abs(q.X - o.X) <= 2).ToList();
            double start = Dist(p.WorldX, p.WorldZ, o.X + 0.5, o.Z + 0.5);
            menu.BeginWallLine(o.X - 2, o.Z);
            menu.EndWallLine(o.X + 2, o.Z);
            double From() => Line().Select(q => q.GetFootprint().DistanceTo(p.WorldX, p.WorldZ)).DefaultIfEmpty(0).Min();
            int Begun() => Line().Count(q => q.Construction is null or > 0);
            w = await Watch40(() => Line().Count == 5 && Begun() > 0 && From() > 0.28, 30);
            double from = From();
            int begun = Begun();
            await Wait(1);
            if (!InGame) return;
            menu.SetMode(BuildMenu.Mode.None);
            menu.Close();
            CancelAutoBuild();
            StopHeroBuild();
            p.StopUsing();
            GD.Print(Invariant($"[mp] heromove40 stand: wall line over him ({start:0.00} m from its middle): {Line().Count} of 5 segments, he builds it ({begun} begun) from {from:0.00} m beside it, {w}, corrections {Fixes() - c0} ok={Line().Count == 5 && begun > 0 && from > 0.28 && w.MaxStep < 0.45 && Fixes() == c0}"));

            foreach (var q in Line()) _session.Actions.Send(new RemoveBuildingCommand(q.Id));

            // 3) A wolf that runs away.
            c0 = Fixes();
            _session.Actions.Send(new DebugGearCommand(GearRules.Weapon, "item.wood_club"));
            await Wait(0.5);
            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf + GameAuthority.DebugCoward, p.WorldX + 4, p.WorldZ + 1, 1));
            Unit wolf = null;
            await WaitFor(() => !InGame || (wolf = _session.Units.All.FirstOrDefault(u => !known.Contains(u.Id) && u.Kind == CombatRules.Wolf)) != null, 10);
            if (!InGame) return;
            if (wolf == null)
            {
                GD.Print("[mp] heromove40 chase: no wolf ok=False");
                return;
            }
            long id = wolf.Id;
            int hits0 = p.HitsSent, landed = 0, restarts = 0;
            double ran = 0, lx = wolf.X, lz = wolf.Z;
            float max = CombatRules.MaxHealth(wolf), low = max;
            p.StartAttack(id);
            w = await Watch40(() =>
            {
                if (_session.Units.Get(id) is not { } u) return true;
                ran += Dist(u.X, u.Z, lx, lz);
                (lx, lz) = (u.X, u.Z);
                float h = CombatRules.Health(u);
                if (h < low - 0.5f) landed++;
                low = Math.Min(low, h);
                if (!p.IsAttacking)
                {
                    restarts++;
                    p.StartAttack(id);
                }
                return false;
            }, 60); // 0.42: a starved client (full test run) moves the hero slower than the server's wolf; it gets there later
            p.StopAttack();
            if (!InGame) return;
            bool dead = _session.Units.Get(id) == null;
            GD.Print(Invariant($"[mp] heromove40 chase: wolf runs away: hits sent {p.HitsSent - hits0}, seen to land {landed} (and the last one), it ran {ran:0} m, dead {dead} in {w.Seconds:0.0} s, restarts {restarts}, corrections {Fixes() - c0} ok={dead && ran > 3 && Fixes() == c0}"));
            _session.Actions.Send(new DebugSpawnEnemyCommand(CombatRules.Wolf, p.WorldX, p.WorldZ, 0));

            // 4) Off a wall walk: up the stairs, with a jump over its edge.
            c0 = Fixes();
            (int X, int Z)? room = null;
            for (int i = 0; i < 600 && room == null; i++)
            {
                double a = i * 2.4, r = 2 + i * 0.05;
                int x = (int)Math.Floor(p.WorldX + Math.Cos(a) * r), z = (int)Math.Floor(p.WorldZ + Math.Sin(a) * r);
                bool ok = true;
                for (int k = -4; k <= 4 && ok; k++)
                for (int m = -1; m <= 5 && ok; m++)
                    ok = menu.CheckPlacement(line, x + k, z + m, 0, true, 0) is var why && (why == null || why.StartsWith(BuildRules.TextMissing));
                if (ok) room = (x, z);
            }
            if (room is not { } q0)
            {
                GD.Print("[mp] heromove40 jump: no free spot ok=False");
                return;
            }
            for (int k = -3; k <= 0; k++) await Put(DefenseRules.StoneWall, q0.X + k, q0.Z);
            await Put("building.stairs", q0.X - 2, q0.Z + 1);
            if (!InGame) return;
            await Wait(0.5);
            p.WalkTo(q0.X - 0.5, q0.Z + 0.5, 1);
            await WaitFor(() => !InGame || !p.HasTarget, 25);
            if (!InGame) return;
            float ground = gen.Height(q0.X + 2, q0.Z + 0.5), deck = p.Elevation;
            bool up = p.OnStructure && deck > ground + 1.5f;
            _world.Rig.RotateTo(0f);
            _world.Rig.SnapToTarget();
            await Wait(0.3);
            Input.ActionPress("move_right");
            await Wait(0.8);
            bool held = p.OnStructure;
            p.Jump();
            await WaitFor(() => !InGame || !p.Airborne && !p.OnStructure, 4);
            Input.ActionRelease("move_right");
            await Wait(1.5);
            if (!InGame) return;
            bool down = !p.OnStructure && p.WorldX > q0.X + 1;
            GD.Print(Invariant($"[mp] heromove40 jump: wall {deck - ground:0.0} m high: up {up}, edge holds without a jump {held}, jumped down {down} ({p.WorldX - q0.X - 1:0.0} m beside it), health {_session.Vitals?.Health ?? 0:0}, corrections {Fixes() - c0} ok={up && held && down && Fixes() == c0}"));
        }
        catch (Exception e)
        {
            GD.Print($"[mp] heromove40 failed: {e} ok=False");
        }
        finally
        {
            Input.ActionRelease("move_right");
            if (_hud?.Build is { } m)
            {
                m.SetMode(BuildMenu.Mode.None);
                m.Close();
            }
            _world?.Player?.StopAttack();
        }
    }
}
