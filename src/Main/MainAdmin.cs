using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.19 (roadmap stage 48): admin tools, backups and the dedicated server's console.
//  * Backups: WorldBackups zips in <world>/backups/ – every GameSettings.BackupMinutes and when leaving a world
//    (single player, host), every ServerConfig.BackupMinutes and on shutdown (dedicated server), before loading a
//    world of an older game version, and before a restore. "Sicherungen" in the world details (BackupsWindow).
//  * Damaged saves (unreadable JSON, truncated files): the world list offers the newest healthy backup; a
//    dedicated server restores it by itself (ServerConfig.RestoreCorrupt).
//  * Chat and admin commands (ChatBox, GameAuthority.Admin.cs); server.json and bans.json next to the saves
//    folder (or --config=FILE); stdin lines of the dedicated server run as console commands.
//  * Server without players (concept 5.6): ServerConfig.PauseWhenEmpty, status lines every StatusLogSeconds.
// docs/SERVER.md describes all of this for server admins.
public partial class Main
{
    ChatBox _chat;
    BackupsWindow _backupsWindow;
    double _backupTimer = double.PositiveInfinity;
    /// <summary>"Trotzdem laden": the next load of this folder skips the health check.</summary>
    string _healthSkipFolder;

    // dedicated server
    ServerConfig _serverConfig;
    readonly ConcurrentQueue<string> _consoleLines = new();
    double _statusTimer, _serverBackupTimer = double.PositiveInfinity, _serverBackupInterval = double.PositiveInfinity;
    bool _serverPaused;
    BackupInfo _pendingRestore;
    int _serverBackups;

    /// <summary>server.json: --config=FILE, else in the data folder (0.42), else next to the saves folder (user://server.json; tests: their run folder).</summary>
    string ServerConfigPath() =>
        _args.Get("config") is { Length: > 0 } c ? Path.GetFullPath(c)
        : Path.Combine(_serverData ?? Path.GetDirectoryName(SaveSystem.Root) ?? ".", ServerConfig.FileName); // 0.42: the server's data folder (MainServerData.cs)

    int BackupsKept => _serverConfig?.BackupsKept ?? GameSettings.Current.BackupsKept;

    // ---------------------------------------------------------------- UI (single player, host, client)

    /// <summary>Chat in the HUD, admin buttons of the player list, the "Sicherungen" window (called by BuildUi).</summary>
    void SetupAdminUi(Control root)
    {
        _chat = new ChatBox { Name = "Chat" }; // below the windows while nobody types (HudOrder below)
        _hud.AddChild(_chat);
        HudOrder.BelowWindows(_hud, _chat);
        _chat.InputToggled += open =>
        {
            if (_world != null && _state == State.Playing) _world.InputEnabled = !open && !_overlay.IsOpen;
        };
        _chat.AdminsChanged += () => _hud.Players.MarkDirty();
        _hud.Players.IsAdmin = id => _chat.IsAdmin(id);
        _hud.Players.CanUse = _chat.CanUse; // 0.49: moderators see their buttons too
        _hud.Players.Slots = () => _net == NetMode.Client ? _client?.MaxPlayers ?? NetConst.MaxPlayers : _server?.MaxPlayers ?? NetConst.MaxPlayers;
        _hud.Players.SendCommand = text => _chat.Send(text);
        _chat.PlayerNames = () => (_net == NetMode.Client ? (IPlayerDirectory)_client : _server)?.Players.Select(p => p.Name)
                                  ?? new[] { _authority?.HostName ?? GameSettings.CleanPlayerName(GameSettings.Current.PlayerName) }; // 0.31 completion

        _backupsWindow = new BackupsWindow { Name = "Backups" };
        root.AddChild(_backupsWindow);
        root.MoveChild(_backupsWindow, _overlay.GetIndex()); // below the connection overlay
        _loadWorld.BackupsRequested += save => _backupsWindow.OpenList(save);
        _backupsWindow.Restored += _ =>
        {
            _loadWorld.Open(SaveSystem.ListWorlds());
            _menu.SetContinueTarget(SaveSystem.LatestPlayable()?.Meta.Name);
        };
        _backupsWindow.Closed += () =>
        {
            if (_state == State.Menu && _loadWorld.Visible) _loadWorld.FocusSelected();
        };
        _backupsWindow.LoadAnywayRequested += save =>
        {
            _healthSkipFolder = save.FolderPath;
            LoadWorld(save);
        };
        _backupsWindow.LoadBackupRequested += LoadFromBackup;
    }

