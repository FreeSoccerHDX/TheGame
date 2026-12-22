using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Gnomeworks.Game;

/// <summary>
/// 0.15 in-game performance profiler (Godot-free). Two channels: <see cref="Frame"/> (one sample per
/// rendered frame) and <see cref="Tick"/> (one sample per authority tick). Code marks named
/// sections with <c>using var _ = Profiler.Scope("terrain");</c>; inside an authority tick
/// (<see cref="BeginTick"/>) scopes go to the tick channel. While <see cref="Enabled"/> is false a
/// scope is one static bool check and returns an empty struct (no allocation, no timestamp).
/// Only the thread that enabled the profiler (the main thread) records.
/// </summary>
public static class Profiler
{
    /// <summary>True while an overlay shows the values (set by the UI). Plain field: the hot check.</summary>
    public static bool Enabled;

    public static readonly ProfileChannel Frame = new("frame");
    public static readonly ProfileChannel Tick = new("tick");

    static ProfileChannel _current = Frame;
    static int _thread = -1;
    /// <summary>0.31: innermost open scope of the current channel (parent of new scopes; null = top level).</summary>
    static ProfileSection _open;
    /// <summary>0.31: top-level tick sections recorded since the last lap; the next lap adopts them as children.</summary>
    static readonly List<ProfileSection> _lapOrphans = new();

    // Authority values shown in the tick overlay (written by the authority while enabled).
    public static int UnitsActive, UnitsCoarse, UnitsTotal;

    // Client side (no local authority): received packets and the own round trip.
    public static long ClientPackets, ClientBytes, ClientEvents, ClientMoves;
    public static int ClientRttMs = -1;
    /// <summary>Stopwatch timestamp of the last packet received as a client (0 = none).</summary>
    public static long ClientLastPacket;

    /// <summary>Turns recording on or off; switching on clears all windows (fresh max values).</summary>
    public static void SetEnabled(bool on)
    {
        if (on == Enabled) return;
        if (on)
        {
            _thread = Environment.CurrentManagedThreadId;
            Reset();
        }
        _current = Frame;
        _open = null;
        _lapOrphans.Clear();
        Enabled = on;
    }

    /// <summary>Clears both channels (averages, max values, spikes).</summary>
    public static void Reset()
    {
        Frame.Reset();
        Tick.Reset();
    }

    static bool Recording => Enabled && Environment.CurrentManagedThreadId == _thread;

    /// <summary>0.44: the scopes open right now, outermost first ("" while off); read by the hang watch from its own thread.</summary>
    public static string OpenPath()
    {
        var names = new List<string>();
        for (var s = Enabled ? _open : null; s != null && names.Count < 32; s = s.Parent) names.Insert(0, s.Name);
        return string.Join(" > ", names);
    }

    /// <summary>
    /// Measures until disposed. Use with <c>using var</c>. 0.31: a scope opened inside another one
    /// is its child (the overlay can zoom into a section and show its children with the same columns).
    /// </summary>
    public static ProfileScope Scope(string name)
    {
        if (!Enabled || Environment.CurrentManagedThreadId != _thread) return default;
        var parent = _open;
        var section = _current.Child(parent, name);
        if (parent == null) NoteOrphan(section);
        _open = section;
        return new ProfileScope(section, Stopwatch.GetTimestamp(), parent, TrackAllocations ? GC.GetAllocatedBytesForCurrentThread() : 0);
    }

    /// <summary>0.47 (bench-city): also count the bytes allocated inside each scope (children included) in <see cref="Allocated"/>.</summary>
    public static bool TrackAllocations;
    /// <summary>0.47: bytes allocated per section while <see cref="TrackAllocations"/> is on (cleared by the caller).</summary>
    public static readonly System.Collections.Generic.Dictionary<ProfileSection, long> Allocated = new();

