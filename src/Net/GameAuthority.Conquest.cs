using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.34 conquest: sieges of bandit camps and NPC settlements (rules and numbers in src/Game/Conquest.cs).
//
// Camps: every bandit camp is a BanditCamp in the faction store (entities/factions.json "camps"; snapshot, CampsEvent).
// A new camp of the spawn rules (SpawnRound, GameAuthority.Combat.cs) is registered at once. A camp without bandits
// fills up again now and then (RefillCamps) until it is destroyed; left alone it grows (GameAuthority.Towns.cs).
// Orders: a right click with soldiers on a camp (UnitOrder.Build, Target = ConquestRules.CampTarget) sends rams and
// soldiers there; rams beat it with their BuildingDamage, soldiers with TroopCampFactor of their blow (they fight
// bandits that come close first). At 0 the camp is destroyed for good: its bandits flee, its loot lies at the fire.
// Settlements: a right click with rams on a building of a settlement (Target = ConquestRules.HouseTarget) works only
// for a team at war with the faction (FactionAction.War or a hostile relation); refusals come as German notices.
// A broken building sends the rams on to the next one; when the hall is broken and no guard stands the settlement
// surrenders (SurrenderTo). Guards, towers, loot and the takeover: GameAuthority.Towns.cs.
// Sync: per blow a SiegeHitEvent goes to the players whose interest area holds the target (ComputeScope); state
// changes (camp destroyed, building broken, surrender, mending) go to everybody (CampsEvent, FactionStateEvent); a
// region that comes into a guest's area brings its camps and settlements fresh (SendConquestArea).
// Far from every player (coarse simulation) the attackers only walk (like the 0.33 ram).
public sealed partial class GameAuthority
{
    /// <summary>0.34: what the conquest rules did (logs "[conquest] …", tests).</summary>
    public event Action<string> ConquestChanged;
    /// <summary>0.34: blows on camps and on settlement buildings (tests, logs).</summary>
    public int CampBlows { get; private set; }
    public int HouseBlows { get; private set; }

    double _mendClock;

    IReadOnlyList<BanditCamp> CampList => FactionStates?.Camps ?? (IReadOnlyList<BanditCamp>)Array.Empty<BanditCamp>();

    // ---------------------------------------------------------------- camps

    /// <summary>A new camp at (x, z) (spawn rules, debug); sent to everybody.</summary>
    BanditCamp RegisterCamp(double x, double z)
    {
        if (FactionStates == null) return null;
        var c = new BanditCamp { Id = FactionStates.NextCampId(), X = Math.Round(x, 2), Z = Math.Round(z, 2), RaidAt = Changes.Now + EnemyDatabase.Mode(EnemyMode).RaidAfterSeconds, GrowAt = Changes.Now + ConquestRules.CampGrowSeconds };
        FactionStates.PutCamp(c);
        Sink?.Broadcast(new CampsEvent(new List<BanditCamp> { c.Clone() }));
        ConquestChanged?.Invoke(FormattableString.Invariant($"camp #{c.Id} at ({c.X:0}, {c.Z:0})"));
        return c;
    }

    /// <summary>The bandits living in a camp (home at its fire; not warbands, not faction raiders).</summary>
    List<Unit> CampBandits(BanditCamp c) =>
        Units.All.Where(u => u.Team == CombatRules.HostileTeam && CombatRules.IsBanditKind(u.Kind) && !WarbandRules.IsMember(u)
                             && !_raidOf.ContainsKey(u.Id) && Dist(u.AnchorX, u.AnchorZ, c.X, c.Z) < ConquestRules.CampMembers).ToList();

    /// <summary>Camps not destroyed (spawn rules count them as camps even when their bandits are gone).</summary>
    IEnumerable<BanditCamp> LivingCamps() => CampList.Where(c => !c.Destroyed);

