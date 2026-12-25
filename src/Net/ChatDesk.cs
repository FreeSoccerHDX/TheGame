using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

/// <summary>
/// 0.19: what the admin commands need from the owner of the world (Main: host, dedicated server or
/// single player). Kicking, saving and backups happen outside the Godot-free rules.
/// </summary>
public interface IServerControl
{
    /// <summary>A dedicated server (the only place where /restore is allowed).</summary>
    bool IsDedicated { get; }
    /// <summary>Connected players (on a host including the host's own player, NetId 1).</summary>
    IReadOnlyList<PlayerInfo> Players { get; }
    /// <summary>Disconnects a guest with the German text; false if there is no such guest.</summary>
    bool Kick(int netId, string text);
    /// <summary>Saves the world now; returns the German result.</summary>
    string Save();
    /// <summary>Creates a manual backup; returns the German result.</summary>
    string Backup();
    /// <summary>Restores a backup (dedicated server: save, back up, restore, restart); returns the German result.</summary>
    string Restore(string which);
    /// <summary>One line about the server (players, paused, time, backups).</summary>
    string Status();
    /// <summary>
    /// 0.20: saves in the background; <paramref name="done"/> (German text, error) runs on the main thread when the
    /// files are written. Returns the immediate reply, or "" when only <paramref name="done"/> answers.
    /// </summary>
    string Save(Action<string, bool> done) => Save();
    /// <summary>0.20: backs up in the background (after a pending save); like <see cref="Save(Action{string, bool})"/>.</summary>
    string Backup(Action<string, bool> done) => Backup();
    /// <summary>0.49: players who wait to be let in (ServerAccess.Ask).</summary>
    IReadOnlyList<PlayerInfo> Waiting => Array.Empty<PlayerInfo>();
    /// <summary>0.49: lets a waiting player in or sends him away; false = he no longer waits.</summary>
    bool AnswerJoin(int netId, bool allow) => false;
    /// <summary>0.49: ends a connection only so that the player logs in again (as his earlier self).</summary>
    bool Rejoin(int netId, string text) => Kick(netId, text);
    /// <summary>0.49: remote address of a connected player (null = none).</summary>
    string AddressOf(int netId) => null;
}

// 0.19 (roadmap stage 48): chat and admin commands. Every command is checked here, on the authority:
// admins are the host's own player, the server console and the PlayerIds in server.json (ServerAdmin);
// everybody else gets a German refusal. Replies go only to the sender; /say and plain chat go to all.
// 0.50: chat, commands and rights are a class of their own; what they need from the rest of the game comes through
// IChatHost (GameAuthority.ChatHost50.cs).
public sealed partial class ChatDesk
{
    readonly IChatHost _host;

    internal ChatDesk(IChatHost host) => _host = host;

    /// <summary>"Net id" of the dedicated server's console (stdin): always an admin, never a player.</summary>
    public const int ConsoleNetId = 0;

    /// <summary>Roles and bans (null = no server config: only the host/single player is admin).</summary>
    public ServerAdmin Admin { get; set; }
    /// <summary>Kick, save, backup, restore of the owner of the world (null = none of these).</summary>
    public IServerControl Control { get; set; }
    /// <summary>Name of the local player in single player and on a host (chat lines of NetId 1).</summary>
    public string HostName { get; set; } = "Host";
    /// <summary>Every chat line and every command with its result ("[chat] …", "[admin] …"; the owner prints them).</summary>
    public event Action<string> AdminLog;

    /// <summary>Writes a line of another part to AdminLog.</summary>
    internal void Log(string line) => AdminLog?.Invoke(line);

