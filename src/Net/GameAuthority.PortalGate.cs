using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.40 a hero's journey through a portal (rules and numbers: src/Game/PortalGate.cs). It starts when he steps into the gate
// of a portal with a working Heimportal, or with "Reisen" in the window (PortalCommand "travel"). Everybody gets
// PortalGateEvent "start" (light and sound at both portals), WarmupSeconds of simulation ticks later the fee is paid and he
// stands in front of the target's gate (PortalTravelEvent). "cancel": he was hit, fell, left the gate or the game, a portal
// broke, or the store got empty; nothing was paid. "closed" (only to him): he stepped in but there is no journey (no
// Heimportal, not enough in the store, ...): the reason as a notice, his client opens the window.
// After an arrival, a refusal or a cancelled trip the gate reacts again only when he has left it (_gateOf); a hero who joins
// or is loaded inside a gate counts as already seen by it.
// Journeys are not saved: after loading the hero stands at the source portal and nothing was paid.
public sealed partial class GameAuthority
{
    sealed class PortalJourney
    {
        public long From, To;
        public double Elapsed, Nearest = double.MaxValue;
        /// <summary>The target counts as a camera point of the traveller: the units and piles there are sent before he arrives.</summary>
        public CameraPoint Ahead;
    }

    readonly Dictionary<int, PortalJourney> _journeys = new();
    /// <summary>Per hero: the gate he stands in and that has already reacted to him (0 = none).</summary>
    readonly Dictionary<int, long> _gateOf = new();
    readonly List<int> _gateIds = new();

    /// <summary>0.40: a journey changed: net id, "start" | "cancel" | "closed", from, to (tests, logs).</summary>
    public event Action<int, string, long, long> PortalJourneyChanged;
    /// <summary>0.40: heroes whose journey is warming up (tests).</summary>
    public int PortalJourneys => _journeys.Count;

    void TellJourney(int netId, string op, long from, long to, string text = null)
    {
        var e = new PortalGateEvent(op, netId, from, to, op == "start" ? PortalGateRules.WarmupSeconds : 0);
        if (op == "closed") Sink?.Send(netId, e);
        else Sink?.Broadcast(e);
        if (text != null && _players.ContainsKey(netId)) PortalRefuse(netId, text);
        PortalJourneyChanged?.Invoke(netId, op, from, to);
    }

    /// <summary>Why this hero cannot travel between the portals now (null = he can); the fee is only looked at, not taken.</summary>
    string JourneyProblem(int netId, Player p, Building from, Building to)
    {
        if (!PortalRules.IsPortal(from)) return PortalRules.TextGone;
        int team = VillageRules.TeamOf(from);
        if (!MayUsePortalTeam(netId, team)) return PortalRules.TextNotOwn;
        if (!PortalRules.Ready(from)) return from.Construction == null ? string.Format(DefenseRules.TextWreckedRefused, "Das Portal") : PortalRules.TextNotReady;
        if (PortalRules.TargetProblem(from, to, PortalRange(team), t => MayUsePortalTeam(netId, t)) is { } problem) return problem;
        if (Village == null) return null;
        string missing = PayRules.MissingList(PortalFee(team), PayFrom(team, p));
        return missing.Length > 0 ? string.Format(PortalRules.TextMissing, missing) : null;
    }

    void StartJourney(int netId, Building from, Building to)
    {
        if (_journeys.TryGetValue(netId, out var old))
        {
            if (old.From == from.Id && old.To == to.Id) return; // a second click
            CancelJourney(netId, null);
        }
        var (x, z) = PortalGateRules.Middle(to, BuildingDatabase.Get(to.Def));
        _journeys[netId] = new PortalJourney
        {
            From = from.Id, To = to.Id, Ahead = new CameraPoint { X = x, Z = z, Valid = true, How = CameraFocusRules.Anchor.Building },
        };
        TellJourney(netId, "start", from.Id, to.Id);
        RefreshInterest(netId);
    }

    void CancelJourney(int netId, string text)
    {
        if (_journeys.Remove(netId, out var j)) TellJourney(netId, "cancel", j.From, j.To, text);
    }

    /// <summary>Hook of HurtHero.</summary>
    void JourneyHurt(int netId) => CancelJourney(netId, PortalGateRules.TextHurt);