    /// <summary>The chat follows the running game; the local authority gets its control and log (called by BindGameWindows).</summary>
    void BindChat()
    {
        _chat?.Bind(_session?.Actions);
        if (_authority == null || _net == NetMode.Client) return;
        string name = GameSettings.CleanPlayerName(GameSettings.Current.PlayerName);
        _authority.HostName = name.Length > 0 ? name : GameSettings.DefaultPlayerName;
        _authority.Control = new HostControl(this);
        _authority.AdminLog += line => GD.Print(line);
        _authority.BroadcastAdmins(); // single player: the local player is the admin
        _backupTimer = GameSettings.Current.BackupMinutes > 0 ? GameSettings.Current.BackupMinutes * 60.0 : double.PositiveInfinity;
    }

    /// <summary>"Für Mitspieler öffnen": roles and bans of server.json apply (called by OpenToNetwork).</summary>
    void OnOpenedAdmin()
    {
        if (_authority == null) return;
        var admin = ServerAdmin.Load(ServerConfigPath());
        foreach (var e in admin.Errors) GD.PushWarning($"[admin] {e}");
        admin.Errors.Clear();
        _authority.Admin = admin;
        _authority.BroadcastAdmins();
        GD.Print($"[admin] host roles from {admin.ConfigPath}: {admin.Config.Admins.Count} admins, {admin.Bans.Entries.Count} bans");
    }

    // ---------------------------------------------------------------- backups (single player, host)

    /// <summary>Interval backups while playing (called every frame with a save).</summary>
    void TickBackups(double delta)
    {
        if (double.IsInfinity(_backupTimer)) return;
        _backupTimer -= delta;
        if (_backupTimer > 0) return;
        _backupTimer = GameSettings.Current.BackupMinutes > 0 ? GameSettings.Current.BackupMinutes * 60.0 : double.PositiveInfinity;
        // 0.49: a backup of a failed save would only repeat the last one; the failed save shows its own notice.
        SaveNow(quiet: true, r =>
        {
            if (r.Complete) MakeBackup(WorldBackups.Auto, (text, failed) => { if (failed) _saveIndicator?.ShowNotice(text); });
        });
    }


    /// <summary>
    /// Backs up the saved files of the running world. 0.20: the zip is made in the background after a pending save
    /// (SaveSystem.Writer); <paramref name="done"/> gets the German result on the main thread.
    /// </summary>
    void MakeBackup(string reason, Action<string, bool> done = null)
    {
        if (_save == null)
        {
            done?.Invoke("Keine Welt geladen.", true);
            return;
        }
        string folder = _save.FolderPath;
        int keep = BackupsKept;
        string text = null;
        SaveSystem.Writer.EnqueueJob(folder, "backup " + reason, () =>
        {
            // Writer thread: files only (no Godot); the log line is printed on the main thread below.
            var (b, removed) = WorldBackups.Create(folder, reason, keep);
            text = $"Sicherung angelegt: {b.FileName} ({WorldNames.FormatBytes(b.Bytes)}).";
            return $"{b.FileName} ({b.Bytes} bytes), {removed} old removed, {WorldBackups.List(folder, false).Count} kept";
        }, r =>
        {
            if (r.Ok) GD.Print($"[backup] {reason}: {r.JobText}");
            else GD.PushWarning($"[backup] {reason} failed: {r.Error}");
            done?.Invoke(r.Ok ? text : "Sicherung fehlgeschlagen: " + r.Error, !r.Ok);
        });
    }

    /// <summary>"Trotzdem laden" was chosen for this save: its next load skips the health check (once).</summary>
    bool TakeHealthSkip(SaveInfo save)
    {
        if (_healthSkipFolder == null || !string.Equals(_healthSkipFolder, save.FolderPath, StringComparison.OrdinalIgnoreCase)) return false;
        _healthSkipFolder = null;
        GD.PushWarning($"[backup] loading damaged save {save.FolderName} anyway");
        return true;
    }