    internal static void EndScope(ProfileSection s, long start, ProfileSection parent, long allocated)
    {
        // Scopes close in reverse order; a scope left open by an exception is closed with its parent.
        _open = parent;
        s.Record(Stopwatch.GetTimestamp() - start);
        if (TrackAllocations) Allocated[s] = Allocated.GetValueOrDefault(s) + GC.GetAllocatedBytesForCurrentThread() - allocated;
    }

    /// <summary>
    /// Adds time measured elsewhere (e.g. the unit simulation's own breakdown) to the current channel,
    /// as a child of the open scope, or 0.31 of its child <paramref name="parent"/> when given.
    /// </summary>
    public static void AddTicks(string name, long ticks, int calls = 1, string parent = null)
    {
        if (!Recording) return;
        var owner = _open;
        if (parent != null)
        {
            owner = _current.Child(owner, parent);
            if (owner.Parent == null) NoteOrphan(owner);
        }
        var s = _current.Child(owner, name);
        if (owner == null) NoteOrphan(s);
        s.Record(ticks, calls);
    }

    static void NoteOrphan(ProfileSection s)
    {
        if (_current == Tick && !s.IsLap && !_lapOrphans.Contains(s)) _lapOrphans.Add(s);
    }

    /// <summary>
    /// 0.47: bytes allocated on the tick thread per lap of the authority tick, summed while not null (benchmarks set it;
    /// the profiler must be on). One counter read per lap, nothing else.
    /// </summary>
    public static Dictionary<string, long> LapAllocations;
    static long _lapAlloc;

    internal static void NoteLapAllocation(string name)
    {
        long now = GC.GetAllocatedBytesForCurrentThread();
        LapAllocations[name] = LapAllocations.GetValueOrDefault(name) + now - _lapAlloc;
        _lapAlloc = now;
    }

    /// <summary>Starts one authority tick: until <see cref="ProfileLaps.End"/> scopes go to <see cref="Tick"/>.</summary>
    public static ProfileLaps BeginTick()
    {
        if (!Recording || _current == Tick) return default;
        if (LapAllocations != null) _lapAlloc = GC.GetAllocatedBytesForCurrentThread();
        var laps = new ProfileLaps(Stopwatch.GetTimestamp(), _open);
        _current = Tick;
        _open = null;
        _lapOrphans.Clear();
        return laps;
    }

    /// <summary>A lap of the tick: its time, and the scopes measured during it become its children.</summary>
    internal static void Lap(string name, long ticks)
    {
        if (_current != Tick) return;
        var lap = Tick.Child(null, name);
        lap.IsLap = true;
        _lapOrphans.Remove(lap);
        foreach (var s in _lapOrphans)
            if (s.Parent == null) Tick.Adopt(lap, s);
        _lapOrphans.Clear();
        lap.Record(ticks);
    }

    internal static void EndTick(long start, ProfileSection frameParent)
    {
        if (_current != Tick) return;
        long now = Stopwatch.GetTimestamp();
        Tick.EndFrame(now - start, now);
        _current = Frame;
        _open = frameParent;
        _lapOrphans.Clear();
        Frame.Child(frameParent, "authority").Record(now - start);
    }

    /// <summary>A client received a packet (counted for the tick overlay of a client).</summary>
    public static void ClientReceived(int bytes, bool isEvent, bool isMoves)
    {
        if (!Enabled) return;
        ClientPackets++;
        ClientBytes += bytes;
        if (isEvent) ClientEvents++;
        if (isMoves) ClientMoves++;
        ClientLastPacket = Stopwatch.GetTimestamp();
    }

    public static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    public static long TicksFromMs(double ms) => (long)(ms * Stopwatch.Frequency / 1000.0);
}

