using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.49 (package L): known servers at a new address, who may join, versions and base data, clan chat and whispers, status messages.</summary>
public static class Net49Tests
{
    const string Anna = "a0000000000000000000000000000049", Bodo = "b0000000000000000000000000000049", Boss = "c0000000000000000000000000000049";

    public static void Register(Action<string, Action> add)
    {
        add("net 0.49: a server known by its id is the same at a new address: proof instead of the key", KnownServerAtNewAddress);
        add("net 0.49: editing the address of a list entry keeps the key", MovedAddress);
        add("net 0.49: the same name under another identity is noticed; /identity gives the earlier hero back", Assign);
        add("net 0.49: versions: older, newer and different base data get their own text", Versions);
        add("net 0.49: access 'ask' and 'list', temporary ban of an address, settings survive a restart", Access);
        add("net 0.49: clan chat reaches only the clan, a whisper only one player", Channels);
        add("net 0.49: new messages survive the wire; a Hello of an old client is still read", Wire);
        add("net 0.49: numbers before a clan is given up, reasons why a player left, calls in the local network", Texts);
        add("net51: accepting an invitation asks first whenever a clan is given up", Moves);
    }

    static void InDir(Action<string> body)
    {
        string dir = Path.Combine(Path.GetTempPath(), "gw49_net_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try { body(dir); }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    static void KnownServerAtNewAddress() => InDir(dir =>
    {
        var server = PlayerIdentities.Load(Path.Combine(dir, PlayerIdentities.FileName), out _);
        var mine = ClientSecrets.Load(Path.Combine(dir, "anna.secrets.json"));
        string key = mine.KeyForServer(server.ServerId, "192.168.1.5", 7777);
        server.Bind(Anna, key, "Anna", DateTime.UtcNow);
        mine.Remember(new ServerSession(server.ServerId, server.TokenOf(Anna), 8), Anna, key, "Tal", "192.168.1.5", 7777, DateTime.UtcNow);
        Assert.Equal(server.ServerId, mine.ServerAt("192.168.1.5", 7777), "the address belongs to the server");

        // The host has a new address: the id is the same, so are the token and the player.
        var again = ClientSecrets.Load(Path.Combine(dir, "anna.secrets.json"));
        var reread = PlayerIdentities.Load(Path.Combine(dir, PlayerIdentities.FileName), out _);
        Assert.Equal(server.ServerId, reread.ServerId, "the server id survives a restart");
        var login = again.Known(reread.ServerId);
        Assert.True(login is { PlayerId: Anna }, "known without any address");
        Assert.True(again.KeyForServer("0123456789abcdef0123456789abcdef", "192.168.1.5", 7777) != key, "another server at the old address never gets the key");
        string nc = ServerProof.NewNonce(), ns = ServerProof.NewNonce();
        Assert.True(ServerProof.IsNonce(nc) && nc != ns, "nonces");
        Assert.True(ServerProof.Same(ServerProof.Server(login.Value.Token, nc, ns), ServerProof.Server(reread.TokenOf(Anna), nc, ns)), "the server proves that it is the known one");
        string proof = ServerProof.Client(login.Value.Token, nc, ns);
        Assert.True(reread.ResolveProof(Anna, nc, ns, proof) is { PlayerId: Anna, Known: true, Foreign: false }, "and the player that he is Anna");

        // Nobody else gets in with it.
        Assert.True(reread.ResolveProof(Anna, nc, ServerProof.NewNonce(), proof)?.Known != true, "a recorded proof does not count again");
        Assert.True(reread.ResolveProof(Bodo, nc, ns, proof)?.Known != true, "nor for another player");
        Assert.True(reread.ResolveProof(Anna, nc, ns, "00")?.Known != true, "nor a guessed one");
        Assert.True(new PlayerIdentities().ServerId != server.ServerId, "another server, another id");
        Assert.False(File.ReadAllText(Path.Combine(dir, PlayerIdentities.FileName)).Contains(server.TokenOf(Anna)), "the token is not in the file");
    });

    static void MovedAddress() => InDir(dir =>
    {
        // A key from 0.48, stored under the address only.
        var s = ClientSecrets.Load(Path.Combine(dir, "x.secrets.json"));
        string key = s.KeyFor("alt.example", 7777);
        s.MoveAddress("alt.example", 7777, "neu.example", 7800);
        Assert.Equal(key, s.KeyFor("neu.example", 7800), "the entry was edited: same key");
        s.KeyFor("drittes.example", 7777);
        string third = s.KeyFor("drittes.example", 7777);
        s.MoveAddress("neu.example", 7800, "drittes.example", 7777);
        Assert.Equal(third, s.KeyFor("drittes.example", 7777), "an address with a key of its own keeps it");
    });

    static void Assign() => InDir(dir =>
    {
        var ids = PlayerIdentities.Load(Path.Combine(dir, PlayerIdentities.FileName), out _);
        string oldKey = PlayerIdentities.NewKey(), newKey = PlayerIdentities.NewKey();
        ids.Bind(Anna, oldKey, "Anna", DateTime.UtcNow.AddDays(-3));
        ids.Bind(Bodo, newKey, "Anna", DateTime.UtcNow);
        Assert.True(ids.NameKnown("anna", Bodo) && !ids.NameKnown("Carla", Bodo), "same name, other identity");
        Assert.Equal(null, ids.Assign(Bodo, Anna), "assigned");
        Assert.Equal(Anna, ids.Resolve(Bodo, newKey).PlayerId, "the new key is Anna now");
        var reread = PlayerIdentities.Load(Path.Combine(dir, PlayerIdentities.FileName), out _);
        Assert.Equal(Anna, reread.Resolve(Bodo, newKey).PlayerId, "also after a restart");
        Assert.False(reread.Resolve(Anna, oldKey).Known, "the old key no longer opens her");
        Assert.False(reread.NameKnown("Anna", Anna), "nobody else of that name is left");
    });

    static void Versions()
    {
        FitKind Kind(string v, int p, int g, string d) => JoinFit.Check("0.49.0", 35, 7, "aa", v, p, g, d).Kind;
        Assert.Equal(FitKind.Ok, Kind("0.49.0", 35, 7, "aa"), "the same");
        Assert.Equal(FitKind.ClientOlder, Kind("0.50.0", 36, 7, "aa"), "the host is newer");
        Assert.Equal(FitKind.HostOlder, Kind("0.48.0", 34, 7, "aa"), "the host is older");
        Assert.True(!JoinFit.Check("0.49.0", 35, 7, "aa", "0.49.0", 35, 7, "bb").Ok, "changed base data");
        Assert.True(!JoinFit.Check("0.49.0", 35, 7, "aa", "0.49.0", 35, 8, "aa").Ok, "another generator: other ground");
        Assert.True(JoinFit.Check("0.49.0", 35, 7, "aa", "0.50.0", 36, 7, "aa").Text.Contains("älter"), "says who is old");
        KeyValuePair<string, string> F(string n, string t) => new(n, t);
        string h = JoinFit.DataHash(new[] { F("a.json", "{\n}"), F("b.json", "1") });
        Assert.Equal(h, JoinFit.DataHash(new[] { F("b.json", "1"), F("a.json", "{\r\n}") }), "order and line ends do not matter");
        Assert.True(h != JoinFit.DataHash(new[] { F("a.json", "{\n}"), F("b.json", "2") }), "a value does");
    }

    static void Access() => InDir(dir =>
    {
        string path = Path.Combine(dir, ServerConfig.FileName);
        var admin = ServerAdmin.Load(path);
        admin.Op(Boss);
        Assert.False(admin.IsAllowed(Anna), "nobody is allowed yet");
        Assert.True(admin.IsAllowed(Boss), "admins always");
        admin.Change(c =>
        {
            c.Access = "ASK";
            c.Allowed.Add(Anna);
            c.NewPlayers = "members";
        });
        Assert.True(admin.BanAddress("203.0.113.9", new BanEntry(Bodo, "Bodo", "", "Test", DateTime.UtcNow)), "address banned");
        var reread = ServerAdmin.Load(path);
        Assert.True(reread.IsAllowed(Anna.ToUpperInvariant()) && ServerAccess.Clean(reread.Config.Access) == ServerAccess.Ask && reread.Config.NewPlayers == "members", "kept");
        Assert.True(reread.AddressBanText("203.0.113.9", DateTime.UtcNow) != null, "banned now");
        Assert.Equal(null, reread.AddressBanText("203.0.113.9", DateTime.UtcNow.AddHours(BanList.AddressHours + 1)), "not for ever");
        Assert.Equal(null, reread.AddressBanText("203.0.113.8", DateTime.UtcNow), "nobody else");
        Assert.Equal(ServerAccess.Open, ServerAccess.Clean("quatsch"), "unknown value: open, as before 0.49");
    });

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public string Got(string text, ChatKind kind) => string.Join(",", Events.Where(x => x.Event is ChatEvent c && c.Text == text && c.Kind == kind).Select(x => x.To).OrderBy(i => i));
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
        public readonly List<PlayerInfo> List = new();
        public readonly List<PlayerInfo> Door = new();
        public string Answers = "";
        public bool IsDedicated => true;
        public IReadOnlyList<PlayerInfo> Players => List;
        public IReadOnlyList<PlayerInfo> Waiting => Door;
        public bool AnswerJoin(int netId, bool allow)
        {
            Answers += $"{netId}:{allow} ";
            return Door.RemoveAll(p => p.NetId == netId) > 0;
        }
        public bool Kick(int netId, string text) => List.RemoveAll(p => p.NetId == netId) > 0;
        public string Save() => "";
        public string Backup() => "";
        public string Restore(string which) => "";
        public string Status() => "";
    }

