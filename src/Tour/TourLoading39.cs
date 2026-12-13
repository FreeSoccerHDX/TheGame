using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using ModularSandbox.Core;
using ModularSandbox.Game;
using ModularSandbox.UI;
using static System.FormattableString;

namespace ModularSandbox;

// 0.39 (agent F): how fast the loading screen appears and how long the main thread stands still while a world loads.
// "--load-probe=NAME[,NAME…]" (with --saves) loads these worlds from the menu and prints "[loadprobe]" lines (logged
// only, a measurement).
public partial class Main
{
    /// <summary>Longest gap between two frames while on (measurement; a wall clock on purpose, never part of a check).</summary>
    sealed class StallMeter
    {
        long _last;
        public bool On { get; private set; }
        public double WorstMs { get; private set; }
        public int Frames { get; private set; }

        public void Start()
        {
            On = true;
            WorstMs = 0;
            Frames = 0;
            _last = Stopwatch.GetTimestamp();
        }

        public void Frame()
        {
            if (!On) return;
            long now = Stopwatch.GetTimestamp();
            WorstMs = Math.Max(WorstMs, (now - _last) * 1000.0 / Stopwatch.Frequency);
            _last = now;
            Frames++;
        }

        public void Stop() => On = false;
    }

    readonly StallMeter _stall = new();

    async Task RunLoadProbe(string names)
    {
        await WaitUntil(() => _world.Terrain.IsSettled, 40);
        await Frames(60);
        foreach (string name in names.Split(','))
        {
            var save = SaveSystem.FindWorld(name);
            if (save == null)
            {
                GD.Print($"[loadprobe] no world '{name}'");
                continue;
            }
            await Frames(10);
            int drawn = 0;
            void PostDraw()
            {
                if (_loading.Visible) drawn++;
            }
            RenderingServer.FramePostDraw += PostDraw;
            _stall.Start();
            var t = Stopwatch.StartNew();
            LoadWorld(save);
            double call = t.Elapsed.TotalMilliseconds, shown = -1, prepared = -1, built = -1;
            while (_state != State.Playing && t.Elapsed.TotalSeconds < 400)
            {
                await Frames(1);
                if (shown < 0 && drawn > 0) shown = t.Elapsed.TotalMilliseconds;
                if (prepared < 0 && !PreparingWorld) prepared = t.Elapsed.TotalMilliseconds;
                if (prepared >= 0 && built < 0 && _world.Buildings?.Settled != false) built = t.Elapsed.TotalMilliseconds;
            }
            _stall.Stop();
            RenderingServer.FramePostDraw -= PostDraw;
            GD.Print(Invariant($"[loadprobe] '{name}': click handler {call:0} ms, loading screen drawn after {shown:0} ms, longest main-thread stall {_stall.WorstMs:0} ms, steps done after {prepared:0} ms, buildings after {built:0} ms, playing after {t.ElapsedMilliseconds} ms, {_stall.Frames} frames"));
            await Frames(60);
            EnterMenu();
            await WaitUntil(() => _world.Terrain.IsSettled, 40);
        }
        GetTree().Quit();
    }

