using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.33 (stage 50 "Stabilisierung", agent T): reliability of the long tour.
// - TourHealthLog counts the "[auto] <key>: … ok=True/False" lines per tour step (a Godot Logger sees every print) and
//   Main prints "[auto] tour health: …" before "[auto] done": steps, checks, failures and the failed checks by step.
// - EnsureTreesNear: steps that need trees in reach of a drop-off plant their own (GameAuthority.DebugPlantGrownTrees)
//   instead of relying on the trees the earlier steps left standing.
public partial class Main
{
    TourHealthLog _tourHealth;

    /// <summary>Starts counting "[auto] … ok=" lines per step (once per run).</summary>
    void StartTourHealth()
    {
        if (_tourHealth != null) return;
        _tourHealth = new TourHealthLog();
        OS.AddLogger(_tourHealth);
    }

    /// <summary>The tour step whose lines are counted from now on.</summary>
    void TourHealthStep(string key)
    {
        if (_tourHealth != null) _tourHealth.Step = key;
        HangMark("tour " + key); // 0.44 (MainHangWatch44.cs)
        // 0.34 (agent T): seconds per step for tools/test_parallel.ps1, which balances its tour shards by them.
        ulong now = Time.GetTicksMsec();
        if (_tourStepKey != null) _tourStepSeconds[_tourStepKey] = (now - _tourStepStart) / 1000.0;
        _tourStepKey = key == "end" ? null : key;
        _tourStepStart = now;
    }

    string _tourStepKey;
    ulong _tourStepStart;
    readonly Dictionary<string, double> _tourStepSeconds = new();

    /// <summary>Prints "[auto] tour health: …" (one summary line, then one line per step with failures).</summary>
    void PrintTourHealth()
    {
        if (_tourHealth == null) return;
        var rows = _tourHealth.Snapshot();
        int checks = rows.Sum(r => r.Ok + r.Failed), failed = rows.Sum(r => r.Failed);
        var bad = rows.Where(r => r.Failed > 0).ToList();
        GD.Print($"[auto] tour health: {rows.Count} steps, {checks} checks, {failed} failed"
                 + (bad.Count > 0 ? $" in {string.Join(", ", bad.Select(r => $"{r.Step} {r.Failed}/{r.Ok + r.Failed}"))}" : "")
                 + $" | per step: {string.Join(" ", rows.Select(r => $"{r.Step}={r.Ok}/{r.Ok + r.Failed}"))}");
        foreach (var r in bad)
            foreach (var line in r.FailedLines)
                GD.Print($"[auto] tour health: failed in {r.Step}: {line}"); // 0.34: in full (tools/test_parallel.ps1 lists these lines)
        if (_tourStepSeconds.Count > 0) // 0.34: "[auto] tour time: key=seconds …" (tools/test_parallel.ps1 keeps them in tools/tour_times.json)
            GD.Print("[auto] tour time: " + string.Join(" ", _tourStepSeconds.Select(kv => Inv($"{kv.Key}={kv.Value:0.0}"))));
    }

    /// <summary>
    /// 0.33 (tools/mp_test.ps1, --log-time): the dedicated server logs a gradual weather change of its own clock like the
    /// clients do (MpWatchSeasons): "[mp] weather-ramp~ …" at its start and "[mp] weather-ramp@5 …" with the mix after 5 s,
    /// so the storm ramp of a client is always compared with the authority, also when no other client saw it live.
    /// </summary>
    async void ServerWatchWeatherRamp(Net.GameAuthority authority, WorldClock clock)
    {
        bool seen = false, mid = false;
        while (IsInstanceValid(this) && authority.Clock == clock)
        {
            await Wait(0.25);
            if (clock.RampFrom is { } from)
            {
                if (!seen) GD.Print(Inv($"[mp] weather-ramp~ from={from} to={clock.WeatherOverride?.ToString() ?? "schedule"} seconds={clock.RampSeconds:0.0}"));
                seen = true;
                if (!mid && clock.RampSeconds >= 5)
                {
                    var m = clock.Weather.Mix;
                    GD.Print(Inv($"[mp] weather-ramp@5 to={clock.WeatherOverride?.ToString() ?? "schedule"} seconds={clock.RampSeconds:0.00} clouds={m.Clouds:0.000} storm={m.Storm:0.000}"));
                    mid = true;
                }
            }
            else seen = mid = false;
        }
    }

    /// <summary>
    /// A live tree within the gather area of one of the team's drop-offs (town centre first). When fewer than
    /// <paramref name="want"/> stand in reach of the town centre, grown trees are planted 14–30 m from it.
    /// Returns the tree nearest to the town centre, or null.
    /// </summary>
    ResourceNode EnsureTreesNear(int team, int want = 4)
    {
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
        if (tc == null || _authority == null) return null;
        var f = tc.GetFootprint();
        double reach = JobRules.GatherAreaRadius - 8;
        bool Live(ResourceNode n) => n.IsTree && !_session.Changes.IsDepleted(n.Id) && f.DistanceTo(n.X, n.Z) < reach;
        int have = _world.Resources.Near(f.CenterX, f.CenterZ, reach + 10).Count(Live);
        if (have < want)
        {
            int n = _authority.DebugPlantGrownTrees(f.CenterX, f.CenterZ, Math.Max(f.W, f.D) / 2.0 + 10, reach - 4, want - have);
            GD.Print($"[auto] tour: {have} live trees in reach of the town centre, planted {n}");
        }
        return FindNode(f.CenterX, f.CenterZ, Live, 96);
    }
}

/// <summary>Counts "[auto] … ok=True/False" lines per tour step (Godot logger, any thread).</summary>
public sealed partial class TourHealthLog : Godot.Logger
{
    static readonly Regex OkLine = new(@"^\[auto\] .*\bok=(True|False)\b", RegexOptions.Compiled | RegexOptions.Singleline);
    readonly object _lock = new();
    readonly List<Row> _rows = new();
    string _step = "start";

    public sealed class Row
    {
        public string Step;
        public int Ok, Failed;
        public readonly List<string> FailedLines = new();
    }

    public string Step
    {
        get { lock (_lock) return _step; }
        set { lock (_lock) _step = string.IsNullOrEmpty(value) ? "?" : value; }
    }

    public override void _LogMessage(string message, bool error)
    {
        if (error || message == null || !message.StartsWith("[auto]") || message.StartsWith("[auto] tour health")) return;
        var m = OkLine.Match(message); // the last "ok=" of the line (some lines span several text lines)
        if (!m.Success) return;
        lock (_lock)
        {
            var row = _rows.LastOrDefault(r => r.Step == _step);
            if (row == null) _rows.Add(row = new Row { Step = _step });
            if (m.Groups[1].Value == "True") row.Ok++;
            else
            {
                row.Failed++;
                row.FailedLines.Add(message.Replace('\n', ' ').Trim());
            }
        }
    }

    public List<Row> Snapshot()
    {
        lock (_lock) return _rows.ToList();
    }
}
