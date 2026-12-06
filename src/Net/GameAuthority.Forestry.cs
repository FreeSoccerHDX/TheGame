using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// Forestry (0.13, rules in src/Game/Forestry.cs): saplings are real items. The forester's carriers
// bring them from the stockpile (buildings.json "inputs"), his worker plants them on free ground in
// the work area; the hero plants one from the inventory (PlantSaplingCommand). A sapling is a
// ResourceState with Plant (WorldChanges: saved in the region files, synced with NodeChangedEvent and
// the snapshot); TickForestry lets it grow into a tree and clears the stumps of felled trees after
// 3–5 minutes. Work areas of forester, hunter and gatherer can be moved (SetWorkAreaCommand,
// Building.Food.AreaX/Z, synced with the building).
// 0.32 natural regrowth: a cleared stump spot sprouts a wild sapling of the same kind with a chance, 4–10 minutes
// later (ForestryRules.SproutAt; TreePlant.Wild, foresters do not count it). Runs in the same 2 s scan for every
// region, near or far from the players, so felled forests come back without a forester (only more slowly and thinner).
// 0.33 (worker levels 0-1): nobody takes jobs from the job board there, so no carrier hauls the saplings of felled trees
// out of their bags (piles) and none brings them to the forester. A forester's own worker therefore picks up saplings
// lying in bags within SaplingFetchRange of his work area when his storage has none: he walks to the bag, puts the
// saplings into his basket (the forester's storage) and plants them as usual. Level 2 keeps the job board (carriers).
public sealed partial class GameAuthority
{
    /// <summary>A stump vanished (node) — tests, logs.</summary>
    public event Action<ResourceId> StumpCleared;

    double _forestTimer;
    /// <summary>0.32: cleared spots that cannot sprout (a building, a sapling next door, water): not looked at again this session.</summary>
    readonly HashSet<ResourceId> _noSprout = new();
    /// <summary>0.32: wild saplings that sprouted on cleared stump spots (tests, logs).</summary>
    public event Action<ResourceId> WildSprouted;
    public int WildSprouts { get; private set; }

    /// <summary>0.33: how far around his work area a forester on worker level 0-1 picks up saplings from bags (piles).</summary>
    public const double SaplingFetchRange = 60;
    /// <summary>0.33: real seconds between two looks for a bag with saplings (per forester worker; cheap with many piles).</summary>
    const double SaplingLookSeconds = 4;
    readonly Dictionary<long, double> _saplingLook = new();
    /// <summary>0.33: saplings a forester picked up from a bag (forester building, pile, count) — tests, logs.</summary>
    public event Action<long, long, int> SaplingsFetched;

    /// <summary>PlantSaplingCommand / SetWorkAreaCommand; true if the command was one of them.</summary>
    bool HandleForestry(int netId, Player p, GameCommand command)
    {
        switch (command)
        {
            case PlantSaplingCommand c:
                HeroPlant(netId, p, c);
                return true;
            case SetWorkAreaCommand c:
                SetWorkArea(netId, c);
                return true;
            case DebugForestCommand c:
                if (!AllowDebugCommands) return true;
                if (c.Advance > 0) DebugForestAdvance(c.Advance);
                if (c.Sprout) DebugSprout(p.X, p.Z, DebugSproutRadius); // 0.32
                if (c.GiveCount > 0 && c.GiveCount <= 100 && ForestryRules.IsSapling(c.GiveItem))
                {
                    p.Inventory.Add(c.GiveItem, Math.Min(c.GiveCount, p.Inventory.SpaceFor(c.GiveItem)));
                    SyncInventory(netId, p);
                }
                return true;
            default:
                return false;
        }
    }

    // ---------------------------------------------------------------- hero

