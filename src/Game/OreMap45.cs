using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Gnomeworks.Game;

// 0.45 (plan43, package Q) ore map: "Kohle und Eisen von Anfang an sichtbar, alles andere erst nach Erkundung."
// Iron and coal (VeinRules) stay on the map layer "Erze" from the start; every client works them out from the seed.
// Rarer ores (for now gold: item.gold_nugget) lie as single deposits, at most one per chunk of ChunkSize m, seeded.
// Only the authority computes them: it keeps per clan the chunks its hero(es) and workers have seen (OreExplored,
// SeeRadius around each) and sends a clan's members only the deposits in that clan's explored chunks (OreMapEvent,
// GameAuthority.OreMap45.cs). The explored chunks are saved (entities/oremap.json). Clients never compute rare deposits themselves. Pure rules (Godot-free, CoreTests).

/// <summary>One rare ore deposit: stockpile item (e.g. item.gold_nugget) and world position (metres).</summary>
public sealed record OreSpot(string Item, double X, double Z);

/// <summary>Rules of the ore map: which ores are always shown, where rare deposits lie, chunk keys.</summary>
public static class OreMapRules
{
    /// <summary>Edge length of an exploration chunk (m).</summary>
    public const double ChunkSize = 64;
    /// <summary>How far a hero or worker "sees" for the ore map (m; chunks touching that square count as explored).</summary>
    public const double SeeRadius = 40;
    /// <summary>Game seconds between two exploration scans of the authority.</summary>
    public const double ScanSeconds = 1;
    /// <summary>Gold: the only rare ore so far (caves and traders already have gold nuggets).</summary>
    public const string Gold = "item.gold_nugget";
    /// <summary>Chance (per mille) that a chunk holds a gold deposit.</summary>
    public const int GoldPerMille = 120;

    /// <summary>German map label of the layer.</summary>
    public const string LayerLabel = "Erze";

    /// <summary>True for the ores shown from the start (iron and coal, VeinRules); all others need exploring.</summary>
    public static bool AlwaysVisible(string item) => item == IronRules.Ore || item == VeinRules.Coal;

    /// <summary>German name of an ore item for the map ("Gold", "Eisen", "Kohle").</summary>
    public static string NameOf(string item) => item switch
    {
        Gold => "Gold",
        IronRules.Ore => "Eisen",
        VeinRules.Coal => "Kohle",
        _ => "Erz",
    };

    public static (long Cx, long Cz) ChunkOf(double x, double z) => ((long)Math.Floor(x / ChunkSize), (long)Math.Floor(z / ChunkSize));

    public static long Key(long cx, long cz) => unchecked((cx << 32) ^ (cz & 0xFFFFFFFFL));

    public static (long Cx, long Cz) FromKey(long key) => (key >> 32, (int)(key & 0xFFFFFFFFL));

    /// <summary>The chunks seen from (x, z): all touching the square of <see cref="SeeRadius"/> around it.</summary>
    public static IEnumerable<long> SeenFrom(double x, double z)
    {
        if (!double.IsFinite(x) || !double.IsFinite(z)) yield break;
        var (x0, z0) = ChunkOf(x - SeeRadius, z - SeeRadius);
        var (x1, z1) = ChunkOf(x + SeeRadius, z + SeeRadius);
        for (long cx = x0; cx <= x1; cx++)
            for (long cz = z0; cz <= z1; cz++)
                yield return Key(cx, cz);
    }

    /// <summary>Places tried in a chunk until one lies on good ground (else the chunk has no deposit).</summary>
    public const int Tries = 6;

    /// <summary>
    /// The rare deposit of a chunk in a world of <paramref name="seed"/> (null = none). Deterministic.
    /// <paramref name="ground"/>: may a deposit lie there (null = everywhere; <see cref="GoodGround"/>)?
    /// </summary>
    public static OreSpot DepositIn(int seed, long cx, long cz, Func<double, double, bool> ground = null)
    {
        ulong h = Mix(unchecked((ulong)seed * 0x9E3779B97F4A7C15UL ^ (ulong)cx * 0xC2B2AE3D27D4EB4FUL ^ (ulong)cz * 0x165667B19E3779F9UL ^ 0x45));
        if ((int)(h % 1000) >= GoldPerMille) return null;
        double margin = 8, span = ChunkSize - 2 * margin;
        for (int i = 0; i < Tries; i++, h = Mix(h + 0x9E3779B97F4A7C15UL))
        {
            double fx = ((h >> 16) & 0xFFFF) / 65535.0, fz = ((h >> 32) & 0xFFFF) / 65535.0;
            double x = Math.Round(cx * ChunkSize + margin + fx * span, 1), z = Math.Round(cz * ChunkSize + margin + fz * span, 1);
            if (ground == null || ground(x, z)) return new OreSpot(Gold, x, z);
        }
        return null;
    }

