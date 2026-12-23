using System;
using System.Collections.Generic;
using System.Linq;

namespace Gnomeworks.Game;

/// <summary>0.44: one line of the warning column (WarningColumn44): what happened, where, when and how often.</summary>
public sealed class WarningEntry
{
    public long Id { get; init; }
    /// <summary>Kind of warning (<see cref="WarningRules"/>.Kind…); with the text it decides which lines merge.</summary>
    public string Kind { get; init; } = "";
    public string Text { get; set; } = "";
    /// <summary>Place of the warning in world metres (NaN = none: no jump).</summary>
    public double X { get; set; } = double.NaN;
    public double Z { get; set; } = double.NaN;
    /// <summary>A unit the jump follows while it still exists (0 = none; else the place).</summary>
    public long Unit { get; set; }
    /// <summary>Simulated seconds of the last occurrence (merging; no wall clock).</summary>
    public double Time { get; set; }
    /// <summary>In-game clock text of the last occurrence ("08:12"; may be empty).</summary>
    public string Clock { get; set; } = "";
    /// <summary>How often it happened while merged (1 = once).</summary>
    public int Count { get; set; } = 1;
    public bool Read { get; set; }
    public bool HasPlace => double.IsFinite(X) && double.IsFinite(Z);
    /// <summary>"Lager voll (3×)".</summary>
    public string Label => Count > 1 ? $"{Text} ({Count}×)" : Text;
}

/// <summary>
/// 0.44: the history of the warning column, newest first and at most <see cref="MaxEntries"/> lines. The same warning
/// (kind and text) again within its merge time moves its line to the top and counts up instead of adding a line, so a
/// long attack or a store that stays full does not flood the column. Read state: a line is unread until it is clicked
/// or the whole list is opened (<see cref="MarkAllRead"/>). Client only, no shared state.
/// </summary>
public sealed class WarningLog
{
    public const int MaxEntries = 30;
    /// <summary>Default seconds within which the same warning merges into its line.</summary>
    public const double MergeSeconds = 30;

    readonly List<WarningEntry> _entries = new();
    long _nextId = 1;

    /// <summary>Newest first.</summary>
    public IReadOnlyList<WarningEntry> Entries => _entries;
    public int Unread => _entries.Count(e => !e.Read);
    /// <summary>Counts every change (the column rebuilds when it moved).</summary>
    public int Version { get; private set; }

    /// <summary>Adds (or merges) a warning; returns its line. Empty texts are ignored (null).</summary>
    public WarningEntry Add(string kind, string text, double now, double x = double.NaN, double z = double.NaN, long unit = 0,
        string clock = "", double merge = MergeSeconds)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        kind ??= "";
        if (!double.IsFinite(now)) now = 0;
        int i = _entries.FindIndex(e => e.Kind == kind && e.Text == text);
        WarningEntry entry;
        if (i >= 0 && now - _entries[i].Time <= merge)
        {
            entry = _entries[i];
            _entries.RemoveAt(i);
            entry.Count++;
            entry.Read = false;
        }
        else entry = new WarningEntry { Id = _nextId++, Kind = kind, Text = text };
        entry.Time = now;
        entry.Clock = clock ?? "";
        if (double.IsFinite(x) && double.IsFinite(z)) { entry.X = x; entry.Z = z; }
        if (unit != 0) entry.Unit = unit;
        _entries.Insert(0, entry);
        if (_entries.Count > MaxEntries) _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);
        Version++;
        return entry;
    }

    /// <summary>
    /// 0.46: the one line of a lasting state (kind only): its text and place are updated in place. <paramref name="raise"/>:
    /// it happened (again), the line comes to the top unread, or a new one starts when the player has none.
    /// </summary>
    public WarningEntry Standing(string kind, string text, double now, bool raise, double x, double z, string clock = "")
    {
        int i = _entries.FindIndex(e => e.Kind == kind);
        if (i < 0) return raise ? Add(kind, text, now, x, z, clock: clock) : null;
        var entry = _entries[i];
        if (!raise && entry.Text == text) return entry;
        entry.Text = text;
        if (double.IsFinite(x) && double.IsFinite(z)) (entry.X, entry.Z) = (x, z);
        if (raise)
        {
            (entry.Time, entry.Clock, entry.Read) = (double.IsFinite(now) ? now : 0, clock ?? "", false);
            _entries.RemoveAt(i);
            _entries.Insert(0, entry);
        }
        Version++;
        return entry;
    }

    public WarningEntry Get(long id) => _entries.FirstOrDefault(e => e.Id == id);

    public void MarkRead(long id)
    {
        if (Get(id) is { Read: false } e) { e.Read = true; Version++; }
    }

    public void MarkAllRead()
    {
        bool any = false;
        foreach (var e in _entries) if (!e.Read) { e.Read = true; any = true; }
        if (any) Version++;
    }

    public void Clear()
    {
        if (_entries.Count == 0) return;
        _entries.Clear();
        Version++;
    }
}

/// <summary>0.44: kinds and German texts of the warning column; which worker wait reasons become a warning.</summary>
public static class WarningRules
{
    public const string KindRaid = "raid", KindAttack = "attack", KindDestroyed = "destroyed", KindFallen = "fallen",
        KindNoWay = "noway", KindStoreFull = "storefull", KindHunger = "hunger", KindPower = "power"; // 0.46: power

    public const string Title = "Warnungen";
    /// <summary>Seconds the worker states merge (they come and go often; one line per few minutes is enough).</summary>
    public const double WorkerMergeSeconds = 180;

    public static string TextRaid(string wind, string size) =>
        $"Überfall aus {(string.IsNullOrWhiteSpace(wind) ? "unbekannter Richtung" : wind)} angekündigt" + (string.IsNullOrWhiteSpace(size) ? "" : $" – {size}");
    public static string TextAttacked(string building) => $"{building} wird angegriffen";
    public static string TextDestroyed(string building) => $"{building} zerstört";
    public static string TextFallen(string unit) => $"{unit} gefallen";
    public const string TextNoWay = "Arbeiter kommen nicht hin – kein Weg";
    public const string TextNoStore = "Arbeiter erreichen kein Lager";
    public const string TextStoreFull = "Lager voll – Arbeiter warten";
    public const string TextHunger = "Arbeiter hungern – im Dorf gibt es nichts zu essen";

    /// <summary>0.46: "Kein Strom: Fabrik steht still" / "Zu wenig Strom: 5 Gebäude stehen still".</summary>
    public static string TextPower(bool shortage, int count, string name) =>
        $"{(shortage ? PowerNeedRules.TextShortage : PowerNeedRules.TextNoPower)}: " + (count == 1 ? $"{name ?? "Gebäude"} steht still" : $"{count} Gebäude stehen still");

    /// <summary>The warning (kind, text) for a worker's wait reason (WaitReasons), or null when it is none.</summary>
    public static (string Kind, string Text)? ForWaitReason(string reason) => reason switch
    {
        WaitReasons.NoWay or WaitReasons.NoWayToTree => (KindNoWay, TextNoWay),
        WaitReasons.NoDropOff => (KindNoWay, TextNoStore),
        WaitReasons.StoreFull or WaitReasons.OutputFull => (KindStoreFull, TextStoreFull),
        WaitReasons.Starving => (KindHunger, TextHunger),
        _ => null,
    };

    /// <summary>Danger lines (red) against the rest (yellow).</summary>
    public static bool IsDanger(string kind) => kind is KindRaid or KindAttack or KindDestroyed or KindFallen;
}
