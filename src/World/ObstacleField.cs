using System;
using System.Collections.Generic;
using Gnomeworks.Game;

namespace Gnomeworks.World;

/// <summary>
/// Round obstacles (tree trunks, larger rocks) around a position, evaluated from the same
/// deterministic rules that place the decoration. Results are cached per grid cell.
/// With world changes attached, mined rocks shrink and used-up rocks no longer block; a
/// felled tree keeps blocking with its stump. With a building store attached, every placed
/// building blocks with its footprint rectangle (kept up to date through the store's events).
/// Main thread only.
/// </summary>
public sealed class ObstacleField
{
    const int CacheLimit = 16384;

    readonly record struct Circle(double X, double Z, float Radius);

    readonly WorldGenerator _gen;
    readonly WorldChanges _changes;
    readonly Dictionary<ResourceId, Circle?> _cache = new();
    readonly BuildingStore _buildings;
    readonly List<(Footprint F, float Top)> _boxes = new();
    bool _boxesDirty = true;

    /// <summary>0.38: ground of the mine body fill (one delegate: MineBodyRules caches per delegate).</summary>
    readonly Func<double, double, float> _ground;

    public ObstacleField(WorldGenerator gen, WorldChanges changes = null, BuildingStore buildings = null)
    {
        _gen = gen;
        _ground = MineModels.FillGround(gen); // 0.44: the generator's heights, as the server (was the drawn surface)
        _changes = changes;
        if (_changes != null) _changes.Changed += id => _cache.Remove(id);
        _buildings = buildings;
        if (_buildings != null)
        {
            _buildings.Added += MarkBoxes;
            _buildings.Removed += MarkBoxes;
            _buildings.Changed += MarkBoxes;
        }
    }

    /// <summary>Stops following the building store (the field is no longer used).</summary>
    public void Detach()
    {
        if (_buildings == null) return;
        _buildings.Added -= MarkBoxes;
        _buildings.Removed -= MarkBoxes;
        _buildings.Changed -= MarkBoxes;
    }

    void MarkBoxes(Building _) => _boxesDirty = true;

    long _passThrough;
    /// <summary>0.40: the building the hero is walking out of does not block (PlayerStepAside.cs); 0 = none.</summary>
    public long PassThrough
    {
        get => _passThrough;
        set
        {
            if (_passThrough == value) return;
            _passThrough = value;
            _boxesDirty = true;
        }
    }

    /// <summary>0.40: the building blocks a figure walking on the current level.</summary>
    public bool Blocks(Building b)
    {
        var def = BuildingDatabase.Get(b.Def);
        return def != null && !SiteRules.Waits(b) && !LevelRules.IsWalkable(b, def) && LevelRules.SharesLevel((_level, _level), LevelRules.Occupied(def, b.Level))
               && !DefenseRules.IsGate(def) && !WalkRules.Passes(WalkRules.TopOf(def), FeetAbove);
    }

    int _level;

    /// <summary>
    /// Level the figure walks on (stage 11): only buildings occupying this level block; platforms
    /// and stairs never block (they are walked on, see LevelRules.StepTo).
    /// </summary>
    public int Level
    {
        get => _level;
        set
        {
            if (_level == value) return;
            _level = value;
            _boxesDirty = true;
        }
    }

    /// <summary>
    /// Height (m) of the figure's feet above the base of the buildings of its level (0.10): buildings
    /// whose top is within <see cref="WalkRules.StepUp"/> of the feet do not block (walked over, jumped onto).
    /// </summary>
    public float FeetAbove { get; set; }

    /// <summary>
    /// Top (m above its base) of the highest building of this level under (x, z) that the feet pass
    /// (see <see cref="FeetAbove"/>); 0 = none, the figure stands on the ground.
    /// </summary>
    public float TopAt(double x, double z)
    {
        float best = 0f;
        foreach (var (f, top) in Boxes())
            if (top > best && WalkRules.Passes(top, FeetAbove) && f.Contains(x, z)) best = top;
        return best;
    }

    /// <summary>0.17: further blocking rectangles on level 0 (NPC settlement buildings, Main.BindFactions); bump <see cref="ExtraVersion"/> when they change.</summary>
    public static Func<IEnumerable<Footprint>> ExtraBoxes { get; set; }
    public static int ExtraVersion;
    int _extraSeen = -1;