/// <summary>Result of <see cref="Profiler.Scope"/>; records on Dispose. Empty (no-op) while the profiler is off.</summary>
public readonly struct ProfileScope : IDisposable
{
    readonly ProfileSection _section, _parent;
    readonly long _start, _allocated;

    internal ProfileScope(ProfileSection section, long start, ProfileSection parent, long allocated)
    {
        _section = section;
        _start = start;
        _parent = parent;
        _allocated = allocated;
    }

    public void Dispose()
    {
        if (_section != null) Profiler.EndScope(_section, _start, _parent, _allocated);
    }
}

/// <summary>
/// Lap timer of one authority tick (<see cref="Profiler.BeginTick"/>): each <see cref="Lap"/>
/// books the time since the previous lap to a top-level section; <see cref="End"/> closes the tick
/// (the rest goes to "other"). Empty while the profiler is off.
/// </summary>
public struct ProfileLaps
{
    readonly long _start;
    readonly ProfileSection _frameParent;
    long _last;

    internal ProfileLaps(long start, ProfileSection frameParent)
    {
        _start = _last = start;
        _frameParent = frameParent;
    }

    public void Lap(string name)
    {
        if (_start == 0) return;
        long now = Stopwatch.GetTimestamp();
        Profiler.Lap(name, now - _last);
        _last = now;
        if (Profiler.LapAllocations != null) Profiler.NoteLapAllocation(name);
    }

    public void End()
    {
        if (_start == 0) return;
        long now = Stopwatch.GetTimestamp();
        if (now - _last > 0) Profiler.Lap("other", now - _last);
        Profiler.EndTick(_start, _frameParent);
    }
}

/// <summary>
/// One named section of a channel: per-sample ring of milliseconds and calls plus the computed window
/// statistics. 0.31: sections form a tree (<see cref="Parent"/>, <see cref="Children"/>); the same name
/// under two parents is two sections.
/// </summary>
public sealed class ProfileSection
{
    public string Name { get; }
    /// <summary>Nesting depth (0 = top level; top-level sections add up to the measured part of a sample).</summary>
    public int Depth { get; internal set; }
    /// <summary>0.31: enclosing section (null = top level).</summary>
    public ProfileSection Parent { get; internal set; }
    /// <summary>0.31: nested sections in the order they were first measured.</summary>
    public IReadOnlyList<ProfileSection> Children => _children;
    /// <summary>0.31: position in <see cref="ProfileChannel.Sections"/> (stable id for the overlay).</summary>
    public int Index { get; internal set; }
    /// <summary>0.31: a lap of the authority tick (its scopes are adopted as children).</summary>
    public bool IsLap { get; internal set; }
    internal readonly List<ProfileSection> _children = new();
    internal Dictionary<string, ProfileSection> _kids;

    internal long CurTicks;
    internal int CurCalls;
    internal readonly double[] Ms;
    internal readonly int[] Calls;

    // Window statistics (filled by ProfileChannel.Compute).
    public double LastMs { get; internal set; }
    public double AvgMs { get; internal set; }
    public double MaxMs { get; internal set; }
    public double MsPerSecond { get; internal set; }
    public double CallsPerSample { get; internal set; }
    public double CallsPerSecond { get; internal set; }
    /// <summary>Average share of the sample time in percent.</summary>
    public double SharePct { get; internal set; }
    /// <summary>0.31: average time not covered by the children (the section's own code).</summary>
    public double SelfAvgMs { get; internal set; }
    /// <summary>0.31: largest single-sample self time in the window.</summary>
    public double SelfMaxMs { get; internal set; }

    /// <summary>0.31: names from the top level down to this section ("hero/hero.move").</summary>
    public string Path => Parent == null ? Name : Parent.Path + "/" + Name;

    internal ProfileSection(string name, int depth, int capacity)
    {
        Name = name;
        Depth = depth;
        Ms = new double[capacity];
        Calls = new int[capacity];
    }

    internal void Record(long ticks, int calls = 1)
    {
        CurTicks += ticks;
        CurCalls += calls;
    }
}

