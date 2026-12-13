using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Game;

namespace ModularSandbox.World;

/// <summary>
/// Streams terrain tiles around the camera. A quadtree over 512 m root tiles chooses the level
/// of detail (step 1/2/4/8/16 m, always 33×33 vertices per tile). Tiles are built on worker
/// threads and turned into nodes on the main thread within a small time budget.
/// A tile that is no longer wanted stays visible until every tile replacing it is ready,
/// so the ground never shows holes while the camera moves.
/// The decoration follows the player's changes (<see cref="AttachChanges"/>): every instance
/// knows its <see cref="ResourceId"/>, so a change re-transforms single instances in place
/// (no tile rebuild); felled trees leave stumps on tiles up to level 1.
/// Coarser tiles carry simplified far decoration (<see cref="FarDecor"/>) up to the distance chosen
/// with <see cref="DetailRange"/>; it is built together with the tile (or alone, when the range
/// grows or the camera comes closer) and follows the player's changes the same way.
/// </summary>
public partial class TerrainStreamer : Node3D
{
    public const int RootLevel = 4;

    // CONTRACT (stub part). Owner: far-decoration agent. Signatures are fixed.
    /// <summary>
    /// How far trees and rocks are shown (option "Sichtweite Bäume & Felsen"):
    /// 0 = niedrig (near only), 1 = mittel, 2 = hoch (default), 3 = sehr hoch.
    /// Far tiles use simplified meshes. A change rebuilds the decoration of the loaded tiles.
    /// </summary>
    public static int DetailRange { get; private set; } = 2;
    public static event Action DetailRangeChanged;
    /// <summary>0.13: a node was handed to an effect proxy or back (PlantedTreeView hides its own trees too).</summary>
    public static event Action<ResourceId, bool> ProxyHiddenChanged;
    public static readonly string[] DetailRangeNames = { "Niedrig", "Mittel", "Hoch", "Sehr hoch" };

    public static void SetDetailRange(int level)
    {
        level = Math.Clamp(level, 0, DetailRangeNames.Length - 1);
        if (level == DetailRange) return;
        DetailRange = level;
        DetailRangeChanged?.Invoke();
    }

    /// <summary>Tiles get far decoration when they are this much farther than the range end (built ahead of time).</summary>
    const float FarBuildMargin = 64f;
    /// <summary>Far decoration of tiles beyond the range end plus this is released.</summary>
    const float FarDropMargin = 320f;
    static readonly string[] FarNames = { "FarConifers", "FarBroadleaves", "FarRocks" };

    public float ViewRadius = 2400f;
    public float LodFactor = 1.7f;
    public float EdgeMargin = 1536f;

    sealed class Tile
    {
        public Node3D Node;
        public TileKey Key;
        /// <summary>Decoration by kind (index = Conifer/Broadleaf/RockKind); null when the tile has none.</summary>
        public DecorLayer[] Layers;
        /// <summary>Stumps of felled trees; created with the first stump (levels ≤ <see cref="TileBuilder.StumpMaxLevel"/>).</summary>
        public StumpLayer Stumps;
        /// <summary>Far decoration by kind (null entries where the tile has none of a kind).</summary>
        public FarLayer[] Far;
        /// <summary>True once far decoration is attached (even if the tile has no trees or rocks).</summary>
        public bool HasFar;
        /// <summary>The tile mesh could not be built.</summary>
        public bool Broken;
    }

    /// <summary>
    /// Far decoration of one kind on a tile. Compact: only the grid cell of every instance is kept
    /// (2 bytes); spot and transform are recomputed from <see cref="DecorRules"/> when one changes.
    /// </summary>
    sealed class FarLayer
    {
        public MultiMesh Mesh;
        public MultiMeshInstance3D Node;
        public ushort[] Cells;
        public int Count;
        /// <summary>Instances shown hidden (0) or shrunk (0 … 1) instead of as built, with that size.</summary>
        public readonly Dictionary<int, float> Modified = new();
    }

    /// <summary>Result of a worker job: a tile mesh with its decoration, or far decoration alone for a loaded tile.</summary>
    sealed class Job
    {
        public TileKey Key;
        public TileData Terrain;
        public FarTileData Far;
        public bool FarOnly;
        /// <summary><see cref="_changeSerial"/> and change set when the job started (far decoration has the changes baked in).</summary>
        public int Serial;
        public WorldChanges Changes;
        public double TerrainMs;
    }

    /// <summary>One decoration MultiMesh of a tile and what is needed to re-transform its instances.</summary>
    sealed class DecorLayer
    {
        public MultiMesh Mesh;
        /// <summary>Transform of every instance as built (full size, visible).</summary>
        public List<Transform3D> Base;
        /// <summary>Node of every instance, sorted by GZ, then GX (binary search).</summary>
        public List<ResourceId> Ids;
        public List<TreeSpot> Trees;
        public List<RockSpot> Rocks;
        /// <summary>Instances whose transform currently differs from <see cref="Base"/>.</summary>
        public readonly HashSet<int> Modified = new();
    }

    /// <summary>Stumps packed at the front of the MultiMesh; VisibleInstanceCount = number of stumps.</summary>
    sealed class StumpLayer
    {
        public MultiMesh Mesh;
        public readonly Dictionary<ResourceId, int> Slots = new();
        public readonly List<ResourceId> SlotIds = new();
    }

