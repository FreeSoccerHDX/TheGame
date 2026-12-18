using System;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Net;

namespace Gnomeworks;

// 0.37: fixed-step simulation and the test clock.
// - The authority (single player, host, dedicated server) runs in ticks of GameAuthority.TickSeconds: every frame adds
//   its delta to an accumulator and runs as many whole ticks as it holds, at most MaxSimCatchUp (a slow frame runs
//   several ticks, never one big step; beyond the cap the game slows down instead of jumping). Rendering keeps the
//   frame delta (figures extrapolate and blend between the 30-Hz reports as before).
// - The test clock (TestClock, seconds) is what the tours and MP steps measure and wait in: the simulated time of the
//   local authority, on a client the server's time from its last MovesMsg; only where no simulation runs (menu,
//   paused single player, a silent server) it follows the wall clock. Wait/WaitFor/WaitUntil and the timing checks use
//   it, so machine load (parallel shards, long frames) never changes a measured duration. A generous wall-clock cap
//   only aborts hung waits; it logs "timeout (wall)".
public partial class Main
{
    /// <summary>Most simulation ticks one frame runs (a slower frame loses the rest: the game runs slower, not coarser).</summary>
    public const int MaxSimCatchUp = 8;
    const double SimStep = GameAuthority.TickSeconds;

    double _simAcc;
    double _testClock;
    int _testClockSource; // 0 wall, 1 authority, 2 server time of a client
    double _testClockServer;

    /// <summary>Seconds of the test clock (simulated time; see the file comment).</summary>
    double TestClock => _testClock;

    /// <summary>Milliseconds of the test clock (drop-in for Time.GetTicksMsec in tour deadlines and durations).</summary>
    ulong SimMsec() => (ulong)Math.Round(_testClock * 1000.0);

    /// <summary>
    /// Simulation tick of the world this process sees: the local authority's, on a client the server's from the last
    /// MovesMsg; -1 when there is none (menu).
    /// </summary>
    long TestTick => _authority?.SimTick ?? (_client?.Game != null ? _client.LastServerTick : -1);

    /// <summary>Whole ticks of <paramref name="seconds"/> of game time (rounded).</summary>
    static long TicksOf(double seconds) => (long)Math.Round(seconds / SimStep);

    /// <summary>
    /// A timing check in ticks: <paramref name="ticks"/> lies within <paramref name="slack"/> ticks of the whole ticks a
    /// timer of <paramref name="seconds"/> needs (it fires in the first tick at or after it: ceiling; a timer counted
    /// down in the tick that started it fires one tick sooner, hence ±1).
    /// </summary>
    static bool TicksMatch(long ticks, double seconds, int slack = 1)
    {
        long want = (long)Math.Ceiling(seconds / SimStep - 1e-6);
        return ticks >= want - slack && ticks <= want + slack;
    }

    /// <summary>
    /// 0.37: a model's swing phase at the damage tick (WorkerModel.PhaseAtTick) is at the hit (WorkerModel.HitPhase)
    /// within the phase of the ticks TicksMatch allows (the damage tick may be up to two ticks past the exact wind-up).
    /// </summary>
    static bool SwingAtHit(float phase, double windup) =>
        phase >= 0f && Math.Abs(phase - Gnomeworks.World.WorkerModel.HitPhase) <= Gnomeworks.World.WorkerModel.HitPhase * 2 * SimStep / Math.Max(0.15, windup) + 1e-3;

    /// <summary>
    /// Whole ticks this frame runs (0 and an empty accumulator while the simulation does not run). 0.44: at game speed
    /// <paramref name="speed"/> the caller passes the scaled delta; the catch-up limit grows with the speed.
    /// </summary>
    int SimSteps(double delta, bool runs, int speed = 1)
    {
        if (!runs || !(delta > 0) || !double.IsFinite(delta))
        {
            if (!runs) _simAcc = 0;
            return 0;
        }
        _simAcc += delta;
        int n = (int)Math.Floor(_simAcc / SimStep + 1e-9);
        int cap = Gnomeworks.Game.GameSpeedRules.CatchUp(MaxSimCatchUp, speed);
        if (n > cap)
        {
            n = cap;
            _simAcc = 0; // the rest is dropped: under heavy load the game slows down
        }
        else _simAcc = Math.Max(0, _simAcc - n * SimStep);
        return n;
    }

    /// <summary>Advances the test clock by this frame: the ticks run here, the server's progress, or the frame delta.</summary>
    void AdvanceTestClock(double delta, int ticks, bool simRuns)
    {
        if (simRuns)
        {
            _testClockSource = 1;
            _testClock += ticks * SimStep;
            return;
        }
        if (_client?.Game != null && _client.State == NetClient.Phase.Playing && !double.IsNaN(_client.LastServerTime))
        {
            double st = _client.LastServerTime;
            bool silent = Time.GetTicksMsec() / 1000.0 - _client.LastServerTimeAt > 2.0;
            if (_testClockSource != 2 || st < _testClockServer) _testClock += 0; // new source: starts from here
            else if (silent) _testClock += Math.Max(0, delta); // the server sends nothing: hung waits must still end
            else _testClock += st - _testClockServer;
            _testClockSource = 2;
            _testClockServer = st;
            return;
        }
        _testClockSource = 0;
        if (delta > 0 && double.IsFinite(delta)) _testClock += delta;
    }

    /// <summary>Wall-clock seconds after which a wait of <paramref name="seconds"/> test-clock seconds counts as hung.</summary>
    static double WallCap(double seconds) => Math.Max(0, seconds) * 4.0 + 30.0;

    /// <summary>Waits <paramref name="seconds"/> of the test clock (simulated time).</summary>
    async Task Wait(double seconds)
    {
        double end = _testClock + seconds;
        ulong wall0 = Time.GetTicksMsec();
        double cap = WallCap(seconds);
        do
        {
            await Frames(1);
            if ((Time.GetTicksMsec() - wall0) / 1000.0 > cap)
            {
                GD.Print(FormattableString.Invariant($"[auto] wait {seconds:0.0} s: timeout (wall)"));
                return;
            }
        }
        while (_testClock < end - 1e-9);
    }

    /// <summary>Like WaitUntil, but quiet; false on timeout (test-clock seconds; a hung run ends at the wall cap).</summary>
    async Task<bool> WaitFor(Func<bool> condition, double timeoutSeconds)
    {
        double end = _testClock + timeoutSeconds;
        ulong wall0 = Time.GetTicksMsec();
        double cap = WallCap(timeoutSeconds);
        while (!condition())
        {
            if (_testClock > end) return false;
            if ((Time.GetTicksMsec() - wall0) / 1000.0 > cap)
            {
                GD.Print(FormattableString.Invariant($"[auto] wait for {timeoutSeconds:0.0} s: timeout (wall)"));
                return false;
            }
            await Frames(1);
        }
        return true;
    }

    async Task WaitUntil(Func<bool> condition, double timeoutSeconds)
    {
        double end = _testClock + timeoutSeconds;
        ulong wall0 = Time.GetTicksMsec();
        double cap = WallCap(timeoutSeconds);
        while (!condition())
        {
            if (_testClock > end)
            {
                GD.PushWarning("[auto] wait timed out");
                return;
            }
            if ((Time.GetTicksMsec() - wall0) / 1000.0 > cap)
            {
                GD.PushWarning("[auto] wait timed out: timeout (wall)");
                return;
            }
            await Frames(1);
        }
    }
}
