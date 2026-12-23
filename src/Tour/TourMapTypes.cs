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

// Map types: tour step "maptypes" and the multiplayer check of the same name (tools/mp_test.ps1).
public partial class Main
{
    /// <summary>Checksum over the generated ground of the whole world and around its start ("big_islands 10000x10000 ground=…").</summary>
    static string MapGroundText(WorldGenerator gen)
    {
        var (sx, sz) = gen.FindSpawn();
        ulong hash = 14695981039346656037UL;
        void Add(float h) => hash = unchecked((hash ^ (ulong)BitConverter.SingleToInt32Bits(h)) * 1099511628211UL);
        for (int j = 0; j < 40; j++)
            for (int i = 0; i < 40; i++)
            {
                Add(gen.Height(gen.MinX + (i + 0.5) * gen.Width / 40, gen.MinZ + (j + 0.5) * gen.Depth / 40));
                Add(gen.Height(sx + (i - 20) * 4, sz + (j - 20) * 4));
            }
        return Invariant($"{MapTypes.Key(gen.Map)} {gen.Width}x{gen.Depth} spawn=({sx:0.0},{sz:0.0}) ground={hash:x16}");
    }

    /// <summary>Multiplayer (group "maptypes"): every role logs the ground its own generator makes and how it stands on it.</summary>
    void MpWatchMapTypes()
    {
        if (!MpRuns("maptypes") || _world?.Generator is not { } gen || _world.Player is not { } p) return;
        GD.Print($"[mp] maptypes: {MapGroundText(gen)}");
        GD.Print(Invariant($"[mp] maptypes-stand: feet={p.Elevation:0.00} ground={gen.Height(p.WorldX, p.WorldZ):0.00} ok={!p.Swimming && gen.Height(p.WorldX, p.WorldZ) > 0.3f}"));
    }

