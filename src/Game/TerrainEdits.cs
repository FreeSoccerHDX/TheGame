using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Gnomeworks.Game;

// 0.14 terrain edits: player changes of the ground height on top of the generator ("Rampe graben").
// Godot-free. A TerrainEdit describes a shape (for now only "ramp": a straight corridor between two
// points whose profile rises evenly from the bottom to the top height, blended into the terrain at
// its sides and ends). Edits that are Done override WorldGenerator.Height for everything that samples
// it (tile meshes, collision, navigation, building placement, units, the map); planned edits (the
// construction site is still being worked on) only show as an outline. The store keeps the list,
// persists it (entities/terrain.json) and is mirrored to clients (snapshot + TerrainEditEvent).
// 0.35: kind "pad" (PadRules) flattens the ground under a building to one height with a soft edge; the terrain
// new ground of a world (GameAuthority.AdoptNewGround) puts one under every building.

/// <summary>One change of the ground height (see the file header). Treated as immutable once stored: change a <see cref="Clone"/>.</summary>
public sealed class TerrainEdit
{
    /// <summary>Unique id (a ramp uses the id of its construction site building).</summary>
    public long Id { get; set; }
    /// <summary>Shape: "ramp" (<see cref="RampRules.Kind"/>) or 0.35 "pad" (<see cref="PadRules.Kind"/>: X0/Z0–X1/Z1 = the rectangle, H0 its height, Width the soft edge).</summary>
    public string Kind { get; set; } = RampRules.Kind;
    /// <summary>Bottom end (world metres) and the ground height there.</summary>
    public double X0 { get; set; }
    public double Z0 { get; set; }
    public float H0 { get; set; }
    /// <summary>Top end (world metres) and the ground height there.</summary>
    public double X1 { get; set; }
    public double Z1 { get; set; }
    public float H1 { get; set; }
    /// <summary>Width of the walkable corridor (m).</summary>
    public float Width { get; set; } = RampRules.Width;
    /// <summary>Finished: the heights apply. False = planned (its site is still being built).</summary>
    public bool Done { get; set; }
    /// <summary>Construction site building of a planned edit (0 = none).</summary>
    public long Site { get; set; }
    public int Team { get; set; }
    /// <summary>Earth and rock dug away / filled in (m³), measured when it was placed.</summary>
    public float Cut { get; set; }
    public float Fill { get; set; }
    /// <summary>Stone the finished work puts into the team's stockpile.</summary>
    public int Stone { get; set; }
    /// <summary>0.37: look and limits of a ramp: "stone" (stone ramp: steeper, narrower) or null (earth).</summary>
    public string Style { get; set; }
    /// <summary>0.37: levelling mode of a planned pad (LevelToolRules.Mode; 0 for everything else).</summary>
    public int Mode { get; set; }

    public TerrainEdit Clone() => (TerrainEdit)MemberwiseClone();

    /// <summary>Horizontal length (m).</summary>
    public double Length => Math.Sqrt((X1 - X0) * (X1 - X0) + (Z1 - Z0) * (Z1 - Z0));
    /// <summary>Rise per metre (0.5 = 50 %).</summary>
    public double Grade => Length < 1e-6 ? 0 : Math.Abs(H1 - H0) / Length;

    public override string ToString() => FormattableString.Invariant(
        $"#{Id} {Kind} ({X0:0.0}, {Z0:0.0}) h={H0:0.00} -> ({X1:0.0}, {Z1:0.0}) h={H1:0.00} done={Done}");
}