    WorldGenerator _gen;
    WorldView _view;
    readonly Dictionary<TileKey, Tile> _tiles = new();
    readonly HashSet<TileKey> _inFlight = new();
    readonly HashSet<TileKey> _farInFlight = new();
    readonly ConcurrentQueue<Job> _done = new();
    readonly List<(TileKey Key, double Dist)> _farWanted = new();
    readonly List<(TileKey Key, double Dist)> _desired = new();
    readonly HashSet<TileKey> _desiredSet = new();
    readonly HashSet<TileKey> _blocked = new();
    readonly List<TileKey> _remove = new();
    readonly CancellationTokenSource _cts = new();
    int _maxJobs;
    double _replanTimer;
    Vector3 _lastPlanCam = new(float.MaxValue, 0, 0);
    /// <summary>Camera position (world) of the last plan.</summary>
    double _planX, _planZ;
    /// <summary>Counts changes of the world changes, so far decoration built on a worker knows whether its baked state is current.</summary>
    int _changeSerial;
    readonly float[] _weights = new float[WorldGenerator.MaterialCount];

    public int DesiredCount { get; private set; }
    public int ReadyCount { get; private set; }
    public int NodeCount => _tiles.Count;
    public int JobsInFlight => _inFlight.Count + _farInFlight.Count;
    public bool IsSettled { get; private set; }

    public void Init(WorldGenerator gen, WorldView view)
    {
        _gen = gen;
        _view = view;
        _maxJobs = Math.Clamp(System.Environment.ProcessorCount - 2, 2, 8);
    }

    /// <summary>
    /// Keeps the finest level (1 m grid) within <see cref="DetailRadius"/> of this world
    /// position, whatever the zoom: the player's feet are placed on that triangulation.
    /// </summary>
    public void SetDetailPoint(double x, double z)
    {
        _hasDetail = true;
        _detailX = x;
        _detailZ = z;
    }

    public const float DetailRadius = 40f;
    bool _hasDetail;
    double _detailX, _detailZ;

    /// <summary>
    /// 0.40: loads the ground around a second place ahead of time (the target of a portal trip while it warms up); null = none.
    /// The same quadtree gets finer there, also beyond the view radius, so nothing overlaps.
    /// </summary>
    public (double X, double Z)? Ahead { get; set; }
    const float AheadRadius = 420f;

    /// <summary>True when the finest ground around (x, z) is there (the place can be shown).</summary>
    public bool ReadyAt(double x, double z)
    {
        for (int i = 0; i < 5; i++)
        {
            double px = x + (i == 1 ? 20 : i == 2 ? -20 : 0), pz = z + (i == 3 ? 20 : i == 4 ? -20 : 0);
            if (!_tiles.ContainsKey(new TileKey(0, (int)Math.Floor(px / TileKey.Quads), (int)Math.Floor(pz / TileKey.Quads)))) return false;
        }
        return true;
    }

    // ------------------------------------------------------------ player changes on the decoration

    /// <summary>Seconds between re-evaluations of partly mined rocks, so their regeneration becomes visible.</summary>
    public float RegenRefreshSeconds = 30f;

    WorldChanges _changes;
    bool _subscribed;
    readonly HashSet<ResourceId> _proxyHidden = new();
    /// <summary>Rocks shown smaller than full size on a loaded tile (re-evaluated for regeneration).</summary>
    readonly HashSet<ResourceId> _shrunkRocks = new();
    readonly List<ResourceId> _scratchIds = new();
    double _regenTimer;

    /// <summary>
    /// Shows player changes on the decoration: depleted trees disappear and leave a stump,
    /// partly mined rocks shrink, depleted rocks disappear. Applied to new tiles and, through
    /// <see cref="WorldChanges.Changed"/>, immediately to loaded tiles. Calling it again (also with
    /// the same object, e.g. after loading changes) re-applies the state to every loaded tile.
    /// </summary>
    public void AttachChanges(WorldChanges changes)
    {
        Unsubscribe();
        _changes = changes;
        _changeSerial++;
        _shrunkRocks.Clear();
        _regenTimer = RegenRefreshSeconds;
        if (IsInsideTree()) Subscribe();
        foreach (var tile in _tiles.Values)
        {
            ResetDecor(tile);
            ApplyArea(tile);
        }
    }

    /// <summary>Hides (or shows again) the decoration instance of a node while an effect proxy stands in for it.</summary>
    public void SetProxyHidden(ResourceId id, bool hidden)
    {
        ProxyHiddenChanged?.Invoke(id, hidden); // 0.13: planted trees (PlantedTreeView)
        if (hidden) _proxyHidden.Add(id);
        else _proxyHidden.Remove(id);
        ApplyToLoaded(id);
    }

    public override void _EnterTree()
    {
        Subscribe();
        DetailRangeChanged += OnDetailRangeChanged;
        var (begin, end) = FarDecor.Range(DetailRange);
        FarDecor.SetFade(begin, end);
        // Build the far meshes and their shader now (world setup), not with the first far tile.
        for (int kind = TileBuilder.ConiferKind; kind <= TileBuilder.RockKind; kind++)
        {
            FarDecor.Get(kind, FarDecor.TreeMinLevel);
            FarDecor.Get(kind, RootLevel);
        }
    }

    public override void _ExitTree()
    {
        _cts.Cancel();
        Unsubscribe();
        DetailRangeChanged -= OnDetailRangeChanged;
    }

    /// <summary>The option changed: the shader fade moves at once, the next plan adds or drops far decoration.</summary>
    void OnDetailRangeChanged()
    {
        var (begin, end) = FarDecor.Range(DetailRange);
        FarDecor.SetFade(begin, end);
        _replanTimer = 0;
    }

    void Subscribe()
    {
        if (_changes == null || _subscribed) return;
        _changes.Changed += OnNodeChanged;
        _subscribed = true;
    }

    void Unsubscribe()
    {
        if (_changes != null && _subscribed) _changes.Changed -= OnNodeChanged;
        _subscribed = false;
    }

    /// <summary>WorldChanges.Changed (main thread): update every loaded tile that shows the node.</summary>
    void OnNodeChanged(ResourceId id)
    {
        if (!IsInstanceValid(this))
        {
            Unsubscribe();
            return;
        }
        _changeSerial++;
        try
        {
            ApplyToLoaded(id);
        }
        catch (Exception e)
        {
            // A display problem must not break the game logic that raised the event.
            GD.PushError($"[terrain] could not show change of {id}: {e}");
        }
    }

