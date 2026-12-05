using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.11 contract between the village (agent V) and the worker units (agent W).
// Agent W owns this file and replaces the stub bodies; agent V only calls these members.
//
// Worker units (roadmap stage 31). The authority owns the UnitStore and runs every worker in
// Tick: walking along NavSearch paths (Godot-free A*, the same rules as the hero: trees, rocks,
// buildings, deep water, steep slopes), chopping and mining with the node rules of the hero
// (WorldChanges.Harvest, StrikeDrops; one unit per StrikeCycle with tool power 1), carrying up to
// UnitRules.CarryCapacity to the nearest drop-off (IsDropOff) and VillageDeposit, working on
// construction sites (AddBuildWork once a second) and hauling piles. Clients see the units through
// UnitUpsertEvent (order, load, target), UnitMovesEvent (positions every UnitSyncInterval) and the
// snapshot; orders arrive as UnitOrderCommand and are checked here (own team, valid target).
public sealed partial class GameAuthority
{
    /// <summary>Seconds between two UnitMovesEvents.</summary>
    public const double UnitSyncInterval = 0.2;
    /// <summary>Path searches started per tick at most (the others wait a tick).</summary>
    const int UnitSearchesPerTick = 3;
    /// <summary>Expansions per unit path search.</summary>
    const int UnitSearchBudget = 8000;
    const double UnitWaypointReach = 0.3;

    public const string TextNotYourUnit = "Diese Einheit gehört dir nicht";

    /// <summary>Worker units (the session's store; saved in entities/units.json by the owner of the world).</summary>
    public UnitStore Units { get; set; } = new();
    /// <summary>Accept DebugSpawnWorkersCommand (scripted tests only).</summary>
    public bool AllowDebugCommands { get; set; }

    // Test hooks: replace the village rules for workers (null = IsDropOff, IsConstructionSite, VillageDeposit, AddBuildWork).
    public Func<Building, bool> DropOffOverride { get; set; }
    public Func<Building, bool> ConstructionSiteOverride { get; set; }
    public Func<int, string, int, int> DepositOverride { get; set; }
    public Func<long, double, bool> BuildWorkOverride { get; set; }
    /// <summary>A worker unloaded at a drop-off: unit, item, offered count, accepted count (tests, logs).</summary>
    public event Action<Unit, string, int, int> UnitDeposited;
    /// <summary>A worker added build work to a site: unit, building id, finished (tests, logs).</summary>
    public event Action<Unit, long, bool> UnitBuilt;

    sealed class UnitBrain
    {
        public List<NavPoint> Path;
        public int PathIndex;
        public double GoalX, GoalZ;
        public bool HasGoal;
        public int Tries;
        public double Timer;
        public double Wait;
        public double Stuck;
        public double ProgressX, ProgressZ;
        public readonly HashSet<ResourceId> Skip = new();
        public UnitPose? Sent;
    }

    readonly Dictionary<long, UnitBrain> _brains = new();
    readonly HashSet<long> _unitsDirty = new();
    double _unitSync;
    int _unitSearches;

    /// <summary>Spawns a worker unit of a team at a world position (e.g. trained by the town centre); returns its id or 0.</summary>
    public long SpawnWorker(int team, double x, double z)
    {
        if (!double.IsFinite(x) || !double.IsFinite(z)) return 0;
        var (fx, fz) = FreeSpot(x, z);
        var u = Units.Add(new Unit { Team = team, Kind = UnitRules.Worker, X = fx, Z = fz, GoalX = fx, GoalZ = fz });
        Sink?.Broadcast(new UnitUpsertEvent(u.Clone()));
        return u.Id;
    }

    /// <summary>Number of living worker units of a team (population display, limits).</summary>
    public int WorkerCount(int team) => Units.All.Count(u => u.Team == team && u.Kind == UnitRules.Worker);

