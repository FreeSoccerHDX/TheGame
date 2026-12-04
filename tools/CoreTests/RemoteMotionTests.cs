using System;
using System.Collections.Generic;
using System.Linq;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox.CoreTests;

/// <summary>
/// Interpolation of other players' movement (src/World/RemoteMotion.cs): a simulated sender
/// (20 states/s), a network with latency, jitter, loss and reordering, and a receiver polling
/// once per 60 fps frame.
/// </summary>
public static class RemoteMotionTests
{
    public static void Register(Action<string, Action> add)
    {
        add("remote motion: smooth and close to the truth with jitter, loss and reordering", Jitter);
        add("remote motion: receiver hitch (burst of arrivals) keeps the timeline", ReceiverHitch);
        add("remote motion: measures a sender slower than 20 states/s", SlowSender);
        add("remote motion: teleport jumps, never slides", Teleport);
        add("remote motion: silence extrapolates at most 0.25 s, then stands", Silence);
        add("remote motion: older and duplicate states are dropped", OldStates);
        add("remote motion: work swing follows the arrivals, strikes regularly", WorkSwing);
    }

    /// <summary>Circle of 6 m radius at 4 m/s; +50 m in X from <paramref name="teleportAt"/> on.</summary>
    static MoveState Circle(double t, double teleportAt = double.MaxValue)
    {
        double a = t * 4.0 / 6.0;
        double x = Math.Cos(a) * 6 + (t >= teleportAt ? 50 : 0), z = Math.Sin(a) * 6;
        return new MoveState(x, z, 1f, (float)Math.Atan2(Math.Sin(a), -Math.Cos(a)), 4f, false, null, -1f, 0);
    }

    sealed record Result(double MeanErr, double MaxErr, double MaxStep, int Jumps, double MinInterval, double MaxInterval, RemoteMotion Motion);

    /// <summary>
    /// Runs 10 s. Error is measured against the truth <paramref name="lag"/> seconds ago from 1.5 s
    /// on, outside the hitch; the frame step excludes the first frame after the hitch.
    /// </summary>
    static Result Simulate(Func<double, MoveState> truth, double lag, double latency, double jitter, double loss,
        double sendInterval = 0.05, double hitchAt = -1, double hitchLen = 0, int seed = 7)
    {
        var rng = new Random(seed);
        var packets = new List<(double Arrive, MoveState S)>();
        uint seq = 0;
        for (double t = 0; t < 10; t += sendInterval)
        {
            var s = truth(t) with { Seq = ++seq };
            if (rng.NextDouble() < loss) continue;
            packets.Add((t + latency + rng.NextDouble() * jitter, s));
        }
        packets.Sort((a, b) => a.Arrive.CompareTo(b.Arrive));

        var m = new RemoteMotion();
        int next = 0, n = 0, jumps = 0;
        double sum = 0, max = 0, maxStep = 0, minI = 1, maxI = 0;
        RemoteMotion.Pose? prev = null;
        const double frame = 1.0 / 60.0;
        for (double now = 0; now < 10; now += frame)
        {
            bool frozen = hitchAt >= 0 && now >= hitchAt && now < hitchAt + hitchLen;
            if (frozen) continue;
            while (next < packets.Count && packets[next].Arrive <= now) m.Push(packets[next++].S, now);
            if (!m.HasState) continue;
            m.Advance(frame);
            var p = m.Sample(now);
            bool afterHitch = hitchAt >= 0 && now >= hitchAt && now < hitchAt + hitchLen + 0.35;
            if (prev is { } q)
            {
                double step = Math.Sqrt((p.X - q.X) * (p.X - q.X) + (p.Z - q.Z) * (p.Z - q.Z));
                if (step > RemoteMotion.SnapDistance) jumps++;
                else if (!(hitchAt >= 0 && now >= hitchAt && now < hitchAt + hitchLen + 0.02)) maxStep = Math.Max(maxStep, step);
            }
            prev = p;
            if (now < 1.5 || afterHitch) continue;
            minI = Math.Min(minI, m.Interval);
            maxI = Math.Max(maxI, m.Interval);
            var tr = truth(now - lag);
            if (Math.Abs(tr.X - p.X) > 20) continue; // around a teleport
            double e = Math.Sqrt((p.X - tr.X) * (p.X - tr.X) + (p.Z - tr.Z) * (p.Z - tr.Z));
            sum += e;
            max = Math.Max(max, e);
            n++;
        }
        return new Result(sum / Math.Max(1, n), max, maxStep, jumps, minI, maxI, m);
    }

    // 4 m/s at 60 fps = 6.7 cm per frame.
    const double NominalStep = 4.0 / 60.0;

    static void Jitter()
    {
        // Lag = delay + latency + jitter margin (median arrival).
        var r = Simulate(t => Circle(t), RemoteMotion.Delay + 0.04 + 0.03, latency: 0.04, jitter: 0.06, loss: 0.05);
        Assert.True(r.MeanErr < 0.05, $"mean error {r.MeanErr:0.000} m");
        Assert.True(r.MaxErr < 0.2, $"max error {r.MaxErr:0.000} m");
        Assert.True(r.MaxStep < NominalStep * 1.4, $"max frame step {r.MaxStep:0.000} m");
        Assert.Near(0.05, r.Motion.Interval, 0.002, "measured interval");
    }

