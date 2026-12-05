using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox;

// Automated checks of energy (roadmap stage 24): single-player tour step and multiplayer test step.
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots), runs after TourLevels: places a burner generator, two poles
    /// and a lamp through the build menu (materials given), fuels the generator, checks the lamp gets
    /// full power, takes a night screenshot "power", removes the fuel and checks 0.
    /// Prints "[auto] power: … ok=…".
    /// </summary>
    async Task TourPower(string dir)
    {
        var p = _world?.Player;
        var inv = _authority?.InventoryOf(NetConst.HostNetId);
        var genDef = BuildingDatabase.Get(PowerRules.BurnerGenerator);
        var poleDef = BuildingDatabase.Get(PowerRules.Pole);
        var lampDef = BuildingDatabase.Get(PowerRules.Lamp);
        if (p == null || inv == null || genDef == null || poleDef == null || lampDef == null)
        {
            GD.Print("[auto] power: setup ok=False (no player, authority or energy buildings)");
            return;
        }
        try
        {
            var flat = FindFlat(p.WorldX - 50, p.WorldZ + 20) ?? (p.WorldX, p.WorldZ);
            _world.TeleportPlayer(Math.Floor(flat.X) + 0.5, Math.Floor(flat.Z) + 0.5);
            _world.Rig.ZoomTo(14f, 50f);
            _world.Rig.SnapToTarget();
            inv.Add("item.planks", 10);
            inv.Add("item.stone", 10);
            inv.Add("item.sticks", 10);
            await Wait(0.6);
            var gen = await MpPlace(genDef);
            var pole1 = await MpPlace(poleDef);
            var lamp = await MpPlace(lampDef);
            if (gen == null || pole1 == null || lamp == null)
            {
                GD.Print($"[auto] power: placing failed gen={gen != null} pole={pole1 != null} lamp={lamp != null} ok=False");
                return;
            }
            // a second pole a few metres away (wires between poles)
            _world.TeleportPlayer(pole1.X + 5.5, pole1.Z + 0.5);
            await Wait(0.3);
            var pole2 = await MpPlace(poleDef);
            _authority.RecomputePower();
            float before = _authority.PowerSatisfaction(lamp);
            gen.Storage = new List<SlotData> { new SlotData { Slot = 0, Item = "item.wood", Count = 5 } };
            _authority.MarkBuildingDirty(gen);
            await Wait(0.8);
            float on = _authority.PowerSatisfaction(lamp);
            string net = PowerInfo.Text(lamp, _session.Buildings.All);
            int wires = GetTree().Root.FindChild("Power", true, false) is PowerView pv ? pv.WireCount : -1;
            GD.Print(Inv($"[auto] power: unfuelled={before:0.00} fuelled={on:0.00} lamp.Power={lamp.Power:0.00} pole2={pole2 != null} wires={wires} '{net}'"));

            var env = GetNodeOrNull<WorldEnvironment>("Environment")?.Environment;
            float bg = env?.BackgroundEnergyMultiplier ?? 1f, amb = env?.AmbientLightEnergy ?? 1f;
            SetTourTime(22.0);
            if (env != null)
            {
                env.BackgroundEnergyMultiplier = 0.08f;
                env.AmbientLightEnergy = 0.12f;
            }
            _world.TeleportPlayer(lamp.X + 2.5, lamp.Z + 2.5);
            _world.Rig.ZoomTo(11f, 40f);
            await Wait(1.2);
            await Shot(dir, "power");
            SetTourTime(10.0);
            if (env != null)
            {
                env.BackgroundEnergyMultiplier = bg;
                env.AmbientLightEnergy = amb;
            }

            gen.Storage.Clear();
            _authority.MarkBuildingDirty(gen);
            await Wait(0.8);
            float off = _authority.PowerSatisfaction(lamp);
            bool ok = before < 0.01f && on > 0.99f && off < 0.01f && net.Contains("100 %");
            GD.Print(Inv($"[auto] power: lamp on={on:0.00} off={off:0.00} ok={ok}"));
        }
        catch (Exception e)
        {
            GD.Print($"[auto] power: failed {e.Message} ok=False");
        }
    }

    /// <summary>
    /// Multiplayer step (roles a/walk), after MpLevels: crafts planks/sticks if needed, places a burner
    /// generator, a pole and a lamp, fuels the generator through a storage transfer and waits for the
    /// lamp's mirrored Building.Power. Prints "[mp] power: lamp=… ok=…".
    /// </summary>
    async Task MpPower()
    {
        try
        {
            var inv = _session.Inventory;
            var defs = new[] { PowerRules.BurnerGenerator, PowerRules.Pole, PowerRules.Lamp }.Select(BuildingDatabase.Get).ToList();
            int Need(string item) => defs.SelectMany(d => d.Cost).Where(c => c.Item == item).Sum(c => c.Amount);
            // craft planks and sticks in rounds (a round can fall short when wood runs out)
            // (all three together: each alone may be affordable while the sum is not)
            for (int round = 0; round < 3 && InGame && !defs.SelectMany(d => d.Cost).All(c => inv.Count(c.Item) >= Need(c.Item)); round++)
            {
                int planks = Math.Max(0, (Need("item.planks") - inv.Count("item.planks") + 1) / 2);
                int sticks = Math.Max(0, (Need("item.sticks") - inv.Count("item.sticks") + 1) / 2);
                if (inv.Count("item.wood") < planks + sticks + 1) await MpGather();
                if (!InGame) return;
                if (planks > 0) _session.Actions.Send(new CraftCommand("recipe.planks", planks));
                if (sticks > 0) _session.Actions.Send(new CraftCommand("recipe.sticks", sticks));
                await WaitFor(() => !InGame || (inv.Count("item.planks") >= Need("item.planks") && inv.Count("item.sticks") >= Need("item.sticks")), 4 * (planks + sticks) + 4);
            }
            if (!InGame) return;
            var gen = await MpPlace(defs[0]);
            var pole = await MpPlace(defs[1]);
            var lamp = await MpPlace(defs[2]);
            if (gen == null || pole == null || lamp == null)
            {
                GD.Print(Inv($"[mp] power: placing failed gen={gen != null} pole={pole != null} lamp={lamp != null} inv={InventoryText(inv.ToData())} ok=False"));
                return;
            }
            int slot = -1;
            for (int i = 0; i < inv.SlotCount; i++)
                if (inv[i].Item == "item.wood" || inv[i].Item == "item.sticks" || inv[i].Item == "item.planks") { slot = i; break; }
            if (slot < 0)
            {
                GD.Print("[mp] power: no fuel in the inventory ok=False");
                return;
            }
            _session.Actions.Send(new StorageTransferCommand(gen.Id, true, slot, -1, 1));
            float Lamp() => _session.Buildings.Get(lamp.Id)?.Power ?? 0f;
            await WaitFor(() => !InGame || Lamp() > 0.99f, 5);
            GD.Print(Inv($"[mp] power: lamp={Lamp():0.00} ok={Lamp() > 0.99f}"));
        }
        catch (Exception e)
        {
            GD.Print($"[mp] power: failed {e.Message} ok=False");
        }
    }

    readonly Dictionary<long, float> _seenLamps = new();

    /// <summary>MP sample loop: logs the power of every lamp in the mirrored/host store when it changes ("[mp] seen-lamp").</summary>
    void LogSeenLamps()
    {
        var store = _session?.Buildings;
        if (store == null) return;
        foreach (var b in store.All.Where(b => b.Def == PowerRules.Lamp))
        {
            if (_seenLamps.TryGetValue(b.Id, out var old) && Math.Abs(old - b.Power) < 0.01f) continue;
            _seenLamps[b.Id] = b.Power;
            GD.Print(Inv($"[mp] seen-lamp id={b.Id} power={b.Power:0.00} owner={b.Owner}"));
        }
    }
}
