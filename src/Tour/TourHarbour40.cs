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
using static System.FormattableString;

namespace Gnomeworks;

// 0.40 (agent W): tour step "harbour40": the harbour with the build menu (it turns to the water by itself), its window, a
// ship built by two workers, a pier, boarding with real clicks, the helm with W, the ship panel, landing along the coast.
public partial class Main
{
    Vector2 ShipScreen(long id)
    {
        if (_world.Boats?.Get(id) is not { } s) return new Vector2(-1, -1);
        return _world.Rig.Camera.UnprojectPosition(s.Node.GlobalPosition + new Vector3(0, 0.5f, 0));
    }

    /// <summary>A line for a pier next to a harbour: from dry ground over the water in the harbour's direction, or null.</summary>
    (int X0, int Z0, int X1, int Z1)? PierLine(ShoreSpot spot, int rotation, int length)
    {
        var gen = _world.Generator;
        var (fx, fz) = LevelRules.Front(rotation);
        int dx = (int)Math.Round((double)fx), dz = (int)Math.Round((double)fz);
        for (int off = 6; off <= 40; off++)
            foreach (int side in new[] { 1, -1 })
            {
                int x = (int)Math.Floor(spot.ShoreX) - dz * off * side, z = (int)Math.Floor(spot.ShoreZ) + dx * off * side;
                for (int t = -16; t < 16; t++)
                {
                    float At(int k, double across) => gen.Height(x + dx * k + 0.5 - dz * across, z + dz * k + 0.5 + dx * across);
                    if (!(At(t, 0) is > 0.05f and < 1.2f && At(t + 1, 0) <= 0.05f)) continue;
                    for (int n = length; n <= 60; n++) // as far out as it takes for a ship to lie beside the end
                        if (At(n + t, 0) < -0.85f && At(n + t, 3) < -0.85f && At(n + t, -3) < -0.85f) return (x + dx * t, z + dz * t, x + dx * (t + n), z + dz * (t + n));
                    break;
                }
            }
        return null;
    }

