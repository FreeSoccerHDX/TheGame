using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

/// <summary>
/// Root of the game: environment, UI and the flow main menu → create/load/join → loading screen → play.
/// </summary>
/// <remarks>
/// Command line (after "--"):
/// <list type="bullet">
/// <item>--saves=DIR other save folder, --settings=FILE other settings file.</item>
/// <item>--shots=DIR automated single-player tour with screenshots, then quit (testing).</item>
/// <item>--server [--world=NAME] [--seed=TEXT] [--size=W[xH]] [--port=7777] [--bind=ADDR] [--max-players=8]
///   [--stop-file=FILE] [--quit-after=SECONDS]: dedicated server (use with Godot's --headless). Loads
///   the world by name or creates it; stops and saves on Ctrl+C, when the stop file appears or after the time.
///   0.42: [--admin-port=7780] [--admin-bind=127.0.0.1]: web administration (MainWebAdmin.cs, docs/SERVER.md).</item>
/// <item>--join=HOST[:PORT] [--name=NAME] [--player-id=ID]: joins a server at start (testing).</item>
/// <item>--host=PORT [--bind=ADDR] [--world=NAME] [--seed=TEXT]: loads or creates a world and opens it (testing).</item>
/// <item>--bench-units=N [--bench-seconds=S] [--bench-render]: unit benchmark, prints a "[bench]" line and quits (Tour/Bench.cs, docs/PERFORMANCE.md).</item>
/// <item>--bench-load=small|large|huge [--bench-out=FILE.json]: 0.19 load test of the authority, JSON/CSV result (Tour/BenchLoad.cs).</item>
/// <item>--server ... [--server-stats=SECONDS] [--bench-populate=PRESET]: 0.19 MP load test: "[server] load:" lines, a populated world (MainServerStats.cs).</item>
/// <item>--bench-clients=N --join=HOST:PORT [--bench-seconds=S]: 0.19 MP load test: N light bot clients in one process (Tour/BenchMp.cs, tools/mp_load.ps1).</item>
/// <item>--mp-test=ROLE [--mp-time=SECONDS] [--mp-only=KEYS]: scripted multiplayer behaviour with [mp] log lines (tools/mp_test.ps1);
///   --mp-only runs only the listed feature steps (e.g. jobs,food) and leaves early.</item>
/// <item>--shots=DIR [--tour-only=KEYS]: automated tour with screenshots; --tour-only loads the world and runs only the
///   listed tour steps (e.g. village,jobs; list prerequisite steps too), see <see cref="TourSteps"/>.</item>
/// </list>
/// </remarks>
public partial class Main : Node
{
    enum State { Menu, Loading, Playing, Paused, Server, Leaving }

    /// <summary>Who owns the world of the running game.</summary>
    enum NetMode { Offline, Host, Client }

    const int DemoSeed = 777;
    const double AutosaveSeconds = 300;

    State _state;
    NetMode _net;
    WorldView _world;
    WorldSession _session;
    /// <summary>Rules of the shared state when they run in this process (single player, host, server); null as a client.</summary>
    GameAuthority _authority;
    /// <summary>The save of the running world; null as a client (nothing of a foreign world is saved).</summary>
    SaveInfo _save;
    string _worldName = "";
    int _worldSeed;
    double _unsavedPlay;
    double _autosave;
    double _loadingTime;
    CmdArgs _args;

    /// <summary>Open to other players (host) or dedicated server.</summary>
    NetServer _server;
    /// <summary>Connecting to or playing in someone else's world.</summary>
    NetClient _client;
    string _lastJoinError;

    MainMenu _menu;
    NewWorldDialog _newWorld;
    LoadWorldDialog _loadWorld;
    MultiplayerDialog _mp;
    ConnectionOverlay _overlay;
    LoadingScreen _loading;
    GameCursor _cursor; // 0.13
    Hud _hud;
    PauseMenu _pause;
    OptionsMenu _options;
    UpdateDialog _update;
    DirectionalLight3D _sun;
    double _autosaveInterval = AutosaveSeconds;

    // Dedicated server
    string _stopFile;
    double _quitAfter = double.PositiveInfinity;
    double _serverTime;
    double _stopCheck;
    static volatile bool _stopRequested;

    public override void _Ready()
    {
        _args = new CmdArgs(OS.GetCmdlineUserArgs());
        StartHangWatch(); // 0.44: a hang in a scripted run is never silent (MainHangWatch44.cs)
        UI.TooltipStyler.Install(GetTree()); // 0.31: every tooltip wraps at ~360 px (TooltipStyler.cs)
#if !GW_PLAYER // 0.49: benchmarks and tests only in the developer build (MainPlayer49.cs)
        if (_args.Has("bench-units") && !_args.Has("bench-render"))
        {
            RunBenchHeadless(); // 0.12: unit benchmark (Tour/Bench.cs)
            return;
        }
        if (_args.Has("bench-clients"))
        {
            AddChild(BenchBots.FromArgs(_args)); // 0.19: MP load test bot clients (Tour/BenchBots.cs)
            return;
        }
        if (_args.Has("bench-load"))
        {
            RunBenchLoad(); // 0.19: load test (Tour/BenchLoad.cs, src/Net/LoadBench.cs)
            return;
        }
#endif
        SetupSignals(); // 0.42: Ctrl+C, SIGTERM, SIGHUP save and quit (MainSignals.cs)
        if (_args.Has("mp-test") || _args.Has("shots") || _args.Has("debug-commands")) CaveRaidRules.HeroEntersForTest = true; // 0.53: the steps for the inside of caves; "caveraid53" plays as everybody
        if (_args.Has("server"))
        {
            RunDedicatedServer();
            return;
        }
        if (LeaveUpdaterConsole()) return;
        if (_args.Get(Updater.WindowSwitch) is { Length: > 0 } updateJob)
        {
            RunUpdateWindow(updateJob); // the update window (MainUpdateWindow.cs)
            return;
        }
        SaveSystem.Init(_args.Get("saves"));
        GetTree().AutoAcceptQuit = false; // 0.20: closing the window waits for a background save (MainSave.cs)
        GameSettings.Load(_args.Get("settings"));
        WindowKeeper.Scripted = !_args.PlayerStart; // 0.49: scripts keep their window
        if (WindowKeeper.Scripted) GameSettings.Current.Fullscreen = false;
        if (_args.Get("player-id") is { Length: > 0 } pid) GameSettings.Current.PlayerId = pid;
        InputSetup.Register();
        GameData.LoadAll();
        LangService.Start(_args); // 0.49: before the UI, after the mods
        PowerSection.Register(); // 0.16: network part of the building window (PowerSection.cs)
        RegisterWindows36(); // 0.36: work area and occupants parts of the building window (MainWindows36.cs)
        BuildingSettingsSection.Register(); // 0.36: priority and switched-off products (BuildingSettingsSection.cs)
        AddChild(new AudioManager { Name = "Audio" });
        BuildEnvironment();
        AddWindowKeeper(); // 0.49, before the UI: the key capture of the options comes first (MainControls49.cs)
        BuildUi();
        AddChild(new TextFocus { Name = "TextFocus" }); // 0.42: typing in a text field does not move the hero (TextFocus.cs)
        GameSettings.Changed += ApplySettings;
        if (DisplayServer.GetName() != "headless") UiScale.Attach(GetWindow()); // 0.10: UI follows the window size
        AddChild(_cursor = new GameCursor { Name = "Cursor", World = () => _world, Build = () => _hud?.Build, Playing = () => _state == State.Playing, Loading = () => _state == State.Loading }); // 0.13
        GameSettings.Current.Apply();
        AudioManager.Instance?.StartMusic();
        EnterMenu();
#if !GW_PLAYER
        if (_args.Has("shots")) _ = RunAutomation(_args.Get("shots"));
        else if (_args.Has("load-probe")) _ = RunLoadProbe(_args.Get("load-probe")); // 0.39 (Tour/TourLoading39.cs)
        else if (_args.Has("bench-units")) _ = RunBenchRender(); // 0.12 (Tour/Bench.cs)
        else if (_args.Has("bench-perf40")) _ = RunBenchPerf40(); // 0.40 (Tour/BenchPerf40.cs)
        else if (_args.Has("bench-buildclick")) _ = RunBenchBuildClick(); // 0.52.1 (Tour/BenchBuildClick.cs)
        else if (_args.Has("bench-firstuse")) _ = RunBenchFirstUse49(); // 0.49 (Tour/BenchFirstUse49.cs)
        else if (_args.Has("bench-city")) _ = RunBenchCity47(); // 0.47 dense town (Tour/BenchCity47.cs)
        else
#endif
        if (_args.Has("self-check")) _ = RunSelfCheck49(_args.Get("self-check")); // 0.49: the release check of the shipped build (MainSelfCheck49.cs)
        else if (_args.Has("join")) _ = AutoJoin(_args.Get("join")); // MainPlayer49.cs
        else if (_args.Has("host")) _ = AutoHost();
    }

    // ---------------------------------------------------------------- setup

