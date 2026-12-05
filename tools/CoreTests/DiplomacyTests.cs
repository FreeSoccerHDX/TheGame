using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ModularSandbox.Game;
using ModularSandbox.Net;

namespace ModularSandbox.CoreTests;

/// <summary>0.19 player factions and diplomacy (stage 49): teams, ownership, stances, trade transaction, PvP setting, save.</summary>
public static class DiplomacyTests
{
    const int P1 = NetConst.HostNetId, P2 = 2, P3 = 3;
    const string Wood = "item.wood", Stone = "item.stone";

    public static void Register(Action<string, Action> add)
    {
        add("diplomacy: without factions everybody is team 1; found gives an own team with town centre and stock; invite, join, leave", Teams);
        add("diplomacy: buildings of another team cannot be used or torn down; own ones can; unit orders stay own-team", Ownership);
        add("diplomacy: alliance needs consent, war is declared alone, peace after war needs consent; both sides see it", Stances);
        add("diplomacy: trade moves all goods or none (missing goods, at war, gone offer), only the receiver accepts", Trade);
        add("diplomacy: PvP off refuses damage between teams; on, only at war; NPC relations stay per team", Pvp);
        add("diplomacy: teams.json round trip; no file = team 1; co-op worlds write no file; snapshot and mirror", SaveAndMirror);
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
        a.AddPlayer(P3, new Inventory(24), 125, 120);
        a.SetPlayerId(P1, "p1");
        a.SetPlayerId(P2, "p2");
        a.SetPlayerId(P3, "p3");
        a.SeedStartStock(VillageRules.DefaultTeam);
        a.EnsureTownCenter(VillageRules.DefaultTeam, 10, 10);
        return (a, s);
    }

