using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.36 (agent D): display feedback of the playtest. Tour step "display36": the top bar's population line, the idle
// counter that always stays, the key bar only with F2, the health rate at the "Leben" bar, a cost tooltip in colour
// (build menu), the research cards' tables and real totals, the troop window showing a missing bow in red, the
// Waffenschmiede's progress bar, meat's "Nahrung pro Stück" and the sapling pull bar at the sapling. Screenshots
// display36_* (also at 1280×720). UI only: no new shared state (no MP step).
public partial class Main
{
    /// <summary>Tour step "display36". Prints "[auto] display36: … ok=…" lines.</summary>
    async Task TourDisplay36(string dir)
    {
        var p = _world?.Player;
        var store = _session?.Buildings;
        var rig = _world?.Rig;
        var inv = _session?.Inventory;
        if (p == null || store == null || rig == null || inv == null || _authority == null)
        {
            GD.Print("[auto] display36: setup ok=False");
            return;
        }
        int team = VillageRules.LocalTeam;
        var placed = new List<Building>();
        var menu = _hud.Build;
        var window = GetWindow();
        var size0 = window.Size;
        var vitals0 = _session.Vitals.Clone();
        try
        {
            menu.Close();
            _hud.Storage.Close();
            TroopWindow.Find(_hud)?.Close();
            ResearchWindow.Find(_hud)?.Close();
            rig.SetFreeMode(false);
            _world.Units?.Select(null);
            if (_hud.Debug.IsOpen) _hud.ToggleDebug();
            // Near the town centre (an earlier step may have left the hero in a cave, whose coordinates are far away).
            var tc = store.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team && b.Construction == null);
            var near = tc != null ? (tc.GetFootprint().CenterX + 40, tc.GetFootprint().CenterZ + 40) : (p.WorldX + 40, p.WorldZ + 40);
            var spot = FindPlace(h => h > 2f && h < 25f, near: near) ?? near;
            var ground = OpenGround(BuildingDatabase.Get(MilitaryRules.ArcheryRange), (int)Math.Floor(spot.X), (int)Math.Floor(spot.Z), half: 12, noUnits: true);
            double fx = (ground?.X ?? spot.X) + 0.5, fz = (ground?.Z ?? spot.Z) + 0.5;
            _world.TeleportPlayer(fx, fz);
            rig.RotateTo(0f);
            rig.ZoomTo(16f, 48f);
            rig.SnapToTarget();
            await Wait(0.8);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            int cx = (int)Math.Floor(p.WorldX), cz = (int)Math.Floor(p.WorldZ);
            Building Put(string def, int x, int z)
            {
                var b = new Building { Def = def, X = x, Z = z, Rotation = 0, Owner = Gnomeworks.Core.GameSettings.Current.PlayerId, Team = team };
                if (BuildingDatabase.Get(def)?.StorageSlots > 0) b.Storage = new List<SlotData>();
                b = store.Add(b);
                _authority.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
                placed.Add(b);
                return b;
            }

            // 1) HUD: population in one line, the idle counter stays, the key bar only with F2, the health rate.
            await Frames(3);
            string bar = _hud.Resources.Text;
            var idle = _world.Units.Panel.IdleButton;
            bool idleShown = idle.Visible && idle.TooltipText.StartsWith("Untätige Arbeiter: ") && idle.GetParent()?.Name == "PopulationBox"; // 0.42: a symbol in the top bar
            bool keyHidden = !_hud.KeyBarShown;
            _hud.ToggleDebug();
            await Frames(2);
            bool keyF2 = _hud.KeyBarShown;
            _hud.ToggleDebug();
            await Frames(2);
            bool keyAgain = !_hud.KeyBarShown;
            _session.Vitals.Set(90f, 90f, 50f);
            await Wait(0.3);
            string rate = _hud.Vitals.HealthRateText;
            await Shot(dir, "display36_hud");
            GD.Print($"[auto] display36: top bar '{bar.Split(" · ").LastOrDefault()}', idle '{idle.Text}', key bar hidden {keyHidden} with F2 {keyF2} hidden again {keyAgain}, health rate '{rate}' ok={bar.Contains("Plätze ") && idleShown && keyHidden && keyF2 && keyAgain && rate.StartsWith("+") && rate.EndsWith("/s")}");
            _session.Vitals.Set(vitals0.Food, vitals0.Water, vitals0.Health);

            // 2) Build menu: the cost of a card as a table, its tooltip in colour.
            menu.Open();
            menu.ShowCategory(BuildMenu.CategoryOf(BuildingDatabase.Get("building.house")));
            await Frames(4);
            var at = UiScale.ToWindow(menu.CardRect("building.house").GetCenter());
            GetViewport().PushInput(new InputEventMouseMotion { Position = at, GlobalPosition = at });
            await Wait(0.3);
            GetViewport().PushInput(new InputEventMouseMotion { Position = at + new Vector2(1, 0), GlobalPosition = at + new Vector2(1, 0) });
            string rich = "";
            bool tip = await WaitFor(() => (rich = UiTables.LastRich).Contains("[color=#") && TooltipStyler.LastWrapped.Contains(BuildingDatabase.Get("building.house").Name), 4);
            await Wait(0.2);
            await Shot(dir, "display36_build_tooltip");
            GetViewport().PushInput(new InputEventMouseMotion { Position = new Vector2(5, 5), GlobalPosition = new Vector2(5, 5) });
            menu.Close();
            GD.Print($"[auto] display36: build card tooltip in colour {tip} '{UiTables.Strip(rich).Replace("\n", " | ")}' ok={tip}");

            // 3) Troops: an archer needs a bow; without one the card and the button say "Bogen 0/1" in red.
            int bows = _session.Village.Count(team, GearRules.Bow);
            if (bows > 0) _session.Village.Take(team, GearRules.Bow, bows);
            _authority.VillageDeposit(team, "item.wood", 200);
            _authority.VillageDeposit(team, "item.bread", 40);
            var range = Put(MilitaryRules.ArcheryRange, cx + 3, cz - 7);
            await Frames(2);
            UseBuildingNow(range);
            await Wait(0.6);
            var tw = TroopWindow.Find(_hud);
            string trainTip = tw?.TrainTooltip(MilitaryRules.Archer) ?? "";
            bool redBow = trainTip.Contains($"{ItemDatabase.NameOf(GearRules.Bow)}: [/item][color=#") && trainTip.Contains("0/1");
            await Shot(dir, "display36_troops");
            window.Size = new Vector2I(1280, 720);
            await Wait(0.5);
            await Shot(dir, "display36_troops_720p");
            window.Size = size0;
            await Wait(0.3);
            tw?.Close();
            GD.Print($"[auto] display36: archer without a bow '{UiTables.Strip(trainTip).Replace("\n", " | ")}' ok={redBow}");

            // 4) Research: the tooltip of "Tragekörbe"-like carry techs shows real totals; cards show tables.
            var carryTech = TechDatabase.All.FirstOrDefault(t => t.Effects.Any(e => e.Modifier == TechRules.KeyCarry));
            var change = carryTech == null ? null : TableRules.TechChange(carryTech.Effects.First(e => e.Modifier == TechRules.KeyCarry), 0, carryTech.Effects.First(e => e.Modifier == TechRules.KeyCarry).Value);
            var school = Put("building.school", cx - 9, cz - 7);
            await Frames(2);
            var rw = ResearchWindow.Ensure(_hud, _session);
            rw.OpenFor(TechRules.BuildingOf(carryTech?.Id ?? "") ?? "building.school", school.Id);
            await Wait(0.6);
            await Shot(dir, "display36_research");
            window.Size = new Vector2I(1280, 720);
            await Wait(0.5);
            await Shot(dir, "display36_research_720p");
            window.Size = size0;
            await Wait(0.3);
            rw.Close();
            GD.Print($"[auto] display36: carry research '{change?.Label}: {change?.Value}' ok={change != null && change.Value.StartsWith(UnitRules.CarryCapacity + " → ")}");

            // 5) Waffenschmiede: the batch bar like the workbench while the smith forges.
            var smith = Put(WeaponRules.Smith, cx + 9, cz - 7);
            smith.Food ??= new FoodState();
            smith.Food.Stage = 1;
            smith.Food.Working = true;
            smith.Food.Progress = WeaponRules.Products[0].Seconds * 0.4;
            var sfp = smith.GetFootprint();
            _world.TeleportPlayer(sfp.CenterX, sfp.Z0 + sfp.D + 1.5); // in reach of the window
            await Wait(0.5);
            _hud.Storage.Open(smith.Id);
            await Frames(4);
            double barValue = _hud.Storage.Workplace.BarValue;
            string status = _hud.Storage.Workplace.StatusText;
            await Shot(dir, "display36_smith");
            _hud.Storage.Close();
            smith.Food.Working = false;
            smith.Food.Stage = 0;
            GD.Print($"[auto] display36: Waffenschmiede bar {barValue:0.00} status '{status}' ok={barValue > 0.3 && status.Contains("%")}");

            // 6) Food per piece: meat in the inventory tooltip (and the lower value).
            var tipBox = new ItemTooltip();
            _hud.AddChild(tipBox);
            tipBox.SetItem(new ItemStack(HerdRules.Meat, 3));
            string effects = tipBox.EffectsText;
            tipBox.QueueFree();
            GD.Print($"[auto] display36: meat tooltip '{effects.Replace("\n", " | ")}' ok={effects.Contains("Nahrung pro Stück: 10") && effects.Contains("Sättigung: +10")}");

            // 7) Pulling a sapling: the bar stands at the sapling, not at the hotbar.
            _session.Actions.Send(new DebugForestCommand(0, ForestryRules.SaplingBroadleaf, 1));
            await WaitFor(() => !InGame || inv.Count(ForestryRules.SaplingBroadleaf) >= 1, 6);
            int slot = Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => inv[i].Item == ForestryRules.SaplingBroadleaf);
            double sx = p.WorldX + 1.6, sz = p.WorldZ + 0.4;
            _session.Actions.Send(new PlantSaplingCommand(slot, sx, sz));
            var sid = ForestryRules.CellOf(sx, sz);
            bool planted = await WaitFor(() => !InGame || (_session.Changes.TryGet(sid, out var s) && ForestryRules.IsSapling(s)), 5);
            bool atPlace = false;
            if (planted && p.StartPullSapling(sid))
            {
                atPlace = await WaitFor(() => !InGame || _hud.Interaction.WorkAtPlace, 5);
                await Shot(dir, "display36_sapling_pull");
                await WaitFor(() => !InGame || p.PullTarget == null, 6);
            }
            bool hotbarAgain = !_hud.Interaction.WorkAtPlace;
            GD.Print($"[auto] display36: sapling planted {planted}, pull bar at the sapling {atPlace}, back to normal {hotbarAgain} ok={planted && atPlace && hotbarAgain}");
        }
        finally
        {
            window.Size = size0;
            _session.Vitals.Set(vitals0.Food, vitals0.Water, vitals0.Health);
            _hud.Storage.Close();
            TroopWindow.Find(_hud)?.Close();
            ResearchWindow.Find(_hud)?.Close();
            menu.Close();
            foreach (var b in placed)
                if (store.Get(b.Id) != null)
                {
                    store.Remove(b.Id);
                    _authority.Sink?.Broadcast(new BuildingRemovedEvent(b.Id, 0));
                }
        }
    }
}
