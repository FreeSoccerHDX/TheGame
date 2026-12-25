using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks;

// 0.42: web administration of the dedicated server ("Web-Verwaltung", docs/SERVER.md). The HTTP server, login,
// sessions, CSRF and the rate limit are Godot-free (src/Net/WebAdmin*.cs); this file answers the API on the main
// thread (WebAdminServer.Pump in TickServerAdmin), so every change goes through the same paths as the console:
// ChatDesk.RunConsole for commands, ServerConfig for server.json, SaveSystem for worlds.
// 0.49: answers in the language of the page (WebAdminTexts49.cs); console, server log and webadmin.log stay German.
//   --admin-port=7780 (0 = off), --admin-bind=127.0.0.1 (server.json "webAdmin" otherwise).
public partial class Main
{
    WebAdminServer _web;
    WebLogSink _webLog;
    /// <summary>Restart, stop or restore asked for by the panel: runs a moment later, after the answer has left.</summary>
    double _webActionAt = double.PositiveInfinity;
    Action _webAction;
    readonly Queue<(double Ms, int Ticks, double Delta)> _webFrames = new();
    /// <summary>The world chosen in the panel for the next start (null = none chosen).</summary>
    string _webNextWorld;

    string WebAdminFolder => Path.GetDirectoryName(ServerConfigPath()) ?? ".";

    /// <summary>Called by InitServerAdmin: token, password hash, the listening thread and the log capture.</summary>
    void StartWebAdmin()
    {
        var s = _serverConfig.WebAdmin;
        int port = int.TryParse(_args.Get("admin-port"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int p) ? p : s.Port;
        string bind = _args.Get("admin-bind") is { Length: > 0 } b ? b : s.Bind;
        if (!s.Enabled || port <= 0)
        {
            GD.Print("[webadmin] off (webAdmin.enabled false or port 0)");
            return;
        }
        if (s.EnsureSecrets(out bool newToken)) SaveWebConfig();
        if (newToken)
            GD.Print($"[webadmin] Neuer Admin-Token (nur jetzt angezeigt, steht in {ServerConfigPath()} unter webAdmin.token): {s.Token}");
        _webLog = new WebLogSink();
        OS.AddLogger(_webLog);
        _web = new WebAdminServer(new WebAdminAuth(s), HandleWeb)
        {
            Log = line => GD.Print(line),
            AuditPath = Path.Combine(WebAdminFolder, "webadmin.log"),
        };
        string error = _web.Start(bind, port);
        if (error != null)
        {
            GD.PushWarning($"[webadmin] {error}: web administration off");
            _web = null;
            return;
        }
        if (!WebHttp.IsLoopbackBind(bind))
            GD.PushWarning($"[webadmin] the panel listens on {bind}:{port} - reachable from the network. Use it only through an SSH tunnel or an HTTPS reverse proxy.");
    }

    void StopWebAdmin()
    {
        _web?.Stop();
        _web = null;
        if (_webLog != null)
        {
            OS.RemoveLogger(_webLog);
            _webLog = null;
        }
    }

    /// <summary>Every server frame (also while paused): answers the panel's requests, runs a pending restart/stop.</summary>
    void TickWebAdmin()
    {
        _web?.Pump();
        if (_serverTime < _webActionAt) return;
        var action = _webAction;
        _webAction = null;
        _webActionAt = double.PositiveInfinity;
        action?.Invoke();
    }

    /// <summary>Called by ProcessServer after the authority ticks: tick load for the status page (last ~5 s).</summary>
    void WebAdminFrame(double delta, long tick0, int ticks)
    {
        if (_web == null) return;
        double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - tick0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        _webFrames.Enqueue((ms, ticks, delta));
        while (_webFrames.Count > 300) _webFrames.Dequeue();
    }

    void LaterFromWeb(Action action)
    {
        _webAction = action;
        _webActionAt = _serverTime + 0.5;
    }

    void SaveWebConfig()
    {
        try
        {
            _serverConfig.Save(ServerConfigPath());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"[webadmin] cannot write {ServerConfigPath()}: {e.Message}");
        }
    }

    // ---------------------------------------------------------------- routes (main thread)

