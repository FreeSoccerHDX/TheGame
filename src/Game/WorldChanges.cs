using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gnomeworks.Game;

// CONTRACT. Owner: game-core agent. Signatures are fixed; members may be added.
// Pure C#. Persistence uses System.IO + System.IO.Compression + System.Text.Json.
// ItemPile and PileStore live in ItemPiles.cs.

public enum NodeStatus : byte
{
    Active = 0,
    /// <summary>Used up for good (K17). Trees never come back (K18).</summary>
    Depleted = 1,
}

/// <summary>Immutable state of a touched node. Units is fractional so regeneration can accumulate.</summary>
public sealed record ResourceState(double Units, int MaxUnits, NodeStatus Status, double LastTime)
{
    /// <summary>0.13 forestry: a tree planted in this cell (sapling until Grown); null = the generator's node (Forestry.cs).</summary>
    public TreePlant Plant { get; init; }
    /// <summary>0.13 forestry: the stump of the felled tree is gone (free ground).</summary>
    public bool Cleared { get; init; }
}

/// <summary>
/// Sparse player changes to natural resources (concept 4.3): only touched nodes are stored,
/// grouped by 512 m region, saved as chunks/r_{rx}_{rz}.json.gz (gzip JSON, versioned).
/// Readable from worker threads (tile builder); changed only on the main thread.
/// Regeneration is evaluated lazily with the formula of concept 6.8 against <see cref="Now"/>.
/// </summary>
/// <remarks>
/// Threading: every read (TryGet, IsDepleted, UnitsLeft, InArea, Count) and every write takes one
/// internal lock, so worker threads always see a consistent state. Harvest, Load and Save belong to
/// the main thread; <see cref="Changed"/> is raised outside the lock on the calling (main) thread.
/// </remarks>
public sealed class WorldChanges
{
    public const int FileVersion = 1;
    /// <summary>Tolerance for floating-point regeneration sums (2.9999999999 counts as 3).</summary>
    const double Epsilon = 1e-9;
    const string StatusActive = "active", StatusDepleted = "depleted";

