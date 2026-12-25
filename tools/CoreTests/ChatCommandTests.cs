using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.31 chat/admin feedback: permissions (wildcards, inheritance, denials), command registry, completion, /help pages, rich chat parts.</summary>
public static class ChatCommandTests
{
    public static void Register(Action<string, Action> add)
    {
        add("chatcmd: permission wildcards (*, game.*, game.command.*), exact nodes, denials and specificity", Wildcards);
        add("chatcmd: groups inherit (admin > moderator > default), player nodes before groups, cycles are safe, legacy admins = admin group", Inheritance);
        add("chatcmd: server.json permissions round trip; /grant and /revoke store nodes and groups", ConfigRoundTrip);
        add("chatcmd: registry with aliases, mod namespaces, refused names; hidden commands are refused", Registry);
        add("chatcmd: completion of command names, aliases, players, weather, items and server lists; only permitted commands", Completion);
        add("chatcmd: /help pages with clickable previous/next, /help <command>, the console gets all lines", HelpPagination);
        add("chatcmd: rich parts survive JSON, are cleaned (unsafe URLs, control characters, limits), plain text kept", Components);
        add("chatcmd: run-as-server links only from senders with the right, only for the recipients, expire", ServerRun);
        add("chatcmd: authority sends each player its command list; moderator vs. player; grant changes it at once", CommandLists);
        add("chatcmd: scripts register commands in their namespace and send rich chat", ScriptCommands);
    }