/// <summary>
/// A sample much slower than the average, with its most expensive top-level section; 0.31 also the
/// deepest child that held most of it (<see cref="Sub"/>, null if the time is spread or there are no children).
/// </summary>
public readonly record struct ProfileSpike(long Stamp, double Ms, double AvgMs, string Top, double TopMs, string Sub = null, double SubMs = 0);

/// <summary>
/// One channel of the profiler: sections, a ring of the last <see cref="Capacity"/> samples and
/// the statistics over a rolling time window (<see cref="WindowSeconds"/>).
/// </summary>
public sealed class ProfileChannel
{
    public const int Capacity = 2048;
    public const int MaxSpikes = 4;
    /// <summary>Samples before spikes are detected (the average must settle first).</summary>
    public const int SpikeWarmup = 30;

    public string Name { get; }
    /// <summary>Length of the rolling window for averages, max and rates.</summary>
    public double WindowSeconds { get; set; } = 2.0;

    readonly Dictionary<string, ProfileSection> _byName = new();
    readonly List<ProfileSection> _sections = new();
    readonly double[] _sampleMs = new double[Capacity];
    readonly long[] _stamp = new long[Capacity];
    readonly double[] _scratch = new double[Capacity];
    readonly List<ProfileSpike> _spikes = new();
    int _head, _count;
    long _first;
    double _ema;
    long _samples;

    public ProfileChannel(string name) => Name = name;

    public IReadOnlyList<ProfileSection> Sections => _sections;
    /// <summary>Newest first.</summary>
    public IReadOnlyList<ProfileSpike> Spikes => _spikes;

    // Window statistics of the whole sample (filled by Compute).
    public int WindowSamples { get; private set; }
    public double Rate { get; private set; }
    public double AvgMs { get; private set; }
    public double P95Ms { get; private set; }
    public double MaxMs { get; private set; }
    public double LastMs { get; private set; }
    /// <summary>Average of the top-level sections per sample (the measured part).</summary>
    public double CoveredMs { get; private set; }
    /// <summary>Total samples since the last reset.</summary>
    public long SampleCount => _samples;
    /// <summary>Stopwatch timestamp of the newest sample (0 = none).</summary>
    public long LastStamp => _count == 0 ? 0 : _stamp[(_head - 1 + Capacity) % Capacity];

    readonly Dictionary<string, ProfileSection> _rootByName = new();
    readonly List<ProfileSection> _roots = new();
    readonly Dictionary<string, ProfileSection> _adopted = new();

    /// <summary>0.31: the top-level sections (their children via <see cref="ProfileSection.Children"/>).</summary>
    public IReadOnlyList<ProfileSection> Roots => _roots;

    /// <summary>
    /// A section by name, created on first use as a top-level section (tests and external timings).
    /// An existing section of that name anywhere in the tree is returned as it is.
    /// </summary>
    public ProfileSection Get(string name) => _byName.TryGetValue(name, out var s) ? s : Child(null, name);

    /// <summary>0.31: the child <paramref name="name"/> of <paramref name="parent"/> (null = top level), created on first use.</summary>
    public ProfileSection Child(ProfileSection parent, string name)
    {
        var map = parent == null ? _rootByName : parent._kids ??= new Dictionary<string, ProfileSection>();
        if (map.TryGetValue(name, out var s)) return s;
        if (parent == null && _adopted.TryGetValue(name, out s)) return s; // a tick scope a lap adopted earlier
        s = new ProfileSection(name, parent == null ? 0 : parent.Depth + 1, Capacity) { Parent = parent, Index = _sections.Count };
        map.Add(name, s);
        if (parent == null) _roots.Add(s);
        else parent._children.Add(s);
        _sections.Add(s);
        _byName.TryAdd(name, s);
        return s;
    }