    static readonly Regex RegionFileName = new(@"^r_(-?\d+)_(-?\d+)\.json\.gz$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    readonly int _seed;
    readonly object _lock = new();
    Dictionary<(long X, long Z), Dictionary<ResourceId, ResourceState>> _regions = new();
    readonly HashSet<(long X, long Z)> _dirty = new();
    /// <summary>Regions whose file could not be read at load; kept as *.unreadable before being overwritten.</summary>
    HashSet<(long X, long Z)> _unreadable = new();
    int _count;

    public WorldChanges(int seed) => _seed = seed;

    public int Seed => _seed;
    /// <summary>World clock in seconds (play time of the save), set by the game every frame.</summary>
    public double Now { get; set; }
    /// <summary>
    /// World regeneration multiplier (Balancing.RegenMultiplier × world settings). Not applied inside
    /// UnitsLeft/Harvest, which take the final rate as argument; use <see cref="RegenPerHour"/> to get it.
    /// </summary>
    public float RegenMultiplier { get; set; } = 1f;
    /// <summary>Resource mode "unlimited": units never drop below 1 and nodes never deplete.</summary>
    public bool Unlimited { get; set; }
    /// <summary>Raised on the main thread after a node changed.</summary>
    public event Action<ResourceId> Changed;

    /// <summary>Number of touched nodes.</summary>
    public int Count
    {
        get { lock (_lock) return _count; }
    }

    /// <summary>True when regions changed since the last Load/Save.</summary>
    public bool HasUnsavedChanges
    {
        get { lock (_lock) return _dirty.Count > 0; }
    }

    /// <summary>Regeneration rate of a node in this world: <see cref="ResourceRules.RegenPerHour"/> with <see cref="Seed"/> and <see cref="RegenMultiplier"/>.</summary>
    public float RegenPerHour(ResourceId id, ResourceDef def) => ResourceRules.RegenPerHour(_seed, id, def, RegenMultiplier);

    /// <summary>Stored state of a touched node (as last written, without regeneration since then).</summary>
    public bool TryGet(ResourceId id, out ResourceState state)
    {
        lock (_lock) return TryFind(id, out state);
    }

    public bool IsDepleted(ResourceId id)
    {
        lock (_lock) return TryFind(id, out var s) && s.Status == NodeStatus.Depleted;
    }

    /// <summary>Units left now (with regeneration since LastTime); maxUnits if the node was never touched; 0 if depleted.</summary>
    public double UnitsLeft(ResourceId id, int maxUnits, float regenPerHour)
    {
        lock (_lock)
        {
            if (!TryFind(id, out var s)) return maxUnits;
            return Current(s, maxUnits, regenPerHour);
        }
    }

    /// <summary>
    /// Takes up to 'units' whole units (fewer if less is left). When less than one whole unit remains
    /// the node becomes Depleted (permanent, K17). Returns the units taken and raises Changed if anything changed.
    /// Unlimited mode: never depletes, at least 1 unit stays. Main thread only.
    /// </summary>
    public int Harvest(ResourceId id, int maxUnits, float regenPerHour, int units = 1)
    {
        if (units <= 0) return 0;
        int taken;
        lock (_lock)
        {
            bool known = TryFind(id, out var s);
            if (known && (s.Status == NodeStatus.Depleted || (s.Plant != null && !s.Plant.Grown))) return 0; // 0.36: a growing sapling is no tree yet
            int max = Math.Max(1, maxUnits > 0 ? maxUnits : known ? s.MaxUnits : 1);
            double current = known ? Current(s, max, regenPerHour) : max;
            taken = (int)Math.Min(units, Math.Floor(current + Epsilon));
            if (taken <= 0) return 0;

            double remaining = current - taken;
            var status = NodeStatus.Active;
            if (Unlimited)
            {
                remaining = Math.Max(1.0, remaining);
            }
            else if (remaining < 1.0 - Epsilon)
            {
                remaining = 0;
                status = NodeStatus.Depleted; // cannot yield another whole unit: gone for good (K17)
            }
            Store(id, new ResourceState(Math.Max(0, remaining), max, status, Now) { Plant = known ? s.Plant : null }); // 0.13: a planted tree stays planted
        }
        RaiseChanged(id);
        return taken;
    }

    // ---- mirroring (multiplayer) -----------------------------------------------------------

    /// <summary>Thread-safe snapshot of every stored node state (for the authority's world snapshot), ordered by kind, GZ, GX.</summary>
    public List<KeyValuePair<ResourceId, ResourceState>> All()
    {
        var list = new List<KeyValuePair<ResourceId, ResourceState>>();
        lock (_lock)
        {
            foreach (var nodes in _regions.Values) list.AddRange(nodes);
        }
        list.Sort((a, b) =>
        {
            int c = a.Key.Kind.CompareTo(b.Key.Kind);
            if (c == 0) c = a.Key.GZ.CompareTo(b.Key.GZ);
            return c != 0 ? c : a.Key.GX.CompareTo(b.Key.GX);
        });
        return list;
    }

    /// <summary>
    /// Sets the stored state of one node exactly as given (the authority's state, on a client
    /// mirror); null removes it (untouched node again). Always raises <see cref="Changed"/>, so
    /// terrain and decorations follow. Main thread only.
    /// </summary>
    public void ApplyState(ResourceId id, ResourceState state)
    {
        lock (_lock)
        {
            if (state == null) Delete(id);
            else Store(id, state);
        }
        RaiseChanged(id);
    }

    /// <summary>
    /// Replaces all stored states (e.g. with a server snapshot; null entries are skipped, a later
    /// entry for the same node wins). Raises <see cref="Changed"/> for every node whose stored
    /// state differs from before (added, changed or removed). Main thread only.
    /// </summary>
    public void ReplaceAll(IEnumerable<KeyValuePair<ResourceId, ResourceState>> states)
    {
        var next = new Dictionary<ResourceId, ResourceState>();
        if (states != null)
        {
            foreach (var (id, state) in states)
            {
                if (state != null) next[id] = state;
            }
        }

        var changed = new List<ResourceId>();
        lock (_lock)
        {
            foreach (var nodes in _regions.Values)
            {
                foreach (var (id, old) in nodes)
                {
                    if (!next.TryGetValue(id, out var state) || state != old) changed.Add(id);
                }
            }
            foreach (var id in next.Keys)
            {
                if (!TryFind(id, out _)) changed.Add(id);
            }

            var regions = new Dictionary<(long X, long Z), Dictionary<ResourceId, ResourceState>>();
            foreach (var (id, state) in next)
            {
                var key = (id.RegionX, id.RegionZ);
                if (!regions.TryGetValue(key, out var dict)) regions[key] = dict = new Dictionary<ResourceId, ResourceState>();
                dict[id] = state;
            }
            _regions = regions;
            _count = next.Count;
            foreach (var id in changed) _dirty.Add((id.RegionX, id.RegionZ));
        }
        foreach (var id in changed) RaiseChanged(id);
    }

    /// <summary>0.13: thread-safe unsorted snapshot of the stored states that match (forestry ticks, views).</summary>
    public List<KeyValuePair<ResourceId, ResourceState>> Find(Func<ResourceId, ResourceState, bool> match)
    {
        var list = new List<KeyValuePair<ResourceId, ResourceState>>();
        lock (_lock)
        {
            foreach (var nodes in _regions.Values)
                foreach (var kv in nodes)
                    if (match == null || match(kv.Key, kv.Value)) list.Add(kv);
        }
        return list;
    }

    /// <summary>Thread-safe snapshot of touched nodes whose grid cell lies in the world rectangle [minX, maxX) × [minZ, maxZ).</summary>
    /// <remarks>A node's position here is its grid cell origin (GX × Grid, GZ × Grid).</remarks>
    public List<KeyValuePair<ResourceId, ResourceState>> InArea(double minX, double minZ, double maxX, double maxZ)
    {
        var list = new List<KeyValuePair<ResourceId, ResourceState>>();
        lock (_lock)
        {
            foreach (var (key, nodes) in _regions)
            {
                double rx0 = (double)key.X * ResourceId.RegionSize, rz0 = (double)key.Z * ResourceId.RegionSize;
                if (rx0 >= maxX || rx0 + ResourceId.RegionSize <= minX || rz0 >= maxZ || rz0 + ResourceId.RegionSize <= minZ) continue;
                foreach (var kv in nodes)
                {
                    double x = kv.Key.CellX, z = kv.Key.CellZ;
                    if (x >= minX && x < maxX && z >= minZ && z < maxZ) list.Add(kv);
                }
            }
        }
        return list;
    }

    /// <summary>
    /// Loads all region files from a save's chunks/ folder (missing folder = no changes; unreadable file = warning text in LastError, file skipped).
    /// Replaces the current content and raises no events. A file of a newer version or a corrupt file is
    /// skipped as a whole; it is copied to "*.unreadable" before a later Save overwrites it.
    /// </summary>
    public void Load(string chunksFolder)
    {
        var errors = new List<string>();
        var regions = new Dictionary<(long X, long Z), Dictionary<ResourceId, ResourceState>>();
        var unreadable = new HashSet<(long X, long Z)>();
        int count = 0;

        if (!string.IsNullOrEmpty(chunksFolder) && Directory.Exists(chunksFolder))
        {
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(chunksFolder).OrderBy(p => p, StringComparer.Ordinal).ToList();
            }
            catch (Exception e) when (IsIoProblem(e))
            {
                files = Array.Empty<string>();
                errors.Add($"{chunksFolder}: {e.Message}");
            }

            foreach (var path in files)
            {
                string name = Path.GetFileName(path);
                var m = RegionFileName.Match(name);
                if (!m.Success) continue;
                if (!long.TryParse(m.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long fx) ||
                    !long.TryParse(m.Groups[2].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long fz))
                    continue;
                var fileKey = (fx, fz);
                try
                {
                    var file = ReadRegionFile(path);
                    if (file.Version > FileVersion)
                    {
                        errors.Add($"{name}: version {file.Version} is newer than {FileVersion}, skipped");
                        unreadable.Add(fileKey);
                        continue;
                    }
                    if (file.Version < 1) throw new InvalidDataException($"invalid version {file.Version}");

                    var nodes = new List<(ResourceId Id, ResourceState State)>();
                    foreach (var n in file.Nodes ?? new List<NodeDto>())
                    {
                        if (TryConvert(n, out var id, out var state, out string problem)) nodes.Add((id, state));
                        else errors.Add($"{name}: node skipped ({problem})");
                    }
                    foreach (var (id, state) in nodes)
                    {
                        var key = (id.RegionX, id.RegionZ);
                        if (!regions.TryGetValue(key, out var dict)) regions[key] = dict = new Dictionary<ResourceId, ResourceState>();
                        if (!dict.ContainsKey(id)) count++;
                        dict[id] = state;
                    }
                }
                catch (Exception e) when (IsIoProblem(e) || e is InvalidDataException or JsonException)
                {
                    errors.Add($"{name}: unreadable, skipped ({e.Message})");
                    unreadable.Add(fileKey);
                }
            }
        }

        lock (_lock)
        {
            _regions = regions;
            _count = count;
            _dirty.Clear();
            _unreadable = unreadable;
        }
        LastError = errors.Count > 0 ? string.Join("\n", errors) : null;
    }

