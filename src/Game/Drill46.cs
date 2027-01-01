using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Gnomeworks.Game;

// 0.46 (plan43, package C) Bohrturm and deposits.
// The drill (building.drill, "mine": { "drill": true }) is a mine without a tunnel: its workers go inside like miners
// (GameAuthority.Mine.cs), but every load is the one thing under the rig, fixed when it is placed (Building.Ore, Building.OreShare =
// richness 0.5..1). At first it must stand near a rock wall; "drill.survey" (Bodenkunde) allows any place the clan has
// explored on its ore map; "drill.gold" (Tiefbohrung) lets it reach a gold deposit of that map. "drill.speed" makes it
// faster in steps, electricity doubles it from the Dampfzeit on.
// Deposits: the iron, coal and gold of each 64 m area (OreMapRules.ChunkSize) is finite but huge (world option "Vorkommen");
// mines and drills share it. "deposit.refresh" (age.gnometech) fills the areas a clan has explored up again. Bare rock never ends.
// Pure rules (Godot-free, CoreTests); the authority side is GameAuthority.Drill46.cs.

/// <summary>What a drill would bring up at a place: kind, richness (0.5..1), by a rock wall or not; <see cref="Problem"/> = why it may not stand there.</summary>
public readonly record struct DrillSite(VeinKind Kind, double Richness, bool Wall, string Problem);

/// <summary>Where a drill may stand, what it finds and how fast it is.</summary>
public static class DrillRules
{
    public const string Drill = "building.drill";
    /// <summary>Modifier: percent speed of all drills.</summary>
    public const string KeySpeed = "drill.speed";
    /// <summary>Modifier (&gt; 0): drills also stand away from rock walls, where the clan's ore map is explored.</summary>
    public const string KeySurvey = "drill.survey";
    /// <summary>Modifier (&gt; 0): drills reach gold deposits.</summary>
    public const string KeyGold = "drill.gold";
    /// <summary>Electricity helps a drill from this age on.</summary>
    public const string PowerAge = "age.steam";

    /// <summary>A rock wall this close to the footprint (m) counts as near.</summary>
    public const int WallReach = 8;
    /// <summary>A gold deposit this close to the middle of the footprint (m) lies under the drill.</summary>
    public const double GoldReach = 6;
    /// <summary>Items per trip: small loads, so the slow drill shows something now and then.</summary>
    public const int Load = 2;
    /// <summary>Richness of bare rock away from a wall (at a wall 1).</summary>
    public const double FlatStone = 0.5;

    public const string TextNeedsWall = "Nur nahe einer Felswand – mit der Forschung „Bodenkunde“ auch anderswo";
    public const string TextUnexplored = "Hier ist der Boden noch nicht erkundet – geh mit dem Helden oder Gnomen hin";
    public const string TextEmpty = "Das Vorkommen ist erschöpft";

    public static bool IsDrill(BuildingDef def) => def?.Mine?.Drill == true;

    /// <summary>The drill's site at footprint <paramref name="f"/>. <paramref name="gold"/>: the gold deposits the clan knows; null ground = no terrain (tests): counts as at a wall.</summary>
    public static DrillSite Site(int seed, Footprint f, Func<double, double, float> ground, bool explored, IEnumerable<OreSpot> gold, bool survey, bool goldTech)
    {
        bool wall = ground == null || NearWall(f, ground);
        var (kind, share) = Vein(seed, f);
        double rich = kind == VeinKind.None ? 0 : 0.5 + 0.5 * Math.Clamp(share / VeinRules.MaxShare, 0, 1);
        if (goldTech && explored && gold != null && gold.Any(s => s.Item == OreMapRules.Gold
            && (s.X - f.CenterX) * (s.X - f.CenterX) + (s.Z - f.CenterZ) * (s.Z - f.CenterZ) <= GoldReach * GoldReach)) (kind, rich) = (VeinKind.Gold, 1);
        if (kind == VeinKind.None) (kind, rich) = (VeinKind.Stone, wall ? 1 : FlatStone);
        string problem = wall ? null : !survey ? TextNeedsWall : !explored ? TextUnexplored : null;
        return new DrillSite(kind, rich, wall, problem);
    }