    /// <summary>Applies the node's state to the loaded tiles of every level that contains it.</summary>
    void ApplyToLoaded(ResourceId id)
    {
        bool shrunk = false;
        for (int level = 0; level <= RootLevel; level++)
            if (_tiles.TryGetValue(KeyContaining(level, id), out var tile))
                shrunk |= ApplyNode(tile, id);
        if (shrunk) _shrunkRocks.Add(id);
        else _shrunkRocks.Remove(id);
    }

    static TileKey KeyContaining(int level, ResourceId id)
    {
        long size = TileKey.Quads << level;
        return new TileKey(level, (int)FloorDiv(id.GX * id.Grid, size), (int)FloorDiv(id.GZ * id.Grid, size));
    }

    static long FloorDiv(long a, long b) => a >= 0 ? a / b : -((-a + b - 1) / b);

    static bool Contains(TileKey key, ResourceId id)
    {
        long x = id.GX * id.Grid, z = id.GZ * id.Grid;
        return x >= key.WorldX && x < key.WorldX + key.Size && z >= key.WorldZ && z < key.WorldZ + key.Size;
    }

    /// <summary>New tile: applies every touched node in its area and the proxy-hidden nodes (near and/or far decoration).</summary>
    void ApplyArea(Tile tile, bool near = true, bool far = true, bool changes = true)
    {
        if (!(near && tile.Layers != null) && !(far && tile.Far != null)) return;
        var k = tile.Key;
        if (changes && _changes != null && _changes.Count > 0)
        {
            foreach (var (id, _) in _changes.InArea(k.WorldX, k.WorldZ, k.WorldX + k.Size, k.WorldZ + k.Size))
                if (ApplyNode(tile, id, near, far)) _shrunkRocks.Add(id);
        }
        foreach (var id in _proxyHidden)
            if (Contains(k, id) && ApplyNode(tile, id, near, far)) _shrunkRocks.Add(id);
    }

    /// <summary>
    /// Sets the instance of a node on one tile from the node's state. Main thread.
    /// Returns true for a rock shown smaller than full size (regeneration may still change it).
    /// </summary>
    bool ApplyNode(Tile tile, ResourceId id, bool near = true, bool far = true)
    {
        bool shrunk = false;
        if (near && tile.Layers != null) shrunk |= ApplyNear(tile, id);
        if (far && tile.Far != null) shrunk |= ApplyFar(tile, id);
        return shrunk;
    }

    bool ApplyNear(Tile tile, ResourceId id)
    {
        if (id.Kind == ResourceKind.Tree)
        {
            for (int kind = TileBuilder.ConiferKind; kind <= TileBuilder.BroadleafKind; kind++)
            {
                var layer = tile.Layers[kind];
                int i = IndexOf(layer, id);
                if (i < 0) continue;
                // 0.13 forestry: a planted tree of the cell hides the natural one; the stump vanishes when cleared.
                ResourceState st = null;
                bool known = _changes != null && _changes.TryGet(id, out st);
                bool felled = known && ForestryRules.ShowsStump(st) && st.Plant == null;
                SetCollapsed(layer, i, (known && ForestryRules.HidesNatural(st)) || _proxyHidden.Contains(id));
                if (felled || tile.Stumps != null) SetStump(tile, layer, i, felled);
                return false;
            }
            return false;
        }

        var rocks = tile.Layers[TileBuilder.RockKind];
        int r = IndexOf(rocks, id);
        if (r < 0) return false;
        float size = RockSize(id, rocks.Rocks[r]);
        if (size <= 0f || _proxyHidden.Contains(id))
        {
            SetCollapsed(rocks, r, true);
        }
        else if (size >= 1f)
        {
            SetCollapsed(rocks, r, false);
        }
        else
        {
            var rock = rocks.Rocks[r];
            rocks.Mesh.SetInstanceTransform(r, TileBuilder.RockTransform(rock, LocalGround(tile.Key, rock.X, rock.Ground, rock.Z), size));
            rocks.Modified.Add(r);
        }
        return size > 0f && size < 1f;
    }

    /// <summary>
    /// Shows a node's state on the far decoration of a tile: depleted or proxy-hidden nodes are
    /// hidden (no stumps far away), partly mined rocks shrink, restored ones come back. Main thread.
    /// </summary>
    bool ApplyFar(Tile tile, ResourceId id)
    {
        var key = tile.Key;
        if (id.Kind == ResourceKind.Tree)
        {
            for (int kind = TileBuilder.ConiferKind; kind <= TileBuilder.BroadleafKind; kind++)
            {
                var layer = tile.Far[kind];
                int i = layer == null ? -1 : FarDecor.IndexOf(layer.Cells, layer.Count, key, id);
                if (i < 0) continue;
                bool hide = (_changes != null && _changes.TryGet(id, out var st) && ForestryRules.HidesNatural(st)) || _proxyHidden.Contains(id); // 0.13: planted trees
                if (hide == layer.Modified.ContainsKey(i) || !DecorRules.TryTree(_gen, id.GX, id.GZ, _weights, out var tree)) return false;
                var t = TileBuilder.TreeTransform(tree, LocalGround(key, tree.X, tree.Ground, tree.Z));
                SetFarInstance(layer, i, t, hide ? 0f : 1f);
                return false;
            }
            return false;
        }

        var rocks = tile.Far[TileBuilder.RockKind];
        int r = rocks == null ? -1 : FarDecor.IndexOf(rocks.Cells, rocks.Count, key, id);
        if (r < 0 || !DecorRules.TryRock(_gen, id.GX, id.GZ, _weights, out var rock)) return false;
        float size = RockSize(_changes, id, rock);
        float shown = _proxyHidden.Contains(id) ? 0f : Math.Max(size, 0f);
        float current = rocks.Modified.TryGetValue(r, out float applied) ? applied : 1f;
        if (Math.Abs(shown - current) > 1e-4f)
        {
            var ground = LocalGround(key, rock.X, rock.Ground, rock.Z);
            SetFarInstance(rocks, r, TileBuilder.RockTransform(rock, ground, shown >= 1f || shown <= 0f ? 1f : shown), shown);
        }
        return size > 0f && size < 1f;
    }

