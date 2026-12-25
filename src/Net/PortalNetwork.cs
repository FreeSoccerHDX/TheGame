using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// The portals of all clans (0.37; a class of its own since 0.50). Rules and numbers: src/Game/Portals.cs.
// What it needs from the game goes through IPortalHost and nothing else; the game asks it for: Handle, Order, WalkEnded, Tick, SiegeTarget,
// GiveUpSiege, HeroHurt, ViewAhead (GameAuthority.PortalHost50.cs, which also has the placement rule and the test commands).
// - PortalCommand "travel": the sender's hero stands at an own/clan portal and goes to another one (within the team's range, or the bound
//   Heimportal at any distance); the fee comes from the store of the source portal's team. 0.40: a journey with a warm-up; he can also just
//   walk into the gate (PortalNetwork.Gate.cs).
// - PortalCommand "bind": Building.PortalHome; 0.42 "name": Building.PortalName of an own or clan portal (also a site). Both are saved and synced
//   with the building (NetInterest.CoarseKey: to everybody, for the map and the target lists). The level of a portal raises its range.
// - Units: a manual order (UnitOrderCommand Build on a portal, i.e. right click with workers/soldiers selected) walks them to it; at the portal
//   each pays its share and steps through to the Heimportal (Tick). Without a Heimportal the order is refused. 0.38: the trip is Unit.PortalTrip
//   (saved and synced; the walker list is rebuilt from it after loading, RestoreWalkers); nothing is paid before the unit steps in. A walk that
//   ends at the portal waits there for the step-in (WalkEnded, also in the coarse far simulation); a blocked way, a source portal that is gone,
//   a site or below 20 %, or a Heimportal that is gone/unbound/wrecked stops the walkers at once with one notice per team; a missing fee stops
//   the unit at the portal. An order on an own portal site or a wrecked own portal is a normal build or repair order; on a portal of another
//   team it is no portal order (rams attack it).
// - Attackers near a portal (SiegeTarget): bandits; 0.38: also raiders of an NPC faction hostile to the portal's team and wild animals, never a
//   faction that is not hostile. Always within the attacker's leash (no magnet).
public sealed partial class PortalNetwork
{
    sealed class Walker
    {
        public long Portal;
        public double GoalX, GoalZ;
        /// <summary>0.38: the walk ended (arrived, or no way): the next portal tick decides.</summary>
        public bool Ended;
    }

    readonly Dictionary<long, Walker> _walkers = new();
    readonly Dictionary<long, (long Target, double NextPick)> _siege = new();
    readonly List<Building> _portals = new();
    readonly List<long> _done = new();
    double _clock, _scan = double.NegativeInfinity, _tick;
    bool _restored;
    int _slot;

    readonly IPortalHost _host;
    BuildingStore Buildings => _host.Buildings;
    UnitStore Units => _host.Units;

    internal PortalNetwork(IPortalHost host) => _host = host;

    /// <summary>0.37: someone went through a portal: hero net id (0 = a unit), unit id, from, to (tests, logs).</summary>
    public event Action<int, long, long, long> Used;
    /// <summary>0.37: a portal command or placement was refused: net id, German reason (tests, logs).</summary>
    public event Action<int, string> Refused;
    /// <summary>0.42: a portal got a new name: portal, name ("" = none; tests, logs).</summary>
    public event Action<Building, string> Renamed;
    /// <summary>0.37: units walking to a portal (tests).</summary>
    public int Walkers => _walkers.Count;

    /// <summary>0.37: the team's portal range in metres (0.42: of a portal on level 1).</summary>
    public double Range(int team) => PortalRules.Range(_host.Modifier(team, PortalRules.KeyRange));

    /// <summary>0.42: the range of this portal: its team's research and its level.</summary>
    public double Range(Building portal) => PortalRules.Range(_host.Modifier(VillageRules.TeamOf(portal), PortalRules.KeyRange), portal);

    /// <summary>0.37: the fee of one trip for the team (hero or one unit).</summary>
    public List<BuildCost> Fee(int team, bool unit = false) => PortalRules.Fee(_host.Modifier(team, PortalRules.KeyFee), unit);

    /// <summary>A command of a player; false = none of the portals.</summary>
    internal bool Handle(int netId, PortalCommand c)
    {
        switch (c.Op)
        {
            case "travel": Travel(netId, c); return true;
            case "bind": Bind(netId, c); return true;
            case "name": Rename(netId, c); return true;
            default: return false;
        }
    }