    static void ReceiverHitch()
    {
        foreach (double len in new[] { 0.2, 0.28, 0.47 })
        {
            var r = Simulate(t => Circle(t), RemoteMotion.Delay + 0.04 + 0.01, latency: 0.04, jitter: 0.02, loss: 0, hitchAt: 6, hitchLen: len);
            Assert.True(r.MinInterval > 0.048 && r.MaxInterval < 0.052, $"hitch {len}: interval {r.MinInterval:0.0000}..{r.MaxInterval:0.0000}");
            Assert.True(r.MaxErr < 0.15, $"hitch {len}: max error after recovery {r.MaxErr:0.000} m");
            Assert.True(r.MaxStep < NominalStep * 2.5, $"hitch {len}: max frame step {r.MaxStep:0.000} m");
        }
    }

    static void SlowSender()
    {
        var r = Simulate(t => Circle(t), RemoteMotion.Delay + 0.04 + 0.015, latency: 0.04, jitter: 0.03, loss: 0.02, sendInterval: 0.06);
        Assert.Near(0.06, r.Motion.Interval, 0.002, "measured interval");
        Assert.True(r.MeanErr < 0.05, $"mean error {r.MeanErr:0.000} m");
    }

    static void Teleport()
    {
        var r = Simulate(t => Circle(t, teleportAt: 5), RemoteMotion.Delay + 0.04 + 0.015, latency: 0.04, jitter: 0.03, loss: 0);
        Assert.Equal(1, r.Jumps, "one jump");
        Assert.True(r.MaxStep < NominalStep * 1.4, $"no sliding: max frame step {r.MaxStep:0.000} m");
    }

    static void Silence()
    {
        var m = new RemoteMotion();
        uint seq = 0;
        double x = 0, t = 0;
        for (; t < 2; t += 0.05)
        {
            x += 0.2;
            m.Push(new MoveState(x, 0, 0, -MathF.PI / 2, 4f, false, null, -1f, ++seq), t + 0.03);
        }
        double last = t - 0.05 + 0.03;
        var p = m.Sample(last + 5);
        Assert.True(p.Stale, "stale");
        Assert.Equal(0f, p.Speed, "stands (speed 0)");
        Assert.True(p.X >= x && p.X <= x + 4 * RemoteMotion.MaxExtrapolation + 1e-6, $"extrapolated {p.X - x:0.00} m");
    }

    static void OldStates()
    {
        var m = new RemoteMotion();
        Assert.True(m.Push(new MoveState(1, 0, 0, 0, 0, false, null, -1f, 10), 1.0), "first accepted");
        Assert.True(m.Push(new MoveState(2, 0, 0, 0, 0, false, null, -1f, 12), 1.1), "newer accepted (one lost)");
        Assert.False(m.Push(new MoveState(9, 0, 0, 0, 0, false, null, -1f, 11), 1.12), "older dropped");
        Assert.False(m.Push(new MoveState(9, 0, 0, 0, 0, false, null, -1f, 12), 1.13), "duplicate dropped");
        Assert.Equal(12u, m.Newest.Seq, "newest");
        Assert.True(m.Push(new MoveState(3, 0, 0, 0, 0, false, null, -1f, 5000), 1.15), "far newer accepted (long gap)");
        Assert.True(m.Push(new MoveState(5, 0, 0, 0, 0, false, null, -1f, 1), 1.2), "restarted sender (seq 1000+ below) accepted");
        Assert.Equal(1, m.Count, "old stream forgotten");
    }

    static void WorkSwing()
    {
        // Swinging 0.8 s per cycle from 1 s to 5 s; the shown phase should match the sender's
        // phase at the arrival time (latency ~55 ms), so remote strikes land with the strike events.
        var rng = new Random(3);
        var m = new RemoteMotion();
        uint seq = 0;
        var packets = new List<(double Arrive, MoveState S)>();
        for (double t = 0; t < 6; t += 0.05)
        {
            float ph = t > 1 && t < 5 ? (float)(((t - 1) / 0.8) % 1.0) : -1f;
            packets.Add((t + 0.04 + rng.NextDouble() * 0.03, new MoveState(0, 0, 0, 0, 0, false, ph >= 0 ? "axe" : null, ph, ++seq)));
        }
        packets.Sort((a, b) => a.Arrive.CompareTo(b.Arrive));
        int next = 0;
        var strikes = new List<double>();
        float prev = -1f, maxDiff = 0f;
        string tool = null;
        for (double now = 0; now < 6; now += 1.0 / 60.0)
        {
            while (next < packets.Count && packets[next].Arrive <= now) m.Push(packets[next++].S, now);
            if (!m.HasState) continue;
            var p = m.Sample(now);
            if (now > 3 && tool == null) tool = p.Tool;
            if (prev >= 0f && p.WorkPhase >= 0f && prev < 0.55f && p.WorkPhase >= 0.55f) strikes.Add(now);
            if (now > 1.5 && now < 4.8 && p.WorkPhase >= 0f)
            {
                float truth = (float)(((now - 0.055 - 1) / 0.8) % 1.0);
                float d = Math.Abs(p.WorkPhase - truth);
                maxDiff = Math.Max(maxDiff, Math.Min(d, 1f - d));
            }
            prev = p.WorkPhase;
        }
        var gaps = strikes.Zip(strikes.Skip(1), (a, b) => b - a).ToList();
        Assert.True(strikes.Count >= 4, $"strikes {strikes.Count}");
        Assert.True(gaps.All(g => Math.Abs(g - 0.8) < 0.05), $"strike gaps {string.Join("/", gaps.Select(g => g.ToString("0.000")))}");
        Assert.True(maxDiff < 0.06, $"phase off by {maxDiff:0.000}");
        Assert.Equal("axe", tool, "tool");
        Assert.Equal(-1f, m.Sample(6.5).WorkPhase, "stopped after work ended");
    }
}