    /// <summary>Shows a far instance at a size (1 = as built, 0 = hidden) and remembers it.</summary>
    static void SetFarInstance(FarLayer layer, int i, in Transform3D full, float size)
    {
        layer.Mesh.SetInstanceTransform(i, size <= 0f ? Collapsed(full.Origin) : full);
        if (size >= 1f) layer.Modified.Remove(i);
        else layer.Modified[i] = size;
    }

    static Transform3D Collapsed(Vector3 origin) => new(new Basis(Vector3.Zero, Vector3.Zero, Vector3.Zero), origin);

    /// <summary>Restores every modified far instance of a tile to its built (unchanged) state.</summary>
    void ResetFar(Tile tile)
    {
        if (tile.Far == null) return;
        var key = tile.Key;
        foreach (var layer in tile.Far)
        {
            if (layer == null || layer.Modified.Count == 0) continue;
            bool rock = layer == tile.Far[TileBuilder.RockKind];
            int grid = rock ? DecorRules.RockGrid : DecorRules.TreeGrid;
            int span = key.Size / grid;
            foreach (int i in layer.Modified.Keys)
            {
                long gx = key.WorldX / grid + layer.Cells[i] % span, gz = key.WorldZ / grid + layer.Cells[i] / span;
                if (rock)
                {
                    if (DecorRules.TryRock(_gen, gx, gz, _weights, out var r))
                        layer.Mesh.SetInstanceTransform(i, TileBuilder.RockTransform(r, LocalGround(key, r.X, r.Ground, r.Z)));
                }
                else if (DecorRules.TryTree(_gen, gx, gz, _weights, out var t))
                {
                    layer.Mesh.SetInstanceTransform(i, TileBuilder.TreeTransform(t, LocalGround(key, t.X, t.Ground, t.Z)));
                }
            }
            layer.Modified.Clear();
        }
    }

    /// <summary>Display size of a rock: 0 = depleted, 1 = untouched or fully regrown, else 0.45 … 1 by units left.</summary>
    float RockSize(ResourceId id, in RockSpot rock) => RockSize(_changes, id, rock);

    /// <summary>Display size of a rock for a change set (may be null). Thread-safe (worker threads build far rocks with it).</summary>
    internal static float RockSize(WorldChanges changes, ResourceId id, in RockSpot rock)
    {
        if (changes == null) return 1f;
        if (changes.IsDepleted(id)) return 0f;
        if (!changes.TryGet(id, out var state)) return 1f;
        var def = ResourceDatabase.Get(ResourceDatabase.Rock);
        double units, max;
        if (def != null)
        {
            int maxUnits = ResourceRules.MaxUnits(def, rock.Scale);
            float regen = ResourceRules.RegenPerHour(changes.Seed, id, def, changes.RegenMultiplier);
            units = changes.UnitsLeft(id, maxUnits, regen);
            max = maxUnits;
        }
        else
        {
            units = state.Units;
            max = state.MaxUnits;
        }
        if (max <= 0) return 1f;
        double ratio = Math.Clamp(units / max, 0.0, 1.0);
        return ratio >= 1.0 ? 1f : 0.45f + 0.55f * (float)ratio;
    }

    /// <summary>Hides an instance (zero scale at its own position, so the MultiMesh bounds stay put) or restores it.</summary>
    static void SetCollapsed(DecorLayer layer, int i, bool collapsed)
    {
        if (collapsed)
        {
            layer.Modified.Add(i);
            layer.Mesh.SetInstanceTransform(i, new Transform3D(new Basis(Vector3.Zero, Vector3.Zero, Vector3.Zero), layer.Base[i].Origin));
        }
        else if (layer.Modified.Remove(i))
        {
            layer.Mesh.SetInstanceTransform(i, layer.Base[i]);
        }
    }

    void SetStump(Tile tile, DecorLayer layer, int i, bool felled)
    {
        if (tile.Key.Level > TileBuilder.StumpMaxLevel) return;
        var id = layer.Ids[i];
        var s = tile.Stumps;
        if (felled)
        {
            s ??= tile.Stumps = CreateStumps(tile);
            if (s.Slots.ContainsKey(id)) return;
            int slot = s.SlotIds.Count;
            var tree = layer.Trees[i];
            s.Mesh.SetInstanceTransform(slot, TileBuilder.StumpTransform(tree, LocalGround(tile.Key, tree.X, tree.Ground, tree.Z)));
            s.Mesh.SetInstanceColor(slot, TileBuilder.StumpColor(tree));
            s.Slots[id] = slot;
            s.SlotIds.Add(id);
            s.Mesh.VisibleInstanceCount = s.SlotIds.Count;
        }
        else if (s != null && s.Slots.Remove(id, out int slot))
        {
            // Keep the stumps packed: the last one moves into the freed slot.
            int last = s.SlotIds.Count - 1;
            if (slot != last)
            {
                var moved = s.SlotIds[last];
                s.Mesh.SetInstanceTransform(slot, s.Mesh.GetInstanceTransform(last));
                s.Mesh.SetInstanceColor(slot, s.Mesh.GetInstanceColor(last));
                s.SlotIds[slot] = moved;
                s.Slots[moved] = slot;
            }
            s.SlotIds.RemoveAt(last);
            s.Mesh.VisibleInstanceCount = s.SlotIds.Count;
        }
    }