    /// <summary>
    /// Writes regions changed since the last Load/Save atomically (temp file → validate → replace).
    /// Problems are reported in <see cref="LastError"/> (no exception); a region that failed stays
    /// marked and is written again by the next Save. Main thread only.
    /// </summary>
    public void Save(string chunksFolder)
    {
        var errors = new List<string>();
        List<((long X, long Z) Key, RegionFileDto File)> work;
        lock (_lock)
        {
            work = _dirty
                .Select(key => (key, ToDto(key, _regions.TryGetValue(key, out var d) ? d : null)))
                .ToList();
        }

        if (work.Count > 0)
        {
            try
            {
                if (string.IsNullOrEmpty(chunksFolder)) throw new ArgumentException("no chunks folder given");
                Directory.CreateDirectory(chunksFolder);
                void WriteOne(((long X, long Z) Key, RegionFileDto File) item)
                {
                    var (key, file) = item;
                    string path = Path.Combine(chunksFolder, RegionFile(key.X, key.Z));
                    try
                    {
                        bool unreadable;
                        lock (_lock) unreadable = _unreadable.Contains(key);
                        if (unreadable && File.Exists(path)) File.Copy(path, path + ".unreadable", overwrite: true);
                        GameJson.WriteAtomic(path, Encode(file), tmp => Validate(tmp, file));
                        lock (_lock)
                        {
                            _dirty.Remove(key);
                            _unreadable.Remove(key);
                        }
                    }
                    catch (Exception e) when (IsIoProblem(e) || e is InvalidDataException or JsonException)
                    {
                        lock (errors) errors.Add($"{RegionFile(key.X, key.Z)}: not saved ({e.Message})");
                    }
                }
                // 0.19 (stage 47): many changed regions (thousands of workers all over a big world) are written in
                // parallel; each file is still written atomically and flushed to disk (that flush made a save with
                // 250 regions take ~3 s on the main thread).
                if (work.Count < 4) foreach (var item in work) WriteOne(item);
                else System.Threading.Tasks.Parallel.ForEach(work, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8) }, WriteOne);
            }
            catch (Exception e) when (IsIoProblem(e) || e is ArgumentException)
            {
                errors.Add($"{chunksFolder}: {e.Message}");
            }
        }
        LastError = errors.Count > 0 ? string.Join("\n", errors) : null;
    }

    /// <summary>
    /// 0.20 async save: captures the regions changed since the last capture as files for a <see cref="SaveBatch"/>
    /// (main thread, under the lock: only a copy of each region's immutable node states is taken; sorting, JSON and
    /// gzip run on the writer thread). The regions count as saved from now on; a failed write marks them again
    /// (on the main thread, via <see cref="SaveFile.Failed"/>).
    /// </summary>
    public List<SaveFile> CaptureSave(string chunksFolder)
    {
        if (string.IsNullOrEmpty(chunksFolder)) throw new ArgumentException("no chunks folder given");
        var files = new List<SaveFile>();
        lock (_lock)
        {
            foreach (var key in _dirty)
            {
                var nodes = _regions.TryGetValue(key, out var d) ? d.ToArray() : Array.Empty<KeyValuePair<ResourceId, ResourceState>>();
                bool unreadable = _unreadable.Contains(key);
                var k = key;
                RegionFileDto dto = null;
                files.Add(new SaveFile(Path.Combine(chunksFolder, RegionFile(k.X, k.Z)),
                    () => Encode(dto = ToDto(k, nodes)),
                    tmp => Validate(tmp, dto))
                {
                    KeepUnreadable = unreadable,
                    Written = () => { lock (_lock) _unreadable.Remove(k); },
                    Failed = () => { lock (_lock) _dirty.Add(k); },
                });
            }
            _dirty.Clear();
        }
        LastError = null;
        return files;
    }

    /// <summary>0.49: the next capture holds every region, not only the changed ones (a save into an empty folder).</summary>
    public void MarkAllChanged()
    {
        lock (_lock) _dirty.UnionWith(_regions.Keys);
    }

    /// <summary>Last load/save problem, or null.</summary>
    public string LastError { get; private set; }

    /// <summary>File name of a region: "r_{rx}_{rz}.json.gz".</summary>
    public static string RegionFile(long rx, long rz) =>
        string.Create(CultureInfo.InvariantCulture, $"r_{rx}_{rz}.json.gz");

    void RaiseChanged(ResourceId id) => Changed?.Invoke(id);

    // ---- internals (call with _lock held) -------------------------------------------------

    bool TryFind(ResourceId id, out ResourceState state)
    {
        state = null;
        return _regions.TryGetValue((id.RegionX, id.RegionZ), out var nodes) && nodes.TryGetValue(id, out state);
    }

    /// <summary>Lazy regeneration (concept 6.8): min(max, units + rate × elapsed hours); depleted stays 0.</summary>
    double Current(ResourceState s, int maxUnits, float regenPerHour)
    {
        if (s.Status == NodeStatus.Depleted) return 0;
        int max = maxUnits > 0 ? maxUnits : s.MaxUnits;
        double rate = regenPerHour > 0f && float.IsFinite(regenPerHour) ? regenPerHour : 0.0;
        double dt = Math.Max(0.0, Now - s.LastTime);
        double units = Math.Min(max, s.Units + rate * dt / 3600.0);
        if (Unlimited) units = Math.Max(1.0, units);
        return Math.Max(0.0, units);
    }

    void Store(ResourceId id, ResourceState state)
    {
        var key = (id.RegionX, id.RegionZ);
        if (!_regions.TryGetValue(key, out var nodes)) _regions[key] = nodes = new Dictionary<ResourceId, ResourceState>();
        if (!nodes.ContainsKey(id)) _count++;
        nodes[id] = state;
        _dirty.Add(key);
    }

    void Delete(ResourceId id)
    {
        var key = (id.RegionX, id.RegionZ);
        if (!_regions.TryGetValue(key, out var nodes) || !nodes.Remove(id)) return;
        _count--;
        _dirty.Add(key);
    }

    // ---- file format ----------------------------------------------------------------------

    /// <summary>{"version":1,"region":[rx,rz],"nodes":[...]}</summary>
    sealed class RegionFileDto
    {
        public int Version { get; set; }
        public long[] Region { get; set; }
        public List<NodeDto> Nodes { get; set; }
    }

    /// <summary>{"id":"T:12,-7","units":3.4,"max":6,"status":"active","t":1234.5}</summary>
    sealed class NodeDto
    {
        public string Id { get; set; }
        public double Units { get; set; }
        public int Max { get; set; }
        public string Status { get; set; }
        public double T { get; set; }
        /// <summary>0.13: planted tree (null for the generator's nodes).</summary>
        public PlantDto Plant { get; set; }
        /// <summary>0.13: stump gone.</summary>
        public bool Cleared { get; set; }
    }

    /// <summary>{"x":12.5,"z":-3,"kind":1,"scale":0.9,"planted":1234,"grown":true}</summary>
    sealed class PlantDto
    {
        public double X { get; set; }
        public double Z { get; set; }
        /// <summary>TreeKind.</summary>
        public int Kind { get; set; }
        public double Growth { get; set; } = 1;
        public float Scale { get; set; }
        public double Planted { get; set; }
        public bool Grown { get; set; }
        /// <summary>0.32: sprouted by itself (natural regrowth).</summary>
        public bool Wild { get; set; }
    }

    static RegionFileDto ToDto((long X, long Z) key, IEnumerable<KeyValuePair<ResourceId, ResourceState>> nodes)
    {
        var list = new List<NodeDto>();
        if (nodes != null)
        {
            foreach (var (id, s) in nodes.OrderBy(kv => kv.Key.Kind).ThenBy(kv => kv.Key.GZ).ThenBy(kv => kv.Key.GX))
            {
                list.Add(new NodeDto
                {
                    Id = id.ToString(),
                    Units = s.Units,
                    Max = s.MaxUnits,
                    Status = s.Status == NodeStatus.Depleted ? StatusDepleted : StatusActive,
                    T = s.LastTime,
                    Plant = s.Plant == null ? null : new PlantDto { X = s.Plant.X, Z = s.Plant.Z, Kind = (int)s.Plant.Kind, Growth = s.Plant.Growth, Scale = s.Plant.Scale, Planted = s.Plant.Planted, Grown = s.Plant.Grown, Wild = s.Plant.Wild },
                    Cleared = s.Cleared,
                });
            }
        }
        return new RegionFileDto { Version = FileVersion, Region = new[] { key.X, key.Z }, Nodes = list };
    }

    static bool TryConvert(NodeDto n, out ResourceId id, out ResourceState state, out string problem)
    {
        id = default;
        state = null;
        problem = null;
        if (n == null) { problem = "null entry"; return false; }
        if (!ResourceId.TryParse(n.Id, out id)) { problem = $"bad id \"{n.Id}\""; return false; }
        NodeStatus status;
        if (string.Equals(n.Status, StatusActive, StringComparison.OrdinalIgnoreCase)) status = NodeStatus.Active;
        else if (string.Equals(n.Status, StatusDepleted, StringComparison.OrdinalIgnoreCase)) status = NodeStatus.Depleted;
        else { problem = $"{n.Id}: bad status \"{n.Status}\""; return false; }
        if (!double.IsFinite(n.Units) || !double.IsFinite(n.T)) { problem = $"{n.Id}: bad numbers"; return false; }
        double units = status == NodeStatus.Depleted ? 0 : Math.Max(0, n.Units);
        TreePlant plant = null;
        if (n.Plant is { } p && double.IsFinite(p.X) && double.IsFinite(p.Z) && double.IsFinite(p.Planted) && float.IsFinite(p.Scale))
            plant = new TreePlant(p.X, p.Z, p.Kind is >= 0 and < TreeKinds.LayerCount && TreeKinds.Plantable((TreeKind)p.Kind) ? (TreeKind)p.Kind : TreeKind.Broadleaf,
                Math.Clamp(p.Scale, 0.3f, 2f), p.Planted, p.Grown) { Wild = p.Wild, Growth = double.IsFinite(p.Growth) ? Math.Clamp(p.Growth, 0.05, 4) : 1 };
        state = new ResourceState(units, Math.Max(1, n.Max), status, n.T) { Plant = plant, Cleared = n.Cleared && status == NodeStatus.Depleted };
        return true;
    }

    static byte[] Encode(RegionFileDto file)
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(file, GameJson.Write);
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true)) gz.Write(json, 0, json.Length);
        return ms.ToArray();
    }

    static RegionFileDto ReadRegionFile(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var gz = new GZipStream(fs, CompressionMode.Decompress);
        return JsonSerializer.Deserialize<RegionFileDto>(gz, GameJson.Read) ?? throw new InvalidDataException("empty document");
    }

    /// <summary>Reads the temp file back (decompress + parse) and compares it with what was meant to be written.</summary>
    static void Validate(string tmpPath, RegionFileDto expected)
    {
        var back = ReadRegionFile(tmpPath);
        if (back.Version != expected.Version || (back.Nodes?.Count ?? 0) != expected.Nodes.Count)
            throw new InvalidDataException("validation of the written region file failed");
    }

    static bool IsIoProblem(Exception e) => e is IOException or UnauthorizedAccessException or NotSupportedException;
}
