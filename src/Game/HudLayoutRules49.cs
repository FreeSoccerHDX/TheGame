using System;
using System.Collections.Generic;

namespace Gnomeworks.Game;

/// <summary>0.49: a rectangle of the HUD in UI units (Godot-free, so the rules below can be tested in CoreTests).</summary>
public readonly record struct HudBox(float X, float Y, float W, float H)
{
    public float Right => X + W;
    public float Bottom => Y + H;
    public bool Empty => W <= 0 || H <= 0;
    /// <summary>Shares some width with the strip <paramref name="x0"/>..<paramref name="x1"/>.</summary>
    public bool Spans(float x0, float x1) => !Empty && X < x1 && Right > x0;
}

/// <summary>Where the row with the clock and the game speed stands and how much the clock tells.</summary>
public enum HudClockRow
{
    /// <summary>Beside the resource bar, the weather in words.</summary>
    Beside,
    /// <summary>Beside the resource bar, the weather only as a symbol (words in the tooltip).</summary>
    BesideShort,
    /// <summary>Below the resource bar, the weather in words.</summary>
    Below,
    /// <summary>Below the resource bar, the weather only as a symbol.</summary>
    BelowShort,
}

/// <summary>
/// 0.49: the numbers of the HUD layout (UI units). The regions and who stands where: src/UI/HudLayout49.cs.
/// </summary>
public static class HudLayoutRules
{
    /// <summary>Right edge shared by clock, minimap, event card, profiler and feed: distance from the screen's edge.</summary>
    public const float RightEdge = 20f;
    /// <summary>Top of the resource bar and of the clock row beside it.</summary>
    public const float TopEdge = 8f;
    /// <summary>Gap between two parts of the HUD.</summary>
    public const float Gap = 6f;
    /// <summary>Side of the compass left of the minimap.</summary>
    public const float CompassSize = 60f;
    /// <summary>Room the clock row keeps to the resource bar or a banner in the middle.</summary>
    public const float RowGap = 10f;
    /// <summary>The row returns to a better place only with this much more room (the bar's width follows its numbers: no jumping).</summary>
    public const float RowSlack = 24f;
    /// <summary>Half the width kept free in the middle below the resource bar (age progress, raid warning).</summary>
    public const float MiddleHalf = 238f;
    /// <summary>Lower edge of the feed and of the chat while nothing stands below them.</summary>
    public const float FeedBottom = 64f;
    /// <summary>Smallest height the event card opens with; below it only its line is shown.</summary>
    public const float MinCard = 150f;
    /// <summary>Height kept for the newest feed row between the event card and what stands below it.</summary>
    public const float FeedRow = 56f;

    /// <summary>
    /// The place of the clock row: the best one that fits (in the order of <see cref="HudClockRow"/>). A better place than
    /// the current one needs <see cref="RowSlack"/> more room.
    /// </summary>
    public static HudClockRow ClockRow(float barRight, float screenWidth, float full, float shortened, HudClockRow now)
    {
        float right = screenWidth - RightEdge, middle = screenWidth * 0.5f + MiddleHalf;
        bool Fits(HudClockRow row)
        {
            float width = row is HudClockRow.Beside or HudClockRow.Below ? full : shortened;
            float left = row is HudClockRow.Beside or HudClockRow.BesideShort ? barRight : middle;
            return right - width >= left + RowGap + (row < now ? RowSlack : 0f);
        }
        foreach (var row in new[] { HudClockRow.Beside, HudClockRow.BesideShort, HudClockRow.Below })
            if (Fits(row)) return row;
        return HudClockRow.BelowShort;
    }

    /// <summary>
    /// The lowest y a part in the strip <paramref name="x0"/>..<paramref name="x1"/> may reach: <paramref name="rest"/>, or a
    /// gap above the highest obstacle that stands in this strip.
    /// </summary>
    public static float Floor(float x0, float x1, float rest, IEnumerable<HudBox> obstacles)
    {
        float y = rest;
        foreach (var o in obstacles)
            if (o.Spans(x0, x1)) y = Math.Min(y, o.Y - Gap);
        return y;
    }

    /// <summary>Highest the event card may be between its top and the floor below it; 0 = no room, the line is shown instead.</summary>
    public static float CardRoom(float top, float floor)
    {
        float room = floor - top - FeedRow;
        if (room < MinCard) room = floor - top; // a low screen: the card instead of the feed row
        return room < MinCard ? 0f : room;
    }

