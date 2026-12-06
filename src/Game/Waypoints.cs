using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ModularSandbox.Game;

// 0.32 map waypoints ("Wegpunkte").
//
// A waypoint is a named map mark with an icon, an optional colour and a sharing rule. Two kinds:
//  * built: the cheap marker building "Wegpunkt" (building.waypoint, first age, build menu "Wege"). Its waypoint is made
//    by the authority when the building appears and goes when the building goes (demolished, destroyed, merged away).
//  * set on the map (M, Umschalt + Klick) or with "/wegpunkt hier": a waypoint without a building.
// Sharing ("Teilen mit"): Nur ich, Clan (the owner's clan; without a clan the Siedlergemeinschaft), Verbündete (clan and
// allied clans), Alle. Visibility is decided ONLY by this rule on the server, never by distance: a guest gets every
// waypoint it may see at join and on every change (WaypointsEvent), independent of the interest areas. "Nur ich" never
// leaves the server for anybody but the owner. Joining a clan shows its waypoints at once, leaving hides them.
// Editing: the owner; for shared waypoints (not "Nur ich") also every player who controls the waypoint's team
// (TeamRules.CanControl). Saved per world in entities/waypoints.json (missing file = none; worlds before 0.32 load).
public enum WaypointShare
{
    Me = 0,
    Clan = 1,
    Allies = 2,
    All = 3,
}

/// <summary>One waypoint (authority store, client view and save file).</summary>
public sealed class Waypoint
{
    public long Id { get; set; }
    public double X { get; set; }
    public double Z { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Icon id (<see cref="WaypointRules.Icons"/>).</summary>
    public string Icon { get; set; } = WaypointRules.DefaultIcon;
    /// <summary>Colour index (<see cref="WaypointRules.Colors"/>).</summary>
    public int Color { get; set; }
    public WaypointShare Share { get; set; }
    /// <summary>Stable player id of the owner (the one who set or built it).</summary>
    public string Owner { get; set; } = "";
    /// <summary>Display name of the owner when it was last seen (for the window).</summary>
    public string OwnerName { get; set; } = "";
    /// <summary>Team the waypoint belongs to: the marker building's team, else the owner's current team.</summary>
    public int Team { get; set; } = VillageRules.DefaultTeam;
    /// <summary>The marker building (0 = set on the map).</summary>
    public long Building { get; set; }
    /// <summary>Raised by every change (the authority sends a waypoint again when it differs from what a player has).</summary>
    public int Revision { get; set; }

    public Waypoint Clone() => new()
    {
        Id = Id, X = X, Z = Z, Name = Name, Icon = Icon, Color = Color, Share = Share, Owner = Owner, OwnerName = OwnerName,
        Team = Team, Building = Building, Revision = Revision,
    };
}

/// <summary>Waypoints of a world: the authority's store (entities/waypoints.json) or a player's view (what it may see).</summary>
public sealed class WaypointStore
{
    public const string FileName = "waypoints.json";
    const int FileVersion = 1;

    readonly Dictionary<long, Waypoint> _byId = new();
    long _nextId = 1;

    /// <summary>Something changed (view: after every WaypointsEvent; authority: after every rule).</summary>
    public event Action Changed;
    public string LastError { get; private set; }
    public bool FromFile { get; private set; }

    public IReadOnlyCollection<Waypoint> All => _byId.Values;
    public int Count => _byId.Count;
    public Waypoint Get(long id) => _byId.TryGetValue(id, out var w) ? w : null;
    public Waypoint OfBuilding(long building) => building == 0 ? null : _byId.Values.FirstOrDefault(w => w.Building == building);
    public int CountOf(string owner) => string.IsNullOrEmpty(owner) ? 0 : _byId.Values.Count(w => w.Owner == owner);

    /// <summary>Authority: adds a new waypoint with the next id (returns it).</summary>
    public Waypoint Add(Waypoint w)
    {
        w.Id = _nextId++;
        _byId[w.Id] = w;
        return w;
    }

    /// <summary>View: adds or replaces a waypoint as the server sent it.</summary>
    public void Upsert(Waypoint w)
    {
        if (w == null || w.Id <= 0) return;
        _byId[w.Id] = w.Clone();
        _nextId = Math.Max(_nextId, w.Id + 1);
    }

