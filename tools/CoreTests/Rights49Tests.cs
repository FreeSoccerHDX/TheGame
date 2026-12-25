using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.49 (package L): the host's clan – guests help but do not manage –, land around foreign town centres, chat line of a tear-down.</summary>
public static class Rights49Tests
{
    const int Host = NetConst.HostNetId, P2 = 2, P3 = 3;

    public static void Register(Action<string, Action> add)
    {
        add("rights 0.49: single player and worlds without a home clan know no guests", Offline);
        add("rights 0.49: guests of the host's village help but tear down, upgrade, research and take nothing", Guests);
        add("rights 0.49: the host takes in, releases, answers requests; he neither leaves nor hands the village over", Members);
        add("rights 0.49: 'new players are members' counts for new players only; members are saved, old files load", SavedAndNew);
        add("rights 0.49: a member who founds a clan leaves the village; a founder may be taken in with his clan", Founding);
        add("rights 0.49: no building beside a foreign town centre except for allies and next to the own one", Land);
        add("rights 0.49: a dedicated server in guest mode: admins are members", Dedicated);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public string LastNoticeTo(int netId) => Events.Where(x => x.To == netId).Select(x => x.Event).OfType<NoticeEvent>().LastOrDefault()?.Text;
        public int Chats(int netId, string text) => Events.Count(x => x.To == netId && x.Event is ChatEvent c && c.Text.Contains(text));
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
        a.AddPlayer(Host, new Inventory(24), 10, 10);
        a.SetPlayerId(Host, "host");
        a.SeedStartStock(VillageRules.DefaultTeam);
        a.EnsureTownCenter(VillageRules.DefaultTeam, 10, 10);
        return (a, s);
    }

    static void Join(GameAuthority a, int net, string id, double x = 12, double z = 12)
    {
        a.AddPlayer(net, new Inventory(24), x, z);
        a.SetPlayerId(net, id);
    }

    static Building House(GameAuthority a, int x, int z, float? site = null, string owner = "host", int team = 1)
    {
        var b = new Building { Def = "building.storehouse", X = x, Z = z, Owner = owner, Team = team, Construction = site };
        a.Buildings.Add(b);
        return b;
    }

    static bool Gone(GameAuthority a, Building b) => a.Buildings.Get(b.Id) == null;

    static void Offline()
    {
        var (a, _) = Setup();
        Assert.True(a.Teams.Home == null && a.CanControl(Host, 1, ClanRight.Manage), "alone the player manages everything");
        Join(a, P2, "p2");
        Assert.True(a.CanControl(P2, 1, ClanRight.Manage), "without a home clan everybody in team 1 is equal");
        a.OpenHome(Host, false);
        a.CloseHome();
        Assert.True(a.Teams.Home == null && a.CanControl(P2, 1, ClanRight.Manage), "closed again: no guests");
        // A copied world on another machine: the player there is alone and has every right.
        a.SetPlayerId(Host, "somebody-else");
        Assert.True(a.CanControl(Host, 1, ClanRight.Manage), "another player in single player manages");
        a.OpenHome(Host, false);
        Assert.True(TeamRules.IsLeader(a.Teams.Home, "somebody-else") && a.Teams.Home.Members.Contains("host"), "who opens the world leads, the earlier host stays a member");
    }

