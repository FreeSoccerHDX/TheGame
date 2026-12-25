using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.31 chat/admin feedback: command registry, permissions, completion lists and rich chat on the authority.
//  * Commands: the game's own (AdminCommands.BuiltIns, run by RunCommand in ChatDesk.cs) plus commands mods
//    register (Commands.Register from C#, game.register_command from scripts) with their own handlers.
//  * Permissions: PermissionsOf(netId) – console and the owner of a single-player/host world have "*"; everybody else
//    gets the groups and nodes of server.json (ServerAdmin.Resolve); without a server.json the default groups apply.
//  * Every player gets the commands it may use and its own permission patterns (CommandListEvent) on join and whenever
//    rights or commands change; the chat line completes and /help lists only these. The server checks every command.
//  * Rich chat: SendChat (ChatEvent with Parts). RunAsServer parts (ServerRunPart) are only made when the sender may run
//    the command; the click token works for the recipients only, for ServerRunSeconds.
public sealed partial class ChatDesk
{
    /// <summary>How long a "run as server" click stays valid (real seconds).</summary>
    public const double ServerRunSeconds = 600;
    /// <summary>Most open "run as server" tokens (the oldest are dropped).</summary>
    public const int ServerRunLimit = 256;

    CommandRegistry _commands;
    PermissionConfig _noConfig;
    readonly Dictionary<string, ServerRun> _serverRuns = new();
    int _serverRunSeq;

    sealed record ServerRun(string Command, HashSet<int> To, double Expires, string By);

    /// <summary>Real seconds for the click tokens (tests replace it).</summary>
    public Func<double> RealSeconds { get; set; } = () => Environment.TickCount64 / 1000.0;

    /// <summary>All chat commands of this world (built-in and mods').</summary>
    public CommandRegistry Commands
    {
        get
        {
            if (_commands != null) return _commands;
            _commands = new CommandRegistry();
            foreach (var c in AdminCommands.BuiltIns()) _commands.Register(c);
            foreach (var c in _host.MoreCommands) _commands.Register(c);
            _commands.Changed += SendCommandLists;
            return _commands;
        }
    }

    /// <summary>Removes the commands of a mod.</summary>
    public void RemoveCommands(string owner) => _commands?.UnregisterOwner(owner);

    /// <summary>The effective permissions of a connection (see the file header).</summary>
    public PermissionSet PermissionsOf(int netId)
    {
        if (netId == ConsoleNetId) return PermissionSet.Everything;
        if (IsOwner(netId)) return PermissionSet.Everything;
        string id = _host.PlayerId(netId);
        if (Admin != null) return Admin.Resolve(id);
        if (_noConfig == null)
        {
            _noConfig = new PermissionConfig();
            _noConfig.Normalize();
        }
        return _noConfig.Resolve(id, false);
    }

    /// <summary>The host's own player in single player or on a host (not on a dedicated server).</summary>
    bool IsOwner(int netId) => netId == NetConst.HostNetId && _host.NetIds.Contains(NetConst.HostNetId) && Control?.IsDedicated != true;

    /// <summary>True when the connection has the permission node (wildcards and groups resolved).</summary>
    public bool Can(int netId, string node) => PermissionsOf(netId).Has(node);

    /// <summary>True when the connection may run the command (by name or alias).</summary>
    public bool CanRun(int netId, string command) => CommandRegistry.May(PermissionsOf(netId), Commands.Find(command));

    /// <summary>The commands a connection may use, sorted by name.</summary>
    public List<CommandSpec> CommandsFor(int netId) => Commands.Allowed(PermissionsOf(netId));

    /// <summary>The CommandListEvent of one connection.</summary>
    public CommandListEvent CommandListFor(int netId)
    {
        var set = PermissionsOf(netId);
        var values = new Dictionary<string, List<string>>();
        if (set.Has("game.command.permissions"))
        {
            var groups = (Admin?.Config.Permissions ?? _noConfig)?.Groups.Keys.OrderBy(g => g).ToList() ?? new List<string>();
            values[Completers.Group] = groups.Select(g => "@" + g).ToList();
            var nodes = new List<string>();
            nodes.AddRange(groups.Where(g => g != PermissionNodes.DefaultGroup).Select(g => "@" + g));
            nodes.AddRange(Commands.All.Select(c => c.Permission).OrderBy(n => n));
            nodes.AddRange(new[] { "game.command.*", "game.*", PermissionNodes.All });
            nodes.AddRange(Commands.All.Where(c => c.Owner != "game").Select(c => c.Owner + ".*").Distinct());
            values[Completers.Permission] = nodes.Distinct().ToList();
        }
        if (Admin != null && CommandRegistry.May(set, Commands.Find("unban")))
            values[Completers.Banned] = Admin.Bans.Entries.Select(b => b.Name.Length > 0 ? b.Name : b.PlayerId).Take(100).ToList();
        return new CommandListEvent(Commands.Allowed(set).Select(c => c.Info()).ToList(), set.Flatten(), set.Groups.ToList(), values);
    }

