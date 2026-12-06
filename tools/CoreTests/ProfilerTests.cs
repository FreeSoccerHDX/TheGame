using System;
using System.Linq;
using System.Diagnostics;
using ModularSandbox.Game;

namespace ModularSandbox.CoreTests;

/// <summary>0.15 in-game profiler: rolling window statistics, spikes, scopes and the off switch.</summary>
public static class ProfilerTests
{
    public static void Register(Action<string, Action> add)
    {
        add("profiler: rolling average, max, p95, rate and share over the window", Window);
        add("profiler: samples older than the window drop out of average and max", WindowSlides);
        add("profiler: a sample above twice the average is a spike with its top section", Spikes);
        add("profiler: reset clears max values and spikes", ResetClears);
        add("profiler: scopes record only while enabled, nested scopes are indented", Scopes);
        add("profiler: an authority tick goes to the tick channel with laps", TickLaps);
        add("profiler 0.31: nested scopes form a tree (parent, children, path, same name under two parents)", Tree);
        add("profiler 0.31: own time of a section, covered sum only over top-level sections", SelfTime);
        add("profiler 0.31: a spike names the child that held most of it", SpikeSub);
        add("profiler 0.31: tick laps adopt the scopes measured during them, also in later ticks", TickTree);
        add("profiler 0.31: AddTicks under a named parent (unit simulation breakdown)", AddTicksParent);
    }

    static void Tree()
    {
        Profiler.SetEnabled(true);
        try
        {
            using (Profiler.Scope("t.hero"))
            {
                using (Profiler.Scope("t.hover"))
                {
                    using (Profiler.Scope("t.ground")) { }
                }
                using (Profiler.Scope("t.move")) { }
            }
            using (Profiler.Scope("t.camera"))
            {
                using (Profiler.Scope("t.ground")) { }
            }
            var f = Profiler.Frame;
            var hero = f.FindPath("t.hero");
            var hover = f.FindPath("t.hero/t.hover");
            var ground = f.FindPath("t.hero/t.hover/t.ground");
            var camGround = f.FindPath("t.camera/t.ground");
            Assert.True(hero != null && hero.Parent == null && hero.Depth == 0, "root");
            Assert.True(hover != null && hover.Parent == hero && hover.Depth == 1, "child of the hero");
            Assert.True(ground != null && ground.Parent == hover && ground.Depth == 2, "grandchild");
            Assert.True(camGround != null && camGround != ground, "same name under another parent is its own section");
            Assert.Equal(2, hero.Children.Count, "hover and move");
            Assert.Equal("t.hero/t.hover/t.ground", ground.Path, "path");
            Assert.True(f.Roots.Contains(hero) && !f.Roots.Contains(hover), "only top-level sections are roots");
            Assert.True(f.At(hover.Index) == hover, "index lookup (overlay links)");
            // Same nesting again: the same sections, nothing new.
            int count = f.Sections.Count;
            using (Profiler.Scope("t.hero")) { using (Profiler.Scope("t.hover")) { } }
            Assert.Equal(count, f.Sections.Count, "sections are reused");
            using (Profiler.Scope("t.after")) { }
            Assert.True(f.FindPath("t.after")?.Parent == null, "closed scopes restore the parent");
        }
        finally
        {
            Profiler.SetEnabled(false);
        }
    }

    static void SelfTime()
    {
        var c = new ProfileChannel("test");
        long now = Freq;
        var hero = c.Child(null, "hero");
        var hover = c.Child(hero, "hover");
        var move = c.Child(hero, "move");
        var other = c.Child(null, "other");
        for (int i = 0; i < 10; i++)
        {
            now += Freq / 100;
            hero.Record(Ms(5));
            hover.Record(Ms(i == 9 ? 3.5 : 2));
            move.Record(Ms(1));
            other.Record(Ms(1));
            c.EndFrame(Ms(10), now);
        }
        c.Compute(now);
        Assert.Near(5, hero.AvgMs, 1e-6, "hero average");
        Assert.Near(5 - (2 * 9 + 3.5) / 10 - 1, hero.SelfAvgMs, 1e-6, "own time = hero minus its children");
        Assert.Near(2, hero.SelfMaxMs, 1e-6, "largest own time (children smallest)");
        Assert.Near(1, move.SelfAvgMs, 1e-6, "a leaf's own time is its time");
        Assert.Near(6, c.CoveredMs, 1e-6, "covered = top-level sections only (children are inside them)");
    }

