using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.49 "Stopp" and the order queue (UnitOrderCommand.Hold and .Queue; rules in src/Game/UnitOrders49.cs).
//   Stopp: a worker drops what he does and waits OccupantRules.KickOutGrace seconds for the player; a soldier guards where he stands.
//   Queue: Shift + right click puts an order behind the current one (Unit.Queue, saved and synced). A unit with orders
//   waiting does each of them once, on every intelligence level (DoesOnce); when it is done (Order Idle) the next one
//   starts in the same step, so neither the job board nor Feierabend gets in between. Targets that are gone are skipped.
//   Any order without Shift, and every other command of the player, forgets what was waiting.
public sealed partial class GameAuthority
{
    readonly HashSet<long> _queued = new();
    readonly List<long> _queuedNow = new();
    readonly Dictionary<long, int> _queuedBy = new();
    UnitStore _queuesFor;

    /// <summary>A waiting order started (tests, logs).</summary>
    public event System.Action<Unit, QueuedOrder> QueuedOrderStarted;

    static bool Queues(Unit u) => u.Queue is { Length: > 0 };

    void ClearQueue(Unit u)
    {
        if (u.Queue == null) return;
        u.Queue = null;
        _queued.Remove(u.Id);
        _queuedBy.Remove(u.Id);
        _unitsDirty.Add(u.Id);
    }

    void ClearQueues(IEnumerable<Unit> units)
    {
        foreach (var u in units) ClearQueue(u);
    }

    // ---------------------------------------------------------------- Stopp

    /// <summary>UnitOrderCommand Idle with Hold: everybody stops at once.</summary>
    void StopUnits(List<Unit> units)
    {
        foreach (var u in units)
        {
            if (MilitaryRules.IsSoldier(u))
            {
                TroopIdle(u);
                continue;
            }
            _mineJobs.Remove(u.Id);
            _alarmGuards.Remove(u.Id);
            SetIdle(u);
            var st = JobOf(u);
            st.WasAuto = false;
            st.OrderWhy = null;
            st.NextCheck = st.PinnedUntil = st.HoldUntil = JobTime + OccupantRules.KickOutGrace;
            st.IdleReason = IntelligenceRules.UsesBoard(WorkerLevel(u)) ? WaitReasons.Stopped : WaitReasons.WaitsOrder;
            _unitsDirty.Add(u.Id);
        }
    }

    // ---------------------------------------------------------------- queue

    /// <summary>The unit does nothing that ends by itself: an order "behind" it starts at once.</summary>
    static bool StartsAtOnce(Unit u) => !Queues(u) && (u.Auto || u.Resting || u.Order is UnitOrder.Idle or UnitOrder.Work or UnitOrder.Patrol || u.Order == UnitOrder.Carry && u.PorterAt != 0 && !u.PorterOnce);

    /// <summary>Puts the order behind the current one of every unit that is busy; returns those that take it right now.</summary>
    List<Unit> QueueOrder(int netId, int team, List<Unit> units, UnitOrderCommand c)
    {
        var now = units.Where(StartsAtOnce).ToList();
        var later = units.Where(u => !StartsAtOnce(u)).ToList();
        if (later.Count == 0) return now;
        if (!double.IsFinite(c.X) || !double.IsFinite(c.Z)) return now;
        var orders = QueuedOrdersOf(netId, team, later, c);
        bool full = false, stays = false;
        for (int i = 0; i < later.Count; i++)
        {
            if (orders[i] is not { } q) continue;
            var u = later[i];
            if (QueueRules.Count(u) >= QueueRules.Max) { full = true; continue; }
            if (u.Queue is { Length: > 0 } waiting && waiting[^1].Stays) { stays = true; continue; }
            u.Queue = (u.Queue ?? System.Array.Empty<QueuedOrder>()).Append(q).ToArray();
            _queued.Add(u.Id);
            _queuedBy[u.Id] = netId;
            _unitsDirty.Add(u.Id);
        }
        if (full || stays) OrderNote(netId, c.X, c.Z, full ? QueueRules.TextFull : QueueRules.TextStays);
        return now;
    }