    /// <summary>
    /// Tour step "maptypes": the new-world dialog at several window sizes and UI scales (every type, description, option
    /// "Landbrücken", live preview drawn in the background, minimum size), worlds of several types (start, terrain, minimap, map window, a small
    /// and the largest size), the bridges option in a saved world, a warband from another island, the world list, saving and loading. Ends in the tour world.
    /// </summary>
    async Task TourMapTypes(string dir)
    {
        string folder = _save?.FolderPath;
        var created = new List<SaveInfo>();
        var size0 = GetWindow().Size;
        int scale0 = GameSettings.Current.UiScale;
        string stamp = DateTime.Now.ToString("HHmmss");
        try
        {
            bool own = _world.Generator.Map == MapType.Continent && MapTypes.Parse(_save.Config.MapType) == MapType.Continent;
            GD.Print($"[auto] maptypes: the tour world is a continent ok={own}");
            await MapViews(dir, "continent", 64f); // to compare
            SaveNow(quiet: true);
            await WaitSaved();
            EnterMenu();
            await Wait(0.5);

            // 1) The dialog: a click opens it, every type has its text and picture.
            _menu.Visible = false;
            _newWorld.Open("Kartentest");
            var box = _newWorld.MapBox;
            var texts = new HashSet<string>();
            var pictures = new HashSet<ulong>();
            bool first = box.Selected == MapType.Continent;
            foreach (var t in MapTypes.All)
            {
                _newWorld.Fill("Kartentest", "4242", 1, map: t);
                int frames = 0;
                bool drawn = await WaitFor(() =>
                {
                    frames++;
                    return box.PictureReady;
                }, 30);
                await Frames(2);
                texts.Add(box.Description);
                pictures.Add(PictureHash(box.Picture));
                await Shot(dir, $"maptypes_dialog_{MapTypes.Key(t)}");
                GD.Print($"[auto] maptypes: preview {MapTypes.Label(t)} [{box.ShownText}] after {frames} frames ok={drawn && box.ShownText.StartsWith(MapTypes.Key(t) + " 4242 ")}");
            }
            GD.Print($"[auto] maptypes: dialog starts with Kontinent {first}, {texts.Count} texts, {pictures.Count} pictures ok={first && texts.Count == MapTypes.All.Length && pictures.Count == MapTypes.All.Length}");

            // The option "Landbrücken": offered only for the types with several continents, it changes the picture.
            var check = (CheckBox)box.FindChild("LandBridges", true, false);
            _newWorld.Fill("Kartentest", "4242", 1, map: MapType.Rivers);
            await Frames(2);
            bool hidden = check.Modulate.A < 0.01f;
            _newWorld.Fill("Kartentest", "4242", 1, map: MapType.TwoContinents);
            await WaitFor(() => box.PictureReady, 30);
            ulong with = PictureHash(box.Picture);
            Click(check.GetGlobalRect().GetCenter());
            await Frames(2);
            bool off = !box.LandBridges && await WaitFor(() => box.PictureReady, 30) && PictureHash(box.Picture) != with;
            await Shot(dir, "maptypes_dialog_ohne_landbruecken");
            GD.Print($"[auto] maptypes: land bridges hidden for other types {hidden}, a click takes them off the picture {off} [{box.ShownText}] ok={hidden && off}");

            // Typing goes on while pictures are drawn: only the last state is shown.
            for (int i = 0; i < 20; i++)
            {
                _newWorld.Fill("Kartentest", (i * 7).ToString(), 1, map: MapTypes.All[i % 3]);
                await Frames(3);
            }
            bool last = await WaitFor(() => box.PictureReady, 30) && box.ShownText.StartsWith("inland_sea 133 ");
            GD.Print($"[auto] maptypes: after quick changes the picture is the last one [{box.ShownText}] ok={last}");

            // Real clicks on the choice; the preview does not change the dialog's size.
            bool fitAll = true;
            string fitText = "";
            foreach (var (l, advanced) in Layouts38.SelectMany(l => new[] { (l, false), (l, true) })) // 0.49: short form and "Erweitert"
            {
                _newWorld.Advanced = advanced;
                string part = advanced ? "_erweitert" : "";
                await SetLayout38(l);
                await WaitUntil(() => box.PictureReady, 30);
                var view = GetViewport().GetVisibleRect();
                var button = _newWorld.FindChildren("*", "Button", true, false).OfType<Button>().First(b => b.Text == "Welt erstellen").GetGlobalRect();
                var choice = ((Control)box.FindChild("MapType", true, false)).GetGlobalRect();
                bool fits = UiScale.Fits(button, view) && UiScale.Fits(choice, view) && UiScale.Fits(box.GetGlobalRect(), view) && UiScale.Fits(_newWorld.PanelRect, view);
                await Shot(dir, "maptypes_dialog_" + l.Name + part);
                // 0.45: every row on the left can be reached: the last one is in view at the end of the area; map column and buttons stay.
                var area = _newWorld.Settings;
                bool scrolls = area.Scrolls, above = box.GetGlobalRect().End.Y <= button.Position.Y + 0.5f;
                area.ScrollVertical = 100000;
                await Frames(2);
                bool reached = area.AtEnd && area.GetGlobalRect().Grow(0.5f).Encloses(_newWorld.LastRow.GetGlobalRect()) && UiScale.Fits(area.GetGlobalRect(), view);
                if (scrolls) await Shot(dir, "maptypes_dialog_unten_" + l.Name + part);
                area.ScrollVertical = 0;
                fits &= above && reached;
                fitAll &= fits;
                fitText += Invariant($" {l.Name}{part}: panel {_newWorld.PanelRect.Position.Y:0}-{_newWorld.PanelRect.End.Y:0} of {view.Size.Y:0}, map above the buttons {above}, scrolls {scrolls}, last row reached {reached} {fits};");
            }
            GameSettings.Current.UiScale = scale0;
            GetWindow().Size = size0;
            UiScale.Refresh();
            await Wait(0.4);
            GD.Print($"[auto] maptypes: dialog fits{fitText} ok={fitAll}");

            // Too small for the type: refused with a text, the dialog stays.
            _newWorld.Fill("Kartentest", "4242", 1, map: MapType.SmallIslands);
            _newWorld.SetSize(3000, 8000);
            _newWorld.Submit();
            await Frames(2);
            bool refused = _newWorld.Visible && _state == State.Menu && _newWorld.ErrorText.Contains("Kleine Inseln");
            await Shot(dir, "maptypes_zu_klein");
            GD.Print($"[auto] maptypes: too small: '{_newWorld.ErrorText}' ok={refused}");

            // 2) The dialog creates the world it showed.
            _newWorld.Fill("Mittelmeer " + stamp, "4242", 1, map: MapType.InlandSea);
            string shown = null;
            if (await WaitFor(() => box.PictureReady, 30)) shown = box.ShownText;
            _newWorld.Submit();
            await EnterMapWorld(dir, MapType.InlandSea, created, $"{shown}");
            await MapViews(dir, "inland_sea", 24f);

            // 3) A small island world: enemies from over the sea land on the own island; saving and loading keep the type.
            EnterMenu();
            await Wait(0.3);
            CreateWorld(new NewWorldRequest("Inselwelt " + stamp, "7", 4096, 4096, MapType: "small_islands"));
            await EnterMapWorld(dir, MapType.SmallIslands, created, "small_islands 7 4096x4096");
            await MapViews(dir, "small_islands_4096", 8f);
            await RaidOverSea();
            await LongVoyage(dir);
            string ground = MapGroundText(_world.Generator);
            string island = _save.FolderPath;
            SaveNow(quiet: true);
            await WaitSaved();
            EnterMenu();
            await Wait(0.3);
            _menu.ShowSinglePlayer();
            await Wait(0.3);
            int row = Enumerable.Range(0, _loadWorld.RowCount).FirstOrDefault(i => _loadWorld.RowTitle(i) == "Inselwelt " + stamp);
            _loadWorld.SelectIndex(row);
            bool thumb = await WaitFor(() => _loadWorld.ThumbnailReady, 20);
            await Wait(0.2);
            await Shot(dir, "maptypes_weltenliste");
            bool listed = _loadWorld.SelectedSave?.FolderPath == island && _loadWorld.DetailText.Contains("Kleine Inseln |");
            LoadWorld(SaveSystem.ListWorlds().First(s => s.FolderPath == island));
            await WaitUntil(() => _state == State.Playing, 90);
            bool same = _state == State.Playing && MapGroundText(_world.Generator) == ground;
            GD.Print($"[auto] maptypes: world list shows the type {listed}, picture {thumb}; loaded again with the same ground {same} ({ground}) ok={listed && thumb && same}");

            // 4) Rivers, mountain valleys, and two continents without land bridges (kept in the save).
            foreach (var (t, seed) in new[] { (MapType.Rivers, "7"), (MapType.MountainValleys, "99"), (MapType.BigIslands, "5"), (MapType.FourContinents, "4242"), (MapType.TwoContinents, "4242") })
            {
                EnterMenu();
                await Wait(0.3);
                CreateWorld(new NewWorldRequest(MapTypes.Label(t) + " " + stamp, seed, 10000, 10000, MapType: MapTypes.Key(t), LandBridges: t != MapType.TwoContinents));
                await EnterMapWorld(dir, t, created, $"{MapTypes.Key(t)} {seed} 10000x10000");
                await MapViews(dir, MapTypes.Key(t), 24f);
            }
            string apart = _save.FolderPath, apartGround = MapGroundText(_world.Generator);
            SaveNow(quiet: true);
            await WaitSaved();
            EnterMenu();
            await Wait(0.3);
            LoadWorld(SaveSystem.ListWorlds().First(s => s.FolderPath == apart));
            await WaitUntil(() => _state == State.Playing, 90);
            bool kept = _state == State.Playing && !_save.Config.LandBridges && !_world.Generator.LandBridges && MapGroundText(_world.Generator) == apartGround;
            GD.Print($"[auto] maptypes: two continents without land bridges loaded again the same {kept} ok={kept}");

            // 5) The largest size.
            EnterMenu();
            await Wait(0.3);
            CreateWorld(new NewWorldRequest("Riesig " + stamp, "99", 100000, 100000, MapType: "small_islands"));
            await EnterMapWorld(dir, MapType.SmallIslands, created, "small_islands 99 100000x100000");
            await MapViews(dir, "small_islands_100km", 64f);
        }
        catch (Exception e)
        {
            GD.Print($"[auto] maptypes: failed {e} ok=False");
        }
        finally
        {
            GameSettings.Current.UiScale = scale0;
            GetWindow().Size = size0;
            UiScale.Refresh();
            EnterMenu();
            await WaitSaved();
            foreach (var s in created)
                if (s.FolderPath != folder) SaveSystem.DeleteWorld(s);
            LoadWorld(SaveSystem.ListWorlds().First(s => s.FolderPath == folder));
            await WaitUntil(() => _state == State.Playing, 90);
            await Wait(0.5);
            GD.Print($"[auto] maptypes: back in the tour world ok={_state == State.Playing && _save?.FolderPath == folder && _world.Generator.Map == MapType.Continent}");
        }
    }

