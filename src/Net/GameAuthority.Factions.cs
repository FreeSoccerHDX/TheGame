using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.17 NPC factions and settlements (roadmap stage 42, concept 12.2, K11/K19).
//
// The settlements (FactionWorld, from the world seed) are known to everybody; the authority keeps the factions' state
// (FactionStore: level, resources, strength, relation to every team, stock of the offers; saved in
// entities/factions.json, sent with the snapshot and FactionStateEvent). Worlds without the file (0.16 saves, new worlds)
// get a state for every settlement on the first start (EnsureFactionStates); a settlement on which an old save has
// player buildings is given up (Abandoned).
//
// - Strategy level S3 (K19): every FactionData.TickSeconds world seconds FactionRules.Tick advances every faction as
//   values only (income, growth to the next level, strength, relations drift to the base, stock, goal) - cheap and rare.
// - FactionCommand Visit (hero within VisitReach of the hall): first contact of the team (+FirstVisit relation).
//   Trade: one offer from the team's stockpile (refused while hostile unless it is a tribute, without stock, without
//   room); the relation rises, the faction gains resources.
// - Raids (materialisation, concept 12.2): a hostile faction with enough strength may send RaidSize bandits that appear
//   Raid.Distance metres from the raided team's town centre (towards the settlement) and raid at once through the
//   bandit rules of GameAuthority.Combat.cs / .Defense.cs (walls, towers). When the raid is over they walk back to where
//   they appeared and vanish. Rare (cooldown, chance × aggression), only in aggressive enemy modes, off when
//   FactionRaids is false (the scripted test runs; DebugFactionCommand "raid" triggers one).
//   0.18: the living raiders are kept in the store (FactionStore.Raiders, saved), so after loading they are raiders
//   again (RestoreRaiders) instead of an ordinary bandit camp.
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

    readonly Dictionary<long, (int Faction, double Start, double X, double Z)> _raiders = new();
    double _factionClock, _raiderScan;
    bool _factionsHooked, _raidersRestored;
    Random _factionRng;

    Random FactionRng => _factionRng ??= new Random(unchecked(Changes.Seed * 131 + 4242));

    /// <summary>Bandits of faction raids still in the world (tests).</summary>
    public IEnumerable<Unit> FactionRaiders => _raiders.Keys.Select(id => Units.Get(id)).Where(u => u != null).ToList();

    /// <summary>
    /// Gives every settlement without a state a new faction (worlds before 0.17 and new worlds); a settlement on which
    /// player buildings stand is given up. Returns how many were created.
    /// </summary>
    public int EnsureFactionStates()
    {
        if (Settlements == null || FactionStates == null) return 0;
        int made = 0;
        foreach (var site in Settlements.Sites)
        {
            if (FactionStates.Get(site.Id) != null) continue;
            var s = FactionRules.Create(site.Id, site.Archetype, Changes.Seed);
            s.Abandoned = Buildings.All.Any(b => b.GetFootprint().DistanceTo(site.X, site.Z) < site.Radius + 4);
            FactionStates.Put(s);
            made++;
        }
        HookFactions();
        return made;
    }

    void HookFactions()
    {
        if (_factionsHooked) return;
        _factionsHooked = true;
        UnitKilled += OnRaiderKilled;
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
    /// 0.18: true if a circle touches a building standing in an NPC settlement (hall, store, the houses of the faction's
    /// level). Part of the units' obstacles (ObstacleAt), so workers, enemies and FreeSpot go around them.
    /// </summary>
    bool SettlementBuildingAt(double x, double z, float rad)
    {
        if (Settlements == null || FactionStates == null) return false;
        var site = Settlements.SiteAt(x, z, rad);
        if (site == null || FactionStates.Get(site.Id) is not { Abandoned: false } s) return false;
        return FactionWorld.BuildingAt(site, FactionRules.LevelOf(s).Houses, x, z, rad);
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
            case FactionAction.Trade:
                Trade(netId, s, site, c.Offer, team);
                break;
        }
    }

    void Trade(int netId, FactionState s, SettlementSite site, int offer, int team)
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
        Village.Take(team, o.Give, o.GiveCount);
        Village.Add(team, o.Get, get);
        SyncVillage(team, o.Give, o.Get);
        s.Stock[offer]--;
        s.Trades++;
        s.Resources += o.Value;
        s.Contacted ??= new List<int>();
        if (!s.Contacted.Contains(team)) s.Contacted.Add(team);
        FactionRules.ChangeRelation(s, team, o.Relation);
        PublishFaction(s);
        Sink?.Send(netId, new NoticeEvent($"Handel mit {site.Name}: {FactionRules.Amount(o.Give, o.GiveCount)} gegen {FactionRules.Amount(o.Get, get)}", false));
        FactionChanged?.Invoke(s.Id, "trade", FormattableString.Invariant($"team {team} offer {offer} {o.Give}x{o.GiveCount} -> {o.Get}x{get} relation {FactionRules.Relation(s, team):0.0}"));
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
                (x, z) = hall != null ? (hall.X, hall.Footprint.Z1 + 4.0) : (st.X, st.Z + 6);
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
                    if (FactionRules.Tick(s, PlayerTeams())) FactionChanged?.Invoke(s.Id, "grow", FactionRules.LevelName(s.Level));
                PublishFaction(s);
                break;
            case "raid" when s != null:
                s.Strength = Math.Max(s.Strength, FactionDatabase.Data.Raid.MinStrength);
                StartRaid(s, site, team, scout: false); // a full raid (tests); 0.36: "scout" forces the early scout
                PublishFaction(s);
                break;
            case "scout" when s != null: // 0.36 tests: the scout of an early raid
                s.Strength = Math.Max(s.Strength, FactionDatabase.Data.Raid.MinStrength);
                StartRaid(s, site, team, scout: true);
                PublishFaction(s);
                break;
            case "reset":
                s = FactionRules.Create(site.Id, site.Archetype, Changes.Seed);
                FactionStates.Put(s);
                PublishFaction(s);
                break;
        }
    }

    // ---------------------------------------------------------------- S3 tick

    void TickFactions(double dt)
    {
        if (Settlements == null || FactionStates == null) return;
        if (!_raidersRestored) RestoreRaiders(); // 0.18: raiders of a loaded world stay raiders
        if (_raiders.Count > 0)
        {
            _raiderScan -= dt;
            if (_raiderScan <= 0)
            {
                _raiderScan = 1.0;
                ScanRaiders();
            }
        }
        var data = FactionDatabase.Data;
        _factionClock += dt;
        if (_factionClock < data.TickSeconds) return;
        _factionClock = _factionClock >= data.TickSeconds * 3 ? 0 : _factionClock - data.TickSeconds;
        EnsureFactionStates();
        var teams = PlayerTeams().ToList();
        bool raids = FactionRaids && CombatRules.Aggressive(EnemyMode) && _players.Count > 0;
        foreach (var s in FactionStates.All.ToList())
        {
            if (s.Abandoned) continue;
            var site = Settlements.Get(s.Id);
            if (site == null) continue;
            if (FactionRules.Tick(s, teams, data))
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
    /// Materialises a raid of a faction on a team: RaidSize bandits Raid.Distance metres from the team's town centre
    /// (towards the settlement) that raid at once. Returns how many came (0 = no town centre).
    /// </summary>
    int StartRaid(FactionState s, SettlementSite site, int team, bool? scout = null)
    {
        if (!_raidersRestored) RestoreRaiders(); // 0.18
        var data = FactionDatabase.Data;
        var tc = NearestTownCentre(team, site.X, site.Z);
        if (tc == null) return 0;
        var f = tc.GetFootprint();
        double dist = Math.Min(data.Raid.Distance, Math.Max(1e-3, Dist(site.X, site.Z, f.CenterX, f.CenterZ)));
        if (AttackStart(f.CenterX, f.CenterZ, site.X, site.Z, dist) is not { } start) return 0; // 0.40: on the village's land (GameAuthority.LandReach.cs)
        var (x, z) = FreeSpot(start.X, start.Z);
        // 0.33 (stage 54): an organised troop (warriors, archers, a ram against walls) that grows with the raided colony,
        // at least the faction's raid size (WarbandRules.Plan, GameAuthority.Warbands.cs).
        // 0.36 (playtest): early raids (first age, first days) send one scout that looks around and runs home soon.
        bool isScout = scout ?? WarbandRules.ScoutRaid(TechRules.AgeIndex(Tech?.Of(team)), Clock?.Day ?? 1);
        var plan = isScout ? new WarbandPlan(0, 0, 0) : WarbandPlanFor(team, FactionRules.RaidSize(s, data));
        var kinds = isScout ? new List<string> { WarbandRules.BanditScout } : plan.Kinds();
        int n = kinds.Count;
        double after = EnemyDatabase.Mode(EnemyMode).RaidAfterSeconds;
        // A scout's raid is short: its clock starts as if most of the raid were already over.
        double shorten = isScout ? Math.Max(0, RaidSeconds - WarbandRules.ScoutSeconds) : 0;
        int came = 0;
        for (int i = 0; i < n; i++)
        {
            var (ox, oz) = UnitRules.FormationOffset(i, n);
            var u = Units.Get(SpawnEnemy(kinds[i], x + ox * 1.6, z + oz * 1.6, x, z));
            if (u == null) continue;
            u.Source = (long)Math.Floor(Changes.Now - after - 1 - shorten); // raids at once (GameAuthority.Combat.cs Raiding)
            _raiders[u.Id] = (s.Id, Changes.Now - shorten, x, z);
            came++;
        }
        s.Strength = Math.Max(0, s.Strength - data.Raid.MinStrength);
        s.LastRaidAt = Changes.Now;
        s.Raids++;
        s.Goal = "defend";
        var a = FactionDatabase.Archetype(s.Archetype);
        // 0.33: only the raided team hears it (every clan is raided on its own).
        var raidNotice = isScout ? new NoticeEvent(WarbandRules.TextScout(a?.Name ?? "Clans", site.Name), true)
            : new NoticeEvent($"Überfall! Der {a?.Name ?? "Clan"} aus {site.Name} greift dein Dorf an: {WarbandRules.Text(plan)}", true);
        foreach (var id in _players.Keys)
            if (TeamOf(id) == team) Sink?.Send(id, raidNotice);
        SyncRaiders(); // 0.18
        FactionChanged?.Invoke(s.Id, "raid", FormattableString.Invariant($"team {team} bandits {came} at ({x:0}, {z:0}) town centre #{tc.Id} warriors={plan.Warriors} archers={plan.Archers} rams={plan.Rams} scout={isScout}"));
        return came;
    }

    /// <summary>Raiders whose raid is over walk back to where they appeared and vanish there (they went home).</summary>
    void ScanRaiders()
    {
        double raidEnd = RaidSeconds + 10;
        foreach (var (id, r) in _raiders.ToList())
        {
            var u = Units.Get(id);
            if (u == null)
            {
                _raiders.Remove(id);
                SyncRaiders(); // 0.18
                continue;
            }
            double age = Changes.Now - r.Start;
            if (age < raidEnd) continue;
            if (Dist(u.X, u.Z, r.X, r.Z) < 8 || age > raidEnd + 120) RemoveRaider(id);
        }
    }

    void RemoveRaider(long id)
    {
        _raiders.Remove(id);
        SyncRaiders(); // 0.18
        _combat.Remove(id);
        _hurt.Remove(id);
        RemoveUnit(id);
    }

    /// <summary>Removes every raider of a faction raid (tests).</summary>
    public int ClearRaiders()
    {
        int n = _raiders.Count;
        foreach (long id in _raiders.Keys.ToList()) RemoveRaider(id);
        return n;
    }

    void OnRaiderKilled(Unit u, long byUnit, int byNet)
    {
        if (u == null || !_raiders.Remove(u.Id, out var r)) return;
        SyncRaiders(); // 0.18
        if (FactionStates?.Get(r.Faction) is { } s) s.Strength = Math.Max(0, s.Strength - 2); // published with the next tick
    }

    // ---------------------------------------------------------------- 0.18: raiders across saving and loading

    /// <summary>Copies the living raiders into the faction store (saved in entities/factions.json).</summary>
    void SyncRaiders()
    {
        if (!_raidersRestored) return; // the saved list is still to be read back
        FactionStates?.SetRaiders(_raiders.Select(kv => new FactionRaider { Unit = kv.Key, Faction = kv.Value.Faction, Start = kv.Value.Start, X = kv.Value.X, Z = kv.Value.Z }));
    }

    /// <summary>
    /// Once, before the first faction tick of a loaded world: the saved raiders that are still bandits in the world are
    /// raiders again (they finish their raid, walk back to where they appeared and vanish), instead of staying as an
    /// ordinary bandit camp. Returns how many came back.
    /// </summary>
    public int RestoreRaiders()
    {
        _raidersRestored = true;
        if (FactionStates == null) return 0;
        int n = 0;
        foreach (var r in FactionStates.Raiders)
        {
            if (_raiders.ContainsKey(r.Unit) || Units.Get(r.Unit) is not { } ru || !CombatRules.IsBanditKind(ru.Kind)) continue; // 0.33: every bandit kind
            _raiders[r.Unit] = (r.Faction, Math.Min(r.Start, Changes.Now), r.X, r.Z);
            n++;
        }
        SyncRaiders();
        if (n > 0) FactionChanged?.Invoke(-1, "restore", FormattableString.Invariant($"{n} raiders back from the save"));
        return n;
    }
}
