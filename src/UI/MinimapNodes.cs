using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// 0.33 (N2): forest and rocks of the corner minimap. The real trees and rocks (the generator's <see cref="DecorRules"/>
/// spots with the world changes baked in: felled trees and used-up rocks gone, planted and regrown trees added) are
/// painted as dots into a transparent RGBA texture per map chunk (same chunk grid as <see cref="MapTerrain"/>, levels
/// 0..<see cref="MinimapContentRules.NodeMaxLod"/>), on background threads. Drawing is one texture per visible chunk; no
/// node is looked at per frame. A node change (<see cref="WorldChanges.Changed"/>: felled, regrown, mined, planted – on a
/// client what the server sent) marks the chunks it touches; they are baked again at most every
/// <see cref="MinimapContentRules.RefreshSeconds"/> while visible (the old texture stays until the new one is ready).
/// </summary>
public sealed class MinimapNodes : IDisposable
{
    public const int ChunkPx = MapTerrain.ChunkPx;
    const int MaxJobs = 2, MaxChunks = 48, UploadsPerFrame = 4;

    readonly record struct Key(int Lod, int X, int Z);

    sealed class Chunk
    {
        public ImageTexture Tex;
        public bool Pending, Rebaking;
        public ulong LastUsed;
        public int Trees, Rocks;
    }

    readonly WorldGenerator _gen;
    readonly WorldChanges _changes;
    readonly Dictionary<Key, Chunk> _chunks = new();
    readonly ConcurrentQueue<(Key Key, byte[] Px, int Trees, int Rocks, double Ms)> _done = new();
    readonly CancellationTokenSource _cts = new();
    readonly Dictionary<Key, float> _wanted = new();
    readonly HashSet<Key> _dirty = new();
    readonly List<Key> _keep = new();
    int _running;
    ulong _frame;
    double _clock, _lastRefresh = double.NegativeInfinity;
    double _totalMs;

    public WorldGenerator Generator => _gen;
    public WorldChanges Changes => _changes;
    /// <summary>Chunks with a texture (tests).</summary>
    public int ReadyCount { get; private set; }
    /// <summary>Chunks baked so far (first bakes and re-bakes) and their average time (ms, background thread).</summary>
    public int Rendered { get; private set; }
    public double AverageMs => Rendered == 0 ? 0 : _totalMs / Rendered;
    /// <summary>Chunks baked again after a node change (tests).</summary>
    public int Rebakes { get; private set; }
    /// <summary>Chunks waiting for their next bake after a node change.</summary>
    public int DirtyCount => _dirty.Count;

    public MinimapNodes(WorldGenerator gen, WorldChanges changes)
    {
        _gen = gen;
        _changes = changes;
        if (_changes != null) _changes.Changed += OnNodeChanged;
    }

    public void Dispose()
    {
        _cts.Cancel();
        if (_changes != null) _changes.Changed -= OnNodeChanged;
    }

    void OnNodeChanged(ResourceId id)
    {
        var (x0, z0, x1, z1) = MinimapContentRules.NodeRect(id);
        foreach (var (lod, cx, cz) in MinimapContentRules.ChunksTouching(x0, z0, x1, z1, ChunkPx))
        {
            var key = new Key(lod, cx, cz);
            if (_chunks.ContainsKey(key)) _dirty.Add(key);
        }
    }

    static double ChunkMetres(int lod) => MinimapContentRules.ChunkMetres(ChunkPx, lod);

    /// <summary>Level for a view scale (as <see cref="MapTerrain.LodFor"/>, at most <see cref="MinimapContentRules.NodeMaxLod"/>).</summary>
    public static int LodFor(float metresPerPixel) =>
        Math.Clamp((int)Math.Floor(Math.Log2(Math.Max(metresPerPixel, 1f) + 1e-4)), 0, MinimapContentRules.NodeMaxLod);

    /// <summary>Trees and rocks baked into the chunk at the level of <paramref name="metresPerPixel"/> that holds (x, z) (tests; -1 = not baked yet).</summary>
    public (int Trees, int Rocks) CountAt(double x, double z, float metresPerPixel)
    {
        int lod = LodFor(metresPerPixel);
        double size = ChunkMetres(lod);
        var key = new Key(lod, (int)Math.Floor(x / size), (int)Math.Floor(z / size));
        return _chunks.TryGetValue(key, out var ch) && ch.Tex != null ? (ch.Trees, ch.Rocks) : (-1, -1);
    }

