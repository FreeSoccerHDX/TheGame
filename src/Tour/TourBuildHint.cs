using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;

namespace ModularSandbox;

// 0.13: tour step "buildhint": the placement hint beside the mouse and the "Mehr ▾" resource bar list.
public partial class Main
{
    /// <summary>
    /// Single-player tour step "buildhint": (1) build mode with a chest over the hero's own cell: the hint
    /// beside the mouse shows exactly the placement problem in red (screenshot "build_hint_blocked");
    /// (2) a free spot beyond the reach shows the orange far-spot hint (0.15); a free spot in reach shows none.
    /// (3) the resource bar's "Mehr ▾" toggle sits right of the bar resources and unfolds only the stockpile
    /// entries the bar does not show (screenshot "bar_more"); a second click folds it. Prints "[auto] buildhint: … ok=…".
    /// </summary>
    async Task TourBuildHint(string dir)
    {
        var p = _world?.Player;
        var inv = _authority?.InventoryOf(NetConst.HostNetId);
        var menu = _hud.Build;
        var bar = _hud.Resources;
        var chestDef = BuildingDatabase.Get("building.chest");
        if (p == null || inv == null || chestDef == null || _authority.Village == null)
        {
            GD.Print("[auto] buildhint: setup ok=False (no player, authority, village or chest)");
            return;
        }
        var rig = _world.Rig;
        try
        {
            // 1) Blocked spot: a chest stands there. 0.40: the hero on the spot himself is no obstacle any more, he walks out first.
            var flat = FindFlat(p.WorldX - 50, p.WorldZ + 40) ?? (p.WorldX, p.WorldZ);
            _world.TeleportPlayer(Math.Floor(flat.X) + 0.5, Math.Floor(flat.Z) + 0.5);
            rig.ZoomTo(22f, 55f);
            rig.SnapToTarget();
            foreach (var c in chestDef.Cost) inv.Add(c.Item, c.Amount * 2);
            await Wait(0.6);
            menu.Open();
            menu.Select(chestDef.Id);
            while (menu.BuildRotation != 0) menu.Rotate();
            int px = (int)Math.Floor(p.WorldX), pz = (int)Math.Floor(p.WorldZ);
            var pointer = CellScreen(chestDef, px, pz, 0);
            menu.PointerOverride = pointer;
            await Wait(0.2);
            await Frames(2);
            bool ownFree = menu.Problem == null && menu.CursorHintText == "";
            var blocker = _session.Buildings.Add(new Building { Def = chestDef.Id, X = px, Z = pz, Team = VillageRules.DefaultTeam, Owner = "test" });
            await Wait(1.2); // he steps out of it, the camera follows
            rig.SnapToTarget();
            await Frames(2);
            menu.PointerOverride = pointer = CellScreen(chestDef, px, pz, 0);
            await Wait(0.2);
            await Frames(2);
            string problem = menu.Problem, hint = menu.CursorHintText;
            var rect = menu.CursorHintRect;
            bool beside = rect.Size.X > 0 && rect.Position.X > pointer.X && rect.Position.X - pointer.X < 60 && Math.Abs(rect.Position.Y - pointer.Y) < 40
                          && !rect.HasPoint(pointer);
            await Shot(dir, "build_hint_blocked");
            _session.Buildings.Remove(blocker.Id);
            GD.Print($"[auto] buildhint: the hero himself is no obstacle {ownFree}, blocked spot problem '{problem}', hint '{hint}' red {menu.CursorHintBlocked}, beside the cursor {beside} ({rect.Position - pointer}) ok={ownFree && problem != null && hint == problem && menu.CursorHintBlocked && beside}");

            // 2) Far free spot: neutral info; a free spot in reach: no hint.
            string farHint = "";
            bool farInfo = false;
            (int X, int Z)? far = null;
            for (int k = 0; k < 8 && far == null; k++)
            {
                double a = k * Math.PI / 4;
                far = FarFreeCell(chestDef, px + (int)Math.Round(Math.Cos(a) * 13), pz + (int)Math.Round(Math.Sin(a) * 9));
                if (far is { } f && menu.CheckPlacement(chestDef, f.X, f.Z, 0) != BuildRules.TextTooFar) far = null;
            }
            if (far is { } ff)
            {
                menu.PointerOverride = CellScreen(chestDef, ff.X, ff.Z, 0);
                await Wait(0.2);
                await Frames(2);
                farHint = menu.CursorHintText;
                farInfo = !menu.CursorHintBlocked && menu.CursorHintFar; // 0.15: orange, not red
            }
            string nearHint = "?";
            if (FreeCell(chestDef, px + 2, pz + 2) is { } near)
            {
                menu.PointerOverride = CellScreen(chestDef, near.X, near.Z, 0);
                await Wait(0.2);
                await Frames(2);
                nearHint = menu.CursorHintText;
            }
            GD.Print($"[auto] buildhint: far spot {far} hint '{farHint}' orange {farInfo}, free spot in reach hint '{nearHint}' ok={farHint == BuildMenu.TextFarHint && farInfo && nearHint == ""}");
            menu.PointerOverride = null;
            menu.Close();
            await Frames(2);
            bool hiddenAfter = menu.CursorHintText == "";

            // 3) Resource bar: "Mehr ▾" right of the bar resources, the list shows only the extra entries.
            int team = VillageRules.DefaultTeam;
            _authority.Village.Add(team, "item.sapling_broadleaf", 4);
            _authority.Village.Add(team, "item.bread", 3);
            _authority.Village.Add(team, "item.wood", 5);
            await Frames(3);
            var more = bar.MoreRect;
            var planks = bar.GetNodeOrNull<Control>("Panel")?.FindChild("Entry_*planks", true, false) as Control;
            var age = bar.GetNodeOrNull<Control>("Panel")?.FindChild("Age", true, false) as Control;
            bool placed = planks != null && age != null && more.Position.X > planks.GetGlobalRect().End.X && more.End.X < age.GetGlobalRect().Position.X;
            Click(more.GetCenter());
            await Frames(3);
            bool open = bar.Expanded && bar.MoreText == "Weniger ▴";
            var extras = bar.ExtraKeys.ToList();
            bool onlyExtras = extras.Count > 0 && !extras.Any(k => VillageRules.BarKeys.Contains(k))
                              && extras.Contains("item.sapling_broadleaf") && extras.Contains("item.bread");
            var list = bar.ListRect;
            bool attached = list.Size.X > 0 && Math.Abs(list.Position.Y - bar.PanelRect.End.Y) < 12 && Math.Abs(list.Position.X - bar.PanelRect.Position.X) < 2;
            await Shot(dir, "bar_more");
            Click(bar.MoreRect.GetCenter());
            await Frames(3);
            bool closed = !bar.Expanded && bar.MoreText == "Mehr ▾";
            GD.Print($"[auto] buildhint: toggle right of the bar resources {placed}, opens {open}, extras [{string.Join(", ", extras)}] only extras {onlyExtras}, attached below {attached}, closes {closed}, hint hidden after closing the menu {hiddenAfter} ok={placed && open && onlyExtras && attached && closed && hiddenAfter}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] buildhint: failed {e.Message} ok=False");
        }
        finally
        {
            menu.PointerOverride = null;
            menu.Close();
            bar.SetExpanded(false);
            rig.ReturnToHero();
        }
    }
}