/// <summary>The rules and math of a ramp (pure functions; shared by the authority, the build preview and the tests).</summary>
public static class RampRules
{
    public const string Kind = "ramp";
    /// <summary>Building type of a ramp's construction site (data/buildings.json).</summary>
    public const string SiteDef = "building.ramp";
    /// <summary>Walkable corridor width (m).</summary>
    public const float Width = 4f;
    /// <summary>Beyond the corridor's sides the ground blends back to the terrain over this many metres.</summary>
    public const double SideBlend = 2.5;
    /// <summary>Beyond the ends the ground blends back over this many metres.</summary>
    public const double EndBlend = 2.0;
    /// <summary>
    /// Steepest ramp (rise per metre). Well below the walking limit (0.35: WalkRules.MaxGrade 0.84, the
    /// path search takes 92 % of it), so heroes and workers walk it with margin.
    /// </summary>
    public const double MaxGrade = 0.5;
    public const double MinLength = 4;
    /// <summary>Longest ramp (horizontal metres).</summary>
    public const double MaxLength = 60;
    /// <summary>The hero must stand within this distance of the corridor to order it.</summary>
    public const double Reach = 60;
    /// <summary>Stone per m³ of dug-out earth and rock.</summary>
    public const double StonePerCubicMetre = 0.25;
    public const int MaxStone = 200;
    /// <summary>0.31: the construction site's centre lies this far up the corridor from its bottom end (on the ramp itself).</summary>
    public const double SiteInset = 1.0;

    public const string TextTooShort = "Zu kurz";
    public const string TextTooLong = "Zu lang (höchstens 60 m)";
    public const string TextTooSteep = "Zu steil (höchstens 50 % Steigung) – länger ziehen";
    public const string TextBuildings = "Gebäude im Weg";
    public const string TextNature = "Bäume oder Felsen im Weg";
    public const string TextWater = "Nicht im Wasser";
    public const string TextPlanned = "Hier ist schon eine Rampe geplant";
    public const string TextTooFar = "Zu weit weg";
    public const string TextUseTool = "Rampen werden mit zwei Klicks gezogen";
    /// <summary>0.37 stone ramp: steeper (still below the walking limit with the path search's margin) and narrower.</summary>
    public const double StoneMaxGrade = 0.7;
    public const float StoneWidth = 3f;
    public const string TextTooSteepStone = "Zu steil (höchstens 70 % Steigung) – länger ziehen";

    /// <summary>0.37: steepest grade of this ramp (stone ramps are steeper).</summary>
    public static double MaxGradeOf(TerrainEdit e) => e?.Style == WayRules.StyleStone ? StoneMaxGrade : MaxGrade;
    /// <summary>0.37: steepest grade and corridor width of a ramp type (data "way": {"style": "stone"}).</summary>
    public static double MaxGradeOf(BuildingDef def) => def?.Way?.Style == WayRules.StyleStone ? StoneMaxGrade : MaxGrade;
    public static float WidthOf(BuildingDef def) => def?.Way?.Style == WayRules.StyleStone ? StoneWidth : Width;

    public static bool IsRamp(BuildingDef def) => def?.Id == SiteDef || def?.Way?.Kind == WayRules.KindRamp; // 0.37: the stone ramp too
    public static bool IsRamp(string defId) => defId == SiteDef || IsRamp(BuildingDatabase.Get(defId));

    /// <summary>0.37: a ramp of the given type (its style and width) between two points, oriented bottom → top.</summary>
    public static TerrainEdit Make(double ax, double az, double bx, double bz, Func<double, double, float> ground, BuildingDef def)
    {
        var e = Make(ax, az, bx, bz, ground);
        e.Style = def?.Way?.Style == WayRules.StyleStone ? WayRules.StyleStone : null;
        e.Width = WidthOf(def);
        return e;
    }

    /// <summary>A ramp from (ax, az) to (bx, bz) with the heights there, oriented bottom → top.</summary>
    public static TerrainEdit Make(double ax, double az, double bx, double bz, Func<double, double, float> ground)
    {
        float ha = ground(ax, az), hb = ground(bx, bz);
        if (hb < ha) (ax, az, ha, bx, bz, hb) = (bx, bz, hb, ax, az, ha);
        return new TerrainEdit { Kind = Kind, X0 = ax, Z0 = az, H0 = ha, X1 = bx, Z1 = bz, H1 = hb, Width = Width };
    }

    /// <summary>Height of the ramp's surface along its axis at <paramref name="t"/> metres from the bottom (clamped).</summary>
    public static float Profile(TerrainEdit e, double t)
    {
        double len = e.Length;
        return len < 1e-6 ? e.H1 : (float)(e.H0 + (e.H1 - e.H0) * Math.Clamp(t / len, 0, 1));
    }