    /// <summary>Spawn rules: an empty living camp gets new bandits now and then (until it is destroyed). Returns how many came.</summary>
    int RefillCamps(Random rng, EnemySpawnRules rules, int total, int max)
    {
        int came = 0;
        foreach (var c in LivingCamps().ToList())
        {
            if (total + came >= max || rng.NextDouble() >= rules.CampChance) continue;
            if (_players.Values.Any(o => Dist(o.X, o.Z, c.X, c.Z) < rules.MinDistance)) continue;
            if (WatcherDistance(c.X, c.Z, SpawnSafety.PlayerKeep) < SpawnSafety.PlayerKeep) continue; // 0.42: only unwatched
            if (CampBandits(c).Count > 0) continue;
            int n = ConquestRules.CampBandits(c, rules.CampMin);
            for (int i = 0; i < n; i++)
            {
                var (ox, oz) = UnitRules.FormationOffset(i, n);
                if (SpawnEnemy(CombatRules.Bandit, c.X + ox * 2, c.Z + oz * 2, c.X, c.Z) != 0) came++;
            }
            ConquestChanged?.Invoke($"camp #{c.Id} refilled with {n} bandits");
        }
        return came;
    }

    /// <summary>A blow on a camp: health down, SiegeHitEvent to the area; at 0 the camp is destroyed. True = destroyed now.</summary>
    bool HurtCamp(BanditCamp c, float amount, int team, long byUnit)
    {
        if (c == null || c.Destroyed || !(amount > 0)) return false;
        c.Damage = Math.Min(ConquestRules.CampMax(c), c.Damage + amount);
        c.LastHitAt = Changes.Now;
        CampBlows++;
        bool destroyed = c.Damage >= ConquestRules.CampMax(c) - 1e-3f;
        Sink?.Broadcast(new SiegeHitEvent(c.Id, -1, ConquestRules.CampLeft(c), ConquestRules.CampMax(c), c.X, c.Z, destroyed));
        ConquestChanged?.Invoke(FormattableString.Invariant($"camp #{c.Id} hit by #{byUnit} of team {team} for {amount:0}, left {ConquestRules.CampLeft(c):0}"));
        if (destroyed) DestroyCamp(c, team);
        else FactionStates?.RaiseCamp(c);
        return destroyed;
    }

    /// <summary>The camp is destroyed for good: the bandits flee, the loot lies at the fire, a ruin stays.</summary>
    void DestroyCamp(BanditCamp c, int team)
    {
        c.Destroyed = true;
        c.DestroyedAt = Changes.Now;
        c.Damage = ConquestRules.CampMax(c);
        int fled = 0;
        foreach (var u in CampBandits(c))
        {
            _combat.Remove(u.Id);
            _hurt.Remove(u.Id);
            if (RemoveUnit(u.Id)) fled++;
        }
        var loot = ConquestRules.CampLoot(c.Id, Changes.Seed, c.Level);
        var pile = Piles.Drop(c.X, c.Z + 0.8, loot);
        if (pile != null) Sink?.Broadcast(new PileUpsertEvent(pile.Clone(), 0));
        FactionStates?.RaiseCamp(c);
        Sink?.Broadcast(new CampsEvent(new List<BanditCamp> { c.Clone() }));
        if (team > 0) NoticeTeam(team, ConquestRules.TextCampDestroyed);
        ConquestChanged?.Invoke(FormattableString.Invariant($"camp #{c.Id} destroyed by team {team}: {fled} bandits fled, loot {string.Join(" ", loot.Select(l => $"{l.Item}x{l.Count}"))}"));
    }

    // ---------------------------------------------------------------- settlements

    /// <summary>Why a team may not besiege this settlement (German), or null: at war (hostile) and not subjugated.</summary>
    string SettlementSiegeProblem(int team, FactionState s, SettlementSite site)
    {
        if (site == null || s == null || s.Abandoned) return ConquestRules.TextNoHouse;
        if (ConquestRules.IsSubjugated(s, team)) return ConquestRules.TextSubjugated(site.Name);
        if (FactionRules.Stance(s, team) != FactionStance.Hostile) return ConquestRules.TextNotAtWar(site.Name);
        return null;
    }

