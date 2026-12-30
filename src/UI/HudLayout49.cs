using System.Collections.Generic;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;

namespace Gnomeworks.UI;

// ==================================================================================================================
// THE RULE FOR MESSAGES (0.49): one event is told in ONE place. Before adding a message, pick its channel here.
//
//   Banner, top centre      A countdown that concerns the whole village and that you prepare for:
//   (RaidHud,               the announced raid, the running age advance; the new age (AgeAnnouncement) for a few seconds.
//    AgeProgressBanner)     A raid gets no line anywhere else; when the countdown is over it goes to the warning history (read).
//   Notice, top centre      0.54: whatever is new in the two channels below, for a few seconds under the banner (HudNotices);
//                           a click opens the event or jumps to the place. Nothing else writes there.
//   Event card, right       World events (EventPanel): a question keeps a line with its time left, a click opens text and
//                           answers. No feed line, no warning. The sound comes from Main.OnWorldEventMessage.
//   Warnings, chip at "?"   Something is wrong in the village and has a place to jump to (WarningColumn, a click opens the history):
//                           attacked, destroyed, fallen, no way, store full, hunger, no power. States leave by themselves once they are solved,
//                           events go to the history after WarningRules.ShownSeconds. The server marks such notices with
//                           NoticeEvent.Topic, so the client does not repeat them in the feed.
//   Feed, bottom right      The answer to something the player just did or got (PickupFeed): "+3 Holz", "Zu weit weg",
//                           "Erforscht: …". Same text within a few seconds = one row with "×3". No key help.
//   Tip bubble, top left    How something works, once per player (Onboard44, data/tasks.json).
//   Chat, bottom left       What players and the server say, signals (ChatBox).
// ==================================================================================================================

/// <summary>
/// 0.49: who stands where in the HUD (UI units; numbers and formulas: Game/HudLayoutRules49.cs). The parts place themselves,
/// this class tells them their borders, measured from the real rectangles, so they never overlap at any window size or scale:
/// <code>
/// [?][warnings]    [ resource bar ]        [speed][clock]     right edge = RightEdge for the whole right side
/// tasks, tip        raid / age banner     (compass)[minimap]
/// (history)         notices                [event line/card]
///   ↓ grows to the floor                     ↓ grows to the floor
///   ↑ chat                                   ↑ feed
/// abilities        selection panel
/// vitals           (build menu)
/// </code>
/// The floor of a side part is the top of whatever stands below it in its strip (vitals, abilities, selection, build menu).
/// Windows lie above all of this (<see cref="HudOrder"/>). <see cref="Update"/> runs first in the HUD's frame.
/// </summary>
public static class HudLayout
{
    static readonly List<HudBox> Obstacles = new();
    static readonly List<HudBox> BarBoxes = new();
    static HudClockRow _row;
    static Vector2 _screen;

    /// <summary>Lower edge of the clock row: the minimap and the compass start below it.</summary>
    public static float ClockRowBottom { get; private set; } = 38f;
    /// <summary>Where the clock row stands now (tests).</summary>
    public static HudClockRow ClockRow => _row;
    /// <summary>Right edge and top of the hero's bars at the bottom left (abilities, vitals); 0 = none shown.</summary>
    public static float BarsRight { get; private set; }
    public static float BarsTop { get; private set; }

    /// <summary>Soldiers are selected; a raid is announced or running (its banner shows).</summary>
    public static bool SoldiersSelected { get; private set; }
    public static bool RaidShown { get; private set; }

    static HudBox Box(Rect2 r) => new(r.Position.X, r.Position.Y, r.Size.X, r.Size.Y);