    /// <summary>ChatCommand of a player; false = not a chat command.</summary>
    public bool Handle(int netId, GameCommand command)
    {
        switch (command)
        {
            case ChatCommand c:
                Chat(netId, c.Text, clan: c.Clan);
                return true;
            case ChatClickCommand k: // 0.31 rich chat
                ClickServerRun(netId, k.Token);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// True for the console, the host's own player (single player, host) and players in the admin group (server.json
    /// "admins" or permissions; 0.31: everybody whose permissions include "*").
    /// </summary>
    public bool IsAdmin(int netId) => PermissionsOf(netId).Has(PermissionNodes.All);

    /// <summary>A line typed at the dedicated server's console (stdin): runs as admin, returns the reply.</summary>
    public string RunConsole(string line)
    {
        line = (line ?? "").Trim();
        if (line.Length == 0) return "";
        if (!line.StartsWith("/")) line = "/" + line; // the console may leave the slash out
        return KeyText.Resolve(Chat(ConsoleNetId, line)); // 0.49: replies may name keys
    }

    /// <summary>After a join: the message of the day to the new player and the admin list to everybody.</summary>
    public void WelcomeAdmin(int netId)
    {
        if (Admin?.Config.Motd is { Length: > 0 } motd) _host.Send(netId, new ChatEvent(ConsoleNetId, "Server", motd, ChatKind.Motd));
        if (IsAdmin(netId)) _host.Send(netId, new ChatEvent(ConsoleNetId, "Server", "Du hast Adminrechte. „/help“ zeigt die Befehle.", ChatKind.System));
        BroadcastAdmins(); // 0.31: also every player's command list
    }

    /// <summary>Sends the net ids of the connected admins to everybody (AdminStateEvent).</summary>
    public void BroadcastAdmins()
    {
        var admins = _host.NetIds.Where(IsAdmin).OrderBy(n => n).ToList();
        _host.Broadcast(new AdminStateEvent(admins));
        SendCommandLists(); // 0.31: rights may have changed
    }

    /// <summary>" (Admin)", " (Moderator)", other groups by title, "" for default players.</summary>
    string RoleText(int netId)
    {
        if (IsAdmin(netId)) return " (Admin)";
        var groups = PermissionsOf(netId).Groups.Where(g => g != PermissionNodes.DefaultGroup).ToList();
        if (groups.Count == 0) return "";
        var cfg = Admin?.Config.Permissions;
        return " (" + string.Join(", ", groups.Take(2).Select(g => cfg != null && cfg.Groups.TryGetValue(g, out var pg) && pg.Title.Length > 0 ? pg.Title : g)) + ")";
    }

    /// <summary>The name of a connection as the others see it.</summary>
    public string NameOfNet(int netId)
    {
        if (netId == ConsoleNetId) return "Server";
        var info = Control?.Players?.FirstOrDefault(p => p.NetId == netId);
        if (info != null) return info.Name;
        return netId == NetConst.HostNetId ? HostName : $"Spieler {netId}";
    }

    /// <summary>Plain chat (to all) or a command; returns the reply text to the sender ("" for plain chat).</summary>
    /// <remarks>0.31: <paramref name="asServer"/> = a RunAsServer click: checked with server rights.</remarks>
    string Chat(int netId, string text, bool asServer = false, bool clan = false)
    {
        text = (text ?? "").Replace('\n', ' ').Replace('\r', ' ').Trim();
        if (text.Length == 0) return "";
        if (text.Length > AdminCommands.MaxChatLength) text = text[..AdminCommands.MaxChatLength];
        string name = NameOfNet(netId);
        if (!text.StartsWith("/"))
        {
            if (clan && netId != ConsoleNetId) return ClanChat(netId, name, text); // 0.49 (ChatDesk.Players.cs)
            AdminLog?.Invoke($"[chat] {name}: {text}");
            _host.Broadcast(new ChatEvent(netId, name, text, netId == ConsoleNetId ? ChatKind.Server : ChatKind.Player));
            return "";
        }
        var tokens = AdminCommands.Tokenize(text);
        string typed = tokens.Count > 0 ? tokens[0][1..].ToLowerInvariant() : "";
        var spec = Commands.Find(typed);
        bool allowed = spec != null && (asServer || CommandRegistry.May(PermissionsOf(netId), spec));
        string refusal = spec == null ? AdminText.Unknown : !allowed ? AdminText.NoRights(typed) : null;
        if (refusal != null)
        {
            AdminLog?.Invoke($"[admin] refused '{text}' from {name} (#{netId}, admin={IsAdmin(netId)}): {refusal}");
            Reply(netId, refusal, error: true);
            return refusal;
        }
        string cmd = spec.Name;
        string reply;
        bool error = false;
        try
        {
            (reply, error) = spec.Handler != null ? RunModCommand(spec, netId, name, text, tokens, asServer) : RunCommand(netId, name, cmd, tokens, asServer);
        }
        catch (Exception e)
        {
            (reply, error) = ($"Der Befehl ist fehlgeschlagen: {e.Message}", true);
        }
        AdminLog?.Invoke($"[admin] {name} (#{netId}): {text} -> {(error ? "error: " : "")}{reply}");
        if (Admin != null)
        {
            foreach (var problem in Admin.Errors) AdminLog?.Invoke($"[admin] file problem: {problem}");
            Admin.Errors.Clear();
        }
        Reply(netId, reply, error);
        return reply;
    }

    /// <summary>0.20: the reply of a command that finishes later (background save/backup), logged and sent like an immediate one.</summary>
    Action<string, bool> Later(int netId, string name, string text) => (reply, error) =>
    {
        AdminLog?.Invoke($"[admin] {name} (#{netId}): {text} -> {(error ? "error: " : "")}{reply}");
        if (netId == ConsoleNetId) AdminLog?.Invoke($"[console] {reply}");
        Reply(netId, reply, error);
    };

    void Reply(int netId, string text, bool error)
    {
        if (netId == ConsoleNetId || string.IsNullOrEmpty(text)) return; // the console prints the returned text
        _host.Send(netId, new ChatEvent(ConsoleNetId, "Server", text, error ? ChatKind.Error : ChatKind.System));
    }

    void ServerSay(string text)
    {
        AdminLog?.Invoke($"[chat] Server: {text}");
        _host.Broadcast(new ChatEvent(ConsoleNetId, "Server", text, ChatKind.Server));
    }

    (string Reply, bool Error) RunCommand(int netId, string name, string cmd, List<string> t, bool asServer = false)
    {
        var players = Control?.Players ?? (_host.NetIds.Contains(NetConst.HostNetId)
            ? new List<PlayerInfo> { new(NetConst.HostNetId, _host.PlayerId(NetConst.HostNetId) ?? "", HostName, 0) }
            : new List<PlayerInfo>());
        switch (cmd)
        {
            case "help":
                return HelpCommand(netId, t, asServer);
            case "perms":
                return PermsCommand(netId, t, players, asServer);
            case "groups":
                return GroupsCommand(netId);
            case "grant":
            case "revoke":
                return GrantCommand(netId, cmd, t, players);
            case "give":
                return GiveCommand(t, players);
            case "players":
            {
                if (players.Count == 0) return ("Keine Spieler verbunden.", false);
                var parts = players.Select(p => $"{p.Name} #{p.NetId}" + RoleText(p.NetId)
                    + (IsAdmin(netId) && !string.IsNullOrEmpty(p.PlayerId) ? $" [{p.PlayerId}]" : ""));
                return ($"{players.Count} Spieler: " + string.Join(", ", parts), false);
            }
            case "kick":
            case "ban":
            {
                bool ban = cmd == "ban";
                string spec = t.Count > 1 ? t[1] : "";
                bool address = ban && t.Count > 2 && t[2].Equals("--ip", StringComparison.OrdinalIgnoreCase); // 0.49
                string reason = AdminCommands.Rest(t, address ? 3 : 2);
                var (target, problem) = AdminCommands.FindPlayer(players, spec);
                if (target == null && ban && Admin?.OfflineId(spec) is { } offId)
                {
                    // Offline ban by PlayerId or (0.43) the name of an earlier join.
                    string offName = Admin.Identities.Players.TryGetValue(offId, out var known) ? known.Name : "";
                    Admin.Ban(new BanEntry(offId, offName, reason, name, DateTime.UtcNow));
                    return ($"{(offName.Length > 0 ? offName : "Spieler-Id " + offId)} ist jetzt gesperrt.", false);
                }
                if (target == null) return (problem, true);
                if (target.NetId == netId) return ("Du kannst dich nicht selbst hinauswerfen.", true);
                if (target.NetId == NetConst.HostNetId && Control?.IsDedicated != true) return ("Den Host kann man nicht hinauswerfen.", true);
                if (Control == null) return ("Hinauswerfen geht nur im Mehrspieler.", true);
                if (ban)
                {
                    if (Admin == null) return ("Sperren braucht eine Server-Konfiguration.", true);
                    var entry = new BanEntry(target.PlayerId, target.Name, reason, name, DateTime.UtcNow);
                    Admin.Ban(entry);
                    Admin.Change(c => c.Allowed.RemoveAll(a => string.Equals(a, target.PlayerId, StringComparison.OrdinalIgnoreCase)));
                    if (address) address = Admin.BanAddress(Control.AddressOf(target.NetId), entry);
                }
                bool kicked = Control.Kick(target.NetId, ban ? AdminText.BannedNow(reason) : AdminText.Kicked(reason));
                string what = ban ? "gesperrt" : "vom Server geworfen";
                ServerSay($"{target.Name} wurde {what}{(reason.Length > 0 ? $" ({reason})" : "")}.");
                return (kicked ? $"{target.Name} wurde {what}.{(address ? " Seine Adresse ist für 24 Stunden gesperrt." : "")}" : $"{target.Name} ist {(ban ? "gesperrt, aber " : "")}nicht mehr verbunden.", false);
            }
            case "allow":
            case "deny":
                return AnswerJoinCommand(cmd == "allow", AdminCommands.Rest(t, 1)); // 0.49 (ChatDesk.Players.cs)
            case "identity":
                return IdentityCommand(t, players);
            case "w":
                return Whisper(netId, name, t, players);
            case "unban":
            {
                if (Admin == null) return ("Keine Server-Konfiguration.", true);
                string spec = AdminCommands.Rest(t, 1);
                var ban = spec.Length == 0 ? null : Admin.Bans.Match(spec);
                if (ban == null) return ($"„{spec}“ ist nicht gesperrt.", true);
                Admin.Unban(ban.PlayerId);
                return ($"Sperre von {(ban.Name.Length > 0 ? ban.Name : ban.PlayerId)} aufgehoben.", false);
            }
            case "op":
            case "deop":
            {
                if (Admin == null) return ("Adminrechte stehen in server.json – hier gibt es keine.", true);
                string spec = AdminCommands.Rest(t, 1);
                var (target, problem) = AdminCommands.FindPlayer(players, spec);
                string id = target?.PlayerId ?? Admin.OfflineId(spec); // 0.43: offline also by the name of an earlier join
                if (id == null || id.Length == 0) return (problem, true);
                string who = target?.Name ?? id;
                if (cmd == "op")
                {
                    if (!Admin.Op(id)) return ($"{who} ist schon Admin.", true);
                    if (target != null) _host.Send(target.NetId, new ChatEvent(ConsoleNetId, "Server", "Du hast jetzt Adminrechte.", ChatKind.System));
                }
                else
                {
                    if (target != null && target.NetId == netId) return ("Du kannst dir die Rechte nicht selbst nehmen.", true);
                    if (!Admin.Deop(id)) return ($"{who} ist kein Admin (aus server.json).", true);
                    if (target != null) _host.Send(target.NetId, new ChatEvent(ConsoleNetId, "Server", "Deine Adminrechte wurden entfernt.", ChatKind.System));
                }
                BroadcastAdmins();
                return (cmd == "op" ? $"{who} ist jetzt Admin." : $"{who} ist kein Admin mehr.", false);
            }
            case "save":
                return Control == null ? ("Speichern ist hier nicht möglich.", true) : (Control.Save(Later(netId, name, "/save")), false);
            case "backup":
                return Control == null ? ("Sicherungen sind hier nicht möglich.", true) : (Control.Backup(Later(netId, name, "/backup")), false);
            case "restore":
                if (Control?.IsDedicated != true) return ("Wiederherstellen geht nur auf einem dedizierten Server. Im Spiel: Hauptmenü → Einzelspieler → Welt → Sicherungen.", true);
                return (Control.Restore(AdminCommands.Rest(t, 1)), false);
            case "status":
                return (Control?.Status() ?? $"{_host.NetIds.Count} Spieler · {_host.Clock.Text}", false);
            case "time":
            {
                double? h = t.Count > 1 ? WorldClock.ParseClock(t[1]) : null;
                if (h == null) return ("Uhrzeit als HH:MM angeben, z. B. /time 08:00.", true);
                _host.Clock.SetHourOfDay(h.Value);
                _host.BroadcastClock();
                return ($"Uhrzeit: {_host.Clock.Text}.", false);
            }
            case "weather":
            {
                string arg = t.Count > 1 ? t[1] : "";
                if (arg.Equals("auto", StringComparison.OrdinalIgnoreCase) || arg.Equals("normal", StringComparison.OrdinalIgnoreCase))
                    _host.Clock.WeatherOverride = null;
                else if (WeatherSchedule.Parse(arg) is { } w) _host.Clock.WeatherOverride = w;
                else return ("Wetter: klar, bewölkt, nebel, regen, gewitter, schnee oder auto.", true);
                _host.BroadcastClock();
                return ($"Wetter: {WeatherSchedule.Describe(_host.Clock.Weather)}{(_host.Clock.WeatherOverride == null ? " (wechselt wieder von selbst)" : "")}.", false);
            }
            case "say":
            {
                string msg = AdminCommands.Rest(t, 1);
                if (msg.Length == 0) return ("Was soll gesagt werden? /say <text>", true);
                ServerSay(netId == ConsoleNetId ? msg : $"{msg} ({name})");
                return ("", false);
            }
            default:
                return (AdminText.Unknown, true);
        }
    }
}