    void HeroPlant(int netId, Player p, PlantSaplingCommand c)
    {
        var stack = p.Inventory[c.Slot];
        if (stack.IsEmpty || !ForestryRules.IsSapling(stack.Item))
        {
            SyncInventory(netId, p); // the sender's view of the inventory is out of date
            return;
        }
        double tx = p.X, tz = p.Z;
        if (double.IsFinite(c.X) && double.IsFinite(c.Z) && FoodDist(p.X, p.Z, c.X, c.Z) <= ForestryRules.PlayerPlantRange)
        {
            tx = c.X;
            tz = c.Z;
        }
        if (!FindSpotNear(tx, tz, ForestryRules.PlayerPlantRange, (x, z) => FoodDist(p.X, p.Z, x, z) <= ForestryRules.PlayerPlantRange && FoodDist(p.X, p.Z, x, z) >= 0.6, null, out var id, out double px, out double pz))
        {
            Sink?.Send(netId, new NoticeEvent(ForestryRules.TextNoSpot, true));
            return;
        }
        string item = stack.Item;
        if (!p.Inventory.TakeOne(c.Slot)) return;
        SyncInventory(netId, p);
        PlantAt(id, px, pz, ForestryRules.ConiferOf(item), 0, netId);
    }

    // ---------------------------------------------------------------- work areas

    void SetWorkArea(int netId, SetWorkAreaCommand c)
    {
        var b = Buildings?.Get(c.BuildingId);
        if (b == null || !ForestryRules.AreaMovable(b.Def)) return;
        if (VillageRules.TeamOf(b) != TeamOf(netId)) return;
        var s = b.Food ??= new FoodState();
        if (c.Reset)
        {
            s.AreaSet = false;
            s.AreaX = s.AreaZ = 0;
        }
        else
        {
            if (!double.IsFinite(c.X) || !double.IsFinite(c.Z)) return;
            var (x, z) = ForestryRules.ClampCentre(b, c.X, c.Z);
            s.AreaSet = true;
            s.AreaX = Math.Round(x, 2);
            s.AreaZ = Math.Round(z, 2);
        }
        foreach (var j in _foodJobs.Values.Where(j => j.Building == b.Id))
        {
            j.HasTarget = false; // look again in the new area
            j.Phase = FoodPhase.Out;
        }
        MarkBuildingDirty(b);
    }

    // ---------------------------------------------------------------- forester

    /// <summary>Saplings growing in the forester's area (planted ones) plus old-style saplings of the building.</summary>
    public int GrowingSaplings(Building b)
    {
        var (cx, cz) = ForestryRules.AreaCentre(b);
        double r = FoodRules.ForestRange + 1;
        int n = Changes.Find((id, s) => ForestryRules.IsSapling(s) && !s.Plant.Wild && FoodDist(s.Plant.X, s.Plant.Z, cx, cz) <= r).Count;
        return n + (b.Food?.Saplings?.Count ?? 0);
    }

    /// <summary>German status of the forester (planted saplings and stock).</summary>
    string ForesterStatus(Building b)
    {
        int stock = StoredCount(b, ForestryRules.SaplingBroadleaf) + StoredCount(b, ForestryRules.SaplingConifer);
        return $"{GrowingSaplings(b)} Setzlinge wachsen · {stock} auf Lager";
    }

