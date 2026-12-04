using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;

namespace ModularSandbox;

// Automated checks of conveyor belts and inserters (roadmap stage 25): tour step and multiplayer step.
public partial class Main
{
    /// <summary>
    /// Places a row facing east (rotation 1) through the build menu: defs[i] at (x0 + i, z). Finds a
    /// start cell near the player where every cell is free. Returns the placed buildings (null entries
    /// for failures) or null when no row fits.
    /// </summary>
    async Task<List<Building>> PlaceConveyorRow(BuildingDef[] defs, BuildingStore store)
    {
        var p = _world.Player;
        var menu = _hud.Build;
        int px = (int)Math.Floor(p.WorldX), pz = (int)Math.Floor(p.WorldZ);
        // Fresh selection: the menu may still hold a level from an earlier step (cellar chest on −1).
        menu.Open();
        menu.Select(defs[0].Id);
        (int X, int Z)? start = null;
        for (int r = 0; r <= 4 && start == null; r++)
        for (int dz = -r; dz <= r && start == null; dz++)
        for (int dx = -r; dx <= r && start == null; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != r) continue;
            int x0 = px - defs.Length / 2 + dx, z0 = pz + 1 + dz;
            if (Enumerable.Range(0, defs.Length).All(i => menu.CheckPlacement(defs[i], x0 + i, z0, 1) == null)) start = (x0, z0);
        }
        if (start is not { } s) return null;
        var placed = new List<Building>();
        menu.Open();
        for (int i = 0; i < defs.Length; i++)
        {
            menu.Select(defs[i].Id);
            while (menu.BuildRotation != 1) menu.Rotate();
            int x = s.X + i;
            string problem = menu.PlaceAt(x, s.Z);
            if (problem != null) GD.Print($"[conveyor] place {defs[i].Id} at ({x}, {s.Z}): {problem}");
            await WaitFor(() => !InGame || store.All.Any(b => b.Def == defs[i].Id && b.X == x && b.Z == s.Z), 4);
            placed.Add(store.All.FirstOrDefault(b => b.Def == defs[i].Id && b.X == x && b.Z == s.Z));
        }
        menu.SetMode(BuildMenu.Mode.None);
        menu.Close();
        return placed;
    }

    /// <summary>Places defs in a line from (x0, z0) along Front(rot), all facing rot; null entries for failures.</summary>
    async Task<List<Building>> PlaceConveyorLine(BuildingDef[] defs, int x0, int z0, int rot, BuildingStore store)
    {
        var menu = _hud.Build;
        var (fx, fz) = LevelRules.Front(rot);
        var placed = new List<Building>();
        menu.Open();
        for (int i = 0; i < defs.Length; i++)
        {
            menu.Select(defs[i].Id);
            while (menu.BuildRotation != rot) menu.Rotate();
            int x = x0 + fx * i, z = z0 + fz * i;
            menu.PlaceAt(x, z);
            await WaitFor(() => !InGame || store.All.Any(b => b.Def == defs[i].Id && b.X == x && b.Z == z), 4);
            placed.Add(store.All.FirstOrDefault(b => b.Def == defs[i].Id && b.X == x && b.Z == z));
        }
        menu.SetMode(BuildMenu.Mode.None);
        menu.Close();
        return placed;
    }

    static int StoredCount(Building b) => b?.Storage?.Where(x => !string.IsNullOrEmpty(x.Item)).Sum(x => x.Count) ?? 0;

    /// <summary>
    /// Single-player tour step (--shots), after TourLevels: chest A (with items) → inserter → 4 belts
    /// → chest B placed through the build menu, waits until the items arrive in B. Screenshot
    /// "conveyors", prints "[auto] conveyors: … ok=…".
    /// </summary>
    async Task TourConveyors(string dir)
    {
        var p = _world?.Player;
        var inv = _authority?.InventoryOf(NetConst.HostNetId);
        var chest = BuildingDatabase.Get("building.chest");
        var belt = BuildingDatabase.Get(ConveyorRules.Belt);
        var ins = BuildingDatabase.Get(ConveyorRules.Inserter);
        if (p == null || inv == null || chest == null || belt == null || ins == null)
        {
            GD.Print("[auto] conveyors: setup ok=False (no player, authority or conveyor buildings)");
            return;
        }
        try
        {
            var flat = FindFlat(p.WorldX - 40, p.WorldZ + 20) ?? (p.WorldX, p.WorldZ);
            _world.TeleportPlayer(Math.Floor(flat.X) + 0.5, Math.Floor(flat.Z) + 0.5);
            _world.Rig.ZoomTo(11f, 55f);
            _world.Rig.SnapToTarget();
            inv.Add("item.planks", 20);
            inv.Add("item.sticks", 2);
            await Wait(0.6);
            var row = await PlaceConveyorRow(new[] { chest, ins, belt, belt, belt, belt, chest }, _session.Buildings);
            if (row == null || row.Any(b => b == null))
            {
                GD.Print($"[auto] conveyors: placed {row?.Count(b => b != null) ?? 0}/7 ok=False");
                return;
            }
            var a = _authority.Buildings.Get(row[0].Id);
            var bEnd = _authority.Buildings.Get(row[6].Id);
            int put = _authority.InsertInto(a, "item.stone", 3) + _authority.InsertInto(a, "item.wood", 2);
            await WaitFor(() => _session.Buildings.All.Any(b => b.Def == belt.Id && b.Belt?.Count > 0), 4);
            await Wait(0.4);
            await Shot(dir, "conveyors");
            bool arrived = await WaitFor(() => StoredCount(_authority.Buildings.Get(bEnd.Id)) == put, 15);
            await Wait(0.4);
            int inB = StoredCount(_session.Buildings.Get(bEnd.Id));
            GD.Print($"[auto] conveyors: put {put} into chest #{a.Id}, chest #{bEnd.Id} holds {inB} (mirror) ok={arrived && put == 5 && inB == put}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] conveyors: exception {e.Message} ok=False");
        }
    }

    /// <summary>
    /// Multiplayer step of client "a" (after MpLevels): crafts planks/sticks if needed, places chest →
    /// inserter → 2 belts → chest with the build menu (server rules), puts items into the first chest
    /// with StorageTransferCommand and waits until they arrive in the last chest. Prints
    /// "[mp] conveyor: moved n ok=…". At most about 40 s.
    /// </summary>
    async Task MpConveyors()
    {
        string detail = "";
        int moved = 0;
        bool ok = false;
        try
        {
            var inv = _session.Inventory;
            var chest = BuildingDatabase.Get("building.chest");
            var belt = BuildingDatabase.Get(ConveyorRules.Belt);
            var ins = BuildingDatabase.Get(ConveyorRules.Inserter);
            var defs = new[] { chest, ins, belt, belt, chest };
            int needPlanks = defs.SelectMany(d => d.Cost).Where(c => c.Item == "item.planks").Sum(c => c.Amount);
            int needSticks = defs.SelectMany(d => d.Cost).Where(c => c.Item == "item.sticks").Sum(c => c.Amount);
            // Wood for the missing planks and sticks (2 per wood by hand): fell a tree first when short.
            int woodNeed = Math.Max(0, (needPlanks - inv.Count("item.planks") + 1) / 2) + Math.Max(0, (needSticks - inv.Count("item.sticks") + 1) / 2);
            for (int tries = 0; tries < 2 && InGame && inv.Count("item.wood") < woodNeed; tries++) await MpGather();
            // Thin inventory: start at an existing 1×1 chest nearby (saves one chest), else craft.
            var p = _world.Player;
            var near = _session.Buildings.All.Where(b => b.Def == chest.Id && b.Level == 0)
                .OrderBy(b => Math.Abs(b.X + 0.5 - p.WorldX) + Math.Abs(b.Z + 0.5 - p.WorldZ)).Take(4).ToList();
            var chainDefs = new[] { ins, belt, belt, chest };
            foreach (var c0 in near)
            {
                if (inv.Count("item.planks") >= needPlanks || !InGame) break;
                for (int rot = 0; rot < 4; rot++)
                {
                    var (fx, fz) = LevelRules.Front(rot);
                    if (!Enumerable.Range(0, 4).All(i => _hud.Build.CheckPlacement(chainDefs[i], c0.X + fx * (i + 1), c0.Z + fz * (i + 1), rot) == null)) continue;
                    var line = await PlaceConveyorLine(chainDefs, c0.X + fx, c0.Z + fz, rot, _session.Buildings);
                    if (line.Any(b => b == null))
                    {
                        detail = $"line at chest #{c0.Id}: placed {line.Count(b => b != null)}/4";
                        return;
                    }
                    await MpConveyorTransfer(c0, line[3], inv, r => (moved, ok, detail) = r);
                    return;
                }
            }
            for (int round = 0; round < 3 && InGame; round++)
            {
                int planks = Math.Max(0, (needPlanks - inv.Count("item.planks") + 1) / 2);
                int sticks = Math.Max(0, (needSticks - inv.Count("item.sticks") + 1) / 2);
                if (planks + sticks == 0) break;
                planks = Math.Min(planks, inv.Count("item.wood"));
                if (planks > 0) _session.Actions.Send(new CraftCommand("recipe.planks", planks));
                sticks = Math.Min(sticks, Math.Max(0, inv.Count("item.wood") - planks));
                if (sticks > 0) _session.Actions.Send(new CraftCommand("recipe.sticks", sticks));
                await WaitFor(() => !InGame || (inv.Count("item.planks") >= needPlanks && inv.Count("item.sticks") >= needSticks), 4 * (planks + sticks) + 4);
            }
            if (!InGame) return;
            var row = await PlaceConveyorRow(defs, _session.Buildings);
            if (row == null || row.Any(b => b == null))
            {
                detail = $"placed {row?.Count(b => b != null) ?? 0}/5 inv={InventoryText(inv.ToData())}";
                return;
            }
            await MpConveyorTransfer(row[0], row[4], inv, r => (moved, ok, detail) = r);
        }
        catch (Exception e)
        {
            detail = "exception " + e.Message;
        }
        finally
        {
            if (InGame || detail != "") GD.Print($"[mp] conveyor: moved {moved} ok={ok} ({detail})");
        }
    }

    /// <summary>Puts up to 3 items into chest <paramref name="first"/> and waits until they arrive in <paramref name="last"/>.</summary>
    async Task MpConveyorTransfer(Building first, Building last, Inventory inv, Action<(int, bool, string)> result)
    {
        int moved = 0;
        bool ok = false;
        string detail;
        {
            var row = new[] { first, null, null, null, last };
            int before = StoredCount(_session.Buildings.Get(last.Id));
            // Items for the first chest: wood, else stone, else planks.
            string item = new[] { "item.wood", "item.stone", "item.planks" }.FirstOrDefault(i => inv.Count(i) > 0);
            var slots = inv.ToData();
            var slot = item == null ? null : slots.FirstOrDefault(s => s.Item == item);
            if (slot == null)
            {
                result((0, false, "nothing to put in"));
                return;
            }
            int count = Math.Min(3, slot.Count);
            _session.Actions.Send(new StorageTransferCommand(row[0].Id, true, slot.Slot, -1, count));
            // Items already in the first chest travel too; wait until at least count new ones arrived.
            bool arrived = await WaitFor(() => !InGame || StoredCount(_session.Buildings.Get(last.Id)) - before >= count, 25);
            moved = StoredCount(_session.Buildings.Get(last.Id)) - before;
            ok = arrived && moved >= count;
            detail = $"{count} {item} into chest #{first.Id}, {moved} arrived in #{last.Id}";
        }
        result((moved, ok, detail));
    }
}
