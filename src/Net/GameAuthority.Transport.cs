using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// Carriers ("Träger"; rules and texts in src/Game/Transport.cs). Two ways goods get carried:
//   - Job board (level 2 and up): jobs of the category Transport go only to carriers (Unit.Porter). An idle worker becomes
//     one while the village has fewer than its quota (TransportRules.Quota: share by priority, or the number the player set
//     in the village window, WorkerRulesData.Porters) and carries nothing but goods until he had nothing to do for a while.
//     When a building stands still and nobody idle is there, AppointPorters takes a worker from an automatic job.
//   - Order (any level): a worker sent to one building (Unit.PorterAt, OrderTransport) takes its products to the store and
//     fills up its material. At level 0 (or Unit.PorterOnce) once, then he waits; otherwise he stays the building's carrier.
// Every ScanSeconds one pass over the units and buildings finds the buildings that stand still (TransportRules.StateOf) and
// reports those nobody comes to for WarnAfterSeconds, so a village never stops silently.
public sealed partial class GameAuthority
{
    sealed class TransportWait
    {
        public TransportNeed Need;
        public string Item;
        public double Since, WarnedAt = double.NegativeInfinity;
        public bool Served;
    }

    sealed class TransportTeam
    {
        public int Workers, Porters, Busy;
        public double WarnedAt = double.NegativeInfinity;
    }

    readonly Dictionary<long, TransportWait> _transportWaits = new();
    readonly Dictionary<int, TransportTeam> _transportTeams = new();
    readonly HashSet<long> _transportServed = new();
    readonly Dictionary<long, int> _transportCrew = new();
    double _transportTimer;

    /// <summary>A building stood still for want of a carrier and the player was told: building, need, item (tests, logs).</summary>
    public event Action<Building, TransportNeed, string> TransportWarned;
    /// <summary>A worker became a carrier (true) or an ordinary worker again (false) (tests, logs).</summary>
    public event Action<Unit, bool> PorterChanged;

    /// <summary>A carrier took goods out of a building (true) or brought material into it (false): carrier, building, item, count (tests, logs).</summary>
    public event Action<Unit, Building, string, int, bool> GoodsCarried;

    /// <summary>Carriers of a team.</summary>
    public int PortersOf(int team)
    {
        int n = 0;
        foreach (var u in Units.All)
            if (u.Team == team && u.Porter != 0) n++;
        return n;
    }

    /// <summary>Carriers a team may have with this many workers at level 2 or higher.</summary>
    int PorterQuota(int team, int workers)
    {
        int q = TransportRules.Quota(workers, JobPriority(team, JobCategory.Transport), Village?.RulesOf(team)?.Porters);
        if (LimitOf(team, JobCategory.Transport, least: true) is var least && least > q) q = Math.Min(least, workers);
        if (LimitOf(team, JobCategory.Transport, least: false) is var most && most >= 0 && most < q) q = most;
        return q;
    }

    // ---------------------------------------------------------------- commands

    bool HandleTransport(int netId, GameCommand command)
    {
        if (command is not TransportCommand c) return false;
        switch (c.Op)
        {
            case TransportCommand.Send:
                SendPorter(netId, c.Target, c.Units);
                break;
            case TransportCommand.Role:
                SetPorters(netId, c.Units, c.Value > 0);
                break;
            case TransportCommand.Count:
                SetPorterCount(netId, c.Value);
                break;
        }
        return true;
    }

    /// <summary>Sends the given workers (none = the nearest free one) to carry for a building; returns how many went.</summary>
    public int SendPorter(int netId, long buildingId, List<long> ids)
    {
        int team = TeamOf(netId);
        var b = Buildings?.Get(buildingId);
        var def = BuildingDatabase.Get(b?.Def);
        if (b == null || VillageRules.TeamOf(b) != team || b.Construction != null || !TransportRules.Applies(def)) return 0;
        var units = new List<Unit>();
        foreach (long id in (ids ?? new List<long>()).Distinct().Take(UnitRules.MaxOrderUnits))
            if (Units.Get(id) is { } u && u.Team == team && u.Kind == UnitRules.Worker) units.Add(u);
        bool chosen = units.Count > 0;
        if (!CarryTrip(b, null, WorkerCarryCapacity(team), out _, out _))
        {
            Sink?.Send(netId, new NoticeEvent($"{def.Name}: {TransportRules.TextNothing}", true));
            return 0;
        }
        if (!chosen && FreeWorkerNear(b, team) is { } free) units.Add(free);
        if (units.Count == 0)
        {
            Sink?.Send(netId, new NoticeEvent(TransportRules.TextNoWorker, true));
            return 0;
        }
        ClearQueues(units); // 0.49
        foreach (var u in units) OrderTransport(u, b, once: !chosen && IntelligenceRules.UsesBoard(WorkerLevel(u)));
        FlushUnits();
        Sink?.Send(netId, new NoticeEvent(units.Count == 1 ? $"Ein Träger geht zu: {def.Name}" : $"{units.Count} Träger gehen zu: {def.Name}", false));
        return units.Count;
    }

