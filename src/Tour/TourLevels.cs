using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

// Automated checks of levels (roadmap stage 11): single-player tour step and multiplayer test step.
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots), runs after TourStations: places a platform and stairs through
    /// the build menu's code path (materials given through the authority), walks the figure up the
    /// stairs with real movement, places a chest on +1 and one below it on level 0 (build level changed
    /// with a pushed PageDown key), walks down and under the platform (+1 fades and is not clickable),
    /// cycles the view filter with PageDown/PageUp. Screenshots "levels_up", "levels_below_hidden",
    /// "levels_view_filter". Prints "[auto] levels: … ok=…" lines.
    /// </summary>
    async Task TourLevels(string dir)
    {
        var p = _world?.Player;
        var inv = _authority?.InventoryOf(NetConst.HostNetId);
        var menu = _hud.Build;
        var platformDef = BuildingDatabase.Get("building.platform");
        var stairsDef = BuildingDatabase.Get("building.stairs");
        var chestDef = BuildingDatabase.Get("building.chest");
        if (p == null || inv == null || platformDef == null || stairsDef == null || chestDef == null)
        {
            GD.Print("[auto] levels: setup ok=False (no player, authority or level buildings)");
            return;
        }
        var view = _world.Buildings;
        var store = _session.Buildings;
        try
        {
            var flat = FindFlat(p.WorldX + 60, p.WorldZ) ?? (p.WorldX, p.WorldZ);
            _world.TeleportPlayer(Math.Floor(flat.X) + 0.5, Math.Floor(flat.Z) + 0.5);
            _world.Rig.ZoomTo(16f, 50f);
            _world.Rig.SnapToTarget();
            inv.Add("item.planks", 20);
            inv.Add("item.wood", 6);
            await Wait(0.6);
            int cx = (int)Math.Floor(p.WorldX), cz = (int)Math.Floor(p.WorldZ);
            // The layout must fit: platform, the four stairs cells and the cell below the platform
            // (small rocks, piles or other buildings may lie there). Shift the start if needed.
            bool Fits(int x, int z)
            {
                if (menu.CheckPlacement(platformDef, x + 2, z - 3, 0) != null) return false;
                for (int k = -3; k <= 2; k++)
                    if (k != -2 && menu.CheckPlacement(chestDef, x + 2, z + k, 0) != null) return false;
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

            // 1) Platform [cx+2, cx+4) × [cz-3, cz-1) on +1, stairs south of it rising north.
            menu.Open();
            menu.Select(platformDef.Id);
            while (menu.BuildRotation != 0) menu.Rotate();
            int platformLevel = menu.BuildLevel;
            string pProblem = menu.PlaceAt(cx + 2, cz - 3);
            await WaitFor(() => store.All.Any(b => b.Def == platformDef.Id && b.X == cx + 2 && b.Z == cz - 3), 3);
            var platform = store.All.FirstOrDefault(b => b.Def == platformDef.Id && b.X == cx + 2 && b.Z == cz - 3);
            menu.Select(stairsDef.Id);
            while (menu.BuildRotation != 0) menu.Rotate();
            int stairsLevel = menu.BuildLevel;
            string sProblem = menu.PlaceAt(cx + 2, cz - 1);
            await WaitFor(() => store.All.Any(b => b.Def == stairsDef.Id && b.X == cx + 2 && b.Z == cz - 1), 3);
            var stairs = store.All.FirstOrDefault(b => b.Def == stairsDef.Id && b.X == cx + 2 && b.Z == cz - 1);
            menu.SetMode(BuildMenu.Mode.None);
            menu.Close();
            float floor = platform != null ? LevelRules.FloorOf(platform, platformDef, p.GroundAt) : float.NaN;
            GD.Print(Inv($"[auto] levels: placed platform #{platform?.Id} (level {platform?.Level}, menu level {platformLevel}, '{pProblem}') floor {floor:0.00} m, stairs #{stairs?.Id} (level {stairsLevel}, '{sProblem}') ok={platform != null && platform.Level == 1 && stairs != null && stairs.Level == 0}"));

            // 2) Walk to the foot of the stairs, then up onto the platform (real movement).
            await LevelWalk(cx + 2.5, cz + 3.7, 6);
            float h0 = p.Elevation;
            bool middleSeen = false;
            float maxStep = 0f, last = p.Elevation;
            p.SetMoveTarget(cx + 2.5, cz - 1.5);
            ulong t0 = Time.GetTicksMsec();
            while (p.HasTarget && Time.GetTicksMsec() - t0 < 8000)
            {
                await Frames(1);
                maxStep = Mathf.Max(maxStep, Mathf.Abs(p.Elevation - last));
                last = p.Elevation;
                if (p.OnStructure && p.Elevation > h0 + 0.8f && p.Elevation < floor - 0.8f) middleSeen = true;
            }
            await LevelWalk(cx + 3.3, cz - 1.6, 4);
            bool up = p.Level == 1 && p.OnStructure && Mathf.Abs(p.Elevation - floor) < 0.1f;
            await Wait(0.4);
            await Shot(dir, "levels_up");
            GD.Print(Inv($"[auto] levels: walked up the stairs: level {p.Level}, feet {p.Elevation:0.00} (floor {floor:0.00}, start {h0:0.00}), smooth {middleSeen} (largest frame step {maxStep:0.00} m) ok={up && middleSeen && maxStep < 0.5f}"));

            // 3) Edge: walking east off the platform is blocked (no fall).
            await LevelWalk(cx + 6.0, cz - 1.6, 2.5);
            bool edge = p.Level == 1 && p.WorldX <= cx + 4.01 && Mathf.Abs(p.Elevation - floor) < 0.1f;
            GD.Print(Inv($"[auto] levels: platform edge holds: x {p.WorldX - cx:0.00} (edge 4), level {p.Level} ok={edge}"));
            await LevelWalk(cx + 3.3, cz - 1.6, 3);

            // 4) Chest on +1 (the menu takes the player's level), chest on 0 below it (PageDown in build mode).
            menu.Open();
            menu.Select(chestDef.Id);
            int upLevel = menu.BuildLevel;
            string c1Problem = menu.PlaceAt(cx + 2, cz - 3);
            await WaitFor(() => store.All.Any(b => b.Def == chestDef.Id && b.X == cx + 2 && b.Z == cz - 3 && b.Level == 1), 3);
            var chestUp = store.All.FirstOrDefault(b => b.Def == chestDef.Id && b.X == cx + 2 && b.Z == cz - 3 && b.Level == 1);
            PressKey(Key.Pagedown);
            await Frames(2);
            int downLevel = menu.BuildLevel;
            string c0Problem = menu.PlaceAt(cx + 2, cz - 3);
            await WaitFor(() => store.All.Any(b => b.Def == chestDef.Id && b.X == cx + 2 && b.Z == cz - 3 && b.Level == 0), 3);
            var chestDown = store.All.FirstOrDefault(b => b.Def == chestDef.Id && b.X == cx + 2 && b.Z == cz - 3 && b.Level == 0);
            menu.SetMode(BuildMenu.Mode.None);
            menu.Close();
            await Wait(0.3);
            GD.Print(Inv($"[auto] levels: chest on +1 #{chestUp?.Id} (menu level {upLevel}, '{c1Problem}'), chest on 0 below #{chestDown?.Id} (after PageDown level {downLevel}, '{c0Problem}') ok={chestUp != null && chestDown != null && upLevel == 1 && downLevel == 0}"));

            // 5) Down the stairs and around them under the platform: +1 fades and is not clickable.
            await LevelWalk(cx + 2.5, cz - 1.2, 3);
            await LevelWalk(cx + 2.5, cz + 3.8, 7);
            bool down = p.Level == 0 && !p.OnStructure && Mathf.Abs(p.Elevation - p.GroundAt(p.WorldX, p.WorldZ)) < 0.15f;
            await LevelWalk(cx + 1.2, cz + 3.8, 4);
            await LevelWalk(cx + 1.2, cz - 1.6, 6);
            await LevelWalk(cx + 2.6, cz - 1.6, 4);
            await Frames(3);
            bool under = p.Level == 0 && !p.OnStructure && platform != null && platform.GetFootprint(platformDef).Contains(p.WorldX, p.WorldZ);
            bool faded = platform != null && chestUp != null && chestDown != null
                && view.IsFaded(platform.Id) && view.IsFaded(chestUp.Id) && !view.IsFaded(chestDown.Id) && !view.IsFaded(stairs?.Id ?? 0);
            var pf = platform != null ? platform.GetFootprint(platformDef) : default;
            var deck = _world.Rig.Camera.UnprojectPosition(new Vector3((float)(pf.CenterX + 0.6 - _world.OriginX), floor, (float)(pf.CenterZ - 0.6 - _world.OriginZ)));
            var picked = view.Pick(deck);
            bool notClickable = picked == null || (picked.Id != platform?.Id && picked.Id != chestUp?.Id);
            await Wait(0.3);
            await Shot(dir, "levels_below_hidden");
            GD.Print(Inv($"[auto] levels: walked down (level {p.Level}, on ground {down}), under the platform {under}: +1 faded {faded}, click on the deck hits #{picked?.Id ?? 0} (not +1: {notClickable}) ok={down && under && faded && notClickable}"));

            // 6) Manual view filter with real keys (outside build mode): bis Ebene 0, bis Ebene −1, back.
            await LevelWalk(cx - 1.0, cz - 1.6, 4);
            await Frames(3);
            bool clearAgain = platform != null && !view.IsFaded(platform.Id) && !view.IsHidden(platform.Id);
            PressKey(Key.Pagedown);
            await Frames(3);
            var label = _hud.GetNodeOrNull<LevelViewLabel>("LevelView");
            bool filter0 = BuildingView.Filter == BuildingView.LevelFilter.UpToGround && platform != null && chestUp != null && chestDown != null
                && view.IsHidden(platform.Id) && view.IsHidden(chestUp.Id) && !view.IsHidden(chestDown.Id) && !view.IsHidden(stairs?.Id ?? 0)
                && label != null && label.Visible && label.Text == "Ansicht: bis Ebene 0";
            var hiddenPick = view.Pick(deck);
            await Wait(0.2);
            await Shot(dir, "levels_view_filter");
            PressKey(Key.Pagedown);
            await Frames(3);
            bool filterM1 = BuildingView.Filter == BuildingView.LevelFilter.UpToCellar && chestDown != null && view.IsHidden(chestDown.Id) && label?.Text == "Ansicht: bis Ebene −1";
            PressKey(Key.Pageup);
            PressKey(Key.Pageup);
            await Frames(3);
            bool back = BuildingView.Filter == BuildingView.LevelFilter.All && platform != null && !view.IsHidden(platform.Id) && chestDown != null && !view.IsHidden(chestDown.Id);
            GD.Print(Inv($"[auto] levels: view filter: away from the platform clear {clearAgain}, PageDown '{label?.Text}' hides +1 {filter0} (pick on hidden deck #{hiddenPick?.Id ?? 0}), PageDown again '−1' {filterM1}, PageUp ×2 all {back} ok={clearAgain && filter0 && (hiddenPick == null || hiddenPick.Id == chestDown?.Id) && filterM1 && back}"));
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] levels failed: {e}");
            GD.Print($"[auto] levels: failed ok=False {e.Message}");
        }
        finally
        {
            BuildingView.ResetFilter();
            if (menu.IsOpen) menu.Close();
        }
    }

    /// <summary>Click-to-move to (x, z); true if the figure got within 0.5 m before the timeout.</summary>
    async Task<bool> LevelWalk(double x, double z, double timeout)
    {
        var p = _world.Player;
        p.SetMoveTarget(x, z);
        await WaitFor(() => !InGame || !p.HasTarget, timeout);
        if (!InGame) return false;
        if (p.HasTarget) p.ClearTarget();
        return Dist(p.WorldX, p.WorldZ, x, z) < 0.5;
    }

    /// <summary>
    /// Multiplayer test step of a client (roles "a" and "walk", after MpStations): fells a tree and
    /// crafts planks if needed, places a platform and stairs through the build menu (server rules),
    /// walks up onto the platform and stays there a few seconds so the others see the figure on +1.
    /// Prints "[mp] level: up=… ok=…". At most about 40 s.
    /// </summary>
    async Task MpLevels()
    {
        ulong start = Time.GetTicksMsec();
        double Elapsed() => (Time.GetTicksMsec() - start) / 1000.0;
        string detail = "";
        bool up = false;
        try
        {
            var p = _world.Player;
            var inv = _session.Inventory;
            var menu = _hud.Build;
            var platformDef = BuildingDatabase.Get("building.platform");
            var stairsDef = BuildingDatabase.Get("building.stairs");
            int needPlanks = platformDef.Cost.Concat(stairsDef.Cost).Where(c => c.Item == "item.planks").Sum(c => c.Amount);
            int needWood = platformDef.Cost.Concat(stairsDef.Cost).Where(c => c.Item == "item.wood").Sum(c => c.Amount);
            int crafts = Math.Max(0, (needPlanks - inv.Count("item.planks") + 1) / 2);
            if (inv.Count("item.wood") < needWood + crafts) await MpGather();
            if (!InGame) return;
            crafts = Math.Max(0, (needPlanks - inv.Count("item.planks") + 1) / 2);
            if (crafts > 0 && inv.Count("item.wood") >= crafts)
            {
                _session.Actions.Send(new CraftCommand("recipe.planks", crafts));
                await WaitFor(() => !InGame || inv.Count("item.planks") >= needPlanks, 4 * crafts + 4);
            }
            if (!InGame) return;
            GD.Print(Inv($"[mp] level materials after {Elapsed():0.0} s: inv={InventoryText(inv.ToData())}"));

            var platform = await MpPlace(platformDef);
            Building stairs = null;
            if (platform != null)
            {
                var f = platform.GetFootprint(platformDef);
                // Stairs on one of the four sides, the top end at the platform.
                foreach (var (sx, sz, rot) in new[] { (f.X0, f.Z1, 0), (f.X0, f.Z0 - 4, 2), (f.X1, f.Z0, 3), (f.X0 - 4, f.Z0, 1) })
                {
                    menu.Select(stairsDef.Id);
                    while (menu.BuildRotation != rot) menu.Rotate();
                    if (menu.CheckPlacement(stairsDef, sx, sz, rot) != null) continue;
                    menu.PlaceAt(sx, sz);
                    await WaitFor(() => !InGame || _session.Buildings.All.Any(b => b.Def == stairsDef.Id && b.X == sx && b.Z == sz), 5);
                    stairs = _session.Buildings.All.FirstOrDefault(b => b.Def == stairsDef.Id && b.X == sx && b.Z == sz);
                    break;
                }
                menu.SetMode(BuildMenu.Mode.None);
                menu.Close();
            }
            if (platform != null && stairs != null && InGame)
            {
                var sf = stairs.GetFootprint(stairsDef);
                var (fx, fz) = LevelRules.Front(stairs.Rotation);
                double half = (fx != 0 ? sf.W : sf.D) * 0.5;
                // Foot of the stairs (from the side first, so the figure does not run into them), then up.
                double footX = sf.CenterX - fx * (half + 0.7), footZ = sf.CenterZ - fz * (half + 0.7);
                await LevelWalk(footX - fz * 1.5, footZ + fx * 1.5, 5);
                await LevelWalk(footX, footZ, 5);
                await LevelWalk(sf.CenterX + fx * (half + 0.6), sf.CenterZ + fz * (half + 0.6), 8);
                var pf = platform.GetFootprint(platformDef);
                await LevelWalk(pf.CenterX, pf.CenterZ, 4);
                float floor = LevelRules.FloorOf(platform, platformDef, p.GroundAt);
                up = p.Level == 1 && p.OnStructure && Math.Abs(p.Elevation - floor) < 0.15f;
                detail = Inv($"platform #{platform.Id} stairs #{stairs.Id} r{stairs.Rotation}, level {p.Level}, feet {p.Elevation:0.00} floor {floor:0.00}");
                // Stay on the platform so the others sample the figure up there.
                await Wait(4);
                // Back down to level 0: the later steps (machines, power, conveyors) gather and build on the ground.
                await LevelWalk(sf.CenterX + fx * (half + 0.6), sf.CenterZ + fz * (half + 0.6), 6);
                await LevelWalk(footX, footZ, 8);
                await LevelWalk(footX - fz * 1.5, footZ + fx * 1.5, 5);
                GD.Print(Inv($"[mp] level: back down level {p.Level}, on structure {p.OnStructure}"));
            }
            else detail = $"platform #{platform?.Id ?? 0}, stairs #{stairs?.Id ?? 0} not placed";
        }
        catch (Exception e)
        {
            GD.PushError($"[mp] levels failed: {e}");
            detail = "failed: " + e.Message;
        }
        if (InGame) GD.Print(Inv($"[mp] level: up={up} {detail} in {Elapsed():0.0} s ok={up}"));
    }
}