    /// <summary>
    /// Weight (0..1) with which the ramp replaces the terrain at (x, z), and its surface height there:
    /// 1 inside the corridor, smoothly 0 over <see cref="SideBlend"/> beyond the sides and
    /// <see cref="EndBlend"/> beyond the ends.
    /// </summary>
    public static double Weight(TerrainEdit e, double x, double z, out float profile)
    {
        if (e.Kind == PadRules.Kind) return PadRules.Weight(e, x, z, out profile); // 0.35
        profile = 0f;
        double dx = e.X1 - e.X0, dz = e.Z1 - e.Z0, len = Math.Sqrt(dx * dx + dz * dz);
        if (len < 1e-6) return 0;
        double ux = dx / len, uz = dz / len, px = x - e.X0, pz = z - e.Z0;
        double t = px * ux + pz * uz;
        double s = Math.Abs(px * uz - pz * ux);
        double half = e.Width * 0.5;
        if (s >= half + SideBlend || t <= -EndBlend || t >= len + EndBlend) return 0;
        double ws = 1 - SmoothStep(half, half + SideBlend, s);
        double we = t < 0 ? 1 - SmoothStep(0, EndBlend, -t) : t > len ? 1 - SmoothStep(0, EndBlend, t - len) : 1;
        profile = (float)(e.H0 + (e.H1 - e.H0) * Math.Clamp(t / len, 0, 1));
        return ws * we;
    }

    /// <summary>The terrain height <paramref name="h"/> at (x, z) with the ramp applied.</summary>
    public static float Apply(TerrainEdit e, double x, double z, float h)
    {
        double w = Weight(e, x, z, out float profile);
        return w <= 0 ? h : (float)(h + (profile - h) * w);
    }

    /// <summary>World rectangle the edit can change (corridor plus blend zones).</summary>
    public static (double X0, double Z0, double X1, double Z1) Bounds(TerrainEdit e)
    {
        if (e.Kind == PadRules.Kind) return PadRules.Bounds(e); // 0.35
        double m = e.Width * 0.5 + SideBlend + EndBlend;
        return (Math.Min(e.X0, e.X1) - m, Math.Min(e.Z0, e.Z1) - m, Math.Max(e.X0, e.X1) + m, Math.Max(e.Z0, e.Z1) + m);
    }

    /// <summary>Points every <paramref name="step"/> m over the corridor itself (no blend zone): (x, z, along, across).</summary>
    public static IEnumerable<(double X, double Z, double T, double S)> Corridor(TerrainEdit e, double step = 1.0, double extra = 0)
    {
        double len = e.Length;
        if (len < 1e-6) yield break;
        double ux = (e.X1 - e.X0) / len, uz = (e.Z1 - e.Z0) / len;
        double half = e.Width * 0.5 + extra;
        int nt = Math.Max(1, (int)Math.Ceiling(len / step)), ns = Math.Max(1, (int)Math.Ceiling(2 * half / step));
        for (int i = 0; i <= nt; i++)
        for (int j = 0; j <= ns; j++)
        {
            double t = len * i / nt, s = -half + 2 * half * j / ns;
            yield return (e.X0 + ux * t - uz * s, e.Z0 + uz * t + ux * s, t, s);
        }
    }

    /// <summary>
    /// Earth and rock the ramp removes (Cut) and adds (Fill) in m³ against the ground <paramref name="ground"/>
    /// (1 m grid over its whole area), and the stone it yields.
    /// </summary>
    public static (float Cut, float Fill, int Stone) Volume(TerrainEdit e, Func<double, double, float> ground)
    {
        var (x0, z0, x1, z1) = Bounds(e);
        double cut = 0, fill = 0;
        for (double z = Math.Floor(z0) + 0.5; z < z1; z += 1)
        for (double x = Math.Floor(x0) + 0.5; x < x1; x += 1)
        {
            double w = Weight(e, x, z, out float profile);
            if (w <= 0) continue;
            float h = ground(x, z);
            double d = (h - profile) * w;
            if (d > 0) cut += d;
            else fill -= d;
        }
        int stone = (int)Math.Clamp(Math.Round(cut * StonePerCubicMetre), 0, MaxStone);
        return ((float)cut, (float)fill, stone);
    }