    bool HandleUnits(int netId, GameCommand command)
    {
        switch (command)
        {
            case UnitOrderCommand c:
                OrderUnits(netId, c);
                return true;
            case DebugSpawnWorkersCommand d:
                if (!AllowDebugCommands || !double.IsFinite(d.X) || !double.IsFinite(d.Z)) return true;
                for (int i = 0; i < Math.Clamp(d.Count, 1, 10); i++)
                {
                    var (ox, oz) = UnitRules.FormationOffset(i, Math.Clamp(d.Count, 1, 10));
                    SpawnWorker(TeamOf(netId), d.X + ox * 1.4, d.Z + oz * 1.4);
                }
                return true;
        }
        return false;
    }

    /// <summary>Checks and applies an order; returns the number of units that took it (0 = refused).</summary>
    public int OrderUnits(int netId, UnitOrderCommand c)
    {
        if (c?.Units == null || c.Units.Count == 0 || c.Units.Count > UnitRules.MaxOrderUnits) return 0;
        int team = TeamOf(netId);
        var units = c.Units.Distinct().Select(Units.Get).Where(u => u != null && u.Team == team).ToList();
        if (units.Count == 0)
        {
            if (c.Units.Any(id => Units.Get(id) != null)) Sink?.Send(netId, new NoticeEvent(TextNotYourUnit, true));
            return 0;
        }
        switch (c.Order)
        {
            case UnitOrder.Idle:
                foreach (var u in units) SetIdle(u);
                break;
            case UnitOrder.Move:
                if (!double.IsFinite(c.X) || !double.IsFinite(c.Z)) return 0;
                for (int i = 0; i < units.Count; i++)
                {
                    var (ox, oz) = UnitRules.FormationOffset(i, units.Count);
                    var u = units[i];
                    Reset(u, UnitOrder.Move);
                    u.GoalX = c.X + ox;
                    u.GoalZ = c.Z + oz;
                }
                break;
            case UnitOrder.Gather:
            {
                if (c.Node is not { } id || !Nodes.TryGet(id, out var facts) || Changes.IsDepleted(id)) return 0;
                // Two workers per node: the clicked one first, then the nearest of the same kind around it.
                var nodes = new List<(ResourceId Id, NodeFacts Facts)> { (id, facts) };
                int want = (units.Count + 1) / 2;
                if (want > 1)
                {
                    nodes.AddRange(Nodes.Near(facts.X, facts.Z, UnitRules.NextNodeRadius)
                        .Where(n => n.Id != id && n.Id.Kind == id.Kind && n.Facts.Def != null && !Changes.IsDepleted(n.Id))
                        .OrderBy(n => Dist(n.Facts.X, n.Facts.Z, facts.X, facts.Z))
                        .Take(want - 1));
                }
                for (int i = 0; i < units.Count; i++)
                {
                    var u = units[i];
                    var n = nodes[(i / 2) % nodes.Count];
                    Reset(u, UnitOrder.Gather);
                    u.Node = n.Id;
                    u.GatherKind = id.Kind;
                    u.GoalX = n.Facts.X;
                    u.GoalZ = n.Facts.Z;
                    if (u.Carry != null && !CarriesYieldOf(u, n.Facts.Def)) u.Delivering = true; // other load first
                }
                break;
            }
            case UnitOrder.Build:
            {
                var b = Buildings.Get(c.Target);
                if (b == null) return 0;
                if (!SiteCheck(b))
                {
                    // A finished building: the workers walk next to it.
                    var f = b.GetFootprint();
                    for (int i = 0; i < units.Count; i++)
                    {
                        var (ox, oz) = UnitRules.FormationOffset(i, units.Count);
                        var (sx, sz) = StandAt(units[i], f);
                        Reset(units[i], UnitOrder.Move);
                        units[i].GoalX = sx + ox * 0.5;
                        units[i].GoalZ = sz + oz * 0.5;
                    }
                    break;
                }
                foreach (var u in units)
                {
                    Reset(u, UnitOrder.Build);
                    u.Target = b.Id;
                }
                break;
            }
            case UnitOrder.Haul:
            {
                var pile = Piles.Get(c.Target);
                if (pile == null) return 0;
                foreach (var u in units)
                {
                    Reset(u, UnitOrder.Haul);
                    u.Target = pile.Id;
                    u.GoalX = pile.X;
                    u.GoalZ = pile.Z;
                    if (u.CarryCount > 0) u.Delivering = true;
                }
                break;
            }
            default:
                return 0;
        }
        FlushUnits();
        return units.Count;
    }