    /// <summary>Deposits lie on dry ground at least this high (m above the sea).</summary>
    public const float DryHeight = 0.8f;
    /// <summary>On foot one must get this far (m) from a deposit: no ledges and rock pillars cut off by cliffs.</summary>
    public const double WayOut = 72;
    const double Step = 3;
    const int MaxSteps = 1500;

    /// <summary>
    /// 0.45: a place for a deposit: dry, not on a slope too steep to climb, and one can walk away from it to <see cref="WayOut"/> m
    /// without climbing a cliff or swimming. <paramref name="height"/>: the generated ground.
    /// </summary>
    public static bool GoodGround(Func<double, double, float> height, double x, double z)
    {
        float h0 = height(x, z);
        if (!(h0 >= DryHeight)) return false;
        double climb = WalkRules.MaxGrade * 0.9;
        foreach (var (dx, dz) in Around)
        {
            float h = height(x + dx * 2, z + dz * 2);
            if (h < DryHeight * 0.5f || Math.Abs(h - h0) > climb * 2 * Math.Sqrt(dx * dx + dz * dz)) return false;
        }
        // Search outwards, the farthest cell first: open ground is left after a few dozen cells.
        int goal = (int)Math.Ceiling(WayOut / Step), steps = 0;
        var seen = new Dictionary<(int X, int Z), float> { [(0, 0)] = h0 };
        var open = new PriorityQueue<(int X, int Z), int>();
        open.Enqueue((0, 0), 0);
        while (open.TryDequeue(out var c, out _) && steps++ < MaxSteps)
        {
            if (Math.Max(Math.Abs(c.X), Math.Abs(c.Z)) >= goal) return true;
            float from = seen[c];
            foreach (var (dx, dz) in Around)
            {
                var n = (X: c.X + dx, Z: c.Z + dz);
                if (seen.ContainsKey(n)) continue;
                float h = height(x + n.X * Step, z + n.Z * Step);
                if (h < LandReach.WadeHeight || Math.Abs(h - from) > climb * Step * Math.Sqrt(dx * dx + dz * dz)) continue;
                seen[n] = h;
                open.Enqueue(n, -Math.Max(Math.Abs(n.X), Math.Abs(n.Z)));
            }
        }
        return false;
    }

    static readonly (int X, int Z)[] Around = { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1) };

    /// <summary>The nearest chunk with a deposit, searched outwards from (x, z) in rings (tests and tours; null = none in reach).</summary>
    public static OreSpot NearestDeposit(int seed, double x, double z, int maxRings = 12) => NearestDeposit((cx, cz) => DepositIn(seed, cx, cz), x, z, maxRings);

    /// <summary>The same for any source of deposits (the authority's, on good ground).</summary>
    public static OreSpot NearestDeposit(Func<long, long, OreSpot> depositIn, double x, double z, int maxRings = 12)
    {
        var (ox, oz) = ChunkOf(x, z);
        for (int r = 0; r <= maxRings; r++)
        {
            OreSpot best = null;
            double bestD = double.MaxValue;
            for (long cx = ox - r; cx <= ox + r; cx++)
                for (long cz = oz - r; cz <= oz + r; cz++)
                {
                    if (Math.Max(Math.Abs(cx - ox), Math.Abs(cz - oz)) != r) continue;
                    var s = depositIn(cx, cz);
                    if (s == null) continue;
                    double d = (s.X - x) * (s.X - x) + (s.Z - z) * (s.Z - z);
                    if (d < bestD) (best, bestD) = (s, d);
                }
            if (best != null) return best;
        }
        return null;
    }

    static ulong Mix(ulong z)
    {
        z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
        z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
        return z ^ (z >> 31);
    }
}