    /// <summary>
    /// Where the construction site (2×2 cells) of a ramp goes: 0.31 on the ramp's own footprint, at its bottom end
    /// (centre <see cref="SiteInset"/> up the axis), so workers and the hero dig where the ramp appears (before: in
    /// front of it). The site's scaffold is drawn along the whole corridor by the view (RampView).
    /// </summary>
    public static (int X, int Z) SiteOrigin(TerrainEdit e, BuildingDef def)
    {
        double len = Math.Max(1e-6, e.Length);
        double ux = (e.X1 - e.X0) / len, uz = (e.Z1 - e.Z0) / len;
        double off = -Math.Min(SiteInset, len * 0.5);
        double cx = e.X0 - ux * off, cz = e.Z0 - uz * off;
        return ((int)Math.Floor(cx - (def?.SizeX ?? 2) * 0.5 + 0.5), (int)Math.Floor(cz - (def?.SizeZ ?? 2) * 0.5 + 0.5));
    }

    /// <summary>
    /// Shape problems of a ramp (length, grade, water, overlap with planned ramps), or null. Buildings,
    /// trees and rocks are checked by the caller (GameAuthority.RampProblem).
    /// </summary>
    public static string ShapeProblem(TerrainEdit e, Func<double, double, float> ground, TerrainEditStore edits, float waterLevel = 0f)
    {
        double len = e.Length;
        if (len < MinLength) return TextTooShort;
        if (len > MaxLength + 1e-6) return TextTooLong;
        if (e.Grade > MaxGradeOf(e) + 1e-6) return e.Style == WayRules.StyleStone ? TextTooSteepStone : TextTooSteep; // 0.37: stone ramps steeper
        foreach (var (x, z, _, _) in Corridor(e, 1.0))
            if (!(ground(x, z) > waterLevel + BuildRules.LandMargin)) return TextWater;
        if (edits != null)
        {
            foreach (var o in edits.All)
                if (!o.Done && Overlap(o, e)) return TextPlanned;
        }
        return null;
    }

    /// <summary>True if the corridors (with half the blend zone) of two ramps come closer than nothing.</summary>
    public static bool Overlap(TerrainEdit a, TerrainEdit b)
    {
        double r = (a.Width + b.Width) * 0.5 + SideBlend;
        return SegmentDistance(a.X0, a.Z0, a.X1, a.Z1, b.X0, b.Z0, b.X1, b.Z1) < r;
    }

    /// <summary>Distance from (x, z) to the ramp's axis segment.</summary>
    public static double DistanceToAxis(TerrainEdit e, double x, double z) => PointSegment(x, z, e.X0, e.Z0, e.X1, e.Z1);

    static double PointSegment(double x, double z, double ax, double az, double bx, double bz)
    {
        double dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
        double t = l2 < 1e-12 ? 0 : Math.Clamp(((x - ax) * dx + (z - az) * dz) / l2, 0, 1);
        double px = ax + dx * t - x, pz = az + dz * t - z;
        return Math.Sqrt(px * px + pz * pz);
    }

    static double SegmentDistance(double ax, double az, double bx, double bz, double cx, double cz, double dx, double dz)
    {
        // Segments that cross have distance 0; otherwise the smallest end-to-segment distance.
        double d1 = Cross(bx - ax, bz - az, cx - ax, cz - az), d2 = Cross(bx - ax, bz - az, dx - ax, dz - az);
        double d3 = Cross(dx - cx, dz - cz, ax - cx, az - cz), d4 = Cross(dx - cx, dz - cz, bx - cx, bz - cz);
        if (d1 * d2 < 0 && d3 * d4 < 0) return 0;
        return Math.Min(Math.Min(PointSegment(ax, az, cx, cz, dx, dz), PointSegment(bx, bz, cx, cz, dx, dz)),
            Math.Min(PointSegment(cx, cz, ax, az, bx, bz), PointSegment(dx, dz, ax, az, bx, bz)));
    }

    static double Cross(double ax, double az, double bx, double bz) => ax * bz - az * bx;