    static Building TownCentreOf(GameAuthority a, int team) => a.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && VillageRules.TeamOf(b) == team);

    static void Teams()
    {
        var (a, s) = Setup();
        Assert.True(a.TeamOf(P1) == 1 && a.TeamOf(P2) == 1, "co-op: everybody team 1");
        a.Handle(P2, new DiplomacyCommand("found", Name: "  Nordbund "));
        int t2 = a.TeamOf(P2);
        Assert.True(t2 >= 2 && a.TeamOf(P1) == 1, $"founder in own team ({t2})");
        Assert.Equal("Nordbund", a.Teams.Get(t2).Name, "name cleaned");
        Assert.True(TownCentreOf(a, t2) != null, "own town centre");
        Assert.True(a.VillageCount(t2, VillageRules.Water) > 0 && a.Village.FoodPoints(t2) > 0, "start stock");
        Assert.True(s.Events.Any(e => e.To == 0 && e.Event is TeamsEvent te && te.Data.Teams.Any(t => t.Id == t2)), "TeamsEvent to everybody");
        a.Handle(P3, new DiplomacyCommand("found", Name: "nordbund"));
        Assert.Equal(DiplomacyRules.TextNameTaken, s.LastNoticeTo(P3), "name taken");
        a.Handle(P3, new DiplomacyCommand("join", t2));
        Assert.Equal(1, a.TeamOf(P3), "no join without invitation");
        a.Handle(P2, new DiplomacyCommand("invite", Player: P3));
        Assert.True(a.Teams.Get(t2).Invites.Contains("p3"), "invited");
        a.Handle(P3, new DiplomacyCommand("join", t2));
        Assert.Equal(t2, a.TeamOf(P3), "joined");
        a.Handle(P2, new DiplomacyCommand("leave"));
        Assert.True(a.TeamOf(P2) == 1 && a.Teams.Get(t2).Founder == "p3", "founder left, p3 leads");
        Assert.Equal(1, a.Buildings.All.Count(b => VillageRules.TeamOf(b) == t2 && b.Def == VillageRules.TownCenter), "buildings stay with the faction");
    }

    static void Ownership()
    {
        var (a, s) = Setup();
        a.Handle(P2, new DiplomacyCommand("found", Name: "Nordbund"));
        int t2 = a.TeamOf(P2);
        var tc1 = TownCentreOf(a, 1);
        var tc2 = TownCentreOf(a, t2);
        int n = a.Buildings.All.Count;
        a.Handle(P2, new RemoveBuildingCommand(tc1.Id));
        Assert.True(a.Buildings.Get(tc1.Id) != null && s.LastNoticeTo(P2) == DiplomacyRules.TextNotYours, "cannot tear down another team's building");
        a.Handle(P1, new TrainUnitCommand(tc2.Id, 1));
        Assert.Equal(DiplomacyRules.TextNotYours, s.LastNoticeTo(P1), "cannot train in another team's town centre");
        a.Handle(P1, new VillageWithdrawCommand(tc2.Id, VillageRules.Water, 5));
        Assert.Equal(DiplomacyRules.TextNotYours, s.LastNoticeTo(P1), "cannot take from another team's stock");
        Assert.Equal(n, a.Buildings.All.Count, "nothing removed");
        long w1 = a.SpawnWorker(1, 12, 12);
        a.Handle(P2, new UnitOrderCommand(new List<long> { w1 }, UnitOrder.Move, 20, 20));
        Assert.Equal(GameAuthority.TextNotYourUnit, s.LastNoticeTo(P2), "cannot order another team's worker");
        s.Events.Clear();
        a.Handle(P1, new TrainUnitCommand(tc1.Id, 1));
        Assert.True(s.LastNoticeTo(P1) != DiplomacyRules.TextNotYours, "own building works");
    }

    static void Stances()
    {
        var (a, s) = Setup();
        a.Handle(P2, new DiplomacyCommand("found", Name: "Nordbund"));
        a.Handle(P3, new DiplomacyCommand("found", Name: "Südmark"));
        int t2 = a.TeamOf(P2), t3 = a.TeamOf(P3);
        Assert.Equal(DiplomacyStance.Neutral, a.StanceOf(t2, t3), "neutral by default");
        a.Handle(P2, new DiplomacyCommand("alliance", t3));
        Assert.True(a.StanceOf(t2, t3) == DiplomacyStance.Neutral && a.Teams.RelationOf(t3, t2).ProposedBy == t2, "proposal open");
        a.Handle(P2, new DiplomacyCommand("accept", t3));
        Assert.Equal(DiplomacyStance.Neutral, a.StanceOf(t2, t3), "own proposal cannot be accepted by the proposer");
        a.Handle(P3, new DiplomacyCommand("accept", t2));
        Assert.True(a.StanceOf(t2, t3) == DiplomacyStance.Alliance && a.StanceOf(t3, t2) == DiplomacyStance.Alliance, "alliance both ways");
        var mirror = new TeamStore();
        mirror.ReplaceAll(s.Events.Select(e => e.Event).OfType<TeamsEvent>().Last().Data);
        Assert.Equal(DiplomacyStance.Alliance, mirror.Stance(t3, t2), "mirror sees the alliance");
        a.Handle(P3, new DiplomacyCommand("war", t2));
        Assert.Equal(DiplomacyStance.War, a.StanceOf(t2, t3), "war declared alone");
        a.Handle(P2, new DiplomacyCommand("alliance", t3));
        Assert.True(a.StanceOf(t2, t3) == DiplomacyStance.War && s.LastNoticeTo(P2) == DiplomacyRules.TextWarFirst, "no alliance during war");
        a.Handle(P2, new DiplomacyCommand("peace", t3));
        Assert.Equal(DiplomacyStance.War, a.StanceOf(t2, t3), "peace needs consent");
        a.Handle(P3, new DiplomacyCommand("peace", t2));
        Assert.Equal(DiplomacyStance.Neutral, a.StanceOf(t2, t3), "peace accepted");
        Assert.Equal(DiplomacyStance.Alliance, a.StanceOf(t2, t2), "own team counts as allied");
        Assert.Equal(DiplomacyStance.Neutral, a.StanceOf(1, t2), "team 1 neutral");
    }

    static void Trade()
    {
        var (a, s) = Setup();
        a.Handle(P2, new DiplomacyCommand("found", Name: "Nordbund"));
        int t2 = a.TeamOf(P2);
        a.Village.Add(1, Wood, 40);
        a.Village.Add(t2, Stone, 30);
        var give = new List<ItemStack> { new(Wood, 10) };
        var want = new List<ItemStack> { new(Stone, 5) };
        a.Handle(P1, new TradeCommand("offer", To: P2, Give: give, Want: want));
        var o = a.Teams.Data.Trades.Single();
        Assert.True(o.FromTeam == 1 && o.ToTeam == t2, "offer between the teams");
        a.Handle(P1, new TradeCommand("accept", o.Id));
        Assert.True(a.Teams.Data.Trades.Count == 1 && a.VillageCount(1, Wood) == 40, "the sender cannot accept");
        a.Handle(P2, new TradeCommand("accept", o.Id));
        Assert.True(a.VillageCount(1, Wood) == 30 && a.VillageCount(t2, Wood) == 10, "wood moved");
        Assert.True(a.VillageCount(t2, Stone) == 25 && a.VillageCount(1, Stone) == 5, "stone moved");
        Assert.Equal(0, a.Teams.Data.Trades.Count, "offer done");
        Assert.True(s.Events.Any(e => e.Event is VillageEvent v && v.Team == t2 && v.Items?.ContainsKey(Wood) == true), "stock synced");
        // Missing goods on the receiver's side: nothing moves.
        a.Handle(P1, new TradeCommand("offer", To: P2, Give: give, Want: new List<ItemStack> { new(Stone, 500) }));
        var o2 = a.Teams.Data.Trades.Single();
        a.Handle(P2, new TradeCommand("accept", o2.Id));
        Assert.True(a.VillageCount(1, Wood) == 30 && a.VillageCount(t2, Stone) == 25 && s.LastNoticeTo(P2).StartsWith(DiplomacyRules.TextTradeMissing), "all or nothing");
        a.Handle(P2, new TradeCommand("decline", o2.Id));
        Assert.Equal(0, a.Teams.Data.Trades.Count, "declined");
        // Sender lacks the goods: refused at once.
        a.Handle(P1, new TradeCommand("offer", To: P2, Give: new List<ItemStack> { new(Wood, 999) }, Want: want));
        Assert.True(a.Teams.Data.Trades.Count == 0 && s.LastNoticeTo(P1).StartsWith(DiplomacyRules.TextTradeMissing), "cannot offer what is missing");
        // At war: no trade; war also ends open offers.
        a.Handle(P1, new TradeCommand("offer", To: P2, Give: give, Want: want));
        long id = a.Teams.Data.Trades.Single().Id;
        a.Handle(P2, new DiplomacyCommand("war", 1));
        Assert.Equal(0, a.Teams.Data.Trades.Count, "war ends offers");
        a.Handle(P2, new TradeCommand("accept", id));
        Assert.Equal(30, a.VillageCount(1, Wood), "nothing after war");
        a.Handle(P1, new TradeCommand("offer", To: P2, Give: give, Want: want));
        Assert.True(a.Teams.Data.Trades.Count == 0 && s.LastNoticeTo(P1) == DiplomacyRules.TextAtWar, "no offers at war");
        // Same team: no trade.
        a.Handle(P3, new TradeCommand("offer", To: P1, Give: give, Want: want));
        Assert.Equal(0, a.Teams.Data.Trades.Count, "same team");
        // The pure rule.
        var rule = new TradeOffer { FromTeam = 1, ToTeam = 2, Give = give, Want = want };
        Assert.Equal(null, DiplomacyRules.TradeProblem(rule, DiplomacyStance.Alliance, (t, i) => 100, (t, i) => int.MaxValue), "rule ok");
        Assert.True(DiplomacyRules.TradeProblem(rule, DiplomacyStance.Neutral, (t, i) => 100, (t, i) => t == 2 && i == Wood ? 3 : int.MaxValue)?.StartsWith(DiplomacyRules.TextTradeNoRoom) == true, "rule: no room");
        Assert.True(DiplomacyRules.CleanLines(new[] { new ItemStack(Wood, 2), new ItemStack(Wood, 3) }).Single().Count == 5, "lines merged");
        Assert.True(DiplomacyRules.CleanLines(new[] { new ItemStack(Wood, -2) }) == null, "negative refused");
    }

    static void Pvp()
    {
        var (a, s) = Setup();
        a.Handle(P2, new DiplomacyCommand("found", Name: "Nordbund"));
        int t2 = a.TeamOf(P2);
        long w = a.SpawnWorker(1, 120.5, 120.5);
        var u = a.Units.Get(w);
        var tc1 = TownCentreOf(a, 1);
        a.Handle(P2, new HitEnemyCommand(w));
        Assert.True(u.Damage == 0 && s.LastNoticeTo(P2) == DiplomacyRules.TextPvpOff, "PvP off: refused");
        a.Handle(P2, new HitBuildingCommand(tc1.Id));
        Assert.True(tc1.Damage == 0 && s.LastNoticeTo(P2) == DiplomacyRules.TextPvpOff, "PvP off: building refused");
        a.Handle(P2, new DiplomacyCommand("war", 1));
        a.Handle(P2, new HitEnemyCommand(w));
        Assert.True(u.Damage == 0 && s.LastNoticeTo(P2) == DiplomacyRules.TextPvpOff, "PvP off: refused even at war");
        a.PvpEnabled = true;
        a.Handle(P3, new HitEnemyCommand(w));
        Assert.True(u.Damage == 0, "own team (team 1) is no target");
        a.Handle(P2, new HitEnemyCommand(w));
        Assert.True(u.Damage > 0, "PvP on + war: damage");
        a.Handle(P1, new DiplomacyCommand("peace", t2));
        a.Handle(P2, new DiplomacyCommand("accept", 1));
        float d = u.Damage;
        a.Changes.Now += 10;
        a.Handle(P2, new HitEnemyCommand(w));
        Assert.True(u.Damage == d && s.LastNoticeTo(P2) == DiplomacyRules.TextNotAtWar, "PvP on, at peace: refused");
        Assert.Equal(null, DiplomacyRules.DamageProblem(true, DiplomacyStance.War, 2, 3), "rule: war + pvp");
        Assert.Equal(DiplomacyRules.TextPvpOff, DiplomacyRules.DamageProblem(false, DiplomacyStance.War, 2, 3), "rule: pvp off");
        // NPC factions keep one relation per team (FactionState.Relations by team).
        var f = new FactionState();
        FactionRules.Relation(f, 1);
        f.Relations = new Dictionary<int, double> { [1] = 30, [t2] = -50 };
        Assert.True(FactionRules.Relation(f, 1) == 30 && FactionRules.Relation(f, t2) == -50, "NPC relation per team");
    }

    static void SaveAndMirror()
    {
        var (a, s) = Setup();
        string folder = Program.NewTempFolder("teams");
        a.Teams.Save(folder);
        Assert.False(File.Exists(Path.Combine(folder, TeamStore.FileName)), "co-op world: no teams.json");
        var empty = new TeamStore();
        empty.Load(folder);
        Assert.True(!empty.FromFile && empty.TeamOfPlayer("p1") == 1 && empty.LastError == null, "no file = team 1");
        a.Handle(P2, new DiplomacyCommand("found", Name: "Nordbund"));
        a.Handle(P3, new DiplomacyCommand("found", Name: "Südmark"));
        int t2 = a.TeamOf(P2), t3 = a.TeamOf(P3);
        a.Handle(P2, new DiplomacyCommand("war", t3));
        a.Village.Add(t2, Wood, 5);
        a.Handle(P2, new TradeCommand("offer", To: P1, Give: new List<ItemStack> { new(Wood, 5) }));
        a.Teams.Save(folder);
        var back = new TeamStore();
        back.Load(folder);
        Assert.True(back.FromFile && back.TeamOfPlayer("p2") == t2 && back.TeamOfPlayer("p3") == t3 && back.TeamOfPlayer("p1") == 1, "members back");
        Assert.True(back.Stance(t2, t3) == DiplomacyStance.War && back.NameOf(t3) == "Südmark", "stance and names back");
        Assert.Equal(0, back.Data.Trades.Count, "trades are not saved");
        var snap = a.Snapshot();
        NetCodec.TryDecode(NetCodec.Encode(new EventMsg(new TeamsEvent(a.Teams.ToData()))), out var m1, out _);
        var ev = m1 as EventMsg;
        Assert.True(ev?.Event is TeamsEvent te && te.Data.Teams.Count == 2 && te.Data.Trades.Single().Give.Single().Count == 5, "TeamsEvent survives the wire");
        NetCodec.TryDecode(NetCodec.Encode(new CommandMsg(new TradeCommand("offer", To: 3, Give: new List<ItemStack> { new(Wood, 2) }))), out var m2, out _);
        var cmd = m2 as CommandMsg;
        Assert.True(cmd?.Command is TradeCommand tc && tc.Give.Single().Item == Wood, "TradeCommand survives the wire");
        var mirror = new ClientMirror(null, null, null, P1, _ => { });
        mirror.ApplySnapshot(snap);
        Assert.True(mirror.Teams.TeamOfPlayer("p2") == t2 && mirror.Teams.Data.Trades.Count == 1, "snapshot carries teams and offers");
        mirror.ApplySnapshot(new WorldSnapshot());
        Assert.Equal(1, mirror.Teams.TeamOfPlayer("p2"), "older server (no teams) = team 1");
    }
}
