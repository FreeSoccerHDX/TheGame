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
    /// Tour step "onboard44": the task list ticks "Holz sammeln" from the village stock and keeps it in the world's
    /// tasks.json, folds by its title; the build menu tip shows once per profile; the key bar shows keys for the situation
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
        int wood0 = _session.Village.RawCount(team, "item.wood");
        var menu = _hud.Build;
        // Earlier steps may have built, researched and reached ages already: then every task but the wood ticks at once, the
        // list ends with the wood and hides (as it should). One goal out of reach keeps it open, whatever ran before.
        var open = OnboardDatabase.Tasks.First(t => t.Kind == OnboardRules.Age);
        int amount0 = open.Amount;
        try
        {
            open.Amount = 1000;
            menu.Close();
            _world.Units?.Select(null);
            settings.Onboard = new OnboardSettings();
            // Only the build menu tip is new: the others (night, map …) may not get in the way of this step.
            settings.Onboard.TipsSeen.AddRange(OnboardDatabase.Tips.Select(t => t.Id).Where(id => id != "build_menu"));
            _tasks44 = new OnboardTaskState();
            _authority.Village.Set(team, "item.wood", 0);
            _onboardTest = true;
            ui.CloseTip();

            // 1) Task list: open, "Holz sammeln 0/20", ticks from the stock, saved for the world.
            await Wait(0.6);
            bool listShown = ui.TasksShown;
            string first0 = ui.TaskLines.FirstOrDefault() ?? "";
            await Shot(dir, "onboard44_tasks");
            _authority.Village.Set(team, "item.wood", 30);
            await WaitUntil(() => _tasks44.IsDone("wood"), 5);
            await Wait(0.6);
            string first1 = ui.TaskLines.FirstOrDefault() ?? "";
            bool saved1 = _tasks44Path != null && OnboardTaskState.Load(_tasks44Path).IsDone("wood");
            _authority.Village.Set(team, "item.wood", 0);
            await Wait(0.6);
            bool stays = (ui.TaskLines.FirstOrDefault() ?? "").StartsWith("[x]");
            bool tasksOk = listShown && first0 == "[ ] Holz sammeln 0/20" && first1 == "[x] Holz sammeln" && saved1 && stays
                && ui.TasksTitle.Contains($"Aufgaben {_tasks44.Done.Count}/{OnboardRules.Visible(OnboardDatabase.Tasks, _session.Tech?.Of(VillageRules.LocalTeam)).Count}");

            // 1b) The warning column (agent D, also top left) starts below the open list, moves up when it folds.
            var column = Warnings;
            column?.Log.Clear();
            for (int i = 0; i < 3; i++) column?.Log.Add("test", $"Testwarnung {i}", TestClock);
            await Frames(4);
            bool Clear() => column != null && column.Visible && column.PanelRect.Position.Y >= ui.TaskRect.End.Y && !column.PanelRect.Intersects(ui.TaskRect);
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
            column?.Log.Clear();

            // 3) Key bar: world keys, build menu keys; tip on the first build menu only.
            bool keysWorld = ui.KeyBarShown && ui.KeyBarText.Contains("Bauen") && ui.KeyBarText.Contains("laufen");
            bool noTipYet = !ui.TipShown;
            menu.Open();
            await Wait(0.6);
            bool tip1 = ui.TipShown && ui.TipId == "build_menu" && ui.TipText.Length > 0 && !ui.TipText.Contains("{key:")
                && settings.Onboard.TipsSeen.Contains("build_menu");
            bool keysBuild = ui.KeyBarShown && ui.KeyBarText.Contains("drehen");
            await Shot(dir, "onboard44_tip");
            ui.CloseTip();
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
            open.Amount = amount0;
            menu.Close();
            ui.CloseTip();
            settings.Onboard = saved;
            _onboardTest = false;
            _authority.Village.Set(team, "item.wood", wood0);
            await Wait(0.3);
        }
    }
}
