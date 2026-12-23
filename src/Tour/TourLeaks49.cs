using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.World;
using static System.FormattableString;

namespace Gnomeworks;

// 0.49: worlds that were left must be gone: entering and leaving again and again may not add nodes, objects or memory.
public partial class Main
{
    sealed record Leak49(double Nodes, double Orphans, double Objects, double Resources, double ManagedMb, double StaticMb, double VideoMb)
    {
        public override string ToString() => Invariant($"nodes {Nodes:0}, orphans {Orphans:0}, objects {Objects:0}, resources {Resources:0}, managed {ManagedMb:0.0} MB, static {StaticMb:0.0} MB, video {VideoMb:0.0} MB");
    }

    static Leak49 LeakCount49() => new(
        Performance.GetMonitor(Performance.Monitor.ObjectNodeCount), Performance.GetMonitor(Performance.Monitor.ObjectOrphanNodeCount),
        Performance.GetMonitor(Performance.Monitor.ObjectCount), Performance.GetMonitor(Performance.Monitor.ObjectResourceCount),
        GC.GetTotalMemory(true) / 1048576.0, OS.GetStaticMemoryUsage() / 1048576.0,
        RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.VideoMemUsed) / 1048576.0);

    [MethodImpl(MethodImplOptions.NoInlining)] // no local keeps the world alive
    void NoteWorld49(List<(string Name, WeakReference Ref)> left, int round)
    {
        left.Add(($"session {round}", new WeakReference(_session)));
        left.Add(($"authority {round}", new WeakReference(_authority)));
        left.Add(($"world view {round}", new WeakReference(_world)));
        left.Add(($"generator {round}", new WeakReference(_world.Generator)));
    }

    /// <summary>
    /// Tour step "leaks49" (after workers,village): loads the tour world and goes back to the menu five times. From the second round
    /// on neither nodes nor orphans grow, and the sessions, simulations and views of the worlds left before are collected
    /// (a static event handler would hold them). Prints "[auto] leaks49: … ok=…". Ends in the tour world.
    /// </summary>
    async Task TourLeaks49(string dir)
    {
        string folder = _save?.FolderPath;
        try
        {
            SaveNow(quiet: true);
            await WaitSaved();
            await WaitUntilTrue(() => ModelStore.Ready, 120); // its models stay for the whole session
            var counts = new List<Leak49>();
            var left = new List<(string Name, WeakReference Ref)>();
            for (int round = 0; round < 5; round++)
            {
                LeaveWorld(LeaveTarget.Menu);
                await WaitUntil(() => _state == State.Menu && !Leaving, 60);
                await WaitUntil(() => _world.Terrain.IsSettled, 40);
                await WaitSaved();
                await Frames(20);
                for (int i = 0; i < 3; i++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    await Frames(2);
                }
                counts.Add(LeakCount49());
                GD.Print($"[auto] leaks49: menu after round {round}: {counts[^1]}");
                if (round == 4) break;
                LoadWorld(SaveSystem.ListWorlds().First(s => s.FolderPath == folder));
                await WaitUntil(() => _state == State.Playing, 90);
                await Wait(1.0);
                NoteWorld49(left, round);
            }
            // The newest one may still be held by something that follows the current world until the next one comes.
            var held = left.Where(l => l.Ref.IsAlive && !l.Name.EndsWith(" 3")).Select(l => l.Name).ToList();
            var newest = left.Where(l => l.Ref.IsAlive && l.Name.EndsWith(" 3")).Select(l => l.Name).ToList();
            var (a, b) = (counts[1], counts[4]);
            bool steady = b.Nodes <= a.Nodes + 5 && b.Orphans <= a.Orphans && b.Objects <= a.Objects + 60;
            GD.Print(Invariant($"[auto] leaks49: rounds 2 to 5: nodes {b.Nodes - a.Nodes:+0;-0;0}, orphans {b.Orphans - a.Orphans:+0;-0;0}, objects {b.Objects - a.Objects:+0;-0;0}, resources {b.Resources - a.Resources:+0;-0;0}, managed {b.ManagedMb - a.ManagedMb:+0.0;-0.0;0} MB, static {b.StaticMb - a.StaticMb:+0.0;-0.0;0} MB, video {b.VideoMb - a.VideoMb:+0.0;-0.0;0} MB ok={steady}"));
            GD.Print($"[auto] leaks49: worlds left and still in memory: {(held.Count == 0 ? "none" : string.Join(", ", held))}; of the last one: {(newest.Count == 0 ? "nothing" : string.Join(", ", newest))} ok={held.Count == 0}");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] leaks49 failed: {e}");
            GD.Print("[auto] leaks49: exception ok=False");
        }
        finally
        {
            if (_state != State.Menu) EnterMenu();
            await WaitSaved();
            LoadWorld(SaveSystem.ListWorlds().First(s => s.FolderPath == folder));
            await WaitUntil(() => _state == State.Playing, 90);
            await Wait(0.5);
            GD.Print($"[auto] leaks49: back in the tour world ok={_state == State.Playing && _save?.FolderPath == folder}");
        }
    }
}
