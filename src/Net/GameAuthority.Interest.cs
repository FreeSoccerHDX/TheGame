using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.Net;

// 0.20 network interest management (NetInterest.cs; docs/MULTIPLAYER.md "Interesse").
//
// The network server (NetServer) starts an interest area for every guest with JoinSnapshot (the join
// snapshot then holds node states, piles and units of that area only) and asks ScopeOf/Wants before it
// hands a broadcast to a guest. TickInterest moves the areas with the heroes and sends an InterestEvent
// with the full content of every region that came in (removals included: the client replaces what it had
// there) and the list of regions that went out (the client forgets their piles and units).
//
// Buildings: all of them stay known to every client (snapshot and placements/removals go to everybody):
// the map (M), research requirements, navigation and power need them. A BuildingUpsertEvent goes to
// everybody when the building's coarse key (NetInterest.CoarseKey: type, place, team, level, site/upgrade
// state) changed, otherwise (storage, machine, crafting, food, damage, garrison) only to the area; a region
// that comes in brings its buildings fresh. Terrain edits, removals of units and buildings, and all other
// events stay global (small). Units keep their finer interest (UnitLod.InterestRadius, GameAuthority.UnitSim.cs)
// inside the area. The unit simulation and every rule are untouched: this only decides what is sent.
public sealed partial class GameAuthority
{
    sealed class InterestArea
    {
        public readonly HashSet<RegionKey> Regions = new();
    }

    readonly Dictionary<int, InterestArea> _areas = new();
    readonly Dictionary<long, RegionKey> _pileRegions = new();
    readonly Dictionary<long, string> _buildingKeys = new();
    readonly List<RegionKey> _enterBuf = new(), _leaveBuf = new();
    double _interestAcc;
    GameEvent _scopeEvent;
    InterestScope _scope;

    /// <summary>Interest areas sent so far (InterestEvents; tests and --server-stats).</summary>
    public long InterestEventsSent { get; private set; }

    /// <summary>True when this player has an interest area (a guest of a network server).</summary>
    public bool HasInterest(int netId) => _areas.ContainsKey(netId);

    /// <summary>Regions of a guest's interest area (null = no area: the player gets everything).</summary>
    public IReadOnlyCollection<RegionKey> InterestOf(int netId) => _areas.TryGetValue(netId, out var a) ? a.Regions : null;

    /// <summary>
    /// Starts the interest area of a guest around its hero (AddPlayer first) and returns its join snapshot:
    /// global data whole, node states, piles and units of the area only.
    /// </summary>
    public WorldSnapshot JoinSnapshot(int netId)
    {
        if (!_players.TryGetValue(netId, out var p)) return Snapshot();
        var area = new InterestArea();
        foreach (var r in NetInterest.Around(p.X, p.Z, NetInterest.EnterRadius)) area.Regions.Add(r);
        _areas[netId] = area;
        _watchers.Remove(netId); // a new connection knows nothing yet
        FlushFarBuildings(area.Regions); // 0.30 (stage 28): far machines are brought up to date before they are sent
        var snapshot = Snapshot(area.Regions);
        SeedUnitWatcher(netId, snapshot.Units);
        return snapshot;
    }

    /// <summary>Ends the interest area of a player (it left); called by RemovePlayer.</summary>
    public void EndInterest(int netId)
    {
        _areas.Remove(netId);
        _cameras.Remove(netId); // 0.37 (GameAuthority.CameraFocus.cs)
        RefreshCameraList();
    }

    /// <summary>
    /// Where a broadcast event matters. Called once per broadcast (keeps the pile → region and building
    /// coarse key tables; the same event object again returns the same scope).
    /// </summary>
    public InterestScope ScopeOf(GameEvent e)
    {
        if (e != null && ReferenceEquals(e, _scopeEvent)) return _scope;
        _scopeEvent = e;
        _scope = ComputeScope(e);
        return _scope;
    }