    /// <summary>Unreadable files of a save and the newest healthy backup for them (files only, any thread).</summary>
    static (List<string> Problems, BackupInfo Newest) FindProblems(SaveInfo save)
    {
        var problems = WorldBackups.CheckWorld(save.FolderPath);
        if (problems.Count == 0) return (problems, null);
        var newest = WorldBackups.NewestHealthy(save.FolderPath);
        GD.Print($"[backup] damaged save {save.FolderName}: {string.Join("; ", problems)}; newest healthy backup: {newest?.FileName ?? "none"}");
        return (problems, newest);
    }

    /// <summary>The damaged-save question; nothing is loaded until the player chooses.</summary>
    void AskDamaged(SaveInfo save, List<string> problems, BackupInfo newest) => _backupsWindow?.OpenCorrupt(save, problems, newest);

    // 0.39: the check before a world is loaded (damaged save, backup of an older version) is CheckSave in MainLoading.cs.

    static void BackupBeforeUpdate(SaveInfo save, int keep = 5)
    {
        if (!WorldBackups.IsOlder(save.Meta.GameVersion, SaveSystem.GameVersion())) return;
        try
        {
            var (b, _) = WorldBackups.Create(save.FolderPath, WorldBackups.BeforeUpdate, keep);
            GD.Print($"[backup] before update {save.Meta.GameVersion} -> {SaveSystem.GameVersion()}: {b.FileName}");
        }
        catch (Exception e)
        {
            GD.PushWarning($"[backup] backup before update failed: {e.Message}");
        }
    }

    // ---------------------------------------------------------------- dedicated server

