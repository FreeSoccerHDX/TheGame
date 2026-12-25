using System;

namespace Gnomeworks.Game;

/// <summary>
/// 0.51 "Bis zum Morgen vorspulen": who may start it and when it ends, and how fast it runs. The world really runs (whole
/// ticks, nothing is skipped), a frame just runs more of them: as many as fit into <see cref="BudgetMs"/>, at most
/// <see cref="MaxSpeed"/> times the normal speed. A large village therefore gets a slower fast-forward, not a slow picture.
/// Started from the bar with the game speed under the same rule (GameSpeedRules.MayChange). Godot-free (CoreTests);
/// Main side: MainFastForward51.cs.
/// </summary>
public sealed class FastForward
{
    public const int StartSpeed = 3, MaxSpeed = 12;
    /// <summary>Milliseconds of simulation in one frame.</summary>
    public const double BudgetMs = 14;
    /// <summary>Real seconds between two looks at the speed (figures would jerk with a new one every frame).</summary>
    public const double AdaptSeconds = 0.25;
    /// <summary>Health the hero may lose before it stops.</summary>
    public const float HeroLoss = 1f;

    public const string TextStart = "Vorspulen bis zum Morgen (5 Uhr)";
    public const string TextMorning = "Guten Morgen! Das Vorspulen ist zu Ende.";
    public const string TextCancelled = "Vorspulen abgebrochen";
    public const string TextOnlyNight = "Vorspulen geht nur nachts, von 22 bis 5 Uhr.";
    public const string TextNotNow = "Vorspulen geht nicht, solange Gefahr droht.";
    public const string TextDanger = "Vorspulen angehalten: Gefahr!";
    public const string TextHunger = "Vorspulen angehalten: Arbeiter hungern.";
    public const string TextHero = "Vorspulen angehalten: Dein Held verliert Leben.";

    double _until, _ms, _ticks, _time;
    int _frames;
    float _health;

    public bool Active { get; private set; }
    /// <summary>Times the normal speed now.</summary>
    public int Speed { get; private set; } = 1;

    /// <summary>It is night on a running clock: there is a morning to wait for.</summary>
    public static bool Offered(WorldClock clock) => clock is { Frozen: false } && SleepRules.IsRestHour(clock.HourOfDay);

    /// <summary>Total hours of the next morning (SleepRules.RestToHour).</summary>
    public static double Morning(double totalHours)
    {
        double m = Math.Floor(totalHours / 24) * 24 + SleepRules.RestToHour;
        return m > totalHours ? m : m + 24;
    }

    public bool Start(WorldClock clock, float heroHealth)
    {
        if (Active || !Offered(clock)) return false;
        Active = true;
        Speed = StartSpeed;
        _until = Morning(clock.TotalHours);
        _health = heroHealth;
        _ms = _ticks = _time = 0;
        _frames = 0;
        return true;
    }

    public void Stop()
    {
        Active = false;
        Speed = 1;
    }

    /// <summary>After a tick: the morning is here (or somebody set or stopped the clock).</summary>
    public bool Over(WorldClock clock) => clock == null || clock.TotalHours >= _until || !Offered(clock);

    /// <summary>The hero lost health since the start (hunger, thirst, a fight); what he gains in between counts.</summary>
    public bool HeroHurt(float health)
    {
        _health = Math.Max(_health, health);
        return _health - health >= HeroLoss;
    }

    /// <summary>
    /// The frame has run enough: the time is used up. The ticks of the normal speed always run (<paramref name="delta"/>
    /// seconds of frame time), so fast-forward is never slower than without it.
    /// </summary>
    public static bool FrameFull(int ticks, double ms, double delta, double tickSeconds, int catchUp) =>
        ms >= BudgetMs && ticks >= Math.Clamp((int)Math.Ceiling(delta / tickSeconds), 1, catchUp);

    /// <summary>After a frame: what its ticks took; every <see cref="AdaptSeconds"/> the speed follows.</summary>
    public void Note(int ticks, double ms, double delta, double tickSeconds)
    {
        if (!Active || !(delta > 0)) return;
        _ticks += ticks;
        _ms += ms;
        _time += delta;
        _frames++;
        if (_time < AdaptSeconds || _ticks <= 0) return;
        double perTick = Math.Max(_ms / _ticks, 1e-4), frame = _time / _frames;
        Speed = (int)Math.Clamp(BudgetMs / perTick * tickSeconds / frame, 1, MaxSpeed);
        _ms = _ticks = _time = 0;
        _frames = 0;
    }

    /// <summary>The notice when a warning of this kind (WarningRules.Kind…) stops it; null = it goes on.</summary>
    public static string StopText(string warningKind) =>
        WarningRules.IsDanger(warningKind) ? TextDanger : warningKind == WarningRules.KindHunger ? TextHunger : null;
}
