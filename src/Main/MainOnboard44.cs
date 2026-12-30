using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.44 (agent C) "Einstieg": task list, first-time tips and key bar (src/UI/Onboard44.cs, src/Game/Onboarding44.cs).
// - Task list: ticks from the local team's village stock, buildings and research (the mirror on a client); the ticks and
//   the folding are kept per world in world_state/tasks.json (a client keeps them per server under user://onboard44/).
//   0.49: one chapter per age; "Zeig mir" (MainOnboard49.cs). Hidden once the last chapter is done, or with the option
//   "Aufgabenliste" off.
// - Tips: polled events (build menu, village/research window, map, inventory, cave, night, raid, selected units); each
//   stays until "OK" and then never comes again (GameSettings.Onboard.TipsSeen), option "Tipps".
// - Key bar: keys for the situation; option "Tastenleiste" automatic (hides after 30 minutes of simulated play,
//   counted in sim ticks), on or off. Hidden while the debug window (F2) shows its own key line.
// Automated runs (--shots, --mp-test) keep all three off unless a test step switches them on (step "onboard44").
public partial class Main
{
    OnboardTaskState _tasks44;
    string _tasks44Path;
    long _onboardTick = -1;
    double _onboardRefresh;
    double _onboardUnsaved;
    bool _onboardTest;
    int _onboardAge = -1; // the age of the last refresh; -1 = first look at this world: what is done ticks without messages
    readonly Dictionary<string, double> _justTicked = new(); // task id -> TestClock when it was ticked

    bool OnboardOn => !AutomatedRun || _onboardTest;

    /// <summary>New world: loads the task list of this world (BindGameWindows).</summary>
    void BindOnboard44()
    {
        var ui = Onboard44.Ensure(_hud);
        ui.CollapseToggled -= OnTasksFolded;
        ui.CollapseToggled += OnTasksFolded;
        ui.TaskChosen -= ShowTaskWay;
        ui.TaskChosen += ShowTaskWay;
        ui.TipConfirmed -= OnTipRead;
        ui.TipConfirmed += OnTipRead;
        ui.HideTasks();
        ui.HideKeyBar();
        ui.CloseTip();
        _onboardAge = -1;
        _justTicked.Clear();
        _tasks44Path = TaskStatePath();
        _tasks44 = OnboardTaskState.Load(_tasks44Path);
        _onboardTick = -1;
        _onboardRefresh = 0;
    }

