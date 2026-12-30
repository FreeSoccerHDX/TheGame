using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.49 package A "Einstieg": tour step "start49".
public partial class Main
{
    /// <summary>
    /// Tour step "start49": the task list of the first age with its hint and "Zeig mir" (build card, town centre, research,
    /// worker), the job board that does nothing below worker level 2, the troop key line above the key bar and the group
    /// tiles, "Hilfe" and "Held gestalten" in the pause menu, the village behind the main menu, the short form of "Neue
    /// Welt" and the loading screen (picture, tips that change). With --loading-pictures it also takes the pictures for
    /// assets/ui/loading (tools/build_loading.ps1). Prints "[auto] start49: … ok=…".
    /// </summary>
    async Task TourStart49(string dir)
    {
        var ui = Onboard44.Find(_hud);
        if (ui == null || _authority == null || _world?.Player is not { } p)
        {
            GD.Print("[auto] start49: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var settings = GameSettings.Current;
        var savedOnboard = settings.Onboard;
        string savedTab = settings.TownCentreTab, lookBefore = settings.Skin, folder = _save.FolderPath;
        var tech = _session.Tech.Team(team);
        string age0 = tech.Age;
        var size0 = GetWindow().Size;
        int scale0 = settings.UiScale;
        try
        {
            CloseForWay();
            _hud.Build.Close();
            _world.Units?.Select(null);
            tech.Age = TechDatabase.Ages[0].Id; // earlier steps may have reached a later age
            settings.Onboard = new OnboardSettings { KeyBar = OnboardRules.KeyBarOn };
            settings.Onboard.TipsSeen.AddRange(OnboardDatabase.Tips.Select(t => t.Id));
            _tasks44 = new OnboardTaskState();
            _tasks44.Done.AddRange(OnboardRules.Chapter(OnboardDatabase.Tasks, 0).Select(t => t.Id).Where(id => id is not ("jobs" or "baskets" or "age")));
            tech.Researched.Remove("tech.baskets");
            _onboardAge = -1;
            _onboardTest = true;
            await Wait(0.7);

            // 1) The list: title with the age, the hint of the first open task with costs, "Zeig mir".
            bool title = ui.TasksTitle.Contains("Aufgaben") && ui.TasksTitle.EndsWith(TechDatabase.Ages[0].Name);
            bool hint = ui.HintText.Length > 20 && !ui.HintText.Contains('{') && ui.ShowMeRect.Size.X > 20 && UiScale.Fits(ui.TaskRect, GetViewport().GetVisibleRect());
            await Shot(dir, "start49_aufgaben");
            string first = ui.TaskLines.FirstOrDefault();
            Click(ui.ShowMeRect.GetCenter());
            bool clicked = await WaitFor(() => LastTaskWay.Length > 0, 2);
            string wayFirst = LastTaskWay;
            GD.Print($"[auto] start49: list '{ui.TasksTitle}' first '{first}', hint {hint}, a click on 'Zeig mir' -> '{wayFirst}' ok={title && hint && clicked}");

            // 2) "Zeig mir" of other kinds of tasks.
            ShowTaskWay("gatherer");
            await Frames(3);
            bool card = _hud.Build.IsOpen && _hud.Build.Selected?.Id == "building.gatherer";
            await Shot(dir, "start49_bauen");
            _hud.Build.Close();
            ShowTaskWay("age");
            await Frames(3);
            var research = ResearchWindow.Find(_hud);
            bool ageCard = research is { IsOpen: true } && research.Selected == TechDatabase.Ages[1].Id;
            research?.Close();
            if (!_session.Units.All.Any(u => u.Team == team && u.Kind == UnitRules.Worker))
            {
                _session.Actions.Send(new DebugSpawnWorkersCommand(1, p.WorldX + 3, p.WorldZ + 3));
                await WaitFor(() => _session.Units.All.Any(u => u.Team == team && u.Kind == UnitRules.Worker), 6);
            }
            ShowTaskWay("send");
            await Frames(3);
            bool worker = _world.Units.Selected.Count == 1;
            _world.Units.Select(null);
            GD.Print($"[auto] start49: show me: build card {card}, age in the research {ageCard}, a worker selected {worker} ok={card && ageCard && worker}");

            // 3) The job board below worker level 2: grey, with the way to the research.
            var centre = OwnBuilding(VillageRules.TownCenter);
            var village = VillageWindow.Find(_hud);
            var rules = _authority.Village.RulesOf(team)?.Clone();
            _world.TeleportPlayer(centre.GetFootprint().CenterX, centre.GetFootprint().Z0 - 2);
            ShowTaskWay("jobs");
            bool opened = await WaitFor(() => VillageWindow.Find(_hud) is { IsOpen: true } w && w.BuildingId == centre.Id, 15);
            village = VillageWindow.Find(_hud);
            var board = village?.FindChildren("*", "", true, false).OfType<JobsSection>().FirstOrDefault();
            bool locked = opened && board != null && await WaitFor(() =>
            {
                _authority.Village.SetRules(team, new WorkerRulesData { Level = 0 });
                return board.Locked && board.IsVisibleInTree() && board.ResearchRect.Size.X > 20;
            }, 5);
            if (locked) _authority.Village.SetRules(team, new WorkerRulesData { Level = 0 });
            await Shot(dir, "start49_arbeit");
            bool toResearch = false;
            // The authority works the level out again four times a second (TickIntelligence) and unlocks the table: lock it right
            // before the click, and once more should that tick have come between.
            for (int i = 0; locked && !toResearch && i < 6; i++)
            {
                _authority.Village.SetRules(team, new WorkerRulesData { Level = 0 });
                await Frames(2);
                if (!board.Locked || board.ResearchRect.Size.X <= 20) continue;
                Click(board.ResearchRect.GetCenter());
                toResearch = await WaitFor(() => ResearchWindow.Find(_hud) is { IsOpen: true } r && r.Selected == TechRules.WorkerTech(1).Id, 1);
            }
            if (rules != null) _authority.Village.SetRules(team, rules);
            ResearchWindow.Find(_hud)?.Close();
            village?.Close();
            GD.Print($"[auto] start49: job board without worker level 2: window {opened}, grey {locked}, button to the research {toResearch} ok={opened && locked && toResearch}");

            await LookFromAfar(dir, centre);
            await DigitHint49(dir, ui, settings.Onboard, p);
            await PauseHelp49(dir);

            // Back in the main menu (the tour world stays saved).
            tech.Age = age0;
            _onboardTest = false;
            settings.Onboard = savedOnboard;
            SaveNow(quiet: true);
            await WaitSaved();
            EnterMenu();
            await Menu49(dir);
        }
        finally
        {
            if (_state != State.Menu) tech.Age = age0;
            _onboardTest = false;
            settings.Onboard = savedOnboard;
            settings.TownCentreTab = savedTab;
            settings.Skin = lookBefore;
            settings.Save(); // "Übernehmen" stored the test look: the next run would start with it
            settings.UiScale = scale0;
            GetWindow().Size = size0;
            UiScale.Refresh();
            _loading.Visible = false;
            if (_state == State.Menu)
            {
                LoadWorld(SaveSystem.ListWorlds().First(s => s.FolderPath == folder));
                await WaitUntil(() => _state == State.Playing, 90);
                await Wait(0.5);
            }
            GD.Print($"[auto] start49: back in the tour world ok={_state == State.Playing && _save?.FolderPath == folder}");
        }
    }

    /// <summary>Selected soldiers: the line about 1–9 stands above the key bar, a few times only; stored groups are tiles to click.</summary>
    async Task DigitHint49(string dir, Onboard44 ui, OnboardSettings s, PlayerCharacter p)
    {
        var hint = DigitKeyHint.Find(_hud);
        _session.Actions.Send(new DebugTroopsCommand("spawn", MilitaryRules.Kinds.First().Id, p.WorldX + 4, p.WorldZ - 4, 3));
        await WaitFor(() => _session.Units.All.Count(u => u.Team == VillageRules.DefaultTeam && MilitaryRules.IsSoldier(u)) >= 3, 6);
        var soldiers = _session.Units.All.Where(u => u.Team == VillageRules.DefaultTeam && MilitaryRules.IsSoldier(u)).Select(u => u.Id).ToList();
        bool quiet = hint.Text.Length == 0;
        _world.Units.Select(soldiers);
        await Wait(0.5);
        string line = hint.Text;
        bool both = true;
        foreach (var l in new[] { Layouts38[1], Layouts38[2], Layouts38[0] })
        {
            await SetLayout38(l);
            both &= hint.Text.Length > 0 && ui.KeyBarShown && !hint.Rect.Intersects(ui.KeyBarRect) && UiScale.Fits(hint.Rect, GetViewport().GetVisibleRect());
            await Shot(dir, "start49_leisten_" + l.Name);
        }
        GD.Print($"[auto] start49: soldiers selected: '{line}' above the key bar {both}, none before {quiet} ok={both && quiet && line.Contains("Truppengruppe")}");

        // Strg+1 stores the group; the tile stays when nothing is selected, a click selects it again.
        GetViewport().PushInput(new InputEventKey { Keycode = Key.Key1, PhysicalKeycode = Key.Key1, CtrlPressed = true, Pressed = true });
        GetViewport().PushInput(new InputEventKey { Keycode = Key.Key1, PhysicalKeycode = Key.Key1, CtrlPressed = true, Pressed = false });
        await Wait(0.3);
        _world.Units.Select(null);
        await Wait(0.3);
        string tiles = hint.TilesText;
        bool noLine = hint.Text.Length == 0;
        await Shot(dir, "start49_gruppen");
        Click(hint.Rect.GetCenter());
        bool again = await WaitFor(() => _world.Units.Selected.Count == soldiers.Count, 2);
        for (int i = 0; i < OnboardRules.TroopHintTimes + 1; i++)
        {
            _world.Units.Select(null);
            await Wait(0.15);
            _world.Units.Select(soldiers);
            await Wait(0.15);
        }
        bool learned = hint.Text.Length == 0 && s.TroopHints == OnboardRules.TroopHintTimes;
        _world.Units.Select(null);
        _session.Actions.Send(new DebugTroopsCommand("clear"));
        GD.Print($"[auto] start49: group tiles '{tiles}', line gone {noLine}, a click selects the group {again}, no line after {OnboardRules.TroopHintTimes} times {learned} ok={tiles.Length > 0 && noLine && again && learned}");
        await Wait(0.3);
    }

    /// <summary>Pause menu: "Hilfe" opens the wiki and leads back; "Held gestalten" with undo, the question, and the new look at once.</summary>
    async Task PauseHelp49(string dir)
    {
        void Press(string text) => _pause.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text == text).EmitSignal(BaseButton.SignalName.Pressed);
        Pause();
        await SetLayout38(Layouts38[1]);
        await Shot(dir, "start49_pause");
        bool fits = _pause.GetChildren().OfType<Control>().All(c => UiScale.Fits(c.GetGlobalRect(), GetViewport().GetVisibleRect()));
        Press("Hilfe");
        await Wait(0.4);
        var wiki = WikiWindow.Find(_hud);
        bool open = wiki is { IsOpen: true } && _state == State.Paused && !_pause.Visible;
        await Shot(dir, "start49_hilfe");
        PressKey(Key.Escape);
        await Frames(3);
        bool back = !wiki.IsOpen && _state == State.Paused && _pause.Visible;
        GD.Print($"[auto] start49: pause menu fits {fits}, help opens {open} and leads back {back} ok={fits && open && back}");

        var skins = GetTree().Root.FindChildren("SkinEditor", "Control", true, false).OfType<SkinEditor>().Single();
        GameSettings.Current.Skin = null; // the usual gnome, whatever look the player wears
        _world.Player.HeroModel.SetSkin(HeroSkin.Parse(null));
        Press("Held gestalten");
        await Wait(0.3);
        var look0 = skins.Skin;
        bool editor = skins.Visible && !_pause.Visible && !skins.CanUndo;
        skins.PressCostume(1);
        skins.PressCostume(2);
        skins.Undo();
        bool undone = skins.Skin.Equals(HeroSkin.Costumes[1].Skin);
        await Shot(dir, "start49_held");
        PressKey(Key.Escape);
        await Frames(2);
        bool asks = skins.AsksDiscard && skins.Visible;
        await Shot(dir, "start49_held_verwerfen");
        skins.Discard();
        await Frames(2);
        bool dropped = !skins.Visible && _pause.Visible && _world.Player.HeroModel.Skin.Equals(look0);
        Press("Held gestalten");
        skins.PressCostume(1);
        skins.Apply();
        await Frames(2);
        bool worn = _pause.Visible && _world.Player.HeroModel.Skin.Equals(HeroSkin.Costumes[1].Skin);
        Resume();
        GD.Print($"[auto] start49: hero look in the pause menu: opens {editor}, undo {undone}, asks {asks}, dropped {dropped}, worn at once {worn} ok={editor && undone && asks && dropped && worn}");
    }

    /// <summary>The village behind the menu, the form "Neue Welt" and the loading screen.</summary>
    async Task Menu49(string dir)
    {
        await SetLayout38(Layouts38[0]);
        await WaitUntil(() => _world.Terrain.IsSettled, 40);
        var village = _world.GetNodeOrNull<MenuVillage49>("MenuVillage");
        double walked0 = village?.Walked ?? 0;
        await Wait(4);
        await Shot(dir, "start49_menue");
        bool lives = village != null && village.BuildingCount == MenuVillage49.Village.Length && village.GnomeCount >= 10 && village.Walked - walked0 > 8 && village.Busy == village.GnomeCount;
        GD.Print(Inv($"[auto] start49: menu village at {village?.Centre}: {village?.BuildingCount} of {MenuVillage49.Village.Length} buildings, {village?.GnomeCount} gnomes, {village?.Walked - walked0:0} m walked ok={lives}"));

        // "Neue Welt": the short form fits without scrolling; "Erweitert" unfolds the rest; difficulty fills the fields.
        _menu.Visible = false;
        _newWorld.Open("Mein Dorf");
        bool form = true;
        foreach (var l in new[] { Layouts38[0], Layouts38[1] })
        {
            await SetLayout38(l);
            await WaitFor(() => _newWorld.MapBox.PictureReady, 30);
            _newWorld.Advanced = false;
            await Frames(3);
            bool shortForm = !_newWorld.Settings.Scrolls && _newWorld.DifficultyText49 == "Normal";
            await Shot(dir, "start49_neue_welt_" + l.Name);
            Click(((Control)_newWorld.FindChild("Advanced", true, false)).GetGlobalRect().GetCenter());
            await Frames(3);
            bool more = _newWorld.Advanced;
            await Shot(dir, "start49_neue_welt_erweitert_" + l.Name);
            form &= shortForm && more;
        }
        _newWorld.ChooseDifficulty49(2);
        string hard = _newWorld.DifficultyText49;
        string shown = _newWorld.MapBox.ShownText;
        _newWorld.Advanced = false;
        await Frames(2);
        Click(((Control)_newWorld.FindChild("OtherMap", true, false)).GetGlobalRect().GetCenter());
        bool other = await WaitFor(() => _newWorld.MapBox.PictureReady && _newWorld.MapBox.ShownText != shown, 30);
        GD.Print($"[auto] start49: new world form: short and unfolds {form}, difficulty '{hard}', another map {other} ok={form && hard == "Schwer" && other}");
        ShowMenuPanel();

        // Loading screen: a picture of the game, beginner tips for a new world, the next tip after a while.
        _menu.Visible = false;
        _loading.Begin("Mein Dorf", "Kontinent · 10 × 10 km", newWorld: true);
        _loading.SetProgress(0.4f, "Gelände wird erzeugt …");
        await Frames(3);
        string tip = _loading.TipText;
        bool picture = _loading.Picture != null;
        await Shot(dir, "start49_laden");
        await SetLayout38(Layouts38[1]);
        await Shot(dir, "start49_laden_1280");
        bool next = await WaitFor(() => _loading.TipText != tip, 10);
        bool beginner = LoadingScreen.ShownFirstTips().Contains(tip) && LoadingScreen.ShownFirstTips().Contains(_loading.TipText);
        _loading.Visible = false;
        GD.Print($"[auto] start49: loading screen picture {picture}, tip '{tip}' then '{_loading.TipText}' {next}, both for beginners {beginner} ok={picture && next && beginner}");

        if (_args.Has("loading-pictures")) await LoadingPictures49(dir);
        ShowMenuPanel();
    }

    /// <summary>Takes the pictures of the loading screen: the menu village from near and far, a town of the later ages (1920×1080, no UI).</summary>
    async Task LoadingPictures49(string dir)
    {
        await SetLayout38((new Vector2I(1920, 1080), 0, ""));
        _menu.Visible = false;
        foreach (var (name, buildings, yaw, pitch, distance) in new[]
                 {
                     ("village", MenuVillage49.Village, 0.6f, 35f, 40f), ("coast", MenuVillage49.Village, 0f, 24f, 40f), ("town", MenuVillage49.Town, 0.7f, 36f, 52f),
                 })
        {
            ShowMenuWorld(buildings, distance);
            _world.Rig.AutoOrbit = false;
            _world.Rig.Camera.HOffset = 0;
            _world.Rig.SetView(_world.Rig.Focus, yaw, pitch, distance);
            await WaitUntil(() => _world.Terrain.IsSettled, 60);
            await Wait(6);
            _menu.Visible = false;
            await Frames(3);
            GetViewport().GetTexture().GetImage().SaveJpg(System.IO.Path.Combine(dir, name + ".jpg"), 0.86f);
        }
        GD.Print("[auto] start49: loading pictures saved");
    }
}