    void Reset(Unit u, UnitOrder order)
    {
        u.Order = order;
        u.Node = null;
        u.Target = 0;
        u.Delivering = false;
        u.NoDropOff = false;
        var b = Brain(u);
        b.HasGoal = false;
        b.Path = null;
        b.Timer = 0;
        b.Wait = 0;
        b.Skip.Clear();
        _unitsDirty.Add(u.Id);
    }

    void SetIdle(Unit u)
    {
        Reset(u, UnitOrder.Idle);
        u.Activity = UnitActivity.Idle;
    }

    UnitBrain Brain(Unit u)
    {
        if (!_brains.TryGetValue(u.Id, out var b)) _brains[u.Id] = b = new UnitBrain();
        return b;
    }

    // ---------------------------------------------------------------- tick

    void TickUnits(double dt)
    {
        if (Units.Count == 0) return;
        _unitSearches = 0;
        foreach (var u in Units.All.ToList())
        {
            var b = Brain(u);
            u.VX = u.VZ = 0f;
            double x0 = u.X, z0 = u.Z;
            if (b.Wait > 0) b.Wait -= dt;
            switch (u.Order)
            {
                case UnitOrder.Move:
                    var r = Walk(u, b, u.GoalX, u.GoalZ, 0.25, dt);
                    if (r != WalkResult.Walking) SetIdle(u);
                    break;
                case UnitOrder.Gather:
                    GatherStep(u, b, dt);
                    break;
                case UnitOrder.Build:
                    BuildStep(u, b, dt);
                    break;
                case UnitOrder.Haul:
                    HaulStep(u, b, dt);
                    break;
                default:
                    u.Activity = UnitActivity.Idle;
                    break;
            }
            if (dt > 0)
            {
                u.VX = (float)((u.X - x0) / dt);
                u.VZ = (float)((u.Z - z0) / dt);
            }
        }
        SeparateUnits(dt);
        FlushUnits();
        _unitSync += dt;
        if (_unitSync >= UnitSyncInterval)
        {
            _unitSync = 0;
            SendUnitMoves();
        }
    }

    void FlushUnits()
    {
        if (_unitsDirty.Count == 0) return;
        foreach (long id in _unitsDirty.ToList())
        {
            var u = Units.Get(id);
            if (u == null) continue;
            Units.Touch(u);
            Sink?.Broadcast(new UnitUpsertEvent(u.Clone()));
        }
        _unitsDirty.Clear();
    }

    void SendUnitMoves()
    {
        List<UnitPose> poses = null;
        foreach (var u in Units.All)
        {
            var b = Brain(u);
            var pose = new UnitPose(u.Id, Math.Round(u.X, 3), Math.Round(u.Z, 3), u.Facing, u.VX, u.VZ, u.Activity);
            if (b.Sent is { } s && Math.Abs(s.X - pose.X) < 0.01 && Math.Abs(s.Z - pose.Z) < 0.01 && s.Activity == pose.Activity
                && Math.Abs(s.Facing - pose.Facing) < 0.05f && (s.VX != 0 || s.VZ != 0) == (pose.VX != 0 || pose.VZ != 0)) continue;
            b.Sent = pose;
            (poses ??= new List<UnitPose>()).Add(pose);
        }
        if (poses != null) Sink?.Broadcast(new UnitMovesEvent(poses));
    }

    // ---------------------------------------------------------------- jobs

