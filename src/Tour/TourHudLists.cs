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

// 0.33 (agent U): automated checks of the open playtest points on the HUD: the top bar's "Mehr" list grouped by
// stockpile category, the profiler always on the screen below a tall event card, and the town centre's last tab
// saved in the settings (single-player tour step "hudlists").
public partial class Main
{
    /// <summary>
    /// Single-player tour step (--shots, key "hudlists"; works on its own): (1) "Mehr ▾" lists the extra stockpile
    /// entries under the categories of the stockpile window (Nahrung with its sum first, every food item with its
    /// cap) at 1600×900 and 1280×720 (screenshots "hudlists_bar_1600/1280"); (2) with the frame and tick profiler on
    /// and a tall event card (Chronik open) both stay on the screen and do not overlap ("hudlists_profiler_1600/1280");
    /// (3) the town centre tab goes into the settings ("townCentreTab"). Prints "[auto] hudlists: … ok=…".
    /// </summary>
    async Task TourHudLists(string dir)
    {
        var store = _session?.Village;
        var bar = _hud?.Resources;
        if (store == null || bar == null || _authority == null)
        {
            GD.Print("[auto] hudlists: setup ok=False (no village, bar or authority)");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var window = GetWindow();
        var size0 = window.Size;
        var saved = store.Of(team).ToDictionary(kv => kv.Key, kv => kv.Value);
        var prof = _hud.Profiling;
        bool frame0 = prof.FrameOn, tick0 = prof.TickOn;
        string tab0 = GameSettings.Current.TownCentreTab;
        try
        {
            // 1) The grouped list.
            foreach (var (item, n) in new[] { ("item.bread", 6), ("item.apple", 4), ("item.sticks", 8), ("item.flint", 3), ("item.stone_axe", 2), ("item.sapling_broadleaf", 3) })
                if (store.Count(team, item) < n) _authority.Village.Add(team, item, n); // tools too (no deposit rule)
            store.Raise(team);
            bool allOk = true;
            foreach (var size in new[] { new Vector2I(1600, 900), new Vector2I(1280, 720) })
            {
                window.Size = size;
                await Wait(0.6);
                bar.SetExpanded(true);
                await Frames(4);
                var cats = bar.ListCategories.ToList();
                var view = GetViewport().GetVisibleRect();
                var list = bar.ListRect;
                string bread = bar.ListEntryText("item.bread") ?? "";
                bool order = cats.Count >= 3 && cats[0] == StockCategories.Food && cats.Contains(StockCategories.Building) && cats.Contains(StockCategories.Gear)
                             && cats.Select(StockCategories.Rank).SequenceEqual(cats.Select(StockCategories.Rank).OrderBy(r => r));
                bool fits = list.Size.Y > 0 && list.End.Y <= view.End.Y + 0.5f && list.End.X <= view.End.X + 0.5f;
                bool capShown = bread.Contains(" / ");
                bool ok = order && fits && capShown;
                allOk &= ok;
                await Shot(dir, $"hudlists_bar_{size.X}");
                GD.Print(Inv($"[auto] hudlists: bar list {size.X}x{size.Y} groups [{string.Join(", ", cats)}], bread '{bread}', list {list.Position.Y:0}-{list.End.Y:0} of {view.Size.Y:0} ok={ok}"));
                bar.SetExpanded(false);
            }

            // 2) Profiler below a tall event card.
            var events = EventPanel.Find(_hud);
            foreach (var id in new[] { "event.wolf_tracks", "event.rain_returns", "event.festival", "event.merchant" })
            {
                _session.Actions.Send(new DebugEventCommand(id));
                await Wait(0.2);
            }
            await WaitFor(() => events != null && (events.BadgeShown || events.CardRect.Size.X > 0), 5);
            if (events != null)
            {
                events.Visible = true;
                events.Open(_session.WorldEvents?.Log.LastOrDefault()?.Id ?? 0);
                events.Expand();
                if (events.ShownLog.Count == 0) events.ToggleLog();
            }
            prof.SetFrame(true);
            prof.SetTick(true);
            // The last one at 100 % interface size: only 720 units high, the tables show fewer rows.
            foreach (var (size, scale) in new (Vector2I, float?)[] { (new(1600, 900), null), (new(1280, 720), null), (new(1280, 720), 1f) })
            {
                window.Size = size;
                UiScale.TestFactor = scale;
                UiScale.Refresh();
                await Wait(1.0);
                var view = GetViewport().GetVisibleRect();
                var card = events?.CardRect ?? new Rect2();
                var pr = prof.OverlayRect;
                bool onScreen = pr.Size.Y > 0 && pr.Position.Y >= 0 && pr.End.Y <= view.End.Y + 0.5f;
                bool apart = card.Size.Y <= 0 || !card.Intersects(pr);
                bool ok = onScreen && apart && card.Size.Y > 0;
                allOk &= ok;
                await Shot(dir, $"hudlists_profiler_{size.X}{(scale == null ? "" : "_100")}");
                GD.Print(Inv($"[auto] hudlists: profiler {size.X}x{size.Y} ({view.Size.Y:0} high, {prof.RowLimit} rows): event card {card.Position.Y:0}-{card.End.Y:0} (Chronik {events?.ShownLog.Count ?? 0} lines), profiler {pr.Position.Y:0}-{pr.End.Y:0}, on screen {onScreen}, apart {apart} ok={ok}"));
            }
            UiScale.TestFactor = null;
            UiScale.Refresh();
            prof.SetFrame(frame0);
            prof.SetTick(tick0);

            // 3) The town centre tab is saved in the settings.
            var tc = _session.Buildings.All.FirstOrDefault(b => b.Def == VillageRules.TownCenter && b.Construction == null && VillageRules.TeamOf(b) == team);
            bool saved1 = false, file = false;
            if (tc != null)
            {
                var tf = tc.GetFootprint();
                _world.TeleportPlayer(tf.CenterX, tf.Z0 + tf.D + 1.2);
                await Wait(0.4);
                UseBuildingNow(tc);
                await WaitFor(() => VillageWindow.Find(_hud)?.IsOpen == true, 5);
                var w = VillageWindow.Find(_hud);
                w?.ShowTab(VillageWindow.TabStock);
                saved1 = GameSettings.Current.TownCentreTab == VillageWindow.TabStock;
                try
                {
                    file = GameSettings.FilePath != null && System.IO.File.ReadAllText(GameSettings.FilePath).Contains("\"townCentreTab\": \"Lager\"");
                }
                catch (Exception) { }
                w?.ShowTab(VillageWindow.TabVillage);
                w?.Close();
            }
            bool tabOk = saved1 && file && GameSettings.Current.TownCentreTab == VillageWindow.TabVillage;
            allOk &= tabOk;
            GD.Print($"[auto] hudlists: town centre tab saved {saved1}, in the settings file {file}, back to Dorf {GameSettings.Current.TownCentreTab} ok={tabOk}");
            GD.Print($"[auto] hudlists: all ok={allOk}");
        }
        catch (Exception e)
        {
            GD.PushError($"[auto] hudlists failed: {e}");
            GD.Print($"[auto] hudlists: exception ok=False {e.Message}");
        }
        finally
        {
            UiScale.TestFactor = null;
            UiScale.Refresh();
            window.Size = size0;
            prof.SetFrame(frame0);
            prof.SetTick(tick0);
            bar.SetExpanded(false);
            if (tab0 != GameSettings.Current.TownCentreTab)
            {
                GameSettings.Current.TownCentreTab = tab0;
                GameSettings.Current.Save();
            }
            foreach (var key in store.Of(team).Keys.ToList())
            {
                int want = saved.GetValueOrDefault(key);
                int have = store.Count(team, key);
                if (have > want) store.Take(team, key, have - want);
            }
            store.Raise(team);
        }
    }
}
