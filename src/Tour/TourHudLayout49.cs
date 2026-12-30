using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.49 (package E): the layout of the HUD, checked by rectangles (step "hudlayout49").
public partial class Main
{
    static readonly (Vector2I Size, int Scale, string Name)[] Layouts49 =
    {
        (new Vector2I(1280, 720), 2, "1280x720"), (new Vector2I(1280, 720), 3, "1280x720_ui125"),
        (new Vector2I(1600, 900), 2, "1600x900"), (new Vector2I(1600, 900), 3, "1600x900_ui125"),
        (new Vector2I(1920, 1080), 2, "1920x1080"), (new Vector2I(1920, 1080), 3, "1920x1080_ui125"),
        (new Vector2I(1024, 600), 2, "1024x600"), // 0.54
    };

    /// <summary>Every part of the HUD that is shown now (windows are no part: they lie above it on purpose; the build menu is one).</summary>
    List<(string Name, Rect2 Rect)> HudParts49()
    {
        var parts = new List<(string, Rect2)>();
        void Add(string name, Rect2? r)
        {
            if (r is { } q && q.Size.X > 0.5f && q.Size.Y > 0.5f) parts.Add((name, q));
        }
        void Part(string name, Control c)
        {
            if (c != null && c.IsVisibleInTree()) Add(name, c.GetGlobalRect());
        }
        Add("resources", _hud.Resources.PanelRect);
        Part("clock", _hud.Clock);
        Part("speed", _hud.GetNodeOrNull<GameSpeedBar>("GameSpeedBar"));
        Part("compass", _hud.CompassView);
        Add("minimap", Minimap.Find(_hud)?.MapRect);
        Add("cave map", CaveMinimap.Find(_hud) is { } cm && cm.IsVisibleInTree() ? cm.GetGlobalRect() : null);
        var events = EventPanel.Find(_hud);
        Add("event line", events?.BadgeRect);
        Add("event card", events?.CardRect);
        Add("feed", _hud.Feed.ShownRect);
        if (Onboard44.Find(_hud) is { Visible: true } board)
        {
            if (board.TasksShown) Add("tasks", board.TaskRect);
            if (board.TipShown) Add("tip", board.TipRect);
            if (board.KeyBarShown) Add("key bar", board.KeyBarRect);
        }
        Add("warnings", Warnings?.PanelRect);
        Add("warning chip", Warnings?.ChipRect);
        Part("help", _hud.GetNodeOrNull<Control>("WikiHudButton"));
        if (HudNotices.Find(_hud) is { } notices) // 0.54
            for (int i = 0; i < notices.Texts.Count; i++) Add($"notice {i + 1}", notices.RowRect(i));
        Add("chat", _chat?.ShownRect);
        if (HeroBar.Find(_hud) is { } hero && hero.IsVisibleInTree() && !HudLayout.BarsCovered) Add("abilities", hero.PanelRect);
        if (!HudLayout.BarsCovered) Part("vitals", _hud.Vitals.Panel);
        int n = 0;
        foreach (var r in HudLayout.SelectionRects(_world)) Add($"selection {++n}", r);
        if (_hud.Build.IsOpen) Add("build menu", _hud.Build.PanelRect);
        Part("raid", RaidHud.Find(_hud));
        Part("connection", ConnectionBanner.Find(_hud));
        Part("age progress", AgeProgressBanner.Find(_hud));
        Add("new age", _hud.GetNodeOrNull<AgeAnnouncement>("AgeAnnouncement") is { Visible: true } a ? a.PanelRect : null);
        Add("prompt", CaveHud.Ensure(_hud).PromptRect);
        Add("digits", DigitKeyHint.Find(_hud)?.PanelRect);
        if (_hud.GetNodeOrNull<GearHotbar>("GearHotbar") is { Shown: true } bar) Add("hotbar", bar.GetGlobalRect());
        return parts;
    }

