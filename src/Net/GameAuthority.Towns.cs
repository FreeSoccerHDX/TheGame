using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// Faction towns that live and defend themselves (rules: src/Game/Towns.cs, plan and numbers: data/factions.json).
//
// - TickTown: the strategy step of one settlement; a finished building moves the units on its ground aside and waits
//   while a hero stands there.
// - Guards are values (FactionState.Strength) until soldiers of a team at war come near: then they step out as enemy
//   units (guard_spear, guard_bow) that only fight teams at war, and go in again when it is quiet. A fallen guard
//   costs strength. Town towers shoot at the same attackers.
// - SpillStore: a broken store drops its goods. Annex: a settlement that surrendered becomes part of the team's colony.
// - GrowCamps: bandit camps grow slowly while nobody touches them.
public sealed partial class GameAuthority
{
    sealed class TownAlarm
    {
        public readonly List<long> Guards = new();
        public readonly Dictionary<int, double> Towers = new();
        /// <summary>World seconds of the last attacker near, and his team.</summary>
        public double LastSeen;
        public int Team;
    }

    readonly Dictionary<int, TownAlarm> _townAlarms = new();
    readonly Dictionary<long, int> _guardOf = new();
    readonly List<Unit> _townAttackers = new();
    double _townClock;
    bool _guardsAdopted;

    /// <summary>Guards of a settlement out now; arrows shot by town towers (tests, logs).</summary>
    public int GuardsOf(int site) => _townAlarms.TryGetValue(site, out var a) ? a.Guards.Count : 0;
    public int TownArrows { get; private set; }

    /// <summary>Tests: a siege blow without a ram; damage to a unit from nowhere.</summary>
    public void HurtTown(int site, int index, float amount, int team) => HurtSettlement(Settlements?.Get(site), FactionStates?.Get(site), index, amount, team, 0);
    public void HurtForTest(long unit, float amount) => HurtUnit(Units.Get(unit), amount, 0, 0);

    /// <summary>One strategy step of a settlement. True = it grew a level.</summary>
    bool TickTown(FactionState s, SettlementSite site, IEnumerable<int> teams)
    {
        int next = TownRules.Next(site, s), before = s.Built;
        bool rebuilt = next >= 0 && next < s.Built;
        var f = next >= 0 ? site.Buildings[next].Footprint : default;
        bool solid = next >= 0 && !site.Buildings[next].Passable;
        bool hold = solid && _players.Values.Any(p => f.DistanceTo(p.X, p.Z) < PlayerRadius + 0.2);
        bool grew = FactionRules.Tick(s, site, teams, Changes.Now, hold);
        bool done = s.Built > before || rebuilt && !ConquestRules.Broken(s, site, next);
        if (!done) return grew;
        FactionChanged?.Invoke(s.Id, "built", $"{site.Buildings[next].Kind} {next} ({s.Built}/{site.Buildings.Count})");
        if (solid)
            foreach (var u in Units.All.Where(u => u.Activity != UnitActivity.Inside && f.DistanceTo(u.X, u.Z) < UnitRules.Radius).ToList())
                Mark(u, () => (u.X, u.Z) = FreeSpot(u.X, u.Z));
        return grew;
    }

    // ---------------------------------------------------------------- guards and towers

    /// <summary>A guard leaves heroes and units alone whose team is not at war with his town.</summary>
    bool GuardSpares(Unit u, int team) =>
        _guardOf.Count > 0 && _guardOf.TryGetValue(u.Id, out int site) && FactionStates?.Get(site) is { } s && FactionRules.Stance(s, team) != FactionStance.Hostile;

