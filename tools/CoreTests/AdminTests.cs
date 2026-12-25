using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.19 (stage 48): world backups (rotation, atomic write, restore), damaged-save detection, server config, admin permission checks.</summary>
public static class AdminTests
{
    public static void Register(Action<string, Action> add)
    {
        add("backups: a backup holds every world file (not backups/, not temp files) and is listed with version and name", BackupContent);
        add("backups: rotation keeps the newest K automatic backups, other kinds keep their own five", Rotation);
        add("backups: restore copies the backup back and backs the current state up first", Restore);
        add("backups: truncated JSON, a broken .json.gz and a missing metadata.json are found; the newest healthy backup is offered", Corrupt);
        add("backups: version comparison for the backup before an update", Versions);
        add("admin: server.json round trip with defaults for missing fields, bans persist", ConfigAndBans);
        add("admin: command parser, quotes, aliases, permission table", Parser);
        add("admin: a non-admin is refused (German), an admin kicks and bans, the console is always admin", Permissions);
        add("admin: /op and /deop change the roles and the admin list event", OpDeop);
        add("admin51: a mistyped name is no player: /ban, /op and /grant refuse it", UnknownName);
        add("admin: /time, /weather and /say run through the authority; plain chat goes to everybody", TimeWeatherSay);
    }

    static string NewWorld(string name = "World_001")
    {
        string root = Program.NewTempFolder("backup");
        string w = Path.Combine(root, name);
        Directory.CreateDirectory(Path.Combine(w, "players"));
        Directory.CreateDirectory(Path.Combine(w, "chunks"));
        Directory.CreateDirectory(Path.Combine(w, "entities"));
        Directory.CreateDirectory(Path.Combine(w, "factions")); // empty folder must survive a restore
        File.WriteAllText(Path.Combine(w, "metadata.json"), "{ \"name\": \"Ä Testwelt\", \"gameVersion\": \"0.18.0\" }");
        File.WriteAllText(Path.Combine(w, "world_config.json"), "{ \"seed\": 5 }");
        File.WriteAllText(Path.Combine(w, "players", "local.json"), "{ \"playerX\": 1 }");
        File.WriteAllText(Path.Combine(w, "entities", "buildings.json"), "{ \"buildings\": [] }");
        WriteGz(Path.Combine(w, "chunks", "r_0_0.json.gz"), "{ \"nodes\": {} }");
        File.WriteAllText(Path.Combine(w, "entities", "half.json.tmp"), "{ broken");
        return w;
    }

    static void WriteGz(string path, string text)
    {
        using var f = File.Create(path);
        using var gz = new GZipStream(f, CompressionLevel.Fastest);
        var bytes = Encoding.UTF8.GetBytes(text);
        gz.Write(bytes, 0, bytes.Length);
    }

    static void BackupContent()
    {
        string w = NewWorld();
        var (b, removed) = WorldBackups.Create(w, WorldBackups.Manual, 3, new DateTime(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc));
        Assert.Equal(0, removed, "nothing removed");
        Assert.True(File.Exists(b.Path) && b.FileName == "20261205-100000-000_manuell.zip", $"name {b.FileName}");
        Assert.True(!Directory.EnumerateFiles(WorldBackups.BackupFolder(w), "*.tmp").Any(), "no temp file left");
        using (var zip = ZipFile.OpenRead(b.Path))
        {
            var names = zip.Entries.Select(e => e.FullName).ToList();
            foreach (var must in new[] { "metadata.json", "world_config.json", "players/local.json", "entities/buildings.json", "chunks/r_0_0.json.gz", "factions/" })
                Assert.True(names.Contains(must), $"backup holds {must}: {string.Join(",", names)}");
            Assert.False(names.Any(n => n.EndsWith(".tmp") || n.StartsWith("backups")), "no temp files, no backups in backups");
        }
        var list = WorldBackups.List(w);
        Assert.Equal(1, list.Count, "listed");
        Assert.Equal("0.18.0", list[0].GameVersion, "version from metadata");
        Assert.Equal("Ä Testwelt", list[0].WorldName, "world name (umlaut)");
        Assert.Equal(WorldBackups.Manual, list[0].Reason, "reason");
        Assert.True(list[0].Bytes > 0, "size");
        Assert.Equal(new DateTime(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc), list[0].CreatedUtc, "time from the name");
        // A second backup in the same millisecond gets its own name.
        var (b2, _) = WorldBackups.Create(w, WorldBackups.Manual, 3, new DateTime(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc));
        Assert.True(b2.FileName != b.FileName, "unique names");
    }