    /// <summary>Height the pickup feed may use above its lower edge without reaching into the column above it.</summary>
    public static float FeedRoom(float floor, float columnBottom) => columnBottom > 0 ? Math.Max(0f, floor - columnBottom - Gap) : float.PositiveInfinity;

    /// <summary>
    /// Lower edge of the panel of the selection (workers, soldiers, ships) at rest: over the hint bar, or above the hero's
    /// bars when the room beside the inventory is too narrow to stand right of them.
    /// </summary>
    public static float SelectionBottom(float rest, float panelLeft, float barsRight, float barsTop) =>
        panelLeft < barsRight - 0.5f && barsTop > 0 ? Math.Min(rest, barsTop - Gap) : rest;

    // ---------------------------------------------------------------- text size

    /// <summary>Smallest text of the HUD in UI units and in real window pixels.</summary>
    public const int MinFont = 14, MinFontPixels = 12;

    /// <summary>Font size in UI units for a wanted size: never below <see cref="MinFont"/>, on small windows (UI factor below 1) never below <see cref="MinFontPixels"/> real pixels.</summary>
    public static int Font(int size, float uiFactor) =>
        Math.Max(Math.Max(size, MinFont), uiFactor > 0 ? (int)Math.Ceiling(MinFontPixels / uiFactor - 0.001f) : MinFont);

    // ---------------------------------------------------------------- names in the world

    /// <summary>Text height (UI units) between which names in the world stay, whatever the distance.</summary>
    public const float LabelMin = 14f, LabelMax = 22f;

    /// <summary>
    /// Height of one world metre so that a text of <paramref name="metres"/> height looks <see cref="LabelMin"/> to
    /// <see cref="LabelMax"/> UI units high: the factor on its natural size. <paramref name="unitsPerMetre"/> = UI units one metre
    /// has on the screen at the label's distance.
    /// </summary>
    public static float LabelScale(float metres, float unitsPerMetre)
    {
        float natural = metres * unitsPerMetre;
        return natural > 1e-4f && float.IsFinite(natural) ? Math.Clamp(natural, LabelMin, LabelMax) / natural : 1f;
    }
}

/// <summary>What a stock of the resource bar tells by its colour.</summary>
public enum StockAlarm
{
    None,
    /// <summary>The store for it is full (amber: something waits, nobody suffers).</summary>
    Full,
    /// <summary>It runs out soon (amber).</summary>
    Low,
    /// <summary>It is empty or nearly so and the village needs it (red).</summary>
    Out,
}

/// <summary>0.49: red means "missing", amber "look at it": the colours of the resource bar.</summary>
public static class StockAlarmRules
{
    /// <summary>Minutes the food lasts below which the number turns red or amber.</summary>
    public const double FoodOut = 4, FoodLow = 8;
    /// <summary>Only the hero drinks from the store: below half a full drink (VillageRules.DrinkPointsPerWater) it is low.</summary>
    public const int WaterLow = 25;

    /// <summary>Food (points a minute) the village eats: workers by their hunger (more in winter), soldiers by their upkeep.</summary>
    public static double FoodPerMinute(int workers, double soldierUpkeep, double hunger = 1) =>
        Math.Max(0, workers) * WorkerFoodRules.HungerPerSecond * 60.0 * hunger + Math.Max(0, soldierUpkeep) * 60.0 / MilitaryRules.UpkeepSeconds;

    /// <summary>Minutes the food lasts; null = nobody eats.</summary>
    public static double? FoodMinutes(int food, double perMinute) => perMinute > 0 ? Math.Max(0, food) / perMinute : null;

    public static StockAlarm Food(double? minutes) =>
        minutes is not { } m ? StockAlarm.None : m < FoodOut ? StockAlarm.Out : m < FoodLow ? StockAlarm.Low : StockAlarm.None;

    public static StockAlarm Water(int water) => water <= 0 ? StockAlarm.Out : water < WaterLow ? StockAlarm.Low : StockAlarm.None;

    public static StockAlarm Fill(int count, int capacity) => capacity != int.MaxValue && StorageRules.Fill(count, capacity) >= 1 ? StockAlarm.Full : StockAlarm.None;

    /// <summary>"Reicht noch etwa 12 Minuten." ("" = nobody eats).</summary>
    public static string FoodText(double? minutes)
    {
        if (minutes is not { } m) return "";
        int n = (int)Math.Round(m);
        return m < 1 ? "Reicht keine Minute mehr."
            : n == 1 ? "Reicht noch etwa 1 Minute."
            : n >= 120 ? "Reicht noch über 2 Stunden."
            : $"Reicht noch etwa {n} Minuten.";
    }
}