    static ulong PictureHash(Image image)
    {
        ulong hash = 14695981039346656037UL;
        if (image != null)
            foreach (byte b in image.GetData())
                hash = unchecked((hash ^ b) * 1099511628211UL);
        return hash;
    }

    /// <summary>Waits until the new world plays and checks its type and start.</summary>
    async Task EnterMapWorld(string dir, MapType type, List<SaveInfo> created, string expect)
    {
        await WaitUntil(() => _state == State.Playing, 120);
        if (_save != null) created.Add(_save);
        await WaitUntil(() => _world.Terrain.IsSettled, 40);
        await Wait(1);
        var p = _world.Player;
        var gen = _world.Generator;
        string text = $"{MapTypes.Key(gen.Map)} {_save?.Config.Seed} {gen.Width}x{gen.Depth}";
        var look = gen.Look(p.WorldX, p.WorldZ);
        bool tc = _session.Buildings.All.Any(b => b.Def == VillageRules.TownCenter);
        bool ok = _state == State.Playing && gen.Map == type && _save?.Config.MapType == MapTypes.Key(type) && text == expect && !p.Swimming && p.GroundAt(p.WorldX, p.WorldZ) > 1f
                  && tc && look.Flat >= 0.4 && look.Trees >= 60 && look.Shore < 500;
        GD.Print(Invariant($"[auto] maptypes: playing [{text}] wanted [{expect}], town centre {tc}, flat {look.Flat:P0}, shore {look.Shore:0} m, cliff {look.Cliff:0} m, trees {look.Trees:0}, {gen.Factions.Sites.Count} settlements, {gen.Caves.Open.Count()} caves ok={ok}"));
        string name = $"maptypes_{MapTypes.Key(type)}_{gen.Width / 1000}km";
        _world.Rig.ZoomTo(45f, 45f);
        _world.Rig.SnapToTarget();
        await Wait(0.8);
        await Shot(dir, name + "_start");
        _world.Rig.ZoomTo(250f, 35f);
        await Wait(1.5);
        await WaitUntil(() => _world.Terrain.IsSettled, 20);
        await Shot(dir, name + "_weit");
        _world.Rig.ZoomTo(30f, 50f);
    }