    static double SmoothStep(double edge0, double edge1, double x)
    {
        double t = Math.Clamp((x - edge0) / (edge1 - edge0), 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }
}

/// <summary>
/// 0.35: a flat pad under a building (kind "pad"): the rectangle X0/Z0–X1/Z1 at height H0, blended back into the
/// terrain over <see cref="TerrainEdit.Width"/> metres around it. RampRules.Weight/Apply/Bounds dispatch here.
/// </summary>
public static class PadRules
{
    public const string Kind = "pad";
    /// <summary>Default soft edge (m) around the footprint.</summary>
    public const float Blend = 4f;

    public static bool IsPad(TerrainEdit e) => e?.Kind == Kind;

    /// <summary>A finished pad under footprint <paramref name="f"/> at height <paramref name="h"/>.</summary>
    public static TerrainEdit Make(long id, Footprint f, float h, int team = 0, float blend = Blend) => new()
    {
        Id = id, Kind = Kind, X0 = f.X0, Z0 = f.Z0, X1 = f.X1, Z1 = f.Z1, H0 = h, H1 = h, Width = blend, Done = true, Team = team,
    };

    /// <summary>1 on the rectangle, smoothly 0 at <see cref="TerrainEdit.Width"/> metres from it.</summary>
    public static double Weight(TerrainEdit e, double x, double z, out float profile)
    {
        profile = e.H0;
        double dx = Math.Max(Math.Max(e.X0 - x, x - e.X1), 0), dz = Math.Max(Math.Max(e.Z0 - z, z - e.Z1), 0);
        double d = Math.Sqrt(dx * dx + dz * dz), b = Math.Max(0.5, e.Width);
        if (d >= b) return 0;
        double t = d / b;
        return 1 - t * t * (3 - 2 * t);
    }

    public static (double X0, double Z0, double X1, double Z1) Bounds(TerrainEdit e)
    {
        double m = Math.Max(0.5, e.Width);
        return (Math.Min(e.X0, e.X1) - m, Math.Min(e.Z0, e.Z1) - m, Math.Max(e.X0, e.X1) + m, Math.Max(e.Z0, e.Z1) + m);
    }
}

/// <summary>
/// The terrain edits of a world (authority's store on a host, the mirror's on a client). Changed on the
/// main thread only; <see cref="Apply"/> is safe from any thread (tile builders): it reads an immutable
/// index of the finished edits that is swapped as a whole. Costs one null check while nothing is finished.
/// </summary>
public sealed class TerrainEditStore
{
    public const string FileName = "terrain.json";
    const int FileVersion = 1;
    /// <summary>Bucket size (m) of the lookup grid.</summary>
    const double Bucket = 16;

    sealed class Index
    {
        public double X0, Z0, X1, Z1;
        public Dictionary<(int, int), TerrainEdit[]> Cells;
    }

    readonly object _lock = new();
    readonly SortedDictionary<long, TerrainEdit> _edits = new();
    volatile Index _index;

    /// <summary>
    /// Raised on the main thread when an edit was added, changed or removed (the old one on removal);
    /// <c>heights</c> = the ground heights in its <see cref="RampRules.Bounds"/> changed.
    /// </summary>
    public event Action<TerrainEdit, bool> Changed;

    /// <summary>Counts changes of the heights (caches compare it).</summary>
    public int Revision { get; private set; }
    /// <summary>0.38: bumped on every change of any store (MineBodyRules drops its cached fill boxes).</summary>
    public static int AnyRevision => _anyRevision;
    static int _anyRevision;
    /// <summary>A file was found by <see cref="Load"/>.</summary>
    public bool FromFile { get; private set; }
    public string LastError { get; private set; }

    /// <summary>Copies of all edits ordered by id.</summary>
    public List<TerrainEdit> All
    {
        get { lock (_lock) return _edits.Values.ToList(); }
    }

    public int Count
    {
        get { lock (_lock) return _edits.Count; }
    }

    public TerrainEdit Get(long id)
    {
        lock (_lock) return _edits.TryGetValue(id, out var e) ? e : null;
    }