    internal void Refuse(int netId, string why)
    {
        if (netId != 0) _host.Send(netId, new NoticeEvent(why, true));
        Refused?.Invoke(netId, why);
    }

    void Travel(int netId, PortalCommand c)
    {
        var from = Buildings?.Get(c.BuildingId);
        var to = Buildings?.Get(c.Target);
        if (!PortalRules.IsPortal(from)) { Refuse(netId, PortalRules.TextGone); return; }
        if (!_host.Hero(netId, out var p) || p.Down) return;
        if (!_host.MayUse(netId, VillageRules.TeamOf(from))) { Refuse(netId, PortalRules.TextNotOwn); return; }
        if (!PortalRules.Ready(from)) { Refuse(netId, DefenseRules.Wrecked(from) ? string.Format(DefenseRules.TextWreckedRefused, "Das Portal") : PortalRules.TextNotReady); return; }
        if (from.GetFootprint().DistanceTo(p.X, p.Z) > PortalRules.UseReach + GameAuthority.ReachSlack) { Refuse(netId, PortalRules.TextWalkCloser); return; }
        if (p.Swimming) { Refuse(netId, GameAuthority.TextInWater); return; }
        if (JourneyProblem(netId, from, to) is { } problem) { Refuse(netId, problem); return; }
        StartJourney(netId, from, to); // 0.40: the warm-up first, the fee at the departure (PortalNetwork.Gate.cs)
    }

    void Bind(int netId, PortalCommand c)
    {
        var from = Buildings?.Get(c.BuildingId);
        if (!PortalRules.IsPortal(from)) { Refuse(netId, PortalRules.TextGone); return; }
        if (netId != 0 && !_host.MayUse(netId, VillageRules.TeamOf(from))) { Refuse(netId, PortalRules.TextNotOwn); return; }
        if (c.Target != 0)
        {
            var to = Buildings.Get(c.Target);
            string problem = PortalRules.TargetProblem(from, to, double.MaxValue, t => netId == 0 || _host.MayUse(netId, t));
            if (problem != null && PortalRules.IsPortal(to) && to.Id != from.Id && !PortalRules.Ready(to) && (netId == 0 || _host.MayUse(netId, VillageRules.TeamOf(to)))) problem = null; // a site (0.38: or a wrecked portal) may be bound already
            if (problem != null) { Refuse(netId, problem); return; }
        }
        if (from.PortalHome == c.Target) return;
        from.PortalHome = c.Target;
        _host.Changed(from, netId);
    }

    void Rename(int netId, PortalCommand c)
    {
        var b = Buildings?.Get(c.BuildingId);
        if (!PortalRules.IsPortal(b)) { Refuse(netId, PortalRules.TextGone); return; }
        if (netId != 0 && !_host.MayUse(netId, VillageRules.TeamOf(b))) { Refuse(netId, PortalRules.TextNotOwn); return; }
        string name = PortalRules.CleanName(c.Name);
        string now = name.Length == 0 ? null : name;
        if (b.PortalName == now) return;
        b.PortalName = now;
        _host.Changed(b, netId);
        Renamed?.Invoke(b, name);
    }

    /// <summary>
    /// 0.37: a manual order of units onto building <paramref name="target"/>: if it is a portal of their team they walk
    /// to it and step through to its Heimportal (the count of units sent; 0 = refused); null = no portal.
    /// </summary>
    internal int? Order(int netId, List<Unit> units, long target)
    {
        var portal = Buildings?.Get(target);
        if (!PortalRules.IsPortal(portal) || units.Count == 0) return null;
        int team = VillageRules.TeamOf(portal);
        if (netId != 0 && !_host.MayUse(netId, team)) return null; // 0.38: another team's portal is a building like any other (rams attack it)
        if (portal.Construction != null || DefenseRules.Wrecked(portal)) return null; // 0.38: an own site is built, a wrecked portal repaired
        if (units.Any(u => u.Team != team)) { Refuse(netId, PortalRules.TextNotOwn); return 0; }
        string why = PortalRules.HomeProblem(portal, Buildings.Get, t => t == team);
        if (why != null) { Refuse(netId, why); return 0; }
        if (!_restored) RestoreWalkers();
        var f = portal.GetFootprint();
        var (fx, fz) = MineRules.Front(_host.DoorSide(portal)); // 0.39: in at the front side
        int sent = 0;
        for (int i = 0; i < units.Count; i++)
        {
            var u = units[i];
            var (ox, oz) = UnitRules.FormationOffset(i, units.Count);
            double far = (fx != 0 ? f.W : f.D) * 0.5 + 1.2 + Math.Abs(oz) * 0.6, aside = ox * 0.6;
            double gx = f.CenterX + fx * far - fz * aside, gz = f.CenterZ + fz * far + fx * aside;
            if (u.Activity == UnitActivity.Inside) continue;
            _host.WalkTo(u, gx, gz);
            u.PortalTrip = portal.Id; // 0.38: saved and synced
            _walkers[u.Id] = new Walker { Portal = portal.Id, GoalX = gx, GoalZ = gz };
            sent++;
        }
        if (netId != 0) _host.Send(netId, new NoticeEvent($"Zum Portal: {sent} → Heimportal ({PortalRules.FeeText(Fee(team, unit: true))} je Einheit)", false));
        return sent;
    }