    void GatherStep(Unit u, UnitBrain b, double dt)
    {
        if (u.Delivering || u.CarryCount >= UnitRules.CarryCapacity)
        {
            if (DeliverStep(u, b, dt)) b.HasGoal = false;
            return;
        }
        if (u.Node is not { } id || !Nodes.TryGet(id, out var facts) || facts.Def == null || Changes.IsDepleted(id))
        {
            if (!NextNode(u, b))
            {
                if (u.CarryCount > 0) Mark(u, () => u.Delivering = true);
                else SetIdle(u);
            }
            return;
        }
        double reach = UnitRules.Radius + facts.ReachRadius + Balancing.Current.GatherReach;
        if (Dist(u.X, u.Z, facts.X, facts.Z) <= reach)
        {
            StopWalking(b);
            u.Activity = UnitActivity.Work;
            Face(u, facts.X - u.X, facts.Z - u.Z);
            b.Timer += dt;
            double cycle = StrikeCycle(facts.Def, null);
            if (b.Timer >= cycle)
            {
                b.Timer -= cycle;
                UnitStrike(u, id, facts);
            }
            return;
        }
        b.Timer = 0;
        var (sx, sz) = StandNear(u, facts.X, facts.Z, facts.ReachRadius + UnitRules.Radius + 0.3);
        if (Walk(u, b, sx, sz, 0.2, dt) == WalkResult.Failed)
        {
            b.Skip.Add(id); // unreachable: the next one
            Mark(u, () => u.Node = null);
        }
    }

    void UnitStrike(Unit u, ResourceId id, NodeFacts node)
    {
        double before = Changes.UnitsLeft(id, node.MaxUnits, node.RegenPerHour);
        int taken = Changes.Harvest(id, node.MaxUnits, node.RegenPerHour, 1);
        if (taken <= 0)
        {
            Mark(u, () => u.Node = null);
            return;
        }
        bool depleted = Changes.IsDepleted(id);
        var drops = StrikeDrops(Changes.Seed, id, node.Def, Changes.Now, before, taken, depleted);
        Changes.TryGet(id, out var state);
        var fx = !depleted ? NodeFx.Strike : id.Kind == ResourceKind.Tree ? NodeFx.Felled : NodeFx.Depleted;
        Sink?.Broadcast(new NodeChangedEvent(id, state, 0, fx, u.X, u.Z));
        if (depleted) Events?.Publish(new NodeDepleted(0, id, node.Def.Id, id.Kind == ResourceKind.Tree));

        // The load: the main yield (the first per-unit drop); everything else lands on a pile at the node.
        string main = node.Def.PerUnit?.FirstOrDefault()?.Item;
        var overflow = new List<ItemStack>();
        foreach (var d in drops)
        {
            int put = 0;
            if (d.Item == main && (u.Carry == null || u.Carry == d.Item))
            {
                put = Math.Min(d.Count, UnitRules.CarryCapacity - u.CarryCount);
                if (put > 0)
                {
                    u.Carry = d.Item;
                    u.CarryCount += put;
                }
            }
            if (d.Count - put > 0) overflow.Add(new ItemStack(d.Item, d.Count - put));
        }
        if (overflow.Count > 0)
        {
            double dx = u.X - node.X, dz = u.Z - node.Z, len = Math.Max(1e-3, Math.Sqrt(dx * dx + dz * dz));
            double off = node.ReachRadius + 0.35;
            var pile = Piles.Drop(node.X + dx / len * off, node.Z + dz / len * off, overflow);
            if (pile != null) Sink?.Broadcast(new PileUpsertEvent(pile.Clone(), 0));
        }
        _unitsDirty.Add(u.Id);
    }

    bool CarriesYieldOf(Unit u, ResourceDef def) => u.Carry != null && u.Carry == def?.PerUnit?.FirstOrDefault()?.Item;

