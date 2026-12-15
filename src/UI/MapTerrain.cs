using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.World;

namespace Gnomeworks.UI;

/// <summary>
/// Terrain images of the map (0.13), made lazily from the <see cref="WorldGenerator"/> (its public API only:
/// Height, Biomes, Materials and the rules of Vegetation) in square chunks of <see cref="ChunkPx"/> pixels.
/// Level of detail <c>lod</c> has 2^lod metres per pixel. Chunks are rendered on background threads (at most
/// <see cref="MaxJobs"/> at a time, nearest to the view centre first), turned into textures on the main thread in
/// <see cref="Process"/> and kept until <see cref="MaxChunks"/> is exceeded (least recently drawn go first).
/// While a chunk is missing, a coarser one that is ready stands in. Each chunk has two images: the biome
/// colours (water by depth, hill shading) and a transparent resource overlay (forests green, rocks grey).
/// 0.42: one instance per world look for the whole session (<see cref="For"/>: loading the world again keeps the
/// textures), and finished chunks go to a disk cache (<see cref="MapTileCache"/>) that later sessions read instead of
/// rendering. Only chunks a terrain edit touches are rendered again (<see cref="Invalidate"/>).
/// </summary>
public sealed class MapTerrain : IDisposable
{
    public enum Kind { Biome, Resources, Ore } // 0.34: Ore = the ore deposits for mines (VeinRules: iron, coal)

    public const int ChunkPx = 128;
    public const int MaxJobs = 3;
    public const int MaxChunks = 384;
    /// <summary>0.42: worlds whose map stays in memory during a session (the last ones shown).</summary>
    public const int SessionWorlds = 2;
    const int UploadsPerFrame = 8;

    readonly record struct Key(int Lod, int X, int Z);

    sealed class Chunk
    {
        public ImageTexture Biome, Resources, Iron;
        public bool Pending;
        public ulong LastUsed;
        /// <summary>0.42: a terrain edit reached into the chunk when it was rendered.</summary>
        public bool Edited;
    }

    WorldGenerator _gen;
    readonly MapTileCache _disk;
    readonly Dictionary<Key, Chunk> _chunks = new();
    readonly ConcurrentQueue<(Key Key, byte[] Biome, byte[] Res, byte[] Iron, double Ms, bool FromDisk, bool Edited)> _done = new();
    readonly CancellationTokenSource _cts = new();
    readonly Dictionary<Key, float> _wanted = new();
    int _running;
    ulong _frame;

    /// <summary>Coarsest level: one chunk covers the whole world.</summary>
    public int MaxLod { get; }
    /// <summary>Chunks with textures (tests, debug).</summary>
    public int ReadyCount { get; private set; }
    /// <summary>Chunks rendered so far and their average time (ms, background thread).</summary>
    public int Rendered { get; private set; }
    public double AverageMs => Rendered == 0 ? 0 : _totalMs / Rendered;
    /// <summary>0.42: chunks read from the disk cache instead of being rendered, and their average time (ms).</summary>
    public int Loaded { get; private set; }
    public double AverageLoadMs => Loaded == 0 ? 0 : _loadMs / Loaded;
    /// <summary>0.42: the disk cache of this world (tests).</summary>
    public MapTileCache Disk => _disk;
    double _loadMs;
    /// <summary>True while chunks are being rendered or waiting.</summary>
    public bool Busy => _running > 0 || !_done.IsEmpty || _wanted.Count > 0;
    double _totalMs;

    public WorldGenerator Generator => _gen;

    /// <param name="disk">0.42: false = no disk cache (tests that measure the rendering).</param>
    public MapTerrain(WorldGenerator gen, bool disk = true)
    {
        _gen = gen;
        _disk = disk ? MapTileCache.For(gen) : null;
        Key0 = MapTileCache.KeyOf(gen);
        int lod = 0;
        while (ChunkPx * (double)(1 << lod) < Math.Max(gen.Width, gen.Depth) && lod < 16) lod++;
        MaxLod = lod;
        if (gen.Edits != null) gen.Edits.Changed += OnTerrainEdit; // 0.14: ramps change the ground
    }

    /// <summary>0.42: the world look this map shows (MapTileCache.KeyOf).</summary>
    public string Key0 { get; }

    public void Dispose()
    {
        _cts.Cancel();
        if (_gen.Edits != null) _gen.Edits.Changed -= OnTerrainEdit;
        _session.Remove(this);
    }