    /// <summary>world_state/tasks.json of the save; a client: one file per server address.</summary>
    string TaskStatePath()
    {
        if (_save != null) return Path.Combine(_save.FolderPath, "world_state", OnboardTaskState.FileName);
        if (_client == null) return null;
        string name = new string(_client.Address.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
        return Path.Combine(ProjectSettings.GlobalizePath("user://onboard44"), name + ".json");
    }

    void OnTasksFolded()
    {
        if (_tasks44 == null) return;
        _tasks44.Collapsed = !_tasks44.Collapsed;
        _tasks44.Save(_tasks44Path);
        _onboardRefresh = 0;
    }

    /// <summary>Every frame while playing (Main._Process): counts the key bar time, refreshes the three parts.</summary>
    void TickOnboard44(double delta)
    {
        var ui = Onboard44.Find(_hud);
        if (ui == null || _session == null) return;
        var s = GameSettings.Current.Onboard;

        // Simulated play time from the ticks this process saw (paused single player counts nothing).
        long tick = TestTick;
        if (_onboardTick >= 0 && tick > _onboardTick && OnboardOn)
        {
            double seconds = (tick - _onboardTick) * SimStep;
            bool crossed = OnboardRules.AddPlay(s, seconds);
            _onboardUnsaved += seconds;
            if (crossed || _onboardUnsaved >= 300)
            {
                _onboardUnsaved = 0;
                GameSettings.Current.Save();
            }
        }
        _onboardTick = tick;

        _onboardRefresh -= delta;
        if (_onboardRefresh > 0) return;
        _onboardRefresh = 0.25;
        if (!OnboardOn || _state != State.Playing)
        {
            ui.HideTasks();
            ui.HideKeyBar();
            if (!OnboardOn) ui.CloseTip();
            return;
        }
        if (!s.Tips) ui.CloseTip();
        RefreshTasks44(ui, s);
        CheckTips44(ui, s);
        if (OnboardRules.KeyBarVisible(s) && !_hud.KeyBarShown) ui.ShowKeyBar(OnboardRules.KeyBarItems(KeyContext44(), KeyText.Describer));
        else ui.HideKeyBar();
    }

    /// <summary>What the task list looks at, for the local clan.</summary>
    OnboardFacts TaskFacts() => new()
    {
        Team = VillageRules.LocalTeam,
        Village = _session.Village,
        Buildings = _session.Buildings?.All.ToList() ?? new List<Building>(),
        Units = _session.Units?.All ?? Enumerable.Empty<Unit>(),
        Tech = _session.Tech?.Of(VillageRules.LocalTeam),
        Backpack = item => _session.Inventory?.Count(item) ?? 0,
    };

    void RefreshTasks44(Onboard44 ui, OnboardSettings s)
    {
        if (_tasks44 == null)
        {
            ui.HideTasks();
            return;
        }
        var facts = TaskFacts();
        int age = facts.Age;
        var chapter = OnboardRules.Chapter(OnboardDatabase.Tasks, age).Where(t => !facts.Given(t)).ToList();
        bool first = _onboardAge < 0, newAge = !first && age != _onboardAge;
        bool wasAll = _tasks44.AllDone(chapter);
        _onboardAge = age;
        var ticked = OnboardRules.Update(_tasks44, OnboardDatabase.Tasks.Where(t => !facts.Given(t)).ToList(), facts);
        if (ticked.Count > 0)
        {
            _tasks44.Save(_tasks44Path);
            if (s.Tasks && !first) // a world played before: what is there already needs no praise
            {
                foreach (var id in ticked)
                {
                    _justTicked[id] = TestClock;
                    _hud.Feed.Message($"Aufgabe erledigt: {OnboardDatabase.Tasks.First(t => t.Id == id).Text}");
                }
                AudioManager.Play(Sfx.CraftDone);
            }
            GD.Print($"[onboard] task done: {string.Join(", ", ticked)}");
        }
        bool all = _tasks44.AllDone(chapter);
        string ageName = TechDatabase.Ages.Count > age ? TechDatabase.Ages[age].Name : "";
        if (s.Tasks && !first)
        {
            if (newAge && !all) _hud.Feed.Message($"Zeitalter {ageName}: Oben links stehen neue Aufgaben.");
            else if (all && !wasAll && !newAge && age == TechDatabase.Ages.Count - 1) _hud.Feed.Message("Alle Aufgaben erledigt – viel Spaß beim Weiterbauen!");
        }
        if (!s.Tasks || all)
        {
            ui.HideTasks();
            return;
        }
        var rows = OnboardRules.Rows(chapter, _tasks44, id => _justTicked.TryGetValue(id, out double at) && TestClock - at < OnboardRules.TickedSeconds).Select(t =>
        {
            bool done = _tasks44.IsDone(t.Id);
            var (have, need) = OnboardRules.Progress(t, facts);
            return new Onboard44.TaskRow(t.Id, OnboardRules.Line(t, have, need, done), KeyText.Resolve(OnboardRules.WithCosts(t.Hint)), done);
        }).ToList();
        ui.ShowTasks(rows, ageName, chapter.Count(t => _tasks44.IsDone(t.Id)), chapter.Count, _tasks44.Collapsed);
    }

    /// <summary>The first event of each kind shows its tip (one at a time; the next waits until the player closed this one).</summary>
    void CheckTips44(Onboard44 ui, OnboardSettings s)
    {
        if (!s.Tips || ui.TipShown) return;
        string due = TipEvent44();
        if (due == null || !OnboardRules.TipDue(s, due)) return;
        ui.ShowTip(OnboardDatabase.Tip(due));
        AudioManager.Play(Sfx.EventNotice);
        GD.Print($"[onboard] tip {due}");
    }

    /// <summary>"OK" on the bubble: this tip never comes again.</summary>
    void OnTipRead(string id)
    {
        if (OnboardRules.MarkSeen(GameSettings.Current.Onboard, id)) GameSettings.Current.Save();
    }

    /// <summary>The event happening now whose tip is due (first match in this order), or null.</summary>
    string TipEvent44()
    {
        var s = GameSettings.Current.Onboard;
        bool Due(string id, bool now) => now && OnboardRules.TipDue(s, id);
        var build = _hud.Build;
        if (Due("build_menu", build.IsOpen && build.Current != BuildMenu.Mode.Remove)) return "build_menu";
        if (Due("research", ResearchWindow.Find(_hud)?.IsOpen == true)) return "research";
        if (Due("village", VillageWindow.Find(_hud)?.IsOpen == true)) return "village";
        if (Due("map", MapWindow.Find(_hud)?.IsOpen == true)) return "map";
        if (Due("inventory", _hud.Inventory.IsOpen)) return "inventory";
        if (Due("cave", HeroUnderground)) return "cave";
        if (Due("raid", RaidHud.Find(_hud)?.Showing == true)) return "raid";
        if (Due("units", _world?.Units?.Selected.Count > 0)) return "units";
        if (Due("night", SleepRules.IsNight(_session.Clock?.Night ?? 0))) return "night";
        return null;
    }

    OnboardKeyContext KeyContext44()
    {
        var build = _hud.Build;
        if (build.IsOpen) return build.Current == BuildMenu.Mode.Remove ? OnboardKeyContext.Demolish : OnboardKeyContext.Build;
        if (HeroUnderground) return OnboardKeyContext.Cave;
        if (_world?.Units?.Selected.Count > 0) return OnboardKeyContext.Units;
        return OnboardKeyContext.World;
    }
}