    /// <summary>The forester's worker: takes a sapling from the storage, walks to a free spot in the work area and plants it.</summary>
    void ForesterPlantWork(Unit u, Building b, double dt)
    {
        if (!FoodCanWork(b)) return;
        var j = FoodJobOf(u, b);
        var f = b.GetFootprint();
        if (j.Phase == FoodPhase.Out)
        {
            if (!j.HasTarget)
            {
                string item = Count(b, ForestryRules.SaplingBroadleaf) > 0 ? ForestryRules.SaplingBroadleaf
                    : Count(b, ForestryRules.SaplingConifer) > 0 ? ForestryRules.SaplingConifer : null;
                if (item == null && FindSaplingPile(u, b, j)) return; // 0.33: levels 0-1 fetch saplings from bags themselves
                if (item == null || GrowingSaplings(b) >= FoodRules.MaxSaplings || !FindForestSpot(u, b, j))
                {
                    Rest(u, j, f);
                    return;
                }
                j.Item = item;
            }
            if (j.Node != null && j.Node.StartsWith(PileTag, StringComparison.Ordinal))
            {
                if (!GoTo(u, j, j.GoX, j.GoZ)) return;
                FetchSaplings(b, j); // 0.33
                return;
            }
            if (!GoTo(u, j, j.GoX, j.GoZ)) return;
            j.Phase = FoodPhase.Work;
            j.Timer = 0;
            return;
        }
        if (!WorkFor(u, j, FoodRules.PlantSeconds, dt, j.TX, j.TZ)) return;
        j.Phase = FoodPhase.Out;
        j.HasTarget = false;
        j.Moving = false;
        string node = j.Node;
        j.Node = null;
        if (!ResourceId.TryParse(node, out var id) || !PlantSpotOk(id, j.TX, j.TZ, null)) return; // taken meanwhile: look again
        var (got, n) = ExtractFrom(b, it => it == j.Item, 1);
        if (got == null || n <= 0) return;
        PlantAt(id, j.TX, j.TZ, ForestryRules.ConiferOf(got), b.Id, 0);
    }

    const string PileTag = "pile:";

    /// <summary>
    /// 0.33: a forester's worker on level 0-1 with no sapling in store looks (every few seconds) for the nearest bag
    /// (pile) with saplings within <see cref="SaplingFetchRange"/> of his work area and sets out for it.
    /// </summary>
    bool FindSaplingPile(Unit u, Building b, FoodJob j)
    {
        if (IntelligenceRules.UsesBoard(WorkerLevel(u)) || Piles == null) return false; // level 2+: carriers do it
        if (Room(b, ForestryRules.SaplingBroadleaf) <= 0 && Room(b, ForestryRules.SaplingConifer) <= 0) return false;
        if (_saplingLook.TryGetValue(u.Id, out double next) && JobTime < next) return false;
        _saplingLook[u.Id] = JobTime + SaplingLookSeconds;
        var (cx, cz) = ForestryRules.AreaCentre(b);
        var busy = new HashSet<string>(_foodJobs.Where(kv => kv.Key != u.Id && kv.Value.Node != null).Select(kv => kv.Value.Node));
        ItemPile best = null;
        double bestD = double.MaxValue;
        foreach (var pile in Piles.Near(cx, cz, SaplingFetchRange))
        {
            if (pile.Items == null || !pile.Items.Any(e => e != null && e.Count > 0 && ForestryRules.IsSapling(e.Item))) continue;
            if (busy.Contains(PileTag + pile.Id)) continue;
            double d = FoodDist(pile.X, pile.Z, u.X, u.Z);
            if (d < bestD) (best, bestD) = (pile, d);
        }
        if (best == null) return false;
        SetTarget(j, best.X, best.Z, best.X, best.Z);
        j.Node = PileTag + best.Id;
        return true;
    }

    /// <summary>0.33: at the bag: the saplings go into the forester's storage (his basket); the rest of the bag stays.</summary>
    void FetchSaplings(Building b, FoodJob j)
    {
        j.HasTarget = false;
        j.Moving = false;
        long id = long.TryParse(j.Node.AsSpan(PileTag.Length), out long v) ? v : 0;
        j.Node = null;
        var pile = Piles.Get(id);
        if (pile?.Items == null) return;
        var rest = pile.Clone();
        rest.Items = pile.Items.Where(e => e != null).Select(e => new SlotData { Slot = e.Slot, Item = e.Item, Count = e.Count, Wear = e.Wear }).ToList();
        int taken = 0;
        foreach (var e in rest.Items)
        {
            if (e.Count <= 0 || !ForestryRules.IsSapling(e.Item)) continue;
            int put = InsertInto(b, e.Item, Math.Min(e.Count, Room(b, e.Item)));
            e.Count -= put;
            taken += put;
        }
        if (taken <= 0) return;
        rest.Items.RemoveAll(e => e.Count <= 0);
        if (rest.Items.Count == 0)
        {
            Piles.Remove(pile.Id);
            Sink?.Broadcast(new PileRemovedEvent(pile.Id));
        }
        else if (Piles.Upsert(rest) is { } stored) Sink?.Broadcast(new PileUpsertEvent(stored.Clone(), 0));
        SaplingsFetched?.Invoke(b.Id, id, taken);
    }

