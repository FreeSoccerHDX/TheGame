using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gnomeworks.Core;

namespace Gnomeworks.Game;

// Ruins: what is left of a building that enemies destroyed. A ruin is no building: it blocks nobody and nothing, works
// for nothing and is found by no job; it only remembers what stood there. The player rebuilds it at the same place for
// RebuildShare of the price (it becomes an ordinary site), clears it away, or builds over it. The authority owns the
// list (GameAuthority.Ruins.cs), it lives in BuildingStore.Ruins, is saved as entities/ruins.json and mirrored by
// RuinEvent and the snapshot.

/// <summary>The burnt remains of one building.</summary>
public sealed class Ruin
{
    public long Id { get; set; }
    /// <summary>The building as it can be rebuilt: type, place, owner and what belongs to the place (a mine's vein); its upgrades one step lower (0.43). No contents.</summary>
    public Building Of { get; set; }
    /// <summary>World seconds when it fell.</summary>
    public double At { get; set; }

    public Footprint Footprint => Of.GetFootprint();
    public Ruin Clone() => new() { Id = Id, Of = Of?.Clone(), At = At };
}

/// <summary>Rules and texts of ruins.</summary>
public static class RuinRules
{
    /// <summary>Share of the building cost a rebuild takes (rounded up).</summary>
    public const double RebuildShare = 0.5;
    /// <summary>A fallen store leaves this share of the stock it held as piles beside it; the rest stays in the stockpile.</summary>
    public const double DropShare = 0.5;
    /// <summary>Seconds a fresh ruin burns (view only).</summary>
    public const double BurnSeconds = 60;

    public const string TextFallen = "{0} niedergebrannt – die Ruine kannst du wieder aufbauen";
    public const string TextRebuild = "Wieder aufbauen", TextClear = "Abräumen", TextRebuildAll = "Alle wieder aufbauen";
    public const string TextTownCentre = "Das Dorfzentrum ist außer Betrieb – sofort reparieren";
    public const string TextNotOwn = "Diese Ruine gehört einem anderen Clan";

    /// <summary>Can enemies destroy this building completely? All but the town centre and platforms (others stand on them).</summary>
    public static bool Falls(BuildingDef def) => def != null && def.Id != VillageRules.TownCenter && !LevelRules.IsPlatform(def) && !WonderRules.Is(def); // 0.46: the wonder loses a section instead

    /// <summary>Leaves a ruin: village buildings on the ground; walls, gates, towers, paths and decoration just vanish.</summary>
    public static bool LeavesRuin(Building b, BuildingDef def) =>
        b != null && Falls(def) && b.Level == 0 && (def.Defense == null || CastleRules.IsCastle(def)) && /* 0.45: the Burg too */ !WayRules.IsStrip(def) && def.Category is not ("Deko" or "Wege");

    /// <summary>What a rebuild costs.</summary>
    public static List<BuildCost> Cost(BuildingDef def) =>
        (def?.Cost ?? new List<BuildCost>()).Where(c => c != null && c.Amount > 0).Select(c => new BuildCost { Item = c.Item, Amount = (int)Math.Ceiling(c.Amount * RebuildShare) }).ToList();

    /// <summary>The ruin of a building: a copy without contents and orders; 0.43: every upgrade keeps all but its last step.</summary>
    public static Ruin Of(Building b, double now)
    {
        return new Ruin
        {
            At = now,
            Of = new Building
            {
                Def = b.Def, X = b.X, Z = b.Z, Rotation = b.Rotation, Owner = b.Owner, Team = VillageRules.TeamOf(b), Ore = b.Ore, OreShare = b.OreShare, Priority = b.Priority,
                Tier = Combat43Rules.StepDown(b.Tier), StoreLevel = Combat43Rules.StepDown(b.StoreLevel), SpeedLevel = Combat43Rules.StepDown(b.SpeedLevel), FocusLevel = Combat43Rules.StepDown(b.FocusLevel),
            },
        };
    }
}

/// <summary>All ruins of a world (authority and mirror; entities/ruins.json, only written when there are any or were any).</summary>
public sealed class RuinStore
{
    public const string FileName = "ruins.json";
    const int FileVersion = 1;

    readonly Dictionary<long, Ruin> _ruins = new();
    long _next = 1;
    bool _fromFile;

    /// <summary>A ruin was added (true) or is gone (false).</summary>
    public event Action<Ruin, bool> Changed;
    public IReadOnlyCollection<Ruin> All => _ruins.Values;
    public string LastError { get; private set; }

    public Ruin Get(long id) => _ruins.TryGetValue(id, out var r) ? r : null;

    public Ruin Add(Ruin r)
    {
        r.Id = _next++;
        _ruins[r.Id] = r;
        Changed?.Invoke(r, true);
        return r;
    }

    public void Upsert(Ruin r)
    {
        if (r?.Of == null) return;
        _next = Math.Max(_next, r.Id + 1);
        _ruins[r.Id] = r;
        Changed?.Invoke(r, true);
    }

    public bool Remove(long id)
    {
        if (!_ruins.Remove(id, out var r)) return false;
        Changed?.Invoke(r, false);
        return true;
    }

    public void ReplaceAll(IEnumerable<Ruin> ruins)
    {
        foreach (long id in _ruins.Keys.ToList()) Remove(id);
        foreach (var r in ruins ?? Enumerable.Empty<Ruin>())
            if (r?.Of != null) Upsert(r.Clone());
    }

    public List<Ruin> ToData() => _ruins.Values.OrderBy(r => r.Id).Select(r => r.Clone()).ToList();

    /// <summary>The ruin whose footprint holds (x, z), or null.</summary>
    public Ruin At(double x, double z)
    {
        foreach (var r in _ruins.Values)
            if (r.Footprint.DistanceTo(x, z) <= 0) return r;
        return null;
    }

    sealed class FileDto
    {
        public int Version { get; set; }
        public List<Ruin> Ruins { get; set; } = new();
    }

    public void Load(string entitiesFolder)
    {
        LastError = null;
        _ruins.Clear();
        _next = 1;
        string path = string.IsNullOrEmpty(entitiesFolder) ? null : Path.Combine(entitiesFolder, FileName);
        _fromFile = path != null && File.Exists(path);
        if (!_fromFile) return;
        try
        {
            var file = JsonSerializer.Deserialize<FileDto>(GameJson.StripBom(File.ReadAllText(path)), GameJson.Read) ?? throw new InvalidDataException("empty document");
            if (file.Version > FileVersion) throw new InvalidDataException($"version {file.Version} is newer than {FileVersion}");
            ReplaceAll(file.Ruins);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException)
        {
            _ruins.Clear();
            SaveFile.MarkUnreadable(path);
            LastError = $"{FileName}: unreadable, skipped ({e.Message})";
        }
    }

    /// <summary>The file of this save (null = nothing to write: no ruins and no file yet).</summary>
    public SaveFile CaptureSave(string entitiesFolder)
    {
        if (_ruins.Count == 0 && !_fromFile) return null;
        _fromFile = true;
        var file = new FileDto { Version = FileVersion, Ruins = ToData() };
        int count = file.Ruins.Count;
        return new SaveFile(Path.Combine(entitiesFolder, FileName), GameJson.Utf8(JsonSerializer.Serialize(file, GameJson.WriteIndented)),
            tmp =>
            {
                var back = JsonSerializer.Deserialize<FileDto>(File.ReadAllText(tmp), GameJson.Read);
                if (back == null || back.Version != FileVersion || (back.Ruins?.Count ?? 0) != count) throw new InvalidDataException($"{FileName}: content check failed");
            });
    }
}
