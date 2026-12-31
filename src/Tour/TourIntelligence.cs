using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// Automated checks of worker intelligence levels 3-4: single-player tour step "intelligence" and
// the multiplayer step MpIntelligence (group "intelligence", tools/mp_test.ps1).
public partial class Main
{
    /// <summary>
    /// Tour step "intelligence": the town centre shows level 2 (rules locked, carriers shown); "Arbeiter: Selbstständig"
    /// researched by click lifts the team to level 3 (village window and worker panel), a worn axe is swapped at the
    /// drop-off; on level 4 "+ Vorratsregel" by click (Holz below the stock + 30 → Holz: Sehr hoch) sends idle workers
    /// chopping with every priority off, "×" lets them go; "+ Trupp" for wood recruits exactly two workers (worker panel
    /// "Trupp Holz"), "+ Alarm bei Feinden" shelters the workers while a wolf is in the village and gives the all-clear by
    /// itself 10 s after it died; the new templates (number of workers in winter, pause) show their fields. Prints
    /// "[auto] intelligence: … ok=…".
    /// </summary>
    async Task TourIntelligence(string dir)
    {
        var p = _world?.Player;
        var units = _world?.Units;
        var store = _session?.Village;
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null);
        var cw = CharacterWindow.Find(_hud);
        if (p == null || units == null || store == null || _authority == null || tc == null || cw == null || TechDatabase.Get(TechWorkersPlanning) == null)
        {
            GD.Print("[auto] intelligence: setup ok=False (no player, units, village, town centre, character window or worker techs)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        const string Wood = "item.wood", Axe = "item.stone_axe";
        var g = _session.Progress;
        var prios0 = JobRules.Keys.ToDictionary(k => k, k => JobRules.Priority(store.JobsOf(team), JobRules.Parse(k).Value));
        var ids = new List<long>();
        VillageWindow window = null;
        var rig = _world.Rig;
        _authority.DropOffOverride = null; // TourWorkers may have left its chest test hooks in place
        _authority.DepositOverride = null;
        try
        {
            await ResetHeroProgress();
            await SetWorkerTechs(0); // 0.36: the ladder is research
            _session.Actions.Send(new SetWorkerRulesCommand(new List<WorkerRule>()));
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            // Room for wood: earlier steps may have filled the store and left many idle workers that take the few free jobs.
            void MakeRoom()
            {
                int free = _authority.StorageFree(team, Wood);
                if (free < 200) store.Take(team, Wood, 200 - free);
            }
            MakeRoom();
            var tf = tc.GetFootprint();
            // Workers start next to a live tree inside the gather area of a drop-off: earlier steps may have cleared the
            // trees around the town centre (same search as TourJobLogic).
            double sx = tf.CenterX, sz = tf.Z0 + tf.D + 3;
            bool FindTree()
            {
                EnsureTreesNear(team, 6); // 0.33: plants its own trees when earlier steps felled those in reach
                foreach (var drop in _session.Buildings.All.Where(b => b.Construction == null && VillageRules.TeamOf(b) == team && VillageRules.IsDropOff(BuildingDatabase.Get(b.Def))))
                {
                    var df = drop.GetFootprint();
                    var t = FindNode(df.CenterX, df.CenterZ, n => n.IsTree && !_session.Changes.IsDepleted(n.Id) && df.DistanceTo(n.X, n.Z) < JobRules.GatherAreaRadius - 8, 96);
                    if (t != null && df.DistanceTo(t.X, t.Z) < JobRules.GatherAreaRadius - 8)
                    {
                        sx = t.X;
                        sz = t.Z + 3;
                        return true;
                    }
                }
                return false;
            }
            FindTree();

            // 0) Level 2: the town centre window shows it, rules are locked.
            async Task<VillageWindow> OpenTownCentre()
            {
                _world.TeleportPlayer(tf.CenterX, tf.Z0 + tf.D + 1.2);
                await Wait(0.3);
                UseBuildingNow(tc);
                await Frames(3);
                VillageWindow.Find(_hud)?.ShowTab(VillageWindow.TabWork); // 0.39: Arbeiterregeln sit on the tab "Arbeit"
                VillageWindow.Find(_hud)?.Rules.ShowOwn(true); // 0.54: the own rules are folded in at first
                await Frames(2);
                return VillageWindow.Find(_hud);
            }
            rig.ZoomTo(20f, 50f);
            rig.SnapToTarget();
            window = await OpenTownCentre();
            if (window != null) await ClickRulesButton(window);
            await Frames(4);
            var rules = window?.Rules;
            string line2 = window?.IntelligenceText ?? "";
            var addStock = rules?.FindChild("AddStock", true, false) as Button;
            bool locked = rules != null && rules.IsOpen && addStock != null && addStock.Disabled;
            await Shot(dir, "intelligence_level2");
            string porters = window?.PortersText ?? "";
            bool ok0 = line2.Contains(IntelligenceRules.LevelText(2)) && locked && porters.Contains("Träger") && window?.PorterMore.Disabled == false;
            GD.Print($"[auto] intelligence: level 2 '{line2}', rules locked {locked}, carriers '{porters}' ok={ok0}");
            window?.Close();
            CloseWindows49();

            // 1) Research "Arbeiter: Selbstständig" in the town centre (by click; the age "Dorf" and the cost are
            //    granted, the time is skipped) -> level 3; the card shows "Erforscht".
            var (learned, row) = await ResearchWorkerTechByClick(TechWorkersPlanning, dir, "intelligence_tree");
            bool level3 = await WaitFor(() => _authority.IntelligenceOf(team) == 3 && store.RulesOf(team)?.Level == 3, 3);
            AddId(ids, _authority.SpawnWorker(team, sx - 1.5, sz));
            var w0 = _session.Units.Get(ids[0]);
            _authority.Handle(NetConst.HostNetId, new DebugWearCommand(ids[0], 0, Axe, ToolWear.Max(Axe) - 2));
            _authority.Handle(NetConst.HostNetId, new DebugGrantCommand(Axe, 1));
            int axes = store.Count(team, Axe);
            bool swapped = _authority.SwapWornTool(w0, "axe");
            bool swapOk = swapped && w0.ToolIn(0) == Axe && w0.WearIn(0) == 0 && store.Count(team, Axe) == axes - 1;
            bool ok1 = learned && level3 && row.Contains("Erforscht") && swapOk;
            GD.Print($"[auto] intelligence: researched by click {learned}, team level {_authority.IntelligenceOf(team)}, row '{row}', worn axe swapped at the drop-off {swapOk} ok={ok1}");

            string panel;
            units.Select(new[] { ids[0] });
            await Wait(0.5);
            panel = units.Panel.IntelligenceText;
            GD.Print($"[auto] intelligence: worker panel '{panel}' ok={panel.Contains(IntelligenceRules.LevelText(3))}");
            units.Select(null);
            await SetWorkerTechs(4); // the rules (research, granted here; the click is tested above)
            bool level4 = await WaitFor(() => _authority.IntelligenceOf(team) == 4, 3);

            // 2) "+ Vorratsregel" by click: Holz below stock + 30 -> Holz: Sehr hoch; idle workers chop with every priority off.
            AddId(ids, _authority.SpawnWorker(team, sx + 1.5, sz));
            window = await OpenTownCentre();
            if (window != null && !window.Rules.IsOpen) await ClickRulesButton(window);
            await Frames(4);
            rules = window?.Rules;
            var addRect = rules?.ButtonRect("AddStock") ?? new Rect2();
            if (addRect.Size.X > 0) Click(addRect.GetCenter());
            bool added = await WaitFor(() => store.RulesOf(team)?.Rules.Count == 1, 3);
            await Frames(3);
            int wood = store.Count(team, Wood);
            rules?.SetAmount(0, wood + 30);
            bool holds = await WaitFor(() => _authority.JobPriority(team, JobCategory.Wood) == JobRules.VeryHigh && store.RulesOf(team).IsActive(0), 4);
            await Frames(3);
            string summary = window?.JobsSummaryText ?? "", rulesText = rules?.Text ?? "";
            MakeRoom();
            bool chopping = await WaitFor(() => _session.Units.All.Any(u => u.Team == team && u.Kind == UnitRules.Worker && u.Order == UnitOrder.Gather), 20);
            await Shot(dir, "intelligence_rule");
            bool ok2 = added && holds && summary.Contains("Holz Sehr hoch (Regel)") && rulesText.Contains("aktiv") && chopping
                       && JobRules.Priority(store.JobsOf(team), JobCategory.Wood) == 0;
            GD.Print($"[auto] intelligence: rule by click {added}, holds {holds} (Holz < {wood + 30}), summary '{summary}', rules '{rulesText}', idle workers chop {chopping} ok={ok2}");
            window?.Close();
            CloseWindows49();
            // "×" removes the rule: the priority goes back to "Aus".
            window = await OpenTownCentre();
            if (window != null && !window.Rules.IsOpen) await ClickRulesButton(window);
            await Frames(4);
            var removeRect = window?.Rules.ButtonRect("Remove_0") ?? new Rect2();
            if (removeRect.Size.X > 0) Click(removeRect.GetCenter());
            bool removed = await WaitFor(() => store.RulesOf(team)?.Rules.Count == 0 && _authority.JobPriority(team, JobCategory.Wood) == 0, 3);
            GD.Print($"[auto] intelligence: rule removed by click {removed}, Holz back to {JobRules.PriorityText(_authority.JobPriority(team, JobCategory.Wood))} ok={removed}");

            // 3) "+ Trupp" for wood recruits exactly two workers.
            window?.Close();
            CloseWindows49();
            // Step 2 (and earlier steps) may have felled every tree in reach of a drop-off: then a storehouse goes up next
            // to the nearest live tree, finished at once.
            bool inReach = FindTree();
            var far = inReach ? null : FindNode(sx, sz, n => n.IsTree && !_session.Changes.IsDepleted(n.Id), 200);
            var lagerDef = BuildingDatabase.Get(VillageRules.Storehouse);
            if (far != null) _world.TeleportPlayer(far.X, far.Z + 6); // FreeCell looks at loaded chunks
            if (far != null) await Wait(0.5);
            var lagerCell = far != null && lagerDef != null ? FreeCell(lagerDef, (int)Math.Floor(far.X) + 4, (int)Math.Floor(far.Z)) : null;
            GD.Print($"[auto] intelligence: tree in reach of a drop-off {inReach}, nearest live tree {(far != null ? $"({far.X:0.0}, {far.Z:0.0})" : "none")}, storehouse cell {lagerCell?.ToString() ?? "none"}");
            if (lagerCell is { } cell)
            {
                _world.TeleportPlayer(cell.X - 1.5, cell.Z - 1.5);
                await Wait(0.3);
                _session.Actions.Send(new PlaceBuildingCommand(VillageRules.Storehouse, cell.X, cell.Z, 0, 0));
                await WaitFor(() => _session.Buildings.All.Any(b => b.Def == VillageRules.Storehouse && b.X == cell.X && b.Z == cell.Z), 3);
                var lager = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.Storehouse && b.X == cell.X && b.Z == cell.Z);
                if (lager?.Construction != null) _authority.AddBuildWork(lager.Id, 1000);
                await WaitFor(() => _session.Buildings.Get(lager?.Id ?? 0)?.Construction == null, 3);
                FindTree();
            }
            AddId(ids, _authority.SpawnWorker(team, sx, sz + 1));
            // Idle workers (also those of earlier steps) may stand where no tree is in reach: send them to the tree first.
            var leftovers = _session.Units.All.Where(u => u.Team == team && u.Kind == UnitRules.Worker && u.Order == UnitOrder.Idle).Select(u => u.Id).ToList();
            if (leftovers.Count > 0) _session.Actions.Send(new UnitOrderCommand(leftovers, UnitOrder.Move, sx, sz + 2));
            window = await OpenTownCentre();
            if (window != null && !window.Rules.IsOpen) await ClickRulesButton(window);
            await Frames(4);
            rules = window?.Rules;
            var squadRect = rules?.ButtonRect("AddSquad") ?? new Rect2();
            if (squadRect.Size.X > 0) Click(squadRect.GetCenter());
            bool squadAdded = await WaitFor(() => store.RulesOf(team)?.Rules.Count == 1, 3);
            await Frames(3);
            bool woodPicked = rules != null && rules.Choose(0, "Category", (int)JobCategory.Wood);
            await Frames(3);
            rules?.SetAmount(0, store.Count(team, VillageRules.Food) + 1000);
            MakeRoom();
            int Members() => _session.Units.All.Count(u => u.Team == team && u.Squad == 1);
            bool recruited = await WaitFor(() => Members() == 2 && _session.Units.All.Where(u => u.Team == team && u.Squad == 1).All(u => u.Order == UnitOrder.Gather || JobRules.CategoryOf(u, id => BuildingDatabase.Get(_session.Buildings.Get(id)?.Def)) == JobCategory.Wood), 40); // 0.33: a sawmill (category Holz) of an earlier step counts too
            await Frames(3);
            if (!recruited)
                foreach (var m in _session.Units.All.Where(u => u.Team == team && u.Squad == 1))
                    GD.Print($"[auto] intelligence: member #{m.Id} order {m.Order} auto {m.Auto} at ({m.X:0.0}, {m.Z:0.0}) tree ({sx:0.0}, {sz - 3:0.0}) carry {m.CarryCount} fetching {m.Fetching} food {m.FoodTrip} activity {m.Activity} resting {m.Resting} free wood {_authority.StorageFree(team, Wood)}, team gathering {_session.Units.All.Count(u => u.Team == team && u.Order == UnitOrder.Gather)}, live tree near {(FindNode(m.X, m.Z, n => n.IsTree && !_session.Changes.IsDepleted(n.Id), 40) is { } lt ? $"({lt.X:0.0}, {lt.Z:0.0})" : "none")}");
            rulesText = rules?.Text ?? "";
            await Shot(dir, "intelligence_squad");
            window?.Close();
            CloseWindows49();
            var member = _session.Units.All.FirstOrDefault(u => u.Team == team && u.Squad == 1);
            if (member != null) units.Select(new[] { member.Id });
            await Wait(0.5);
            panel = units.Panel.IntelligenceText;
            if (member != null)
            {
                _world.TeleportPlayer(member.X + 2, member.Z + 4);
                await Wait(0.6);
                await Shot(dir, "intelligence_squad_panel");
            }
            units.Select(null);
            bool ok3 = level4 && squadAdded && woodPicked && recruited && rulesText.Contains("Trupp") && panel.Contains(IntelligenceRules.LevelText(4)) && panel.Contains("Trupp Holz (Regel 1)");
            GD.Print($"[auto] intelligence: level 4 {level4}, squad rule by click {squadAdded}, wood chosen {woodPicked}, members {Members()} chopping {recruited}, rules '{rulesText}', panel '{panel}' ok={ok3}");

            // 4) the switch "Alarm bei Feinden": a wolf in the village shelters the workers; all-clear by itself after 10 calm seconds.
            window = await OpenTownCentre();
            if (window != null && !window.Rules.IsOpen) await ClickRulesButton(window);
            await Frames(10); // the popup settles above the window
            var alarmRect = window?.Rules.ButtonRect("Preset_alarm") ?? new Rect2();
            if (alarmRect.Size.X > 0) Click(alarmRect.GetCenter());
            bool alarmAdded = await WaitFor(() => store.RulesOf(team)?.Rules.Count == 2, 3);
            window?.Close();
            CloseWindows49();
            long wolf = _authority.SpawnEnemy(CombatRules.Wolf, tf.CenterX + 18, tf.CenterZ - 18, tf.CenterX + 18, tf.CenterZ - 18);
            bool alarm = await WaitFor(() => store.RulesOf(team)?.RuleAlarm == true && _authority.AlarmActive(team), 4);
            window = await OpenTownCentre();
            await Frames(3);
            string line4 = window?.IntelligenceText ?? "";
            await Shot(dir, "intelligence_alarm");
            window?.Close();
            CloseWindows49();
            _authority.DebugKillEnemy(wolf, NetConst.HostNetId);
            await Wait(4);
            bool stillOn = _authority.AlarmActive(team);
            bool allClear = await WaitFor(() => !_authority.AlarmActive(team) && store.RulesOf(team)?.RuleAlarm == false, 15);
            bool ok4 = alarmAdded && alarm && line4.Contains("Alarm durch Regel") && stillOn && allClear;
            GD.Print($"[auto] intelligence: alarm rule by click {alarmAdded}, wolf in the village -> alarm {alarm}, line '{line4}', 4 s after it died still sheltering {stillOn}, all-clear by itself {allClear} ok={ok4}");

            // 5) "+ Arbeiterzahl" and "+ Betriebspause": their own fields in the rows.
            _session.Actions.Send(new SetWorkerRulesCommand(new List<WorkerRule>()));
            await WaitFor(() => store.RulesOf(team)?.Rules.Count == 0, 3);
            window = await OpenTownCentre();
            if (window != null && !window.Rules.IsOpen) await ClickRulesButton(window);
            await Frames(4);
            int wanted = 0;
            foreach (string name in new[] { "AddWorkers", "AddPause" })
            {
                var rect = window?.Rules.ButtonRect(name) ?? new Rect2();
                if (rect.Size.X > 0) Click(rect.GetCenter());
                wanted++;
                await WaitFor(() => store.RulesOf(team)?.Rules.Count == wanted, 3);
                await Frames(3);
            }
            rulesText = window?.Rules.Text ?? "";
            await Shot(dir, "intelligence_rules_more");
            var list = store.RulesOf(team)?.Rules ?? new List<WorkerRule>();
            bool ok5 = list.Count == 2 && rulesText.Contains("Winter") && rulesText.Contains("mindestens") && rulesText.Contains("pausieren") && rulesText.Contains("%");
            GD.Print($"[auto] intelligence: more rules '{string.Join(" | ", list.Select(IntelligenceRules.Text))}', rows '{rulesText}' ok={ok5}");
        }
        finally
        {
            window?.Close();
            CloseWindows49();
            cw.Close();
            units.Select(null);
            _authority.ClearEnemies();
            _session.Actions.Send(new SetWorkerRulesCommand(new List<WorkerRule>()));
            await ResetHeroProgress(); // later steps run with a fresh hero (level 2)
            await SetWorkerTechs(0); // 0.36: and without the worker techs
            await WaitFor(() => _authority.IntelligenceOf(team) == IntelligenceRules.BoardLevel, 3);
            if (_authority.AlarmActive(team)) _authority.Alarm(team, false);
            _authority.SetJobPriorities(team, prios0);
        }

        static void AddId(List<long> list, long unit)
        {
            if (unit > 0) list.Add(unit);
        }
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>
    /// Multiplayer step (roles "a" and "walk", group "intelligence"): a rule is refused at level 2; debug experience and
    /// "Arbeiter: Programmierbar" (command) lift the team to level 4, which the client sees in its mirror; a priority rule
    /// (Holz below the stock + 40 → Stein: Aus) holds and is active in the mirror; then a harmless rule (Holz &gt; 99999
    /// → Holz: Aus) stays for the save, and the hero goes back to level 1 (team level 2). Prints "[mp] intelligence: … ok=…".
    /// </summary>
    async Task MpIntelligence()
    {
        string result = "no worker techs";
        bool ok = false;
        var g = _session.Progress;
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        try
        {
            if (TechDatabase.Get(TechWorkersPlanning) == null || store == null) return;
            await ResetHeroProgress();
            await SetWorkerTechs(0); // 0.36
            if (!InGame) return;
            await WaitFor(() => !InGame || (store.RulesOf(team)?.Level ?? IntelligenceRules.BoardLevel) == IntelligenceRules.BoardLevel, 5);
            // Holds at once but changes nothing for the other steps' workers: "Stein" is already off in the test world.
            var rule = new WorkerRule { Subject = "item.wood", Below = true, Amount = store.Count(team, "item.wood") + 40, Action = IntelligenceRules.ActionPriority, Category = "stone", Value = JobRules.Off };
            _session.Actions.Send(new SetWorkerRulesCommand(new List<WorkerRule> { rule }));
            await Wait(1.0);
            bool refused = (store.RulesOf(team)?.Rules.Count ?? 0) == 0;
            _session.Actions.Send(new DebugTechCommand(TechWorkersCoordination));
            bool level = await WaitFor(() => !InGame || store.RulesOf(team)?.Level == 4, 5);
            if (!InGame) return;
            _session.Actions.Send(new SetWorkerRulesCommand(new List<WorkerRule> { rule }));
            bool active = await WaitFor(() => !InGame || (store.RulesOf(team)?.Rules.Count == 1 && store.RulesOf(team).IsActive(0)), 6);
            if (!InGame) return;
            string seen = RulesText(team, store.RulesOf(team));
            var keep = new WorkerRule { Subject = "item.wood", Below = false, Amount = 99999, Action = IntelligenceRules.ActionPriority, Category = "wood", Value = JobRules.Off };
            _session.Actions.Send(new SetWorkerRulesCommand(new List<WorkerRule> { keep }));
            bool kept = await WaitFor(() => !InGame || (store.RulesOf(team)?.Rules.Count == 1 && store.RulesOf(team).Rules[0].Amount == 99999 && store.RulesOf(team).Active.Count == 0), 5);
            await ResetHeroProgress();
            await SetWorkerTechs(0); // 0.36
            bool back = await WaitFor(() => !InGame || store.RulesOf(team)?.Level == IntelligenceRules.BoardLevel, 5);
            ok = refused && level && active && kept && back;
            result = $"netid=#{_session.Actions.LocalNetId} refused at level 2 {refused}, level 4 {level}, rule active {active}, kept rule {kept}, back to level 2 {back} seen {seen}";
        }
        finally
        {
            if (InGame) GD.Print($"[mp] intelligence: {result} ok={ok}");
        }
    }
}