    static void SpikeSub()
    {
        var c = new ProfileChannel("test");
        var hero = c.Child(null, "hero");
        var hover = c.Child(hero, "hover");
        var pick = c.Child(hover, "pick.building");
        long now = Freq;
        for (int i = 0; i < 50; i++)
        {
            now += Freq / 60;
            hero.Record(Ms(0.3));
            c.EndFrame(Ms(5), now);
        }
        now += Freq / 60;
        hero.Record(Ms(11));
        hover.Record(Ms(10.8));
        pick.Record(Ms(10.5));
        c.EndFrame(Ms(16), now);
        Assert.Equal(1, c.Spikes.Count, "one spike");
        Assert.Equal("hero", c.Spikes[0].Top, "top section");
        Assert.Equal("pick.building", c.Spikes[0].Sub, "deepest child holding most of it");
        Assert.Near(10.5, c.Spikes[0].SubMs, 1e-6, "its time");
    }

    static void TickTree()
    {
        Profiler.SetEnabled(true);
        try
        {
            for (int tick = 0; tick < 2; tick++)
            {
                var laps = Profiler.BeginTick();
                using (Profiler.Scope("tt.snapshot")) { }
                laps.Lap("tt.units");
                using (Profiler.Scope("tt.late")) { }
                laps.End();
            }
            var t = Profiler.Tick;
            var units = t.FindPath("tt.units");
            var snap = t.Find("tt.snapshot");
            Assert.True(units != null && units.IsLap && units.Parent == null, "lap at the top level");
            Assert.True(snap != null && snap.Parent == units && snap.Depth == 1, "scope adopted by the lap it ran in");
            Assert.True(t.Find("tt.late")?.Parent?.Name == "other", "scope after the last lap goes to \"other\"");
            Assert.Equal(1, t.Sections.Count(s => s.Name == "tt.snapshot"), "the second tick reuses the adopted section");
            Assert.True(Profiler.Frame.Find("authority") != null, "frame section of the tick");
        }
        finally
        {
            Profiler.SetEnabled(false);
        }
    }

    static void AddTicksParent()
    {
        Profiler.SetEnabled(true);
        try
        {
            var laps = Profiler.BeginTick();
            Profiler.AddTicks("at.step", Ms(2));
            Profiler.AddTicks("at.search", Ms(0.5), calls: 0, parent: "at.step");
            laps.Lap("at.units");
            laps.End();
            var t = Profiler.Tick;
            var step = t.FindPath("at.units/at.step");
            var search = t.FindPath("at.units/at.step/at.search");
            Assert.True(step != null, "step under the lap");
            Assert.True(search != null && search.Parent == step, "search under the step");
        }
        finally
        {
            Profiler.SetEnabled(false);
        }
    }

    static readonly long Freq = Stopwatch.Frequency;

    static long Ms(double ms) => Profiler.TicksFromMs(ms);

    /// <summary>Feeds <paramref name="n"/> samples of 10 ms at 100 per second: section "a" 4 ms (2 calls), "b" 1 ms; one with "a" 9 ms.</summary>
    static ProfileChannel Feed(int n, long start, out long now)
    {
        var c = new ProfileChannel("test") { WindowSeconds = 2.0 };
        now = start;
        for (int i = 0; i < n; i++)
        {
            now += Freq / 100;
            c.Add("a", Ms(i == n - 1 ? 9 : 4), calls: 2);
            c.Add("b", Ms(1));
            c.EndFrame(Ms(10), now);
        }
        return c;
    }

    static void Window()
    {
        var c = Feed(100, Freq * 10, out long now);
        c.Compute(now);
        var a = c.Find("a");
        Assert.Equal(100, c.WindowSamples, "all samples in the 2 s window");
        Assert.Near(10, c.AvgMs, 1e-6, "frame average");
        Assert.Near(10, c.P95Ms, 1e-6, "p95");
        Assert.Near(100, c.Rate, 2.0, "100 samples per second");
        Assert.Near(4.05, a.AvgMs, 1e-6, "average of a: (99 × 4 + 9) / 100");
        Assert.Near(9, a.MaxMs, 1e-6, "max of a");
        Assert.Near(9, a.LastMs, 1e-6, "last of a");
        Assert.Near(2, a.CallsPerSample, 1e-9, "calls per sample");
        Assert.Near(40.5, a.SharePct, 1e-6, "share of the frame");
        Assert.Near(405, a.MsPerSecond, 6.0, "ms per second (405 ms in 1 s)");
        Assert.Near(5.05, c.CoveredMs, 1e-6, "top-level sections add up");
        Assert.Near(4, ProfileChannel.Percentile(new double[] { 5, 1, 4, 2, 3 }, 5, 0.8), 1e-9, "nearest-rank percentile");
    }