    static void Guests()
    {
        var (a, s) = Setup();
        a.OpenHome(Host, false);
        Join(a, P2, "p2");
        Assert.True(a.TeamOf(P2) == 1 && a.CanControl(P2, 1) && !a.CanControl(P2, 1, ClanRight.Manage), "a guest uses, but does not manage");
        Assert.True(a.CanControl(Host, 1, ClanRight.Manage), "the host manages");

        var house = House(a, 20, 8);
        a.Handle(P2, new RemoveBuildingCommand(house.Id));
        Assert.True(!Gone(a, house) && s.LastNoticeTo(P2) == HomeClanRules.TextGuest, $"tear down refused: {s.LastNoticeTo(P2)}");
        a.Handle(P2, new RemoveBuildingsCommand(new List<long> { house.Id }));
        Assert.True(!Gone(a, house) && s.LastNoticeTo(P2) == HomeClanRules.TextGuest, "the batch command too");
        a.Handle(P2, new RemoveBuildingsCommand(new List<long> { house.Id }, Undo: true));
        Assert.True(!Gone(a, house), "undo takes no foreign building");
        var tc = a.Buildings.All.First(b => b.Def == VillageRules.TownCenter);
        int wood = a.VillageCount(1, "item.wood");
        a.Handle(P2, new VillageWithdrawCommand(tc.Id, "item.wood", 5));
        Assert.True(a.VillageCount(1, "item.wood") == wood && s.LastNoticeTo(P2) == HomeClanRules.TextGuest, "nothing out of the store");
        foreach (GameCommand c in new GameCommand[] { new UpgradeBuildingCommand(house.Id), new CancelResearchCommand("x"), new JobPriorityCommand("build", 1), new NightRestCommand(true), new RuinCommand(0, false), new EventChoiceCommand(1, 0) })
        {
            s.Events.Clear();
            a.Handle(P2, c);
            Assert.Equal(HomeClanRules.TextGuest, s.LastNoticeTo(P2), c.GetType().Name + " refused");
        }
        // His own site nobody has worked on is his to take back; a begun one or the host's is not.
        var own = House(a, 26, 8, 0f, "p2");
        a.Handle(P2, new RemoveBuildingCommand(own.Id));
        Assert.True(Gone(a, own), "the own fresh site goes");
        var begun = House(a, 26, 8, 3f, "p2");
        a.Handle(P2, new RemoveBuildingCommand(begun.Id));
        Assert.True(!Gone(a, begun), "a begun site stays");
        var hosts = House(a, 32, 8, 0f);
        a.Handle(P2, new RemoveBuildingCommand(hosts.Id));
        Assert.True(!Gone(a, hosts), "the host's site stays");
        // The host tears down; the guest reads who did what.
        a.Handle(Host, new RemoveBuildingCommand(house.Id));
        Assert.True(Gone(a, house) && s.Chats(P2, "reißt ab: ") == 1 && s.Chats(Host, "reißt ab: ") == 1, "one chat line to everybody in the village");
        a.RemovePlayer(P2);
        s.Events.Clear();
        a.Handle(Host, new RemoveBuildingCommand(hosts.Id));
        Assert.True(Gone(a, hosts) && !s.Events.Any(e => e.Event is ChatEvent), "alone nothing is told");
    }

    static void Members()
    {
        var (a, s) = Setup();
        a.OpenHome(Host, false);
        Join(a, P2, "p2");
        Join(a, P3, "p3");
        a.Handle(P2, new DiplomacyCommand("request", 1));
        Assert.True(a.Teams.Home.Requests.Contains("p2"), "a guest asks");
        a.Handle(P3, new DiplomacyCommand("accept-request", Target: "p2"));
        Assert.True(!a.CanControl(P2, 1, ClanRight.Manage), "a guest cannot take anybody in");
        a.Handle(P3, new DiplomacyCommand("join", 1));
        Assert.True(!a.CanControl(P3, 1, ClanRight.Manage), "nor himself");
        a.Handle(P3, new DiplomacyCommand("setting", Name: "new-members"));
        Assert.False(a.Teams.Home.NewAreMembers, "nor change the setting");
        a.Handle(Host, new DiplomacyCommand("accept-request", Target: "p2"));
        Assert.True(a.CanControl(P2, 1, ClanRight.Manage) && a.Teams.Home.Requests.Count == 0, "the host accepts: member");
        a.Handle(Host, new DiplomacyCommand("invite", Player: P3));
        Assert.True(a.CanControl(P3, 1, ClanRight.Manage) && s.LastNoticeTo(P3)?.Contains("aufgenommen") == true, "the host takes a guest in at once");
        a.Handle(Host, new DiplomacyCommand("setting", Name: "all-off"));
        Assert.True(!a.CanControl(P2, 1, ClanRight.Manage) && a.CanControl(Host, 1, ClanRight.Manage), "'Mitglieder dürfen alles' off: the host alone");
        a.Handle(Host, new DiplomacyCommand("setting", Name: "all-on"));
        a.Handle(P2, new DiplomacyCommand("kick", Target: "host"));
        Assert.True(a.Teams.Home.Members.Contains("host"), "the host cannot be thrown out");
        a.Handle(Host, new DiplomacyCommand("leader", Target: "p2"));
        a.Handle(Host, new DiplomacyCommand("leave"));
        a.Handle(Host, new DiplomacyCommand("found", Name: "Woanders"));
        Assert.True(TeamRules.IsLeader(a.Teams.Home, "host") && a.TeamOf(Host) == 1 && s.LastNoticeTo(Host) == HomeClanRules.TextHostLeads, "the host stays the leader");
        a.Handle(Host, new DiplomacyCommand("kick", Target: "p2"));
        Assert.True(a.TeamOf(P2) == 1 && !a.CanControl(P2, 1, ClanRight.Manage), "released: a guest again");
        a.Handle(P3, new DiplomacyCommand("leave"));
        Assert.True(a.TeamOf(P3) == 1 && !a.CanControl(P3, 1, ClanRight.Manage) && a.Teams.Home.AbandonedSince == null, "left: a guest");
    }