    public bool Remove(long id) => _byId.Remove(id);

    public void Clear() => _byId.Clear();

    /// <summary>View: one WaypointsEvent (full = replace everything).</summary>
    public void Apply(bool full, IEnumerable<Waypoint> upserts, IEnumerable<long> removed)
    {
        if (full) _byId.Clear();
        foreach (long id in removed ?? Enumerable.Empty<long>()) _byId.Remove(id);
        foreach (var w in upserts ?? Enumerable.Empty<Waypoint>()) Upsert(w);
        Changed?.Invoke();
    }

    public void Raise() => Changed?.Invoke();

    sealed class FileDto
    {
        public int Version { get; set; }
        public long NextId { get; set; }
        public List<Waypoint> Waypoints { get; set; } = new();
    }

    /// <summary>Loads entities/waypoints.json (missing file = no waypoints; worlds before 0.32).</summary>
    public void Load(string entitiesFolder)
    {
        FromFile = false;
        LastError = null;
        _byId.Clear();
        _nextId = 1;
        if (string.IsNullOrEmpty(entitiesFolder)) return;
        string path = Path.Combine(entitiesFolder, FileName);
        if (!File.Exists(path)) return;
        try
        {
            var file = JsonSerializer.Deserialize<FileDto>(GameJson.StripBom(File.ReadAllText(path)), GameJson.Read)
                       ?? throw new InvalidDataException("empty document");
            if (file.Version > FileVersion) throw new InvalidDataException($"version {file.Version} is newer than {FileVersion}");
            foreach (var w in file.Waypoints ?? new List<Waypoint>())
            {
                if (w == null || w.Id <= 0 || !double.IsFinite(w.X) || !double.IsFinite(w.Z)) continue;
                var c = w.Clone();
                c.Name = WaypointRules.CleanName(c.Name);
                if (c.Name.Length == 0) c.Name = WaypointRules.DefaultName;
                c.Icon = WaypointRules.CleanIcon(c.Icon);
                c.Color = WaypointRules.CleanColor(c.Color);
                if (!Enum.IsDefined(c.Share)) c.Share = WaypointShare.Me;
                _byId[c.Id] = c;
            }
            _nextId = Math.Max(file.NextId, _byId.Count == 0 ? 1 : _byId.Keys.Max() + 1);
            FromFile = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException)
        {
            _byId.Clear();
            _nextId = 1;
            LastError = $"{FileName}: unreadable, skipped ({e.Message})";
        }
    }

    /// <summary>
    /// Async save (0.20 pattern): entities/waypoints.json serialised now (main thread; small), written by the SaveWriter.
    /// Null when there is nothing to keep (worlds without waypoints get no file).
    /// </summary>
    public SaveFile CaptureSave(string entitiesFolder)
    {
        if (string.IsNullOrEmpty(entitiesFolder)) throw new ArgumentException("no entities folder given");
        string path = Path.Combine(entitiesFolder, FileName);
        if (_byId.Count == 0 && !File.Exists(path)) return null;
        var file = new FileDto { Version = FileVersion, NextId = _nextId, Waypoints = _byId.Values.OrderBy(w => w.Id).Select(w => w.Clone()).ToList() };
        int count = file.Waypoints.Count;
        string json = JsonSerializer.Serialize(file, GameJson.WriteIndented);
        return new SaveFile(path, GameJson.Utf8(json), tmp =>
        {
            var back = JsonSerializer.Deserialize<FileDto>(File.ReadAllText(tmp), GameJson.Read);
            if (back == null || back.Version != FileVersion || (back.Waypoints?.Count ?? 0) != count)
                throw new InvalidDataException("validation of the written waypoints file failed");
        });
    }

