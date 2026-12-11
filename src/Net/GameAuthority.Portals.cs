using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.37 portals (rules and numbers in src/Game/Portals.cs).
// - PortalCommand "travel": the sender's hero stands at an own/clan portal and goes to another one (within the team's
//   range, or the bound Heimportal at any distance); the fee comes from the store of the source portal's team. The hero
//   is moved like a cave jump (PortalTravelEvent to everybody, PlayerRespawned for the server's move check and interest).
// - PortalCommand "bind": Building.PortalHome of the portal (saved and synced with the building).
// - Placement: PlaceBuildingCommand of a portal near an NPC settlement, a living bandit camp or a building of a clan at
//   war with the builder is refused (PortalNearProblem, also used by the build preview).
// - Units: a manual order (UnitOrderCommand Build on a portal, i.e. right click with workers/soldiers selected) walks them
//   to it; at the portal each pays its share and steps through to the Heimportal (TickPortals). Without a Heimportal the
//   order is refused. The list of walking units is not saved (after loading they just stand at the portal).
// - Bandits near a portal attack it (PortalSiegeStep from EnemyStep, after their fights with units and heroes).
public sealed partial class GameAuthority
{
    sealed class PortalWalker
    {
        public long Portal;
        public double GoalX, GoalZ;
    }

    readonly Dictionary<long, PortalWalker> _portalWalkers = new();
    readonly Dictionary<long, (long Target, double NextPick)> _portalSiege = new();
    readonly List<Building> _portals = new();
    readonly List<long> _portalDone = new();
    double _portalClock, _portalScan = double.NegativeInfinity, _portalTick;

    /// <summary>0.37: someone went through a portal: hero net id (0 = a unit), unit id, from, to (tests, logs).</summary>
    public event Action<int, long, long, long> PortalUsed;
    /// <summary>0.37: a portal command or placement was refused: net id, German reason (tests, logs).</summary>
    public event Action<int, string> PortalRefused;
    /// <summary>0.37: units walking to a portal (tests).</summary>
    public int PortalWalkers => _portalWalkers.Count;

    /// <summary>0.37: the team's portal range in metres.</summary>
    public double PortalRange(int team) => PortalRules.Range(Modifier(team, PortalRules.KeyRange));

    /// <summary>0.37: the fee of one trip for the team (hero or one unit).</summary>
    public List<BuildCost> PortalFee(int team, bool unit = false) => PortalRules.Fee(Modifier(team, PortalRules.KeyFee), unit);

    bool HandlePortals(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case PortalCommand c:
                if (c.Op == "travel") PortalTravel(netId, p, c);
                else if (c.Op == "bind") PortalBind(netId, c);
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
        int team = VillageRules.TeamOf(from);
        string problem = PortalRules.TargetProblem(from, to, PortalRange(team), t => MayUsePortalTeam(netId, t));
        if (problem != null) { PortalRefuse(netId, problem); return; }
        var fee = PortalFee(team);
        if (!PayPortalFee(team, fee, out string missing)) { PortalRefuse(netId, string.Format(PortalRules.TextMissing, missing)); return; }
        var (ax, az) = PortalRules.Arrival(to);
        var (x, z) = FreeSpot(ax, az);
        p.X = x;
        p.Z = z;
        p.Swimming = false;
        foreach (var cs in _combat.Values)
            if (cs.TargetNet == netId) cs.TargetNet = 0;
        Sink?.Broadcast(new PortalTravelEvent(netId, 0, from.Id, to.Id, x, z));
        Sink?.Send(netId, new NoticeEvent($"Durch das Portal gereist ({PortalRules.FeeText(fee)})", false));
        PlayerRespawned?.Invoke(netId, x, z); // NetServer: the jump is no implausible move; 0.20 interest follows
        PortalUsed?.Invoke(netId, 0, from.Id, to.Id);
    }