    InterestScope ComputeScope(GameEvent e)
    {
        switch (e)
        {
            case NodeChangedEvent n:
                return InterestScope.At(NetInterest.RegionOf(n.Node));
            case PileUpsertEvent { Pile: not null } p:
            {
                var r = NetInterest.RegionOf(p.Pile.X, p.Pile.Z);
                _pileRegions[p.Pile.Id] = r;
                return InterestScope.At(r);
            }
            case PileRemovedEvent pr:
                return _pileRegions.Remove(pr.PileId, out var pileRegion) ? InterestScope.At(pileRegion) : InterestScope.Everybody;
            case BuildingUpsertEvent { Building: not null } bu:
            {
                var b = bu.Building;
                string key = NetInterest.CoarseKey(b);
                bool changed = !_buildingKeys.TryGetValue(b.Id, out var old) || old != key;
                _buildingKeys[b.Id] = key;
                return changed ? InterestScope.Everybody : InterestScope.At(NetInterest.RegionOf(b.X, b.Z));
            }
            case BuildingsPlacedEvent { Buildings: not null } bl: // 0.36: a drawn line (new buildings: everybody)
                foreach (var b in bl.Buildings)
                    if (b != null) _buildingKeys[b.Id] = NetInterest.CoarseKey(b);
                return InterestScope.Everybody;
            case BuildingRemovedEvent br:
                _buildingKeys.Remove(br.Id);
                return InterestScope.Everybody;
            case UnitUpsertEvent { Unit: not null } uu: // spawns (state changes go through the unit watchers)
                return InterestScope.At(NetInterest.RegionOf(uu.Unit.X, uu.Unit.Z));
            case DronesEvent { Far: false } dr when Buildings?.Get(dr.Port) is { } port: // 0.46
                return InterestScope.At(NetInterest.RegionOf(port.X, port.Z));
            case SiegeHitEvent sh: // 0.34: blows on camps and settlement buildings (GameAuthority.Conquest.cs)
                return InterestScope.At(NetInterest.RegionOf(sh.X, sh.Z));
            default:
                return InterestScope.Everybody;
        }
    }

    /// <summary>Does this player get an event of this scope? Players without an interest area get everything.</summary>
    public bool Wants(int netId, InterestScope scope) =>
        scope.Global || !_areas.TryGetValue(netId, out var a) || a.Regions.Contains(scope.Region);

    /// <summary>Is (x, z) inside the player's interest area? Players without an area: always.</summary>
    public bool InInterest(int netId, double x, double z) =>
        !_areas.TryGetValue(netId, out var a) || a.Regions.Contains(NetInterest.RegionOf(x, z));

    /// <summary>Moves the interest areas with the heroes (every NetInterest.CheckInterval).</summary>
    void TickInterest(double dt)
    {
        if (_areas.Count == 0) return;
        _interestAcc += dt;
        if (_interestAcc < NetInterest.CheckInterval) return;
        _interestAcc = 0;
        foreach (var (netId, area) in _areas)
        {
            if (!_players.TryGetValue(netId, out var p)) continue;
            var cam = ValidCamera(netId); // 0.37: the regions around the camera point join the area
            if (!NetInterest.Update(area.Regions, p.X, p.Z, _enterBuf, _leaveBuf, cam != null, cam?.X ?? 0, cam?.Z ?? 0)) continue;
            SendAreaChange(netId, p, _enterBuf, _leaveBuf);
        }
    }

    /// <summary>Checks one player's area now (tests; teleports) instead of at the next interval.</summary>
    public void RefreshInterest(int netId)
    {
        if (!_areas.TryGetValue(netId, out var area) || !_players.TryGetValue(netId, out var p)) return;
        var cam = ValidCamera(netId); // 0.37
        if (NetInterest.Update(area.Regions, p.X, p.Z, _enterBuf, _leaveBuf, cam != null, cam?.X ?? 0, cam?.Z ?? 0)) SendAreaChange(netId, p, _enterBuf, _leaveBuf);
    }

    void SendAreaChange(int netId, Player p, List<RegionKey> enter, List<RegionKey> leave)
    {
        var nodes = new List<NodeStateEntry>();
        var piles = new List<ItemPile>();
        var buildings = new List<Building>();
        var units = new List<Unit>();
        if (enter.Count > 0)
        {
            var set = new HashSet<RegionKey>(enter);
            AddAreaNodes(nodes, enter);
            FlushFarBuildings(set); // 0.30 (stage 28): far machines of the regions are brought up to date before they are sent
            foreach (var pile in Piles.All)
                if (set.Contains(NetInterest.RegionOf(pile.X, pile.Z))) piles.Add(pile.Clone());
            foreach (var b in Buildings.All)
                if (set.Contains(NetInterest.RegionOf(b.X, b.Z))) buildings.Add(b.Clone());
            foreach (var u in Units.All)
                if (set.Contains(NetInterest.RegionOf(u.X, u.Z))) units.Add(u.Clone());
        }
        // The client forgets the units of regions that went out and replaces those of regions that came in (old
        // copies of units that walked away are dropped there): far units must be sent again when they come near.
        ForgetFarUnits(netId, p);
        SeedUnitWatcher(netId, units);
        InterestEventsSent++;
        Sink?.Send(netId, new InterestEvent(enter.ToList(), leave.ToList(), nodes, piles, buildings, units));
        SendConquestArea(netId, enter); // 0.34: camps and besieged settlements of the regions fresh (GameAuthority.Conquest.cs)
    }

    /// <summary>Stored node states of the whole world (<paramref name="area"/> null) or of the area's regions (snapshot part).</summary>
    void AddAreaNodes(List<NodeStateEntry> into, IReadOnlyCollection<RegionKey> area)
    {
        if (area == null)
        {
            foreach (var (id, state) in Changes.All()) into.Add(new NodeStateEntry(id, state));
            return;
        }
        foreach (var r in area.OrderBy(r => r.Z).ThenBy(r => r.X))
        {
            double x0 = (double)r.X * NetInterest.RegionSize, z0 = (double)r.Z * NetInterest.RegionSize;
            foreach (var (id, state) in Changes.InArea(x0, z0, x0 + NetInterest.RegionSize, z0 + NetInterest.RegionSize))
                into.Add(new NodeStateEntry(id, state));
        }
    }

