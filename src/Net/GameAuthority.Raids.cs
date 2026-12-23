using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// When and how strongly a colony is raided (rules: src/Game/Threat.cs, numbers: data/enemies.json "raids").
//
// Every colony has one TeamRaid in the faction store (saved in entities/factions.json "raids"). Bandit camps, hostile
// factions (GameAuthority.Factions.cs) and the bandit world events all go through it, so at most one raid per colony is
// announced or under way, its attackers cost no more than the colony's threat budget, and a pause follows every raid.
// A raid is announced WarnSeconds ahead (notice and RaidWarningEvent to the team: direction and rough size); it is called
// off when its camp is destroyed or its faction is no longer hostile by then. The attackers appear SpawnDistance from the
// town centre on the side they come from, fight for RaidSeconds (Raiding in GameAuthority.Combat.cs), walk home and vanish.
public sealed partial class GameAuthority
{
    /// <summary>A raid arrived: raided team, its attackers, where from ("camp", "faction", "wonder", "event", "debug") (tests, logs).</summary>
    public event Action<int, RaidPlan, string> WarbandSent;
    /// <summary>A raid was announced: team, plan, source (tests, logs).</summary>
    public event Action<int, RaidPlan, string> RaidAnnounced;

    readonly Dictionary<long, TeamRaid> _raidOf = new();
    readonly HashSet<int> _raidersSlain = new();
    readonly Dictionary<int, ColonyFacts> _colonyFacts = new();
    double _raidTimer, _raidPlanTimer, _factsAt = double.NegativeInfinity;
    FactionStore _raidsFrom;

    const double RaidScanSeconds = 1, RaidPlanSeconds = 10, RaidWarnRepeat = 15;
    /// <summary>0.42: rough walking speed (m/s) of raiders; a raid pushed out by ClearSpawn lasts longer by its extra way.</summary>
    const double RaidWalkSpeed = 1.2;

    /// <summary>Attackers of faction raids still in the world (tests).</summary>
    public IEnumerable<Unit> FactionRaiders => _raidOf.Where(kv => kv.Value.Source == "faction").Select(kv => Units.Get(kv.Key)).Where(u => u != null).ToList();

    /// <summary>The raid state of a team (created on first use).</summary>
    public TeamRaid RaidOf(int team)
    {
        RestoreRaids();
        var r = FactionStates.Raids.Find(t => t.Team == team);
        if (r == null) FactionStates.Raids.Add(r = new TeamRaid { Team = team, Since = Changes.Now });
        return r;
    }

    /// <summary>After loading: the saved attackers belong to their raids again. Returns how many.</summary>
    public int RestoreRaids()
    {
        if (FactionStates == null || ReferenceEquals(_raidsFrom, FactionStates)) return 0;
        _raidsFrom = FactionStates;
        _raidOf.Clear();
        UnitKilled -= OnRaiderKilled;
        UnitKilled += OnRaiderKilled;
        foreach (var r in FactionStates.Raids)
            foreach (long id in r.Units)
                if (Units.Get(id) != null) _raidOf[id] = r;
        return _raidOf.Count;
    }

    /// <summary>The facts of a colony the threat budget looks at (one pass over units and buildings for all teams, kept a few seconds).</summary>
    public ColonyFacts FactsOf(int team, bool fresh = false)
    {
        if (fresh || _combatClock - _factsAt >= 5 || _combatClock < _factsAt)
        {
            _factsAt = _combatClock;
            CountColonies();
        }
        var r = RaidOf(team);
        return _colonyFacts.GetValueOrDefault(team, NoColony) with { Age = TechRules.AgeIndex(Tech?.Of(team)), Seconds = Changes.Now - r.Since, Raids = r.Count };
    }

    static readonly ColonyFacts NoColony = new(0, 0, 0);

