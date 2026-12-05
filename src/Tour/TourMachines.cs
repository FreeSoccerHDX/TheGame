using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

// Machines (roadmap stage 23): opening the machine window and the single-player tour step.
public partial class Main
{
    /// <summary>Opens the inventory and the machine window of a machine building (Main.OnBuildingUsed).</summary>
    void OpenMachine(long buildingId)
    {
        if (!_hud.Inventory.IsOpen) _hud.Inventory.Toggle(_session.Inventory);
        _hud.Storage.Close();
        StationWindow.Find(_hud)?.Close();
        MachineWindow.OpenFor(_hud, _session, buildingId);
    }

    /// <summary>
    /// Tour step (--shots), runs after TourLevels: places a furnace and a saw next to the player through
    /// the store, fills them through the machine window path (Shift+click on inventory slots), waits for
    /// bricks and planks, takes the screenshot "machines". Prints "[auto] machines: … ok=…".
    /// </summary>
    async Task TourMachines(string dir)
    {
        var p = _world.Player;
        var inv = _session.Inventory;
        var store = _session.Buildings;
        var placed = new List<Building>();
        MachineWindow window = null;
        try
        {
            double fx = p.WorldX, fz = p.WorldZ;
            int cx = (int)Math.Floor(fx), cz = (int)Math.Floor(fz);
            _world.Rig.ZoomTo(14f, 48f);
            inv.Add("item.stone", 6);
            inv.Add("item.wood", 6);
            Building Put(string def, int x, int z)
            {
                var b = store.Add(new Building { Def = def, X = x, Z = z, Rotation = 0, Owner = "tour" });
                _authority?.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
                placed.Add(b);
                return b;
            }
            var furnace = Put("building.furnace", cx + 1, cz - 3);
            var saw = Put("building.saw", cx - 2, cz - 2);
            await Frames(3);

            int SlotOf(string item) => Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => inv[i].Item == item);

            // Furnace: wood as fuel first (empty fuel slot), then stone as input.
            p.RaiseBuildingUsed(furnace);
            await Frames(3);
            window = _hud.GetNodeOrNull<MachineWindow>("Machine");
            bool opened = window != null && window.IsOpen && window.BuildingId == furnace.Id && _hud.Inventory.IsOpen;
            window?.PutFromInventory(SlotOf("item.wood"));
            await Frames(3);
            window?.PutFromInventory(SlotOf("item.stone"));
            await Frames(3);
            GD.Print($"[auto] machines: furnace open+fill ok={opened && furnace.Machine?.Input?.Count > 0} (window {opened}, input {InventoryText(furnace.Machine?.Input)}, fuel {InventoryText(furnace.Machine?.Fuel)})");
            await WaitUntil(() => (furnace.Machine?.Output?.Sum(s => s.Item == "item.stone_brick" ? s.Count : 0) ?? 0) >= 2, 14);
            int bricks = furnace.Machine?.Output?.Where(s => s.Item == "item.stone_brick").Sum(s => s.Count) ?? 0;
            await Shot(dir, "machines");
            GD.Print($"[auto] machines: furnace produced {bricks} item.stone_brick ok={bricks >= 2} (status {furnace.Machine?.Status})");

            // Saw: wood in, planks out, taken back by a click on the output slot.
            window?.Close();
            p.RaiseBuildingUsed(saw);
            await Frames(3);
            window = _hud.GetNodeOrNull<MachineWindow>("Machine");
            inv.Add("item.wood", 2);
            window?.PutFromInventory(SlotOf("item.wood"));
            await WaitUntil(() => (saw.Machine?.Output?.Sum(s => s.Count) ?? 0) >= 6, 16); // 0.15: 10 s per log
            int planksBefore = inv.Count("item.planks");
            window?.Take(MachineSlots.Output, 0);
            await Frames(3);
            int gained = inv.Count("item.planks") - planksBefore;
            GD.Print($"[auto] machines: saw produced {saw.Machine?.Produced} units, took {gained} item.planks ok={gained >= 6}");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] machines failed: {e}");
            GD.Print($"[auto] machines: exception ok=False {e.Message}");
        }
        finally
        {
            window?.Close();
            _hud.Inventory.Close();
            foreach (var b in placed)
            {
                store.Remove(b.Id);
                _authority?.Sink?.Broadcast(new BuildingRemovedEvent(b.Id, 0));
            }
            _world.Rig.ZoomTo(16f, 50f);
        }
    }

    /// <summary>
    /// Multiplayer step (roles a/walk, after MpLevels): gets saw materials (wood from a tree, stone from a
    /// rock, planks by hand), places a saw, puts wood in with MachineTransferCommand, waits for planks in
    /// the machine output (mirror), takes them and prints "[mp] machine: building.saw produced n item.planks ok=…".
    /// </summary>
    async Task MpMachines()
    {
        var p = _world.Player;
        var inv = _session.Inventory;
        try
        {
            var sawDef = BuildingDatabase.Get("building.saw");
            if (sawDef == null)
            {
                GD.Print("[mp] machine: none produced 0 item.planks ok=False (saw data missing)");
                return;
            }
            int Need(string item) => sawDef.Cost.Where(c => c.Item == item).Sum(c => c.Amount);
            int woodNeed = (Math.Max(0, Need("item.planks") - inv.Count("item.planks")) + 1) / 2 + 2
                + (Math.Max(0, Need("item.sticks") - inv.Count("item.sticks")) + 1) / 2; // sticks are carved from wood
            if (inv.Count("item.wood") < woodNeed)
            {
                var tree = FindNode(p.WorldX, p.WorldZ, n => n.IsTree && !_session.Changes.IsDepleted(n.Id), 80);
                if (tree != null && p.StartGathering(tree))
                {
                    await WaitFor(() => !InGame || !p.IsGathering || inv.Count("item.wood") >= woodNeed, 30);
                    if (InGame && p.IsGathering) p.StopGathering();
                }
            }
            // Rocks near the earlier steps may be used up: try up to three, farther out.
            for (int attempt = 0; attempt < 3 && InGame && inv.Count("item.stone") < Need("item.stone"); attempt++)
            {
                var rock = FindNode(p.WorldX, p.WorldZ, n => !n.IsTree && !_session.Changes.IsDepleted(n.Id), 80 + attempt * 60);
                if (rock == null || !p.StartGathering(rock)) continue;
                await WaitFor(() => !InGame || !p.IsGathering || inv.Count("item.stone") >= Need("item.stone"), 25);
                if (InGame && p.IsGathering) p.StopGathering();
            }
            // Sticks only drop now and then from trees: carve the missing ones from wood.
            int sticksMissing = Need("item.sticks") - inv.Count("item.sticks");
            if (sticksMissing > 0 && InGame)
            {
                int carve = (sticksMissing + 1) / 2;
                _session.Actions.Send(new CraftCommand("recipe.sticks", carve));
                await WaitFor(() => !InGame || inv.Count("item.sticks") >= Need("item.sticks"), carve * (RecipeDatabase.Get("recipe.sticks")?.CraftSeconds ?? 2) + 6);
            }
            int missing = Need("item.planks") - inv.Count("item.planks");
            if (missing > 0 && InGame)
            {
                int units = (missing + 1) / 2;
                _session.Actions.Send(new CraftCommand("recipe.planks", units));
                await WaitFor(() => !InGame || inv.Count("item.planks") >= Need("item.planks"), units * (RecipeDatabase.Get("recipe.planks")?.CraftSeconds ?? 4) + 6);
            }
            if (!InGame) return;
            var saw = await MpPlace(sawDef);
            if (saw == null || inv.Count("item.wood") < 1)
            {
                GD.Print($"[mp] machine: building.saw produced 0 item.planks ok=False (placed {saw != null}, player level {p.Level}, inv={InventoryText(inv.ToData())})");
                return;
            }
            int woodSlot = Enumerable.Range(0, inv.SlotCount).First(i => inv[i].Item == "item.wood");
            _session.Actions.Send(new MachineTransferCommand(saw.Id, (int)MachineSlots.Input, true, woodSlot, -1, 0));
            int Out() => _session.Buildings.Get(saw.Id)?.Machine?.Output?.Where(s => s.Item == "item.planks").Sum(s => s.Count) ?? 0;
            await WaitFor(() => !InGame || Out() >= 6, 22); // 0.15: 10 s per log
            int produced = Out();
            int before = inv.Count("item.planks");
            var outSlot = _session.Buildings.Get(saw.Id)?.Machine?.Output?.FirstOrDefault(s => s.Item == "item.planks");
            if (outSlot != null) _session.Actions.Send(new MachineTransferCommand(saw.Id, (int)MachineSlots.Output, false, outSlot.Slot, -1, 0));
            await WaitFor(() => !InGame || inv.Count("item.planks") > before, 5);
            int taken = inv.Count("item.planks") - before;
            GD.Print($"[mp] machine: building.saw produced {produced} item.planks ok={produced >= 6 && taken >= 6} (#{saw.Id}, taken {taken}, status {_session.Buildings.Get(saw.Id)?.Machine?.Status})");
        }
        catch (Exception e)
        {
            GD.PushError($"[mp] machines failed: {e}");
            GD.Print($"[mp] machine: failed ok=False {e.Message}");
        }
    }
}
