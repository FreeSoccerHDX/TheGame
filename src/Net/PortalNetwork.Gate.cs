using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.40 a hero's journey through a portal (rules and numbers: src/Game/PortalGate.cs). It starts when he steps into the gate
// of a portal with a working Heimportal, or with "Reisen" in the window (PortalCommand "travel"). Everybody gets
// PortalGateEvent "start" (light and sound at both portals), WarmupSeconds of simulation ticks later the fee is paid and he
// stands in front of the target's gate (PortalTravelEvent). "cancel": he was hit, fell, left the gate or the game, a portal
// broke, or the store got empty; nothing was paid. "closed" (only to him): he stepped in but there is no journey (no
// Heimportal, not enough in the store, ...): the reason as a notice, his client opens the window.
// After an arrival, a refusal or a cancelled trip the gate reacts again only when he has left it (_gateOf); a hero who joins
// or is loaded inside a gate counts as already seen by it.
// Journeys are not saved: after loading the hero stands at the source portal and nothing was paid.
public sealed partial class PortalNetwork
{
    sealed class Journey
    {
        public long From, To;
        public double Elapsed, Nearest = double.MaxValue;
        /// <summary>The target counts as a camera point of the traveller: the units and piles there are sent before he arrives.</summary>
        public CameraPoint Ahead;
    }

    readonly Dictionary<int, Journey> _journeys = new();
    /// <summary>Per hero: the gate he stands in and that has already reacted to him (0 = none).</summary>
    readonly Dictionary<int, long> _gateOf = new();
    readonly List<int> _gateIds = new();
    readonly List<Building> _near = new();
    /// <summary>Turns from the front: front, right, left, back.</summary>
    static readonly int[] SideOrder = { 0, 1, 3, 2 };

    /// <summary>0.40: a journey changed: net id, "start" | "cancel" | "closed", from, to (tests, logs).</summary>
    public event Action<int, string, long, long> JourneyChanged;
    /// <summary>0.40: heroes whose journey is warming up (tests).</summary>
    public int Journeys => _journeys.Count;

    void TellJourney(int netId, string op, long from, long to, string text = null)
    {
        var e = new PortalGateEvent(op, netId, from, to, op == "start" ? PortalGateRules.WarmupSeconds : 0);
        if (op == "closed") _host.Send(netId, e);
        else _host.Broadcast(e);
        if (text != null && _host.Hero(netId, out _)) Refuse(netId, text);
        JourneyChanged?.Invoke(netId, op, from, to);
    }

    /// <summary>Why this hero cannot travel between the portals now (null = he can); the fee is only looked at, not taken.</summary>
    string JourneyProblem(int netId, Building from, Building to)
    {
        if (!PortalRules.IsPortal(from)) return PortalRules.TextGone;
        int team = VillageRules.TeamOf(from);
        if (!_host.MayUse(netId, team)) return PortalRules.TextNotOwn;
        if (!PortalRules.Ready(from)) return from.Construction == null ? string.Format(DefenseRules.TextWreckedRefused, "Das Portal") : PortalRules.TextNotReady;
        if (PortalRules.TargetProblem(from, to, Range(from), t => _host.MayUse(netId, t)) is { } problem) return problem;
        string missing = _host.Missing(team, netId, Fee(team));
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
        _journeys[netId] = new Journey
        {
            From = from.Id, To = to.Id, Ahead = new CameraPoint { X = x, Z = z, Valid = true, How = CameraFocusRules.Anchor.Building },
        };
        TellJourney(netId, "start", from.Id, to.Id);
        _host.RefreshView(netId);
    }

    /// <summary>During the warm-up the player's camera point is the target (null = no journey).</summary>
    internal CameraPoint ViewAhead(int netId) => _journeys.TryGetValue(netId, out var j) ? j.Ahead : null;

    void CancelJourney(int netId, string text)
    {
        if (_journeys.Remove(netId, out var j)) TellJourney(netId, "cancel", j.From, j.To, text);
    }

    /// <summary>An enemy hit the hero.</summary>
    internal void HeroHurt(int netId) => CancelJourney(netId, PortalGateRules.TextHurt);

    /// <summary>The hero stepped into the gate.</summary>
    void StepIntoGate(int netId, Building portal)
    {
        Building home = null;
        string why;
        if (!_host.MayUse(netId, VillageRules.TeamOf(portal)))
        {
            Refuse(netId, PortalRules.TextNotOwn);
            return;
        }
        if (portal.PortalHome == 0) why = PortalGateRules.TextNoTarget;
        else if ((why = PortalRules.UnitTripProblem(portal, Buildings.Get, t => _host.MayUse(netId, t))) == null)
            why = JourneyProblem(netId, portal, home = Buildings.Get(portal.PortalHome));
        if (why == null) StartJourney(netId, portal, home);
        else TellJourney(netId, "closed", portal.Id, portal.PortalHome, why);
    }

