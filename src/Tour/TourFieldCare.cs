using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Core;
using Gnomeworks.Net;

namespace Gnomeworks;

// Automated checks of the 0.13 field care (rules in src/Game/FieldCare.cs, authority logic in
// src/Net/GameAuthority.FieldCare.cs): single-player tour step and multiplayer test step.
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots), after TourFood: takes the field of the food step (or places one
    /// next to the hero), "Nahrung" on so the job board employs a farmer, waits until the grain grows, then
    /// watches the farmer: it walks to several spots on the field and waters / weeds / loosens there (job
    /// text in the selection panel, tool in the hand), and the growth runs faster than the clock (screenshots
    /// "fieldcare" and "fieldcare_panel"). Priorities go back to "Aus". Prints "[auto] fieldcare: … ok=…".
    /// </summary>
    async Task TourFieldCare(string dir)
    {
        var p = _world?.Player;
        var units = _world?.Units;
        if (p == null || units == null || _authority == null || _session?.Village == null)
        {
            GD.Print("[auto] fieldcare: setup ok=False (no player, unit view or authority)");
            return;
        }
        await ToMildGround();
        const int team = VillageRules.DefaultTeam;
        var rig = _world.Rig;
        var tended = new List<(long Field, string Task, double Add, double X, double Z)>();
        void OnTended(Building b, Unit u, string task, double add) => tended.Add((b.Id, task, add, u.X, u.Z)); // where the action finished
        _authority.FieldTended += OnTended;
        try
        {
            // 1) A field: the one of the food step, else a new one next to the hero.
            var field = _session.Buildings.All.Where(b => b.Def == FoodRules.Field && b.Construction == null)
                                .OrderBy(b => b.GetFootprint().DistanceTo(p.WorldX, p.WorldZ)).FirstOrDefault();
            if (field == null)
            {
                var def = BuildingDatabase.Get(FoodRules.Field);
                var cell = FoodCell(def, p.WorldX + 4, p.WorldZ + 4, 20);
                if (cell is { } c) field = _session.Buildings.Add(new Building { Def = def.Id, X = c.X, Z = c.Z, Team = team, Owner = GameSettings.Current.PlayerId });
            }
            if (field == null)
            {
                GD.Print("[auto] fieldcare: no field ok=False");
                return;
            }
            var f = field.GetFootprint();
            // 2) A farmer through the job board ("Nahrung" on; an idle worker next to the field if needed).
            if (_authority.WorkersAt(field.Id) == 0 && !_authority.Units.All.Any(u => u.Order == UnitOrder.Work && u.Target == field.Id))
                _authority.SpawnWorker(team, f.CenterX, f.Z0 - 1.5);
            _authority.SetJobPriorities(team, new Dictionary<string, int>
            {
                ["wood"] = 0, ["stone"] = 0, ["food"] = JobRules.MaxPriority, ["build"] = 0, ["transport"] = JobRules.MaxPriority,
            });
            await WaitUntil(() => _authority.WorkersAt(field.Id) > 0, 40);
            var farmer = _authority.Units.All.FirstOrDefault(u => u.Order == UnitOrder.Work && u.Target == field.Id);
            // 3) The grain grows (sown; a nearly ripe field is harvested and sown again first: the care takes half a minute).
            await WaitUntil(() => FoodRules.FieldStage(field.Food, _session.Changes.Now) >= 1 && _session.Changes.Now - field.Food.Sown < FoodRules.GrowSeconds * 0.6, 150);
            int stage = FoodRules.FieldStage(field.Food, _session.Changes.Now);
            GD.Print($"[auto] fieldcare: field #{field.Id}, farmer #{farmer?.Id} employed {_authority.WorkersAt(field.Id) > 0}, stage {stage} ({_authority.FoodStatus(field)}) ok={farmer != null && stage is >= 1 and < FoodRules.RipeStage}");
            if (farmer == null) return;

            // 4) Close-up: the farmer walks over the field and tends it.
            _world.TeleportPlayer(f.X1 + 1.5, f.CenterZ - 1.0); // beside the field: it shows left of the hero
            rig.RotateTo(0.9f);
            rig.ZoomTo(8f, 36f);
            rig.SnapToTarget();
            units.Select(new[] { farmer.Id });
            await Wait(1.5);
            tended.Clear(); // what he did unseen, far from the hero, is simulated coarsely
            double now0 = _session.Changes.Now, grown0 = now0 - field.Food.Sown;
            var spots = new List<(double X, double Z)>();
            var texts = new HashSet<string>();
            var tools = new HashSet<string>();
            double outside = 0;
            bool idleAtEdge = false, shot = false;
            string panel = "";
            ulong t0 = SimMsec();
            int sounds0 = World.WorkSounds.TendSounds;
            while ((SimMsec() - t0) / 1000.0 < 30 && FoodRules.FieldStage(field.Food, _session.Changes.Now) < FoodRules.RipeStage)
            {
                if (FieldCareRules.IsTask(farmer.Want))
                {
                    texts.Add(UnitRules.JobText(farmer));
                    if (farmer.Activity == UnitActivity.Work && Math.Abs(farmer.VX) + Math.Abs(farmer.VZ) < 0.05)
                    {
                        tools.Add(units.ModelOf(farmer.Id)?.Tool ?? "hands");
                        if (!shot && farmer.Want == FieldCareRules.Water && (SimMsec() - t0) > 3000)
                        {
                            await Wait(0.8);
                            panel = units.Panel.PanelText;
                            await Shot(dir, "fieldcare");
                            shot = true;
                        }
                    }
                }
                else idleAtEdge |= farmer.Activity == UnitActivity.Idle && farmer.Order == UnitOrder.Work && !farmer.Resting;
                await Wait(0.1);
            }
            if (!shot)
            {
                panel = units.Panel.PanelText;
                await Shot(dir, "fieldcare");
            }
            double elapsed = _session.Changes.Now - now0, grown = Math.Min(FoodRules.GrowSeconds, _session.Changes.Now - field.Food.Sown) - grown0;
            int actions = tended.Count(t => t.Field == field.Id);
            foreach (var t in tended.Where(t => t.Field == field.Id))
            {
                if (!spots.Any(s => Math.Abs(s.X - t.X) + Math.Abs(s.Z - t.Z) < 0.3)) spots.Add((t.X, t.Z));
                outside = Math.Max(outside, f.DistanceTo(t.X, t.Z));
            }
            GD.Print(Inv($"[auto] fieldcare: farmer #{farmer.Id} tended {spots.Count} spots on the field (farthest outside {outside:0.00} m), {actions} actions ({string.Join(", ", texts)}; tools {string.Join(", ", tools)}), panel '{panel}', idle at the edge {idleAtEdge} ok={spots.Count >= 3 && outside < 0.1 && texts.Count >= 2 && actions >= 3 && !idleAtEdge && texts.Any(panel.Contains)}"));
            double speed = elapsed > 0 ? grown / elapsed : 0;
            GD.Print(Inv($"[auto] fieldcare: growth {grown:0.0} s in {elapsed:0.0} s of game time (x{speed:0.00}; expected about x{FoodRules.GrowSeconds / FieldCareRules.TendedGrowSeconds(FieldCareRules.CoarseCycleSeconds):0.00}), ripe after about {FieldCareRules.TendedGrowSeconds(FieldCareRules.CoarseCycleSeconds):0} s instead of {FoodRules.GrowSeconds:0} s ok={speed > 1.25 && speed < 2.2}"));

            // 4b) Quiet care sounds at the farmer, and the field's hover says it is tended.
            int sounds = World.WorkSounds.TendSounds - sounds0;
            string hover = "-";
            if (FoodRules.FieldStage(field.Food, _session.Changes.Now) < FoodRules.RipeStage)
            {
                p.AimOverride = CellScreen(BuildingDatabase.Get(field.Def), field.X, field.Z, field.Rotation, 0.1f);
                await Wait(0.3);
                hover = $"{p.HoverTitle} | {p.HoverDetail}";
                await Shot(dir, "fieldcare_hover");
                p.AimOverride = null;
            }
            string status = _authority.FoodStatus(field);
            GD.Print(Inv($"[auto] fieldcare: care sounds played {sounds} in {(SimMsec() - t0) / 1000.0:0} s, hover '{hover}', status '{status}' ok={sounds >= 2 && sounds <= 30 && hover.Contains("gepflegt") && status.Contains("gepflegt")}"));

            // 5) The panel close-up from above: the job line under the selection title.
            rig.ZoomTo(14f, 50f);
            await Wait(1.2);
            await Shot(dir, "fieldcare_panel");

            // 6) Ripe: the farmer harvests the usual amount.
            int got = 0;
            void OnProduced(Building b, string item, int n)
            {
                if (b.Id == field.Id && item == FoodRules.Grain) got += n;
            }
            _authority.FoodProduced += OnProduced;
            _authority.DebugFoodAdvance(field.Id, FoodRules.GrowSeconds);
            await WaitUntil(() => got > 0, 40);
            _authority.FoodProduced -= OnProduced;
            await Wait(0.5);
            GD.Print($"[auto] fieldcare: harvest after care {got} grain (per harvest {FoodRules.GrainPerHarvest}), job text now '{UnitRules.JobText(farmer)}' ok={got == FoodRules.GrainPerHarvest}");
        }
        finally
        {
            _authority.FieldTended -= OnTended;
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            units.Select(null);
        }
    }

    // ---------------------------------------------------------------- multiplayer

    readonly Dictionary<long, double> _mpCareSown = new();
    readonly Dictionary<long, string> _mpCareTask = new();

    /// <summary>
    /// Logs what a player sees of the field care (tools/mp_test.ps1): "[mp] fieldcare-task #unit field=#id text=…"
    /// when a worker at a field shows a care action, and "[mp] fieldcare-boost #field +N.N s" when a growing
    /// field's growth timer jumps ahead.
    /// </summary>
    void MpWatchFieldCare()
    {
        void OnBuilding(Building b)
        {
            if (b.Def != FoodRules.Field || b.Food == null) return;
            double sown = b.Food.Sown;
            if (_mpCareSown.TryGetValue(b.Id, out var last) && last != 0 && sown != 0 && sown < last - 0.5)
                GD.Print(Inv($"[mp] fieldcare-boost #{b.Id} +{last - sown:0.0} s stage={b.Food.Stage}"));
            _mpCareSown[b.Id] = sown;
        }
        void OnUnit(Unit u)
        {
            string text = FieldCareRules.TaskText(u.Want);
            if (text == null || u.Order != UnitOrder.Work) return;
            if (_mpCareTask.TryGetValue(u.Id, out var last) && last == text) return;
            _mpCareTask[u.Id] = text;
            GD.Print($"[mp] fieldcare-task #{u.Id} field=#{u.Target} text={text}");
        }
        foreach (var b in _session.Buildings.All) OnBuilding(b);
        _session.Buildings.Added += OnBuilding;
        _session.Buildings.Changed += OnBuilding;
        _session.Units.Added += OnUnit;
        _session.Units.Changed += OnUnit;
    }

    /// <summary>
    /// Multiplayer test step (roles "a" and "walk"), after MpFood: places a field (wood granted with
    /// DebugGrantCommand), "Nahrung" on so the job board employs a worker, waits until it is sown and
    /// then until the mirrored farmer shows care actions and the mirrored field's growth timer jumps ahead
    /// (BuildingUpsertEvent), then ripens it (DebugFoodCommand) and checks that the harvest is the usual
    /// amount. "Nahrung" back to "Aus". Prints "[mp] fieldcare: …".
    /// </summary>
    async Task MpFieldCare()
    {
        var p = _world.Player;
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        var def = BuildingDatabase.Get(FoodRules.Field);
        int need = def?.Cost.FirstOrDefault(c => c.Item == "item.wood")?.Amount ?? 10;
        string result = "no field";
        bool ok = false;
        try
        {
            if (store.Count(team, "item.wood") < need)
            {
                _session.Actions.Send(new DebugGrantCommand("item.wood", need - store.Count(team, "item.wood")));
                await WaitFor(() => !InGame || store.Count(team, "item.wood") >= need, 5);
            }
            if (!InGame) return;
            var menu = _hud.Build;
            menu.Open();
            menu.Select(def.Id);
            await Frames(2);
            (int X, int Z)? spot = null;
            foreach (var (dx, dz) in new[] { (-8, 6), (6, 7), (-12, -2), (9, -9), (-4, 12), (12, 2) })
            {
                spot = FreeCell(def, (int)Math.Floor(p.WorldX) + dx, (int)Math.Floor(p.WorldZ) + dz);
                if (spot != null) break;
            }
            string problem = spot is { } sp ? menu.PlaceAt(sp.X, sp.Z) : "no free spot";
            Building Found() => spot is { } s2 ? _session.Buildings.All.FirstOrDefault(b => b.Def == def.Id && b.X == s2.X && b.Z == s2.Z) : null;
            await WaitFor(() => !InGame || Found() != null, 5);
            menu.Close();
            var field = Found();
            if (field == null)
            {
                result = $"field not placed: {problem}";
                return;
            }
            // A worker of its own (the farmer of an earlier field, e.g. MpFood's, stays there), then "Nahrung" on.
            int before = _session.Units.Count;
            var ff = field.GetFootprint();
            _session.Actions.Send(new DebugSpawnWorkersCommand(1, ff.CenterX, ff.Z0 - 1.5));
            await WaitFor(() => !InGame || _session.Units.Count > before, 5);
            _session.Actions.Send(new JobPriorityCommand("food", JobRules.MaxPriority));
            Unit Farmer() => _session.Units.All.FirstOrDefault(u => u.Order == UnitOrder.Work && u.Target == field.Id);
            bool employed = await WaitFor(() => !InGame || Farmer() != null, 30);
            bool sown = await WaitFor(() => !InGame || (_session.Buildings.Get(field.Id)?.Food?.Sown ?? 0) != 0, 60);
            if (!InGame) return;
            // Care actions on the mirror: the farmer's job text and the growth timer jumping ahead.
            double sown0 = _session.Buildings.Get(field.Id)?.Food?.Sown ?? 0;
            var texts = new HashSet<string>();
            bool boosted = await WaitFor(() =>
            {
                if (!InGame) return true;
                if (Farmer() is { } u && FieldCareRules.TaskText(u.Want) is { } t) texts.Add(t);
                double s = _session.Buildings.Get(field.Id)?.Food?.Sown ?? 0;
                return texts.Count >= 2 && s != 0 && sown0 - s >= 2 * FieldCareRules.BoostSeconds - 0.01;
            }, 45);
            if (!InGame) return;
            double shift = sown0 - (_session.Buildings.Get(field.Id)?.Food?.Sown ?? 0);
            string status = FieldCareRules.StatusText(_session.Buildings.Get(field.Id), _session.Changes.Now, _session.Units.All); // 0.13: "wird gepflegt" on the mirror
            // The yield per harvest stays.
            _session.Actions.Send(new DebugFoodCommand(field.Id, FoodRules.GrowSeconds));
            bool harvested = await WaitFor(() => !InGame || GameAuthority.StoredCount(_session.Buildings.Get(field.Id), FoodRules.Grain) > 0, 60);
            if (!InGame) return;
            int grain = GameAuthority.StoredCount(_session.Buildings.Get(field.Id), FoodRules.Grain);
            ok = employed && sown && boosted && harvested && grain == FoodRules.GrainPerHarvest && status.Contains("gepflegt");
            result = Inv($"field #{field.Id} farmer #{Farmer()?.Id} employed={employed} sown={sown} tending={string.Join("/", texts)} growth ahead +{shift:0.0} s ('{status}') grain={grain}");
        }
        finally
        {
            if (InGame)
            {
                _session.Actions.Send(new JobPriorityCommand("food", 0));
                GD.Print($"[mp] fieldcare: {result} ok={ok}");
                await Wait(1.0);
                if (InGame) GD.Print($"[mp] village-final {VillageText(_session.Village)}");
            }
        }
    }
}
