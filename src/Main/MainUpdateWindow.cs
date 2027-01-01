using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// The update window (--update-window=<update_job.json>, started by UpdateDialog through Updater.OpenWindowAsync): a copy of the
// game that downloads, unpacks, backs up and installs the new version while the real game is closed. Behind the progress an
// AI village (VillageAi) is founded and grows in the real simulation, VillageSpeed times as fast. Nothing of it is saved, the
// menu and the HUD are never made. A village that cannot be shown does not stop the update.
// Developer build: --update-window=demo shows the window with an invented update (--update-shots=DIR: pictures, then quit).
public partial class Main
{
    const double VillageSpeed = 30;
    /// <summary>At most this much of a frame (ms) goes into the simulation: a slow PC gets a slower village, not a stuttering window.</summary>
    const double VillageFrameMs = 9;
    /// <summary>Seconds of village time after which it may reach the next age.</summary>
    const double VillageAgeSeconds = 150;

    UpdatePanel _updateWindow;
    Updater _updateWork;
    UpdateJob _updateJob;
    CancellationTokenSource _updateCancel;
    TaskCompletionSource<bool> _updateAnswer;
    bool _updateBusy, _updateAuto;
    int _villageTeam;
    double _villageAcc, _villageTime;
    double _updateRate, _updateRateTime;
    long _updateRateDone;

    void RunUpdateWindow(string jobFile)
    {
        _updateAuto = _args.Has("update-auto");
        GetTree().AutoAcceptQuit = false; // closing in the middle of the installation waits
        SaveSystem.Init(_args.Get("saves"));
        GameSettings.Load(_args.Get("settings")); // graphics and language; never saved from here
        WindowKeeper.Scripted = true;
        GameSettings.Current.Fullscreen = false;
        SetUpUpdateWindow();

        bool demo = false;
#if !GW_PLAYER
        demo = jobFile == "demo";
#endif
        try
        {
            if (demo) _updateJob = new UpdateJob { InstalledVersion = SaveSystem.GameVersion(), Release = new ReleaseInfo { Version = "9.9.9", AssetName = "Gnomeworks-9.9.9-windows.zip", AssetSize = 118_000_000 } };
            else
            {
                (_updateWork, _updateJob) = Updater.FromJob(jobFile, _args);
                _updateWork.LogSink = m => GD.Print("[update] " + m);
            }
        }
        catch (Exception e)
        {
            GD.PushError($"[update] window: {e}");
            GetTree().Quit(1); // the game still runs and says it
            return;
        }

        GameData.LoadAll();
        LangService.Start(_args);
        BuildEnvironment();
        GameSettings.Changed += ApplySettings;
        GameSettings.Current.Apply();
        var layer = new CanvasLayer { Name = "UI", Layer = 10 };
        AddChild(layer);
        layer.AddChild(_updateWindow = new UpdatePanel(_updateJob.InstalledVersion, _updateJob.Release.Version) { Name = "UpdatePanel" });
        _updateWindow.CloseRequested += CloseUpdateWindow;
        _updateWindow.Progress(UpdateStage.Download, "Bereite das Update vor …", "", 0f);
        _ = ShowUpdateVillage();
#if !GW_PLAYER
        if (demo)
        {
            _ = DemoUpdate();
            return;
        }
#endif
        _ = RunUpdate(first: true);
    }

    void SetUpUpdateWindow()
    {
        if (DisplayServer.GetName() == "headless") return;
        var w = GetWindow();
        w.Title = "Gnomeworks – Update";
        w.Borderless = true;
        w.ContentScaleMode = Window.ContentScaleModeEnum.CanvasItems;
        w.ContentScaleAspect = Window.ContentScaleAspectEnum.Expand;
        w.ContentScaleSize = new Vector2I(1180, 720);
        if (_updateAuto || _args.Has("update-shots")) return; // scripted: stays where the command line put it
        var screen = DisplayServer.ScreenGetUsableRect(w.CurrentScreen);
        float k = Mathf.Min(Mathf.Max(1f, screen.Size.Y / 1040f), Mathf.Min(screen.Size.X * 0.95f / 1180f, screen.Size.Y * 0.95f / 720f));
        w.Size = new Vector2I((int)(1180 * k), (int)(720 * k));
        w.Position = screen.Position + (screen.Size - w.Size) / 2;
        w.GrabFocus();
    }