    /// <summary>The HUD, first thing every frame: measures the parts and places the upper right corner.</summary>
    public static void Update(Hud hud, World.WorldView world)
    {
        _screen = hud.GetViewportRect().Size;
        Obstacles.Clear();
        BarBoxes.Clear();
        void Bars(Rect2 r)
        {
            if (r.Size.X <= 0) return;
            Obstacles.Add(Box(r));
            BarBoxes.Add(Box(r));
        }
        if (hud.Vitals.Visible && hud.Vitals.Panel.Visible) Bars(hud.Vitals.Panel.GetGlobalRect());
        if (HeroBar.Find(hud) is { } hero && hero.IsVisibleInTree()) Bars(hero.PanelRect);
        BarsRight = BarsTop = 0;
        foreach (var b in BarBoxes)
        {
            BarsRight = Mathf.Max(BarsRight, b.Right);
            BarsTop = BarsTop <= 0 ? b.Y : Mathf.Min(BarsTop, b.Y);
        }
        // The build menu stands right of the bars; on a narrow screen it covers them: hidden meanwhile instead of cut off.
        BarsCovered = false;
        if (hud.Build.IsOpen)
            foreach (var b in BarBoxes) BarsCovered |= hud.Build.PanelRect.Intersects(new Rect2(b.X, b.Y, b.W, b.H));
        var shade = BarsCovered ? Colors.Transparent : Colors.White;
        if (hud.Vitals.Modulate != shade) hud.Vitals.Modulate = shade;
        if (HeroBar.Find(hud) is { } bar && bar.Modulate != shade) bar.Modulate = shade;
        foreach (var r in SelectionRects(world)) Obstacles.Add(Box(r));
        // The key line beside the cave hotbar and the hotbar itself; elsewhere it stands in the middle below everything.
        if (hud.GetNodeOrNull<GearHotbar>("GearHotbar") is { Shown: true } hotbar)
        {
            Obstacles.Add(Box(hotbar.GetGlobalRect()));
            if (DigitKeyHint.Find(hud) is { } digits && digits.PanelRect.Size.X > 0) Obstacles.Add(Box(digits.PanelRect));
        }
        SoldiersSelected = false;
        if (world != null && GodotObject.IsInstanceValid(world) && world.Units is { } control && GodotObject.IsInstanceValid(control) && world.Session?.Units is { } units)
            foreach (long id in control.Selected)
                if (units.Get(id) is { } u && MilitaryRules.IsSoldier(u))
                {
                    SoldiersSelected = true;
                    break;
                }
        RaidShown = RaidHud.BottomOf(hud) > 0;
        if (hud.Build.IsOpen) Obstacles.Add(Box(hud.Build.PanelRect));
        // Left side: tasks and tip, open warning history, chat; the history leaves the chat its newest lines, the chat takes the rest.
        // Too little room for all: the task list folds to its title until there is more.
        var warnings = WarningColumn.Find(hud);
        var board = Onboard44.Find(hud);
        float floor = Floor(WarningColumn.Left, WarningColumn.Left + WarningColumn.Width + 12f, HudLayoutRules.FeedBottom);
        float reserve = hud.GetNodeOrNull<ChatBox>("Chat")?.Reserve ?? 0f;
        if (reserve > 0) reserve += HudLayoutRules.Gap;
        float least = warnings is { Visible: true, Expanded: true } ? WarningColumn.LeastHeight + 8f : 0f; // 0.54: only the open history
        board?.FitInto(floor - reserve - least);
        float left = board?.ColumnBottom ?? 0;
        if (warnings != null) left = Mathf.Max(left, warnings.PanelRect.End.Y);
        WarningsBottom = left;
        WarningsFloor = floor - reserve;
        LeftFloor = floor;
        PlaceClockRow(hud);
    }

    /// <summary>Lower edge of what stands at the upper left (tasks, tip, warnings), and how far down the warnings may reach.</summary>
    public static float WarningsBottom { get; private set; }
    public static float WarningsFloor { get; private set; }
    /// <summary>Lower end of the whole left strip (the chat included).</summary>
    public static float LeftFloor { get; private set; }
    /// <summary>The build menu lies over the hero's bars: they are hidden meanwhile.</summary>
    public static bool BarsCovered { get; private set; }

    /// <summary>Free width at the right edge between <paramref name="top"/> and <paramref name="bottom"/> (beside the panel of the selection).</summary>
    public static float FreeRight(float top, float bottom)
    {
        float right = _screen.X - HudLayoutRules.RightEdge, left = 0f;
        foreach (var b in Obstacles)
            if (b.Y < bottom && b.Bottom > top) left = Mathf.Max(left, b.Right + HudLayoutRules.Gap);
        return right - left;
    }

    /// <summary>The panels of the selected workers, soldiers and ships that are shown.</summary>
    public static IEnumerable<Rect2> SelectionRects(World.WorldView world)
    {
        if (world == null || !GodotObject.IsInstanceValid(world) || world.Units is not { } units || !GodotObject.IsInstanceValid(units)) yield break;
        if (units.Panel?.SelectionPanel is { } p && p.IsVisibleInTree()) yield return p.GetGlobalRect();
        if (units.ShipPanel is { } s && s.PanelRect.Size.X > 0) yield return s.PanelRect;
    }