    static void SavedAndNew()
    {
        string dir = Path.Combine(Path.GetTempPath(), "gw49_home_" + Guid.NewGuid().ToString("N"));
        try
        {
            var (a, _) = Setup();
            a.OpenHome(Host, false);
            Join(a, P2, "p2");
            a.SetNewPlayers(true);
            Join(a, P3, "p3");
            Assert.True(!a.CanControl(P2, 1, ClanRight.Manage) && a.CanControl(P3, 1, ClanRight.Manage), "who was here stays a guest, the new one is a member");
            a.RemovePlayer(P2);
            Join(a, P2, "p2");
            Assert.True(!a.CanControl(P2, 1, ClanRight.Manage), "coming back changes nothing");
            a.CloseHome();
            a.Teams.Save(dir);
            var back = new TeamStore();
            back.Load(dir);
            Assert.True(back.LastError == null && back.Home == null && back.Teams.Count == 0, $"loaded closed ({back.LastError})");
            var home = back.OpenHome("host", false);
            Assert.True(home.Members.SequenceEqual(new[] { "host", "p3" }) && home.Names.ContainsKey("p2"), $"members and known players are back ({string.Join(",", home.Members)})");
            var mirror = new TeamStore();
            mirror.ReplaceAll(back.ToData());
            Assert.True(HomeClanRules.IsGuest(mirror, "p2", 1) && !HomeClanRules.IsGuest(mirror, "p3", 1), "the clients see it");
            // A world of 0.48: no "home" in the file.
            File.WriteAllText(Path.Combine(dir, TeamStore.FileName), "{\"version\":1,\"teams\":[{\"id\":2,\"name\":\"Nordbund\",\"founder\":\"p2\",\"members\":[\"p2\"]}],\"relations\":[]}");
            var old = new TeamStore();
            old.Load(dir);
            Assert.True(old.LastError == null && old.SavedHome == null && old.TeamOfPlayer("p2") == 2, "an older file loads");
            Assert.True(old.OpenHome("host", false).Members.SequenceEqual(new[] { "host" }), "and opens with the host alone");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    static void Founding()
    {
        var (a, s) = Setup();
        a.OpenHome(Host, true);
        Join(a, P2, "p2", 200, 200);
        a.Handle(P2, new DiplomacyCommand("found", Name: "Nordbund"));
        int north = a.TeamOf(P2);
        Assert.True(north > 1 && !a.Teams.Home.Members.Contains("p2"), $"the member founded clan {north} and left the village");
        Assert.True(a.CanControl(P2, north, ClanRight.Manage) && !a.CanControl(P2, 1), "he manages his own clan only");
        a.Handle(P2, new DiplomacyCommand("join", 1));
        Assert.Equal(north, a.TeamOf(P2), "back only with an invitation");
        a.Handle(Host, new DiplomacyCommand("invite", Player: P2));
        Assert.Equal(north, a.TeamOf(P2), "a player of another clan is asked first");
        a.Handle(P2, new DiplomacyCommand("join", 1));
        Assert.True(a.TeamOf(P2) == 1 && a.CanControl(P2, 1, ClanRight.Manage) && a.Teams.Get(north) == null, "accepted: member, his clan merged");
        Assert.True(a.Buildings.All.All(b => VillageRules.TeamOf(b) == 1), "with his town centre");

        // A host who lives in a clan of his own: the shared village stays everybody's.
        var (b2, _) = Setup();
        b2.Handle(Host, new DiplomacyCommand("found", Name: "Hostbund"));
        b2.OpenHome(Host, false);
        Join(b2, P2, "p2");
        Assert.True(b2.Teams.Home == null && b2.CanControl(P2, 1, ClanRight.Manage) && !b2.CanControl(P2, b2.TeamOf(Host)), "his own clan protects him");
    }

    static void Land()
    {
        var (a, s) = Setup();
        a.OpenHome(Host, false);
        Join(a, P2, "p2", 200, 200);
        a.Handle(P2, new DiplomacyCommand("found", Name: "Nordbund"));
        int north = a.TeamOf(P2);
        var foreign = a.Buildings.All.First(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == north).GetFootprint();
        string At(int team, double dx) => HomeClanRules.LandProblem(a.Teams, a.Buildings, team, foreign.CenterX + dx, foreign.CenterZ);
        Assert.Equal(HomeClanRules.TextForeignCentre, At(1, 15), "15 m away");
        Assert.Equal(null, At(1, 31), "31 m away");
        Assert.Equal(null, At(north, 5), "the clan itself");
        a.UpdatePosition(Host, foreign.CenterX + 14, foreign.CenterZ + 9, false);
        int n = a.Buildings.All.Count();
        a.Handle(Host, new PlaceBuildingCommand("building.storehouse", (int)foreign.CenterX + 14, (int)foreign.CenterZ, 0));
        Assert.True(a.Buildings.All.Count() == n && s.LastNoticeTo(Host) == HomeClanRules.TextForeignCentre, $"the server refuses the site: {s.LastNoticeTo(Host)}");
        a.Teams.Relation(1, north).Stance = DiplomacyStance.Alliance;
        Assert.Equal(null, At(1, 15), "allies build together");
        a.Teams.Relation(1, north).Stance = DiplomacyStance.Neutral;
        a.EnsureTownCenter(3, foreign.CenterX + 20, foreign.CenterZ);
        a.Teams.Data.Teams.Add(new PlayerTeam { Id = 3, Name = "Nah", Members = { "p9" } });
        var near = a.Buildings.All.First(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == 3).GetFootprint();
        Assert.Equal(null, HomeClanRules.LandProblem(a.Teams, a.Buildings, 3, near.CenterX, near.CenterZ + 5), "villages side by side go on building");
        a.Teams.Get(north).Ai = a.Teams.Get(3).Ai = new AiVillage();
        Assert.Equal(null, At(1, 15), "villages of the game set no border");
    }

    static void Dedicated()
    {
        string dir = Path.Combine(Path.GetTempPath(), "gw49_ded_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
            var s = new Sink();
            var a = new GameAuthority(new WorldChanges(5) { Now = 100 }, new PileStore(), new NoNodes()) { Sink = s, GroundAt = (x, z) => 2f };
            string boss = new('a', 32), guest = new('b', 32);
            a.Chat.Admin = ServerAdmin.Load(Path.Combine(dir, "server.json"));
            a.Chat.Admin.Op(boss);
            a.OpenHome(0, false);
            Join(a, P2, boss);
            Join(a, P3, guest);
            Assert.True(a.CanControl(P2, 1, ClanRight.Manage) && !a.CanControl(P3, 1, ClanRight.Manage), "the admin is a member, the other a guest");
            a.Handle(P3, new DiplomacyCommand("request", 1));
            a.Handle(P2, new DiplomacyCommand("accept-request", Target: guest));
            Assert.True(a.CanControl(P3, 1, ClanRight.Manage), "the admin takes him in");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}
