using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Godot;
using ModularSandbox.Game;
using ModularSandbox.Net;
using ModularSandbox.World;

namespace ModularSandbox;

// 0.19 multiplayer load test, server side (roadmap stage 47, tools/mp_load.ps1, docs/PERFORMANCE.md "0.19"):
//   --server-stats=SECONDS   every SECONDS one "[server] load: ..." line: authority tick median/p95/p99/max,
//                            server frame time, guests, bytes and packets per guest and second, last Welcome size.
//   --bench-populate=PRESET  a new or loaded server world gets the population of a load test preset
//                            (LoadBench.Populate: workers in camps, buildings, enemies; no fake players).
public partial class Main
{
    double _statsEvery = -1, _statsTime, _statsFrames;
    readonly List<double> _statsTicks = new();
    long _statsLast;

    void PopulateServer(GameAuthority authority, WorldGenerator gen)
    {
        if (!_args.Has("bench-populate")) return;
        var preset = LoadBench.Preset(_args.Get("bench-populate")) ?? LoadBench.Preset("small");
        var o = LoadBenchOptions.From(preset);
        o.WorldSize = gen.Width;
        o.WorldMin = gen.MinX;
        if (int.TryParse(_args.Get("bench-workers"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int w)) o.Workers = Math.Max(1, w);
        if (int.TryParse(_args.Get("bench-buildings"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int b)) o.Buildings = Math.Max(1, b);
        o.Seed = gen.Seed;
        // Workers stand where a guest spawns (the server's spawn point), the rest spread over the world.
        LoadBench.Populate(authority, o, (x, z) => gen.Height(x, z), gen.FindSpawn(), s => GD.Print(s), addPlayers: false);
    }

    /// <summary>Called by ProcessServer after the authority tick (started at <paramref name="tick0"/>).</summary>
    void ServerStats(double delta, long tick0)
    {
        if (_statsEvery < 0)
        {
            _statsEvery = double.TryParse(_args.Get("server-stats"), NumberStyles.Float, CultureInfo.InvariantCulture, out double s) && s > 0 ? s : 0;
            _statsLast = Stopwatch.GetTimestamp();
        }
        if (_statsEvery == 0) return;
        _statsTicks.Add((Stopwatch.GetTimestamp() - tick0) * 1000.0 / Stopwatch.Frequency);
        _statsFrames++;
        _statsTime += delta;
        if (_statsTime < _statsEvery) return;
        long now = Stopwatch.GetTimestamp();
        double seconds = Math.Max(1e-3, (now - _statsLast) / (double)Stopwatch.Frequency);
        _statsLast = now;
        _statsTime = 0;
        var sorted = _statsTicks.OrderBy(v => v).ToList();
        _statsTicks.Clear();
        var traffic = _server?.TakeTraffic() ?? new List<(int NetId, long Bytes, long Packets)>();
        double avgOut = traffic.Count == 0 ? 0 : traffic.Average(t => t.Bytes) / seconds;
        double maxOut = traffic.Count == 0 ? 0 : traffic.Max(t => t.Bytes) / seconds;
        double minOut = traffic.Count == 0 ? 0 : traffic.Min(t => t.Bytes) / seconds;
        double packets = traffic.Count == 0 ? 0 : traffic.Average(t => t.Packets) / seconds;
        double fps = _statsFrames / seconds;
        _statsFrames = 0;
        GD.Print(FormattableString.Invariant(
            $"[server] load: guests={traffic.Count} units={_authority?.Units.Count ?? 0} active={_authority?.UnitStats.ActiveUnits ?? 0} tick median={LoadBench.Percentile(sorted, 0.5):0.000} p95={LoadBench.Percentile(sorted, 0.95):0.000} p99={LoadBench.Percentile(sorted, 0.99):0.000} max={(sorted.Count > 0 ? sorted[^1] : 0):0.00} ms fps={fps:0.0} out/guest avg={avgOut:0} min={minOut:0} max={maxOut:0} B/s packets/guest={packets:0.0}/s welcome={(_server?.LastWelcomeBytes ?? 0) / 1024.0:0.0} KB"));
    }
}