    /// <summary>The nearest node of the gathered kind around the work area; false if there is none.</summary>
    bool NextNode(Unit u, UnitBrain b)
    {
        double best = double.MaxValue;
        ResourceId? found = null;
        NodeFacts ff = default;
        foreach (var (id, f) in Nodes.Near(u.GoalX, u.GoalZ, UnitRules.NextNodeRadius))
        {
            if (id.Kind != u.GatherKind || f.Def == null || Changes.IsDepleted(id) || b.Skip.Contains(id)) continue;
            if (u.Carry != null && !CarriesYieldOf(u, f.Def)) continue;
            // Prefer nodes nobody works on yet (a little), then the closest.
            double d = Dist(u.X, u.Z, f.X, f.Z) + Units.All.Count(o => o.Id != u.Id && o.Node == id) * 6.0;
            if (d < best)
            {
                best = d;
                found = id;
                ff = f;
            }
        }
        if (found == null) return false;
        Mark(u, () =>
        {
            u.Node = found;
            u.GoalX = ff.X;
            u.GoalZ = ff.Z;
        });
        b.HasGoal = false;
        return true;
    }

    /// <summary>Walks to the nearest drop-off and unloads; true when the load is gone.</summary>
    bool DeliverStep(Unit u, UnitBrain b, double dt)
    {
        if (u.CarryCount <= 0 || u.Carry == null)
        {
            Mark(u, () =>
            {
                u.Carry = null;
                u.CarryCount = 0;
                u.Delivering = false;
            });
            return true;
        }
        if (!u.Delivering) Mark(u, () => u.Delivering = true);
        if (b.Wait > 0)
        {
            u.Activity = UnitActivity.Idle;
            return false;
        }
        var drop = NearestBuilding(u, DropOffCheck, double.MaxValue);
        if (drop == null)
        {
            if (!u.NoDropOff) Mark(u, () => u.NoDropOff = true);
            u.Activity = UnitActivity.Idle;
            StopWalking(b);
            b.Wait = 1.0; // look again in a second
            return false;
        }
        if (u.NoDropOff) Mark(u, () => u.NoDropOff = false);
        var f = drop.GetFootprint();
        if (f.DistanceTo(u.X, u.Z) <= UnitRules.BuildingReach)
        {
            StopWalking(b);
            u.Activity = UnitActivity.Idle;
            Face(u, f.CenterX - u.X, f.CenterZ - u.Z);
            string item = u.Carry;
            int offered = u.CarryCount;
            int accepted = Math.Clamp(Deposit(u.Team, item, offered), 0, offered);
            UnitDeposited?.Invoke(u, item, offered, accepted);
            Mark(u, () =>
            {
                u.CarryCount -= accepted;
                if (u.CarryCount <= 0)
                {
                    u.Carry = null;
                    u.CarryCount = 0;
                    u.Delivering = false;
                }
            });
            if (u.CarryCount > 0) b.Wait = 2.0; // the stockpile took less: try again later
            return u.CarryCount == 0;
        }
        var (sx, sz) = StandAt(u, f);
        if (Walk(u, b, sx, sz, 0.2, dt) == WalkResult.Failed)
        {
            Mark(u, () => u.NoDropOff = true);
            b.Wait = 3.0;
        }
        return false;
    }

    void BuildStep(Unit u, UnitBrain b, double dt)
    {
        var site = Buildings.Get(u.Target);
        if (site == null || !SiteCheck(site))
        {
            var next = NearestBuilding(u, SiteCheck, UnitRules.NextSiteRadius);
            if (next == null) SetIdle(u);
            else
            {
                Mark(u, () => u.Target = next.Id);
                b.HasGoal = false;
                b.Timer = 0;
            }
            return;
        }
        var f = site.GetFootprint();
        if (f.DistanceTo(u.X, u.Z) <= UnitRules.BuildingReach)
        {
            StopWalking(b);
            u.Activity = UnitActivity.Work;
            Face(u, f.CenterX - u.X, f.CenterZ - u.Z);
            b.Timer += dt;
            if (b.Timer >= 1.0)
            {
                b.Timer -= 1.0;
                bool done = BuildWork(site.Id, UnitRules.BuildWorkPerSecond);
                UnitBuilt?.Invoke(u, site.Id, done);
            }
            return;
        }
        b.Timer = 0;
        var (sx, sz) = StandAt(u, f);
        if (Walk(u, b, sx, sz, 0.2, dt) == WalkResult.Failed) SetIdle(u);
    }

