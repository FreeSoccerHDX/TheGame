using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;

namespace Gnomeworks;

// 0.40 water (agent W): tour step "ships40" and the multiplayer group "ships40" (host role "sha", guest role "shb",
// tools/mp_test.ps1).
public partial class Main
{
    /// <summary>
    /// A shore for a building with a water side (WaterRules.ShoreProblem): the cell and rotation nearest to (x, z), with
    /// ground that CheckPlacement accepts; null = none within <paramref name="maxR"/>.
    /// </summary>
    (int X, int Z, int Rotation, ShoreSpot Spot)? ShoreCell(BuildingDef def, ShoreNeeds needs, double x, double z, double maxR = 12000,
        List<(int X, int Z)> refusedAt = null) // 0.52: spots the server refused (it knows the rocks, this search does not)
    {
        var gen = _world.Generator;
        var map = _authority?.Water ?? ClientWater();
        // The sea first (the world spawn lies inland), on a coarse grid; then a fitting cell on the coast around it.
        (double X, double Z)? sea = null;
        for (double r = 0; r < maxR && sea == null; r += 40)
        for (int i = 0, n = Math.Max(1, (int)(r / 8)); i < n; i++)
        {
            double a = i * Math.Tau / n, px = x + Math.Cos(a) * r, pz = z + Math.Sin(a) * r;
            if (map.DepthAt(px, pz) < 1f || WaterRules.OpenArea(map, px, pz, 0.8f, 60000) < 60000) continue;
            sea = (px, pz);
            break;
        }
        GD.Print(FormattableString.Invariant($"[auto] shore search: water at {sea?.X:0},{sea?.Z:0}"));
        if (sea is not { } at) return null;
        (x, z) = at;
        var why = new Dictionary<string, int>();
        for (double r = 0; r < 300; r += 3)
        {
            int n = Math.Max(8, (int)(r * 2));
            for (int i = 0; i < n; i++)
            {
                double a = i * Math.Tau / n, px = x + Math.Cos(a) * r, pz = z + Math.Sin(a) * r;
                float h = gen.Height(px, pz);
                if (h is < 0.12f or > 1.8f || !gen.InBounds(px, pz)) continue;
                int cx = (int)Math.Round(px), cz = (int)Math.Round(pz);
                if (refusedAt != null && refusedAt.Any(o => Math.Max(Math.Abs(o.X - cx), Math.Abs(o.Z - cz)) < 3)) continue;
                for (int rot = 0; rot < 4; rot++)
                {
                    var f = Footprint.Of(def, cx, cz, rot);
                    if (WaterRules.ShoreProblem(f, rot, map, needs, out var spot, out _) is { } no || (no = GameAuthority.PlacementProblem(def, cx, cz, rot, (ax, az) => gen.Height(ax, az), null, _session.Changes, _session.Buildings)) != null)
                    {
                        why[no] = why.GetValueOrDefault(no) + 1;
                        continue;
                    }
                    return (cx, cz, rot, spot);
                }
            }
        }
        GD.Print("[auto] shore search: " + string.Join(" | ", why.Select(k => $"{k.Value} {k.Key}")));
        return null;
    }

    WaterMap _clientWater;

    /// <summary>Depths for searches on a client (the authority has its own).</summary>
    WaterMap ClientWater()
    {
        var gen = _world.Generator;
        return _clientWater ??= new WaterMap((x, z) => gen.Height(x, z), (x, z) => gen.Caves?.InCave(x, z) == true)
        { Bounds = (gen.MinX + BoatEdge, gen.MinZ + BoatEdge, gen.MaxX - BoatEdge, gen.MaxZ - BoatEdge) };
    }

    async Task TourShips40(string dir)
    {
        var p = _world?.Player;
        if (p == null || _authority == null || _session?.Village == null)
        {
            GD.Print("[auto] ships40: setup ok=False");
            return;
        }
        const int team = VillageRules.DefaultTeam;
        var rig = _world.Rig;
        var menu = _hud.Build;
        var boats = new List<long>();
        double homeX = p.WorldX, homeZ = p.WorldZ;
        try
        {
            menu.Close();
            rig.SetFreeMode(false);
            _authority.ClearEnemies();
            var fisher = BuildingDatabase.Get(FoodRules.Fisher);
            if (ShoreCell(fisher, ShoreNeeds.Harbour, p.WorldX, p.WorldZ) is not { } shore)
            {
                GD.Print("[auto] ships40: no shore ok=False");
                return;
            }
            GD.Print($"[auto] ships40: shore at {shore.X},{shore.Z} rotation {shore.Rotation}, launch {shore.Spot.LaunchX:0},{shore.Spot.LaunchZ:0}");
            _world.TeleportPlayer(shore.Spot.ShoreX, shore.Spot.ShoreZ);
            var (fx, fz) = LevelRules.Front(shore.Rotation);
            rig.RotateTo(Mathf.Atan2(-fx, -fz));
            rig.ZoomTo(26f, 30f);
            rig.SnapToTarget();
            await Wait(1.5);

            // Three kinds afloat, then they sail along the coast.
            var map = _authority.Water;
            double lx = shore.Spot.LaunchX, lz = shore.Spot.LaunchZ, sx = -fz, sz = fx;
            int i = 0;
            foreach (var kind in new[] { BoatRules.Small, BoatRules.Large, BoatRules.Fishing })
            {
                double off = (i++ - 1) * 12;
                if (WaterRules.NearestOpen(map, lx + sx * off + fx * 10, lz + sz * off + fz * 10, 0.8f, 20) is not { } at) continue;
                var b = _authority.SpawnBoat(kind, team, WaterMap.At(at.X), WaterMap.At(at.Z), BoatMotion.HeadingTo(sx, sz), rowers: kind == BoatRules.Large ? 9 : 2);
                boats.Add(b.Id);
            }
            rig.SetFreeMode(true);
            rig.SetView(new Vector3((float)(lx + fx * 10 - _world.OriginX), 0, (float)(lz + fz * 10 - _world.OriginZ)), rig.Yaw, 22f, 22f);
            await Wait(1.0);
            await Shot(dir, "ships40_liegend");
            foreach (long id in boats)
            {
                var b = _authority.Boats.Get(id);
                _authority.SailTo(id, b.X + sx * 60 + fx * 25, b.Z + sz * 60 + fz * 25);
            }
            await Wait(5);
            var lead = _authority.Boats.Get(boats[1]);
            rig.SetView(new Vector3((float)(lead.X - _world.OriginX), 0, (float)(lead.Z - _world.OriginZ)), rig.Yaw + 0.6f, 24f, 24f);
            await Wait(0.2);
            await Shot(dir, "ships40_fahrt");
            bool arrived = await WaitFor(() => boats.All(id => _authority.Boats.Get(id).Order == BoatOrder.Idle), 60);
            bool drawn = boats.All(id => _world.Boats.Get(id) is { } s && Math.Abs(s.X - _authority.Boats.Get(id).X) < 1.5);
            GD.Print($"[auto] ships40: three boats arrived={arrived} drawn={drawn} ok={arrived && drawn && boats.Count == 3}");
        }
        finally
        {
            foreach (long id in boats) _authority.RemoveBoat(id);
            rig.SetFreeMode(false);
            menu.Close();
            _world.TeleportPlayer(homeX, homeZ);
        }
        await Wait(0.3);
        bool gone = boats.All(id => _world.Boats.Get(id) == null);
        GD.Print($"[auto] ships40: clean ok={gone}");
    }
}