    /// <summary>The order worked out for every unit (null = not for this one; the player got a note).</summary>
    QueuedOrder[] QueuedOrdersOf(int netId, int team, List<Unit> units, UnitOrderCommand c)
    {
        var list = new QueuedOrder[units.Count];
        void Walk(System.Func<Unit, bool> who)
        {
            var some = units.Where(who).ToList();
            var places = Formation.Places(some, QueueRules.LastSpot, c.X, c.Z);
            for (int i = 0; i < some.Count; i++) list[units.IndexOf(some[i])] = new QueuedOrder { Order = UnitOrder.Move, X = places[i].X, Z = places[i].Z };
        }
        void Workers(System.Func<Unit, QueuedOrder> order)
        {
            for (int i = 0; i < units.Count; i++)
                if (!MilitaryRules.IsSoldier(units[i])) list[i] = order(units[i]);
        }
        switch (c.Order)
        {
            case UnitOrder.Move:
                Walk(_ => true);
                break;
            case UnitOrder.Gather when c.Node is { } id:
            {
                Walk(MilitaryRules.IsSoldier);
                if (!Nodes.TryGet(id, out var facts) || NodeGone(id))
                {
                    if (!units.All(MilitaryRules.IsSoldier)) OrderNote(netId, c.X, c.Z, id.Kind == ResourceKind.Tree ? OrderReasons.TreeGone : OrderReasons.RockGone);
                    break;
                }
                var nodes = NodesOfOrder(id, facts, units.Count);
                int k = 0;
                Workers(_ => nodes[k++ / 2 % nodes.Count] is var n ? new QueuedOrder { Order = UnitOrder.Gather, X = n.Facts.X, Z = n.Facts.Z, Node = n.Id } : null);
                break;
            }
            case UnitOrder.Build:
            {
                var b = Buildings.Get(c.Target);
                if (b == null)
                {
                    OrderNote(netId, c.X, c.Z, OrderReasons.NoPlaces);
                    break;
                }
                var def = BuildingDatabase.Get(b.Def);
                var f = b.GetFootprint(def);
                bool site = SiteCheck(b) || WorkForBuilders(b, team), portal = PortalRules.IsPortal(b) && VillageRules.TeamOf(b) == team;
                string why = site || portal ? null : NoWorkplace(b, def, team, out bool quiet) is { } no && !quiet ? no : null;
                for (int i = 0; i < units.Count; i++)
                    if (why == null || MilitaryRules.IsSoldier(units[i]))
                        list[i] = new QueuedOrder { Order = UnitOrder.Build, X = f.CenterX, Z = f.CenterZ, Target = b.Id, Stays = !site && !portal && (MilitaryRules.IsSoldier(units[i]) ? DefenseRules.IsTower(def) : def?.WorkerSlots > 0) };
                if (why != null && !units.All(MilitaryRules.IsSoldier)) OrderNote(netId, f.CenterX, f.CenterZ, why);
                break;
            }
            case UnitOrder.Haul:
            {
                Walk(MilitaryRules.IsSoldier);
                if (Piles.Get(c.Target) is { } pile) Workers(_ => new QueuedOrder { Order = UnitOrder.Haul, X = pile.X, Z = pile.Z, Target = pile.Id });
                else if (!units.All(MilitaryRules.IsSoldier)) OrderNote(netId, c.X, c.Z, OrderReasons.PileGone);
                break;
            }
            case UnitOrder.Attack when Units.Get(c.Target) is { } t:
                for (int i = 0; i < units.Count; i++)
                    if (CombatRules.IsHostile(t) || MilitaryRules.IsSoldier(units[i]) && IsTroopTarget(units[i], t)) list[i] = new QueuedOrder { Order = UnitOrder.Attack, X = t.X, Z = t.Z, Target = t.Id };
                break;
        }
        return list;
    }

    /// <summary>Two workers per node: the clicked one first, then the nearest of the same kind around it.</summary>
    List<(ResourceId Id, NodeFacts Facts)> NodesOfOrder(ResourceId id, NodeFacts facts, int workers)
    {
        var nodes = new List<(ResourceId Id, NodeFacts Facts)> { (id, facts) };
        int want = (workers + 1) / 2;
        if (want > 1)
            nodes.AddRange(Nodes.Near(facts.X, facts.Z, UnitRules.NextNodeRadius)
                .Where(n => n.Id != id && n.Id.Kind == id.Kind && n.Facts.Def != null && !NodeGone(n.Id))
                .OrderBy(n => Dist(n.Facts.X, n.Facts.Z, facts.X, facts.Z))
                .Take(want - 1));
        return nodes;
    }