    /// <summary>
    /// The nearest waiting worker, else the nearest on an automatic job with empty hands. 0.44: never one employed at the
    /// building itself (its smelter would stop smelting to carry its own goods).
    /// </summary>
    Unit FreeWorkerNear(Building b, int team)
    {
        var f = b.GetFootprint();
        Unit best = null;
        double bestD = double.MaxValue;
        foreach (var u in Units.All)
        {
            if (u.Team != team || u.BoatTrip == Ashore || !Recruitable(u, idleOnly: false) || u.CarryCount > 0) continue;
            if (u.Order == UnitOrder.Work && u.Target == b.Id) continue; // 0.44: works here
            double d = f.DistanceTo(u.X, u.Z) + (u.Order == UnitOrder.Idle ? 0 : 100_000) + (u.Order == UnitOrder.Work ? 100_000 : 0);
            if (d < bestD) (best, bestD) = (u, d);
        }
        return best;
    }

    /// <summary>Makes own workers carriers or lets them do other work again (level 2 and up).</summary>
    public int SetPorters(int netId, List<long> ids, bool on)
    {
        if (ids == null || ids.Count == 0 || TooManyUnits(netId, ids)) return 0;
        int team = TeamOf(netId), n = 0;
        bool low = false;
        foreach (long id in ids.Distinct())
        {
            var u = Units.Get(id);
            if (u == null || u.Team != team || u.Kind != UnitRules.Worker) continue;
            if (on && !IntelligenceRules.UsesBoard(WorkerLevel(u)))
            {
                low = true;
                continue;
            }
            n++;
            if (on) ClearQueue(u); // 0.49
            SetPorter(u, on ? TransportRules.PlayerPorter : TransportRules.NoPorter);
            if (u.Squad != 0 && on) u.Squad = 0;
            if (u.Order != UnitOrder.Idle && u.CarryCount <= 0 && (on || u.Order == UnitOrder.Carry)) SetIdle(u);
            if (u.Order == UnitOrder.Idle) JobOf(u).NextCheck = JobTime;
        }
        FlushUnits();
        if (n > 0) Sink?.Send(netId, new NoticeEvent(on ? Plural.Text(n, "{0} Arbeiter ist jetzt Träger", "{0} Arbeiter sind jetzt Träger") : Plural.Text(n, "{0} Arbeiter macht wieder andere Arbeit", "{0} Arbeiter machen wieder andere Arbeit"), false));
        else if (low) Sink?.Send(netId, new NoticeEvent(TransportRules.TextNeedsVillage, true));
        return n;
    }

    /// <summary>The number of carriers the team wants (-1 = the village decides).</summary>
    public void SetPorterCount(int netId, int count)
    {
        if (Village == null) return;
        int team = TeamOf(netId);
        var d = (Village.RulesOf(team) ?? new WorkerRulesData { Level = IntelligenceOf(team) }).Clone();
        d.Porters = count < 0 ? null : Math.Min(count, TransportRules.MaxPorters);
        Commit(team, d);
        _transportTimer = TransportRules.ScanSeconds; // the village follows at once
    }

    void SetPorter(Unit u, byte role)
    {
        if (u.Porter == role) return;
        bool was = u.Porter != 0;
        u.Porter = role;
        JobOf(u).PorterIdleSince = JobTime;
        _unitsDirty.Add(u.Id);
        if (was != (role != 0)) PorterChanged?.Invoke(u, role != 0);
        CheckCart(u); // 0.45
    }

