using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;

namespace Gnomeworks;

// 0.38 (agent E) dialogs and the inventory's place: tour steps "dialogs38" and "invplace38".
// Code: src/UI/UiDialogs.cs (BoundedScroll), ConnectionOverlay.ShowNotice,
// src/UI/InventoryAnchor.cs, InventoryWindow.PlaceHome, HeroInventoryDock.
public partial class Main
{
    /// <summary>The window sizes and UI scale choices the 0.38 steps check (1280×720 with 125 % = the smallest layout).</summary>
    static readonly (Vector2I Size, int Scale, string Name)[] Layouts38 =
    {
        (new Vector2I(1600, 900), 0, "1600x900"),
        (new Vector2I(1280, 720), 0, "1280x720"),
        (new Vector2I(1280, 720), 3, "1280x720_ui125"),
        (new Vector2I(1600, 900), 3, "1600x900_ui125"),
    };

    async Task SetLayout38((Vector2I Size, int Scale, string Name) l)
    {
        GameSettings.Current.UiScale = l.Scale;
        GetWindow().Size = l.Size;
        UiScale.Refresh();
        await Wait(0.5);
    }

    /// <summary>Wheel steps over <paramref name="s"/> until its end shows (at most 60); true if the end was reached.</summary>
    async Task<bool> WheelToEnd38(BoundedScroll s)
    {
        for (int i = 0; i < 60 && !s.AtEnd; i++)
        {
            ClickMod(s.GetGlobalRect().GetCenter(), MouseButton.WheelDown);
            await Frames(1);
        }
        await Frames(1);
        return s.AtEnd;
    }