    void CountColonies()
    {
        _colonyFacts.Clear();
        foreach (var u in Units.All)
        {
            if (u.Team <= 0) continue;
            var f = _colonyFacts.GetValueOrDefault(u.Team, NoColony);
            if (u.Kind == UnitRules.Worker) f = f with { Workers = f.Workers + 1 };
            else if (MilitaryRules.IsSoldier(u)) f = f with { Soldiers = f.Soldiers + 1 };
            _colonyFacts[u.Team] = f;
        }
        foreach (var b in Buildings.All)
        {
            if (b.Construction != null) continue;
            int team = VillageRules.TeamOf(b);
            var def = BuildingDatabase.Get(b.Def);
            var f = _colonyFacts.GetValueOrDefault(team, NoColony);
            if (DefenseRules.IsWall(def) || DefenseRules.IsGate(def))
            {
                int tier = DefenseRules.TierOf(def);
                if (tier >= 0) f = f with { WallPieces = f.WallPieces + 1, WallTier = Math.Max(f.WallTier, tier) }; // a wattle fence is no wall
            }
            else if (DefenseRules.IsTower(def)) f = f with { Towers = f.Towers + (b.Garrison > 0 || LateTowerRules.Crewless(def) && HasRequiredPower(b) ? 1 : 0) + (CastleRules.IsCastle(def) ? 1 : 0) }; // 0.45: the Burg counts empty too
            else if (def?.Category is not ("Deko" or "Wege") && DefenseRules.Blocks(def, friendly: false)) f = f with { Buildings = f.Buildings + 1 };
            _colonyFacts[team] = f;
        }
    }

    /// <summary>The raid the rules would send against a team now (at least one scout).</summary>
    RaidPlan RaidPlanFor(int team, double sourcePoints = double.MaxValue) =>
        ThreatRules.Plan(FactsOf(team, fresh: true), EnemyMode, sourcePoints) ?? new RaidPlan { Scouts = 1 };

    /// <summary>May something attack the team now (established, nothing announced or running, pause over)?</summary>
    bool MayRaid(int team) => ClanOnline(team) && ThreatRules.MayRaid(RaidOf(team), FactsOf(team), EnemyMode, Changes.Now);

    /// <summary>Announces a raid on a team from (fromX, fromZ); with 0 seconds of warning it is there at once. False = no town centre.</summary>
    bool AnnounceRaid(int team, RaidPlan plan, string source, int sourceId, double fromX, double fromZ, double warn)
    {
        var tc = NearestTownCentre(team, fromX, fromZ);
        if (tc == null || plan == null || plan.Total <= 0) return false;
        var r = RaidOf(team);
        (r.Plan, r.Source, r.SourceId, r.FromX, r.FromZ) = (plan, source, sourceId, fromX, fromZ);
        r.ArrivesAt = Math.Max(1e-3, Changes.Now + warn);
        r.HasSpawn = false;
        r.Sides = null;
        if (warn <= 0) return LaunchRaid(r) > 0;
        var f = tc.GetFootprint();
        if (RaidSpawn(r, f) is { } sp) (r.SpawnX, r.SpawnZ, r.SpawnSea, r.HasSpawn) = (sp.X, sp.Z, sp.Sea, true); // 0.43: the warning names the side they really come from
        r.Sides = r.HasSpawn && source is "camp" or "faction" or WonderRules.RaidSource ? MoreSides49(r, f) : null; // 0.49: big late raids come from several directions
        TeamNotice(team, ThreatRules.TextWarning(plan, RaidName(r), RaidWind(r, f), warn) + " · " + ThreatText(team));
        SyncRaidStates49(); // 0.49: the banner (GameAuthority.RaidState49.cs)
        RaidAnnounced?.Invoke(team, plan, source);
        MilitaryChanged?.Invoke(FormattableString.Invariant($"raid ({source} {sourceId}) on team {team} announced for {warn:0} s: {plan.Text()}"));
        return true;
    }

    /// <summary>"Grauwolf-Clan aus Wolfsklamm" for a faction raid, else empty.</summary>
    string RaidName(TeamRaid r) =>
        r.Source == "faction" && FactionStates?.Get(r.SourceId) is { } s ? $"{FactionDatabase.Archetype(s.Archetype)?.Name} aus {Settlements?.Get(r.SourceId)?.Name}"
        : r.Source == WonderRules.RaidSource ? WonderRules.TextRaidName : ""; // 0.49