    /// <summary>Trees and rocks of all baked chunks at a level (tests).</summary>
    public (int Trees, int Rocks) Totals(float metresPerPixel)
    {
        int lod = LodFor(metresPerPixel), t = 0, r = 0;
        foreach (var (key, ch) in _chunks)
            if (key.Lod == lod && ch.Tex != null)
            {
                t += ch.Trees;
                r += ch.Rocks;
            }
        return (t, r);
    }

    /// <summary>Draws the visible chunks on the context's canvas (its transform is set by the caller) and asks for missing ones.</summary>
    public void Draw(MapDrawContext c)
    {
        _frame = Engine.GetProcessFrames();
        int lod = LodFor(c.MetresPerPixel);
        double size = ChunkMetres(lod);
        var (x0, z0) = c.ToWorld(Vector2.Zero);
        var (x1, z1) = c.ToWorld(c.Size);
        x0 = Math.Max(x0, _gen.MinX);
        z0 = Math.Max(z0, _gen.MinZ);
        x1 = Math.Min(x1, _gen.MaxX);
        z1 = Math.Min(z1, _gen.MaxZ);
        if (x1 <= x0 || z1 <= z0) return;
        int cx0 = (int)Math.Floor(x0 / size), cx1 = (int)Math.Floor((x1 - 1e-6) / size);
        int cz0 = (int)Math.Floor(z0 / size), cz1 = (int)Math.Floor((z1 - 1e-6) / size);
        float px = (float)(size / c.MetresPerPixel);
        for (int cz = cz0; cz <= cz1; cz++)
        {
            for (int cx = cx0; cx <= cx1; cx++)
            {
                var key = new Key(lod, cx, cz);
                var dest = new Rect2(c.ToScreen(cx * size, cz * size), new Vector2(px, px));
                if (TryTexture(key, out var tex))
                {
                    c.Canvas.DrawTextureRect(tex, dest, false);
                    continue;
                }
                float dist = (float)(Math.Abs((cx + 0.5) * size - c.CenterX) + Math.Abs((cz + 0.5) * size - c.CenterZ));
                Want(key, dist);
                // A coarser chunk that is ready stands in.
                for (int l = lod + 1; l <= MinimapContentRules.NodeMaxLod; l++)
                {
                    int f = 1 << (l - lod);
                    var parent = new Key(l, FloorDiv(cx, f), FloorDiv(cz, f));
                    if (!TryTexture(parent, out var ptex)) continue;
                    float sub = ChunkPx / (float)f;
                    c.Canvas.DrawTextureRectRegion(ptex, dest, new Rect2((cx - parent.X * f) * sub, (cz - parent.Z * f) * sub, sub, sub));
                    break;
                }
            }
        }
    }

    static int FloorDiv(int a, int b) => (int)Math.Floor(a / (double)b);

    bool TryTexture(Key key, out ImageTexture tex)
    {
        tex = null;
        if (!_chunks.TryGetValue(key, out var ch) || ch.Tex == null) return false;
        ch.LastUsed = _frame;
        tex = ch.Tex;
        return true;
    }

    void Want(Key key, float priority)
    {
        if (_chunks.ContainsKey(key)) return;
        if (!_wanted.TryGetValue(key, out var p) || priority < p) _wanted[key] = priority;
    }

