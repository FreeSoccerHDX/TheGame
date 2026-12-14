using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.17 where the NPC settlements lie (roadmap stage 42, concept 4.1 step 9 / K11). Deterministic from the world seed,
// computed the same way on the server and every client, so only the factions' state travels over the network:
// - Settlements sit on flat, dry lowland between MinDistance and MaxDistance of the world spawn (the first one within
//   FirstWithin), at least MinSpacing apart and CaveClear away from cave entrances.
// - Inside a settlement's radius nothing grows (DecorRules) and players cannot build (GameAuthority.Factions.cs).
// - The layout (hall in the middle, houses on a ring, a storehouse for traders) is fixed per settlement; the level of
//   the faction decides how many houses stand.

/// <summary>One building of a settlement layout.</summary>
public sealed class SettlementBuilding
{
    /// <summary>"hall", "house", "store" (model of the village buildings).</summary>
    public string Kind { get; init; } = "house";
    /// <summary>Centre in the world and quarter turns.</summary>
    public double X { get; init; }
    public double Z { get; init; }
    public int Rotation { get; init; }
    /// <summary>Shown from this faction level on (houses; the hall stands always).</summary>
    public int MinHouses { get; init; }
    public Footprint Footprint { get; init; }

    /// <summary>Building id of data/buildings.json used for the model and the footprint.</summary>
    public string Def => Kind switch
    {
        "hall" => VillageRules.TownCenter,
        "store" => VillageRules.Storehouse,
        _ => VillageRules.House,
    };
}

/// <summary>One NPC settlement: position, faction kind and layout.</summary>
public sealed class SettlementSite
{
    public int Id { get; init; }
    public double X { get; init; }
    public double Z { get; init; }
    public double Radius { get; init; }
    /// <summary>Archetype id of data/factions.json.</summary>
    public string Archetype { get; init; } = "";
    /// <summary>German name of the settlement.</summary>
    public string Name { get; init; } = "";
    public List<SettlementBuilding> Buildings { get; init; } = new();

    public bool Contains(double x, double z, double margin = 0)
    {
        double dx = x - X, dz = z - Z, r = Radius + margin;
        return dx * dx + dz * dz <= r * r;
    }

    /// <summary>Buildings standing at a level: the hall, the store and the first Houses houses of the level.</summary>
    public IEnumerable<SettlementBuilding> Standing(int houses) => Buildings.Where(b => b.Kind != "house" || b.MinHouses < houses);

    /// <summary>The hall (where the hero trades).</summary>
    public SettlementBuilding Hall => Buildings.FirstOrDefault(b => b.Kind == "hall");
}

/// <summary>All NPC settlements of a world (one per faction).</summary>
public sealed class FactionWorld
{
    readonly int _seed;
    readonly double _lo, _hi, _loZ, _hiZ;
    readonly Func<double, double, float> _height;
    readonly Func<(double X, double Z)> _spawn;
    readonly Func<IEnumerable<(double X, double Z)>> _avoid;
    readonly FactionData _data;
    /// <summary>0.40 (map types): can a place be reached on foot from the spawn (the first settlement)? null = not asked.</summary>
    readonly Func<double, double, bool> _home;
    readonly object _lock = new();
    volatile List<SettlementSite> _sites;
    double _minX = double.MaxValue, _minZ = double.MaxValue, _maxX = double.MinValue, _maxZ = double.MinValue;

    /// <summary>
    /// <paramref name="height"/>: generated terrain height (without player edits); <paramref name="spawn"/>: the world spawn;
    /// <paramref name="avoid"/>: points to keep CaveClear away from (cave entrances). The search runs on first use.
    /// </summary>
    public FactionWorld(int seed, double lo, double hi, double loZ, double hiZ, Func<double, double, float> height,
        Func<(double X, double Z)> spawn, Func<IEnumerable<(double X, double Z)>> avoid = null, FactionData data = null,
        Func<double, double, bool> home = null)
    {
        _home = home;
        _seed = seed;
        (_lo, _hi, _loZ, _hiZ) = (lo, hi, loZ, hiZ);
        _height = height;
        _spawn = spawn;
        _avoid = avoid;
        _data = data ?? FactionDatabase.Data;
    }

    public IReadOnlyList<SettlementSite> Sites
    {
        get
        {
            if (_sites != null) return _sites;
            lock (_lock)
            {
                if (_sites == null) _sites = Find();
            }
            return _sites;
        }
    }

    public SettlementSite Get(int id) => id >= 0 && id < Sites.Count ? Sites[id] : null;