    /// <summary>The strongest vein under the footprint (its middle and four points half way to the corners).</summary>
    static (VeinKind Kind, double Share) Vein(int seed, Footprint f)
    {
        (VeinKind Kind, double Share) best = VeinRules.At(seed, f.CenterX, f.CenterZ);
        foreach (var (sx, sz) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
            if (VeinRules.At(seed, f.CenterX + sx * f.W * 0.25, f.CenterZ + sz * f.D * 0.25) is var v && v.Share > best.Share) best = v;
        return best;
    }

    /// <summary>A rock wall (as MineRules.CliffFit: MinFaceRise within FaceDepth, steep in one metre) begins within <see cref="WallReach"/> m of the footprint.</summary>
    public static bool NearWall(Footprint f, Func<double, double, float> ground)
    {
        const int pad = WallReach + MineRules.FaceDepth;
        int x0 = f.X0 - pad, z0 = f.Z0 - pad, w = f.X1 - f.X0 + 2 * pad + 1, d = f.Z1 - f.Z0 + 2 * pad + 1;
        var h = new float[w * d];
        for (int j = 0; j < d; j++)
            for (int i = 0; i < w; i++) h[j * w + i] = ground(x0 + i, z0 + j);
        const int n = MineRules.FaceDepth;
        for (int j = n; j < d - n; j++)
            for (int i = n; i < w - n; i++)
            {
                float here = h[j * w + i];
                if (!(here > 0.3f)) continue; // cliffs under water do not count
                foreach (int step in new[] { 1, -1, w, -w })
                    if (h[j * w + i + step] - here >= MineRules.MinStep && h[j * w + i + step * n] - here >= MineRules.MinFaceRise) return true;
            }
        return false;
    }

    /// <summary>Items one worker drills per minute without research: the def's table entry of the kind's item times the richness.</summary>
    public static double PerMinute(MineDef mine, VeinKind kind, double richness) =>
        (mine?.Produces?.Find(y => y?.Item == VeinRules.ItemOf(kind))?.PerMinute ?? 0) * Math.Clamp(richness, 0, 1);

    /// <summary>"Eisen" → "Eisenerz": what comes up.</summary>
    public static string NameOf(VeinKind kind) => kind == VeinKind.Iron ? "Eisenerz" : VeinRules.NameOf(kind);

    public static string RichnessText(double r) => r >= 0.85 ? "reich" : r >= 0.65 ? "mittel" : "mager";

    /// <summary>"Eisenerz (reich) · etwa 2,4 je Minute".</summary>
    public static string SiteText(VeinKind kind, double richness, double perMinute) =>
        $"{NameOf(kind)} ({RichnessText(richness)}) · etwa {Rate(perMinute)} je Minute";

    public static string Rate(double perMinute) => perMinute.ToString(perMinute < 10 ? "0.0" : "0", GermanFormat.Culture);
}

/// <summary>World option "Vorkommen": how much ore one area of the map holds.</summary>
public static class DepositRules
{
    /// <summary>Iron or coal of one area (items) at "Normal": about 300 game hours of one fully upgraded mine with all research.</summary>
    public const double BaseAmount = 1_000_000;
    /// <summary>Gold is rarer: this share of the amount.</summary>
    public const double GoldShare = 0.1;
    public const int DefaultOption = 1;
    /// <summary>Modifier: percent of a deposit that grows back per game hour in the areas the clan has explored.</summary>
    public const string KeyRefresh = "deposit.refresh";

    static readonly (string Name, double Factor)[] Options = { ("Klein", 0.25), ("Normal", 1), ("Groß", 4), ("Unendlich", double.PositiveInfinity) };

    public static IEnumerable<string> Names => Options.Select(o => o.Name);

    public static int Option(int option) => option >= 0 && option < Options.Length ? option : DefaultOption;

    /// <summary>Items of an ore one area holds; infinite for stone and everything else that never ends.</summary>
    public static double Amount(string item, int option) => item switch
    {
        IronRules.Ore or VeinRules.Coal => BaseAmount * Options[Option(option)].Factor,
        OreMapRules.Gold => BaseAmount * GoldShare * Options[Option(option)].Factor,
        _ => double.PositiveInfinity,
    };

    /// <summary>"Vorkommen: noch 87 %" (null = nothing to tell: full).</summary>
    public static string LeftText(int? percent) => percent switch { null => null, <= 0 => DrillRules.TextEmpty, var p => $"Vorkommen: noch {p} %" };
}

/// <summary>How much of each area's ore was dug (authority only; saved in entities/oredug.json).</summary>
public sealed class OreDug
{
    public const string FileName = "oredug.json";
    const int FileVersion = 1;

    readonly Dictionary<(long Chunk, string Item), double> _dug = new();

    public int Count => _dug.Count;
    public string LastError { get; private set; }

