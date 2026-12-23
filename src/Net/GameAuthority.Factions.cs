using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.17 NPC factions and settlements (roadmap stage 42, concept 12.2, K11/K19).
//
// The settlements (FactionWorld, from the world seed) are known to everybody; the authority keeps the factions' state
// (FactionStore: buildings, goods, resources, strength, relation to every team, stock of the offers; saved in
// entities/factions.json, sent with the snapshot and FactionStateEvent). A new world gets a state for every settlement
// on the first start (EnsureFactionStates).
//
// - Strategy level S3 (K19): every FactionData.TickSeconds world seconds FactionRules.Tick advances every faction as
//   values only (income, the building under way, goods, strength, relations drift to the base, stock, goal) - cheap and rare.
// - FactionCommand Visit (hero within VisitReach of the hall): first contact of the team (+FirstVisit relation).
//   Trade: one offer from the team's stockpile (refused while hostile unless it is a tribute, without stock, without
//   room); the relation rises, the faction gains resources.
// - Raids: a hostile faction with enough strength may raid (cooldown, chance × aggression) within the threat budget of
//   the colony (GameAuthority.Raids.cs). Off when FactionRaids is false (the scripted test runs; DebugFactionCommand
//   "raid" triggers one).
// - Sieges: GameAuthority.Conquest.cs; guards, towers, loot and the takeover: GameAuthority.Towns.cs.
// - Placing buildings or walls inside a settlement is refused (0.18: the build preview shows it red with the same text).
// - 0.18: the standing settlement buildings are obstacles for the units (ObstacleAt -> SettlementBuildingAt).
public sealed partial class GameAuthority
{
    /// <summary>The world's NPC settlements (WorldGenerator.Factions; set by the owner of the world). Null = none.</summary>
    public FactionWorld Settlements { get; set; }
    /// <summary>State of the factions (the session's store; saved).</summary>
    public FactionStore FactionStates { get; set; } = new();
    /// <summary>Hostile factions raid by themselves (off in the scripted tests; DebugFactionCommand "raid" still works).</summary>
    public bool FactionRaids { get; set; } = true;
    /// <summary>A faction changed by a rule: faction, what ("visit", "trade", "grow", "tick", "raid"), detail (logs, tests).</summary>
    public event Action<int, string, string> FactionChanged;

    double _factionClock;
    Random _factionRng;

    Random FactionRng => _factionRng ??= new Random(unchecked(Changes.Seed * 131 + 4242));

    /// <summary>Gives every settlement without a state a new faction. Returns how many were created.</summary>
    public int EnsureFactionStates()
    {
        if (Settlements == null || FactionStates == null) return 0;
        int made = 0;
        foreach (var site in Settlements.Sites)
        {
            if (FactionStates.Get(site.Id) != null) continue;
            FactionStates.Put(FactionRules.Create(site, Changes.Seed));
            made++;
        }
        return made;
    }

    /// <summary>Sends a changed faction state to every client and tells the local views.</summary>
    void PublishFaction(FactionState s)
    {
        Sink?.Broadcast(new FactionStateEvent(s.Clone()));
        FactionStates.Raise(s.Id);
    }

    /// <summary>The settlement whose ground (plus a margin) a footprint touches, or null.</summary>
    public SettlementSite SettlementTouching(Footprint f, double margin = 2)
    {
        if (Settlements == null) return null;
        return Settlements.Touching(f, id => FactionStates?.Get(id) is { Abandoned: true }, margin);
    }

    /// <summary>
    /// 0.18: true if a circle touches a building in the way in an NPC settlement (SettlementSite.Solid). Part of the units' obstacles (ObstacleAt), so workers, enemies and FreeSpot go around them.
    /// </summary>
    bool SettlementBuildingAt(double x, double z, float rad)
    {
        if (Settlements == null || FactionStates == null) return false;
        var site = Settlements.SiteAt(x, z, rad);
        if (site == null || FactionStates.Get(site.Id) is not { Abandoned: false } s) return false;
        return FactionWorld.BuildingAt(site, s, x, z, rad);
    }

