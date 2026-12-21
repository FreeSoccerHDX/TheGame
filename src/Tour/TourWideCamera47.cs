using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.47 (package A) "Vogelschau" (Game/WideCamera47.cs, MainWideCamera47.cs): tour step and MP step "widecam".
public partial class Main
{
    /// <summary>"widecam" notices of the server (test ops of GameAuthority.WideCamera47.cs and "camera-info").</summary>
    readonly List<string> _wideNotices = new();

    void OnWideNotice(GameEvent e)
    {
        if (e is NoticeEvent n && (n.Text.StartsWith(GameAuthority.WideCameraNotice) || n.Text.StartsWith(GameAuthority.CameraNotice)))
            lock (_wideNotices) _wideNotices.Add(n.Text);
    }

    /// <summary>Sends a test op and waits for the notice starting with <paramref name="prefix"/> (null after 6 s).</summary>
    async Task<string> WideAsk(DebugInterestCommand c, string prefix)
    {
        lock (_wideNotices) _wideNotices.Clear();
        _session.Actions.Send(c);
        string found = null;
        await WaitFor(() =>
        {
            if (!InGame) return true;
            lock (_wideNotices) found = _wideNotices.FirstOrDefault(t => t.StartsWith(prefix));
            return found != null;
        }, 6);
        return found;
    }

