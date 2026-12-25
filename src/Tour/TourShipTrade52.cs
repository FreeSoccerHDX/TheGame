using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.UI;
using Gnomeworks.World;
using static System.FormattableString;

namespace Gnomeworks;

// 0.52 "shiptrade52": a trading ship from the panel to the store and back. The window finds the settlements a ship reaches,
// one never visited is refused; a trip started with the buttons loads, trades and brings the goods; the ship panel and the map
// show it; an order of the player's own ends it with the goods aboard, "Ausladen" brings them home. Pictures in German and
// English at both window sizes. The ship is put near its goal (a real voyage takes minutes; the core tests sail it).
public partial class Main
{
    async Task TourShipTrade52(string dir)
    {
        var p = _world?.Player;
        if (p == null || _authority == null || _session?.Village == null || _session.Factions == null)
        {
            GD.Print("[auto] shiptrade52: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var units = _world.Units;
        var rig = _world.Rig;
        var window = ShipTradeWindow.Ensure(_hud);
        var tech = _authority.Tech.Team(team);
        string age = tech.Age, language = L.Code;
        double homeX = p.WorldX, homeZ = p.WorldZ;
        var size0 = GetWindow().Size;
        int scale0 = GameSettings.Current.UiScale;
        Building yard = null;
        Boat ship = null;
        var states = _world.Generator.Factions.Sites.Select(s => _session.Factions.Get(s.Id)).Where(s => s is { Abandoned: false }).ToList();
        var contacted = states.ToDictionary(s => s.Id, s => s.Contacted?.ToList() ?? new List<int>());
        try
        {
            _authority.ClearEnemies();
            if (TechRules.AgeIndex(tech) < TechDatabase.AgeIndex("age.craft")) tech.Age = "age.craft";
            var def = BuildingDatabase.Get(HarbourRules.Harbour);
            if (ShoreCell(def, ShoreNeeds.Harbour, p.WorldX, p.WorldZ) is not { } shore)
            {
                GD.Print("[auto] shiptrade52: no shore ok=False");
                return;
            }
            yard = _session.Buildings.Add(new Building { Def = def.Id, X = shore.X, Z = shore.Z, Rotation = shore.Rotation, Team = team });
            ship = _authority.SpawnBoat(BoatRules.Large, team, shore.Spot.LaunchX, shore.Spot.LaunchZ);
            var (fx, fz) = LevelRules.Front(shore.Rotation);
            _world.TeleportPlayer(shore.Spot.ShoreX - fx * 6, shore.Spot.ShoreZ - fz * 6);
            rig.RotateTo(Mathf.Atan2(-fx, -fz) + 0.4f);
            rig.ZoomTo(34f, 42f);
            rig.SnapToTarget();
            await Wait(2);

            // 1) Never visited: the window finds the ways, but says that the hero has to go there first.
            foreach (var s in states) s.Contacted = new List<int>();
            units.SelectShips(new[] { ship.Id });
            await Wait(0.4);
            var panel = units.ShipPanel;
            string hold = panel.HoldText;
            Click(panel.TradeButton.GetGlobalRect().GetCenter());
            await Wait(0.3);
            bool open = window.IsOpen;
            bool found = await WaitFor(() => !window.Searching, 60);
            await Wait(0.7);
            string unknown = window.GoButton(0)?.TooltipText ?? "";
            await Shot(dir, "shiptrade52_unbesucht");
            GD.Print($"[auto] shiptrade52: panel '{hold}', window {open}, ways found {found}, settlement {window.Site}, unvisited refused {window.GoButton(0)?.Disabled} ('{unknown}'), hint '{window.NoneText}' ok={hold.Contains("120") && open && found && window.Site >= 0 && window.GoButton(0).Disabled && unknown == ShipTradeRules.TextUnknown}");
            if (window.Site < 0) return;

            // 2) Visited: a trip with an amount.
            var state = _session.Factions.Get(window.Site);
            foreach (var s in states) s.Contacted = new List<int> { team };
            var offers = FactionDatabase.Archetype(state.Archetype).Offers;
            int offer = Enumerable.Range(0, offers.Count).Where(i => ShipTradeRules.Refusal(state, i, team) == null).DefaultIfEmpty(-1).First();
            if (offer < 0)
            {
                GD.Print($"[auto] shiptrade52: settlement {state.Id} ({state.Archetype}) refuses every offer ok=False");
                return;
            }
            var o = offers[offer];
            _authority.VillageDeposit(team, o.Give, o.GiveCount * 4);
            state.Stock[offer] = Math.Max(state.Stock[offer], 5);
            await Wait(0.8);
            foreach (string lang in new[] { "de", "en" })
            {
                LangService.Switch(lang);
                foreach (var l in new[] { Layouts38[0], Layouts38[1], Layouts38[2] })
                {
                    await SetLayout38(l);
                    await Wait(0.6);
                    var r = window.PanelRect;
                    var view = window.GetViewportRect();
                    GD.Print(Invariant($"[auto] shiptrade52: window {lang} {l.Name} {r.Size.X:0}x{r.Size.Y:0} of {view.Size.X:0}x{view.Size.Y:0} ok={view.Encloses(r)}"));
                    await Shot(dir, $"shiptrade52_fenster_{lang}_{l.Name}");
                    if (lang == "en")
                        foreach (var g in LangGaps(window)) GD.Print($"[auto] shiptrade52: text does not fit {g.Where} {g.Missing} '{g.Text}'");
                }
            }
            LangService.Switch(language);
            (GetWindow().Size, GameSettings.Current.UiScale) = (size0, scale0);
            UiScale.Refresh();
            await Wait(0.6);
            PressKey(Key.Escape);
            await Wait(0.3);
            bool closed = !window.IsOpen && !_menu.Visible;
            Click(panel.TradeButton.GetGlobalRect().GetCenter());
            await Wait(1.5);
            GD.Print($"[auto] shiptrade52: Esc closes only the window {closed}, open again {window.IsOpen} at settlement {window.Site} ok={closed && window.IsOpen && window.Site == state.Id}");
            window.CountOf(offer).SetValue(2);
            await Frames(2);
            window.Repeat.ButtonPressed = true;
            int give0 = _session.Village.Count(team, o.Give), get0 = _session.Village.Count(team, o.Get), stock0 = state.Stock[offer];
            Click(window.GoButton(offer).GetGlobalRect().GetCenter());
            bool loading = await WaitFor(() => ship.Trip?.Stage == TripStage.Loading, 20);
            int aboard = ShipTradeRules.Cargo(ship), taken = give0 - _session.Village.Count(team, o.Give);
            bool sails = await WaitFor(() => ship.Trip?.Stage == TripStage.Out && ship.Order == BoatOrder.Sail, 40);
            await Wait(1);
            string line = panel.TripText;
            GD.Print($"[auto] shiptrade52: trip started {loading}, aboard {aboard}, taken from the store {taken}, sails {sails}, panel '{line}' ok={loading && !window.IsOpen && aboard == 2 * o.GiveCount && taken == aboard && sails && line.Length > 0}");
            foreach (string lang in new[] { "de", "en" })
            {
                LangService.Switch(lang);
                foreach (var l in new[] { Layouts38[0], Layouts38[1], Layouts38[2] })
                {
                    await SetLayout38(l);
                    await Wait(0.4);
                    var r = panel.PanelRect;
                    GD.Print(Invariant($"[auto] shiptrade52: panel {lang} {l.Name} {r.Size.X:0}x{r.Size.Y:0} ok={panel.GetViewportRect().Encloses(r)}"));
                    await Shot(dir, $"shiptrade52_leiste_{lang}_{l.Name}");
                }
            }
            LangService.Switch(language);
            (GetWindow().Size, GameSettings.Current.UiScale) = (size0, scale0);
            UiScale.Refresh();
            var map = MapWindow.Find(_hud);
            if (map != null && ship.Trip != null)
            {
                PressKey(Key.M);
                await Frames(3);
                map.View.ZoomTo(3f);
                map.View.CenterOn((ship.Trip.HomeX + ship.Trip.DockX) / 2, (ship.Trip.HomeZ + ship.Trip.DockZ) / 2);
                await WaitUntil(() => map.Terrain != null && !map.Terrain.Busy, 20);
                await Shot(dir, "shiptrade52_karte");
                PressKey(Key.M);
                await Frames(3);
            }

            // 3) There: the settlement's stock goes down as with the hero's trade; back: the goods are in the store, the route goes on.
            _authority.HurryTrip(ship.Id);
            bool there = await WaitFor(() => ship.Trip?.Stage == TripStage.Trading, 10);
            _authority.HurryTrip(ship.Id);
            bool traded = await WaitFor(() => ship.Trip?.Back == true, 10);
            int stock = stock0 - state.Stock[offer], bought = ShipTradeRules.Cargo(ship);
            _session.Village.Take(team, o.Give, 99999); // the next trip has to wait
            await Wait(0.3);
            _authority.HurryTrip(ship.Id);
            bool waits = await WaitFor(() => ship.Trip is { Runs: 1, Wait.Length: > 0 }, 15);
            await Wait(0.8);
            int got = _session.Village.Count(team, o.Get) - get0;
            await Shot(dir, "shiptrade52_wartet");
            GD.Print($"[auto] shiptrade52: there {there}, traded {traded} (stock -{stock}), bought {bought}, in the store {got}, waits {waits} '{panel.TripText}' ok={there && traded && stock == 2 && bought > 0 && got == bought && waits && panel.TripText.StartsWith(ship.Trip?.Wait ?? "-")}");

            // 4) An order of the player's own ends the trip, the goods stay aboard until "Ausladen".
            _authority.VillageDeposit(team, o.Give, o.GiveCount * 2);
            bool again = await WaitFor(() => ship.Trip?.Stage == TripStage.Out, 60);
            await Wait(0.3);
            _session.Actions.Send(new Net.BoatCommand("stop", ship.Id));
            bool ended = await WaitFor(() => ship.Trip == null, 5);
            await Wait(0.6);
            int kept = ShipTradeRules.Cargo(ship), before = _session.Village.Count(team, o.Give);
            string left = panel.TripText;
            await Shot(dir, "shiptrade52_an_bord");
            Click(panel.UnloadButton.GetGlobalRect().GetCenter());
            await Wait(0.5);
            _authority.HurryTrip(ship.Id);
            bool empty = await WaitFor(() => ship.Trip == null && ship.Hold == null, 15);
            int home = _session.Village.Count(team, o.Give) - before;
            GD.Print($"[auto] shiptrade52: second trip {again}, own order ends it {ended}, aboard {kept} ('{left}'), unloaded {empty}, back in the store {home} ok={again && ended && kept == 2 * o.GiveCount && empty && home == kept}");
        }
        finally
        {
            LangService.Switch(language);
            (GetWindow().Size, GameSettings.Current.UiScale) = (size0, scale0);
            UiScale.Refresh();
            window.Close();
            units.SelectShips(Array.Empty<long>());
            if (ship != null) _authority.RemoveBoat(ship.Id);
            if (yard != null) _session.Buildings.Remove(yard.Id);
            foreach (var s in states) s.Contacted = contacted[s.Id];
            tech.Age = age;
            _world.TeleportPlayer(homeX, homeZ);
        }
        await Wait(0.3);
    }
}