    /// <summary>The map window near the hero and far out, the minimap beside it (pictures to look at).</summary>
    async Task MapViews(string dir, string name, float mpp)
    {
        var map = MapWindow.Find(_hud);
        map.Open();
        await Frames(3);
        map.View.ZoomTo(mpp);
        map.View.CenterOn(_world.Player.WorldX, _world.Player.WorldZ);
        await Wait(0.3);
        // A far view of a huge world fills for a while (coarse chunks stand in): the middle is enough for the picture.
        bool filled = await WaitFor(() => !map.Terrain.Busy || map.Terrain.ReadyCount >= 24, 90) && map.Terrain.ReadyCount >= 4;
        await Frames(2);
        await Shot(dir, "maptypes_karte_" + name);
        int ready = map.Terrain.ReadyCount;
        bool inside = UiScale.Fits(((Control)map.FindChild("ToHero", true, false)).GetGlobalRect(), GetViewport().GetVisibleRect()); // the header with all layer buttons
        map.View.ZoomTo(3f);
        map.Close();
        await Wait(0.5);
        await Shot(dir, "maptypes_minikarte_" + name);
        GD.Print($"[auto] maptypes: map window {name}: {ready} chunks at {mpp} m/px, {map.Terrain.AverageMs:0} ms each in the background, buttons inside the window {inside} ok={filled && inside}");
    }

