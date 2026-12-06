using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.30 clans (stage 49): members control everything like the leader (TeamRules.CanControl), invitations,
/// join requests, kick, leadership, the clan setting "Mitglieder dürfen alles", merging an abandoned clan, saving.</summary>
public static class ClanTests
{
    const int P1 = NetConst.HostNetId, P2 = 2, P3 = 3, P4 = 4;
    const string Wood = "item.wood", Stone = "item.stone";

    public static void Register(Action<string, Action> add)
    {
        add("clans: TeamRules.CanControl is team membership only; ranks only limit managing when the setting is off", CanControl);
        add("clans: a member changes job priorities, builds, uses and demolishes clan buildings like the leader; outsiders are refused", MembersEqual);
        add("clans: invite / accept / decline, join request any member accepts, kick, leader handover, leader leaves", Membership);
        add("clans: setting 'Mitglieder dürfen alles' off: members play, only the leader manages; on again: all equal", Ranks);
        add("clans: joining moves the hero to the clan; the joiner's abandoned clan merges (buildings, workers, stock)", JoinMerge);
        add("clans: any member accepts a trade offer to the clan; teams.json keeps ranks/requests; 0.19 file loads; capture = sync save", TradeAndSave);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
        public string LastNoticeTo(int netId) => Events.Where(x => x.To == netId).Select(x => x.Event).OfType<NoticeEvent>().LastOrDefault()?.Text;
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
        a.AddPlayer(P2, new Inventory(24), 120, 120);
        a.AddPlayer(P3, new Inventory(24), 400, 120);
        a.AddPlayer(P4, new Inventory(24), 120, 400);
        a.SetPlayerId(P1, "p1");
        a.SetPlayerId(P2, "p2");
        a.SetPlayerId(P3, "p3");
        a.SetPlayerId(P4, "p4");
        a.SeedStartStock(VillageRules.DefaultTeam);
        a.EnsureTownCenter(VillageRules.DefaultTeam, 10, 10);
        return (a, s);
    }

    /// <summary>P2 founds "Nordbund" and P3 joins it (invited, stays where it is).</summary>
    static int Clan(GameAuthority a)
    {
        a.Handle(P2, new DiplomacyCommand("found", Name: "Nordbund"));
        int t = a.TeamOf(P2);
        a.Handle(P2, new DiplomacyCommand("invite", Player: P3));
        a.Handle(P3, new DiplomacyCommand("join", t));
        return t;
    }