    /// <summary>server.json (written with the defaults when missing, so admins find it); command line switches win.</summary>
    ServerConfig LoadServerConfig()
    {
        string path = ServerConfigPath();
        bool existed = File.Exists(path);
        var cfg = ServerConfig.Load(path, out string error);
        if (error != null) GD.PushWarning($"[server] {error}");
        if (!existed)
        {
            try
            {
                cfg.Save(path);
                GD.Print($"[server] wrote default config {path}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                GD.PushWarning($"[server] cannot write {path}: {e.Message}");
            }
        }
        GD.Print($"[server] config {path}: name '{cfg.Name}', {cfg.Admins.Count} admins, backups every {cfg.BackupMinutes.ToString("0.##", CultureInfo.InvariantCulture)} min (keep {cfg.BackupsKept}), "
            + $"pause when empty {cfg.PauseWhenEmpty}, status every {cfg.StatusLogSeconds:0} s, password {(cfg.Password.Length > 0 ? "set" : "none")}");
        return _serverConfig = cfg;
    }

    /// <summary>Health check (restores the newest healthy backup when allowed) and the backup before an update. Null = cannot start.</summary>
    SaveInfo PrepareServerWorld(SaveInfo save)
    {
        SaveSystem.WaitForWrites("load"); // 0.20: a new world's first save may still be written
        var problems = WorldBackups.CheckWorld(save.FolderPath);
        if (problems.Count > 0)
        {
            GD.PrintErr($"[server] damaged save {save.FolderName}: {string.Join("; ", problems)}");
            var newest = WorldBackups.NewestHealthy(save.FolderPath);
            if (newest == null || _serverConfig?.RestoreCorrupt == false)
            {
                GD.PrintErr(newest == null ? "[server] no healthy backup to restore; fix or remove the files and start again"
                    : $"[server] restoreCorrupt is off; newest healthy backup: {newest.FileName} (/restore or copy it back by hand)");
                return null;
            }
            WorldBackups.Restore(save.FolderPath, newest.Path, BackupsKept);
            GD.Print($"[server] restored the newest healthy backup {newest.FileName}; the damaged state is kept as a backup");
            save = SaveSystem.ListWorlds().FirstOrDefault(s => string.Equals(s.FolderPath, save.FolderPath, StringComparison.OrdinalIgnoreCase));
            if (save == null) return null;
        }
        BackupBeforeUpdate(save, BackupsKept);
        return save;
    }

    /// <summary>server.json "mods": the world uses exactly these mods (null = its own selection).</summary>
    void ApplyConfigMods(SaveInfo save)
    {
        if (_serverConfig?.Mods == null) return;
        var sel = new ModSelection { NewModsEnabled = false };
        foreach (var id in _serverConfig.Mods.Where(m => !string.IsNullOrWhiteSpace(m))) sel.Set(id.Trim(), true);
        ModLoader.SaveWorldSelection(save, sel);
        GD.Print($"[server] mods from config: {string.Join(", ", _serverConfig.Mods)}");
    }

    /// <summary>Roles, bans, console and timers of the dedicated server (after the port is open).</summary>
    void InitServerAdmin()
    {
        var admin = new ServerAdmin(_serverConfig, ServerConfigPath(),
            BanList.Load(Path.Combine(Path.GetDirectoryName(ServerConfigPath()) ?? ".", ServerConfig.BansFileName), out string banError),
            Path.Combine(Path.GetDirectoryName(ServerConfigPath()) ?? ".", ServerConfig.BansFileName));
        if (banError != null) GD.PushWarning($"[server] {banError}");
        _authority.Admin = admin;
        _authority.Control = new HostControl(this);
        _authority.AdminLog += line => GD.Print(line);
        _server.PlayerLeft += (info, reason) => GD.Print($"[server] players: {string.Join(", ", _server.Players.Select(pl => pl.Name))}");
        _serverBackupInterval = _serverConfig.BackupMinutes > 0 ? _serverConfig.BackupMinutes * 60.0 : double.PositiveInfinity;
        _serverBackupTimer = _serverBackupInterval;
        _statusTimer = 0; // first status line at once
        if (!_args.Has("no-console"))
        {
            var reader = new Thread(ReadConsole) { IsBackground = true, Name = "ServerConsole" };
            reader.Start();
        }
        OnOpened49(_server.Port, _server.BindAddress, dedicated: true); // 0.49: home clan, local network (MainHost49.cs)
        StartWebAdmin(); // 0.42: web administration (MainWebAdmin.cs)
        GD.Print($"[server] admin: {admin.Config.Admins.Count} admins, {admin.Bans.Entries.Count} bans ({admin.BansPath}); console: type /hilfe");
    }

    /// <summary>Background thread: every stdin line becomes a console command (handled on the main thread).</summary>
    void ReadConsole()
    {
        try
        {
            string line;
            while ((line = Console.In.ReadLine()) != null) _consoleLines.Enqueue(line);
        }
        catch (Exception)
        {
            // No console (service without stdin): nothing to read.
        }
    }

    /// <summary>
    /// Every server frame: pause when empty (concept 5.6), console commands, status lines, interval backups,
    /// a pending /restore. Returns false while the simulation is paused.
    /// </summary>
    bool TickServerAdmin(double delta)
    {
        TickWebAdmin(); // 0.42 (MainWebAdmin.cs)
        while (_consoleLines.TryDequeue(out string line))
        {
            line = line.Trim();
            if (line.Length == 0) continue;
            GD.Print($"[console] > {line}");
            if (line.TrimStart('/').ToLowerInvariant() is "stop" or "quit" or "beenden")
            {
                _stopRequested = true;
                continue;
            }
            string reply = _authority.RunConsole(line);
            if (reply.Length > 0) GD.Print($"[console] {reply}");
        }

        if (_pendingRestore != null)
        {
            RestoreAndRestart(_pendingRestore);
            return false;
        }

        bool empty = _server != null && _server.GuestCount == 0;
        bool paused = _serverConfig?.PauseWhenEmpty == true && empty;
        if (paused != _serverPaused)
        {
            _serverPaused = paused;
            GD.Print(paused ? "[server] no players connected: simulation paused (pauseWhenEmpty)" : "[server] a player joined: simulation runs again");
        }

        if (_serverConfig?.StatusLogSeconds > 0)
        {
            _statusTimer -= delta;
            if (_statusTimer <= 0)
            {
                _statusTimer = _serverConfig.StatusLogSeconds;
                GD.Print($"[server] status: {StatusText()}");
            }
        }

        _serverBackupTimer -= delta;
        if (_serverBackupTimer <= 0)
        {
            _serverBackupTimer = _serverBackupInterval;
            // A paused, empty world has nothing new: no backup of an unchanged state.
            if (!paused) ServerBackup(WorldBackups.Auto);
        }
        return !paused;
    }

    string StatusText()
    {
        var clock = _session?.Clock ?? _authority?.Clock;
        int backups = _save == null ? 0 : WorldBackups.List(_save.FolderPath, false).Count;
        return FormattableString.Invariant($"players={_server?.GuestCount ?? 0} [{string.Join(", ", _server?.Players.Select(p => p.Name) ?? Array.Empty<string>())}] paused={_serverPaused} ")
            + FormattableString.Invariant($"day={clock?.Day} time={clock?.ClockText} h={clock?.TotalHours:0.000} units={_session?.Units?.Count ?? 0} buildings={_session?.Buildings?.All.Count ?? 0} ")
            + FormattableString.Invariant($"uptime={_serverTime:0}s backups={backups} fps={Engine.GetFramesPerSecond():0}");
    }

    /// <summary>
    /// Save, then back up (dedicated server). 0.20: both run in the background, the zip after the save;
    /// <paramref name="done"/> gets the German result on the main thread.
    /// </summary>
    void ServerBackup(string reason, Action<string, bool> done = null)
    {
        if (_save == null)
        {
            done?.Invoke("Keine Welt geladen.", true);
            return;
        }
        SaveServer("backup");
        string folder = _save.FolderPath;
        int keep = BackupsKept;
        SaveSystem.Writer.EnqueueJob(folder, "backup " + reason, () =>
        {
            var (b, removed) = WorldBackups.Create(folder, reason, keep);
            int kept = WorldBackups.List(folder, false).Count(x => WorldBackups.IsRotating(x.Reason));
            return FormattableString.Invariant($"{b.FileName}|{b.Bytes}|{removed}|{kept}");
        }, r =>
        {
            if (!r.Ok)
            {
                GD.PushError($"[backup] {reason} failed: {r.Error}");
                done?.Invoke("Sicherung fehlgeschlagen: " + r.Error, true);
                return;
            }
            var p = r.JobText.Split('|');
            long bytes = long.Parse(p[1], CultureInfo.InvariantCulture);
            _serverBackups++;
            GD.Print($"[backup] {reason} #{_serverBackups}: {p[0]} ({bytes} bytes), removed {p[2]}, rotating kept {p[3]}/{keep}");
            done?.Invoke($"Sicherung angelegt: {p[0]} ({WorldNames.FormatBytes(bytes)}).", false);
        });
    }

    /// <summary>/restore: save and back up the current state, close the port, copy the backup back, start again.</summary>
    void RestoreAndRestart(BackupInfo backup)
    {
        _pendingRestore = null;
        GD.Print($"[server] restoring {backup.FileName} and restarting");
        Console.CancelKeyPress -= OnCancelKey;
        StopWebAdmin(); // 0.42: the port is free for the next process
        SaveServer("before restore");
        _server?.Shutdown("Der Server startet neu: Eine Sicherung wird wiederhergestellt.", ByeKinds.Restart);
        SaveSystem.WaitForWrites("restore"); // 0.20: the save is on disk before the backup is copied back
        _state = State.Menu;
        try
        {
            WorldBackups.Restore(_save.FolderPath, backup.Path, BackupsKept);
            GD.Print($"[server] restored {backup.FileName}");
        }
        catch (Exception e)
        {
            GD.PrintErr($"[server] restore failed: {e.Message}");
        }
        if (_args.Has("no-restart"))
        {
            GD.Print("[server] --no-restart: exit code 75 (start the server again to load the restored world)");
            GetTree().Quit(75);
            return;
        }
        var args = OS.GetCmdlineArgs();
        int pid = OS.CreateProcess(OS.GetExecutablePath(), args, openConsole: false);
        GD.Print($"[server] started again as pid {pid}");
        GetTree().Quit();
    }

    /// <summary>Shutdown backup of the dedicated server (called by StopServer after the save).</summary>
    void ServerShutdownBackup()
    {
        if (_save == null || _serverConfig == null) return;
        string folder = _save.FolderPath;
        int keep = BackupsKept;
        // 0.20: queued behind the shutdown save; StopServer waits for both.
        SaveSystem.Writer.EnqueueJob(folder, "backup shutdown", () =>
        {
            var (b, removed) = WorldBackups.Create(folder, WorldBackups.Shutdown, keep);
            return $"{b.FileName} ({b.Bytes} bytes), removed {removed}";
        }, r =>
        {
            if (r.Ok) GD.Print($"[backup] shutdown: {r.JobText}");
            else GD.PushError($"[backup] shutdown backup failed: {r.Error}");
        });
    }

    /// <summary>What the admin commands may do in this process (host, dedicated server, single player).</summary>
    sealed class HostControl : IServerControl
    {
        readonly Main _main;
        public HostControl(Main main) => _main = main;

        public bool IsDedicated => _main._state == State.Server;

        public IReadOnlyList<PlayerInfo> Players
        {
            get
            {
                if (_main._server != null) return _main._server.Players;
                string name = _main._authority?.HostName ?? GameSettings.DefaultPlayerName;
                return new[] { new PlayerInfo(NetConst.HostNetId, GameSettings.Current.PlayerId, name, 0) };
            }
        }

        public bool Kick(int netId, string text) => _main._server?.Kick(netId, text) == true;
        public bool Rejoin(int netId, string text) => _main._server?.Kick(netId, text, ByeKinds.Rejoin) == true; // 0.49
        public IReadOnlyList<PlayerInfo> Waiting => _main._server?.Waiting ?? Array.Empty<PlayerInfo>();
        public bool AnswerJoin(int netId, bool allow) => _main._server?.AnswerJoin(netId, allow) == true;
        public string AddressOf(int netId) => _main._server?.AddressOf(netId);

        /// <summary>Blocking form (waits for the background write).</summary>
        public string Save()
        {
            string text = null;
            if (Save((t, _) => text = t) is { Length: > 0 } now) return now;
            SaveSystem.WaitForWrites("/save");
            return text ?? "";
        }

        /// <summary>0.20: the reply comes when the files are on disk.</summary>
        public string Save(Action<string, bool> done)
        {
            string name = _main._save?.Meta.Name;
            Action<Gnomeworks.Game.SaveResult> reply = r => done(r.Complete ? $"Welt „{name}“ gespeichert." : "Speichern fehlgeschlagen: " + r.Problem, !r.Complete);
            if (IsDedicated)
            {
                if (_main._save == null) return "Keine Welt geladen.";
                _main.SaveServer("command", reply);
                return "";
            }
            return _main.SaveNow(quiet: true, reply) ? "" : "Speichern ist hier nicht möglich.";
        }

        /// <summary>Blocking form (waits for the background save and zip).</summary>
        public string Backup()
        {
            string text = null;
            if (Backup((t, _) => text = t) is { Length: > 0 } now) return now;
            while (text == null && SaveSystem.Writing) SaveSystem.WaitForWrites("/backup"); // the save, then the zip
            return text ?? "";
        }

        /// <summary>0.20: save and zip in the background; the reply comes when the backup is checked and in place.</summary>
        public string Backup(Action<string, bool> done)
        {
            if (IsDedicated)
            {
                _main.ServerBackup(WorldBackups.Manual, done);
                return "";
            }
            return _main.SaveNow(quiet: true, r =>
            {
                if (r.Complete) _main.MakeBackup(WorldBackups.Manual, done);
                else done?.Invoke("Speichern fehlgeschlagen: " + r.Problem, true);
            }) ? "" : "Speichern ist hier nicht möglich.";
        }

        public string Restore(string which)
        {
            if (!IsDedicated || _main._save == null) return "Nur auf einem dedizierten Server.";
            var list = WorldBackups.List(_main._save.FolderPath);
            if (list.Count == 0) return "Es gibt keine Sicherung.";
            which = (which ?? "").Trim();
            var pick = which.Length == 0 || which.Equals("neueste", StringComparison.OrdinalIgnoreCase) || which.Equals("latest", StringComparison.OrdinalIgnoreCase)
                ? list[0]
                : list.FirstOrDefault(b => b.FileName.StartsWith(which, StringComparison.OrdinalIgnoreCase));
            if (pick == null) return $"Keine Sicherung „{which}“. Vorhanden: {string.Join(", ", list.Take(5).Select(b => b.FileName))}";
            var problems = WorldBackups.CheckZip(pick.Path);
            if (problems.Count > 0) return $"Die Sicherung {pick.FileName} ist beschädigt: {problems[0]}";
            _main._pendingRestore = pick;
            return $"Sicherung {pick.FileName} wird wiederhergestellt – der Server startet neu.";
        }

        public string Status() => IsDedicated ? _main.StatusText()
            : $"{Players.Count} Spieler · {_main._session?.Clock?.Text} · {Plural.Text(_main._save == null ? 0 : WorldBackups.List(_main._save.FolderPath, false).Count, "{0} Sicherung", "{0} Sicherungen")}";
    }
}
