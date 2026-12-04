using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.UI;
using ModularSandbox.World;

namespace ModularSandbox;

/// <summary>
/// Root of the game: environment, UI and the flow main menu → create/load → loading screen → play.
/// Command line (after "--"): --saves=DIR uses another save folder, --shots=DIR runs an automated
/// tour that stores screenshots and quits (used for testing).
/// </summary>
public partial class Main : Node
{
    enum State { Menu, Loading, Playing, Paused }

    const int DemoSeed = 777;
    const double AutosaveSeconds = 300;

    State _state;
    WorldView _world;
    WorldSession _session;
    SaveInfo _save;
    double _unsavedPlay;
    double _autosave;
    double _loadingTime;
    CmdArgs _args;

    MainMenu _menu;
    NewWorldDialog _newWorld;
    LoadWorldDialog _loadWorld;
    LoadingScreen _loading;
    Hud _hud;
    PauseMenu _pause;
    OptionsMenu _options;
    UpdateDialog _update;
    DirectionalLight3D _sun;
    double _autosaveInterval = AutosaveSeconds;

    public override void _Ready()
    {
        _args = new CmdArgs(OS.GetCmdlineUserArgs());
        SaveSystem.Init(_args.Get("saves"));
        GameSettings.Load(_args.Get("settings"));
        InputSetup.Register();
        GameData.LoadAll();
        AddChild(new AudioManager { Name = "Audio" });
        BuildEnvironment();
        BuildUi();
        GameSettings.Changed += ApplySettings;
        GameSettings.Current.Apply();
        AudioManager.Instance?.StartMusic();
        EnterMenu();
        if (_args.Has("shots")) _ = RunAutomation(_args.Get("shots"));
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
        _pause = new PauseMenu { Name = "Pause", Visible = false };
        _options = new OptionsMenu { Name = "Options", Visible = false };
        _update = new UpdateDialog { Name = "Update", Visible = false };
        _loading = new LoadingScreen { Name = "Loading", Visible = false };
        foreach (Control c in new Control[] { _hud, _menu, _newWorld, _loadWorld, _pause, _options, _update, _loading }) root.AddChild(c);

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
        _menu.LoadWorldRequested += () =>
        {
            _menu.Visible = false;
            _loadWorld.Open(SaveSystem.ListWorlds());
        };
        _menu.QuitRequested += () => GetTree().Quit();

        _newWorld.BackRequested += ShowMenuPanel;
        _newWorld.CreateRequested += CreateWorld;
        _loadWorld.BackRequested += ShowMenuPanel;
        _loadWorld.LoadRequested += LoadWorld;
        _loadWorld.DeleteRequested += save =>
        {
            DeleteSave(save);
            _loadWorld.Open(SaveSystem.ListWorlds());
        };

        _hud.Inventory.DropRequested += DropSlot;

        _pause.ResumeRequested += Resume;
        _pause.SaveRequested += () => SaveNow();
        _pause.MainMenuRequested += () =>
        {
            SaveNow();
            EnterMenu();
        };
        _pause.QuitRequested += () =>
        {
            SaveNow();
            GetTree().Quit();
        };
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

    void EnterMenu()
    {
        _state = State.Menu;
        _save = null;
        _session = null;
        _hud.Inventory.Close();
        _hud.Interaction.HideHover();
        _hud.Interaction.HideWork();
        _hud.Feed.Clear();
        _hud.Visible = false;
        _pause.Visible = false;
        _loading.Visible = false;

        var gen = new WorldGenerator(DemoSeed, 10000, 10000);
        var (x, z) = gen.FindSpawn();
        var demo = new WorldView { Name = "DemoWorld" };
        demo.Setup(gen, new PlayerState { FocusX = x, FocusZ = z, Yaw = 0.4f, Pitch = 38f, Distance = 150f }, withPlayer: false);
        SwapWorld(demo);
        ShowMenuPanel();
    }

    void ShowMenuPanel()
    {
        _newWorld.Visible = false;
        _loadWorld.Visible = false;
        _menu.Visible = true;
        _menu.SetContinueTarget(SaveSystem.ListWorlds().FirstOrDefault()?.Meta.Name);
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

    void CreateWorld(NewWorldRequest request)
    {
        var config = new WorldConfig
        {
            Seed = SaveSystem.SeedFromText(request.SeedText),
            SeedText = request.SeedText,
            Width = request.Width,
            Height = request.Height,
        };
        SaveInfo save;
        try
        {
            save = SaveSystem.CreateWorld(request.Name, config);
        }
        catch (Exception e)
        {
            GD.PushError($"[save] create failed: {e}");
            return;
        }
        var gen = new WorldGenerator(config.Seed, config.Width, config.Height);
        var (x, z) = gen.FindSpawn();
        var player = PlayerState.At(x, z);
        SaveSystem.Save(save, player, 0);
        StartGame(save, gen, player);
    }

    void LoadWorld(SaveInfo save)
    {
        var gen = new WorldGenerator(save.Config.Seed, save.Config.Width, save.Config.Height);
        if (save.Meta.GeneratorVersion != WorldGenerator.Version)
            GD.PushWarning($"[save] generator version {save.Meta.GeneratorVersion} differs from {WorldGenerator.Version}; terrain may differ.");
        var player = SaveSystem.LoadPlayer(save);
        if (player == null)
        {
            var (x, z) = gen.FindSpawn();
            player = PlayerState.At(x, z);
        }
        StartGame(save, gen, player);
    }

    void ContinueLatest()
    {
        var latest = SaveSystem.ListWorlds().FirstOrDefault();
        if (latest != null) LoadWorld(latest);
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

    void StartGame(SaveInfo save, WorldGenerator gen, PlayerState player)
    {
        _state = State.Loading;
        _loadingTime = 0;
        _save = save;
        _unsavedPlay = 0;
        _autosave = _autosaveInterval;
        _menu.Visible = false;
        _newWorld.Visible = false;
        _loadWorld.Visible = false;
        _loading.Begin(save.Meta.Name, $"Seed {save.Config.SeedText} · {UiTheme.Number(save.Config.Width)} × {UiTheme.Number(save.Config.Height)}");

        _session = CreateSession(save, player);
        var view = new WorldView { Name = "World" };
        view.Setup(gen, player, withPlayer: true, _session);
        SwapWorld(view);
        view.Player.ItemsGained += (item, count) => _hud.Feed.Add(item, count);
        view.Player.Notice += (text, warning) => _hud.Feed.Message(text, warning);
        _hud.Inventory.Close();
        _hud.Reset();
    }

    /// <summary>Resource changes and item piles from the save, inventory from the player file (or the start kit).</summary>
    static WorldSession CreateSession(SaveInfo save, PlayerState player)
    {
        var balancing = Balancing.Current;
        var changes = new WorldChanges(save.Config.Seed)
        {
            RegenMultiplier = balancing.RegenMultiplier,
            Unlimited = string.Equals(balancing.ResourceMode, "unlimited", StringComparison.OrdinalIgnoreCase),
            Now = save.Meta.PlayTimeSeconds,
        };
        var piles = new PileStore();
        SaveSystem.LoadWorldState(save, changes, piles);

        var inventory = new Inventory(balancing.InventorySlots);
        if (player.Inventory != null)
        {
            inventory.LoadData(player.Inventory);
        }
        else
        {
            foreach (var item in balancing.StartKit) inventory.Add(item.Item, item.Count);
            GD.Print($"[game] new character: start kit with {balancing.StartKit.Count} items");
        }
        return new WorldSession(changes, piles, inventory);
    }

    /// <summary>The player dragged a slot out of the inventory window: the stack lands on the ground in front of the figure.</summary>
    void DropSlot(int slot)
    {
        var p = _world?.Player;
        if (_session == null || p == null || _state != State.Playing) return;
        var stack = _session.Inventory.TakeSlot(slot);
        if (stack.IsEmpty) return;
        double x = p.WorldX - Math.Sin(p.Facing) * 1.6, z = p.WorldZ - Math.Cos(p.Facing) * 1.6;
        if (p.GroundAt(x, z) < -0.6f || !_world.Generator.InBounds(x, z))
        {
            x = p.WorldX;
            z = p.WorldZ;
        }
        var pile = _session.Piles.Drop(x, z, new[] { stack });
        p.DisarmPickup(pile);
        AudioManager.Play(Sfx.Drop);
        _hud.Feed.Message($"{stack.Count} × {ItemDatabase.NameOf(stack.Item)} abgelegt");
    }

    void FinishLoading()
    {
        _state = State.Playing;
        _loading.FadeOut();
        _hud.Visible = true;
        _world.InputEnabled = true;
        GD.Print($"[game] '{_save.Meta.Name}' ready after {_loadingTime:0.00} s, {_world.Terrain.NodeCount} tiles");
    }

    void Pause()
    {
        _state = State.Paused;
        _world.InputEnabled = false;
        _hud.Inventory.Close();
        _pause.Open();
    }

    void Resume()
    {
        _state = State.Playing;
        _pause.Visible = false;
        _world.InputEnabled = true;
    }

    void SaveNow(bool quiet = false)
    {
        if (_save == null || _world == null || _state is State.Menu or State.Loading) return;
        try
        {
            if (_session != null) _session.Changes.Now = _save.Meta.PlayTimeSeconds + _unsavedPlay;
            SaveSystem.Save(_save, _world.CaptureState(), _unsavedPlay, _session);
            _unsavedPlay = 0;
            _autosave = _autosaveInterval;
            _hud.Toast(quiet ? "Automatisch gespeichert" : "Gespeichert");
        }
        catch (Exception e)
        {
            GD.PushError($"[save] failed: {e}");
            _hud.Toast("Speichern fehlgeschlagen – Details im Log");
        }
    }

    string SuggestName() => $"Welt {SaveSystem.ListWorlds().Count + 1}";

    // ---------------------------------------------------------------- loop

    public override void _Process(double delta)
    {
        switch (_state)
        {
            case State.Loading:
            {
                _loadingTime += delta;
                var t = _world.Terrain;
                float progress = t.DesiredCount == 0 ? 0f : (float)t.ReadyCount / t.DesiredCount;
                _loading.SetProgress(progress, $"Gelände: {t.ReadyCount} / {t.DesiredCount} Kacheln");
                if (t.IsSettled && _loadingTime > 0.4) FinishLoading();
                break;
            }
            case State.Playing:
            case State.Paused:
                _unsavedPlay += delta;
                if (_session != null) _session.Changes.Now = _save.Meta.PlayTimeSeconds + _unsavedPlay;
                _autosave -= delta;
                if (_autosave <= 0) SaveNow(quiet: true);
                _hud.UpdateFrom(_world, _save.Meta.Name, _save.Config.Seed, delta);
                UpdateInteraction();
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
        if (p.IsWorking) ui.ShowWork(p.WorkLabel, p.WorkProgress);
        else ui.HideWork();
        var hover = p.HoverNode;
        var pile = p.HoverPile;
        if (hover != null && !(p.IsGathering && p.GatherTarget?.Id == hover.Id)) ui.ShowHover(p.HoverTitle, p.HoverDetail, p.HoverBlocked);
        else if (pile != null && p.PickupTarget != pile) ui.ShowHover(p.HoverTitle, p.HoverDetail, p.HoverBlocked);
        else ui.HideHover();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (_state == State.Playing && e.IsActionPressed("toggle_inventory") && _session != null)
        {
            _hud.Inventory.Toggle(_session.Inventory);
            AudioManager.Play(_hud.Inventory.IsOpen ? Sfx.InventoryOpen : Sfx.InventoryClose);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (!e.IsActionPressed("ui_cancel")) return;
        switch (_state)
        {
            case State.Playing:
                if (_hud.Inventory.IsOpen) _hud.Inventory.Close();
                else Pause();
                break;
            case State.Paused:
                if (!_options.HandleCancel()) Resume();
                break;
            case State.Menu:
                if (_options.HandleCancel() || _update.HandleCancel()) break;
                if (_loadWorld.Visible && _loadWorld.ConfirmOpen) _loadWorld.CloseConfirm();
                else if (_newWorld.Visible || _loadWorld.Visible) ShowMenuPanel();
                break;
        }
        GetViewport().SetInputAsHandled();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest) SaveNow(quiet: true);
    }

    // Static caches would otherwise hold textures past engine shutdown (leak warnings at exit).
    public override void _ExitTree() => GameData.ClearIconCache();

    // ---------------------------------------------------------------- automated test tour

    async Task RunAutomation(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            GD.Print($"[auto] screenshots -> {dir}");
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
            GD.Print($"[auto] player at ({p.WorldX:0.0}, {p.WorldZ:0.0}), feet {p.Elevation:0.00}, surface {p.GroundAt(p.WorldX, p.WorldZ):0.00}, mode {p.Mode}, swimming {p.Swimming}");
            await Shot(dir, "04_spiel");

            // Close-up, the figure turned towards the camera (click mode keeps the facing while idle).
            p.SetMode(ControlMode.ClickToMove);
            p.Facing = Mathf.Wrap(rig.Yaw + Mathf.Pi, -Mathf.Pi, Mathf.Pi);
            rig.ZoomTo(8f, 35f);
            await Wait(2.0);
            await WaitUntil(() => _world.Terrain.IsSettled, 20);
            await Shot(dir, "05_figur_nah");

            // Direct mode: walk away from the camera, aiming ahead.
            p.SetMode(ControlMode.Direct);
            rig.ZoomTo(14f, 45f);
            await Wait(1.0);
            var size = GetViewport().GetVisibleRect().Size;
            p.AimOverride = new Vector2(size.X * 0.5f, size.Y * 0.15f);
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

            // Click to move: a real right click on a ground point 12 m to the right of the figure.
            p.AimOverride = null;
            p.SetMode(ControlMode.ClickToMove);
            rig.ZoomTo(22f, 52f);
            await Wait(1.2);
            double tx = p.WorldX + Math.Cos(rig.Yaw) * 12.0, tz = p.WorldZ - Math.Sin(rig.Yaw) * 12.0;
            var local = new Vector3((float)(tx - _world.OriginX), Mathf.Max(p.GroundAt(tx, tz), 0f), (float)(tz - _world.OriginZ));
            Vector2 screen = rig.Camera.UnprojectPosition(local);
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
            _options.ShowSection(3);
            await Wait(0.3);
            await Shot(dir, "22b_optionen_tasten");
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
            _menu.Visible = false;
            _loadWorld.Open(SaveSystem.ListWorlds());
            await Wait(0.3);
            await Shot(dir, "23_welt_laden");

            _loadWorld.LoadSelected();
            await WaitUntil(() => _state == State.Playing, 60);
            await Wait(1.0);
            var after = _world.CaptureState();
            GD.Print($"[auto] save/load player ({before.PlayerX:0.00}, {before.PlayerZ:0.00}) -> ({after.PlayerX:0.00}, {after.PlayerZ:0.00}), facing {before.Facing:0.00} -> {after.Facing:0.00}, mode {before.ControlMode} -> {after.ControlMode}, distance {before.Distance:0} -> {after.Distance:0}");
            GD.Print($"[auto] save/load inventory same: {InventoryText(before.Inventory) == InventoryText(after.Inventory)} ({InventoryText(after.Inventory)})");
            GD.Print($"[auto] save/load piles {pilesBefore} -> {_session.Piles.All.Count}, changed nodes {_session.Changes.Count}");
            foreach (var id in gathered)
                GD.Print($"[auto] save/load {id}: depleted {_session.Changes.IsDepleted(id)}");
            await Shot(dir, "24_geladen");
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

        var place = FindPlace(h => h > 2f && h < 12f, biome: "Wald");
        if (place is not { } f)
        {
            GD.PushWarning("[auto] gather: no forest found");
            return used;
        }

        // 1) Tree: click on its crown in click mode; the figure walks there and fells it.
        var tree = FindNode(f.X, f.Z, n => n.IsTree && !n.Tree.Conifer);
        if (tree == null)
        {
            GD.PushWarning("[auto] gather: no broadleaf tree found");
            return used;
        }
        _world.TeleportPlayer(tree.X - 4.5, tree.Z);
        rig.RotateTo(0f);
        rig.ZoomTo(15f, 52f);
        rig.SnapToTarget();
        p.SetMode(ControlMode.ClickToMove);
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
        Click(screen);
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
        if (_session.Changes.IsDepleted(tree.Id)) used.Add(tree.Id);
        await Wait(2.5);
        rig.ZoomTo(9f, 48f);
        await Wait(1.0);
        await Shot(dir, "17_baumstumpf");

        // 2) Rock in direct mode: a left click from a few metres away walks there and mines it;
        //    a WASD key stops it after two hits, a second click finishes it.
        var rock = FindNode(p.WorldX, p.WorldZ, n => !n.IsTree && n.Scale > 0.9f && n.Scale < 1.8f, 160);
        if (rock != null)
        {
            p.SetMode(ControlMode.Direct);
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
            Click(p.AimOverride.Value);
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
            Click(p.AimOverride.Value);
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
                Click(p.AimOverride.Value);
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
                Click(PileScreen(dropped));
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
        : $"#{pile.Id} " + string.Join(", ", pile.Items.Select(s => $"{s.Count} {ItemDatabase.NameOf(s.Item)}"));

    /// <summary>Walks into a tree trunk: the figure must stop at the trunk. Then shows the x-ray silhouette behind the crown.</summary>
    async Task ForestTest(string dir)
    {
        var p = _world.Player;
        var rig = _world.Rig;
        var place = FindPlace(h => h > 2f && h < 12f, biome: "Wald");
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
            found = DecorRules.TryTree(_world.Generator, gx, gz, w, out tree) && !tree.Conifer;
        if (!found)
        {
            GD.PushWarning("[auto] forest: no broadleaf tree found");
            return;
        }

        _world.TeleportPlayer(tree.X - 3.0, tree.Z);
        rig.RotateTo(0f);
        rig.ZoomTo(14f, 50f);
        rig.SnapToTarget();
        p.SetMode(ControlMode.Direct);
        await Frames(2);
        p.AimOverride = rig.Camera.UnprojectPosition(new Vector3((float)(tree.X - _world.OriginX), tree.Ground + 1f, (float)(tree.Z - _world.OriginZ)));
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
        p.AimOverride = null;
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
        p.SetMode(ControlMode.ClickToMove);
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
    (double X, double Z)? FindPlace(Func<float, bool> heightTest, string biome = null, (double X, double Z)? near = null)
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
                return (x, z);
            }
        }
        return null;
    }

    void Click(Vector2 position, MouseButton button = MouseButton.Left)
    {
        var vp = GetViewport();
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

    async Task Wait(double seconds) => await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);

    async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    async Task WaitUntil(Func<bool> condition, double timeoutSeconds)
    {
        ulong start = Time.GetTicksMsec();
        while (!condition())
        {
            if ((Time.GetTicksMsec() - start) / 1000.0 > timeoutSeconds)
            {
                GD.PushWarning("[auto] wait timed out");
                return;
            }
            await Frames(1);
        }
    }

    async Task Shot(string dir, string name)
    {
        await Frames(2);
        var img = GetViewport().GetTexture().GetImage();
        img.SavePng(Path.Combine(dir, name + ".png"));
        ulong draws = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame);
        GD.Print($"[auto] {name}: {Engine.GetFramesPerSecond():0} FPS, {draws} draw calls, {_world.Terrain.ReadyCount}/{_world.Terrain.DesiredCount} tiles");
    }
}