    // ---------------------------------------------------------------- helpers

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((-1, e));
        public List<ChatEvent> ChatTo(int netId) => Events.Where(x => x.To == netId || x.To == -1).Select(x => x.Event).OfType<ChatEvent>().ToList();
        public CommandListEvent ListOf(int netId) => Events.Where(x => x.To == netId).Select(x => x.Event).OfType<CommandListEvent>().LastOrDefault();
    }

    sealed class FakeControl : IServerControl
    {
        public List<PlayerInfo> List = new();
        public List<int> Kicks = new();
        public bool IsDedicated => true;
        public IReadOnlyList<PlayerInfo> Players => List;
        public bool Kick(int netId, string text)
        {
            if (List.RemoveAll(p => p.NetId == netId) == 0) return false;
            Kicks.Add(netId);
            return true;
        }
        public string Save() => "Welt gespeichert.";
        public string Backup() => "Sicherung angelegt.";
        public string Restore(string which) => "neu";
        public string Status() => "ok";
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    const string IdAlma = "a0000000000000000000000000000031", IdUdo = "b0000000000000000000000000000031", IdMia = "c0000000000000000000000000000031";

    /// <summary>Alma admin (legacy list), Mia moderator (permissions), Udo nobody.</summary>
    static (GameAuthority A, Sink S, FakeControl C, ServerAdmin Admin) Server(string dir = null)
    {
        var sink = new Sink();
        var a = new GameAuthority(new WorldChanges(1), new PileStore(), new NoNodes()) { Sink = sink };
        var cfg = new ServerConfig { Admins = new List<string> { IdAlma } };
        cfg.Permissions.Players[IdMia] = new PlayerPermissions { Groups = new() { "moderator" } };
        var admin = new ServerAdmin(cfg, dir == null ? null : Path.Combine(dir, ServerConfig.FileName), new BanList(), dir == null ? null : Path.Combine(dir, ServerConfig.BansFileName));
        var c = new FakeControl();
        a.Chat.Admin = admin;
        a.Chat.Control = c;
        foreach (var (net, id, name) in new[] { (5, IdAlma, "Alma"), (6, IdUdo, "Udo"), (7, IdMia, "Mia") })
        {
            a.AddPlayer(net, null, 0, 0);
            a.SetPlayerId(net, id);
            c.List.Add(new PlayerInfo(net, id, name, 0));
        }
        return (a, sink, c, admin);
    }

    // ---------------------------------------------------------------- permissions

    static void Wildcards()
    {
        Assert.True(PermissionSet.Of(new[] { "*" }).Has("game.command.heal"), "* matches all");
        Assert.True(PermissionSet.Of(new[] { "game.*" }).Has("game.command.heal") && !PermissionSet.Of(new[] { "game.*" }).Has("mymod.command.x"), "game.*");
        var cmd = PermissionSet.Of(new[] { "game.command.*" });
        Assert.True(cmd.Has("game.command.kick") && cmd.Has("game.command") && !cmd.Has("game.commandx") && !cmd.Has("game.other"), "game.command.* is a segment wildcard");
        Assert.True(PermissionSet.Of(new[] { "GAME.Command.Kick" }).Has("game.command.kick"), "case-insensitive");
        Assert.False(PermissionSet.Of(new[] { "game.command.kick" }).Has("game.command.kick.other"), "exact node only");
        // Denials: more specific wins, a tie goes to the denial.
        var s = PermissionSet.Of(new[] { "game.command.*", "-game.command.op" });
        Assert.True(s.Has("game.command.kick") && !s.Has("game.command.op"), "deny one under a wildcard");
        var s2 = PermissionSet.Of(new[] { "-game.*", "game.command.time" });
        Assert.True(s2.Has("game.command.time") && !s2.Has("game.command.kick"), "exact grant beats a broader denial");
        var s3 = PermissionSet.Of(new[] { "game.command.time", "-game.command.time" });
        Assert.False(s3.Has("game.command.time"), "tie: denial wins");
        Assert.True(PermissionNodes.Match("*", "a") == 0 && PermissionNodes.Match("game.*", "game.x") == 2 && PermissionNodes.Match("game.x", "game.x") == 5, "specificity");
        foreach (var ok in new[] { "*", "game.*", "my-mod.command.tanz", "-game.command.op", "a_b.c1" })
            Assert.True(PermissionNodes.IsValid(ok), $"valid {ok}");
        foreach (var bad in new[] { "", "game..x", "game.*.x", "gäme.x", "game x", "*.game", ".", "game." })
            Assert.False(PermissionNodes.IsValid(bad), $"invalid {bad}");
        Assert.False(PermissionSet.None.Has("game.command.help"), "none");
    }

    static void Inheritance()
    {
        var cfg = new PermissionConfig();
        cfg.Groups["builder"] = new PermissionGroup { Inherits = new() { "moderator" }, Permissions = new() { "game.command.give", "-game.command.kick" } };
        cfg.Groups["loop1"] = new PermissionGroup { Inherits = new() { "loop2" }, Permissions = new() { "x.a" } };
        cfg.Groups["loop2"] = new PermissionGroup { Inherits = new() { "loop1" }, Permissions = new() { "x.b" } };
        cfg.Players[IdUdo] = new PlayerPermissions { Groups = new() { "builder", "loop1" }, Permissions = new() { "game.command.save" } };
        cfg.Players[IdMia] = new PlayerPermissions { Groups = new() { "moderator" }, Permissions = new() { "-game.command.say" } };
        cfg.Normalize();
        Assert.True(cfg.Groups.ContainsKey("default") && cfg.Groups.ContainsKey("moderator") && cfg.Groups.ContainsKey("admin"), "built-in groups added");

        var nobody = cfg.Resolve(IdAlma, false);
        Assert.True(nobody.Has("game.command.help") && nobody.Has("game.command.players") && !nobody.Has("game.command.kick"), "default group for everybody");
        var udo = cfg.Resolve(IdUdo, false);
        Assert.True(udo.Has("game.command.give") && udo.Has("game.command.time") && udo.Has("game.command.help"), "builder inherits moderator and default");
        Assert.False(udo.Has("game.command.kick"), "builder's own denial beats the inherited grant");
        Assert.True(udo.Has("game.command.save"), "player node");
        Assert.True(udo.Has("x.a") && udo.Has("x.b"), "inheritance cycle resolved once");
        Assert.True(udo.Groups.SequenceEqual(new[] { "builder", "moderator", "default", "loop1", "loop2" }), $"group order {string.Join(",", udo.Groups)}");
        var mia = cfg.Resolve(IdMia, false);
        Assert.True(mia.Has("game.command.kick") && !mia.Has("game.command.say"), "a player's own denial beats the group");
        var legacy = cfg.Resolve(IdAlma, true);
        Assert.True(legacy.Has("game.command.op") && legacy.Has("mymod.command.x") && legacy.Groups.Contains("admin"), "legacy admins list = admin group (*)");
        Assert.True(cfg.ResolveGroup("moderator").Has("game.command.kick") && !cfg.ResolveGroup("moderator").Has("game.command.ban"), "moderator cannot ban");
    }

    static void ConfigRoundTrip()
    {
        string dir = Program.NewTempFolder("perm");
        string path = Path.Combine(dir, ServerConfig.FileName);
        File.WriteAllText(path, "{ \"admins\": [], \"permissions\": { \"groups\": { \"Builder\": { \"inherits\": [\"moderator\"], \"permissions\": [\"game.command.give\", \"bad node!\"] } }, " +
                                "\"players\": { \"" + IdUdo + "\": { \"groups\": [\"builder\"] }, \"no pe!\": { \"groups\": [\"admin\"] } } } }");
        var admin = ServerAdmin.Load(path);
        Assert.True(admin.Errors.Count == 0, string.Join(";", admin.Errors));
        var g = admin.Config.Permissions.Groups["builder"];
        Assert.True(g.Permissions.SequenceEqual(new[] { "game.command.give" }), "invalid node dropped, key lower case");
        Assert.True(admin.Config.Permissions.Groups.ContainsKey("admin") && !admin.Config.Permissions.Players.ContainsKey("no pe!"), "defaults added, invalid player ids dropped");
        Assert.True(admin.Resolve(IdUdo).Has("game.command.time"), "builder via moderator");

        Assert.True(admin.Grant(IdMia, "Mia", "@moderator") == null, "grant group");
        Assert.True(admin.Grant(IdMia, "Mia", "game.command.give") == null, "grant node");
        Assert.True(admin.Grant(IdMia, "Mia", "@nope") != null && admin.Grant(IdMia, "Mia", "kaputt node") != null, "bad grants refused");
        Assert.True(admin.Grant(IdMia, "Mia", "@moderator")?.Contains("Schon") == true, "twice");
        var again = ServerAdmin.Load(path);
        Assert.True(again.Resolve(IdMia).Has("game.command.give") && again.Resolve(IdMia).Has("game.command.kick"), "stored in server.json");
        Assert.True(again.Config.Permissions.Players[IdMia].Name == "Mia", "name kept for readers");
        Assert.True(again.Revoke(IdMia, "@moderator") == null && !again.Resolve(IdMia).Has("game.command.kick"), "revoke group");
        Assert.True(again.Revoke(IdMia, "game.command.give") == null && !again.Config.Permissions.Players.ContainsKey(IdMia), "revoke node; empty entry removed");
        Assert.True(again.Revoke(IdMia, "game.command.give") != null, "revoke unknown");
        // /op = admin group; /deop clears both ways of being admin.
        Assert.True(again.Op(IdUdo) && again.InAdminGroup(IdUdo), "op");
        again.Grant(IdUdo, "Udo", "@admin");
        Assert.True(again.Deop(IdUdo) && !again.InAdminGroup(IdUdo), "deop clears list and group");
    }

    // ---------------------------------------------------------------- registry

    static void Registry()
    {
        var r = new CommandRegistry();
        foreach (var c in AdminCommands.BuiltIns()) Assert.True(r.Register(c) == null, $"built-in {c.Name}");
        Assert.True(r.Find("/HELP")?.Name == "help" && r.Find("?")?.Name == "help" && r.Find("hilfe") == null && r.Find("wetter") == null && r.Find("fly") == null, "names and aliases");
        Assert.True(r.All.All(c => c.Permission == "game.command." + c.Name || c.Permission == "game.command.permissions" /* 0.49: */ || c.Name is "allow" or "deny" && c.Permission == "game.command.kick" || c.Name == "w" && c.Permission == "game.command.help"), "built-in nodes");
        Assert.True(r.All.All(c => c.Description.Length > 0 && c.Usage.StartsWith("/")), "every command has usage and description");
        Assert.True(r.Register(new CommandSpec { Name = "tanz", Owner = "tanzmod", Description = "Tanzen", Aliases = new[] { "dance" } }) == null, "mod command");
        Assert.Equal("tanzmod.command.tanz", r.Find("dance")?.Permission, "default mod node");
        Assert.True(r.Register(new CommandSpec { Name = "x", Owner = "tanzmod", Permission = "game.command.x" })?.Contains("tanzmod.") == true, "mods stay in their namespace");
        Assert.True(r.Register(new CommandSpec { Name = "kick", Owner = "tanzmod" })?.Contains("gibt es schon") == true, "no stealing built-ins");
        Assert.True(r.Register(new CommandSpec { Name = "salsa", Owner = "tanzmod", Aliases = new[] { "time" } })?.Contains("gibt es schon") == true, "no stealing aliases");
        Assert.True(r.Register(new CommandSpec { Name = "bad name" }) != null && r.Register(new CommandSpec { Name = "" }) != null, "bad names");
        Assert.Equal(1, r.UnregisterOwner("tanzmod"), "unregister mod");
        Assert.True(r.Find("dance") == null, "aliases gone");

        // The authority: Udo (default) cannot run or see /kick; the refusal is German and nothing happens.
        var (a, s, c2, _) = Server();
        Assert.False(a.Chat.CommandsFor(6).Any(x => x.Name == "kick"), "kick hidden for Udo");
        Assert.True(a.Chat.CommandsFor(7).Any(x => x.Name == "kick") && !a.Chat.CommandsFor(7).Any(x => x.Name == "ban"), "moderator Mia: kick, no ban");
        a.Handle(6, new ChatCommand("/kick Mia"));
        var reply = s.ChatTo(6).Last();
        Assert.True(reply.Kind == ChatKind.Error && reply.Text.StartsWith("Dazu fehlen dir die Rechte") && c2.Kicks.Count == 0, $"refused: {reply.Text}");
        a.Handle(7, new ChatCommand("/ban Udo"));
        Assert.True(s.ChatTo(7).Last().Kind == ChatKind.Error && c2.Kicks.Count == 0, "moderator cannot ban");
        a.Handle(7, new ChatCommand("/kick Udo laut"));
        Assert.True(c2.Kicks.SequenceEqual(new[] { 6 }), "moderator kicks");
        a.Handle(5, new ChatCommand("/flieg"));
        Assert.Equal(AdminText.Unknown, s.ChatTo(5).Last().Text, "unknown command");
    }

    static void Completion()
    {
        var (a, s, _, _) = Server();
        var udo = a.Chat.CommandListFor(6).Commands;
        var alma = a.Chat.CommandListFor(5);
        var names = new[] { "Alma", "Udo", "Mia", "Anna Lena" };
        IEnumerable<string> Values(string key) => key switch
        {
            Completers.Player => names,
            Completers.Weather => Completers.WeatherKeys,
            Completers.Item => new[] { "bread", "berries", "wood" },
            Completers.Command => udo.Select(c => c.Name),
            _ => alma.Values.TryGetValue(key, out var v) ? v : Enumerable.Empty<string>(),
        };
        Assert.True(ChatCompletion.Complete("/", udo, Values).Select(x => x.Label).SequenceEqual(new[] { "/help", "/perms", "/players", "/w", "/waypoint" }), "Udo sees only his commands (0.32: + the public /waypoint): " + string.Join(",", ChatCompletion.Complete("/", udo, Values).Select(x => x.Label)));
        Assert.True(ChatCompletion.Complete("/k", udo, Values).Count == 0, "no /kick for Udo");
        Assert.True(ChatCompletion.Complete("/k", alma.Commands, Values).Select(x => x.Line).SequenceEqual(new[] { "/kick " }), "Alma: /kick");
        Assert.True(ChatCompletion.Complete("/lis", udo, Values).Single().Line == "/list ", "alias completes");
        var players = ChatCompletion.Complete("/kick A", alma.Commands, Values);
        Assert.True(players.Select(x => x.Line).SequenceEqual(new[] { "/kick Alma ", "/kick \"Anna Lena\" " }), "player names, quoted with spaces: " + string.Join("|", players.Select(x => x.Line)));
        Assert.True(ChatCompletion.Complete("/weather ra", alma.Commands, Values).Single().Line == "/weather rain ", "weather keys");
        Assert.True(ChatCompletion.Complete("/give Udo b", alma.Commands, Values).Select(x => x.Label).SequenceEqual(new[] { "berries", "bread" }), "items");
        Assert.True(ChatCompletion.Complete("/give Udo bread ", alma.Commands, Values).Select(x => x.Label).Contains("10"), "fixed options");
        Assert.True(ChatCompletion.Complete("/grant Udo @mod", alma.Commands, Values).Single().Label == "@moderator", "server list of groups");
        Assert.True(ChatCompletion.Complete("/grant Udo game.command.ti", alma.Commands, Values).Single().Label == "game.command.time", "permission nodes");
        Assert.True(ChatCompletion.Complete("/kick Udo Grund ", alma.Commands, Values).Count == 0, "free text has no values");
        Assert.True(ChatCompletion.Complete("hallo", alma.Commands, Values).Count == 0, "plain chat");
        Assert.True(ChatCompletion.Complete("/help ", udo, Values).Select(x => x.Label).SequenceEqual(new[] { "help", "perms", "players", "w", "waypoint" }), "help completes commands");
        Assert.Equal("/kick <player> [reason]", ChatCompletion.Current("/kick U", alma.Commands)?.Usage, "usage of the typed command");
        Assert.False(a.Chat.CommandListFor(6).Values.ContainsKey(Completers.Permission), "no permission list for Udo");
    }

    static void HelpPagination()
    {
        var (a, s, _, _) = Server();
        int all = a.Chat.CommandsFor(5).Count;
        int pages = HelpPages.PageCount(all);
        Assert.True(pages >= 2, $"{all} commands on {pages} pages");
        s.Events.Clear();
        a.Handle(5, new ChatCommand("/help"));
        var lines = s.ChatTo(5);
        Assert.Equal(HelpPages.PerPage + 2, lines.Count, "header, 8 commands, footer");
        Assert.True(lines[0].Text.StartsWith($"Befehle – Seite 1/{pages}"), lines[0].Text);
        Assert.True(lines.Skip(1).Take(HelpPages.PerPage).All(l => l.Parts[0].Click == ChatClick.Suggest && l.Parts[0].Text.StartsWith("/") && l.Parts.Count == 2), "one command per line, click suggests it");
        var footer = lines.Last().Parts;
        Assert.True(footer.Any(p => p.Text == "Weiter »" && p.Click == ChatClick.Run && p.Value == "/help 2"), "next link");
        Assert.True(footer.Any(p => p.Text == "« Zurück" && p.Click == ChatClick.None), "no previous on page 1");
        s.Events.Clear();
        a.Handle(5, new ChatCommand($"/help {pages}"));
        footer = s.ChatTo(5).Last().Parts;
        Assert.True(footer.Any(p => p.Text == "« Zurück" && p.Value == $"/help {pages - 1}") && footer.Any(p => p.Text == "Weiter »" && p.Click == ChatClick.None), "last page");
        s.Events.Clear();
        a.Handle(5, new ChatCommand("/help 99"));
        Assert.True(s.ChatTo(5)[0].Text.StartsWith($"Befehle – Seite {pages}/{pages}"), "page clamped");
        // Udo: one page with his three commands.
        s.Events.Clear();
        a.Handle(6, new ChatCommand("/help"));
        var u = s.ChatTo(6);
        Assert.True(u.Count == 7 && u[0].Text.StartsWith("Befehle – Seite 1/1") /* 0.32: + /waypoint, 0.49: + /w */ && !u.Any(l => l.Text.Contains("/kick")), "Udo's help hides /kick");
        s.Events.Clear();
        a.Handle(6, new ChatCommand("/help kick"));
        Assert.True(s.ChatTo(6).Last().Kind == ChatKind.Error, "details of a hidden command refused");
        s.Events.Clear();
        a.Handle(5, new ChatCommand("/help weather"));
        var d = s.ChatTo(5).Last();
        Assert.True(d.Text.Contains("/weather") && d.Text.Contains("game.command.weather") && d.Text.Contains("/weather") && d.Parts.Any(p => p.Click == ChatClick.Copy), $"details: {d.Text}");
        string console = a.Chat.RunConsole("help");
        Assert.True(console.Split('\n').Length == all + 1 && console.Contains("/restore"), "console: every command, one per line");
    }

    // ---------------------------------------------------------------- components

    static void Components()
    {
        var parts = new ChatBuilder().Text("Hallo ", "gold", bold: true).Url("Wiki", "https://example.org/wiki?a=1", "Zum Wiki")
            .Run("[Hilfe]", "/help 2").Suggest("tippen", "/kick ").Copy("Id", "abc").Build();
        var e = new ChatEvent(0, "Server", ChatParts.PlainText(parts), ChatKind.System, parts);
        var back = RoundTrip(e);
        Assert.True(back != null && back.Parts.Count == 5 && back.Text == "Hallo Wiki[Hilfe]tippenId", "round trip");
        Assert.True(back.Parts[0].Color == "#e0b040" && back.Parts[0].Bold && back.Parts[1].Click == ChatClick.OpenUrl && back.Parts[1].Hover == "Zum Wiki", "fields kept");
        Assert.True(back.Parts[2].Click == ChatClick.Run && back.Parts[3].Click == ChatClick.Suggest && back.Parts[4].Value == "abc", "actions kept");
        var old = RoundTrip(new ChatEvent(3, "Udo", "hallo"));
        Assert.True(old is { Parts: null, Text: "hallo" }, "plain lines still work");
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new CommandMsg(new ChatClickCommand("t1"))), out var cm, out _) && cm is CommandMsg { Command: ChatClickCommand { Token: "t1" } }, "click command");
        var list = new ServerAuthorityList();
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new EventMsg(list.Event)), out var lm, out _) && lm is EventMsg { Event: CommandListEvent l } && l.Commands.Count == list.Event.Commands.Count
            && l.Commands.First(c => c.Name == "give").Args[1].Completer == Completers.Item, "command list round trip");

        var dirty = ChatParts.Clean(new[]
        {
            new ChatPart("böse", Click: ChatClick.OpenUrl, Value: "javascript:alert(1)"),
            new ChatPart("datei", Click: ChatClick.OpenUrl, Value: "file:///C:/x"),
            new ChatPart("zeile\nzwei\u0007", "#12345", Hover: "  "),
            new ChatPart("", Bold: true),
            new ChatPart("lauf", Click: ChatClick.Run, Value: "kein slash"),
            new ChatPart("server", Click: ChatClick.RunAsServer, Value: "tok"),
            new ChatPart("bunt", "#ABC"),
        });
        Assert.True(dirty.Count == 6, "empty part dropped");
        Assert.True(dirty[0].Click == ChatClick.None && dirty[0].Value == null && dirty[1].Click == ChatClick.None, "only http(s) links");
        Assert.True(dirty[2].Text == "zeile zwei" && dirty[2].Color == null && dirty[2].Hover == null, "no control characters, bad colour and empty hover dropped");
        Assert.True(dirty[3].Click == ChatClick.None && dirty[4].Click == ChatClick.None, "run needs a slash; run-as-server only from the server");
        Assert.Equal("#aabbcc", dirty[5].Color, "short colour");
        var many = ChatParts.Clean(Enumerable.Range(0, 100).Select(i => new ChatPart(new string('x', 50))));
        Assert.True(many.Count <= ChatParts.MaxParts && many.Sum(p => p.Text.Length) <= ChatParts.MaxText, "limits");
        Assert.True(ChatParts.IsSafeUrl("http://a.de/x") && !ChatParts.IsSafeUrl("https://a.de/x y") && !ChatParts.IsSafeUrl("ftp://a.de"), "url check");
    }

    static ChatEvent RoundTrip(ChatEvent e) =>
        NetCodec.TryDecode(NetCodec.Encode(new EventMsg(e)), out var m, out string err) && m is EventMsg { Event: ChatEvent c } ? c : throw new AssertException("decode: " + err);

    sealed class ServerAuthorityList
    {
        public readonly CommandListEvent Event = Server().A.Chat.CommandListFor(5);
    }

    static void ServerRun()
    {
        var (a, s, c, _) = Server();
        double now = 1000;
        a.Chat.RealSeconds = () => now;
        Assert.True(a.Chat.ServerRunPart(6, "[Hinauswerfen]", "/kick Mia") == null, "Udo cannot make a server link for /kick");
        var part = a.Chat.ServerRunPart(5, "[Wetter: Regen]", "/weather rain", recipients: new[] { 6 });
        Assert.True(part != null && part.Click == ChatClick.RunAsServer && part.Value.Length > 0, "Alma may");
        a.Chat.SendChat(6, new[] { new ChatPart("Klick: "), part });
        var line = s.ChatTo(6).Last();
        Assert.True(line.Parts[1].Click == ChatClick.RunAsServer, "token survives SendChat");
        a.Clock = new WorldClock(1, 8.0);
        a.Handle(7, new ChatClickCommand(part.Value));
        Assert.True(a.Clock.WeatherOverride == null && s.ChatTo(7).Last().Kind == ChatKind.Error, "Mia was not a recipient");
        a.Handle(6, new ChatClickCommand(part.Value));
        Assert.Equal(WeatherKind.Rain, a.Clock.WeatherOverride, "Udo's click ran it with server rights");
        a.Handle(6, new ChatClickCommand("erfunden"));
        Assert.True(s.ChatTo(6).Last().Text.Contains("abgelaufen"), "unknown token");
        now += ChatDesk.ServerRunSeconds + 1;
        a.Handle(6, new ChatClickCommand(part.Value));
        Assert.True(s.ChatTo(6).Last().Text.Contains("abgelaufen"), "expired");
        // A forged run-as-server part in SendChat loses its action.
        a.Chat.SendChat(6, new[] { new ChatPart("x", Click: ChatClick.RunAsServer, Value: "gefälscht") });
        Assert.True(s.ChatTo(6).Last().Parts[0].Click == ChatClick.None, "forged token dropped");
        // A plain run click is a normal chat line: refused for Udo.
        a.Handle(6, new ChatCommand("/kick Mia"));
        Assert.True(c.Kicks.Count == 0, "run click checks the clicker's rights");
    }

    static void CommandLists()
    {
        var (a, s, _, admin) = Server(Program.NewTempFolder("lists"));
        a.Chat.BroadcastAdmins();
        var udo = s.ListOf(6);
        var mia = s.ListOf(7);
        var alma = s.ListOf(5);
        Assert.True(udo != null && mia != null && alma != null, "every player got a list");
        Assert.True(!udo.Commands.Any(x => x.Name == "kick") && mia.Commands.Any(x => x.Name == "kick") && alma.Commands.Any(x => x.Name == "ban"), "lists differ");
        Assert.True(udo.Groups.SequenceEqual(new[] { "default" }) && mia.Groups.Contains("moderator") && alma.Permissions.Contains("*"), "own groups and nodes");
        Assert.True(alma.Values[Completers.Group].Contains("@moderator"), "admin gets group names");
        s.Events.Clear();
        a.Handle(5, new ChatCommand("/grant Udo game.command.time"));
        Assert.True(s.ChatTo(5).Last().Kind == ChatKind.System && admin.Resolve(IdUdo).Has("game.command.time"), "grant");
        Assert.True(s.ListOf(6)?.Commands.Any(x => x.Name == "time") == true, "Udo's list updated at once");
        a.Handle(6, new ChatCommand("/time 10:00"));
        Assert.True(s.ChatTo(6).Last().Kind == ChatKind.System, "Udo may now set the time");
        a.Handle(5, new ChatCommand("/revoke Udo game.command.time"));
        a.Handle(6, new ChatCommand("/time 11:00"));
        Assert.True(s.ChatTo(6).Last().Kind == ChatKind.Error, "revoked");
        a.Handle(6, new ChatCommand("/perms"));
        Assert.True(s.ChatTo(6).Last().Text.Contains("default"), "own /perms");
        a.Handle(6, new ChatCommand("/perms Alma"));
        Assert.True(s.ChatTo(6).Last().Kind == ChatKind.Error, "others need game.command.permissions");
        a.Handle(5, new ChatCommand("/grant Mia @admin"));
        Assert.True(a.Chat.IsAdmin(7) && s.Events.Select(x => x.Event).OfType<AdminStateEvent>().Last().Admins.Contains(7), "group admin = admin");
        a.Handle(5, new ChatCommand("/players"));
        Assert.True(s.ChatTo(5).Last().Text.Contains("Mia #7 (Admin)") && s.ChatTo(5).Last().Text.Contains("Udo #6 ["), "roles in /players");
        // The owner of a single-player world has everything; without server.json others are default players.
        var sp = new GameAuthority(new WorldChanges(1), new PileStore(), new NoNodes()) { Sink = new Sink() };
        sp.AddPlayer(NetConst.HostNetId, null, 0, 0);
        Assert.True(sp.Chat.Can(NetConst.HostNetId, "anything.at.all") && sp.Chat.CommandsFor(NetConst.HostNetId).Count == AdminCommands.BuiltIns().Count + 1, "owner has * (0.32: built-ins + /waypoint)");
        sp.AddPlayer(2, null, 0, 0);
        Assert.True(sp.Chat.CommandsFor(2).Count == 5, "guest without server.json: default group (0.32: + /waypoint, 0.49: + /w)");
    }

    static void ScriptCommands()
    {
        var (a, s, _, _) = Server();
        a.AllowDebugCommands = true;
        var unit = a.Scripts.Load(new[]
        {
            new ScriptSource
            {
                ModId = "tanzmod", ModName = "Tanz-Mod", File = "tanz.lua", Code = @"
game.register_command({ name = 'tanz', description = 'Lässt dich tanzen', usage = '/tanz [Stil]', aliases = { 'dance' }, public = true,
  args = { { name = 'Stil', options = { 'wild', 'ruhig' }, optional = true } } },
  function(player, args)
    game.chat({ { text = player.name .. ' tanzt ', color = 'gold' }, { text = args[1] or 'normal', bold = true, hover = 'Stil', click = 'suggest', value = '/tanz wild' } })
    return 'Du tanzt.'
  end)
game.register_command({ name = 'geheim', description = 'Nur mit Recht' }, function(p, a) return 'ok' end)
ok = pcall(game.register_command, { name = 'boese', permission = 'game.command.boese' }, function() end)
" },
        }).Single();
        Assert.False(unit.Disabled, unit.Error ?? "");
        Assert.True(a.Chat.Commands.Find("dance")?.Permission == "tanzmod.command.tanz" && a.Chat.Commands.Find("geheim")?.Permission == "tanzmod.command.geheim", "registered in the mod namespace");
        Assert.True(a.Chat.Commands.Find("boese") == null, "foreign namespace refused");
        Assert.True(a.Chat.CommandsFor(6).Any(x => x.Name == "tanz") && !a.Chat.CommandsFor(6).Any(x => x.Name == "geheim"), "public vs. permission");
        Assert.True(a.Chat.CommandsFor(5).Any(x => x.Name == "geheim"), "admin (*) has mod nodes");
        s.Events.Clear();
        a.Handle(6, new ChatCommand("/tanz wild"));
        var all = s.Events.Where(x => x.To == -1).Select(x => x.Event).OfType<ChatEvent>().LastOrDefault();
        Assert.True(all != null && all.Text == "Udo tanzt wild" && all.Parts[1].Click == ChatClick.Suggest && all.Parts[0].Color == "#e0b040", $"rich chat from the script: {all?.Text}");
        Assert.Equal("Du tanzt.", s.ChatTo(6).Last().Text, "reply");
        a.Handle(6, new ChatCommand("/geheim"));
        Assert.True(s.ChatTo(6).Last().Kind == ChatKind.Error, "refused without tanzmod.command.geheim");
        a.Handle(5, new ChatCommand("/grant Udo -tanzmod.command.tanz"));
        a.Handle(6, new ChatCommand("/tanz"));
        Assert.True(s.ChatTo(6).Last().Kind == ChatKind.Error, "a denial switches a public command off");
        a.Scripts.Unload("tanzmod");
        Assert.True(a.Chat.Commands.Find("tanz") == null, "commands go with the scripts");
    }
}
