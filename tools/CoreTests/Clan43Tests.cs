using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.43 clans: start stock only for a player's first clan, waiting time between foundings, abandoned clans rest
/// for their former members (strangers and kicked players cannot join), the rest expires, everything is saved.</summary>
public static class Clan43Tests
{
    const int P1 = NetConst.HostNetId, P2 = 2, P3 = 3;

    public static void Register(Action<string, Action> add)
    {
        add("clans 0.43: leave / found / return gives no second start stock; founding waits a day", FoundLoop);
        add("clans 0.43: a resting clan takes back former members only; kicked players and strangers are refused; the rest expires", Resting);
        add("clans 0.43: foundings, former members and 'abandoned since' are saved; debug op clears the wait in scripted runs", SaveAndDebug);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public string LastNoticeTo(int netId) => Events.Where(x => x.To == netId).Select(x => x.Event).OfType<NoticeEvent>().LastOrDefault()?.Text;
        public bool Noticed(int netId, string text) => Events.Any(x => x.To == netId && x.Event is NoticeEvent n && n.Text == text);
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
    }

    static (GameAuthority A, Sink S, WorldChanges W) Setup()
    {
        BuildingDatabase.LoadFromJson(File.ReadAllText(Path.Combine(Program.DataFolder, "buildings.json")));
        var s = new Sink();
        var w = new WorldChanges(5) { Now = 100 };
        var a = new GameAuthority(w, new PileStore(), new NoNodes()) { Sink = s, GroundAt = (x, z) => 2f };
        a.AddPlayer(P1, new Inventory(24), 10, 10);
        a.AddPlayer(P2, new Inventory(24), 120, 120);
        a.AddPlayer(P3, new Inventory(24), 400, 120);
        a.SetPlayerId(P1, "p1");
        a.SetPlayerId(P2, "p2");
        a.SetPlayerId(P3, "p3");
        a.SeedStartStock(VillageRules.DefaultTeam);
        a.EnsureTownCenter(VillageRules.DefaultTeam, 10, 10);
        return (a, s, w);
    }

    static int Stock(GameAuthority a, int team) => VillageRules.StartStock.Keys.Sum(k => a.VillageCount(team, k));

    static void FoundLoop()
    {
        var (a, s, w) = Setup();
        int full = VillageRules.StartStock.Values.Sum();
        a.Handle(P2, new DiplomacyCommand("found", Name: "Ahornbund"));
        int ta = a.TeamOf(P2);
        Assert.True(ta >= 2 && Stock(a, ta) == full, $"first clan gets the start stock ({Stock(a, ta)}/{full})");
        a.Handle(P2, new DiplomacyCommand("leave"));
        var clanA = a.Teams.Get(ta);
        Assert.True(clanA != null && clanA.Members.Count == 0 && clanA.AbandonedSince == 100 && clanA.FormerMembers.Contains("p2"), "the clan rests after the last member left");
        Assert.Equal(ClanRest.Resting, a.ClanRestOf(clanA), "resting");
        // Founding again at once: refused (waiting time).
        a.Handle(P2, new DiplomacyCommand("found", Name: "Birkenbund"));
        Assert.True(a.TeamOf(P2) == VillageRules.DefaultTeam && s.LastNoticeTo(P2)?.StartsWith("Einen neuen Clan kannst du erst in etwa") == true, $"wait refused: {s.LastNoticeTo(P2)}");
        // After one in-game day: founded, but without start stock.
        w.Now += ClanRules.FoundWaitSeconds + 1;
        a.Handle(P2, new DiplomacyCommand("found", Name: "Birkenbund"));
        int tb = a.TeamOf(P2);
        Assert.True(tb != ta && tb >= 2 && Stock(a, tb) == 0 && s.Noticed(P2, ClanRules.TextNoStartStock), $"second clan has no start stock ({Stock(a, tb)})");
        // Back to the first clan (former member): the second merges, nothing is doubled.
        a.Handle(P2, new DiplomacyCommand("join", ta));
        Assert.True(a.TeamOf(P2) == ta && a.Teams.Get(tb) == null, "returned; the empty second clan merged");
        Assert.True(Stock(a, ta) == full && a.Teams.Get(ta).AbandonedSince == null && !a.Teams.Get(ta).FormerMembers.Contains("p2"), $"stock not doubled ({Stock(a, ta)}/{full}), clan active again");
        // The loop again: leave, found (wait over), return - still no new stock.
        a.Handle(P2, new DiplomacyCommand("leave"));
        w.Now += ClanRules.FoundWaitSeconds + 1;
        a.Handle(P2, new DiplomacyCommand("found", Name: "Cedernbund"));
        int tc = a.TeamOf(P2);
        a.Handle(P2, new DiplomacyCommand("request", ta, Travel: true));
        Assert.True(tc >= 2 && a.TeamOf(P2) == ta && Stock(a, ta) == full, $"second loop: still {Stock(a, ta)}/{full}");
    }