    /// <summary>A blow on a settlement building: health down, SiegeHitEvent to the area; a store spills its goods, TownRules.Beaten = surrender. True = it broke now.</summary>
    bool HurtSettlement(SettlementSite site, FactionState s, int index, float amount, int team, long byUnit)
    {
        if (site == null || s == null || !(amount > 0) || ConquestRules.Broken(s, site, index)) return false;
        float max = ConquestRules.BuildingHealth(site.Buildings[index].Kind);
        s.Damage ??= new Dictionary<int, float>();
        s.Damage[index] = Math.Min(max, ConquestRules.DamageOf(s, index) + amount);
        s.LastHitAt = Changes.Now;
        HouseBlows++;
        bool broken = ConquestRules.Broken(s, site, index);
        var b = site.Buildings[index];
        Sink?.Broadcast(new SiegeHitEvent(site.Id, index, ConquestRules.Left(s, site, index), max, b.X, b.Z, broken));
        ConquestChanged?.Invoke(FormattableString.Invariant($"settlement #{site.Id} {b.Kind} {index} hit by #{byUnit} of team {team} for {amount:0}, left {ConquestRules.Left(s, site, index):0}"));
        if (!broken)
        {
            FactionStates?.RaiseDamage(site.Id);
            return false;
        }
        SpillStore(site, s, index, team);
        if (TownRules.Beaten(site, s) && GuardsOf(site.Id) == 0) SurrenderTo(s, site, team);
        else
        {
            NoticeTeam(team, ConquestRules.TextHouseBroken(site.Name));
            PublishFaction(s);
        }
        return true;
    }

    /// <summary>
    /// The settlement surrenders to <paramref name="team"/>: "unterworfen" (no raids, trade, tribute), strength gone, the
    /// tribute at once (what does not fit into the stockpile lies at the hall). It is not removed.
    /// </summary>
    void SurrenderTo(FactionState s, SettlementSite site, int team)
    {
        s.Subjugated ??= new Dictionary<int, double>();
        s.Subjugated[team] = Changes.Now;
        s.Relations ??= new Dictionary<int, double>();
        s.Relations[team] = Math.Max(0, FactionRules.Relation(s, team));
        s.Strength = 0;
        s.Goal = "tribute";
        SendGuardsIn(site.Id);
        var tribute = ConquestRules.SurrenderTribute(s);
        foreach (var g in TownRules.TakeGoods(s, TownRules.SurrenderGoods))
        {
            int at = tribute.FindIndex(t => t.Item == g.Item);
            if (at >= 0) tribute[at] = new ItemStack(g.Item, tribute[at].Count + g.Count);
            else tribute.Add(g);
        }
        var paid = PayIntoStock(team, tribute, site);
        PublishFaction(s);
        NoticeTeam(team, ConquestRules.TextSurrender(site.Name, ConquestRules.Text(paid)));
        string teamName = Teams?.NameOf(team) ?? $"Clan {team}";
        foreach (var id in _players.Keys)
            if (TeamOf(id) != team) Sink?.Send(id, new NoticeEvent(ConquestRules.TextSurrenderOthers(site.Name, teamName), false));
        FactionChanged?.Invoke(s.Id, "surrender", $"team {team}");
        ConquestChanged?.Invoke($"settlement #{site.Id} surrendered to team {team}, tribute {string.Join(" ", paid.Select(l => $"{l.Item}x{l.Count}"))}");
    }