    /// <summary>Pairs of parts that overlap (more than a pixel) and parts that leave the screen.</summary>
    List<string> HudClashes49(List<(string Name, Rect2 Rect)> parts)
    {
        var view = GetViewport().GetVisibleRect();
        var bad = new List<string>();
        for (int i = 0; i < parts.Count; i++)
        {
            var (name, r) = parts[i];
            if (!view.Grow(1f).Encloses(r)) bad.Add(Inv($"{name} off screen ({r.Position.X:0},{r.Position.Y:0} {r.Size.X:0}x{r.Size.Y:0})"));
            for (int k = i + 1; k < parts.Count; k++)
                if (r.Grow(-1f).Intersects(parts[k].Rect))
                    bad.Add(Inv($"{name} ({r.Position.X:0},{r.Position.Y:0}-{r.End.X:0},{r.End.Y:0}) x {parts[k].Name} ({parts[k].Rect.Position.X:0},{parts[k].Rect.Position.Y:0}-{parts[k].Rect.End.X:0},{parts[k].Rect.End.Y:0})"));
        }
        return bad;
    }

    /// <summary>
    /// Single-player tour step "hudlayout49" (works alone after workers,village): at 1280x720, 1600x900 and 1920x1080, each
    /// at 100 and 125 % UI scale, the HUD filled as much as it can be (tasks and tip, warnings, chat, feed, workers or
    /// soldiers selected, event line and card, raid banner, build menu, cave hotbar): no two parts overlap, none leaves the
    /// screen. Then the age announcement: waits for an open window, closes by a click. Prints "[auto] hudlayout49: … ok=…".
    /// </summary>
    async Task TourHudLayout49(string dir)
    {
        var p = _world?.Player;
        var units = _world?.Units;
        var events = EventPanel.Find(_hud);
        var ui = Onboard44.Find(_hud);
        var column = Warnings;
        if (p == null || units?.Panel == null || events == null || ui == null || column == null || _authority == null)
        {
            GD.Print("[auto] hudlayout49: setup ok=False");
            return;
        }
        var settings = GameSettings.Current;
        var (onboard0, scale0, size0, mode0, minimap0) = (settings.Onboard, settings.UiScale, GetWindow().Size, _authority.EnemyMode, settings.ShowMinimap);
        var openTask = OnboardDatabase.Tasks.First(t => t.Kind == OnboardRules.Age);
        int amount0 = openTask.Amount;
        bool events0 = events.Visible;
        var spawned = new List<long>();
        int team = VillageRules.LocalTeam;
        _authority.EnemyMode = EnemyMode.Off;

        async Task Check(string scene, string layout, bool extra, string what)
        {
            var parts = HudParts49();
            var bad = HudClashes49(parts);
            await Shot(dir, $"hud49_{layout}_{scene}");
            GD.Print($"[auto] hudlayout49: {layout} {scene}: {parts.Count} parts apart, {what} {extra}{(bad.Count == 0 ? "" : ": " + string.Join("; ", bad))} ok={bad.Count == 0 && extra}");
        }
        void Talk(int lines)
        {
            for (int i = 0; i < lines; i++)
                _chat.Add(i % 2 == 0 ? "Nora" : "Emil", i % 3 == 0 ? "Bei der Mühle fehlt noch Holz, kann jemand zwei Arbeiter schicken?" : "Mache ich.", ChatKind.Player);
        }
        void Warn()
        {
            column.Log.Clear();
            column.Log.Add(WarningRules.KindAttack, WarningRules.TextAttacked("Mühle"), TestClock, p.WorldX, p.WorldZ);
            column.Log.Add(WarningRules.KindFallen, WarningRules.TextFallen("Arbeiter"), TestClock, p.WorldX, p.WorldZ);
            column.Log.Add(WarningRules.KindDestroyed, WarningRules.TextDestroyed("Lager"), TestClock, p.WorldX, p.WorldZ);
        }
        void Feed()
        {
            _hud.Feed.Clear();
            _hud.Feed.Message("Zu weit weg", true);
            _hud.Feed.Message("Zu weit weg", true);
            _hud.Feed.Message("Zu weit weg", true);
            _hud.Feed.Message("Erforscht: Steinwerkzeug");
            _hud.Feed.Add("item.wood", 3);
            _hud.Feed.Add("item.stone", 5);
        }

        try
        {
            _hud.Inventory.Close();
            VillageWindow.Find(_hud)?.Close();
            _hud.Build.Close();
            settings.ShowMinimap = true;
            openTask.Amount = 1000; // the list stays open whatever earlier steps reached
            settings.Onboard = new OnboardSettings { KeyBar = OnboardRules.KeyBarOn };
            settings.Onboard.TipsSeen.AddRange(OnboardDatabase.Tips.Select(t => t.Id));
            _tasks44 = new OnboardTaskState();
            _onboardTest = true;
            events.Visible = true;
            for (int i = 0; i < 3; i++) spawned.Add(_authority.SpawnWorker(team, p.WorldX + 2 + i, p.WorldZ + 2));
            for (int i = 0; i < 3; i++)
                if (_authority.SpawnSoldier(team, MilitaryRules.Archer, p.WorldX - 2 - i, p.WorldZ + 2) is { } s) spawned.Add(s.Id);
            await WaitFor(() => spawned.All(id => _session.Units.Get(id) != null), 5);
            _session.Actions.Send(new DebugEventCommand("event.merchant"));
            await WaitFor(() => events.LineShown, 5);
            var tip = OnboardDatabase.Tips.OrderByDescending(t => t.Text.Length).First();

            foreach (var l in Layouts49)
            {
                await SetLayout38(l);
                // 1) The village: tasks, tip, warnings, chat, feed, a worker, the event as one line.
                units.Select(spawned.Take(1));
                events.Fold();
                ui.ShowTip(tip);
                Warn();
                Talk(6);
                Feed();
                await Wait(0.6);
                bool merged = _hud.Feed.MessageRows.Count(t => t.StartsWith("Zu weit weg")) == 1 && _hud.Feed.MessageRows.Any(t => t.Contains("×3"));
                bool shown = HudNotices.Find(_hud)?.Texts.Count == HudNotices.MaxRows && column.ChipRect.Size.X > 0 && column.PanelRect.Size.Y <= 0 && events.LineShown && events.BadgeRect.Size.X > 120 && merged && _chat.ShownRect.Size.Y > 0;
                await Check("village", l.Name, shown, "three notices, the warning chip, event line, chat and one feed row with ×3 shown");
                column.Toggle(); // 0.54: the history below tasks and tip
                await Wait(0.3);
                await Check("history", l.Name, column.PanelRect.Size.Y > 0 && column.RowTexts.Count == 3, "warning history open");
                column.Toggle();

                // 2) A raid: banner, soldiers selected, the event card opened by hand.
                _authority.Sink.Broadcast(new RaidWarningEvent(45, p.WorldX + 90, p.WorldZ, "Osten", "mittlere Bande"));
                units.Select(spawned.Skip(3));
                ui.CloseTip();
                await Wait(0.3);
                events.Expand();
                Warn();
                Talk(2);
                Feed();
                await Wait(0.5);
                await Check("raid", l.Name, RaidHud.Find(_hud)?.Showing == true && events.CardRect.Size.X > 0 && HudNotices.Find(_hud)?.Texts.Count > 0, "raid banner, event card and notices shown");
                _authority.Sink.Broadcast(new RaidWarningEvent(0, p.WorldX + 90, p.WorldZ, "Osten", "mittlere Bande"));
                events.Fold();

                // 3) The build menu with workers selected.
                units.Select(spawned.Take(3));
                _hud.Build.Open();
                Warn();
                Talk(2);
                Feed();
                await Wait(0.8);
                await Check("build", l.Name, _hud.Build.IsOpen, "build menu open");
                _hud.Build.Close();
                await Wait(0.4);
            }

            // 4) A new age: never over a window, between the side columns, closed by a click.
            foreach (var l in Layouts49.Where(x => x.Name is "1280x720_ui125" or "1600x900"))
            {
                await SetLayout38(l);
                units.ClearSelection();
                Warn();
                var research = _hud.GetChildren().OfType<ResearchWindow>().FirstOrDefault();
                research?.Open();
                await Wait(0.5);
                var age = TechDatabase.Ages[^1];
                foreach (var a in TechDatabase.Ages)
                    if (TechRules.BuildingsOfAge(a).Count > TechRules.BuildingsOfAge(age).Count) age = a;
                var banner = AgeAnnouncement.ShowAge(_hud, age);
                await Wait(1.0);
                bool waits = research?.IsOpen == true && banner.Waiting && !banner.Visible;
                await Shot(dir, $"hud49_{l.Name}_age_waits");
                research?.Close();
                await Wait(0.4);
                bool up = banner.Visible && banner.IconCount == Math.Min(TechRules.BuildingsOfAge(age).Count, AgeAnnouncement.MaxIcons) && banner.TextInside;
                await Check("age", l.Name, waits && up, $"waited for the research window, then '{banner.Text.Replace("\n", " / ")}' with {banner.IconCount} icons {banner.MoreIcons}");
                Click(banner.PanelRect.Position + new Vector2(banner.PanelRect.Size.X * 0.5f, 12f));
                await Frames(3);
                GD.Print($"[auto] hudlayout49: {l.Name} a click closes the announcement ok={!banner.Visible && !banner.Waiting}");
            }

            // 5) Names in the world keep a readable size, near and far.
            await SetLayout38(Layouts49[2]);
            string sizes = "";
            bool readable = true, any = false;
            foreach (float zoom in new[] { 8f, 40f, 95f })
            {
                _world.Rig.ZoomTo(zoom, 50f);
                _world.Rig.SnapToTarget();
                await Wait(0.6);
                var cam = GetViewport().GetCamera3D();
                var heights = _world.FindChildren("*", "Label3D", true, false).OfType<Label3D>()
                    .Where(t => t.GetNodeOrNull("Size") is WorldLabel && t.IsVisibleInTree()).Select(t => WorldLabel.ShownHeight(t, cam)).Where(h => h > 0).ToList();
                any |= heights.Count > 0;
                readable &= heights.All(h => h > HudLayoutRules.LabelMin * 0.96f && h < HudLayoutRules.LabelMax * 1.04f);
                sizes += heights.Count == 0 ? Inv($" {zoom:0} m: none;") : Inv($" {zoom:0} m: {heights.Count} names {heights.Min():0.0}-{heights.Max():0.0};");
                await Shot(dir, $"hud49_names_{zoom:0}");
            }
            _world.Rig.ZoomTo(14f, 40f);
            GD.Print($"[auto] hudlayout49: names in the world{sizes} ok={any && readable}");

            await TourHudLayoutCave49(dir, Check);
        }
        finally
        {
            openTask.Amount = amount0;
            settings.Onboard = onboard0;
            settings.ShowMinimap = minimap0;
            _onboardTest = false;
            ui.CloseTip();
            _hud.Build.Close();
            column.Log.Clear();
            _hud.Feed.Clear();
            units.ClearSelection();
            events.Fold();
            events.Visible = events0;
            _session.Actions.Send(new DebugEventCommand(null, "reset"));
            foreach (long id in spawned) _authority.Units.Remove(id);
            _authority.EnemyMode = mode0;
            settings.UiScale = scale0;
            GetWindow().Size = size0;
            UiScale.Refresh();
            await Wait(0.5);
        }
    }