    /// <summary>The hero stepped into the gate.</summary>
    void StepIntoGate(int netId, Player p, Building portal)
    {
        Building home = null;
        string why;
        if (!MayUsePortalTeam(netId, VillageRules.TeamOf(portal)))
        {
            PortalRefuse(netId, PortalRules.TextNotOwn);
            return;
        }
        if (portal.PortalHome == 0) why = PortalGateRules.TextNoTarget;
        else if ((why = PortalRules.UnitTripProblem(portal, Buildings.Get, t => MayUsePortalTeam(netId, t))) == null)
            why = JourneyProblem(netId, p, portal, home = Buildings.Get(portal.PortalHome));
        if (why == null) StartJourney(netId, portal, home);
        else TellJourney(netId, "closed", portal.Id, portal.PortalHome, why);
    }

    /// <summary>Every tick: heroes step into gates, journeys warm up, end or depart.</summary>
    void TickPortalGates(double dt)
    {
        if (_portals.Count == 0 && _journeys.Count == 0 && _gateOf.Count == 0) return;
        _gateIds.Clear();
        _gateIds.AddRange(_gateOf.Keys);
        foreach (int id in _gateIds)
            if (!_players.ContainsKey(id)) _gateOf.Remove(id);
        _gateIds.Clear();
        _gateIds.AddRange(_players.Keys);
        foreach (int id in _journeys.Keys)
            if (!_players.ContainsKey(id)) _gateIds.Add(id);
        foreach (int id in _gateIds)
        {
            if (!_players.TryGetValue(id, out var p))
            {
                CancelJourney(id, null); // he left the game
                continue;
            }
            var gate = GateAt(p.X, p.Z);
            bool seen = _gateOf.TryGetValue(id, out long known);
            if (known != 0 && (Buildings.Get(known) is not { } kb || !PortalGateRules.Inside(kb, BuildingDatabase.Get(kb.Def), p.X, p.Z))) known = 0;
            if (gate != null && known != gate.Id)
            {
                known = gate.Id;
                if (seen && !_journeys.ContainsKey(id) && !HeroIsDown(id) && !p.Swimming) StepIntoGate(id, p, gate);
            }
            _gateOf[id] = known;
            if (_journeys.TryGetValue(id, out var j)) StepJourney(id, p, j, dt);
        }
    }

    /// <summary>The finished portal whose gate takes a hero at (x, z), or null.</summary>
    Building GateAt(double x, double z)
    {
        foreach (var b in _portals)
            if (Math.Abs(b.X + 2 - x) < 9 && Math.Abs(b.Z + 2 - z) < 9 && Buildings.Get(b.Id) == b
                && PortalGateRules.Takes(b, BuildingDatabase.Get(b.Def), x, z)) return b;
        return null;
    }

    void StepJourney(int netId, Player p, PortalJourney j, double dt)
    {
        var from = Buildings.Get(j.From);
        var to = Buildings.Get(j.To);
        int team = from != null ? VillageRules.TeamOf(from) : 0;
        string broken = !PortalRules.IsPortal(from) ? PortalRules.TextGone
            : !PortalRules.Ready(from) ? PortalRules.TextNotReady
            : PortalRules.TargetProblem(from, to, double.MaxValue, t => MayUsePortalTeam(netId, t));
        if (broken != null)
        {
            CancelJourney(netId, string.Format(PortalGateRules.TextBroken, broken));
            return;
        }
        if (HeroIsDown(netId))
        {
            CancelJourney(netId, null);
            return;
        }
        var (mx, mz) = PortalGateRules.Middle(from, BuildingDatabase.Get(from.Def));
        double d = Dist(p.X, p.Z, mx, mz);
        j.Nearest = Math.Min(j.Nearest, d);
        if (d > j.Nearest + PortalGateRules.StrayDistance || from.GetFootprint().DistanceTo(p.X, p.Z) > PortalRules.UseReach + ReachSlack)
        {
            CancelJourney(netId, PortalGateRules.TextLeft);
            return;
        }
        j.Elapsed += dt;
        if (j.Elapsed < PortalGateRules.WarmupSeconds - 1e-6) return;
        var fee = PortalFee(team);
        if (!PayPortalFee(team, fee, out string missing, netId, p))
        {
            CancelJourney(netId, string.Format(PortalRules.TextMissing, missing));
            return;
        }
        _journeys.Remove(netId);
        ArriveThroughPortal(netId, p, from, to, fee);
    }