    /// <summary>
    /// Tour step "loading39": the loading screen is drawn before any work on the world starts (counted in frames), shows the
    /// steps, a double click loads once, Esc does nothing, leaving in the middle ends in the menu with nothing loaded, and
    /// "Weiterspielen" and a new world take the same way. Ends in the tour world.
    /// </summary>
    async Task TourLoading39(string dir)
    {
        SaveInfo fresh = null;
        string folder = _save?.FolderPath;
        try
        {
            SaveNow(quiet: true);
            await WaitSaved();
            var hero = (X: _world.Player.WorldX, Z: _world.Player.WorldZ);
            int buildings = _session.Buildings.All.Count();
            EnterMenu();
            await Wait(0.5);
            var save = SaveSystem.ListWorlds().First(s => s.FolderPath == folder);

            // Counts drawn frames with the screen until the first work begins, and collects the step texts.
            async Task<(int Drawn, List<string> Steps)> Watch(bool esc = false)
            {
                int drawn = 0, before = -1;
                var steps = new List<string>();
                void PostDraw()
                {
                    if (_loading.Visible) drawn++;
                }
                RenderingServer.FramePostDraw += PostDraw;
                await WaitUntil(() =>
                {
                    if (before < 0 && (LoadWorkerBusy || _loading.Progress > 0)) before = drawn;
                    string step = _loading.StatusText.Split(':')[0];
                    if (_loading.Visible && (steps.Count == 0 || steps[^1] != step)) steps.Add(step);
                    if (esc && drawn == 3) PressKey(Key.Escape);
                    return _state != State.Loading;
                }, 90);
                RenderingServer.FramePostDraw -= PostDraw;
                return (before, steps);
            }

            // 1) A double click on a world.
            int runs0 = LoadRuns;
            _menu.ShowSinglePlayer();
            await Frames(2);
            LoadWorld(save);
            LoadWorld(save);
            bool atOnce = _loading.Visible && _state == State.Loading && !LoadWorkerBusy;
            _stall.Start();
            var watch = Watch(esc: true);
            await Frames(2);
            await Shot(dir, "loading39_screen");
            var (drawn, steps) = await watch;
            _stall.Stop();
            bool same = _state == State.Playing && _save?.FolderPath == folder && LoadRuns == runs0 + 1 && _session.Buildings.All.Count() == buildings
                        && Dist(_world.Player.WorldX, _world.Player.WorldZ, hero.X, hero.Z) < 1.5 && _world.Buildings.Settled;
            GD.Print(Invariant($"[auto] loading39: screen in the same frame {atOnce}, {drawn} frames drawn before the work, steps [{string.Join(" | ", steps)}], double click and Esc: {LoadRuns - runs0} run, same world {same} ok={atOnce && drawn >= 1 && steps.Count >= 4 && same}"));
            GD.Print(Invariant($"[auto] loading39: longest main-thread stall {_stall.WorstMs:0} ms in {_stall.Frames} frames (log only)"));

            // 2) Left while loading (like closing the window): back in the menu, nothing loaded, and it loads again.
            EnterMenu();
            await Wait(0.3);
            LoadWorld(save);
            await WaitUntil(() => LoadWorkerBusy, 20);
            EnterMenu();
            bool menu = _state == State.Menu && !_loading.Visible && !PreparingWorld;
            await WaitUntil(() => !LoadWorkerBusy, 60);
            await Frames(10);
            bool nothing = _state == State.Menu && _session == null && _save == null && !_overlay.IsOpen;
            GD.Print($"[auto] loading39: left while loading: menu {menu}, nothing loaded afterwards {nothing} ok={menu && nothing}");

            // 3) "Weiterspielen" with a real click, at UI scale 1.25.
            _menu.ShowSinglePlayer();
            await Wait(0.3);
            int runs1 = LoadRuns;
            var button = _menu.FindChildren("*", "Button", true, false).OfType<Button>().FirstOrDefault(b => b.IsVisibleInTree() && b.Text.StartsWith("Weiterspielen"));
            if (button != null) Click(button.GetGlobalRect().GetCenter());
            bool contAtOnce = _loading.Visible && _state == State.Loading;
            var (contDrawn, contSteps) = await Watch();
            bool cont = _state == State.Playing && LoadRuns == runs1 + 1 && _save?.FolderPath == folder;
            GD.Print($"[auto] loading39: button '{button?.Text}' screen in the same frame {contAtOnce}, {contDrawn} frames before the work, first step '{contSteps.FirstOrDefault()}', loaded the newest world {cont} ok={contAtOnce && contDrawn >= 1 && cont}");

            // 4) A new world.
            EnterMenu();
            await Wait(0.3);
            CreateWorld(new NewWorldRequest("Ladetest " + DateTime.Now.ToString("HHmmss"), "39", 4000, 4000));
            bool newAtOnce = _loading.Visible && _state == State.Loading && !LoadWorkerBusy;
            var (newDrawn, newSteps) = await Watch();
            fresh = _save;
            bool created = _state == State.Playing && fresh != null && fresh.FolderPath != folder && SaveSystem.ListWorlds().Any(s => s.FolderPath == fresh.FolderPath);
            GD.Print($"[auto] loading39: new world: screen in the same frame {newAtOnce}, {newDrawn} frames before the work, steps [{string.Join(" | ", newSteps)}], playing {created} ok={newAtOnce && newDrawn >= 1 && created}");
        }
        catch (Exception e)
        {
            GD.Print($"[auto] loading39: failed {e.Message} ok=False");
        }
        finally
        {
            EnterMenu();
            await WaitSaved();
            if (fresh != null && fresh.FolderPath != folder) SaveSystem.DeleteWorld(fresh);
            LoadWorld(SaveSystem.ListWorlds().First(s => s.FolderPath == folder));
            await WaitUntil(() => _state == State.Playing, 90);
            await Wait(0.5);
            GD.Print($"[auto] loading39: back in the tour world ok={_state == State.Playing && _save?.FolderPath == folder}");
        }
    }
}
