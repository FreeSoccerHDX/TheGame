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
    /// Single-player tour step (--shots), after TourPower: on a flat spot places a chest across the way
    /// (build menu, materials through the authority), jumps in place (height, landing; screenshot
    /// "jump" at the top), is blocked by the chest without jumping, jumps over it, jumps onto it and
    /// walks off it (falls and lands). Prints "[auto] jump: … ok=…" lines.
    /// </summary>
    async Task TourJump(string dir)
    {
        var p = _world?.Player;
        var inv = _authority?.InventoryOf(NetConst.HostNetId);
        var menu = _hud.Build;
        var chestDef = BuildingDatabase.Get("building.chest");
        if (p == null || inv == null || chestDef == null)
        {
            GD.Print("[auto] jump: setup ok=False (no player, authority or buildings)");
            return;
        }
        var store = _session.Buildings;
        try
        {
            inv.Add("item.planks", 20);
            inv.Add("item.wood", 12);
            var flat = FindFlat(p.WorldX - 70, p.WorldZ + 40) ?? (p.WorldX, p.WorldZ);
            _world.TeleportPlayer(Math.Floor(flat.X) + 0.5, Math.Floor(flat.Z) + 0.5);
            _world.Rig.ZoomTo(14f, 45f);
            _world.Rig.SnapToTarget();
            await Wait(0.6);
            int cx = (int)Math.Floor(p.WorldX), cz = (int)Math.Floor(p.WorldZ);
            // Chest at (cx+6, cz); the walk line z = cz+0.5 must be free.
            bool Fits(int x, int z)
            {
                if (menu.CheckPlacement(chestDef, x + 6, z, 0) != null) return false;
                for (int k = 1; k <= 9; k++)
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
            menu.Open();
            menu.Select(chestDef.Id);
            while (menu.BuildRotation != 0) menu.Rotate();
            menu.PlaceAt(cx + 6, cz);
            await WaitFor(() => store.All.Any(b => b.Def == chestDef.Id && b.X == cx + 6 && b.Z == cz), 3);
            var chest = store.All.FirstOrDefault(b => b.Def == chestDef.Id && b.X == cx + 6 && b.Z == cz);
            menu.SetMode(UI.BuildMenu.Mode.None);
            menu.Close();
            GD.Print(Inv($"[auto] jump: placed chest #{chest?.Id} ok={chest != null}"));

            // 1) Walk to the start of the jump line.
            double z = cz + 0.5;
            await LevelWalk(cx + 4.5, z, 4);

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
    /// Watches the movement states of the other players' figures as they arrive (WorldView.Remotes.StateApplied): a run
    /// of states the sender marked Airborne on level 0, followed by a grounded one, is a seen jump, printed as
    /// "[mp] seen-jump id=… peak=… samples=… landed=True name=…" (at most a few lines; peak = highest received state above the ground).
    /// 0.38 fix: before, the drawn (interpolated) figure was sampled once per frame and a jump started only above 0.5 m:
    /// a loaded client drew a few frames per jump and saw a peak of 0.57 of a 0.99 m jump. The received states and the
    /// sender's Airborne flag do not depend on the watcher's frame rate; mp_test compares the peak with the sender's rise.
    /// </summary>
    async Task WatchRemoteJumps(IPlayerDirectory dir)
    {
        var air = new Dictionary<int, (float Peak, int Samples)>();
        int printed = 0;
        void OnState(int netId, MoveState s)
        {
            if (netId == dir.LocalNetId || printed >= 4 || _world?.Player == null) return;
            if (s.Airborne && s.Level == 0)
            {
                float rise = s.Elevation - _world.Player.GroundAt(s.X, s.Z);
                var j = air.GetValueOrDefault(netId);
                air[netId] = (Math.Max(j.Peak, rise), j.Samples + 1);
            }
            else if (air.Remove(netId, out var j) && !s.Airborne && j.Peak > 0.3f && j.Peak < 2f)
            {
                printed++;
                string name = dir.Players.FirstOrDefault(pi => pi.NetId == netId)?.Name ?? "?";
                GD.Print(Inv($"[mp] seen-jump id={netId} peak={j.Peak:0.00} samples={j.Samples} landed=True name={name}"));
            }
        }
        RemotePlayerSet hooked = null;
        try
        {
            while (!_mpDone && InGame && printed < 4)
            {
                await Frames(1);
                var remotes = _world?.Remotes;
                if (remotes == hooked) continue;
                if (hooked != null) hooked.StateApplied -= OnState;
                hooked = remotes;
                if (hooked != null) hooked.StateApplied += OnState;
            }
        }
        finally
        {
            if (hooked != null) hooked.StateApplied -= OnState;
        }
    }
}