    static void Channels()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var s = new Sink();
        var c = new Control();
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes()) { Sink = s, GroundAt = (x, z) => 2f, Chat = { Control = c } };
        a.Chat.Admin = new ServerAdmin(new ServerConfig { Admins = new List<string> { Boss } });
        foreach (var (net, id, name) in new[] { (2, Anna, "Anna"), (3, Bodo, "Bodo"), (4, Boss, "Carla") })
        {
            a.AddPlayer(net, new Inventory(24), net * 100, 10);
            a.SetPlayerId(net, id);
            c.List.Add(new PlayerInfo(net, id, name, 0));
        }
        a.Handle(3, new DiplomacyCommand("found", Name: "Nordbund"));
        a.Handle(2, new ChatCommand("nur wir", Clan: true));
        Assert.Equal("2,4", s.Got("nur wir", ChatKind.Clan), "the village, not the other clan");
        a.Handle(2, new ChatCommand("/w Bodo psst du"));
        Assert.Equal("2,3", s.Got("psst du", ChatKind.Whisper), "the receiver and the sender's own line");

        // Players at the door: only admins see and answer them.
        c.Door.Add(new PlayerInfo(9, "d0000000000000000000000000000049", "Neu", 0));
        a.Chat.SendJoinRequests();
        Assert.Equal("4", string.Join(",", s.Events.Where(x => x.Event is JoinRequestsEvent { Waiting.Count: 1 }).Select(x => x.To)), "only the admin is asked");
        a.Handle(2, new ChatCommand("/allow #9"));
        Assert.Equal("", c.Answers, "a player without the right changes nothing");
        a.Handle(4, new ChatCommand("/allow #9"));
        Assert.True(c.Answers == "9:True " && a.Chat.Admin.IsAllowed("d0000000000000000000000000000049"), "let in, and from now on without a question");

        a.Handle(3, new DiplomacyCommand("count"));
        Assert.True(s.Events.Any(x => x.To == 3 && x.Event is ClanCountEvent { Buildings: 1 }), "the new clan owns its town centre");
    }

    static void Wire()
    {
        T Trip<T>(T m) where T : NetMessage => NetCodec.TryDecode(NetCodec.Encode(m), out var back, out string error) ? (T)back : throw new Exception(error);
        Assert.Equal(new StatusAskMsg("ab", Anna), Trip(new StatusAskMsg("ab", Anna)), "ask");
        var st = new StatusMsg("sid", "Tal", "0.49.0", 35, "aa", 7, 2, 8, true, ServerAccess.Ask, "n", null);
        Assert.Equal(st, Trip(st), "status");
        Assert.Equal(new SlotsMsg(12), Trip(new SlotsMsg(12)), "slots");
        Assert.Equal(new JoinWaitMsg(120), Trip(new JoinWaitMsg(120)), "wait");
        Assert.Equal(ByeKinds.Closed, Trip(new ByeMsg("zu", ByeKinds.Closed)).Kind, "bye");
    }

    static void Moves()
    {
        var home = new PlayerTeam { Id = VillageRules.DefaultTeam, Name = "Dorf", Founder = Boss, Members = { Boss, Anna } };
        var many = new PlayerTeam { Id = 2, Name = "Nordbund", Founder = Bodo, Members = { Bodo, Anna } };
        var alone = new PlayerTeam { Id = 3, Name = "Tal", Founder = Bodo, Members = { Bodo } };
        Assert.Equal(ClanMove.LeavesOthers, ClanMoves.Of(many, home, Anna, alone), "others stay behind: asked first");
        Assert.Equal(ClanMove.LeavesOthers, ClanMoves.Of(home, home, Anna, alone), "a member of the home clan, too");
        Assert.Equal(ClanMove.HandsOver, ClanMoves.Of(alone, home, Bodo, many), "the last member hands the village over");
        Assert.Equal(ClanMove.Free, ClanMoves.Of(home, home, Bodo, many), "a guest gives up nothing");
        Assert.Equal(ClanMove.Free, ClanMoves.Of(null, home, Bodo, many), "no clan");
        Assert.Equal(ClanMove.Free, ClanMoves.Of(many, home, Anna, many), "already there");
        var resting = new PlayerTeam { Id = 4, Name = "Ruh", FormerMembers = { Bodo } };
        Assert.Equal(ClanMove.HandsOver, ClanMoves.Of(alone, home, Bodo, resting), "back into a resting clan: the own village goes along, asked first");
        Assert.Equal(ClanMove.LeavesOthers, ClanMoves.Of(many, home, Bodo, resting), "back into a resting clan while others stay");
        string window = File.ReadAllText(Path.Combine(Program.DataFolder, "..", "src", "UI", "DiplomacyWindow.cs"));
        Assert.True(window.Split('\n').Single(l => l.Contains("\"Zurückkehren\"")).Contains("ClanMoveAsk.Join("), "the button 'Zurückkehren' asks first");
        var c = new ClanCountEvent(12, 9, 0, 0);
        Assert.Equal("12 Gebäude und 9 Arbeiter bleiben beim Clan, ebenso die Forschung. Du nimmst nur mit, was dein Held bei sich trägt.", ClanMoves.LeavesText(c, many, Anna), "member");
        Assert.True(ClanMoves.LeavesText(c, many, Bodo).EndsWith("\nDie Führung geht an ein anderes Mitglied über."), "leader");
    }

    static void Texts()
    {
        Assert.Equal("12 Gebäude und 9 Arbeiter gehen an „Tal“.", ClanCount.Moves(new ClanCountEvent(12, 9, 0, 0), "Tal"), "many");
        Assert.Equal("1 Gebäude geht an „Tal“.", ClanCount.Moves(new ClanCountEvent(1, 0, 0, 0), "Tal"), "one");
        Assert.Equal("Der Clan besitzt noch nichts.", ClanCount.Moves(new ClanCountEvent(0, 0, 0, 0), "Tal"), "nothing");
        Assert.Equal("2 Gebäude, 1 Arbeiter und 1.200 Waren im Lager bleiben beim Clan, ebenso die Forschung.", ClanCount.Stays(new ClanCountEvent(2, 1, 0, 1200)), "leaving");
        var all = new[] { LeaveReasons.Quit, LeaveReasons.Kicked, LeaveReasons.Lost }.Select(r => LeaveText.Of("Anna", r)).ToList();
        Assert.True(all.Distinct().Count() == 3 && all.All(t => t.Contains("Anna")), string.Join(" | ", all));
    }
}
