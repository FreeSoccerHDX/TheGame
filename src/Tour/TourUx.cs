using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// Automated checks of the 0.12 UX polish: Shift keeps the building chosen, "." pans the camera to an idle worker.
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots), after TourVillage: (1) build mode with real clicks: two
    /// Shift-clicks place chests and keep the chest chosen, a plain click places a third and ends
    /// build mode; the status line names Shift. (2) A worker spawned about 25 m away, "." selects it
    /// and the camera pans to it (screenshot "idle_camera"); H returns to the hero; "." again and a
    /// hero step return too. Prints "[auto] ux: … ok=…".
    /// </summary>
    async Task TourUx(string dir)
    {
        var p = _world?.Player;
        var inv = _authority?.InventoryOf(NetConst.HostNetId);
        var menu = _hud.Build;
        var units = _world?.Units;
        var chestDef = BuildingDatabase.Get("building.chest");
        if (p == null || inv == null || units == null || chestDef == null)
        {
            GD.Print("[auto] ux: setup ok=False (no player, authority, units or chest)");
            return;
        }
        var rig = _world.Rig;
        try
        {
            // 1) Shift + click keeps the building chosen; a plain click ends build mode.
            var flat = FindFlat(p.WorldX + 60, p.WorldZ - 40) ?? (p.WorldX, p.WorldZ);
            _world.TeleportPlayer(Math.Floor(flat.X) + 0.5, Math.Floor(flat.Z) + 0.5);
            rig.ZoomTo(16f, 52f);
            rig.SnapToTarget();
            foreach (var c in chestDef.Cost) inv.Add(c.Item, c.Amount * 3);
            await Wait(0.6);
            menu.Open();
            await Frames(2);
            Click(menu.CardRect(chestDef.Id).GetCenter());
            await Frames(2);
            menu.RotateTo(0); // 0.44: bounded
            bool chosen = menu.Current == BuildMenu.Mode.Place && menu.Selected == chestDef;
            int px = (int)Math.Floor(p.WorldX), pz = (int)Math.Floor(p.WorldZ);
            var placed = new List<Building>();
            var modes = new List<BuildMenu.Mode>();
            string hint = "";
            for (int i = 0; i < 3; i++)
            {
                bool shift = i < 2;
                if (menu.Current != BuildMenu.Mode.Place) break;
                var spot = FreeCell(chestDef, px - 2 + i * 2, pz - 2);
                if (spot is not { } s) break;
                menu.PointerOverride = CellScreen(chestDef, s.X, s.Z, 0);
                await Frames(3);
                if (i == 0) hint = menu.StatusText;
                ClickWithShift(menu.PointerOverride.Value, shift);
                await WaitFor(() => _session.Buildings.All.Any(b => b.Def == chestDef.Id && b.X == s.X && b.Z == s.Z), 3);
                placed.Add(_session.Buildings.All.FirstOrDefault(b => b.Def == chestDef.Id && b.X == s.X && b.Z == s.Z));
                modes.Add(menu.Current);
                if (i == 1) await Shot(dir, "build_shift");
            }
            menu.PointerOverride = null;
            bool kept = modes.Count == 3 && modes[0] == BuildMenu.Mode.Place && modes[1] == BuildMenu.Mode.Place;
            bool ended = modes.Count == 3 && modes[2] == BuildMenu.Mode.None && !p.InBuildMode;
            int n = placed.Count(b => b != null);
            bool hinted = hint.Contains("Umschalt");
            GD.Print($"[auto] ux: shift-click keeps the chest chosen {kept}, plain click ends build mode {ended}, placed {n}/3, hint '{hint}' ok={chosen && kept && ended && n == 3 && hinted}");
            menu.Close();
            await Frames(2);

            // 2) "." selects an idle worker far away and the camera pans to it; H, "." + a hero step return.
            int team = units.LocalTeam;
            long id = 0;
            for (int k = 0; k < 12 && id == 0; k++)
            {
                double a = k * 0.9;
                double wx = p.WorldX + Math.Cos(a) * 25, wz = p.WorldZ + Math.Sin(a) * 25;
                if (p.GroundAt(wx, wz) > 0.3f) id = _authority.SpawnWorker(team, wx, wz);
            }
            await Frames(3);
            int idleCount = _session.Units.All.Count(u => u.Team == team && UnitRules.CountsAsIdle(u)); // 0.13: resting ones too
            bool selected = false;
            for (int k = 0; k <= idleCount && !selected; k++)
            {
                Input.ParseInputEvent(new InputEventAction { Action = "select_idle_workers", Pressed = true });
                Input.ParseInputEvent(new InputEventAction { Action = "select_idle_workers", Pressed = false });
                await Frames(2);
                selected = units.Selected.Count == 1 && units.Selected.First() == id;
            }
            await Wait(1.5);
            var w = _session.Units.Get(id);
            double focusToWorker = w == null ? 99 : Dist(_world.FocusWorldX, _world.FocusWorldZ, w.X, w.Z);
            double heroToWorker = w == null ? 0 : Dist(p.WorldX, p.WorldZ, w.X, w.Z);
            bool looking = rig.LookingAway;
            await Shot(dir, "idle_camera");
            GD.Print(Inv($"[auto] ux: '.' selects worker #{id} {selected}, camera looks away {looking}, focus {focusToWorker:0.0} m from the worker, hero {heroToWorker:0.0} m away ok={id > 0 && selected && looking && focusToWorker < 2.0 && heroToWorker > 15}"));

            PressKey(Key.H);
            await Wait(1.0);
            double focusToHero = Dist(_world.FocusWorldX, _world.FocusWorldZ, p.WorldX, p.WorldZ);
            bool backByKey = !rig.LookingAway && focusToHero < 1.0;
            units.Select(new[] { id });
            units.LookAt(id);
            await Wait(1.0);
            bool awayAgain = rig.LookingAway;
            await LevelWalk(p.WorldX + 2.0, p.WorldZ, 3);
            await Wait(0.8);
            bool stays = rig.LookingAway; // 0.49: an order the hero walks for does not bring the camera back
            Input.ActionPress("move_forward");
            await Frames(3);
            Input.ActionRelease("move_forward");
            await Wait(1.0);
            double focusAfterWalk = Dist(_world.FocusWorldX, _world.FocusWorldZ, p.WorldX, p.WorldZ);
            bool backByWalk = awayAgain && stays && !rig.LookingAway && focusAfterWalk < 1.0;
            GD.Print(Inv($"[auto] ux: H returns to the hero {backByKey} ({focusToHero:0.00} m), a hero under way does not {stays}, a movement key returns {backByWalk} ({focusAfterWalk:0.00} m) ok={backByKey && backByWalk}"));
            units.Select(null);
        }
        catch (Exception e)
        {
            GD.Print($"[auto] ux: failed {e.Message} ok=False");
        }
        finally
        {
            menu.PointerOverride = null;
            menu.Close();
            rig.ReturnToHero();
        }
    }

    /// <summary>A real left click (UI units), with Shift held when <paramref name="shift"/>.</summary>
    void ClickWithShift(Vector2 position, bool shift)
    {
        var vp = GetViewport();
        position = UiScale.ToWindow(position);
        vp.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = position, GlobalPosition = position, ShiftPressed = shift });
        vp.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = position, GlobalPosition = position, ShiftPressed = shift });
    }
}