    /// <summary>
    /// 0.43: where the attackers of a raid appear: on the village's land (GameAuthority.LandReach.cs), out of sight of the
    /// colony's buildings and heroes (0.42; not a debug raid: tests put it where they want it). Null = nowhere.
    /// </summary>
    (double X, double Z, bool Sea)? RaidSpawn(TeamRaid r, Footprint f)
    {
        double d = Dist(r.FromX, r.FromZ, f.CenterX, f.CenterZ);
        double dist = Math.Min(EnemyDatabase.Raids.SpawnDistance, Math.Max(20, d));
        if (AttackStart(f.CenterX, f.CenterZ, r.FromX, r.FromZ, dist) is not { } start) return null;
        var clear = r.Source == "debug" ? (start.X, start.Z) : ClearSpawn(start.X, start.Z, f.CenterX, f.CenterZ);
        var (x, z) = FreeSpot(clear.X, clear.Z);
        return (x, z, start.Sea);
    }

    /// <summary>0.43: the side the raid comes from, seen from the town centre: its spawn point when known, else its home.</summary>
    static string RaidWind(TeamRaid r, Footprint f) =>
        ThreatRules.Winds(new[] { r.HasSpawn || r.Running && r.Came > 0 ? ThreatRules.Wind(r.SpawnX - f.CenterX, r.SpawnZ - f.CenterZ) : ThreatRules.Wind(r.FromX - f.CenterX, r.FromZ - f.CenterZ) }
            .Concat((r.Sides ?? new List<RaidSide>()).Select(s => ThreatRules.Wind(s.X - f.CenterX, s.Z - f.CenterZ))));

    /// <summary>0.49: the further places a big raid of a late age comes from, a third of a turn apart; null = all from one side.</summary>
    List<RaidSide> MoreSides49(TeamRaid r, Footprint f)
    {
        int sides = ThreatRules.Sides(r.Plan, FactsOf(r.Team).Age);
        if (sides <= 1) return null;
        var list = new List<RaidSide>();
        double dist = Math.Max(20, Math.Min(EnemyDatabase.Raids.SpawnDistance, Dist(r.FromX, r.FromZ, f.CenterX, f.CenterZ)));
        double first = Math.Atan2(r.SpawnZ - f.CenterZ, r.SpawnX - f.CenterX);
        for (int i = 1; i < sides; i++)
        {
            double a = first + i * Math.Tau / 3;
            if (AttackStart(f.CenterX, f.CenterZ, f.CenterX + Math.Cos(a) * dist, f.CenterZ + Math.Sin(a) * dist, dist) is not { } start) continue;
            var clear = ClearSpawn(start.X, start.Z, f.CenterX, f.CenterZ);
            var (x, z) = FreeSpot(clear.X, clear.Z);
            double turn = Math.Abs(Math.IEEERemainder(Math.Atan2(z - f.CenterZ, x - f.CenterX) - first, Math.Tau));
            if (turn < 0.9) continue; // pushed round to the first side (coast, buildings)
            list.Add(new RaidSide { X = x, Z = z, Sea = start.Sea });
        }
        return list.Count == 0 ? null : list;
    }