    /// <summary>Main thread, every frame while the minimap is shown: uploads finished bakes, bakes changed chunks again (throttled), starts new ones, evicts old ones.</summary>
    public void Process(double delta)
    {
        _clock += delta;
        ulong frame = Engine.GetProcessFrames();
        for (int i = 0; i < UploadsPerFrame && _done.TryDequeue(out var r); i++)
        {
            _running--;
            if (!_chunks.TryGetValue(r.Key, out var ch)) continue;
            bool again = ch.Rebaking;
            ch.Pending = ch.Rebaking = false;
            if (r.Px == null)
            {
                if (ch.Tex == null) _chunks.Remove(r.Key);
                continue;
            }
            var img = Image.CreateFromData(ChunkPx, ChunkPx, false, Image.Format.Rgba8, r.Px);
            if (ch.Tex == null)
            {
                ch.Tex = ImageTexture.CreateFromImage(img);
                ReadyCount++;
            }
            else ch.Tex.Update(img);
            ch.Trees = r.Trees;
            ch.Rocks = r.Rocks;
            ch.LastUsed = frame;
            Rendered++;
            if (again) Rebakes++;
            _totalMs += r.Ms;
        }

        // Changed nodes: the visible chunks over them are baked again, the others forgotten (baked anew when needed).
        if (MinimapContentRules.RefreshDue(_clock, _lastRefresh, _dirty.Count))
        {
            _lastRefresh = _clock;
            _keep.Clear();
            int started = 0;
            foreach (var key in _dirty)
            {
                if (!_chunks.TryGetValue(key, out var ch)) continue;
                if (ch.Pending || ch.Rebaking || started >= MaxJobs * 2)
                {
                    _keep.Add(key); // the bake running now may miss the change: again next turn
                    continue;
                }
                if (ch.Tex == null || frame - ch.LastUsed > 30)
                {
                    if (ch.Tex != null) ReadyCount--;
                    _chunks.Remove(key);
                    continue;
                }
                ch.Rebaking = true;
                Start(key);
                started++;
            }
            _dirty.Clear();
            foreach (var key in _keep) _dirty.Add(key);
        }

        if (_wanted.Count > 0 && _running < MaxJobs)
        {
            foreach (var (key, _) in _wanted.OrderBy(kv => kv.Value).Take(MaxJobs - _running).ToList())
            {
                _chunks[key] = new Chunk { Pending = true, LastUsed = frame };
                Start(key);
            }
        }
        _wanted.Clear(); // asked for again by the next draw

        if (_chunks.Count > MaxChunks)
        {
            foreach (var key in _chunks.Where(kv => !kv.Value.Pending && !kv.Value.Rebaking).OrderBy(kv => kv.Value.LastUsed)
                         .Take(_chunks.Count - MaxChunks).Select(kv => kv.Key).ToList())
            {
                if (_chunks[key].Tex != null) ReadyCount--;
                _chunks.Remove(key);
                _dirty.Remove(key);
            }
        }
    }

    void Start(Key key)
    {
        _running++;
        var token = _cts.Token;
        var gen = _gen;
        var changes = _changes;
        Task.Run(() =>
        {
            try
            {
                if (token.IsCancellationRequested)
                {
                    _done.Enqueue((key, null, 0, 0, 0));
                    return;
                }
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var (px, trees, rocks) = Render(gen, changes, key.Lod, key.X, key.Z, token);
                _done.Enqueue((key, px, trees, rocks, sw.Elapsed.TotalMilliseconds));
            }
            catch (Exception e)
            {
                GD.PushWarning($"[minimap] chunk {key} failed: {e.Message}");
                _done.Enqueue((key, null, 0, 0, 0));
            }
        });
    }

    // ---------------------------------------------------------------- baking (background thread)

    static readonly Color Sapling = new(0.48f, 0.78f, 0.30f);
    static Color DotColor(TreeKind kind) => kind switch
    {
        TreeKind.Conifer or TreeKind.SnowConifer => new(0.06f, 0.26f, 0.12f),
        TreeKind.Jungle or TreeKind.Palm => new(0.02f, 0.22f, 0.12f),
        TreeKind.JungleBush or TreeKind.Fern => new(0.10f, 0.42f, 0.16f),
        TreeKind.Umbrella => new(0.36f, 0.42f, 0.12f),
        TreeKind.Cactus => new(0.24f, 0.46f, 0.22f),
        TreeKind.DryShrub => new(0.52f, 0.42f, 0.22f),
        _ => new(0.13f, 0.36f, 0.10f),
    };

    const float TreeMinPx = 0.95f, RockMinPx = 1.1f;
    static readonly Color RockFill = new(0.70f, 0.68f, 0.64f), RockRim = new(0.22f, 0.21f, 0.20f);

