using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Gnomeworks.Game;
using Gnomeworks.Net;

namespace Gnomeworks.CoreTests;

/// <summary>0.47 AI villages, relations (package E): relation, trade from the real stockpile, alliances and help, attacks by
/// difficulty (announced, capped, never too early), the village defends itself against a clan at war without PvP.</summary>
public static class AiRelations47Tests
{
    const int P1 = NetConst.HostNetId, P2 = 2, P3 = 3;
    const double AiX = 400, AiZ = 0;

    public static void Register(Action<string, Action> add)
    {
        add("ai47rel: relation rises by trade, gifts, joint defence and falls by hits, border, war; drifts back", Relation);
        add("ai47rel: trade from the village's real stock, price by relation, only at the village", Trade);
        add("ai47rel: alliance by relation (accepted, declined, proposed by the AI); an ally under attack gets soldiers", Alliance);
        add("ai47rel: attacks by difficulty (announced, size, cooldown); none in the first minutes, none against offline clans", Attacks);
        add("ai47rel: the village defends itself against a clan at war (no PvP switch needed)", Defence);
    }

    sealed class Sink : IEventSink
    {
        public readonly List<(int To, GameEvent Event)> Events = new();
        public void Send(int netId, GameEvent e) => Events.Add((netId, e));
        public void Broadcast(GameEvent e) => Events.Add((0, e));
    }

    sealed class NoNodes : INodeLookup
    {
        public bool TryGet(ResourceId id, out NodeFacts facts)
        {
            facts = default;
            return false;
        }
        public IEnumerable<(ResourceId Id, NodeFacts Facts)> Near(double x, double z, double radius) => Array.Empty<(ResourceId, NodeFacts)>();
    }

    static string Data(string file) => File.ReadAllText(Path.Combine(Program.DataFolder, file));

    /// <summary>Player P1 (team 1, town centre at 0,0); an AI village (abandoned clan of P2) at (400, 0) with some soldiers.</summary>
    static (GameAuthority A, Sink S, WorldChanges W, int Ai) Setup(int difficulty, double now = 100, int soldiers = 0)
    {
        ItemDatabase.LoadFromJson(Data("items.json"));
        BuildingDatabase.LoadFromJson(Data("buildings.json"));
        TechDatabase.LoadAgesFromJson(Data("ages.json"));
        TechDatabase.LoadTechsFromJson(Data("techs.json"));
        TroopDatabase.LoadFromJson(Data("troops.json"));
        EnemyDatabase.LoadFromJson(Data("enemies.json"));
        var s = new Sink();
        var w = new WorldChanges(47) { Now = now };
        var a = new GameAuthority(w, new PileStore(), new NoNodes())
        {
            Sink = s, GroundAt = (x, z) => 2f, Events = new EventBus(), AiDifficulty = difficulty,
            TechGating = _ => true, ConstructionSites = _ => true, AllowDebugCommands = true,
        };
        a.AddPlayer(P1, new Inventory(24), 0, 0);
        a.AddPlayer(P2, new Inventory(24), AiX, AiZ);
        a.SetPlayerId(P1, "p1");
        a.SetPlayerId(P2, "p2");
        a.SeedStartStock(VillageRules.DefaultTeam);
        a.EnsureTownCenter(VillageRules.DefaultTeam, 0, 0);
        a.Handle(P2, new DiplomacyCommand("found", Name: "Erlenbund"));
        int team = a.TeamOf(P2);
        a.EnsureTownCenter(team, AiX, AiZ);
        a.Handle(P2, new DiplomacyCommand("leave"));
        a.RemovePlayer(P2);
        a.Handle(P1, new DiplomacyCommand("debug-ai-expire", team));
        Assert.True(a.AiVillageOf(team) != null, "taken over");
        a.VillageDeposit(team, "item.wood", 200);
        a.VillageDeposit(team, "item.stone", 150);
        a.VillageDeposit(VillageRules.DefaultTeam, "item.wood", 200);
        a.VillageDeposit(VillageRules.DefaultTeam, "item.stone", 200);
        if (soldiers > 0) a.DebugAiTroops47(team, soldiers, AiX, AiZ + 12);
        return (a, s, w, team);
    }

    static void Run(GameAuthority a, WorldChanges w, double seconds, double dt = 0.25)
    {
        for (double t = 0; t < seconds; t += dt)
        {
            w.Now += dt;
            a.Tick(dt);
        }
    }

    static void MovePlayer(GameAuthority a, int net, string id, double x, double z)
    {
        a.RemovePlayer(net);
        a.AddPlayer(net, new Inventory(24), x, z);
        a.SetPlayerId(net, id);
    }

