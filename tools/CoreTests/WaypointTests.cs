using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.32 map waypoints: rules, per-player sending by the sharing rule (never by distance), clans and alliances,
/// rights, limit, marker buildings, late join, chat command, saving (capture = sync save, old worlds without the file).</summary>
public static class WaypointTests
{
    const int P1 = NetConst.HostNetId, P2 = 2, P3 = 3;

    public static void Register(Action<string, Action> add)
    {
        add("waypoints: names are cleaned, sharing rule decides visibility, owner or clan edits shared ones", Rules);
        add("waypoints: each player gets exactly what it may see (Nur ich never leaves the owner), far away too", Sending);
        add("waypoints: joining a clan shows its waypoints at once, leaving hides them; alliances share 'Verbündete'", Clans);
        add("waypoints: edit and remove rights, built ones only go with their post, limit of 100 per player", Rights);
        add("waypoints: a marker building gets a waypoint (owner, private), demolishing removes it; a late joiner gets all at once", MarkerAndJoin);
        add("waypoints: '/wegpunkt hier' and '/wegpunkt liste' in the chat", Chat);
        add("waypoints: waypoints.json round trip, capture = sync save bytes, worlds without the file load empty", Saving);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public readonly Dictionary<int, WaypointStore> Views = new();
        public void Send(int netId, GameEvent e)
        {
            Events.Add((netId, e));
            if (e is WaypointsEvent w)
            {
                if (!Views.TryGetValue(netId, out var v)) Views[netId] = v = new WaypointStore();
                v.Apply(w.Full, w.Upserts, w.Removed);
            }
        }
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public WaypointStore View(int netId) => Views.TryGetValue(netId, out var v) ? v : new WaypointStore();
        public bool Sees(int netId, string name) => View(netId).All.Any(w => w.Name == name);
        public string LastNoticeTo(int netId) => Events.Where(x => x.To == netId).Select(x => x.Event).OfType<NoticeEvent>().LastOrDefault()?.Text;
        public bool EverGot(int netId, string name) => Events.Where(x => x.To == netId).Select(x => x.Event).OfType<WaypointsEvent>().Any(w => w.Upserts.Any(u => u.Name == name));
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static (GameAuthority A, Sink S) Setup()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var s = new Sink();
        var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes()) { Sink = s, GroundAt = (x, z) => 2f };
        a.AddPlayer(P1, new Inventory(24), 10, 10);
        a.AddPlayer(P2, new Inventory(24), 3000, 3000); // far away: interest areas must not matter
        a.AddPlayer(P3, new Inventory(24), -2000, 1500);
        a.SetPlayerId(P1, "p1");
        a.SetPlayerId(P2, "p2");
        a.SetPlayerId(P3, "p3");
        a.SeedStartStock(VillageRules.DefaultTeam);
        a.EnsureTownCenter(VillageRules.DefaultTeam, 10, 10);
        a.Tick(0.05);
        return (a, s);
    }

    static long Add(GameAuthority a, int net, string name, WaypointShare share, double x = 50, double z = 60, string icon = "star")
    {
        a.Handle(net, new WaypointCommand("add", X: x, Z: z, Name: name, Icon: icon, Share: (int)share));
        return a.Waypoints.All.FirstOrDefault(w => w.Name == WaypointRules.CleanName(name))?.Id ?? 0;
    }

    static void Rules()
    {
        Assert.Equal("Lager Nord", WaypointRules.CleanName("  Lager\n\t Nord \u0007 "), "control characters and spaces cleaned");
        Assert.Equal(WaypointRules.MaxNameLength, WaypointRules.CleanName(new string('x', 80)).Length, "length limited");
        Assert.Equal("", WaypointRules.CleanName("   "), "blank = empty");
        Assert.Equal("flag", WaypointRules.CleanIcon("nope"), "unknown icon = flag");
        Assert.True(WaypointRules.Icons.Count >= 8 && WaypointRules.Icons.Count <= 12, "8 to 12 symbols");
        var w = new Waypoint { Owner = "a", Team = 2, Share = WaypointShare.Me };
        Assert.True(WaypointRules.CanSee(w, "a", 5) && !WaypointRules.CanSee(w, "b", 2), "Nur ich: only the owner (even in the same clan)");
        w.Share = WaypointShare.Clan;
        Assert.True(WaypointRules.CanSee(w, "b", 2) && !WaypointRules.CanSee(w, "c", 3), "Clan: the waypoint's team");
        w.Share = WaypointShare.Allies;
        Assert.True(WaypointRules.CanSee(w, "c", 3, (x, y) => x + y == 5) && !WaypointRules.CanSee(w, "c", 4, (x, y) => false), "Verbündete: team and allies");
        w.Share = WaypointShare.All;
        Assert.True(WaypointRules.CanSee(w, "z", 9), "Alle: everybody");
        Assert.True(WaypointRules.CanEdit(w, "a", false) && WaypointRules.CanEdit(w, "b", true) && !WaypointRules.CanEdit(w, "b", false), "owner, or who controls the team");
        w.Share = WaypointShare.Me;
        Assert.False(WaypointRules.CanEdit(w, "b", true), "a private one: only the owner");
        Assert.Equal("NO", WaypointRules.Direction(10, -10), "direction north-east");
        Assert.True(WaypointRules.ParseShare("alle") == WaypointShare.All && WaypointRules.ParseShare("x") == null, "share parsing");
    }

    static void Sending()
    {
        var (a, s) = Setup();
        Add(a, P1, "Geheim", WaypointShare.Me);
        Add(a, P1, "Gemeinsam", WaypointShare.Clan);
        Add(a, P1, "Für alle", WaypointShare.All, 9000, 9000);
        a.Tick(0.05);
        Assert.True(s.Sees(P1, "Geheim") && s.Sees(P1, "Gemeinsam") && s.Sees(P1, "Für alle"), "the owner sees all three");
        Assert.True(s.Sees(P2, "Gemeinsam") && s.Sees(P2, "Für alle"), "the far co-op player (team 1) sees clan and public ones");
        Assert.True(s.Sees(P3, "Für alle"), "a 9 km far public waypoint reaches every player");
        Assert.False(s.EverGot(P2, "Geheim") || s.EverGot(P3, "Geheim"), "'Nur ich' was never sent to anybody else");
        Assert.True(s.Events.Where(e => e.To == 0).All(e => e.Event is not WaypointsEvent), "never a broadcast");
        // Making it public sends it; making it private again removes it from the others.
        long g = a.Waypoints.All.First(w => w.Name == "Geheim").Id;
        a.Handle(P1, new WaypointCommand("edit", g, Share: (int)WaypointShare.All));
        Assert.True(s.Sees(P2, "Geheim"), "shared with all: P2 gets it at once");
        a.Handle(P1, new WaypointCommand("edit", g, Share: (int)WaypointShare.Me));
        Assert.False(s.Sees(P2, "Geheim") || s.Sees(P3, "Geheim"), "private again: gone for the others");
        int before = s.Events.Count(e => e.Event is WaypointsEvent);
        a.Tick(0.05);
        a.Tick(0.05);
        Assert.Equal(before, s.Events.Count(e => e.Event is WaypointsEvent), "nothing resent while nothing changes");
    }

    static void Clans()
    {
        var (a, s) = Setup();
        Add(a, P1, "Siedlerpunkt", WaypointShare.Clan);
        a.Handle(P2, new DiplomacyCommand("found", Name: "Nordbund"));
        int t = a.TeamOf(P2);
        a.Tick(0.05);
        Assert.True(t >= 2 && !s.Sees(P2, "Siedlerpunkt"), "P2 left team 1: team 1's clan waypoint is gone for P2");
        Add(a, P2, "Clanlager", WaypointShare.Clan);
        Add(a, P2, "Bundpunkt", WaypointShare.Allies);
        Assert.False(s.Sees(P3, "Clanlager") || s.Sees(P3, "Bundpunkt"), "outsider sees neither");
        a.Handle(P2, new DiplomacyCommand("invite", Player: P3));
        a.Handle(P3, new DiplomacyCommand("join", t));
        a.Tick(0.05);
        Assert.True(a.TeamOf(P3) == t && s.Sees(P3, "Clanlager") && s.Sees(P3, "Bundpunkt"), "a later member sees the clan's waypoints at once");
        a.Handle(P3, new DiplomacyCommand("leave"));
        a.Tick(0.05);
        Assert.False(s.Sees(P3, "Clanlager"), "after leaving: the clan's waypoint is gone");
        // Alliance between P3 (founds its own clan) and P2's clan: 'Verbündete' shows, 'Clan' does not.
        a.Handle(P3, new DiplomacyCommand("found", Name: "Südbund"));
        int t3 = a.TeamOf(P3);
        a.Handle(P3, new DiplomacyCommand("alliance", t));
        a.Handle(P2, new DiplomacyCommand("accept", t3));
        a.Tick(0.05);
        Assert.True(a.StanceOf(t, t3) == DiplomacyStance.Alliance, "allied");
        Assert.True(s.Sees(P3, "Bundpunkt") && !s.Sees(P3, "Clanlager"), "ally sees 'Verbündete', not 'Clan'");
        Assert.False(s.EverGot(P1, "Clanlager"), "team 1 never got the clan's waypoint");
    }

    static void Rights()
    {
        var (a, s) = Setup();
        long pub = Add(a, P1, "Öffentlich", WaypointShare.All);
        long priv = Add(a, P1, "Privat", WaypointShare.Me);
        long clan = Add(a, P1, "Teampunkt", WaypointShare.Clan);
        a.Handle(P2, new DiplomacyCommand("found", Name: "Westbund"));
        a.Tick(0.05);
        a.Handle(P2, new WaypointCommand("edit", pub, Name: "Gekapert"));
        Assert.True(a.Waypoints.Get(pub).Name == "Öffentlich" && s.LastNoticeTo(P2) == WaypointRules.TextNotYours, "another clan cannot change a public one");
        a.Handle(P2, new WaypointCommand("remove", priv));
        Assert.True(a.Waypoints.Get(priv) != null && s.LastNoticeTo(P2) == WaypointRules.TextGone, "a private one is unknown to others");
        a.Handle(P3, new WaypointCommand("edit", clan, Name: "Teampunkt 2", Icon: "cave", Share: (int)WaypointShare.Me));
        var c = a.Waypoints.Get(clan);
        Assert.True(c.Name == "Teampunkt 2" && c.Icon == "cave" && c.Share == WaypointShare.Clan, "a clan member edits a shared one but cannot make it private");
        a.Handle(P1, new WaypointCommand("remove", clan));
        Assert.True(a.Waypoints.Get(clan) == null, "the owner removes it");
        // Limit.
        for (int i = a.Waypoints.CountOf("p1"); i < WaypointRules.MaxPerPlayer; i++) a.Handle(P1, new WaypointCommand("add", X: i, Z: i));
        Assert.Equal(WaypointRules.MaxPerPlayer, a.Waypoints.CountOf("p1"), "100 waypoints");
        a.Handle(P1, new WaypointCommand("add", X: 1, Z: 1));
        Assert.True(a.Waypoints.CountOf("p1") == WaypointRules.MaxPerPlayer && s.LastNoticeTo(P1) == WaypointRules.TextLimit, "the 101st is refused");
        a.Handle(P1, new PlaceBuildingCommand(WaypointRules.Marker, 30, 30, 0));
        Assert.True(!a.Buildings.All.Any(b => b.Def == WaypointRules.Marker) && s.LastNoticeTo(P1) == WaypointRules.TextLimit, "no marker post over the limit");
        a.Handle(P1, new WaypointCommand("add", X: double.NaN, Z: 1));
        Assert.Equal(WaypointRules.TextBadPlace, s.LastNoticeTo(P1), "NaN position refused");
    }

    static void MarkerAndJoin()
    {
        var (a, s) = Setup();
        var b = a.Buildings.Add(new Building { Def = WaypointRules.Marker, X = 20, Z = 22, Owner = "p1", Team = VillageRules.DefaultTeam });
        a.Tick(0.05);
        var w = a.Waypoints.OfBuilding(b.Id);
        Assert.True(w != null && w.Owner == "p1" && w.Share == WaypointShare.Me && w.Name == WaypointRules.DefaultName, "the post got a private waypoint of its owner");
        Assert.True(s.Sees(P1, WaypointRules.DefaultName) && !s.Sees(P2, WaypointRules.DefaultName), "only the owner sees it");
        a.Handle(P1, new WaypointCommand("edit", w.Id, Name: "Lager Nord", Icon: "camp", Share: (int)WaypointShare.All));
        a.Handle(P1, new WaypointCommand("remove", w.Id));
        Assert.True(a.Waypoints.Get(w.Id) != null && s.LastNoticeTo(P1) == WaypointRules.TextBuilt, "a built one is not removed by itself");
        Add(a, P1, "Höhle Ost", WaypointShare.All, 700, -400, "cave");
        Add(a, P1, "Nur meins", WaypointShare.Me);
        // A late joiner: everything it may see in one full event, nothing private.
        a.AddPlayer(9, new Inventory(24), -5000, -5000);
        a.SetPlayerId(9, "late");
        a.Tick(0.05);
        var first = s.Events.Where(e => e.To == 9).Select(e => e.Event).OfType<WaypointsEvent>().FirstOrDefault();
        Assert.True(first != null && first.Full && first.Upserts.Select(u => u.Name).OrderBy(n => n).SequenceEqual(new[] { "Höhle Ost", "Lager Nord" }), "late joiner: full list of the public ones");
        // Demolish the post: the waypoint goes for everybody.
        a.Buildings.Remove(b.Id);
        a.Tick(0.05);
        Assert.True(a.Waypoints.OfBuilding(b.Id) == null && !s.Sees(9, "Lager Nord") && !s.Sees(P2, "Lager Nord"), "post gone: waypoint gone");
        // A view asks again ("sync"): full resend.
        s.Views.Remove(P2);
        a.Handle(P2, new WaypointCommand("sync"));
        a.Tick(0.05);
        Assert.True(s.Sees(P2, "Höhle Ost"), "sync: everything again");
    }

    static void Chat()
    {
        var (a, s) = Setup();
        a.Handle(P2, new ChatCommand("/wegpunkt hier Mein Lager"));
        var w = a.Waypoints.All.FirstOrDefault(x => x.Name == "Mein Lager");
        Assert.True(w != null && w.Owner == "p2" && Math.Abs(w.X - 3000) < 0.01 && w.Share == WaypointShare.Me, "set at the hero, private");
        Add(a, P1, "Turm", WaypointShare.All, 3010, 3000);
        a.Handle(P2, new ChatCommand("/wegpunkt liste"));
        string reply = string.Join("\n", s.Events.Where(e => e.To == P2).Select(e => e.Event).OfType<ChatEvent>().Select(c => c.Text));
        Assert.True(reply.Contains("Wegpunkte (2)") && reply.Contains("Mein Lager") && reply.Contains("Turm") && reply.Contains("10 m"), "list: " + reply);
        Assert.True(a.CanRun(P3, "wegpunkt"), "every player may use it");
    }

    static void Saving()
    {
        string dir = Path.Combine(Program.TempRoot, "waypoints_" + Guid.NewGuid().ToString("N")[..6]);
        string a1 = Path.Combine(dir, "a"), b1 = Path.Combine(dir, "b"), none = Path.Combine(dir, "none");
        var empty = new WaypointStore();
        empty.Save(none);
        Assert.False(File.Exists(Path.Combine(none, WaypointStore.FileName)), "no file for a world without waypoints");
        empty.Load(none);
        Assert.True(empty.Count == 0 && !empty.FromFile && empty.LastError == null, "old world (no file): empty, no error");
        var store = new WaypointStore();
        store.Add(new Waypoint { X = 1.5, Z = -2, Name = "Lager Nord", Icon = "camp", Color = 3, Share = WaypointShare.All, Owner = "p1", OwnerName = "Wanda", Team = 2, Revision = 4 });
        store.Add(new Waypoint { X = 9, Z = 9, Name = "Pfosten", Building = 77, Owner = "p2", Share = WaypointShare.Clan });
        store.Save(a1);
        var batch = new SaveBatch(b1);
        batch.Add(store.CaptureSave(b1));
        var r = SaveWriter.Run(batch);
        Assert.True(r.Ok, "async write: " + r.Error);
        Assert.True(File.ReadAllBytes(Path.Combine(a1, WaypointStore.FileName)).SequenceEqual(File.ReadAllBytes(Path.Combine(b1, WaypointStore.FileName))), "capture = sync save bytes");
        var back = new WaypointStore();
        back.Load(a1);
        var l = back.All.FirstOrDefault(w => w.Name == "Lager Nord");
        Assert.True(back.FromFile && back.Count == 2 && l != null && l.Icon == "camp" && l.Color == 3 && l.Share == WaypointShare.All && l.Owner == "p1", "round trip");
        Assert.True(back.All.Any(w => w.Building == 77 && w.Share == WaypointShare.Clan), "built one keeps its post");
        var next = back.Add(new Waypoint { Name = "Neu" });
        Assert.True(next.Id > back.All.Where(w => w != next).Max(w => w.Id), "ids continue after load");
        File.WriteAllText(Path.Combine(a1, WaypointStore.FileName), "{broken");
        back.Load(a1);
        Assert.True(back.Count == 0 && back.LastError != null, "a damaged file loads empty with a warning");
    }
}