    /// <summary>Terrain height <paramref name="h"/> at (x, z) with every finished edit applied (in id order).</summary>
    public float Apply(double x, double z, float h)
    {
        var index = _index;
        if (index == null || x < index.X0 || x > index.X1 || z < index.Z0 || z > index.Z1) return h;
        if (!index.Cells.TryGetValue(((int)Math.Floor(x / Bucket), (int)Math.Floor(z / Bucket)), out var list)) return h;
        foreach (var e in list) h = RampRules.Apply(e, x, z, h);
        return h;
    }

    /// <summary>0.38: (x, z) lies on a finished edit (ramp, path, stairs pad, levelling): the edit sets the ground there.</summary>
    public bool Covers(double x, double z)
    {
        var index = _index;
        if (index == null || x < index.X0 || x > index.X1 || z < index.Z0 || z > index.Z1) return false;
        if (!index.Cells.TryGetValue(((int)Math.Floor(x / Bucket), (int)Math.Floor(z / Bucket)), out var list)) return false;
        foreach (var e in list)
            if (RampRules.Apply(e, x, z, 0f) != 0f || RampRules.Apply(e, x, z, 1000f) != 1000f) return true;
        return false;
    }

    /// <summary>A finished edit may reach into the rectangle.</summary>
    public bool AnyIn(double x0, double z0, double x1, double z1)
    {
        var index = _index;
        if (index == null || x1 < index.X0 || x0 > index.X1 || z1 < index.Z0 || z0 > index.Z1) return false;
        // 0.42: only the part inside the edits' box (a coarse map chunk spans kilometres: millions of buckets otherwise)
        (x0, z0, x1, z1) = (Math.Max(x0, index.X0), Math.Max(z0, index.Z0), Math.Min(x1, index.X1), Math.Min(z1, index.Z1));
        if (index.Cells.Count < (x1 - x0) / Bucket * ((z1 - z0) / Bucket))
        {
            foreach (var (bx, bz) in index.Cells.Keys)
                if (bx >= (int)Math.Floor(x0 / Bucket) && bx <= (int)Math.Floor(x1 / Bucket) && bz >= (int)Math.Floor(z0 / Bucket) && bz <= (int)Math.Floor(z1 / Bucket)) return true;
            return false;
        }
        for (int bz = (int)Math.Floor(z0 / Bucket); bz <= (int)Math.Floor(z1 / Bucket); bz++)
            for (int bx = (int)Math.Floor(x0 / Bucket); bx <= (int)Math.Floor(x1 / Bucket); bx++)
                if (index.Cells.ContainsKey((bx, bz))) return true;
        return false;
    }

    /// <summary>Adds or replaces an edit (stored as a copy).</summary>
    public void Upsert(TerrainEdit edit)
    {
        if (edit == null) return;
        var copy = edit.Clone();
        bool heights;
        lock (_lock)
        {
            _edits.TryGetValue(copy.Id, out var old);
            _edits[copy.Id] = copy;
            heights = copy.Done || old?.Done == true;
            if (heights) Rebuild();
        }
        Changed?.Invoke(copy, heights);
    }

    public bool Remove(long id)
    {
        TerrainEdit old;
        lock (_lock)
        {
            if (!_edits.Remove(id, out old)) return false;
            if (old.Done) Rebuild();
        }
        Changed?.Invoke(old, old.Done);
        return true;
    }

    /// <summary>Replaces everything (snapshot, load); raises <see cref="Changed"/> for every edit before and after.</summary>
    public void ReplaceAll(IEnumerable<TerrainEdit> edits)
    {
        List<TerrainEdit> before, after;
        lock (_lock)
        {
            before = _edits.Values.ToList();
            _edits.Clear();
            foreach (var e in edits ?? Enumerable.Empty<TerrainEdit>())
                if (e != null && Valid(e)) _edits[e.Id] = e.Clone();
            after = _edits.Values.ToList();
            Rebuild();
        }
        foreach (var e in before) Changed?.Invoke(e, e.Done);
        foreach (var e in after) Changed?.Invoke(e, e.Done);
    }

    /// <summary>Copies for the snapshot and the save.</summary>
    public List<TerrainEdit> ToData() => All.Select(e => e.Clone()).ToList();