    void TickTowns(double dt)
    {
        _townClock += dt;
        if (_townClock < 0.5) return;
        _townClock = 0;
        if (Settlements == null || FactionStates == null) return;
        if (!_guardsAdopted) AdoptGuards();
        var soldiers = Soldiers;
        if (soldiers.Count == 0 && _townAlarms.Count == 0) return;
        double now = Changes.Now;
        foreach (var site in Settlements.Sites)
        {
            if (FactionStates.Get(site.Id) is not { Abandoned: false } s) continue;
            _townAttackers.Clear();
            foreach (var u in soldiers)
                if (u.Activity != UnitActivity.Inside && site.Contains(u.X, u.Z, TownRules.AlarmMargin) && FactionRules.Stance(s, u.Team) == FactionStance.Hostile) _townAttackers.Add(u);
            bool alarm = _townAlarms.TryGetValue(site.Id, out var a);
            if (_townAttackers.Count == 0)
            {
                if (alarm && now - a.LastSeen > TownRules.QuietSeconds) SendGuardsIn(site.Id);
                continue;
            }
            if (!alarm)
            {
                a = _townAlarms[site.Id] = new TownAlarm();
                SendGuardsOut(site, s, a, _townAttackers[0]);
            }
            a.LastSeen = now;
            a.Team = _townAttackers[0].Team;
            TownTowers(site, s, a, now);
        }
    }

    void SendGuardsOut(SettlementSite site, FactionState s, TownAlarm a, Unit attacker)
    {
        int n = TownRules.Guards(site, s);
        if (n <= 0) return;
        // From the barracks, else from the hall; every second one shoots.
        var homes = ConquestRules.StandingIndexes(site, s).Where(i => site.Buildings[i].Kind == "barracks" && !ConquestRules.Broken(s, site, i)).Select(i => site.Buildings[i]).ToList();
        if (homes.Count == 0 && site.Hall is { } hall) homes.Add(hall);
        if (homes.Count == 0) return;
        for (int i = 0; i < n; i++)
        {
            var f = homes[i % homes.Count].Footprint;
            var (ox, oz) = UnitRules.FormationOffset(i / homes.Count, (n + homes.Count - 1) / homes.Count);
            long id = SpawnEnemy(i % 2 == 0 ? TownRules.GuardSpear : TownRules.GuardBow, f.CenterX + ox, f.Z1 + 1.2 + Math.Abs(oz), site.X, site.Z);
            if (id == 0) continue;
            a.Guards.Add(id);
            _guardOf[id] = site.Id;
        }
        s.GuardsOut = a.Guards.Count;
        PublishFaction(s);
        NoticeTeam(attacker.Team, TownRules.TextGuards(site.Name));
        ConquestChanged?.Invoke($"settlement #{site.Id} sends {a.Guards.Count} guards out against team {attacker.Team}");
    }

    /// <summary>The guards go in again (the living ones keep their strength).</summary>
    void SendGuardsIn(int site)
    {
        if (!_townAlarms.Remove(site, out var a)) return;
        if (FactionStates?.Get(site) is { } s)
        {
            s.GuardsOut = 0;
            PublishFaction(s);
        }
        foreach (long id in a.Guards)
        {
            _guardOf.Remove(id);
            VanishEnemy(id);
        }
        ConquestChanged?.Invoke($"settlement #{site}: {a.Guards.Count} guards back in");
    }

    /// <summary>Guards of a loaded world find their town again (once, when the units are there).</summary>
    void AdoptGuards()
    {
        _guardsAdopted = true;
        UnitKilled -= OnGuardKilled;
        UnitKilled += OnGuardKilled;
        foreach (var u in Units.All)
        {
            if (!CombatRules.IsHostile(u) || !TownRules.IsGuardKind(u.Kind)) continue;
            if (Settlements.Nearest(u.AnchorX, u.AnchorZ) is not { } site) continue;
            if (!_townAlarms.TryGetValue(site.Id, out var a)) _townAlarms[site.Id] = a = new TownAlarm { LastSeen = Changes.Now };
            a.Guards.Add(u.Id);
            _guardOf[u.Id] = site.Id;
        }
    }