    // ---------------------------------------------------------------- ordered carriers

    /// <summary>The worker carries for this building (a player's order).</summary>
    void OrderTransport(Unit u, Building b, bool once)
    {
        Brain(u).PorterServed = null;
        GoCarrying(u, b, once);
    }

    /// <summary>The next trip of an ordered carrier, or the wait at the building until there is one.</summary>
    void GoCarrying(Unit u, Building b, bool once)
    {
        var br = Brain(u);
        var served = br.PorterServed ??= new HashSet<string>();
        bool loaded = u.CarryCount > 0 && u.Carry != null; // what he has in his hands goes to the store first
        string item = null;
        bool output = false, trip = !loaded && CarryTrip(b, served, CarryCapacityOf(u), out item, out output);
        Reset(u, UnitOrder.Carry);
        u.PorterAt = b.Id;
        u.PorterOnce = once;
        if (loaded)
        {
            u.Delivering = true;
            return;
        }
        if (!trip)
        {
            served.Clear();
            return;
        }
        served.Add(item);
        u.Want = item;
        if (output) u.Source = b.Id;
        else u.Target = b.Id;
    }

    /// <summary>A carry trip ended: an ordered carrier goes on, others are free.</summary>
    void EndCarry(Unit u)
    {
        var b = u.PorterAt != 0 ? Buildings.Get(u.PorterAt) : null;
        if (b == null || b.Construction != null || VillageRules.TeamOf(b) != u.Team)
        {
            SetIdle(u);
            return;
        }
        bool once = u.PorterOnce, ends = once || DoesOnce(u);
        if (ends && !CarryTrip(b, Brain(u).PorterServed, CarryCapacityOf(u), out _, out _))
        {
            if (once) SetIdle(u);
            else OrderDone(u);
            return;
        }
        GoCarrying(u, b, once);
    }

    /// <summary>
    /// The trip a building needs: first its products (the most first), then its material. Something not carried yet in this
    /// order (<paramref name="served"/>) goes in any amount, later only full loads or what stops the work.
    /// </summary>
    bool CarryTrip(Building b, HashSet<string> served, int load, out string item, out bool output)
    {
        (item, output) = (null, false);
        var def = BuildingDatabase.Get(b.Def);
        int team = VillageRules.TeamOf(b), most = 0;
        foreach (var s in b.Storage ?? new List<SlotData>())
        {
            if (s == null || s.Count <= 0 || !TransportRules.IsOutput(b, def, s.Item) || !VillageRules.CanBringIn(s.Item)) continue;
            int count = StoredCount(b, s.Item);
            if (count <= most || FreeOf(team, s.Item, fresh: false) <= 0) continue;
            if (served?.Contains(s.Item) == true && count < load && !TransportRules.OutputFull(b, def, s.Item) && !TransportRules.IsUrgent(s.Item)) continue;
            (item, output, most) = (s.Item, true, count);
        }
        if (item != null) return true;
        foreach (var c in def?.Inputs ?? new List<BuildCost>())
        {
            if (c == null || c.Amount <= 0 || string.IsNullOrEmpty(c.Item) || !InputWanted(b, c.Item)) continue;
            int need = Math.Min(InputNeed(b, c.Item), StockFor(b, c.Item));
            if (need <= 0 || StorageKey(c.Item).Key != c.Item) continue;
            if (served?.Contains(c.Item) == true && need < load && StoredCount(b, c.Item) >= TransportRules.InputBatch(b.Def, c.Item)) continue;
            item = c.Item;
            return true;
        }
        return false;
    }

    /// <summary>CarryStep of an ordered carrier without a trip: waits at the building and looks again every other second.</summary>
    void PorterWaitStep(Unit u, UnitBrain b, double dt)
    {
        var post = Buildings.Get(u.PorterAt);
        b.Timer += dt;
        if (post == null || b.Timer >= TransportRules.ScanSeconds)
        {
            b.Timer = 0;
            if (post == null || post.Construction != null || u.PorterOnce || DoesOnce(u) || CarryTrip(post, b.PorterServed, CarryCapacityOf(u), out _, out _))
            {
                EndCarry(u);
                return;
            }
        }
        if (WalkToDoor(u, b, post, post.GetFootprint(), dt) == WalkResult.Walking) return;
        StopWalking(b);
        u.Activity = UnitActivity.Idle;
        var def = BuildingDatabase.Get(post.Def);
        SetWaitReason(u, TransportRules.FullOutput(post, def) is { } full && FreeOf(u.Team, full, fresh: false) <= 0 ? WaitReasons.StoreFull : TransportRules.TextPorterFree);
    }

