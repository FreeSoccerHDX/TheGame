using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.47 tour step "city47" (list workers,village before it): detail levels of a big town, counted, not timed (the times come
// from --bench-city, Tour/BenchCity47.cs). A small town of 40 buildings, gnomes near the camera and 130–330 m away:
//   1. Preset "Hoch": every own gnome within the far radius (400 m) is drawn, the near ones animated (crowd), the far ones
//      as far figures, none beyond; small building parts end at the part range and cast shadows.
//   2. "Niedrig": far radius 220 m, small parts end at 60 m without shadows; "Ultra": 220 m part range; back to the old preset.
//   3. The unit view allocates (almost) nothing per frame (profiler allocation count over 60 frames, under 8 KB).
public partial class Main
{
    async Task TourCity47(string dir)
    {
        var p = _world?.Player;
        var units = _world?.Units;
        if (p == null || units == null || _authority == null)
        {
            GD.Print("[auto] city47: setup ok=False (no player, unit view or authority)");
            return;
        }
        var s = GameSettings.Current;
        var (oldPreset, oldShadows, oldTrees) = (s.GraphicsPreset, s.Shadows, s.DetailRange);
        var ids = new List<long>();
        var buildings = new List<long>();
        try
        {
            int team = _authority.TeamOf(NetConst.HostNetId);
            var place = FindPlace(h => h > 3f && h < 20f, biome: "Grasland") ?? (p.WorldX, p.WorldZ);
            _world.TeleportPlayer(place.X, place.Z);
            s.ChoosePreset(GraphicsQuality.Default);
            s.Apply();
            var rig = _world.Rig;
            rig.RotateTo(0.4f);
            rig.ZoomTo(60f, 40f);
            rig.SnapToTarget();
            await Wait(1.5);
            await WaitUntil(() => _world.Terrain.IsSettled, 30);
            (buildings, _) = City47Build(place.X, place.Z, 40, team, 7);
            var gen = _world.Generator;
            var rng = new Random(5);
            for (int i = 0; i < 400 && ids.Count < 240; i++)
            {
                // a third within 40 m, the rest 130..330 m away
                double a = rng.NextDouble() * Math.Tau, r = i % 3 == 0 ? 5 + rng.NextDouble() * 35 : 130 + rng.NextDouble() * 200;
                double x = place.X + Math.Cos(a) * r, z = place.Z + Math.Sin(a) * r;
                if (!gen.InBounds(x, z) || gen.Height(x, z) < 1.5f) continue;
                long id = _authority.SpawnWorker(team, x, z);
                if (id > 0) ids.Add(id);
            }
            await WaitUntil(() => _world.Buildings.Count >= _session.Buildings.All.Count, 20);
            await Frames(10);

            // 1. Hoch: who is drawn how.
            (int Near, int Far, int Missing, int Extra) Drawn(float farRadius)
            {
                var cp = rig.Camera.GlobalPosition;
                double cx = cp.X + _world.OriginX, cz = cp.Z + _world.OriginZ;
                int near = 0, far = 0, missing = 0, extra = 0;
                foreach (long id in ids)
                {
                    if (_session.Units.Get(id) is not { } u || u.Activity == UnitActivity.Inside) continue;
                    double d = Math.Sqrt((u.X - cx) * (u.X - cx) + (u.Z - cz) * (u.Z - cz));
                    bool shown = units.RenderCenter(id) != null;
                    if (d < farRadius - 6 && !shown) missing++;
                    else if (d > farRadius + 6 && shown) extra++;
                    else if (shown && d > GraphicsQuality.Current.CrowdRadius + 6) far++;
                    else if (shown) near++;
                }
                return (near, far, missing, extra);
            }
            var hoch = Drawn(GraphicsQuality.Current.FarRadius);
            bool tiers = units.FarDrawn > 0 && units.Instanced + units.FullModels > 0;
            GD.Print(Inv($"[auto] city47: {ids.Count} gnomes, {buildings.Count} buildings; Hoch: near {hoch.Near} far {hoch.Far}, missing {hoch.Missing}, beyond the radius but drawn {hoch.Extra}; view full {units.FullModels} crowd {units.Instanced} far {units.FarDrawn} ok={ids.Count >= 200 && buildings.Count >= 30 && tiers && hoch.Far > 50 && hoch.Missing == 0 && hoch.Extra == 0}"));
            (int Ranged, int Shadowless, int Other) Parts(float range)
            {
                int ranged = 0, shadowless = 0, other = 0;
                foreach (long id in buildings)
                {
                    if (_world.Buildings.NodeOf(id) is not { } node) continue;
                    foreach (var mi in node.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
                    {
                        if (mi.VisibilityRangeEnd == range)
                        {
                            ranged++;
                            if (mi.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off) shadowless++;
                        }
                        else if (mi.VisibilityRangeEnd > 0 && mi.VisibilityRangeEnd != GraphicsQuality.Current.BuildingRange) other++;
                    }
                }
                return (ranged, shadowless, other);
            }
            var partsHoch = Parts(GraphicsQuality.Current.PartRange);
            GD.Print(Inv($"[auto] city47: Hoch small parts end at {GraphicsQuality.Current.PartRange:0} m: {partsHoch.Ranged} (without shadow {partsHoch.Shadowless}), other ranges {partsHoch.Other} ok={partsHoch.Ranged > 20 && partsHoch.Other == 0}"));
            rig.ZoomTo(250f, 32f);
            rig.SnapToTarget();
            await Frames(10);
            await Shot(dir, "city47_far");

            // 2. Niedrig and Ultra.
            s.ChoosePreset(0);
            s.Apply();
            await Frames(5);
            var low = Drawn(GraphicsQuality.Current.FarRadius);
            var partsLow = Parts(GraphicsQuality.Current.PartRange);
            GD.Print(Inv($"[auto] city47: Niedrig: far radius {GraphicsQuality.Current.FarRadius:0} m, shadows {s.Shadows}, missing {low.Missing}, drawn beyond {low.Extra}; small parts {partsLow.Ranged} at {GraphicsQuality.Current.PartRange:0} m, {partsLow.Shadowless} without shadow, other {partsLow.Other} ok={!s.Shadows && low.Missing == 0 && low.Extra == 0 && partsLow.Ranged == partsHoch.Ranged && partsLow.Shadowless == partsLow.Ranged && partsLow.Other == 0}"));
            s.ChoosePreset(3);
            s.Apply();
            await Frames(5);
            var partsUltra = Parts(GraphicsQuality.Current.PartRange);
            GD.Print(Inv($"[auto] city47: Ultra: small parts {partsUltra.Ranged} at {GraphicsQuality.Current.PartRange:0} m, without shadow {partsUltra.Shadowless}, tree range {s.DetailRange} ok={partsUltra.Ranged == partsHoch.Ranged && partsUltra.Shadowless == partsHoch.Shadowless && s.DetailRange == 3}"));
            s.ChoosePreset(GraphicsQuality.Default);
            s.Apply();

            // 3. Allocations of the unit view per frame.
            rig.ZoomTo(60f, 40f);
            rig.SnapToTarget();
            await Frames(10);
            bool wasOn = Profiler.Enabled;
            Profiler.SetEnabled(true);
            Profiler.TrackAllocations = true;
            Profiler.Allocated.Clear();
            await Frames(60);
            // Before 0.47 every drawn figure allocated ~90 bytes a frame for its team colour (TeamStore.Get used LINQ): ~21 KB here.
            // What stays is a figure getting or giving back its full model now and then (new pooled models, 1–3 KB).
            long bytes = Profiler.Allocated.Where(kv => kv.Key.Path == "unitview").Sum(kv => kv.Value);
            string parts = string.Join(", ", Profiler.Allocated.Where(kv => kv.Key.Path.StartsWith("unitview/") && kv.Value > 60 * 100).Select(kv => Inv($"{kv.Key.Path} {kv.Value / 60.0 / 1024.0:0.00}")));
            Profiler.TrackAllocations = false;
            Profiler.SetEnabled(wasOn);
            GD.Print(Inv($"[auto] city47: unit view allocates {bytes / 60.0 / 1024.0:0.00} KB a frame ({units.Instanced + units.FullModels + units.FarDrawn} figures; {parts}) ok={bytes / 60.0 < 8192}"));
        }
        catch (Exception e)
        {
            GD.Print($"[auto] city47: failed ok=False {e.Message}");
        }
        finally
        {
            s.GraphicsPreset = oldPreset;
            s.Shadows = oldShadows;
            s.DetailRange = oldTrees;
            s.Apply();
            int removed = ids.Count(id => _authority.RemoveUnit(id));
            foreach (long id in buildings) _authority.Buildings.Remove(id);
            await Frames(3);
            GD.Print(Inv($"[auto] city47: cleaned up {removed}/{ids.Count} gnomes, preset {GraphicsQuality.Names[GraphicsQuality.Level]} ok={removed == ids.Count && GraphicsQuality.Level == oldPreset}"));
        }
    }
}
