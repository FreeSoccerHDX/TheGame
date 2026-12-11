using System;
using System.Collections.Generic;
using System.IO;
using ModularSandbox.Game;

namespace ModularSandbox.CoreTests;

/// <summary>0.15 controls: right click routing, compass steps, placement look, age advance time display.</summary>
public static class ControlTests
{
    public static void Register(Action<string, Action> add)
    {
        add("controls: right click orders selected workers, else the hero walks (not in the free camera); Alt lets the hero walk", RightClick);
        add("controls: compass clicks turn to the next 90° (Shift 45°) step and back to north", CompassSteps);
        add("controls: too far alone is orange 'Zu weit weg – der Held läuft hin', too far and blocked is red with both lines", PlacementLookRules);
        add("controls: age advance time display (duration text, smooth progress between updates, pause)", AgeClock);
        add("0.34: the hero selected in the free camera walks on a right click; the build tab 'Lager' (Spieler) holds the player stations", Ui34);
    }

    static void RightClick()
    {
        Assert.Equal(RightClickRoute.OrderWorkers, ControlRules.RouteRightClick(3, false, false), "hero mode with selection");
        Assert.Equal(RightClickRoute.HeroWalk, ControlRules.RouteRightClick(0, false, false), "hero mode without selection");
        Assert.Equal(RightClickRoute.HeroWalk, ControlRules.RouteRightClick(2, false, true), "Alt: hero walks despite a selection");
        Assert.Equal(RightClickRoute.OrderWorkers, ControlRules.RouteRightClick(1, true, false), "free camera with selection");
        Assert.Equal(RightClickRoute.None, ControlRules.RouteRightClick(0, true, false), "free camera without selection");
        Assert.Equal(RightClickRoute.None, ControlRules.RouteRightClick(4, true, true), "free camera, Alt: hero stands still");
    }

    static void Ui34()
    {
        Assert.Equal(RightClickRoute.HeroWalk, ControlRules.RouteRightClick(0, true, false, heroSelected: true), "free camera, hero selected: he walks");
        Assert.Equal(RightClickRoute.None, ControlRules.RouteRightClick(0, true, false, heroSelected: false), "free camera, nothing selected");
        Assert.Equal(RightClickRoute.OrderWorkers, ControlRules.RouteRightClick(2, true, false, heroSelected: true), "workers selected: they get the order");
        foreach (var id in new[] { "building.chest", "building.workbench", "building.campfire", "building.furnace", "building.saw" })
        {
            var def = BuildingDatabase.Get(id);
            Assert.True(def != null && def.Category == "Lager", $"{id} is in the player tab (category Lager, shown as Spieler)");
            Assert.Equal(BuildingRole.Player, BuildingRoleRules.RoleOf(def), $"{id} is a player building");
        }
        foreach (var def in BuildingDatabase.All)
            if (def.Category == "Lager") Assert.Equal(BuildingRole.Player, BuildingRoleRules.RoleOf(def), $"{def.Id} in the player tab is a player building");
        Assert.True(BuildingDatabase.Get("building.sawmill")?.Category == "Produktion", "village production stays under Produktion");
    }

    static void CompassSteps()
    {
        float q = ControlRules.QuarterTurn, e = ControlRules.EighthTurn;
        Assert.Near(q, ControlRules.NextCompassYaw(0f, q), 1e-5, "0 -> 90");
        Assert.Near(q, ControlRules.NextCompassYaw(0.3f, q), 1e-5, "17° -> 90");
        Assert.Near(2 * q, ControlRules.NextCompassYaw(q - 0.001f, q), 1e-5, "nearly 90 counts as 90 -> 180");
        Assert.Near(4 * q, ControlRules.NextCompassYaw(3 * q, q), 1e-5, "270 -> 360 (north again)");
        Assert.Near(e, ControlRules.NextCompassYaw(0f, e), 1e-5, "Shift: 0 -> 45");
        Assert.Near(2 * e, ControlRules.NextCompassYaw(e + 0.1f, e), 1e-5, "Shift: 51° -> 90");
        Assert.Near(-q, ControlRules.NextCompassYaw(0f, q, backwards: true), 1e-5, "backwards 0 -> -90");
        Assert.Near(0f, ControlRules.NextCompassYaw(0.3f, q, backwards: true), 1e-5, "backwards 17° -> 0");
        Assert.Near(-2 * q, ControlRules.NextCompassYaw(-3 * q, q), 1e-5, "forward from -270 is -180");
    }