    /// <summary>Before every unit step: whoever is done with an order starts the next one that waits.</summary>
    void StepQueues()
    {
        if (!ReferenceEquals(_queuesFor, Units))
        {
            _queuesFor = Units; // a loaded world: the queues came with the units
            _queued.Clear();
            _queuedBy.Clear();
            foreach (var u in Units.All)
                if (Queues(u)) _queued.Add(u.Id);
        }
        if (_queued.Count == 0) return;
        _queuedNow.Clear();
        _queuedNow.AddRange(_queued);
        foreach (long id in _queuedNow)
        {
            var u = Units.Get(id);
            if (u == null || !Queues(u))
            {
                _queued.Remove(id);
                _queuedBy.Remove(id);
                continue;
            }
            if (u.Order != UnitOrder.Idle || AtSea(u)) continue;
            int by = _queuedBy.GetValueOrDefault(id);
            while (Queues(u) && u.Order == UnitOrder.Idle)
            {
                var q = u.Queue[0];
                u.Queue = u.Queue.Length > 1 ? u.Queue[1..] : null;
                _unitsDirty.Add(id);
                if (StartQueued(u, q, by)) QueuedOrderStarted?.Invoke(u, q);
            }
        }
    }

    /// <summary>Starts a waiting order; false = its target is gone, the next one follows.</summary>
    bool StartQueued(Unit u, QueuedOrder q, int by)
    {
        var one = new List<Unit> { u };
        switch (q.Order)
        {
            case UnitOrder.Move:
                Reset(u, UnitOrder.Move);
                (u.GoalX, u.GoalZ) = (q.X, q.Z);
                NoteOrdered(u, by, q.X, q.Z);
                return true;
            case UnitOrder.Gather when q.Node is { } id:
                if (NodeGone(id) && Queues(u)) return false; // the last order looks for the next one nearby (NextNode)
                Reset(u, UnitOrder.Gather);
                u.Node = id;
                u.GatherKind = id.Kind;
                (u.GoalX, u.GoalZ, u.AnchorX, u.AnchorZ) = (q.X, q.Z, q.X, q.Z);
                if (u.Carry != null && !(Nodes.TryGet(id, out var facts) && CarriesYieldOf(u, facts.Def))) u.Delivering = true;
                NoteOrdered(u, by, q.X, q.Z);
                return true;
            case UnitOrder.Haul:
            {
                var pile = Piles.Get(q.Target);
                if (pile == null) return false;
                Reset(u, UnitOrder.Haul);
                (u.Target, u.GoalX, u.GoalZ) = (pile.Id, pile.X, pile.Z);
                if (u.CarryCount > 0) u.Delivering = true;
                NoteOrdered(u, by, pile.X, pile.Z);
                return true;
            }
            case UnitOrder.Attack:
                return OrderAttack(one, q.Target) && u.Order == UnitOrder.Attack;
            case UnitOrder.Build:
            {
                var b = Buildings.Get(q.Target);
                if (b == null) return false;
                if (Portals.Order(by, one, b.Id) is int through) return through > 0;
                var c = new UnitOrderCommand(new List<long> { u.Id }, UnitOrder.Build, q.X, q.Z, null, q.Target);
                if (MilitaryRules.IsSoldier(u))
                {
                    TroopsWalkInstead(one, c, by);
                    return u.Order != UnitOrder.Idle;
                }
                if (SiteCheck(b) || WorkForBuilders(b, u.Team))
                {
                    Reset(u, UnitOrder.Build);
                    u.Target = SitesOfOrder(b)(u).Id;
                    NoteOrdered(u, by, q.X, q.Z);
                    return true;
                }
                if (!q.Stays) return false; // somebody else built it
                OrderToBuilding(by, b, one);
                return u.Order != UnitOrder.Idle;
            }
            default:
                return false;
        }
    }
}