    void HaulStep(Unit u, UnitBrain b, double dt)
    {
        var pile = Piles.Get(u.Target);
        if (u.Delivering || u.CarryCount >= UnitRules.CarryCapacity)
        {
            if (DeliverStep(u, b, dt) && pile == null) SetIdle(u);
            return;
        }
        if (pile == null)
        {
            if (u.CarryCount > 0) Mark(u, () => u.Delivering = true);
            else SetIdle(u);
            return;
        }
        double reach = Balancing.Current.PickupRadius;
        if (Dist(u.X, u.Z, pile.X, pile.Z) <= reach)
        {
            StopWalking(b);
            TakeFromPile(u, pile);
            Mark(u, () => u.Delivering = u.CarryCount > 0);
            if (u.CarryCount == 0) SetIdle(u); // nothing it can carry
            return;
        }
        if (Walk(u, b, pile.X, pile.Z, reach * 0.6, dt) == WalkResult.Failed) SetIdle(u);
    }

    void TakeFromPile(Unit u, ItemPile pile)
    {
        var entry = pile.Items?.FirstOrDefault(e => e != null && e.Count > 0 && (u.Carry == null || e.Item == u.Carry));
        if (entry == null) return;
        int n = Math.Min(entry.Count, UnitRules.CarryCapacity - u.CarryCount);
        if (n <= 0) return;
        u.Carry = entry.Item;
        u.CarryCount += n;
        var rest = pile.Clone();
        rest.Items = pile.Items.Where(e => e != null).Select(e => new SlotData { Slot = e.Slot, Item = e.Item, Count = e.Count }).ToList();
        rest.Items.First(e => e.Item == entry.Item && e.Count > 0).Count -= n;
        rest.Items.RemoveAll(e => e.Count <= 0);
        if (rest.Items.Count == 0)
        {
            Piles.Remove(pile.Id);
            Sink?.Broadcast(new PileRemovedEvent(pile.Id));
        }
        else
        {
            var stored = Piles.Upsert(rest);
            if (stored != null) Sink?.Broadcast(new PileUpsertEvent(stored.Clone(), 0));
        }
        _unitsDirty.Add(u.Id);
    }

    // ---------------------------------------------------------------- village rules (with test hooks)

    bool DropOffCheck(Building b) => DropOffOverride?.Invoke(b) ?? IsDropOff(b);
    bool SiteCheck(Building b) => ConstructionSiteOverride?.Invoke(b) ?? IsConstructionSite(b);
    int Deposit(int team, string item, int count) => DepositOverride?.Invoke(team, item, count) ?? VillageDeposit(team, item, count);
    bool BuildWork(long id, double seconds) => BuildWorkOverride?.Invoke(id, seconds) ?? AddBuildWork(id, seconds);

    Building NearestBuilding(Unit u, Func<Building, bool> test, double maxDistance)
    {
        Building best = null;
        double bestD = maxDistance;
        foreach (var b in Buildings.All)
        {
            if (!test(b)) continue;
            double d = b.GetFootprint().DistanceTo(u.X, u.Z);
            if (d < bestD)
            {
                bestD = d;
                best = b;
            }
        }
        return best;
    }

    // ---------------------------------------------------------------- walking

    enum WalkResult { Walking, Arrived, Failed }