    /// <summary>Sends the command list to one connection (join).</summary>
    public void SendCommandList(int netId)
    {
        if (netId == ConsoleNetId) return;
        _host.Send(netId, CommandListFor(netId));
    }

    /// <summary>Sends every connected player its command list (rights or commands changed).</summary>
    public void SendCommandLists()
    {
        foreach (int n in _host.NetIds.ToList()) SendCommandList(n);
        if (Control?.Waiting.Count > 0) SendJoinRequests(); // 0.49: somebody new may answer them
    }

    // ---------------------------------------------------------------- rich chat

    /// <summary>
    /// Sends a rich line: to one connection (<paramref name="netId"/> &gt; 0) or to everybody (-1). Parts are cleaned
    /// (ChatParts.Clean); RunAsServer parts survive only when made by <see cref="ServerRunPart"/>. Returns the plain text.
    /// </summary>
    public string SendChat(int netId, IEnumerable<ChatPart> parts, ChatKind kind = ChatKind.System, string name = "Server", int fromNetId = ConsoleNetId)
    {
        var list = ChatParts.Clean(parts, allowServerRun: true);
        // A RunAsServer part needs a live token of this server.
        list = list.Select(p => p.Click == ChatClick.RunAsServer && !_serverRuns.ContainsKey(p.Value ?? "") ? p with { Click = ChatClick.None, Value = null } : p).ToList();
        if (list.Count == 0) return "";
        string text = ChatParts.PlainText(list);
        var e = new ChatEvent(fromNetId, name, text, kind, list);
        if (netId < 0) _host.Broadcast(e);
        else if (netId != ConsoleNetId) _host.Send(netId, e);
        AdminLog?.Invoke($"[chat] {(netId < 0 ? "all" : "#" + netId)} <- {name}: {text}");
        return text;
    }

    /// <summary>
    /// A part that runs <paramref name="command"/> with server rights when one of <paramref name="recipients"/> (null =
    /// everybody) clicks it – only if <paramref name="senderNetId"/> may run that command now. Null when not allowed.
    /// </summary>
    public ChatPart ServerRunPart(int senderNetId, string text, string command, string hover = null, IEnumerable<int> recipients = null, string color = "#e8c860")
    {
        command = (command ?? "").Trim();
        if (!command.StartsWith("/") || command.Length > AdminCommands.MaxChatLength) return null;
        if (!CanRun(senderNetId, AdminCommands.NameOf(command))) return null;
        double now = RealSeconds();
        foreach (var k in _serverRuns.Where(kv => kv.Value.Expires < now).Select(kv => kv.Key).ToList()) _serverRuns.Remove(k);
        while (_serverRuns.Count >= ServerRunLimit) _serverRuns.Remove(_serverRuns.MinBy(kv => kv.Value.Expires).Key);
        string token = $"sr{++_serverRunSeq}-{Random.Shared.Next():x8}";
        _serverRuns[token] = new ServerRun(command, recipients?.ToHashSet(), now + ServerRunSeconds, NameOfNet(senderNetId));
        return new ChatPart(text, color, true, false, hover ?? $"Klicken: {command} (mit Rechten von {NameOfNet(senderNetId)})", ChatClick.RunAsServer, token);
    }

    /// <summary>A click on a RunAsServer part: runs the stored command as the server if the token is valid for the clicker.</summary>
    void ClickServerRun(int netId, string token)
    {
        string name = NameOfNet(netId);
        if (token == null || !_serverRuns.TryGetValue(token, out var run) || run.Expires < RealSeconds() || (run.To != null && !run.To.Contains(netId)))
        {
            AdminLog?.Invoke($"[admin] refused server click '{token}' from {name} (#{netId}): unknown, expired or not for this player");
            Reply(netId, "Dieser Link ist abgelaufen oder nicht für dich.", true);
            return;
        }
        AdminLog?.Invoke($"[admin] {name} (#{netId}) clicked a server link of {run.By}: {run.Command}");
        Chat(netId, run.Command, asServer: true);
    }

    // ---------------------------------------------------------------- built-in commands of 0.31

    /// <summary>/help [page|command]: pages of the commands the sender may use, or the details of one.</summary>
    (string Reply, bool Error) HelpCommand(int netId, IReadOnlyList<string> t, bool asServer)
    {
        var set = asServer ? PermissionSet.Everything : PermissionsOf(netId);
        var list = Commands.Allowed(set);
        string arg = t.Count > 1 ? t[1] : "";
        if (netId == ConsoleNetId)
        {
            // The console has no clicks: everything at once, one line each.
            if (arg.Length > 0 && !int.TryParse(arg, out _) && Commands.Find(arg) is { } one) return ($"{one.Usage} – {one.Description} (Recht {one.Permission})", false);
            return ("Befehle:\n" + string.Join("\n", list.Select(c => $"  {c.Usage} – {c.Description}")), false);
        }
        if (arg.Length > 0 && !int.TryParse(arg, out _))
        {
            var c = Commands.Find(arg);
            if (c == null || !CommandRegistry.May(set, c)) return ($"Einen Befehl „{arg}“ gibt es für dich nicht. /help zeigt alle.", true);
            SendChat(netId, HelpPages.Details(c));
            return ("", false);
        }
        int page = int.TryParse(arg, out int p) ? p : 1;
        foreach (var line in HelpPages.Page(list, page)) SendChat(netId, line);
        return ("", false);
    }

    /// <summary>/rechte [Spieler|@Gruppe]: own groups and patterns, others' with game.command.permissions.</summary>
    (string Reply, bool Error) PermsCommand(int netId, IReadOnlyList<string> t, IReadOnlyList<PlayerInfo> players, bool asServer)
    {
        string spec = t.Count > 1 ? AdminCommands.Rest(t.ToList(), 1) : "";
        PermissionSet set;
        string who;
        if (spec.Length == 0)
        {
            set = PermissionsOf(netId);
            who = "Du";
        }
        else
        {
            if (!asServer && !Can(netId, "game.command.permissions")) return ("Fremde Rechte sehen braucht das Recht game.command.permissions.", true);
            if (spec.StartsWith("@"))
            {
                var cfg = Admin?.Config.Permissions ?? _noConfig;
                string g = PermissionNodes.Clean(spec[1..]);
                if (cfg == null || g == null || !cfg.Groups.ContainsKey(g)) return ($"Gruppe „{spec[1..]}“ gibt es nicht.", true);
                set = cfg.ResolveGroup(g);
                who = "Gruppe " + g;
            }
            else
            {
                var (target, problem) = AdminCommands.FindPlayer(players, spec);
                if (target == null) return (problem, true);
                set = PermissionsOf(target.NetId);
                who = target.Name;
            }
        }
        var b = new ChatBuilder().Text($"{who}: ", "#e8c860", bold: true)
            .Text("Gruppen " + (set.Groups.Count == 0 ? "–" : string.Join(", ", set.Groups)), hover: "Reihenfolge der Prüfung: eigene Rechte, dann die Gruppen mit ihren Eltern, zuletzt default.")
            .Text(" · Rechte: ");
        var nodes = set.Flatten();
        for (int i = 0; i < nodes.Count && i < 24; i++)
        {
            if (i > 0) b.Text(", ");
            b.Copy(nodes[i], nodes[i], "Klicken: kopieren", nodes[i].StartsWith("-") ? "#e06060" : "#b080e0");
        }
        if (nodes.Count > 24) b.Text($" … (+{nodes.Count - 24})");
        int n = Commands.Allowed(set).Count;
        b.Text($" · {n} Befehle", "#9aa4aa");
        if (netId == ConsoleNetId) return (ChatParts.PlainText(b.Build()), false);
        SendChat(netId, b.Build());
        return ("", false);
    }

    /// <summary>/gruppen: the groups with inheritance and their nodes.</summary>
    (string Reply, bool Error) GroupsCommand(int netId)
    {
        var cfg = Admin?.Config.Permissions ?? _noConfig ?? new PermissionConfig();
        if (cfg.Groups.Count == 0) cfg.Normalize();
        var lines = cfg.Groups.OrderBy(g => g.Key == PermissionNodes.DefaultGroup ? 0 : g.Key == PermissionNodes.ModeratorGroup ? 1 : g.Key == PermissionNodes.AdminGroup ? 2 : 3)
            .ThenBy(g => g.Key)
            .Select(g => $"@{g.Key}{(g.Value.Title.Length > 0 ? $" ({g.Value.Title})" : "")}{(g.Value.Inherits.Count > 0 ? " erbt " + string.Join(", ", g.Value.Inherits.Select(x => "@" + x)) : "")}: {string.Join(", ", g.Value.Permissions)}")
            .ToList();
        if (Admin == null) lines.Add("(Ohne server.json gelten diese Standardgruppen; der Besitzer der Welt darf alles.)");
        return (string.Join(netId == ConsoleNetId ? "\n" : " · ", lines), false);
    }

    /// <summary>/grant and /revoke.</summary>
    (string Reply, bool Error) GrantCommand(int netId, string cmd, IReadOnlyList<string> t, IReadOnlyList<PlayerInfo> players)
    {
        if (Admin == null) return ("Rechte stehen in server.json – ohne Server-Konfiguration (Einzelspieler) gibt es keine.", true);
        if (t.Count < 3) return ($"/{cmd} <Spieler> <Recht|@Gruppe>", true);
        var (target, problem) = AdminCommands.FindPlayer(players, t[1]);
        string id = target?.PlayerId ?? Admin.OfflineId(t[1]); // 0.43: offline also by the name of an earlier join
        if (string.IsNullOrEmpty(id)) return (problem, true);
        string who = target?.Name ?? id;
        string what = t[2].Trim();
        if (target != null && target.NetId == netId && cmd == "revoke") return ("Du kannst dir selbst keine Rechte nehmen.", true);
        string err = cmd == "grant" ? Admin.Grant(id, target?.Name, what) : Admin.Revoke(id, what);
        if (err != null) return (err, true);
        BroadcastAdmins(); // admin list and command lists
        if (target != null)
            _host.Send(target.NetId, new ChatEvent(ConsoleNetId, "Server",
                cmd == "grant" ? $"Du hast jetzt {(what.StartsWith("@") ? "die Gruppe " + what[1..] : "das Recht " + what)}." : $"{(what.StartsWith("@") ? "Gruppe " + what[1..] : "Recht " + what)} wurde dir genommen.", ChatKind.System));
        return (cmd == "grant" ? $"{who}: {what} gegeben (in server.json gespeichert)." : $"{who}: {what} genommen.", false);
    }

    /// <summary>/give &lt;Spieler&gt; &lt;Gegenstand&gt; [Menge]: into the target's team stockpile (clamped to its capacity).</summary>
    (string Reply, bool Error) GiveCommand(IReadOnlyList<string> t, IReadOnlyList<PlayerInfo> players)
    {
        if (t.Count < 3) return ("/give <player> <item> [amount]", true);
        var (target, problem) = AdminCommands.FindPlayer(players, t[1]);
        if (target == null) return (problem, true);
        string key = t[2].Contains('.') ? t[2] : t[2] == "food" ? VillageRules.Food : t[2] == "water" ? VillageRules.Water : "item." + t[2];
        int n = 1;
        if (t.Count > 3 && (!int.TryParse(t[3], out n) || n < 1 || n > 10000)) return ("Menge muss 1 bis 10000 sein.", true);
        if (!_host.HasVillage) return ("Hier gibt es kein Dorflager.", true);
        if (key != VillageRules.Food && key != VillageRules.Water && ItemDatabase.Get(key) == null) return ($"Unbekannter Gegenstand „{t[2]}“.", true);
        if (!VillageRules.CanDeposit(key)) return ($"„{t[2]}“ kann nicht ins Dorflager.", true);
        int team = _host.TeamOf(target.NetId);
        int added = _host.AddToStock(team, key, n);
        string item = EventRules.ItemName(key);
        return added > 0 ? ($"{added} × {item} ins Lager von {target.Name}{(added < n ? " (Lager voll)" : "")}.", false) : ($"Das Lager von {target.Name} ist voll.", true);
    }

    // ---------------------------------------------------------------- mod commands

    /// <summary>Runs a registered command's handler (mods); exceptions become a German error.</summary>
    (string Reply, bool Error) RunModCommand(CommandSpec spec, int netId, string name, string text, List<string> t, bool asServer)
    {
        try
        {
            return spec.Handler(new CommandContext { NetId = netId, Name = name, Line = text, Args = t.Skip(1).ToList(), AsServer = asServer });
        }
        catch (Exception e)
        {
            return ($"/{spec.Name} ist fehlgeschlagen: {e.Message}", true);
        }
    }
}