    /// <summary>Every tick: heroes step into gates, journeys warm up, end or depart.</summary>
    void TickGates(double dt)
    {
        if (_portals.Count == 0 && _journeys.Count == 0 && _gateOf.Count == 0) return;
        _gateIds.Clear();
        _gateIds.AddRange(_gateOf.Keys);
        foreach (int id in _gateIds)
            if (!_host.Hero(id, out _)) _gateOf.Remove(id);
        _gateIds.Clear();
        _gateIds.AddRange(_host.Heroes);
        foreach (int id in _journeys.Keys)
            if (!_host.Hero(id, out _)) _gateIds.Add(id);
        foreach (int id in _gateIds)
        {
            if (!_host.Hero(id, out var p))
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
                if (seen && !_journeys.ContainsKey(id) && !p.Down && !p.Swimming) StepIntoGate(id, gate);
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

    void StepJourney(int netId, PortalHero p, Journey j, double dt)
    {
        var from = Buildings.Get(j.From);
        var to = Buildings.Get(j.To);
        int team = from != null ? VillageRules.TeamOf(from) : 0;
        string broken = !PortalRules.IsPortal(from) ? PortalRules.TextGone
            : !PortalRules.Ready(from) ? PortalRules.TextNotReady
            : PortalRules.TargetProblem(from, to, double.MaxValue, t => _host.MayUse(netId, t));
        if (broken != null)
        {
            CancelJourney(netId, string.Format(PortalGateRules.TextBroken, broken));
            return;
        }
        if (p.Down)
        {
            CancelJourney(netId, null);
            return;
        }
        var (mx, mz) = PortalGateRules.Middle(from, BuildingDatabase.Get(from.Def));
        double d = Dist(p.X, p.Z, mx, mz);
        j.Nearest = Math.Min(j.Nearest, d);
        if (d > j.Nearest + PortalGateRules.StrayDistance || from.GetFootprint().DistanceTo(p.X, p.Z) > PortalRules.UseReach + GameAuthority.ReachSlack)
        {
            CancelJourney(netId, PortalGateRules.TextLeft);
            return;
        }
        j.Elapsed += dt;
        if (j.Elapsed < PortalGateRules.WarmupSeconds - 1e-6) return;
        var fee = Fee(team);
        if (!_host.Pay(team, netId, fee))
        {
            CancelJourney(netId, string.Format(PortalRules.TextMissing, _host.Missing(team, netId, fee)));
            return;
        }
        _journeys.Remove(netId);
        Arrive(netId, from, to, fee);
    }

    void Arrive(int netId, Building from, Building to, List<BuildCost> fee)
    {
        var (x, z, side) = ArrivalSpot(to, 0, netId, hero: true);
        _gateOf[netId] = PortalGateRules.Inside(to, BuildingDatabase.Get(to.Def), x, z) ? to.Id : 0;
        _host.MoveHero(new PortalTravelEvent(netId, 0, from.Id, to.Id, x, z, Math.Round(PortalGateRules.FacingOut(side), 4)), $"Durch das Portal gereist ({PortalRules.FeeText(fee)})");
        Used?.Invoke(netId, 0, from.Id, to.Id);
    }

    /// <summary>
    /// 0.40: where a traveller arrives and the side he looks out of. The places of PortalRules.Arrival in front of the gate
    /// from <paramref name="slot"/> on, the first one that is dry and level enough, free of trees, rocks, buildings and other
    /// heroes, and not cut off from the gate by a building; no place in front: the other sides. All covered: a hero stands in
    /// the gate itself (he can walk or travel away from there), a unit at the nearest free spot as before.
    /// </summary>
    public (double X, double Z, int Rotation) ArrivalSpot(Building to, int slot = 0, int netId = 0, bool hero = false)
    {
        var def = BuildingDatabase.Get(to.Def);
        var near = new List<Footprint>();
        Buildings.Near(to.GetFootprint(def).CenterX, to.GetFootprint(def).CenterZ, 12, _near);
        foreach (var o in _near)
        {
            var od = BuildingDatabase.Get(o.Def);
            if (o.Id == to.Id || o.Level != to.Level || LevelRules.IsWalkable(o, od) || WalkRules.Passes(WalkRules.TopOf(od), 0f)) continue;
            near.Add(o.GetFootprint(od));
        }
        double clear = Math.Max(GameAuthority.PlayerRadius, UnitRules.Radius) + 0.05;
        foreach (int turn in SideOrder)
        {
            int side = ((to.Rotation + turn) % 4 + 4) % 4;
            var (ex, ez) = EntranceRules.Spots(to.GetFootprint(def), side, wide: false)[0];
            var (fdx, fdz) = MineRules.Front(side);
            double inX = ex - fdx * 1.2, inZ = ez - fdz * 1.2; // just inside the footprint
            for (int i = 0; i < PortalRules.ArrivalSlots; i++)
            {
                var (x, z) = PortalRules.Arrival(to, slot + i, side);
                if (!_host.RoomFor(x, z, clear, inX, inZ) || HeroStandsAt(x, z, netId)) continue;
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
        int door = _host.DoorSide(to);
        var (ax, az) = PortalRules.Arrival(to, slot, door);
        var (fx, fz) = _host.FreeSpot(ax, az);
        return (fx, fz, door);
    }

    bool HeroStandsAt(double x, double z, int except)
    {
        foreach (int id in _host.Heroes)
            if (id != except && _host.Hero(id, out var o) && Dist(o.X, o.Z, x, z) < 0.75) return true;
        return false;
    }
}
