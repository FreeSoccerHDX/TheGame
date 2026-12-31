using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using static System.FormattableString;

namespace Gnomeworks;

// 0.51: parts of the tour steps "speed44" (fast-forward to the morning) and "night44" (the evening rest switched in the
// town centre) and of the multiplayer group "speed44".
public partial class Main
{
    /// <summary>"Morgen »": hidden by day; at night a click runs many whole ticks per frame until 5:00; a click cancels, a hit stops it.</summary>
    async Task TourForward51(string dir, GameSpeedBar bar)
    {
        var clock = _authority.Clock;
        if (clock == null) return;
        double h0 = clock.TotalHours, day = Math.Floor(h0 / 24) * 24;
        bool frozen0 = clock.Frozen, spawning0 = _authority.EnemySpawning;
        async Task Press()
        {
            Click(bar.ForwardButton.GetGlobalRect().GetCenter());
            await Frames(3);
        }
        try
        {
            _authority.EnemySpawning = false;
            _authority.ClearEnemies();
            clock.Frozen = false;
            clock.TotalHours = day + 12;
            await Frames(3);
            bool byDay = bar.ForwardButton.Visible || ToggleFastForward();

            clock.TotalHours = day + 24 + 4; // one game hour before the morning
            await Frames(4);
            bool offered = bar.ForwardButton.Visible && !bar.ForwardButton.Disabled;
            await Press();
            bool runs = FastForwarding && GameSpeedNow > 1;
            await Shot(dir, "speed44_vorspulen");
            await Press();
            bool cancelled = !FastForwarding && GameSpeedNow == 1;
            GD.Print($"[auto] speed44: fast-forward: by day {byDay}, at night offered {offered}, a click starts it {runs}, a click cancels it {cancelled} ok={!byDay && offered && runs && cancelled}");

            // A hit on an own building ends it at once.
            var target = _session.Buildings.All.First(b => VillageRules.TeamOf(b) == VillageRules.LocalTeam && b.Construction == null);
            var hurt = _authority.Buildings.Get(target.Id);
            float damage0 = hurt.Damage;
            await Press();
            bool again = FastForwarding;
            _authority.HurtBuilding(hurt, 1, 0);
            bool stopped = !FastForwarding;
            hurt.Damage = damage0;
            _authority.Sink?.Broadcast(new BuildingUpsertEvent(hurt.Clone(), 0));
            GD.Print($"[auto] speed44: fast-forward: runs {again}, a hit on the village stops it {stopped} ok={again && stopped}");

            // An announced raid ends it too; while it is announced the button refuses, after it is called off it works again.
            clock.TotalHours = day + 24 + 4;
            await Frames(3);
            await Press();
            bool third = FastForwarding;
            _authority.Sink?.Broadcast(new RaidWarningEvent(60, target.X + 80, target.Z, "Osten", "klein"));
            await Frames(3);
            bool raidStops = !FastForwarding && GameSpeedNow == 1, refused = !ToggleFastForward();
            _authority.Sink?.Broadcast(new RaidWarningEvent(0, target.X + 80, target.Z, "Osten", "klein"));
            await Frames(3);
            bool free = ToggleFastForward();
            if (FastForwarding) ToggleFastForward();
            GD.Print($"[auto] speed44: fast-forward: runs {third}, an announced raid stops it {raidStops}, refused while announced {refused}, free afterwards {free} ok={third && raidStops && refused && free}");

            // To the morning: the clock moves only with the ticks that ran.
            clock.TotalHours = day + 24 + 4.5;
            await Frames(3);
            long t0 = _authority.SimTick;
            double from = clock.TotalHours, real = 0, longest = 0;
            int frames = 0, top = 0;
            if (!ToggleFastForward()) GD.Print("[auto] speed44: fast-forward did not start");
            while (FastForwarding && frames < 6000)
            {
                await Frames(1);
                double d = GetProcessDeltaTime();
                real += d;
                longest = Math.Max(longest, d);
                top = Math.Max(top, GameSpeedNow);
                frames++;
            }
            await Frames(2); // the speed of the next frame
            double hours = clock.TotalHours - from, simulated = (_authority.SimTick - t0) * SimStep, want = simulated * 24.0 / (clock.DayMinutes * 60.0);
            bool morning = !FastForwarding && clock.HourOfDay >= SleepRules.RestToHour && clock.HourOfDay < SleepRules.RestToHour + 0.1;
            bool honest = want > 0 && Math.Abs(hours - want) < 0.05 * want;
            GD.Print(Invariant($"[auto] speed44: fast-forward to {clock.HourOfDay:0.00} h: {simulated:0.0} s of the world in {real:0.0} s ({frames} frames, up to {top}×, longest {longest * 1000:0} ms), clock +{hours:0.000} h of {want:0.000}, then {GameSpeedNow}× ok={morning && honest && simulated > real && GameSpeedNow == 1}"));
        }
        finally
        {
            if (FastForwarding) ToggleFastForward();
            clock.TotalHours = h0;
            clock.Frozen = frozen0;
            _authority.EnemySpawning = spawning0;
            await Frames(3);
        }
    }

