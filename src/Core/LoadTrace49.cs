using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using static System.FormattableString;

namespace Gnomeworks.Core;

/// <summary>
/// 0.49: what loading a world costs, for the log: every step of the loading screen with its duration and its longest frame,
/// and the single pieces of work on the main thread that took longer than a few milliseconds. Main thread only.
/// </summary>
public static class LoadTrace
{
    const double BlockMs = 8;

    sealed class Step
    {
        public string Name;
        public long Start, End;
        public double WorstMs;
    }

    static readonly List<Step> Steps = new();
    static readonly List<(string Name, double Ms)> Blocks = new();
    static string _world;
    static long _lastFrame, _mark;

    public static bool Running { get; private set; }

    /// <summary>Longest frame of the last traced loading (ms).</summary>
    public static double WorstFrameMs { get; private set; }

    static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    public static void Begin(string world)
    {
        Steps.Clear();
        Blocks.Clear();
        _world = world;
        Running = true;
        WorstFrameMs = 0;
        _lastFrame = _mark = Stopwatch.GetTimestamp();
    }

    /// <summary>Every frame while loading, with the text the screen shows (numbers in it do not make a new step).</summary>
    public static void Frame(string text)
    {
        if (!Running) return;
        long now = Stopwatch.GetTimestamp();
        string name = text?.Split(':')[0] ?? "";
        if (Steps.Count == 0 || Steps[^1].Name != name) Steps.Add(new Step { Name = name, Start = Steps.Count == 0 ? _lastFrame : now });
        var step = Steps[^1];
        double gap = Ms(now - _lastFrame);
        step.WorstMs = Math.Max(step.WorstMs, gap);
        step.End = now;
        if (Steps.Count > 1 && Steps[^2].End < now && step.Start == now) Steps[^2].End = now;
        WorstFrameMs = Math.Max(WorstFrameMs, gap);
        _lastFrame = now;
    }

    /// <summary>A stretch of main-thread work starts here.</summary>
    public static void Mark()
    {
        if (Running) _mark = Stopwatch.GetTimestamp();
    }

    /// <summary>The work since the last mark was <paramref name="name"/>.</summary>
    public static void Mark(string name)
    {
        if (!Running) return;
        long now = Stopwatch.GetTimestamp();
        double ms = Ms(now - _mark);
        if (ms >= BlockMs) Blocks.Add((name, ms));
        _mark = now;
    }

    public static void End()
    {
        if (!Running) return;
        Running = false;
        if (Steps.Count == 0) return;
        GD.Print(Invariant($"[load] '{_world}': {Ms(Steps[^1].End - Steps[0].Start):0} ms, longest frame {WorstFrameMs:0} ms | ")
                 + string.Join(" | ", Steps.Select(s => Invariant($"{s.Name} {Ms(s.End - s.Start):0} (frame {s.WorstMs:0})"))));
        if (Blocks.Count > 0) GD.Print("[load] main-thread work: " + string.Join(", ", Blocks.Select(b => Invariant($"{b.Name} {b.Ms:0} ms"))));
    }
}
