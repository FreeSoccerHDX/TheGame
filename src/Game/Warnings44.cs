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
    /// <summary>Clicked, or old enough to stand only in the history.</summary>
    public bool Read { get; set; }
    /// <summary>0.49: simulated seconds a lasting state was last seen (<see cref="WarningLog.Keep"/>).</summary>
    public double Seen { get; set; }
    public bool HasPlace => double.IsFinite(X) && double.IsFinite(Z);
    /// <summary>"Lager voll (3×)".</summary>
    public string Label => Count > 1 ? $"{Text} ({Count}×)" : Text;
}

/// <summary>
/// 0.44: the history of the warning column, newest first and at most <see cref="MaxEntries"/> lines. The same warning
/// (kind and text) again within its merge time moves its line to the top and counts up instead of adding a line, so a
/// long attack or a store that stays full does not flood the column. Read state: a line is unread until it is clicked,
/// the whole list is opened (<see cref="MarkAllRead"/>) or, 0.49, nothing repeated it for a minute (<see cref="Expire"/>).
/// A lasting state (<see cref="WarningRules.IsState"/>) stays as long as it lasts and leaves when it is solved
/// (<see cref="Keep"/>). Client only, no shared state.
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
        entry.Time = entry.Seen = now;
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

    /// <summary>0.49: events nobody repeated for <see cref="WarningRules.ShownSeconds"/> go to the history (read).</summary>
    public void Expire(double now)
    {
        foreach (var e in _entries)
            if (!e.Read && !WarningRules.IsState(e.Kind) && now - e.Time >= WarningRules.ShownSeconds) { e.Read = true; Version++; }
    }

    /// <summary>
    /// 0.49: lines of states that are over disappear. <paramref name="lasting"/>: the states of now (kind and text; an empty
    /// text = the kind's one line, whatever it says). A state counts as over after <see cref="WarningRules.SolvedAfter"/>
    /// seconds without it (workers try again in between).
    /// </summary>
    public void Keep(ISet<(string Kind, string Text)> lasting, double now)
    {
        foreach (var e in _entries)
            if (WarningRules.IsState(e.Kind) && (lasting.Contains((e.Kind, e.Text)) || lasting.Contains((e.Kind, "")))) e.Seen = now;
        if (_entries.RemoveAll(e => WarningRules.IsState(e.Kind) && now - e.Seen >= WarningRules.SolvedAfter) > 0) Version++;
    }

    /// <summary>0.49: the same kind was told within the last <paramref name="seconds"/> (a notice about it says nothing new).</summary>
    public bool Told(string kind, double now, double seconds) => _entries.Any(e => e.Kind == kind && now - e.Time <= seconds);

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

/// <summary>0.54: how bad a warning is, worst first; each has its own symbol (HudNotices54.cs).</summary>
public enum WarningLevel
{
    /// <summary>Somebody attacks (red).</summary>
    Attack,
    /// <summary>Something is lost (amber).</summary>
    Loss,
    /// <summary>Something stands still or waits (neutral).</summary>
    Hint,
}

/// <summary>0.44: kinds and German texts of the warning column; which worker wait reasons become a warning.</summary>
public static class WarningRules
{
    public const string KindRaid = "raid", KindAttack = "attack", KindDestroyed = "destroyed", KindFallen = "fallen",
        KindNoWay = "noway", KindStoreFull = "storefull", KindHunger = "hunger", KindPower = "power", // 0.46: power
        KindTownCentre = "towncentre"; // 0.49

    public const string Title = "Warnungen";
    /// <summary>Seconds the worker states merge (they come and go often; one line per few minutes is enough).</summary>
    public const double WorkerMergeSeconds = 180;

    /// <summary>0.49: seconds an event line stays without a repeat, then it stands only in the history.</summary>
    public const double ShownSeconds = 60;
    /// <summary>0.49: seconds without a state until its line goes.</summary>
    public const double SolvedAfter = 5;

    /// <summary>0.49: a state that lasts until it is solved (its line leaves by itself then); the rest are events.</summary>
    public static bool IsState(string kind) => kind is KindNoWay or KindStoreFull or KindHunger or KindPower or KindTownCentre;

    /// <summary>Seconds within which a notice of the server repeats what the client already told from the hit itself.</summary>
    public static double ToldSeconds(string kind) => kind == KindAttack ? WarningLog.MergeSeconds : kind is KindDestroyed or KindFallen ? 5 : 0;

    public static string TextRaid(string wind, string size) =>
        $"Überfall aus {(string.IsNullOrWhiteSpace(wind) ? "unbekannter Richtung" : wind)}" + (string.IsNullOrWhiteSpace(size) ? "" : $" – {size}");
    public static string TextAttacked(string building) => $"{building} wird angegriffen";
    public static string TextDestroyed(string building) => $"{building} zerstört";
    public static string TextFallen(string unit) => $"{unit} gefallen";
    public const string TextNoWay = "Arbeiter finden keinen Weg";
    public const string TextNoStore = "Arbeiter erreichen kein Lager";
    public const string TextStoreFull = "Lager voll, Arbeiter warten";
    public const string TextHunger = "Arbeiter hungern, kein Essen da";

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

    /// <summary>0.54: the level of a kind.</summary>
    public static WarningLevel LevelOf(string kind) => kind switch
    {
        KindRaid or KindAttack => WarningLevel.Attack,
        KindDestroyed or KindFallen or KindTownCentre => WarningLevel.Loss,
        _ => WarningLevel.Hint,
    };

    /// <summary>Kinds that end a fast forward at once (FastForward51.cs).</summary>
    public static bool IsDanger(string kind) => kind is KindRaid or KindAttack or KindDestroyed or KindFallen or KindTownCentre;
}
