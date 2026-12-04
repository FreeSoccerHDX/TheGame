using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox;

// Automated checks of jumping and walking over low buildings (0.10): tour step and multiplayer steps.
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots), after TourPower: on a flat spot places a row of three belts
    /// across the way and a chest behind it (build menu, materials through the authority), walks across
    /// the belts (not blocked, feet lifted onto them), jumps in place (height, landing; screenshot
    /// "jump" at the top), is blocked by the chest without jumping, jumps over it, jumps onto it and
    /// walks off it (falls and lands). Prints "[auto] jump: … ok=…" lines.
    /// </summary>
    async Task TourJump(string dir)
    {
        var p = _world?.Player;
        var inv = _authority?.InventoryOf(NetConst.HostNetId);
        var menu = _hud.Build;
        var beltDef = BuildingDatabase.Get("building.conveyor");
        var chestDef = BuildingDatabase.Get("building.chest");
        if (p == null || inv == null || beltDef == null || chestDef == null)
        {
            GD.Print("[auto] jump: setup ok=False (no player, authority or buildings)");
            return;
        }
        var store = _session.Buildings;
        try
        {
            inv.Add("item.planks", 20);
            inv.Add("item.wood", 6);
            var flat = FindFlat(p.WorldX - 70, p.WorldZ + 40) ?? (p.WorldX, p.WorldZ);
            _world.TeleportPlayer(Math.Floor(flat.X) + 0.5, Math.Floor(flat.Z) + 0.5);
            _world.Rig.ZoomTo(14f, 45f);
            _world.Rig.SnapToTarget();
            await Wait(0.6);
            int cx = (int)Math.Floor(p.WorldX), cz = (int)Math.Floor(p.WorldZ);
            // Belts at x = cx+2 (z = cz-1..cz+1), chest at (cx+6, cz); the walk line z = cz+0.5 must be free.
            bool Fits(int x, int z)
            {
                for (int k = -1; k <= 1; k++)
                    if (menu.CheckPlacement(beltDef, x + 2, z + k, 2) != null) return false;
                if (menu.CheckPlacement(chestDef, x + 6, z, 0) != null) return false;
                for (int k = 3; k <= 9; k++)
                    if (k != 6 && menu.CheckPlacement(chestDef, x + k, z, 0) != null) return false;
                return true;
            }
            for (int i = 0; i < 40 && !Fits(cx, cz); i++)
            {
                double a = i * 2.4, r = 2 + i * 0.5;
                _world.TeleportPlayer(Math.Floor(flat.X + Math.Cos(a) * r) + 0.5, Math.Floor(flat.Z + Math.Sin(a) * r) + 0.5);
                await Frames(1);
                cx = (int)Math.Floor(p.WorldX);
                cz = (int)Math.Floor(p.WorldZ);
            }
            _world.Rig.SnapToTarget();
            var belts = await PlaceConveyorLine(new[] { beltDef, beltDef, beltDef }, cx + 2, cz - 1, 2, store);
            menu.Open();
            menu.Select(chestDef.Id);
            while (menu.BuildRotation != 0) menu.Rotate();
            menu.PlaceAt(cx + 6, cz);
            await WaitFor(() => store.All.Any(b => b.Def == chestDef.Id && b.X == cx + 6 && b.Z == cz), 3);
            var chest = store.All.FirstOrDefault(b => b.Def == chestDef.Id && b.X == cx + 6 && b.Z == cz);
            menu.SetMode(UI.BuildMenu.Mode.None);
            menu.Close();
            GD.Print(Inv($"[auto] jump: placed {belts.Count(b => b != null)} belts and chest #{chest?.Id} ok={belts.All(b => b != null) && chest != null}"));

            // 1) Walk across the belts: not blocked, the feet step up onto them.
            double z = cz + 0.5;
            await LevelWalk(cx + 0.5, z, 3);
            float maxLift = 0f;
            p.SetMoveTarget(cx + 4.5, z);
            ulong t0 = Time.GetTicksMsec();
            while (p.HasTarget && Time.GetTicksMsec() - t0 < 4000)
            {
                await Frames(1);
                if (p.WorldX > cx + 2.1 && p.WorldX < cx + 2.9) maxLift = Mathf.Max(maxLift, p.Elevation - p.GroundAt(p.WorldX, p.WorldZ));
            }
            bool across = Dist(p.WorldX, p.WorldZ, cx + 4.5, z) < 0.5;
            GD.Print(Inv($"[auto] jump: walked over the belts: across={across} x {p.WorldX - cx:0.00} (target 4.5), feet lifted {maxLift:0.00} m on the belts ok={across && maxLift > 0.1f && maxLift < 0.35f}"));

            // 2) Jump in place: about 1 m high, lands on the ground; screenshot at the top.
            await Wait(0.3);
            int lands0 = p.LandCount;
            bool started = p.Jump();
            bool again = p.Jump(); // no double jump
            await WaitFor(() => !p.Airborne || p.LastJumpRise > 0.9f, 2);
            Engine.TimeScale = 0;
            await Shot(dir, "jump");
            Engine.TimeScale = 1;
            await WaitFor(() => !p.Airborne, 2);
            await Frames(2);
            float rest = p.Elevation - p.GroundAt(p.WorldX, p.WorldZ);
            bool landed = !p.Airborne && p.LandCount == lands0 + 1 && Mathf.Abs(rest) < 0.05f;
            GD.Print(Inv($"[auto] jump: jump in place: started={started} double={again} rise {p.LastJumpRise:0.00} m, landed={landed} (feet {rest:0.00} m above ground) ok={started && !again && p.LastJumpRise > 0.85f && p.LastJumpRise < 1.2f && landed}"));

            // 3) The chest blocks without a jump; a jump carries the figure over it.
            await LevelWalk(cx + 4.5, z, 2);
            p.SetMoveTarget(cx + 9.5, z);
            await WaitFor(() => !p.HasTarget, 3);
            p.ClearTarget();
            double blockedX = p.WorldX - cx;
            bool blocked = blockedX < 5.8 && blockedX > 5.0;
            p.SetMoveTarget(cx + 9.5, z);
            p.Jump();
            await WaitFor(() => !p.HasTarget, 4);
            await WaitFor(() => !p.Airborne, 2);
            bool over = p.WorldX - cx > 8.9;
            GD.Print(Inv($"[auto] jump: chest blocks a walk (stopped at x {blockedX:0.00}, chest 6..7) blocked={blocked}, jumped over it to x {p.WorldX - cx:0.00} over={over} ok={blocked && over}"));

            // 4) Jump onto the chest (stops on its top), then walk off it (falls and lands).
            await LevelWalk(cx + 8.0, z, 2);
            p.SetMoveTarget(cx + 6.5, z);
            p.Jump();
            await WaitFor(() => !p.HasTarget && !p.Airborne, 3);
            await Wait(0.3);
            float onTop = p.Elevation - p.GroundAt(p.WorldX, p.WorldZ);
            bool top = !p.Airborne && Mathf.Abs(onTop - chestDef.Height) < 0.12f;
            int lands1 = p.LandCount;
            await LevelWalk(cx + 8.5, z, 3);
            await WaitFor(() => !p.Airborne, 2);
            await Frames(2);
            float after = p.Elevation - p.GroundAt(p.WorldX, p.WorldZ);
            bool down = p.LandCount > lands1 && Mathf.Abs(after) < 0.05f;
            GD.Print(Inv($"[auto] jump: onto the chest: feet {onTop:0.00} m above ground (chest {chestDef.Height:0.00}) top={top}, walked off and fell: down={down} ok={top && down}"));
        }
        catch (Exception e)
        {
            Engine.TimeScale = 1;
            GD.Print($"[auto] jump: failed {e.Message} ok=False");
        }
    }

    /// <summary>
    /// Multiplayer test step of client "b" (after the teleport test): jumps twice in place and prints
    /// "[mp] jump: …". The others log the jump they see with <see cref="WatchRemoteJumps"/>.
    /// </summary>
    async Task MpJump()
    {
        var p = _world.Player;
        await Wait(0.5);
        int jumps0 = p.JumpCount, lands0 = p.LandCount;
        float best = 0f;
        for (int i = 0; i < 2 && InGame; i++)
        {
            p.Jump();
            await WaitFor(() => !InGame || !p.Airborne, 2);
            best = Mathf.Max(best, p.LastJumpRise);
            await Wait(0.6);
        }
        if (!InGame) return;
        bool ok = p.JumpCount - jumps0 == 2 && p.LandCount - lands0 >= 2 && best > 0.85f;
        GD.Print(Inv($"[mp] jump: jumps={p.JumpCount - jumps0} landings={p.LandCount - lands0} rise={best:0.00} ok={ok}"));
    }

    /// <summary>
    /// Watches the other players' figures (WorldView.Remotes) every frame: a figure on level 0 whose
    /// feet rise more than 0.5 m above the ground and come back down within 2 s is a seen jump, printed
    /// as "[mp] seen-jump id=… peak=… landed=True name=…" (at most a few lines).
    /// </summary>
    async Task WatchRemoteJumps(IPlayerDirectory dir)
    {
        var up = new Dictionary<int, (ulong Since, float Peak)>();
        var low = new Dictionary<int, ulong>(); // last time the feet were on the ground
        int printed = 0;
        while (!_mpDone && InGame && printed < 4)
        {
            await Frames(1);
            var remotes = _world?.Remotes;
            if (remotes == null || _world.Player == null) continue;
            foreach (var info in dir.Players)
            {
                if (info.NetId == dir.LocalNetId) continue;
                var figure = remotes.Get(info.NetId);
                if (figure == null || !remotes.TryGetPosition(info.NetId, out double x, out double z)) continue;
                float rise = figure.Elevation - _world.Player.GroundAt(x, z);
                ulong now = Time.GetTicksMsec();
                if (rise < 0.1f && !up.ContainsKey(info.NetId)) low[info.NetId] = now;
                if (up.TryGetValue(info.NetId, out var u))
                {
                    if (now - u.Since > 2000) up.Remove(info.NetId); // too long up there: not a jump (stairs, platform)
                    else if (rise < 0.1f)
                    {
                        up.Remove(info.NetId);
                        printed++;
                        GD.Print(Inv($"[mp] seen-jump id={info.NetId} peak={u.Peak:0.00} landed=True name={info.Name}"));
                    }
                    else up[info.NetId] = (u.Since, Mathf.Max(u.Peak, rise));
                }
                else if (rise > 0.5f && rise < 2f && low.TryGetValue(info.NetId, out ulong l) && now - l < 400) up[info.NetId] = (now, rise);
            }
        }
    }
}