/// <summary>The explored chunks of every clan (kept by the authority only; saved in entities/oremap.json, never sent).</summary>
public sealed class OreExplored
{
    public const string FileName = "oremap.json";
    const int FileVersion = 1;

    readonly Dictionary<int, HashSet<long>> _byTeam = new();
    readonly Dictionary<int, int> _version = new();
    /// <summary>0.46: the chunks of a team in the order they were found (OreSeenEvent sends the new ones); another list after a merge or load.</summary>
    readonly Dictionary<int, List<long>> _log = new();

    /// <summary>0.46: the team's chunks in the order they were found; only grows, a new object when it starts over.</summary>
    public IReadOnlyList<long> Log(int team)
    {
        if (!_log.TryGetValue(team, out var log)) _log[team] = log = Chunks(team).OrderBy(k => k).ToList();
        return log;
    }

    public IEnumerable<int> Teams => _byTeam.Keys;

    public bool Has(int team, long chunk) => _byTeam.TryGetValue(team, out var set) && set.Contains(chunk);

    /// <summary>Marks the chunks seen from (x, z) as explored by <paramref name="team"/>; returns how many were new.</summary>
    public int Reveal(int team, double x, double z)
    {
        if (!_byTeam.TryGetValue(team, out var set)) _byTeam[team] = set = new HashSet<long>();
        int added = 0;
        var log = _log.GetValueOrDefault(team);
        if (!double.IsFinite(x) || !double.IsFinite(z)) return 0;
        // SeenFrom without its iterator: asked for every worker once a second.
        var (x0, z0) = OreMapRules.ChunkOf(x - OreMapRules.SeeRadius, z - OreMapRules.SeeRadius);
        var (x1, z1) = OreMapRules.ChunkOf(x + OreMapRules.SeeRadius, z + OreMapRules.SeeRadius);
        for (long cx = x0; cx <= x1; cx++)
        for (long cz = z0; cz <= z1; cz++)
        {
            long k = OreMapRules.Key(cx, cz);
            if (!set.Add(k)) continue;
            log?.Add(k);
            added++;
        }
        if (added > 0) _version[team] = _version.GetValueOrDefault(team) + 1;
        return added;
    }

    public bool IsExplored(int team, double x, double z)
    {
        var (cx, cz) = OreMapRules.ChunkOf(x, z);
        return _byTeam.TryGetValue(team, out var set) && set.Contains(OreMapRules.Key(cx, cz));
    }

    public int Count(int team) => _byTeam.TryGetValue(team, out var set) ? set.Count : 0;

    /// <summary>Grows each time the team's explored area grows (0 = nothing yet).</summary>
    public int Version(int team) => _version.GetValueOrDefault(team);

    public IEnumerable<long> Chunks(int team) => _byTeam.TryGetValue(team, out var set) ? set : Enumerable.Empty<long>();

    /// <summary>What the clan may see: the rare deposits in its explored chunks (sorted by chunk key).</summary>
    public List<OreSpot> Visible(Func<long, long, OreSpot> depositIn, int team) => Chunks(team).OrderBy(k => k)
        .Select(k => OreMapRules.FromKey(k)).Select(c => depositIn(c.Cx, c.Cz)).Where(s => s != null).ToList();

    public List<OreSpot> Visible(int seed, int team) => Visible((cx, cz) => OreMapRules.DepositIn(seed, cx, cz), team);

    /// <summary>
    /// An abandoned clan handed everything over: its finds go to <paramref name="to"/> and nothing stays under its id, which a
    /// clan founded later may get.
    /// </summary>
    public void Merge(int from, int to)
    {
        if (from == to || !_byTeam.Remove(from, out var gone)) return;
        _version.Remove(from);
        _log.Remove(from);
        _log.Remove(to);
        if (!_byTeam.TryGetValue(to, out var set)) _byTeam[to] = set = new HashSet<long>();
        int before = set.Count;
        set.UnionWith(gone);
        if (set.Count > before) _version[to] = _version.GetValueOrDefault(to) + 1;
    }

    public string LastError { get; private set; }

    sealed class FileDto
    {
        public int Version { get; set; }
        /// <summary>Team id → its chunks as runs along z: "cx:cz" or "cx:cz+n" (n more chunks after cz).</summary>
        public Dictionary<string, List<string>> Teams { get; set; } = new();
    }