    static void PlacementLookRules()
    {
        var ok = ControlRules.Placement(false, null);
        Assert.Equal(PlacementLook.Ok, ok.Look, "free spot in reach");
        Assert.Equal("", ok.Text, "no hint");
        var far = ControlRules.Placement(true, null);
        Assert.Equal(PlacementLook.Far, far.Look, "free far spot is orange");
        Assert.Equal(ControlRules.TextFarWalk, far.Text, "far hint");
        var farSteep = ControlRules.Placement(true, BuildRules.TextTooSteep);
        Assert.Equal(PlacementLook.Blocked, farSteep.Look, "far and steep is red");
        Assert.Equal($"{BuildRules.TextTooFar}\n{BuildRules.TextTooSteep}", farSteep.Text, "both lines");
        var steep = ControlRules.Placement(false, BuildRules.TextTooSteep);
        Assert.Equal(PlacementLook.Blocked, steep.Look, "steep in reach is red");
        Assert.Equal(BuildRules.TextTooSteep, steep.Text, "one line");
        var noWalk = ControlRules.Placement(true, null, canWalk: false);
        Assert.Equal(PlacementLook.Blocked, noWalk.Look, "far without walking there is a blocker");
        Assert.Equal(BuildRules.TextTooFar, noWalk.Text, "only 'Zu weit weg'");
    }

    static void AgeClock()
    {
        Assert.Equal("0:00", ControlRules.FormatDuration(0), "zero");
        Assert.Equal("0:01", ControlRules.FormatDuration(0.2), "rounded up");
        Assert.Equal("4:05", ControlRules.FormatDuration(245), "minutes");
        Assert.Equal("1:02:03", ControlRules.FormatDuration(3723), "hours");
        Assert.Equal("noch 4:05", ControlRules.RemainingText(245), "short remaining");
        Assert.Equal("noch ca. 10 min", ControlRules.RemainingText(600), "long remaining in minutes");

        // 0.36: updates every ~0.5 s with jitter, the server sends its speed (1 unit/s): the shown value moves on every
        // frame, never goes backwards, and the time left only counts down (no "up and down" from network jitter).
        var c = new ProgressClock();
        Assert.Near(10, c.Observe("age.village", 10, 0, 1), 1e-9, "first update");
        Assert.Near(10.25, c.Observe("age.village", 10, 0.25, 1), 0.02, "extrapolated with the server's speed");
        double shownPrev = 0, leftPrev = double.MaxValue;
        bool monotonic = true, countsDown = true;
        var rnd = new Random(7);
        double server = 10, nextUpdate = 0.5, sent = 0;
        for (double now = 0.25; now < 20; now += 1.0 / 60)
        {
            server = 10 + now; // the authority's real progress
            if (now >= nextUpdate) { sent = server; nextUpdate = now + 0.3 + rnd.NextDouble() * 0.5; } // jittery arrivals
            else if (sent == 0) sent = 10;
            double shownNow = c.Observe("age.village", sent, now, 1);
            double leftNow = c.Remaining(300, now) ?? -1;
            if (shownNow < shownPrev - 1e-12) monotonic = false;
            if (leftNow > leftPrev + 1e-9) countsDown = false;
            shownPrev = shownNow;
            leftPrev = leftNow;
            Assert.True(Math.Abs(shownNow - server) < 1.2, $"shown stays near the server ({shownNow:0.00} vs {server:0.00})");
        }
        Assert.True(monotonic, "never backwards with jittery updates");
        Assert.True(countsDown, "time left only counts down");
        Assert.Near(1, c.Rate, 1e-9, "rate is the server's");
        // An update behind the shown value does not pull it back.
        double before = c.Shown(20);
        Assert.True(c.Observe("age.village", before - 0.4 > sent ? before - 0.4 : sent, 20.01, 1) >= before, "no jump back on a late update");
        // Waiting (rate 0): paused, no time left, the value stays.
        double held = c.Observe("age.village", c.Shown(20), 20.5, 0);
        Assert.True(c.Paused, "paused");
        Assert.Equal<double?>(null, c.Remaining(300, 21), "no remaining time while paused");
        Assert.Near(held, c.Observe("age.village", held - 0.1 > 0 ? c.Shown(21) : held, 22, 0), 1e-9, "paused value stays");
        // Half speed from the server: the time left doubles at once, no guessing.
        c.Observe("age.village", c.Shown(22) + 0.01, 22.1, 0.5);
        var left = c.Remaining(300, 22.1);
        Assert.True(left is > 500 and < 600, $"remaining at half speed (got {left})");
        // A far-behind display (join) snaps forward; another job or a restart starts over.
        var j = new ProgressClock();
        j.Observe("age.town", 5, 0, 2);
        Assert.Near(50, j.Observe("age.town", 50, 0.1, 2), 0.5, "big catch-up snaps");
        Assert.Near(0, c.Observe("age.craft", 0, 23, 2), 1e-9, "new job");
        Assert.Near(2, c.Rate, 1e-9, "new job uses its server speed");

        // The age job of a queue: the running one.
        var t = new TechTeamData { Team = 1 };
        Assert.True(ControlRules.AgeJob(t) == null, "empty queue");
    }
}