    List<(Footprint F, float Top)> Boxes()
    {
        if (_extraSeen != ExtraVersion)
        {
            _extraSeen = ExtraVersion;
            _boxesDirty = true;
        }
        if (!_boxesDirty) return _boxes;
        _boxesDirty = false;
        _boxes.Clear();
        if (_buildings != null)
            foreach (var b in _buildings.All)
            {
                var def = BuildingDatabase.Get(b.Def);
                if (SiteRules.Waits(b)) continue; // 0.49: its ground is still being cleared
                if (LevelRules.IsWalkable(b, def) || !LevelRules.SharesLevel((_level, _level), LevelRules.Occupied(def, b.Level))) continue;
                if (DefenseRules.IsGate(def)) continue; // 0.14: gates open for heroes
                if (b.Id == _passThrough) continue; // 0.40: he is walking out of it
                foreach (var part in PortalGateRules.SolidParts(b, def)) _boxes.Add((part, WalkRules.TopOf(def))); // 0.40: only the pillars of a portal
                foreach (var mb in MineBodyRules.BoxesOf(b, def, _ground)) _boxes.Add((mb, WalkRules.TopOf(def))); // 0.38: the rock fill behind a mine
            }
        if (_level == 0 && ExtraBoxes?.Invoke() is { } extra)
            foreach (var f in extra) _boxes.Add((f, 6f)); // 0.17: settlement buildings
        return _boxes;
    }

    /// <summary>Pushes the circle out of building rectangles it overlaps.</summary>
    bool PushOutOfBuildings(ref double x, ref double z, float radius)
    {
        bool moved = false;
        foreach (var (f, top) in Boxes())
        {
            if (WalkRules.Passes(top, FeetAbove)) continue;
            double d = f.DistanceTo(x, z);
            if (d >= radius) continue;
            if (d > 1e-6)
            {
                // Outside the rectangle but closer than the radius: push away from the closest point.
                double cx = Math.Clamp(x, f.X0, f.X1), cz = Math.Clamp(z, f.Z0, f.Z1);
                x = cx + (x - cx) / d * radius;
                z = cz + (z - cz) / d * radius;
            }
            else
            {
                // Inside: leave through the nearest edge.
                double l = x - f.X0, r = f.X1 - x, t = z - f.Z0, b = f.Z1 - z;
                double m = Math.Min(Math.Min(l, r), Math.Min(t, b));
                if (m == l) x = f.X0 - radius;
                else if (m == r) x = f.X1 + radius;
                else if (m == t) z = f.Z0 - radius;
                else z = f.Z1 + radius;
            }
            moved = true;
        }
        return moved;
    }

    /// <summary>Pushes a circle of <paramref name="radius"/> at (x, z) out of all nearby obstacles.</summary>
    public (double X, double Z) Resolve(double x, double z, float radius)
    {
        for (int pass = 0; pass < 3; pass++)
        {
            bool moved = false;
            moved |= PushOut(ref x, ref z, radius, ResourceKind.Tree);
            moved |= PushOut(ref x, ref z, radius, ResourceKind.Rock);
            moved |= PushOutOfBuildings(ref x, ref z, radius);
            moved |= _gen?.Caves != null && _gen.Caves.PushOut(ref x, ref z, radius); // 0.38: cave walls and big stalagmites
            if (!moved) break;
        }
        return (x, z);
    }

    /// <summary>Distance from (x, z) to the edge of the nearest obstacle (negative = inside).</summary>
    public double Clearance(double x, double z)
    {
        double best = double.MaxValue;
        foreach (var (f, top) in Boxes())
            if (!WalkRules.Passes(top, FeetAbove)) best = Math.Min(best, f.DistanceTo(x, z));
        foreach (var kind in new[] { ResourceKind.Tree, ResourceKind.Rock })
        {
            int grid = kind == ResourceKind.Tree ? DecorRules.TreeGrid : DecorRules.RockGrid;
            long cx = (long)Math.Floor(x / grid), cz = (long)Math.Floor(z / grid);
            for (long gz = cz - 1; gz <= cz + 1; gz++)
            for (long gx = cx - 1; gx <= cx + 1; gx++)
                if (Get(new ResourceId(kind, gx, gz)) is { } c)
                    best = Math.Min(best, Math.Sqrt((x - c.X) * (x - c.X) + (z - c.Z) * (z - c.Z)) - c.Radius);
        }
        return best;
    }