    internal void Tick(double dt)
    {
        _clock += dt;
        if (Buildings == null) return;
        if (_clock >= _scan + 1.0 || _clock < _scan)
        {
            _scan = _clock;
            _portals.Clear();
            foreach (var b in Buildings.All)
                if (PortalRules.IsPortal(b) && b.Construction == null) _portals.Add(b);
            if (_siege.Count > 0 && _portals.Count == 0) _siege.Clear();
            foreach (var id in _siege.Keys.Where(id => Units.Get(id) == null).ToList()) _siege.Remove(id);
        }
        TickGates(dt); // 0.40: heroes step into gates, journeys (PortalNetwork.Gate.cs)
        if (!_restored) RestoreWalkers();
        _tick += dt;
        if (_tick < 0.2 || _walkers.Count == 0) return;
        _tick = 0;
        _done.Clear();
        _host.BeginStep();
        _slot = 0;
        foreach (var (id, w) in _walkers)
        {
            var u = Units.Get(id);
            if (u == null)
            {
                _done.Add(id);
                continue;
            }
            if (u.PortalTrip != w.Portal || u.Order != UnitOrder.Move || Math.Abs(u.GoalX - w.GoalX) > 0.01 || Math.Abs(u.GoalZ - w.GoalZ) > 0.01)
            {
                _done.Add(id); // the player (or a rule: flight, sleep) gave another order
                EndTrip(u);
                continue;
            }
            var portal = Buildings.Get(w.Portal);
            int team = VillageRules.TeamOf(portal ?? new Building { Team = u.Team });
            string why = PortalRules.UnitTripProblem(portal, Buildings.Get, t => t == team);
            if (why != null)
            {
                _done.Add(id); // 0.38: the portal or its Heimportal broke while they walked: they stop now, not at the portal
                _host.StopTrip(u, why);
                continue;
            }
            var pf = portal.GetFootprint();
            bool there = (pf.DistanceTo(u.X, u.Z) <= PortalRules.UnitStepIn && (w.Ended || EntranceRules.InFront(pf, _host.DoorSide(portal), u.X, u.Z, PortalRules.UnitStepIn))) // 0.39: not from behind in passing
                         || (w.Ended && Dist(u.X, u.Z, w.GoalX, w.GoalZ) <= 1.0); // 0.38: big groups stand a bit farther out
            if (!there)
            {
                if (!w.Ended) continue;
                _done.Add(id); // the walk ended elsewhere: no way to the portal
                _host.StopTrip(u, PortalRules.TextNoWay);
                continue;
            }
            _done.Add(id);
            UnitThrough(u, portal);
        }
        // 0.40: the store cannot pay at a portal: the others of the group near it stop too, with the same single notice.
        foreach (var (id, w) in _walkers)
        {
            if (_poor.Count == 0 || _done.Contains(id) || !_poor.TryGetValue(w.Portal, out string poor)) continue;
            if (Units.Get(id) is not { } u || Buildings.Get(w.Portal) is not { } at || at.GetFootprint().DistanceTo(u.X, u.Z) > 5) continue;
            _done.Add(id);
            _host.StopTrip(u, poor);
        }
        _poor.Clear();
        foreach (var id in _done) _walkers.Remove(id);
        if (_done.Count > 0) _host.EndStep();
    }