    /// <summary>Lowest y for a part between <paramref name="x0"/> and <paramref name="x1"/> that otherwise ends <paramref name="rest"/> above the screen's lower edge.</summary>
    public static float Floor(float x0, float x1, float rest) => HudLayoutRules.Floor(x0, x1, _screen.Y - rest, Obstacles);

    /// <summary>Clock and speed in one row at the right edge: beside the resource bar, or below it when both would touch.</summary>
    static void PlaceClockRow(Hud hud)
    {
        var clock = hud.Clock;
        var speed = hud.GetNodeOrNull<GameSpeedBar>("GameSpeedBar");
        var bar = hud.Resources.PanelRect;
        float speedWidth = speed is { Visible: true } ? speed.GetCombinedMinimumSize().X + 4f : 0f;
        var row = clock.Visible ? HudLayoutRules.ClockRow(bar.End.X, _screen.X, clock.WidthFor(false) + speedWidth, clock.WidthFor(true) + speedWidth, _row) : HudClockRow.Beside;
        _row = row;
        clock.Short = row is HudClockRow.BesideShort or HudClockRow.BelowShort;
        float top = row is HudClockRow.Below or HudClockRow.BelowShort ? Mathf.Round(bar.End.Y + HudLayoutRules.Gap) : HudLayoutRules.TopEdge;
        var size = clock.Visible ? clock.GetCombinedMinimumSize() : Vector2.Zero;
        float right = _screen.X - HudLayoutRules.RightEdge;
        clock.OffsetTop = clock.OffsetBottom = top;
        ClockRowBottom = top + Mathf.Max(size.Y, 30f);
        if (speed is { Visible: true })
        {
            var s = speed.GetCombinedMinimumSize();
            speed.Size = s;
            speed.Position = new Vector2(right - size.X - (size.X > 0 ? 4f : 0f) - s.X, top);
        }
        // The compass left of the map, both below the row; without a map it takes the map's place at the edge.
        bool map = HudColumn.MapSide > 0;
        float x = map ? right - HudColumn.MapSide - HudLayoutRules.Gap - HudLayoutRules.CompassSize : right - HudLayoutRules.CompassSize;
        hud.PlaceCompass(new Vector2(x, HudColumn.Top));
    }

    // ---------------------------------------------------------------- windows

    /// <summary>The rectangles of the open windows (the build menu too).</summary>
    public static IEnumerable<Rect2> WindowRects(Control hud)
    {
        foreach (var c in hud.GetChildren())
        {
            var r = c switch
            {
                InventoryWindow w => w.PanelRect,
                CraftingWindow w => w.PanelRect,
                StorageWindow w => w.PanelRect,
                BuildMenu w => w.PanelRect,
                CharacterWindow w => w.PanelRect,
                MachineWindow w => w.PanelRect,
                StationWindow w => w.PanelRect,
                VillageWindow w => w.PanelRect,
                ResearchWindow w => w.PanelRect,
                MapWindow w => w.PanelRect,
                PortalWindow w => w.PanelRect,
                TroopWindow w => w.PanelRect,
                WaypointListWindow w => w.PanelRect,
                WaypointWindow w => w.PanelRect,
                WikiWindow w => w.PanelRect,
                DiplomacyWindow { IsOpen: true } w => w.GetNode<Control>("Panel").GetGlobalRect(),
                WonderWindow w => w.PanelRect,
                _ => new Rect2(),
            };
            if (r.Size.X > 0 && r.Size.Y > 0) yield return r;
        }
    }

    /// <summary>An open window reaches into <paramref name="area"/>.</summary>
    public static bool WindowIn(Control hud, Rect2 area)
    {
        foreach (var r in WindowRects(hud))
            if (r.Intersects(area)) return true;
        return false;
    }
}

/// <summary>
/// 0.49: readable text in the HUD: at least <see cref="HudLayoutRules.MinFont"/> UI units, and on small windows (where the
/// whole UI shrinks) at least <see cref="HudLayoutRules.MinFontPixels"/> real pixels. Follows the UI scale while the game runs.
/// </summary>
public static class HudText
{
    public static T Fit<T>(T control, int size, string name = "font_size") where T : Control
    {
        void Apply() => control.AddThemeFontSizeOverride(name, HudLayoutRules.Font(size, UiScale.Factor));
        Apply();
        control.TreeEntered += () =>
        {
            UiScale.Changed -= Apply;
            UiScale.Changed += Apply;
            Apply();
        };
        control.TreeExiting += () => UiScale.Changed -= Apply;
        return control;
    }
}
