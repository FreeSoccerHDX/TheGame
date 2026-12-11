using System;
using System.Collections.Generic;
using System.Linq;

namespace ModularSandbox.Game;

// 0.36 store history (playtest: "Lager-Verlaufs-Graph, Stufe Handwerk"): after the research "Lagerbuch" (tech.stock_history,
// age "Handwerk", town centre) the town centre window shows, for any ware of the stockpile, its amount over the last 5, 10
// or 60 minutes as a curve. The authority keeps a ring buffer per team: one sample every SampleSeconds of every stockpile
// key (items and "village.food" = Nahrung), at most MaxSamples (60 minutes). The buffer is not saved: after loading a
// world the curve starts again. Clients ask for one ware and window (StockHistoryCommand) and get the series back
// (StockHistoryEvent, only to the asking player); every member of a clan asks for the clan's (team's) stockpile.
// The authority side is src/Net/GameAuthority.StockHistory.cs. Godot-free (also compiled into CoreTests).

/// <summary>Numbers and texts of the store history.</summary>
public static class StockHistoryRules
{
    public const string Tech = "tech.stock_history";
    /// <summary>Seconds between two samples.</summary>
    public const int SampleSeconds = 10;
    /// <summary>Samples kept per ware: 60 minutes.</summary>
    public const int MaxSamples = 60 * 60 / SampleSeconds;
    /// <summary>The windows the player can choose (minutes).</summary>
    public static readonly int[] Windows = { 5, 10, 60 };
    public const string TextLocked = "Der Lager-Verlauf braucht die Forschung „Lagerbuch“ (Zeitalter Handwerk, Dorfzentrum)";

    /// <summary>A window clamped to the known ones (unknown = 5 minutes).</summary>
    public static int Window(int minutes) => Windows.Contains(minutes) ? minutes : Windows[0];

    /// <summary>Samples in a window of <paramref name="minutes"/>.</summary>
    public static int SamplesIn(int minutes) => Math.Clamp(Window(minutes) * 60 / SampleSeconds, 1, MaxSamples);

    /// <summary>True when the team researched "Lagerbuch".</summary>
    public static bool Unlocked(TechTeamData t) => t?.Has(Tech) == true;

    /// <summary>"Holz: 120 (vor 10 min: 80, +40)" – summary line under the curve.</summary>
    public static string Summary(string name, IReadOnlyList<int> values, int minutes)
    {
        if (values == null || values.Count == 0) return $"{name}: noch keine Werte – alle {SampleSeconds} s kommt einer dazu";
        int now = values[^1], first = values[0];
        int diff = now - first;
        string span = values.Count >= SamplesIn(minutes) ? $"vor {Window(minutes)} min" : $"vor {Math.Max(1, (values.Count - 1) * SampleSeconds / 60.0):0.#} min".Replace('.', ',');
        return $"{name}: {now} (Minimum {values.Min()}, Maximum {values.Max()}; {span}: {first}, {(diff >= 0 ? "+" : "−")}{Math.Abs(diff)})";
    }
}

/// <summary>The samples of one team: a ring of the last <see cref="StockHistoryRules.MaxSamples"/> stock counts per key.</summary>
public sealed class StockHistoryBuffer
{
    readonly Dictionary<string, int[]> _series = new(StringComparer.Ordinal);
    int _head; // index of the next sample
    int _count; // samples taken so far (at most MaxSamples)

    public int Count => _count;
    public IEnumerable<string> Keys => _series.Keys;

    /// <summary>Takes one sample: the counts of every key (keys missing now count as 0; new keys start at 0 in the past).</summary>
    public void Record(IEnumerable<KeyValuePair<string, int>> counts)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var kv in counts ?? Enumerable.Empty<KeyValuePair<string, int>>())
        {
            if (kv.Key == null || !seen.Add(kv.Key)) continue;
            if (!_series.TryGetValue(kv.Key, out var ring)) _series[kv.Key] = ring = new int[StockHistoryRules.MaxSamples];
            ring[_head] = Math.Max(0, kv.Value);
        }
        foreach (var (key, ring) in _series)
            if (!seen.Contains(key)) ring[_head] = 0;
        _head = (_head + 1) % StockHistoryRules.MaxSamples;
        _count = Math.Min(_count + 1, StockHistoryRules.MaxSamples);
    }

    /// <summary>The samples of a key in a window, oldest first (empty for an unknown key or before the first sample).</summary>
    public List<int> Series(string key, int minutes)
    {
        var list = new List<int>();
        if (key == null || !_series.TryGetValue(key, out var ring)) return list;
        int n = Math.Min(_count, StockHistoryRules.SamplesIn(minutes));
        for (int i = n; i >= 1; i--) list.Add(ring[((_head - i) % StockHistoryRules.MaxSamples + StockHistoryRules.MaxSamples) % StockHistoryRules.MaxSamples]);
        return list;
    }
}