    static bool Valid(TerrainEdit e) =>
        double.IsFinite(e.X0) && double.IsFinite(e.Z0) && double.IsFinite(e.X1) && double.IsFinite(e.Z1)
        && float.IsFinite(e.H0) && float.IsFinite(e.H1) && e.Width > 0 && e.Width < 64 && e.Length < 1000;

    /// <summary>Rebuilds the lookup index of the finished edits (under the lock).</summary>
    void Rebuild()
    {
        Revision++;
        System.Threading.Interlocked.Increment(ref _anyRevision); // 0.38
        var done = _edits.Values.Where(e => e.Done && e.Length > 1e-6).ToList();
        if (done.Count == 0)
        {
            _index = null;
            return;
        }
        var index = new Index { X0 = double.MaxValue, Z0 = double.MaxValue, X1 = double.MinValue, Z1 = double.MinValue, Cells = new() };
        var cells = new Dictionary<(int, int), List<TerrainEdit>>();
        foreach (var e in done)
        {
            var (x0, z0, x1, z1) = RampRules.Bounds(e);
            index.X0 = Math.Min(index.X0, x0);
            index.Z0 = Math.Min(index.Z0, z0);
            index.X1 = Math.Max(index.X1, x1);
            index.Z1 = Math.Max(index.Z1, z1);
            for (int bz = (int)Math.Floor(z0 / Bucket); bz <= (int)Math.Floor(z1 / Bucket); bz++)
            for (int bx = (int)Math.Floor(x0 / Bucket); bx <= (int)Math.Floor(x1 / Bucket); bx++)
            {
                if (!cells.TryGetValue((bx, bz), out var list)) cells[(bx, bz)] = list = new List<TerrainEdit>();
                list.Add(e);
            }
        }
        foreach (var (k, list) in cells) index.Cells[k] = list.ToArray();
        _index = index;
    }

    // ---------------------------------------------------------------- persistence

    sealed class FileDto
    {
        public int Version { get; set; }
        public List<TerrainEdit> Edits { get; set; } = new();
    }

    /// <summary>Loads entities/terrain.json (missing file = no edits).</summary>
    public void Load(string entitiesFolder)
    {
        FromFile = false;
        LastError = null;
        ReplaceAll(null);
        if (string.IsNullOrEmpty(entitiesFolder)) return;
        string path = Path.Combine(entitiesFolder, FileName);
        if (!File.Exists(path)) return;
        FromFile = true;
        try
        {
            var file = JsonSerializer.Deserialize<FileDto>(GameJson.StripBom(File.ReadAllText(path)), GameJson.Read)
                       ?? throw new InvalidDataException("empty document");
            if (file.Version > FileVersion) throw new InvalidDataException($"version {file.Version} is newer than {FileVersion}");
            ReplaceAll(file.Edits);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException)
        {
            ReplaceAll(null);
            LastError = $"{FileName}: unreadable, skipped ({e.Message})";
        }
    }

    /// <summary>0.20 async save: entities/terrain.json serialised now (main thread; small), written by the <see cref="SaveWriter"/>.</summary>
    public SaveFile CaptureSave(string entitiesFolder)
    {
        if (string.IsNullOrEmpty(entitiesFolder)) throw new ArgumentException("no entities folder given");
        var file = new FileDto { Version = FileVersion, Edits = ToData() };
        int count = file.Edits.Count;
        string json = JsonSerializer.Serialize(file, GameJson.WriteIndented);
        return new SaveFile(Path.Combine(entitiesFolder, FileName), GameJson.Utf8(json),
            tmp =>
            {
                var back = JsonSerializer.Deserialize<FileDto>(File.ReadAllText(tmp), GameJson.Read);
                if (back == null || back.Version != FileVersion || (back.Edits?.Count ?? 0) != count)
                    throw new InvalidDataException("validation of the written terrain file failed");
            });
    }

    /// <summary>Writes entities/terrain.json now (temp file → validate → replace); problems go to LastError.</summary>
    public void Save(string entitiesFolder)
    {
        LastError = null;
        try
        {
            var f = CaptureSave(entitiesFolder);
            f.WriteNow();
            f.Written?.Invoke();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException or ArgumentException)
        {
            LastError = $"{FileName}: not saved ({e.Message})";
        }
    }
}