    /// <summary>Takes the fee from the team's store if all of it is there (true), else nothing (missing = what lacks).</summary>
    bool PayPortalFee(int team, List<BuildCost> fee, out string missing)
    {
        missing = "";
        if (Village == null) return true;
        missing = PortalRules.Missing(fee, k => Village.Count(team, k));
        if (missing.Length > 0) return false;
        foreach (var k in fee) Village.Take(team, k.Item, k.Amount);
        SyncVillage(team, fee.Select(k => k.Item).ToArray());
        return true;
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
            if (problem == PortalRules.TextNotReady && PortalRules.IsPortal(to)) problem = null; // a site may be bound already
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
        if ((netId != 0 && !CanControl(netId, team)) || units.Any(u => u.Team != team)) { PortalRefuse(netId, PortalRules.TextNotOwn); return 0; }
        if (!PortalRules.Ready(portal)) { PortalRefuse(netId, PortalRules.TextNotReady); return 0; }
        var home = PortalRules.Home(portal, Buildings.Get, t => t == team);
        if (home == null) { PortalRefuse(netId, PortalRules.TextNoHome); return 0; }
        var f = portal.GetFootprint();
        for (int i = 0; i < units.Count; i++)
        {
            var u = units[i];
            var (ox, oz) = UnitRules.FormationOffset(i, units.Count);
            double gx = f.CenterX + ox * 0.6, gz = f.Z1 + 1.2 + Math.Abs(oz) * 0.6;
            if (u.Activity == UnitActivity.Inside) continue;
            Reset(u, UnitOrder.Move);
            u.GoalX = gx;
            u.GoalZ = gz;
            _portalWalkers[u.Id] = new PortalWalker { Portal = portal.Id, GoalX = gx, GoalZ = gz };
        }
        Sink?.Send(netId, new NoticeEvent($"Zum Portal: {units.Count} → Heimportal ({PortalRules.FeeText(PortalFee(team, unit: true))} je Einheit)", false));
        return units.Count;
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
        _portalTick += dt;
        if (_portalTick < 0.2 || _portalWalkers.Count == 0) return;
        _portalTick = 0;
        _portalDone.Clear();
        int slot = 0;
        foreach (var (id, w) in _portalWalkers)
        {
            var u = Units.Get(id);
            var portal = Buildings.Get(w.Portal);
            if (u == null || portal == null || u.Order != UnitOrder.Move || Math.Abs(u.GoalX - w.GoalX) > 0.01 || Math.Abs(u.GoalZ - w.GoalZ) > 0.01)
            {
                _portalDone.Add(id); // gone, or the player gave another order
                continue;
            }
            if (portal.GetFootprint().DistanceTo(u.X, u.Z) > PortalRules.UnitStepIn) continue;
            _portalDone.Add(id);
            UnitThroughPortal(u, portal, slot++);
        }
        foreach (var id in _portalDone) _portalWalkers.Remove(id);
        if (slot > 0) FlushUnits();
    }

    void UnitThroughPortal(Unit u, Building portal, int slot)
    {
        int team = VillageRules.TeamOf(portal);
        var home = PortalRules.Home(portal, Buildings.Get, t => t == team);
        if (!PortalRules.Ready(portal) || home == null)
        {
            TeamNotice(u.Team, home == null ? PortalRules.TextNoHome : PortalRules.TextNotReady);
            SetIdle(u);
            return;
        }
        if (!PayPortalFee(team, PortalFee(team, unit: true), out string missing))
        {
            TeamNotice(u.Team, string.Format(PortalRules.TextMissing, missing));
            if (MilitaryRules.IsSoldier(u)) TroopIdle(u);
            else SetIdle(u);
            return;
        }
        var (ax, az) = PortalRules.Arrival(home, slot + 1);
        var (x, z) = FreeSpot(ax, az);
        Reset(u, UnitOrder.Move);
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

    void TeamNotice(int team, string text)
    {
        foreach (var id in _players.Keys)
            if (TeamOf(id) == team) Sink?.Send(id, new NoticeEvent(text, true));
    }

    /// <summary>
    /// 0.37: a bandit with nobody to fight attacks a portal within PortalRules.AttackRadius (and within its leash of home).
    /// True = this step is handled.
    /// </summary>
    bool PortalSiegeStep(Unit u, UnitBrain b, CombatState c, EnemyKindDef kind, double hx, double hz, double leash, double dt)
    {
        if (_portals.Count == 0 || !CombatRules.IsBanditKind(u.Kind)) return false;
        _portalSiege.TryGetValue(u.Id, out var s);
        var target = s.Target != 0 ? Buildings.Get(s.Target) : null;
        if (_portalClock >= s.NextPick || _portalClock < s.NextPick - 10 || (target != null && !PortalRules.IsPortal(target)))
        {
            target = null;
            double best = PortalRules.AttackRadius;
            foreach (var pb in _portals)
            {
                if (Buildings.Get(pb.Id) != pb) continue;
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
    }

    /// <summary>Tests and tours: the walking units step through as soon as they are at their portal (no wait for the 0.2 s tick).</summary>
    public void DebugPortalTick() => TickPortals(0.21);
}