    /// <summary>Chunks as runs along z ("cx:cz", "cx:cz+n"), for the file and for OreSeenEvent.</summary>
    public static List<string> Pack(IEnumerable<long> chunks)
    {
        var list = new List<string>();
        (long Cx, long Cz, long N) run = (0, 0, -1);
        void Flush()
        {
            if (run.N >= 0) list.Add(run.N == 0 ? FormattableString.Invariant($"{run.Cx}:{run.Cz}") : FormattableString.Invariant($"{run.Cx}:{run.Cz}+{run.N}"));
        }
        foreach (var (cx, cz) in chunks.Select(k => OreMapRules.FromKey(k)).OrderBy(c => c.Cx).ThenBy(c => c.Cz))
        {
            if (run.N >= 0 && cx == run.Cx && cz == run.Cz + run.N + 1)
            {
                run.N++;
                continue;
            }
            Flush();
            run = (cx, cz, 0);
        }
        Flush();
        return list;
    }

    public static HashSet<long> Unpack(IEnumerable<string> runs)
    {
        var set = new HashSet<long>();
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        const System.Globalization.NumberStyles style = System.Globalization.NumberStyles.AllowLeadingSign;
        foreach (string r in runs ?? Enumerable.Empty<string>())
        {
            var p = (r ?? "").Split(':', '+');
            int n = 0;
            if (p.Length is < 2 or > 3 || !int.TryParse(p[0], style, inv, out int cx) || !int.TryParse(p[1], style, inv, out int cz)
                || p.Length == 3 && !int.TryParse(p[2], style, inv, out n) || n is < 0 or > 100_000)
                throw new InvalidDataException($"bad run '{r}'");
            for (int i = 0; i <= n; i++) set.Add(OreMapRules.Key(cx, cz + i));
        }
        return set;
    }

    /// <summary>Loads entities/oremap.json (missing file = nothing explored).</summary>
    public void Load(string entitiesFolder)
    {
        LastError = null;
        _byTeam.Clear();
        _version.Clear();
        _log.Clear();
        if (string.IsNullOrEmpty(entitiesFolder)) return;
        string path = Path.Combine(entitiesFolder, FileName);
        if (!File.Exists(path)) return;
        try
        {
            var file = JsonSerializer.Deserialize<FileDto>(GameJson.StripBom(File.ReadAllText(path)), GameJson.Read)
                       ?? throw new InvalidDataException("empty document");
            if (file.Version > FileVersion) throw new InvalidDataException($"version {file.Version} is newer than {FileVersion}");
            foreach (var (key, runs) in file.Teams ?? new())
                if (int.TryParse(key, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int team) && Unpack(runs) is { Count: > 0 } set)
                    (_byTeam[team], _version[team]) = (set, 1);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException)
        {
            _byTeam.Clear();
            _version.Clear();
            SaveFile.MarkUnreadable(path);
            LastError = $"{FileName}: unreadable, skipped ({e.Message})";
        }
    }

    /// <summary>Async save (0.20 pattern): serialised now, written by the SaveWriter. Null when there is nothing to keep.</summary>
    public SaveFile CaptureSave(string entitiesFolder)
    {
        if (string.IsNullOrEmpty(entitiesFolder)) throw new ArgumentException("no entities folder given");
        string path = Path.Combine(entitiesFolder, FileName);
        if (_byTeam.Values.All(s => s.Count == 0) && !File.Exists(path)) return null;
        var file = new FileDto { Version = FileVersion };
        foreach (var (team, set) in _byTeam.OrderBy(t => t.Key))
            if (set.Count > 0) file.Teams[team.ToString(System.Globalization.CultureInfo.InvariantCulture)] = Pack(set);
        int count = file.Teams.Values.Sum(l => l.Count);
        return new SaveFile(path, GameJson.Utf8(JsonSerializer.Serialize(file, GameJson.WriteIndented)), tmp =>
        {
            var back = JsonSerializer.Deserialize<FileDto>(File.ReadAllText(tmp), GameJson.Read);
            if (back == null || back.Version != FileVersion || (back.Teams?.Values.Sum(l => l.Count) ?? 0) != count)
                throw new InvalidDataException("validation of the written ore map failed");
        });
    }
}