    static void WindowSlides()
    {
        var c = Feed(100, Freq * 10, out long now);
        // 3 s later: 100 more samples of 2 ms with "a" 1 ms; the 9 ms spike is out of the window.
        now += Freq * 3;
        for (int i = 0; i < 100; i++)
        {
            now += Freq / 100;
            c.Add("a", Ms(1));
            c.EndFrame(Ms(2), now);
        }
        c.Compute(now);
        var a = c.Find("a");
        var b = c.Find("b");
        Assert.Equal(100, c.WindowSamples, "only the new samples");
        Assert.Near(1, a.MaxMs, 1e-6, "old max dropped out");
        Assert.Near(1, a.AvgMs, 1e-6, "new average");
        Assert.Near(0, b.AvgMs, 1e-9, "b not called any more");
        Assert.Near(2, c.MaxMs, 1e-6, "frame max");
    }

    static void Spikes()
    {
        var c = new ProfileChannel("test");
        long now = Freq;
        for (int i = 0; i < 50; i++)
        {
            now += Freq / 60;
            c.Add("a", Ms(3));
            c.EndFrame(Ms(5), now);
        }
        Assert.Equal(0, c.Spikes.Count, "steady samples are no spikes");
        now += Freq / 60;
        c.Add("a", Ms(3));
        c.Add("slow", Ms(20));
        c.EndFrame(Ms(25), now);
        Assert.Equal(1, c.Spikes.Count, "one spike");
        Assert.Equal("slow", c.Spikes[0].Top, "top section of the spike");
        Assert.Near(25, c.Spikes[0].Ms, 1e-6, "spike time");
        Assert.Near(5, c.Spikes[0].AvgMs, 0.01, "average before the spike");
    }

    static void ResetClears()
    {
        var c = Feed(100, Freq, out long now);
        c.Reset();
        c.Compute(now);
        Assert.Equal(0, c.WindowSamples, "no samples after reset");
        Assert.Near(0, c.Find("a").MaxMs, 1e-9, "max cleared");
        Assert.Equal(0, c.Spikes.Count, "spikes cleared");
    }

    static void Scopes()
    {
        Profiler.SetEnabled(false);
        Profiler.Reset();
        using (Profiler.Scope("off.section")) { }
        Assert.True(Profiler.Frame.Find("off.section") == null, "no section while disabled");
        Profiler.SetEnabled(true);
        try
        {
            using (Profiler.Scope("outer"))
            {
                using (Profiler.Scope("outer.inner")) { }
            }
            Profiler.Frame.EndFrame(Ms(1), Stopwatch.GetTimestamp());
            Assert.Equal(0, Profiler.Frame.Find("outer").Depth, "outer at the top level");
            Assert.Equal(1, Profiler.Frame.Find("outer.inner").Depth, "inner indented");
        }
        finally
        {
            Profiler.SetEnabled(false);
        }
    }

    static void TickLaps()
    {
        Profiler.SetEnabled(true);
        try
        {
            long before = Profiler.Tick.SampleCount;
            var laps = Profiler.BeginTick();
            using (Profiler.Scope("tick.part")) { }
            laps.Lap("first");
            laps.End();
            Assert.Equal(before + 1, Profiler.Tick.SampleCount, "one tick sample");
            Assert.True(Profiler.Tick.Find("first") != null, "lap section in the tick channel");
            Assert.True(Profiler.Tick.Find("tick.part") != null, "scope inside the tick goes to the tick channel");
            Assert.True(Profiler.Frame.Find("authority") != null, "the whole tick is a frame section");
            using (Profiler.Scope("after.tick")) { }
            Assert.True(Profiler.Frame.Find("after.tick") != null, "back on the frame channel");
        }
        finally
        {
            Profiler.SetEnabled(false);
        }
        var off = Profiler.BeginTick();
        off.Lap("x");
        off.End();
        Assert.True(Profiler.Tick.Find("x") == null, "laps are no-ops while disabled");
    }
}