    /// <summary>At night in the town centre, tab "Arbeit": the switch off wakes the sleeping miller, on again lets him rest.</summary>
    async Task TourNightSwitch51(string dir, Building tc, long miller)
    {
        const int team = VillageRules.DefaultTeam;
        var p = _world.Player;
        double x0 = p.WorldX, z0 = p.WorldZ;
        var f = tc.GetFootprint();
        VillageWindow window = null;
        try
        {
            _world.TeleportPlayer(f.CenterX, f.Z0 + f.D + 1.2);
            await Wait(0.3);
            UseBuildingNow(tc);
            await Frames(3);
            window = VillageWindow.Find(_hud);
            window?.ShowTab(VillageWindow.TabWork);
            await Wait(0.6);
            async Task<bool> Press()
            {
                if (window?.NightRest is not { } box) return false;
                for (Node n = box; n != null; n = n.GetParent())
                    if (n is ScrollContainer sc) sc.EnsureControlVisible(box);
                await Frames(3);
                if (!UiDialogs.InView(box)) return false;
                Click(box.GetGlobalRect().GetCenter());
                await Wait(0.4);
                return true;
            }
            // The tour's world option is off (NightRestEnabled alone was switched on above): the window shows what it was told.
            _session.NightRest = true;
            await WaitFor(() => window?.NightRest?.ButtonPressed == true, 5); // the window looks once a second
            bool off = await Press() && !_authority.NightRestOf(team) && window.NightRest.ButtonPressed == false;
            bool awake = await WaitFor(() => !_authority.NightResting(miller), 5);
            await Shot(dir, "night44_schalter");
            bool on = await Press() && _authority.NightRestOf(team) && window.NightRest.ButtonPressed;
            bool rests = await WaitFor(() => _authority.NightResting(miller) || _authority.Units.Get(miller)?.Home != 0, 60);
            GD.Print($"[auto] night44: switch in the town centre: off by click {off}, the miller gets up {awake}, on {on}, he rests again {rests} ok={off && awake && on && rests}");
        }
        finally
        {
            window?.Close();
            CloseWindows49();
            _session.NightRest = false;
            if (_session.Village.RulesOf(team)?.Clone() is { } d)
            {
                d.NightRest = null; // as before the step
                _session.Village.SetRules(team, d);
            }
            _world.TeleportPlayer(x0, z0);
            await Frames(2);
        }
    }

    /// <summary>The host alone at night: fast-forward runs (the guest who joins ends it).</summary>
    async Task<bool> MpForwardStart51()
    {
        var clock = _authority?.Clock;
        if (clock == null) return false;
        clock.Frozen = false;
        clock.TotalHours = Math.Floor(clock.TotalHours / 24) * 24 + 24 + 22;
        await Frames(2);
        bool runs = ToggleFastForward();
        await Frames(3);
        return runs && FastForwarding;
    }

    /// <summary>The host switches the evening rest on; the guest reads it in his mirror, in this open village he may switch it too, and the host sees that (who may not: Rights49Tests).</summary>
    async Task MpNightSwitch51(bool host)
    {
        const int team = VillageRules.DefaultTeam;
        bool? Now() => _session?.Village?.RulesOf(team)?.NightRest;
        if (host)
        {
            await Wait(1);
            _session.Actions.Send(new NightRestCommand(true));
            bool on = await WaitFor(() => !InGame || Now() == true, 5);
            bool off = await WaitFor(() => !InGame || Now() == false, 20) && !_authority.NightRestOf(team);
            GD.Print($"[mp] speed44: evening rest switched on {on}, then off by the guest {off} ok={on && off}");
            return;
        }
        bool world = _session.NightRest;
        bool seen = await WaitFor(() => !InGame || Now() == true, 30);
        _session.Actions.Send(new NightRestCommand(false));
        bool own = await WaitFor(() => !InGame || Now() == false, 10);
        GD.Print($"[mp] speed44: evening rest: the world's setting {world}, the host's choice seen {seen}, his own one {own} ok={!world && seen && own}");
    }
}