    /// <summary>
    /// A merchant ship with the hero and two workers crosses the sea to other land (600 m and more); half way the world is
    /// saved and loaded with everybody aboard, on the other side they get off.
    /// </summary>
    async Task LongVoyage(string dir)
    {
        var gen = _world.Generator;
        var p = _world.Player;
        if (ShoreCell(BuildingDatabase.Get(HarbourRules.Harbour), ShoreNeeds.Harbour, p.WorldX, p.WorldZ) is not { } shore)
        {
            GD.Print("[auto] voyage: no shore ok=False");
            return;
        }
        double lx = shore.Spot.LaunchX, lz = shore.Spot.LaunchZ;
        (double X, double Z)? far = null;
        for (double r = 600; r < 3000 && far == null; r += 60)
            for (int k = 0; k < 48 && far == null; k++)
            {
                double x = lx + Math.Cos(k * Math.PI / 24) * r, z = lz + Math.Sin(k * Math.PI / 24) * r;
                if (!gen.InBounds(x, z) || gen.Height(x, z) is < 0.3f or > 2f || _authority.OnFoot(x, z, shore.Spot.ShoreX, shore.Spot.ShoreZ)) continue;
                if (WaterRules.NearestOpen(_authority.Water, x, z, 0.8f, 12) is null) continue;
                // Open sea right before that shore, not a lagoon behind a beach.
                double ux = (lx - x) / r, uz = (lz - z) / r;
                if (Enumerable.Range(6, 8).Any(m => gen.Height(x + ux * m * 8, z + uz * m * 8) > -1f)) continue;
                far = (x, z);
            }
        if (far is not { } goal)
        {
            GD.Print("[auto] voyage: no land across the sea ok=False");
            return;
        }
        _world.TeleportPlayer(shore.Spot.ShoreX, shore.Spot.ShoreZ);
        await Wait(1.5);
        long id = _authority.SpawnBoat(BoatRules.Large, VillageRules.LocalTeam, lx, lz).Id;
        var before = _session.Units.All.Select(u => u.Id).ToHashSet();
        _session.Actions.Send(new DebugSpawnWorkersCommand(2, p.WorldX, p.WorldZ));
        await WaitFor(() => _session.Units.All.Count(u => !before.Contains(u.Id)) >= 2, 8);
        var crew = _session.Units.All.Where(u => !before.Contains(u.Id)).Select(u => u.Id).Take(2).ToList();
        _session.Actions.Send(new BoatCommand("board", id, Units: crew));
        p.BoardShip(_session.Boats.Get(id));
        bool aboard = await WaitFor(() => _world.Player.Ship?.Id == id && _authority.Boats.Get(id)?.Crew?.Count == 2, 60);
        double distance = Dist(lx, lz, goal.X, goal.Z);
        _world.Player.SailTo(goal.X, goal.Z);
        ulong t0 = Time.GetTicksMsec();
        bool half = await WaitFor(() => _authority.Boats.Get(id) is { } b && Dist(b.X, b.Z, goal.X, goal.Z) < distance * 0.5, 240);
        _world.Rig.ZoomTo(60f, 35f);
        await Wait(1);
        await Shot(dir, "voyage_mitte");
        GD.Print(Invariant($"[auto] voyage: {distance:0} m across the sea, hero and two workers aboard {aboard}, half way after {(Time.GetTicksMsec() - t0) / 1000.0:0} s {half} ok={aboard && half}"));

        // Saved and loaded at sea: the same seats, the ship sails on.
        string world = _save.FolderPath;
        SaveNow(quiet: true);
        await WaitSaved();
        EnterMenu();
        await Wait(0.3);
        LoadWorld(SaveSystem.ListWorlds().First(s => s.FolderPath == world));
        await WaitUntil(() => _state == State.Playing, 90);
        await Wait(2);
        bool seats = _world.Player.Ship?.Id == id && _authority.Boats.Get(id)?.Crew?.Count == 2;
        if (_authority.Boats.Get(id)?.Order == BoatOrder.Idle) GD.Print("[auto] voyage: the ship lay still after loading ok=False");
        bool arrived = await WaitFor(() => _authority.Boats.Get(id) is { Order: BoatOrder.Idle }, 300);
        var ship = _authority.Boats.Get(id);
        double rest = ship == null ? 9999 : Dist(ship.X, ship.Z, goal.X, goal.Z);
        _session.Actions.Send(new BoatCommand("off", id));
        bool off = await WaitFor(() => _world.Player.Ship == null && _authority.Boats.Get(id)?.Aboard == 0, 10);
        await Wait(1);
        await Shot(dir, "voyage_ankunft");
        GD.Print(Invariant($"[auto] voyage: loaded at sea with everybody aboard {seats}, arrived {arrived} {rest:0} m from the goal, got off {off} on land {HeroOnLand()} ok={seats && arrived && rest < 40 && off && HeroOnLand()}"));
        _world.Rig.ZoomTo(30f, 50f);
    }