    // ---------------------------------------------------------------- the update

    async Task RunUpdate(bool first)
    {
        var w = _updateWork;
        var release = _updateJob.Release;
        _updateBusy = true;
        _updateCancel = new CancellationTokenSource();
        _updateRateTime = 0;
        try
        {
            if (first)
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                w.ReportReady(); // the game ends now
            }
            _updateWindow.Buttons(null, ("Abbrechen", () => _updateCancel?.Cancel()));
            string zip = await w.DownloadAsync(release, _updateCancel.Token);
            UpdateShot("update_window_download");
            var prepared = await w.PrepareAsync(release, zip, _updateCancel.Token);
            if (!_updateJob.Confirmed && UpdateRules.BreaksWorlds(prepared.WorldFormat, _updateJob.Worlds))
            {
                _updateBusy = false;
                _updateAnswer = new TaskCompletionSource<bool>();
                _updateWindow.Say(UpdateRules.WarningTitle(_updateJob.Worlds, release.Version), UpdateRules.WarningText(_updateJob.Worlds, _updateJob.InstalledVersion, release.Version), UiTheme.Warning);
                _updateWindow.Buttons(("Trotzdem aktualisieren", () => _updateAnswer.TrySetResult(true)), ("Bei dieser Version bleiben", () => _updateAnswer.TrySetResult(false)));
                if (!await _updateAnswer.Task)
                {
                    EndUpdate("Nichts wurde installiert", "Du spielst weiter mit deiner Version.", UiTheme.Text, retry: false);
                    return;
                }
                _updateJob.Confirmed = true;
                _updateBusy = true;
            }
            _updateWindow.Buttons(null, null);
            _updateWindow.Closable = false;
            await w.InstallAsync(prepared);
            FinishUpdate(release.Version, prepared.WorldFormat ?? release.WorldFormat);
        }
        catch (OperationCanceledException)
        {
            w.Log("Update abgebrochen.");
            EndUpdate("Update abgebrochen", "Es wurde nichts verändert, du kannst mit deiner Version weiterspielen.", UiTheme.Text, retry: true);
        }
        catch (Exception e)
        {
            w.Log("Fehler: " + (e is UpdaterException ? e.Message : e.ToString()));
            EndUpdate("Das Update ist fehlgeschlagen", e.Message, UiTheme.Danger.Lightened(0.3f), retry: true);
        }
        if (!_updateAuto) return;
        await ToSignal(GetTree().CreateTimer(1.5), SceneTreeTimer.SignalName.Timeout);
        UpdateShot("update_window_done");
        await ToSignal(GetTree().CreateTimer(0.5), SceneTreeTimer.SignalName.Timeout);
        StartUpdatedGame();
    }

    void FinishUpdate(string version, int? worldFormat)
    {
        _updateWindow.Progress(UpdateStage.Done, "", "", 1f);
        EndUpdate($"Version {version} ist installiert", worldFormat == WorldFormat.Current ? "Deine Welten, Einstellungen und eigenen Mods sind unverändert." : UpdateRules.WorldsText(worldFormat),
            UiTheme.Positive, retry: false);
    }

    void EndUpdate(string title, string detail, Color color, bool retry)
    {
        _updateBusy = false;
        _updateWindow.Closable = true;
        _updateWindow.Say(title, detail, color);
        _updateWindow.Buttons(("Spiel starten", StartUpdatedGame), retry ? ("Erneut versuchen", () => _ = RunUpdate(first: false)) : null);
        if (!_updateAuto) GetWindow().RequestAttention();
    }

    void StartUpdatedGame()
    {
        try
        {
            _updateWork?.StartGame(_updateJob);
        }
        catch (UpdaterException e)
        {
            _updateWindow.Say("Das Spiel ließ sich nicht starten", e.Message, UiTheme.Danger.Lightened(0.3f));
            return;
        }
        GetTree().Quit();
    }

    /// <summary>× or Alt+F4: cancels a download; during the installation the window stays.</summary>
    void CloseUpdateWindow()
    {
        if (_updateBusy && _updateWork?.Stage >= UpdateStage.Install) return;
        _updateCancel?.Cancel();
        GetTree().Quit();
    }

    void TickUpdateWindow(double delta)
    {
        TickUpdateVillage(delta);
        if (!_updateBusy || _updateWork is not { } w) return;
        long done = w.ProgressDone, total = w.ProgressTotal;
        float share = total > 0 ? (float)((double)done / total) : 0f;
        if (w.Stage == UpdateStage.Download)
        {
            string size = total > 0 ? $"{Updater.UiSize(done)} von {Updater.UiSize(total)}" : Updater.UiSize(done);
            _updateWindow.Progress(UpdateStage.Download, $"Lade Version {_updateJob.Release.Version} herunter …", size + UpdateRate(delta, done, total), share);
        }
        else if (w.Stage != UpdateStage.Done) _updateWindow.Progress(w.Stage, w.ProgressStep, "", share);
    }

    string UpdateRate(double delta, long done, long total)
    {
        _updateRateTime += delta;
        if (done < _updateRateDone) (_updateRateDone, _updateRate) = (done, 0);
        if (_updateRateTime >= 0.5)
        {
            double now = (done - _updateRateDone) / _updateRateTime;
            _updateRate = _updateRate <= 0 ? now : _updateRate * 0.7 + now * 0.3;
            (_updateRateTime, _updateRateDone) = (0, done);
        }
        if (_updateRate < 1024) return "";
        string rate = " · " + (_updateRate / (1024 * 1024)).ToString("0.0", GermanFormat.Culture) + " MB/s";
        return total > done ? rate + $" · noch {Math.Ceiling((total - done) / _updateRate):0} s" : rate;
    }

    async void UpdateShot(string name)
    {
        if (_args.Get("update-shots") is not { Length: > 0 } dir) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        System.IO.Directory.CreateDirectory(dir);
        GetViewport().GetTexture().GetImage().SavePng(System.IO.Path.Combine(dir, name + ".png"));
    }

    // ---------------------------------------------------------------- the village

    async Task ShowUpdateVillage()
    {
        try
        {
            var save = new SaveInfo { Config = new WorldConfig { Seed = DemoSeed, Width = 10000, Height = 10000, Enemies = "off", Events = "off", NeedsEnabled = false, NightRest = false, WorkerStart = IntelligenceRules.BoardLevel } };
            save.Meta.Name = "Update";
            var (gen, session, authority, x, z) = await Task.Run(() =>
            {
                var g = MenuGenerator();
                var (sx, sz) = g.FindSpawn();
                var (vx, vz) = MenuVillage49.FindSite(g, sx, sz);
                var player = new PlayerState { FocusX = vx, FocusZ = vz, PlayerX = vx, PlayerZ = vz };
                var s = CreateSession(save, player);
                var a = CreateLocalAuthority(g, s, player);
                InitClock(a, s, save);
                InitVillage(a, s, save, g);
                a.WorkerHungerScale = 0;
                return (g, s, a, vx, vz);
            });
            (_villageTeam, double cx, double cz) = authority.FoundShowVillage("Update", x, z);
            _session = session;
            _authority = authority;
            session.Clock.SetHourOfDay(7.0);
            session.Clock.WeatherOverride = WeatherKind.Clear;
            var view = new WorldView { Name = "World" };
            view.Setup(gen, new PlayerState { FocusX = cx, FocusZ = cz, Yaw = 0.4f, Pitch = 42f, Distance = 44f }, withPlayer: false, session);
            SwapWorld(view);
            view.Buildings.SiteBarsHidden = true;
            view.Rig.Camera.VOffset = -9f; // the panel covers the lower part
        }
        catch (Exception e)
        {
            GD.PushWarning($"[update] no village: {e}");
            _authority = null;
        }
    }

    void TickUpdateVillage(double delta)
    {
        if (_authority == null || _world?.Terrain is not { IsSettled: true }) return;
        try
        {
            _villageAcc = Math.Min(_villageAcc + delta * VillageSpeed, 0.1 * VillageSpeed);
            long t0 = Stopwatch.GetTimestamp();
            while (_villageAcc >= SimStep)
            {
                _villageAcc -= SimStep;
                _villageTime += SimStep;
                _session.Changes.Now += SimStep;
                _authority.Tick(SimStep);
                if (Stopwatch.GetElapsedTime(t0).TotalMilliseconds <= VillageFrameMs) continue;
                _villageAcc = 0;
                break;
            }
            _authority.GuideShowVillage(_villageTeam, (int)(_villageTime / VillageAgeSeconds));
            _world.Rig.ZoomTo((float)Math.Min(85, 44 + _villageTime / 45), 42f); // the village gets bigger
            int houses = _session.Buildings.All.Count(b => VillageRules.TeamOf(b) == _villageTeam && b.Construction == null);
            _updateWindow.SetVillage($"Dorf im Zeitraffer · Tag {_session.Clock.Day} · {houses} Gebäude · {_authority.WorkerCount(_villageTeam)} Gnome");
        }
        catch (Exception e)
        {
            GD.PushWarning($"[update] village stopped: {e}");
            _authority = null;
        }
    }

    // ---------------------------------------------------------------- console of the old updater

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern uint GetConsoleTitleW([Out] char[] title, uint size);
    [DllImport("kernel32.dll")] static extern bool FreeConsole();

    /// <summary>
    /// Up to 0.54 a PowerShell window did the update and started the game, which then held on to that console, so the
    /// window stayed open for as long as the game ran. Letting go is not enough (the engine's own
    /// handles keep it open), so the first start after such an update starts the game once more without it. True = this one ends.
    /// </summary>
    bool LeaveUpdaterConsole()
    {
        if (!OperatingSystem.IsWindows() || !OS.HasFeature("template")) return false;
        var text = new char[256];
        uint n = GetConsoleTitleW(text, (uint)text.Length);
        if (n == 0 || !new string(text, 0, (int)Math.Min(n, 255)).Contains("Gnomeworks – Update auf", StringComparison.Ordinal) || !FreeConsole()) return false;
        try
        {
            string exe = System.IO.Path.GetFullPath(OS.GetExecutablePath()); // the Windows shell refuses Godot's forward slashes
            var psi = new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = System.IO.Path.GetDirectoryName(exe) };
            string[] args = OS.GetCmdlineUserArgs();
            if (args.Length > 0) psi.ArgumentList.Add("--");
            foreach (string a in args) psi.ArgumentList.Add(a);
            using var next = Process.Start(psi);
        }
        catch (Exception e)
        {
            GD.PushWarning($"[update] no start without the console: {e.Message}");
            return false;
        }
        GetTree().Quit();
        return true;
    }