    static void Rotation()
    {
        string w = NewWorld();
        var t0 = new DateTime(2026, 12, 5, 8, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < 6; i++) WorldBackups.Create(w, i == 5 ? WorldBackups.Shutdown : WorldBackups.Auto, 3, t0.AddMinutes(i));
        for (int i = 0; i < 7; i++) WorldBackups.Create(w, WorldBackups.Manual, 3, t0.AddHours(1).AddMinutes(i));
        WorldBackups.Create(w, WorldBackups.BeforeUpdate, 3, t0.AddHours(2));
        var list = WorldBackups.List(w, withDetails: false);
        var rotating = list.Where(b => WorldBackups.IsRotating(b.Reason)).ToList();
        Assert.Equal(3, rotating.Count, "three automatic backups kept");
        Assert.True(rotating[0].Reason == WorldBackups.Shutdown && rotating[2].CreatedUtc == t0.AddMinutes(3), "the newest ones stay");
        Assert.Equal(WorldBackups.SpecialKept, list.Count(b => b.Reason == WorldBackups.Manual), "manual backups keep five");
        Assert.Equal(1, list.Count(b => b.Reason == WorldBackups.BeforeUpdate), "before-update backup untouched by the rotation");
        Assert.True(list.Select(b => b.FileName).OrderByDescending(n => n, StringComparer.Ordinal).SequenceEqual(list.Select(b => b.FileName)), "newest first");
        // A smaller limit removes more at the next rotation.
        int removed = WorldBackups.Rotate(w, 1);
        Assert.Equal(2, removed, "two removed with keep 1");
    }

