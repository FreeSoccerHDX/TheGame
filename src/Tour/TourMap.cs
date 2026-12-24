using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.UI;

namespace Gnomeworks;

// Automated checks of the 0.13 map window (M) and free camera (Z).
public partial class Main
{
    /// <summary>
    /// Single-player tour step "map" (--shots; run after workers,village so there are workers and buildings):
    /// (1) M opens the map, terrain chunks render in the background (screenshot "map_biome"), the layer buttons
    /// switch Ressourcen on and Biome off ("map_resources", "map_markers"), M closes it. (2) Z turns the free
    /// camera on: WASD pans the camera while the hero stands still ("free_camera" with the badge), a right click
    /// without selection does not move the hero, a right click with a selected worker still orders it; holding a
    /// direction stops at the free camera range around the hero; Z and H return. Prints "[auto] map: … ok=…".
    /// </summary>
    async Task TourMap(string dir)
    {
        var p = _world?.Player;
        var rig = _world?.Rig;
        var units = _world?.Units;
        var map = MapWindow.Find(_hud);
        if (p == null || rig == null || units == null || map == null || _authority == null)
        {
            GD.Print("[auto] map: setup ok=False (no player, camera, units, map window or authority)");
            return;
        }
        float edgePan = rig.EdgePanMargin;
        rig.EdgePanMargin = 0f; // the test mouse may rest at a window edge
        try
        {
            // A worker near the hero, so the worker layer and the order check have one.
            long wid = 0;
            for (int k = 0; k < 12 && wid == 0; k++)
            {
                double a = k * 0.9;
                double wx = p.WorldX + Math.Cos(a) * 8, wz = p.WorldZ + Math.Sin(a) * 8;
                if (p.GroundAt(wx, wz) > 0.3f) wid = _authority.SpawnWorker(units.LocalTeam, wx, wz);
            }
            rig.ZoomTo(30f, 55f);
            rig.SnapToTarget();
            await Wait(0.5);

            // 1) The map window and its layers.
            PressKey(Key.M);
            await Frames(3);
            bool opened = map.IsOpen;
            ulong t0 = Time.GetTicksMsec();
            await WaitUntil(() => map.Terrain != null && map.Terrain.ReadyCount >= 6 && !map.Terrain.Busy, 30);
            double fill = (Time.GetTicksMsec() - t0) / 1000.0;
            await Shot(dir, "map_biome");
            int ready = map.Terrain?.ReadyCount ?? 0;
            string layers = string.Join(",", MapLayers.All.Select(l => l.Id));
            GD.Print(Inv($"[auto] map: M opens {opened}, layers {layers}, {ready} terrain chunks after {fill:0.0} s (avg {map.Terrain?.AverageMs ?? 0:0} ms per chunk, background) ok={opened && ready >= 6 && MapLayers.All.Count >= 5}"));

            bool resBefore = MapWindow.IsLayerOn(MapLayers.Resources);
            Click(map.LayerButtonRect(MapLayers.Resources).GetCenter());
            await Frames(2);
            bool resOn = MapWindow.IsLayerOn(MapLayers.Resources);
            await WaitUntil(() => !map.Terrain.Busy && map.Terrain.Missing == 0, 10);
            await Shot(dir, "map_resources");
            Click(map.LayerButtonRect(MapLayers.Biome).GetCenter());
            await Frames(2);
            bool biomeOff = !MapWindow.IsLayerOn(MapLayers.Biome);
            map.View.ZoomTo(0.25f);
            // Centred on the village (town centre, else the nearest building), else on the hero.
            var tc = _session.Buildings.All.OrderBy(b => b.Def == VillageRules.TownCenter ? 0 : 1).ThenBy(b => Dist(b.X, b.Z, p.WorldX, p.WorldZ)).FirstOrDefault();
            if (tc != null) map.View.CenterOn(tc.X + 2, tc.Z + 2);
            else map.CenterOnHero();
            await Shot(dir, "map_markers");
            map.SetLayer(MapLayers.Biome, true);
            map.SetLayer(MapLayers.Resources, false);
            await WaitUntil(() => !map.Terrain.Busy && map.Terrain.Missing == 0, 10);
            await Shot(dir, "map_village");
            // 0.49: zooming out over ground nobody has seen yet: from the first picture on every place shows something.
            int holes = 0, coarse = 0;
            foreach (float mpp in new[] { 1f, 5f, 12f, 24f })
            {
                map.View.ZoomTo(mpp);
                for (int i = 0; i < 6; i++)
                {
                    await Frames(1);
                    if (i == 0) continue; // drawn with the old zoom
                    holes = Math.Max(holes, map.Terrain.Holes);
                    coarse = Math.Max(coarse, map.Terrain.Missing);
                }
            }
            await Shot(dir, "map_wide_first");
            // Busy alone can be false before the first draw asks for anything. The chunks are drawn in the background: on a
            // busy machine that takes long, so it is only an error when none was finished for 30 s.
            bool sharp = false;
            for (int left = int.MaxValue; !sharp && map.Terrain.Missing < left;)
            {
                left = map.Terrain.Missing;
                sharp = await WaitUntilTrue(() => map.Terrain.Missing == 0 && !map.Terrain.Busy, 30);
            }
            await Frames(2);
            GD.Print($"[auto] map: zoomed out over new ground: overview ready {map.Terrain.CoverReady}, {holes} places without a picture (at most {coarse} still coarse), then all sharp {sharp} ({map.Terrain.Missing} missing) ok={map.Terrain.CoverReady && holes == 0 && sharp}");
            await Shot(dir, "map_wide");
            map.View.ZoomTo(3f);
            PressKey(Key.M);
            await Frames(3);
            bool closed = !map.IsOpen;
            GD.Print($"[auto] map: Ressourcen button {resBefore}->{resOn}, Biome button off {biomeOff}, M closes {closed}, {map.Terrain.ReadyCount} chunks kept ok={!resBefore && resOn && biomeOff && closed}");

            // 2) Free camera: WASD pans the camera, the hero stands still.
            await Wait(0.3);
            double hx = p.WorldX, hz = p.WorldZ;
            double fx = _world.FocusWorldX, fz = _world.FocusWorldZ;
            PressKey(Key.Y); // physical Y = the Z key on QWERTZ ("cam_free")
            await Frames(2);
            bool freeOn = rig.FreeMode;
            Input.ActionPress("move_forward");
            await Wait(0.7);
            Input.ActionRelease("move_forward");
            await Wait(0.3);
            double heroMoved = Dist(hx, hz, p.WorldX, p.WorldZ);
            double camMoved = Dist(fx, fz, _world.FocusWorldX, _world.FocusWorldZ);
            var badge = _hud.GetNodeOrNull<FreeCameraBadge>("FreeCamera");
            bool badgeShown = badge != null && badge.Visible && badge.Text.StartsWith("Freie Kamera");
            await Shot(dir, "free_camera");
            GD.Print(Inv($"[auto] map: Z free camera {freeOn}, WASD moved the camera {camMoved:0.0} m and the hero {heroMoved:0.00} m, badge '{badge?.Text}' ok={freeOn && camMoved > 8 && heroMoved < 0.05 && badgeShown}"));

            // Right click: without a selection the hero goes there; with a selected worker it is an order.
            var cam = rig.Camera;
            double gx = _world.FocusWorldX + 3, gz = _world.FocusWorldZ + 2;
            var ground = cam.UnprojectPosition(new Vector3((float)(gx - _world.OriginX), Mathf.Max(p.GroundAt(gx, gz), 0f), (float)(gz - _world.OriginZ)));
            units.Select(null);
            Click(ground, MouseButton.Right);
            await Wait(0.5);
            bool heroGoes = p.HasTarget || Dist(hx, hz, p.WorldX, p.WorldZ) > 0.3;
            p.ClearTarget();
            await Wait(0.4); // he comes to a stop
            (hx, hz) = (p.WorldX, p.WorldZ); // the checks below measure from here
            bool ordered = false;
            if (wid > 0)
            {
                var before = units.LastOrder;
                units.Select(new[] { wid });
                await Frames(2);
                Click(ground, MouseButton.Right);
                await Frames(3);
                var order = units.LastOrder;
                ordered = order != null && !ReferenceEquals(order, before) && order.Units.Contains(wid);
                units.Select(null);
            }
            GD.Print($"[auto] map: right click without selection sends the hero {heroGoes}, with a worker selected gives an order {ordered} ok={heroGoes && ordered}");

            // The camera stays within the free range around the hero.
            Input.ActionPress("move_right");
            Input.ActionPress("move_sprint");
            await Wait(3.0);
            Input.ActionRelease("move_right");
            Input.ActionRelease("move_sprint");
            await Frames(2);
            double range = Dist(p.WorldX, p.WorldZ, _world.FocusWorldX, _world.FocusWorldZ);
            double heroMoved2 = Dist(hx, hz, p.WorldX, p.WorldZ);
            await Shot(dir, "free_camera_edge");
            bool clamped = range <= rig.FreeRadius + 0.5 && range > rig.FreeRadius - 10;
            GD.Print(Inv($"[auto] map: held direction stops {range:0.0} m from the hero (range {rig.FreeRadius:0} m), hero moved {heroMoved2:0.00} m ok={clamped && heroMoved2 < 0.05}"));

            // Z returns to the hero; Z again and H return as well; then the hero walks with WASD again.
            PressKey(Key.Y);
            await Wait(1.2);
            double back = Dist(p.WorldX, p.WorldZ, _world.FocusWorldX, _world.FocusWorldZ);
            bool offByZ = !rig.FreeMode && back < 1.0;
            PressKey(Key.Y);
            await Frames(2);
            bool onAgain = rig.FreeMode;
            PressKey(Key.H);
            await Frames(2);
            bool offByH = !rig.FreeMode;
            Input.ActionPress("move_forward");
            await Wait(0.5);
            Input.ActionRelease("move_forward");
            await Wait(0.2);
            double walked = Dist(hx, hz, p.WorldX, p.WorldZ);
            GD.Print(Inv($"[auto] map: Z returns {offByZ} ({back:0.00} m), Z again {onAgain}, H returns {offByH}, hero walks again {walked:0.0} m ok={offByZ && onAgain && offByH && walked > 0.5}"));
        }
        catch (Exception e)
        {
            GD.Print($"[auto] map: failed {e.Message} ok=False");
        }
        finally
        {
            Input.ActionRelease("move_forward");
            Input.ActionRelease("move_right");
            Input.ActionRelease("move_sprint");
            rig.SetFreeMode(false);
            map.Close();
            rig.EdgePanMargin = edgePan;
        }
    }
}
