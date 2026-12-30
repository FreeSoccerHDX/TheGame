using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.39 loading without a freeze: a click on a world (load, "Weiterspielen", new world, a backup, a host's saved world)
// shows the loading screen in the same frame; the work follows in steps:
//   check → backup → world and terrain (generator, spawn, caves, settlements) → save files → village rules and
//   conversions of old worlds → picture.
// Everything that touches only files and plain data (the save, the generator, the Godot-free GameAuthority) runs on ONE
// worker thread, one step after the other; whatever touches the scene tree, the mods' assets or the settings stays on the
// main thread, with a drawn frame in between. Nothing of the running game (_session, _authority, _save) is set before
// the worker is done, so quitting or going back in between cannot save or damage anything.
public partial class Main
{
    /// <summary>One loading run; a new run, EnterMenu or quitting cancels the one before.</summary>
    sealed class LoadRun
    {
        public bool Cancelled;
        /// <summary>The step working right now (set by the worker, shown by _Process).</summary>
        public volatile string Text = "";
        public volatile float Progress;
    }

    sealed class LoadAborted : Exception { }

    LoadRun _loadRun;
    /// <summary>The run whose step the worker thread is in (null on a dedicated server).</summary>
    volatile LoadRun _workerRun;
    bool _preparing;
    Task _loadWorker = Task.CompletedTask;
    /// <summary>Share of the bar for the steps before the terrain tiles stream in.</summary>
    const float LoadPrepareShare = 0.6f;

    /// <summary>The loading screen shows and the steps before the world exists are running.</summary>
    bool PreparingWorld => _preparing;
    /// <summary>The worker thread is inside a step (quitting waits for it, MainSave.cs).</summary>
    bool LoadWorkerBusy => !_loadWorker.IsCompleted;
    /// <summary>Loading runs started (tests: a double click starts one).</summary>
    internal int LoadRuns { get; private set; }

    /// <summary>The step of the loading run, from any thread. Throws when the run was cancelled.</summary>
    void LoadStep(string text, float progress)
    {
        var run = _workerRun;
        if (run == null) return; // dedicated server: no loading screen
        if (run.Cancelled) throw new LoadAborted();
        run.Text = text;
        run.Progress = progress;
    }

    /// <summary>EnterMenu and quitting: the run stops at its next step.</summary>
    void CancelLoading()
    {
        if (_loadRun == null) return;
        _loadRun.Cancelled = true;
        _loadRun = null;
    }

    /// <summary>
    /// Shows the loading screen now and runs <paramref name="work"/> from the next frame on. Ignored while a world is
    /// already loading (double click). <paramref name="failed"/> is the title of the error dialog.
    /// </summary>
    void BeginLoading(string worldName, string detail, string firstStep, string failed, Func<LoadRun, Task> work, bool newWorld = false)
    {
        if (_loadRun != null || _state is State.Loading or State.Server) return;
        LoadRuns++;
        _preparing = true;
        var run = _loadRun = new LoadRun { Text = firstStep };
        _state = State.Loading;
        _loadingTime = 0;
        if (_world != null) _world.InputEnabled = false;
        GetViewport().GuiReleaseFocus(); // the menu stays below until the world is accepted (damaged save: back to it)
        _loading.Begin(worldName, detail, firstStep, newWorld);
        LoadTrace.Begin(worldName);
        _ = RunLoading(run, failed, work);
    }

    async Task RunLoading(LoadRun run, string failed, Func<LoadRun, Task> work)
    {
        try
        {
            await DrawnFrame(run);
            while (!_loadWorker.IsCompleted) await DrawnFrame(run); // a cancelled run still inside its last step
            while (SaveSystem.Writing) await DrawnFrame(run); // the world just left may still be written
            SaveSystem.WaitForWrites("load"); // runs the completions
            await work(run);
        }
        catch (LoadAborted)
        {
            GD.Print("[load] cancelled");
        }
        catch (Exception e)
        {
            GD.PushError($"[load] failed: {e}");
            if (run.Cancelled) return;
            EnterMenu();
            _overlay.ShowError(failed, e.Message);
        }
        finally
        {
            if (_loadRun == run) _loadRun = null;
        }
    }

    /// <summary>Lets a frame with the loading screen be drawn.</summary>
    async Task DrawnFrame(LoadRun run)
    {
        await Frames(2);
        if (run.Cancelled) throw new LoadAborted();
    }

    /// <summary>Runs a step on the worker thread (files and plain data only), the main thread goes on drawing.</summary>
    async Task<T> OffThread<T>(LoadRun run, string text, float progress, Func<T> job)
    {
        run.Text = text;
        run.Progress = progress;
        _workerRun = run;
        var task = Task.Run(job);
        _loadWorker = task;
        while (!task.IsCompleted) await Frames(1);
        if (run.Cancelled)
        {
            _ = task.Exception; // observed
            throw new LoadAborted();
        }
        return await task;
    }

    /// <summary>_Process while the steps run.</summary>
    void ShowLoadingStep()
    {
        if (_loadRun == null) _loading.SetProgress(0, "Wird beendet …"); // quitting waits for the worker's step
        else _loading.SetProgress(_loadRun.Progress * LoadPrepareShare, _loadRun.Text);
    }

    /// <summary>Back to the menu page the click came from (the save is damaged, nothing was loaded).</summary>
    void LeaveLoading()
    {
        _loadRun = null;
        _preparing = false;
        if (_session != null) // only tests load out of a running game
        {
            EnterMenu();
            return;
        }
        _state = State.Menu;
        _loading.Visible = false;
        if (!_menu.Visible && !_loadWorld.Visible) ShowMenuPanel();
    }

    static string WorldDetail(WorldConfig c) => $"{MapTypes.Label(MapTypes.Parse(c.MapType))} · Seed {c.SeedText} · {UiTheme.Number(c.Width)} × {UiTheme.Number(c.Height)}";

    // ---------------------------------------------------------------- the ways into a world

    void CreateWorld(NewWorldRequest request)
    {
        var config = new WorldConfig
        {
            Seed = SaveSystem.SeedFromText(request.SeedText),
            SeedText = request.SeedText,
            Width = request.Width,
            Height = request.Height,
            NeedsEnabled = request.Needs, // 0.11
            Enemies = request.Enemies, // 0.14
            Events = request.Events, // 0.18
            SeasonDays = request.SeasonDays, // 0.19
            WorkerStart = request.WorkerStart,
            MapType = request.MapType,
            LandBridges = request.LandBridges,
            GameSpeed = request.GameSpeed, // 0.44
            NightRest = request.NightRest, // 0.44
            PopulationLimit = request.PopulationLimit, // 0.45
            OreDeposits = request.OreDeposits, // 0.46
            AiVillages = request.AiVillages, // 0.47
            WonderLegacy = request.WonderLegacy, // 0.49
        };
        BeginLoading(request.Name, WorldDetail(config), "Lege Welt an …", "Die Welt konnte nicht angelegt werden", async run =>
        {
            CrashLog.Action("new world", request.Name);
            var save = await OffThread(run, "Lege Welt an …", 0.05f, () => SaveSystem.CreateWorld(request.Name, config));
            ModLoader.SaveWorldSelection(save, request.Mods ?? ModLoader.Profile); // 0.18: the world keeps its mod set (ModLoader.Manager.cs)
            var gen = await MakeGenerator(run, save);
            var (x, z) = gen.FindSpawn();
            var player = PlayerState.At(x, z);
            SaveSystem.Save(save, player, 0);
            while (SaveSystem.Writing) await DrawnFrame(run);
            SaveSystem.WaitForWrites("new world");
            await StartGame(run, save, gen, player);
        }, newWorld: true);
    }

    void LoadWorld(SaveInfo save)
    {
        if (save == null) return;
        BeginLoading(save.Meta.Name, WorldDetail(save.Config), "Prüfe Spielstand …", "Die Welt konnte nicht geladen werden", run => LoadSave(run, save));
    }

    async Task LoadSave(LoadRun run, SaveInfo save)
    {
        CrashLog.Action("load world", save.Meta.Name);
        if (save.FormatProblem is { } problem) // 0.45: a world of another save format is never touched
        {
            GD.Print($"[load] refused {save.FolderName}: save format {save.Meta.SchemaVersion}, needed {WorldFormat.Current}");
            LeaveLoading();
            _overlay.ShowError(WorldFormat.Title, problem);
            return;
        }
        bool ok = await CheckSave(run, save); // 0.19: damaged save → backup question; older version → backup (MainAdmin.cs)
        if (!ok) return;
        var gen = await MakeGenerator(run, save);
        var player = await OffThread(run, "Lese Spielstand …", 0.4f, () => SaveSystem.LoadPlayer(save));
        if (player == null)
        {
            var (x, z) = gen.FindSpawn();
            player = PlayerState.At(x, z);
        }
        // New ground marks the save info. If the load stops after that, nothing was saved: the next try does it again.
        int generator = save.Meta.GeneratorVersion;
        try
        {
            await StartGame(run, save, gen, player);
        }
        catch when (_save != save)
        {
            save.Meta.GeneratorVersion = generator;
            throw;
        }
    }

    /// <summary>The check before loading (MainAdmin.cs) off the main thread; a damaged save goes back to the menu with the question.</summary>
    async Task<bool> CheckSave(LoadRun run, SaveInfo save)
    {
        bool skip = TakeHealthSkip(save);
        var (problems, newest) = await OffThread(run, "Prüfe Spielstand …", 0.03f, () => skip ? (new(), null) : FindProblems(save));
        if (problems.Count > 0)
        {
            LeaveLoading();
            AskDamaged(save, problems, newest);
            return false;
        }
        await OffThread(run, WorldBackups.IsOlder(save.Meta.GameVersion, SaveSystem.GameVersion()) ? "Sicherung vor dem Update …" : "Prüfe Spielstand …", 0.08f, () =>
        {
            BackupBeforeUpdate(save);
            return true;
        });
        return true;
    }

    /// <summary>The generator with everything it searches once (spawn, caves, settlements, flat areas): the bulk of the old freeze.</summary>
    Task<WorldGenerator> MakeGenerator(LoadRun run, SaveInfo save) => OffThread(run, "Erzeuge Welt …", 0.15f, () =>
    {
        var gen = save.Config.NewGenerator(); // 0.40: with its map type
        var (x, z) = gen.FindSpawn();
        LoadStep("Suche Höhlen und Siedlungen …", 0.25f);
        _ = gen.Caves?.Open.Count();
        _ = gen.Factions?.Sites.Count;
        gen.Height(x, z); // the flat areas
        return gen;
    });

    void ContinueLatest()
    {
        string name = _menu.ContinueTarget ?? "";
        BeginLoading(name.Length > 0 ? name : "Letzte Welt", "", "Suche Spielstand …", "Die Welt konnte nicht geladen werden", async run =>
        {
            var latest = await OffThread(run, "Suche Spielstand …", 0.01f, () => SaveSystem.LatestPlayable());
            if (latest == null)
            {
                LeaveLoading();
                return;
            }
            _loading.SetWorld(latest.Meta.Name, WorldDetail(latest.Config));
            await LoadSave(run, latest);
        });
    }

    /// <summary>Damaged save: restore the chosen backup (the broken state is backed up first), then load.</summary>
    void LoadFromBackup(SaveInfo save, BackupInfo backup)
    {
        int keep = GameSettings.Current.BackupsKept;
        BeginLoading(save.Meta.Name, WorldDetail(save.Config), "Stelle Sicherung wieder her …", "Wiederherstellen fehlgeschlagen", async run =>
        {
            var fresh = await OffThread(run, "Stelle Sicherung wieder her …", 0.02f, () =>
            {
                WorldBackups.Restore(save.FolderPath, backup.Path, keep);
                GD.Print($"[backup] restored {save.FolderName} from {backup.FileName} (damaged save)");
                return SaveSystem.ListWorlds().FirstOrDefault(s => string.Equals(s.FolderPath, save.FolderPath, StringComparison.OrdinalIgnoreCase));
            });
            if (fresh == null) throw new InvalidOperationException("Der wiederhergestellte Spielstand lässt sich nicht lesen.");
            await LoadSave(run, fresh);
        });
    }

    // ---------------------------------------------------------------- session, rules, picture

    async Task StartGame(LoadRun run, SaveInfo save, WorldGenerator gen, PlayerState player)
    {
        StopNetwork();
        run.Text = "Lade Mods …";
        await DrawnFrame(run);
        LoadTrace.Mark();
        ModLoader.ApplyForWorld(save); // 0.18: the world's mods (reloads the game data when they differ)
        LoadTrace.Mark("mods");
        var (session, authority) = await OffThread(run, "Lese Spielstand …", 0.45f, () =>
        {
            var s = CreateSession(save, player);
            LoadStep("Richte Dorf ein …", 0.6f);
            var a = CreateLocalAuthority(gen, s, player);
            WorldExtras.Load(save, s, gen); a.Entities = s.Entities; // stage 5: entities + statistics
            InitClock(a, s, save);
            InitVillage(a, s, save, gen); // 0.11 (MainVillage.cs)
            MoveHeroToNewGround(player, a); // MainNewGround.cs
            SaveSystem.WarmUpCapture(save, player, s); // 0.49: the first save while playing does not stutter
            return (s, a);
        });
        run.Text = "Baue Landschaft auf …";
        run.Progress = 0.95f;
        await DrawnFrame(run);

        LoadTrace.Mark();
        // From here on it is the running game (EnterMenu leaves it like any other).
        _net = NetMode.Offline;
        _loadingTime = 0;
        _save = save;
        _worldName = save.Meta.Name;
        _worldSeed = save.Config.Seed;
        _unsavedPlay = 0;
        _lastGoodSave = null; // 0.49 (MainLeave49.cs)
        _autosave = _autosaveInterval;
        HideMenuDialogs();
        _session = session;
        _authority = authority;
        BindScriptDebug(); // 0.18 debug window lines (MainScripts.cs)
        _session.Actions.EventReceived += OnGameEvent;
        _pendingDrop = null;
        _hud.Inventory.Actions = _session.Actions;
        var view = new WorldView { Name = "World" };
        view.Setup(gen, player, withPlayer: true, _session);
        SwapWorld(view);
        LoadTrace.Mark("world view (rest)");
        await DrawnFrame(run); // the windows follow in the next frame
        LoadTrace.Mark();
        view.Player.ItemsGained += (item, count) => _hud.Feed.Add(item, count);
        view.Player.Notice += (text, warning) => _hud.Feed.Message(text, warning);
        _hud.Inventory.Close();
        long busy = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (var (name, bind) in WindowBinds().Concat(HeroWarmUp().Select(job => ("hero", job))).Concat(view.Buildings.GhostWarmUp().Select(job => ("previews", job)))) // 0.49: in several frames
        {
            bind();
            LoadTrace.Mark("window " + name);
            if (System.Diagnostics.Stopwatch.GetElapsedTime(busy).TotalMilliseconds < 12) continue;
            await DrawnFrame(run);
            busy = System.Diagnostics.Stopwatch.GetTimestamp();
            LoadTrace.Mark();
        }
        _hud.Reset();
        _hud.Players.Unbind();
        _pause.SetMode(PauseMode.Single);
        LoadTrace.Mark("windows");
        _loadRun = null;
        _preparing = false; // _Process goes on with the terrain and the buildings and finishes (Main.FinishLoading)
    }
}
