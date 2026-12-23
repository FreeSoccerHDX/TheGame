using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

// 0.49 (exploring 4): a cave must be found before the map shows it. The authority keeps per clan which caves its heroes,
// workers and soldiers have come near (CaveFinds, saved in entities/caves.json as "finds"), and the one cave its map hints
// at with a "?" so there is always a place to walk to. Every player gets the finds of his own clan only (CaveFindsEvent),
// a game shows them from CaveKnown (map, mouths). GameAuthority.CaveFinds49.cs scans and sends.

/// <summary>data/caves.json "find": how near someone must come to a cave mouth to find it.</summary>
public sealed class CaveFindDef
{
    /// <summary>Distance (m) at which a hero finds a mouth.</summary>
    public double HeroRadius { get; set; } = 110;
    /// <summary>Distance (m) at which a worker or soldier finds one.</summary>
    public double CrewRadius { get; set; } = 60;
}

/// <summary>What one clan knows about the caves (saved in entities/caves.json; missing in worlds before 0.49).</summary>
public sealed class CaveFindData
{
    public int Team { get; set; }
    public List<int> Found { get; set; } = new();
    /// <summary>The cave the map marks with "?" (-1 = none).</summary>
    public int Hint { get; set; } = -1;
}

/// <summary>The found caves of every clan (authority side).</summary>
public sealed class CaveFinds
{
    sealed class Clan
    {
        public readonly SortedSet<int> Found = new();
        public int Hint = -1;
        public int Version = 1;
    }

    readonly Dictionary<int, Clan> _clans = new();
    int _merges;

    /// <summary>The file had finds, or the caves of an older world were taken over (<see cref="CaveFindRules.TakeOver"/>).</summary>
    public bool Ready { get; set; }

    Clan Of(int team)
    {
        if (!_clans.TryGetValue(team, out var c)) _clans[team] = c = new Clan { Version = ++_merges * 100000 + 1 };
        return c;
    }

    public bool Has(int team, int cave) => _clans.TryGetValue(team, out var c) && c.Found.Contains(cave);
    public IReadOnlyCollection<int> Found(int team) => _clans.TryGetValue(team, out var c) ? c.Found : Array.Empty<int>();
    public int Hint(int team) => _clans.TryGetValue(team, out var c) ? c.Hint : -1;
    /// <summary>Changes with every find and hint of the clan (0 = knows nothing).</summary>
    public int Version(int team) => _clans.TryGetValue(team, out var c) ? c.Version : 0;

    /// <summary>The clan finds a cave; false if it knew it. A found cave is no hint any more.</summary>
    public bool Add(int team, int cave)
    {
        var c = Of(team);
        if (!c.Found.Add(cave)) return false;
        if (c.Hint == cave) c.Hint = -1;
        c.Version++;
        return true;
    }

    public void SetHint(int team, int cave)
    {
        var c = Of(team);
        if (c.Hint == cave) return;
        c.Hint = cave;
        c.Version++;
    }

    /// <summary>The clan <paramref name="from"/> ends and leaves what it knows to <paramref name="to"/> (as OreExplored.Merge).</summary>
    public void Merge(int from, int to)
    {
        if (from == to || !_clans.Remove(from, out var gone)) return;
        foreach (int cave in gone.Found) Add(to, cave);
    }

    public void Clear()
    {
        _clans.Clear();
        Ready = false;
    }

    public List<CaveFindData> ToData() => _clans.OrderBy(c => c.Key)
        .Select(c => new CaveFindData { Team = c.Key, Found = c.Value.Found.ToList(), Hint = c.Value.Hint }).ToList();

    /// <summary>Takes the saved finds (null = a world from before 0.49: not <see cref="Ready"/>).</summary>
    public void LoadData(List<CaveFindData> data)
    {
        Clear();
        if (data == null) return;
        Ready = true;
        foreach (var d in data.Where(d => d != null))
        {
            var c = Of(d.Team);
            c.Found.UnionWith(d.Found ?? new List<int>());
            c.Hint = c.Found.Contains(d.Hint) ? -1 : d.Hint;
        }
    }
}

