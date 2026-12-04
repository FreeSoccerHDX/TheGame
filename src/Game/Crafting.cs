using System;
using System.Collections.Generic;

namespace ModularSandbox.Game;

/// <summary>
/// One entry of a crafting queue: <paramref name="Count"/> units of a recipe still to make
/// (at least 1). Only the first job of a queue runs: its current unit started at
/// <paramref name="StartedAt"/> (game time, WorldChanges.Now) and takes <paramref name="Duration"/>
/// seconds. Later jobs wait with StartedAt 0.
/// </summary>
public sealed record CraftJob(string RecipeId, int Count, double StartedAt, double Duration)
{
    /// <summary>0..1 progress of the current unit at game time <paramref name="now"/> (meaningful for the running job only).</summary>
    public double Progress(double now) =>
        Duration > 0 ? Math.Clamp((now - StartedAt) / Duration, 0.0, 1.0) : 1.0;

    /// <summary>Seconds until the current unit is finished (0 when due).</summary>
    public double UnitSecondsLeft(double now) => Math.Max(0.0, StartedAt + Duration - now);

    /// <summary>Seconds until the whole job is finished (running job: current unit plus the rest).</summary>
    public double TotalSecondsLeft(double now) => UnitSecondsLeft(now) + Math.Max(0, Count - 1) * Duration;
}

/// <summary>
/// Crafting queue of one player (roadmap stage 18). The authority changes it; clients mirror it
/// from CraftQueueEvent. Not saved (ingredients are only taken when a unit is finished). Godot-free.
/// </summary>
public sealed class CraftQueue
{
    readonly List<CraftJob> _jobs = new();

    public IReadOnlyList<CraftJob> Jobs => _jobs;

    /// <summary>The running job (first one), or null when the queue is empty.</summary>
    public CraftJob Current => _jobs.Count > 0 ? _jobs[0] : null;

    public int Count => _jobs.Count;

    /// <summary>Raised after every change of the queue.</summary>
    public event Action Changed;

    /// <summary>Replaces the whole queue (mirror of the server's) and raises Changed.</summary>
    public void Replace(IEnumerable<CraftJob> jobs)
    {
        _jobs.Clear();
        if (jobs != null)
        {
            foreach (var job in jobs)
            {
                if (job != null && job.Count > 0) _jobs.Add(job);
            }
        }
        Changed?.Invoke();
    }

    /// <summary>Copy of the jobs (for CraftQueueEvent).</summary>
    public List<CraftJob> ToList() => new(_jobs);

    /// <summary>Appends a job (Count must be at least 1) and raises Changed.</summary>
    public void Add(CraftJob job)
    {
        if (job == null || job.Count <= 0) return;
        _jobs.Add(job);
        Changed?.Invoke();
    }

    /// <summary>Replaces job <paramref name="index"/> (Count 0 or less removes it) and raises Changed.</summary>
    public void Set(int index, CraftJob job)
    {
        if (index < 0 || index >= _jobs.Count) return;
        if (job == null || job.Count <= 0) _jobs.RemoveAt(index);
        else _jobs[index] = job;
        Changed?.Invoke();
    }

    /// <summary>Removes job <paramref name="index"/>; false if there is no such job. Raises Changed.</summary>
    public bool RemoveAt(int index)
    {
        if (index < 0 || index >= _jobs.Count) return false;
        _jobs.RemoveAt(index);
        Changed?.Invoke();
        return true;
    }

    /// <summary>Removes every job (raises Changed only if there was one).</summary>
    public void Clear()
    {
        if (_jobs.Count == 0) return;
        _jobs.Clear();
        Changed?.Invoke();
    }

    /// <summary>Units still to make of all jobs together.</summary>
    public int TotalUnits
    {
        get
        {
            int total = 0;
            foreach (var j in _jobs) total += j.Count;
            return total;
        }
    }
}
