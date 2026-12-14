using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Gnomeworks.Core;
using Gnomeworks.Game;
using Gnomeworks.Net;
using Gnomeworks.UI;
using Gnomeworks.World;
using Godot;
using static System.FormattableString;

namespace Gnomeworks;

public partial class Main
{
    /// <summary>
    /// Long ways (Game/LandRoutes.cs) in a river world of its own: hero and worker go around over the ford to the other bank
    /// without swimming; with a finished pier the hero walks straight over it.
    /// </summary>
    async Task TourRoutes(string dir)
    {
        string folder = _save?.FolderPath;
        SaveInfo created = null;
        try
        {
            SaveNow(quiet: true);
            await WaitSaved();
            EnterMenu();
            await Wait(0.3);
            CreateWorld(new NewWorldRequest("Furten " + DateTime.Now.ToString("HHmmss"), "4242", 10000, 10000, MapType: MapTypes.Key(MapType.Rivers)));
            await WaitUntil(() => _state == State.Playing, 120);
            created = _save;
            var gen = _world.Generator;
            var p = _world.Player;
            var spot = FindBanks(gen, p.WorldX, p.WorldZ);
            GD.Print(Invariant($"[auto] routes: two banks with a ford farther away: ({spot.AX:0},{spot.AZ:0}) and ({spot.BX:0},{spot.BZ:0}), {spot.Way:0} m on foot ok={spot.Way > 0}"));
            if (spot.Way <= 0) return;

            var worker = _session.Units.Get(_authority.SpawnWorker(1, spot.AX, spot.AZ + 1.5));
            await WalkOver("ford", spot.Way * 1.3 + 25, true);
            GD.Print(Invariant($"[auto] routes: the hero's route is {p.RouteLength:0} m, planned {spot.Way:0} ok={Math.Abs(p.RouteLength - spot.Way) < 40}"));
            bool arrived = await WaitFor(() => Dist(worker.X, worker.Z, spot.BX, spot.BZ) < 6, spot.Way / 1.5 + 60);
            GD.Print(Invariant($"[auto] routes: the worker came over the ford too: {arrived}, at ({worker.X:0},{worker.Z:0}) ok={arrived}"));

            // A pier between the banks, two cells wide.
            int cells = 0;
            foreach (var (x, z) in PierLine(spot.AX, spot.AZ, spot.BX, spot.BZ))
            {
                if (gen.Height(x + 0.5, z + 0.5) >= PierRules.Deck) continue;
                _session.Buildings.Add(new Building { Def = PierRules.Pier, X = x, Z = z, Team = 1 });
                cells++;
            }
            await Wait(1);
            await WalkOver("pier", Dist(spot.AX, spot.AZ, spot.BX, spot.BZ) * 1.4 + 15, false);
            GD.Print($"[auto] routes: pier of {cells} cells ok={cells > 20}");

            async Task WalkOver(string name, double most, bool withWorker)
            {
                _world.TeleportPlayer(spot.AX, spot.AZ);
                await WaitUntil(() => _world.Terrain.IsSettled, 40);
                await Wait(0.5);
                if (withWorker) _authority.OrderUnits(NetConst.HostNetId, new UnitOrderCommand(new List<long> { worker.Id }, UnitOrder.Move, spot.BX, spot.BZ));
                p.WalkTo(spot.BX, spot.BZ);
                double walked = 0, lx = p.WorldX, lz = p.WorldZ;
                bool swam = false, shot = false, route = false;
                await WaitFor(() =>
                {
                    walked += Dist(lx, lz, p.WorldX, p.WorldZ);
                    (lx, lz) = (p.WorldX, p.WorldZ);
                    swam |= p.Swimming;
                    route |= p.OnRoute;
                    if (!shot && gen.Height(lx, lz) < -0.3f)
                    {
                        shot = true;
                        _ = Shot(dir, "routes_" + name);
                    }
                    return !p.HasTarget;
                }, most / 3 + 30);
                bool there = Dist(p.WorldX, p.WorldZ, spot.BX, spot.BZ) < 3;
                GD.Print(Invariant($"[auto] routes: hero over the {name}: arrived {there}, {walked:0} m walked (at most {most:0}), swam {swam}, on a route {route} ok={there && !swam && walked < most && (route || name == "pier")}"));
            }
        }
        catch (Exception e)
        {
            GD.Print($"[auto] routes: failed {e} ok=False");
        }
        finally
        {
            EnterMenu();
            await WaitSaved();
            if (created != null && created.FolderPath != folder) SaveSystem.DeleteWorld(created);
            LoadWorld(SaveSystem.ListWorlds().First(s => s.FolderPath == folder));
            await WaitUntil(() => _state == State.Playing, 90);
            await Wait(0.5);
            GD.Print($"[auto] routes: back in the tour world ok={_state == State.Playing && _save?.FolderPath == folder}");
        }
    }

    /// <summary>Two dry places on both banks of a river, 30 to 60 m apart, the way over the ford 130 to 300 m long.</summary>
    (double AX, double AZ, double BX, double BZ, double Way) FindBanks(WorldGenerator gen, double cx, double cz)
    {
        var routes = new LandRoutes((x, z) => gen.Height(x, z));
        for (double r = 60; r < 1500; r += 25)
            for (int k = 0; k < 40; k++)
            {
                double x = cx + Math.Cos(k * Math.Tau / 40) * r, z = cz + Math.Sin(k * Math.Tau / 40) * r;
                if (!(gen.Height(x, z) < -2)) continue;
                for (int d = 0; d < 4; d++)
                {
                    double ux = Math.Cos(d * Math.PI / 4), uz = Math.Sin(d * Math.PI / 4);
                    double a = Bank(-1), b = Bank(1);
                    if (a == 0 || b == 0 || b - a > 60) continue;
                    double ax = x + ux * a, az = z + uz * a, bx = x + ux * b, bz = z + uz * b;
                    if (routes.Ask(ax, az, bx, bz, true, 0, out var way) != RouteAnswer.Route) continue;
                    double len = way.LengthFrom(ax, az, bx, bz);
                    if (len is > 130 and < 300) return (ax, az, bx, bz, len);

                    double Bank(int side)
                    {
                        for (double s = 4; s < 50; s += 2)
                            if (gen.Height(x + ux * s * side, z + uz * s * side) is > 1f and < 3f) return (s + 3) * side;
                        return 0;
                    }
                }
            }
        return default;
    }

    /// <summary>The cells of a line two cells wide, every cell once.</summary>
    static IEnumerable<(int X, int Z)> PierLine(double ax, double az, double bx, double bz)
    {
        var seen = new HashSet<(int, int)>();
        double len = Dist(ax, az, bx, bz), ux = (bx - ax) / len, uz = (bz - az) / len;
        for (double s = 0; s <= len; s += 0.25)
            foreach (double w in new[] { -0.75, -0.25, 0.25, 0.75 })
            {
                var c = ((int)Math.Floor(ax + ux * s - uz * w), (int)Math.Floor(az + uz * s + ux * w));
                if (seen.Add(c)) yield return c;
            }
    }
}