    void BuildEnvironment()
    {
        var horizon = new Color(0.68f, 0.78f, 0.86f);
        var sky = new ProceduralSkyMaterial
        {
            SkyTopColor = new Color(0.24f, 0.44f, 0.72f),
            SkyHorizonColor = horizon,
            GroundHorizonColor = horizon,
            GroundBottomColor = new Color(0.2f, 0.27f, 0.3f),
            SunAngleMax = 25f,
        };
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = sky },
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            TonemapMode = Godot.Environment.ToneMapper.Filmic,
            FogEnabled = true,
            FogLightColor = horizon,
            FogAerialPerspective = 0.35f,
            FogSkyAffect = 0.35f,
            AdjustmentEnabled = true,
            AdjustmentSaturation = 1.0f,
        };
        // Depth fog hides the edge of the streamed area. Set by name: if this Godot build has no
        // depth fog the property stays unset and the exponential fallback density is used.
        env.Set("fog_mode", 1);
        env.Set("fog_depth_begin", 1100f);
        env.Set("fog_depth_end", 2350f);
        env.Set("fog_depth_curve", 1.6f);
        env.FogDensity = env.Get("fog_mode").AsInt32() == 1 ? 0.92f : 0.00045f;
        AddChild(new WorldEnvironment { Name = "Environment", Environment = env });

        AddChild(_sun = new DirectionalLight3D
        {
            Name = "Sun",
            RotationDegrees = new Vector3(-52f, -38f, 0f),
            LightEnergy = 1.05f,
            LightColor = new Color(1f, 0.96f, 0.9f),
            ShadowEnabled = true,
            DirectionalShadowMaxDistance = 320f,
        });
        BuildDayNight();
    }

    void BuildUi()
    {
        var layer = new CanvasLayer { Name = "UI", Layer = 10 };
        AddChild(layer);
        var root = new Control { Name = "Root", Theme = UiTheme.Create(), MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(root);

        _hud = new Hud { Name = "Hud", Visible = false };
        _menu = new MainMenu { Name = "MainMenu" };
        _newWorld = new NewWorldDialog { Name = "NewWorld", Visible = false };
        _loadWorld = new LoadWorldDialog { Name = "LoadWorld", Visible = false };
        _mp = new MultiplayerDialog { Name = "Multiplayer", Visible = false };
        _pause = new PauseMenu { Name = "Pause", Visible = false };
        _options = new OptionsMenu { Name = "Options", Visible = false };
        _update = new UpdateDialog { Name = "Update", Visible = false };
        _loading = new LoadingScreen { Name = "Loading", Visible = false };
        // The connection overlay comes last: it is drawn over everything (and moves itself to the end when shown).
        _overlay = new ConnectionOverlay { Name = "Connection", Visible = false };
        foreach (Control c in new Control[] { _hud, _menu, _newWorld, _pause, _options, _update, _loading, _overlay }) root.AddChild(c);
        ModsUi.Attach(_menu, _hud.Debug, () => _session); // stage 5: mods in the menu and the debug window
        ModsUi.AttachManager(root, _menu, _newWorld); // 0.18: mod manager (ModManagerWindow.cs)
        var skins = new SkinEditor { Name = "SkinEditor" };
        root.AddChild(skins);
        _menu.SkinRequested += () =>
        {
            _menu.Visible = false;
            skins.Open();
        };
        skins.Closed += () =>
        {
            if (_state == State.Paused) _pause.Open();
            else if (_state == State.Menu) ShowMenuPanel();
            WearLook49(); // 0.49 (MainLook49.cs)
        };
        _pause.SkinRequested += () =>
        {
            _pause.Visible = false;
            skins.Open();
        };
        _pause.HelpRequested += HelpFromPause;
        _menu.AttachBrowsers(_loadWorld, _mp); // 0.13: world list and server list are part of the menu pages
        SetupHost49(root); // 0.49: host dialog, checksum of the base data (MainHost49.cs)
        SetupAdminUi(root); // 0.19: chat, admin buttons, "Sicherungen" (MainAdmin.cs)
        SetupSaveIndicator(); // 0.20: "Speichern …" while the background writer works (MainSave.cs)
        SetupCrashLog(root); // 0.39: session marker, dialog about an earlier crash (MainCrash.cs)
        SetupDelivery49(root); // 0.49: credits, "Fehler melden", quiet update check (MainDelivery49.cs)
        SetupLeave(root); // 0.49: the question after a failed save (MainLeave49.cs)

        _menu.UpdateRequested += () =>
        {
            _menu.Visible = false;
            _update.Open();
        };
        _update.Closed += ShowMenuPanel;

        _menu.OptionsRequested += () =>
        {
            _menu.Visible = false;
            _options.Open();
        };
        _pause.OptionsRequested += () =>
        {
            _pause.Visible = false;
            _options.Open();
        };
        _options.Closed += () =>
        {
            if (_state == State.Paused) _pause.Open();
            else if (_state == State.Menu) ShowMenuPanel();
        };

        _menu.ContinueRequested += ContinueLatest;
        _menu.NewWorldRequested += () =>
        {
            _menu.Visible = false;
            _newWorld.Open(SuggestName());
        };
        _menu.QuitRequested += () =>
        {
            StopNetwork();
            QuitWhenSaved(); // 0.20 (MainSave.cs)
        };

        _newWorld.BackRequested += ShowMenuPanel;
        _newWorld.CreateRequested += CreateWorld;
        _loadWorld.LoadRequested += LoadWorld;
        _loadWorld.DeleteRequested += save =>
        {
            DeleteSave(save);
            _loadWorld.Open(SaveSystem.ListWorlds());
            _menu.SetContinueTarget(SaveSystem.LatestPlayable()?.Meta.Name);
            _loadWorld.FocusSelected();
        };

        _mp.JoinRequested += Join;
        _mp.BackRequested += () =>
        {
            // "Abbrechen" while connecting cancels the attempt and keeps the dialog; "Zurück" leaves it.
            if (_mp.IsBusy || IsJoining) CancelJoin();
            else
            {
                _menu.ShowTop();
                ShowMenuPanel();
            }
        };
        _overlay.CancelRequested += CancelJoin;
        _overlay.Acknowledged += OnOverlayAcknowledged;

        _hud.Inventory.DropRequested += DropSlot;

        _pause.ResumeRequested += Resume;
        _pause.SaveRequested += () => SaveNow();
        _pause.MainMenuRequested += () => LeaveWorld(LeaveTarget.Menu); // 0.49: save, backup, menu; asks when the save failed (MainLeave49.cs)
        _pause.DisconnectRequested += () => EnterMenu();
        _pause.QuitRequested += () => LeaveWorld(LeaveTarget.Quit);
    }

    /// <summary>Parts of the options that live in Main: sun shadows and the autosave interval.</summary>
    void ApplySettings()
    {
        var s = GameSettings.Current;
        if (_sun != null) _sun.ShadowEnabled = s.Shadows;
        _autosaveInterval = s.AutosaveMinutes > 0 ? s.AutosaveMinutes * 60.0 : double.PositiveInfinity;
        // "Aus" stops a running countdown; a shorter interval cuts it short.
        _autosave = double.IsInfinity(_autosaveInterval) ? _autosaveInterval : Math.Min(_autosave, _autosaveInterval);
    }

    // ---------------------------------------------------------------- flow

    /// <summary>0.49: camera distance (m) of the menu's village.</summary>
    const float MenuDistance = 62f;

    void EnterMenu() => EnterMenu(null, false);

    /// <summary>0.49: the menu's world is built while the screen still covers it; the screen fades once its ground is there.</summary>
    async Task EnterMenuBehindScreen(IReadOnlyList<SaveInfo> worlds)
    {
        EnterMenu(worlds, keepScreen: true);
        double wait = 4;
        while (_state == State.Menu && wait > 0 && _world?.Terrain is { IsSettled: false } t)
        {
            _loading.SetProgress(0.8f + 0.2f * (t.DesiredCount == 0 ? 0f : (float)t.ReadyCount / t.DesiredCount), "Kehre ins Hauptmenü zurück …");
            await Frames(1);
            wait -= GetProcessDeltaTime();
        }
        if (_state == State.Menu) _loading.FadeOut();
    }

    /// <param name="worlds">0.49: the world list when it was read already (off the main thread).</param>
    void EnterMenu(IReadOnlyList<SaveInfo> worlds, bool keepScreen)
    {
        CancelLoading(); // 0.39 (MainLoading.cs)
        _preparing = false;
        StopNetwork();
        _state = State.Menu;
        _net = NetMode.Offline;
        _save = null;
        _session = null;
        _authority = null;
        WorldExtras.Detach();
        _hud.Inventory.Actions = null;
        _hud.Inventory.Close();
        _hud.Interaction.HideHover();
        _hud.Interaction.HideWork();
        _hud.Feed.Clear();
        _hud.Players.Unbind();
        _hud.Visible = false;
        _pause.Visible = false;
        _pause.SetMode(PauseMode.Single);
        if (!keepScreen) _loading.Visible = false;

        ShowMenuWorld(MenuVillage49.Village, MenuDistance);
        _menu.ShowTop();
        ShowMenuPanel(worlds);
    }

    /// <summary>0.49: the world behind the menu with a village (MenuVillage49), seen from <paramref name="distance"/> metres.</summary>
    void ShowMenuWorld(string[] buildings, float distance)
    {
        var gen = MenuGenerator(); // made once (MainLeave49.cs)
        var (sx, sz) = gen.FindSpawn();
        var (x, z) = MenuVillage49.FindSite(gen, sx, sz);
        var demo = new WorldView { Name = "DemoWorld" };
        demo.Setup(gen, new PlayerState { FocusX = x, FocusZ = z, Yaw = 0.4f, Pitch = 38f, Distance = distance }, withPlayer: false);
        SwapWorld(demo);
        MenuVillage49.Build(demo, x, z, buildings);
        demo.Rig.Camera.HOffset = -distance * 0.3f; // the buttons are on the left: the village stands right of them
    }

    void ShowMenuPanel() => ShowMenuPanel(null);

    void ShowMenuPanel(IReadOnlyList<SaveInfo> worlds)
    {
        _newWorld.Visible = false;
        _menu.Visible = true;
        _menu.SetContinueTarget((worlds ?? SaveSystem.ListWorlds()).FirstOrDefault(s => s.FormatProblem == null)?.Meta.Name);
        _menu.RefreshPage(); // 0.13: the world/server list of the current menu page
        _menu.FocusFirst();
    }

    void SwapWorld(WorldView next)
    {
        if (_world != null)
        {
            RemoveChild(_world);
            _world.QueueFree();
        }
        _world = next;
        AddChild(next);
    }

    void DeleteSave(SaveInfo save)
    {
        try
        {
            SaveSystem.DeleteWorld(save);
        }
        catch (Exception e)
        {
            GD.PushError($"[save] delete failed: {e.Message}");
        }
    }

    // 0.39: CreateWorld, LoadWorld, ContinueLatest and StartGame run in steps behind the loading screen (MainLoading.cs).

    void HideMenuDialogs()
    {
        _menu.Visible = false;
        _newWorld.Visible = false;
        _loadWorld.Visible = false;
        _mp.Visible = false;
    }

    /// <summary>Resource changes and item piles from the save, inventory from the player file (or the start kit).</summary>
    static WorldSession CreateSession(SaveInfo save, PlayerState player)
    {
        var (changes, piles) = LoadSharedState(save);
        var inventory = new Inventory(Balancing.Current.InventorySlots);
        if (player?.Inventory != null)
        {
            inventory.LoadData(player.Inventory);
            inventory.LoadGear(player.Gear); // 0.34: weapon and tool slots
        }
        else if (player != null)
        {
            foreach (var item in Balancing.Current.StartKit) inventory.Add(item.Item, item.Count);
            GD.Print($"[game] new character: start kit with {Balancing.Current.StartKit.Count} items");
        }
        var session = new WorldSession(changes, piles, inventory) { Vitals = player?.Vitals?.Clone() ?? new PlayerVitals() };
        SaveSystem.LoadBuildings(save, session.Buildings);
        LoadUnits(save, session); // 0.11 (TourWorkers.cs)
        return session;
    }

    /// <summary>Resource changes (world clock = play time of the save) and item piles of a save.</summary>
    static (WorldChanges Changes, PileStore Piles) LoadSharedState(SaveInfo save)
    {
        var balancing = Balancing.Current;
        var changes = new WorldChanges(save.Config.Seed)
        {
            RegenMultiplier = balancing.RegenMultiplier,
            Unlimited = balancing.UnlimitedResources,
            Now = save.Meta.PlayTimeSeconds,
        };
        var piles = new PileStore();
        SaveSystem.LoadWorldState(save, changes, piles);
        return (changes, piles);
    }

    /// <summary>
    /// Single player and host: the rules run in this process. The local player talks to them
    /// through LocalActions; events come back synchronously.
    /// </summary>
    static GameAuthority CreateLocalAuthority(WorldGenerator gen, WorldSession session, PlayerState player)
    {
        var authority = new GameAuthority(session.Changes, session.Piles, new ResourceFieldLookup(new ResourceField(gen, session.Changes) { CacheLimit = ResourceField.AuthorityCacheLimit }));
        var local = new LocalActions(authority, NetConst.HostNetId);
        authority.Sink = new LocalSink(local);
        authority.GroundAt = (x, z) => gen.Height(x, z);
        authority.BiomeAt = gen.Biomes.At;
        authority.Buildings = session.Buildings;
        authority.Units = session.Units; // 0.11
        authority.HostSharesUnits = true; // 0.12: the host's view reads the authority's units directly
        authority.AllowDebugCommands = new CmdArgs(OS.GetCmdlineUserArgs()) is var args && (args.Has("mp-test") || args.Has("shots") || args.Has("debug-commands"));
        authority.WorkerHungerScale = authority.AllowDebugCommands ? 0 : 1; // 0.15: scripted test runs keep the workers fed (steps set hunger by debug command)
        authority.TimedDemolish = !authority.AllowDebugCommands; // 0.34: tear-down takes time; scripted runs keep the instant cleanups (tests opt in)
        authority.AddPlayer(NetConst.HostNetId, session.Inventory, player.PlayerX ?? player.FocusX, player.PlayerZ ?? player.FocusZ,
            session.Vitals, session.Crafting);
        authority.SetPlayerId(NetConst.HostNetId, GameSettings.Current.PlayerId);
        session.Actions = local;
        return authority;
    }

    // ---------------------------------------------------------------- multiplayer: join

    bool IsJoining => _client != null && _client.State is NetClient.Phase.Resolving or NetClient.Phase.Connecting or NetClient.Phase.Handshake;

    /// <summary>"Beitreten" in the multiplayer dialog.</summary>
    void Join(JoinRequest request)
    {
        if (_state != State.Menu || _client != null) return;
        ModLoader.ApplyProfile(); // 0.18: a join uses the default mod profile (the server's list is checked in the welcome)
        string address = JoinAddress.Format(request.Address, request.Port);
        _lastJoinError = null;
        _mp.SetBusy(true, $"Verbinde mit {address} …");
        _overlay.ShowConnecting(address);
        _client = new NetClient { Name = "NetClient" };
        AddChild(_client);
        _client.Welcomed += OnWelcomed;
        _client.Failed += OnJoinFailed;
        _client.Disconnected += OnConnectionLost;
        _client.PlayerJoined += OnPlayerJoined;
        _client.PlayerLeft += OnPlayerLeft;
        _client.Connect(request.Address, request.Port, request.PlayerName, GameSettings.Current.PlayerId,
            null, PrepareJoin42(request)); // 0.42: saved password, dialog (MainJoin42.cs); 0.49: the key follows the server (NetClient.Join49.cs)
    }

    void CancelJoin()
    {
        if (IsJoining)
        {
            _client.Cancel();
            DropClient();
        }
        StopRetry(); // 0.49
        _overlay.Close();
        _mp.SetBusy(false);
    }

    void OnJoinFailed(string text)
    {
        if (OfferModFix(text)) return; // 0.42: "Mods passend machen und verbinden" (MainJoin42.cs)
        _lastJoinError = text;
        if (RetryAfterFail(text)) return; // 0.49 (MainReconnect49.cs)
        var (fit, refused) = (_client?.FailFit ?? FitKind.Ok, _client?.FailReason);
        DropClient();
        _mp.ShowError(text);
        ShowJoinError(text, fit, refused);
    }

    void OnWelcomed(ClientGame game)
    {
        _overlay.Close();
        _mp.SetBusy(false);
        RememberJoinPassword(); // 0.42 (MainJoin42.cs)
        GameSettings.Current.SessionPlayerId = game.Self?.PlayerId; // 0.43: the id this server gave us (PlayerIdentities)
        _mp.RememberJoin(game.World?.Name, game.ServerVersion, _client?.Players.Count ?? 0); // 0.13: server details
        StartClientGame(game);
        OnJoined49(); // 0.49 (MainReconnect49.cs, also OnConnectionLost)
    }

    void OnOverlayAcknowledged()
    {
        _overlay.Close();
        if (_state == State.Menu && !_mp.Visible && !_newWorld.Visible && !_options.Visible && !_update.Visible) ShowMenuPanel();
        if (_state == State.Playing && _world != null) _world.InputEnabled = true;
    }

    void StartClientGame(ClientGame game)
    {
        _state = State.Loading;
        _net = NetMode.Client;
        _loadingTime = 0;
        _save = null;
        _worldName = game.World.Name;
        _worldSeed = game.World.Seed;
        _unsavedPlay = 0;
        _autosave = double.PositiveInfinity;
        HideMenuDialogs();
        _loading.Begin(game.World.Name, $"Mehrspieler · {game.Address} · {UiTheme.Number(game.World.Width)} × {UiTheme.Number(game.World.Height)}");

        _session = game.Session;
        _authority = null;
        _session.Actions.EventReceived += OnGameEvent;
        _pendingDrop = null;
        _hud.Inventory.Actions = _session.Actions;
        var view = new WorldView { Name = "World" };
        view.Setup(game.Generator, game.Player, withPlayer: true, _session);
        SwapWorld(view);
        view.Player.ItemsGained += (item, count) => _hud.Feed.Add(item, count);
        view.Player.Notice += (text, warning) => _hud.Feed.Message(text, warning);
        _client.Attach(view);
        _hud.Inventory.Close();
        BindGameWindows();
        _hud.Reset();
        _hud.Players.Bind(_client);
        _pause.SetMode(PauseMode.Client, ClientInfo());
    }

    string ClientInfo() => _client == null ? "" : $"Verbunden mit {_client.Address} · {_client.Players.Count} von {_client.MaxPlayers} Spielern";

    /// <summary>Crafting window and food/water display show the new session; the crafting window starts closed.</summary>
    void BindGameWindows()
    {
        foreach (var (_, bind) in WindowBinds()) bind();
    }

    /// <summary>0.49: the windows and views of the HUD, each bound to the new world by one piece of work (the loading screen draws in between).</summary>
    (string Name, Action Bind)[] WindowBinds() => new (string, Action)[]
    {
        ("crafting", () =>
        {
            _hud.Crafting.Close();
            _hud.Crafting.Bind(_session);
            _hud.Vitals.Bind(_session);
        }),
        ("build menu", () => _hud.Build.Bind(_session, _world)),
        ("storage", () =>
        {
            _hud.Storage.Close();
            _hud.Storage.Bind(_session);
            _hud.NetInfo = NetInfoText;
            if (_world?.Player != null) _world.Player.BuildingUsed += OnBuildingUsed;
        }),
        ("village", BindVillage), // 0.11 (MainVillage.cs)
        ("tech", BindTech), // 0.12 (MainTech.cs)
        ("stopherobuild", StopHeroBuild),
        ("construction", BindConstruction), // 0.13 (MainConstruction.cs)
        ("terrain", BindTerrain), // 0.14 ramps (MainTerrain.cs)
        ("caves", BindCaves), // 0.16 caves (MainCaves.cs)
        ("gear", BindGear), // 0.34 first-person hotbar of the gear slots (MainWeapons.cs)
        ("factions", BindFactions), // 0.17 NPC settlements (MainFactions.cs)
        ("diplomacy", BindDiplomacy), // 0.19 player factions, local team (MainDiplomacy.cs)
        ("worldevents", BindWorldEvents), // 0.17 events (MainWorldEvents.cs)
        ("biomes", BindBiomes), // MainBiomes.cs
        ("seasons", BindSeasons), // 0.19 seasons and weather level 2 (MainSeasons.cs)
        ("map", BindMap), // 0.13 (MainMap.cs)
        ("runes", BindRunes), // 0.16 character window and rune slots (MainRunes.cs)
        ("heroskills", BindHeroSkills), // 0.16 level bar and abilities in the HUD (MainHeroSkills.cs)
        ("wiki", BindWiki), // 0.42 help wiki (MainWiki.cs)
        ("work areas", () => AreaOverlay.Attach(_world, _session, _hud)), // 0.13: work area circles (AreaOverlay.cs)
        ("chat", BindChat), // 0.19 chat and admin commands (MainAdmin.cs)
        ("clearmarks", BindClearMarks), // 0.39 marked trees and rocks of the demolish tool (MainDemolish.cs)
        ("waypoints", BindWaypoints), // 0.32 map waypoints: view, map layer, compass, labels, window (MainWaypoints.cs)
        ("minimap", BindMinimap), // 0.33 corner minimap, waypoint list, compass target, saved waypoint switch (MainMinimap.cs)
        ("pings", BindPings), // 0.42 signals to the clan: key, wheel, markers, map, minimap, sound, chat (MainPings.cs)
        ("windows36", BindWindows36), // 0.36 items to the selected worker from the inventory (MainWindows36.cs)
        ("hud42", BindHud42), // 0.42 the idle worker button in the top bar (MainHud42.cs)
        ("onboard44", BindOnboard44), // 0.44 task list, first-time tips, key bar (MainOnboard44.cs)
        ("wonder46", BindWonder46), // 0.46 celebration and closing window of the wonder (MainWonder46.cs)
        ("warnings44", BindWarnings44), // 0.44 warning column and the number key rule (MainWarnings44.cs)
        ("boats", BindBoats), // 0.40 ships (MainBoats.cs)
        ("portals", BindPortals), // 0.37 portal window, preview check, trips (MainPortals.cs)
    };

    /// <summary>The hero arrived at the building he was sent to: he does there what fits (ClickCommands.HeroAt). No window opens.</summary>
    void OnBuildingUsed(Building building)
    {
        var def = BuildingDatabase.Get(building?.Def);
        if (def == null || _state != State.Playing || _session == null) return;
        if (_world.Player.OpensOnArrival && PlayerCharacter.HasWindow(building, def)) OpenBuildingWindow(building, def); // scripts and tests
        else HeroAtBuilding(building, def); // MainVillage.cs
    }

    /// <summary>Opens the building's own window (0.49: the inventory comes along only where items are moved, InventoryBeside).</summary>
    void OpenBuildingWindow(Building building, BuildingDef def)
    {
        if (OpenVillageBuilding(building, def)) return; // town centre, storehouse, research, troops, work buildings (MainVillage.cs)
        if (PortalUsed(building, def)) return; // 0.37 portal window (MainPortals.cs)
        if (def.StorageSlots > 0 || DefenseRules.IsTower(def) || def.Population > 0 || BuildingUseRules.InfoWindow(def)) // 0.38: Holzfällerhütte (work area); 0.31: the watchtower window (TowerSection); 0.36: houses (who sleeps inside, OccupantsSection)
        {
            CloseItemWindows(_hud.Storage);
            _hud.Storage.Open(building.Id);
        }
        else if (MachineRules.IsMachine(def)) OpenMachine(building.Id);
        else if (StationCraftRules.IsCraftStation(def)) OpenStation(building.Id);
        else if (BuildingUseRules.UseOf(def) == BuildingUse.Power) OpenPowerBuilding(building.Id); // 0.16 (MainPower.cs)
        else if (BuildingUseRules.UseOf(def) == BuildingUse.Waypoint) OpenWaypointOfBuilding(building.Id); // 0.32 (MainWaypoints.cs)
    }

    /// <summary>Network line of the debug window.</summary>
    string NetInfoText()
    {
        switch (_net)
        {
            case NetMode.Host when _server != null:
                return $"Host · Port {_server.Port} · {_server.Players.Count} Spieler";
            case NetMode.Client when _client != null:
                int ping = _client.PingMs(_client.LocalNetId);
                return $"Client · {_client.Address} · Ping {(ping < 0 ? "–" : ping + " ms")} · {_client.Players.Count} Spieler";
            default:
                return "Einzelspieler";
        }
    }

    void OnPlayerJoined(PlayerInfo info)
    {
        if (_net == NetMode.Host) _world?.Remotes?.Add(info);
        _hud.Feed.Message($"{info.Name} ist beigetreten");
        UpdatePauseInfo();
    }

    void OnPlayerLeft(PlayerInfo info, string reason)
    {
        if (_net == NetMode.Host) _world?.Remotes?.Remove(info.NetId);
        _hud.Feed.Message(LeaveText.Of(info.Name, reason), reason == LeaveReasons.Lost); // 0.49: why
        UpdatePauseInfo();
    }

    void UpdatePauseInfo()
    {
        if (_net == NetMode.Client) _pause.SetMode(PauseMode.Client, ClientInfo());
        else if (_net == NetMode.Host && _server != null) _pause.SetMode(PauseMode.Host, $"{_server.Players.Count} von {_server.MaxPlayers} Spielern · Adresse im selben Netz: {string.Join(" oder ", LocalAddresses(_server.BindAddress).DefaultIfEmpty("–").Take(2).Select(a => JoinAddress.Format(a, _server.Port)))}"); // 0.49
    }

    void DropClient()
    {
        if (_client == null) return;
        _client.Welcomed -= OnWelcomed;
        _client.Failed -= OnJoinFailed;
        _client.PasswordRequested -= OnPasswordRequested; // 0.42
        _client.Disconnected -= OnConnectionLost;
        _client.PlayerJoined -= OnPlayerJoined;
        _client.PlayerLeft -= OnPlayerLeft;
        _client.Detach();
        // Only queued: this may run inside the client's own packet handling.
        _client.QueueFree();
        _client = null;
        GameSettings.Current.SessionPlayerId = null; // 0.43
    }

    // ---------------------------------------------------------------- multiplayer: host

    /// <summary>"Für Mitspieler öffnen": the running single-player world becomes reachable on the port.</summary>
    bool OpenToNetwork(int port, string bind)
    {
        if (_net != NetMode.Offline || _authority == null || _save == null || _world?.Player == null || _session?.Actions is not LocalActions local) return false;
        var s = GameSettings.Current;
        string name = GameSettings.CleanPlayerName(s.PlayerName);
        if (name.Length == 0) name = GameSettings.DefaultPlayerName;
        var host = new PlayerInfo(NetConst.HostNetId, s.PlayerId, name, 0, HeroSkin.Clean(s.Skin));
        var server = new NetServer { Name = "NetServer" };
        AddChild(server);
        var err = server.Start(new ServerOptions(port, bind), _authority, _save, _world.Generator, local, host, HostMoveState);
        if (err != Error.Ok)
        {
            RemoveChild(server);
            server.QueueFree();
            if (_state == State.Playing) _world.InputEnabled = false;
            _overlay.ShowError("Öffnen fehlgeschlagen", $"Port {port} lässt sich nicht öffnen ({err}). Läuft dort schon ein Server? Den Port kannst du im Fenster „Für Mitspieler öffnen“ ändern.");
            return false;
        }
        _server = server;
        _authority.Sink = server;
        _net = NetMode.Host;
        OnOpenedAdmin(); // 0.19: server.json roles and bans (MainAdmin.cs)
        OnOpened49(port, bind, dedicated: false); // 0.49: slots, home clan, local network (MainHost49.cs)
        _world.Player.SetColorIndex(host.ColorIndex);
        server.PlayerJoined += OnPlayerJoined;
        server.LookChanged += OnGuestLook;
        server.PlayerLeft += OnPlayerLeft;
        server.RemoteMoved += OnRemoteMoved;
        _hud.Players.Bind(server);
        UpdatePauseInfo();
        var addresses = LocalAddresses(bind);
        string where = addresses.Count == 0 ? $"Port {port}" : string.Join(", ", addresses.Select(a => JoinAddress.Format(a, port)));
        _hud.Toast($"Für Mitspieler geöffnet: {where}");
        GD.Print($"[game] world opened to other players on {server.BindAddress}:{port} ({where})");
        return true;
    }

    void OnRemoteMoved(int netId, MoveState state) => _world?.Remotes?.Apply(netId, state);

    /// <summary>The host's own figure as the guests see it (NetId 1).</summary>
    MoveState? HostMoveState()
    {
        var p = _world?.Player;
        if (p == null || _state is not (State.Playing or State.Paused)) return null;
        return p.CaptureMoveState(0); // numbered by the server when sent
    }

    /// <summary>IPv4 addresses of this machine that other players can type (no loopback or link-local), or the bind address.</summary>
    static List<string> LocalAddresses(string bind)
    {
        if (!string.IsNullOrWhiteSpace(bind) && bind != "*") return new List<string> { bind };
        return IP.GetLocalAddresses()
            .Where(a => a.Contains('.') && !a.StartsWith("127.") && !a.StartsWith("169.254."))
            .Distinct().OrderBy(a => a.StartsWith("192.168.") ? 0 : a.StartsWith("10.") ? 1 : 2).ThenBy(a => a)
            .Take(3).ToList();
    }

    /// <summary>Closes the server (guests are saved and told) or leaves the foreign world. Idempotent.</summary>
    void StopNetwork()
    {
        if (_server != null)
        {
            _server.PlayerJoined -= OnPlayerJoined;
            _server.LookChanged -= OnGuestLook;
            _server.PlayerLeft -= OnPlayerLeft;
            _server.RemoteMoved -= OnRemoteMoved;
            _server.Shutdown("Der Host hat die Welt geschlossen.");
            StopLan(); // 0.49
            if (_authority != null && _session?.Actions is LocalActions local) _authority.Sink = new LocalSink(local);
            if (_state != State.Server) _authority?.CloseHome(); // 0.49: alone again, nobody is a guest
            _server.QueueFree();
            _server = null;
        }
        if (_client != null)
        {
            if (IsJoining) _client.Cancel();
            else _client.Disconnect("Spiel verlassen");
            DropClient();
        }
        _world?.Remotes?.Clear();
        _hud?.Players.Unbind();
    }

    // ---------------------------------------------------------------- dedicated server

    /// <summary>--server: authority and network without picture or own player.</summary>
    void RunDedicatedServer()
    {
        try
        {
            Engine.MaxFps = 60;
            InitServerData(); // 0.42: saves, settings, mods and log in Server/ beside the start script (MainServerData.cs)
            GameData.LoadAll();
            var cfg = LoadServerConfig(); // 0.19: server.json (MainAdmin.cs); command line switches win
            string name = (_args.Get("world") ?? cfg.World ?? "").Trim();
            if (name.Length == 0) name = "Server";
            var save = SaveSystem.FindWorld(name);
            if (save == null)
            {
                string seedText = _args.Get("seed") ?? Random.Shared.Next(1, int.MaxValue).ToString(CultureInfo.InvariantCulture);
                var config = new WorldConfig { Seed = SaveSystem.SeedFromText(seedText), SeedText = seedText, Enemies = _args.Get("enemies") ?? "normal", Events = _args.Get("events") }; // 0.14; 0.18 events
                if (_args.Get("size") is { Length: > 0 } size)
                {
                    var parts = size.ToLowerInvariant().Split('x');
                    if (int.TryParse(parts[0], out int w)) config.Width = config.Height = Math.Clamp(w, 2000, 100000);
                    if (parts.Length > 1 && int.TryParse(parts[1], out int h)) config.Height = Math.Clamp(h, 2000, 100000);
                }
                ServerMapType(config, _args.Get("map") ?? cfg.MapType, _args.Get("land-bridges"), cfg.LandBridges); // MainMapTypes.cs
                save = SaveSystem.CreateWorld(name, config);
                ModLoader.SaveWorldSelection(save, ModLoader.Profile); // 0.18
                SaveSystem.Save(save, null, 0);
                GD.Print($"[server] created world '{name}' (seed '{seedText}', {config.Width} x {config.Height}, map {config.MapType})");
            }
            else if (save.FormatProblem is { } problem) // 0.45: stop before anything is written into the old world
            {
                GD.PrintErr($"[server] {WorldFormat.Title}: {problem}");
                GD.PrintErr("[server] Neue Welt anlegen: mit --world=<neuer Name> starten oder in server.json bei \"world\" einen neuen Namen eintragen.");
                GetTree().Quit(3);
                return;
            }
            else GD.Print($"[server] loaded world '{save.Meta.Name}' from {save.FolderPath} (play time {save.Meta.PlayTimeSeconds:0} s)");
            save = PrepareServerWorld(save); // 0.19: damaged save → newest healthy backup; older version → backup
            if (save == null)
            {
                GetTree().Quit(3);
                return;
            }
            ApplyConfigMods(save); // 0.19: "mods" of server.json

            ModLoader.ApplyForWorld(save); // 0.18: the world's mod set
            var gen = save.Config.NewGenerator(); // 0.40: with its map type
            var (changes, piles) = LoadSharedState(save);
            _session = new WorldSession(changes, piles, new Inventory(Balancing.Current.InventorySlots));
            SaveSystem.LoadBuildings(save, _session.Buildings);
            LoadUnits(save, _session); // 0.11 (TourWorkers.cs)
            WorldExtras.Load(save, _session, gen); // stage 5: entities + statistics
            _authority = new GameAuthority(changes, piles, new ResourceFieldLookup(new ResourceField(gen, changes) { CacheLimit = ResourceField.AuthorityCacheLimit }))
            {
                GroundAt = (x, z) => gen.Height(x, z), BiomeAt = gen.Biomes.At,
                Buildings = _session.Buildings,
                Units = _session.Units,
                AllowDebugCommands = _args.Has("debug-commands"),
                WorkerHungerScale = _args.Has("debug-commands") ? 0 : 1, // 0.15: scripted test servers keep the workers fed
                TimedDemolish = !_args.Has("debug-commands"), // 0.34: tear-down takes time; scripted test servers keep the instant cleanups
            };
            InitClock(_authority, _session, save);
            InitVillage(_authority, _session, save, gen); // 0.11 (MainVillage.cs)
            PopulateServer(_authority, gen); // 0.19 MP load test: --bench-populate=PRESET (MainServerStats.cs)
            _save = save;
            _worldName = save.Meta.Name;
            _worldSeed = save.Config.Seed;

            int port = int.TryParse(_args.Get("port"), out int p) ? p : cfg.Port;
            int max = int.TryParse(_args.Get("max-players"), out int m) ? m : cfg.MaxPlayers;
            _server = new NetServer { Name = "NetServer" };
            if (double.TryParse(_args.Get("password-seconds"), NumberStyles.Float, CultureInfo.InvariantCulture, out double pwSeconds)) _server.PasswordSeconds = pwSeconds; // 0.42 tests
            if (_args.Has("guard-loopback")) _server.Guard.ExemptLoopback = false; // 0.43 tests: local connections are limited per address too
            AddChild(_server);
            var err = _server.Start(new ServerOptions(port, _args.Get("bind") ?? cfg.Bind, max), _authority, save, gen);
            if (err != Error.Ok)
            {
                GD.PrintErr($"[server] cannot open port {port}: {err}");
                GetTree().Quit(2);
                return;
            }
            _authority.Sink = _server;
            _authority.Entities = _session.Entities;
            _server.PlayerJoined += info => GD.Print($"[server] players: {string.Join(", ", _server.Players.Select(pl => pl.Name))}");
            InitServerAdmin(); // 0.19: roles, bans, console, backups, status (MainAdmin.cs)

            int minutes = GameSettings.Current.AutosaveMinutes;
            _autosaveInterval = minutes > 0 ? minutes * 60.0 : double.PositiveInfinity;
            _autosave = _autosaveInterval;
            _stopFile = _args.Get("stop-file");
            if (double.TryParse(_args.Get("quit-after"), NumberStyles.Float, CultureInfo.InvariantCulture, out double after)) _quitAfter = after;
            _state = State.Server;
            _net = NetMode.Host;
#if !GW_PLAYER
            if (_args.Has("log-map")) GD.Print($"[server] map ground: {MapGroundText(gen)}"); // 0.40: mp_test group "maptypes"
#endif
            Console.CancelKeyPress += OnCancelKey;
            GD.Print($"[server] ready: world '{save.Meta.Name}', seed {save.Config.Seed}, {save.Config.Width} x {save.Config.Height}, map {MapTypes.Key(gen.Map)}, port {port}, "
                + $"autosave {(minutes > 0 ? $"every {minutes} min" : "off")}; stop with Ctrl+C{(_stopFile != null ? $" or by creating {_stopFile}" : "")}");
        }
        catch (Exception e)
        {
            GD.PrintErr($"[server] start failed: {e}");
            GetTree().Quit(1);
        }
    }

    static void OnCancelKey(object sender, ConsoleCancelEventArgs e)
    {
        // Ctrl+C: save and stop in the next frame instead of being killed.
        e.Cancel = true;
        _stopRequested = true;
    }

    void ProcessServer(double delta)
    {
        _serverTime += delta;
        long tick0 = System.Diagnostics.Stopwatch.GetTimestamp();
        if (!TickServerAdmin(delta)) // 0.19: paused while empty (pauseWhenEmpty), console, backups (MainAdmin.cs)
        {
            CheckServerStop(delta);
            return;
        }
        // 0.37: fixed ticks (MainSimClock.cs); the play time and the world's game time advance with them.
        int ticks = SimSteps(delta, _authority != null);
        for (int i = 0; i < ticks; i++)
        {
            _unsavedPlay += SimStep;
            _session.Changes.Now = _save.Meta.PlayTimeSeconds + _unsavedPlay;
            _authority.Tick(SimStep);
        }
        if (_authority == null) _unsavedPlay += delta;
        AdvanceTestClock(delta, ticks, _authority != null);
        ServerStats(delta, tick0); // 0.19: --server-stats=SECONDS (MainServerStats.cs)
        WebAdminFrame(delta, tick0, ticks); // 0.42: tick load for the web administration (MainWebAdmin.cs)
        _session.Changes.Now = _save.Meta.PlayTimeSeconds + _unsavedPlay;
        _autosave -= delta;
        if (_autosave <= 0) SaveServer("autosave");
        CheckServerStop(delta);
    }

    void CheckServerStop(double delta)
    {
        _stopCheck -= delta;
        if (_stopCheck > 0) return;
        _stopCheck = 0.25;
        bool stopFile = _stopFile != null && File.Exists(_stopFile);
        if (_stopRequested || stopFile || _serverTime >= _quitAfter)
            StopServer(_stopRequested ? StopReason : stopFile ? "stop file" : "time limit");
    }

    /// <summary>
    /// Dedicated server save. 0.20: captured now, written in the background; "[server] saved world …" is printed
    /// (and <paramref name="done"/> called) on the main thread once the files are on disk.
    /// </summary>
    void SaveServer(string why, Action<Gnomeworks.Game.SaveResult> done = null)
    {
        try
        {
            _session.Changes.Now = _save.Meta.PlayTimeSeconds + _unsavedPlay;
            var save = _save;
            int nodes = _session.Changes.Count, piles = _session.Piles.All.Count;
            _authority?.FlushFarBuildings(); // 0.30 stage 28: far machines saved as of now (no pending second)
            SaveSystem.Save(save, null, _unsavedPlay, _session, r =>
            {
                if (r.Complete) GD.Print($"[server] saved world '{save.Meta.Name}' ({why}): {nodes} changed nodes, {piles} piles, play time {save.Meta.PlayTimeSeconds:0} s");
                else
                {
                    GD.PushError($"[server] save failed ({why}), the previous files stay: {r.Problem}");
                    _autosave = Math.Min(_autosave, RetrySaveSeconds);
                }
                done?.Invoke(r);
            });
            _unsavedPlay = 0;
            _server?.SaveGuests();
        }
        catch (Exception e)
        {
            GD.PushError($"[server] save failed: {e}");
            done?.Invoke(new Gnomeworks.Game.SaveResult { Ok = false, Error = e.Message });
        }
        _autosave = _autosaveInterval;
    }

    void StopServer(string why)
    {
        if (_state != State.Server) return;
        GD.Print($"[server] stopping ({why})");
        GD.Print(ClockLine(_session?.Clock, _session?.Changes.Now ?? 0));
        Console.CancelKeyPress -= OnCancelKey;
        bool saved = false; // 0.49: a shutdown save that fails is tried again, and the exit code tells the admin
        for (int attempt = 0; attempt < 3 && !saved; attempt++)
        {
            if (attempt > 0) System.Threading.Thread.Sleep(1000);
            SaveServer("shutdown", r => saved = r.Complete);
            SaveSystem.WaitForWrites("shutdown");
        }
        ServerShutdownBackup(); // 0.19 (MainAdmin.cs)
        _server?.Shutdown("Der Server wurde beendet.");
        StopWebAdmin(); // 0.42 (MainWebAdmin.cs)
        SaveSystem.WaitForWrites("shutdown"); // 0.20: world, backup zip and guest files are on disk before the process ends
        _state = State.Menu;
        GetTree().Quit(saved ? 0 : 1);
    }

    // ---------------------------------------------------------------- game

    /// <summary>
    /// The player dragged a slot out of the inventory window: the stack lands on the ground in
    /// front of the figure (the authority creates the pile; the player does not pick it up again
    /// automatically until stepping away, see PileUpsertEvent.DroppedByNetId).
    /// </summary>
    void DropSlot(int slot)
    {
        var p = _world?.Player;
        if (_session?.Actions == null || p == null || _state != State.Playing) return;
        if (slot < 0 || slot >= _session.Inventory.SlotCount) return;
        var stack = _session.Inventory[slot];
        if (stack.IsEmpty) return;
        double x = p.WorldX - Math.Sin(p.Facing) * 1.6, z = p.WorldZ - Math.Cos(p.Facing) * 1.6;
        if (p.GroundAt(x, z) < -0.6f || !_world.Generator.InBounds(x, z))
        {
            x = p.WorldX;
            z = p.WorldZ;
        }
        // Sound and message come with the authority's answer (at once in single player, one round trip later as a client).
        _pendingDrop = (stack.Item, stack.Count);
        _session.Actions.Send(new DropSlotCommand(slot, x, z));
    }

    (string Item, int Count)? _pendingDrop;

    /// <summary>Events of the local player's IGameActions that Main shows itself.</summary>
    void OnGameEvent(GameEvent e)
    {
        if (e is PileUpsertEvent up && _pendingDrop is { } drop && _session?.Actions != null && up.DroppedByNetId == _session.Actions.LocalNetId)
        {
            _pendingDrop = null;
            AudioManager.Play(Sfx.Drop);
            _hud.Feed.Message($"{ItemDatabase.Amount(drop.Item, drop.Count)} abgelegt");
        }
        else if (e is HeroGearEvent gear) AudioManager.Play(GearSounds.Of(gear.Change, gear.Item)); // sent to the own hero only
        else if (e is CostPaidEvent paid) _hud.Feed.Paid(paid.Parts);
    }

    void FinishLoading()
    {
        _state = State.Playing;
        LoadTrace.End(); // 0.49
        _world.Buildings?.EndGhostWarmUp(); // 0.52.1
        _loading.FadeOut();
        _hud.Visible = true;
        _world.InputEnabled = !_overlay.IsOpen;
        ReopenLoaded49(); // 0.49 "Beim Laden wieder öffnen" (MainHost49.cs)
        ShowNewGroundNotice(); // once after the world got new ground (MainNewGround.cs)
        GD.Print($"[game] '{_worldName}' ready after {_loadingTime:0.00} s, {_world.Terrain.NodeCount} tiles{(_net == NetMode.Client ? $" (client of {_client?.Address})" : "")}");
    }

    void Pause()
    {
        _state = State.Paused;
        _world.InputEnabled = false;
        _hud.Inventory.Close();
        _hud.Build.Close();
        _hud.Storage.Close();
        UpdatePauseInfo();
        _pause.Open();
    }

    void Resume()
    {
        _state = State.Playing;
        _pause.Visible = false;
        _world.InputEnabled = !_overlay.IsOpen;
    }

    /// <summary>
    /// Saves the running world (single player, host). 0.20: captures the state now and writes it in the background;
    /// the toast comes when the files are on disk, a failure shows "Speichern fehlgeschlagen: …" (old files stay).
    /// <paramref name="done"/> runs on the main thread with the result. False when there is nothing to save here.
    /// </summary>
    bool SaveNow(bool quiet = false, Action<Gnomeworks.Game.SaveResult> done = null)
    {
        if (_save == null || _world == null || _state is State.Menu or State.Loading or State.Server) return false;
        try
        {
            if (_session != null) _session.Changes.Now = _save.Meta.PlayTimeSeconds + _unsavedPlay;
            var hud = _hud;
            _authority?.FlushFarBuildings(); // 0.30 stage 28: far machines saved as of now (no pending second)
            SaveSystem.Save(_save, _world.CaptureState(), _unsavedPlay, _session, r =>
            {
                // 0.37 fix: a save that succeeded while quitting (the HUD already gone) is no failure ("[save] failed: " at exit)
                if (!r.Complete)
                {
                    SaveFailed(r.Problem);
                    if (!double.IsInfinity(_autosaveInterval)) _autosave = Math.Min(_autosave, RetrySaveSeconds); // 0.49: not only at the next interval
                }
                else
                {
                    _lastGoodSave = DateTime.UtcNow;
                    _saveIndicator?.ClearNotice();
                }
                if (r.Complete && hud != null && IsInstanceValid(hud) && hud.IsInsideTree()) hud.Toast(quiet ? "Automatisch gespeichert" : "Gespeichert");
                done?.Invoke(r);
            });
            _unsavedPlay = 0; // already counted in the captured metadata
            _server?.SaveGuests();
            _autosave = _autosaveInterval;
            return true;
        }
        catch (Exception e)
        {
            GD.PushError($"[save] failed: {e}");
            string why = Gnomeworks.Game.SaveProblems.Text(e);
            SaveFailed(why);
            done?.Invoke(new Gnomeworks.Game.SaveResult { Ok = false, Error = why });
            return true; // there was a world to save; the callers got the answer
        }
    }

    string SuggestName() => $"Welt {SaveSystem.ListWorlds().Count + 1}";

    // ---------------------------------------------------------------- loop

    public override void _Process(double delta)
    {
        using var prof = Gnomeworks.Game.Profiler.Scope("main"); // 0.15 profiler
#if !GW_PLAYER
        _stall.Frame(); // 0.39: measurement (Tour/TourLoading39.cs)
#endif
        if (LoadTrace.Running) LoadTrace.Frame(_loading.StatusText);
        HangBeat(); // 0.44 (MainHangWatch44.cs)
        if (_updateWindow != null)
        {
            TickUpdateWindow(delta);
            return;
        }
        TickCrashLog(delta); // 0.39 (MainCrash.cs)
        TickPortalVeil(delta); // 0.40 arrival after a portal trip (MainPortalGate.cs)
        TickSaves(); // 0.20: completions of background saves, a quit waiting for them (MainSave.cs)
        TickSignals(); // 0.42 (MainSignals.cs)
        if (_state != State.Server) TickConnection49(delta); // 0.49: retries, silence (MainReconnect49.cs)
        if (_state == State.Menu) TickMenuWarmUp(delta); // 0.49 (MainWarmUp49.cs)
        switch (_state)
        {
            case State.Server:
                ProcessServer(delta);
                break;
            case State.Loading:
            {
                _loadingTime += delta;
                if (PreparingWorld) // 0.39: the steps before the new world exists (MainLoading.cs)
                {
                    ShowLoadingStep();
                    AdvanceTestClock(delta, 0, false);
                    break;
                }
                var t = _world.Terrain;
                float progress = t.DesiredCount == 0 ? 0f : (float)t.ReadyCount / t.DesiredCount;
                if (_net != NetMode.Client) progress = LoadPrepareShare + (1f - LoadPrepareShare) * progress; // 0.39
                bool shown = _world.Buildings?.Settled != false; // 0.39: the buildings appear in portions
                if (!shown) progress *= _world.Buildings.ShownShare;
                _loading.SetProgress(progress, shown ? $"Gelände: {t.ReadyCount} / {t.DesiredCount} Kacheln" : "Stelle Gebäude auf …");
                if (t.IsSettled && shown && _loadingTime > 0.4) FinishLoading();
                AdvanceTestClock(delta, 0, false); // 0.37
                break;
            }
            case State.Playing:
            case State.Paused:
            {
                // 0.37: the authority runs in fixed ticks (MainSimClock.cs); paused single player runs none.
                int speed = TickSpeed44(); // 0.44 game speed: 0 = paused, 1–3 (MainGameSpeed44.cs)
                bool simRuns = _authority != null && (_state == State.Playing || _net == NetMode.Host) && speed > 0;
                int ticks = SimSteps(delta * speed, simRuns, speed);
                TickBiomes(delta); // MainBiomes.cs
                // As a client the world clock follows the server (NetClient) and nothing is saved.
                if (_save != null && !AwayPaused49) // 0.49: in the background neither play time nor saves go on
                {
                    if (!simRuns) _unsavedPlay += delta; // paused: the play time counts on as before (the ticks add theirs below)
                    if (_session != null) _session.Changes.Now = _save.Meta.PlayTimeSeconds + _unsavedPlay;
                    _autosave -= delta;
                    if (_autosave <= 0) SaveNow(quiet: true);
                    TickBackups(delta); // 0.19 (MainAdmin.cs)
                }
                var me = _world.Player;
                if (_authority != null && me != null) _authority.UpdatePosition(NetConst.HostNetId, me.WorldX, me.WorldZ, me.Swimming);
                TickCameraFocus(delta); // 0.37: camera point for the near simulation and the unit interest (MainCameraFocus.cs)
                TickWideCamera(delta); // 0.47 "Vogelschau": the free camera over the clan's land (MainWideCamera47.cs)
                TickWarnings44(); // 0.44 warning column: workers without a way, full store, hunger (MainWarnings44.cs)
                ticks = RunTicks(ticks, delta); // 0.51 (MainFastForward51.cs)
                AdvanceTestClock(delta, ticks, simRuns);
                if (_overlay.IsOpen && _state == State.Playing) _world.InputEnabled = false;
                using (Gnomeworks.Game.Profiler.Scope("main.hud")) _hud.UpdateFrom(_world, _worldName, _worldSeed, delta); // 0.31 profiler
                using (Gnomeworks.Game.Profiler.Scope("main.interaction")) UpdateInteraction();
                using (Gnomeworks.Game.Profiler.Scope("main.village")) TickVillage(delta); // 0.11: hero building work (MainVillage.cs)
                TickWonder46(delta); // 0.46
                TickOnboard44(delta); // 0.44 (MainOnboard44.cs)
                break;
            }
            default:
                AdvanceTestClock(delta, 0, false); // 0.37: menu and loading: the test clock follows the wall clock
                break;
        }
    }

    /// <summary>Hover tooltip and work bar from the player's gathering state.</summary>
    void UpdateInteraction()
    {
        var p = _world.Player;
        var ui = _hud.Interaction;
        if (p == null || _state != State.Playing)
        {
            ui.HideHover();
            ui.HideWork();
            return;
        }
        if (p.ReloadLabel is { } reload && (p.IsAttacking || !p.IsWorking || p.Spanning)) // 0.52: the crossbow is not spanned; in caves the ring at the crosshair shows it
        {
            if (_caveFirstPerson?.Active == true) ui.HideWork();
            else ui.ShowWork(reload, 1f - p.ReloadShare);
        }
        else if (p.IsWorking && !p.IsBuilding && !p.IsHeroWorking && !(p.IsAttacking && _caveFirstPerson?.Active == true)) ui.ShowWork(p.WorkLabel, p.WorkProgress); // 0.13: building and hero work show their bar above the building (BuildingViewSiteBars.cs, BuildingViewHeroBars.cs); hand gathering keeps the HUD bar
        else ui.HideWork();
        var hover = p.HoverNode;
        var pile = p.HoverPile;
        if (hover != null && !(p.IsGathering && p.GatherTarget?.Id == hover.Id)) ui.ShowHover(p.HoverTitle, p.HoverDetail, p.HoverBlocked);
        else if (pile != null && p.PickupTarget != pile) ui.ShowHover(p.HoverTitle, p.HoverDetail, p.HoverBlocked);
        else ui.HideHover();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (_state == State.Server || _updateWindow != null) return;
        if ((_state is State.Playing or State.Paused) && e.IsActionPressed("toggle_debug") && _world != null)
        {
            _hud.ToggleDebug();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (_state == State.Playing && e.IsActionPressed("toggle_build") && _session != null && !_overlay.IsOpen)
        {
            _hud.Build.Toggle();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (_state == State.Playing && e.IsActionPressed("build_pick") && _session != null && !_overlay.IsOpen && PickBuildingKey()) // 0.49 (MainDemolish49.cs)
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        if (_state == State.Playing && e.IsActionPressed("toggle_demolish") && _session != null && !_overlay.IsOpen && ToggleDemolishTool()) // 0.39 (MainDemolish.cs)
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        if (_state == State.Playing && e.IsActionPressed(DodgeRules.AlarmAction) && _session != null && !_overlay.IsOpen) // 0.49
        {
            ToggleAlarm49();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (_state == State.Playing && e.IsActionPressed("toggle_crafting") && _session != null && !_overlay.IsOpen)
        {
            _hud.Crafting.Toggle();
            if (_hud.Crafting.IsOpen) CloseItemWindows(_hud.Storage); // they would share the screen centre-left; 0.54: only a chest fits beside both
            AudioManager.Play(_hud.Crafting.IsOpen ? Sfx.InventoryOpen : Sfx.InventoryClose);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (_state == State.Playing && e.IsActionPressed("toggle_inventory") && _session != null && !_overlay.IsOpen)
        {
            if (HeroInventoryDock.Find(_hud) is { } dock) dock.Toggle(); // 0.36: inventory and hero in one window
            else _hud.Inventory.Toggle(_session.Inventory);
            AudioManager.Play(_hud.Inventory.IsOpen ? Sfx.InventoryOpen : Sfx.InventoryClose);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (!e.IsActionPressed("ui_cancel")) return;
        if (_overlay.HandleCancel())
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        switch (_state)
        {
            case State.Playing:
                if (_hud.Build.IsOpen) _hud.Build.Close();
                else if (WonderWindow.Find(_hud)?.IsOpen == true) WonderWindow.Find(_hud).Close(); // 0.46
                else if (UpgradeWindow.Find(_hud)?.IsOpen == true) UpgradeWindow.Find(_hud).Close(); // mine, well
                else if (_hud.Storage.IsOpen) _hud.Storage.Close();
                else if (_hud.Crafting.IsOpen) _hud.Crafting.Close();
                else if (VillageWindow.Find(_hud)?.IsOpen == true) VillageWindow.Find(_hud).Close(); // 0.49: may be open without the inventory
                else if (_hud.Inventory.IsOpen) _hud.Inventory.Close();
                else Pause();
                break;
            case State.Paused:
                if (!_options.HandleCancel()) Resume();
                break;
            case State.Menu:
                if (_crashDialog.HandleCancel() || _credits.HandleCancel() || _bugReport.HandleCancel() || _options.HandleCancel() || _update.HandleCancel()) break; // 0.39: crash dialog
                if (_newWorld.Visible) ShowMenuPanel();
                else _menu.HandleCancel(); // 0.13: also the server list and the world list (delete question first)
                break;
        }
        GetViewport().SetInputAsHandled();
    }

    public override void _Notification(int what)
    {
        if (what != NotificationWMCloseRequest) return;
        if (_updateWindow != null)
        {
            CloseUpdateWindow();
            return;
        }
        if (_state == State.Server)
        {
            StopServer("window closed");
            return;
        }
        LeaveWorld(LeaveTarget.Quit, ask: _signal == null); // 0.20: AutoAcceptQuit is off; 0.49: quits once the world is saved, asks when that failed (MainLeave49.cs)
    }

    // Static caches would otherwise hold textures past engine shutdown (leak warnings at exit).
    public override void _ExitTree()
    {
        SaveSystem.WaitForWrites("exit"); // 0.20: a quit path that did not wait never loses the save
        CrashLog.End(); // 0.39: a normal end
        SignalsDone(); // 0.42 (MainSignals.cs)
        Console.CancelKeyPress -= OnCancelKey;
        GameData.ClearIconCache();
        GameLogo.Clear(); // 0.40
        ModAssets.Release(); // 0.18 asset packs: model templates, textures, sounds
        Gnomeworks.World.ModelStore.Release(); // 0.49
        ReleaseWarmUp();
        Precipitation.Release(); // 0.33: the rain shader (leak warnings when quitting in the rain)
        Gnomeworks.World.RampView.Release(); // 0.37: ramp materials (leak warnings at exit)
    }

#if !GW_PLAYER // 0.49: everything below only in the developer build (MainPlayer49.cs)
    // ---------------------------------------------------------------- multiplayer test hooks (tools/mp_test.ps1)

    bool _mpDone;
    readonly Dictionary<int, (MoveState State, int Updates, double FirstX, double FirstZ, double Moved)> _hostSeen = new();

    void TrackHostSeen(int netId, MoveState s)
    {
        if (!_hostSeen.TryGetValue(netId, out var t)) t = (s, 0, s.X, s.Z, 0);
        double moved = Math.Max(t.Moved, Dist(s.X, s.Z, t.FirstX, t.FirstZ));
        _hostSeen[netId] = (s, t.Updates + 1, t.FirstX, t.FirstZ, moved);
    }

    /// <summary>
    /// Scripted multiplayer behaviour. Roles: "a" walks, fells the nearest tree and drops a stack;
    /// "b" walks, tries a teleport (the server must correct it) and picks up a pile somebody
    /// dropped; "host"/"walk" only walk; "rejoin" only reports where it stands; "reject" expects
    /// the join to fail. Every role logs its own and the others' positions 4 times a second and
    /// leaves after --mp-time seconds (default 40).
    /// </summary>
    async Task MpTest(string role)
    {
        double limit = double.TryParse(_args.Get("mp-time"), NumberStyles.Float, CultureInfo.InvariantCulture, out double lt) ? lt : 40;
        GD.Print($"[mp] role {role}, leaving after {limit:0} s");
        int exitCode = 0;
        try
        {
            string stuck = await WaitInWorld(() => (_client == null && _net != NetMode.Host) || _lastJoinError != null); // MpReady49.cs
            if (_state != State.Playing)
            {
                GD.Print($"[mp] join failed: {_lastJoinError ?? stuck ?? "connection lost while loading"}");
                await Frames(2);
                GetTree().Quit(role == "reject" && _lastJoinError != null ? 0 : 1);
                return;
            }
            if (role == "reject")
            {
                GD.Print("[mp] joined although a rejection was expected");
                exitCode = 1;
                limit = 0;
            }

            IPlayerDirectory dir = _net == NetMode.Client ? _client : _server;
            var p = _world.Player;
            var self = dir.Players.FirstOrDefault(pl => pl.NetId == dir.LocalNetId);
            GD.Print(Inv($"[mp] joined as #{dir.LocalNetId} colour {self?.ColorIndex} at x={p.WorldX:0.00} z={p.WorldZ:0.00} name={self?.Name} id={GameSettings.Current.MyId} inv={InventoryText(_session.Inventory.ToData())}"));
            GD.Print(Inv($"[mp] vitals at join food={_session.Vitals.Food:0.00} water={_session.Vitals.Water:0.00} health={_session.Vitals.Health:0.00}"));
            GD.Print($"[mp] mods: {ModRules.ListText(ModRegistry.Active)} | entities: {string.Join(", ", _session.Entities.All.Select(en => $"#{en.Id} {en.Type}"))}");
            _session.Changes.Changed += id =>
            {
                _session.Changes.TryGet(id, out var st);
                GD.Print(Inv($"[mp] node {id} depleted={_session.Changes.IsDepleted(id)} units={st?.Units ?? -1:0.0}"));
            };
            _session.Piles.Added += pile => GD.Print(Inv($"[mp] pile+ #{pile.Id} at ({pile.X:0.0}, {pile.Z:0.0}) {PileText(pile)}"));
            _session.Piles.Removed += pile => GD.Print($"[mp] pile- #{pile.Id}");
            foreach (var b in _session.Buildings.All.OrderBy(b => b.Id))
                GD.Print($"[mp] building= #{b.Id} {b.Def} at ({b.X}, {b.Z}) r{b.Rotation} storage={InventoryText(b.Storage ?? new List<SlotData>())}");
            _session.Buildings.Added += b => GD.Print($"[mp] building+ #{b.Id} {b.Def} at ({b.X}, {b.Z}) r{b.Rotation}");
            _session.Buildings.Removed += b => GD.Print($"[mp] building- #{b.Id}");
            _session.Buildings.Changed += b => GD.Print($"[mp] building~ #{b.Id} storage={InventoryText(b.Storage ?? new List<SlotData>())}");
            _session.Actions.EventReceived += e => { if (e is NoticeEvent n) GD.Print($"[mp] notice: {n.Text}"); }; // 0.36: refusals in the client log
            MpWatchStations(); // crafting station orders and output (TourStations.cs)
            MpWatchMaterials39(); // 0.39: payments from backpacks (TourMaterials39.cs)
            MpWatchUnits(); // 0.11: worker units (TourWorkers.cs)
            MpWatchVillage(); // 0.11: stockpile and construction sites (TourVillage.cs)
            MpWatchTech(); // 0.12: research state (TourTech.cs)
            MpWatchJobs(); // 0.12: job priorities (TourJobs.cs)
            MpWatchFood(); // 0.12: fields (TourFood.cs)
            MpWatchConstruction(); // 0.13: site bars (TourConstruction.cs)
            MpWatchTools(); // 0.13: worker tool slots (TourTools.cs)
            MpWatchToolmaking(); // 0.15: workers making tools (TourToolmaking.cs)
            MpWatchMine(); // 0.13: workers inside mines (TourMine.cs)
            MpWatchTerrain35(); // 0.35: ground near the spawn, mines set into cliffs (TourTerrain35Mp.cs)
            MpWatchMapTypes(); // 0.40: the generated ground (TourMapTypes.cs)
            MpWatchForestry(); // 0.13: planted trees, stumps, work areas (TourForestry.cs)
            MpWatchFieldCare(); // 0.13: field care (TourFieldCare.cs)
            MpWatchHerds(); // 0.14: pastures and coops (TourAnimals.cs)
            MpWatchRamp(); // 0.14: ramps and the ground under them (TourRamp.cs)
            MpWatchCombat(); // 0.14: enemies (TourCombat.cs)
            MpWatchDefense(); // 0.14: walls, towers, heroes' health and falls (TourDefense.cs)
            MpWatchWalls(); // 0.31: stone walls finished (TourWalls.cs)
            MpWatchWall40(); // 0.40: a unit up on the stone gate (TourWall40.cs)
            MpWatchWays(); // 0.37: wall walks finished, levellings planned (TourWays.cs)
            MpWatchFoodStock(); // 0.15: worker food slots (TourFoodStock.cs)
            MpWatchPortalGate(); // 0.40: other heroes' portal trips (TourPortalGate40.cs)
            MpWatchFisher40(); // 0.40: fishers' boats (TourFishing40.cs)
            MpWatchSmelt39(); // 0.39: fuel order and reserve of smelters (TourSmelt39.cs)
            MpWatchEconomy40(); // 0.40: ordered upgrades, fuels of steam engines (TourEconomy40.cs)
            MpWatchUpgrades(); // 0.15: building levels (TourUpgrades.cs)
            MpWatchBuildingWindows(); // 0.31: crew limits, soldiers (TourBuildingWindows.cs)
            MpWatchMill(); // 0.15: millers inside, finished batches (TourBuildingUi.cs)
            MpWatchPower46(); // 0.46: the bench and the Kraftwerk as the others see them (TourPower46.cs)
            MpWatchIndustry(); // 0.16: steam engines and powered industry (TourIndustry.cs)
            MpWatchCaves(); // 0.16: cave states (TourCaves.cs)
            MpWatchFactions(); // 0.17: NPC factions (TourFactions.cs)
            MpWatchWorldEvents(); // 0.17: event log (TourWorldEvents.cs)
            MpWatchScripts(); // 0.18: notices of the example script (TourScripts.cs)
            MpWatchSeasons(); // 0.19: season, forced weather, lightning (TourSeasons.cs)
            ulong joined = Time.GetTicksMsec();
            double Left() => limit - (Time.GetTicksMsec() - joined) / 1000.0;
            _ = SampleLoop(dir);
            if (role == "a") _ = WatchRemoteJumps(dir); // 0.10 (TourJump.cs)
            // 0.38: the same cave mesh in every process (TourCaves38.cs). 0.49: only in the games mp_test compares. It stops the main
            // thread: on a full PC a guest of a pair stood for over a minute here and lost the server.
            if ((role is "a" or "b" or "host" or "walk") && InGame && MpRuns("caves38")) MpCaveHash38();

            if (role is "a" or "b" or "host" or "walk")
            {
                bool other = await WaitFor(() => dir.Players.Count >= 2 || !InGame, Math.Max(1, Left() - 5));
                GD.Print($"[mp] players ({(other ? "ok" : "alone")}): {string.Join(", ", dir.Players.Select(pl => $"{pl.Name}#{pl.NetId}/c{pl.ColorIndex}"))}");
                // 0.34: a player is listed (and even sends its position) while it still loads its world; under heavy load
                // (parallel test shards) that takes many seconds and it would miss the walk below. The first player ("a",
                // "host") waits until the newcomer walks (it does so once it is in game and logging); the newcomer only
                // waits for the first player's position.
                if (other)
                    if (role is "a" or "host") await MpNewcomerWalks(dir); // 0.49: as long as he loads, not 60 s (MpReady49.cs)
                    else await WaitFor(() => !InGame || SeenRemotes(dir).Any(r => r.State.Seq > 0 || r.Info.NetId == NetConst.HostNetId), Math.Min(60, Math.Max(1, Left() - 5)));
                await Wait(1.5);
                // 0.49: all servers of a test run share one identities.json, so "Dora" of the diplomacy test makes this Dora a known name:
                // the window about it is right and takes the keys until OK. A player presses it, so does the test.
                if (_client?.NameKnown == true && _overlay.IsOpen)
                {
                    GD.Print($"[mp] pressed OK: {_overlay.ShownTitle}");
                    OnOverlayAcknowledged();
                }
                double sign = role is "b" or "walk" ? -1 : 1;
                await WalkBy(10 * sign, 4, 7);
                await WalkBy(-3 * sign, -9 * sign, 7);
                if (InGame) GD.Print(Inv($"[mp] walked to x={p.WorldX:0.00} z={p.WorldZ:0.00} input={_world.InputEnabled} menu={_overlay.IsOpen} loading={_loading?.Visible} down={p.Downed} rate={p.SimRate:0.##}"));
                if (role == "b" && InGame) await TeleportTest();
                if (role == "a" && InGame && MpRuns("look49")) await MpLook49(); // 0.49 a new look in the running game (MainLook49.cs)
                if (role == "b" && InGame && MpRuns("jump")) await MpJump(); // 0.10 (TourJump.cs)
                if (role == "a" && InGame)
                {
                    await MpGather();
                    await MpDrop();
                    if (other) await MpMeet49("drop", dir, 600); // 0.49: now Ben may look for the pile
                }
                // 0.49: Anna gathers first; on a busy PC she dropped after Ben's own 70 s were over. He waits for her word, not for the clock.
                if (role == "b" && InGame) await MpPickup(other && await MpMeet49("drop", dir, 600) ? 30 : Left() - 8);
                if ((role is "a" or "walk") && InGame && MpRuns("crafting")) await MpCrafting();
                if ((role is "a" or "walk") && InGame && MpRuns("vitals")) await MpVitals();
                if ((role is "a" or "walk") && InGame && MpRuns("building")) await MpBuilding();
                if ((role is "a" or "walk") && InGame && MpRuns("stations")) await MpStations();
                if ((role is "a" or "walk") && InGame && MpRuns("levels")) await MpLevels();
                if ((role is "a" or "walk") && InGame && MpRuns("machines")) await MpMachines();
                if ((role is "a" or "walk") && InGame && MpRuns("power")) await MpPower(); // stage 24
                if ((role is "a" or "walk") && InGame && MpRuns("generator")) await MpGenerator(); // 0.32 generator: fuel lit at once, on/off (TourGenerator.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("pylon")) await MpPylon(); // 0.33 Hochspannungsmast (TourPylon.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("workers")) await MpWorkers(); // 0.11 (TourWorkers.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("village")) await MpVillage(); // 0.11 (TourVillage.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("controls")) await MpControls(); // 0.15 (TourControls.cs); before research: the next age (Dorf) can still be started
                if ((role is "a" or "walk") && InGame && MpRuns("research")) await MpTech(); // 0.12 (TourTech.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("research")) await MpResearch(); // 0.15 (TourResearch.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("jobs")) await MpJobs(); // 0.12 job board (TourJobs.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("forestry")) await MpForestry(); // 0.13 (TourForestry.cs); before the food step, whose ripe grain a late joiner must still see in the field
                if ((role is "a" or "walk") && InGame && MpRuns("food")) await MpFood(); // 0.12 (TourFood.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("construction")) await MpConstruction(); // 0.13 (TourConstruction.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("tools")) await MpTools(); // 0.13 (TourTools.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("toolmaking")) await MpToolmaking(); // 0.15 (TourToolmaking.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("mine")) await MpMine(); // 0.13 (TourMine.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("terrain35")) await MpTerrain35(); // 0.35 mine snapped into a cliff, walking limit (TourTerrain35Mp.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("towncentre")) await MpTownCentre(); // 0.13 (TourTownCentre.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("fieldcare")) await MpFieldCare(); // 0.13 (TourFieldCare.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("orders")) await MpOrders(); // 0.13 (TourOrders.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("animals")) await MpAnimals(); // 0.14 (TourAnimals.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("ramp")) await MpRamp(); // 0.14 (TourRamp.cs)
                if (role == "host" && InGame && MpRuns("ramp")) await MpRampHost(Left() - 20); // 0.14: the host walks up the guest's ramp
                if ((role is "a" or "walk") && InGame && MpRuns("combat")) await MpCombat(); // 0.14 (TourCombat.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("buildingui")) await MpBuildingUi(); // 0.15 building windows (TourBuildingUi.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("defense")) await MpDefense(); // 0.14 (TourDefense.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("walls")) await MpWalls(); // 0.31 stone walls, the hero builds lines (TourWalls.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("ways")) await MpWays(); // 0.37 wall walk, stairs, path, levelling (TourWays.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("wall40")) await MpWall40(); // 0.40 over and under a stone gate (TourWall40.cs)
                if (role == "host" && InGame && MpRuns("ways")) await MpWaysHost(Left() - 20); // 0.38: the host climbs the guest's stone stairs (TourWays38.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("syncfix")) await MpSync36(); // 0.36 one event per wall line, far enemies synced 5x/s (TourSync36.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("foodstock")) await MpFoodStock(); // 0.15 (TourFoodStock.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("upgrades")) await MpUpgrades(); // 0.15 (TourUpgrades.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("economy")) await MpEconomy36(); // 0.36 priority, store levels, reserved materials (TourEconomy36.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("workorders")) await MpWorkOrders(); // hut workers, reasons at the spot (TourWorkOrders.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("materials39")) await MpMaterials39(); // 0.39 an archer paid from the backpack, a loaded builder (TourMaterials39.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("buildingwindows")) await MpBuildingWindows(); // 0.31 (TourBuildingWindows.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("stocktabs")) await MpStockTabs(); // 0.32 food caps per item, slot deposits (TourStockTabs.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("industry")) await MpIndustry(); // 0.16 power poles, steam engine (TourIndustry.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("runes")) await MpRunes(); // 0.16 runes (TourRunes.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("intelligence")) await MpIntelligence(); // 0.17 worker intelligence (TourIntelligence.cs); before heroskills, whose progress must stay for the save check
                if ((role is "a" or "walk") && InGame && MpRuns("workerlevels")) await MpWorkerLevels(); // 0.30 worker intelligence levels 0-2 (TourWorkerLevels.cs); before heroskills
                if (role == "a" && InGame && MpRuns("playtesth")) await MpPlaytest36H(); // 0.36 store history, worker ladder, scout raid (TourPlaytest36H.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("ui34")) await MpUi34(); // 0.34 maximum health from "Leben" (TourUi34.cs); before heroskills, whose progress must stay for the save check
                if ((role is "a" or "walk") && InGame && MpRuns("heroskills")) await MpHeroSkills(); // 0.16 hero progression (TourHeroSkills.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("joblogic")) await MpJobLogic(); // 0.15 job logic (TourJobLogic.cs); last: fills the wood store
                if ((role is "a" or "walk") && InGame && MpRuns("events")) await MpWorldEvents(); // 0.17 events and chains (TourWorldEvents.cs)
                if (role == "host" && InGame && MpRuns("events")) await MpEventsHost(Left() - 20); // 0.17: the host answers too late
                if ((role is "a" or "walk") && InGame && MpRuns("iron")) await MpIron(); // 0.34 iron veins, upgrade costs, smelting (TourIron.cs); 0.36: after the village steps, the mines stand at rock walls up to ~130 m away and the hero cannot always walk back
                if ((role is "a" or "walk") && InGame && MpRuns("caves")) await MpCaves(); // 0.16 caves and bosses (TourCaves.cs); after the village steps: the hero ends at a cave entrance
                if ((role is "a" or "walk") && InGame && MpRuns("cavefight40")) await MpCaveFight40(); // 0.40 boss attacks, ability in a cave, meal (TourCaveFight40.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("factions")) await MpFactions(); // 0.17 NPC factions: visit and trade (TourFactions.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("scripts")) await MpScripts(); // 0.18 script mods: the server runs them (TourScripts.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("seasons")) await MpSeasons(); // 0.19 seasons, weather, forecast, lightning (TourSeasons.cs)
                if ((role is "a" or "walk") && InGame && MpRuns("weapons")) await MpWeapons(); // 0.34 gear slots, Waffenwerkbank, bow, troops pay weapons (TourWeapons.cs)
                if (role == "a" && InGame && MpRuns("troopstrike")) await MpTroopStrike(); // 0.33 soldiers' blows land at the swing's hit (TourSoldiers.cs)
                if (role == "a" && InGame && MpRuns("projectiles")) await MpCombat36(); // 0.36 the hero's arrow hurts when it arrives (TourCombat36.cs)
                if (role == "a" && InGame && MpRuns("perks")) await MpResearchPerks(); // 0.34 Wetterkunde, Gedankenlenkung (TourResearchPerks.cs)
                if (role == "a" && InGame && MpRuns("buildings34")) await MpBuildings34(); // 0.34 timed tear-down by the hero (TourBuildings34.cs)
                if (role == "a" && InGame && MpRuns("buildings36")) await MpBuildings36(); // 0.36 wrecked chest repaired, Flechtzaun line, 45° gate (TourBuildings36.cs)
                if (role == "a" && InGame && MpRuns("windows36")) await MpWindows36(); // 0.36 items into a worker, "Rausholen" (TourWindows36.cs)
                if (role == "a" && InGame && MpRuns("ui40")) await MpUi40(); // 0.40 far town centre by a free camera click, look-only, "Rausholen" (TourUi40.cs)
                if (role == "a" && InGame && MpRuns("ui42c")) await MpUi42C(); // 0.42 sawmill reserve, drop on a chest window, right click opens the store (TourUi42C.cs)
                if (role == "a" && InGame && MpRuns("ages44")) await MpAges44(); // 0.44 threat line from the server in the town centre window (TourAges44.cs)
                if (role == "a" && InGame && MpRuns("workerai36")) await MpWorkerAi36(); // 0.36 woodcutter hut area, fleeing worker with its wait reason (TourWorkerAi36.cs)
                if (role == "a" && InGame && MpRuns("academy")) await MpWarAcademy(); // 0.37 Kriegsakademie: military research only there (TourWarAcademy.cs)
                if (role == "walk" && InGame && MpRuns("portals")) await MpPortals(gateOnly: true); // 0.40: the host sees the trips (TourPortalGate40.cs)
                if (role == "a" && InGame && MpRuns("portals")) await MpPortals(); // 0.37 portal trip and fee, Heimportal, workers through, back home (TourPortals.cs)
                if (role == "a" && InGame && MpRuns("portals42")) await MpPortals42(); // 0.42 portal name from the server, preview distances, upgrade raises the range (TourPortals42.cs)
                if (role == "a" && InGame && MpRuns("camview")) await MpCameraView37(); // 0.37 free camera: units around it synced, spying point clamped (TourCamera37.cs)
                if (role == "a" && InGame && MpRuns("widecam")) await MpWideCamera47(); // 0.47 "Vogelschau": guest camera over far own land, foreign land refused (TourWideCamera47.cs)
                if (role == "a" && InGame && MpRuns("sizes37")) await MpSizes37(); // 0.37 the guest sees the bigger buildings (TourSizes37.cs)
                if (role == "a" && InGame && MpRuns("sizes39")) await MpSizes39(); // 0.39 sizes and prices on the guest (TourSizes39.cs)
                if (role == "a" && InGame && MpRuns("piles40")) await MpPiles40(); // 0.40 piles merge on the server, the guest sees one with all items (TourPerf40.cs)
                if (role == "a" && InGame && MpRuns("hut38")) await MpHut38(); // 0.38 clickable Holzfällerhütte, work area radius (TourF38.cs)
                if (role == "a" && InGame && MpRuns("smith38")) await MpSmith38(); // 0.38 the smith fetches, works inside, carries out (TourF38.cs)
                if (role == "a" && InGame && MpRuns("smelt39")) await MpSmelt39(); // 0.39 Schmelze: fuel order, reserve, iron bars (TourSmelt39.cs)
                if (role == "a" && InGame && MpRuns("power46")) await MpPower46(); // 0.46 required power, Kraftwerk (TourPower46.cs)
                if (role == "a" && InGame && MpRuns("brickworks45")) await MpBrickworks45(); // 0.45 Ziegelei, a hammer (TourCrafts45.cs)
                if (role == "a" && InGame && MpRuns("factory46")) await MpFactory46(); // 0.46 Fabrik (TourIndustry46.cs)
                if (role == "a" && InGame && MpRuns("economy40")) await MpEconomy40(); // 0.40 goods of a tear-down, steam engine fuels, collective upgrades (TourEconomy40.cs)
                if (role == "a" && InGame && MpRuns("entrances39")) await MpEntrances39(); // 0.39 turned buildings: archer at the gate, the toolmaker fetches, works inside, carries out (TourEntrances39.cs)
                if (role == "a" && InGame && MpRuns("doors")) await MpDoors(); // towers turn their door on the server, the guest sees it (TourEntrances.cs)
                if (role == "a" && InGame && MpRuns("fisher40")) await MpFishing40(); // 0.40 the fisher's boats at the coast; the hero jumps there and back (TourFishing40.cs)
                if (role == "a" && InGame && MpRuns("biomes")) await MpBiomes(); // saplings in savanna and desert (TourBiomes.cs); the hero jumps there and back
                if (role == "a" && InGame && MpRuns("heromove40")) await MpHeroMove40(); // 0.40 ways, beside the plot, blows on a fleeing wolf, jump off a wall (TourHeroMove40B.cs)
                if (role == "a" && InGame && MpRuns("mine38")) await MpMine38(); // 0.38 the mine body (rock fill up to the wall) blocks workers and the hero (TourMine38.cs)
        if (role == "a" && InGame && MpRuns("interest")) await MpInterest(); // 0.20 interest management (TourInterest.cs); last: the hero jumps far away and back
                if (role == "a" && InGame && MpRuns("farsim")) await MpFarSim(); // 0.30 stage 28: far machines (TourFarSim.cs); the hero jumps far away and back
            }
            if (MpPairRoles.Contains(role) && await MpPartner(dir)) joined = Time.GetTicksMsec(); // 0.49 (MpReady49.cs)
            if (role is "admin" or "user" && InGame) await MpAdmin(role, dir, Left); // 0.19 admin commands (TourAdmin.cs)
            if (role is "dipa" or "dipb" && InGame) await MpDiplomacy(role, dir); // 0.19 player factions and diplomacy (TourDiplomacy.cs)
            if (role is "clana" or "clanb" && InGame) await MpClan(role, dir); // 0.30 clans: members control everything (TourClan.cs)
            if (role is "c43a" or "c43b" && InGame) await MpClan43(role, dir); // 0.43 first-clan start stock, resting clans (TourClan43.cs)
            if (role is "a47a" or "a47b" && InGame) await MpAiVillage47(role, dir); // 0.47 AI villages (TourAiVillage47.cs)
            if (role is "a47r1" or "a47r2" && InGame) await MpAiRelations47(role, dir); // 0.47 AI villages: ally gets help, enemy attacked (TourAiRelations47.cs)
            if (role is "mila" or "milb" && InGame) await MpMilitary(role, dir); // 0.30 military (TourMilitary.cs)
            if (role is "sga" or "sgb" && InGame) await MpSiege(role, dir); // 0.33 Reiter, raids, Rammbock (TourCavalry.cs)
            if (role is "cqa" or "cqb" && InGame) await MpConquest(role, dir); // 0.34 camp and settlement sieges (TourConquest.cs)
            if (role is "twa" or "twb" && InGame) await MpTowns(role, dir); // ruins, raid warning, takeover (TourTowns.cs)
            if (role is "wpa" or "wpb" && InGame) await MpWaypoints(role, dir); // 0.32 map waypoints (TourWaypoints.cs)
            if (role is "mka" or "mkb" && InGame) await MpMarks39(role, dir); // 0.39 demolish tool: marks of the clan, walk to a far building (TourDemolish39.cs)
            if (role is "pga" or "pgb" or "cga" or "cgb" && InGame) await MpPings42(role, dir); // 0.42 signals of the clan, through a cave gate by standing (MpPings42.cs)
            if (role is "k49a" or "k49b" && InGame) await MpBalance49(role, dir); // 0.49 advance beside research, raid and reward of the wonder (MpBalance49.cs)
            if (role is "j9a" or "j9b" && InGame) await MpCaves49(role, dir); // 0.49 each clan finds its own caves (MpCaves49.cs)
            if (role is "k9a" or "k9b" && InGame) await MpCombat49(role, dir); // 0.49 dodge roll, raid banner, fair defeat (MpCombat49.cs)
            if (role is "c4a" or "c4b" && InGame) await MpCombat43(role, dir); // 0.43 combat: clan notices, towers at war, no raid offline (MpCombat43.cs)
            if (role is "h4a" or "h4b" && InGame) await MpHeroAttack44(role, dir); // 0.44 soldiers ordered against a foreign hero (MpHeroAttack44.cs)
            if (role is "l5a" or "l5b" && InGame) await MpLeader45(role, dir); // 0.45 the hero as leader: clan mate sees the order, another clan gets nothing (TourLeader45.cs)
            if (role is "ho5a" or "ho5b" && InGame) await MpHousing45(role, dir); // 0.45 housing (TourHousing45.cs)
            if (role is "w49a" or "w49b" && InGame) await MpWindows49(role, dir); // 0.49 (TourWindows49.cs)
            if (role is "ho6a" or "ho6b" && InGame) await MpHousing46(role, dir); // 0.46 housing (TourHousing46.cs)
            if (role is "r9a" or "r9b" or "r9c" && InGame) await MpRights49(role); // 0.49 guests and members, door, new address, reconnecting (TourNet49.cs)
            if (role is "u9a" or "u9b" && InGame) await MpUnits49(role, dir); // 0.49 order queue and stop of a guest (TourUnits49.cs)
            if (role is "x52a" or "x52b" && InGame) await MpCrossbow52(role, dir); // 0.52 a guest shoots the crossbow (TourCrossbow52.cs)
            if (role is "m6a" or "m6b" && InGame) await MpMilitary46(role, dir); // 0.46 Teslaturm, Kanonenturm, Kampfdrohne (TourMilitary46.cs)
            if (role is "c5a" or "c5b" && InGame) await MpCastle45(role, dir); // 0.45 Katapult, Burg: the second player sees stone and damage (TourCastle45.cs)
            if (role is "w6a" or "w6b" or "w6c" && InGame) await MpWonder46(role, dir); // 0.46 Weltenuhr (TourWonder46.cs)
            if (role is "dr6a" or "dr6b" && InGame) await MpDrones46(role, dir); // 0.46 drones of two clans (TourDrones46.cs)
            if (role is "d6a" or "d6b" && InGame) await MpDrill46(role, dir); // 0.46 Bohrturm (TourDrill46.cs)
            if (role is "o5a" or "o5b" && InGame) await MpOreMap45(role, dir); // 0.45 ore map per clan (TourOreMap45.cs)
            if (role is "hc5a" or "hc5b" && InGame) await MpHandcart45(role, dir); // 0.45 handcarts (TourHandcart45.cs)
            if (role is "sp4a" or "sp4b" && InGame) await MpSpeed44(role, dir); // 0.44 game speed: 1× with a guest (TourSpeed44.cs)
            if (role is "eva" or "evb" && InGame) await MpClanEvents(role, dir); // 0.33 world events per clan (TourEvents33.cs)
            if (role is "sta" or "stb" or "stc" && InGame) await MpShipTrade52(role, dir); // 0.52 trading ships (MpShipTrade52.cs)
            if (role is "sha" or "shb" or "shc" && InGame) await MpShips40(role, dir); // 0.40 ships (MpShips40.cs)
            if (role is "mma" or "mmb" && InGame) await MpMinimap(role, dir); // 0.33 minimap and waypoint list (TourMinimap.cs)
            if (role == "pw" && InGame) await MpJoin42(); // 0.42 guest line preview, typing, clan colour (TourJoin42.cs)
            if (role == "guard" && InGame) await MpGuard43(_args.Get("join")); // 0.43 server hardening (TourGuard43.cs)
            // Leave once the steps are done (Anna stays long enough for Ben's rejoin checks, the host until
            // its guest has left); --mp-time is the upper limit. 0.13: also in the full run (the steps take long).
            bool otherSeen = false;
            await MpHold(); // 0.49: Anna stays until the script has the answers that need her (MpReady49.cs)
            while (InGame && Left() > 1.5)
            {
                double up = (Time.GetTicksMsec() - joined) / 1000.0;
                otherSeen |= dir.Players.Count >= 2;
                if (role == "a" && (up > 150 || up > 30 && _args.Has("mp-hold"))) break; // 0.49: MpHold has waited already
                if (role == "walk" && up > 30) break;
                if (role is "admin" or "user") break; // 0.19: done after MpAdmin
                if (role is "dipa" or "dipb" && _dipDone) break; // 0.19
                if (role is "clana" or "clanb" && _clanDone) break; // 0.30
                if (role is "c43a" or "c43b" && _clan43Done) break; // 0.43
                if (role is "a47a" or "a47b" && _ai47Done) break; // 0.47
                if (role is "a47r1" or "a47r2" && _ai47RelDone) break; // 0.47
                if (role is "mila" or "milb" && _milDone) break; // 0.30 military
                if (role is "sga" or "sgb" && _siegeDone) break; // 0.33 military
                if (role is "cqa" or "cqb" && _conquestDone) break; // 0.34 conquest
                if (role is "twa" or "twb" && _townsDone) break;
                if (role is "wpa" or "wpb" && _wpDone) break; // 0.32 waypoints
                if (role is "mka" or "mkb" && _marksDone && (role == "mkb" || dir.Players.Count < 2 || up > 400)) break; // 0.39: the host waits for its guest
                if (role is "pga" or "pgb" or "cga" or "cgb" && _pings42Done && (role is "pgb" or "cgb" || dir.Players.Count < 2 || up > 300)) break; // 0.42: the host waits for its guest
                if (role is "j9a" or "j9b" && _caves49Done) break; // 0.49
                if (role is "k9a" or "k9b" && _combat49Done) break; // 0.49
                if (role is "k49a" or "k49b" && _balance49Done) break; // 0.49
                if (role is "c4a" or "c4b" && _combat43Done) break; // 0.43 (MpCombat43.cs)
                if (role is "h4a" or "h4b" && _heroAttack44Done) break; // 0.44 (MpHeroAttack44.cs)
                if (role is "l5a" or "l5b" && _leader45Done) break; // 0.45 (TourLeader45.cs)
                if (role is "ho5a" or "ho5b" && _housing45Done) break; // 0.45 (TourHousing45.cs)
                if (role is "w49a" or "w49b" && _windows49Done) break; // 0.49 (TourWindows49.cs)
                if (role is "ho6a" or "ho6b" && _housing46Done) break; // 0.46 (TourHousing46.cs)
                if (_rights49Done) break; // 0.49 (TourNet49.cs)
                if (role is "u9a" or "u9b" && _units49Done) break; // 0.49 (TourUnits49.cs)
                if (role is "x52a" or "x52b" && _crossbow52Done) break; // 0.52 (TourCrossbow52.cs)
                if (role is "m6a" or "m6b" && _military46Done) break; // 0.46 (TourMilitary46.cs)
                if (role is "c5a" or "c5b" && _castle45Done) break; // 0.45 (TourCastle45.cs)
                if (role is "w6a" or "w6b" or "w6c" && _wonder46Done) break; // 0.46 (TourWonder46.cs)
                if (role is "dr6a" or "dr6b" && _drones46Done) break; // 0.46 (TourDrones46.cs)
                if (role is "d6a" or "d6b" && _drill46Done) break; // 0.46 (TourDrill46.cs)
                if (role is "o5a" or "o5b" && _oreMap45Done) break; // 0.45 (TourOreMap45.cs)
                if (role is "hc5a" or "hc5b" && _handcart45Done) break; // 0.45 (TourHandcart45.cs; the host waited for its guest to leave)
                if (role is "sp4a" or "sp4b" && _speed44Done) break; // 0.44 (TourSpeed44.cs; the host waited for its guest to leave)
                if (role is "eva" or "evb" && _clanEventsDone) break; // 0.33 clan events
                if (role is "sta" or "stb" or "stc" && _shipTradeDone) break; // 0.52 trading ships
                if (role is "sha" or "shb" or "shc" && _shipsDone) break; // 0.40 ships
                if (role is "mma" or "mmb" && _mmDone) break; // 0.33 minimap
                if ((role == "pw" && _join42Done) || role == "pwb") break; // 0.42 (TourJoin42.cs)
                if (role == "guard" && _guard43Done) break; // 0.43 (TourGuard43.cs)
                if (role == "host" && otherSeen && dir.Players.Count < 2 && up > 30) break;
                await Wait(0.25);
            }
            if (InGame) FinalReport(dir);
            else GD.Print($"[mp] connection lost before the end of the test ({_lostReason ?? "left"})");
            await Wait(0.3);
        }
        catch (Exception e)
        {
            if (!InGame && _lostReason != null) GD.Print($"[mp] connection lost before the end of the test ({_lostReason})"); // not the null it left behind
            else GD.PushError($"[mp] failed: {e}");
            exitCode = 1;
        }
        _mpDone = true;
        if (InGame) MpLogGround35(); // 0.35: ground checksum again (a later joiner sees the edits made since)
        GD.Print("[mp] leaving");
        SaveNow(quiet: true);
        StopNetwork();
        await Frames(3);
        GetTree().Quit(exitCode);
    }

    async Task SampleLoop(IPlayerDirectory dir)
    {
        while (!_mpDone && InGame)
        {
            var p = _world.Player;
            long t = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            long tk = TestTick; // 0.37: the server's simulation tick this process last saw (mp_test pairs the samples by it)
            GD.Print(Inv($"[mp] self t={t} tick={tk} x={p.WorldX:0.00} z={p.WorldZ:0.00}"));
            foreach (var r in SeenRemotes(dir))
                GD.Print(Inv($"[mp] seen t={t} tick={tk} id={r.Info.NetId} x={r.State.X:0.00} z={r.State.Z:0.00} n={r.Updates} name={r.Info.Name}"));
            foreach (var r in SeenRemotes(dir).Where(r => r.State.Level != 0)) // levels (stage 11)
                GD.Print(Inv($"[mp] seen-level t={t} id={r.Info.NetId} level={r.State.Level} y={r.State.Elevation:0.00} figure-y={_world.Remotes?.Get(r.Info.NetId)?.Elevation ?? float.NaN:0.00} name={r.Info.Name}"));
            foreach (var f in Figures(dir))
                GD.Print(Inv($"[mp] figure t={t} tick={tk} id={f.Info.NetId} x={f.X:0.00} z={f.Z:0.00} visible={f.Visible} name={f.Info.Name}"));
            LogSeenLamps(); // stage 24
            LogSeenGenerators(); // 0.32 (TourGenerator.cs)
            LogSeenPylons(); // 0.33 (TourPylon.cs)
            LogSeenIron(); // 0.34 (TourIron.cs)
            await Wait(0.25);
        }
    }

    IEnumerable<(PlayerInfo Info, MoveState State, int Updates, double Moved)> SeenRemotes(IPlayerDirectory dir)
    {
        foreach (var info in dir.Players)
        {
            if (info.NetId == dir.LocalNetId) continue;
            if (_net == NetMode.Client && _client != null && _client.TryGetRemote(info.NetId, out var s, out int n, out double moved))
                yield return (info, s, n, moved);
            else if (_net == NetMode.Host && _hostSeen.TryGetValue(info.NetId, out var h))
                yield return (info, h.State, h.Updates, h.Moved);
        }
    }

    /// <summary>The other players' figures as drawn in this game (WorldView.Remotes).</summary>
    IEnumerable<(PlayerInfo Info, double X, double Z, bool Visible)> Figures(IPlayerDirectory dir)
    {
        var remotes = _world?.Remotes;
        if (remotes == null) yield break;
        foreach (var info in dir.Players)
        {
            if (info.NetId == dir.LocalNetId) continue;
            var figure = remotes.Get(info.NetId);
            if (figure == null || !remotes.TryGetPosition(info.NetId, out double x, out double z)) continue;
            yield return (info, x, z, figure.Visible);
        }
    }

    void FinalReport(IPlayerDirectory dir)
    {
        var p = _world.Player;
        GD.Print(Inv($"[mp] final self x={p.WorldX:0.00} z={p.WorldZ:0.00} inv={InventoryText(_session.Inventory.ToData())}"));
        GD.Print(Inv($"[mp] final vitals food={_session.Vitals.Food:0.00} water={_session.Vitals.Water:0.00} health={_session.Vitals.Health:0.00}"));
        GD.Print(ClockLine(_session.Clock, _session.Changes.Now));
        foreach (var r in SeenRemotes(dir))
            GD.Print(Inv($"[mp] final seen id={r.Info.NetId} x={r.State.X:0.00} z={r.State.Z:0.00} n={r.Updates} moved={r.Moved:0.0} name={r.Info.Name}"));
        foreach (var f in Figures(dir))
            GD.Print(Inv($"[mp] final figure id={f.Info.NetId} x={f.X:0.00} z={f.Z:0.00} visible={f.Visible} name={f.Info.Name} figures={_world.Remotes.Count}"));
        GD.Print($"[mp] final players={dir.Players.Count} piles={_session.Piles.All.Count} nodes={_session.Changes.Count} corrections={_client?.Corrections ?? 0} ping={dir.PingMs(dir.LocalNetId)}");
    }

    /// <summary>Click-to-move by (dx, dz), turned towards dry land if needed.</summary>
    async Task WalkBy(double dx, double dz, double timeout)
    {
        if (!InGame) return;
        var p = _world.Player;
        var gen = _world.Generator;
        double len = Math.Sqrt(dx * dx + dz * dz), a0 = Math.Atan2(dz, dx);
        double tx = p.WorldX + dx, tz = p.WorldZ + dz;
        for (int i = 0; i < 8; i++)
        {
            double a = a0 + i * Math.PI / 4;
            double x = p.WorldX + Math.Cos(a) * len, z = p.WorldZ + Math.Sin(a) * len;
            if (gen.InBounds(x, z) && gen.Height(x, z) > 0.5f)
            {
                tx = x;
                tz = z;
                break;
            }
        }
        p.SetMoveTarget(tx, tz);
        await WaitFor(() => !InGame || !p.HasTarget, timeout);
        if (InGame && p.HasTarget) p.ClearTarget();
    }

    /// <summary>A jump of 120 m must be corrected by the server.</summary>
    async Task TeleportTest()
    {
        var p = _world.Player;
        double x0 = p.WorldX, z0 = p.WorldZ;
        int c0 = _client?.Corrections ?? 0;
        _world.TeleportPlayer(x0 + 120, z0);
        bool corrected = await WaitFor(() => !InGame || (_client?.Corrections ?? 0) > c0, 4);
        await Wait(0.5);
        if (!InGame) return;
        GD.Print(Inv($"[mp] teleport test: corrected={corrected && (_client?.Corrections ?? 0) > c0}, back {Dist(p.WorldX, p.WorldZ, x0, z0):0.00} m from the start"));
    }

    async Task MpGather()
    {
        var p = _world.Player;
        var tree = FindNode(p.WorldX, p.WorldZ, n => n.IsTree && !_session.Changes.IsDepleted(n.Id), 60);
        if (tree == null)
        {
            GD.Print("[mp] gather: no tree within 60 m");
            return;
        }
        GD.Print(Inv($"[mp] gather target {tree.Id} at ({tree.X:0.0}, {tree.Z:0.0}), {Dist(p.WorldX, p.WorldZ, tree.X, tree.Z):0.0} m away"));
        int strikes0 = p.StrikeCount;
        bool started = p.StartGathering(tree);
        await WaitFor(() => !InGame || !p.IsGathering || _session.Changes.IsDepleted(tree.Id), 25);
        if (!InGame) return;
        if (p.IsGathering) p.StopGathering();
        await Wait(0.5);
        GD.Print($"[mp] gather done: started={started} strikes={p.StrikeCount - strikes0} depleted={_session.Changes.IsDepleted(tree.Id)} inv={InventoryText(_session.Inventory.ToData())}");
    }

    async Task MpDrop()
    {
        var inv = _session.Inventory;
        int slot = -1;
        for (int i = inv.SlotCount - 1; i >= 0 && slot < 0; i--)
            if (!inv[i].IsEmpty && ItemDatabase.Get(inv[i].Item)?.IsTool != true) slot = i;
        for (int i = inv.SlotCount - 1; i >= 0 && slot < 0; i--)
            if (!inv[i].IsEmpty) slot = i;
        if (slot < 0)
        {
            GD.Print("[mp] drop: inventory empty");
            return;
        }
        var stack = inv[slot];
        int piles0 = _session.Piles.All.Count;
        DropSlot(slot);
        bool appeared = await WaitFor(() => !InGame || _session.Piles.All.Count > piles0, 3);
        if (!InGame) return;
        GD.Print($"[mp] drop slot {slot} ({stack.Count} {stack.Item}): pile appeared={appeared && _session.Piles.All.Count > piles0}, piles {piles0} -> {_session.Piles.All.Count}");
    }

    async Task MpPickup(double seconds)
    {
        bool any = await WaitFor(() => !InGame || _session.Piles.All.Count > 0, Math.Max(1, seconds));
        if (!InGame) return;
        if (!any)
        {
            GD.Print("[mp] pickup: no pile appeared");
            return;
        }
        var p = _world.Player;
        var pile = _session.Piles.All.OrderBy(pl => Dist(pl.X, pl.Z, p.WorldX, p.WorldZ)).First();
        GD.Print(Inv($"[mp] pickup target #{pile.Id} at ({pile.X:0.0}, {pile.Z:0.0}), {Dist(pile.X, pile.Z, p.WorldX, p.WorldZ):0.0} m away"));
        bool started = p.StartPickup(pile);
        bool gone = await WaitFor(() => !InGame || _session.Piles.Get(pile.Id) == null, 25);
        if (!InGame) return;
        GD.Print($"[mp] pickup done: started={started} gone={gone && _session.Piles.Get(pile.Id) == null} inv={InventoryText(_session.Inventory.ToData())}");
    }

    // ---------------------------------------------------------------- automated test tour

    /// <summary>
    /// Feature steps of the tour in their order, with the keys of --tour-only. New features add their step here.
    /// Later steps may rely on earlier ones (e.g. jobs on village); a focused run lists those keys too.
    /// </summary>
    List<(string Key, Func<string, Task> Step)> TourSteps() => new()
    {
        ("crafting", TourCrafting), ("vitals", TourVitals), ("building", TourBuilding), ("stations", TourStations),
        ("mods", TourMods), ("daynight", TourDayNight), ("levels", TourLevels), ("machines", TourMachines),
        ("power", TourPower), ("foundation", TourFoundation), ("jump", TourJump), ("uiscale", TourUiScale),
        ("path", TourPath), ("workers", TourWorkers), ("village", TourVillage), ("ux", TourUx), ("tech", TourTech),
        ("jobs", TourJobs), ("food", TourFood), ("forestry", TourForestry), ("fieldcare", TourFieldCare), ("manygnomes", TourManyGnomes),
        ("biomes", TourBiomes), // every biome: look, plants, ice, hints (TourBiomes.cs)
        ("map", TourMap), // 0.13 (TourMap.cs)
        ("construction", TourConstruction), // 0.13 (TourConstruction.cs)
        ("tools", TourTools), // 0.13 tool durability, worker inventory (TourTools.cs)
        ("mine", TourMine), // 0.13 (TourMine.cs)
        ("towncentre", TourTownCentre), // 0.13 (TourTownCentre.cs)
        ("cursor", TourCursor), // 0.13 game cursors (TourCursor.cs)
        ("clicks", TourClicks), // the mouse scheme: left looks, right commands (TourClicks.cs)
        ("orders", TourOrders), // 0.13 far placement, ordered workers, target lines, hero work (TourOrders.cs)
        ("terrain", TourTerrain), // 0.13: terraced mountains, flat lowland
        ("terrain35", TourTerrain35), // 0.35: levels and cliffs, mine snapping into a cliff, new ground for a world of another generator version (TourTerrain35.cs)
        ("buildhint", TourBuildHint), // 0.13: placement hint at the mouse, "Mehr ▾" resource list (TourBuildHint.cs)
        ("net49", TourNet49), // 0.49 host dialog, server list, players, clan window, chat, connection messages (TourNet49.cs)
        ("menus", TourMenus), // 0.13: world list and server list in the main menu (TourMenus.cs)
        ("animals", TourAnimals), // 0.14 animal husbandry (TourAnimals.cs)
        ("ramp", TourRamp), // 0.14: digging a ramp up a cliff band (TourRamp.cs)
        ("combat49", TourCombat49), // 0.49 fighting back, dodge roll, raid banner, fair defeat (TourCombat49.cs)
        ("caveraid53", TourCaveRaid53), // 0.53 soldiers clear a cave: window with the chance, fight, chest to the town centre (TourCaveRaid53.cs)
        ("caves49", TourCaves49), // 0.49 finding caves, themes, the hand in first person, ability keys (TourCaves49.cs)
        ("combat", TourCombat), // 0.14 enemies and combat (TourCombat.cs)
        ("strike", TourStrike), // 0.32 combat timing: enemy blows land when the swing hits (TourStrike.cs)
        ("defense", TourDefense), // 0.14 walls, gates, towers (TourDefense.cs)
        ("walls", TourWalls), // 0.31 wall joints, stone defence, the hero builds wall lines (TourWalls.cs)
        ("wall40", TourWall40), // 0.40 one stone wall: walking over corner, gate and tower, menu (TourWall40.cs)
        ("ways", TourWays), // 0.37 "Wege und Ebenen": wall walk with stairs, paths, levelling, stone ramp preview (TourWays.cs)
        ("zfight", TourZFight), // 0.40 no flickering surfaces: every building model, wall joint and mine scanned and filmed (TourZFight40.cs)
        ("hut38", TourHut38), // 0.38 clickable Holzfällerhütte with a door, work area radius, picks over every building body, save/load (TourF38.cs)
        ("smith38", TourSmith38), // 0.38 the smith works inside the Waffenschmiede and carries weapons out (TourF38.cs)
        ("smelt39", TourSmelt39), // 0.39 Schmelze and Köhlerei: fuel order, wood reserve, production, save/load (TourSmelt39.cs)
        ("entrances39", TourEntrances39), // 0.39 units use the entrance side of turned buildings, gate of the Schießstand (TourEntrances39.cs)
        ("toolmaker39", TourToolmaker39), // 0.39 the toolmaker works inside, on demand (TourEntrances39.cs)
        ("sapling38", TourSapling38), // 0.38 saplings only on even ground (TourF38.cs)
        ("techtree", TourResearchTree), ("research44", TourResearch44), // 0.15 research buildings, costs from the hero, storage fix (TourResearch.cs)
        ("foodstock", TourFoodStock), // 0.15 food as items, worker hunger (TourFoodStock.cs)
        ("toolmaking", TourToolmaking), // 0.15 workers make their own tools, Werkzeugmacher, rake (TourToolmaking.cs)
        ("controls", TourControls), // 0.15: orders in the hero mode, orange far placement, compass, age banner (TourControls.cs)
        ("upgrades", TourUpgrades), // 0.15 building upgrades, sawmill, entrances, mine and storehouse models (TourUpgrades.cs)
        ("buildingui", TourBuildingUi), // 0.15 building windows, player/village buildings, mill recipe (TourBuildingUi.cs)
        ("buildings34", TourBuildings34), // 0.34 hero only on the field, inside work, sleeping, timed tear-down, upgrade bar, drinking (TourBuildings34.cs)
        ("workerai36", TourWorkerAi36), // 0.36 worker AI: woodcutter hut, wait reasons, felling bags, fleeing, hero auto-build (TourWorkerAi36.cs)
        ("profiler", TourProfiler), // 0.15 performance overlays F2+F / F2+T (TourProfiler.cs)
        ("joblogic", TourJobLogic), // 0.15 demand-driven gathering, store-blocked workers, stockpile caps (TourJobLogic.cs)
        ("industry", TourIndustry), // 0.16 power poles with a fixed range, steam engine, powered industry (TourIndustry.cs)
        ("heropath40", TourHeroPath40), // 0.40 ways of the hero: long ones, from beside walls, gates, closed rings (TourHeroMove40.cs)
        ("herostand40", TourHeroStand40), // 0.40 the hero stands beside what he builds (TourHeroMove40.cs)
        ("chase40", TourChase40), // 0.40 blows on an enemy that runs away (TourHeroMove40.cs)
        ("walljump40", TourWallJump40), // 0.40 jumping off wall walks and platforms (TourHeroMove40.cs)
        ("caveclick40", TourCaveClick40), // 0.40 cave mouths are hovered and clicked like buildings (TourHeroMove40B.cs)
        ("caves", TourCaves), // 0.16 caves and bosses (TourCaves.cs)
        ("runes", TourRunes), // 0.16 attributes, modifier pipeline, runes, character window (TourRunes.cs)
        ("heroskills", TourHeroSkills), // 0.16 experience, skill trees, equipment, abilities (TourHeroSkills.cs)
        ("grounding", TourGrounding), // 0.16 contact shadows, moon shadows, SSAO under buildings (TourGrounding.cs)
        ("factions", TourFactions), // 0.17 NPC factions and settlements: visit, trade, S3 tick, raid (TourFactions.cs)
        ("events", TourWorldEvents), // 0.17 events and chains (TourWorldEvents.cs)
        ("wiki", TourWiki), // 0.42 help wiki: "?" and F1, search, a link, back, the "?" over a building window, event texts (TourWiki.cs)
        ("intelligence", TourIntelligence), // 0.17 worker intelligence levels 3-4: rules, squads, rule alarm (TourIntelligence.cs)
        ("workerlevels", TourWorkerLevels), // 0.30 worker intelligence levels 0-2: start level, ladder, held workers (TourWorkerLevels.cs)
        ("transport", TourTransport), // carriers: full output notice, "Träger schicken", number of carriers (TourTransport.cs)
        ("workers43", TourWorkers43), // 0.43 Handwerk priority, carrier places by the researched load, no-way block (TourWorkers43.cs)
        ("handcart45", TourHandcart45), // 0.45 handcarts of the carriers (TourHandcart45.cs)
        ("power46", TourPower46), // 0.46 required power, Kraftwerk, tab "Strom" (TourPower46.cs)
        ("brickworks45", TourBrickworks45), ("weaving45", TourWeaving45), ("shoptools45", TourShopTools45), // 0.45 Ziegelei, Weberei, hammers (TourCrafts45.cs)
        ("industry46", TourIndustry46), // 0.46 Mechanikwerkstatt, Hochofen, Fabrik (TourIndustry46.cs)
        ("speed44", TourSpeed44), ("paths44", TourPaths44), ("night44", TourNight44), // 0.44 game speed, paths in the path search, Feierabend (TourSpeed44.cs)
        ("playtest36h", TourPlaytest36H), // 0.36 playtest H: research costs, scout raid, harvest, event signals, store history (TourPlaytest36H.cs)
        ("modmanager", TourModManager), // 0.18 mod manager, dependencies, data check, mods per world (TourModManager.cs)
        ("assetpacks", TourAssetPacks), // 0.18 asset packs: icon, sound and glb model from a mod (TourAssetPacks.cs)
        ("scripts", TourScripts), // 0.18 script mods: example dawn script, endless loop switched off (TourScripts.cs)
        ("scaling", TourScaling), // 0.19 100 000² world: far corner, floating origin, paths, map, save size, load test smoke (TourScaling.cs)
        ("backups", TourBackups), // 0.19 chat commands, backups, restore, damaged saves (TourAdmin.cs)
        ("seasons", TourSeasons), // 0.19 four seasons, snow, crop growth, forecast, lightning (TourSeasons.cs)
        ("audio49", TourAudio49), // 0.49 pieces with silence, fanfare, bundled loops, pause, boats, drones, steps, voices (TourAudio49.cs)
        ("audio", TourAudio), // 0.19 situation audio: buses and sliders, positional sounds, loops, ambience, music states (TourAudio.cs)
        ("diplomacy", TourDiplomacy), // 0.19 player factions: window, alliance, trade, ownership, PvP off (TourDiplomacy.cs)
        ("clan", TourClan), // 0.30 clans: invitation prompt, join with travel, members control like the leader, ranks, leave (TourClan.cs)
        ("farsim", TourFarSim), // 0.30 stage 28: a far furnace runs coarsely and is reconstructed when the hero comes (TourFarSim.cs)
        ("military", TourMilitary), // 0.30 troops: Kaserne, Schießstand, selection, commands, fights (TourMilitary.cs)
        ("herowindow", TourHeroWindow), // 0.31 hero window: fixed size, click selects, hover only highlights (TourHeroWindow.cs)
        ("chatcmds", TourChatCommands), // 0.31 chat: completion, /help pages, rich clickable lines (TourChat.cs)
        ("cavemouth", TourCaveMouth), // 0.31 cave mouths in the cliff, path free (TourPlaytest31.cs)
        ("world42", TourWorld42), // 0.42 wolf tail fixed to the body without shaking, mine tunnel floor at the yard's ground (TourWorld42.cs)
        ("cavefp", TourCaveFirstPerson), // 0.31/0.34 caves: always first person, no map, compass without target, cave minimap (TourCaves34.cs)
        ("texts43", TourTexts43), // 0.43 key texts: loading tips, wiki, troop texts follow the bindings ({key:…}), Umschalt (TourTexts43.cs)
        ("crossbow52", TourCrossbow52), // 0.52 the hero's crossbow: tooltip, shots, spanning, first person (TourCrossbow52.cs)
        ("units49", TourUnits49), // 0.49 unit panel, order queue, stop, box, groups, names (TourUnits49.cs)
        ("ages44", TourAges44), // 0.44 threat line in the town centre window (TourAges44.cs)
        ("ages45", TourAges45), // 0.45 seven ages in the research window and the build menu, worlds of older versions (TourAges45.cs)
        ("popcap45", TourPopCap45), // 0.45 population limit per age (TourPopCap45.cs)
        ("housing45", TourHousing45), // 0.45 house levels, Langhaus, Steinhaus, needs, house bonus (TourHousing45.cs)
        ("delivery49", TourDelivery49), // 0.49 F2 option, bug report, credits, quiet update check, warning before an update, offline (TourDelivery49.cs)
        ("controls49", TourControls49), // 0.49 camera jump, own ability keys, help in a cave, UI size, window, background, graphics, map colours, defaults (TourControls49.cs)
        ("windows49", TourWindows49), // 0.49 inventory only where needed, order and folding, chest buttons, provisions, questions (TourWindows49.cs)
        ("map49", TourMap49), // 0.49 names without overlaps, grouped layers, ore legend and share (TourWindows49.cs)
        ("housing46", TourHousing46), // 0.46 Mietshaus, Wohnblock, electricity as a need, reach of the way to bed (TourHousing46.cs)
        ("leader45", TourLeader45), // 0.45 the hero as leader: aura ring, Sammeln, Angriff, Halten (TourLeader45.cs)
        ("military46", TourMilitary46), // 0.46 Kanonenturm, Teslaturm, Kampfdrohne (TourMilitary46.cs)
        ("wonder46", TourWonder46), // 0.46 Weltenuhr: sections, window, celebration, loss (TourWonder46.cs)
        ("castle45", TourCastle45), // 0.45 Burg, Ritter, Armbrustschützen, Katapult (TourCastle45.cs)
        ("drones46", TourDrones46), // 0.46 Drohnenhafen: power, carrying, building, landing, levels, 200 drones (TourDrones46.cs)
        ("drill46", TourDrill46), // 0.46 Bohrturm: preview, drilling, looks per level, used up deposit (TourDrill46.cs)
        ("ai47", TourAiVillage47), // 0.47 AI villages: world option, takeover, building by commands, clan window (TourAiVillage47.cs)
        ("ai47rel", TourAiRelations47), // 0.47 AI villages: relation, gift, trade, alliance, help (TourAiRelations47.cs)
        ("oremap45", TourOreMap45), // 0.45 ore map: gold only after exploring (TourOreMap45.cs)
        ("caves45", TourCaves45), // 0.45 cave levels by distance: mouth, map, entry text, stronger monsters (TourCaves45.cs)
        ("pings42", TourPings42), // 0.42 signals: key Q, wheel, markers, edge arrows, map, minimap, chat, 8 s, spam, clan only (TourPings42.cs)
        ("warn44", TourWarn44), ("digits44", TourDigits44), // 0.44 warning column: line, history, jump; number keys in three situations (TourWarn44.cs)
        ("cavegate42", TourCaveGate42), // 0.42 into and out of a cave by standing in the mouth or exit; the mouse in first person after an event (TourPings42.cs)
        ("caves38", TourCaves38), // 0.38 real caves: ceiling, uneven walls, flat floor, decoration, walk to the boss without sticking (TourCaves38.cs)
        ("cavefight40", TourCaveFight40), // 0.40 cave water without sun, aiming at the whole troll, abilities, telegraphs, steps, meal buff (TourCaveFight40.cs)
        ("stormramp", TourStormRamp), // 0.31 gradual weather, storms come slowly (TourPlaytest31.cs)
        ("welldrink", TourWellDrink), // 0.31 drinking at the well (TourPlaytest31.cs)
        ("perf", TourPerf), // 0.31 profiler drill-down, hero sub-sections, render statistics at near/mid/far zoom (TourPerf.cs)
        ("buildingwindows", TourBuildingWindows), // 0.31 building windows, watchtower window, stock categories, tooltips, HUD column (TourBuildingWindows.cs)
        ("waypoints", TourWaypoints), // 0.32 map waypoints: marker post, window, map, compass, sharing, chat (TourWaypoints.cs)
        ("rainview", TourRainView), // 0.32 rain/snow in front of the camera, far trees follow the season, well plate (TourRainView.cs)
        ("stocktabs", TourStockTabs), // 0.32 caps per food item, Shift/Ctrl+click deposits, snapping amount steps, town centre tabs (TourStockTabs.cs)
        ("generator", TourGenerator), // 0.32 Holzgenerator: 10 kW, fuel lit at once, burn bar, on/off, upgrade (TourGenerator.cs)
        ("pylon", TourPylon), // 0.33 Hochspannungsmast: 20 m between poles, 8 m to buildings (TourPylon.cs)
        ("hudlists", TourHudLists), // 0.33 grouped "Mehr" list, profiler on screen below a tall event card, town centre tab saved (TourHudLists.cs)
        ("clanevents", TourClanEvents), // 0.33 world events per clan (TourEvents33.cs)
        ("foresterbags", TourForesterBags), // 0.33 worker levels 0-1: the forester fetches saplings from felling bags (TourEvents33.cs)
        ("minimap", TourMinimap), // 0.33 corner minimap: terrain, hero, buildings, enemies, waypoints, turn, zoom, click, N, cave (TourMinimap.cs)
        ("wplist", TourWaypointList), // 0.33 waypoint list (L, /waypoint, map), Ziel, saved switch, pennant colour (TourMinimap.cs)
        ("soldiers", TourSoldiers), // 0.33 soldier looks per kind and rank, crowd labels, blows land at the swing's hit (TourSoldiers.cs)
        ("cavalry", TourCavalry), // 0.33 Stall, locked Reiter, research unlock, charge (TourCavalry.cs)
        ("academy", TourWarAcademy), // 0.37 Kriegsakademie: build menu, research tree, Kaserne only trains, old jobs move (TourWarAcademy.cs)
        ("siege", TourSiege), // 0.33 Rammbock against a clan at war, warband ram at the own palisade (TourCavalry.cs)
        ("raids", TourRaids), // 0.33 a bandit camp's raid brings a Kriegstrupp (TourCavalry.cs)
        ("perks", TourResearchPerks), // 0.34 Wetterkunde (forecast), Gedankenlenkung (no reach limit) (TourResearchPerks.cs)
        ("conquest", TourConquest), // 0.34 ram and Krieger destroy a bandit camp, a settlement at war surrenders (TourConquest.cs)
        ("ruins", TourRuins), // destroyed buildings: fire, ruin, rebuild, clear (TourTowns.cs)
        ("towns", TourTowns), // faction towns: hamlet, walled town, guards, takeover (TourTowns.cs)
        ("ui34", TourUi34), // 0.34 UI and comfort: hover lines, tab "Spieler", free camera, sprint toggle, mouse sensitivity, Leben max (TourUi34.cs)
        ("deco", TourDeco), // 0.34 build menu "Deko": ten deco objects, low-poly models (TourDeco.cs)
        ("iron", TourIron), // 0.34 iron veins at mines, Eisen map layer, smelting iron bars, iron in level-3 upgrades (TourIron.cs)
        ("mine36", TourMine36), // 0.36 mines only with their back against a rock wall, set ~2 m into it (TourMine36.cs)
        ("weapons", TourWeapons), // 0.34 weapon and tool slots, Waffenwerkbank, bow and arrows, Waffenschmiede, troops pay weapons, cave hotbar (TourWeapons.cs)
        ("troopcontrol", TourTroopControl), // 0.34 stances, hold, patrol points, rally flag, archers in towers (TourTroopControl.cs)
        ("buildings36", TourBuildings36), // 0.36 gates at 45°, diagonal wall preview, buildings below 20 % repair first, Flechtzaun (TourBuildings36.cs)
        ("windows36", TourWindows36), // 0.36 inventory+hero window on E, items to workers, "," villagers, "Rausholen", work area in the window (TourWindows36.cs)
        ("combat36", TourCombat36), // 0.36 arrows hurt on arrival, walls block archers, safe respawn, spear thrust and reach, rams out of walls (TourCombat36.cs)
        ("display36", TourDisplay36), // 0.36 display feedback: tables in colour, real research totals, progress bars, missing material, Nahrung pro Stück, idle counter, key bar with F2, health rate, sapling pull bar (TourDisplay36.cs)
        ("lang49", TourLang49), // 0.49 switching the language, the menus in English at two window sizes (TourLang49.cs)
        ("balance49", TourBalance49), // 0.49 advance beside research, greenhouse, raid and reward of the wonder (TourBalance49.cs)
        ("start49", TourStart49), // 0.49 task list and "Zeig mir", job board lock, key lines, pause help and look, menu village, new world form, loading screen (TourStart49.cs)
        ("onboard44", TourOnboard44), // 0.44 task list ticks and folds, build menu tip once, key bar by situation and off after 30 sim minutes (TourOnboard44.cs)
        ("economy36", TourEconomy36), // 0.36 building priority, switched-off saplings, store levels, reserved upgrade materials, handling time, craft ingredients (TourEconomy36.cs)
        ("portals", TourPortals), // 0.37 portals: build menu, window, trip and fee, Heimportal, workers sent through, no portal near settlements, bandits attack (TourPortals.cs)
        ("portalgate", TourPortalGate40), // 0.40 portals 6×3: walking in, warm-up with beams, arrival in front, cancel, day and night (TourPortalGate40.cs)
        ("portals42", TourPortals42), // 0.42 portals: names (window, lists, map), distances while placing, upgrade raises the range (TourPortals42.cs)
        ("camview", TourCameraView37), // 0.37 free camera far from the hero: units there run exactly, move smoothly, no jump on the switch (TourCamera37.cs)
        ("widecam", TourWideCamera47), // 0.47 "Vogelschau": the free camera over the clan's land, loading there, foreign land refused (TourWideCamera47.cs)
        ("sizes37", TourSizes37), // 0.37 building sizes: models on their footprints, 4×4 house close up (TourSizes37.cs)
        ("sizes39", TourSizes39), // 0.39 Kriegsakademie 6×6, Holzfällerhütte 4×4: models, tab Produktion (TourSizes39.cs)
        ("dialogs38", TourDialogs38), // 0.38 long dialogs scroll, their button stays on screen: notice, error, damaged save, update (TourDialogs38.cs)
        ("invplace38", TourInventoryPlace38), // 0.38 the inventory stands at the same place for every menu that opens it (TourDialogs38.cs)
        ("materials39", TourMaterials39), // 0.39 payments from store + backpack, builders with full hands (TourMaterials39.cs)
        ("workorders", TourWorkOrders), // orders by hand: hut workers, reasons, fence order, steady windows (TourWorkOrders.cs)
        ("build49", TourBuild49), // 0.49 building: sites at once, obstacles named, lines, undo, pipette, slim row (TourBuild49.cs)
        ("looks52", TourLooks52), // 0.52.1 every level and every age of the town centre has a look of its own (TourLooks52.cs)
        ("fence52", TourFence52), // 0.52.1 the hero builds a fence from one side, without running round it (TourFence52.cs)
        ("demolish39", TourDemolish39), // 0.39 demolish tool: Entf, the hero walks to far buildings, marked trees and rocks, workers clear them (TourDemolish39.cs)
        ("economy40", TourEconomy40), // 0.40 goods of a tear-down, steam engine fuels, mine focus, tab "Ausbauten" (TourEconomy40.cs)
        ("harbour40", TourHarbour40), // 0.40 harbour, piers, boarding, helm, ship panel (TourHarbour40.cs)
        ("fisher40", TourFishing40), // 0.40 the fisher's boats: preview, jetty, trip, window, levels, Rausholen, demolition (TourFishing40.cs)
        ("shiptrade52", TourShipTrade52), // 0.52 trading ships: window, trip, ship panel, map (TourShipTrade52.cs)
        ("ships40", TourShips40), // 0.40 boats, harbour, piers, voyages (TourShips40.cs)
        ("mine38", TourMine38), // 0.38 mine exterior set into the wall, solid rock fill, gap check, workers still mine (TourMine38.cs)
        ("loading39", TourLoading39), // 0.39 loading screen at once, steps off the main thread, double click, Esc, cancel, new world (TourLoading39.cs)
        ("save49", TourSave49), // 0.49 failed and partial saves ask before the world is left, another place, damaged worlds stay in the list (TourSave49.cs)
        ("models49", TourModels49), // 0.49 building models made ahead and copied look like the plain ones (TourModels49.cs)
        ("leaks49", TourLeaks49), // 0.49 entering and leaving a world five times: nodes, objects, memory, worlds held by event handlers (TourLeaks49.cs)
        ("routes", TourRoutes), // long ways: hero and worker over a ford to the other bank, then over a pier (TourRoutes.cs)
        ("maptypes", TourMapTypes), // map types: dialog with live preview, worlds of every type, option Landbrücken, raid over the sea (TourMapTypes.cs)
        ("perf40", TourPerf40), // 0.40 remembered preview checks, a wall line of 24 over several frames, piles drawn in chunks and merged (TourPerf40.cs)
        ("city47", TourCity47), // 0.47 detail levels of a big town: far gnomes up to 400 m, building parts, graphics presets, no allocations (TourCity47.cs)
        ("crash39", TourCrash39), // 0.39 report and dialog after a crash; a running second instance is none (TourCrash39.cs)
        ("linux42", TourLinux42), // 0.42 display driver option, crash dialog offers X11 after a Wayland crash, steady UI factor (TourLinux42.cs)
        ("optics49", TourOptics49), // 0.49 look of the world: lights at night, dusk, outlines, meadow, figures, torches, puddles, snow, swimming, ice (TourOptics49.cs)
        ("hudlayout49", TourHudLayout49), // 0.49: no part of the HUD overlaps another at three window sizes and two scales (TourHudLayout49.cs)
        ("panels", TourPanels), // inventory, build menu and selection side by side, banners, prices, gear sounds, neighbouring work areas (TourPanels.cs)
        ("shadows", TourShadows), // still camera, running clock: shadows travel without flicker (TourShadows.cs)
        ("facing", TourFacing), // workers look at what they build (TourFacing.cs)
        ("towerdoor", TourTowerDoor), ("smithy", TourSmithy), // tower doors, the low Waffenschmiede (TourEntrances.cs)
        ("ui40", TourUi40), // 0.40 free camera clicks, far windows look-only, "Rausholen", menu order and tags, arrows (TourUi40.cs)
        ("buildmenu44", TourBuildMenu44), // 0.44 build menu groups with a drop-down of the variants, next age greyed (TourBuildMenu44.cs)
        ("ui42c", TourUi42C), // 0.42 far click walks, right click opens the store, drop on windows, sawmill reserve, Shift+click (TourUi42C.cs)
        ("view42", TourView42), // 0.42 map cache and right click orders, shadow zoom, signpost label, tower ladder, bow shot, walking home (TourView42.cs)
        ("typing42", TourTyping42), // 0.42 typing into a text field does not move the hero (TourJoin42.cs)
    };

    HashSet<string> _tourOnly;
    HashSet<string> TourOnly() => _tourOnly ??= KeyList(_args.Get("tour-only"));
    HashSet<string> _mpOnly;
    /// <summary>True when the multiplayer test runs this feature step (--mp-only empty = all).</summary>
    bool MpRuns(string key)
    {
        bool runs = (_mpOnly ??= KeyList(_args.Get("mp-only"))).Count == 0 || _mpOnly.Contains(key);
        if (runs) HangMark("mp " + key); // 0.44: the hang watch names the step (MainHangWatch44.cs)
        return runs;
    }
    static HashSet<string> KeyList(string text) =>
        new((text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(k => k.ToLowerInvariant()));

    async Task RunAutomation(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            GD.Print($"[auto] screenshots -> {dir}");
            StartTourHealth(); // 0.33: "[auto] tour health" summary at the end (TourHealth.cs)
            ulong t0 = Time.GetTicksMsec();
            await WaitUntil(() => _world.Terrain.IsSettled, 40);
            GD.Print($"[auto] menu world settled after {(Time.GetTicksMsec() - t0) / 1000.0:0.00} s ({_world.Terrain.NodeCount} tiles)");
            await Wait(1.5);
            await Shot(dir, "01_hauptmenue");

            _menu.Visible = false;
            _newWorld.Open(SuggestName());
            _newWorld.Fill("Testwelt", "4242", 1);
            await Wait(0.3);
            await Shot(dir, "02_neue_welt");

            _newWorld.Submit();
            await Frames(3);
            await Shot(dir, "03_ladebildschirm");
            await WaitUntil(() => _state == State.Playing, 60);
            await Wait(1.5);
            var p = _world.Player;
            var rig = _world.Rig;
            GD.Print($"[auto] player at ({p.WorldX:0.0}, {p.WorldZ:0.0}), feet {p.Elevation:0.00}, surface {p.GroundAt(p.WorldX, p.WorldZ):0.00}, swimming {p.Swimming}");
            await Shot(dir, "04_spiel");
            // 0.34: the pseudo key "intro" (tools/test_parallel.ps1) runs the walk/gather intro and the save/load end of the full tour
            // around the listed steps.
            if (TourOnly().Count > 0 && !TourOnly().Contains("intro"))
            {
                // Focused run (--tour-only): only the steps a change touched; the full tour runs before a release.
                foreach (var (key, step) in TourSteps())
                    if (TourOnly().Contains(key)) await RunTourStep(key, step, dir); // the same start for every step (TourReset49.cs)
                await PrepareTourStep(null, dir);
                TourHealthStep("end");
                PrintTourHealth();
                GD.Print("[auto] done");
                GetTree().Quit();
                return;
            }

            TourHealthStep("intro");
            // Close-up, the figure turned towards the camera (it keeps its facing while idle).
            p.Facing = Mathf.Wrap(rig.Yaw + Mathf.Pi, -Mathf.Pi, Mathf.Pi);
            rig.ZoomTo(8f, 35f);
            await Wait(2.0);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            await Shot(dir, "05_figur_nah");

            // WASD: walk away from the camera.
            rig.ZoomTo(14f, 45f);
            await Wait(1.0);
            double x0 = p.WorldX, z0 = p.WorldZ;
            Input.ActionPress("move_forward");
            await Wait(0.7);
            await Shot(dir, "06_figur_laeuft");
            await Wait(1.3);
            float walkSpeed = p.GroundSpeed;
            Input.ActionRelease("move_forward");
            await Wait(0.6);
            GD.Print($"[auto] walk 2.0 s: {Dist(x0, z0, p.WorldX, p.WorldZ):0.0} m, speed {walkSpeed:0.0} m/s, now {p.GroundSpeed:0.0} m/s");

            x0 = p.WorldX;
            z0 = p.WorldZ;
            Input.ActionPress("move_forward");
            Input.ActionPress("move_sprint");
            await Wait(0.9);
            await Shot(dir, "07_figur_rennt");
            await Wait(0.6);
            float runSpeed = p.GroundSpeed;
            Input.ActionRelease("move_sprint");
            Input.ActionRelease("move_forward");
            await Wait(0.6);
            GD.Print($"[auto] run 1.5 s: {Dist(x0, z0, p.WorldX, p.WorldZ):0.0} m, speed {runSpeed:0.0} m/s");

            // Click to move: a real right click on bare ground 12 m from the figure, to the right if nothing stands there.
            rig.ZoomTo(22f, 52f);
            await Wait(1.2);
            double tx = 0, tz = 0;
            Vector2 screen = default;
            foreach (double turn in new[] { 0, 0.3, -0.3, 0.6, -0.6, 3.1, 2.8, -2.8, 2.5, -2.5 })
            {
                (tx, tz) = (p.WorldX + Math.Cos(rig.Yaw + turn) * 12.0, p.WorldZ - Math.Sin(rig.Yaw + turn) * 12.0);
                screen = rig.Camera.UnprojectPosition(new Vector3((float)(tx - _world.OriginX), Mathf.Max(p.GroundAt(tx, tz), 0f), (float)(tz - _world.OriginZ)));
                if (!UnitView.HeroTarget(p, screen)) break;
            }
            Click(screen, MouseButton.Left);
            await Frames(1);
            GD.Print($"[auto] left click on bare ground: walking {p.HasTarget} (expected False)");
            Click(screen, MouseButton.Right);
            await Frames(1);
            GD.Print($"[auto] click at ({screen.X:0}, {screen.Y:0}): target ({p.TargetX:0.00}, {p.TargetZ:0.00}), intended ({tx:0.00}, {tz:0.00}), picked {Dist(p.TargetX, p.TargetZ, tx, tz):0.00} m off, active {p.HasTarget}");
            await Wait(0.8);
            await Shot(dir, "08_zielklick");
            await WaitUntil(() => !p.HasTarget, 10);
            GD.Print($"[auto] click-move ended {Dist(p.WorldX, p.WorldZ, tx, tz):0.00} m from the target");

            rig.ZoomTo(250f, 40f);
            await Wait(1.5);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            await Wait(0.5);
            GD.Print($"[auto] wide: feet {p.Elevation:0.00}, surface {p.GroundAt(p.WorldX, p.WorldZ):0.00}");
            await Shot(dir, "09_weit");

            // Floating origin: start just before the rebase line and walk across it to a world-space target.
            rig.ZoomTo(30f, 50f);
            long ox = _world.OriginX, oz = _world.OriginZ;
            var land = FindPlace(h => h > 3f && h < 40f, near: (_world.OriginX + 370.0, (double)_world.OriginZ));
            if (land is { } l)
            {
                _world.TeleportPlayer(l.X, l.Z);
                double gx = p.WorldX + 40.0, gz = p.WorldZ;
                p.SetMoveTarget(gx, gz);
                await WaitUntil(() => !p.HasTarget, 15);
                GD.Print($"[auto] floating origin ({ox}, {oz}) -> ({_world.OriginX}, {_world.OriginZ}); walked to {Dist(p.WorldX, p.WorldZ, gx, gz):0.00} m from target, local ({p.Position.X:0.0}, {p.Position.Z:0.0})");
            }

            await VisitAsync(dir, "10_kueste", h => h > -0.4f && h < 0.5f, 26f, 48f);
            await VisitAsync(dir, "11_gebirge", h => h > 105f, 60f, 42f);
            await SlopeTest();
            await ForestTest(dir);
            await SwimTest(dir);
            var gathered = await GatherTest(dir);
            await DebugWindowTest(dir);
            foreach (var (key, step) in TourSteps()) // all feature steps in order (TourSteps); with "intro" in --tour-only the listed ones
                if (TourOnly().Count == 0 || TourOnly().Contains(key)) await RunTourStep(key, step, dir);
            await PrepareTourStep(null, dir);
            TourHealthStep("outro");

            Pause();
            await Wait(0.3);
            await Shot(dir, "22_pause");
            _pause.Visible = false;
            _options.Open();
            _options.ShowSection(0);
            await Wait(0.3);
            await Shot(dir, "22a0_optionen_audio");
            _options.ShowSection(1);
            await Wait(0.3);
            await Shot(dir, "22a_optionen_grafik");
            _options.ShowSection(2);
            await Wait(0.3);
            await Shot(dir, "22a1_optionen_spiel"); // 0.11: "Wegpunkte anzeigen"
            _options.ShowSection(3);
            await Wait(0.3);
            await Shot(dir, "22b_optionen_tasten");
            foreach (var (query, shot) in new[] { ("E", "22b1_suche_taste_e"), ("V", "22b2_suche_taste_v"), ("Kamera", "22b3_suche_kamera"), ("inv", null) })
            {
                var (info, visible) = _options.SearchKeys(query);
                GD.Print($"[auto] key search '{query}': {info} | rows: {string.Join(", ", visible)}");
                if (shot == null) continue;
                await Wait(0.2);
                await Shot(dir, shot);
            }
            _options.SearchKeys("");
            _options.Close();
            await Wait(0.2);
            GD.Print($"[auto] options closed: pause menu back {_pause.Visible}, state {_state}");
            var before = _world.CaptureState();
            int pilesBefore = _session.Piles.All.Count;
            SaveNow();
            EnterMenu();
            await Wait(0.5);
            _menu.Visible = false;
            _update.Open();
            await Wait(6.0);
            await Shot(dir, "22c_updates");
            _update.HandleCancel();
            await Wait(0.2);
            _menu.ShowSinglePlayer(); // 0.13: the world list of the Einzelspieler page
            await Wait(0.3);
            await Shot(dir, "23_welt_laden");

            _loadWorld.LoadSelected();
            await WaitUntil(() => _state == State.Playing, 60);
            await Wait(1.0);
            var after = _world.CaptureState();
            GD.Print($"[auto] save/load player ({before.PlayerX:0.00}, {before.PlayerZ:0.00}) -> ({after.PlayerX:0.00}, {after.PlayerZ:0.00}), facing {before.Facing:0.00} -> {after.Facing:0.00}, distance {before.Distance:0} -> {after.Distance:0}");
            GD.Print($"[auto] save/load inventory same: {InventoryText(before.Inventory) == InventoryText(after.Inventory)} ({InventoryText(after.Inventory)})");
            GD.Print($"[auto] save/load piles {pilesBefore} -> {_session.Piles.All.Count}, changed nodes {_session.Changes.Count}");
            foreach (var id in gathered)
                GD.Print($"[auto] save/load {id}: depleted {_session.Changes.IsDepleted(id)}");
            await Shot(dir, "24_geladen");
            TourHealthStep("end");
            PrintTourHealth();
            GD.Print("[auto] done");
            GetTree().Quit();
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] failed: {e}");
            GetTree().Quit(1);
        }
    }

    /// <summary>
    /// Gathering and inventory: fells a tree by a real click (click mode), mines a rock by holding
    /// the button (direct mode), shows the inventory, overflows into an item pile, picks it up
    /// again and drops a stack. Returns the used-up node ids for the save/load check.
    /// </summary>
    async Task<List<ResourceId>> GatherTest(string dir)
    {
        var used = new List<ResourceId>();
        var p = _world.Player;
        var rig = _world.Rig;
        var inv = _session.Inventory;
        GD.Print($"[auto] gather: start inventory {InventoryText(inv.ToData())}");

        // A forest with a broadleaf tree: some consist of conifers only.
        var place = FindPlace(h => h > 2f && h < 12f, biome: "Wald", where: (x, z) => FindNode(x, z, n => n.IsTree && !n.Tree.Conifer) != null);
        if (place is not { } f)
        {
            GD.Print("[auto] gather: no forest with a broadleaf tree found ok=False");
            return used;
        }

        // 1) Tree: click on its crown in click mode; the figure walks there and fells it.
        var tree = FindNode(f.X, f.Z, n => n.IsTree && !n.Tree.Conifer);
        if (tree == null)
        {
            GD.Print("[auto] gather: no broadleaf tree found ok=False");
            return used;
        }
        _world.TeleportPlayer(tree.X - 4.5, tree.Z);
        rig.RotateTo(0f);
        rig.ZoomTo(15f, 52f);
        rig.SnapToTarget();
        await Wait(1.0);
        await WaitUntil(() => _world.Terrain.IsSettled, 20);
        var counts0 = ItemCounts(inv);
        var crown = new Vector3((float)(tree.X - _world.OriginX), tree.Ground + 3.8f * tree.Scale * tree.Tree.Stretch, (float)(tree.Z - _world.OriginZ));
        Vector2 screen = rig.Camera.UnprojectPosition(crown);
        var picked = p.PickNode(screen);
        p.AimOverride = screen;
        await Wait(0.4);
        GD.Print($"[auto] gather: hover {p.HoverNode?.Id.ToString() ?? "-"}: '{p.HoverTitle}' – '{p.HoverDetail}'");
        await Shot(dir, "15a_baum_hover");
        Click(screen, MouseButton.Right);
        await Frames(2);
        p.AimOverride = null;
        GD.Print($"[auto] gather: clicked crown of {tree.Id} ({tree.Def.Name}, scale {tree.Scale:0.00}, {tree.MaxUnits} units): picked {picked?.Id.ToString() ?? "nothing"}, gathering {p.IsGathering}, target {p.GatherTarget?.Id.ToString() ?? "-"}");
        await Wait(0.12);
        await Shot(dir, "15b_baum_ziel");
        await Wait(2.1);
        await Shot(dir, "15_baum_faellen");
        await WaitUntil(() => !p.IsGathering, 30);
        await Wait(0.45);
        await Shot(dir, "16_baum_faellt");
        GD.Print($"[auto] gather: tree depleted {_session.Changes.IsDepleted(tree.Id)}, strikes {p.StrikeCount}, gained {Gained(counts0, ItemCounts(inv))}, distance {Dist(p.WorldX, p.WorldZ, tree.X, tree.Z):0.00} m");
        GD.Print($"[auto] gather: tree felled by a click ok={picked is { IsTree: true } && _session.Changes.IsDepleted(picked.Id)}");
        if (_session.Changes.IsDepleted(tree.Id)) used.Add(tree.Id);
        await Wait(2.5);
        rig.ZoomTo(9f, 48f);
        await Wait(1.0);
        await Shot(dir, "17_baumstumpf");

        // 2) Rock: a right click from a few metres away walks there and mines it;
        //    a WASD key stops it after two hits, a second click finishes it.
        var rock = FindNode(p.WorldX, p.WorldZ, n => !n.IsTree && n.Scale > 0.9f && n.Scale < 1.8f, 160);
        if (rock != null)
        {
            double stand = PlayerCharacter.Radius + rock.ReachRadius + 3.0;
            _world.TeleportPlayer(rock.X - stand, rock.Z);
            rig.ZoomTo(12f, 50f);
            rig.SnapToTarget();
            await Wait(1.0);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            counts0 = ItemCounts(inv);
            var top = new Vector3((float)(rock.X - _world.OriginX), rock.Ground + rock.Scale * 0.3f, (float)(rock.Z - _world.OriginZ));
            p.AimOverride = rig.Camera.UnprojectPosition(top);
            await Wait(0.3);
            int strikes0 = p.StrikeCount;
            Click(p.AimOverride.Value, MouseButton.Right);
            await Frames(2);
            GD.Print($"[auto] gather: rock {rock.Id} clicked from {Dist(p.WorldX, p.WorldZ, rock.X, rock.Z):0.00} m: gathering {p.IsGathering}, target {p.GatherTarget?.Id.ToString() ?? "-"}");
            await WaitUntil(() => p.StrikeCount - strikes0 >= 1, 10);
            await Wait(0.3);
            await Shot(dir, "18_fels_abbauen");
            await WaitUntil(() => p.StrikeCount - strikes0 >= 2, 10);
            await Wait(0.2);
            Input.ActionPress("move_back");
            await Frames(2);
            Input.ActionRelease("move_back");
            await Frames(3);
            double left = _world.Resources.UnitsLeft(rock);
            GD.Print($"[auto] gather: rock {rock.Id} scale {rock.Scale:0.00}: {p.StrikeCount - strikes0} hits, units {left:0.0}/{rock.MaxUnits}, still working after WASD {p.IsGathering}, gained {Gained(counts0, ItemCounts(inv))}");

            await Wait(0.3);
            p.AimOverride = rig.Camera.UnprojectPosition(top);
            await Wait(0.2);
            Click(p.AimOverride.Value, MouseButton.Right);
            await Frames(2);
            await WaitUntil(() => !p.IsGathering, 40);
            await Wait(0.3);
            GD.Print($"[auto] gather: rock depleted {_session.Changes.IsDepleted(rock.Id)}, gained {Gained(counts0, ItemCounts(inv))}, clearance now {p.ObstacleClearance():0.00} m");
            if (_session.Changes.IsDepleted(rock.Id)) used.Add(rock.Id);
            await Wait(0.6);
            await Shot(dir, "19_fels_weg");
            p.AimOverride = null;
        }
        else GD.PushWarning("[auto] gather: no rock found");

        // 3) Inventory window.
        _hud.Inventory.Open(inv);
        await Wait(0.4);
        await Shot(dir, "20_inventar");
        _hud.Inventory.Close();

        // 4) Full inventory: the drops of the next tree land on a pile; freeing space picks it up.
        var snapshot = inv.ToData();
        foreach (var id in new[] { "item.wood", "item.sticks", "item.resin", "item.sapling_broadleaf", "item.sapling_conifer", "item.flint" })
            inv.Add(id, inv.SpaceFor(id));
        for (int guard = 0; guard < inv.SlotCount && !inv.IsFull; guard++) inv.Add("item.stone", ItemDatabase.StackSizeOf("item.stone"));
        foreach (var id in new[] { "item.wood", "item.sticks", "item.resin", "item.sapling_broadleaf", "item.sapling_conifer", "item.flint", "item.stone" })
            inv.Add(id, inv.SpaceFor(id));
        var second = FindNode(p.WorldX, p.WorldZ, n => n.IsTree && !n.Tree.Conifer && n.Id != tree.Id);
        if (second != null)
        {
            int pilesBefore = _session.Piles.All.Count;
            _world.TeleportPlayer(second.X - 2.0, second.Z);
            rig.ZoomTo(11f, 50f);
            rig.SnapToTarget();
            await Wait(0.8);
            p.StartGathering(second);
            await WaitUntil(() => !p.IsGathering, 30);
            if (_session.Changes.IsDepleted(second.Id)) used.Add(second.Id);
            await Wait(1.8);
            var pile = _session.Piles.Near(p.WorldX, p.WorldZ, 3).FirstOrDefault();
            GD.Print($"[auto] gather: full inventory, piles {pilesBefore} -> {_session.Piles.All.Count}, pile next to the player: {PileText(pile)}");
            await Shot(dir, "21_haufen");

            if (pile != null)
            {
                // Step away, free the space, then click the pile: the figure walks back and picks it up.
                _world.TeleportPlayer(pile.X - 6.0, pile.Z + 1.0);
                rig.SnapToTarget();
                inv.LoadData(snapshot);
                var restored = ItemCounts(inv);
                await Wait(0.6);
                p.AimOverride = PileScreen(pile);
                await Wait(0.3);
                GD.Print($"[auto] gather: pile hover {(p.HoverPile == pile)}: '{p.HoverTitle}' – '{p.HoverDetail}', still lying {_session.Piles.Get(pile.Id) != null}");
                await Shot(dir, "21a_haufen_hover");
                Click(p.AimOverride.Value, MouseButton.Right);
                await Frames(2);
                p.AimOverride = null;
                GD.Print($"[auto] gather: pile clicked: pickup target {(p.PickupTarget == pile)}, walking {p.HasTarget}");
                await Wait(0.15);
                await Shot(dir, "21b_haufen_ziel");
                await WaitUntil(() => _session.Piles.Get(pile.Id) == null, 10);
                GD.Print($"[auto] gather: pile click pickup: picked up {Gained(restored, ItemCounts(inv))}, piles now {_session.Piles.All.Count}, pile gone {_session.Piles.Get(pile.Id) == null}, {Dist(p.WorldX, p.WorldZ, pile.X, pile.Z):0.00} m from it");
            }
            else inv.LoadData(snapshot);
        }

        // 5) Drag a stack out of the window: it lands in front of the figure and is not picked up
        //    again by itself – but a click on it picks it up.
        int slot = Enumerable.Range(0, inv.SlotCount).FirstOrDefault(i => !inv[i].IsEmpty && inv[i].Item == "item.wood", -1);
        if (slot >= 0)
        {
            var stack = inv[slot];
            int piles0 = _session.Piles.All.Count;
            DropSlot(slot);
            await Wait(0.8);
            int woodAfterDrop = inv.Count("item.wood");
            GD.Print($"[auto] gather: dropped {stack.Count} {stack.Item}: piles {piles0} -> {_session.Piles.All.Count}, wood in inventory {woodAfterDrop}");
            var dropped = _session.Piles.Near(p.WorldX, p.WorldZ, 3).FirstOrDefault();
            if (dropped != null)
            {
                Click(PileScreen(dropped), MouseButton.Right);
                await WaitUntil(() => _session.Piles.Get(dropped.Id) == null, 6);
                GD.Print($"[auto] gather: dropped pile clicked: gone {_session.Piles.Get(dropped.Id) == null}, wood {woodAfterDrop} -> {inv.Count("item.wood")}");
            }
        }
        return used;
    }

    ResourceNode FindNode(double x, double z, Func<ResourceNode, bool> test, double maxRadius = 120)
    {
        for (double r = 12; r <= maxRadius; r *= 2)
        {
            var best = _world.Resources.Near(x, z, r).Where(test).OrderBy(n => Dist(n.X, n.Z, x, z)).FirstOrDefault();
            if (best != null) return best;
        }
        return null;
    }

    static Dictionary<string, int> ItemCounts(Inventory inv)
    {
        var counts = new Dictionary<string, int>();
        for (int i = 0; i < inv.SlotCount; i++)
        {
            var s = inv[i];
            if (s.IsEmpty) continue;
            counts[s.Item] = counts.GetValueOrDefault(s.Item) + s.Count;
        }
        return counts;
    }

    static string Gained(Dictionary<string, int> before, Dictionary<string, int> after)
    {
        var parts = after.Select(kv => (kv.Key, Diff: kv.Value - before.GetValueOrDefault(kv.Key))).Where(d => d.Diff != 0)
            .Select(d => $"{d.Diff:+0;-0} {ItemDatabase.NameOf(d.Key)}");
        string text = string.Join(", ", parts);
        return text.Length == 0 ? "nothing" : text;
    }

    static string InventoryText(List<SlotData> data) => data == null
        ? "(none)"
        : string.Join(" ", data.Where(s => s.Count > 0).OrderBy(s => s.Slot).Select(s => $"{s.Slot}:{s.Item.Replace("item.", "")}×{s.Count}"));

    static string PileText(ItemPile pile) => pile == null
        ? "none"
        : $"#{pile.Id} " + string.Join(", ", pile.Items.Select(s => $"{ItemDatabase.Amount(s.Item, s.Count)}"));

    /// <summary>Walks into a tree trunk: the figure must stop at the trunk. Then shows the x-ray silhouette behind the crown.</summary>
    async Task ForestTest(string dir)
    {
        var p = _world.Player;
        var rig = _world.Rig;
        var place = FindPlace(h => h > 2f && h < 12f, biome: "Wald", where: (x, z) => FindNode(x, z, n => n.IsTree && !n.Tree.Conifer, 40) != null);
        if (place is not { } f)
        {
            GD.PushWarning("[auto] forest: no place found");
            return;
        }
        var w = new float[WorldGenerator.MaterialCount];
        TreeSpot tree = default;
        bool found = false;
        long cx = (long)Math.Floor(f.X / DecorRules.TreeGrid), cz = (long)Math.Floor(f.Z / DecorRules.TreeGrid);
        for (int r = 0; r < 12 && !found; r++)
        for (long gz = cz - r; gz <= cz + r && !found; gz++)
        for (long gx = cx - r; gx <= cx + r && !found; gx++)
            found = DecorRules.TryTree(_world.Generator, gx, gz, out tree) && !tree.Conifer;
        if (!found)
        {
            GD.PushWarning("[auto] forest: no broadleaf tree found");
            return;
        }

        _world.TeleportPlayer(tree.X - 3.0, tree.Z);
        rig.RotateTo(0f);
        rig.ZoomTo(14f, 50f);
        rig.SnapToTarget();
        await Frames(2);
        double startX = p.WorldX;
        Input.ActionPress("move_right"); // camera yaw 0: right is +X, straight at the trunk
        await Wait(1.6);
        Input.ActionRelease("move_right");
        await Wait(0.3);
        double centre = Dist(p.WorldX, p.WorldZ, tree.X, tree.Z);
        GD.Print($"[auto] tree collision: started {tree.X - startX:0.00} m before the trunk, now {centre:0.00} m from its centre (trunk {tree.TrunkRadius:0.00} m + figure {PlayerCharacter.Radius:0.00} m), clearance {p.ObstacleClearance() - PlayerCharacter.Radius:0.00} m");
        await WaitUntil(() => _world.Terrain.IsSettled, 20);
        await Shot(dir, "12_wald_baum");

        // Camera on the far side of the tree: the crown hides the figure, the silhouette shows it.
        rig.RotateTo(Mathf.Pi / 2f);
        rig.ZoomTo(20f, 62f);
        await Wait(1.8);
        await Shot(dir, "13_hinter_baum");
    }

    /// <summary>Walks at a slope steeper than <see cref="PlayerCharacter.MaxGrade"/>: the figure must not climb it.</summary>
    async Task SlopeTest()
    {
        var p = _world.Player;
        var gen = _world.Generator;
        double cx = p.WorldX, cz = p.WorldZ;
        for (double r = 0; r < 3000; r += 4)
        {
            int samples = Math.Max(1, (int)(Math.PI * 2 * r / 4));
            for (int i = 0; i < samples; i++)
            {
                double a = i * Math.PI * 2 / samples;
                double x = cx + Math.Cos(a) * r, z = cz + Math.Sin(a) * r;
                // Steep over 3 m, not just one cell, so the way around is not trivially short.
                float h = gen.Height(x, z);
                float gx = (gen.Height(x + 1.5, z) - gen.Height(x - 1.5, z)) / 3f;
                float gz = (gen.Height(x, z + 1.5) - gen.Height(x, z - 1.5)) / 3f;
                float grade = Mathf.Sqrt(gx * gx + gz * gz);
                if (h < 2f || grade < 1.5f) continue;

                double ux = gx / grade, uz = gz / grade; // uphill
                _world.TeleportPlayer(x - ux * 5.0, z - uz * 5.0);
                await Frames(2);
                float h0 = p.Elevation;
                double tx = x + ux * 5.0, tz = z + uz * 5.0;
                p.SetMoveTarget(tx, tz);
                await WaitUntil(() => !p.HasTarget, 8);
                GD.Print($"[auto] slope {grade:0.00} (limit {PlayerCharacter.MaxGrade:0.00}) at ({x:0}, {z:0}): climbed {p.Elevation - h0:0.0} m of {gen.Height(tx, tz) - h0:0.0} m, stopped {Dist(p.WorldX, p.WorldZ, tx, tz):0.0} m from the target above");
                return;
            }
        }
        GD.PushWarning("[auto] slope: no steep place found");
    }

    async Task SwimTest(string dir)
    {
        var p = _world.Player;
        var place = FindPlace(h => h > -3.5f && h < -2.2f);
        if (place is not { } s)
        {
            GD.PushWarning("[auto] swim: no water found");
            return;
        }
        _world.TeleportPlayer(s.X, s.Z);
        _world.Rig.ZoomTo(14f, 50f);
        await Wait(1.5);
        await WaitUntil(() => _world.Terrain.IsSettled, 20);
        double x0 = p.WorldX, z0 = p.WorldZ;
        Input.ActionPress("move_forward");
        await Wait(0.9);
        await Shot(dir, "14_schwimmen");
        float speed = p.GroundSpeed;
        Input.ActionRelease("move_forward");
        GD.Print($"[auto] swim at ({s.X:0}, {s.Z:0}), ground {p.GroundAt(p.WorldX, p.WorldZ):0.00}: swimming {p.Swimming}, feet {p.Elevation:0.00}, speed {speed:0.0} m/s, moved {Dist(x0, z0, p.WorldX, p.WorldZ):0.0} m");
        await Wait(0.5);
    }

    /// <summary>Teleports the player to the nearest point matching a height test and takes a screenshot.</summary>
    async Task VisitAsync(string dir, string name, Func<float, bool> heightTest, float distance, float pitch, string biome = null)
    {
        var place = FindPlace(heightTest, biome);
        if (place is not { } v)
        {
            GD.PushWarning($"[auto] {name}: no matching place found");
            return;
        }
        _world.TeleportPlayer(v.X, v.Z);
        _world.Rig.ZoomTo(distance, pitch);
        await Frames(2);
        await Wait(1.5);
        await WaitUntil(() => _world.Terrain.IsSettled, 20);
        await Wait(0.5);
        var gen = _world.Generator;
        GD.Print($"[auto] {name} at ({v.X:0}, {v.Z:0}), h={gen.Height(v.X, v.Z):0.0}, {gen.BiomeName(v.X, v.Z)}, swimming {_world.Player.Swimming}");
        await Shot(dir, name);
    }

    /// <summary>Spiral search around the player (or <paramref name="near"/>) for a point matching a height test.</summary>
    (double X, double Z)? FindPlace(Func<float, bool> heightTest, string biome = null, (double X, double Z)? near = null, Func<double, double, bool> where = null)
    {
        var gen = _world.Generator;
        var (cx, cz) = near ?? (_world.Player.WorldX, _world.Player.WorldZ);
        for (double r = 0; r < 12000; r += 32)
        {
            int samples = Math.Max(1, (int)(Math.PI * 2 * r / 32));
            for (int i = 0; i < samples; i++)
            {
                double a = i * Math.PI * 2 / samples;
                double x = cx + Math.Cos(a) * r, z = cz + Math.Sin(a) * r;
                if (!gen.InBounds(x, z) || !heightTest(gen.Height(x, z))) continue;
                if (biome != null && gen.BiomeName(x, z) != biome) continue;
                if (where != null && !where(x, z)) continue;
                return (x, z);
            }
        }
        return null;
    }

    void Click(Vector2 position, MouseButton button = MouseButton.Left)
    {
        var vp = GetViewport();
        position = UiScale.ToWindow(position); // pushed input is in window pixels; callers use UI units (0.10)
        vp.PushInput(new InputEventMouseButton { ButtonIndex = button, Pressed = true, Position = position, GlobalPosition = position });
        vp.PushInput(new InputEventMouseButton { ButtonIndex = button, Pressed = false, Position = position, GlobalPosition = position });
    }

    /// <summary>Screen position of an item pile's bundle (what a player would click).</summary>
    Vector2 PileScreen(ItemPile pile)
    {
        float ground = Mathf.Max(_world.Player.GroundAt(pile.X, pile.Z), 0f);
        return _world.Rig.Camera.UnprojectPosition(new Vector3((float)(pile.X - _world.OriginX), ground + 0.3f, (float)(pile.Z - _world.OriginZ)));
    }

    static double Dist(double ax, double az, double bx, double bz) => Math.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));

#endif

    async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

#if !GW_PLAYER
    async Task Shot(string dir, string name)
    {
        await Frames(2);
        var img = GetViewport().GetTexture().GetImage();
        img.SavePng(Path.Combine(dir, name + ".png"));
        ReportGerman49(name); // 0.49: with --lang=en --lang-report=FILE (TourLang49.cs)
        ulong draws = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame);
        GD.Print($"[auto] {name}: {Engine.GetFramesPerSecond():0} FPS, {draws} draw calls, {_world.Terrain.ReadyCount}/{_world.Terrain.DesiredCount} tiles");
    }
#endif
}