    /// <summary>The settlement whose radius (plus <paramref name="margin"/>) holds (x, z), or null; one box test far from them.</summary>
    public SettlementSite SiteAt(double x, double z, double margin = 0)
    {
        var sites = Sites;
        if (x < _minX - margin || z < _minZ - margin || x > _maxX + margin || z > _maxZ + margin) return null;
        foreach (var s in sites)
            if (s.Contains(x, z, margin)) return s;
        return null;
    }

    /// <summary>True if a cave mouth at (x, z) would lie in a settlement or nearer to one than CaveClear.</summary>
    public bool TooCloseForCave(double x, double z)
    {
        foreach (var s in Sites)
            if (s.Contains(x, z, 30) || (s.X - x) * (s.X - x) + (s.Z - z) * (s.Z - z) < _data.CaveClear * _data.CaveClear) return true;
        return false;
    }

    /// <summary>0.18: the settlement whose ground (plus <paramref name="margin"/>) a footprint touches, or null; <paramref name="skip"/> = given-up settlements.</summary>
    public SettlementSite Touching(Footprint f, Func<int, bool> skip = null, double margin = 2)
    {
        foreach (var site in Sites)
        {
            if (skip != null && skip(site.Id)) continue;
            if (f.DistanceTo(site.X, site.Z) < site.Radius + margin) return site;
        }
        return null;
    }

    /// <summary>0.18: true if a circle touches one of the buildings standing in a settlement with <paramref name="houses"/> houses.</summary>
    public static bool BuildingAt(SettlementSite site, int houses, double x, double z, double radius)
    {
        if (site == null) return false;
        foreach (var b in site.Buildings)
            if ((b.Kind != "house" || b.MinHouses < houses) && b.Footprint.DistanceTo(x, z) < radius) return true;
        return false;
    }

    /// <summary>The settlement nearest to (x, z), or null.</summary>
    public SettlementSite Nearest(double x, double z) =>
        Sites.OrderBy(s => (s.X - x) * (s.X - x) + (s.Z - z) * (s.Z - z)).FirstOrDefault();

    float H(double x, double z) => _height(x, z);

    List<SettlementSite> Find()
    {
        var list = new List<SettlementSite>();
        int count = Math.Max(0, _data.Count);
        var archetypes = _data.Archetypes;
        if (count == 0 || _height == null || archetypes == null || archetypes.Count == 0) return list;
        var (spX, spZ) = _spawn?.Invoke() ?? (0, 0);
        var avoid = (_avoid?.Invoke() ?? Enumerable.Empty<(double, double)>()).ToList();
        double r = _data.Radius;
        const double step = 52;
        var cands = new List<(double X, double Z, double Spawn, ulong Hash)>();
        double maxD = _data.MaxDistance;
        for (double z = Math.Max(_loZ, spZ - maxD); z <= Math.Min(_hiZ, spZ + maxD); z += step)
        for (double x = Math.Max(_lo, spX - maxD); x <= Math.Min(_hi, spX + maxD); x += step)
        {
            ulong h = Mix(unchecked((ulong)(uint)_seed * 0xD1B54A32D192ED03UL ^ (ulong)(long)Math.Floor(x) * 0x9E3779B97F4A7C15UL ^ (ulong)(long)Math.Floor(z) * 0xBF58476D1CE4E5B9UL));
            double px = Math.Round(x + ((h & 0xFFFF) / 65535.0 - 0.5) * step * 0.6);
            double pz = Math.Round(z + (((h >> 16) & 0xFFFF) / 65535.0 - 0.5) * step * 0.6);
            if (px < _lo || px > _hi || pz < _loZ || pz > _hiZ) continue;
            double ds = Math.Sqrt((px - spX) * (px - spX) + (pz - spZ) * (pz - spZ));
            if (ds < _data.MinDistance || ds > maxD) continue;
            if (avoid.Any(a => (a.Item1 - px) * (a.Item1 - px) + (a.Item2 - pz) * (a.Item2 - pz) < _data.CaveClear * _data.CaveClear)) continue;
            if (!Flat(px, pz, r)) continue;
            cands.Add((px, pz, ds, h));
        }
        var picked = new List<(double X, double Z)>();
        var first = cands.Where(c => c.Spawn <= _data.FirstWithin).OrderBy(c => c.Hash).FirstOrDefault(c => _home == null || _home(c.X, c.Z));
        if (first.Spawn > 0) picked.Add((first.X, first.Z));
        foreach (var c in cands.OrderBy(c => c.Hash))
        {
            if (picked.Count >= count) break;
            if (picked.Any(p => (p.X - c.X) * (p.X - c.X) + (p.Z - c.Z) * (p.Z - c.Z) < _data.MinSpacing * _data.MinSpacing)) continue;
            picked.Add((c.X, c.Z));
        }
        var used = new Dictionary<string, int>();
        for (int i = 0; i < picked.Count; i++)
        {
            var a = archetypes[i % archetypes.Count];
            int n = used.GetValueOrDefault(a.Id);
            used[a.Id] = n + 1;
            string name = a.Settlements.Count == 0 ? $"{a.Name} {n + 1}" : n < a.Settlements.Count ? a.Settlements[n] : $"{a.Settlements[n % a.Settlements.Count]} {n / a.Settlements.Count + 1}";
            var site = new SettlementSite
            {
                Id = i, X = picked[i].X, Z = picked[i].Z, Radius = r, Archetype = a.Id, Name = name,
                Buildings = Layout(i, picked[i].X, picked[i].Z, a.Id),
            };
            list.Add(site);
            _minX = Math.Min(_minX, site.X - r);
            _minZ = Math.Min(_minZ, site.Z - r);
            _maxX = Math.Max(_maxX, site.X + r);
            _maxZ = Math.Max(_maxZ, site.Z + r);
        }
        return list;
    }

