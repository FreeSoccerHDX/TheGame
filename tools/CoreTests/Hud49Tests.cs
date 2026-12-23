using System;
using System.Collections.Generic;
using System.Linq;
using Gnomeworks.Game;

namespace Gnomeworks.CoreTests;

/// <summary>0.49 (package E): the rules of the HUD layout, the colours of the resource bar and the life of a warning line.</summary>
public static class Hud49Tests
{
    public static void Register(Action<string, Action> add)
    {
        add("hud49: the clock row stands beside the resource bar, shortens, then goes below it; no jumping back and forth", ClockRow);
        add("hud49: floors above obstacles, room of the event card and the feed, selection panel above the hero's bars", Floors);
        add("hud49: smallest text, names in the world keep a readable size", Text);
        add("hud49: food warns by the minutes it lasts, water by its amount, a full store only in amber", Alarms);
        add("hud49: states leave the warnings when they are solved, events after a minute, a notice repeats nothing", Warnings);
    }

    static void ClockRow()
    {
        // Resource bar 640 wide in the middle, clock with speed 400 wide (260 shortened).
        static HudClockRow Row(float screen, float bar, HudClockRow now = HudClockRow.Beside) => HudLayoutRules.ClockRow(screen * 0.5f + bar * 0.5f, screen, 400, 260, now);
        Assert.Equal(HudClockRow.Beside, Row(1920, 640), "1920: beside the bar");
        Assert.Equal(HudClockRow.Beside, Row(1600, 640), "1600: beside the bar");
        Assert.Equal(HudClockRow.BesideShort, Row(1600, 900), "1600 and a wide bar: shortened");
        Assert.Equal(HudClockRow.BelowShort, Row(1280, 900), "1280: below the bar, shortened beside the banners");
        Assert.Equal(HudClockRow.Below, HudLayoutRules.ClockRow(1500, 1600, 400, 260, HudClockRow.Beside), "a very wide bar: below it, in words");
        // The bar grows by a digit and shrinks again: the row stays below until there is clearly room.
        float edge = 1600 - HudLayoutRules.RightEdge - 400 - HudLayoutRules.RowGap;
        Assert.Equal(HudClockRow.Beside, HudLayoutRules.ClockRow(edge, 1600, 400, 260, HudClockRow.Beside), "just fits");
        Assert.Equal(HudClockRow.BesideShort, HudLayoutRules.ClockRow(edge + 1, 1600, 400, 260, HudClockRow.Beside), "a little too wide");
        Assert.Equal(HudClockRow.BesideShort, HudLayoutRules.ClockRow(edge, 1600, 400, 260, HudClockRow.BesideShort), "fits again by a hair: stays");
        Assert.Equal(HudClockRow.Beside, HudLayoutRules.ClockRow(edge - HudLayoutRules.RowSlack, 1600, 400, 260, HudClockRow.BesideShort), "clearly room: back");
    }

    static void Floors()
    {
        var bars = new HudBox(20, 560, 340, 96);
        var menu = new HudBox(200, 420, 880, 290);
        Assert.Equal(656f, HudLayoutRules.Floor(900, 1260, 656, new[] { bars }), "nothing in the strip: the rest place");
        Assert.Equal(560f - HudLayoutRules.Gap, HudLayoutRules.Floor(12, 324, 656, new[] { bars }), "above the hero's bars");
        Assert.Equal(420f - HudLayoutRules.Gap, HudLayoutRules.Floor(12, 324, 656, new[] { bars, menu }), "above the highest one");
        Assert.Equal(656f, HudLayoutRules.Floor(1080, 1260, 656, new[] { menu }), "touching edges do not count");
        Assert.Equal(656f, HudLayoutRules.Floor(0, 1280, 656, new[] { new HudBox() }), "an empty part is none");

        Assert.Equal(836f - 300f - HudLayoutRules.FeedRow, HudLayoutRules.CardRoom(300, 836), "the card leaves a feed row");
        Assert.Equal(200f, HudLayoutRules.CardRoom(200, 400), "little room: the card instead of the feed row");
        Assert.Equal(0f, HudLayoutRules.CardRoom(300, 420), "no room for a card");
        Assert.True(HudLayoutRules.FeedRoom(836, 300 + HudLayoutRules.CardRoom(300, 836)) >= 38f, "a full-height card leaves one feed row");
        Assert.True(float.IsPositiveInfinity(HudLayoutRules.FeedRoom(836, 0)), "empty column: no limit");
        Assert.Equal(0f, HudLayoutRules.FeedRoom(656, 700), "no room: no rows (they come back)");

        Assert.Equal(658f, HudLayoutRules.SelectionBottom(658, 400, 373, 480), "right of the hero's bars: at rest");
        Assert.Equal(480f - HudLayoutRules.Gap, HudLayoutRules.SelectionBottom(658, 120, 373, 480), "beside the inventory: above the bars");
        Assert.Equal(658f, HudLayoutRules.SelectionBottom(658, 120, 0, 0), "no bars shown");
    }