    /// <summary>The client got these units with their current state (snapshot, InterestEvent): no catch-up needed.</summary>
    void SeedUnitWatcher(int netId, List<Unit> units)
    {
        if (units == null || units.Count == 0 || !Watches(netId)) return;
        var w = WatcherOf(netId);
        foreach (var u in units)
        {
            var live = Units.Get(u.Id);
            if (live != null) w.KnownRev[u.Id] = Brain(live).Rev;
        }
    }

    /// <summary>Drops the unit watcher's knowledge of units outside the player's unit interest radius.</summary>
    void ForgetFarUnits(int netId, Player p)
    {
        if (!_watchers.TryGetValue(netId, out var w)) return;
        var cam = ValidCamera(netId); // 0.37: units around the camera point stay known
        var drop = new List<long>();
        foreach (long id in w.KnownRev.Keys)
        {
            var u = Units.Get(id);
            if (u == null) { drop.Add(id); continue; }
            if (!InUnitInterest(p, cam, u.X, u.Z, out _)) drop.Add(id);
        }
        foreach (long id in drop)
        {
            w.KnownRev.Remove(id);
            w.Sent.Remove(id);
        }
    }

    // ---------------------------------------------------------------- tests

    /// <summary>Notice to the sender of DebugInterestCommand "fell": "Testknoten T:1250,25".</summary>
    public const string TestNodeNotice = "Testknoten ";

    bool HandleInterestDebug(int netId, Player p, GameCommand command)
    {
        if (command is not DebugInterestCommand d) return false;
        if (!AllowDebugCommands || !double.IsFinite(d.X) || !double.IsFinite(d.Z)) return true;
        if (HandleFarSimDebug(netId, d)) return true; // 0.30 (stage 28) test ops (GameAuthority.FarSim.cs)
        if (HandleCameraDebug(netId, d)) return true; // 0.37 camera point (GameAuthority.CameraFocus.cs)
        if (HandleWideCameraDebug(netId, p, d)) return true; // 0.47 "Vogelschau" test land (GameAuthority.WideCamera47.cs)
        switch (d.Op)
        {
            case "teleport":
                p.X = d.X;
                p.Z = d.Z;
                p.Swimming = false;
                Sink?.Send(netId, new FactionTravelEvent(d.X, d.Z));
                PlayerRespawned?.Invoke(netId, d.X, d.Z); // NetServer: the jump is no implausible move
                RefreshInterest(netId);
                break;
            case "pile":
            {
                var pile = Piles.Drop(d.X, d.Z, new[] { new ItemStack("item.stone", Math.Clamp(d.Count, 1, 50)) });
                if (pile != null) Sink?.Broadcast(new PileUpsertEvent(pile.Clone(), 0));
                break;
            }
            case "pileapart": // 0.40: does not join a pile by itself, the merge rounds must (TourPerf40.cs)
            {
                var pile = Piles.PutApart(d.X, d.Z, new[] { new ItemStack("item.stone_pickaxe", Math.Clamp(d.Count, 1, 50)) });
                if (pile != null) Sink?.Broadcast(new PileUpsertEvent(pile.Clone(), 0));
                break;
            }
            case "take":
                foreach (var pile in Piles.Near(d.X, d.Z, 3).ToList())
                    if (Piles.Remove(pile.Id)) Sink?.Broadcast(new PileRemovedEvent(pile.Id));
                break;
            case "fell":
            {
                var best = Nodes.Near(d.X, d.Z, 40).Where(n => n.Facts.Def != null && !Changes.IsDepleted(n.Id))
                    .OrderBy(n => (n.Facts.X - d.X) * (n.Facts.X - d.X) + (n.Facts.Z - d.Z) * (n.Facts.Z - d.Z)).FirstOrDefault();
                if (best.Facts.Def == null) return true;
                Changes.Harvest(best.Id, best.Facts.MaxUnits, best.Facts.RegenPerHour, best.Facts.MaxUnits);
                Changes.TryGet(best.Id, out var state);
                Sink?.Broadcast(new NodeChangedEvent(best.Id, state, netId, best.Id.Kind == ResourceKind.Tree ? NodeFx.Felled : NodeFx.Depleted, d.X, d.Z));
                Sink?.Send(netId, new NoticeEvent(TestNodeNotice + best.Id, false));
                break;
            }
            case "reset" when d.Node is { } id:
                Changes.ApplyState(id, null);
                Sink?.Broadcast(new NodeChangedEvent(id, null, netId, NodeFx.None, d.X, d.Z));
                break;
        }
        return true;
    }
}