    static (long, string) KeyOf(double x, double z, string item)
    {
        var (cx, cz) = OreMapRules.ChunkOf(x, z);
        return (OreMapRules.Key(cx, cz), item);
    }

    public double Dug(double x, double z, string item) => item == null ? 0 : _dug.GetValueOrDefault(KeyOf(x, z, item));

    /// <summary>Items left of the ore at (x, z).</summary>
    public double Left(double x, double z, string item, int option) => Math.Max(0, DepositRules.Amount(item, option) - Dug(x, z, item));

    /// <summary>Percent left (rounded up; null = full or endless).</summary>
    public int? Percent(double x, double z, string item, int option)
    {
        double all = DepositRules.Amount(item, option);
        if (!double.IsFinite(all) || Dug(x, z, item) <= 0) return null;
        int p = (int)Math.Ceiling(Left(x, z, item, option) / all * 100);
        return p >= 100 ? null : p;
    }

    /// <summary>Takes up to <paramref name="n"/> items; returns how many were there.</summary>
    public int Take(double x, double z, string item, int n, int option)
    {
        if (item == null || n <= 0) return 0;
        if (!double.IsFinite(DepositRules.Amount(item, option))) return n;
        int got = (int)Math.Min(n, Math.Floor(Left(x, z, item, option)));
        if (got > 0) _dug[KeyOf(x, z, item)] = Dug(x, z, item) + got;
        return got;
    }

    /// <summary>Grows <paramref name="share"/> (0..1) of the full amount back in every dug area <paramref name="where"/> accepts.</summary>
    public bool Refresh(double share, int option, Func<long, bool> where)
    {
        bool any = false;
        foreach (var (key, dug) in _dug.ToList())
        {
            if (!(share > 0) || !where(key.Chunk)) continue;
            double rest = dug - share * DepositRules.Amount(key.Item, option);
            if (rest > 0) _dug[key] = rest;
            else _dug.Remove(key);
            any = true;
        }
        return any;
    }

    sealed class FileDto
    {
        public int Version { get; set; }
        /// <summary>"cx:cz:item" → items dug.</summary>
        public Dictionary<string, double> Dug { get; set; } = new();
    }

    /// <summary>Loads entities/oredug.json (missing file = nothing dug).</summary>
    public void Load(string entitiesFolder)
    {
        LastError = null;
        _dug.Clear();
        if (string.IsNullOrEmpty(entitiesFolder)) return;
        string path = Path.Combine(entitiesFolder, FileName);
        if (!File.Exists(path)) return;
        try
        {
            var file = JsonSerializer.Deserialize<FileDto>(GameJson.StripBom(File.ReadAllText(path)), GameJson.Read) ?? throw new InvalidDataException("empty document");
            if (file.Version > FileVersion) throw new InvalidDataException($"version {file.Version} is newer than {FileVersion}");
            foreach (var (key, dug) in file.Dug ?? new())
            {
                var p = key.Split(':', 3);
                if (p.Length == 3 && int.TryParse(p[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int cx)
                    && int.TryParse(p[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int cz) && dug > 0 && double.IsFinite(dug))
                    _dug[(OreMapRules.Key(cx, cz), p[2])] = dug;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException)
        {
            _dug.Clear();
            SaveFile.MarkUnreadable(path);
            LastError = $"{FileName}: unreadable, skipped ({e.Message})";
        }
    }

    /// <summary>Async save (0.20 pattern): serialised now, written by the SaveWriter. Null when there is nothing to keep.</summary>
    public SaveFile CaptureSave(string entitiesFolder)
    {
        if (string.IsNullOrEmpty(entitiesFolder)) throw new ArgumentException("no entities folder given");
        string path = Path.Combine(entitiesFolder, FileName);
        if (_dug.Count == 0 && !File.Exists(path)) return null;
        var file = new FileDto { Version = FileVersion };
        foreach (var (key, dug) in _dug.OrderBy(d => d.Key.Chunk).ThenBy(d => d.Key.Item, StringComparer.Ordinal))
        {
            var (cx, cz) = OreMapRules.FromKey(key.Chunk);
            file.Dug[FormattableString.Invariant($"{cx}:{cz}:{key.Item}")] = dug;
        }
        int count = file.Dug.Count;
        return new SaveFile(path, GameJson.Utf8(JsonSerializer.Serialize(file, GameJson.WriteIndented)), tmp =>
        {
            var back = JsonSerializer.Deserialize<FileDto>(File.ReadAllText(tmp), GameJson.Read);
            if (back == null || back.Version != FileVersion || back.Dug.Count != count) throw new InvalidDataException("read back differently");
        });
    }
}