    void OnGuardKilled(Unit u, long byUnit, int byNet)
    {
        if (u == null || !_guardOf.Remove(u.Id, out int id)) return;
        if (_townAlarms.TryGetValue(id, out var a)) a.Guards.Remove(u.Id);
        if (FactionStates?.Get(id) is not { } s || Settlements?.Get(id) is not { } site) return;
        s.Strength = Math.Max(0, s.Strength - TownRules.StrengthPerGuard);
        s.GuardsOut = a?.Guards.Count ?? 0;
        PublishFaction(s);
        if (a is not { Guards.Count: 0 }) return;
        ConquestChanged?.Invoke($"settlement #{id}: the last guard fell");
        if (a.Team > 0 && FactionRules.Stance(s, a.Team) == FactionStance.Hostile && TownRules.Beaten(site, s)) SurrenderTo(s, site, a.Team);
    }

    void TownTowers(SettlementSite site, FactionState s, TownAlarm a, double now)
    {
        foreach (int i in ConquestRules.StandingIndexes(site, s))
        {
            if (FactionDatabase.Data.Kind(site.Buildings[i].Kind)?.Shoots != true || ConquestRules.Broken(s, site, i)) continue;
            if (a.Towers.GetValueOrDefault(i, double.NegativeInfinity) > now - TownRules.TowerSeconds) continue;
            var f = site.Buildings[i].Footprint;
            Unit best = null;
            double bestD = TownRules.TowerRange;
            foreach (var u in _townAttackers)
            {
                double d = Dist(f.CenterX, f.CenterZ, u.X, u.Z);
                if (d < bestD && Units.Get(u.Id) == u) (best, bestD) = (u, d);
            }
            if (best == null) continue;
            a.Towers[i] = now;
            TownArrows++;
            SendNear(new TroopArrowEvent(0, best.Id, f.CenterX, f.CenterZ, Math.Round(best.X, 2), Math.Round(best.Z, 2)), f.CenterX, f.CenterZ);
            HurtUnit(best, TownRules.TowerDamage, 0, 0);
        }
    }

    // ---------------------------------------------------------------- loot and takeover

    void SpillStore(SettlementSite site, FactionState s, int index, int team)
    {
        var loot = TownRules.StoreLoot(site, s, index);
        if (loot.Count == 0) return;
        var f = site.Buildings[index].Footprint;
        DropGoods(f.CenterX, f.Z1 + 1, loot);
        NoticeTeam(team, TownRules.TextLoot(site.Name, ConquestRules.Text(loot)));
        ConquestChanged?.Invoke($"settlement #{site.Id} store {index} spilled {string.Join(" ", loot.Select(l => $"{l.Item}x{l.Count}"))}");
    }