    /// <summary>
    /// 0.38: rebuilds the walker list from Unit.PortalTrip (after loading a save, or a fresh authority); trips whose unit
    /// no longer walks or whose portal is gone are cleared.
    /// </summary>
    void RestoreWalkers()
    {
        if (Units == null || Buildings == null) return;
        _restored = true;
        int n = 0;
        foreach (var u in Units.All)
        {
            if (u.PortalTrip == 0 || _walkers.ContainsKey(u.Id)) continue;
            if (u.Order != UnitOrder.Move || !PortalRules.IsPortal(Buildings.Get(u.PortalTrip)))
            {
                EndTrip(u);
                continue;
            }
            _walkers[u.Id] = new Walker { Portal = u.PortalTrip, GoalX = u.GoalX, GoalZ = u.GoalZ };
            n++;
        }
        if (n > 0) TripsRestored?.Invoke(n);
    }

    /// <summary>0.38: walker trips taken over from a loaded save (count; tests, logs).</summary>
    public event Action<int> TripsRestored;

    /// <summary>
    /// 0.38: the walk of a unit on a portal trip ended (arrived, or the way failed). It waits there for the next portal tick (true: do not
    /// idle it); false: it is no longer on its way to a portal.
    /// </summary>
    internal bool WalkEnded(Unit u)
    {
        if (!_restored) RestoreWalkers();
        if (!_walkers.TryGetValue(u.Id, out var w) || w.Portal != u.PortalTrip)
        {
            EndTrip(u);
            return false;
        }
        w.Ended = true;
        u.Activity = UnitActivity.Idle;
        return true;
    }

    void EndTrip(Unit u)
    {
        if (u == null || u.PortalTrip == 0) return;
        u.PortalTrip = 0;
        _host.TripChanged(u);
    }

    void UnitThrough(Unit u, Building portal)
    {
        int team = VillageRules.TeamOf(portal);
        var home = Buildings.Get(portal.PortalHome);
        var fee = Fee(team, unit: true);
        if (!_host.Pay(team, 0, fee))
        {
            _host.StopTrip(u, _poor[portal.Id] = string.Format(PortalRules.TextMissing, _host.Missing(team, 0, fee)));
            return;
        }
        var (x, z, _) = ArrivalSpot(home, _slot++); // 0.40: in front of the gate, free and reachable (PortalNetwork.Gate.cs)
        _host.MoveUnit(u, x, z);
        _host.Broadcast(new PortalTravelEvent(0, u.Id, portal.Id, home.Id, x, z));
        Used?.Invoke(0, u.Id, portal.Id, home.Id);
    }

    /// <summary>0.40: portals whose store could not pay a unit in this tick, with the notice.</summary>
    readonly Dictionary<long, string> _poor = new();

    /// <summary>There are finished portals.</summary>
    internal bool Any => _portals.Count > 0;

    /// <summary>
    /// 0.37: the portal within <paramref name="radius"/> (and the leash of home) this attacker with nobody to fight goes for, or null. 0.38: raiders of
    /// an NPC faction only take portals of teams it is hostile to (<paramref name="faction"/>; null = bandits, animals: any).
    /// </summary>
    internal Building SiegeTarget(Unit u, FactionState faction, double radius, double hx, double hz, double leash)
    {
        _siege.TryGetValue(u.Id, out var s);
        var target = s.Target != 0 ? Buildings.Get(s.Target) : null;
        if (_clock < s.NextPick && _clock >= s.NextPick - 10 && (target == null || PortalRules.IsPortal(target) && HostileTo(faction, target))) return target;
        target = null;
        double best = radius;
        foreach (var pb in _portals)
        {
            if (Buildings.Get(pb.Id) != pb) continue;
            if (!HostileTo(faction, pb)) continue; // 0.38: never a friendly or neutral faction
            var pf = pb.GetFootprint();
            double d = pf.DistanceTo(u.X, u.Z);
            if (d >= best || !CombatRules.WithinLeash(hx, hz, pf.CenterX, pf.CenterZ, leash)) continue;
            best = d;
            target = pb;
        }
        _siege[u.Id] = (target?.Id ?? 0, _clock + 2);
        return target;
    }

    /// <summary>No way to the portal: the attacker leaves portals alone for a while.</summary>
    internal void GiveUpSiege(Unit u) => _siege[u.Id] = (0, _clock + 8);

    static bool HostileTo(FactionState f, Building portal) => f == null || FactionRules.Stance(f, VillageRules.TeamOf(portal)) == FactionStance.Hostile;

    /// <summary>Tests: forgets who is on his way, like a fresh authority after loading (Unit.PortalTrip brings them back).</summary>
    internal void ForgetWalkers()
    {
        _walkers.Clear();
        _restored = false;
    }

    static double Dist(double ax, double az, double bx, double bz)
    {
        double dx = ax - bx, dz = az - bz;
        return Math.Sqrt(dx * dx + dz * dz);
    }
}