#if !GW_PLAYER
    async Task DemoUpdate()
    {
        string shots = _args.Get("update-shots");
        double seconds = double.TryParse(_args.Get("update-demo-seconds"), out double s) ? s : 40, t = 0;
        int shot = 0;
        while (t < seconds)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            t += GetProcessDeltaTime();
            float p = (float)(t / seconds) * 4f;
            int stage = Math.Min(3, (int)p);
            _updateWindow.Progress((UpdateStage)stage, stage == 0 ? "Lade Version 9.9.9 herunter …" : stage == 1 ? "Entpacke das Paket …" : stage == 2 ? "Sichere die installierte Version …" : "Installiere die neue Version …",
                stage == 0 ? "48 MB von 118 MB · 12,4 MB/s · noch 6 s" : "", p - stage);
            _updateWindow.Buttons(null, stage < 3 ? ("Abbrechen", CloseUpdateWindow) : null);
            if (shots != null && t > (shot + 0.5) * seconds / 8) UpdateShot($"demo_{shot++}");
        }
        FinishUpdate("9.9.9", WorldFormat.Current);
        GD.Print($"[update] demo: {_villageTime:0} s of village time in {seconds:0} s, {Engine.GetFramesPerSecond():0} fps, {_session?.Buildings.All.Count} buildings, AI '{_authority?.AiVillageOf(_villageTeam)?.Goal}'");
        if (shots == null) return;
        await ToSignal(GetTree().CreateTimer(1.5), SceneTreeTimer.SignalName.Timeout);
        UpdateShot("demo_done");
        await ToSignal(GetTree().CreateTimer(0.5), SceneTreeTimer.SignalName.Timeout);
        GetTree().Quit();
    }
#endif
}