    void ArriveThroughPortal(int netId, Player p, Building from, Building to, List<BuildCost> fee)
    {
        var (x, z, side) = PortalArrivalSpot(to, 0, netId, hero: true);
        p.X = x;
        p.Z = z;
        p.Swimming = false;
        _gateOf[netId] = PortalGateRules.Inside(to, BuildingDatabase.Get(to.Def), x, z) ? to.Id : 0;
        foreach (var cs in _combat.Values)
            if (cs.TargetNet == netId) cs.TargetNet = 0;
        Sink?.Broadcast(new PortalTravelEvent(netId, 0, from.Id, to.Id, x, z, Math.Round(PortalGateRules.FacingOut(side), 4)));
        Sink?.Send(netId, new NoticeEvent($"Durch das Portal gereist ({PortalRules.FeeText(fee)})", false));
        PlayerRespawned?.Invoke(netId, x, z); // NetServer: the jump is no implausible move; 0.20 interest follows
        PortalUsed?.Invoke(netId, 0, from.Id, to.Id);
    }

    /// <summary>
    /// 0.40: where a traveller arrives and the side he looks out of. The places of PortalRules.Arrival in front of the gate
    /// from <paramref name="slot"/> on, the first one that is dry and level enough, free of trees, rocks, buildings and other
    /// heroes, and not cut off from the gate by a building; no place in front: the other sides. All covered: a hero stands in
    /// the gate itself (he can walk or travel away from there), a unit at the nearest free spot as before.
    /// </summary>
    public (double X, double Z, int Rotation) PortalArrivalSpot(Building to, int slot = 0, int netId = 0, bool hero = false)
    {
        var def = BuildingDatabase.Get(to.Def);
        var near = new List<Footprint>();
        Buildings.Near(to.GetFootprint(def).CenterX, to.GetFootprint(def).CenterZ, 12, _doorNear);
        foreach (var o in _doorNear)
        {
            var od = BuildingDatabase.Get(o.Def);
            if (o.Id == to.Id || o.Level != to.Level || LevelRules.IsWalkable(o, od) || WalkRules.Passes(WalkRules.TopOf(od), 0f)) continue;
            near.Add(o.GetFootprint(od));
        }
        double clear = Math.Max(PlayerRadius, UnitRules.Radius) + 0.05;
        foreach (int turn in SideOrder)
        {
            int side = ((to.Rotation + turn) % 4 + 4) % 4;
            var (ex, ez) = EntranceRules.Spots(to.GetFootprint(def), side, wide: false)[0];
            var (fdx, fdz) = MineRules.Front(side);
            double inX = ex - fdx * 1.2, inZ = ez - fdz * 1.2; // just inside the footprint
            for (int i = 0; i < PortalRules.ArrivalSlots; i++)
            {
                var (x, z) = PortalRules.Arrival(to, slot + i, side);
                if (GroundAt != null && (!TerrainMigrationRules.Standable(GroundAt, x, z, WaterLevel) || Math.Abs(GroundAt(x, z) - GroundAt(inX, inZ)) > 1.2f)) continue;
                if (ObstacleAt(x, z, (float)clear) || InMineFill(x, z, (float)clear)) continue;
                if (_players.Any(o => o.Key != netId && Dist(o.Value.X, o.Value.Z, x, z) < 0.75)) continue;
                bool open = true;
                for (int k = 0; k <= 8 && open; k++) // from the gate's threshold to the place
                {
                    double lx = ex + (x - ex) * k / 8.0, lz = ez + (z - ez) * k / 8.0;
                    open = !near.Any(f => f.DistanceTo(lx, lz) < clear);
                }
                if (open) return (x, z, side);
            }
        }
        if (hero && PortalGateRules.HasGate(to, def))
        {
            var (mx, mz) = PortalGateRules.Middle(to, def);
            return (mx, mz, to.Rotation);
        }
        int door = DoorOf(to)?.Rotation ?? to.Rotation;
        var (ax, az) = PortalRules.Arrival(to, slot, door);
        var (fx, fz) = FreeSpot(ax, az);
        return (fx, fz, door);
    }
}