    static Building TownCentreOf(GameAuthority a, int team) => a.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team);

    static void CanControl()
    {
        Assert.True(TeamRules.CanControl(3, 3) && !TeamRules.CanControl(3, 4) && TeamRules.CanControl(1, 1), "same team = control");
        var store = new TeamStore();
        store.ReplaceAll(new TeamsData { Teams = { new PlayerTeam { Id = 2, Name = "A", Founder = "lead", Members = { "lead", "m" } } } });
        Assert.True(TeamRules.CanControl(store, "m", 2, ClanRight.Manage) && TeamRules.CanControl(store, "lead", 2, ClanRight.Manage), "default: members may all");
        Assert.False(TeamRules.CanControl(store, "x", 2, ClanRight.Use), "outsider (team 1) cannot use clan things");
        Assert.True(TeamRules.CanControl(store, "x", 1, ClanRight.Manage), "team 1 has no ranks");
        store.Get(2).MembersMayAll = false;
        Assert.True(TeamRules.CanControl(store, "m", 2, ClanRight.Use), "setting off: members still use");
        Assert.False(TeamRules.CanControl(store, "m", 2, ClanRight.Manage), "setting off: members do not manage");
        Assert.True(TeamRules.CanControl(store, "lead", 2, ClanRight.Manage), "setting off: the leader manages");
        Assert.Equal("Anführer", TeamRules.RankOf(store.Get(2), "lead"), "rank text");
        var t = store.Get(2);
        Assert.True(TeamRules.HandOver(t, "m") && t.Founder == "m" && !TeamRules.HandOver(t, "x"), "handover to members only");
        Assert.True(TeamRules.RemoveMember(t, "m") && t.Founder == "lead", "leader leaves: leadership passes on");
        Assert.True(DiplomacyRules.MayUse(2, 2) && !DiplomacyRules.MayUse(2, 3), "MayUse = CanControl");
    }

    static void MembersEqual()
    {
        var (a, s) = Setup();
        int t = Clan(a);
        Assert.True(a.TeamOf(P3) == t && a.CanControl(P3, t, ClanRight.Manage), "member controls the clan");
        var tc = TownCentreOf(a, t);
        string cat = JobRules.Keys.First();
        a.Handle(P3, new JobPriorityCommand(cat, 0));
        Assert.Equal(0, JobRules.Priority(a.Village.JobsOf(t), JobRules.Parse(cat).Value), "member changed the founder's job priorities");
        a.Handle(P3, new ResearchCommand("tech.none", tc.Id));
        Assert.True(s.LastNoticeTo(P3) != DiplomacyRules.TextNotYours && s.LastNoticeTo(P3) != TeamRules.TextLeaderOnly, "member may start research");
        int before = s.Events.Count;
        a.Handle(P3, new TrainUnitCommand(tc.Id, 1));
        Assert.True(s.Events.Skip(before).Select(e => e.Event).OfType<NoticeEvent>().All(n => n.Text != DiplomacyRules.TextNotYours), "member trains in the clan's town centre");
        a.Handle(P3, new VillageWithdrawCommand(tc.Id, VillageRules.Water, 1));
        Assert.True(s.LastNoticeTo(P3) != DiplomacyRules.TextNotYours, "member takes from the clan stock");
        long w = a.SpawnWorker(t, tc.X + 6, tc.Z + 6);
        Assert.True(a.OrderUnits(P3, new UnitOrderCommand(new List<long> { w }, UnitOrder.Move, tc.X + 9, tc.Z + 9)) > 0, "member orders the clan's worker");
        // Outsiders (team 1) are refused on the clan's things, and the clan on team 1's.
        a.Handle(P4, new RemoveBuildingCommand(tc.Id));
        Assert.True(a.Buildings.Get(tc.Id) != null && s.LastNoticeTo(P4) == DiplomacyRules.TextNotYours, "outsider cannot tear down");
        a.Handle(P4, new VillageWithdrawCommand(tc.Id, VillageRules.Water, 1));
        Assert.Equal(DiplomacyRules.TextNotYours, s.LastNoticeTo(P4), "outsider cannot take from the clan stock");
        Assert.Equal(0, a.OrderUnits(P4, new UnitOrderCommand(new List<long> { w }, UnitOrder.Move, 0, 0)), "outsider cannot order clan workers");
        // A member demolishes a building the leader placed (Owner is information only).
        var hut = new Building { Id = 0, Def = "building.chest", X = tc.X + 12, Z = tc.Z + 12, Team = t, Owner = "p2" };
        hut = a.Buildings.Add(hut);
        a.UpdatePosition(P3, hut.X + 2, hut.Z + 2, false);
        a.Handle(P3, new RemoveBuildingCommand(hut.Id));
        Assert.True(a.Buildings.Get(hut.Id) == null, "member tears down the leader's building");
    }

    static void Membership()
    {
        var (a, s) = Setup();
        a.Handle(P2, new DiplomacyCommand("found", Name: "Nordbund"));
        int t = a.TeamOf(P2);
        // Invite, decline, invite again, accept.
        a.Handle(P2, new DiplomacyCommand("invite", Player: P3));
        Assert.True(a.Teams.Get(t).Invites.Contains("p3"), "invited");
        a.Handle(P3, new DiplomacyCommand("decline-invite", t));
        Assert.True(!a.Teams.Get(t).Invites.Contains("p3") && a.TeamOf(P3) == 1, "declined");
        a.Handle(P2, new DiplomacyCommand("invite", Target: "p3"));
        a.Handle(P3, new DiplomacyCommand("join", t));
        Assert.Equal(t, a.TeamOf(P3), "accepted");
        // Join request: P4 asks, the member P3 (not the leader) accepts.
        a.Handle(P4, new DiplomacyCommand("request", t));
        Assert.True(a.Teams.Get(t).Requests.Contains("p4") && a.TeamOf(P4) == 1, "request open");
        a.Handle(P4, new DiplomacyCommand("join", t));
        Assert.Equal(1, a.TeamOf(P4), "a request is no invitation");
        a.Handle(P3, new DiplomacyCommand("accept-request", Target: "p4"));
        Assert.True(a.TeamOf(P4) == t && a.Teams.Get(t).Requests.Count == 0, "member accepted the request");
        // Kick: the leader cannot be kicked; a member can be.
        a.Handle(P3, new DiplomacyCommand("kick", Target: "p2"));
        Assert.True(a.TeamOf(P2) == t && s.LastNoticeTo(P3) == TeamRules.TextKickLeader, "leader stays");
        a.Handle(P3, new DiplomacyCommand("kick", Target: "p4"));
        Assert.True(a.TeamOf(P4) == 1 && s.LastNoticeTo(P4)?.Contains("entfernt") == true, "kicked back to team 1");
        a.Handle(P4, new DiplomacyCommand("request", t));
        a.Handle(P2, new DiplomacyCommand("decline-request", Target: "p4"));
        Assert.True(a.TeamOf(P4) == 1 && a.Teams.Get(t).Requests.Count == 0, "request declined");
        // Leader handover; only the leader hands over.
        a.Handle(P3, new DiplomacyCommand("leader", Target: "p3"));
        Assert.True(a.Teams.Get(t).Founder == "p2" && s.LastNoticeTo(P3) == TeamRules.TextOnlyLeader, "only the leader hands over");
        a.Handle(P2, new DiplomacyCommand("leader", Target: "p3"));
        Assert.Equal("p3", a.Teams.Get(t).Founder, "leadership handed over");
        // Leader leaves: the next member leads.
        a.Handle(P3, new DiplomacyCommand("leave"));
        Assert.True(a.TeamOf(P3) == 1 && a.Teams.Get(t).Founder == "p2", "leadership passes on");
        Assert.True(s.Events.Any(e => e.Event is TeamsEvent te && te.Data.NetTeams.TryGetValue(P2, out int x) && x == t), "net ids of clan members go to the clients");
    }

    static void Ranks()
    {
        var (a, s) = Setup();
        int t = Clan(a);
        string cat = JobRules.Keys.First();
        a.Handle(P3, new DiplomacyCommand("setting", Name: "all-off"));
        Assert.True(a.Teams.Get(t).MembersMayAll && s.LastNoticeTo(P3) == TeamRules.TextOnlyLeader, "only the leader changes the setting");
        a.Handle(P2, new DiplomacyCommand("setting", Name: "all-off"));
        Assert.False(a.Teams.Get(t).MembersMayAll, "setting off");
        int prio = JobRules.Priority(a.Village.JobsOf(t), JobRules.Parse(cat).Value);
        a.Handle(P3, new JobPriorityCommand(cat, prio == 0 ? 2 : 0));
        Assert.True(JobRules.Priority(a.Village.JobsOf(t), JobRules.Parse(cat).Value) == prio && s.LastNoticeTo(P3) == TeamRules.TextLeaderOnly, "member cannot manage");
        var tc = TownCentreOf(a, t);
        a.Handle(P3, new RemoveBuildingCommand(tc.Id));
        Assert.True(a.Buildings.Get(tc.Id) != null && s.LastNoticeTo(P3) == TeamRules.TextLeaderOnly, "member cannot demolish");
        a.Handle(P3, new DiplomacyCommand("invite", Player: P4));
        Assert.True(!a.Teams.Get(t).Invites.Contains("p4"), "member cannot invite");
        long w = a.SpawnWorker(t, tc.X + 6, tc.Z + 6);
        Assert.True(a.OrderUnits(P3, new UnitOrderCommand(new List<long> { w }, UnitOrder.Move, tc.X + 9, tc.Z + 9)) > 0, "member still orders workers");
        a.Handle(P2, new JobPriorityCommand(cat, prio == 0 ? 2 : 0));
        Assert.True(JobRules.Priority(a.Village.JobsOf(t), JobRules.Parse(cat).Value) != prio, "leader manages");
        a.Handle(P2, new DiplomacyCommand("setting", Name: "all-on"));
        a.Handle(P3, new JobPriorityCommand(cat, prio));
        Assert.Equal(prio, JobRules.Priority(a.Village.JobsOf(t), JobRules.Parse(cat).Value), "on again: member manages");
    }

    static void JoinMerge()
    {
        var (a, s) = Setup();
        a.Handle(P2, new DiplomacyCommand("found", Name: "Nordbund"));
        a.Handle(P3, new DiplomacyCommand("found", Name: "Südmark"));
        int t2 = a.TeamOf(P2), t3 = a.TeamOf(P3);
        var tc2 = TownCentreOf(a, t2);
        var tc3 = TownCentreOf(a, t3);
        long w3 = a.SpawnWorker(t3, tc3.X + 6, tc3.Z + 6);
        a.Village.Add(t3, Stone, 77);
        int stone2 = a.VillageCount(t2, Stone);
        a.Handle(P2, new DiplomacyCommand("invite", Player: P3));
        a.Handle(P3, new DiplomacyCommand("join", t2, Travel: true));
        Assert.Equal(t2, a.TeamOf(P3), "joined");
        Assert.True(a.Teams.Get(t3) == null && a.Teams.RelationOf(t2, t3) == null, "the abandoned clan is gone");
        Assert.True(VillageRules.TeamOf(a.Buildings.Get(tc3.Id)) == t2, "its town centre belongs to the clan now");
        Assert.Equal(t2, a.Units.Get(w3).Team, "its worker too");
        Assert.True(a.VillageCount(t2, Stone) >= stone2 + 77 && a.VillageCount(t3, Stone) == 0, "its stock merged");
        Assert.True(s.Events.Any(e => e.To == P3 && e.Event is FactionTravelEvent), "the hero travelled");
        a.TryGetPosition(P3, out double x, out double z);
        var f2 = tc2.GetFootprint();
        var f3 = tc3.GetFootprint();
        double d = Math.Min(f2.DistanceTo(x, z), f3.DistanceTo(x, z));
        Assert.True(d < 12, $"next to a clan town centre ({d:0.0} m)");
        // Joining from team 1 merges nothing (team 1 is shared); staying is possible.
        a.TryGetPosition(P4, out double x4, out double z4);
        a.Handle(P2, new DiplomacyCommand("invite", Player: P4));
        a.Handle(P4, new DiplomacyCommand("join", t2));
        a.TryGetPosition(P4, out double x4b, out double z4b);
        Assert.True(a.TeamOf(P4) == t2 && x4 == x4b && z4 == z4b && TownCentreOf(a, 1) != null, "stays where it is, team 1 untouched");
        // Travel later.
        a.Handle(P4, new DiplomacyCommand("travel"));
        a.TryGetPosition(P4, out x4b, out z4b);
        Assert.True(x4b != x4 || z4b != z4, "travel to the clan");
    }

    static void TradeAndSave()
    {
        var (a, s) = Setup();
        int t = Clan(a);
        a.Village.Add(1, Wood, 40);
        a.Village.Add(t, Stone, 30);
        a.InventoryOf(P1).Add(Wood, 11); // 0.31: trades use what the heroes carry, not the stockpile
        a.InventoryOf(P3).Add(Stone, 5);
        a.Handle(P1, new TradeCommand("offer", To: P2, Give: new List<ItemStack> { new(Wood, 10) }, Want: new List<ItemStack> { new(Stone, 5) }));
        var o = a.Teams.Data.Trades.Single();
        a.Handle(P4, new TradeCommand("accept", o.Id));
        Assert.Equal(1, a.Teams.Data.Trades.Count, "an outsider cannot accept");
        a.Handle(P3, new TradeCommand("accept", o.Id));
        Assert.True(a.Teams.Data.Trades.Count == 0 && a.InventoryOf(P3).Count(Wood) == 10 && a.InventoryOf(P1).Count(Stone) == 5 && a.VillageCount(t, Stone) == 30,
            "a member (not the addressed founder) accepted with its own carried goods");
        a.Handle(P1, new TradeCommand("offer", To: P2, Give: new List<ItemStack> { new(Wood, 1) }));
        a.Handle(P3, new TradeCommand("decline", a.Teams.Data.Trades.Single().Id));
        Assert.Equal(0, a.Teams.Data.Trades.Count, "a member declined");

        a.Handle(P2, new DiplomacyCommand("setting", Name: "all-off"));
        a.Handle(P4, new DiplomacyCommand("request", t));
        string folder = Program.NewTempFolder("clans");
        a.Teams.Save(folder);
        var back = new TeamStore();
        back.Load(folder);
        var bt = back.Get(t);
        Assert.True(bt != null && !bt.MembersMayAll && bt.Requests.Contains("p4") && bt.Founder == "p2" && bt.Members.Count == 2, "ranks, setting, requests back");
        Assert.Equal(0, back.Data.NetTeams.Count, "net ids are not saved");
        // Capture (async save) writes the same bytes as the synchronous save.
        byte[] sync = File.ReadAllBytes(Path.Combine(folder, TeamStore.FileName));
        var cap = a.Teams.CaptureSave(folder);
        Assert.True(cap.Bytes != null && cap.Bytes.SequenceEqual(sync), "capture = sync save");
        // A 0.19/0.20 teams.json (no ranks, no requests) loads: everybody may all.
        string old = Program.NewTempFolder("clans019");
        File.WriteAllText(Path.Combine(old, TeamStore.FileName),
            "{\"version\":1,\"teams\":[{\"id\":2,\"name\":\"Altbund\",\"founder\":\"p2\",\"members\":[\"p2\",\"p3\"],\"invites\":[]}],\"relations\":[]}");
        var oldStore = new TeamStore();
        oldStore.Load(old);
        var ot = oldStore.Get(2);
        Assert.True(oldStore.LastError == null && ot != null && ot.MembersMayAll && ot.Requests.Count == 0 && oldStore.TeamOfPlayer("p3") == 2, "old file loads, members may all");
        Assert.True(TeamRules.CanControl(oldStore, "p3", 2, ClanRight.Manage), "old clans: members equal");
    }
}