    /// <summary>Items into the team's stockpile (capped by room); the rest as a pile at the settlement's hall. Returns all of it.</summary>
    List<ItemStack> PayIntoStock(int team, List<ItemStack> items, SettlementSite site)
    {
        var rest = new List<ItemStack>();
        var keys = new List<string>();
        foreach (var it in items)
        {
            int n = Village == null ? 0 : StockAdd(team, it.Item, it.Count);
            if (n > 0) keys.Add(it.Item);
            if (n < it.Count) rest.Add(new ItemStack(it.Item, it.Count - n));
        }
        if (keys.Count > 0) SyncVillage(team, keys.ToArray());
        if (rest.Count > 0 && site?.Hall is { } hall)
        {
            var pile = Piles.Drop(hall.X, hall.Footprint.Z1 + 1.5, rest);
            if (pile != null) Sink?.Broadcast(new PileUpsertEvent(pile.Clone(), 0));
        }
        return items;
    }

    /// <summary>Strategy tick hook (GameAuthority.Factions.cs): a subjugated settlement pays its tribute every TributeEveryTicks ticks.</summary>
    void PayTribute(FactionState s, SettlementSite site)
    {
        if (s?.Subjugated == null || s.Subjugated.Count == 0 || s.Ticks % ConquestRules.TributeEveryTicks != 0) return;
        if (ConquestRules.TickTribute(s) is not { } t) return;
        foreach (int team in s.Subjugated.Keys.ToList())
        {
            if (NearestTownCentre(team, site.X, site.Z) == null) continue;
            PayIntoStock(team, new List<ItemStack> { t }, site);
            NoticeTeam(team, ConquestRules.TextTribute(site.Name, ConquestRules.Text(new[] { t })));
            ConquestChanged?.Invoke($"settlement #{site.Id} tribute to team {team}: {t.Item}x{t.Count}");
        }
    }

    /// <summary>FactionAction.War: the team declares war (relation feindlich; a surrender to it ends).</summary>
    void DeclareFactionWar(int netId, FactionState s, SettlementSite site)
    {
        int team = TeamOf(netId);
        bool subjugated = ConquestRules.IsSubjugated(s, team);
        if (!subjugated && FactionRules.Stance(s, team) == FactionStance.Hostile)
        {
            Sink?.Send(netId, new NoticeEvent(ConquestRules.TextAlreadyWar(site.Name), true));
            return;
        }
        if (subjugated) s.Subjugated.Remove(team);
        s.Relations ??= new Dictionary<int, double>();
        s.Relations[team] = Math.Min(FactionRules.Relation(s, team), ConquestRules.WarRelation);
        s.Contacted ??= new List<int>();
        if (!s.Contacted.Contains(team)) s.Contacted.Add(team);
        PublishFaction(s);
        NoticeTeam(team, ConquestRules.TextWarDeclared(site.Name));
        FactionChanged?.Invoke(s.Id, "war", FormattableString.Invariant($"team {team} relation {FactionRules.Relation(s, team):0.0}"));
        ConquestChanged?.Invoke($"team {team} declared war on settlement #{site.Id}");
    }

    // ---------------------------------------------------------------- orders and the attackers' steps