    /// <summary>
    /// Tour step "dialogs38": a long notice with detail blocks, a long connection error, the damaged-save dialog with long problem lines and the update dialog with a long
    /// error, each at 1600×900 and 1280×720, also with the biggest UI scale: the text area stays below its share of the
    /// screen, the button is fully on screen, the mouse wheel scrolls to the end and the button still confirms.
    /// Prints "[auto] dialogs38: … ok=…".
    /// </summary>
    async Task TourDialogs38(string dir)
    {
        var window = GetWindow();
        var size0 = window.Size;
        int scale0 = GameSettings.Current.UiScale;
        const string summary = "Zusammenfassung des langen Hinweises.";
        var blocks = Enumerable.Range(1, 3).Select(b => ($"Abschnitt {b}", (IReadOnlyList<string>)Enumerable.Range(1, 8)
            .Select(i => $"Punkt {b}.{i}: eine längere Zeile, die im Fenster umbrechen muss und den Textbereich füllt.").ToList())).ToList();
        string longError = string.Join(" ", Enumerable.Range(1, 40).Select(i =>
            $"Zeile {i}: Der Server hat die Verbindung beendet, weil die Antwort zu lange ausblieb."));
        var problems = Enumerable.Range(1, 4).Select(i => $"Datei chunk_{i}.json: " + string.Concat(Enumerable.Repeat("unerwartetes Zeichen an Position 4711, Block unvollständig; ", 8))).ToList();
        bool allOk = true;
        try
        {
            foreach (var l in Layouts38)
            {
                await SetLayout38(l);
                var view = GetViewport().GetVisibleRect();
                bool shots = l.Name is "1600x900" or "1280x720_ui125";

                // 1) A notice with a summary and detail blocks.
                _overlay.ShowNotice("Hinweis", summary, blocks);
                await Frames(4);
                var sc = _overlay.TextScroll;
                var ok = _overlay.OkButton;
                string text = _overlay.ShownText;
                bool combined = blocks.All(b => text.Contains(b.Item1) && text.Contains(b.Item2[^1]));
                bool summaryFirst = text.IndexOf(summary, StringComparison.Ordinal) is >= 0 and var si && si < text.IndexOf("Punkt 1.1", StringComparison.Ordinal);
                float maxH = view.Size.Y * UiDialogs.TextShare + 1;
                bool bounded = sc.Size.Y <= maxH && UiDialogs.InView(ok) && UiDialogs.InView(sc);
                bool scrolls = sc.Scrolls;
                if (shots) await Shot(dir, $"dialogs38_notice_{l.Name}");
                bool end = await WheelToEnd38(sc);
                bool okAfter = UiDialogs.InView(ok);
                if (shots) await Shot(dir, $"dialogs38_notice_end_{l.Name}");
                Click(ok.GetGlobalRect().GetCenter());
                await Frames(3);
                bool confirmed = !_overlay.IsOpen;
                if (!confirmed) OnOverlayAcknowledged();
                bool noticeOk = combined && summaryFirst && bounded && end && okAfter && confirmed;
                allOk &= noticeOk;
                GD.Print(Inv38($"[auto] dialogs38: notice {l.Name} (visible {view.Size.X:0}x{view.Size.Y:0}): all blocks {combined}, summary first {summaryFirst}, text area {sc.Size.Y:0} of max {maxH:0} (content {sc.Content.GetCombinedMinimumSize().Y:0}, scrolls {scrolls}), button in view {bounded}, wheel to the end {end}, button still in view {okAfter}, button confirms {confirmed} ok={noticeOk}"));

                // 2) A long connection error.
                _overlay.ShowError("Verbindung verloren", longError);
                await Frames(4);
                bool errIn = UiDialogs.InView(ok) && sc.Size.Y <= maxH;
                bool errEnd = await WheelToEnd38(sc);
                if (l.Name == "1280x720_ui125") await Shot(dir, "dialogs38_error_1280x720_ui125");
                Click(ok.GetGlobalRect().GetCenter());
                await Frames(3);
                bool errClosed = !_overlay.IsOpen;
                if (!errClosed) OnOverlayAcknowledged();
                bool errOk = errIn && errEnd && errClosed;
                allOk &= errOk;
                GD.Print($"[auto] dialogs38: long error {l.Name}: button in view {errIn}, wheel to the end {errEnd}, OK closes {errClosed} ok={errOk}");

                // 3) The damaged-save dialog with long problem lines.
                if (_backupsWindow != null && _save != null)
                {
                    _backupsWindow.OpenCorrupt(_save, problems, null);
                    await Frames(4);
                    var cs = _backupsWindow.CorruptScroll;
                    var cancel = _backupsWindow.CorruptCancelButton;
                    bool cIn = cs != null && UiDialogs.InView(cancel) && cs.Size.Y <= maxH;
                    bool cEnd = cs != null && await WheelToEnd38(cs);
                    if (l.Name == "1280x720_ui125") await Shot(dir, "dialogs38_corrupt_1280x720_ui125");
                    Click(cancel.GetGlobalRect().GetCenter());
                    await Frames(3);
                    bool cClosed = !_backupsWindow.Visible;
                    if (!cClosed) _backupsWindow.Close();
                    bool cOk = cIn && cEnd && cClosed;
                    allOk &= cOk;
                    GD.Print($"[auto] dialogs38: damaged save {l.Name}: button in view {cIn}, wheel to the end {cEnd}, Abbrechen closes {cClosed} ok={cOk}");
                }

                // 4) The update dialog with a long error (no network: only the layout).
                _update.Visible = true;
                _update.ShowTestError("Die Suche nach Updates ist fehlgeschlagen.", longError);
                await Frames(5);
                var us = _update.TextScroll;
                bool uIn = UiDialogs.InView(_update.CloseButton) && us.Size.Y <= maxH;
                bool uEnd = await WheelToEnd38(us);
                if (l.Name == "1280x720_ui125") await Shot(dir, "dialogs38_update_1280x720_ui125");
                bool uOk = uIn && uEnd && UiDialogs.InView(_update.CloseButton);
                _update.Visible = false;
                allOk &= uOk;
                GD.Print($"[auto] dialogs38: update dialog {l.Name}: Schließen in view {uIn}, wheel to the end {uEnd} ok={uOk}");
            }
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] dialogs38 failed: {e}");
            allOk = false;
        }
        finally
        {
            if (_overlay.IsOpen) OnOverlayAcknowledged();
            _update.Visible = false;
            GameSettings.Current.UiScale = scale0;
            window.Size = size0;
            UiScale.Refresh();
            await Wait(0.4);
        }
        GD.Print($"[auto] dialogs38: all layouts ok={allOk}");
    }

    static string Inv38(FormattableString s) => FormattableString.Invariant(s);

    /// <summary>
    /// Tour step "invplace38" (list workers,village before it): the player inventory is opened by different menus
    /// (alone, E with the hero half, crafting, a chest, a workbench, a furnace, the town centre's village window) at
    /// 1600×900, 1280×720 and 1600×900 with 125 %: its rect is the same in every menu of a layout, lies on screen at the
    /// right edge, and the other window never overlaps it. Prints "[auto] invplace38: … ok=…".
    /// </summary>
    async Task TourInventoryPlace38(string dir)
    {
        var p = _world?.Player;
        var dock = HeroInventoryDock.Find(_hud);
        var hero = CharacterWindow.Find(_hud);
        var tc = _session?.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == VillageRules.LocalTeam);
        if (p == null || _authority == null || dock == null || hero == null)
        {
            GD.Print("[auto] invplace38: setup ok=False");
            return;
        }
        var window = GetWindow();
        var size0 = window.Size;
        int scale0 = GameSettings.Current.UiScale;
        var menu = _hud.Build;
        var cleanup = new List<long>();
        var bag = _authority.InventoryOf(NetConst.HostNetId);
        var granted = new Dictionary<string, int> { ["item.planks"] = 40, ["item.sticks"] = 12, ["item.stone"] = 50 };
        var before = granted.Keys.ToDictionary(k => k, k => bag.Count(k));
        foreach (var (item, n) in granted) bag.Add(item, n);
        bool collapsed0 = HeroInventoryDock.Collapsed;
        void CloseAll()
        {
            dock.CloseAll();
            _hud.Storage.Close();
            _hud.Crafting.Close();
            StationWindow.Find(_hud)?.Close();
            VillageWindow.Find(_hud)?.Close();
            _hud.GetNodeOrNull<MachineWindow>("Machine")?.Close();
            CloseWindows49();
            if (menu.IsOpen) menu.Close();
        }
        bool allOk = true;
        try
        {
            CloseAll();
            async Task<Building> Put(string defId, int dx, int dz)
            {
                var def = BuildingDatabase.Get(defId);
                (int X, int Z)? cell = null;
                foreach (var (ox, oz) in new[] { (dx, dz), (dx + 3, dz), (dx, dz + 3), (dx - 3, dz), (dx, dz - 3), (dx + 5, dz + 5), (dx - 5, dz - 5) })
                    if ((cell = FreeCell(def, (int)Math.Floor(p.WorldX) + ox, (int)Math.Floor(p.WorldZ) + oz)) != null) break;
                if (cell is not { } c) return null;
                menu.Open();
                menu.Select(def.Id);
                await Frames(2);
                menu.PlaceAt(c.X, c.Z);
                await Frames(3);
                menu.Close();
                var b = _session.Buildings.All.FirstOrDefault(o => o.Def == def.Id && o.X == c.X && o.Z == c.Z);
                if (b?.Construction != null) _authority.AddBuildWork(b.Id, 1000);
                if (b != null) cleanup.Add(b.Id);
                await WaitFor(() => _session.Buildings.Get(b?.Id ?? -1)?.Construction == null, 3);
                return b;
            }
            // Free level ground beside the hero for the three player buildings.
            var chestDef = BuildingDatabase.Get("building.chest");
            if (OpenGround(chestDef, p.WorldX + 12, p.WorldZ + 12, half: 7, noUnits: true) is { } spot) _world.TeleportPlayer(spot.X, spot.Z);
            await Wait(0.5);
            var chest = await Put("building.chest", 2, 0);
            var bench = await Put("building.workbench", -3, 0);
            var furnace = await Put("building.furnace", 0, 3);
            var fire = await Put("building.campfire", -3, 3);
            var made54 = new List<Building>();
            var mill = SpawnNow45("building.sawmill", p.WorldX + 9, p.WorldZ + 9, made54);
            cleanup.AddRange(made54.Select(b => b.Id));
            double hx = p.WorldX, hz = p.WorldZ;

            var menus = new List<(string Name, Func<Task> Open, Func<Rect2> Other)>
            {
                ("allein", () => { _hud.Inventory.Open(_session.Inventory); return Task.CompletedTask; }, () => new Rect2()),
                ("E mit Held", () => { HeroInventoryDock.Collapsed = false; dock.Toggle(); return Task.CompletedTask; }, () => hero.PanelRect),
                ("Handwerk", () => { _hud.Inventory.Open(_session.Inventory); _hud.Crafting.Open(); return Task.CompletedTask; }, () => _hud.Crafting.PanelRect),
            };
            void Use(Building b)
            {
                var at = b.GetFootprint();
                if (b == mill) _world.TeleportPlayer(at.CenterX, at.Z1 + 1.5); // stands a little apart
                else _world.TeleportPlayer(hx, hz);
                UseBuildingNow(_session.Buildings.Get(b.Id));
            }
            if (chest != null) menus.Add(("Truhe", () => { Use(chest); return Task.CompletedTask; }, () => _hud.Storage.PanelRect));
            if (bench != null) menus.Add(("Werkbank", () => { Use(bench); return Task.CompletedTask; }, () => StationWindow.Find(_hud)?.PanelRect ?? new Rect2()));
            if (mill != null) menus.Add(("Sägewerk mit Knopf", async () =>
            {
                Use(mill);
                await Frames(3);
                if (!_hud.Inventory.IsOpen) _hud.Storage.InventoryButton.EmitSignal(BaseButton.SignalName.Pressed);
            }, () => _hud.Storage.PanelRect));
            if (fire != null) menus.Add(("Lagerfeuer", () => { Use(fire); return Task.CompletedTask; }, () => StationWindow.Find(_hud)?.PanelRect ?? new Rect2()));
            if (furnace != null) menus.Add(("Ofen", () => { Use(furnace); return Task.CompletedTask; }, () => _hud.GetNodeOrNull<MachineWindow>("Machine")?.PanelRect ?? new Rect2()));
            if (tc != null) menus.Add(("Dorfzentrum", () =>
            {
                var f = tc.GetFootprint(); // the window closes when the hero is far from the building
                _world.TeleportPlayer(f.X0 - 1.0, f.CenterZ);
                OpenVillage(tc.Id);
                VillageWindow.Find(_hud)?.ShowTab(VillageWindow.TabStock); // 0.49: the inventory comes with the tab "Lager"
                return Task.CompletedTask;
            }, () => VillageWindow.Find(_hud)?.PanelRect ?? new Rect2()));

            foreach (var l in Layouts38.Where(x => x.Name != "1280x720_ui125").Append((Size: new Vector2I(1024, 600), Scale: 0, Name: "1024x600")))
            {
                await SetLayout38(l);
                var view = GetViewport().GetVisibleRect();
                Rect2? first = null;
                bool same = true, fits = true, apart = true, opened = true;
                var notes = new List<string>();
                foreach (var (name, open, other) in menus)
                {
                    CloseAll();
                    await Frames(2);
                    await open();
                    await Wait(0.4);
                    var r = _hud.Inventory.PanelRect;
                    var o = other();
                    bool isOpen = _hud.Inventory.IsOpen && (name == "allein" || o.Size.X > 0);
                    opened &= isOpen;
                    first ??= r;
                    // 0.54: a window that takes items stands beside the inventory, both centred as a pair.
                    bool pair = o.Size.X > 0 && name is not ("E mit Held" or "Handwerk");
                    var both = o.Merge(r);
                    bool eq = pair ? Mathf.Abs(both.GetCenter().X - view.GetCenter().X) <= 2 && o.End.X <= r.Position.X && PairOk54(o)
                        : (r.Position - first.Value.Position).Length() < 0.6f && (r.Size - first.Value.Size).Length() < 0.6f;
                    same &= eq;
                    bool onScreen = UiScale.Fits(r, view) && (pair ? UiScale.Fits(o, view) : Mathf.Abs(r.End.X - (view.Size.X - InventoryAnchor.RightMargin)) < 1);
                    fits &= onScreen;
                    bool free = o.Size.X <= 0 || !o.Intersects(r);
                    apart &= free;
                    notes.Add(Inv38($"{name} {r.Position.X:0},{r.Position.Y:0} {r.Size.X:0}x{r.Size.Y:0}{(o.Size.X > 0 ? $" other {o.Position.X:0}-{o.End.X:0} slots {_hud.Inventory.SlotNow:0}" : "")}{(eq ? "" : " MOVED")}{(free ? "" : " OVERLAP")}{(isOpen ? "" : " NOT OPEN")}"));
                    if (l.Name != "1600x900_ui125" || name is "Dorfzentrum" or "Werkbank" or "E mit Held") await Shot(dir, $"invplace38_{l.Name}_{name.Replace(' ', '_')}");
                }
                CloseAll();
                bool ok = same && fits && apart && opened && menus.Count >= 6;
                allOk &= ok;
                GD.Print(Inv38($"[auto] invplace38: {l.Name} (visible {view.Size.X:0}x{view.Size.Y:0}), {menus.Count} menus: at its place or a centred pair {same}, on screen {fits}, no overlap {apart}, all open {opened}: {string.Join("; ", notes)} ok={ok}"));
            }
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] invplace38 failed: {e}");
            allOk = false;
        }
        finally
        {
            CloseAll();
            HeroInventoryDock.Collapsed = collapsed0;
            GameSettings.Current.UiScale = scale0;
            window.Size = size0;
            UiScale.Refresh();
            foreach (long id in cleanup)
                if (_session.Buildings.Get(id) != null) _authority.Handle(NetConst.HostNetId, new RemoveBuildingCommand(id));
            foreach (var (item, n) in before)
            {
                int extra = bag.Count(item) - n;
                if (extra > 0) bag.Remove(item, extra);
            }
            await Wait(0.4);
        }
        GD.Print($"[auto] invplace38: all layouts ok={allOk}");
    }
}