    bool FindForestSpot(Unit u, Building b, FoodJob j)
    {
        var busy = new HashSet<string>(_foodJobs.Where(kv => kv.Key != u.Id && kv.Value.Node != null).Select(kv => kv.Value.Node));
        var (cx, cz) = ForestryRules.AreaCentre(b);
        var rng = new Random(unchecked((int)(u.Id * 7919 + (long)(Changes.Now * 10))));
        for (int i = 0; i < 40; i++)
        {
            double a = rng.NextDouble() * Math.PI * 2, r = Math.Sqrt(rng.NextDouble()) * (FoodRules.ForestRange - 0.5);
            double x = cx + Math.Cos(a) * r, z = cz + Math.Sin(a) * r;
            var id = ForestryRules.CellOf(x, z);
            if (busy.Contains(id.ToString()) || !PlantSpotOk(id, x, z, busy)) continue;
            var (sx, sz) = FoodStandNear(u, x, z, UnitRules.Radius + 0.6);
            SetTarget(j, sx, sz, x, z);
            j.Node = id.ToString();
            return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- spots

    /// <summary>A free spot within <paramref name="radius"/> of (x, z), the point itself first, then rings of 0.5 m.</summary>
    bool FindSpotNear(double x, double z, double radius, Func<double, double, bool> extra, HashSet<string> busy, out ResourceId id, out double px, out double pz)
    {
        for (double r = 0; r <= radius + 1e-9; r += 0.5)
        {
            int steps = r < 1e-9 ? 1 : Math.Max(8, (int)(r * 8));
            for (int i = 0; i < steps; i++)
            {
                double a = i * Math.PI * 2 / steps;
                px = x + Math.Cos(a) * r;
                pz = z + Math.Sin(a) * r;
                if (extra != null && !extra(px, pz)) continue;
                id = ForestryRules.CellOf(px, pz);
                if (PlantSpotOk(id, px, pz, busy)) return true;
            }
        }
        id = default;
        px = pz = 0;
        return false;
    }

    /// <summary>True if a sapling may be planted at (x, z) in cell <paramref name="id"/>: free cell, spacing to trees, rocks and buildings, land, not steep.</summary>
    public bool PlantSpotOk(ResourceId id, double x, double z, HashSet<string> busy)
    {
        if (!double.IsFinite(x) || !double.IsFinite(z) || ForestryRules.CellOf(x, z) != id) return false;
        if (!CellFree(id)) return false;
        if (GroundAt != null)
        {
            float g = GroundAt(x, z);
            if (!(g > WaterLevel + ForestryRules.LandMargin)) return false;
            double hi = g, lo = g;
            foreach (var (dx, dz) in new[] { (1.0, 0.0), (-1.0, 0.0), (0.0, 1.0), (0.0, -1.0) })
            {
                float h = GroundAt(x + dx, z + dz);
                if (!(h > WaterLevel)) return false;
                hi = Math.Max(hi, h);
                lo = Math.Min(lo, h);
            }
            if (hi - lo > ForestryRules.MaxSlope * 2) return false;
        }
        if (Buildings.All.Any(o => o.GetFootprint().DistanceTo(x, z) < ForestryRules.BuildingSpacing)) return false;
        // Trunks of the cells around (standing trees, stumps, saplings).
        for (long gz = id.GZ - 1; gz <= id.GZ + 1; gz++)
        for (long gx = id.GX - 1; gx <= id.GX + 1; gx++)
        {
            var n = new ResourceId(ResourceKind.Tree, gx, gz);
            if (n != id && busy != null && busy.Contains(n.ToString())) return false; // another forester is about to plant next door
            if (TrunkAt(n) is { } t && FoodDist(t.X, t.Z, x, z) < ForestryRules.TreeSpacing) return false;
        }
        if (Nodes != null)
            foreach (var (rid, facts) in Nodes.Near(x, z, 1.2))
                if (rid.Kind == ResourceKind.Rock && !Changes.IsDepleted(rid)) return false;
        return true;
    }

    /// <summary>The cell holds nothing: no standing tree, stump or sapling (untouched cells: the generator put no tree there).</summary>
    bool CellFree(ResourceId id)
    {
        if (Changes.TryGet(id, out var s))
        {
            if (s.Plant != null) return ForestryRules.ClearedSpot(s);
            return s.Status == NodeStatus.Depleted && s.Cleared;
        }
        return Nodes == null || !Nodes.TryGet(id, out _);
    }

    /// <summary>Trunk position of a cell's tree, stump or sapling, or null if the cell is free.</summary>
    (double X, double Z)? TrunkAt(ResourceId id)
    {
        if (Changes.TryGet(id, out var s))
        {
            if (s.Status == NodeStatus.Depleted && s.Cleared) return null;
            if (s.Plant != null) return (s.Plant.X, s.Plant.Z);
        }
        return Nodes != null && Nodes.TryGet(id, out var f) ? (f.X, f.Z) : null;
    }

    /// <summary>Puts a sapling into the cell (state with Plant, broadcast).</summary>
    void PlantAt(ResourceId id, double x, double z, bool conifer, long byBuilding, int byNetId, bool wild = false)
    {
        double now = Changes.Now;
        var plant = new TreePlant(Math.Round(x, 3), Math.Round(z, 3), conifer, ForestryRules.ScaleFor(Changes.Seed, id, now), now, false) { Wild = wild };
        var def = ResourceDatabase.Get(conifer ? ResourceDatabase.ConiferTree : ResourceDatabase.BroadleafTree);
        var state = new ResourceState(0, ResourceRules.MaxUnits(def, plant.Scale), NodeStatus.Active, now) { Plant = plant };
        Changes.ApplyState(id, state);
        Sink?.Broadcast(new NodeChangedEvent(id, state, byNetId, NodeFx.None, plant.X, plant.Z));
        SaplingPlanted?.Invoke(byBuilding, id);
    }

    // ---------------------------------------------------------------- tick

    /// <summary>Saplings grow into trees, stumps of felled trees vanish (every 2 s).</summary>
    void TickForestry(double dt)
    {
        _forestTimer += dt;
        if (_forestTimer < 2.0) return;
        _forestTimer = 0;
        double now = Changes.Now;
        int seed = Changes.Seed;
        var due = Changes.Find((id, s) => id.Kind == ResourceKind.Tree
            && ((ForestryRules.IsSapling(s) && ForestryRules.SaplingGrown(s.Plant, now))
                || (s.Status == NodeStatus.Depleted && !s.Cleared && now - s.LastTime >= ForestryRules.StumpSeconds(seed, id))
                || (s.Status == NodeStatus.Depleted && s.Cleared && now >= ForestryRules.SproutAt(seed, id, s.LastTime) && !_noSprout.Contains(id))));
        bool grew = false;
        foreach (var (id, s) in due)
        {
            if (s.Cleared)
            {
                Sprout(id, s);
                continue;
            }
            if (ForestryRules.IsSapling(s))
            {
                var p = s.Plant;
                if (Buildings != null && TreeSpotBlocked(p.X, p.Z, 0.35)) continue; // somebody stands there: later
                var def = ResourceDatabase.Get(p.Conifer ? ResourceDatabase.ConiferTree : ResourceDatabase.BroadleafTree);
                int max = ResourceRules.MaxUnits(def, p.Scale);
                var grown = new ResourceState(max, max, NodeStatus.Active, now) { Plant = p with { Grown = true } };
                Changes.ApplyState(id, grown);
                Sink?.Broadcast(new NodeChangedEvent(id, grown, 0, NodeFx.None, p.X, p.Z));
                TreeGrown?.Invoke(0, id);
                grew = true;
                continue;
            }
            var cleared = s with { Cleared = true };
            Changes.ApplyState(id, cleared);
            Sink?.Broadcast(new NodeChangedEvent(id, cleared, 0, NodeFx.None, 0, 0));
            StumpCleared?.Invoke(id);
        }
        if (grew) _areaNodes.Clear(); // cached work area node lists (GameAuthority.UnitSim.cs) must see the new trees
    }

    /// <summary>0.32: a wild sapling of the felled tree's kind sprouts on its cleared spot (if the spot is still free).</summary>
    void Sprout(ResourceId id, ResourceState s)
    {
        double x, z;
        bool conifer;
        if (s.Plant != null)
        {
            x = s.Plant.X;
            z = s.Plant.Z;
            conifer = s.Plant.Conifer;
        }
        else if (Nodes != null && Nodes.TryGet(id, out var f) && f.Def != null)
        {
            x = f.X;
            z = f.Z;
            conifer = f.Def.Id == ResourceDatabase.ConiferTree;
        }
        else
        {
            _noSprout.Add(id);
            return;
        }
        if (!PlantSpotOk(id, x, z, null))
        {
            _noSprout.Add(id); // built over, a sapling or tree too close, water: this spot stays free
            return;
        }
        PlantAt(id, x, z, conifer, 0, 0, wild: true);
        WildSprouts++;
        WildSprouted?.Invoke(id);
    }

    // ---------------------------------------------------------------- tests

    /// <summary>0.32 tests: DebugForestCommand.Sprout acts on cleared stump spots within this distance of the sender's hero.</summary>
    public const double DebugSproutRadius = 30;

    /// <summary>0.32 tests: every cleared stump spot within <paramref name="radius"/> of (x, z) sprouts a wild sapling now (whatever its roll). Returns how many.</summary>
    public int DebugSprout(double x, double z, double radius)
    {
        int n0 = WildSprouts;
        foreach (var (id, s) in Changes.Find((id, s) => id.Kind == ResourceKind.Tree && s.Status == NodeStatus.Depleted && s.Cleared))
        {
            double px, pz;
            if (s.Plant != null) (px, pz) = (s.Plant.X, s.Plant.Z);
            else if (Nodes != null && Nodes.TryGet(id, out var f)) (px, pz) = (f.X, f.Z);
            else continue;
            if (FoodDist(px, pz, x, z) <= radius) Sprout(id, s);
        }
        return WildSprouts - n0;
    }

    /// <summary>Tests: moves every sapling's time of planting and every stump's time of felling <paramref name="seconds"/> into the past.</summary>
    public void DebugForestAdvance(double seconds)
    {
        if (!(seconds > 0) || !double.IsFinite(seconds)) return;
        foreach (var (id, s) in Changes.Find((id, s) => id.Kind == ResourceKind.Tree && (ForestryRules.IsSapling(s) || (s.Status == NodeStatus.Depleted && !s.Cleared))))
        {
            var moved = ForestryRules.IsSapling(s) ? s with { Plant = s.Plant with { Planted = s.Plant.Planted - seconds } } : s with { LastTime = s.LastTime - seconds };
            Changes.ApplyState(id, moved);
            Sink?.Broadcast(new NodeChangedEvent(id, moved, 0, NodeFx.None, 0, 0));
        }
        _forestTimer = 2.0; // on the next tick
    }
}