    static void Text()
    {
        Assert.Equal(14, HudLayoutRules.Font(11, 1f), "never below 14");
        Assert.Equal(18, HudLayoutRules.Font(18, 1f), "a big one stays");
        Assert.Equal(15, HudLayoutRules.Font(14, 0.8f), "1280x720: 12 real pixels need 15 units");
        Assert.Equal(14, HudLayoutRules.Font(14, 1.25f), "a big scale: 14 is enough");

        float Shown(float metres, float unitsPerMetre) => metres * unitsPerMetre * HudLayoutRules.LabelScale(metres, unitsPerMetre);
        Assert.Near(HudLayoutRules.LabelMin, Shown(0.34f, 5f), 1e-3, "far away: not smaller than readable");
        Assert.Near(HudLayoutRules.LabelMax, Shown(0.5f, 900f), 1e-3, "close: not over half the screen");
        Assert.Near(0.4f * 45f, Shown(0.4f, 45f), 1e-3, "in between: as it is");
        Assert.Equal(1f, HudLayoutRules.LabelScale(0, 10), "no text: unchanged");
    }

    static void Alarms()
    {
        double perMinute = StockAlarmRules.FoodPerMinute(20, 0);
        Assert.Near(40, perMinute, 1e-4, "20 workers eat 40 points a minute");
        Assert.True(StockAlarmRules.FoodPerMinute(20, 0, SeasonRules.Hunger(SeasonRules.Winter)) > perMinute, "more in winter");
        Assert.Near(5, StockAlarmRules.FoodPerMinute(0, 5), 1e-4, "soldiers pay their upkeep once a minute");
        Assert.True(StockAlarmRules.FoodMinutes(100, 0) == null && StockAlarmRules.Food(null) == StockAlarm.None && StockAlarmRules.FoodText(null) == "", "nobody eats: no alarm");
        Assert.Equal(StockAlarm.None, StockAlarmRules.Food(StockAlarmRules.FoodMinutes(400, perMinute)), "10 minutes: fine");
        Assert.Equal(StockAlarm.Low, StockAlarmRules.Food(StockAlarmRules.FoodMinutes(200, perMinute)), "5 minutes: amber");
        Assert.Equal(StockAlarm.Out, StockAlarmRules.Food(StockAlarmRules.FoodMinutes(100, perMinute)), "2.5 minutes: red");
        Assert.Equal("Reicht noch etwa 10 Minuten.", StockAlarmRules.FoodText(10.2), "text");
        Assert.Equal("Reicht noch etwa 1 Minute.", StockAlarmRules.FoodText(1.2), "one minute");
        Assert.Equal("Reicht keine Minute mehr.", StockAlarmRules.FoodText(0.4), "nearly none");
        Assert.Equal(StockAlarm.Out, StockAlarmRules.Water(0), "no water");
        Assert.Equal(StockAlarm.Low, StockAlarmRules.Water(10), "little water");
        Assert.Equal(StockAlarm.None, StockAlarmRules.Water(60), "the first stock is fine");
        Assert.Equal(StockAlarm.Full, StockAlarmRules.Fill(200, 200), "full store");
        Assert.Equal(StockAlarm.None, StockAlarmRules.Fill(195, 200), "nearly full is no alarm");
        Assert.Equal(StockAlarm.None, StockAlarmRules.Fill(5000, int.MaxValue), "no limit");
    }

    static void Warnings()
    {
        var log = new WarningLog();
        var full = log.Add(WarningRules.KindStoreFull, WarningRules.TextStoreFull, 0);
        var hit = log.Add(WarningRules.KindAttack, WarningRules.TextAttacked("Mühle"), 0);
        var lasting = new HashSet<(string, string)> { (WarningRules.KindStoreFull, WarningRules.TextStoreFull) };
        void Tick(double now) { log.Keep(lasting, now); log.Expire(now); }

        for (double t = 1; t < WarningRules.ShownSeconds; t++) Tick(t);
        Assert.True(!hit.Read && !full.Read, "both stand for a minute");
        Tick(WarningRules.ShownSeconds);
        Assert.True(hit.Read && log.Entries.Contains(hit), "the attack goes to the history");
        Assert.False(full.Read, "the full store still stands: it still is full");

        double solved = WarningRules.ShownSeconds;
        lasting.Clear();
        Tick(solved + WarningRules.SolvedAfter - 1);
        Assert.True(log.Entries.Contains(full), "a worker who tries again for a moment does not remove it");
        Tick(solved + WarningRules.SolvedAfter);
        Assert.False(log.Entries.Contains(full), "solved: the line is gone, also from the history");

        log.Add(WarningRules.KindPower, "Kein Strom: Fabrik steht still", 100);
        lasting.Add((WarningRules.KindPower, "")); // one line per kind, whatever it says
        Tick(110);
        Assert.Equal(WarningRules.KindPower, log.Entries[0].Kind, "still no power");
        lasting.Clear();
        Tick(110 + WarningRules.SolvedAfter);
        Assert.False(log.Entries.Any(e => e.Kind == WarningRules.KindPower), "power is back");

        var last = log.Add(WarningRules.KindAttack, WarningRules.TextAttacked("Mühle"), 200);
        Assert.True(log.Told(WarningRules.KindAttack, 210, WarningRules.ToldSeconds(WarningRules.KindAttack)), "the server's notice says nothing new");
        Assert.False(log.Told(WarningRules.KindFallen, 210, WarningRules.ToldSeconds(WarningRules.KindFallen)), "another kind does");
        Assert.True(last != null && !log.Told(WarningRules.KindAttack, 200 + WarningLog.MergeSeconds + 1, WarningRules.ToldSeconds(WarningRules.KindAttack)), "later it is news again");
        Assert.True(WarningRules.IsState(WarningRules.KindTownCentre) && WarningRules.IsDanger(WarningRules.KindTownCentre), "a broken town centre stands until it is repaired");
    }
}