    static void Restore()
    {
        string w = NewWorld();
        var (b, _) = WorldBackups.Create(w, WorldBackups.Auto, 5, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.WriteAllText(Path.Combine(w, "players", "local.json"), "{ \"playerX\": 99 }");
        File.WriteAllText(Path.Combine(w, "entities", "new.json"), "{}");
        Directory.Delete(Path.Combine(w, "factions"));
        var safety = WorldBackups.Restore(w, b.Path, 5);
        Assert.Equal("{ \"playerX\": 1 }", File.ReadAllText(Path.Combine(w, "players", "local.json")), "old player file back");
        Assert.False(File.Exists(Path.Combine(w, "entities", "new.json")), "files newer than the backup are gone");
        Assert.True(Directory.Exists(Path.Combine(w, "factions")), "empty folders come back");
        Assert.Equal(WorldBackups.BeforeRestore, safety.Reason, "safety backup first");
        using (var zip = ZipFile.OpenRead(safety.Path))
        {
            using var r = new StreamReader(zip.GetEntry("players/local.json")!.Open());
            Assert.Equal("{ \"playerX\": 99 }", r.ReadToEnd(), "the safety backup holds the replaced state");
        }
        Assert.True(File.Exists(b.Path), "restored backup kept");
        Assert.False(Directory.Exists(Path.Combine(w, ".restore")), "no staging folder left");
        Assert.Equal(0, WorldBackups.CheckWorld(w).Count, "healthy after restore");
        // A backup of another world is refused.
        string other = NewWorld("World_002");
        bool refused = false;
        try { WorldBackups.Restore(other, b.Path, 5); }
        catch (InvalidOperationException) { refused = true; }
        Assert.True(refused, "foreign backup refused");
    }

    static void Corrupt()
    {
        string w = NewWorld();
        Assert.Equal(0, WorldBackups.CheckWorld(w).Count, $"healthy: {string.Join("; ", WorldBackups.CheckWorld(w))}");
        var (good, _) = WorldBackups.Create(w, WorldBackups.Auto, 5, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        // Truncated JSON (a crash in the middle of a write without the atomic path).
        string bpath = Path.Combine(w, "entities", "buildings.json");
        string text = File.ReadAllText(bpath);
        File.WriteAllText(bpath, text[..(text.Length / 2)]);
        // Truncated gzip region file.
        string cpath = Path.Combine(w, "chunks", "r_0_0.json.gz");
        var bytes = File.ReadAllBytes(cpath);
        File.WriteAllBytes(cpath, bytes.Take(bytes.Length / 2).ToArray());
        File.WriteAllText(Path.Combine(w, "players", "empty.json"), "");
        var problems = WorldBackups.CheckWorld(w);
        Assert.True(problems.Any(p => p.StartsWith("entities/buildings.json: unlesbares JSON")), $"truncated JSON found: {string.Join("; ", problems)}");
        Assert.True(problems.Any(p => p.StartsWith("chunks/r_0_0.json.gz:")), "broken gzip found");
        Assert.True(problems.Any(p => p.StartsWith("players/empty.json: leer")), "empty file found");

        // A broken backup after the good one: the newest healthy one is the good one.
        var (bad, _) = WorldBackups.Create(w, WorldBackups.Auto, 5, new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        Assert.True(WorldBackups.CheckZip(bad.Path).Count > 0, "the backup of the damaged state is damaged too");
        Assert.Equal(good.FileName, WorldBackups.NewestHealthy(w)?.FileName, "newest healthy backup offered");
        File.WriteAllBytes(Path.Combine(WorldBackups.BackupFolder(w), "20270101-000000-000_auto.zip"), new byte[] { 1, 2, 3 });
        Assert.Equal(good.FileName, WorldBackups.NewestHealthy(w)?.FileName, "an unreadable zip is skipped");
        WorldBackups.Restore(w, good.Path, 5);
        Assert.Equal(0, WorldBackups.CheckWorld(w).Count, "healthy again after restoring the offered backup");

        File.Delete(Path.Combine(w, "metadata.json"));
        Assert.True(WorldBackups.CheckWorld(w).Any(p => p == "metadata.json: fehlt"), "missing metadata found");
    }

    static void Versions()
    {
        Assert.True(WorldBackups.IsOlder("0.18.0", "0.19.0"), "0.18 < 0.19");
        Assert.True(WorldBackups.IsOlder("0.9.0", "0.19.0"), "numeric, not text order");
        Assert.False(WorldBackups.IsOlder("0.19.0", "0.19.0"), "same");
        Assert.False(WorldBackups.IsOlder("0.20.0", "0.19.0"), "newer");
        Assert.True(WorldBackups.IsOlder("0.18.0-beta", "0.19.0"), "suffix ignored");
        Assert.False(WorldBackups.IsOlder("", "0.19.0"), "unknown = no backup");
    }

    static void ConfigAndBans()
    {
        string dir = Program.NewTempFolder("server config ä");
        string path = Path.Combine(dir, ServerConfig.FileName);
        File.WriteAllText(path, "{ \"port\": 7788, \"admins\": [\"a0000000000000000000000000000001\", \"local\"], // comment\n \"pauseWhenEmpty\": true, }");
        var cfg = ServerConfig.Load(path, out string error);
        Assert.True(error == null, $"no error: {error}");
        Assert.Equal(7788, cfg.Port, "port read");
        Assert.True(cfg.PauseWhenEmpty, "pauseWhenEmpty read");
        Assert.Equal(1, cfg.Admins.Count, "invalid admin id dropped");
        Assert.Equal(NetConst.MaxPlayers, cfg.MaxPlayers, "default max players");
        Assert.Equal(10, cfg.BackupsKept, "default backups kept");
        cfg.Motd = "Hallo Grüße";
        cfg.Save(path);
        var again = ServerConfig.Load(path, out _);
        Assert.Equal("Hallo Grüße", again.Motd, "round trip (umlauts)");
        File.WriteAllText(path, "{ \"port\": ");
        var broken = ServerConfig.Load(path, out string e2);
        Assert.True(e2 != null && broken.Port == NetConst.DefaultPort, "unreadable file: defaults and an error");

        var admin = ServerAdmin.Load(Path.Combine(dir, "fresh.json"));
        admin.Ban(new BanEntry("b0000000000000000000000000000002", "Udo", "Spam", "Alma", DateTime.UtcNow));
        var reread = ServerAdmin.Load(Path.Combine(dir, "fresh.json"));
        Assert.True(reread.BanText("b0000000000000000000000000000002")?.Contains("gesperrt") == true, "ban persisted (German text)");
        Assert.True(reread.BanText("B0000000000000000000000000000002") != null, "case-insensitive id");
        Assert.True(reread.Bans.Match("udo") != null, "match by name");
        Assert.True(reread.Unban("b0000000000000000000000000000002") && ServerAdmin.Load(Path.Combine(dir, "fresh.json")).Bans.Entries.Count == 0, "unban persisted");

        var pw = new ServerAdmin(new ServerConfig { Password = "geheim" });
        // 0.42: a missing or wrong password is asked for, the fifth wrong one refuses the join.
        Assert.True(pw.CheckPassword(null, 0, out bool w0) == JoinPassword.Verdict.Ask && !w0, "no password: asked, not wrong");
        Assert.True(pw.CheckPassword("falsch", 0, out bool w1) == JoinPassword.Verdict.Ask && w1, "wrong password: asked again");
        Assert.True(pw.CheckPassword("falsch", JoinPassword.MaxTries - 1, out _) == JoinPassword.Verdict.Refuse, "too many wrong passwords");
        Assert.True(pw.CheckPassword("geheim", 3, out _) == JoinPassword.Verdict.Accept, "right password");
        Assert.True(new ServerAdmin(new ServerConfig()).CheckPassword(null, 0, out _) == JoinPassword.Verdict.Accept, "no password set");
        Assert.True(JoinPassword.Key("Example.ORG ", 7777) == "example.org:7777" && JoinPassword.Key("::1", 7777) == "[::1]:7777", "password keys");
        Assert.True(NetCodec.TryDecode(NetCodec.Encode(new PasswordAskMsg(true, 42, 3)), out var ask, out _) && ask is PasswordAskMsg { Wrong: true, Seconds: 42, TriesLeft: 3 }, "password ask round trip");
    }

    static void Parser()
    {
        Assert.True(AdminCommands.Tokenize("  /kick \"Udo Meier\" zu   laut ").SequenceEqual(new[] { "/kick", "Udo Meier", "zu", "laut" }), "quotes");
        Assert.Equal("kick", AdminCommands.NameOf("/KICK Udo"), "case");
        Assert.Equal("save", AdminCommands.NameOf("/SAVE"), "any case");
        Assert.Equal("help", AdminCommands.NameOf("/help"), "help");
        Assert.True(AdminCommands.NameOf("hallo /kick") == null, "plain chat");
        Assert.True(AdminCommands.Check("kick", false)?.StartsWith("Dazu fehlen dir die Rechte") == true, "kick needs admin");
        Assert.True(AdminCommands.Check("players", false) == null && AdminCommands.Check("help", false) == null, "players and help for all");
        Assert.Equal(AdminText.Unknown, AdminCommands.Check("fly", true), "unknown command");
        foreach (var cmd in new[] { "kick", "ban", "unban", "save", "backup", "restore", "time", "weather", "say", "op", "deop" })
            Assert.True(AdminCommands.NeedsAdmin(cmd), $"{cmd} is admin only");
        var players = new List<PlayerInfo> { new(5, "a0000000000000000000000000000001", "Alma", 1), new(6, "b0000000000000000000000000000002", "Udo", 2), new(7, "c0000000000000000000000000000003", "Uwe", 3) };
        Assert.Equal(6, AdminCommands.FindPlayer(players, "udo").Player?.NetId ?? -1, "by name");
        Assert.Equal(7, AdminCommands.FindPlayer(players, "#7").Player?.NetId ?? -1, "by #id");
        Assert.Equal(5, AdminCommands.FindPlayer(players, "a0000000000000000000000000000001").Player?.NetId ?? -1, "by player id");
        Assert.True(AdminCommands.FindPlayer(players, "U").Problem?.Contains("mehrere") == true, "ambiguous prefix");
        Assert.True(AdminCommands.FindPlayer(players, "Zoe").Problem?.StartsWith("Kein Spieler") == true, "unknown");
    }

    // ---------------------------------------------------------------- authority

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((-1, e));
        public List<ChatEvent> ChatTo(int netId) => Events.Where(x => x.To == netId || x.To == -1).Select(x => x.Event).OfType<ChatEvent>().ToList();
    }

    sealed class FakeControl : IServerControl
    {
        public List<PlayerInfo> List = new();
        public List<(int NetId, string Text)> Kicks = new();
        public int Saves, Backups;
        public bool IsDedicated { get; set; } = true;
        public IReadOnlyList<PlayerInfo> Players => List;
        public bool Kick(int netId, string text)
        {
            if (List.RemoveAll(p => p.NetId == netId) == 0) return false;
            Kicks.Add((netId, text));
            return true;
        }
        public string Save() { Saves++; return "Welt gespeichert."; }
        public string Backup() { Backups++; return "Sicherung angelegt."; }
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

    const string IdAlma = "a0000000000000000000000000000001", IdUdo = "b0000000000000000000000000000002";

    static (GameAuthority A, Sink S, FakeControl C, ServerAdmin Admin) Server(string dir = null)
    {
        var sink = new Sink();
        var a = new GameAuthority(new WorldChanges(1), new PileStore(), new NoNodes()) { Sink = sink };
        string cfgPath = dir == null ? null : Path.Combine(dir, ServerConfig.FileName);
        var admin = new ServerAdmin(new ServerConfig { Admins = new List<string> { IdAlma } }, cfgPath, new BanList(), dir == null ? null : Path.Combine(dir, ServerConfig.BansFileName));
        var c = new FakeControl();
        a.Chat.Admin = admin;
        a.Chat.Control = c;
        foreach (var (net, id, name) in new[] { (5, IdAlma, "Alma"), (6, IdUdo, "Udo") })
        {
            a.AddPlayer(net, null, 0, 0);
            a.SetPlayerId(net, id);
            c.List.Add(new PlayerInfo(net, id, name, 0));
        }
        return (a, sink, c, admin);
    }

    static void UnknownName()
    {
        string dir = Program.NewTempFolder("admin51");
        var (a, _, _, admin) = Server(dir);
        int admins = admin.Config.Admins.Count, players = admin.Config.Permissions.Players.Count;
        foreach (string cmd in new[] { "ban Niemand", "op Niemand", "grant Niemand game.command.time" })
            Assert.True(a.Chat.RunConsole(cmd).Contains("Niemand"), cmd + ": the reply names what was not found");
        Assert.True(admin.Bans.Entries.Count == 0, "nobody banned");
        Assert.True(admin.Config.Admins.Count == admins && admin.Config.Permissions.Players.Count == players, "nobody got rights");
        const string id = "c0000000000000000000000000000051";
        a.Chat.RunConsole("ban " + id);
        Assert.True(admin.BanText(id) != null, "a player id still can be banned before its first join");
        a.Chat.RunConsole("unban");
        Assert.True(admin.BanText(id) != null, "/unban without a name lifts no ban");
        admin.Config.Admins.Add("Vertippt"); // entered by an older version
        a.Chat.RunConsole("deop Vertippt");
        Assert.False(admin.IsAdminId("Vertippt"), "and an old wrong entry can be removed");
    }

    static void Permissions()
    {
        string dir = Program.NewTempFolder("admin");
        var (a, s, c, admin) = Server(dir);
        Assert.True(a.Chat.IsAdmin(5) && !a.Chat.IsAdmin(6), "roles from server.json");
        Assert.True(a.Chat.IsAdmin(ChatDesk.ConsoleNetId), "console is admin");
        Assert.False(a.Chat.IsAdmin(NetConst.HostNetId), "no host player on a dedicated server");

        // Udo (no admin) tries every admin command: all refused in German, nothing happens.
        foreach (var cmd in new[] { "/kick Alma", "/ban Alma", "/save", "/backup", "/time 12:00", "/weather rain", "/say hi", "/op Udo", "/unban x", "/restore" })
        {
            s.Events.Clear();
            a.Handle(6, new ChatCommand(cmd));
            var reply = s.ChatTo(6).LastOrDefault();
            Assert.True(reply?.Kind == ChatKind.Error && reply.Text.StartsWith("Dazu fehlen dir die Rechte"), $"{cmd} refused: {reply?.Text}");
            Assert.False(s.Events.Any(e => e.To == 5), $"{cmd}: Alma gets nothing");
        }
        Assert.True(c.Kicks.Count == 0 && c.Saves == 0 && c.Backups == 0 && admin.Bans.Entries.Count == 0 && !admin.IsAdminId(IdUdo), "nothing changed");
        s.Events.Clear();
        a.Handle(6, new ChatCommand("/players"));
        Assert.True(s.ChatTo(6).Last().Text.Contains("Alma #5 (Admin)") && !s.ChatTo(6).Last().Text.Contains(IdUdo), "players for everybody (ids only for admins)");

        // Alma (admin): save, kick with a reason, ban.
        a.Handle(5, new ChatCommand("/save"));
        Assert.Equal(1, c.Saves, "admin saves");
        a.Handle(5, new ChatCommand("/kick Udo zu laut"));
        Assert.True(c.Kicks.Count == 1 && c.Kicks[0].NetId == 6 && c.Kicks[0].Text == "Du wurdest vom Server geworfen. Grund: zu laut", $"kick text: {c.Kicks.FirstOrDefault().Text}");
        Assert.True(s.Events.Any(e => e.To == -1 && e.Event is ChatEvent { Kind: ChatKind.Server } ce && ce.Text.Contains("Udo wurde vom Server geworfen")), "everybody hears it");
        c.List.Add(new PlayerInfo(6, IdUdo, "Udo", 0)); // rejoined
        a.Handle(5, new ChatCommand("/ban #6 Spam"));
        Assert.True(c.Kicks.Count == 2 && c.Kicks[1].Text.Contains("gesperrt"), "ban kicks");
        Assert.True(admin.BanText(IdUdo)?.Contains("Spam") == true, "banned with reason");
        Assert.True(ServerAdmin.Load(Path.Combine(dir, ServerConfig.FileName)).BanText(IdUdo) != null, "ban stored in bans.json");
        a.Handle(5, new ChatCommand("/kick Alma"));
        Assert.True(s.ChatTo(5).Last().Kind == ChatKind.Error && c.Kicks.Count == 2, "no self kick");
        a.Handle(5, new ChatCommand("/unban Udo"));
        Assert.True(admin.BanText(IdUdo) == null, "unban by name");

        // Console: a line without slash works too, the reply is returned.
        string reply2 = a.Chat.RunConsole("save");
        Assert.True(c.Saves == 2 && reply2 == "Welt gespeichert.", $"console save: {reply2}");
        string help = a.Chat.RunConsole("/help");
        Assert.True(help.Contains("/kick") && help.Contains("/restore"), "console help lists admin commands");

        // Single player / host: the own player (NetId 1) is admin; no kicking without a server.
        var sink = new Sink();
        var sp = new GameAuthority(new WorldChanges(1), new PileStore(), new NoNodes()) { Sink = sink };
        sp.AddPlayer(NetConst.HostNetId, null, 0, 0);
        Assert.True(sp.Chat.IsAdmin(NetConst.HostNetId), "host player is admin");
        sp.Handle(NetConst.HostNetId, new ChatCommand("/kick Udo"));
        Assert.True(sink.ChatTo(NetConst.HostNetId).Last().Kind == ChatKind.Error, "no kick in single player");
    }

    static void OpDeop()
    {
        string dir = Program.NewTempFolder("op");
        var (a, s, _, admin) = Server(dir);
        a.Handle(5, new ChatCommand("/op Udo"));
        Assert.True(a.Chat.IsAdmin(6) && admin.IsAdminId(IdUdo), "Udo is admin");
        var state = s.Events.Select(e => e.Event).OfType<AdminStateEvent>().LastOrDefault();
        Assert.True(state != null && state.Admins.SequenceEqual(new[] { 5, 6 }), "admin list sent");
        Assert.True(ServerConfig.Load(Path.Combine(dir, ServerConfig.FileName), out _).Admins.Contains(IdUdo), "written to server.json");
        a.Handle(6, new ChatCommand("/deop Alma"));
        Assert.False(a.Chat.IsAdmin(5), "Udo took Alma's rights");
        a.Handle(6, new ChatCommand("/deop Udo"));
        Assert.True(a.Chat.IsAdmin(6), "no self deop");
        a.Handle(5, new ChatCommand("/op Alma"));
        Assert.False(a.Chat.IsAdmin(5), "a former admin cannot op herself");
    }

    static void TimeWeatherSay()
    {
        var (a, s, _, _) = Server();
        a.Clock = new WorldClock(1, 8.0);
        a.Handle(5, new ChatCommand("/time 21:30"));
        Assert.True(Math.Abs(a.Clock.HourOfDay - 21.5) < 1e-6, "time set");
        Assert.True(s.Events.Any(e => e.Event is TimeEvent), "clock sent");
        a.Handle(5, new ChatCommand("/weather storm"));
        Assert.Equal(WeatherKind.Storm, a.Clock.WeatherOverride, "weather set");
        a.Handle(5, new ChatCommand("/weather auto"));
        Assert.True(a.Clock.WeatherOverride == null, "weather back to the schedule");
        a.Handle(5, new ChatCommand("/weather hail"));
        Assert.True(s.ChatTo(5).Last().Kind == ChatKind.Error, "unknown weather refused");
        s.Events.Clear();
        a.Handle(5, new ChatCommand("/say Neustart um 20 Uhr"));
        Assert.True(s.Events.Any(e => e.To == -1 && e.Event is ChatEvent { Kind: ChatKind.Server } c && c.Text.StartsWith("Neustart um 20 Uhr")), "say to all");
        s.Events.Clear();
        a.Handle(6, new ChatCommand("Hallo zusammen"));
        var line = s.Events.Single();
        Assert.True(line.To == -1 && line.Event is ChatEvent { Kind: ChatKind.Player, Name: "Udo", FromNetId: 6, Text: "Hallo zusammen" }, "plain chat to everybody");
        a.Handle(6, new ChatCommand(new string('x', 500)));
        Assert.Equal(AdminCommands.MaxChatLength, ((ChatEvent)s.Events.Last().Event).Text.Length, "long lines cut");
    }
}
