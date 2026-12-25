using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>
/// 0.50: a fixed course over every script function, every hook and every chat command, written down by the code of 0.49: every message with its
/// receiver, every log line and the state once a second. A change of the rules changes the sums on purpose.
/// </summary>
public static class ScriptChat50Tests
{
    const int Team = VillageRules.DefaultTeam;
    // 0.51: ScriptSum and ChatSum changed on purpose, compared line by line: game.take('water') works, and unknown names get no ban and no rights.
    const string ScriptSum = "0963813245E05EF6", ChatSum = "14FD81CE930806B4", OwnerSum = "9960DC58F1EE14D4";

    public static void Register(Action<string, Action> add)
    {
        add("scripts50: the same course of scripts to the last message as before they got a class of their own", () => Check(ScriptSum, Scripts, "scripts"));
        add("chatcmd50: the same course of chat and commands to the last message as before they got a class of their own", () => Check(ChatSum, Chat, "chat"));
        add("chatcmd50: the same course for the owner of a world without a server.json", () => Check(OwnerSum, Owner, "owner"));
    }

    static void Check(string expected, Action<StringBuilder> course, string name)
    {
        var text = new StringBuilder();
        try { course(text); }
        finally
        {
            if (Environment.GetEnvironmentVariable("GW_COURSE_DIR") is { Length: > 0 } dir) File.WriteAllText(Path.Combine(dir, name + ".txt"), text.ToString()); // to compare two versions
        }
        string sum = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..16];
        Console.WriteLine($"       course {name}: {sum} ({text.Length} characters)");
        Assert.Equal(expected, sum, name);
    }

    // ---------------------------------------------------------------- fixtures

    static readonly JsonSerializerOptions Opt = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    static string Json(GameEvent e) => Regex.Replace(JsonSerializer.Serialize(e, Opt), ",\"tick\":[0-9]+", ""); // the tick is counted over all worlds of the process

    sealed class Sink : IEventSink
    {
        public StringBuilder Text;
        public string Token; // the last "run as server" link: random, so only its place is written down
        public void Send(int netId, GameEvent e) => Write("to " + netId, e);
        public void Broadcast(GameEvent e) => Write("to all", e);
        void Write(string to, GameEvent e)
        {
            string s = Json(e);
            if (Regex.Match(s, "sr[0-9]+-[0-9a-f]{8}") is { Success: true } m) Token = m.Value;
            Text.Append(to).Append(' ').Append(Regex.Replace(s, "(sr[0-9]+)-[0-9a-f]{8}", "$1")).Append('\n');
        }
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    sealed class Control : IServerControl
    {
        public StringBuilder Text;
        public readonly List<PlayerInfo> List = new(), Door = new();
        public readonly List<Action> Pending = new();
        public bool Dedicated = true;
        public bool IsDedicated => Dedicated;
        public IReadOnlyList<PlayerInfo> Players => List;
        public IReadOnlyList<PlayerInfo> Waiting => Door;
        public bool AnswerJoin(int netId, bool allow)
        {
            Text.Append($"control answer {netId} {allow}\n");
            return Door.RemoveAll(p => p.NetId == netId) > 0;
        }
        public bool Kick(int netId, string text)
        {
            Text.Append($"control kick {netId} {text}\n");
            return List.RemoveAll(p => p.NetId == netId) > 0;
        }
        public bool Rejoin(int netId, string text)
        {
            Text.Append($"control rejoin {netId} {text}\n");
            return true;
        }
        public string AddressOf(int netId) => "10.0.0." + netId;
        public string Save() => "Gespeichert.";
        public string Backup() => "Gesichert.";
        public string Save(Action<string, bool> done)
        {
            Pending.Add(() => done("Welt gespeichert.", false));
            return "";
        }
        public string Backup(Action<string, bool> done)
        {
            Pending.Add(() => done("Platte voll.", true));
            return "Sicherung läuft …";
        }
        public string Restore(string which) => "Zurück zu " + which;
        public string Status() => "Alles gut";
    }

    static GameAuthority World(StringBuilder text, out Sink sink)
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        EnemyDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "enemies.json")));
        EventDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "events.json")));
        sink = new Sink { Text = text };
        var a = new GameAuthority(new WorldChanges(777) { Now = 100 }, new PileStore(), new NoNodes())
        {
            Sink = sink, Events = new EventBus(), EnemySpawning = false, RandomEvents = false, Clock = new WorldClock(777, 5.5) { Frozen = false },
            GroundAt = (x, z) => x > 25 ? -5f : 3f, // water in the east: the search for a place on land has work to do
        };
        a.Village = new VillageStore();
        a.Buildings.Add(new Building { Def = VillageRules.TownCenter, X = 0, Z = 0, Team = Team });
        a.Chat.AdminLog += t => text.Append("log ").Append(Regex.Replace(t, "(sr[0-9]+)-[0-9a-f]{8}", "$1")).Append('\n');
        a.Scripts.Log += t => text.Append("script ").Append(t).Append('\n');
        a.Scripts.Message += t => text.Append("message ").Append(t).Append('\n');
        a.Scripts.ActionTaken += (u, what, detail) => text.Append($"acted {u.Label} {what} {detail}\n");
        return a;
    }

    static void Go(GameAuthority a, StringBuilder text, double seconds)
    {
        for (int i = 1; i <= (int)Math.Round(seconds / 0.1); i++)
        {
            a.Tick(0.1);
            if (i % 10 != 0) continue;
            foreach (var u in a.Units.All.OrderBy(x => x.Id)) text.Append(FormattableString.Invariant($"unit {u.Id} {u.Kind} {u.Team} {u.X:0.000} {u.Z:0.000} {u.Order}\n"));
            foreach (string item in new[] { VillageRules.Food, VillageRules.Water, "item.wood", "item.bread", "item.apple" }) text.Append($"{item} {a.Village.Count(Team, item)}\n");
            foreach (string s in a.Scripts.Status()) text.Append(s).Append('\n');
        }
    }

    // ---------------------------------------------------------------- scripts

    const string Everything = @"