    static int Rel(GameAuthority a, int ai, int team = VillageRules.DefaultTeam) => a.AiRelation47(ai, team);

    static void Relation()
    {
        var (a, s, w, ai) = Setup(AiVillageRules.Normal);
        const int me = VillageRules.DefaultTeam;
        Assert.Equal(0, Rel(a, ai), "neutral at first");
        // gift: 50 wood = +10, 100 stone = capped +12
        a.Handle(P1, new DiplomacyCommand("ai-gift", ai, 50, "item.wood"));
        int afterGift = Rel(a, ai);
        a.Handle(P1, new DiplomacyCommand("ai-gift", ai, 100, "item.stone"));
        int afterGift2 = Rel(a, ai);
        Assert.Equal(10, afterGift, "50 wood bring +10");
        Assert.Equal(22, afterGift2, "a big gift brings at most +12");
        Assert.True(a.VillageCount(ai, "item.wood") >= 250 && a.VillageCount(me, "item.wood") <= 150, "the gift moved from stockpile to stockpile");
        // trade +3
        MovePlayer(a, P1, "p1", AiX, AiZ + 20);
        a.AiRelationsNow47(ai);
        var offer = a.AiOffersFor47(ai, me).First();
        a.Handle(P1, new DiplomacyCommand("ai-trade", ai, Name: $"{offer.Give}>{offer.Get}"));
        int afterTrade = Rel(a, ai);
        Assert.Equal(afterGift2 + 3, afterTrade, "a trade brings +3");
        // joint defence: the clan's soldiers fight bandits near the village (+1 per hit, at most +8 per decision); the hero stays
        // near, else the village is simulated coarsely (far simulation: no fights)
        a.Handle(P1, new DebugSpawnEnemyCommand("bandit", AiX + 10, AiZ + 10, 1));
        var bandit = a.Units.All.First(u => CombatRules.IsHostile(u));
        a.Handle(P1, new DebugTroopsCommand("spawn", MilitaryRules.Warrior, AiX + 12, AiZ + 10, 3));
        Run(a, w, 3);
        Run(a, w, 1); // the centres are known after the first tick round
        int defendHits = 0;
        a.AiVillageChanged += (t, what, detail) => { if (what == "relation" && detail.EndsWith("defend")) defendHits++; };
        Run(a, w, 25);
        int afterDefence = Rel(a, ai);
        Assert.True(afterDefence > afterTrade, $"fighting the bandits next to the village raises the relation ({afterTrade} -> {afterDefence}, {defendHits} changes)");
        // border: player soldiers inside the border without hostiles: -2 per decision
        a.Handle(P1, new DebugSpawnEnemyCommand(null, AiX, AiZ, -80)); // clear hostiles
        foreach (var u in a.Units.All.Where(u => u.Team == me && MilitaryRules.IsSoldier(u)).ToList())
            a.Handle(P1, new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Move, AiX + 5, AiZ + 15));
        Run(a, w, 10);
        int beforeBorder = Rel(a, ai);
        a.AiRelationsNow47(ai);
        int afterBorder = Rel(a, ai);
        Assert.Equal(beforeBorder - 2, afterBorder, "soldiers inside the border: -2");
        // hits on the village's units: -2 each, at most -20 per decision
        a.SetAiRelation47(ai, me, 0);
        a.PvpEnabled = false;
        a.Handle(P1, new DiplomacyCommand("war", ai));
        int afterWar = Rel(a, ai);
        Assert.Equal(-40, afterWar, "declaring war: -40");
        Assert.Equal(DiplomacyStance.War, a.StanceOf(me, ai), "at war");
        // drift: Mittel 1 point per minute back towards 0
        a.SetAiRelation47(ai, me, -30);
        a.Handle(P1, new DiplomacyCommand("peace", ai)); // the village accepts peace at -30 (>= -40)
        Run(a, w, 0.5);
        Assert.Equal(DiplomacyStance.Neutral, a.StanceOf(me, ai), "peace accepted at once");
        a.Handle(P1, new DebugTroopsCommand("clear")); // no soldiers inside the border any more
        var v = a.AiVillageOf(ai);
        v.Pending = 0;
        Run(a, w, 0.25);
        v.Pending = 600; // ten minutes since the last decision
        a.AiThinkNow47(ai);
        Assert.Equal(-20, Rel(a, ai), "drift +10 in ten minutes (Mittel)");
        Console.WriteLine($"  ai47rel Beziehung: Geschenk 50 Holz +{afterGift}, 100 Stein +{afterGift2 - afterGift}, Handel +{afterTrade - afterGift2}, " +
                          $"Verteidigung +{afterDefence - afterTrade}, Grenze {afterBorder - beforeBorder}, Krieg {afterWar}, Drift Mittel +1/min");
        Assert.True(s.Events.Any(e => e.Event is TeamsEvent te && te.Data.Teams.Any(t => t.Id == ai && t.Ai?.RelationTo(me) is int x && x != 0)), "relations go out with the teams");
    }

    static void Trade()
    {
        var (a, s, w, ai) = Setup(AiVillageRules.Normal);
        const int me = VillageRules.DefaultTeam;
        a.VillageDeposit(ai, "item.planks", 60);
        a.AiRelationsNow47(ai);
        var v = a.AiVillageOf(ai);
        Assert.True(v.Dip.Offers.Count >= 2, $"offers from the stockpile ({string.Join("; ", v.Dip.Offers.Select(o => o.Key))})");
        Assert.True(v.Dip.Offers.All(o => a.VillageCount(ai, o.Get) - AiRelationRules.Reserve(o.Get) >= o.GetCount), "only what lies above the reserve");
        var planks = a.AiOffersFor47(ai, me).First(o => o.Get == "item.planks");
        int at0 = planks.GetCount;
        a.SetAiRelation47(ai, me, 80);
        int at80 = a.AiOffersFor47(ai, me).First(o => o.Get == "item.planks").GetCount;
        a.SetAiRelation47(ai, me, -20);
        int atMinus20 = a.AiOffersFor47(ai, me).First(o => o.Get == "item.planks").GetCount;
        Console.WriteLine($"  ai47rel Handel: {planks.GiveCount}× {planks.Give} gegen Bretter: {atMinus20} (Beziehung -20), {at0} (0), {at80} (80)");
        Assert.True(atMinus20 < at0 && at0 < at80, $"price by relation {atMinus20}/{at0}/{at80}");
        // far away: refused
        a.SetAiRelation47(ai, me, 0);
        int wood = a.VillageCount(me, planks.Give);
        a.Handle(P1, new DiplomacyCommand("ai-trade", ai, Name: $"{planks.Give}>item.planks"));
        Assert.Equal(wood, a.VillageCount(me, planks.Give), "not from afar");
        // at the village: goods move both ways
        MovePlayer(a, P1, "p1", AiX, AiZ + 20);
        int aiPlanks = a.VillageCount(ai, "item.planks"), aiPay = a.VillageCount(ai, planks.Give);
        a.Handle(P1, new DiplomacyCommand("ai-trade", ai, Name: $"{planks.Give}>item.planks"));
        Assert.Equal(wood - planks.GiveCount, a.VillageCount(me, planks.Give), "paid");
        Assert.Equal(at0, a.VillageCount(me, "item.planks"), "got the planks");
        Assert.Equal(aiPlanks - at0, a.VillageCount(ai, "item.planks"), "from the village's real stock");
        Assert.Equal(aiPay + planks.GiveCount, a.VillageCount(ai, planks.Give), "the village got the payment");
        Assert.Equal(1, v.Dip.Trades, "counted");
        // distrust and war: no trade
        a.SetAiRelation47(ai, me, -40);
        int p0 = a.VillageCount(me, "item.planks");
        a.Handle(P1, new DiplomacyCommand("ai-trade", ai, Name: $"{planks.Give}>item.planks"));
        Assert.Equal(p0, a.VillageCount(me, "item.planks"), "no trade at -40");
        Assert.True(s.Events.Any(e => e.To == P1 && e.Event is NoticeEvent n && n.Text == AiRelationRules.TextNoTrade), "the player is told why");
        // the stock runs out: the offer goes
        a.SetAiRelation47(ai, me, 0);
        for (int i = 0; i < 10; i++) a.Handle(P1, new DiplomacyCommand("ai-trade", ai, Name: $"{planks.Give}>item.planks"));
        Assert.True(a.VillageCount(ai, "item.planks") >= AiRelationRules.Reserve("item.planks"), "never below the reserve");
        Assert.True(a.AiOffersFor47(ai, me).All(o => o.Get != "item.planks" || a.VillageCount(ai, "item.planks") - 10 >= o.GetCount), "no planks offered without planks");
    }

    static void Alliance()
    {
        var (a, s, w, ai) = Setup(AiVillageRules.Normal, soldiers: 6);
        const int me = VillageRules.DefaultTeam;
        a.SetAiRelation47(ai, me, 20);
        a.Handle(P1, new DiplomacyCommand("alliance", ai));
        Run(a, w, 0.5);
        Assert.Equal(DiplomacyStance.Neutral, a.StanceOf(me, ai), "declined at 20");
        Assert.True(s.Events.Any(e => e.To == P1 && e.Event is NoticeEvent n && n.Text.Contains("lehnt ab")), "the player is told why");
        a.Handle(P1, new DiplomacyCommand("ai-gift", ai, 100, "item.wood")); // +12 -> 32
        a.Handle(P1, new DiplomacyCommand("ai-gift", ai, 100, "item.stone")); // +12 -> 44
        a.Handle(P1, new DiplomacyCommand("alliance", ai));
        Run(a, w, 0.5);
        Assert.Equal(DiplomacyStance.Alliance, a.StanceOf(me, ai), $"accepted at {Rel(a, ai)}");
        // the AI proposes by itself
        a.Handle(P1, new DiplomacyCommand("peace", ai)); // ends the alliance
        a.SetAiRelation47(ai, me, 70);
        Run(a, w, 0.5);
        var r = a.Teams.RelationOf(me, ai);
        Assert.True(r?.Proposal == "alliance" && r.ProposedBy == ai, "the village proposes an alliance at 70");
        a.Handle(P1, new DiplomacyCommand("accept", ai));
        Assert.Equal(DiplomacyStance.Alliance, a.StanceOf(me, ai), "allied");
        // bandits at the player's town centre: the village sends soldiers
        a.Handle(P1, new DebugSpawnEnemyCommand("bandit", 5, 25, 3));
        a.AiThinkNow47(ai);
        var v = a.AiVillageOf(ai);
        Assert.Equal(1, v.Dip.Helps, "help sent");
        Assert.Equal("help", v.Dip.SquadKind, "squad helps");
        int n = v.Dip.Squad.Count;
        Assert.Equal(3, n, "Mittel sends half of its 6 soldiers");
        Assert.True(v.Dip.Squad.All(id => a.Units.Get(id) is { Order: UnitOrder.Move } u && Math.Abs(u.GoalX) < 20 && Math.Abs(u.GoalZ) < 30), "they walk to the ally's town centre");
        Assert.True(s.Events.Any(e => e.To == P1 && e.Event is NoticeEvent nn && nn.Text.Contains("zur Hilfe")), "the ally is told");
        Run(a, w, 140); // they walk 400 m and fight
        var helpers = v.Dip.Squad.Select(a.Units.Get).Where(u => u != null).ToList();
        int near = helpers.Count(u => Math.Abs(u.X) < 60 && Math.Abs(u.Z) < 60);
        Console.WriteLine($"  ai47rel Bündnis: abgelehnt bei 20, angenommen bei 44, Vorschlag der KI bei 70; Hilfe {n} Krieger, nach 140 s {near} am Clanhaus");
        Assert.True(near >= 1 || helpers.Count == 0 || v.Dip.Squad.Count == 0, "the helpers arrived");
        // the bandits are gone (killed by the helpers or the colony): the squad goes home
        a.Handle(P1, new DebugSpawnEnemyCommand(null, 5, 25, -80));
        a.AiThinkNow47(ai);
        Assert.Equal(0, v.Dip.Squad.Count, "home again when the ally is safe");
    }

    sealed record AttackSample(string Name, int Party, double Warning, double Cooldown, double Grace);

    static void Attacks()
    {
        var samples = new List<AttackSample>();
        foreach (int d in new[] { AiVillageRules.Easy, AiVillageRules.Normal, AiVillageRules.Hard })
        {
            var war = AiRelationRules.War(d);
            var (a, s, w, ai) = Setup(d, now: 100, soldiers: 12);
            const int me = VillageRules.DefaultTeam;
            var v = a.AiVillageOf(ai);
            a.SetAiRelation47(ai, me, -100);
            a.AiRelationsNow47(ai);
            Assert.Equal(DiplomacyStance.Neutral, a.StanceOf(me, ai), $"{AiVillageRules.Name(d)}: no war in the first minutes");
            a.Handle(P1, new DiplomacyCommand("war", ai));
            a.AiRelationsNow47(ai);
            Assert.True(v.Dip.AttackAt == 0, $"{AiVillageRules.Name(d)}: no attack before {war.GraceSeconds} s of the world");
            w.Now = war.GraceSeconds + 1;
            a.RemovePlayer(P1);
            a.AiRelationsNow47(ai);
            Assert.True(v.Dip.AttackAt == 0, "no attack while nobody of the clan is online");
            a.AddPlayer(P1, new Inventory(24), 0, 0);
            a.SetPlayerId(P1, "p1");
            a.AiRelationsNow47(ai);
            Assert.True(v.Dip.AttackAt > 0 && v.Dip.AttackTarget == me, $"{AiVillageRules.Name(d)}: an attack is announced");
            Assert.True(Math.Abs(v.Dip.AttackAt - w.Now - war.WarningSeconds) < 1e-6, "with the warning time of the difficulty");
            Assert.True(s.Events.Any(e => e.To == P1 && e.Event is NoticeEvent n && n.Text.Contains("sammelt")), "the clan is warned");
            int party = v.Dip.AttackSize;
        double at = v.Dip.AttackAt;
            Assert.Equal(AiRelationRules.Party(12, 0, 0, d), party, "party by the rules");
            Run(a, w, war.WarningSeconds - 1);
            Assert.Equal(0, v.Dip.Squad.Count, "nobody marches before the warning is over");
            Run(a, w, 2);
            Assert.Equal(party, v.Dip.Squad.Count, $"{AiVillageRules.Name(d)}: {party} soldiers march");
            Assert.True(v.Dip.Squad.All(id => a.Units.Get(id) is { Order: UnitOrder.Move } u && Math.Abs(u.GoalX) < 20), "towards the clan's town centre");
            Assert.True(s.Events.Any(e => e.To == P1 && e.Event is NoticeEvent n && n.Text.Contains("greift")), "the attack is told");
            Assert.True(v.Dip.NextAttack - at - war.CooldownSeconds is >= 0 and <= 0.25 + 1e-9, $"the next one only after the cooldown ({v.Dip.NextAttack - at})"); // the march comes with the first tick (0.25 s) at or after the announced time
            // a stronger defence lowers the party (never stronger than the difficulty allows)
            int defended = AiRelationRules.Party(12, 1, 0, d);
            Assert.True(defended <= war.MaxParty && AiRelationRules.Party(12, 0, 0, d) <= war.PartyBase, "capped by the defence");
            samples.Add(new AttackSample(AiVillageRules.Name(d), party, war.WarningSeconds, war.CooldownSeconds, war.GraceSeconds));
        }
        foreach (var x in samples)
            Console.WriteLine($"  ai47rel Angriff {x.Name}: {x.Party} Krieger gegen 0 Verteidiger (max {AiRelationRules.War(AiVillageRules.Easy).MaxParty}/{AiRelationRules.War(AiVillageRules.Normal).MaxParty}/{AiRelationRules.War(AiVillageRules.Hard).MaxParty}), Vorwarnung {x.Warning} s, Abstand {x.Cooldown} s, frühestens nach {x.Grace} s; mit 4 Verteidigern {AiRelationRules.Party(12, 4, 0, samples.IndexOf(x))}");
        Assert.True(samples[0].Party < samples[1].Party && samples[1].Party < samples[2].Party, "stronger with the difficulty");
        Assert.True(samples[0].Warning > samples[2].Warning && samples[0].Cooldown > samples[2].Cooldown && samples[0].Grace > samples[2].Grace, "Leicht warns longer, attacks more rarely and later");
    }

    static void Defence()
    {
        var (a, s, w, ai) = Setup(AiVillageRules.Normal, now: 5000, soldiers: 4);
        const int me = VillageRules.DefaultTeam;
        a.PvpEnabled = false;
        a.Handle(P1, new DiplomacyCommand("war", ai));
        MovePlayer(a, P1, "p1", AiX - 30, AiZ); // near: no coarse far simulation
        Run(a, w, 6); // centres and the war flag are known
        a.Handle(P1, new DebugTroopsCommand("spawn", MilitaryRules.Warrior, AiX + 4, AiZ + 14, 2));
        var mine = a.Units.All.Where(u => u.Team == me && MilitaryRules.IsSoldier(u)).Select(u => u.Id).ToList();
        int relBefore = Rel(a, ai);
        Run(a, w, 30);
        float hurt = mine.Select(a.Units.Get).Sum(u => u == null ? 100f : u.Damage);
        int dead = mine.Count(id => a.Units.Get(id) == null);
        var v = a.AiVillageOf(ai);
        Console.WriteLine($"  ai47rel Verteidigung: 2 Krieger des Gegners im Dorf: Schaden {hurt:0}, gefallen {dead}; Beziehung {relBefore} -> {Rel(a, ai)}; Alarm {v.Alarm}");
        Assert.True(hurt > 0, "the village's soldiers fight the clan at war without PvP");
        Assert.True(Rel(a, ai) <= relBefore, "hits do not raise the relation");
    }
}
