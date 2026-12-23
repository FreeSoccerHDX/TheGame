using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.37 portals (rules and numbers in src/Game/Portals.cs).
// - PortalCommand "travel": the sender's hero stands at an own/clan portal and goes to another one (within the team's
//   range, or the bound Heimportal at any distance); the fee comes from the store of the source portal's team. The hero
//   is moved like a cave jump (PortalTravelEvent to everybody, PlayerRespawned for the server's move check and interest).
// - PortalCommand "bind": Building.PortalHome of the portal (saved and synced with the building).
// - Placement: PlaceBuildingCommand of a portal near an NPC settlement, a living bandit camp or a building of a clan at
//   war with the builder is refused (PortalNearProblem, also used by the build preview).
// - Units: a manual order (UnitOrderCommand Build on a portal, i.e. right click with workers/soldiers selected) walks them
//   to it; at the portal each pays its share and steps through to the Heimportal (TickPortals). Without a Heimportal the
//   order is refused. 0.38: the trip is Unit.PortalTrip (saved and synced; the walker list is rebuilt from it after
//   loading, RestorePortalWalkers); nothing is paid before the unit steps in. A walk that ends at the portal waits there
//   for the step-in (PortalWalkEnded, also in the coarse far simulation); a blocked way, a source portal that is gone,
//   a site or below 20 %, or a Heimportal that is gone/unbound/wrecked stops the walkers at once with one notice per team;
//   a missing fee stops the unit at the portal. An order on an own portal site or a wrecked own portal is a normal build
//   or repair order; on a portal of another team it is no portal order (rams attack it).
// - Bandits near a portal attack it (PortalSiegeStep from EnemyStep, after their fights with units and heroes). 0.38:
//   also raiders of an NPC faction hostile to the portal's team (during and after their raid, when the raid's own
//   targets leave them free) and wild animals (wolves) within PortalRules.AnimalAttackRadius; never a faction that is
//   not hostile. Always within the attacker's leash (no magnet).
// 0.40: a hero's "travel" starts a journey with a warm-up instead of moving him at once; he can also just walk into the
// gate (GameAuthority.PortalGate.cs). Units step through as before.
public sealed partial class GameAuthority
{
    sealed class PortalWalker
    {
        public long Portal;
        public double GoalX, GoalZ;
        /// <summary>0.38: the walk ended (arrived, or no way): the next portal tick decides.</summary>
        public bool Ended;
    }

    readonly Dictionary<long, PortalWalker> _portalWalkers = new();
    readonly Dictionary<long, (long Target, double NextPick)> _portalSiege = new();
    readonly List<Building> _portals = new();
    readonly List<long> _portalDone = new();
    double _portalClock, _portalScan = double.NegativeInfinity, _portalTick;
    bool _portalWalkersRestored;
    readonly Dictionary<(int Team, string Text), int> _portalNotices = new();
    int _portalSlot;

    /// <summary>0.37: someone went through a portal: hero net id (0 = a unit), unit id, from, to (tests, logs).</summary>
    public event Action<int, long, long, long> PortalUsed;
    /// <summary>0.37: a portal command or placement was refused: net id, German reason (tests, logs).</summary>
    public event Action<int, string> PortalRefused;
    /// <summary>0.37: units walking to a portal (tests).</summary>
    public int PortalWalkers => _portalWalkers.Count;

    /// <summary>0.37: the team's portal range in metres (0.42: of a portal on level 1).</summary>
    public double PortalRange(int team) => PortalRules.Range(Modifier(team, PortalRules.KeyRange));

    /// <summary>0.42: the range of this portal: its team's research and its level.</summary>
    public double PortalRange(Building portal) => PortalRules.Range(Modifier(VillageRules.TeamOf(portal), PortalRules.KeyRange), portal);

    /// <summary>0.37: the fee of one trip for the team (hero or one unit).</summary>
    public List<BuildCost> PortalFee(int team, bool unit = false) => PortalRules.Fee(Modifier(team, PortalRules.KeyFee), unit);