    /// <summary>
    /// Right click with soldiers on a camp or a settlement building (TroopsWalkInstead). Returns the soldiers that took
    /// the order; the others walk there. Refusals come as notices (camp destroyed, not at war, no ram).
    /// </summary>
    List<Unit> OrderConquest(List<Unit> troops, long target, int netId)
    {
        var took = new List<Unit>();
        if (troops.Count == 0) return took;
        int team = troops[0].Team;
        if (ConquestRules.IsCampTarget(target, out int campId))
        {
            var c = FactionStates?.Camp(campId);
            if (c == null || c.Destroyed)
            {
                if (netId != 0) MilitaryRefuse(netId, ConquestRules.TextCampGone, $"siege on camp #{campId}");
                return took;
            }
            took.AddRange(troops);
        }
        else if (ConquestRules.IsHouseTarget(target, out int siteId, out int index))
        {
            var site = Settlements?.Get(siteId);
            var s = FactionStates?.Get(siteId);
            var rams = troops.Where(u => MilitaryRules.Get(u.Kind)?.Siege == true).ToList();
            string problem = SettlementSiegeProblem(team, s, site);
            if (problem == null && rams.Count == 0) problem = ConquestRules.TextRamOnly;
            if (problem == null && (index < 0 || index >= site.Buildings.Count || !ConquestRules.IsStanding(site, s, index) || ConquestRules.Broken(s, site, index)))
            {
                var b = index >= 0 && index < site.Buildings.Count ? site.Buildings[index] : null;
                index = ConquestRules.NearestStanding(site, s, b?.X ?? site.X, b?.Z ?? site.Z);
                if (index < 0) problem = ConquestRules.TextNoHouse;
            }
            if (problem != null)
            {
                if (netId != 0) MilitaryRefuse(netId, problem, $"siege on settlement #{siteId} building {index}");
                return took;
            }
            target = ConquestRules.HouseTarget(siteId, index);
            took.AddRange(rams);
        }
        else return took;
        foreach (var u in took)
        {
            Reset(u, UnitOrder.Build);
            u.Target = target;
            u.Activity = UnitActivity.Walk;
            TroopOf(u).Target = 0;
        }
        MilitaryChanged?.Invoke($"#{netId} team {team} siege {took.Count} soldiers on {(ConquestRules.IsCampTarget(target, out int cid) ? $"camp #{cid}" : $"settlement target {target}")}");
        return took;
    }

    /// <summary>Where a siege target lies (camp square or settlement building), or false when it is gone or not allowed any more.</summary>
    bool ConquestSpot(int team, long target, out Footprint f, out bool ended)
    {
        f = default;
        ended = false;
        if (ConquestRules.IsCampTarget(target, out int campId))
        {
            var c = FactionStates?.Camp(campId);
            if (c == null || c.Destroyed) return false;
            f = ConquestRules.CampFootprint(c);
            return true;
        }
        if (ConquestRules.IsHouseTarget(target, out int siteId, out int index))
        {
            var site = Settlements?.Get(siteId);
            var s = FactionStates?.Get(siteId);
            if (SettlementSiegeProblem(team, s, site) != null || index < 0 || index >= site.Buildings.Count) return false;
            if (ConquestRules.Broken(s, site, index))
            {
                ended = true; // the next building of the settlement
                return false;
            }
            f = site.Buildings[index].Footprint;
            return true;
        }
        return false;
    }

    /// <summary>
    /// One step of a ram or soldier besieging a camp or settlement building (true = handled). Soldiers first fight
    /// bandits that come close; in reach the attacker beats the target every AttackSeconds. Far from every player it
    /// only walks.
    /// </summary>
    bool ConquestStep(Unit u, UnitBrain b, TroopState s, TroopDef def, double dt)
    {
        if (!ConquestSpot(u.Team, u.Target, out var f, out bool ended))
        {
            if (ended && ConquestRules.IsHouseTarget(u.Target, out int siteId, out _) && Settlements?.Get(siteId) is { } site
                && FactionStates?.Get(siteId) is { } st && ConquestRules.NearestStanding(site, st, u.X, u.Z) is var next and >= 0)
                Mark(u, () => u.Target = ConquestRules.HouseTarget(siteId, next));
            else
            {
                NewAttackOrder(u);
                (u.GoalX, u.GoalZ) = (u.X, u.Z);
                AttackEnded(u); // clears the defenders around the ruins
            }
            return true;
        }
        if (!def.Siege && !_unitCoarseMode && EngageNearby(u, b, s, def, TroopStance.Defend, false, f.CenterX, f.CenterZ, dt)) return true;
        double reach = def.Siege || !def.Ranged ? def.Reach + CombatRules.RadiusOf(u) + 0.3 : def.Range * ConquestRules.ArcherCampRange;
        if (!_unitCoarseMode && f.DistanceTo(u.X, u.Z) <= reach)
        {
            StopWalking(b);
            if (u.Activity != UnitActivity.Work) _unitsDirty.Add(u.Id);
            u.Activity = UnitActivity.Work;
            Face(u, Math.Clamp(u.X, f.X0, f.X1) - u.X, Math.Clamp(u.Z, f.Z0, f.Z1) - u.Z);
            if (s.Cooldown <= 0)
            {
                s.Cooldown = def.AttackSeconds;
                float dmg = (def.Siege ? def.BuildingDamage : def.Damage * ConquestRules.TroopCampFactor)
                            * (float)ModifierFactor(u.Team, MilitaryRules.KeyDamage) * (_troopHungry.GetValueOrDefault(u.Team) ? MilitaryRules.HungryDamage : 1f);
                if (!def.Siege) SendStrike(u, UnitStrikeRules.TroopWindup(def)); // the swing (the blow lands at once on the palisade)
                else RamBlows++;
                if (ConquestRules.IsCampTarget(u.Target, out int campId)) HurtCamp(FactionStates?.Camp(campId), dmg, u.Team, u.Id);
                else if (ConquestRules.IsHouseTarget(u.Target, out int siteId, out int index))
                    HurtSettlement(Settlements?.Get(siteId), FactionStates?.Get(siteId), index, dmg, u.Team, u.Id);
            }
            return true;
        }
        if (u.Activity == UnitActivity.Work) _unitsDirty.Add(u.Id);
        var (sx, sz) = StandAt(u, f);
        if (Walk(u, b, sx, sz, 0.3, dt) == WalkResult.Failed) TroopIdle(u);
        return true;
    }

    /// <summary>A soldier's swing for the players near (UnitStrikeEvent; the soldier models play it).</summary>
    void SendStrike(Unit u, float windup)
    {
        if (Sink == null) return;
        var e = new UnitStrikeEvent(u.Id, windup);
        double r2 = CombatRules.HitEventRadius * CombatRules.HitEventRadius;
        foreach (var (netId, p) in _players)
        {
            double dx = p.X - u.X, dz = p.Z - u.Z;
            if (dx * dx + dz * dz <= r2) Sink.Send(netId, e);
        }
    }

    // ---------------------------------------------------------------- tick: mending

    void TickConquest(double dt)
    {
        TickTowns(dt);
        _mendClock += dt;
        if (_mendClock < ConquestRules.MendSeconds) return;
        _mendClock = 0;
        double now = Changes.Now;
        foreach (var c in CampList)
        {
            if (c.Destroyed || c.Damage <= 0 || now - c.LastHitAt < ConquestRules.MendDelay) continue;
            c.Damage = Math.Max(0f, c.Damage - ConquestRules.CampMax(c) * ConquestRules.MendShare);
            FactionStates.RaiseCamp(c);
            Sink?.Broadcast(new CampsEvent(new List<BanditCamp> { c.Clone() }));
        }
        if (Settlements == null || FactionStates == null) return;
        foreach (var s in FactionStates.All.ToList())
        {
            if (s.Damage == null || s.Damage.Count == 0 || now - s.LastHitAt < ConquestRules.MendDelay) continue;
            var site = Settlements.Get(s.Id);
            if (site == null) continue;
            foreach (int i in s.Damage.Keys.ToList())
            {
                float max = i >= 0 && i < site.Buildings.Count ? ConquestRules.BuildingHealth(site.Buildings[i].Kind) : 0f;
                if (s.Damage[i] >= max - 0.01f) continue; // broken: rebuilt by the strategy tick (TownRules.Next)
                float d = s.Damage[i] - max * ConquestRules.MendShare;
                if (d <= 0.01f) s.Damage.Remove(i);
                else s.Damage[i] = d;
            }
            PublishFaction(s);
        }
    }

    // ---------------------------------------------------------------- interest: regions coming in

    /// <summary>A region came into a guest's interest area: its camps and settlements fresh (health between blows).</summary>
    void SendConquestArea(int netId, List<RegionKey> enter)
    {
        if (enter == null || enter.Count == 0 || Sink == null) return;
        var set = new HashSet<RegionKey>(enter);
        var camps = CampList.Where(c => set.Contains(NetInterest.RegionOf(c.X, c.Z))).Select(c => c.Clone()).ToList();
        if (camps.Count > 0) Sink.Send(netId, new CampsEvent(camps));
        if (Settlements == null || FactionStates == null) return;
        foreach (var site in Settlements.Sites)
            if (set.Contains(NetInterest.RegionOf(site.X, site.Z)) && FactionStates.Get(site.Id) is { Damage.Count: > 0 } s)
                Sink.Send(netId, new FactionStateEvent(s.Clone()));
    }

    // ---------------------------------------------------------------- debug (tests, tours)

    bool HandleConquest(int netId, Player p, GameCommand command)
    {
        if (command is not DebugConquestCommand d) return false;
        if (!AllowDebugCommands) return true;
        int team = TeamOf(netId);
        switch (d.Op)
        {
            case "camp":
            {
                if (!double.IsFinite(d.X) || !double.IsFinite(d.Z)) return true;
                var (x, z) = FreeSpot(d.X, d.Z);
                var c = RegisterCamp(x, z);
                int n = Math.Clamp((int)d.Value, 0, 8);
                for (int i = 0; i < n; i++)
                {
                    var (ox, oz) = UnitRules.FormationOffset(i, n);
                    SpawnEnemy(CombatRules.Bandit, x + ox * 2, z + oz * 2, x, z);
                }
                if (c != null) ConquestChanged?.Invoke($"debug camp #{c.Id} with {n} bandits");
                break;
            }
            case "camp-damage":
            {
                var c = FactionStates?.Camp(d.Id);
                if (c != null && double.IsFinite(d.Value)) HurtCamp(c, (float)Math.Max(0, d.Value), team, 0);
                break;
            }
            case "camp-grow":
                if (FactionStates?.Camp(d.Id) is { Destroyed: false } grow) GrowCamp(grow);
                break;
            case "clear-camps":
            {
                if (FactionStates == null) return true;
                foreach (var c in CampList.ToList())
                    foreach (var u in CampBandits(c))
                    {
                        _combat.Remove(u.Id);
                        _hurt.Remove(u.Id);
                        RemoveUnit(u.Id);
                    }
                FactionStates.ReplaceCamps(null);
                Sink?.Broadcast(new CampsEvent(new List<BanditCamp>(), Replace: true));
                ConquestChanged?.Invoke("debug camps cleared");
                break;
            }
            case "weaken":
            {
                var site = Settlements?.Get(d.Id);
                var s = FactionStates?.Get(d.Id);
                if (site == null || s == null || !double.IsFinite(d.Value)) return true;
                int keep = ConquestRules.NearestStanding(site, s, d.X, d.Z);
                s.Strength = 0; // and no guards
                SendGuardsIn(site.Id);
                s.Damage ??= new Dictionary<int, float>();
                foreach (int i in ConquestRules.StandingIndexes(site, s))
                {
                    float max = ConquestRules.BuildingHealth(site.Buildings[i].Kind);
                    s.Damage[i] = i == keep ? Math.Clamp(max - (float)d.Value, 0f, max - 1f) : max;
                }
                s.LastHitAt = Changes.Now;
                PublishFaction(s);
                ConquestChanged?.Invoke($"debug settlement #{site.Id} weakened, building {keep} left");
                break;
            }
            case "reset":
            {
                var s = FactionStates?.Get(d.Id);
                if (s == null) return true;
                s.Damage = null;
                s.Subjugated?.Remove(team);
                if (s.Subjugated is { Count: 0 }) s.Subjugated = null;
                s.LastHitAt = -1e9;
                if (s.Goal == "tribute") s.Goal = "grow";
                PublishFaction(s);
                ConquestChanged?.Invoke($"debug settlement #{s.Id} reset for team {team}");
                break;
            }
        }
        return true;
    }
}