    // ---------------------------------------------------------------- 0.42 session cache

    static readonly List<MapTerrain> _session = new();

    /// <summary>
    /// The map of a world for this session: the one shown before when the world looks the same (same seed, size, map type:
    /// e.g. after loading it again), bound to the new generator; else a new one. At most <see cref="SessionWorlds"/> stay.
    /// </summary>
    public static MapTerrain For(WorldGenerator gen)
    {
        string key = MapTileCache.KeyOf(gen);
        var t = _session.FirstOrDefault(m => m.Key0 == key);
        if (t != null)
        {
            _session.Remove(t);
            t.Rebind(gen);
        }
        else t = new MapTerrain(gen);
        _session.Insert(0, t);
        while (_session.Count > SessionWorlds) _session[^1].Dispose();
        return t;
    }

    /// <summary>Tests: forgets the session's maps (as after a restart of the game; the disk cache stays).</summary>
    public static void ForgetSession()
    {
        foreach (var t in _session.ToList()) t.Dispose();
    }

    /// <summary>0.42: the same world again with a new generator: chunks that had or now have terrain edits are dropped.</summary>
    void Rebind(WorldGenerator gen)
    {
        if (ReferenceEquals(gen, _gen)) return;
        if (_gen.Edits != null) _gen.Edits.Changed -= OnTerrainEdit;
        _gen = gen;
        if (gen.Edits != null) gen.Edits.Changed += OnTerrainEdit;
        foreach (var (key, ch) in _chunks.ToList())
        {
            if (ch.Pending) continue;
            var (x0, z0, x1, z1) = Bounds(key);
            if (!ch.Edited && gen.Edits?.AnyIn(x0, z0, x1, z1) != true) continue;
            _chunks.Remove(key);
            ReadyCount--;
        }
    }

    /// <summary>World rectangle a chunk's pixels depend on (its area and the border of the hill shading).</summary>
    static (double X0, double Z0, double X1, double Z1) Bounds(Key key)
    {
        double size = ChunkMetres(key.Lod), pad = 3 * (double)(1 << key.Lod);
        return (key.X * size - pad, key.Z * size - pad, (key.X + 1) * size + pad, (key.Z + 1) * size + pad);
    }

    void OnTerrainEdit(Gnomeworks.Game.TerrainEdit edit, bool heights)
    {
        if (!heights) return;
        var (x0, z0, x1, z1) = Gnomeworks.Game.RampRules.Bounds(edit);
        Invalidate(x0, z0, x1, z1);
    }

    /// <summary>0.14: the ground in this world rectangle changed: finished chunks over it are rendered again when drawn.</summary>
    public void Invalidate(double x0, double z0, double x1, double z1)
    {
        foreach (var (key, _) in _chunks.Where(kv => !kv.Value.Pending).ToList())
        {
            double size = ChunkMetres(key.Lod);
            if (key.X * size > x1 || (key.X + 1) * size < x0 || key.Z * size > z1 || (key.Z + 1) * size < z0) continue;
            _chunks.Remove(key);
            ReadyCount--;
        }
    }

    static double ChunkMetres(int lod) => ChunkPx * (double)(1 << lod);

    /// <summary>Level of detail for a view scale: about one texel per screen pixel.</summary>
    public int LodFor(float metresPerPixel) => Math.Clamp((int)Math.Floor(Math.Log2(Math.Max(metresPerPixel, 1f) + 1e-4)), 0, MaxLod);