    /// <summary>0.31: moves a top-level section under <paramref name="parent"/> (tick laps adopt the scopes measured during them).</summary>
    internal void Adopt(ProfileSection parent, ProfileSection s)
    {
        if (s.Parent != null || s == parent) return;
        parent._kids ??= new Dictionary<string, ProfileSection>();
        if (!parent._kids.TryAdd(s.Name, s)) return; // already has one of that name: keep it top level
        _rootByName.Remove(s.Name);
        _roots.Remove(s);
        _adopted[s.Name] = s;
        s.Parent = parent;
        parent._children.Add(s);
        SetDepth(s, parent.Depth + 1);
    }

    static void SetDepth(ProfileSection s, int depth)
    {
        s.Depth = depth;
        foreach (var c in s._children) SetDepth(c, depth + 1);
    }

    /// <summary>The first section created with this name (anywhere in the tree), or null.</summary>
    public ProfileSection Find(string name) => _byName.TryGetValue(name, out var s) ? s : null;

    /// <summary>0.31: a section by its <see cref="ProfileSection.Path"/> ("hero/hero.move"), or null.</summary>
    public ProfileSection FindPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        ProfileSection s = null;
        foreach (var part in path.Split('/'))
        {
            var map = s == null ? _rootByName : s._kids;
            if (map == null || !map.TryGetValue(part, out s)) return null;
        }
        return s;
    }

    /// <summary>0.31: the section with this <see cref="ProfileSection.Index"/>, or null.</summary>
    public ProfileSection At(int index) => index >= 0 && index < _sections.Count ? _sections[index] : null;

    /// <summary>0.19 load bench: milliseconds of <paramref name="s"/> in the newest sample (0 = none yet).</summary>
    public double NewestMs(ProfileSection s) => _count == 0 || s == null ? 0 : s.Ms[(_head - 1 + Capacity) % Capacity];

    /// <summary>Adds time to a section of the current sample (tests and external timings).</summary>
    public void Add(string name, long ticks, int calls = 1) => Get(name).Record(ticks, calls);

    /// <summary>Closes the current sample: its total time and the timestamp it ended at.</summary>
    public void EndFrame(long totalTicks, long now)
    {
        double total = Profiler.Ms(totalTicks);
        int i = _head;
        _sampleMs[i] = total;
        _stamp[i] = now;
        ProfileSection top = null;
        double topMs = 0;
        foreach (var s in _sections)
        {
            double ms = Profiler.Ms(s.CurTicks);
            s.Ms[i] = ms;
            s.Calls[i] = s.CurCalls;
            s.CurTicks = 0;
            s.CurCalls = 0;
            if (s.Parent == null && s.Depth == 0 && ms > topMs)
            {
                topMs = ms;
                top = s;
            }
        }
        if (_count == 0) _first = now;
        _head = (i + 1) % Capacity;
        if (_count < Capacity) _count++;
        _samples++;

        // Spikes: more than twice the running average (and at least 0.5 ms above it).
        if (_samples > SpikeWarmup && total > 2 * _ema && total > _ema + 0.5)
        {
            var (sub, subMs) = Dominant(top, i);
            _spikes.Insert(0, new ProfileSpike(now, total, _ema, top?.Name, topMs, sub?.Name, subMs));
            if (_spikes.Count > MaxSpikes) _spikes.RemoveAt(_spikes.Count - 1);
        }
        _ema = _samples == 1 ? total : _ema + (total - _ema) * 0.05;
    }

    /// <summary>0.31: follows the children of <paramref name="s"/> in sample <paramref name="i"/> while one holds at least half of its parent's time.</summary>
    static (ProfileSection, double) Dominant(ProfileSection s, int i)
    {
        ProfileSection best = null;
        double bestMs = 0;
        while (s != null)
        {
            double parentMs = s.Ms[i];
            ProfileSection next = null;
            foreach (var c in s._children)
                if (c.Ms[i] >= parentMs * 0.5 && c.Ms[i] > 0) { next = c; break; }
            if (next == null) break;
            best = next;
            bestMs = next.Ms[i];
            s = next;
        }
        return (best, bestMs);
    }

    /// <summary>Fills the window statistics of the channel and every section (call a few times a second, not per sample).</summary>
    public void Compute(long now)
    {
        long window = (long)(WindowSeconds * Stopwatch.Frequency);
        long from = now - window;
        int n = 0;
        double sum = 0, max = 0;
        int newest = (_head - 1 + Capacity) % Capacity;
        for (int k = 0; k < _count; k++)
        {
            int i = (newest - k + Capacity) % Capacity;
            if (_stamp[i] < from) break;
            double ms = _sampleMs[i];
            _scratch[n++] = ms;
            sum += ms;
            if (ms > max) max = ms;
        }
        WindowSamples = n;
        LastMs = _count > 0 ? _sampleMs[newest] : 0;
        AvgMs = n > 0 ? sum / n : 0;
        MaxMs = max;
        P95Ms = Percentile(_scratch, n, 0.95);
        // Rate over the window, or over the time since the first sample if that is shorter.
        double span = Math.Min(window, Math.Max(1, now - _first)) / (double)Stopwatch.Frequency;
        Rate = n > 0 && span > 0 ? n / span : 0;
        double covered = 0;
        foreach (var s in _sections)
        {
            double ssum = 0, smax = 0, selfSum = 0, selfMax = 0;
            long calls = 0;
            for (int k = 0; k < n; k++)
            {
                int i = (newest - k + Capacity) % Capacity;
                double ms = s.Ms[i];
                ssum += ms;
                if (ms > smax) smax = ms;
                calls += s.Calls[i];
                if (s._children.Count > 0)
                {
                    double self = ms;
                    foreach (var c in s._children) self -= c.Ms[i];
                    if (self < 0) self = 0;
                    selfSum += self;
                    if (self > selfMax) selfMax = self;
                }
            }
            s.SelfAvgMs = s._children.Count == 0 ? (n > 0 ? ssum / n : 0) : (n > 0 ? selfSum / n : 0);
            s.SelfMaxMs = s._children.Count == 0 ? smax : selfMax;
            s.LastMs = _count > 0 ? s.Ms[newest] : 0;
            s.AvgMs = n > 0 ? ssum / n : 0;
            s.MaxMs = smax;
            s.MsPerSecond = span > 0 ? ssum / span : 0;
            s.CallsPerSample = n > 0 ? (double)calls / n : 0;
            s.CallsPerSecond = span > 0 ? calls / span : 0;
            s.SharePct = AvgMs > 0 ? s.AvgMs / AvgMs * 100.0 : 0;
            if (s.Parent == null && s.Depth == 0) covered += s.AvgMs;
        }
        CoveredMs = covered;
    }

    /// <summary>Forgets all samples, max values and spikes (the sections stay).</summary>
    public void Reset()
    {
        _head = _count = 0;
        _samples = 0;
        _ema = 0;
        _first = 0;
        _spikes.Clear();
        foreach (var s in _sections)
        {
            s.CurTicks = 0;
            s.CurCalls = 0;
            Array.Clear(s.Ms);
            Array.Clear(s.Calls);
            s.LastMs = s.AvgMs = s.MaxMs = s.MsPerSecond = s.CallsPerSample = s.CallsPerSecond = s.SharePct = s.SelfAvgMs = s.SelfMaxMs = 0;
        }
        WindowSamples = 0;
        Rate = AvgMs = P95Ms = MaxMs = LastMs = CoveredMs = 0;
    }

    /// <summary>Nearest-rank percentile of the first <paramref name="n"/> values (sorts them in place).</summary>
    public static double Percentile(double[] values, int n, double p)
    {
        if (n <= 0) return 0;
        Array.Sort(values, 0, n);
        int rank = (int)Math.Ceiling(p * n) - 1;
        return values[Math.Clamp(rank, 0, n - 1)];
    }
}