    /// <summary>Flat dry lowland: the centre between 2.5 and 40 m, every sample within 3 m of it.</summary>
    bool Flat(double x, double z, double r)
    {
        float h = H(x, z);
        if (h < 2.5f || h > 40f) return false;
        for (int ring = 1; ring <= 2; ring++)
        {
            double rr = r * ring / 2.0;
            for (int k = 0; k < 8; k++)
            {
                double a = k * Math.PI / 4 + ring * 0.3;
                float s = H(x + Math.Cos(a) * rr, z + Math.Sin(a) * rr);
                if (Math.Abs(s - h) > 3f || s < 1.5f) return false;
            }
        }
        return true;
    }

    /// <summary>Hall in the middle, a storehouse for traders, up to 8 houses on a ring (deterministic per settlement).</summary>
    List<SettlementBuilding> Layout(int id, double cx, double cz, string archetype)
    {
        var rng = new Random(unchecked(_seed * 31 + id * 7717 + 11));
        var list = new List<SettlementBuilding> { Make("hall", cx, cz, rng.Next(4), 0) };
        double turn = rng.NextDouble() * Math.PI * 2;
        const int houses = 8;
        for (int i = 0; i < houses; i++)
        {
            double a = turn + i * Math.PI * 2 / houses + (rng.NextDouble() - 0.5) * 0.25;
            double rr = 10 + rng.NextDouble() * 5;
            string kind = i == 0 && archetype == "traders" ? "store" : "house";
            list.Add(Make(kind, cx + Math.Cos(a) * rr, cz + Math.Sin(a) * rr, rng.Next(4), kind == "store" ? -1 : i));
        }
        return list;
    }

    static SettlementBuilding Make(string kind, double x, double z, int rotation, int order)
    {
        string defId = kind switch { "hall" => VillageRules.TownCenter, "store" => VillageRules.Storehouse, _ => VillageRules.House };
        var def = BuildingDatabase.Get(defId);
        int sx = def?.SizeX ?? (kind == "hall" ? 4 : 2), sz = def?.SizeZ ?? (kind == "hall" ? 4 : 2);
        var f0 = Footprint.Of(sx, sz, 0, 0, rotation);
        int ox = (int)Math.Round(x - f0.W * 0.5), oz = (int)Math.Round(z - f0.D * 0.5);
        var f = Footprint.Of(sx, sz, ox, oz, rotation);
        return new SettlementBuilding { Kind = kind, X = f.CenterX, Z = f.CenterZ, Rotation = rotation, MinHouses = order, Footprint = f };
    }

    /// <summary>A flat dry place nearest to the middle of the world (the start when a map has no better one).</summary>
    public static (double X, double Z) SpawnOf(int seed, double halfMin, double edgeWidth, Func<double, double, float> h)
    {
        double limit = halfMin - edgeWidth;
        for (double r = 0; r < limit; r += 48.0)
        {
            int samples = Math.Max(1, (int)(Math.PI * 2.0 * r / 48.0));
            double phase = (seed & 0xFFFF) / 65535.0 * Math.PI * 2.0;
            for (int i = 0; i < samples; i++)
            {
                double a = phase + i * Math.PI * 2.0 / samples;
                double x = Math.Round(Math.Cos(a) * r), z = Math.Round(Math.Sin(a) * r);
                float y = h(x, z);
                if (y < 4f || y > 32f) continue;
                const double step = 4.0;
                float hl = h(x - step, z), hr = h(x + step, z), hd = h(x, z - step), hu = h(x, z + step);
                double nx = hl - hr, ny = 2.0 * step, nz = hd - hu;
                if (1.0 - ny / Math.Sqrt(nx * nx + ny * ny + nz * nz) > 0.06) continue;
                return (x, z);
            }
        }
        return (0, 0);
    }

    static ulong Mix(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
