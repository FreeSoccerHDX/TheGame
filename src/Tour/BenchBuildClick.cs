using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.UI;
using static System.FormattableString;

namespace Gnomeworks;

// 0.52.1: does the picture stop when a building is chosen in the build menu for the first time?
//   <godot> --path . -- --bench-buildclick [--bench-hurry] --saves=DIR --settings=FILE
// Every building is chosen twice, its preview stands in front of the hero. "[buildclick]" lines: the longest frame after each
// choice, the time the choice itself took and the pipelines compiled while drawing. --bench-hurry: no wait in the main menu.
public partial class Main
{
    async Task RunBenchBuildClick()
    {
        try
        {
            await WaitUntil(() => _world?.Terrain?.IsSettled == true, 40);
            if (!_args.Has("bench-hurry")) await Wait(8); // the jobs of the menu (MainWarmUp49.cs)
            _menu.Visible = false;
            CreateWorld(new NewWorldRequest($"Click{DateTime.Now:HHmmss}", "4242", 10000, 10000));
            await WaitUntil(() => _state == State.Playing, 120);
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            if (!_args.Has("bench-hurry")) await Wait(3);
            GD.Print($"[buildclick] models ready {World.ModelStore.Ready}, prepared {World.ModelStore.Prepared}");
            var defs = BuildingDatabase.All.Where(d => !RampRules.IsRamp(d) && !WayRules.IsLevelSite(d)).ToList();
            // The Hütte first: the very first choice of a session also pays for the preview itself.
            defs = defs.OrderBy(d => d.Id == "building.house" ? 0 : 1).ToList();
            _hud.Build.PointerOverride = GetViewport().GetVisibleRect().Size * new Vector2(0.62f, 0.45f); // the mouse over open ground
            _hud.Build.Open();
            await Frames(3);
            var clock = new Stopwatch();
            for (int round = 1; round <= 2; round++)
            {
                var rows = new List<(string Id, double Longest, double Choice, double Ghost, ulong Compiled)>();
                foreach (var def in defs)
                {
                    var c0 = Compiled49();
                    clock.Restart();
                    _hud.Build.Select(def.Id);
                    double choice = clock.Elapsed.TotalMilliseconds;
                    clock.Restart();
                    await Frames(1); // the first picture with the preview
                    double ghost = clock.Elapsed.TotalMilliseconds, longest = 0;
                    for (int f = 0; f < 6; f++)
                    {
                        clock.Restart();
                        await Frames(1);
                        longest = Math.Max(longest, clock.Elapsed.TotalMilliseconds);
                    }
                    var c1 = Compiled49();
                    rows.Add((def.Id, Math.Max(longest, choice + ghost), choice, ghost, c1[3] - c0[3] + c1[2] - c0[2]));
                }
                GD.Print($"[buildclick] preview shown {_world.Buildings.GhostVisible}");
                GD.Print(Invariant($"[buildclick] round {round}: first {rows[0].Id} {rows[0].Longest:0} ms (choice {rows[0].Choice:0}, first picture {rows[0].Ghost:0}); median {rows.Select(r => r.Longest).OrderBy(v => v).ElementAt(rows.Count / 2):0.0} ms; over 30 ms: {rows.Count(r => r.Longest > 30)} of {rows.Count}"));
                GD.Print($"[buildclick] models ready {World.ModelStore.Ready}, prepared {World.ModelStore.Prepared}, made while choosing {World.ModelStore.MadeHere}");
                foreach (var r in rows.OrderByDescending(r => r.Longest).Take(14))
                    GD.Print(Invariant($"[buildclick]   {r.Id}: {r.Longest:0} ms (choice {r.Choice:0}, first picture {r.Ghost:0}, compiled {r.Compiled})"));
            }
        }
        catch (Exception e)
        {
            GD.Print($"[buildclick] failed: {e}");
        }
        GetTree().Quit(0);
    }
}