    /// <summary>
    /// FactionAction.Annex: the buildings of a settlement that surrendered become the team's own where they stand (broken
    /// ones its ruins, the hall a town centre), its goods and its villagers too. The faction is gone for good.
    /// </summary>
    void Annex(int netId, FactionState s, SettlementSite site, int team)
    {
        if (!ConquestRules.IsSubjugated(s, team))
        {
            Sink?.Send(netId, new NoticeEvent(TownRules.TextAnnexNotBeaten, true));
            return;
        }
        SendGuardsIn(site.Id);
        int people = TownRules.Villagers(site, s), made = 0, ruins = 0, skipped = 0;
        s.Abandoned = true; // from here on its ground is free to build on
        s.Subjugated = null;
        HookRuins();
        foreach (int i in ConquestRules.StandingIndexes(site, s).ToList())
        {
            var plot = site.Buildings[i];
            if (BuildingDatabase.Get(plot.Def) is not { } def) continue;
            float share = ConquestRules.DamageOf(s, i) / Math.Max(1f, ConquestRules.BuildingHealth(plot.Kind));
            foreach (var b in AnnexedPieces(plot, def))
            {
                b.Owner = "village";
                b.Team = team;
                b.Rebuilt = true; // a tear-down gives half the price
                if (PlacementProblem(def, b.X, b.Z, b.Rotation, GroundAt, Nodes, Changes, Buildings) != null)
                {
                    skipped++;
                    continue;
                }
                if (share >= 0.999f && RuinRules.Falls(def))
                {
                    if (!RuinRules.LeavesRuin(b, def)) continue;
                    var ruin = Ruins.Add(RuinRules.Of(b, Changes.Now));
                    Sink?.Broadcast(new RuinEvent(ruin.Id, ruin.Clone()));
                    ruins++;
                    continue;
                }
                float max = DefenseRules.MaxHealth(b);
                b.Damage = Math.Min(share * max, max - DefenseRules.MinHealth(def));
                if (def.StorageSlots > 0) b.Storage = Enumerable.Range(0, def.StorageSlots).Select(k => new SlotData { Slot = k, Item = "", Count = 0 }).ToList();
                Buildings.Add(b);
                Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
                Events?.Publish(new BuildingPlaced(netId, b.Id, b.Def));
                made++;
            }
        }
        PayIntoStock(team, TownRules.TakeGoods(s, 1), site);
        people = Math.Min(people, ArrivalRoom45(team)); // 0.45: age cap, world option
        for (int i = 0; i < people; i++)
        {
            var (ox, oz) = UnitRules.FormationOffset(i, people);
            SpawnWorker(team, site.X + ox, (site.Hall?.Footprint.Z1 ?? site.Z) + 2 + Math.Abs(oz));
        }
        SyncPopulation(team, force: true);
        PublishFaction(s);
        NoticeTeam(team, TownRules.TextAnnexed(site.Name, made, people));
        string teamName = Teams?.NameOf(team) ?? $"Clan {team}";
        foreach (int id in _players.Keys)
            if (TeamOf(id) != team) Sink?.Send(id, new NoticeEvent(TownRules.TextAnnexedOthers(site.Name, teamName), false));
        FactionChanged?.Invoke(s.Id, "annex", $"team {team}");
        ConquestChanged?.Invoke($"settlement #{site.Id} taken over by team {team}: {made} buildings, {ruins} ruins, {people} people, {skipped} skipped");
    }

    /// <summary>The player buildings a plot turns into: a wall section cell by cell, the gate in the middle of its gap with wall beside it.</summary>
    static IEnumerable<Building> AnnexedPieces(SettlementBuilding plot, BuildingDef def)
    {
        var f = plot.Footprint;
        bool along = f.W >= f.D;
        if (def.Defense == null || def.SizeX == def.SizeZ && f.W == def.SizeX && f.D == def.SizeZ)
        {
            yield return new Building { Def = def.Id, X = f.X0, Z = f.Z0, Rotation = plot.Rotation };
            yield break;
        }
        if (def.SizeX == 1 && def.SizeZ == 1)
        {
            foreach (var (x, z) in f.Cells()) yield return new Building { Def = def.Id, X = x, Z = z };
            yield break;
        }
        yield return new Building { Def = def.Id, X = f.X0, Z = f.Z0, Rotation = along ? 0 : 1 };
    }

    // ---------------------------------------------------------------- bandit camps

    /// <summary>Once a minute: a camp left alone long enough grows a level; a few more bandits move in (their raids stay with the threat budget).</summary>
    void GrowCamps()
    {
        double now = Changes.Now;
        foreach (var c in LivingCamps())
        {
            if (c.Level >= ConquestRules.MaxCampLevel || now < c.GrowAt || c.Damage > 0) continue;
            GrowCamp(c);
        }
    }

    void GrowCamp(BanditCamp c)
    {
        c.Level = Math.Min(ConquestRules.MaxCampLevel, c.Level + 1);
        c.GrowAt = Changes.Now + ConquestRules.CampGrowSeconds * (c.Level + 1);
        if (EnemySpawning && WatcherDistance(c.X, c.Z, SpawnSafety.PlayerKeep) >= SpawnSafety.PlayerKeep) // 0.42: was 40 m from a hero
            SpawnEnemy(c.Level >= 2 ? WarbandRules.BanditWarrior : CombatRules.Bandit, c.X + 2, c.Z + 2, c.X, c.Z);
        FactionStates?.RaiseCamp(c);
        Sink?.Broadcast(new CampsEvent(new List<BanditCamp> { c.Clone() }));
        ConquestChanged?.Invoke($"camp #{c.Id} grew to level {c.Level}");
    }
}