    /// <summary>Draws the visible chunks of one image kind and asks for the missing ones.</summary>
    public void Draw(MapDrawContext c, Kind kind)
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
        var (mx, mz) = (c.CenterX, c.CenterZ);
        for (int cz = cz0; cz <= cz1; cz++)
        {
            for (int cx = cx0; cx <= cx1; cx++)
            {
                var key = new Key(lod, cx, cz);
                var dest = new Rect2(c.ToScreen(cx * size, cz * size), new Vector2((float)(size / c.MetresPerPixel), (float)(size / c.MetresPerPixel)));
                float dist = (float)(Math.Abs((cx + 0.5) * size - mx) + Math.Abs((cz + 0.5) * size - mz));
                if (TryTexture(key, kind, out var tex))
                {
                    c.Canvas.DrawTextureRect(tex, dest, false);
                    continue;
                }
                Want(key, dist);
                // A coarser chunk that is ready stands in (and the one two levels up is wanted soon: cheap cover).
                for (int l = lod + 1; l <= MaxLod; l++)
                {
                    int f = 1 << (l - lod);
                    var parent = new Key(l, FloorDiv(cx, f), FloorDiv(cz, f));
                    if (l == lod + 2 || l == MaxLod) Want(parent, dist * 0.25f - 1e7f / (l + 1));
                    if (!TryTexture(parent, kind, out var ptex)) continue;
                    float sub = ChunkPx / (float)f;
                    var src = new Rect2((cx - parent.X * f) * sub, (cz - parent.Z * f) * sub, sub, sub);
                    c.Canvas.DrawTextureRectRegion(ptex, dest, src);
                    break;
                }
            }
        }
    }

    static int FloorDiv(int a, int b) => (int)Math.Floor(a / (double)b);

    bool TryTexture(Key key, Kind kind, out ImageTexture tex)
    {
        tex = null;
        if (!_chunks.TryGetValue(key, out var ch) || ch.Pending) return false;
        ch.LastUsed = _frame;
        tex = kind == Kind.Biome ? ch.Biome : kind == Kind.Ore ? ch.Iron : ch.Resources;
        return tex != null;
    }

    void Want(Key key, float priority)
    {
        if (_chunks.ContainsKey(key)) return;
        if (!_wanted.TryGetValue(key, out var p) || priority < p) _wanted[key] = priority;
    }

    /// <summary>Main thread, every frame while a map is shown: uploads finished chunks, starts new ones, evicts old ones.</summary>
    public void Process()
    {
        for (int i = 0; i < UploadsPerFrame && _done.TryDequeue(out var r); i++)
        {
            _running--;
            if (!_chunks.TryGetValue(r.Key, out var ch)) continue;
            if (r.Biome == null)
            {
                _chunks.Remove(r.Key);
                continue;
            }
            ch.Biome = ImageTexture.CreateFromImage(Image.CreateFromData(ChunkPx, ChunkPx, false, Image.Format.Rgb8, r.Biome));
            ch.Resources = ImageTexture.CreateFromImage(Image.CreateFromData(ChunkPx, ChunkPx, false, Image.Format.Rgba8, r.Res));
            ch.Iron = r.Iron == null ? null : ImageTexture.CreateFromImage(Image.CreateFromData(ChunkPx, ChunkPx, false, Image.Format.Rgba8, r.Iron)); // 0.34
            ch.Pending = false;
            ch.Edited = r.Edited;
            ch.LastUsed = Engine.GetProcessFrames();
            ReadyCount++;
            if (r.FromDisk)
            {
                Loaded++;
                _loadMs += r.Ms;
            }
            else
            {
                Rendered++;
                _totalMs += r.Ms;
            }
        }

        if (_wanted.Count > 0 && _running < MaxJobs)
        {
            foreach (var (key, _) in _wanted.OrderBy(kv => kv.Value).Take(MaxJobs - _running).ToList())
            {
                _chunks[key] = new Chunk { Pending = true, LastUsed = Engine.GetProcessFrames() };
                _running++;
                var token = _cts.Token;
                Task.Run(() => RenderJob(key, token));
            }
        }
        _wanted.Clear(); // asked for again by the next draw

        if (_chunks.Count > MaxChunks)
        {
            foreach (var key in _chunks.Where(kv => !kv.Value.Pending).OrderBy(kv => kv.Value.LastUsed).Take(_chunks.Count - MaxChunks).Select(kv => kv.Key).ToList())
            {
                _chunks.Remove(key);
                ReadyCount--;
            }
        }
    }

    void RenderJob(Key key, CancellationToken token)
    {
        try
        {
            if (token.IsCancellationRequested)
            {
                _done.Enqueue((key, null, null, null, 0, false, false));
                return;
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var gen = _gen;
            var (x0, z0, x1, z1) = Bounds(key);
            bool edited = gen.Edits?.AnyIn(x0, z0, x1, z1) == true; // 0.42: such chunks never go to the disk cache
            if (!edited && _disk != null && _disk.TryLoad(key.Lod, key.X, key.Z, ChunkPx, out var db, out var dr, out var di))
            {
                _done.Enqueue((key, db, dr, di, sw.Elapsed.TotalMilliseconds, true, false));
                return;
            }
            var (biome, res, iron) = Render(gen, key.Lod, key.X, key.Z, token);
            double ms = sw.Elapsed.TotalMilliseconds;
            if (!edited && biome != null && !token.IsCancellationRequested) _disk?.Store(key.Lod, key.X, key.Z, ChunkPx, biome, res, iron);
            _done.Enqueue((key, biome, res, iron, ms, false, edited));
        }
        catch (Exception e)
        {
            GD.PushWarning($"[map] chunk {key} failed: {e.Message}");
            _done.Enqueue((key, null, null, null, 0, false, false));
        }
    }

    // ---------------------------------------------------------------- rendering (background thread)

    static readonly Color DeepWater = new(0.07f, 0.17f, 0.33f), ShallowWater = new(0.24f, 0.47f, 0.62f);
    static readonly Color Forest = new(0.07f, 0.24f, 0.09f), RockColor = new(0.68f, 0.66f, 0.62f);
    static readonly Color IronColor = new(0.90f, 0.50f, 0.22f), IronRich = new(0.78f, 0.14f, 0.04f); // 0.34
    static readonly Color CoalColor = new(0.30f, 0.30f, 0.32f), CoalRich = new(0.05f, 0.05f, 0.06f); // 0.34

    /// <summary>
    /// Biome (RGB8) and resource (RGBA8) pixels of one chunk. Heights on a grid with a one-pixel border
    /// give the slope and the hill shading (light from the north-west).
    /// </summary>
    internal static (byte[] Biome, byte[] Res, byte[] Iron) Render(WorldGenerator gen, int lod, int cx, int cz, CancellationToken token)
    {
        const int border = 2;
        int n = ChunkPx + 2 * border;
        double mpp = 1 << lod;
        double x0 = cx * ChunkPx * mpp, z0 = cz * ChunkPx * mpp;
        var h = new float[n * n];
        for (int j = 0; j < n; j++)
        {
            double z = z0 + (j - border + 0.5) * mpp;
            for (int i = 0; i < n; i++)
            {
                double x = x0 + (i - border + 0.5) * mpp;
                h[j * n + i] = gen.InBounds(x, z) ? gen.HeightWithoutCaves(x, z) : -90f; // 0.16: cave instances stay off the map
            }
            if (token.IsCancellationRequested) return (null, null, null);
        }

        int mats = WorldGenerator.MaterialCount;
        var palette = new Color[mats];
        for (int m = 0; m < mats; m++) palette[m] = new Color(WorldPreview.Palette(m).R, WorldPreview.Palette(m).G, WorldPreview.Palette(m).B);
        var ice = new Color(WorldPreview.Ice.R, WorldPreview.Ice.G, WorldPreview.Ice.B);
        var biome = new byte[ChunkPx * ChunkPx * 3];
        var res = new byte[ChunkPx * ChunkPx * 4];
        var iron = new byte[ChunkPx * ChunkPx * 4]; // 0.34: rust red, stronger the richer (IronRules.Share); faint off rock and slopes
        Span<float> w = stackalloc float[mats];
        const int kinds = Gnomeworks.Game.BiomeRules.Count, nodes = ChunkPx / 2 + 1;
        Span<float> bw = stackalloc float[kinds];
        // Biome shares at every second pixel, when needed; the pixels between take the mean.
        var shares = new float[nodes * nodes * kinds];
        var known = new bool[nodes * nodes];
        int Node(int i, int j)
        {
            int at = j * nodes + i;
            if (!known[at])
            {
                known[at] = true;
                gen.Biomes.Weights(x0 + (i * 2 + 0.5) * mpp, z0 + (j * 2 + 0.5) * mpp, shares.AsSpan(at * kinds, kinds));
            }
            return at * kinds;
        }
        // Coarse levels smooth the slopes: shade them a little more. Fine levels take the slope over ±2 pixels,
        // so the small bumps of the detail noise do not show as a blotchy pattern.
        float shadeGain = 0.65f + lod * 0.22f;
        int d = lod <= 2 ? 2 : 1;
        for (int py = 0; py < ChunkPx; py++)
        {
            if (token.IsCancellationRequested) return (null, null, null);
            double z = z0 + (py + 0.5) * mpp;
            for (int px = 0; px < ChunkPx; px++)
            {
                double x = x0 + (px + 0.5) * mpp;
                int gi = (py + border) * n + px + border;
                float hc = h[gi];
                float dx = (float)((h[gi + d] - h[gi - d]) / (2 * d * mpp));
                float dz = (float)((h[gi + d * n] - h[gi - d * n]) / (2 * d * mpp));
                float shade = Mathf.Clamp(1f + (dx + dz) * 0.5f * shadeGain, 0.55f, 1.35f);
                Color col;
                float tree = 0f, rock = 0f, steep = 0f;
                if (hc < 0f || !gen.InBounds(x, z))
                {
                    col = ShallowWater.Lerp(DeepWater, Mathf.Clamp(-hc / 45f, 0f, 1f));
                    col = col.Lerp(new Color(0.45f, 0.66f, 0.72f), Mathf.Clamp(1f + hc / 1.5f, 0f, 1f) * 0.5f); // bright shore line
                }
                else if (WorldGenerator.IsIce(hc)) col = ice * (0.97f + 0.06f * ((px * 7 + py * 13) % 5 == 0 ? 1f : 0f));
                else
                {
                    float slope = 1f - 1f / Mathf.Sqrt(1f + dx * dx + dz * dz);
                    steep = slope;
                    int n0 = Node(px / 2, py / 2), n1 = Node((px + 1) / 2, (py + 1) / 2);
                    int n2 = (px & py & 1) == 1 ? Node(px / 2 + 1, py / 2) : n0, n3 = (px & py & 1) == 1 ? Node(px / 2, py / 2 + 1) : n1;
                    for (int k = 0; k < kinds; k++) bw[k] = (shares[n0 + k] + shares[n1 + k] + shares[n2 + k] + shares[n3 + k]) * 0.25f;
                    gen.Materials(x, z, hc, slope, bw, w);
                    float r = 0, g = 0, b = 0;
                    for (int k = 0; k < mats; k++)
                    {
                        r += palette[k].R * w[k];
                        g += palette[k].G * w[k];
                        b += palette[k].B * w[k];
                    }
                    float lift = 0.92f + Mathf.Clamp(hc / 160f, 0f, 0.18f);
                    col = new Color(r * shade * lift, g * shade * lift, b * shade * lift);
                    tree = (float)Gnomeworks.Game.Vegetation.TreeCover(gen, bw, x, z, hc, slope);
                    rock = (float)Gnomeworks.Game.Vegetation.RockCover(hc, slope);
                }
                int bi = (py * ChunkPx + px) * 3;
                biome[bi] = ToByte(col.R);
                biome[bi + 1] = ToByte(col.G);
                biome[bi + 2] = ToByte(col.B);

                float ta = Mathf.Clamp(tree * 1.25f, 0f, 0.88f);
                float ra = Mathf.Clamp((rock - 0.03f) * 3.2f, 0f, 0.85f);
                int ri = (py * ChunkPx + px) * 4;
                var rc = ta >= ra ? Forest : RockColor;
                float a = Math.Max(ta, ra);
                if (a > 0.02f)
                {
                    rc *= Mathf.Clamp(shade, 0.8f, 1.15f);
                    res[ri] = ToByte(rc.R);
                    res[ri + 1] = ToByte(rc.G);
                    res[ri + 2] = ToByte(rc.B);
                    res[ri + 3] = ToByte(a);
                }
                // 0.34: ore deposits (VeinRules): iron rust red, coal near black; the richer, the stronger.
                if (hc >= 0f && gen.InBounds(x, z))
                {
                    var (vk, vs) = Gnomeworks.Game.VeinRules.At(gen.Seed, x, z);
                    float strength = Gnomeworks.Game.VeinRules.MapStrength(vs);
                    if (vk != Gnomeworks.Game.VeinKind.None && strength > 0f)
                    {
                        float ia = 0.3f + 0.62f * Mathf.Sqrt(strength); // 0.36: patches fade out towards their rims
                        var ic = (vk == Gnomeworks.Game.VeinKind.Coal ? CoalColor.Lerp(CoalRich, strength) : IronColor.Lerp(IronRich, strength)) * Mathf.Clamp(shade, 0.9f, 1.1f);
                        iron[ri] = ToByte(ic.R);
                        iron[ri + 1] = ToByte(ic.G);
                        iron[ri + 2] = ToByte(ic.B);
                        iron[ri + 3] = ToByte(ia);
                    }
                }
            }
        }
        return (biome, res, iron);
    }

    static byte ToByte(float v) => (byte)Math.Clamp((int)(v * 255f + 0.5f), 0, 255);
}