    /// <summary>The cave view: hotbar, hero bars, map, compass and the number key line.</summary>
    async Task TourHudLayoutCave49(string dir, Func<string, string, bool, string, Task> check)
    {
        var p = _world.Player;
        var site = NearestMouth(out double homeX, out double homeZ);
        var bar = _hud.GetNodeOrNull<GearHotbar>("GearHotbar");
        if (site == null || bar == null || _caveFirstPerson == null)
        {
            GD.Print("[auto] hudlayout49: cave setup ok=False");
            return;
        }
        bool scripted0 = _caveFirstPerson.Scripted;
        _caveFirstPerson.Scripted = true;
        try
        {
            _session.Actions.Send(new DebugCaveCommand(site.Id, "reset"));
            _session.Actions.Send(new DebugCaveCommand(site.Id, "teleport"));
            await WaitFor(() => Dist(p.WorldX, p.WorldZ, site.OutsidePos.X, site.OutsidePos.Z) < 1.5, 5);
            _session.Actions.Send(new CaveCommand(site.Id, CaveAction.Enter));
            await WaitFor(() => _caveView.HeroCave == site.Id && _caveFirstPerson.Active && bar.Shown, 6);
            bar.Select(GearRules.Axe);
            foreach (var l in Layouts49)
            {
                await SetLayout38(l);
                await Wait(0.3);
                await check("cave", l.Name, bar.Shown && bar.SelectedName.Length > 0, $"hotbar with the name '{bar.SelectedName}'");
            }
        }
        finally
        {
            _session.Actions.Send(new DebugCaveCommand(site.Id, "teleport"));
            await WaitFor(() => !HeroUnderground && !_caveFirstPerson.Active, 5);
            _world.TeleportPlayer(homeX, homeZ);
            _world.Rig.SnapToTarget();
            _caveFirstPerson.Scripted = scripted0;
            await Frames(3);
        }
    }
}