    /// <summary>One step towards (x, z) along a path; Arrived within <paramref name="reach"/>.</summary>
    WalkResult Walk(Unit u, UnitBrain b, double x, double z, double reach, double dt)
    {
        if (Dist(u.X, u.Z, x, z) <= reach)
        {
            StopWalking(b);
            u.Activity = UnitActivity.Idle;
            return WalkResult.Arrived;
        }
        if (!b.HasGoal || Dist(b.GoalX, b.GoalZ, x, z) > 0.5)
        {
            b.HasGoal = true;
            b.GoalX = x;
            b.GoalZ = z;
            b.Path = null;
            b.Tries = 0;
            b.Stuck = 0;
        }
        if (b.Path == null)
        {
            if (_unitSearches >= UnitSearchesPerTick)
            {
                u.Activity = UnitActivity.Idle;
                return WalkResult.Walking; // next tick
            }
            _unitSearches++;
            if (++b.Tries > 3) return Fail(u, b);
            var nav = UnitNav(u.X, u.Z, x, z);
            var s = NavSearch.Run(nav, u.X, u.Z, nav.Ground(u.X, u.Z), 0, false, x, z, 0, UnitSearchBudget);
            if (s.Path.Count == 0) return Fail(u, b);
            b.Path = s.Path;
            b.PathIndex = 0;
            b.ProgressX = u.X;
            b.ProgressZ = u.Z;
            b.Stuck = 0;
        }
        // Follow the waypoints.
        double step = UnitRules.Speed * dt;
        while (step > 1e-6 && b.Path != null)
        {
            var w = b.Path[b.PathIndex];
            double dx = w.X - u.X, dz = w.Z - u.Z, d = Math.Sqrt(dx * dx + dz * dz);
            bool last = b.PathIndex == b.Path.Count - 1;
            if (d <= (last ? 0.05 : UnitWaypointReach))
            {
                if (!last)
                {
                    b.PathIndex++;
                    continue;
                }
                // End of the path but not within reach (partial path): search again.
                b.Path = null;
                break;
            }
            double move = Math.Min(step, d);
            u.X += dx / d * move;
            u.Z += dz / d * move;
            Face(u, dx, dz);
            step -= move;
        }
        u.Activity = UnitActivity.Walk;
        // Stuck (pushed around, blocked by a new building): search again after a while.
        b.Stuck += dt;
        if (b.Stuck > 2.0)
        {
            if (Dist(u.X, u.Z, b.ProgressX, b.ProgressZ) < 1.0) b.Path = null;
            b.Stuck = 0;
            b.ProgressX = u.X;
            b.ProgressZ = u.Z;
        }
        return Dist(u.X, u.Z, x, z) <= reach ? WalkResult.Arrived : WalkResult.Walking;
    }

    WalkResult Fail(Unit u, UnitBrain b)
    {
        StopWalking(b);
        u.Activity = UnitActivity.Idle;
        return WalkResult.Failed;
    }

    static void StopWalking(UnitBrain b)
    {
        b.HasGoal = false;
        b.Path = null;
    }

    /// <summary>Pathfinding world of the authority: terrain heights, present trees and rocks (spatial hash), buildings.</summary>
    NavWorld UnitNav(double ax, double az, double bx, double bz)
    {
        double cx = (ax + bx) * 0.5, cz = (az + bz) * 0.5;
        double r = Dist(ax, az, bx, bz) * 0.5 + NavSearch.Margin * NavSearch.Cell + 2;
        r = Math.Min(r, NavSearch.MaxSide * NavSearch.Cell);
        var hash = new Dictionary<(long, long), List<(double X, double Z, double R)>>();
        foreach (var (id, f) in Nodes.Near(cx, cz, r))
        {
            if (Changes.IsDepleted(id)) continue;
            var key = ((long)Math.Floor(f.X / 4), (long)Math.Floor(f.Z / 4));
            if (!hash.TryGetValue(key, out var list)) hash[key] = list = new List<(double, double, double)>();
            list.Add((f.X, f.Z, f.ReachRadius));
        }
        var ground = GroundAt ?? ((_, _) => 1f);
        return new NavWorld
        {
            Ground = ground,
            Natural = (x, z, rad) =>
            {
                long kx = (long)Math.Floor(x / 4), kz = (long)Math.Floor(z / 4);
                for (long gz = kz - 1; gz <= kz + 1; gz++)
                for (long gx = kx - 1; gx <= kx + 1; gx++)
                {
                    if (!hash.TryGetValue((gx, gz), out var list)) continue;
                    foreach (var c in list)
                    {
                        double dx = x - c.X, dz = z - c.Z, min = rad + c.R;
                        if (dx * dx + dz * dz < min * min) return true;
                    }
                }
                return false;
            },
            Buildings = Buildings,
            Radius = UnitRules.Radius,
            WaterLevel = WaterLevel,
        };
    }

