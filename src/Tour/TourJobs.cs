using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// Automated checks of the job board (0.12, GameAuthority.Jobs.cs): single-player tour step and multiplayer step.
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots), after TourVillage: the storehouse built there raised the storage
    /// capacity (bar "/300"); the wood store is filled up and three workers ordered to a tree sit down and
    /// rest (screenshot "jobs_rest"), stay seated when a little wood is taken out and get up when their rest
    /// time is over (JobTime fast-forward); the "Bauen" priority is raised with real clicks in the town
    /// centre window (screenshot "jobs_window"); a storehouse site is placed and the idle workers build it
    /// by themselves (screenshot "jobs"), which raises the capacity by 100. Prints "[auto] jobs: …".
    /// </summary>
    async Task TourJobs(string dir)
    {
        var p = _world?.Player;
        var units = _world?.Units;
        var store = _session?.Village;
        var lagerDef = BuildingDatabase.Get(VillageRules.Storehouse);
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null);
        if (p == null || units == null || store == null || _authority == null || lagerDef == null || tc == null)
        {
            GD.Print("[auto] jobs: setup ok=False (no player, units, village or town centre)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        const string Wood = "item.wood";
        var rig = _world.Rig;
        var ids = new List<long>();
        // TourWorkers may have left its chest drop-off test hooks in place: the real village rules from here on.
        _authority.DropOffOverride = null;
        _authority.DepositOverride = null;
        try
        {
            // 1) Capacity: town centre 200 + the storehouse of TourVillage 100.
            int lagers = _session.Buildings.All.Count(b => b.Def == lagerDef.Id && b.Construction == null);
            int cap0 = _authority.StorageCapacity(team, Wood);
            await Wait(1.2);
            string bar = _hud.Resources.Text;
            bool capOk = cap0 == 200 + 100 * lagers && lagers >= 1 && bar.Contains($"Holz {store.Count(team, Wood)}/{cap0}");
            GD.Print($"[auto] jobs: capacity wood {cap0} (town centre + {lagers} storehouse), food {_authority.StorageCapacity(team, VillageRules.Food)}, bar '{bar}' ok={capOk}");

            // 2) Full store: workers ordered to a tree rest instead of chopping.
            var tf = tc.GetFootprint();
            var tree = FindNode(tf.CenterX, tf.CenterZ, n => n.IsTree && !_session.Changes.IsDepleted(n.Id), 200);
            if (tree == null)
            {
                GD.Print("[auto] jobs: no tree near the town centre ok=False");
                return;
            }
            _authority.VillageDeposit(team, Wood, cap0);
            bool full = store.Count(team, Wood) == cap0;
            double sx = tree.X, sz = tree.Z + 3.5; // next to the tree (the storehouse may be far)
            for (int i = 0; i < 3; i++) ids.Add(_authority.SpawnWorker(team, sx - 1.2 + i * 1.2, sz + 1.5));
            var mine = ids.Select(_session.Units.Get).ToList();
            _authority.OrderUnits(NetConst.HostNetId, new UnitOrderCommand(ids, UnitOrder.Gather, tree.X, tree.Z, tree.Id));
            double units0 = _session.Changes.UnitsLeft(tree.Id, tree.MaxUnits, tree.RegenPerHour);
            bool rested = await WaitFor(() => mine.All(u => u.Resting), 40);
            _world.TeleportPlayer(tree.X + 2.5, tree.Z + 6);
            rig.RotateTo(0f);
            rig.ZoomTo(9f, 38f);
            rig.SnapToTarget();
            await Wait(1.5);
            bool sitting = ids.All(id => units.ModelOf(id)?.RestAmount > 0.5f);
            string panel = UnitRules.JobText(mine[0]);
            double waits = mine.Min(u => _authority.RestUntil(u) - _authority.JobTime);
            await Shot(dir, "jobs_rest");
            // 0.13: resting at the full store counts as idle for the player (button "Untätige Arbeiter", ".").
            await Wait(0.6);
            int idleShown = units.Panel == null ? -1 : units.Panel.IdleCount + units.Panel.WaitingCount; // 0.49: apart, both reached by "."
            int idleWant = _session.Units.All.Count(u => u.Team == team && UnitRules.CountsAsIdle(u));
            string idleText = units.Panel?.WaitingButton.TooltipText ?? ""; // 0.42: the words are in the tooltip
            var cycled = new HashSet<long>();
            for (int k = 0; k < idleWant + 1; k++)
            {
                units.SelectNextIdle();
                foreach (long sid in units.Selected) cycled.Add(sid);
            }
            units.Select(Array.Empty<long>());
            rig.SnapToTarget();
            bool idleOk = idleShown == idleWant && ids.All(cycled.Contains) && idleText.Contains("wart") && units.Panel?.WaitingButton.Visible == true;
            GD.Print($"[auto] jobs: resting workers count as idle: button '{idleText}' ({idleShown}, want {idleWant}), '.' reaches the resting ones {ids.All(cycled.Contains)} ok={idleOk}");
            bool chopped = _session.Changes.UnitsLeft(tree.Id, tree.MaxUnits, tree.RegenPerHour) < units0;
            GD.Print(Inv($"[auto] jobs: store full {full}, workers {string.Join(",", ids.Select(i => "#" + i))} rest {rested} sitting {sitting} '{panel}', next check in {waits:0} s, chopped {chopped} ok={full && rested && sitting && !chopped && waits >= JobRules.RestMinSeconds - 60}"));

            // A little room: they stay seated; when their time is up they work again.
            store.Take(team, Wood, 60);
            await Wait(3.0);
            bool stayed = mine.All(u => u.Resting);
            _authority.JobTime = mine.Max(u => _authority.RestUntil(u)) + 0.1;
            bool resumed = await WaitFor(() => mine.All(u => !u.Resting) && mine.Any(u => u.Activity == UnitActivity.Work || u.CarryCount > 0), 20);
            GD.Print($"[auto] jobs: 60 wood taken -> still resting {stayed}; after the rest time working again {resumed} ok={stayed && resumed}");

            // 3) The town centre window: the tab "Arbeit" shows the priorities in the page (0.39); "Bauen" to "Sehr hoch" with real clicks.
            _authority.OrderUnits(NetConst.HostNetId, new UnitOrderCommand(ids, UnitOrder.Idle, 0, 0));
            _world.TeleportPlayer(tf.CenterX, tf.Z0 + tf.D + 1.2);
            rig.ZoomTo(18f, 50f);
            rig.SnapToTarget();
            await Wait(0.5);
            UseBuildingNow(tc);
            await Frames(3);
            var window = VillageWindow.Find(_hud);
            window?.ShowTab(VillageWindow.TabVillage);
            await Frames(3);
            bool hiddenFirst = window != null && window.IsOpen && !window.Jobs.Shown && window.FindChild("JobsButton", true, false) == null;
            await Wait(0.3);
            await Shot(dir, "jobs_town_centre");
            if (window != null) Click(window.TabRect(VillageWindow.TabWork).GetCenter());
            await Frames(4);
            bool popupOpen = window != null && window.Jobs.Shown;
            int options = window?.Jobs.OptionCount ?? 0;
            int clicks = 0;
            if (popupOpen)
            {
                // "Niedrig" first (one step), then "Sehr hoch".
                Click(window.Jobs.OptionRect(JobCategory.Build, JobRules.Low).GetCenter());
                clicks++;
                await Frames(4);
            }
            bool lowSet = _authority.JobPriority(team, JobCategory.Build) == JobRules.Low;
            if (popupOpen)
            {
                Click(window.Jobs.OptionRect(JobCategory.Build, JobRules.VeryHigh).GetCenter());
                clicks++;
                await Frames(4);
            }
            await Wait(0.4);
            string jobsText = window?.JobsText ?? "";
            string capText = window?.CapacityText ?? "";
            await Shot(dir, "jobs_window");
            bool prioOk = hiddenFirst && popupOpen && options == 6 && lowSet && _authority.JobPriority(team, JobCategory.Build) == JobRules.VeryHigh
                && jobsText.Contains("Bauen Sehr hoch") && capText.Contains(cap0.ToString());
            GD.Print($"[auto] jobs: window '{jobsText}' | '{capText}', not on Dorf and no header button {hiddenFirst}, shown on the tab Arbeit {popupOpen} with {options} choices, Niedrig {lowSet}, {clicks} clicks ok={prioOk}");
            window?.Close();
            _hud.Inventory.Close();

            // 4) A storehouse site: the idle workers build it by themselves (the hero does not help).
            for (int i = 0; i < 2; i++) ids.Add(_authority.SpawnWorker(team, tf.CenterX - 1 + i * 2, tf.Z0 + tf.D + 3.0));
            var menu = _hud.Build;
            menu.Open();
            menu.Select(lagerDef.Id);
            await Frames(2);
            var spot = FreeCell(lagerDef, (int)Math.Floor(p.WorldX) + 4, (int)Math.Floor(p.WorldZ) + 3) ?? FreeCell(lagerDef, (int)Math.Floor(p.WorldX) - 6, (int)Math.Floor(p.WorldZ) + 3);
            string problem = spot is { } sp ? menu.PlaceAt(sp.X, sp.Z) : "no free spot";
            await Frames(3);
            menu.Close();
            var site = spot is { } s2 ? _session.Buildings.All.FirstOrDefault(b => b.Def == lagerDef.Id && b.X == s2.X && b.Z == s2.Z) : null;
            if (site == null)
            {
                GD.Print($"[auto] jobs: storehouse site not placed '{problem}' ok=False");
                return;
            }
            int heroCycles = HeroBuildCycles;
            var builders = new HashSet<long>();
            bool shot = false;
            ulong t0 = SimMsec();
            var sf = site.GetFootprint();
            while (SimMsec() - t0 < 90000 && _session.Buildings.Get(site.Id)?.Construction != null)
            {
                await Frames(3);
                foreach (var u in _session.Units.All)
                    if (u.Order == UnitOrder.Build && u.Target == site.Id && u.Auto) builders.Add(u.Id);
                if (!shot && _session.Units.All.Count(u => u.Target == site.Id && u.Order == UnitOrder.Build && u.Activity == UnitActivity.Work) >= 1)
                {
                    shot = true;
                    _world.TeleportPlayer(sf.CenterX + 1, sf.Z0 + sf.D + 4.5);
                    rig.RotateTo(0f);
                    rig.ZoomTo(10f, 40f);
                    rig.SnapToTarget();
                    await Wait(1.2);
                    await Shot(dir, "jobs");
                }
            }
            bool built = _session.Buildings.Get(site.Id)?.Construction == null;
            if (!shot) await Shot(dir, "jobs");
            await Wait(1.5);
            int cap1 = _authority.StorageCapacity(team, Wood);
            GD.Print(Inv($"[auto] jobs: site #{site.Id} built by idle workers {built} after {(SimMsec() - t0) / 1000.0:0.0} s, automatic builders {builders.Count}, hero cycles {HeroBuildCycles - heroCycles}, capacity {cap0} -> {cap1}, bar '{_hud.Resources.Text}' ok={built && builders.Count >= 2 && HeroBuildCycles == heroCycles && cap1 == cap0 + 100}"));
        }
        catch (Exception e)
        {
            GD.Print($"[auto] jobs: failed {e.Message} ok=False");
        }
        finally
        {
            _authority.SetJobPriorities(team, JobRules.OffPriorities);
            if (ids.Count > 0) _authority.OrderUnits(NetConst.HostNetId, new UnitOrderCommand(ids, UnitOrder.Idle, 0, 0));
            _hud.Build.Close();
            VillageWindow.Find(_hud)?.Close();
            _hud.Inventory.Close();
        }
    }

    // ---------------------------------------------------------------- multiplayer

    /// <summary>Logs the job priorities of team 1 at join and whenever they change ("[mp] jobs-config …", tools/mp_test.ps1).</summary>
    void MpWatchJobs()
    {
        string last = null;
        void Log()
        {
            var table = _session.Village.JobsOf(VillageRules.DefaultTeam);
            string text = "team=1 " + string.Join(" ", JobRules.Keys.Select(k => $"{k}={JobRules.Priority(table, JobRules.Parse(k).Value)}"));
            if (text == last) return;
            last = text;
            GD.Print($"[mp] jobs-config {text}");
        }
        Log();
        _session.Village.Changed += _ => Log();
    }

    /// <summary>
    /// Multiplayer test step (roles "a" and "walk"), after MpVillage: spawns two workers, raises "Bauen" to
    /// "Hoch" (JobPriorityCommand), places a storehouse site and waits until idle workers built it by
    /// themselves (no hero work); the storage capacity the client computes rises by 100. Sets "Bauen" back
    /// to "Aus". Prints "[mp] jobs: … ok=…".
    /// </summary>
    async Task MpJobs()
    {
        var p = _world.Player;
        var inv = _session.Inventory;
        var store = _session.Village;
        const int team = VillageRules.DefaultTeam;
        var lagerDef = BuildingDatabase.Get(VillageRules.Storehouse);
        int need = lagerDef?.Cost.FirstOrDefault(c => c.Item == "item.wood")?.Amount ?? 10;
        string result = "not started";
        bool ok = false;
        int food0 = JobRules.Priority(store.JobsOf(team), JobCategory.Food);
        try
        {
            // 0.13: a level that did not exist in 0.12 ("Sehr niedrig") travels like the others (observer: "[mp] jobs-config … food=1"); "Nahrung"
            // because no food building is near here (wood on would send the builders off to chop).
            _session.Actions.Send(new JobPriorityCommand("food", JobRules.VeryLow));
            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnWorkersCommand(2, p.WorldX + 1.5, p.WorldZ - 1.5));
            await WaitFor(() => !InGame || _session.Units.All.Count(u => !known.Contains(u.Id)) >= 2, 10);
            _session.Actions.Send(new JobPriorityCommand("build", JobRules.MaxPriority));
            bool config = await WaitFor(() => !InGame || (JobRules.Priority(store.JobsOf(team), JobCategory.Build) == JobRules.MaxPriority
                && JobRules.Priority(store.JobsOf(team), JobCategory.Food) == JobRules.VeryLow), 8);
            if (!InGame) return;
            // Wood for the site (stockpile + inventory), gathered without the "[mp] gather target" line.
            // 0.43 fix: up to 6 trees; other players may have felled part of the nearest ones (r43a: 1 + 3 + 5 = 9 of 10 wood,
            // the storehouse was refused for its cost: "no free spot").
            for (int tries = 0; tries < 6 && InGame && inv.Count("item.wood") + store.Count(team, "item.wood") < need; tries++)
            {
                var tree = FindNode(p.WorldX, p.WorldZ, n => n.IsTree && !_session.Changes.IsDepleted(n.Id), 60);
                if (tree == null) break;
                p.StartGathering(tree);
                await WaitFor(() => !InGame || !p.IsGathering || _session.Changes.IsDepleted(tree.Id), 30);
                if (p.IsGathering) p.StopGathering();
                await Wait(0.5);
            }
            if (!InGame) return;
            int cap0 = StorageRules.Capacity(_session.Buildings.All, team, "item.wood");
            var menu = _hud.Build;
            menu.Open();
            menu.Select(lagerDef.Id);
            for (int turns = 0; turns < 8 && menu.BuildRotation != 0; turns++) menu.Rotate(); // FreeCell checks turn 0
            await Frames(2);
            var spot = FreeCell(lagerDef, (int)Math.Floor(p.WorldX) - 3, (int)Math.Floor(p.WorldZ) - 3)
                       ?? FreeCell(lagerDef, (int)Math.Floor(p.WorldX) + 3, (int)Math.Floor(p.WorldZ) - 2);
            string problem = spot is { } sp ? menu.PlaceAt(sp.X, sp.Z) : "no free spot";
            Building Found() => spot is { } s2 ? _session.Buildings.All.FirstOrDefault(b => b.Def == lagerDef.Id && b.X == s2.X && b.Z == s2.Z) : null;
            await WaitFor(() => !InGame || Found() != null, 5);
            menu.Close();
            var site = Found();
            if (site == null)
            {
                result = $"storehouse not placed: {problem}";
                return;
            }
            int hero = HeroBuildCycles;
            var builders = new HashSet<long>();
            ulong t0 = SimMsec();
            while (InGame && SimMsec() - t0 < 90000 && _session.Buildings.Get(site.Id)?.Construction != null)
            {
                await Wait(0.2);
                foreach (var u in _session.Units.All)
                    if (u.Order == UnitOrder.Build && u.Target == site.Id && u.Auto) builders.Add(u.Id);
            }
            if (!InGame) return;
            bool built = _session.Buildings.Get(site.Id)?.Construction == null;
            await Wait(0.5);
            int cap1 = StorageRules.Capacity(_session.Buildings.All, team, "item.wood");
            ok = config && built && builders.Count >= 1 && HeroBuildCycles == hero && cap1 == cap0 + 100;
            result = Inv($"config build=Sehr hoch food=Sehr niedrig {config}, site #{site.Id} built by workers {built} (automatic builders {string.Join(",", builders.Select(b => "#" + b))}, hero cycles {HeroBuildCycles - hero}) in {(SimMsec() - t0) / 1000.0:0.0} s, capacity {cap0} -> {cap1}");
        }
        finally
        {
            if (InGame)
            {
                _session.Actions.Send(new JobPriorityCommand("build", 0));
                _session.Actions.Send(new JobPriorityCommand("food", food0));
                GD.Print($"[mp] jobs: {result} ok={ok}");
                await Wait(1.0);
                if (InGame) GD.Print($"[mp] village-final {VillageText(_session.Village)}"); // the stockpile after this step (compared by tools/mp_test.ps1)
            }
        }
    }
}
