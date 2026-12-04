using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;

namespace ModularSandbox;

// Automated check of cellars (level −1, 0.9): single-player tour step.
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots), runs after TourLevels: places a cellar entrance through the
    /// build menu's code path (materials given through the authority), walks the figure down the
    /// cellar stairs to −1 with real movement, places a chest on −1 in the room (the menu takes the
    /// player's level), checks a wall, the terrain cut-away and the fading of level 0, and walks back
    /// up. Screenshot "cellar". Prints "[auto] cellar: … ok=…" lines.
    /// </summary>
    async Task TourCellar(string dir)
    {
        var p = _world?.Player;
        var inv = _authority?.InventoryOf(NetConst.HostNetId);
        var menu = _hud.Build;
        var cellarDef = BuildingDatabase.Get("building.cellar");
        var chestDef = BuildingDatabase.Get("building.chest");
        if (p == null || inv == null || cellarDef == null || chestDef == null)
        {
            GD.Print("[auto] cellar: setup ok=False (no player, authority or cellar building)");
            return;
        }
        var store = _session.Buildings;
        var view = _world.Buildings;
        try
        {
            var flat = FindFlat(p.WorldX - 60, p.WorldZ) ?? (p.WorldX, p.WorldZ);
            _world.TeleportPlayer(Math.Floor(flat.X) + 0.5, Math.Floor(flat.Z) + 0.5);
            _world.Rig.ZoomTo(16f, 55f);
            _world.Rig.SnapToTarget();
            inv.Add("item.stone", 8);
            inv.Add("item.planks", 10);
            await Wait(0.6);
            int cx = (int)Math.Floor(p.WorldX), cz = (int)Math.Floor(p.WorldZ);
            for (int i = 0; i < 40 && menu.CheckPlacement(cellarDef, cx + 2, cz - 1, 0) != null; i++)
            {
                double a = i * 2.4, r = 2 + i * 0.5;
                _world.TeleportPlayer(Math.Floor(flat.X + Math.Cos(a) * r) + 0.5, Math.Floor(flat.Z + Math.Sin(a) * r) + 0.5);
                await Frames(1);
                cx = (int)Math.Floor(p.WorldX);
                cz = (int)Math.Floor(p.WorldZ);
            }
            _world.Rig.SnapToTarget();

            // 1) Cellar entrance [cx+2, cx+4) × [cz-1, cz+2), stairs down towards −Z; room [cx+1, cx+5) × [cz-4, cz+3).
            menu.Open();
            menu.Select(cellarDef.Id);
            while (menu.BuildRotation != 0) menu.Rotate();
            string problem = menu.PlaceAt(cx + 2, cz - 1);
            await WaitFor(() => store.All.Any(b => b.Def == cellarDef.Id && b.X == cx + 2 && b.Z == cz - 1), 3);
            var cellar = store.All.FirstOrDefault(b => b.Def == cellarDef.Id && b.X == cx + 2 && b.Z == cz - 1);
            menu.SetMode(BuildMenu.Mode.None);
            menu.Close();
            float floor = cellar != null ? CellarRules.Floor(store, cellar, cellarDef, p.GroundAt) : float.NaN;
            GD.Print(Inv($"[auto] cellar: placed entrance #{cellar?.Id} ('{problem}') room floor {floor:0.00} m ok={cellar != null}"));

            // 2) Down the stairs (real movement) into the room.
            await LevelWalk(cx + 0.5, cz + 2.6, 4);
            await LevelWalk(cx + 3.0, cz + 2.6, 6);
            await LevelWalk(cx + 3.0, cz - 1.5, 6);
            await LevelWalk(cx + 3.0, cz - 3.2, 4);
            await Frames(3);
            bool down = p.Level == -1 && p.OnStructure && Mathf.Abs(p.Elevation - floor) < 0.1f;
            // Wall: walking west out of the room is blocked.
            await LevelWalk(cx - 1.5, cz - 3.2, 2.5);
            bool wall = p.Level == -1 && p.WorldX >= cx + 1 - 0.01;
            await LevelWalk(cx + 2.5, cz - 3.0, 3);

            // 3) Chest on −1 in the room (the menu takes the player's level).
            menu.Open();
            menu.Select(chestDef.Id);
            int level = menu.BuildLevel;
            string cProblem = menu.PlaceAt(cx + 1, cz - 4);
            await WaitFor(() => store.All.Any(b => b.Def == chestDef.Id && b.X == cx + 1 && b.Z == cz - 4 && b.Level == -1), 3);
            var chest = store.All.FirstOrDefault(b => b.Def == chestDef.Id && b.X == cx + 1 && b.Z == cz - 4 && b.Level == -1);
            string outside = menu.CheckPlacement(chestDef, cx + 7, cz - 4, 0);
            menu.SetMode(BuildMenu.Mode.None);
            menu.Close();
            await Wait(0.5);
            bool cut = view.CellarCutActive;
            await Shot(dir, "cellar");
            GD.Print(Inv($"[auto] cellar: down {down} (level {p.Level}, feet {p.Elevation:0.00}, floor {floor:0.00}), wall holds {wall}, terrain cut {cut}, chest on −1 #{chest?.Id} (menu level {level}, '{cProblem}'), outside the room '{outside}' ok={down && wall && cut && chest != null && level == -1 && outside == LevelRules.TextNoCellar}"));

            // 4) Back up.
            await LevelWalk(cx + 3.0, cz - 1.2, 4);
            await LevelWalk(cx + 3.0, cz + 2.7, 6);
            await Frames(3);
            bool up = p.Level == 0 && !p.OnStructure && Mathf.Abs(p.Elevation - p.GroundAt(p.WorldX, p.WorldZ)) < 0.15f;
            GD.Print(Inv($"[auto] cellar: back up (level {p.Level}, feet {p.Elevation:0.00}) ok={up}"));
        }
        catch (Exception e)
        {
            GD.Print($"[auto] cellar: exception {e.Message} ok=False");
        }
    }
}