    /// <summary>A free spot at or near (x, z) (no trunk, rock or building), searched in rings.</summary>
    (double X, double Z) FreeSpot(double x, double z)
    {
        var nav = UnitNav(x, z, x, z);
        for (int ring = 0; ring < 8; ring++)
        {
            int n = ring == 0 ? 1 : ring * 8;
            for (int i = 0; i < n; i++)
            {
                double a = i * Math.Tau / n, d = ring * 0.6;
                double px = x + Math.Cos(a) * d, pz = z + Math.Sin(a) * d;
                if (nav.Natural(px, pz, UnitRules.Radius)) continue;
                if (Buildings.All.Any(b => b.GetFootprint().DistanceTo(px, pz) < UnitRules.Radius && !LevelRules.IsWalkable(BuildingDatabase.Get(b.Def)))) continue;
                return (px, pz);
            }
        }
        return (x, z);
    }

    /// <summary>The point at <paramref name="distance"/> from (x, z) on the unit's side.</summary>
    static (double X, double Z) StandNear(Unit u, double x, double z, double distance)
    {
        double dx = u.X - x, dz = u.Z - z, d = Math.Sqrt(dx * dx + dz * dz);
        if (d < 1e-3) (dx, dz, d) = (0, 1, 1);
        return (x + dx / d * distance, z + dz / d * distance);
    }

    /// <summary>The closest point beside a footprint (on the unit's side).</summary>
    static (double X, double Z) StandAt(Unit u, Footprint f)
    {
        double cx = Math.Clamp(u.X, f.X0, f.X1), cz = Math.Clamp(u.Z, f.Z0, f.Z1);
        double ux = u.X - cx, uz = u.Z - cz, d = Math.Sqrt(ux * ux + uz * uz);
        if (d < 1e-3)
        {
            ux = u.X - f.CenterX;
            uz = u.Z - f.CenterZ;
            d = Math.Max(1e-3, Math.Sqrt(ux * ux + uz * uz));
        }
        double stand = UnitRules.Radius + 0.45;
        return (cx + ux / d * stand, cz + uz / d * stand);
    }

    /// <summary>Units standing too close are pushed apart a little (no hard blocking).</summary>
    void SeparateUnits(double dt)
    {
        if (Units.Count < 2 || Units.Count > 400) return;
        var all = Units.All.ToList();
        double min = UnitRules.Radius * 2 + 0.1, push = 1.2 * dt;
        for (int i = 0; i < all.Count; i++)
        for (int j = i + 1; j < all.Count; j++)
        {
            Unit a = all[i], c = all[j];
            double dx = c.X - a.X, dz = c.Z - a.Z, d2 = dx * dx + dz * dz;
            if (d2 >= min * min) continue;
            double d = Math.Sqrt(d2);
            if (d < 1e-4) (dx, dz, d) = ((a.Id - c.Id) % 2 == 0 ? 1 : -1, 0.5, 1.1);
            double m = Math.Min(push, (min - d) * 0.5);
            // Working units stand their ground; walking ones step aside.
            double wa = a.Activity == UnitActivity.Work ? 0.2 : 1, wc = c.Activity == UnitActivity.Work ? 0.2 : 1;
            a.X -= dx / d * m * wa;
            a.Z -= dz / d * m * wa;
            c.X += dx / d * m * wc;
            c.Z += dz / d * m * wc;
        }
    }

    static void Face(Unit u, double dx, double dz)
    {
        if (dx * dx + dz * dz > 1e-6) u.Facing = (float)Math.Atan2(-dx, -dz);
    }

    void Mark(Unit u, Action change)
    {
        change();
        _unitsDirty.Add(u.Id);
    }

    static double Dist(double ax, double az, double bx, double bz)
    {
        double dx = ax - bx, dz = az - bz;
        return Math.Sqrt(dx * dx + dz * dz);
    }

    void AddUnits(WorldSnapshot snapshot)
    {
        foreach (var u in Units.All.OrderBy(u => u.Id)) snapshot.Units.Add(u.Clone());
    }
}