    /// <summary>A direction from the hero with land 650 m ahead and 650 m behind (else the first one).</summary>
    (double Dx, double Dz) WideDirection(double hx, double hz)
    {
        var p = _world.Player;
        for (int k = 0; k < 16; k++)
        {
            double a = 0.9 + k * Math.PI / 8, dx = Math.Cos(a), dz = Math.Sin(a);
            if (p.GroundAt(hx + dx * 670, hz + dz * 670) > 1f && p.GroundAt(hx - dx * 650, hz - dz * 650) > 1f
                && p.GroundAt(hx + dx * 450, hz + dz * 450) > 1f) return (dx, dz);
        }
        return (Math.Cos(0.9), Math.Sin(0.9));
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern IntPtr GetCurrentThread();
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern bool GetThreadTimes(IntPtr thread, out long created, out long exited, out long kernel, out long user);

    /// <summary>CPU time (ms) of the calling (main) thread; NaN off Windows.</summary>
    static double MainThreadCpuMs() =>
        OperatingSystem.IsWindows() && GetThreadTimes(GetCurrentThread(), out _, out _, out long k, out long u) ? (k + u) / 10000.0 : double.NaN;

    /// <summary>
    /// Flies the free camera towards (tx, tz) in steps of at most <paramref name="step"/> m a frame (as a held key does, through
    /// CameraRig.PanTo and its border) until it is there or the border stops it. Frames and the process's CPU time.
    /// </summary>
    async Task<(int Frames, double CpuMs, double MainMs)> WideFly(double tx, double tz, double step = 4)
    {
        var rig = _world.Rig;
        var proc = System.Diagnostics.Process.GetCurrentProcess();
        proc.Refresh();
        var cpu0 = proc.TotalProcessorTime;
        double main0 = MainThreadCpuMs();
        int frames = 0, still = 0;
        float edge = rig.EdgePanMargin;
        rig.EdgePanMargin = 0; // a mouse resting at the window edge would pan against the flight (MP run: 3.5 m short)
        try
        {
            for (int i = 0; i < 1500 && InGame; i++)
            {
                double fx = _world.FocusWorldX, fz = _world.FocusWorldZ, d = Dist(fx, fz, tx, tz);
                if (d < 1) break;
                double k = Math.Min(1, step / d);
                rig.PanTo(new Vector3((float)(fx + (tx - fx) * k - _world.OriginX), 0f, (float)(fz + (tz - fz) * k - _world.OriginZ)));
                await Frames(1);
                frames++;
                still = Dist(_world.FocusWorldX, _world.FocusWorldZ, fx, fz) < 0.05 ? still + 1 : 0;
                if (still >= 3) break; // the border holds it
            }
        }
        finally
        {
            rig.EdgePanMargin = edge;
        }
        proc.Refresh();
        return (frames, (proc.TotalProcessorTime - cpu0).TotalMilliseconds, MainThreadCpuMs() - main0);
    }

    /// <summary>CPU time (ms) of the process and of the main thread over <paramref name="frames"/> frames with the camera still.</summary>
    async Task<(double CpuMs, double MainMs)> WideIdleCpu(int frames)
    {
        var proc = System.Diagnostics.Process.GetCurrentProcess();
        proc.Refresh();
        var cpu0 = proc.TotalProcessorTime;
        double main0 = MainThreadCpuMs();
        for (int i = 0; i < frames && InGame; i++) await Frames(1);
        proc.Refresh();
        return ((proc.TotalProcessorTime - cpu0).TotalMilliseconds, MainThreadCpuMs() - main0);
    }

    static long WideId(string notice, int index)
    {
        var parts = notice?.Split(' ') ?? Array.Empty<string>();
        return parts.Length > index + 2 && long.TryParse(parts[index + 2], out long v) ? v : 0;
    }

    /// <summary>
    /// Tour step "widecam" (single player) and MP step "widecam" (role a, a guest of the dedicated server):
    /// 1. Without "Vogelschau" the free camera flown towards the clan's far quarter stops on the hero circle (190 m).
    /// 2. With it the camera flies along a chain of own chests (250, 450, 650 m) to 670 m from the hero; the hero stands
    ///    still, the badge names "Vogelschau", the world rebases on the camera, the ground there is ready, the server takes
    ///    the camera point (anchor Building) and the own workers there run exactly (single player) / send their positions
    ///    about five times a second (guest). CPU per frame while flying vs. standing is printed.
    /// 3. A foreign clan's chest 650 m the other way: a map click there stays on the own land; a forged camera point there
    ///    is pulled back by the server (Clamped) and its workers are not in the interest.
    /// 4. H (cam_to_hero) brings the camera back to the hero.
    /// Prints "[auto] widecam-…" (tour) / "[mp] widecam-…" (MP) lines with ok=….
    /// </summary>
    async Task TourWideCamera47(string dir) => await WideCamera47Step(mp: false);

    async Task MpWideCamera47() => await WideCamera47Step(mp: true);

    async Task WideCamera47Step(bool mp)
    {
        string tag = mp ? "[mp] widecam" : "[auto] widecam";
        var p = _world.Player;
        var rig = _world.Rig;
        double hx = p.WorldX, hz = p.WorldZ;
        float dist0 = rig.TargetDistance, pitch0 = rig.TargetPitch, edge0 = rig.EdgePanMargin;
        rig.EdgePanMargin = 0; // the mouse at the window edge must not move the camera during the step
        var chests = new List<long>();
        long foreignChest = 0;
        var foreignUnits = new List<long>();
        var workers = new List<long>();
        double qx = hx, qz = hz;
        var lines = new List<string>();
        void Line(string key, bool ok, string text) => lines.Add($"{tag}-{key}: {text} ok={ok}");
        _session.Actions.EventReceived += OnWideNotice;
        try
        {
            if (!mp && _authority == null)
            {
                Line("limit", false, "no local authority");
                return;
            }
            rig.SetFreeMode(false);
            if (_session.Clock is { } clock) // the morning of the same day: workers do not go to sleep
                _session.Actions.Send(new DebugSeasonCommand("hours", Hours: Math.Floor(clock.TotalHours / 24.0) * 24.0 + 9.0));
            _session.Actions.Send(new DebugTechCommand(WideCameraRules.Tech, false));
            await WaitFor(() => !InGame || !LocalWideCamera, 5);
            await Frames(2);
            if (!InGame) return;

            // The clan's land: a chain of chests, workers at the far one; a foreign clan's chest the other way.
            var (dx, dz) = WideDirection(hx, hz);
            foreach (double r in new[] { 250.0, 450.0, 650.0 })
            {
                string n = await WideAsk(new DebugInterestCommand("widecam-land", hx + dx * r, hz + dz * r, 0), GameAuthority.WideCameraNotice + "land ");
                if (WideId(n, 0) is > 0 and var id) chests.Add(id);
            }
            string fn = await WideAsk(new DebugInterestCommand("widecam-land", hx - dx * 650, hz - dz * 650, 1), GameAuthority.WideCameraNotice + "land ");
            foreignChest = WideId(fn, 0);
            for (int i = 1; WideId(fn, i) is > 0 and var u; i++) foreignUnits.Add(u);
            qx = hx + dx * 670;
            qz = hz + dz * 670;
            var known = _session.Units.All.Select(u => u.Id).ToHashSet();
            _session.Actions.Send(new DebugSpawnWorkersCommand(3, qx + 10, qz));
            await WaitFor(() => !InGame || _session.Units.All.Count(u => !known.Contains(u.Id) && u.Kind == UnitRules.Worker && u.Team == VillageRules.LocalTeam) >= 3, 8);
            workers.AddRange(_session.Units.All.Where(u => !known.Contains(u.Id) && u.Kind == UnitRules.Worker && u.Team == VillageRules.LocalTeam).Select(u => u.Id));
            _session.Actions.Send(new UnitOrderCommand(workers, UnitOrder.Move, qx - 15, qz + 10));
            await WaitFor(() => !InGame || chests.All(id => _session.Buildings.Get(id) != null), 6);
            if (!InGame) return;

            // 1. Without the research: the hero circle.
            rig.SetFreeMode(true);
            rig.SetView(rig.Focus, (float)Math.Atan2(-dx, -dz), 50f, 85f);
            var (f0, _, _) = await WideFly(qx, qz);
            double reach0 = Dist(_world.FocusWorldX, _world.FocusWorldZ, p.WorldX, p.WorldZ);
            Line("limit", reach0 <= rig.FreeRadius + 0.5 && reach0 > rig.FreeRadius - 5 && !rig.WideFree,
                Inv($"chests {chests.Count}/3, without Vogelschau the free camera stops {reach0:0.0} m from the hero (circle {rig.FreeRadius:0} m) after {f0} frames"));

            // 2. With the research: along the land to the far quarter.
            _session.Actions.Send(new DebugTechCommand(WideCameraRules.Tech, true));
            bool researched = await WaitFor(() => !InGame || (LocalWideCamera && rig.WideFree), 6);
            RefreshWideCamera();
            await Frames(3);
            if (!InGame) return;
            var (idleCpu, idleMain) = await WideIdleCpu(60);
            ulong flyStart = SimMsec();
            var (frames, flyCpu, flyMain) = await WideFly(qx, qz);
            double flySeconds = (SimMsec() - flyStart) / 1000.0;
            double atQuarter = Dist(_world.FocusWorldX, _world.FocusWorldZ, qx, qz);
            double heroMoved = Dist(p.WorldX, p.WorldZ, hx, hz);
            var badge = _hud?.GetNodeOrNull<FreeCameraBadge>("FreeCamera");
            bool badgeOk = badge != null && badge.Visible && badge.Text.Contains(WideCameraRules.TextBadge);
            bool rebased = Math.Abs(rig.Focus.X) <= 520 && Math.Abs(rig.Focus.Z) <= 520;
            Line("fly", researched && atQuarter < 2 && heroMoved < 0.05 && badgeOk && rebased,
                Inv($"with Vogelschau the camera flies {Dist(_world.FocusWorldX, _world.FocusWorldZ, hx, hz):0} m from the hero (target off by {atQuarter:0.0} m) in {frames} frames, hero moved {heroMoved:0.00} m, badge '{badge?.Text.Split('\n')[0]}', rebased {rebased} (local focus {rig.Focus.X:0},{rig.Focus.Z:0})"));

            // Loading at the far quarter: the ground, the camera point, the units.
            ulong t0 = SimMsec();
            bool ground = await WaitFor(() => !InGame || _world.Terrain.ReadyAt(qx, qz), 12);
            double groundSeconds = (SimMsec() - t0) / 1000.0;
            await Wait(1.0); // a camera report (twice a second at most)
            string camInfo = null;
            bool unitsOk;
            string unitsText;
            if (!mp)
            {
                bool exact = await WaitFor(() => !InGame || (workers.Count == 3 && workers.All(id => !_authority.IsUnitCoarse(id))), 5);
                var anchor = _authority.CameraAnchorOf(NetConst.HostNetId);
                camInfo = anchor.ToString();
                unitsOk = exact && anchor == CameraFocusRules.Anchor.Building;
                unitsText = Inv($"camera anchor {anchor}, {workers.Count(id => !_authority.IsUnitCoarse(id))}/{workers.Count} workers exact");
            }
            else
            {
                camInfo = await WideAsk(new DebugInterestCommand("camera-info", 0, 0), GameAuthority.CameraNotice);
                _session.Actions.Send(new UnitOrderCommand(workers, UnitOrder.Move, qx + 15, qz - 10));
                var last = new Dictionary<long, (double, double)>();
                var times = new List<double>();
                ulong tw = SimMsec();
                while (InGame && (SimMsec() - tw) / 1000.0 < 6.0 && times.Count < 12)
                {
                    await Frames(1);
                    if (workers.Count == 0 || _session.Units.Get(workers[0]) is not { } u) continue;
                    if (last.TryGetValue(u.Id, out var l) && (l.Item1 != u.X || l.Item2 != u.Z)) times.Add(SimMsec() / 1000.0);
                    last[u.Id] = (u.X, u.Z);
                }
                double mean = times.Count >= 2 ? (times[^1] - times[0]) / (times.Count - 1) : double.NaN;
                unitsOk = workers.Count == 3 && camInfo != null && camInfo.EndsWith(" Building") && times.Count >= 8 && mean < 0.45;
                unitsText = Inv($"server: {camInfo}, worker position updates {times.Count} in up to 6 s (mean {mean:0.00} s)");
            }
            Line("load", ground && unitsOk,
                Inv($"ground ready after {groundSeconds:0.0} s {ground}, {unitsText}; CPU per frame flying ({frames} frames, {flySeconds:0.0} s) process {flyCpu / Math.Max(1, frames):0.0} ms, main thread {flyMain / Math.Max(1, frames):0.0} ms; standing process {idleCpu / 60:0.0} ms, main thread {idleMain / 60:0.0} ms"));

            // 3. Foreign land: the camera does not go there, the server does not show it.
            var fc = foreignChest > 0 ? _session.Buildings.Get(foreignChest) : null;
            double fx0 = hx - dx * 650, fz0 = hz - dz * 650;
            rig.PanTo(new Vector3((float)(fx0 - _world.OriginX), 0f, (float)(fz0 - _world.OriginZ))); // like a map click
            await Frames(2);
            double clickOff = Dist(_world.FocusWorldX, _world.FocusWorldZ, fx0, fz0);
            rig.SetFreeMode(false);
            _camReportsPaused = true;
            await Frames(2);
            _session.Actions.Send(new CameraFocusCommand(fx0, fz0));
            await Wait(1.0);
            string spyInfo = await WideAsk(new DebugInterestCommand("camera-info", 0, 0), GameAuthority.CameraNotice);
            int seen = 0;
            foreach (long id in foreignUnits)
            {
                string s = await WideAsk(new DebugInterestCommand("widecam-sees", 0, 0, (int)id), GameAuthority.WideCameraNotice + "sees ");
                if (s == null || s.EndsWith(" True")) seen++;
            }
            _camReportsPaused = false;
            Line("foreign", fc != null && clickOff > 300 && spyInfo != null && spyInfo.EndsWith(" Clamped") && foreignUnits.Count == 2 && seen == 0,
                Inv($"foreign chest {(fc != null ? "known" : "missing")}, a click on it leaves the camera {clickOff:0} m away, forged point: {spyInfo}, foreign workers in the interest {seen}/{foreignUnits.Count}"));

            // 4. Back to the hero with H.
            rig.SetFreeMode(true);
            await Frames(2);
            PressKey(Key.H);
            bool back = await WaitFor(() => !InGame || (!rig.FreeMode && Dist(_world.FocusWorldX, _world.FocusWorldZ, p.WorldX, p.WorldZ) < 3), 5);
            Line("back", back && !rig.FreeMode, Inv($"H: free camera off {!rig.FreeMode}, camera {Dist(_world.FocusWorldX, _world.FocusWorldZ, p.WorldX, p.WorldZ):0.0} m from the hero"));
        }
        catch (Exception e)
        {
            GD.PushError($"{tag} failed: {e}");
            Line("error", false, e.Message);
        }
        finally
        {
            _session.Actions.EventReceived -= OnWideNotice;
            _camReportsPaused = false;
            rig.EdgePanMargin = edge0;
            if (InGame)
            {
                rig.SetFreeMode(false);
                rig.ZoomTo(dist0, pitch0);
                _session.Actions.Send(new DebugInterestCommand("camera-clear", qx, qz, 60));
                foreach (long id in chests.Append(foreignChest).Where(id => id > 0))
                    _session.Actions.Send(new DebugInterestCommand("widecam-remove", 0, 0, (int)id));
                _session.Actions.Send(new DebugTechCommand(WideCameraRules.Tech, false));
                await Wait(0.5);
            }
            foreach (string l in lines) GD.Print(l);
        }
    }
}