    /// <summary>A warband of a camp on another island: it appears on the village's island and walks towards the village.</summary>
    async Task RaidOverSea()
    {
        var gen = _world.Generator;
        var tc = _session.Buildings.All.First(b => b.Def == VillageRules.TownCenter).GetFootprint();
        (double X, double Z)? far = null;
        for (double r = 300; r < 1900 && far == null; r += 50)
            for (int k = 0; k < 24 && far == null; k++)
            {
                double x = tc.CenterX + Math.Cos(k * Math.PI / 12) * r, z = tc.CenterZ + Math.Sin(k * Math.PI / 12) * r;
                if (gen.InBounds(x, z) && gen.Height(x, z) > 2f && !_authority.OnFoot(x, z, tc.CenterX, tc.CenterZ)) far = (x, z);
            }
        if (far is not { } f)
        {
            GD.Print("[auto] maptypes: raid over the sea: no other island ok=False");
            return;
        }
        _authority.Handle(NetConst.HostNetId, new DebugTroopsCommand("warband", X: f.X, Z: f.Z, Count: 3, Value: 1));
        var ids = _authority.Units.All.Where(WarbandRules.IsMember).Select(u => u.Id).ToList();
        List<Unit> Alive() => ids.Select(id => _authority.Units.Get(id)).Where(u => u != null).ToList();
        int sent = ids.Count;
        bool land = Alive().All(u => gen.Height(u.X, u.Z) > 0f && _authority.OnFoot(u.X, u.Z, tc.CenterX, tc.CenterZ));
        double d0 = Alive().Select(u => tc.DistanceTo(u.X, u.Z)).DefaultIfEmpty(0).Average();
        await WaitUntil(() => Alive().Count == 0 || Alive().Average(u => tc.DistanceTo(u.X, u.Z)) < d0 - 12, 30);
        double d1 = Alive().Select(u => tc.DistanceTo(u.X, u.Z)).DefaultIfEmpty(0).Average();
        bool dry = Alive().All(u => gen.Height(u.X, u.Z) > -1.3f);
        foreach (long id in ids) _authority.Units.Remove(id);
        GD.Print(Invariant($"[auto] maptypes: raid from an island {Dist(f.X, f.Z, tc.CenterX, tc.CenterZ):0} m away: {sent} landed on the village's land {land}, {d0:0} -> {d1:0} m from the town centre, dry {dry} ok={sent == 4 && land && dry && d1 < d0 - 8}"));
    }
}