    /// <summary>The announced raid arrives: its attackers appear and raid at once. Returns how many came.</summary>
    int LaunchRaid(TeamRaid r)
    {
        var plan = r.Plan;
        r.ArrivesAt = 0;
        WonderRaidCame(r); // 0.49
        var tc = NearestTownCentre(r.Team, r.FromX, r.FromZ);
        if (tc == null || plan == null) return 0;
        var f = tc.GetFootprint();
        double d = Dist(r.FromX, r.FromZ, f.CenterX, f.CenterZ);
        double dist = Math.Min(EnemyDatabase.Raids.SpawnDistance, Math.Max(20, d));
        // 0.43: where the warning said (pushed out again if the colony grew there meanwhile), else found now.
        double x, z;
        bool sea;
        if (r.HasSpawn)
        {
            var again = r.Source == "debug" ? (r.SpawnX, r.SpawnZ) : ClearSpawn(r.SpawnX, r.SpawnZ, f.CenterX, f.CenterZ);
            (x, z) = FreeSpot(again.Item1, again.Item2);
            sea = r.SpawnSea;
            r.HasSpawn = false;
        }
        else if (RaidSpawn(r, f) is { } sp) (x, z, sea) = (sp.X, sp.Z, sp.Sea);
        else return 0;
        double extraWalk = Math.Max(0, Dist(x, z, f.CenterX, f.CenterZ) - dist) / RaidWalkSpeed; // the longer walk does not eat the raid time
        // Home: the camp or settlement; the landing place of boats, or where they appeared when home is too far to walk.
        var (hx, hz) = sea || d > 320 ? (x, z) : (r.FromX, r.FromZ);
        var kinds = plan.Kinds();
        r.Units.Clear();
        r.StartedAt = Math.Max(1e-3, Changes.Now);
        r.Count++;
        _raidersSlain.Remove(r.Team);
        (r.SpawnX, r.SpawnZ) = (x, z); // 0.49: also for the banner while they are here
        int parts = 1 + (r.Sides?.Count ?? 0);
        for (int i = 0; i < kinds.Count; i++)
        {
            var side = i % parts == 0 ? null : r.Sides[i % parts - 1]; // 0.49: every part gets some of each kind
            var (ox, oz) = UnitRules.FormationOffset(i / parts, (kinds.Count + parts - 1) / parts);
            var (px, pz) = side == null ? (x, z) : (side.X, side.Z);
            if (Units.Get(SpawnEnemy(kinds[i], px + ox * 1.8, pz + oz * 1.8, side?.Sea == true ? px : hx, side?.Sea == true ? pz : hz)) is not { } u) continue;
            MakeRaider(u, kinds[i] == WarbandRules.BanditScout ? EnemyDatabase.Raids.ScoutSeconds : 0);
            u.Source += (long)Math.Round(side == null ? extraWalk : Math.Max(0, Dist(px, pz, f.CenterX, f.CenterZ) - dist) / RaidWalkSpeed);
            r.Units.Add(u.Id);
            _raidOf[u.Id] = r;
        }
        r.Came = r.Units.Count;
        TeamNotice(r.Team, ThreatRules.TextArrived(plan, RaidName(r), RaidWind(r, f), sea)); // 0.43: from where they appeared
        if (r.Source == "camp" && FactionStates.Camp(r.SourceId) is { } camp) camp.RaidAt = Changes.Now + EnemyDatabase.Mode(EnemyMode).RaidAfterSeconds;
        if (r.Source == "faction") FactionRaidCame(r, x, z);
        SyncRaidStates49();
        WarbandSent?.Invoke(r.Team, plan, r.Source);
        MilitaryChanged?.Invoke(FormattableString.Invariant($"raid ({r.Source} {r.SourceId}) against team {r.Team}: {plan.Text()} came={r.Units.Count} at ({x:0}, {z:0})"));
        return r.Units.Count;
    }

    /// <summary>A hostile unit raids from now on for RaidSeconds (or only <paramref name="seconds"/>), then goes home and vanishes.</summary>
    void MakeRaider(Unit u, double seconds = 0)
    {
        u.Want = WarbandRules.Want;
        u.Source = (long)Math.Floor(Changes.Now - (seconds > 0 ? Math.Max(0, WarbandRules.RaidSeconds - seconds) : 0));
        _unitsDirty.Add(u.Id);
    }

    /// <summary>The raid behind an attacker, or null.</summary>
    TeamRaid RaidBehind(Unit u) => u != null && _raidOf.TryGetValue(u.Id, out var r) ? r : null;

    /// <summary>The faction an attacker raids for, or null.</summary>
    FactionState RaidFaction(Unit u) => RaidBehind(u) is { Source: "faction" } r ? FactionStates?.Get(r.SourceId) : null;

    /// <summary>The town centre an attacker raids: its raid's team, else the one nearest to its home that it can walk to.</summary>
    Building RaidCentre(Unit u) => RaidBehind(u) is { } r ? NearestTownCentre(r.Team, u.X, u.Z) : RaidTarget(u.AnchorX, u.AnchorZ);