    // ---------------------------------------------------------------- watch

    /// <summary>Every ScanSeconds: buildings that stand still, carriers on the way, appointments and warnings.</summary>
    void TickTransport(double dt)
    {
        if (Village == null || Units == null || Buildings == null) return;
        _transportTimer += dt;
        if (_transportTimer < TransportRules.ScanSeconds) return;
        _transportTimer = 0;
        foreach (var t in _transportTeams.Values) (t.Workers, t.Porters, t.Busy) = (0, 0, 0);
        _transportServed.Clear();
        _transportCrew.Clear();
        foreach (var u in Units.All)
        {
            CheckCart(u); // 0.45: other work: the handcart goes back
            if (u.Kind != UnitRules.Worker) continue;
            if (u.Order == UnitOrder.Work) _transportCrew[u.Target] = _transportCrew.GetValueOrDefault(u.Target) + 1;
            else if (u.Order == UnitOrder.Carry)
            {
                if (u.PorterAt != 0) _transportServed.Add(u.PorterAt);
                if (u.Source != 0) _transportServed.Add(u.Source);
                if (u.Target != 0) _transportServed.Add(u.Target);
            }
            if (!IntelligenceRules.UsesBoard(WorkerLevel(u))) continue;
            var t = TransportOf(u.Team);
            t.Workers++;
            if (u.Porter == 0) continue;
            t.Porters++;
            if (u.Order != UnitOrder.Idle) t.Busy++;
        }
        Drones.Serve(_transportServed); // 0.46
        foreach (var w in _transportWaits.Values) w.Served = true; // still standing still? set again below
        var stuck = new List<(Building B, TransportWait W)>();
        foreach (var b in Buildings.All)
        {
            var def = BuildingDatabase.Get(b.Def);
            if (!TransportRules.Applies(def) || b.Construction != null || b.Off || DefenseRules.Wrecked(b)) continue;
            int team = VillageRules.TeamOf(b);
            var need = TransportRules.StateOf(b, def, StockOf(team), out string item);
            if (need == TransportNeed.None || need == TransportNeed.InputEmpty && _transportCrew.GetValueOrDefault(b.Id) == 0) continue;
            if (need == TransportNeed.OutputFull && FreeOf(team, item, fresh: false) <= 0 || RulePaused(team, b.Def)) continue; // the store is the problem
            if (!_transportWaits.TryGetValue(b.Id, out var w)) _transportWaits[b.Id] = w = new TransportWait { Since = JobTime, Need = need };
            else if (w.Need != need) (w.Need, w.Since) = (need, JobTime);
            w.Item = item;
            w.Served = _transportServed.Contains(b.Id);
            if (w.Served) w.Since = JobTime;
            else stuck.Add((b, w));
        }
        foreach (long id in _transportWaits.Keys.ToList())
        {
            var w = _transportWaits[id];
            if (!w.Served) continue;
            w.Since = JobTime;
            if (JobTime - w.WarnedAt > TransportRules.WarnAgainSeconds) _transportWaits.Remove(id);
        }
        foreach (var t in Village.Teams.ToList()) AppointPorters(t.Team, stuck);
        foreach (var (b, w) in stuck) WarnTransport(b, w);
    }

    /// <summary>0.49: "how many of this item does the team have", one delegate per team instead of one per building and look.</summary>
    Func<string, int> StockOf(int team)
    {
        if (!_stockOf.TryGetValue(team, out var f)) _stockOf[team] = f = i => Village.Count(team, i);
        return f;
    }

    readonly Dictionary<int, Func<string, int>> _stockOf = new();

    TransportTeam TransportOf(int team)
    {
        if (!_transportTeams.TryGetValue(team, out var t)) _transportTeams[team] = t = new TransportTeam();
        return t;
    }