    IEnumerable<int> PlayerTeams() => _players.Keys.Select(id => TeamOf(id)).Append(VillageRules.DefaultTeam).Distinct();

    // ---------------------------------------------------------------- commands

    bool HandleFactions(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case FactionCommand c:
                EnsureFactionStates();
                FactionAct(netId, p, c);
                return true;
            case DebugFactionCommand d:
                EnsureFactionStates();
                if (AllowDebugCommands) DebugFaction(netId, p, d);
                return true;
            case PlaceBuildingCommand b when Settlements != null && BuildingDatabase.Get(b.Def) is { } def
                                             && SettlementTouching(Footprint.Of(def, b.X, b.Z, b.Rotation)) is { } site:
                Sink?.Send(netId, new NoticeEvent($"{FactionRules.TextNoBuild} ({site.Name})", true));
                return true;
            case PlaceWallCommand w when Settlements != null && WallTouchesSettlement(w) is { } site:
                Sink?.Send(netId, new NoticeEvent($"{FactionRules.TextNoBuild} ({site.Name})", true));
                return true;
            default:
                return false;
        }
    }

    SettlementSite WallTouchesSettlement(PlaceWallCommand w)
    {
        int steps = Math.Max(Math.Abs(w.X1 - w.X0), Math.Abs(w.Z1 - w.Z0));
        for (int i = 0; i <= steps; i += Math.Max(1, steps / 16))
        {
            double t = steps == 0 ? 0 : (double)i / steps;
            int x = (int)Math.Round(w.X0 + (w.X1 - w.X0) * t), z = (int)Math.Round(w.Z0 + (w.Z1 - w.Z0) * t);
            if (SettlementTouching(new Footprint(x, z, 1, 1)) is { } s) return s;
        }
        return null;
    }

    void FactionAct(int netId, Player p, FactionCommand c)
    {
        var site = Settlements?.Get(c.Faction);
        var s = FactionStates?.Get(c.Faction);
        if (site == null || s == null || s.Abandoned) return;
        var data = FactionDatabase.Data;
        if (c.Action == FactionAction.War) // 0.34: declared from anywhere (GameAuthority.Conquest.cs)
        {
            DeclareFactionWar(netId, s, site);
            return;
        }
        if (Distance(p, site.X, site.Z) > data.VisitReach + ReachSlack + PlayerRadius)
        {
            Sink?.Send(netId, new NoticeEvent(FactionRules.TextTooFar, true));
            return;
        }
        int team = TeamOf(netId);
        s.Contacted ??= new List<int>();
        switch (c.Action)
        {
            case FactionAction.Visit:
                if (s.Contacted.Contains(team)) return;
                s.Contacted.Add(team);
                FactionRules.ChangeRelation(s, team, data.FirstVisit);
                PublishFaction(s);
                FactionChanged?.Invoke(s.Id, "visit", FormattableString.Invariant($"team {team} relation {FactionRules.Relation(s, team):0.0}"));
                break;
            case FactionAction.Annex:
                Annex(netId, s, site, team);
                break;
            case FactionAction.Trade:
                Trade(netId, s, site, c.Offer, team, c.Count);
                break;
        }
    }

    void Trade(int netId, FactionState s, SettlementSite site, int offer, int team, int count = 1)
    {
        if (FactionRules.TradeRefusal(s, offer, team) is { } why)
        {
            Sink?.Send(netId, new NoticeEvent(why, true));
            return;
        }
        if (Village == null) return;
        var o = FactionDatabase.Archetype(s.Archetype).Offers[offer];
        int have = Village.Count(team, o.Give);
        if (have < o.GiveCount)
        {
            Sink?.Send(netId, new NoticeEvent($"Zu wenig im Lager: {FactionRules.Amount(o.Give, o.GiveCount)} nötig ({have} vorhanden)", true));
            return;
        }
        int get = FactionRules.GetCount(o, FactionRules.Stance(s, team));
        if (FreeOf(team, o.Get, fresh: true) < get)
        {
            Sink?.Send(netId, new NoticeEvent(FactionRules.TextNoRoom, true));
            return;
        }
        // 0.49: several times at once, as often as offer, stockpile and room allow (the relation may turn friendly on the way)
        int given = 0, got = 0;
        for (int i = 0; i < Math.Max(1, count); i++)
        {
            get = FactionRules.GetCount(o, FactionRules.Stance(s, team));
            if (i > 0 && (FactionRules.TradeRefusal(s, offer, team) != null || Village.Count(team, o.Give) < o.GiveCount || FreeOf(team, o.Get, fresh: true) < get)) break;
            Village.Take(team, o.Give, o.GiveCount);
            Village.Add(team, o.Get, get);
            given += o.GiveCount;
            got += get;
            s.Stock[offer]--;
            s.Trades++;
            s.Resources += o.Value;
            FactionRules.ChangeRelation(s, team, o.Relation);
        }
        SyncVillage(team, o.Give, o.Get);
        s.Contacted ??= new List<int>();
        if (!s.Contacted.Contains(team)) s.Contacted.Add(team);
        PublishFaction(s);
        Sink?.Send(netId, new NoticeEvent($"Handel mit {site.Name}: {FactionRules.Amount(o.Give, given)} gegen {FactionRules.Amount(o.Get, got)}", false));
        FactionChanged?.Invoke(s.Id, "trade", FormattableString.Invariant($"team {team} offer {offer} {o.Give}x{given} -> {o.Get}x{got} relation {FactionRules.Relation(s, team):0.0}"));
    }

    void DebugFaction(int netId, Player p, DebugFactionCommand d)
    {
        int team = TeamOf(netId);
        if (d.Op == "teleport")
        {
            double x, z;
            if (Settlements?.Get(d.Faction) is { } st)
            {
                var hall = st.Hall;
                (x, z) = hall != null ? (hall.X, hall.Footprint.Z1 + 1.6) : (st.X, st.Z + 6); // the lane around the hall
            }
            else if (NearestTownCentre(team, p.X, p.Z) is { } tc)
            {
                var f = tc.GetFootprint();
                (x, z) = (f.CenterX, f.Z1 + 5.0);
            }
            else return;
            (x, z) = FreeSpot(x, z);
            p.X = x;
            p.Z = z;
            p.Swimming = false;
            foreach (var cs in _combat.Values)
                if (cs.TargetNet == netId) cs.TargetNet = 0;
            Sink?.Send(netId, new FactionTravelEvent(x, z));
            PlayerRespawned?.Invoke(netId, x, z); // NetServer: the jump is no implausible move
            return;
        }
        if (d.Op == "clear-raiders")
        {
            ClearRaiders();
            return;
        }
        var site = Settlements?.Get(d.Faction);
        var s = FactionStates?.Get(d.Faction);
        if (site == null) return;
        switch (d.Op)
        {
            case "relation" when s != null && double.IsFinite(d.Value):
                s.Relations ??= new Dictionary<int, double>();
                s.Relations[team] = Math.Clamp(d.Value, -100, 100);
                PublishFaction(s);
                break;
            case "tick" when s != null:
                for (int i = 0; i < Math.Clamp((int)d.Value, 1, 200); i++)
                    if (TickTown(s, site, PlayerTeams())) FactionChanged?.Invoke(s.Id, "grow", FactionRules.LevelName(s.Level));
                PublishFaction(s);
                break;
            case "raid" when s != null:
                s.Strength = Math.Max(s.Strength, FactionDatabase.Data.Raid.MinStrength);
                StartRaid(s, site, team, RaidPlanFor(team, FactionRules.RaidPoints(s))); // tests: at once
                PublishFaction(s);
                break;
            case "scout" when s != null: // tests: a single scout
                s.Strength = Math.Max(s.Strength, FactionDatabase.Data.Raid.MinStrength);
                StartRaid(s, site, team, new RaidPlan { Scouts = 1 });
                PublishFaction(s);
                break;
            case "level" when s != null: // tests: the town as it stands at this level, whole, with full stores and full strength
                s.Level = Math.Clamp((int)d.Value, 0, FactionDatabase.Data.Levels.Count - 1);
                s.Built = TownRules.BuiltAt(site, s.Level);
                s.Damage = null;
                TownRules.Fill(site, s, 1);
                s.Strength = TownRules.StrengthCap(site, s);
                PublishFaction(s);
                break;
            case "surrender" when s != null: // tests: beaten by the sender's team
                SurrenderTo(s, site, team);
                break;
            case "clear-town": // tests: undoes a takeover: the sender's buildings, ruins and workers on the settlement's ground
                foreach (var b in Buildings.All.Where(b => site.Contains(b.GetFootprint().CenterX, b.GetFootprint().CenterZ)).ToList())
                {
                    Buildings.Remove(b.Id);
                    Sink?.Broadcast(new BuildingRemovedEvent(b.Id, 0));
                }
                foreach (var r in Ruins.All.Where(r => site.Contains(r.Footprint.CenterX, r.Footprint.CenterZ)).ToList()) RemoveRuin(r);
                foreach (var u in Units.All.Where(u => u.Team == team && site.Contains(u.X, u.Z)).ToList()) RemoveUnit(u.Id);
                SyncPopulation(team, force: true);
                break;
            case "reset":
                SendGuardsIn(site.Id);
                s = FactionRules.Create(site, Changes.Seed);
                FactionStates.Put(s);
                PublishFaction(s);
                break;
        }
    }

    // ---------------------------------------------------------------- S3 tick

    void TickFactions(double dt)
    {
        if (Settlements == null || FactionStates == null) return;
        var data = FactionDatabase.Data;
        _factionClock += dt;
        if (_factionClock < data.TickSeconds) return;
        _factionClock = _factionClock >= data.TickSeconds * 3 ? 0 : _factionClock - data.TickSeconds;
        EnsureFactionStates();
        var teams = PlayerTeams().ToList();
        GrowCamps();
        bool raids = FactionRaids && CombatRules.Aggressive(EnemyMode) && _players.Count > 0;
        foreach (var s in FactionStates.All.ToList())
        {
            if (s.Abandoned) continue;
            var site = Settlements.Get(s.Id);
            if (site == null) continue;
            if (TickTown(s, site, teams))
            {
                Sink?.Broadcast(new NoticeEvent($"{site.Name} ist gewachsen: jetzt {FactionRules.LevelName(s.Level, data)}", false));
                FactionChanged?.Invoke(s.Id, "grow", FactionRules.LevelName(s.Level, data));
            }
            PayTribute(s, site); // 0.34: subjugated settlements (GameAuthority.Conquest.cs)
            if (raids)
                foreach (int team in teams)
                    if (FactionRules.WantsRaid(s, team, Changes.Now, FactionRng.NextDouble(), data))
                    {
                        StartRaid(s, site, team);
                        break;
                    }
            PublishFaction(s);
        }
        FactionChanged?.Invoke(-1, "tick", FormattableString.Invariant($"{FactionStates.Count} factions"));
    }

    /// <summary>
    /// A faction raids a team (GameAuthority.Raids.cs): the colony's threat budget, at most the faction's strength, with a
    /// warning ahead. <paramref name="debug"/>: this plan at once, whatever the rules say.
    /// </summary>
    bool StartRaid(FactionState s, SettlementSite site, int team, RaidPlan debug = null)
    {
        if (debug != null) return DebugRaid(team, debug, "faction", s.Id, site.X, site.Z, 0);
        return MayRaid(team) && AnnounceRaid(team, RaidPlanFor(team, FactionRules.RaidPoints(s)), "faction", s.Id, site.X, site.Z, EnemyDatabase.Raids.WarnSeconds);
    }

    /// <summary>The attackers of a faction raid appeared: the raid costs strength and starts the faction's cooldown.</summary>
    void FactionRaidCame(TeamRaid r, double x, double z)
    {
        if (FactionStates?.Get(r.SourceId) is not { } s) return;
        s.Strength = Math.Max(0, s.Strength - FactionDatabase.Data.Raid.MinStrength);
        s.LastRaidAt = Changes.Now;
        s.Raids++;
        s.Goal = "defend";
        PublishFaction(s);
        FactionChanged?.Invoke(s.Id, "raid", FormattableString.Invariant($"team {r.Team} came {r.Units.Count} at ({x:0}, {z:0}): {r.Plan.Text()}"));
    }
}