    void EndRaid(TeamRaid r, string text)
    {
        if (r.Running && _raidersSlain.Remove(r.Team)) TallyRaid(r.Team); // 0.46
        foreach (long id in r.Units) _raidOf.Remove(id);
        r.Units.Clear();
        r.StartedAt = 0;
        r.ArrivesAt = 0;
        r.Sides = null;
        r.Came = 0;
        r.EndedAt = Changes.Now;
        if (text != null) NoticeTeam(r.Team, text);
        MilitaryChanged?.Invoke($"raid on team {r.Team} over: {text}");
        SyncRaidStates49();
    }

    void OnRaiderKilled(Unit u, long byUnit, int byNet)
    {
        if (u == null || !_raidOf.Remove(u.Id, out var r)) return;
        r.Units.Remove(u.Id);
        _raidersSlain.Add(r.Team);
        if (r.Source == "faction" && FactionStates?.Get(r.SourceId) is { } s)
            s.Strength = Math.Max(0, s.Strength - FactionDatabase.Data.Raid.StrengthPerKill); // published with the next tick
        if (r.Units.Count == 0 && r.Running) EndRaid(r, ThreatRules.TextBeaten);
        else SyncRaidStates49();
    }

    // ---------------------------------------------------------------- tick

    void TickRaids(double dt)
    {
        _raidTimer += dt;
        if (_raidTimer < RaidScanSeconds || Units == null || Buildings == null || FactionStates == null) return;
        double step = _raidTimer;
        _raidTimer = 0;
        RestoreRaids();
        SendMembersHome();
        foreach (var r in FactionStates.Raids.ToList())
        {
            if (r.Running)
            {
                r.Units.RemoveAll(id => Units.Get(id) == null);
                if (r.Units.Count == 0) EndRaid(r, _raidersSlain.Contains(r.Team) ? null : ThreatRules.TextLeft);
            }
            if (!r.Announced) continue;
            if (!CombatRules.Aggressive(EnemyMode) || !SourceStillRaids(r) || RaidHeld(r)) // 0.43: nobody of the clan online (GameAuthority.Combat43.cs)
            {
                r.ArrivesAt = 0;
                r.Sides = null;
                NoticeTeam(r.Team, ThreatRules.TextCalledOff);
                continue;
            }
            if (Changes.Now >= r.ArrivesAt) LaunchRaid(r);
        }
        SyncRaidStates49();
        _raidPlanTimer += step;
        if (_raidPlanTimer < RaidPlanSeconds) return;
        _raidPlanTimer = 0;
        foreach (var tc in Buildings.All)
            if (tc.Def == VillageRules.TownCenter && tc.Construction == null) RaidOf(VillageRules.TeamOf(tc)); // a colony's age counts from its first town centre
        if (EnemySpawning && CombatRules.Aggressive(EnemyMode) && _players.Count > 0) PlanCampRaids();
    }

    bool SourceStillRaids(TeamRaid r) => r.Source switch
    {
        "camp" => FactionStates.Camp(r.SourceId) is not { Destroyed: true },
        "faction" => FactionStates.Get(r.SourceId) is { Abandoned: false } s && FactionRules.Stance(s, r.Team) == FactionStance.Hostile,
        _ => true,
    };

    /// <summary>Living camps whose own pause is over raid the nearest colony when its size, budget and pause allow it.</summary>
    void PlanCampRaids()
    {
        foreach (var c in LivingCamps().ToList())
        {
            if (Changes.Now < c.RaidAt) continue;
            var tc = RaidTarget(c.X, c.Z) ?? NearestTownCentre(VillageRules.DefaultTeam, c.X, c.Z, anyTeam: true); // none to walk to: by boat
            if (tc == null) continue;
            int team = VillageRules.TeamOf(tc);
            if (!MayRaid(team)) continue;
            AnnounceRaid(team, RaidPlanFor(team), "camp", c.Id, c.X, c.Z, EnemyDatabase.Raids.WarnSeconds);
        }
    }