    bool HandlePortals(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case PortalCommand c:
                if (c.Op == "travel") PortalTravel(netId, p, c);
                else if (c.Op == "bind") PortalBind(netId, c);
                else if (c.Op == "name") PortalRename(netId, c); // 0.42 (GameAuthority.Portals42.cs)
                else if (AllowDebugCommands) PortalDebug(netId, c);
                return true;
            case PlaceBuildingCommand b when b.Def == PortalRules.Portal && BuildingDatabase.Get(b.Def) is { } def
                                             && PortalNearProblem(TeamOf(netId), Footprint.Of(def, b.X, b.Z, b.Rotation)) is { } why:
                PortalRefuse(netId, why);
                return true;
            default:
                return false;
        }
    }

    void PortalRefuse(int netId, string why)
    {
        if (netId != 0) Sink?.Send(netId, new NoticeEvent(why, true));
        PortalRefused?.Invoke(netId, why);
    }

    /// <summary>
    /// 0.37: why a portal of <paramref name="team"/> may not stand on this footprint (null = it may): an NPC settlement,
    /// a living bandit camp or a building of a clan at war with the team within PortalRules.EnemyRadius.
    /// </summary>
    public string PortalNearProblem(int team, Footprint f) =>
        PortalRules.NearProblem(f, team, Settlements?.Sites, id => FactionStates?.Get(id) is { Abandoned: true }, LivingCamps(),
            Buildings?.Near(f.CenterX, f.CenterZ, PortalRules.EnemyRadius + 4), (a, b) => StanceOf(a, b) == DiplomacyStance.War,
            t => Teams?.NameOf(t));

    bool MayUsePortalTeam(int netId, int team) => CanControl(netId, team);

    void PortalTravel(int netId, Player p, PortalCommand c)
    {
        var from = Buildings?.Get(c.BuildingId);
        var to = Buildings?.Get(c.Target);
        if (!PortalRules.IsPortal(from)) { PortalRefuse(netId, PortalRules.TextGone); return; }
        if (HeroIsDown(netId)) return;
        if (!MayUsePortalTeam(netId, VillageRules.TeamOf(from))) { PortalRefuse(netId, PortalRules.TextNotOwn); return; }
        if (!PortalRules.Ready(from)) { PortalRefuse(netId, DefenseRules.Wrecked(from) ? string.Format(DefenseRules.TextWreckedRefused, "Das Portal") : PortalRules.TextNotReady); return; }
        if (from.GetFootprint().DistanceTo(p.X, p.Z) > PortalRules.UseReach + ReachSlack) { PortalRefuse(netId, PortalRules.TextWalkCloser); return; }
        if (p.Swimming) { PortalRefuse(netId, TextInWater); return; }
        if (JourneyProblem(netId, p, from, to) is { } problem) { PortalRefuse(netId, problem); return; }
        StartJourney(netId, from, to); // 0.40: the warm-up first, the fee at the departure (GameAuthority.PortalGate.cs)
    }

    /// <summary>Takes the fee from the team's store if all of it is there (true), else nothing (missing = what lacks).</summary>
    bool PayPortalFee(int team, List<BuildCost> fee, out string missing, int netId = 0, Player p = null)
    {
        missing = "";
        if (Village == null) return true;
        missing = PayRules.MissingList(fee, PayFrom(team, p)); // 0.39: a hero's trip may use his backpack too
        return TryPay(netId, p, team, fee, out _, out _);
    }

    void PortalBind(int netId, PortalCommand c)
    {
        var from = Buildings?.Get(c.BuildingId);
        if (!PortalRules.IsPortal(from)) { PortalRefuse(netId, PortalRules.TextGone); return; }
        if (netId != 0 && !MayUsePortalTeam(netId, VillageRules.TeamOf(from))) { PortalRefuse(netId, PortalRules.TextNotOwn); return; }
        if (c.Target != 0)
        {
            var to = Buildings.Get(c.Target);
            string problem = PortalRules.TargetProblem(from, to, double.MaxValue, t => netId == 0 || MayUsePortalTeam(netId, t));
            if (problem != null && PortalRules.IsPortal(to) && to.Id != from.Id && !PortalRules.Ready(to) && (netId == 0 || MayUsePortalTeam(netId, VillageRules.TeamOf(to)))) problem = null; // a site (0.38: or a wrecked portal) may be bound already
            if (problem != null) { PortalRefuse(netId, problem); return; }
        }
        if (from.PortalHome == c.Target) return;
        from.PortalHome = c.Target;
        BroadcastBuilding(from, netId);
    }

    /// <summary>
    /// 0.37: a manual order of units onto building <paramref name="target"/>: if it is a portal of their team they walk
    /// to it and step through to its Heimportal (the count of units sent; 0 = refused); null = no portal.
    /// </summary>
    int? PortalOrder(int netId, List<Unit> units, long target)
    {
        var portal = Buildings?.Get(target);
        if (!PortalRules.IsPortal(portal) || units.Count == 0) return null;
        int team = VillageRules.TeamOf(portal);
        if (netId != 0 && !CanControl(netId, team)) return null; // 0.38: another team's portal is a building like any other (rams attack it)
        if (portal.Construction != null || DefenseRules.Wrecked(portal)) return null; // 0.38: an own site is built, a wrecked portal repaired
        if (units.Any(u => u.Team != team)) { PortalRefuse(netId, PortalRules.TextNotOwn); return 0; }
        string why = PortalRules.HomeProblem(portal, Buildings.Get, t => t == team);
        if (why != null) { PortalRefuse(netId, why); return 0; }
        if (!_portalWalkersRestored) RestorePortalWalkers();
        var f = portal.GetFootprint();
        var (fx, fz) = MineRules.Front(DoorOf(portal)?.Rotation ?? portal.Rotation); // 0.39: in at the front side
        int sent = 0;
        for (int i = 0; i < units.Count; i++)
        {
            var u = units[i];
            var (ox, oz) = UnitRules.FormationOffset(i, units.Count);
            double far = (fx != 0 ? f.W : f.D) * 0.5 + 1.2 + Math.Abs(oz) * 0.6, aside = ox * 0.6;
            double gx = f.CenterX + fx * far - fz * aside, gz = f.CenterZ + fz * far + fx * aside;
            if (u.Activity == UnitActivity.Inside) continue;
            Reset(u, UnitOrder.Move);
            u.GoalX = gx;
            u.GoalZ = gz;
            u.PortalTrip = portal.Id; // 0.38: saved and synced
            _portalWalkers[u.Id] = new PortalWalker { Portal = portal.Id, GoalX = gx, GoalZ = gz };
            sent++;
        }
        if (netId != 0) Sink?.Send(netId, new NoticeEvent($"Zum Portal: {sent} → Heimportal ({PortalRules.FeeText(PortalFee(team, unit: true))} je Einheit)", false));
        return sent;
    }

    void TickPortals(double dt)
    {
        _portalClock += dt;
        if (Buildings == null) return;
        if (_portalClock >= _portalScan + 1.0 || _portalClock < _portalScan)
        {
            _portalScan = _portalClock;
            _portals.Clear();
            foreach (var b in Buildings.All)
                if (PortalRules.IsPortal(b) && b.Construction == null) _portals.Add(b);
            if (_portalSiege.Count > 0 && _portals.Count == 0) _portalSiege.Clear();
            foreach (var id in _portalSiege.Keys.Where(id => Units.Get(id) == null).ToList()) _portalSiege.Remove(id);
        }
        TickPortalGates(dt); // 0.40: heroes step into gates, journeys (GameAuthority.PortalGate.cs)
        if (!_portalWalkersRestored) RestorePortalWalkers();
        _portalTick += dt;
        if (_portalTick < 0.2 || _portalWalkers.Count == 0) return;
        _portalTick = 0;
        _portalDone.Clear();
        _portalNotices.Clear();
        _portalSlot = 0;
        foreach (var (id, w) in _portalWalkers)
        {
            var u = Units.Get(id);
            if (u == null)
            {
                _portalDone.Add(id);
                continue;
            }
            if (u.PortalTrip != w.Portal || u.Order != UnitOrder.Move || Math.Abs(u.GoalX - w.GoalX) > 0.01 || Math.Abs(u.GoalZ - w.GoalZ) > 0.01)
            {
                _portalDone.Add(id); // the player (or a rule: flight, sleep) gave another order
                EndPortalTrip(u);
                continue;
            }
            var portal = Buildings.Get(w.Portal);
            int team = VillageRules.TeamOf(portal ?? new Building { Team = u.Team });
            string why = PortalRules.UnitTripProblem(portal, Buildings.Get, t => t == team);
            if (why != null)
            {
                _portalDone.Add(id); // 0.38: the portal or its Heimportal broke while they walked: they stop now, not at the portal
                StopPortalTrip(u, why);
                continue;
            }
            var pf = portal.GetFootprint();
            bool there = (pf.DistanceTo(u.X, u.Z) <= PortalRules.UnitStepIn && (w.Ended || EntranceRules.InFront(pf, DoorOf(portal)?.Rotation ?? portal.Rotation, u.X, u.Z, PortalRules.UnitStepIn))) // 0.39: not from behind in passing
                         || (w.Ended && Dist(u.X, u.Z, w.GoalX, w.GoalZ) <= 1.0); // 0.38: big groups stand a bit farther out
            if (!there)
            {
                if (!w.Ended) continue;
                _portalDone.Add(id); // the walk ended elsewhere: no way to the portal
                StopPortalTrip(u, PortalRules.TextNoWay);
                continue;
            }
            _portalDone.Add(id);
            UnitThroughPortal(u, portal);
        }
        // 0.40: the store cannot pay at a portal: the others of the group near it stop too, with the same single notice.
        foreach (var (id, w) in _portalWalkers)
        {
            if (_portalPoor.Count == 0 || _portalDone.Contains(id) || !_portalPoor.TryGetValue(w.Portal, out string poor)) continue;
            if (Units.Get(id) is not { } u || Buildings.Get(w.Portal) is not { } at || at.GetFootprint().DistanceTo(u.X, u.Z) > 5) continue;
            _portalDone.Add(id);
            StopPortalTrip(u, poor);
        }
        _portalPoor.Clear();
        foreach (var id in _portalDone) _portalWalkers.Remove(id);
        foreach (var ((team, text), n) in _portalNotices) TeamNotice(team, n > 1 ? $"{text} ({n} Einheiten)" : text);
        if (_portalDone.Count > 0) FlushUnits();
    }

    /// <summary>
    /// 0.38: rebuilds the walker list from Unit.PortalTrip (after loading a save, or a fresh authority); trips whose unit
    /// no longer walks or whose portal is gone are cleared.
    /// </summary>
    void RestorePortalWalkers()
    {
        if (Units == null || Buildings == null) return;
        _portalWalkersRestored = true;
        int n = 0;
        foreach (var u in Units.All)
        {
            if (u.PortalTrip == 0 || _portalWalkers.ContainsKey(u.Id)) continue;
            if (u.Order != UnitOrder.Move || !PortalRules.IsPortal(Buildings.Get(u.PortalTrip)))
            {
                EndPortalTrip(u);
                continue;
            }
            _portalWalkers[u.Id] = new PortalWalker { Portal = u.PortalTrip, GoalX = u.GoalX, GoalZ = u.GoalZ };
            n++;
        }
        if (n > 0) PortalTripsRestored?.Invoke(n);
    }

    /// <summary>0.38: walker trips taken over from a loaded save (count; tests, logs).</summary>
    public event Action<int> PortalTripsRestored;

    /// <summary>
    /// 0.38: the Move step of a unit ended (arrived, or the way failed). A unit on a portal trip waits there for the next
    /// portal tick (true: do not idle it); everything else idles as before (false).
    /// </summary>
    bool PortalWalkEnded(Unit u)
    {
        if (u.PortalTrip == 0) return BoatWalkEnded(u); // 0.40: on the way to a ship (GameAuthority.Ships.cs)
        if (!_portalWalkersRestored) RestorePortalWalkers();
        if (!_portalWalkers.TryGetValue(u.Id, out var w) || w.Portal != u.PortalTrip)
        {
            EndPortalTrip(u);
            return false;
        }
        w.Ended = true;
        u.Activity = UnitActivity.Idle;
        return true;
    }

    void EndPortalTrip(Unit u)
    {
        if (u == null || u.PortalTrip == 0) return;
        u.PortalTrip = 0;
        _unitsDirty.Add(u.Id);
    }

    /// <summary>0.38: the trip ends where the unit is (idle; a soldier guards there); one notice per team and reason this tick.</summary>
    void StopPortalTrip(Unit u, string why)
    {
        EndPortalTrip(u);
        if (MilitaryRules.IsSoldier(u)) TroopIdle(u);
        else SetIdle(u);
        var key = (u.Team, why);
        _portalNotices[key] = _portalNotices.TryGetValue(key, out int n) ? n + 1 : 1;
    }

    void UnitThroughPortal(Unit u, Building portal)
    {
        int team = VillageRules.TeamOf(portal);
        var home = Buildings.Get(portal.PortalHome);
        if (!PayPortalFee(team, PortalFee(team, unit: true), out string missing))
        {
            StopPortalTrip(u, _portalPoor[portal.Id] = string.Format(PortalRules.TextMissing, missing));
            return;
        }
        var (x, z, _) = PortalArrivalSpot(home, _portalSlot++); // 0.40: in front of the gate, free and reachable (GameAuthority.PortalGate.cs)
        Reset(u, UnitOrder.Move);
        u.PortalTrip = 0;
        u.X = x;
        u.Z = z;
        u.GoalX = x;
        u.GoalZ = z;
        Units.Touch(u);
        if (MilitaryRules.IsSoldier(u)) TroopIdle(u);
        _unitsDirty.Add(u.Id);
        Sink?.Broadcast(new PortalTravelEvent(0, u.Id, portal.Id, home.Id, x, z));
        PortalUsed?.Invoke(0, u.Id, portal.Id, home.Id);
    }

    /// <summary>0.40: portals whose store could not pay a unit in this tick, with the notice.</summary>
    readonly Dictionary<long, string> _portalPoor = new();

    void TeamNotice(int team, string text)
    {
        foreach (var id in _players.Keys)
            if (TeamOf(id) == team) Sink?.Send(id, new NoticeEvent(text, true));
    }

    /// <summary>
    /// 0.37: a bandit with nobody to fight attacks a portal within PortalRules.AttackRadius (and within its leash of home).
    /// 0.38: also raiders of an NPC faction hostile to the portal's team (only such portals; during a raid when its own
    /// targets leave the raider free) and wild animals (wolves; aggressive enemy modes, PortalRules.AnimalAttackRadius).
    /// True = this step is handled.
    /// </summary>
    bool PortalSiegeStep(Unit u, UnitBrain b, CombatState c, EnemyKindDef kind, double hx, double hz, double leash, double dt)
    {
        if (_portals.Count == 0 || kind.Siege) return false;
        bool bandit = CombatRules.IsBanditKind(u.Kind);
        FactionState faction = null;
        if (bandit) faction = RaidFaction(u);
        if (!bandit && (!CombatRules.Aggressive(EnemyMode) || InCaveSpace(u.X, u.Z))) return false; // 0.38: animals; Friedlich wolves never
        double radius = bandit ? PortalRules.AttackRadius : PortalRules.AnimalAttackRadius;
        _portalSiege.TryGetValue(u.Id, out var s);
        var target = s.Target != 0 ? Buildings.Get(s.Target) : null;
        if (_portalClock >= s.NextPick || _portalClock < s.NextPick - 10 || (target != null && !PortalRules.IsPortal(target))
            || (target != null && faction != null && !FactionHostileTo(faction, VillageRules.TeamOf(target))))
        {
            target = null;
            double best = radius;
            foreach (var pb in _portals)
            {
                if (Buildings.Get(pb.Id) != pb) continue;
                if (faction != null && !FactionHostileTo(faction, VillageRules.TeamOf(pb))) continue; // 0.38: never a friendly or neutral faction
                var pf = pb.GetFootprint();
                double d = pf.DistanceTo(u.X, u.Z);
                if (d >= best || !CombatRules.WithinLeash(hx, hz, pf.CenterX, pf.CenterZ, leash)) continue;
                best = d;
                target = pb;
            }
            s = (target?.Id ?? 0, _portalClock + 2);
            _portalSiege[u.Id] = s;
        }
        if (target == null) return false;
        var def = BuildingDatabase.Get(target.Def);
        var f = target.GetFootprint(def);
        double reach = kind.Reach + kind.Radius + 0.3;
        c.Running = true;
        if (f.DistanceTo(u.X, u.Z) <= reach)
        {
            StopWalking(b);
            u.Activity = UnitActivity.Work;
            double tx = Math.Clamp(u.X, f.X0, f.X1), tz = Math.Clamp(u.Z, f.Z0, f.Z1);
            Face(u, tx - u.X, tz - u.Z);
            if (c.Cooldown <= 0 && c.StrikeLeft < 0)
            {
                c.Cooldown = kind.AttackSeconds;
                StartStrike(u, c, kind, 0, 0, target.Id);
            }
            return true;
        }
        var (sx, sz) = StandAt(u, f);
        if (Walk(u, b, sx, sz, 0.2, dt) == WalkResult.Failed) _portalSiege[u.Id] = (0, _portalClock + 8);
        return true;
    }

    static bool FactionHostileTo(FactionState f, int team) => FactionRules.Stance(f, team) == FactionStance.Hostile;

    // ---------------------------------------------------------------- tests

    void PortalDebug(int netId, PortalCommand c)
    {
        if (c.Op == "debug-finish" && Buildings?.Get(c.BuildingId) is { Construction: not null } site && PortalRules.IsPortal(site))
            AddBuildWork(site.Id, 1e6);
        else if (c.Op == "debug-place" && BuildingDatabase.Get(PortalRules.Portal) is { } def)
        {
            int team = TeamOf(netId);
            string problem = PlacementProblem(def, c.X, c.Z, 0, GroundAt, Nodes, Changes, Buildings) ?? PortalNearProblem(team, Footprint.Of(def, c.X, c.Z, 0));
            if (problem != null) { PortalRefuse(netId, problem); return; }
            var b = Buildings.Add(new Building { Def = def.Id, X = c.X, Z = c.Z, Team = team, Owner = _buildOwnerIds.TryGetValue(netId, out var pid) ? pid : $"net:{netId}" });
            Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), netId));
        }
        else if (c.Op == "debug-raider" && Buildings?.Get(c.BuildingId) is { } pb && FactionStates?.Get((int)c.Target) is { } fs)
        {
            // 0.38 tests: a raider of faction Target (a bandit whose raid has not started) 5 m east of portal BuildingId.
            var f = pb.GetFootprint();
            double x = f.X1 + 5, z = f.CenterZ;
            long id = SpawnEnemy(CombatRules.Bandit, x, z, x, z);
            if (id != 0)
            {
                var r = RaidOf(VillageRules.TeamOf(pb));
                (r.Source, r.SourceId, r.StartedAt, r.Plan) = ("faction", fs.Id, Math.Max(1e-3, Changes.Now), new RaidPlan { Bandits = 1 });
                r.Units.Add(id);
                _raidOf[id] = r;
            }
        }
        else if (c.Op == "debug-reload" && Units != null)
        {
            // 0.38 tests: the units go through a save and a load (units.json written and read back), and the authority
            // forgets every walker, path and brain of them, like a fresh authority after loading the world.
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "msb_portal_reload_" + Guid.NewGuid().ToString("N"));
            try
            {
                System.IO.Directory.CreateDirectory(dir);
                Units.Save(dir);
                var back = new UnitStore();
                back.Load(dir);
                foreach (var u in Units.All)
                    if (back.Get(u.Id) is { } l && (u.Kind == UnitRules.Worker || MilitaryRules.IsSoldier(u)))
                    {
                        (u.Order, u.GoalX, u.GoalZ, u.PortalTrip) = (l.Order, l.GoalX, l.GoalZ, l.PortalTrip);
                        if (_brains.TryGetValue(u.Id, out var br))
                        {
                            br.HasGoal = false;
                            br.Path = null;
                        }
                    }
                _portalWalkers.Clear();
                _portalWalkersRestored = false;
            }
            finally
            {
                try { System.IO.Directory.Delete(dir, true); } catch (System.IO.IOException) { }
            }
        }
    }
}