local function show(name, t)
  local s = name
  for k, v in pairs(t) do s = s .. ' ' .. k .. '=' .. tostring(v) end
  game.log(s)
end
local function try(name, a, b, c)
  local ok, r = pcall(game[name], a, b, c)
  game.log(name, tostring(ok), tostring(r))
end
local function look()
  game.log('look', game.stock('wood'), game.stock('food'), game.population(), game.day(), game.weather(), game.season(), tostring(game.enemies_on()), game.item_name('bread'))
  show('time', game.time())
  for _, b in ipairs(game.buildings()) do show('building', b) end
  game.log('houses', #game.buildings('house'), #game.buildings('building.house'), #game.buildings('nothing'))
end
function on_building_finished(b) show('finished', b) game.notify('Fertig: ' .. b.def) end
function on_unit_spawned(u) show('spawned', u) end
function on_item_crafted(c) show('crafted', c) game.give('wood', c.count) end
function on_enemy_killed(e) if e then show('killed', e) else game.log('killed by hand') end end
function on_event_fired(e) show('event', e) end
function on_day_start(day) game.log('day', day) look() end
seconds = 0
function on_tick(dt)
  seconds = seconds + 1
  if seconds == 2 then
    look()
    try('give', 'wood', 7) try('give', 'item.bread', 1000) try('give', 'food', 3) try('give', 'nothing', 1) try('give', 'wood', 0) try('give', 'wood', 1.5) try('give', 'wood', 1001)
    try('take', 'wood', 5) try('take', 'food', 1) try('take', 'water', 1000) try('take', 'nothing', 1)
  elseif seconds == 3 then
    try('notify', '  Zeile\n eins ' .. string.rep('x', 300), true) try('notify', ' ') try('notify', 'kurz')
    try('set_job_priority', 'build', 2) try('set_job_priority', 'build', 9) try('set_job_priority', 'nothing', 1)
  elseif seconds == 4 then
    try('spawn_enemy', 'wolf', 3, 60) try('spawn_enemy', 'wolf') try('spawn_enemy', 'wolf', 9) try('spawn_enemy', 'nothing')
  elseif seconds == 5 then
    try('fire_event', 'wolf_tracks') try('fire_event', 'event.wolf_tracks') try('fire_event', 'nothing')
  elseif seconds == 6 then
    try('chat', 'Hallo') try('chat', 'nur dir', 2) try('chat', 'niemand', 77) try('chat', 5) try('chat', {})
    try('chat', { 'a', { text = 'b', color = 'gold', bold = true, italic = true, hover = 'h', click = 'url', value = 'https://example.org' },
      { text = 'c', click = 'run', value = '/help' }, { text = 'd', click = 'suggest', value = '/w ' }, { text = 'e', click = 'copy', value = 'x' }, { text = 'f', click = 'server', value = 'x' } })
  end
end
";

    const string Commands = @"
local function reg(t, f) local ok, r = pcall(game.register_command, t, f) game.log('register', tostring(ok), tostring(r)) end
reg({ name = 'tanz', description = 'Tanzen', details = 'Lang', usage = '/tanz [Stil]', aliases = { 'dance', 7 }, public = true,
  args = { { name = 'Stil', options = { 'wild', 3 }, optional = true }, { completer = 'player', rest = true } } },
  function(p, args) game.chat(p.name .. ' tanzt ' .. (args[1] or 'normal')) return 'Du tanzt, ' .. p.id .. '.' end)
reg({ name = 'leer' }, function() end)
reg({ name = 'nein' }, function() return 'So nicht.', true end)
reg({ name = 'kaputt', public = true }, function() local x = nil return x.y end)
reg({ name = 'fremd', permission = 'game.command.fremd' }, function() end)
reg({ name = 'kick' }, function() end)
reg({ description = 'ohne Namen' }, function() end)
reg({ name = 'ohne' }, 5)
";

    static void Scripts(StringBuilder text)
    {
        var a = World(text, out _);
        a.AddPlayer(NetConst.HostNetId, new Inventory(8), 0, 0);
        a.AddPlayer(2, new Inventory(8), 4, 4);
        a.SeedStartStock(Team);
        ScriptSource Of(string mod, string file, string code) => new() { ModId = mod, ModName = mod == "stumm" ? "" : "Mod " + mod, File = file, Code = code };
        var known = new Dictionary<string, ScriptSource[]>
        {
            ["alles"] = new[] { Of("alles", "alles.lua", Everything) },
            ["tanzmod"] = new[] { Of("tanzmod", "tanz.lua", Commands), Of("tanzmod", "viel.lua", "for i = 1, 14 do local ok, r = pcall(game.register_command, { name = 'viel' .. i }, function() end) game.log(tostring(r)) end") },
            ["stumm"] = new[] { Of("stumm", "a.lua", "function on_tick() error('Absicht') end"), Of("stumm", "b.lua", "das ist kein lua"), Of("stumm", "c.lua", "while true do end") },
            ["laut"] = new[] { Of("laut", "l.lua", "function on_tick() for i = 1, 400 do game.give('wood', 1) end end") },
        };
        a.Scripts.Catalogue = id => known.GetValueOrDefault(id);
        void Debug(string op, string mod = null, string hook = null) => a.Handle(NetConst.HostNetId, new DebugScriptCommand(op, mod, hook));
        Debug("load", "alles"); // refused: no debug commands
        Go(a, text, 1);
        a.AllowDebugCommands = true;
        Debug("load", "nothing");
        foreach (string mod in known.Keys) Debug("load", mod);
        Assert.True(a.Scripts.Load(null).Count == 0, "nothing to load");
        a.ConstructionSites = def => def.Id == VillageRules.House;
        a.EnemyMode = EnemyMode.Normal;
        a.EnemySpawning = false;
        var site = a.Buildings.Add(new Building { Def = VillageRules.House, X = -20, Z = 0, Team = Team, Construction = 0 });
        a.AddBuildWork(site.Id, 1e6);
        var done = a.Buildings.Add(new Building { Def = VillageRules.Storehouse, X = -30, Z = 20, Team = Team });
        a.Events.Publish(new BuildingPlaced(NetConst.HostNetId, done.Id, done.Def));
        a.Events.Publish(new ItemsCrafted(NetConst.HostNetId, "recipe.planks", "item.planks", 2));
        long worker = a.SpawnWorker(Team, 5, 5);
        Go(a, text, 8);
        Debug("hook", hook: ScriptHooks.DayStart);
        Debug("hook", hook: ScriptHooks.Tick);
        Debug("hook", hook: ScriptHooks.EnemyKilled);
        Debug("hook", hook: "nothing");
        foreach (string line in new[] { "/tanz wild", "/dance", "/leer", "/nein", "/kaputt", "/tanz", "/help tanz" })
            foreach (int net in new[] { NetConst.HostNetId, 2 }) a.Handle(net, new ChatCommand(line));
        // An enemy killed by the hero.
        long wolf = a.SpawnEnemy(CombatRules.Wolf, 3, 0, 3, 0);
        a.Handle(NetConst.HostNetId, new UnitOrderCommand(new List<long> { worker }, UnitOrder.Attack, 3, 0, null, wolf));
        for (int i = 0; i < 40 && a.Units.Get(wolf) is { } w; i++)
        {
            a.UpdatePosition(NetConst.HostNetId, w.X - 1, w.Z, false);
            a.Handle(NetConst.HostNetId, new HitEnemyCommand(wolf));
            Go(a, text, 1);
        }
        Assert.True(a.Units.Get(wolf) == null, "the wolf is dead");
        // More hooks in one tick than the queue takes.
        for (int i = 0; i < ModScripts.QueueLimit + 5; i++) a.Events.Publish(new ItemsCrafted(2, "recipe.planks", "item.planks", 1));
        Go(a, text, 25); // past dawn
        Debug("unload", "tanzmod");
        a.Handle(2, new ChatCommand("/tanz"));
        a.Scripts.Stop();
        a.Events.Publish(new ItemsCrafted(2, "recipe.planks", "item.planks", 1));
        Go(a, text, 2);
        Debug("load", "alles"); // and again from the start
        a.Village = null;
        a.Events.Publish(new ItemsCrafted(2, "recipe.planks", "item.planks", 1));
        for (int i = 0; i < 30; i++) a.Tick(0.1);
        string all = text.ToString();
        foreach (string must in new[] { "finished", "spawned", "crafted", "killed", "event ", "day ", "queue full", "spawn_enemy wolf x3", "fired #", "refused (cooldown", "höchstens 16", "abgeschaltet", "[chat] #2 <- Mod alles: nur dir" })
            Assert.True(all.Contains(must), "the course has: " + must);
    }

    // ---------------------------------------------------------------- chat

    const string Alma = "a0000000000000000000000000000050", Udo = "b0000000000000000000000000000050", Mia = "c0000000000000000000000000000050", Old = "d0000000000000000000000000000050",
        New = "e0000000000000000000000000000050", Eve = "f0000000000000000000000000000050";

    static void Chat(StringBuilder text)
    {
        var a = World(text, out var sink);
        double now = 1000;
        a.Chat.RealSeconds = () => now;
        var cfg = new ServerConfig { Admins = new List<string> { Alma }, Motd = "Willkommen" };
        cfg.Permissions.Players[Mia] = new PlayerPermissions { Groups = new() { "moderator" } };
        cfg.Permissions.Groups["bau"] = new PermissionGroup { Title = "Baumeister", Inherits = new() { "moderator" }, Permissions = new() { "game.command.give", "-game.command.kick" } };
        var c = new Control { Text = text };
        a.Chat.Admin = new ServerAdmin(cfg);
        a.Chat.Admin.Identities.Seen(Old, "Udo_alt", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        a.Chat.Control = c;
        int nr = 5;
        foreach (var (id, name) in new[] { (Alma, "Alma"), (Udo, "Udo"), (Mia, "Mia"), (Eve, "Eve Lang") })
        {
            a.AddPlayer(nr, new Inventory(8), nr, 2);
            a.SetPlayerId(nr, id);
            c.List.Add(new PlayerInfo(nr, id, name, 0));
            a.Chat.WelcomeAdmin(nr++);
        }
        a.SeedStartStock(Team);
        void Say(int net, params string[] lines)
        {
            foreach (string line in lines)
            {
                text.Append($"> {net} {line}\n");
                a.Handle(net, new ChatCommand(line));
            }
        }
        void Console(params string[] lines)
        {
            foreach (string line in lines) text.Append($"> console {line}\n").Append(a.Chat.RunConsole(line)).Append('\n');
        }
        a.Handle(8, new DiplomacyCommand("found", Name: "Nordbund"));
        Say(6, "hallo\nihr", "  ", null, new string('x', 900), "/", "/fly", "/kick Mia", "/w Mia psst du", "/w Udo ich", "/w Niemand x", "/w Mia", "/w", "/players", "/perms", "/perms Mia", "/groups", "/help", "/help 2", "/help w", "/help kick", "/waypoint here Ecke", "/waypoint list", "/waypoint x");
        a.Handle(6, new ChatCommand("nur wir", Clan: true));
        a.Handle(8, new ChatCommand("nur ich", Clan: true));
        a.Handle(5, new ChatCommand("/players", Clan: true));
        Say(7, "/players", "/ban Udo", "/say Achtung", "/say", "/time 08:30", "/time quatsch", "/weather rain", "/weather auto", "/weather quatsch", "/kick Mia", "/kick Niemand");
        Say(5, "/help", "/help 1", "/help 2", "/help 99", "/help give", "/help nothing", "/perms", "/perms Mia", "/perms @moderator", "/perms @nothing", "/perms Niemand", "/groups", "/players", "/status",
            "/give Udo wood 5", "/give Udo food", "/give Udo water 3", "/give Udo item.bread 10000", "/give Udo bread 10000", "/give Eve wood 3", "/give \"Eve Lang\" wood 3", "/give Udo wood 0", "/give Udo nothing", "/give Udo", "/give Niemand wood",
            "/grant Udo game.command.time", "/grant Udo game.command.time", "/grant Udo @bau", "/grant Udo @nothing", "/grant Udo", "/grant Niemand @bau", "/grant Udo_alt @bau", "/players");
        Say(6, "/time 10:00", "/give Alma wood 1", "/kick Mia", "/perms");
        Say(5, "/revoke Udo game.command.time", "/revoke Udo @bau", "/revoke Udo @bau", "/revoke Alma @admin", "/op Mia", "/op Mia", "/op Niemand", "/deop Alma", "/deop Mia", "/deop Mia", "/save", "/backup", "/restore 2");
        foreach (var done in c.Pending.ToList()) done();
        // A link with the rights of the server.
        text.Append(a.Chat.ServerRunPart(6, "x", "/kick Mia") == null).Append(a.Chat.ServerRunPart(5, "x", "kick Mia") == null).Append('\n');
        a.Chat.SendChat(6, new[] { new ChatPart("Klick: "), a.Chat.ServerRunPart(5, "[Regen]", "/weather rain", recipients: new[] { 6 }), new ChatPart("f", Click: ChatClick.RunAsServer, Value: "gefälscht") });
        string token = sink.Token;
        foreach (int net in new[] { 7, 6 }) a.Handle(net, new ChatClickCommand(token));
        a.Handle(6, new ChatClickCommand(null));
        a.Chat.SendChat(-1, new[] { a.Chat.ServerRunPart(5, "[Hilfe]", "/help kick", "Tipp") }, ChatKind.Server, "Turm");
        a.Handle(6, new ChatClickCommand(sink.Token));
        now += ChatDesk.ServerRunSeconds + 1;
        a.Handle(6, new ChatClickCommand(token));
        text.Append("empty: ").Append(a.Chat.SendChat(6, new[] { new ChatPart("") })).Append('\n');
        // Players at the door, earlier heroes, bans.
        c.Door.Add(new PlayerInfo(9, New, "Neu", 0));
        c.Door.Add(new PlayerInfo(10, "90000000000000000000000000000050", "Zweiter", 0));
        a.Chat.SendJoinRequests();
        Say(5, "/allow Neu", "/deny Zweiter", "/allow Niemand", "/allow Udo_alt", "/deny Udo_alt", "/deny Udo_alt", "/identity", "/identity Udo", "/identity Udo Udo_alt", "/identity Udo Alma", "/identity Niemand",
            "/kick Udo zu laut", "/kick Alma", "/ban Mia --ip Spam", "/ban Udo_alt Rest", "/ban Niemand", "/unban Mia", "/unban Mia", "/unban", "/identity \"Eve Lang\" Udo_alt");
        Console("", "help", "help kick", "help 2", "/players", "perms Alma", "perms", "groups", "say Hier spricht der Server", "Hallo", "status", "w Alma von oben", "save", "give Alma wood 1", "waypoint list", "op Alma", "time 12:00");
        foreach (int net in new[] { 0, 1, 5, 6, 7, 8, 99 })
        {
            text.Append($"{net} admin {a.Chat.IsAdmin(net)} kick {a.Chat.CanRun(net, "kick")} heal {a.Chat.Can(net, "game.command.heal")}: {string.Join(" ", a.Chat.CommandsFor(net).Select(x => x.Name))}\n");
            text.Append(Json(a.Chat.CommandListFor(net))).Append('\n');
        }
        a.Chat.Admin = null;
        a.Chat.Control = null;
        Say(5, "/help", "/kick Udo");
        Console("status", "kick Alma", "ban Alma", "unban Alma", "op Alma", "grant Alma @bau", "save", "backup", "restore 1", "allow Neu", "identity Alma", "groups", "players");
        a.Village = null;
        Console("give Alma wood 1");
        a.Chat.Commands.Register(new CommandSpec { Name = "wirft", Owner = "test", Public = true, Description = "wirft", Handler = _ => throw new InvalidOperationException("kaputt") });
        Say(5, "/wirft");
        Go(a, text.Append("end\n"), 0);
    }

    static void Owner(StringBuilder text)
    {
        var a = World(text, out _);
        a.Chat.HostName = "Olga";
        a.AddPlayer(NetConst.HostNetId, new Inventory(8), 0, 0);
        a.AddPlayer(2, new Inventory(8), 4, 4);
        a.SeedStartStock(Team);
        foreach (int net in new[] { NetConst.HostNetId, 2 })
        {
            a.Chat.WelcomeAdmin(net);
            foreach (string line in new[] { "hallo", "/help", "/players", "/perms", "/groups", "/status", "/give Olga wood 4", "/give Olga stone 5000", "/kick Olga", "/kick Niemand", "/ban Olga", "/op Olga", "/grant Olga @admin", "/save", "/restore 1", "/time 20:00",
                         "/weather gewitter", "/say Guten Abend", "/w Olga na", "/allow Neu", "/identity Olga" })
                a.Handle(net, new ChatCommand(line));
        }
        var c = new Control { Text = text, Dedicated = false };
        c.List.Add(new PlayerInfo(NetConst.HostNetId, Alma, "Olga", 0));
        c.List.Add(new PlayerInfo(2, Udo, "Gast", 0));
        a.Chat.Control = c;
        a.Chat.Admin = new ServerAdmin(new ServerConfig());
        foreach (string line in new[] { "/players", "/kick Olga", "/identity Olga", "/restore 1", "/op Gast", "/deop Gast", "/kick Gast" }) a.Handle(NetConst.HostNetId, new ChatCommand(line));
        a.Handle(2, new ChatCommand("/players"));
        a.Chat.BroadcastAdmins();
    }
}