    /// <summary>Writes entities/waypoints.json now (only when there is something to keep); problems go to LastError.</summary>
    public void Save(string entitiesFolder)
    {
        LastError = null;
        if (string.IsNullOrEmpty(entitiesFolder)) return;
        try
        {
            var f = CaptureSave(entitiesFolder);
            if (f == null) return;
            Directory.CreateDirectory(entitiesFolder);
            f.WriteNow();
            f.Written?.Invoke();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException or ArgumentException)
        {
            LastError = $"{FileName}: not saved ({e.Message})";
        }
    }
}

/// <summary>Rules and German texts of waypoints (authority, UI, tests).</summary>
public static class WaypointRules
{
    /// <summary>The marker building.</summary>
    public const string Marker = "building.waypoint";
    public const int MaxPerPlayer = 100;
    public const int MaxNameLength = 32;
    public const string DefaultName = "Wegpunkt";
    public const string DefaultIcon = "flag";

    public const string TextLimit = "Du hast schon 100 Wegpunkte – lösche zuerst einen alten";
    public const string TextNotYours = "Diesen Wegpunkt darf nur sein Besitzer ändern (geteilte auch sein Clan)";
    public const string TextGone = "Diesen Wegpunkt gibt es nicht mehr";
    public const string TextBuilt = "Ein gebauter Wegpunkt verschwindet, wenn du den Wegpunkt-Pfosten abreißt";
    public const string TextBadPlace = "Dort kann kein Wegpunkt stehen";

    /// <summary>Icon ids and German names (the order of the icon picker).</summary>
    public static readonly IReadOnlyList<(string Id, string Name)> Icons = new[]
    {
        ("flag", "Fahne"), ("house", "Haus"), ("cave", "Höhle"), ("ore", "Erz"), ("danger", "Gefahr"), ("star", "Stern"),
        ("treasure", "Schatz"), ("camp", "Lager"), ("gate", "Tor"), ("tree", "Baum"), ("water", "Wasser"),
    };

    /// <summary>Colour names and RGB (0..1) of the colour picker; index 0 is the default.</summary>
    public static readonly IReadOnlyList<(string Name, float R, float G, float B)> Colors = new[]
    {
        ("Gold", 0.96f, 0.78f, 0.25f), ("Rot", 0.90f, 0.30f, 0.26f), ("Blau", 0.35f, 0.60f, 0.95f), ("Grün", 0.40f, 0.82f, 0.38f),
        ("Violett", 0.72f, 0.48f, 0.92f), ("Weiß", 0.94f, 0.94f, 0.92f), ("Orange", 0.98f, 0.58f, 0.18f), ("Türkis", 0.30f, 0.85f, 0.80f),
    };

    public static readonly IReadOnlyList<WaypointShare> Shares = new[] { WaypointShare.Me, WaypointShare.Clan, WaypointShare.Allies, WaypointShare.All };

    public static bool IsMarker(BuildingDef def) => def?.Id == Marker;
    public static bool IsMarker(string defId) => defId == Marker;

    /// <summary>"Nur ich", "Clan", "Verbündete", "Alle".</summary>
    public static string ShareText(WaypointShare s) => s switch
    {
        WaypointShare.Clan => "Clan",
        WaypointShare.Allies => "Verbündete",
        WaypointShare.All => "Alle",
        _ => "Nur ich",
    };

    /// <summary>Multi-line German tooltip of a sharing choice.</summary>
    public static string ShareTooltip(WaypointShare s) => s switch
    {
        WaypointShare.Clan => "Teilen mit: Clan\nAlle Mitglieder deines Clans sehen den Wegpunkt auf Karte und Kompass –\nauch wer später beitritt. Ohne Clan: die ganze Siedlergemeinschaft.\nClanmitglieder dürfen ihn auch ändern.",
        WaypointShare.Allies => "Teilen mit: Verbündete\nDein Clan und alle verbündeten Clans sehen den Wegpunkt.\nEndet ein Bündnis, verschwindet er bei ihnen wieder.",
        WaypointShare.All => "Teilen mit: Alle\nJeder Spieler auf dem Server sieht den Wegpunkt,\nauch wer erst später dazukommt.",
        _ => "Teilen mit: Nur ich\nNur du siehst den Wegpunkt. Er wird an niemanden sonst gesendet.",
    };

    /// <summary>Log key ("me", "clan", "allies", "all").</summary>
    public static string ShareKey(WaypointShare s) => s switch
    {
        WaypointShare.Clan => "clan",
        WaypointShare.Allies => "allies",
        WaypointShare.All => "all",
        _ => "me",
    };