    static void Resting()
    {
        var (a, s, w) = Setup();
        a.Handle(P2, new DiplomacyCommand("found", Name: "Ahornbund"));
        int ta = a.TeamOf(P2);
        a.Handle(P2, new DiplomacyCommand("invite", Player: P3));
        a.Handle(P2, new DiplomacyCommand("leave")); // P3 is only invited: the clan rests, the invitation ends
        var clan = a.Teams.Get(ta);
        Assert.True(clan.Members.Count == 0 && clan.Invites.Count == 0, "old invitations end when the clan rests");
        a.Handle(P3, new DiplomacyCommand("join", ta));
        Assert.True(a.TeamOf(P3) == VillageRules.DefaultTeam && s.LastNoticeTo(P3) == ClanRules.TextAbandoned, "a stranger cannot join");
        a.Handle(P3, new DiplomacyCommand("request", ta));
        Assert.True(a.TeamOf(P3) == VillageRules.DefaultTeam && clan.Requests.Count == 0 && s.LastNoticeTo(P3) == ClanRules.TextAbandoned, "nor ask (nobody to answer)");
        a.Handle(P2, new DiplomacyCommand("join", ta));
        Assert.Equal(ta, a.TeamOf(P2), "the former member returns");
        // A kicked member is no former member.
        a.Handle(P2, new DiplomacyCommand("invite", Player: P3));
        a.Handle(P3, new DiplomacyCommand("join", ta));
        Assert.Equal(ta, a.TeamOf(P3), "invited player joins the active clan");
        a.Handle(P2, new DiplomacyCommand("kick", Target: "p3"));
        a.Handle(P2, new DiplomacyCommand("leave"));
        a.Handle(P3, new DiplomacyCommand("join", ta));
        Assert.True(a.TeamOf(P3) == VillageRules.DefaultTeam && !clan.FormerMembers.Contains("p3"), "a kicked player cannot return alone");
        // The rest expires: nobody joins any more (0.47 turns it into a village of its own).
        w.Now += ClanRules.RestSeconds + 1;
        Assert.Equal(ClanRest.Expired, a.ClanRestOf(clan), "expired");
        a.Handle(P2, new DiplomacyCommand("join", ta));
        Assert.True(a.TeamOf(P2) == VillageRules.DefaultTeam && s.LastNoticeTo(P2) == ClanRules.TextExpired, "former member refused after the rest");
        // An active clan still needs an invitation.
        a.Handle(P1, new DiplomacyCommand("found", Name: "Eschenbund"));
        a.Handle(P3, new DiplomacyCommand("join", a.TeamOf(P1)));
        Assert.True(a.TeamOf(P3) == VillageRules.DefaultTeam && s.LastNoticeTo(P3) == DiplomacyRules.TextNoInvite, "no invitation, no join");
    }

    static void SaveAndDebug()
    {
        var (a, s, w) = Setup();
        a.Handle(P2, new DiplomacyCommand("found", Name: "Ahornbund"));
        int ta = a.TeamOf(P2);
        a.Handle(P2, new DiplomacyCommand("leave"));
        string folder = Program.NewTempFolder("clans43");
        a.Teams.Save(folder);
        var back = new TeamStore();
        back.Load(folder);
        var bt = back.Get(ta);
        Assert.True(back.LastError == null && bt != null && bt.AbandonedSince == 100 && bt.FormerMembers.Contains("p2"), "resting clan back");
        Assert.True(ClanRules.FoundedBefore(back, "p2") && ClanRules.FoundWaitLeft(back, "p2", 100) > 0, "founding time back");
        Assert.True(a.Teams.ToData().Teams.Single(t => t.Id == ta).FormerMembers.Contains("p2"), "clients see the former members (button 'Zurückkehren')");
        // Scripted runs: the debug op clears the wait (refused silently without debug commands).
        a.Handle(P2, new DiplomacyCommand("debug-found-wait"));
        Assert.True(ClanRules.FoundWaitLeft(a.Teams, "p2", w.Now) > 0, "no debug commands: wait stays");
        a.AllowDebugCommands = true;
        a.Handle(P2, new DiplomacyCommand("debug-found-wait"));
        Assert.Equal(0.0, ClanRules.FoundWaitLeft(a.Teams, "p2", w.Now), "debug: wait cleared");
        a.Handle(P2, new DiplomacyCommand("found", Name: "Birkenbund"));
        Assert.True(a.TeamOf(P2) >= 2 && a.TeamOf(P2) != ta && Stock(a, a.TeamOf(P2)) == 0, "founded after the cleared wait, no start stock");
    }
}