    async Task TourHarbour40(string dir)
    {
        var p = _world?.Player;
        if (p == null || _authority == null || _session?.Village == null)
        {
            GD.Print("[auto] harbour40: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var rig = _world.Rig;
        var menu = _hud.Build;
        var units = _world.Units;
        var made = new List<long>();
        var people = new List<long>();
        var boats = new List<long>();
        double homeX = p.WorldX, homeZ = p.WorldZ;
        var tech = _authority.Tech.Team(team);
        string age = tech.Age;
        Building At(string def, int x, int z) => _session.Buildings.All.FirstOrDefault(b => b.Def == def && b.X == x && b.Z == z);
        try
        {
            menu.Close();
            rig.SetFreeMode(false);
            _authority.ClearEnemies();
            if (TechRules.AgeIndex(tech) < TechDatabase.AgeIndex("age.craft")) tech.Age = "age.craft"; // 0.49: harbour and pier
            foreach (var item in new[] { "item.wood", "item.planks", "item.stone", "item.wool", "item.cloth", "item.iron_ingot" }) _authority.VillageDeposit(team, item, 190);
            _authority.VillageDeposit(team, VillageRules.Food, 60);
            var def = BuildingDatabase.Get(HarbourRules.Harbour);
            if (ShoreCell(def, ShoreNeeds.Harbour, p.WorldX, p.WorldZ) is not { } shore)
            {
                GD.Print("[auto] harbour40: no shore ok=False");
                return;
            }
            var (fx, fz) = LevelRules.Front(shore.Rotation);
            var f = Footprint.Of(def, shore.X, shore.Z, shore.Rotation);
            double depth = 3;
            _world.TeleportPlayer(f.CenterX - fx * (depth + 2), f.CenterZ - fz * (depth + 2));
            rig.RotateTo(Mathf.Atan2(-fx, -fz) + 0.5f);
            rig.ZoomTo(34f, 42f);
            rig.SnapToTarget();
            await Wait(1.5);

            // 1) The build menu: tab "Wasser"; the preview looks inland first and turns to the water by itself.
            menu.Open();
            string tab = BuildMenu.CategoryOf(def);
            menu.ShowCategory(tab);
            await Wait(0.2);
            var cards = menu.VisibleCards.ToList();
            menu.Select(def.Id);
            int inland = (shore.Rotation + 2) % 4;
            menu.SetRotation(inland); // not Rotate(): with the pointer at the shore the preview turns back at once
            menu.PointerOverride = CellScreen(def, shore.X, shore.Z, shore.Rotation);
            await Wait(0.3);
            await Frames(2);
            // On a slanting coast two sides may look at the water: it takes the one nearest to it.
            string problem = menu.Problem;
            bool turned = menu.BuildRotation != inland && problem == null && menu.Cell is { } spot
                && WaterRules.ShoreProblem(Footprint.Of(def, spot.X, spot.Z, menu.BuildRotation), menu.BuildRotation, _authority.Water, ShoreNeeds.Harbour, out _, out _) == null
                && WaterRules.ShoreProblem(f, inland, _authority.Water, ShoreNeeds.Harbour, out _, out _) == WaterRules.TextTurn;
            await Shot(dir, "harbour40_vorschau");
            menu.PointerOverride = null;
            menu.SetRotation(shore.Rotation);
            string refused = menu.PlaceAt(shore.X, shore.Z);
            await Wait(0.2);
            menu.Close();
            var yard = At(def.Id, shore.X, shore.Z);
            GD.Print($"[auto] harbour40: tab '{tab}' with {cards.Count} cards, preview turned to the water {turned} (problem '{problem}'), placed {refused ?? "yes"} ok={tab == "Wasser" && cards.Contains(def.Id) && cards.Contains(PierRules.Pier) && turned && yard != null}");
            if (yard == null) return;
            made.Add(yard.Id);
            await Wait(0.6);
            await Shot(dir, "harbour40_baustelle");
            _authority.AddBuildWork(yard.Id, 1e6);

            // 2) The window: a small ship ordered by the button, two workers build it, it lies in the water in front.
            for (int i = 0; i < 2; i++)
                people.Add(_authority.SpawnWorker(team, f.CenterX - fx * (depth + 1.5) + fz * i, f.CenterZ - fz * (depth + 1.5) + fx * i));
            _session.Actions.Send(new UnitOrderCommand(people.ToList(), UnitOrder.Build, f.CenterX, f.CenterZ, null, yard.Id));
            _hud.Storage.Open(yard.Id);
            await Wait(0.5);
            var section = HarbourSection.Last;
            section?.BuildButton(BoatRules.Small)?.EmitSignal(BaseButton.SignalName.Pressed);
            bool queued = await WaitFor(() => _session.Buildings.Get(yard.Id)?.Ships?.Queue.Count == 1, 3);
            bool working = await WaitFor(() => _session.Buildings.Get(yard.Id)?.Ships?.Work > 1, 40);
            await Wait(0.5);
            string state = section?.StateText ?? "";
            await Shot(dir, "harbour40_fenster");
            _hud.Storage.Close();
            if (_session.Buildings.Get(yard.Id)?.Ships is { } s0) s0.Work = BoatRules.Get(BoatRules.Small).BuildSeconds - 2;
            bool launched = await WaitFor(() => _authority.Boats.Count > 0, 25);
            var ship = _authority.Boats.All.FirstOrDefault(b => b.Team == team && b.Spec.Orderable);
            if (ship != null) boats.Add(ship.Id);
            GD.Print($"[auto] harbour40: ordered {queued}, workers build {working} ('{state}'), launched {launched} ok={queued && working && state.Contains("Segelboot") && ship != null}");
            if (ship == null) return;

            // 3) A pier beside it: the hero walks out to its end.
            var pier = BuildingDatabase.Get(PierRules.Pier);
            if (PierLine(shore.Spot, shore.Rotation, 10) is not { } line)
            {
                GD.Print(Invariant($"[auto] harbour40: no place for a pier (launch {Dist(shore.Spot.ShoreX, shore.Spot.ShoreZ, shore.Spot.LaunchX, shore.Spot.LaunchZ):0} m off the shore) ok=False"));
                return;
            }
            _authority.VillageDeposit(team, "item.wood", 290);
            _world.TeleportPlayer(line.X0 - fx * 1.5 + 0.5, line.Z0 - fz * 1.5 + 0.5);
            await Wait(0.3);
            _session.Actions.Send(new PlaceWallCommand(PierRules.Pier, line.X0, line.Z0, line.X1, line.Z1, 2));
            await Wait(0.4);
            var cells = _session.Buildings.All.Where(b => b.Def == PierRules.Pier).ToList();
            made.AddRange(cells.Select(b => b.Id));
            foreach (var b in cells) if (b.Construction != null) _authority.AddBuildWork(b.Id, 1e6);
            await Wait(0.8);
            double ex = line.X1 + 0.5, ez = line.Z1 + 0.5;
            p.WalkTo(ex, ez);
            bool out1 = await WaitFor(() => Dist(p.WorldX, p.WorldZ, ex, ez) < 1.2, 40);
            bool dry = !p.Swimming && p.Elevation > 0.25f;
            rig.ZoomTo(26f, 38f);
            await Wait(0.8);
            await Shot(dir, "harbour40_steg");
            GD.Print($"[auto] harbour40: pier of {cells.Count} cells, hero at its end {out1}, dry {dry} (height {p.Elevation:0.00}) ok={cells.Count >= 16 && out1 && dry}");

            // 4) The ship is clicked, sent to the pier with a right click and boarded by the hero with another one.
            p.ClearTarget();
            var map = _authority.Water;
            (double X, double Z) berth = WaterRules.NearestOpen(map, ex + fx * 3, ez + fz * 3, 0.8f, 20) is { } near ? (WaterMap.At(near.X), WaterMap.At(near.Z)) : (ex, ez);
            _authority.SailTo(ship.Id, berth.X, berth.Z);
            await WaitFor(() => ship.Order == BoatOrder.Idle, 40);
            await Wait(0.5);
            ClickMod(ShipScreen(ship.Id), MouseButton.Left);
            await Wait(0.4);
            bool selected = units.SelectedShips.Contains(ship.Id) && units.ShipPanel.IsShown;
            string title = units.ShipPanel.TitleText, orderText = units.ShipPanel.LineText;
            double gx = ship.X + fx * 12, gz = ship.Z + fz * 12;
            ClickMod(GroundScreen(gx, gz), MouseButton.Right);
            bool sails = await WaitFor(() => ship.Order == BoatOrder.Sail, 3);
            await Wait(0.5);
            await Shot(dir, "harbour40_auswahl");
            _authority.SailTo(ship.Id, berth.X, berth.Z);
            await WaitFor(() => ship.Order == BoatOrder.Idle, 40);
            await Wait(0.5);
            units.SelectShips(Array.Empty<long>());
            ClickMod(ShipScreen(ship.Id), MouseButton.Right);
            bool aboard = await WaitFor(() => p.Ship != null, 12);
            await Wait(0.6);
            GD.Print($"[auto] harbour40: ship selected {selected} ('{title}', '{orderText}'), sails by right click {sails}, hero aboard {aboard} ok={selected && title == "Segelboot" && sails && aboard}");
            if (!aboard) return;

            // 5) The two workers board with the hero's ship, the panel lists three people; then W steers and the camera follows.
            units.Select(people);
            await Wait(0.2);
            ClickMod(ShipScreen(ship.Id), MouseButton.Right);
            bool crew = await WaitFor(() => ship.Crew?.Count == 2, 60);
            units.SelectShips(Array.Empty<long>());
            await Wait(0.5);
            int names = units.ShipPanel.PeopleButtons.Count;
            string seats = units.ShipPanel.SeatsText;
            await Shot(dir, "harbour40_bord");
            await ShipPanelSizes40(dir, units);
            rig.RotateTo(Mathf.Atan2(-fx, -fz));
            rig.SnapToTarget();
            await Wait(0.3);
            double bx = ship.X, bz = ship.Z;
            Input.ActionPress("move_forward");
            await Wait(4);
            bool held = ship.Order == BoatOrder.Steer;
            await Shot(dir, "harbour40_steuern");
            Input.ActionRelease("move_forward");
            double ahead = (ship.X - bx) * fx + (ship.Z - bz) * fz;
            bool follows = Dist(p.WorldX, p.WorldZ, ship.X, ship.Z) < 1.5;
            bool rests = await WaitFor(() => ship.Order == BoatOrder.Idle && ship.Speed < 0.1f, 12);
            GD.Print(Invariant($"[auto] harbour40: crew aboard {crew}, panel '{seats}' with {names} names, W sailed {ahead:0.0} m ahead {held}, camera and hero follow {follows}, rests {rests} ok={crew && names == 3 && held && ahead > 5 && follows && rests}"));

            // 6) Right click from aboard, "Alle aussteigen" out at sea is refused, at the coast everybody is on land.
            string refusal = null;
            void OnRefused(int _, string why) => refusal = why;
            _authority.ShipRefused += OnRefused;
            units.ShipPanel.OffButton.EmitSignal(BaseButton.SignalName.Pressed);
            await Wait(0.5);
            bool far = _authority.LandingOf(ship) == null;
            bool stays = far ? p.Ship != null && refusal != null : true;
            if (far)
            {
                double tx = shore.Spot.ShoreX, tz = shore.Spot.ShoreZ;
                _session.Actions.Send(new BoatCommand("sail", ship.Id, tx, tz));
                await Wait(0.3);
                await WaitFor(() => ship.Order == BoatOrder.Idle, 60);
            }
            if (p.Ship != null) units.ShipPanel.OffButton.EmitSignal(BaseButton.SignalName.Pressed);
            bool off = await WaitFor(() => p.Ship == null && ship.Aboard == 0, 6);
            _authority.ShipRefused -= OnRefused;
            await Wait(0.6);
            float heroH = TileBuilder.SurfaceHeight(_world.Generator, p.WorldX, p.WorldZ);
            bool land = heroH > ShoreRules.Wade - 0.1f && people.All(id => _session.Units.Get(id) is { } u && TileBuilder.SurfaceHeight(_world.Generator, u.X, u.Z) > ShoreRules.Wade - 0.1f);
            await Shot(dir, "harbour40_an_land");
            GD.Print(Invariant($"[auto] harbour40: at sea refused {stays} ('{refusal}', far {far}), everybody off {off}, on land {land} (hero {heroH:0.00}) ok={stays && off && land}"));

            // 7) Map and minimap know the ship.
            var mini = Minimap.Find(_hud);
            await Wait(0.6);
            GD.Print($"[auto] harbour40: minimap shown {mini != null && MinimapVisible(mini)}, ships {mini?.DrawnShips} ok={mini != null && MinimapVisible(mini) && mini.DrawnShips >= 1}");
        }
        finally
        {
            Input.ActionRelease("move_forward");
            menu.PointerOverride = null;
            menu.Close();
            _hud.Storage.Close();
            units.SelectShips(Array.Empty<long>());
            foreach (long id in boats) _authority.RemoveBoat(id);
            foreach (long id in made) _session.Buildings.Remove(id);
            foreach (long id in people) _authority.RemoveUnit(id);
            tech.Age = age;
            _world.TeleportPlayer(homeX, homeZ);
        }
        await Wait(0.3);
        GD.Print($"[auto] harbour40: clean ok={p.Ship == null && !units.ShipPanel.IsShown && boats.All(id => _world.Boats.Get(id) == null)}");
    }

    /// <summary>The fullest panel (a large ship with twelve people) stays inside the window at 1280×720 and other UI scales; a ship's tooltip.</summary>
    async Task ShipPanelSizes40(string dir, UnitView units)
    {
        var window = GetWindow();
        var size0 = window.Size;
        var full = new Boat { Id = 999999, Kind = BoatRules.Large, Team = VillageRules.DefaultTeam, Crew = new List<Unit>(), Damage = 190f };
        for (int i = 0; i < 12; i++) full.Crew.Add(new Unit { Id = 1200 + i, Kind = i < 8 ? "" : MilitaryRules.Archer });
        var notes = new List<string>();
        bool ok = true;
        units.SetProcess(false);
        try
        {
            foreach (var (w, h, scale) in new[] { (1280, 720, 1f), (1280, 720, 1.5f), (1600, 900, 0.8f), (1600, 900, 1.25f) })
            {
                window.Size = new Vector2I(w, h);
                UiScale.TestFactor = scale;
                UiScale.Refresh();
                await Frames(3);
                units.ShipPanel.ShowShips(new List<Boat> { full }, null, 0, VillageRules.DefaultTeam);
                await Frames(3);
                var r = units.ShipPanel.PanelRect;
                var view = units.ShipPanel.GetViewportRect();
                bool inside = view.Encloses(r) && r.End.Y < view.Size.Y - 55 && units.ShipPanel.PeopleButtons.Count == 12
                    && Minimap.Find(_hud) is { } map && !r.Intersects(map.GetGlobalRect()); // 0.54: not under the minimap
                ok &= inside;
                notes.Add(Invariant($"{w}x{h} at {scale}: {r.Size.X:0}x{r.Size.Y:0} {(inside ? "inside" : "OUTSIDE")}"));
                await Shot(dir, Invariant($"harbour40_panel_{w}_{scale * 100:0}"));
            }
        }
        finally
        {
            UiScale.TestFactor = null;
            UiScale.Refresh();
            window.Size = size0;
            units.SetProcess(true);
        }
        await Wait(0.5);
        GD.Print($"[auto] harbour40: full ship panel {string.Join(", ", notes)} ok={ok}");
        var p = _world.Player;
        p.AimOverride = ShipScreen(p.Ship?.Id ?? 0);
        await Wait(0.3);
        string title = p.HoverTitle, detail = p.HoverDetail;
        bool water = p.HoverWater;
        p.AimOverride = null;
        GD.Print($"[auto] harbour40: tooltip '{title}' / '{detail}' ok={title.Contains("3 von 4") && detail.Contains("auswählen") && !water}");
    }

    static bool MinimapVisible(Minimap m) => m.IsVisibleInTree();
}