    /// <summary>Parses "nur-ich"/"ich"/"me", "clan", "verbündete"/"allies", "alle"/"all"; null = unknown.</summary>
    public static WaypointShare? ParseShare(string s) => (s ?? "").Trim().ToLowerInvariant() switch
    {
        "me" or "ich" or "nur-ich" or "nurich" or "privat" => WaypointShare.Me,
        "clan" or "team" => WaypointShare.Clan,
        "allies" or "verbündete" or "verbuendete" or "bund" => WaypointShare.Allies,
        "all" or "alle" => WaypointShare.All,
        _ => null,
    };

    public static string IconName(string icon) => Icons.FirstOrDefault(i => i.Id == icon).Name ?? "Fahne";

    public static string CleanIcon(string icon) => Icons.Any(i => i.Id == icon) ? icon : DefaultIcon;

    public static int CleanColor(int color) => color >= 0 && color < Colors.Count ? color : 0;

    /// <summary>Trimmed name without control characters and line breaks, at most <see cref="MaxNameLength"/> characters ("" = empty).</summary>
    public static string CleanName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var chars = name.Select(c => char.IsControl(c) || char.IsSurrogate(c) || c is '​' or '‎' or '‏' or '‮' ? ' ' : c).ToArray();
        string s = string.Join(' ', new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return s.Length > MaxNameLength ? s[..MaxNameLength].TrimEnd() : s;
    }

    /// <summary>
    /// May a player (stable id <paramref name="viewer"/>, team <paramref name="viewerTeam"/>) see the waypoint?
    /// Only the sharing rule decides (never the distance). <paramref name="allied"/>(a, b): are teams a and b allied?
    /// </summary>
    public static bool CanSee(Waypoint w, string viewer, int viewerTeam, Func<int, int, bool> allied = null)
    {
        if (w == null) return false;
        if (!string.IsNullOrEmpty(viewer) && w.Owner == viewer) return true;
        return w.Share switch
        {
            WaypointShare.All => true,
            WaypointShare.Clan => viewerTeam == w.Team,
            WaypointShare.Allies => viewerTeam == w.Team || (allied?.Invoke(viewerTeam, w.Team) ?? false),
            _ => false,
        };
    }

    /// <summary>
    /// May the player change or remove the waypoint? The owner always; a shared waypoint (not "Nur ich") also everybody
    /// who controls its team (<paramref name="controlsTeam"/> = TeamRules.CanControl for the waypoint's team).
    /// </summary>
    public static bool CanEdit(Waypoint w, string actor, bool controlsTeam)
    {
        if (w == null) return false;
        if (!string.IsNullOrEmpty(actor) && w.Owner == actor) return true;
        return w.Share != WaypointShare.Me && controlsTeam;
    }

    /// <summary>"Wegpunkt 3": the next free default name of an owner.</summary>
    public static string NextDefaultName(IEnumerable<Waypoint> all, string owner)
    {
        var names = new HashSet<string>((all ?? Enumerable.Empty<Waypoint>()).Where(w => w.Owner == owner).Select(w => w.Name), StringComparer.OrdinalIgnoreCase);
        if (!names.Contains(DefaultName)) return DefaultName;
        for (int i = 2; ; i++)
            if (!names.Contains($"{DefaultName} {i}")) return $"{DefaultName} {i}";
    }

    /// <summary>"Lager Nord (Lager, Alle) · 120 m" for lists.</summary>
    public static string Describe(Waypoint w, double? distance = null) =>
        w == null ? "" : $"{w.Name} ({IconName(w.Icon)}, {ShareText(w.Share)})" + (distance is { } d ? $" · {Math.Round(d):0} m" : "");

    /// <summary>Compass direction in German ("N", "NO", "O" …) from (dx, dz) (north = −Z).</summary>
    public static string Direction(double dx, double dz)
    {
        if (Math.Abs(dx) < 1e-6 && Math.Abs(dz) < 1e-6) return "hier";
        double a = Math.Atan2(dx, -dz) * 180 / Math.PI;
        if (a < 0) a += 360;
        string[] names = { "N", "NO", "O", "SO", "S", "SW", "W", "NW" };
        return names[(int)Math.Round(a / 45) % 8];
    }
}