    readonly List<long> _goneHome = new();

    /// <summary>Attackers whose time is over vanish at home, or after GoHomeSeconds where they are.</summary>
    void SendMembersHome()
    {
        _goneHome.Clear();
        foreach (var u in Units.All)
        {
            if (!WarbandRules.IsMember(u)) continue;
            double over = Changes.Now - u.Source - WarbandRules.RaidSeconds;
            if (over > 0 && (Dist(u.X, u.Z, u.AnchorX, u.AnchorZ) < 10 || over > WarbandRules.GoHomeSeconds)) _goneHome.Add(u.Id);
        }
        if (_goneHome.Count == 0) return;
        foreach (long id in _goneHome) VanishEnemy(id);
        MilitaryChanged?.Invoke($"raid: {_goneHome.Count} went home");
    }

    void VanishEnemy(long id)
    {
        _combat.Remove(id);
        _hurt.Remove(id);
        _raidOf.Remove(id);
        RemoveUnit(id);
    }

    // ---------------------------------------------------------------- world events

    /// <summary>How many bandits a world event may bring now (the budget of the colony); 0 = none. Scripted runs: all of them.</summary>
    int EventRaiders(int team, string kind, int count)
    {
        if (!EnemySpawning) return count;
        if (!MayRaid(team)) return 0;
        return Math.Min(count, Math.Max(1, (int)(ThreatRules.Budget(FactsOf(team), EnemyMode) / EnemyDatabase.Raids.CostOf(kind))));
    }

    /// <summary>The bandits of a world event are the colony's raid now.</summary>
    void EventRaidCame(int team, string kind, List<long> units, double x, double z)
    {
        if (units.Count == 0) return;
        var r = RaidOf(team);
        if (r.Running) EndRaid(r, null);
        (r.Source, r.SourceId, r.FromX, r.FromZ, r.ArrivesAt) = ("event", -1, x, z, 0);
        r.Plan = kind == WarbandRules.BanditScout ? new RaidPlan { Scouts = units.Count } : new RaidPlan { Bandits = units.Count };
        r.StartedAt = Math.Max(1e-3, Changes.Now);
        r.Count++;
        r.Units = units.ToList();
        (r.Came, r.SpawnX, r.SpawnZ, r.Sides) = (units.Count, x, z, null); // 0.49
        _raidersSlain.Remove(team);
        foreach (long id in units)
        {
            if (Units.Get(id) is not { } u) continue;
            _raidOf[id] = r;
            MakeRaider(u);
        }
    }

    // ---------------------------------------------------------------- tests

    /// <summary>Tests: a raid now (or announced), whatever the rules say.</summary>
    bool DebugRaid(int team, RaidPlan plan, string source, int sourceId, double x, double z, double warn)
    {
        var r = RaidOf(team);
        if (r.Running) EndRaid(r, null); // its attackers stay and finish on their own
        return AnnounceRaid(team, plan, source, sourceId, x, z, warn);
    }

    /// <summary>Tests: the camp nearest to (x, z) raids the colony nearest to it.</summary>
    void DebugCampRaid(double x, double z, double warn)
    {
        var camp = LivingCamps().OrderBy(c => Dist(c.X, c.Z, x, z)).FirstOrDefault();
        var (cx, cz) = camp != null ? (camp.X, camp.Z) : (x, z);
        if (NearestTownCentre(VillageRules.DefaultTeam, cx, cz, anyTeam: true) is not { } tc) return;
        int team = VillageRules.TeamOf(tc);
        DebugRaid(team, RaidPlanFor(team), "camp", camp?.Id ?? -1, cx, cz, warn);
    }

    /// <summary>Removes every attacker and ends every raid (tests). Returns how many vanished.</summary>
    public int ClearRaiders()
    {
        RestoreRaids();
        var ids = _raidOf.Keys.Where(id => Units.Get(id) != null).ToList();
        foreach (var r in FactionStates.Raids) EndRaid(r, null);
        foreach (long id in ids) VanishEnemy(id);
        return ids.Count;
    }
}