    /// <summary>True if a circle of <paramref name="radius"/> at (x, z) touches a tree trunk or blocking rock (pathfinding, stage 30).</summary>
    public bool NaturalBlocks(double x, double z, float radius)
    {
        foreach (var kind in NaturalKinds)
        {
            int grid = kind == ResourceKind.Tree ? DecorRules.TreeGrid : DecorRules.RockGrid;
            long cx = (long)Math.Floor(x / grid), cz = (long)Math.Floor(z / grid);
            for (long gz = cz - 1; gz <= cz + 1; gz++)
            for (long gx = cx - 1; gx <= cx + 1; gx++)
            {
                if (Get(new ResourceId(kind, gx, gz)) is not { } c) continue;
                double dx = x - c.X, dz = z - c.Z, min = radius + c.Radius;
                if (dx * dx + dz * dz < min * min) return true;
            }
        }
        return false;
    }

    static readonly ResourceKind[] NaturalKinds = { ResourceKind.Tree, ResourceKind.Rock };

    /// <summary>0.38: clearance the hero's paths keep from cave walls on top of his radius (corners never brush the rock).</summary>
    public const float CaveWallClear = 0.28f;

    /// <summary>0.38: true if a circle (plus <see cref="CaveWallClear"/>) touches a cave wall or big stalagmite (the hero's pathfinding).</summary>
    public bool CaveBlocks(double x, double z, float radius) => _gen?.Caves != null && _gen.Caves.WallAt(x, z, radius + CaveWallClear);

    List<Footprint> _extraList;
    int _extraListSeen = -1;

    /// <summary>0.18: true if a circle touches one of the <see cref="ExtraBoxes"/> (NPC settlement buildings; the hero's pathfinding).</summary>
    public bool ExtraBlocks(double x, double z, float radius)
    {
        if (ExtraBoxes == null) return false;
        if (_extraList == null || _extraListSeen != ExtraVersion)
        {
            _extraListSeen = ExtraVersion;
            _extraList = new List<Footprint>(ExtraBoxes() ?? Array.Empty<Footprint>());
        }
        foreach (var f in _extraList)
            if (f.DistanceTo(x, z) < radius) return true;
        return false;
    }

    bool PushOut(ref double x, ref double z, float radius, ResourceKind kind)
    {
        int grid = kind == ResourceKind.Tree ? DecorRules.TreeGrid : DecorRules.RockGrid;
        bool moved = false;
        long cx = (long)Math.Floor(x / grid), cz = (long)Math.Floor(z / grid);
        for (long gz = cz - 1; gz <= cz + 1; gz++)
        for (long gx = cx - 1; gx <= cx + 1; gx++)
        {
            if (Get(new ResourceId(kind, gx, gz)) is not { } c) continue;
            double dx = x - c.X, dz = z - c.Z;
            double min = radius + c.Radius;
            double d2 = dx * dx + dz * dz;
            if (d2 >= min * min) continue;
            double d = Math.Sqrt(d2);
            if (d < 1e-5)
            {
                dx = 1;
                dz = 0;
                d = 1;
            }
            x = c.X + dx / d * min;
            z = c.Z + dz / d * min;
            moved = true;
        }
        return moved;
    }

    Circle? Get(ResourceId id)
    {
        if (_cache.TryGetValue(id, out var hit)) return hit;
        if (_cache.Count >= CacheLimit) _cache.Clear();

        Circle? result = null;
        if (id.Kind == ResourceKind.Rock)
        {
            if (DecorRules.TryRock(_gen, id.GX, id.GZ, out var r) && r.Scale >= ResourceField.MinBlockingRockScale)
            {
                float size = 1f;
                if (_changes != null && _changes.TryGet(id, out var state))
                {
                    size = state.Status == NodeStatus.Depleted || state.MaxUnits <= 0
                        ? 0f
                        : 0.45f + 0.55f * (float)Math.Clamp(state.Units / state.MaxUnits, 0.0, 1.0);
                }
                // A mined-down rock below the step-over size no longer blocks.
                if (r.Scale * size >= ResourceField.MinBlockingRockScale) result = new Circle(r.X, r.Z, r.Scale * size * 1.05f);
            }
        }
        else if (PlantedTrees.TryTree(_gen, _changes, id.GX, id.GZ, out var t)
                 && !(_changes != null && _changes.TryGet(id, out var ts) && ts.Cleared)) // 0.13: planted trees; a cleared stump is free ground
        {
            // Standing tree or stump: the trunk circle stays.
            result = new Circle(t.X, t.Z, t.TrunkRadius + 0.04f);
        }
        _cache[id] = result;
        return result;
    }
}