    WebResponse HandleWeb(WebRequest r, WebSession session)
    {
        _webLang = r.Language;
        _webInput = null;
        if (_state != State.Server || _authority == null) return WebResponse.Error(503, WebText("srv.notRunning"));
        var j = r.Json();
        string ip = r.RemoteIp;
        if (r.Method == "POST" && j.ValueKind == JsonValueKind.Object) _webInput = j.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String && p.Name != "password").Select(p => p.Value.GetString()).ToList();
        switch (r.Method + " " + r.Path)
        {
            case "GET /api/status": return WebResponse.Json(WebStatus());
            case "GET /api/settings": return WebResponse.Json(WebSettings());
            case "GET /api/worlds": return WebResponse.Json(WebWorlds());
            case "GET /api/backups": return WebResponse.Json(WebBackups());
            case "GET /api/perms": return WebResponse.Json(WebPerms());
            case "GET /api/access": return WebResponse.Json(WebAccess(session));
            case "GET /api/log":
            {
                int n = int.TryParse(r.Query.GetValueOrDefault("lines"), out int x) ? Math.Clamp(x, 10, 1000) : 200;
                return WebResponse.Json(new { lines = _webLog?.Tail(n) ?? new List<string>(), audit = _web.AuditTail(100), auditPath = _web.AuditPath });
            }
            case "POST /api/say":
            {
                string text = Clean(Str(j, "text"), AdminCommands.MaxChatLength);
                if (text.Length == 0) return WebResponse.Done(WebText("srv.noText"), true);
                return WebCommand(ip, "say " + text, "srv.sent");
            }
            case "POST /api/command":
            {
                string line = Clean(Str(j, "line"), 300).TrimStart('/');
                if (line.Length == 0) return WebResponse.Done(WebText("srv.noCommand"), true);
                if (line.ToLowerInvariant() is "stop" or "quit") return WebStop(ip);
                return WebCommand(ip, line);
            }
            case "POST /api/kick":
            {
                int netId = Int(j, "netId", -1);
                if (netId <= NetConst.HostNetId) return WebResponse.Done(WebText("srv.whichPlayer"), true);
                return WebCommand(ip, $"kick #{netId} {Clean(Str(j, "reason"), 120)}".TrimEnd());
            }
            case "POST /api/ban":
                return WebTargetCommand(ip, "ban", Str(j, "target"), Clean(Str(j, "reason"), 120));
            case "POST /api/unban":
                return WebTargetCommand(ip, "unban", Str(j, "target"), "");
            case "POST /api/op":
                return WebTargetCommand(ip, "op", Str(j, "target"), "");
            case "POST /api/deop":
                return WebTargetCommand(ip, "deop", Str(j, "target"), "");
            case "POST /api/grant":
            case "POST /api/revoke":
            {
                string what = Clean(Str(j, "what"), 80);
                if (what.Length == 0 || what.Contains(' ')) return WebResponse.Done(WebText("srv.needPermission"), true);
                return WebTargetCommand(ip, r.Path == "/api/grant" ? "grant" : "revoke", Str(j, "target"), what);
            }
            case "POST /api/save": return WebCommand(ip, "save", "srv.saving");
            case "POST /api/backup": return WebCommand(ip, "backup", "srv.backingUp");
            case "POST /api/restore": return WebRestore(ip, Str(j, "file"));
            case "POST /api/restart":
                _web.Audit(ip, "restart");
                LaterFromWeb(() => RestartServer("web admin"));
                return WebResponse.Done(WebText("srv.restarting"));
            case "POST /api/stop": return WebStop(ip);
            case "POST /api/settings": return WebSetSettings(ip, j);
            case "POST /api/worlds/create": return WebCreateWorld(ip, j);
            case "POST /api/worlds/activate": return WebActivateWorld(ip, Str(j, "name"));
            case "POST /api/access/password": return WebSetPassword(ip, session, Str(j, "password"));
            case "POST /api/access/token":
            {
                var s = _serverConfig.WebAdmin;
                s.Token = WebSecrets.NewToken();
                SaveWebConfig();
                int ended = _web.Auth.LogoutAll(session.Id);
                _web.Audit(ip, $"new admin token made, other sessions ended: {ended}");
                return WebResponse.Json(new { ok = true, message = WebText("srv.newToken"), token = s.Token });
            }
            default:
                return WebResponse.Error(404, WebText("srv.unknownAction"));
        }
    }

    WebResponse WebStop(string ip)
    {
        _web.Audit(ip, "stop");
        LaterFromWeb(() => _stopRequested = true);
        return WebResponse.Done(WebText("srv.stopping"));
    }

    /// <summary>A console command with server rights; the authority logs it like one typed on stdin.</summary>
    WebResponse WebCommand(string ip, string line, string emptyKey = "srv.done")
    {
        // The authority logs "[admin] Server (#0): /cmd -> error: …" or "[admin] refused …": that tells an error from a reply.
        bool error = false;
        void Watch(string l) => error |= l.StartsWith("[admin] refused") || l.Contains(" -> error: ");
        _authority.Chat.AdminLog += Watch;
        string reply;
        try { reply = _authority.Chat.RunConsole(line); }
        finally { _authority.Chat.AdminLog -= Watch; }
        _web.Audit(ip, $"/{line} -> {(error ? "error: " : "")}{(reply.Length > 0 ? reply : WebAdminTexts.Get("de", emptyKey))}");
        return WebResponse.Done(reply.Length > 0 ? WebReply(reply) : WebText(emptyKey), error);
    }

    /// <summary>ban/unban/op/deop/grant/revoke with a PlayerId or the name of a connected player.</summary>
    WebResponse WebTargetCommand(string ip, string cmd, string target, string rest)
    {
        target = Clean(target, 64).Replace("\"", "");
        if (target.Length == 0) return WebResponse.Done(WebText("srv.needTarget"), true);
        string quoted = target.Contains(' ') ? $"\"{target}\"" : target;
        return WebCommand(ip, $"{cmd} {quoted} {rest}".TrimEnd());
    }

    WebResponse WebRestore(string ip, string file)
    {
        file = Clean(file, 120);
        var list = _save == null ? new List<BackupInfo>() : WorldBackups.List(_save.FolderPath, false);
        var pick = list.FirstOrDefault(b => b.FileName == file);
        if (pick == null) return WebResponse.Done(WebText("srv.noBackup", file), true);
        var problems = WorldBackups.CheckZip(pick.Path);
        if (problems.Count > 0) return WebResponse.Done(WebText("srv.badBackup", pick.FileName, WebReply(problems[0])), true);
        _web.Audit(ip, $"restore {pick.FileName}");
        LaterFromWeb(() =>
        {
            string reply = _authority.Chat.RunConsole("restore " + pick.FileName);
            GD.Print($"[console] {reply}");
        });
        return WebResponse.Done(WebText("srv.restoring", pick.FileName));
    }

    // ---------------------------------------------------------------- language of the answer (0.49)

    /// <summary>"de" or "en" and the texts sent with the request that is being answered (main thread, one after the other).</summary>
    string _webLang = "de";
    List<string> _webInput;
    LangBook _webBook;

    string WebText(string key, params object[] values) => WebAdminTexts.Get(_webLang, key, values);

    /// <summary>The English texts of the game (data/lang/en) for the page; the server itself keeps running in German.</summary>
    LangBook WebBook()
    {
        if (_webBook != null) return _webBook;
        var book = new LangBook("en");
        foreach (string file in DirAccess.GetFilesAt(LangService.Folder + "en").Where(f => f.EndsWith(".json", StringComparison.Ordinal)))
        {
            using var doc = JsonDocument.Parse(Godot.FileAccess.GetFileAsString($"{LangService.Folder}en/{file}"), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            foreach (var section in doc.RootElement.EnumerateObject().Where(s => s.Value.ValueKind == JsonValueKind.Object))
                foreach (var text in section.Value.EnumerateObject().Where(t => t.Value.ValueKind == JsonValueKind.String)) book.Add(text.Name, text.Value.GetString());
        }
        return _webBook = book;
    }

    /// <summary>A fixed text of the game (map type, reason of a backup); German while nobody has translated it.</summary>
    string WebGameText(string german) => _webLang == "de" || string.IsNullOrEmpty(german) ? german : WebBook().Show(german);

    /// <summary>
    /// The answer of a console command, line by line. A line stays German when a part has no translation, or when it holds a
    /// name or a typed text that is also a word of the game: a player called "Holz" must not become "Wood".
    /// </summary>
    string WebReply(string german)
    {
        if (_webLang == "de" || string.IsNullOrEmpty(german)) return german;
        var book = WebBook();
        var admin = _authority.Chat.Admin;
        var names = (_server?.Players ?? (IReadOnlyList<PlayerInfo>)Array.Empty<PlayerInfo>()).Select(p => p.Name)
            .Concat((admin?.Config ?? _serverConfig).Permissions.Players.Values.Select(p => p.Name))
            .Concat((admin?.Bans.Entries ?? new List<BanEntry>()).SelectMany(b => new[] { b.Name, b.Reason }))
            .Concat(new[] { _serverConfig.Name, _serverConfig.Motd, _save?.Meta.Name }).Concat(_webInput ?? new List<string>())
            .Where(n => !string.IsNullOrWhiteSpace(n) && book.Show(n) != n).Distinct().ToList();
        return string.Join("\n", german.Split('\n').Select(line => book.Gaps(line).Length > 0 || names.Any(n => line.Contains(n, StringComparison.Ordinal)) ? line : book.Show(line)));
    }

    // ---------------------------------------------------------------- views

    object WebStatus()
    {
        var clock = _session?.Clock ?? _authority?.Clock;
        double ms = 0, max = 0, time = 0;
        int ticks = 0;
        foreach (var f in _webFrames)
        {
            ms += f.Ms;
            max = Math.Max(max, f.Ms);
            ticks += f.Ticks;
            time += f.Delta;
        }
        var players = (_server?.Players ?? (IReadOnlyList<PlayerInfo>)Array.Empty<PlayerInfo>()).Where(p => p.NetId != NetConst.HostNetId).Select(p => new
        {
            netId = p.NetId, name = p.Name, playerId = p.PlayerId, ping = _server.PingMs(p.NetId),
            admin = _authority.Chat.IsAdmin(p.NetId), role = WebRole(p),
        }).ToList();
        var notes = new List<string>();
        string next = WebNextWorld();
        if (!string.Equals(next, _save?.Meta.Name?.Trim(), StringComparison.OrdinalIgnoreCase))
            notes.Add(WebText("srv.nextWorld", next));
        if (_web != null && !_web.LoopbackOnly) notes.Add(WebText("srv.reachable"));
        var map = MapTypes.Parse(_save?.Config.MapType);
        return new
        {
            name = _serverConfig.Name, version = SaveSystem.GameVersion(), uptime = _serverTime, paused = _serverPaused,
            port = _server?.Port ?? 0, bind = _server?.BindAddress ?? "", maxPlayers = WebMaxPlayers(),
            world = new { name = _save?.Meta.Name ?? "", seed = _save?.Config.Seed ?? 0, seedText = _save?.Config.SeedText ?? "", width = _save?.Config.Width ?? 0, height = _save?.Config.Height ?? 0, mapType = MapTypes.Key(map), mapLabel = WebGameText(MapTypes.Label(map)) },
            day = clock?.Day ?? 0, time = clock?.ClockText ?? "", units = _session?.Units?.Count ?? 0, buildings = _session?.Buildings?.All.Count ?? 0,
            backups = _save == null ? 0 : WorldBackups.List(_save.FolderPath, false).Count,
            tickMs = _webFrames.Count > 0 ? ms / _webFrames.Count : 0, tickMaxMs = max, ticksPerSecond = time > 0 ? ticks / time : 0,
            fps = Engine.GetFramesPerSecond(),
            players, notes,
            mods = ModLoader.Mods.Select(m => new { id = m.Id, name = m.Manifest.Name, version = m.Manifest.Version }).ToList(),
        };
    }

    int WebMaxPlayers() => int.TryParse(_args.Get("max-players"), out int m) ? m : _serverConfig.MaxPlayers;

    string WebRole(PlayerInfo p)
    {
        if (_authority.Chat.IsAdmin(p.NetId)) return WebText("srv.roleAdmin");
        var groups = _authority.Chat.Admin?.Resolve(p.PlayerId).Groups.Where(g => g != PermissionNodes.DefaultGroup).ToList() ?? new List<string>();
        return groups.Count == 0 ? WebText("srv.rolePlayer") : string.Join(", ", groups);
    }

    object WebSettings()
    {
        var c = _serverConfig;
        return new
        {
            configPath = ServerConfigPath(), name = c.Name, motd = c.Motd, passwordSet = c.Password.Length > 0, maxPlayers = c.MaxPlayers, port = c.Port, bind = c.Bind,
            backupMinutes = c.BackupMinutes, backupsKept = c.BackupsKept, statusLogSeconds = c.StatusLogSeconds, pauseWhenEmpty = c.PauseWhenEmpty,
            restoreCorrupt = c.RestoreCorrupt, pvp = _authority.PvpEnabled,
            aiVillages = c.AiVillages, aiVillagesWorld = WebGameText(Gnomeworks.Game.AiVillageRules.Name(_save?.Config.AiVillages ?? Gnomeworks.Game.AiVillageRules.DefaultDifficulty)),
        };
    }

    /// <summary>0.47.1: the difficulty of the AI villages from server.json, or null (no dedicated server, or "world").</summary>
    int? ServerAiDifficulty() => Gnomeworks.Game.AiVillageRules.FromKey(_serverConfig?.AiVillages);

    WebResponse WebSetSettings(string ip, JsonElement j)
    {
        var c = _serverConfig;
        var changed = new List<string>();
        void Set<T>(string key, T now, T value, Action<T> apply)
        {
            if (EqualityComparer<T>.Default.Equals(now, value)) return;
            apply(value);
            changed.Add(key);
        }
        if (Has(j, "name")) Set("name", c.Name, Clean(Str(j, "name"), 80), v => c.Name = v);
        if (Has(j, "motd")) Set("motd", c.Motd, Clean(Str(j, "motd"), 200), v => c.Motd = v);
        if (Has(j, "password"))
        {
            string pw = Str(j, "password") ?? "";
            if (pw.Length > 64) return WebResponse.Done(WebText("srv.passwordLong", 64), true);
            Set("password", c.Password, pw, v => c.Password = v);
        }
        if (Has(j, "maxPlayers")) Set("maxPlayers", c.MaxPlayers, Math.Clamp(Int(j, "maxPlayers", c.MaxPlayers), 1, 64), v => c.MaxPlayers = v);
        if (Has(j, "port"))
        {
            int port = Int(j, "port", c.Port);
            if (port is < 1 or > 65535) return WebResponse.Done(WebText("srv.port"), true);
            Set("port", c.Port, port, v => c.Port = v);
        }
        if (Has(j, "bind"))
        {
            string bind = Clean(Str(j, "bind"), 60);
            if (bind.Length > 0 && bind != "*" && !System.Net.IPAddress.TryParse(bind.Trim('[', ']'), out _)) return WebResponse.Done(WebText("srv.noAddress", bind), true);
            Set("bind", c.Bind, bind, v => c.Bind = v);
        }
        if (Has(j, "backupMinutes")) Set("backupMinutes", c.BackupMinutes, Math.Max(0, Num(j, "backupMinutes", c.BackupMinutes)), v => c.BackupMinutes = v);
        if (Has(j, "backupsKept")) Set("backupsKept", c.BackupsKept, Math.Clamp(Int(j, "backupsKept", c.BackupsKept), 1, 1000), v => c.BackupsKept = v);
        if (Has(j, "statusLogSeconds")) Set("statusLogSeconds", c.StatusLogSeconds, Math.Max(0, Num(j, "statusLogSeconds", c.StatusLogSeconds)), v => c.StatusLogSeconds = v);
        if (Has(j, "pauseWhenEmpty")) Set("pauseWhenEmpty", c.PauseWhenEmpty, Bool(j, "pauseWhenEmpty", c.PauseWhenEmpty), v => c.PauseWhenEmpty = v);
        if (Has(j, "restoreCorrupt")) Set("restoreCorrupt", c.RestoreCorrupt, Bool(j, "restoreCorrupt", c.RestoreCorrupt), v => c.RestoreCorrupt = v);
        if (Has(j, "pvp")) Set("pvp", _authority.PvpEnabled, Bool(j, "pvp", _authority.PvpEnabled), v => SetWorldPvp(v));
        if (Has(j, "aiVillages"))
        {
            string ai = Clean(Str(j, "aiVillages"), 20);
            if (ai != Gnomeworks.Game.AiVillageRules.KeyWorld && Gnomeworks.Game.AiVillageRules.FromKey(ai) == null)
                return WebResponse.Done(WebText("srv.noDifficulty", ai), true);
            Set("aiVillages", c.AiVillages, Gnomeworks.Game.AiVillageRules.NormalKey(ai), v =>
            {
                c.AiVillages = v;
                _authority.VillageAi.SetDifficulty(ServerAiDifficulty() ?? _save?.Config.AiVillages ?? Gnomeworks.Game.AiVillageRules.DefaultDifficulty);
            });
        }
        if (changed.Count == 0) return WebResponse.Done(WebText("srv.unchanged"));
        c.Normalize();
        if (changed.Contains("backupMinutes"))
        {
            _serverBackupInterval = c.BackupMinutes > 0 ? c.BackupMinutes * 60.0 : double.PositiveInfinity;
            _serverBackupTimer = _serverBackupInterval;
        }
        SaveWebConfig();
        _web.Audit(ip, "settings: " + string.Join(", ", changed.Select(k => k == "password" ? (c.Password.Length > 0 ? "password set" : "password removed") : $"{k}={WebValue(k)}")));
        var later = changed.Where(k => k is "maxPlayers" or "port" or "bind").ToList();
        GD.Print($"[server] settings changed by the web admin: {string.Join(", ", changed)}");
        return WebResponse.Done(WebText(later.Count > 0 ? "srv.savedLater" : "srv.saved"));
    }

    string WebValue(string key) => key switch
    {
        "name" => _serverConfig.Name, "motd" => _serverConfig.Motd, "maxPlayers" => _serverConfig.MaxPlayers.ToString(CultureInfo.InvariantCulture),
        "port" => _serverConfig.Port.ToString(CultureInfo.InvariantCulture), "bind" => _serverConfig.Bind,
        "backupMinutes" => _serverConfig.BackupMinutes.ToString(CultureInfo.InvariantCulture), "backupsKept" => _serverConfig.BackupsKept.ToString(CultureInfo.InvariantCulture),
        "statusLogSeconds" => _serverConfig.StatusLogSeconds.ToString(CultureInfo.InvariantCulture), "pauseWhenEmpty" => _serverConfig.PauseWhenEmpty.ToString(),
        "restoreCorrupt" => _serverConfig.RestoreCorrupt.ToString(), "pvp" => _authority.PvpEnabled.ToString(), "aiVillages" => _serverConfig.AiVillages, _ => "",
    };

    /// <summary>PvP of the running world: at once (teams) and in world_config.json (read at the next load).</summary>
    void SetWorldPvp(bool on)
    {
        _authority.PvpEnabled = on;
        if (_save == null) return;
        _save.Config.Pvp = on;
        WriteWorldConfig(); // MainHost49.cs
    }

    object WebPerms()
    {
        var admin = _authority.Chat.Admin;
        var cfg = admin?.Config ?? _serverConfig;
        var ids = cfg.Admins.Concat(cfg.Permissions.Players.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var online = _server?.Players ?? (IReadOnlyList<PlayerInfo>)Array.Empty<PlayerInfo>();
        return new
        {
            players = ids.Select(id =>
            {
                cfg.Permissions.Players.TryGetValue(id, out var pp);
                string name = pp?.Name is { Length: > 0 } n ? n : online.FirstOrDefault(o => string.Equals(o.PlayerId, id, StringComparison.OrdinalIgnoreCase))?.Name ?? "";
                var groups = (pp?.Groups ?? new List<string>()).ToList();
                if (admin?.IsAdminId(id) == true && !groups.Contains(PermissionNodes.AdminGroup)) groups.Insert(0, PermissionNodes.AdminGroup);
                return new { playerId = id, name, groups, permissions = pp?.Permissions ?? new List<string>(), admin = admin?.InAdminGroup(id) == true };
            }).ToList(),
            groups = cfg.Permissions.Groups.Select(g => new { name = g.Key, title = g.Value.Title, inherits = g.Value.Inherits, permissions = g.Value.Permissions }).ToList(),
            bans = (admin?.Bans.Entries ?? new List<BanEntry>()).Select(b => new { playerId = b.PlayerId, name = b.Name, reason = b.Reason, by = b.By, utc = b.Utc }).ToList(),
        };
    }

    object WebAccess(WebSession session) => new
    {
        url = $"http://{(_web.LoopbackOnly ? "127.0.0.1" : _web.Bind)}:{_web.Port}/", loopbackOnly = _web.LoopbackOnly, via = session.Via,
        sessions = _web.Auth.SessionCount, passwordSet = _serverConfig.WebAdmin.PasswordHash.Length > 0, sessionMinutes = _serverConfig.WebAdmin.SessionMinutes,
    };

    WebResponse WebSetPassword(string ip, WebSession session, string password)
    {
        password ??= "";
        if (password.Length > 0 && password.Length < 10) return WebResponse.Done(WebText("srv.passwordShort", 10), true);
        if (password.Length > 128) return WebResponse.Done(WebText("srv.passwordLong", 128), true);
        _serverConfig.WebAdmin.PasswordHash = password.Length > 0 ? WebSecrets.HashPassword(password) : "";
        _serverConfig.WebAdmin.Password = null;
        SaveWebConfig();
        int ended = _web.Auth.LogoutAll(session.Id);
        _web.Audit(ip, $"admin password {(password.Length > 0 ? "set" : "removed")}, other sessions ended: {ended}");
        return WebResponse.Done(WebText(password.Length > 0 ? "srv.passwordSet" : "srv.passwordRemoved"));
    }

    // ---------------------------------------------------------------- worlds and backups

    static readonly (string Key, string TextKey, int Size)[] WebSizes =
    {
        ("small", "srv.sizeSmall", 10000), ("medium", "srv.sizeMedium", 25000),
        ("large", "srv.sizeLarge", 50000), ("huge", "srv.sizeHuge", 100000), ("custom", "srv.sizeCustom", 0),
    };

    /// <summary>
    /// The world of the next start: a --world= of the start script wins after an exit with code 75 (--no-restart);
    /// a restart of the process itself takes the panel's choice.
    /// </summary>
    string WebNextWorld()
    {
        string arg = _args.Get("world")?.Trim();
        if (arg is { Length: > 0 } && _args.Has("no-restart")) return arg;
        return (_webNextWorld ?? (arg is { Length: > 0 } ? arg : _serverConfig.World))?.Trim() ?? "";
    }

    object WebWorlds()
    {
        string selected = WebNextWorld();
        string note = _args.Get("world") is { Length: > 0 } w && _args.Has("no-restart")
            ? WebText("srv.worldSwitch", w) : null;
        return new
        {
            note,
            worlds = SaveSystem.ListWorlds().Select(s =>
            {
                var map = MapTypes.Parse(s.Config.MapType);
                return new
                {
                    name = s.Meta.Name, folder = s.FolderName, seed = s.Config.Seed, seedText = s.Config.SeedText, width = s.Config.Width, height = s.Config.Height,
                    mapLabel = WebGameText(MapTypes.Label(map)), playSeconds = s.Meta.PlayTimeSeconds, lastPlayed = s.Meta.LastPlayedUtc,
                    active = _save != null && s.FolderPath == _save.FolderPath,
                    selected = string.Equals(s.Meta.Name?.Trim(), selected, StringComparison.OrdinalIgnoreCase),
                };
            }).ToList(),
            sizes = WebSizes.Select(s => new { key = s.Key, label = WebText(s.TextKey) }).ToList(),
            mapTypes = MapTypes.All.Select(m => new { key = MapTypes.Key(m), label = WebGameText(MapTypes.Label(m)), minSize = MapTypes.MinSize(m) }).ToList(),
            enemies = EnemyModes.All.Select(m => new { key = EnemyModes.Key(m), label = WebGameText(EnemyModes.Label(m)) }).ToList(),
            events = EventIntensities.All.Select(k => new { key = k, label = WebGameText(EventIntensities.Label(k)) }).ToList(),
            workerStarts = Enumerable.Range(0, 3).Select(l => new { key = l, label = WebText("srv.workerLevel", l) }).ToList(),
        };
    }

    WebResponse WebCreateWorld(string ip, JsonElement j)
    {
        string name = Clean(Str(j, "name"), 60);
        if (name.Length == 0) return WebResponse.Done(WebText("srv.noWorldName"), true);
        if (SaveSystem.FindWorld(name) != null) return WebResponse.Done(WebText("srv.worldExists", name), true);
        string seedText = Clean(Str(j, "seed"), 60);
        if (seedText.Length == 0) seedText = Random.Shared.Next(1, int.MaxValue).ToString(CultureInfo.InvariantCulture);
        string sizeKey = Str(j, "size") ?? "medium";
        int width, height;
        var preset = WebSizes.FirstOrDefault(s => s.Key == sizeKey);
        if (preset.Key == null) return WebResponse.Done(WebText("srv.unknownSize"), true);
        if (preset.Size > 0) width = height = preset.Size;
        else
        {
            width = Math.Clamp(Int(j, "width", 25000), 2000, 100000);
            height = Math.Clamp(Int(j, "height", 25000), 2000, 100000);
        }
        string mapKey = Str(j, "mapType") ?? "continent";
        if (!MapTypes.TryParse(mapKey, out _)) return WebResponse.Done(WebText("srv.unknownMap", mapKey), true);
        var config = new WorldConfig
        {
            Seed = SaveSystem.SeedFromText(seedText), SeedText = seedText, Width = width, Height = height,
            Enemies = EnemyModes.Key(EnemyModes.Parse(Str(j, "enemies") ?? "normal")), Events = EventIntensities.Key(Str(j, "events")),
            WorkerStart = Math.Clamp(Int(j, "workerStart", IntelligenceRules.StartLevel), 0, 2),
        };
        ServerMapType(config, mapKey, Bool(j, "landBridges", true) ? "on" : "off", true); // MainMapTypes.cs: the same rules as --map=
        var save = SaveSystem.CreateWorld(name, config);
        ModLoader.SaveWorldSelection(save, ModLoader.Profile);
        SaveSystem.Save(save, null, 0);
        bool activate = Bool(j, "activate", false);
        if (activate)
        {
            _serverConfig.World = _webNextWorld = name;
            SaveWebConfig();
        }
        GD.Print($"[server] web admin created world '{name}' (seed '{seedText}', {config.Width} x {config.Height}, map {config.MapType}){(activate ? ", active after a restart" : "")}");
        _web.Audit(ip, $"world created: '{name}' seed '{seedText}' {config.Width}x{config.Height} {config.MapType}{(activate ? " (active after restart)" : "")}");
        return WebResponse.Done(WebText(activate ? "srv.worldCreatedActive" : "srv.worldCreated", name, config.Width, config.Height,
            WebGameText(MapTypes.Label(MapTypes.Parse(config.MapType)))));
    }

    WebResponse WebActivateWorld(string ip, string name)
    {
        var save = SaveSystem.FindWorld(Clean(name, 60));
        if (save == null) return WebResponse.Done(WebText("srv.noWorld", name), true);
        if (save.FormatProblem is { } problem) return WebResponse.Done(WebReply(problem), true); // 0.45: the next start would stop there
        _serverConfig.World = _webNextWorld = save.Meta.Name;
        SaveWebConfig();
        _web.Audit(ip, $"active world: '{save.Meta.Name}' (after restart)");
        GD.Print($"[server] web admin chose world '{save.Meta.Name}' for the next start");
        return WebResponse.Done(WebText("srv.worldChosen", save.Meta.Name));
    }

    object WebBackups() => new
    {
        world = _save?.Meta.Name ?? "",
        backups = (_save == null ? new List<BackupInfo>() : WorldBackups.List(_save.FolderPath)).Select(b => new
        {
            file = b.FileName, reason = WebGameText(b.ReasonText), utc = b.CreatedUtc, version = b.GameVersion, bytes = b.Bytes,
        }).ToList(),
    };

    // ---------------------------------------------------------------- restart

    /// <summary>
    /// Saves, closes the port and starts again: exit code 75 with --no-restart (the start scripts and systemd restart
    /// the server), else a new process with the same arguments; --world= is replaced by the world chosen in the panel.
    /// </summary>
    void RestartServer(string why)
    {
        if (_state != State.Server) return;
        GD.Print($"[server] restarting ({why})");
        Console.CancelKeyPress -= OnCancelKey;
        StopWebAdmin();
        SaveServer("restart");
        _server?.Shutdown("Der Server startet neu.");
        SaveSystem.WaitForWrites("restart");
        _state = State.Menu;
        if (_args.Has("no-restart"))
        {
            GD.Print("[server] --no-restart: exit code 75 (the start script starts the server again)");
            GetTree().Quit(75);
            return;
        }
        var args = OS.GetCmdlineArgs().ToList();
        if (!args.Contains("--")) args.AddRange(new[] { "--" }.Concat(OS.GetCmdlineUserArgs()));
        if (_webNextWorld != null)
            for (int i = 0; i < args.Count; i++)
                if (args[i].StartsWith("--world=")) args[i] = "--world=" + _webNextWorld;
        int pid = OS.CreateProcess(OS.GetExecutablePath(), args.ToArray(), openConsole: false);
        GD.Print($"[server] started again as pid {pid}");
        GetTree().Quit();
    }

    // ---------------------------------------------------------------- JSON helpers

    static bool Has(JsonElement j, string key) => j.ValueKind == JsonValueKind.Object && j.TryGetProperty(key, out _);

    static string Str(JsonElement j, string key) =>
        j.ValueKind == JsonValueKind.Object && j.TryGetProperty(key, out var v) ? v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            _ => null,
        } : null;

    static int Int(JsonElement j, string key, int fallback) =>
        j.ValueKind == JsonValueKind.Object && j.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) && double.IsFinite(d)
            ? (int)Math.Clamp(Math.Round(d), int.MinValue, int.MaxValue) : fallback;

    static double Num(JsonElement j, string key, double fallback) =>
        j.ValueKind == JsonValueKind.Object && j.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) && double.IsFinite(d) ? d : fallback;

    static bool Bool(JsonElement j, string key, bool fallback) =>
        j.ValueKind == JsonValueKind.Object && j.TryGetProperty(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : fallback;

    /// <summary>One line, no control characters, at most <paramref name="max"/> characters.</summary>
    static string Clean(string text, int max)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length);
        foreach (char c in text) sb.Append(char.IsControl(c) ? ' ' : c);
        string s = sb.ToString().Trim();
        return s.Length > max ? s[..max] : s;
    }
}
