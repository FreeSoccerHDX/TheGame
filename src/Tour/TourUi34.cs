using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.34 (agent A): UI and comfort from the playtest. Tour step "ui34" and multiplayer step "ui34" (tools/mp_test.ps1):
// multi-line hover tooltips, the click hint only in the player's own storage, the station bar never runs backwards,
// real download progress, the hero in the free camera (select, walk on), the event card's × beside the scroll bar,
// windows above the HUD buttons, sprint hold/toggle and mouse sensitivity, the maximum health from "Leben", the build
// menu tab "Spieler" and the orange "Zu weit weg" at the mouse when tearing down.
public partial class Main
{
    /// <summary>Tour step "ui34". Prints "[auto] ui34: … ok=…" lines and takes screenshots ui34_*.</summary>
    async Task TourUi34(string dir)
    {
        var p = _world?.Player;
        var inv = _session?.Inventory;
        var store = _session?.Buildings;
        var rig = _world?.Rig;
        if (p == null || inv == null || store == null || rig == null || _authority == null)
        {
            GD.Print("[auto] ui34: setup ok=False");
            return;
        }
        var menu = _hud.Build;
        var placed = new List<Building>();
        bool sprintToggle0 = GameSettings.Current.SprintToggle;
        float sens0 = GameSettings.Current.MouseSensitivity;
        try
        {
            // Leftovers of earlier steps: windows, the free camera, the build menu.
            menu.Close();
            _hud.Storage.Close();
            StationWindow.Find(_hud)?.Close();
            rig.SetFreeMode(false);
            _world.Units?.Select(null);
            var spot = FindPlace(h => h > 2f && h < 25f, near: (p.WorldX + 40, p.WorldZ + 40)) ?? (p.WorldX, p.WorldZ);
            var ground = OpenGround(BuildingDatabase.Get(FoodRules.Mill), (int)Math.Floor(spot.X), (int)Math.Floor(spot.Z), half: 10, noUnits: true);
            double fx = (ground?.X ?? spot.X) + 0.5, fz = (ground?.Z ?? spot.Z) + 0.5;
            _world.TeleportPlayer(fx, fz);
            rig.RotateTo(0f);
            rig.ZoomTo(18f, 50f);
            rig.SnapToTarget();
            await Wait(0.6);
            fx = p.WorldX;
            fz = p.WorldZ;
            int cx = (int)Math.Floor(fx), cz = (int)Math.Floor(fz);
            Building Put(string def, int x, int z)
            {
                var b = new Building { Def = def, X = x, Z = z, Rotation = 0, Owner = "tour" };
                if (BuildingDatabase.Get(def)?.StorageSlots > 0) b.Storage = new List<SlotData>();
                b = store.Add(b);
                _authority.Sink?.Broadcast(new BuildingUpsertEvent(b.Clone(), 0));
                placed.Add(b);
                return b;
            }

            // 1) Hover tooltip: one line per part, like an item tooltip.
            var ip = _hud.Interaction;
            ip.PointerOverride = new Vector2(420, 300);
            ip.ShowHover("Feld – öffnen", "Linksklick: Fenster öffnen · Dorfgebäude · Getreide wächst (59 %) · wird gepflegt", false);
            await Frames(1);
            string detail = ip.DetailText;
            int lines = detail.Split('\n').Length;
            ip.PointerOverride = null;
            ip.HideHover();
            GD.Print($"[auto] ui34: hover tooltip in {lines} lines '{detail.Replace("\n", " | ")}' ok={lines == 4 && !detail.Contains(" · ")}");

            // 2) Build menu: the tab "Lager" reads "Spieler" and holds the player's stations; no "Handwerk" tab any more.
            menu.Open();
            menu.ShowCategory(BuildMenu.PlayerCategory);
            await Frames(3);
            await Shot(dir, "ui34_buildmenu_spieler");
            string[] playerDefs = { "building.chest", "building.workbench", "building.campfire", "building.furnace", "building.saw" };
            bool inTab = playerDefs.All(d => BuildMenu.CategoryOf(BuildingDatabase.Get(d)) == BuildMenu.PlayerCategory);
            bool villageStays = BuildMenu.CategoryOf(BuildingDatabase.Get(FoodRules.Mill)) != BuildMenu.PlayerCategory
                                && BuildMenu.CategoryOf(BuildingDatabase.Get("building.sawmill")) == "Produktion";
            string tabText = menu.TabText(BuildMenu.PlayerCategory);
            bool noCraftTab = !menu.Categories.Contains("Handwerk");
            menu.Close();
            GD.Print($"[auto] ui34: build menu tab '{tabText}', player stations in it {inTab}, village production stays {villageStays}, no Handwerk tab {noCraftTab}, tabs [{string.Join(", ", menu.Categories.Select(c => menu.TabText(c)))}] ok={tabText == "Spieler" && inTab && villageStays && noCraftTab}");

            // 3) The click hint: only in the player's own storage (chest), not in village buildings.
            var chest = Put("building.chest", cx + 3, cz - 4);
            var mill = Put(FoodRules.Mill, cx - 5, cz - 6);
            var forester = Put(FoodRules.Forester, cx - 6, cz + 4);
            await Frames(3);
            _hud.Storage.Open(chest.Id);
            await Frames(3);
            string chestHint = _hud.Storage.HintText;
            _hud.Storage.Open(mill.Id);
            await Frames(3);
            bool millFlowHint = _hud.Storage.Workplace.FlowHintShown;
            string millHint = _hud.Storage.HintText;
            await Shot(dir, "ui34_mill_window");
            _hud.Storage.Open(forester.Id);
            await Frames(3);
            string foresterHint = _hud.Storage.HintText;
            _hud.Storage.Close();
            // The real hover over the mill: several lines at the mouse.
            var mfp = mill.GetFootprint();
            p.AimOverride = rig.Camera.UnprojectPosition(new Vector3((float)(mfp.CenterX - _world.OriginX), p.GroundAt(mfp.CenterX, mfp.CenterZ) + 1.0f, (float)(mfp.CenterZ - _world.OriginZ)));
            ip.PointerOverride = p.AimOverride;
            await Wait(0.4);
            string millHover = ip.HoverVisible ? ip.DetailText : "";
            await Shot(dir, "ui34_hover");
            p.AimOverride = null;
            ip.PointerOverride = null;
            GD.Print($"[auto] ui34: hover over the mill '{p.HoverTitle}': '{millHover.Replace("\n", " | ")}' ok={p.HoverBuilding?.Id == mill.Id && millHover.Split('\n').Length >= 2}");
            bool hintOk = chestHint.Contains("Klick: Stapel nehmen") && !millFlowHint && !millHint.Contains("Klick") && !foresterHint.Contains("Klick");
            GD.Print($"[auto] ui34: click hint chest '{chestHint.Replace("\n", " ")}', mill flow hint {millFlowHint} '{millHint}', forester '{foresterHint.Replace("\n", " ")}' ok={hintOk}");

            // 4) The workbench bar never runs backwards within a unit (the host's live progress was counted twice).
            var bench = Put("building.workbench", cx + 1, cz - 3);
            var recipe = RecipeDatabase.Get("recipe.planks_workbench");
            inv.Add("item.wood", 3);
            await Frames(2);
            OpenStation(bench.Id);
            await Frames(3);
            var st = StationWindow.Find(_hud);
            _session.Actions.Send(new StationCraftCommand(bench.Id, recipe?.Id, 3));
            await WaitFor(() => st != null && st.RunningProgress >= 0, 3);
            int back = 0, resets = 0, samples = 0;
            double last = -1, worst = 0;
            ulong t0 = SimMsec();
            while (SimMsec() - t0 < 3500 && st != null && st.IsOpen)
            {
                await Frames(1);
                double v = st.RunningProgress;
                if (v < 0) continue;
                samples++;
                if (last >= 0 && v < last - 1e-4)
                {
                    if (v < 0.2 && last > 0.5) resets++; // the next unit starts
                    else
                    {
                        back++;
                        worst = Math.Max(worst, last - v);
                    }
                }
                last = v;
            }
            await Shot(dir, "ui34_workbench");
            st?.Close();
            CloseWindows49();
            GD.Print(Inv($"[auto] ui34: workbench bar {samples} frames, backwards {back} (worst {worst:0.000}), next units {resets} ok={samples > 30 && back == 0}"));

            // 5) Tearing down from 18 m away (0.49: allowed like beside it): the hover says what it brings, no complaint in the build menu.
            _world.TeleportPlayer(fx + 18, fz + 6);
            rig.ZoomTo(30f, 55f);
            rig.SnapToTarget();
            await Wait(0.5);
            menu.Open();
            menu.SetMode(BuildMenu.Mode.Remove);
            var bf = bench.GetFootprint();
            Vector2 BenchScreen() => rig.Camera.UnprojectPosition(new Vector3((float)(bf.CenterX - _world.OriginX), p.GroundAt(bf.CenterX, bf.CenterZ) + 0.6f, (float)(bf.CenterZ - _world.OriginZ)));
            p.AimOverride = BenchScreen();
            ip.PointerOverride = p.AimOverride;
            PointMouseAt(p.AimOverride.Value); // the HUD hides the hover while the real mouse is over a panel (Hud.HoverSuppressed)
            await Wait(0.4);
            bool farHover = p.HoverBuilding?.Id == bench.Id && !p.HoverBlocked && p.HoverDetail.Contains("Abreißen") && ip.HoverVisible;
            string farText = p.HoverDetail;
            await Shot(dir, "ui34_demolish_far");
            bool notBelow = !menu.StatusText.Contains(BuildRules.TextTooFar);
            _world.TeleportPlayer(bf.CenterX + 2.5, bf.CenterZ + 1.5);
            rig.SnapToTarget();
            await Wait(0.5);
            p.AimOverride = BenchScreen();
            ip.PointerOverride = p.AimOverride;
            PointMouseAt(p.AimOverride.Value);
            await Wait(0.4);
            bool nearOk = p.HoverBuilding?.Id == bench.Id && !p.HoverBlocked && p.HoverDetail.Contains("Abreißen");
            menu.SetMode(BuildMenu.Mode.None);
            menu.Close();
            p.AimOverride = null;
            ip.PointerOverride = null;
            bool benchStays = store.Get(bench.Id) != null;
            GD.Print($"[auto] ui34: demolish far: hover '{farText}' free {farHover}, build menu status '{menu.StatusText}' clean {notBelow}; near: '{p.HoverDetail}' {nearOk}, bench stays {benchStays} ok={farHover && notBelow && nearOk && benchStays}");

            // 6) Free camera: a walk goes on (also after Z), a click selects the hero, a right click lets him walk.
            _world.TeleportPlayer(fx, fz);
            rig.ZoomTo(18f, 50f);
            rig.SnapToTarget();
            await Wait(0.5);
            var walkGoal = OpenGround(BuildingDatabase.Get("building.chest"), cx - 18, cz + 2, half: 2, noUnits: true);
            double gx = (walkGoal?.X ?? cx - 18) + 0.5, gz = (walkGoal?.Z ?? cz + 2) + 0.5;
            p.WalkTo(gx, gz);
            await Wait(0.3);
            double sx = p.WorldX, sz = p.WorldZ;
            rig.SetFreeMode(true);
            await Wait(0.8);
            double walkedFree = Dist(sx, sz, p.WorldX, p.WorldZ);
            rig.SetFreeMode(false);
            await Frames(3);
            bool keeps = p.HasTarget || Dist(p.WorldX, p.WorldZ, gx, gz) < 1.0;
            await WaitFor(() => !p.HasTarget, 8);
            GD.Print(Inv($"[auto] ui34: free camera: the walk goes on {walkedFree:0.0} m, kept after Z {keeps} ok={walkedFree > 1.0 && keeps}"));

            rig.SetFreeMode(true);
            await Wait(0.3);
            var cam = rig.Camera;
            Vector2 heroScreen = cam.UnprojectPosition(p.GlobalPosition + new Vector3(0, 0.9f, 0));
            long extra = _authority.SpawnWorker(VillageRules.DefaultTeam, p.WorldX + 12, p.WorldZ + 12);
            await WaitFor(() => _session.Units.Get(extra) != null, 2);
            _world.Units.Select(new[] { extra });
            await Frames(3);
            bool unitBadge = (_hud.GetNodeOrNull<FreeCameraBadge>("FreeCamera")?.Text ?? "").Contains("Befehl an die Auswahl");
            Click(heroScreen);
            await Frames(3);
            bool selected = unitBadge && _world.Units.Selected.Count == 0; // the right click is the hero's again
            _authority.Units.Remove(extra);
            var badge = _hud.GetNodeOrNull<FreeCameraBadge>("FreeCamera");
            await Frames(2);
            string badgeText = badge?.Text ?? "";
            double tx = p.WorldX + 5, tz = p.WorldZ + 3;
            Vector2 target = cam.UnprojectPosition(new Vector3((float)(tx - _world.OriginX), Mathf.Max(p.GroundAt(tx, tz), 0f), (float)(tz - _world.OriginZ)));
            double hx = p.WorldX, hz = p.WorldZ;
            Click(target, MouseButton.Right);
            await Frames(3);
            var route = _world.Units?.LastRoute;
            bool walks = p.HasTarget;
            await Shot(dir, "ui34_freecam_selected");
            await Wait(1.0);
            double moved = Dist(hx, hz, p.WorldX, p.WorldZ);
            Vector2 empty = cam.UnprojectPosition(new Vector3((float)(p.WorldX - 6 - _world.OriginX), Mathf.Max(p.GroundAt(p.WorldX - 6, p.WorldZ - 4), 0f), (float)(p.WorldZ - 4 - _world.OriginZ)));
            Click(empty);
            await Frames(3);
            bool deselected = p.InspectKey == null && _world.Units.Selected.Count == 0;
            rig.SetFreeMode(false);
            await Frames(2);
            GD.Print(Inv($"[auto] ui34: free camera: click on the hero drops the worker selection {selected}, badge '{badgeText.Replace("\n", " | ")}', right click route {route} walks {walks} ({moved:0.0} m), click into the open clears {deselected} ok={selected && badgeText.Contains("Befehl an deinen Helden") && route == RightClickRoute.Hero && walks && moved > 1.0 && deselected}"));
            await WaitFor(() => !p.HasTarget, 5);

            // 7) Sprint "Umschalten": one press, he sprints whenever he can (also again after too little food).
            // 0.35: full health first (no sprint while health is low; earlier steps of a long run leave the hero hurt,
            // e.g. Leben 8 in the full run r35b).
            _authority.VitalsOf(NetConst.HostNetId)?.Set(100f, 100f, 100f);
            await Wait(0.2);
            GameSettings.Current.SprintToggle = true;
            PressKey(Key.Shift);
            await Frames(2);
            bool latched = p.SprintLatched;
            var (s1x, s1z) = FlatWalkTarget(p.WorldX, p.WorldZ, 18, 0.0); // 0.35: on the same level (cliffs block)
            p.WalkTo(s1x, s1z);
            await Wait(0.5);
            bool sprints = p.Sprinting;
            _session.Actions.Send(new DebugVitalsCommand(5f, 5f));
            await Wait(0.4);
            bool pausedLow = !p.Sprinting && p.SprintLatched;
            _session.Actions.Send(new DebugVitalsCommand(100f, 100f));
            await Wait(0.4);
            if (!p.HasTarget) p.WalkTo(FlatWalkTarget(p.WorldX, p.WorldZ, 14, Math.PI).X, FlatWalkTarget(p.WorldX, p.WorldZ, 14, Math.PI).Z);
            await Wait(0.3);
            bool resumed = p.Sprinting;
            PressKey(Key.Shift);
            await Frames(2);
            bool off = !p.SprintLatched;
            await Wait(0.2);
            bool walksOnly = !p.Sprinting;
            GameSettings.Current.SprintToggle = false;
            await WaitFor(() => !p.HasTarget, 8);
            GD.Print($"[auto] ui34: sprint toggle: latched {latched}, sprints {sprints}, low food pauses {pausedLow}, resumes by itself {resumed}, second press off {off} (walks {walksOnly}) ok={latched && sprints && pausedLow && resumed && off && walksOnly}");

            // 8) Options "Maus & Tasten": sensitivity (1.0 = 80 % of the old turning speed) and the sprint mode.
            _options.Open();
            _options.ShowSection(OptionsMenu.SectionKeys);
            await Wait(0.3);
            _options.MouseSensitivitySlider.Value = 150;
            _options.SprintModeButton(true)?.EmitSignal(BaseButton.SignalName.Pressed);
            bool stored = Mathf.IsEqualApprox(GameSettings.Current.MouseSensitivity, 1.5f) && GameSettings.Current.SprintToggle;
            await Shot(dir, "ui34_options_mouse");
            _options.MouseSensitivitySlider.Value = 100;
            _options.SprintModeButton(false)?.EmitSignal(BaseButton.SignalName.Pressed);
            bool restored = Mathf.IsEqualApprox(GameSettings.Current.MouseSensitivity, 1f) && !GameSettings.Current.SprintToggle;
            _options.Close();
            await Frames(2);
            float yaw0 = rig.TargetYaw;
            var mid = GetViewport().GetVisibleRect().Size / 2;
            GetViewport().PushInput(new InputEventMouseMotion { Position = mid, GlobalPosition = mid, Relative = new Vector2(100, 0), ButtonMask = MouseButtonMask.Middle });
            await Frames(2);
            float turned = yaw0 - rig.TargetYaw;
            rig.RotateTo(yaw0);
            float want = 100 * 0.006f * GameSettings.MouseLookBase;
            GD.Print(Inv($"[auto] ui34: options: sensitivity and sprint stored {stored}, restored {restored}; 100 px middle drag turns {turned:0.000} rad (want {want:0.000} = 80 % of {100 * 0.006f:0.000}) ok={stored && restored && Math.Abs(turned - want) < 0.01f}"));

            // 9) "Leben" through Zähigkeit: the vitals show 120 at full health.
            await ResetHeroProgress();
            _session.Actions.Send(new DebugHeroXpCommand(SkillRules.XpToReach(2)));
            await WaitFor(() => _session.Progress.Points >= 1, 3);
            _session.Actions.Send(new LearnSkillCommand("fighter.toughness"));
            await WaitFor(() => _session.Progress.Has("fighter.toughness"), 3);
            // Full health first: earlier steps (raids, conquest) may have hurt or defeated the hero (respawn at 50).
            if (_authority?.VitalsOf(NetConst.HostNetId) is { } hv)
            {
                hv.Set(hv.Food, hv.Water, PlayerVitals.Max);
                _session.Actions.Send(new DebugVitalsCommand(hv.Food, hv.Water)); // sends the vitals at once
                await WaitFor(() => _session.Vitals.Health >= PlayerVitals.Max - 0.01f, 3);
            }
            await Wait(0.8);
            float maxLearned = _hud.Vitals.HealthMax;
            string vitals = _hud.Vitals.Describe();
            await Shot(dir, "ui34_vitals_120");
            await ResetHeroProgress();
            await Wait(0.8);
            float maxReset = _hud.Vitals.HealthMax;
            GD.Print(Inv($"[auto] ui34: health max with Zähigkeit {maxLearned:0} ('{vitals}'), after reset {maxReset:0} ok={Math.Abs(maxLearned - 120) < 0.01f && vitals.StartsWith("Leben 120") && Math.Abs(maxReset - 100) < 0.01f}"));

            // 10) Event card: the × sits beside the scroll bar; windows (inventory) cover the "Ereignisse" button.
            var events = EventPanel.Find(_hud);
            if (events != null)
            {
                // A full Chronik of its own (eight lines): in a fresh village the card with three events fits and never scrolls.
                _session.Actions.Send(new DebugEventCommand(null, "reset"));
                foreach (var id in Enumerable.Repeat("event.rain_returns", 6).Concat(new[] { "event.merchant", "event.festival", "event.rain_returns" }))
                {
                    _session.Actions.Send(new DebugEventCommand(id));
                    await Wait(0.2);
                }
                await WaitFor(() => events.BadgeShown || events.CardRect.Size.X > 0, 5);
                events.Visible = true;
                // The merchant's question (answers) with the open Chronik: taller than the room left, so the card scrolls.
                events.Open(_session.WorldEvents?.OpenQuestionOf(VillageRules.DefaultTeam)?.Id ?? _session.WorldEvents?.Log.LastOrDefault()?.Id ?? 0);
                if (!events.LogOpen) events.ToggleLog();
                var window = GetWindow();
                var size0 = window.Size;
                bool allApart = true;
                var notes = new List<string>();
                bool anyBar = false;
                foreach (var size in new[] { new Vector2I(1280, 720), new Vector2I(1600, 900), new Vector2I(1280, 520) })
                {
                    window.Size = size;
                    await Wait(0.8);
                    Rect2 close = events.CloseRect, bar = events.ScrollBarRect, content = events.ContentRect;
                    bool apart = close.Size.X > 0 && (bar.Size.X <= 0 || !close.Intersects(bar)) && (bar.Size.X <= 0 || bar.Position.X >= content.End.X - 0.5f);
                    allApart &= apart;
                    anyBar |= bar.Size.X > 0;
                    notes.Add(Inv($"{size.X}: × {close.Position.X:0},{close.Position.Y:0} bar {(bar.Size.X > 0 ? $"{bar.Position.X:0},{bar.Position.Y:0}" : "none")} content right {content.End.X:0}"));
                    await Shot(dir, $"ui34_event_card_{size.X}");
                }
                // A steady card: the scroll bar does not switch on and off.
                bool barShown = events.ScrollBarRect.Size.X > 0;
                int flips = 0;
                for (int i = 0; i < 30; i++)
                {
                    await Frames(1);
                    bool now = events.ScrollBarRect.Size.X > 0;
                    if (now != barShown) flips++;
                    barShown = now;
                }
                window.Size = size0;
                await Wait(0.4);
                if (events.LogOpen) events.ToggleLog();
                GD.Print($"[auto] ui34: event card {string.Join("; ", notes)}, a scroll bar seen {anyBar}, bar flips {flips} ok={allApart && anyBar && flips == 0}");

                // Close the card: the "Ereignisse" button shows; the inventory is drawn over it.
                events.Open(0);
                await Frames(3);
                if (!_hud.Inventory.IsOpen) _hud.Inventory.Toggle(inv);
                await Frames(3);
                bool below = HudOrder.IsBelowWindows(_hud, events) && events.GetIndex() < _hud.Inventory.GetIndex();
                var hb = HeroBar.Find(_hud);
                bool barBelow = hb == null || HudOrder.IsBelowWindows(_hud, hb);
                await Shot(dir, "ui34_inventory_over_events");
                _hud.Inventory.Toggle(inv);
                GD.Print($"[auto] ui34: windows above the HUD: events #{events.GetIndex()} < inventory #{_hud.Inventory.GetIndex()} {below}, hero bar below windows {barBelow} ok={below && barBelow}");
            }
            else GD.Print("[auto] ui34: event card missing ok=False");

            // 11) Download progress: the size of a file that is still being written (the gh download) is the real one.
            string tmp = Path.Combine(OS.GetUserDataDir(), "ui34_download");
            try
            {
                Directory.CreateDirectory(tmp);
                string file = Path.Combine(tmp, "part.bin");
                long seen;
                using (var fs = new FileStream(file, FileMode.Create, System.IO.FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                {
                    fs.Write(new byte[3 << 20]);
                    fs.Flush(true);
                    seen = Updater.DirectorySize(tmp);
                }
                long done = Updater.DirectorySize(tmp);
                GD.Print($"[auto] ui34: download progress: {seen} bytes seen while the file is open, {done} after ok={seen == 3 << 20 && done == 3 << 20}");
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch (Exception) { }
            }
        }
        catch (Exception e)
        {
            GD.Print($"[auto] ui34: failed {e.Message} ok=False");
        }
        finally
        {
            GameSettings.Current.SprintToggle = sprintToggle0;
            GameSettings.Current.MouseSensitivity = sens0;
            rig.SetFreeMode(false);
            p.AimOverride = null;
            _hud.Interaction.PointerOverride = null;
            menu.Close();
            _hud.Storage.Close();
            StationWindow.Find(_hud)?.Close();
            foreach (var b in placed)
            {
                if (store.Get(b.Id) == null) continue;
                store.Remove(b.Id);
                _authority.Sink?.Broadcast(new BuildingRemovedEvent(b.Id, 0));
            }
        }
    }

    /// <summary>Moves the viewport's mouse to a UI position (a pushed motion event, like Click) so checks that read the real mouse agree.</summary>
    void PointMouseAt(Vector2 position)
    {
        var at = UiScale.ToWindow(position);
        GetViewport().PushInput(new InputEventMouseMotion { Position = at, GlobalPosition = at });
    }

    /// <summary>
    /// Multiplayer step "ui34": the client learns Zähigkeit (debug experience); the maximum health its vitals show is the
    /// server's "Leben" total (120), and back to 100 after the reset. Prints "[mp] ui34: … ok=…".
    /// </summary>
    async Task MpUi34()
    {
        string result = "no skill data";
        bool ok = false;
        try
        {
            if (SkillDatabase.Trees.Count == 0) return;
            await ResetHeroProgress();
            if (!InGame) return;
            var g = _session.Progress;
            _session.Actions.Send(new DebugHeroXpCommand(SkillRules.XpToReach(2)));
            await WaitFor(() => !InGame || g.Points >= 1, 5);
            _session.Actions.Send(new LearnSkillCommand("fighter.toughness"));
            bool learned = await WaitFor(() => !InGame || g.Has("fighter.toughness"), 5);
            if (!InGame) return;
            var mirror = _session.Actions as ClientMirror;
            bool serverSent = await WaitFor(() => !InGame || Math.Abs((mirror?.HeroTotals?.GetValueOrDefault(HeroStats.Health) ?? 0) - 120) < 1e-6, 5);
            // The bar follows the totals in its next frame (VitalsDisplay); a busy client may need a few frames for it.
            await WaitFor(() => !InGame || Math.Abs(_hud.Vitals.HealthMax - 120) < 0.01f, 3);
            double server = mirror?.HeroTotals?.GetValueOrDefault(HeroStats.Health) ?? 0;
            float shown = _hud.Vitals.HealthMax;
            await ResetHeroProgress();
            await WaitFor(() => !InGame || Math.Abs(_hud.Vitals.HealthMax - 100) < 0.01f, 3);
            float after = _hud.Vitals.HealthMax;
            ok = learned && serverSent && Math.Abs(shown - 120) < 0.01f && Math.Abs(after - 100) < 0.01f;
            result = Inv($"netid=#{_session.Actions.LocalNetId} learned Zähigkeit {learned}, server Leben {server:0}, vitals max {shown:0}, after reset {after:0}");
        }
        finally
        {
            if (InGame) GD.Print($"[mp] ui34: {result} ok={ok}");
        }
    }
}
