using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox;

// Automated check of pathfinding for click-to-move (stage 30).
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots), after TourJump: on a flat spot builds a wall of nine chests
    /// across the way, clicks the ground behind it and checks that the figure walks around the wall
    /// and arrives (screenshot "path" on the way, dots visible); then walks straight on open ground,
    /// places a chest right on the way while walking and checks that it searches again and still
    /// arrives. Prints "[auto] path: … ok=…" lines.
    /// </summary>
    async Task TourPath(string dir)
    {
        var p = _world?.Player;
        var inv = _authority?.InventoryOf(NetConst.HostNetId);
        var menu = _hud.Build;
        var chestDef = BuildingDatabase.Get("building.chest");
        if (p == null || inv == null || chestDef == null)
        {
            GD.Print("[auto] path: setup ok=False (no player, authority or chest)");
            return;
        }
        var store = _session.Buildings;
        try
        {
            inv.Add("item.planks", 130);
            var flat = FindFlat(p.WorldX + 50, p.WorldZ - 60) ?? (p.WorldX, p.WorldZ);
            _world.TeleportPlayer(Math.Floor(flat.X) + 0.5, Math.Floor(flat.Z) + 0.5);
            _world.Rig.RotateTo(0f);
            _world.Rig.ZoomTo(20f, 60f);
            _world.Rig.SnapToTarget();
            await Wait(0.6);
            int cx = (int)Math.Floor(p.WorldX), cz = (int)Math.Floor(p.WorldZ);
            // Wall: chests at x = cx+3, z = cz-4..cz+4; the area around it must be free.
            bool Fits(int x, int z)
            {
                for (int k = -6; k <= 6; k++)
                for (int i = -1; i <= 12; i++)
                    if (CheckPlacementNoReach(chestDef, x + i, z + k) != null) return false; // 0.13: without reach (x+12 is beyond it)
                return true;
            }
            for (int i = 0; i < 40 && !Fits(cx, cz); i++)
            {
                double a = i * 2.4, r = 3 + i * 0.7;
                _world.TeleportPlayer(Math.Floor(flat.X + Math.Cos(a) * r) + 0.5, Math.Floor(flat.Z + Math.Sin(a) * r) + 0.5);
                await Frames(1);
                cx = (int)Math.Floor(p.WorldX);
                cz = (int)Math.Floor(p.WorldZ);
            }
            _world.Rig.SnapToTarget();
            menu.Open();
            menu.Select(chestDef.Id);
            while (menu.BuildRotation != 0) menu.Rotate();
            for (int k = -4; k <= 4; k++) menu.PlaceAt(cx + 3, cz + k);
            await WaitFor(() => store.All.Count(b => b.Def == chestDef.Id && b.X == cx + 3 && Math.Abs(b.Z - cz) <= 4) == 9, 3);
            menu.SetMode(UI.BuildMenu.Mode.None);
            menu.Close();
            int wall = store.All.Count(b => b.Def == chestDef.Id && b.X == cx + 3 && Math.Abs(b.Z - cz) <= 4);
            GD.Print(Inv($"[auto] path: wall of {wall} chests at x+3 ok={wall == 9}"));

            // 1) Click the ground behind the wall: walks around it.
            double tx = cx + 6.5, tz = cz + 0.5;
            await Wait(0.3);
            int searches0 = p.PathSearches;
            var screen = _world.Rig.Camera.UnprojectPosition(new Vector3((float)(tx - _world.OriginX), p.GroundAt(tx, tz), (float)(tz - _world.OriginZ)));
            Click(screen, MouseButton.Right); // "Hierhin laufen"
            await Frames(2);
            int waypoints = p.PathPoints.Count;
            double sx = p.WorldX, sz = p.WorldZ, walked = 0;
            bool inside = false, shot = false;
            int maxDots = 0;
            ulong t0 = Time.GetTicksMsec();
            while (p.HasTarget && Time.GetTicksMsec() - t0 < 10000)
            {
                await Frames(1);
                walked += Dist(sx, sz, p.WorldX, p.WorldZ);
                sx = p.WorldX;
                sz = p.WorldZ;
                maxDots = Math.Max(maxDots, p.VisibleDots);
                if (p.WorldX > cx + 3 - 0.25 && p.WorldX < cx + 4 + 0.25 && p.WorldZ > cz - 4 && p.WorldZ < cz + 5) inside = true;
                if (!shot && walked > 2.0)
                {
                    shot = true;
                    await Shot(dir, "path");
                }
            }
            double miss = Dist(p.WorldX, p.WorldZ, tx, tz);
            bool arrived = miss < 0.3 && !p.HasTarget;
            GD.Print(Inv($"[auto] path: clicked behind the wall: searches {p.PathSearches - searches0}, status {p.LastPathStatus}, waypoints {waypoints} ({p.LastPathExpanded} states, {p.LastPathMs:0.0} ms), dots {maxDots}, walked {walked:0.0} m (straight 6.0), {miss:0.00} m from the target, arrived={arrived} through-wall={inside} ok={arrived && !inside && waypoints >= 2 && walked > 8 && maxDots > 0 && p.LastPathStatus == NavStatus.Found}"));

            // 2) Something new on the way: a chest placed on the straight line while walking -> new search, still arrives.
            double bx = cx + 6.5, bz = cz - 6.5, ex = cx + 6.5, ez = cz + 4.5;
            _world.TeleportPlayer(bx, bz);
            await Frames(3);
            int repaths0 = p.Repaths;
            p.WalkTo(ex, ez);
            await Wait(0.35);
            menu.Open();
            menu.Select(chestDef.Id);
            string problem = menu.PlaceAt(cx + 6, cz - 1);
            menu.SetMode(UI.BuildMenu.Mode.None);
            menu.Close();
            bool placed = await WaitFor(() => store.All.Any(b => b.Def == chestDef.Id && b.X == cx + 6 && b.Z == cz - 1), 2);
            await WaitFor(() => !p.HasTarget, 8);
            double miss2 = Dist(p.WorldX, p.WorldZ, ex, ez);
            GD.Print(Inv($"[auto] path: chest placed on the way ({problem ?? "placed"}): re-searched {p.Repaths - repaths0}x, {miss2:0.00} m from the target ok={placed && p.Repaths > repaths0 && miss2 < 0.3}"));

            // 3) A closed ring of chests (x+9..x+11, z-1..z+1): its middle cannot be reached -> as close as possible, notice.
            menu.Open();
            menu.Select(chestDef.Id);
            for (int i = 9; i <= 11; i++)
            for (int k = -1; k <= 1; k++)
                if ((i != 10 || k != 0) && menu.PlaceAt(cx + i, cz + k) is { } why) GD.Print(Inv($"[auto] path: ring chest at x+{i}, z{k:+0;-0;+0}: {why}"));
            menu.SetMode(UI.BuildMenu.Mode.None);
            menu.Close();
            bool ring = await WaitFor(() => store.All.Count(b => b.Def == chestDef.Id && b.X >= cx + 9 && b.X <= cx + 11 && Math.Abs(b.Z - cz) <= 1) == 8, 3);
            string notice = null;
            void OnNotice(string text, bool warn) => notice = text;
            p.Notice += OnNotice;
            double rx = cx + 10.5, rz = cz + 0.5;
            p.WalkTo(rx, rz, -1, notify: true);
            await WaitFor(() => !p.HasTarget, 8);
            p.Notice -= OnNotice;
            double gap = Dist(p.WorldX, p.WorldZ, rx, rz);
            GD.Print(Inv($"[auto] path: target inside a closed ring: ring={ring} status {p.LastPathStatus} ({p.LastPathExpanded} states, {p.LastPathMs:0.0} ms, at most {p.MaxPathSliceMs:0.0} ms per frame), stopped {gap:0.00} m from it, notice '{notice}' ok={ring && p.LastPathStatus == NavStatus.Partial && gap > 1.0 && gap < 2.4 && notice == NavSearch.TextNoPath}"));
        }
        catch (Exception e)
        {
            GD.Print($"[auto] path: failed {e.Message} ok=False");
        }
    }
}