    /// <summary>Keeps the number of carriers the player set; else takes a worker from his automatic job for a building that stands still and gets no carrier.</summary>
    void AppointPorters(int team, List<(Building B, TransportWait W)> stuck)
    {
        if (!_transportTeams.TryGetValue(team, out var t) || t.Workers == 0) return;
        int quota = PorterQuota(team, t.Workers);
        bool fixedCount = Village.RulesOf(team)?.Porters != null || LimitOf(team, JobCategory.Transport, least: true) > 0;
        bool changed = false;
        if (t.Porters > quota)
            foreach (var u in Units.All)
            {
                if (t.Porters <= quota) break;
                if (u.Team != team || u.Porter != TransportRules.VillagePorter || u.CarryCount > 0) continue;
                SetPorter(u, TransportRules.NoPorter);
                if (u.Order == UnitOrder.Carry && u.PorterAt == 0) SetIdle(u);
                t.Porters--;
                changed = true;
            }
        int want = fixedCount ? quota - t.Porters : 0;
        if (!fixedCount)
        {
            foreach (var (b, w) in stuck)
                if (VillageRules.TeamOf(b) == team && JobTime - w.Since >= TransportRules.ScanSeconds * 2 && StoreInReach(b)) want++;
            want = Math.Min(want - (t.Porters - t.Busy), quota - t.Porters); // the free carriers go first
        }
        var near = want > 0 ? stuck.FirstOrDefault(s => VillageRules.TeamOf(s.B) == team && StoreInReach(s.B)).B : null;
        // 0.45: the count set by the player, nothing stands still: who is near a store (the first worker of the list could stand
        // too far away for any job, JobRules.MaxJobDistance, and held the place idle).
        List<Footprint> stores = null;
        if (want > 0 && near == null)
            stores = Buildings.All.Where(b => VillageRules.TeamOf(b) == team && IsDropOff(b)).Select(b => b.GetFootprint()).ToList();
        double Distance(Unit u) => near != null ? near.GetFootprint().DistanceTo(u.X, u.Z) : stores?.Count > 0 ? stores.Min(f => f.DistanceTo(u.X, u.Z)) : 0;
        for (want = Math.Min(want, 8); want > 0; want--) // a few per scan keep big villages cheap
        {
            Unit best = null;
            double bestScore = double.MaxValue;
            foreach (var u in Units.All)
            {
                if (u.Team != team || u.Porter != 0 || u.Squad != 0 || u.BoatTrip == Ashore || !Recruitable(u, idleOnly: false) || u.CarryCount > 0 || JobHeld(u)) continue;
                if (!IntelligenceRules.UsesBoard(WorkerLevel(u)) || JobOf(u).PinnedUntil > JobTime) continue;
                // Idle first, then whoever stands at a blocked workplace, then gatherers, then the others; near before far.
                bool blocked = u.Order == UnitOrder.Work && stuck.Any(s => s.B.Id == u.Target && s.W.Need == TransportNeed.OutputFull);
                double score = (u.Order == UnitOrder.Idle ? 0 : blocked ? 1 : u.Order == UnitOrder.Gather ? 2 : 3) * 10_000 + Distance(u);
                if (score < bestScore) (best, bestScore) = (u, score);
            }
            if (best == null) break;
            SetPorter(best, TransportRules.VillagePorter);
            t.Porters++;
            if (best.Order != UnitOrder.Idle) SetIdle(best);
            JobOf(best).NextCheck = JobTime;
            changed = true;
        }
        if (changed) FlushUnits();
    }

    bool StoreInReach(Building b) => TransportRules.StoreDistance(Buildings.All, b) <= TransportRules.MaxStoreDistance;

    void WarnTransport(Building b, TransportWait w)
    {
        if (JobTime - w.Since < TransportRules.WarnAfterSeconds || JobTime - w.WarnedAt < TransportRules.WarnAgainSeconds) return;
        int team = VillageRules.TeamOf(b);
        var t = TransportOf(team);
        if (JobTime - t.WarnedAt < TransportRules.WarnPauseSeconds) return;
        w.WarnedAt = t.WarnedAt = JobTime;
        TeamNotice(team, TransportRules.Warning(BuildingDatabase.Get(b.Def).Name, w.Need, w.Item, IntelligenceOf(team), t.Porters, PorterQuota(team, t.Workers), TransportRules.StoreDistance(Buildings.All, b)));
        TransportWarned?.Invoke(b, w.Need, w.Item);
    }
}
