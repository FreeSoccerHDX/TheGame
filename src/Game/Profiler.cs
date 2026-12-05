using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace ModularSandbox.Game;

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
    static int _depth;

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
        _depth = 0;
        Enabled = on;
    }

    /// <summary>Clears both channels (averages, max values, spikes).</summary>
    public static void Reset()
    {
        Frame.Reset();
        Tick.Reset();
    }

    static bool Recording => Enabled && Environment.CurrentManagedThreadId == _thread;

    /// <summary>Measures until disposed. Use with <c>using var</c>; nested scopes are shown indented.</summary>
    public static ProfileScope Scope(string name)
    {
        if (!Enabled || Environment.CurrentManagedThreadId != _thread) return default;
        var section = _current.Get(name, _depth);
        _depth++;
        return new ProfileScope(section, Stopwatch.GetTimestamp());
    }

    internal static void EndScope(ProfileSection s, long start)
    {
        _depth = Math.Max(0, _depth - 1);
        s.Record(Stopwatch.GetTimestamp() - start);
    }

    /// <summary>Adds time measured elsewhere (e.g. the unit simulation's own breakdown) to the current channel. <paramref name="extraDepth"/> indents it further.</summary>
    public static void AddTicks(string name, long ticks, int extraDepth = 0, int calls = 1)
    {
        if (!Recording) return;
        _current.Get(name, _depth + extraDepth).Record(ticks, calls);
    }

    /// <summary>Starts one authority tick: until <see cref="ProfileLaps.End"/> scopes go to <see cref="Tick"/>.</summary>
    public static ProfileLaps BeginTick()
    {
        if (!Recording || _current == Tick) return default;
        var laps = new ProfileLaps(Stopwatch.GetTimestamp(), _depth);
        _current = Tick;
        _depth = 1;
        return laps;
    }

    internal static void Lap(string name, long ticks)
    {
        if (_current != Tick) return;
        Tick.Get(name, 0).Record(ticks);
    }

    internal static void EndTick(long start, int frameDepth)
    {
        if (_current != Tick) return;
        long now = Stopwatch.GetTimestamp();
        Tick.EndFrame(now - start, now);
        _current = Frame;
        _depth = frameDepth;
        Frame.Get("authority", frameDepth).Record(now - start);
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
    readonly ProfileSection _section;
    readonly long _start;

    internal ProfileScope(ProfileSection section, long start)
    {
        _section = section;
        _start = start;
    }

    public void Dispose()
    {
        if (_section != null) Profiler.EndScope(_section, _start);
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
    readonly int _frameDepth;
    long _last;

    internal ProfileLaps(long start, int frameDepth)
    {
        _start = _last = start;
        _frameDepth = frameDepth;
    }

    public void Lap(string name)
    {
        if (_start == 0) return;
        long now = Stopwatch.GetTimestamp();
        Profiler.Lap(name, now - _last);
        _last = now;
    }

    public void End()
    {
        if (_start == 0) return;
        long now = Stopwatch.GetTimestamp();
        if (now - _last > 0) Profiler.Lap("other", now - _last);
        Profiler.EndTick(_start, _frameDepth);
    }
}

/// <summary>One named section of a channel: per-sample ring of milliseconds and calls plus the computed window statistics.</summary>
public sealed class ProfileSection
{
    public string Name { get; }
    /// <summary>Nesting depth (0 = top level; top-level sections add up to the measured part of a sample).</summary>
    public int Depth { get; internal set; }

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

/// <summary>A sample much slower than the average, with its most expensive top-level section.</summary>
public readonly record struct ProfileSpike(long Stamp, double Ms, double AvgMs, string Top, double TopMs);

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

    /// <summary>The section with this name (created on first use with <paramref name="depth"/>; a later smaller depth wins).</summary>
    public ProfileSection Get(string name, int depth = 0)
    {
        if (_byName.TryGetValue(name, out var s))
        {
            if (depth < s.Depth) s.Depth = depth;
            return s;
        }
        s = new ProfileSection(name, depth, Capacity);
        _byName.Add(name, s);
        _sections.Add(s);
        return s;
    }

    public ProfileSection Find(string name) => _byName.TryGetValue(name, out var s) ? s : null;

    /// <summary>0.19 load bench: milliseconds of <paramref name="s"/> in the newest sample (0 = none yet).</summary>
    public double NewestMs(ProfileSection s) => _count == 0 || s == null ? 0 : s.Ms[(_head - 1 + Capacity) % Capacity];

    /// <summary>Adds time to a section of the current sample (tests and external timings).</summary>
    public void Add(string name, long ticks, int depth = 0, int calls = 1) => Get(name, depth).Record(ticks, calls);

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
            if (s.Depth == 0 && ms > topMs)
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
            _spikes.Insert(0, new ProfileSpike(now, total, _ema, top?.Name, topMs));
            if (_spikes.Count > MaxSpikes) _spikes.RemoveAt(_spikes.Count - 1);
        }
        _ema = _samples == 1 ? total : _ema + (total - _ema) * 0.05;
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
            double ssum = 0, smax = 0;
            long calls = 0;
            for (int k = 0; k < n; k++)
            {
                int i = (newest - k + Capacity) % Capacity;
                double ms = s.Ms[i];
                ssum += ms;
                if (ms > smax) smax = ms;
                calls += s.Calls[i];
            }
            s.LastMs = _count > 0 ? s.Ms[newest] : 0;
            s.AvgMs = n > 0 ? ssum / n : 0;
            s.MaxMs = smax;
            s.MsPerSecond = span > 0 ? ssum / span : 0;
            s.CallsPerSample = n > 0 ? (double)calls / n : 0;
            s.CallsPerSecond = span > 0 ? calls / span : 0;
            s.SharePct = AvgMs > 0 ? s.AvgMs / AvgMs * 100.0 : 0;
            if (s.Depth == 0) covered += s.AvgMs;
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
            s.LastMs = s.AvgMs = s.MaxMs = s.MsPerSecond = s.CallsPerSample = s.CallsPerSecond = s.SharePct = 0;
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