/// <summary>What the own clan knows about the caves, as the server told it (every game; WorldSession.CavesKnown).</summary>
public sealed class CaveKnown
{
    readonly HashSet<int> _found = new();

    /// <summary>The cave marked with "?" (-1 = none).</summary>
    public int Hint { get; private set; } = -1;
    public IReadOnlyCollection<int> Found => _found;
    /// <summary>Lists received (tests).</summary>
    public int Received { get; private set; }
    public event Action Changed;

    public bool Has(int cave) => _found.Contains(cave);

    /// <summary>Takes the server's list; returns the caves that are new in it (none with <paramref name="reset"/>: joined or changed clan).</summary>
    public List<int> Take(bool reset, IEnumerable<int> found, int hint)
    {
        var list = (found ?? Enumerable.Empty<int>()).ToList();
        var fresh = reset ? new List<int>() : list.Where(id => !_found.Contains(id)).ToList();
        _found.Clear();
        _found.UnionWith(list);
        Hint = hint;
        Received++;
        Changed?.Invoke();
        return fresh;
    }
}

/// <summary>Rules and texts of finding caves.</summary>
public static class CaveFindRules
{
    /// <summary>Game seconds between two looks around.</summary>
    public const double ScanSeconds = 1;
    /// <summary>Name of a cave nobody of the clan has found (mouth, tooltip).</summary>
    public const string TextUnknown = "Unbekannte Höhle";
    /// <summary>Tooltip and label of the "?" on the map.</summary>
    public const string TextHint = "? – hier soll eine Höhle sein";

    public static string FoundText(CaveSite site) => $"Höhle entdeckt: {site.Name} · {CaveRules.LevelText(site.Level)}";

    /// <summary>Name, level and state of a found cave; an unknown one says so.</summary>
    public static string Label(CaveSite site, CaveState state, CaveKnown known) =>
        site != null && known != null && !known.Has(site.Id) ? TextUnknown : CaveRules.Label(site, state);

    static double Away(CaveSite s, double x, double z) => Math.Sqrt((s.EntranceX - x) * (s.EntranceX - x) + (s.EntranceZ - z) * (s.EntranceZ - z));

    /// <summary>The next cave to hint at: the unfound one nearest to (x, z), or -1.</summary>
    public static int NextHint(IEnumerable<CaveSite> open, Func<int, bool> found, double x, double z) =>
        open.Where(s => !found(s.Id)).OrderBy(s => Away(s, x, z)).ThenBy(s => s.Id).Select(s => s.Id).DefaultIfEmpty(-1).First();

    /// <summary>
    /// A world from before 0.49 opens: a clan knows the caves whose mouth lies in the area it has explored; a cave somebody was
    /// in that lies in nobody's explored area (worlds before 0.45 kept none) is known to every clan.
    /// </summary>
    public static void TakeOver(CaveFinds finds, IEnumerable<CaveSite> open, CaveStore states, OreExplored explored, IEnumerable<int> teams)
    {
        if (finds.Ready) return;
        finds.Ready = true;
        var all = teams.Distinct().ToList();
        foreach (var s in open)
        {
            var knows = all.Where(t => explored?.IsExplored(t, s.EntranceX, s.EntranceZ) == true).ToList();
            if (knows.Count == 0 && (states?.Get(s.Id)?.Visited == true || states?.Maps.AnyOf(s.Id) == true)) knows = all;
            foreach (int t in knows) finds.Add(t, s.Id);
        }
    }

    /// <summary>
    /// The cave a rumour leads to (event "revealCave"): the unfound one nearest to (x, z), else the nearest whose guardian
    /// lives, else the nearest.
    /// </summary>
    public static CaveSite Rumour(IEnumerable<CaveSite> open, Func<int, bool> found, CaveStore states, double x, double z) =>
        open.OrderBy(s => (states?.Get(s.Id)?.Cleared == true ? 2 : 0) + (found(s.Id) ? 1 : 0)).ThenBy(s => Away(s, x, z)).FirstOrDefault();
}