    /// <summary>
    /// The dots of one chunk (RGBA8, <see cref="ChunkPx"/>²) and the trees and rocks whose spot lies inside it. Nodes up to
    /// <see cref="MinimapContentRules.NodeMargin"/> outside are painted too, so dots on a chunk border are not cut.
    /// </summary>
    internal static (byte[] Px, int Trees, int Rocks) Render(WorldGenerator gen, WorldChanges changes, int lod, int cx, int cz, CancellationToken token)
    {
        double mpp = 1 << lod, size = ChunkMetres(lod);
        double x0 = cx * size, z0 = cz * size, m = MinimapContentRules.NodeMargin;
        var px = new byte[ChunkPx * ChunkPx * 4];
        var touched = new Dictionary<ResourceId, ResourceState>();
        if (changes != null)
            foreach (var kv in changes.InArea(x0 - m - ResourceId.RockGrid, z0 - m - ResourceId.RockGrid, x0 + size + m, z0 + size + m))
                touched[kv.Key] = kv.Value;
        int trees = 0, rocks = 0;
        bool Inside(double x, double z) => x >= x0 && x < x0 + size && z >= z0 && z < z0 + size;
        // Dots keep a least size in pixels, so single trees and rocks stay readable when zoomed out (a forest closes up).
        bool Dot(double x, double z, float radiusM, float minPx, Color col, float a) =>
            MinimapContentRules.Stamp(px, ChunkPx, (float)((x - x0) / mpp), (float)((z - z0) / mpp), Math.Max(minPx, (float)(radiusM / mpp)), col.R, col.G, col.B, a);

        // Trees of the generator (4 m grid) that still stand.
        long gx0 = (long)Math.Floor((x0 - m) / DecorRules.TreeGrid), gx1 = (long)Math.Floor((x0 + size + m) / DecorRules.TreeGrid);
        long gz0 = (long)Math.Floor((z0 - m) / DecorRules.TreeGrid), gz1 = (long)Math.Floor((z0 + size + m) / DecorRules.TreeGrid);
        for (long gz = gz0; gz <= gz1; gz++)
        {
            if (token.IsCancellationRequested) return (null, 0, 0);
            for (long gx = gx0; gx <= gx1; gx++)
            {
                touched.TryGetValue(new ResourceId(ResourceKind.Tree, gx, gz), out var s);
                if (!MinimapContentRules.NaturalTreeShown(s) || !DecorRules.TryTree(gen, gx, gz, out var t)) continue;
                Dot(t.X, t.Z, MinimapContentRules.TreeRadius(t.Scale), TreeMinPx, DotColor(t.Kind), t.Bush ? 0.6f : 0.95f);
                if (!t.Bush && Inside(t.X, t.Z)) trees++;
            }
        }
        // Planted and regrown trees (saplings small and light).
        foreach (var (id, s) in touched)
        {
            if (id.Kind != ResourceKind.Tree) continue;
            int k = MinimapContentRules.PlantedTree(s);
            if (k == 0) continue;
            var pl = s.Plant;
            if (k == 2) Dot(pl.X, pl.Z, MinimapContentRules.TreeRadius(pl.Scale), TreeMinPx, DotColor(pl.Kind), 0.95f);
            else Dot(pl.X, pl.Z, 0.6f, 0.75f, Sapling, 0.8f);
            if (k == 2 && Inside(pl.X, pl.Z)) trees++;
        }
        // Rocks (8 m grid) until used up, over the trees; a dark rim where they are big enough.
        gx0 = (long)Math.Floor((x0 - m) / DecorRules.RockGrid);
        gx1 = (long)Math.Floor((x0 + size + m) / DecorRules.RockGrid);
        gz0 = (long)Math.Floor((z0 - m) / DecorRules.RockGrid);
        gz1 = (long)Math.Floor((z0 + size + m) / DecorRules.RockGrid);
        for (long gz = gz0; gz <= gz1; gz++)
        {
            if (token.IsCancellationRequested) return (null, 0, 0);
            for (long gx = gx0; gx <= gx1; gx++)
            {
                touched.TryGetValue(new ResourceId(ResourceKind.Rock, gx, gz), out var s);
                if (!MinimapContentRules.RockShown(s) || !DecorRules.TryRock(gen, gx, gz, out var r)) continue;
                float radius = MinimapContentRules.RockRadius(r.Scale);
                float rpx = Math.Max(RockMinPx, (float)(radius / mpp));
                Dot(r.X, r.Z, 0f, rpx + 0.8f, RockRim, 0.8f);
                Dot(r.X, r.Z, 0f, rpx, RockFill, 1f);
                if (Inside(r.X, r.Z)) rocks++;
            }
        }
        return (px, trees, rocks);
    }
}
