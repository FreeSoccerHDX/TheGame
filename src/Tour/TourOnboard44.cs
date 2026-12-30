using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.44 (agent C): tour step "onboard44" (task list, first-time tip, key bar; MainOnboard44.cs).
public partial class Main
{
    /// <summary>
    /// Tour step "onboard44": the task list ticks "Holz sammeln" from the backpack and the stock, "Holz ins Dorflager bringen" from the stock only, and keeps it in the world's
    /// tasks.json, folds by its title; the build menu tip comes back until "OK", then never; the key bar shows keys for the situation
    /// and hides after 30 simulated minutes on "Automatisch"; "Aufgabenliste" off hides the list.
    /// Screenshots onboard44_*. Prints "[auto] onboard44: … ok=…".
    /// </summary>
    async Task TourOnboard44(string dir)
    {
        var ui = Onboard44.Find(_hud);
        if (ui == null || _session?.Village == null || _authority == null)
        {
            GD.Print("[auto] onboard44: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var settings = GameSettings.Current;
        var saved = settings.Onboard;
        int wood0 = _session.Village.RawCount(team, "item.wood"), carried0 = _session.Inventory.Count("item.wood");
        var tech = _session.Tech.Team(team);
        string age0 = tech.Age;
        var menu = _hud.Build;
        try
        {
            // Earlier steps may have reached ages already: the step looks at the chapter of the first one, whose last goal (the
            // next age) stays open then.
            tech.Age = TechDatabase.Ages[0].Id;
            menu.Close();
            _world.Units?.Select(null);
            settings.Onboard = new OnboardSettings();
            // Only the build menu tip is new: the others (night, map …) may not get in the way of this step.
            settings.Onboard.TipsSeen.AddRange(OnboardDatabase.Tips.Select(t => t.Id).Where(id => id != "build_menu"));
            _tasks44 = new OnboardTaskState();
            _tasks44.Done.AddRange(new[] { "workers", "send" });
            _onboardAge = -1;
            _authority.Village.Set(team, "item.wood", 0);
            if (carried0 > 0) _session.Inventory.Remove("item.wood", carried0);
            _onboardTest = true;
            ui.CloseTip();

            // 1) Task list: open, "Holz sammeln 0/20", ticks from the backpack, depositing from the stock, saved for the world.
            await Wait(0.6);
            bool listShown = ui.TasksShown;
            string first0 = ui.TaskLines.FirstOrDefault() ?? "";
            await Shot(dir, "onboard44_tasks");
            _session.Inventory.Add("item.wood", 20);
            await WaitUntil(() => _tasks44.IsDone("wood"), 5);
            await Wait(0.6);
            bool deposit = !_tasks44.IsDone("deposit") && ui.TaskLines.Contains("[ ] Holz ins Dorflager bringen 0/20") && ui.HintText.Contains("Alles einlagern");
            string first1 = ui.TaskLines.FirstOrDefault() ?? "";
            bool saved1 = _tasks44Path != null && OnboardTaskState.Load(_tasks44Path).IsDone("wood");
            _authority.Village.Set(team, "item.wood", 30);
            await WaitUntil(() => _tasks44.IsDone("deposit"), 5);
            _authority.Village.Set(team, "item.wood", 0);
            _session.Inventory.Remove("item.wood", 20);
            await Wait(0.6);
            bool stays = _tasks44.IsDone("wood") && deposit;
            var chapter = OnboardRules.Chapter(OnboardDatabase.Tasks, 0).Where(t => !TaskFacts().Given(t)).ToList();
            bool tasksOk = listShown && first0 == "[ ] Holz sammeln 0/20" && first1 == "[x] Holz sammeln" && saved1 && stays
                && ui.TasksTitle.Contains($"Aufgaben {chapter.Count(t => _tasks44.IsDone(t.Id))}/{chapter.Count} · {TechDatabase.Ages[0].Name}");

            // 1b) The open warning history (agent D, also top left) starts below the open list, moves up when it folds.
            var column = Warnings;
            column?.Log.Clear();
            for (int i = 0; i < 3; i++) column?.Log.Add("test", $"Testwarnung {i}", TestClock);
            if (column is { Expanded: false }) column.Toggle(); // 0.54: closed only the chip beside the help button
            await Frames(6);
            bool Clear() => column != null && column.PanelRect.Size.Y > 0 && column.PanelRect.Position.Y >= ui.TaskRect.End.Y && !column.PanelRect.Intersects(ui.TaskRect);
            bool belowOpen = Clear();
            float topOpen = column?.PanelRect.Position.Y ?? 0;
            await Shot(dir, "onboard44_warnings");

            // 2) Folding by the title line, kept in the state.
            ui.ClickHeader();
            await Wait(0.6);
            bool folded = ui.TasksCollapsed && _tasks44.Collapsed && OnboardTaskState.Load(_tasks44Path).Collapsed;
            bool belowFolded = Clear() && (column.PanelRect.Position.Y < topOpen || topOpen <= WarningColumn.Top + 0.5f);
            await Shot(dir, "onboard44_warnings_folded");
            ui.ClickHeader();
            await Wait(0.6);
            bool unfolded = !ui.TasksCollapsed && !_tasks44.Collapsed;
            bool belowAgain = Clear();
            GD.Print(Inv($"[auto] onboard44: warning column below the task list: open {belowOpen} (top {topOpen:0}, list ends {ui.TaskRect.End.Y:0}), folded moves up {belowFolded}, unfolded {belowAgain} ok={belowOpen && belowFolded && belowAgain}"));
            column?.Reset();

            // 3) Key bar: world keys, build menu keys; tip on the first build menu only.
            bool keysWorld = ui.KeyBarShown && ui.KeyBarText.Contains("Bauen") && ui.KeyBarText.Contains("laufen");
            bool noTipYet = !ui.TipShown;
            menu.Open();
            await Wait(0.6);
            bool tip1 = ui.TipShown && ui.TipId == "build_menu" && ui.TipText.Length > 0 && !ui.TipText.Contains("{key:")
                && !settings.Onboard.TipsSeen.Contains("build_menu"); // 0.49: read only once the player says so
            bool keysBuild = ui.KeyBarShown && ui.KeyBarText.Contains("drehen");
            await Shot(dir, "onboard44_tip");
            Click(ui.TipOkRect.GetCenter());
            await Frames(2);
            tip1 &= !ui.TipShown && settings.Onboard.TipsSeen.Contains("build_menu");
            menu.Close();
            await Wait(0.4);
            menu.Open();
            await Wait(0.6);
            bool once = !ui.TipShown;
            menu.Close();
            await Wait(0.4);

            // 4) "Automatisch": hidden after 30 simulated minutes (counted in ticks), back with "An".
            settings.Onboard.KeyBarSeconds = OnboardRules.KeyBarAutoSeconds - 1.0;
            await Wait(0.5);
            bool before = ui.KeyBarShown;
            long t0 = TestTick;
            await WaitUntil(() => !ui.KeyBarShown, 6);
            long ticks = TestTick - t0;
            bool hidden = !ui.KeyBarShown && settings.Onboard.KeyBarSeconds >= OnboardRules.KeyBarAutoSeconds && ticks >= TicksOf(0.5);
            settings.Onboard.KeyBar = OnboardRules.KeyBarOn;
            await Wait(0.6);
            bool on = ui.KeyBarShown;
            settings.Onboard.KeyBar = OnboardRules.KeyBarOff;
            await Wait(0.6);
            bool off = !ui.KeyBarShown;
            bool keyBarOk = keysWorld && keysBuild && before && hidden && on && off;

            // 5) Option "Aufgabenliste" off hides the list.
            settings.Onboard.Tasks = false;
            await Wait(0.6);
            bool tasksOff = !ui.TasksShown;
            settings.Onboard.Tasks = true;
            await Wait(0.6);
            bool tasksOn = ui.TasksShown;

            // 6) All tasks done: the list hides.
            var kept = _tasks44;
            _tasks44 = new OnboardTaskState { Done = OnboardDatabase.Tasks.Select(t => t.Id).ToList() };
            await Wait(0.6);
            bool allDone = tasksOn && !ui.TasksShown;
            _tasks44 = kept;

            bool ok = allDone && tasksOk && folded && unfolded && noTipYet && tip1 && once && keyBarOk && tasksOff;
            GD.Print($"[auto] onboard44: list {listShown} '{first0}' -> '{first1}' saved {saved1} stays {stays} title '{ui.TasksTitle}', folded {folded} unfolded {unfolded}, " +
                     $"no tip before {noTipYet}, tip {tip1} once {once}, keys world {keysWorld} build {keysBuild}, key bar before {before} hidden {hidden} after {ticks} ticks, on {on} off {off}, list off {tasksOff}, hidden when all are done {allDone} ok={ok}");
        }
        finally
        {
            tech.Age = age0;
            if (carried0 > 0) _session.Inventory.Add("item.wood", carried0);
            menu.Close();
            ui.CloseTip();
            settings.Onboard = saved;
            _onboardTest = false;
            _authority.Village.Set(team, "item.wood", wood0);
            await Wait(0.3);
        }
    }
}