    static StumpLayer CreateStumps(Tile tile)
    {
        int capacity = 0;
        for (int kind = TileBuilder.ConiferKind; kind <= TileBuilder.BroadleafKind; kind++)
            capacity += tile.Layers[kind]?.Base.Count ?? 0;
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = Decorations.Get(TileBuilder.StumpKind),
        };
        mm.InstanceCount = Math.Max(capacity, 1);
        mm.VisibleInstanceCount = 0;
        tile.Node.AddChild(new MultiMeshInstance3D { Name = "Stumps", Multimesh = mm });
        return new StumpLayer { Mesh = mm };
    }

    /// <summary>Restores every instance of a tile to its built state and removes its stumps.</summary>
    void ResetDecor(Tile tile)
    {
        ResetFar(tile);
        if (tile.Layers == null) return;
        foreach (var layer in tile.Layers)
        {
            if (layer == null) continue;
            foreach (int i in layer.Modified) layer.Mesh.SetInstanceTransform(i, layer.Base[i]);
            layer.Modified.Clear();
        }
        if (tile.Stumps != null)
        {
            tile.Stumps.Slots.Clear();
            tile.Stumps.SlotIds.Clear();
            tile.Stumps.Mesh.VisibleInstanceCount = 0;
        }
    }

    /// <summary>Re-evaluates partly mined rocks so regeneration shows; forgets rocks that are full, gone or not loaded.</summary>
    void RefreshRegrowth(double delta)
    {
        _regenTimer = Math.Min(_regenTimer - delta, RegenRefreshSeconds);
        if (_regenTimer > 0) return;
        _regenTimer = RegenRefreshSeconds;
        if (_changes == null || _shrunkRocks.Count == 0) return;
        _scratchIds.Clear();
        _scratchIds.AddRange(_shrunkRocks);
        foreach (var id in _scratchIds) ApplyToLoaded(id);
    }

    /// <summary>Index of a node's instance in a layer, or -1.</summary>
    static int IndexOf(DecorLayer layer, ResourceId id)
    {
        var ids = layer?.Ids;
        if (ids == null) return -1;
        int lo = 0, hi = ids.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            var m = ids[mid];
            int c = m.GZ != id.GZ ? m.GZ.CompareTo(id.GZ) : m.GX.CompareTo(id.GX);
            if (c == 0) return m.Kind == id.Kind ? mid : -1;
            if (c < 0) lo = mid + 1;
            else hi = mid - 1;
        }
        return -1;
    }

    static Vector3 LocalGround(TileKey key, double x, float ground, double z) =>
        new((float)(x - key.WorldX), ground, (float)(z - key.WorldZ));

    // ------------------------------------------------------------ streaming

    public override void _Process(double delta)
    {
        using var prof = ModularSandbox.Game.Profiler.Scope("terrain"); // 0.15 profiler
        if (_gen == null || _view.Rig?.Camera == null) return;
        long t0 = Stopwatch.GetTimestamp();
        using (ModularSandbox.Game.Profiler.Scope("terrain.drain")) Drain(); // 0.31 profiler sub-sections
        using (ModularSandbox.Game.Profiler.Scope("terrain.regrowth")) RefreshRegrowth(delta);

        var cam = _view.Rig.Camera.Position; // local (rebased) coordinates
        _replanTimer -= delta;
        if (_replanTimer <= 0 || cam.DistanceSquaredTo(_lastPlanCam) > 64f)
        {
            using var plan = ModularSandbox.Game.Profiler.Scope("terrain.plan");
            Plan(cam);
            _lastPlanCam = cam;
            _replanTimer = 0.25;
        }
        using (ModularSandbox.Game.Profiler.Scope("terrain.dispatch")) Dispatch();
        using (ModularSandbox.Game.Profiler.Scope("terrain.visibility")) UpdateVisibility();
        Stats.ProcessMsMax = Math.Max(Stats.ProcessMsMax, Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
    }

    /// <summary>Re-positions all tiles after a floating-origin shift.</summary>
    public void OnOriginChanged()
    {
        foreach (var t in _tiles.Values) t.Node.Position = LocalOrigin(t.Key);
        _lastPlanCam = new Vector3(float.MaxValue, 0, 0);
    }

    Vector3 LocalOrigin(TileKey k) => new((float)(k.WorldX - _view.OriginX), 0f, (float)(k.WorldZ - _view.OriginZ));

    void Plan(Vector3 camLocal)
    {
        _desired.Clear();
        _desiredSet.Clear();
        double cx = camLocal.X + _view.OriginX;
        double cz = camLocal.Z + _view.OriginZ;
        double above = Math.Max(0.0, _view.Rig.HeightAboveFocus);
        int rootSize = TileKey.Quads << RootLevel;

        double minX = Math.Max(cx - ViewRadius, _gen.MinX - EdgeMargin);
        double maxX = Math.Min(cx + ViewRadius, _gen.MaxX + EdgeMargin);
        double minZ = Math.Max(cz - ViewRadius, _gen.MinZ - EdgeMargin);
        double maxZ = Math.Min(cz + ViewRadius, _gen.MaxZ + EdgeMargin);
        int ix0 = (int)Math.Floor(minX / rootSize), ix1 = (int)Math.Floor(maxX / rootSize);
        int iz0 = (int)Math.Floor(minZ / rootSize), iz1 = (int)Math.Floor(maxZ / rootSize);

        for (int iz = iz0; iz <= iz1; iz++)
        for (int ix = ix0; ix <= ix1; ix++)
        {
            var key = new TileKey(RootLevel, ix, iz);
            if (RectDistance(key, cx, cz) > ViewRadius) continue;
            Refine(key, cx, cz, above);
        }
        if (Ahead is { } ahead) // 0.40: root tiles beyond the view radius
        {
            for (int iz = (int)Math.Floor((ahead.Z - AheadRadius) / rootSize); iz <= (int)Math.Floor((ahead.Z + AheadRadius) / rootSize); iz++)
            for (int ix = (int)Math.Floor((ahead.X - AheadRadius) / rootSize); ix <= (int)Math.Floor((ahead.X + AheadRadius) / rootSize); ix++)
            {
                var key = new TileKey(RootLevel, ix, iz);
                bool listed = ix >= ix0 && ix <= ix1 && iz >= iz0 && iz <= iz1 && RectDistance(key, cx, cz) <= ViewRadius;
                if (!listed && !OutsideWorld(key)) Refine(key, cx, cz, above);
            }
        }
        _desired.Sort((a, b) => a.Dist.CompareTo(b.Dist));
        foreach (var d in _desired) _desiredSet.Add(d.Key);
        _planX = cx;
        _planZ = cz;
        PlanFar();
    }

    /// <summary>
    /// Far decoration of loaded tiles: drops it beyond the range (or when the option is off) and
    /// lists the wanted tiles that still lack it, nearest first. Tiles about to be replaced keep theirs.
    /// </summary>
    void PlanFar()
    {
        _farWanted.Clear();
        float end = FarDecor.Range(DetailRange).End;
        foreach (var (key, tile) in _tiles)
        {
            double d = RectDistance(key, _planX, _planZ);
            if (tile.HasFar)
            {
                if (end <= 0f || d > end + FarDropMargin) DropFar(tile);
            }
            else if (end > 0f && key.Level >= FarDecor.RockMinLevel && !tile.Broken && d < end + FarBuildMargin
                     && _desiredSet.Contains(key) && !_farInFlight.Contains(key))
            {
                _farWanted.Add((key, d));
            }
        }
        _farWanted.Sort((a, b) => a.Dist.CompareTo(b.Dist));
    }

    /// <summary>True if a tile should carry far decoration (with <paramref name="margin"/> beyond the range end).</summary>
    bool WantsFar(TileKey key, float margin)
    {
        float end = FarDecor.Range(DetailRange).End;
        return end > 0f && key.Level >= FarDecor.RockMinLevel && RectDistance(key, _planX, _planZ) < end + margin;
    }

    static void DropFar(Tile tile)
    {
        if (tile.Far != null)
        {
            foreach (var layer in tile.Far)
            {
                if (layer == null) continue;
                layer.Node.QueueFree();
                layer.Mesh.Dispose(); // release the managed reference; the buffer goes with the node
            }
        }
        tile.Far = null;
        tile.HasFar = false;
    }

    void Refine(TileKey key, double cx, double cz, double above)
    {
        double flat = RectDistance(key, cx, cz);
        if (Ahead is { } p) flat = Math.Min(flat, RectDistance(key, p.X, p.Z)); // 0.40
        double dist = Math.Sqrt(flat * flat + above * above * 0.6);
        bool detail = _hasDetail && RectDistance(key, _detailX, _detailZ) < DetailRadius
            || Ahead is { } q && RectDistance(key, q.X, q.Z) < DetailRadius;
        if (key.Level > 0 && (dist < key.Size * LodFactor || detail))
        {
            int l = key.Level - 1;
            for (int dz = 0; dz < 2; dz++)
            for (int dx = 0; dx < 2; dx++)
            {
                var child = new TileKey(l, key.X * 2 + dx, key.Z * 2 + dz);
                if (OutsideWorld(child)) continue;
                Refine(child, cx, cz, above);
            }
            return;
        }
        _desired.Add((key, dist));
    }

    bool OutsideWorld(TileKey k) =>
        k.WorldX + k.Size < _gen.MinX - EdgeMargin || k.WorldX > _gen.MaxX + EdgeMargin ||
        k.WorldZ + k.Size < _gen.MinZ - EdgeMargin || k.WorldZ > _gen.MaxZ + EdgeMargin;

    static double RectDistance(TileKey k, double x, double z)
    {
        double dx = Math.Max(Math.Max(k.WorldX - x, 0.0), x - (k.WorldX + k.Size));
        double dz = Math.Max(Math.Max(k.WorldZ - z, 0.0), z - (k.WorldZ + k.Size));
        return Math.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>
    /// Starts worker jobs: missing tiles first (with their far decoration, so a tile and its trees
    /// appear together), then far decoration alone for loaded tiles that need it.
    /// </summary>
    void Dispatch()
    {
        DispatchRebuilds(); // 0.14: tiles whose ground changed (ramps)
        foreach (var (key, _) in _desired)
        {
            if (JobsInFlight >= _maxJobs) return;
            if (_tiles.ContainsKey(key) || _inFlight.Contains(key)) continue;
            _inFlight.Add(key);
            StartJob(key, terrain: true, far: WantsFar(key, FarBuildMargin));
        }
        foreach (var (key, _) in _farWanted)
        {
            if (JobsInFlight >= _maxJobs) return;
            if (_farInFlight.Contains(key) || !_tiles.TryGetValue(key, out var tile) || tile.HasFar) continue;
            _farInFlight.Add(key);
            StartJob(key, terrain: false, far: true);
        }
    }

    void StartJob(TileKey key, bool terrain, bool far)
    {
        var gen = _gen;
        var token = _cts.Token;
        var queue = _done;
        var changes = _changes;
        var job = new Job { Key = key, FarOnly = !terrain, Serial = _changeSerial, Changes = changes };
        Task.Run(() =>
        {
            if (token.IsCancellationRequested) return;
            // Below normal, so a burst of jobs (teleport, range change) does not starve the main and render threads.
            var thread = Thread.CurrentThread;
            var priority = thread.Priority;
            thread.Priority = ThreadPriority.BelowNormal;
            try
            {
                RunJob(job, gen, terrain, far, changes);
            }
            finally
            {
                thread.Priority = priority;
            }
            queue.Enqueue(job);
        }, token);
    }

    static void RunJob(Job job, WorldGenerator gen, bool terrain, bool far, WorldChanges changes)
    {
        var key = job.Key;
        {
            if (terrain)
            {
                long t0 = Stopwatch.GetTimestamp();
                try
                {
                    job.Terrain = TileBuilder.Build(gen, key);
                }
                catch (Exception e)
                {
                    job.Terrain = new TileData { Key = key, Error = e.ToString() };
                }
                job.TerrainMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            }
            if (far && job.Terrain?.Error == null)
            {
                try
                {
                    job.Far = FarDecor.Build(gen, key, changes);
                }
                catch (Exception e)
                {
                    job.Far = new FarTileData { Key = key, Error = e.ToString() };
                }
            }
        }
    }

    void Drain()
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed.TotalMilliseconds < 6.0 && _done.TryDequeue(out var job))
        {
            Stats.Record(job);
            if (job.FarOnly)
            {
                _farInFlight.Remove(job.Key);
                if (_tiles.TryGetValue(job.Key, out var loaded) && !loaded.HasFar && WantsFar(job.Key, FarDropMargin))
                    AttachFar(loaded, job);
                continue;
            }

            var data = job.Terrain;
            _inFlight.Remove(data.Key);
            // 0.14: a rebuilt tile (its ground changed) replaces the loaded one in place.
            Tile replaced = _rebuilding.Remove(data.Key) && _tiles.TryGetValue(data.Key, out var loadedTile) ? loadedTile : null;
            if (replaced == null && (!_desiredSet.Contains(data.Key) || _tiles.ContainsKey(data.Key))) continue;
            if (data.Error != null) GD.PushError($"[terrain] tile {data.Key} failed: {data.Error}");
            var tile = CreateTile(data);
            tile.Node.Position = LocalOrigin(data.Key);
            tile.Node.Visible = replaced?.Node.Visible ?? false;
            if (replaced != null)
            {
                DropFar(replaced);
                replaced.Node.QueueFree();
                _tiles.Remove(data.Key);
                Rebuilt++;
            }
            AddChild(tile.Node);
            _tiles[data.Key] = tile;
            ApplyArea(tile, far: false);
            if (job.Far != null && WantsFar(data.Key, FarDropMargin)) AttachFar(tile, job);
        }
        Stats.DrainMsMax = Math.Max(Stats.DrainMsMax, sw.Elapsed.TotalMilliseconds);
    }

    /// <summary>Creates the far decoration nodes of a tile from a worker result (one buffer upload per kind).</summary>
    void AttachFar(Tile tile, Job job)
    {
        var far = job.Far;
        if (far == null) return;
        tile.HasFar = true; // also after an error, so it is not retried every plan
        if (far.Error != null)
        {
            GD.PushError($"[terrain] far decoration of {far.Key} failed: {far.Error}");
            return;
        }
        long t0 = Stopwatch.GetTimestamp();
        for (int kind = 0; kind < far.Layers.Length; kind++)
        {
            var l = far.Layers[kind];
            if (l == null) continue;
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                Mesh = FarDecor.Get(kind, tile.Key.Level),
                CustomAabb = l.Bounds, // known from the worker: no bounds pass over the instances here
            };
            mm.InstanceCount = l.Count;
            mm.Buffer = l.Buffer;
            var node = new MultiMeshInstance3D
            {
                Name = FarNames[kind],
                Multimesh = mm,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            tile.Node.AddChild(node);
            var layer = new FarLayer { Mesh = mm, Node = node, Cells = l.Cells, Count = l.Count };
            if (l.Modified != null)
                foreach (var (index, size) in l.Modified) layer.Modified[index] = size;
            tile.Far ??= new FarLayer[far.Layers.Length];
            tile.Far[kind] = layer;
        }
        if (far.ShrunkRocks != null) _shrunkRocks.UnionWith(far.ShrunkRocks);
        if (tile.Far != null)
        {
            // Nodes changed while the worker built it: show their current state (unchanged ones
            // cost nothing). Another change set: start over from the built state.
            if (job.Changes != _changes) ResetFar(tile);
            ApplyArea(tile, near: false, changes: job.Serial != _changeSerial || job.Changes != _changes);
        }
        Stats.AttachMsMax = Math.Max(Stats.AttachMsMax, Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
    }

    static Tile CreateTile(TileData d)
    {
        var node = new Node3D { Name = $"Tile_{d.Key.Level}_{d.Key.X}_{d.Key.Z}" };
        var tile = new Tile { Node = node, Key = d.Key };
        if (d.Error != null || d.Vertices == null)
        {
            tile.Broken = true;
            return tile;
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = d.Vertices;
        arrays[(int)Mesh.ArrayType.Normal] = d.Normals;
        arrays[(int)Mesh.ArrayType.Color] = d.Weights0;
        arrays[(int)Mesh.ArrayType.TexUV] = d.Weights1;
        arrays[(int)Mesh.ArrayType.TexUV2] = d.Weights2;
        arrays[(int)Mesh.ArrayType.Index] = d.Indices;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        node.AddChild(new MeshInstance3D
        {
            Mesh = mesh,
            MaterialOverride = TerrainMaterials.Terrain,
            CastShadow = d.Key.Level <= 2
                ? GeometryInstance3D.ShadowCastingSetting.On
                : GeometryInstance3D.ShadowCastingSetting.Off,
        });

        for (int kind = 0; kind < d.Decor.Length; kind++)
        {
            var list = d.Decor[kind];
            if (list.Count == 0) continue;
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                Mesh = Decorations.Get(kind),
            };
            mm.InstanceCount = list.Count;
            for (int i = 0; i < list.Count; i++)
            {
                mm.SetInstanceTransform(i, list[i]);
                mm.SetInstanceColor(i, d.DecorColors[kind][i]);
            }
            node.AddChild(new MultiMeshInstance3D { Multimesh = mm });

            var ids = d.DecorIds[kind];
            tile.Layers ??= new DecorLayer[d.Decor.Length];
            tile.Layers[kind] = new DecorLayer
            {
                Mesh = mm,
                Base = list,
                Ids = ids.Count == list.Count ? ids : null, // without ids the instances cannot change
                Trees = kind < d.TreeSpots.Length ? d.TreeSpots[kind] : null,
                Rocks = kind == TileBuilder.RockKind ? d.RockSpots : null,
            };
        }
        return tile;
    }

    void UpdateVisibility()
    {
        _blocked.Clear();
        _remove.Clear();
        foreach (var (key, _) in _tiles)
        {
            if (_desiredSet.Contains(key)) continue;
            bool allReady = true;
            foreach (var (d, _) in _desired)
            {
                if (key.Overlaps(d) && !_tiles.ContainsKey(d))
                {
                    allReady = false;
                    break;
                }
            }
            if (allReady)
            {
                _remove.Add(key);
                continue;
            }
            foreach (var (d, _) in _desired)
                if (key.Overlaps(d)) _blocked.Add(d);
        }
        foreach (var key in _remove)
        {
            var tile = _tiles[key];
            DropFar(tile);
            tile.Node.QueueFree();
            _tiles.Remove(key);
        }

        int ready = 0;
        foreach (var (key, _) in _desired)
        {
            if (!_tiles.TryGetValue(key, out var tile)) continue;
            bool visible = !_blocked.Contains(key);
            if (tile.Node.Visible != visible) tile.Node.Visible = visible;
            if (visible) ready++;
        }
        DesiredCount = _desired.Count;
        ReadyCount = ready;
        IsSettled = DesiredCount > 0 && ready == DesiredCount;
    }

    // ------------------------------------------------------------ 0.14: rebuilding tiles whose ground changed

    readonly HashSet<TileKey> _rebuild = new();
    readonly HashSet<TileKey> _rebuilding = new();

    /// <summary>Loaded tiles rebuilt so far because their ground changed (tests).</summary>
    public int Rebuilt { get; private set; }
    /// <summary>Tiles still waiting for or being rebuilt (tests).</summary>
    public int RebuildsPending => _rebuild.Count + _rebuilding.Count;

    /// <summary>
    /// The ground heights in this world rectangle changed (a finished ramp): every loaded or loading tile that
    /// touches it is built again on a worker and replaces the old one when ready (the old one stays until then).
    /// </summary>
    public void RebuildArea(double x0, double z0, double x1, double z1)
    {
        x0 -= 2; z0 -= 2; x1 += 2; z1 += 2; // tiles sample one step beyond their edge (normals)
        foreach (var key in _tiles.Keys)
            if (key.WorldX <= x1 && key.WorldX + key.Size >= x0 && key.WorldZ <= z1 && key.WorldZ + key.Size >= z0) _rebuild.Add(key);
        foreach (var key in _inFlight)
            if (key.WorldX <= x1 && key.WorldX + key.Size >= x0 && key.WorldZ <= z1 && key.WorldZ + key.Size >= z0) _rebuild.Add(key);
    }

    void DispatchRebuilds()
    {
        if (_rebuild.Count == 0) return;
        List<TileKey> start = null;
        foreach (var key in _rebuild)
        {
            if (_inFlight.Contains(key)) continue; // an older build of it is still running: after that one
            (start ??= new List<TileKey>()).Add(key);
        }
        if (start == null) return;
        foreach (var key in start)
        {
            _rebuild.Remove(key);
            if (!_tiles.TryGetValue(key, out var tile)) continue; // not loaded (any more): built fresh when wanted
            _inFlight.Add(key);
            _rebuilding.Add(key);
            StartJob(key, terrain: true, far: tile.HasFar && WantsFar(key, FarDropMargin));
        }
    }

    /// <summary>Build and upload timings (main thread), for tests and tuning.</summary>
    static class Stats
    {
        public static int TerrainJobs, FarJobs;
        public static double TerrainMs, TerrainMsMax, FarMs, FarMsMax, AttachMsMax, DrainMsMax, ProcessMsMax;
        public static long FarInstances;

        public static void Record(Job job)
        {
            if (!job.FarOnly)
            {
                TerrainJobs++;
                TerrainMs += job.TerrainMs;
                TerrainMsMax = Math.Max(TerrainMsMax, job.TerrainMs);
            }
            if (job.Far == null) return;
            FarJobs++;
            FarMs += job.Far.BuildMs;
            FarMsMax = Math.Max(FarMsMax, job.Far.BuildMs);
            foreach (var l in job.Far.Layers) FarInstances += l?.Count ?? 0;
        }
    }

    /// <summary>Summary of <see cref="Stats"/> since the last call (resets it).</summary>
    internal static string DebugStats()
    {
        string text = $"terrain jobs {Stats.TerrainJobs} (avg {Stats.TerrainMs / Math.Max(1, Stats.TerrainJobs):0.0} ms, max {Stats.TerrainMsMax:0.0} ms), " +
                      $"far jobs {Stats.FarJobs} (avg {Stats.FarMs / Math.Max(1, Stats.FarJobs):0.0} ms, max {Stats.FarMsMax:0.0} ms, {Stats.FarInstances} instances), " +
                      $"attach max {Stats.AttachMsMax:0.00} ms, drain max {Stats.DrainMsMax:0.00} ms, process max {Stats.ProcessMsMax:0.00} ms";
        Stats.TerrainJobs = Stats.FarJobs = 0;
        Stats.TerrainMs = Stats.TerrainMsMax = Stats.FarMs = Stats.FarMsMax = Stats.AttachMsMax = Stats.DrainMsMax = Stats.ProcessMsMax = 0;
        Stats.FarInstances = 0;
        return text;
    }
}
