using ModularSandbox.Game;

namespace ModularSandbox.Net;

// 0.15 in-game profiler: the unit simulation hands its own per-part timings (the same ones the
// benchmark prints, see UnitSimStats) to the tick channel instead of measuring twice.
public sealed partial class GameAuthority
{
    /// <summary>The job board part of one tick (only called while the profiler is on).</summary>
    void ProfileUnits(long jobTicks)
    {
        Profiler.AddTicks("units.jobs", jobTicks);
        Profiler.UnitsActive = UnitStats.ActiveUnits;
        Profiler.UnitsCoarse = UnitStats.CoarseUnits;
        Profiler.UnitsTotal = Units.Count;
    }

    /// <summary>One 30-Hz unit step split into its parts (stopwatch ticks; only called while the profiler is on).</summary>
    void ProfileStep(long classify, long coarse, long search, long active, long separate, long net)
    {
        Profiler.AddTicks("units.step", classify + coarse + search + active + separate + net);
        Profiler.AddTicks("units.active", active, calls: 0, parent: "units.step");
        Profiler.AddTicks("units.coarse", coarse, calls: 0, parent: "units.step");
        Profiler.AddTicks("units.search", search, calls: 0, parent: "units.step");
        Profiler.AddTicks("units.separate", separate, calls: 0, parent: "units.step");
        Profiler.AddTicks("units.net", net, calls: 0, parent: "units.step");
        Profiler.AddTicks("units.classify", classify, calls: 0, parent: "units.step");
    }
}
