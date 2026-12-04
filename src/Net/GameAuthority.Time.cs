using System;
using ModularSandbox.Game;

namespace ModularSandbox.Net;

// Day/night cycle and weather (roadmap stage 29): the authority owns the world clock.
public sealed partial class GameAuthority
{
    /// <summary>Real seconds between two TimeEvents to everybody (clients extrapolate in between).</summary>
    public const double TimeSyncInterval = 10.0;

    double _timeSync;

    /// <summary>World time and weather (the owner of the world sets seed, saved time and day length).</summary>
    public WorldClock Clock { get; set; } = new();

    /// <summary>Raised after each periodic TimeEvent went out (log lines of tests and the server).</summary>
    public event Action<WorldClock> ClockSynced;

    void TickClock(double dt)
    {
        Clock.Advance(dt);
        _timeSync += dt;
        if (_timeSync < TimeSyncInterval) return;
        _timeSync = 0;
        BroadcastClock();
    }

    /// <summary>Sends the clock to everybody now (after a time or weather change by debug/tests).</summary>
    public void BroadcastClock()
    {
        _timeSync = 0;
        Sink?.Broadcast(new TimeEvent(Clock.ToSync()));
        ClockSynced?.Invoke(Clock);
    }
}
