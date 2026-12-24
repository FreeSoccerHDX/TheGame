using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.32 (agent B, playtest feedback): the Holzgenerator – 16 kW (0.49, 10 before), fuel lit at once (no take-out exploit), burn bar and
// time left in its window, "Aktiviert / Deaktiviert", upgrades (24 kW). Single-player tour step "generator" and the
// multiplayer step (group "generator").
public partial class Main
{
    /// <summary>
    /// Tour step "generator": places a generator, a pole and a lamp on free ground, puts 3 logs in (one is lit at
    /// once), takes the stored ones out again (the lamp stays lit), opens the window (burn bar runs down, screenshots
    /// at 1600×900 and 1280×720), switches it off and on with the button, upgrades it to level 2 (24 kW) and removes
    /// everything again. Prints "[auto] generator: … ok=…".
    /// </summary>
    async Task TourGenerator(string dir)
    {
        var p = _world?.Player;
        var inv = _authority?.InventoryOf(NetConst.HostNetId);
        var genDef = BuildingDatabase.Get(PowerRules.BurnerGenerator);
        var poleDef = BuildingDatabase.Get(PowerRules.Pole);
        var lampDef = BuildingDatabase.Get(PowerRules.Lamp);
        if (p == null || inv == null || genDef == null || poleDef == null || lampDef == null || _hud?.Storage == null)
        {
            GD.Print("[auto] generator: setup ok=False (no player, authority or energy buildings)");
            return;
        }
        var placed = new List<Building>();
        var window = GetWindow();
        var oldSize = window.Size;
        List<SlotData> bag0 = null;
        try
        {
            bag0 = EmptyPackOfGoods(inv); // 0.49: with a full backpack the three logs of the check found no room
            // Costs: the hero pays (the placement check wants them first); the stockpile gets them too for sites.
            int team0 = VillageRules.DefaultTeam;
            foreach (var c in genDef.Cost.Concat(poleDef.Cost).Concat(lampDef.Cost))
            {
                inv.Add(c.Item, c.Amount);
                if (_session.Village != null) _authority.VillageDeposit(team0, c.Item, c.Amount);
            }
            // Near the own town centre when there is a village (building may need it), else near the hero.
            var tc = _session.Buildings.All.Where(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == VillageRules.DefaultTeam)
                .OrderBy(b => (b.X - p.WorldX) * (b.X - p.WorldX) + (b.Z - p.WorldZ) * (b.Z - p.WorldZ)).FirstOrDefault();
            var tcf = tc?.GetFootprint();
            // 0.49: away from other power buildings, so the network holds only this generator, its pole and its lamp.
            var open = GroundWhere(genDef, tcf?.CenterX + 20 ?? p.WorldX + 30, tcf?.CenterZ - 16 ?? p.WorldZ - 20, 5, 260, (x, z) => NoPowerNear(x, z, 30));
            if (open is not { } o)
            {
                double qx = tcf?.CenterX + 20 ?? p.WorldX + 30, qz = tcf?.CenterZ - 16 ?? p.WorldZ - 20;
                GD.Print($"[auto] generator: no open ground ({_hud.Build.CheckPlacement(genDef, (int)qx, (int)qz, 0, true, 0)}) ok=False");
                return;
            }
            int ox = (int)Math.Floor(o.X), oz = (int)Math.Floor(o.Z);
            _world.TeleportPlayer(ox + 0.5, oz - 2.5);
            _world.Rig.ZoomTo(14f, 50f);
            _world.Rig.SnapToTarget();
            await Wait(0.6);
            var menu = _hud.Build;
            async Task<Building> Place(BuildingDef def, int x, int z)
            {
                menu.Open();
                menu.Select(def.Id);
                await Frames(2);
                string problem = menu.PlaceAt(x, z);
                await Frames(3);
                menu.Close();
                await WaitFor(() => _session.Buildings.All.Any(q => q.Def == def.Id && q.X == x && q.Z == z), 3);
                var b = _session.Buildings.All.FirstOrDefault(q => q.Def == def.Id && q.X == x && q.Z == z);
                if (b == null) GD.Print($"[auto] generator: {def.Id} not placed at {x},{z}: {problem}");
                if (b != null && b.Construction != null) _authority.AddBuildWork(b.Id, 1000);
                return b;
            }
            var gen = await Place(genDef, ox, oz);
            var pole = await Place(poleDef, ox + 2, oz);
            var lamp = await Place(lampDef, ox + 4, oz);
            // 0.37: the spot was checked for the generator only; a lamp cell taken (a worker passing, a sapling) tries beside it
            foreach (var (lx, lz) in new[] { (ox + 4, oz + 1), (ox + 4, oz - 1), (ox + 5, oz), (ox + 3, oz + 2) })
                if (lamp == null && _hud.Build.CheckPlacement(lampDef, lx, lz, 0, true, 0) == null) lamp = await Place(lampDef, lx, lz);
            foreach (var b in new[] { gen, pole, lamp }) if (b != null) placed.Add(b);
            if (gen == null || pole == null || lamp == null)
            {
                GD.Print($"[auto] generator: placing failed gen={gen != null} pole={pole != null} lamp={lamp != null} ok=False");
                return;
            }
            _authority.RecomputePower();
            bool linked = PowerRules.Networks(new[] { gen, pole, lamp }).Count == 1;

            // 1) 3 logs in: one burns at once, two wait in the storage.
            int woodBefore = inv.Count("item.wood");
            inv.Add("item.wood", 3);
            int Slot(string item) => Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => inv[i].Item == item, -1);
            _session.Actions.Send(new StorageTransferCommand(gen.Id, true, Slot("item.wood"), -1, 3));
            await Wait(0.5);
            bool lit = gen.BurnItem == "item.wood" && GameAuthority.StoredCount(gen, "item.wood") == 2;
            // 2) The two stored logs out again: the burning one stays, the lamp stays lit.
            int slot = gen.Storage?.FirstOrDefault(s => s != null && s.Count > 0)?.Slot ?? -1;
            if (slot >= 0) _session.Actions.Send(new StorageTransferCommand(gen.Id, false, slot, -1, 0));
            await Wait(0.8);
            bool exploit = gen.BurnItem == "item.wood" && gen.Power > 0.99f && GameAuthority.StoredCount(gen, "item.wood") == 0
                           && inv.Count("item.wood") == woodBefore + 2 && _authority.PowerSatisfaction(lamp) > 0.99f;
            GD.Print(Inv($"[auto] generator: placed #{gen.Id} linked={linked} lit={lit} burn={gen.BurnItem} {gen.BurnLeft:0.0}s, stored taken out: lamp={_authority.PowerSatisfaction(lamp):0.00} inv wood +{inv.Count("item.wood") - woodBefore} ok={linked && lit && exploit}"));
            _session.Actions.Send(new StorageTransferCommand(gen.Id, true, Slot("item.wood"), -1, 2)); // back in for the window
            await Wait(0.4);

            // 3) The window: bar and time left, running down.
            var gf = gen.GetFootprint();
            _world.TeleportPlayer(gf.CenterX, gf.Z0 - 1.5);
            await Frames(2);
            UseBuildingNow(gen);
            await Wait(0.6);
            var section = PowerSection.Last;
            bool shown = _hud.Storage.IsOpen && section?.BuildingId == gen.Id && section.FuelVisible;
            double v0 = section?.BurnValue ?? -1;
            await Wait(2.0);
            double v1 = section?.BurnValue ?? -1;
            string text = section?.BurnText ?? "";
            bool bar = shown && v0 > 0 && v1 < v0 && text.Contains("Brennt: Holz") && text.Contains("Vorrat im Fach") && text.Contains("16 kW");
            await Shot(dir, "generator_window");
            window.Size = new Vector2I(1280, 720);
            await Wait(0.5);
            var screen = GetViewport().GetVisibleRect().Size;
            var r = _hud.Storage.PanelRect;
            bool fits = r.Position.Y >= 0 && r.End.Y <= screen.Y + 0.5f && r.Position.X >= 0;
            await Shot(dir, "generator_window_720p");
            window.Size = oldSize;
            await Wait(0.4);
            GD.Print(Inv($"[auto] generator: window shown={shown} bar {v0:0.000} -> {v1:0.000} '{text.Replace('\n', '|')}' 720p fits={fits} ok={bar && fits}"));

            // 4) "Deaktiviert" with the button: no power, fuel kept; "Aktiviert" again.
            float left = gen.BurnLeft;
            float supplyOn = _authority.PowerNetwork(lamp).Supply;
            section?.ToggleButton.EmitSignal(BaseButton.SignalName.Pressed);
            await Wait(1.0);
            // (another generator of an earlier step may share the network: check this one's share)
            bool off = gen.Off && gen.Power < 0.01f && _authority.PowerNetwork(lamp).Supply <= supplyOn - 9.9f && gen.BurnItem != null && GameAuthority.StoredCount(gen, "item.wood") == 2;
            await Wait(1.5);
            bool kept = Math.Abs(gen.BurnLeft - left) < 0.6f; // nothing burns while off (0.25 s rounding)
            string offText = section?.BurnText ?? "";
            string button = section?.ToggleButton.Text ?? "";
            await Shot(dir, "generator_off");
            section?.ToggleButton.EmitSignal(BaseButton.SignalName.Pressed);
            await Wait(1.0);
            bool on = !gen.Off && gen.Power > 0.99f && _authority.PowerSatisfaction(lamp) > 0.99f;
            GD.Print(Inv($"[auto] generator: off={off} kept={kept} '{button}' '{offText.Replace('\n', '|')}' on again={on} ok={off && kept && on && button.Contains(GeneratorRules.TextOff)}"));

            // 5) Upgrade to level 2: 24 kW.
            int team = VillageRules.TeamOf(gen);
            var cost = UpgradeRules.Cost(genDef, 2);
            foreach (var c in cost) _authority.Village.Add(team, c.Item, c.Amount);
            bool started = _authority.StartUpgrade(0, gen.Id);
            if (started) _authority.AddUpgradeWorkSupplied(gen, 1000);
            _authority.RecomputePower();
            await Wait(1.0);
            float supply = _authority.PowerNetwork(lamp).Supply;
            string up = _hud.Storage.Upgrade.DetailText;
            bool upgraded = started && UpgradeRules.Level(gen) == 2 && Math.Abs(supply - 24f) < 0.01f && (section?.BurnText ?? "").Contains("24 kW");
            GD.Print(Inv($"[auto] generator: upgraded level {UpgradeRules.Level(gen)} supply {supply:0} kW '{up.Replace('\n', '|')}' ok={upgraded}"));
            if (!started) foreach (var c in cost) _authority.Village.Take(team, c.Item, c.Amount);
        }
        catch (Exception e)
        {
            GD.Print($"[auto] generator: failed {e.Message} ok=False");
        }
        finally
        {
            window.Size = oldSize;
            _hud.Storage.Close();
            CloseWindows49();
            foreach (var b in placed) _authority.Buildings.Remove(b.Id); // leave the ground as it was
            if (bag0 != null) inv.LoadData(bag0);
        }
    }

    /// <summary>
    /// MP step (group "generator", roles a/walk): grants the materials, places a generator, a pole and a lamp, puts
    /// 3 logs in (one is lit at once), takes the stored ones out (the lamp stays lit), switches the generator off and
    /// on with SetGeneratorCommand and checks every state on the mirror. Prints "[mp] generator: … ok=…"; the
    /// observers log "[mp] seen-generator" (LogSeenLamps).
    /// </summary>
    async Task MpGenerator()
    {
        try
        {
            var inv = _session.Inventory;
            var defs = new[] { PowerRules.BurnerGenerator, PowerRules.Pole, PowerRules.Lamp }.Select(BuildingDatabase.Get).ToList();
            var need = defs.SelectMany(d => d.Cost).GroupBy(c => c.Item).ToDictionary(g => g.Key, g => g.Sum(c => c.Amount));
            int wood0 = inv.Count("item.wood");
            foreach (var (item, n) in need) _session.Actions.Send(new DebugHeroItemsCommand(item, n));
            _session.Actions.Send(new DebugHeroItemsCommand("item.wood", 3));
            await WaitFor(() => !InGame || (inv.Count("item.wood") >= wood0 + 3 && need.All(kv => inv.Count(kv.Key) >= kv.Value)), 5);
            if (!InGame) return;
            var gen = await MpPlace(defs[0]);
            var pole = await MpPlace(defs[1]);
            var lamp = await MpPlace(defs[2]);
            if (gen == null || pole == null || lamp == null)
            {
                GD.Print(Inv($"[mp] generator: placing failed gen={gen != null} pole={pole != null} lamp={lamp != null} inv={InventoryText(inv.ToData())} ok=False"));
                return;
            }
            Building G() => _session.Buildings.Get(gen.Id);
            float Lamp() => _session.Buildings.Get(lamp.Id)?.Power ?? 0f;
            int Slot(string item) => Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => inv[i].Item == item, -1);
            int woodNow = inv.Count("item.wood");
            _session.Actions.Send(new StorageTransferCommand(gen.Id, true, Slot("item.wood"), -1, 3));
            bool lit = await WaitFor(() => !InGame || (G()?.BurnItem == "item.wood" && GameAuthority.StoredCount(G(), "item.wood") == 2 && Lamp() > 0.99f), 5);
            int slot = G()?.Storage?.FirstOrDefault(s => s != null && s.Count > 0)?.Slot ?? -1;
            if (slot >= 0) _session.Actions.Send(new StorageTransferCommand(gen.Id, false, slot, -1, 0));
            bool takenOut = await WaitFor(() => !InGame || (GameAuthority.StoredCount(G(), "item.wood") == 0 && inv.Count("item.wood") == woodNow - 1), 5);
            await Wait(1.0);
            bool exploit = takenOut && G()?.BurnItem == "item.wood" && G()?.Power > 0.99f && Lamp() > 0.99f;
            _session.Actions.Send(new SetGeneratorCommand(gen.Id, false));
            // this generator stops (the lamp may still get power from the power step's generator nearby)
            bool off = await WaitFor(() => !InGame || (G()?.Off == true && G()?.Power < 0.01f), 5);
            bool keeps = G()?.BurnItem == "item.wood";
            await Wait(1.5); // 0.38: stay off for several observer samples so the host's log sees the off state
            _session.Actions.Send(new SetGeneratorCommand(gen.Id, true));
            bool on = await WaitFor(() => !InGame || (G()?.Off == false && G()?.Power > 0.99f && Lamp() > 0.99f), 5);
            bool ok = lit && exploit && off && keeps && on;
            GD.Print(Inv($"[mp] generator: #{gen.Id} lit={lit} exploit={exploit} off={off} keeps={keeps} on={on} burn={G()?.BurnItem} {G()?.BurnLeft ?? -1:0.0}s ok={ok}"));
        }
        catch (Exception e)
        {
            GD.Print($"[mp] generator: failed {e.Message} ok=False");
        }
    }

    readonly Dictionary<long, (bool Off, string Item)> _seenGenerators = new();

    /// <summary>MP sample loop: logs a generator's on/off and burning item when they change ("[mp] seen-generator").</summary>
    void LogSeenGenerators()
    {
        var store = _session?.Buildings;
        if (store == null) return;
        if (!ReferenceEquals(_seenGeneratorStore, store))
        {
            // 0.38: also log on every change event, so a short off phase between two samples is not missed
            _seenGeneratorStore = store;
            store.Changed += b => { if (b?.Def == PowerRules.BurnerGenerator) LogSeenGenerator(b); };
        }
        foreach (var b in store.All)
            if (b.Def == PowerRules.BurnerGenerator) LogSeenGenerator(b);
    }

    object _seenGeneratorStore;

    void LogSeenGenerator(Building b)
    {
        var now = (b.Off, b.BurnItem);
        if (_seenGenerators.TryGetValue(b.Id, out var old) && old == now) return;
        _seenGenerators[b.Id] = now;
        GD.Print(Inv($"[mp] seen-generator id={b.Id} off={b.Off} burn={b.BurnItem ?? "-"} owner={b.Owner}"));
    }
}
